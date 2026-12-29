using MimeKit;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class CorreioMailKitTestes
{
    [Fact]
    public void ImagensDoHtmlNaoContamComoAnexosMasContinuamDisponiveisNoLeitor()
    {
        static MailKit.BodyPartBasic Parte(string tipo, string secao, string? cid, string? disposicao) =>
            new(ContentType.Parse(tipo), secao)
            {
                ContentId = cid,
                ContentDisposition = disposicao == null ? null : new ContentDisposition(disposicao) { FileName = "imagem" + secao }
            };
        var corpo = new MailKit.BodyPartMultipart(new ContentType("multipart", "mixed"), "")
        {
            BodyParts =
            {
                new MailKit.BodyPartText(new ContentType("text", "html"), "1"),
                Parte("image/png", "2", "<assinatura>", "inline"),
                Parte("image/jpeg", "3", "<logo>", null),
                Parte("image/jpeg", "4", "<foto>", "attachment"),
                Parte("image/png", "5", null, "inline"),
                Parte("application/pdf", "6", "<projeto>", "inline")
            }
        };
        var (anexos, imagens) = CorreioMailKit.SepararArquivos(new MailKit.MessageSummary(0) { Body = corpo });
        Assert.Equal(["4", "5", "6"], anexos.Select(a => a.Parte));
        Assert.Equal(["assinatura", "logo"], imagens.Select(a => a.Cid));
        var foto = new MailKit.MessageSummary(0) { Body = Parte("image/jpeg", "1", "<foto>", "inline") };
        Assert.Single(CorreioMailKit.SepararArquivos(foto).Anexos);
    }

    static MimeMessage Mensagem(string id, string assunto = "Parecer fictício")
    {
        var m = new MimeMessage
        {
            Subject = assunto, MessageId = id + "@laboratorio.invalid", Date = DateTimeOffset.Now,
            Body = new TextPart("plain") { Text = "Exclusivamente para o servidor local." }
        };
        m.From.Add(MailboxAddress.Parse("ana@laboratorio.invalid"));
        m.To.Add(MailboxAddress.Parse("bia@laboratorio.invalid"));
        m.Bcc.Add(MailboxAddress.Parse("oculto@laboratorio.invalid"));
        return m;
    }

    [ComServidor]
    public async Task DezMilMensagensSemDescarregarCorposEConversaEntrePastas()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(quantidade: 10_000);
        await using var remoto = lab.Sessao();
        await remoto.TestarAsync(default);
        var pastas = await remoto.PastasAsync(default);
        foreach (var funcao in Enum.GetValues<FuncaoPasta>().Except([FuncaoPasta.Comum, FuncaoPasta.Todas]))
            Assert.Single(pastas, p => p.Funcao == funcao);
        var pagina = await remoto.PaginaAsync("INBOX", null, 75, default);
        Assert.Equal(10_000, pagina.Total);
        Assert.Equal(75, pagina.Itens.Count);
        Assert.True(pagina.HaMais);
        var ultima = pagina.Itens.First();
        Assert.Equal(10_000u, ultima.Chave.Uid);
        Assert.Equal("parecer@laboratorio.invalid", ultima.MessageId);
        Assert.Contains("keyword-legada", ultima.Etiquetas);
        var pdf = Assert.Single(ultima.Anexos, a => a.Tipo == "application/pdf");
        Assert.Equal("parecer.pdf", pdf.Nome);
        var seguinte = await remoto.PaginaAsync("INBOX", pagina.Itens.Last().Chave.Uid, 75, default);
        Assert.Equal(9_925u, seguinte.Itens[0].Chave.Uid);
        Assert.Empty(seguinte.Itens.Select(m => m.Chave).Intersect(pagina.Itens.Select(m => m.Chave)));
        var antes = await lab.EstatisticasAsync();
        Assert.Equal(0, antes.GetValueOrDefault("corpos"));
        Assert.Equal(150, antes["envelopes"]);

        var pesquisa = await remoto.BuscarAsync("INBOX", new(Assunto: "3210/2026", De: "bia"), null, 75, default);
        Assert.Equal(2, pesquisa.Itens.Count);
        var conversas = Conversas.Agrupar(pesquisa.Itens, []);
        Assert.Equal(2, conversas.Count);
        var conversa = await Buscador.HistoricoAsync(remoto, pagina.Itens[1], pastas, default);
        Assert.Empty(conversa.Avisos);
        Assert.Equal(110, conversa.Itens.Count);
        Assert.Contains(conversa.Itens, m => m.Chave.Pasta == "Sent");
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("corpos"));

        var corpo = await remoto.CorpoAsync(ultima.Chave, default);
        Assert.Contains("parecer de laboratório", corpo.Texto);
        Assert.False(corpo.Truncado);
        Assert.Contains("Message-ID:", corpo.Cabecalhos);
        using var arquivo = new MemoryStream();
        await remoto.SalvarAnexoAsync(ultima.Chave, pdf.Parte, arquivo, default);
        Assert.True(arquivo.GetBuffer().AsSpan().StartsWith("%PDF-"u8));
        using var original = new MemoryStream();
        await remoto.OriginalAsync(ultima.Chave, original, default);
        Assert.Equal(ultima.Bytes, original.Length);
        original.Position = 0;
        using var mime = await MimeMessage.LoadAsync(original);
        Assert.Equal(ultima.MessageId, mime.MessageId);
        Assert.Equal(2, mime.Attachments.Count());
        Assert.False((await remoto.ResumoAsync(ultima.Chave, default)).Lida);

        var malformado = pagina.Itens.Single(m => m.MessageId == "html@laboratorio.invalid");
        var recebido = await remoto.CorpoAsync(malformado.Chave, default);
        var seguro = HtmlSeguro.Limpar(recebido.Html!);
        Assert.Contains("permitido", seguro);
        Assert.DoesNotContain("script", seguro);
        Assert.DoesNotContain("imagem.invalid", seguro);
    }

    [ComServidor]
    public async Task RetomadaPorUidLimitaAsDuasPontasESemNovidadesNaoRepeteFetch()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(quantidade: 64);
        await using var remoto = lab.Sessao();
        var consulta = new ConsultaRemota { UidMinimo = 61 };
        var primeira = await remoto.BuscarAsync("INBOX", consulta, null, 2, default);
        Assert.Equal(new uint[] { 64, 63 }, primeira.Itens.Select(m => m.Chave.Uid));
        Assert.True(primeira.HaMais);
        var segunda = await remoto.BuscarAsync("INBOX", consulta, 63, 2, default);
        Assert.Equal(new uint[] { 62, 61 }, segunda.Itens.Select(m => m.Chave.Uid));
        Assert.False(segunda.HaMais);
        Assert.Empty((await remoto.BuscarAsync("INBOX", consulta, 61, 2, default)).Itens);
        Assert.Empty((await remoto.BuscarAsync("INBOX", consulta with { UidMinimo = 65 }, null, 2, default)).Itens);
        Assert.Equal(4, (await lab.EstatisticasAsync())["envelopes"]);
    }

    [ComServidor]
    public async Task DuasContasConfirmacaoEmOutraSessaoPermissoesEUidValidity()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var ana = lab.Sessao();
        await using var bia = lab.Sessao(1);
        var a = (await ana.PaginaAsync("INBOX", null, 1, default)).Itens.Single();
        var b = (await bia.PaginaAsync("INBOX", null, 1, default)).Itens.Single();
        Assert.Equal(a.MessageId, b.MessageId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => bia.AlterarAsync(a.Chave, new(Lida: true), default));
        var marcada = await ana.AlterarAsync(a.Chave, new(Lida: true, Estrela: true,
            Adicionar: ["resp-a", "$urgente"]), default);
        Assert.True(marcada.Lida && marcada.Estrela);
        Assert.Contains("keyword-legada", marcada.Etiquetas);
        Assert.DoesNotContain("resp-a", (await bia.ResumoAsync(b.Chave, default)).Etiquetas);
        await using var segunda = lab.Sessao();
        Assert.Contains("resp-a", (await segunda.ResumoAsync(a.Chave, default)).Etiquetas);
        await segunda.AlterarAsync(a.Chave, new(Adicionar: ["resp-b"], Remover: ["resp-a"]), default);
        var recebida = await ana.ResumoAsync(a.Chave, default);
        Assert.DoesNotContain("resp-a", recebida.Etiquetas);
        Assert.Contains("resp-b", recebida.Etiquetas);
        Assert.Contains("$urgente", recebida.Etiquetas);
        Assert.Contains("keyword-legada", recebida.Etiquetas);

        await lab.ControlarAsync("restringir");
        await using var restrita = lab.Sessao();
        var erro = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            restrita.AlterarAsync(a.Chave, new(Adicionar: ["restrita"]), default));
        Assert.Contains("restringe etiquetas", erro.Message);
        var permitida = await restrita.AlterarAsync(a.Chave, new(Remover: ["keyword-legada"]), default);
        Assert.DoesNotContain("keyword-legada", permitida.Etiquetas);

        await lab.ControlarAsync("uidvalidity");
        var renovada = (await ana.PaginaAsync("INBOX", null, 1, default)).Itens.Single();
        Assert.NotEqual(a.Chave.UidValidity, renovada.Chave.UidValidity);
        Assert.Equal(a.Chave.Uid, renovada.Chave.Uid);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ana.AlterarAsync(a.Chave, new(Lida: false), default));
        Assert.True((await ana.ResumoAsync(renovada.Chave, default)).Lida);
    }

    [ComServidor]
    public async Task PastasMoverCopiarEExpurgarSomenteAlvo()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.RemoverPastaAsync("Sent", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.RenomearPastaAsync("INBOX", null, "Nova", default));
        await remoto.CriarPastaAsync(null, "Projetos", default);
        await remoto.AssinarAsync("Projetos", true, default);
        await remoto.CriarPastaAsync("Projetos", "Obras", default);
        await remoto.RenomearPastaAsync("Projetos/Obras", null, "Municipio", default);
        Assert.Contains(await remoto.PastasAsync(default), p => p.Nome == "Municipio");
        var origem = (await remoto.PaginaAsync("INBOX", null, 2, default)).Itens;
        var copia = await remoto.MoverAsync(origem[0].Chave, "Municipio", true, default);
        Assert.NotNull(copia);
        Assert.Equal(origem[0].MessageId, (await remoto.ResumoAsync(copia.Value, default)).MessageId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.RemoverPastaAsync("Municipio", default));
        var movida = await remoto.MoverAsync(copia.Value, "Projetos", false, default);
        Assert.NotNull(movida);
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.ResumoAsync(copia.Value, default));
        await remoto.ExcluirAsync(movida.Value, default);
        Assert.Empty((await remoto.PaginaAsync("Projetos", null, 10, default)).Itens);
        await remoto.RemoverPastaAsync("Municipio", default);
        await remoto.RemoverPastaAsync("Projetos", default);
        Assert.DoesNotContain(await remoto.PastasAsync(default), p => p.Nome == "Municipio" || p.Nome == "Projetos");
        Assert.Equal(origem[1].MessageId, (await remoto.ResumoAsync(origem[1].Chave, default)).MessageId);
    }

    [ComServidor]
    public async Task ServidorMinimoUsaBuscaEAppendSemExpurgoGlobal()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--minimo");
        await using var remoto = lab.Sessao();
        var sent = Assert.Single(await remoto.PastasAsync(default), p => p.Funcao == FuncaoPasta.Enviados);
        Assert.Equal("Sent", sent.Nome);
        var alvo = Assert.Single((await remoto.BuscarAsync("INBOX",
            new ConsultaRemota(MessageId: "parecer@laboratorio.invalid"), null, 50, default)).Itens);
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.ExcluirAsync(alvo.Chave, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.MoverAsync(alvo.Chave, "Trash", false, default));
        using var m = Mensagem("rascunho");
        var chave = await remoto.AnexarAsync("Drafts", m, true, default);
        Assert.NotNull(chave);
        var rascunho = await remoto.ResumoAsync(chave.Value, default);
        Assert.True(rascunho.Rascunho);
        Assert.Equal(m.MessageId, rascunho.MessageId);
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("EXPUNGE"));
    }

    [ComServidor]
    public async Task RevisoesDeRascunhoSemUidPlusNaoPerdemOCadastroNemExpurgamTerceiros()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--minimo");
        await using var remoto = lab.Sessao();
        var entrega = new Entrega(new(Path.Combine(lab.Raiz, "cofre")), _ => remoto);
        using var m = Mensagem("revisoes");
        Chave? anterior = null;
        for (int n = 1; n <= 4; n++)
        {
            m.Subject = $"Revisão {n}";
            var atual = await entrega.SalvarRascunhoAsync("0", m, anterior, n, default);
            Assert.NotEqual(anterior, atual);
            Assert.Equal(m.Subject, (await remoto.ResumoAsync(atual, default)).Assunto);
            anterior = atual;
        }
        await using var outra = lab.Sessao();
        var finais = await outra.BuscarAsync("Drafts", new(MessageId: m.MessageId), null, 10, default);
        Assert.Equal(4, finais.Itens.Count);
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("EXPUNGE"));
    }

    [Theory]
    [InlineData("Projetos/Equipe", "Projetos/Equipe")]
    [InlineData("Setor/Área & Sul", "Setor/&AME-rea &- Sul")]
    [InlineData("~peter/mail/台北/日本語", "~peter/mail/&U,BTFw-/&ZeVnLIqe-")]
    [InlineData("📌", "&2D3czA-")]
    public void BuscaRemotaPorMarcadorMantemNomeConformeModoDaSessao(string nome, string imap4rev1)
    {
        Assert.True(CorreioMailKit.ChaveValida(nome, gmail: true));
        Assert.Equal(imap4rev1, CorreioMailKit.MarcadorParaBusca(nome, utf8: false));
        Assert.Equal(nome, CorreioMailKit.MarcadorParaBusca(nome, utf8: true));
    }

    [ComServidor]
    public Task BuscaRemotaPorKeywordsImapComOrEPaginacaoPorConta() => ConferirPesquisaEtiquetasAsync(false);

    [ComServidor]
    public Task BuscaRemotaPorMarcadoresGmailComOrEPaginacaoPorConta() => ConferirPesquisaEtiquetasAsync(true);

    static async Task ConferirPesquisaEtiquetasAsync(bool gmail)
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(gmail ? "--gmail" : "");
        await using var ana = lab.Sessao();
        await using var bia = lab.Sessao(1);
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = prazo.Token;
        var deAna = (await ana.PaginaAsync("INBOX", null, 3, ct)).Itens;
        var deBia = Assert.Single((await bia.PaginaAsync("INBOX", null, 1, ct)).Itens);
        Assert.Equal(deAna[0].MessageId, deBia.MessageId);
        string norte = gmail ? "Setor/Área Norte" : "equipe-norte";
        string sul = gmail ? "Setor/Equipe & Sul" : "equipe-sul";
        await ana.AlterarAsync(deAna[0].Chave, new(Adicionar: [norte]), ct);
        await ana.AlterarAsync(deAna[1].Chave, new(Adicionar: [sul]), ct);
        await bia.AlterarAsync(deBia.Chave, new(Adicionar: [sul]), ct);
        var antes = await lab.EstatisticasAsync();
        var consulta = new ConsultaRemota { ChavesEtiquetas = [norte, sul] };
        var primeira = await ana.BuscarAsync("INBOX", consulta, null, 1, ct);
        Assert.Equal(2, primeira.Total);
        Assert.True(primeira.HaMais);
        Assert.Equal(deAna[0].Chave, Assert.Single(primeira.Itens).Chave);
        var segunda = await ana.BuscarAsync("INBOX", consulta, deAna[0].Chave.Uid, 1, ct);
        Assert.False(segunda.HaMais);
        Assert.Equal(deAna[1].Chave, Assert.Single(segunda.Itens).Chave);
        var unica = await ana.BuscarAsync("INBOX", consulta with { Assunto = "3210/2026" }, null, 20, ct);
        Assert.Equal(deAna[0].Chave, Assert.Single(unica.Itens).Chave);
        var apenasBia = await bia.BuscarAsync("INBOX", consulta, null, 20, ct);
        Assert.Equal(deBia.Chave, Assert.Single(apenasBia.Itens).Chave);
        var distinta = consulta with { ChavesEtiquetas = [norte] };
        Assert.Empty((await bia.BuscarAsync("INBOX", distinta, null, 20, ct)).Itens);
        var dezesseis = Enumerable.Range(1, 15).Select(n => "teste" + n).Append(sul).ToArray();
        var limite = await ana.BuscarAsync("INBOX", consulta with { ChavesEtiquetas = dezesseis }, null, 20, ct);
        Assert.Equal(deAna[1].Chave, Assert.Single(limite.Itens).Chave);
        if (!gmail)
        {
            var maiusculas = consulta with { ChavesEtiquetas = [norte.ToUpperInvariant(), norte] };
            Assert.Equal(deAna[0].Chave, Assert.Single((await ana.BuscarAsync("INBOX", maiusculas, null, 20, ct)).Itens).Chave);
        }

        var validas = await lab.EstatisticasAsync();
        Assert.Equal(gmail ? 6 : 7, validas["SEARCH"] - antes.GetValueOrDefault("SEARCH"));
        Assert.Equal(gmail ? 5 : 6, validas["envelopes"] - antes["envelopes"]);
        var vazia = await ana.BuscarAsync("INBOX", consulta with { ChavesEtiquetas = [] }, null, 20, ct);
        Assert.Empty(vazia.Itens);
        Assert.Equal(0, vazia.Total);
        Assert.False(vazia.HaMais);
        foreach (var invalida in new[] { "", "\\Trash", "Etq\nInválida", "Etq\uD83D", "\uDCCC", gmail ? "[Gmail]/Sent" : "com espaço" })
            await Assert.ThrowsAsync<ArgumentException>(() =>
                ana.BuscarAsync("INBOX", consulta with { ChavesEtiquetas = [sul, invalida] }, null, 20, ct));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            ana.BuscarAsync("INBOX", consulta with { ChavesEtiquetas = [.. dezesseis, norte] }, null, 20, ct));
        var apos = await lab.EstatisticasAsync();
        Assert.Equal(validas["SEARCH"], apos["SEARCH"]);
        Assert.Equal(validas["envelopes"], apos["envelopes"]);
        Assert.Equal(0, apos.GetValueOrDefault("corpos"));
        Assert.Equal(0, apos.GetValueOrDefault("incompativeis"));
    }

    [ComServidor]
    public async Task ResumoIdentificaAutoSubmittedSemPerderReferenciasNemBaixarCorpos()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        foreach (var (id, cabecalho, automatica) in new[]
        {
            ("robo", "auto-replied", true), ("gerada", "auto-generated", true),
            ("humana", "No", false), ("ausente", null, false)
        })
        {
            using var m = Mensagem(id);
            if (cabecalho != null) m.Headers.Add("Auto-Submitted", cabecalho);
            m.References.Add("raiz@laboratorio.invalid");
            var chave = (await remoto.AnexarAsync("INBOX", m, false, default))!.Value;
            var resumo = await remoto.ResumoAsync(chave, default);
            Assert.Equal(automatica, resumo.Automatica);
            Assert.Contains("raiz@laboratorio.invalid", resumo.Referencias);
        }
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("corpos"));
    }

    [ComServidor]
    public async Task GmailMantemAMarcaDaPastaSelecionadaNaBuscaPaginadaENaReleitura()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--gmail");
        await using var remoto = lab.Sessao();
        const string pasta = "Setor/PROCESSOS EQUIPE";
        await remoto.CriarPastaAsync(null, "Setor", default);
        await remoto.CriarPastaAsync("Setor", "PROCESSOS EQUIPE", default);
        using var a = Mensagem("antiga", "Processo 2345/2026");
        using var b = Mensagem("recente", "Processo 6789/2026");
        var antiga = (await remoto.AnexarAsync(pasta, a, false, default))!.Value;
        var recente = (await remoto.AnexarAsync(pasta, b, false, default))!.Value;
        // O APPEND no laboratório deixa X-GM-LABELS vazio, como o Gmail ao
        // selecionar a pasta que já representa a única etiqueta da mensagem.
        var consulta = new ConsultaRemota { ChavesEtiquetas = ["Outra", pasta] };
        var primeira = await remoto.BuscarAsync(pasta, consulta, null, 1, default);
        var item = Assert.Single(primeira.Itens);
        Assert.Equal(recente, item.Chave);
        Assert.Equal(pasta, Assert.Single(item.Etiquetas));
        Assert.True(primeira.HaMais);
        var segunda = await remoto.BuscarAsync(pasta, consulta, recente.Uid, 1, default);
        Assert.Equal(antiga, Assert.Single(segunda.Itens).Chave);
        Assert.False(segunda.HaMais);
        var filtrada = await remoto.BuscarAsync(pasta, consulta with { Assunto = "2345/2026" }, null, 2, default);
        Assert.Equal(antiga, Assert.Single(filtrada.Itens).Chave);
        var distinta = consulta with { ChavesEtiquetas = ["PROCESSOS EQUIPE", "Setor/processos equipe"] };
        Assert.Empty((await remoto.BuscarAsync(pasta, distinta, null, 2, default)).Itens);
        await Assert.ThrowsAsync<ArgumentException>(() => remoto.BuscarAsync(pasta,
            consulta with { ChavesEtiquetas = [pasta, "\\Trash"] }, null, 2, default));
        Assert.All((await remoto.PaginaAsync(pasta, null, 2, default)).Itens,
            m => Assert.Equal(pasta, Assert.Single(m.Etiquetas)));
        Assert.Equal(pasta, Assert.Single((await remoto.ResumoAsync(recente, default)).Etiquetas));
        var atualizadas = await remoto.AtualizarResumosAsync([antiga, recente], default);
        Assert.Equal(2, atualizadas.Count);
        Assert.All(atualizadas, m => Assert.Equal(pasta, Assert.Single(m.Etiquetas)));
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("corpos"));
    }

    [ComServidor]
    public async Task GmailNaoRemoveAMarcaDaPropriaPastaNemGravaParteDaAlteracao()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--gmail");
        await using var remoto = lab.Sessao();
        const string pasta = "Equipe";
        await remoto.CriarPastaAsync(null, pasta, default);
        using var m = Mensagem("propria");
        var chave = (await remoto.AnexarAsync(pasta, m, false, default))!.Value;
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.AlterarAsync(chave,
            new(Estrela: true, Adicionar: ["Outra"], Remover: [pasta]), default));
        var atual = await remoto.AlterarAsync(chave, new(Adicionar: [pasta]), default);
        Assert.False(atual.Estrela);
        Assert.Equal(pasta, Assert.Single(atual.Etiquetas));
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("STORE"));
        var alterada = await remoto.AlterarAsync(chave, new(Adicionar: ["Outra"]), default);
        Assert.Contains("Outra", alterada.Etiquetas);
        Assert.Equal(pasta, Assert.Single(alterada.Etiquetas, e => e == pasta));

        // Uma cópia com a etiqueta já explícita em X-GM-LABELS não pode duplicá-la.
        var origem = Assert.Single((await remoto.PaginaAsync("INBOX", null, 1, default)).Itens);
        await remoto.AlterarAsync(origem.Chave, new(Adicionar: [pasta]), default);
        var copia = (await remoto.MoverAsync(origem.Chave, pasta, true, default))!.Value;
        var confirmada = await remoto.ResumoAsync(copia, default);
        Assert.Equal(pasta, Assert.Single(confirmada.Etiquetas, e => e == pasta));
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.AlterarAsync(copia,
            new(Remover: [pasta]), default));
        Assert.DoesNotContain(pasta,
            (await remoto.AlterarAsync(origem.Chave, new(Remover: [pasta]), default)).Etiquetas);
    }

    [ComServidor]
    public async Task PastasEspeciaisDoGmailEPastasImapNaoViramEtiquetas()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--gmail");
        await using var gmail = lab.Sessao();
        foreach (var nome in new[] { "INBOX", "Sent", "Drafts" })
        {
            using var m = Mensagem("especial-" + nome);
            var chave = (await gmail.AnexarAsync(nome, m, false, default))!.Value;
            Assert.DoesNotContain(nome, (await gmail.ResumoAsync(chave, default)).Etiquetas);
        }
        await using var comum = await ServidorDeEnsaio.CriarAsync();
        await using var imap = comum.Sessao();
        await imap.CriarPastaAsync(null, "Equipe", default);
        using var normal = Mensagem("normal");
        var item = (await imap.AnexarAsync("Equipe", normal, false, default))!.Value;
        Assert.DoesNotContain("Equipe", (await imap.ResumoAsync(item, default)).Etiquetas);
        var consulta = new ConsultaRemota { ChavesEtiquetas = ["Equipe"] };
        Assert.Empty((await imap.BuscarAsync("Equipe", consulta, null, 1, default)).Itens);
    }

    [ComServidor]
    public async Task GmailSimuladoMantemMarcadoresESomenteUmaCopiaAutomatica()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--gmail");
        await using var remoto = lab.Sessao();
        await remoto.CriarPastaAsync(null, "Projetos", default);
        await remoto.CriarPastaAsync("Projetos", "Equipe", default);
        var pastas = await remoto.PastasAsync(default);
        Assert.All(pastas, p => Assert.True(p.Gmail));
        var opcoes = new Preferencias().ComMarcadores(remoto.Conta.Id, pastas);
        Assert.Contains(opcoes.Etiquetas, e => e.MarcadorGmail && e.Chave == "Projetos/Equipe");
        Assert.DoesNotContain(opcoes.Etiquetas, e => e.Chave is "INBOX" or "Sent" or "Drafts");
        Assert.Same(opcoes, opcoes.ComMarcadores(remoto.Conta.Id, pastas));
        var item = (await remoto.PaginaAsync("INBOX", null, 1, default)).Itens.Single();
        Assert.NotNull(item.GmailMessageId);
        Assert.NotNull(item.GmailThreadId);
        var conversa = await remoto.BuscarAsync("INBOX", new(GmailThreadId: item.GmailThreadId), null, 75, default);
        Assert.Single(conversa.Itens);
        await remoto.AlterarAsync(item.Chave, new(Adicionar: ["Equipe Norte", "Urgente"]), default);
        await using var outra = lab.Sessao();
        Assert.Contains("Equipe Norte", (await outra.ResumoAsync(item.Chave, default)).Etiquetas);
        await outra.AlterarAsync(item.Chave, new(Remover: ["Equipe Norte"]), default);
        Assert.Contains("Urgente", (await remoto.ResumoAsync(item.Chave, default)).Etiquetas);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            remoto.AlterarAsync(item.Chave, new(Remover: ["\\Trash"]), default));
        using var mensagem = Mensagem("gmail");
        var entrega = new Entrega(new(Path.Combine(lab.Raiz, "cofre")), _ => remoto);
        var resultado = await entrega.EnviarAsync(remoto.Conta.Id, mensagem, null, null, default);
        Assert.Equal(EstadoEnvio.Concluido, resultado.Estado);
        Assert.Single((await outra.BuscarAsync("Sent", new(MessageId: mensagem.MessageId), null, 5, default)).Itens);
        var contadores = await lab.EstatisticasAsync();
        Assert.Equal(1, contadores["submissoes"]);
        Assert.Equal(0, contadores.GetValueOrDefault("APPEND"));
    }

    [ComServidor]
    public async Task RascunhoEFalhaDeAppendAposSmtpSemSegundaSubmissao()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        var raiz = Path.Combine(lab.Raiz, "cofre");
        using var m = Mensagem("copiar");
        await using (var sessao = lab.Sessao())
        {
            var entrega = new Entrega(new(raiz), _ => sessao);
            var primeiro = await entrega.SalvarRascunhoAsync("0", m, null, 1, default);
            await lab.ControlarAsync("falhar-rascunho");
            await Assert.ThrowsAnyAsync<Exception>(() => entrega.SalvarRascunhoAsync("0", m, primeiro, 2, default));
            Assert.True((await sessao.ResumoAsync(primeiro, default)).Rascunho);
            m.Subject = "Última revisão";
            var final = await entrega.SalvarRascunhoAsync("0", m, primeiro, 3, default);
            Assert.NotEqual(primeiro, final);
            await lab.ControlarAsync("falhar-copia");
            var resultado = await entrega.EnviarAsync("0", m, final, null, default);
            Assert.Equal("Enviado. Cópia em Enviados pendente.", resultado.Mensagem);
            Assert.True((await sessao.ResumoAsync(final, default)).Rascunho);
        }
        await using var outra = lab.Sessao();
        var retomada = new Entrega(new(raiz), _ => outra);
        var pendencia = Assert.Single(await retomada.PendentesAsync("0", default));
        Assert.Equal(AceiteSmtp.Aceito, pendencia.Aceite);
        var estado = await retomada.ReconciliarAsync("0", m.MessageId!, true, default);
        Assert.Equal(EstadoEnvio.Concluido, estado.Estado);
        Assert.Empty(await retomada.PendentesAsync("0", default));
        await using var verificacao = lab.Sessao();
        Assert.Single((await verificacao.BuscarAsync("Sent", new(MessageId: m.MessageId), null, 10, default)).Itens);
        Assert.Empty((await verificacao.PaginaAsync("Drafts", null, 10, default)).Itens);
        await using var destino = lab.Sessao(1);
        var recebido = Assert.Single((await destino.BuscarAsync("INBOX", new(MessageId: m.MessageId), null, 10, default)).Itens);
        Assert.Equal("Última revisão", recebido.Assunto);
        Assert.DoesNotContain("Bcc:", (await destino.CorpoAsync(recebido.Chave, default)).Cabecalhos);
        var contadores = await lab.EstatisticasAsync();
        Assert.Equal(1, contadores["submissoes"]);
        Assert.Equal(0, contadores.GetValueOrDefault("ccoVisivel"));
    }

    [ComServidor]
    public async Task EnvelopeIncompletoEmEnviadosNaoAutorizaSubmissaoNemSegundaCopia()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var mensagem = Mensagem("ja-enviada");
        var entrega = new Entrega(new(Path.Combine(lab.Raiz, "cofre")), _ => remoto);
        var chave = await remoto.AnexarAsync("Sent", mensagem, false, default);
        Assert.NotNull(chave);
        await lab.ControlarAsync("omitir-envelope", pasta: "Sent");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            entrega.EnviarAsync("0", mensagem, null, null, default));
        await lab.ControlarAsync("omitir-envelope", pasta: "Sent");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            remoto.AnexarAsync("Sent", mensagem, false, default));
        Assert.Equal(chave, await remoto.ProcurarMessageIdAsync("Sent", mensagem.MessageId!, default));
        Assert.Equal(EstadoEnvio.AConfirmar, (await entrega.EnviarAsync("0", mensagem, null, null, default)).Estado);
        Assert.Empty(await entrega.PendentesAsync("0", default));
        var dados = await lab.EstatisticasAsync();
        Assert.Equal(0, dados.GetValueOrDefault("submissoes"));
        Assert.Equal(1, dados["APPEND"]);
    }

    [ComServidor]
    public async Task PaginaEBuscaNaoOmitemMensagemPorEnvelopeIncompleto()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        var esperadas = (await remoto.PaginaAsync("INBOX", null, 5, default)).Itens.Select(m => m.Chave).ToArray();
        await lab.ControlarAsync("omitir-envelope");
        var pagina = await remoto.PaginaAsync("INBOX", null, 5, default);
        Assert.Equal(esperadas, pagina.Itens.Select(m => m.Chave));
        await lab.ControlarAsync("omitir-envelope");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            remoto.BuscarAsync("INBOX", new(), null, 5, default));
        var busca = await remoto.BuscarAsync("INBOX", new(), null, 5, default);
        Assert.Equal(esperadas, busca.Itens.Select(m => m.Chave));
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("corpos"));
    }

    [ComServidor]
    public async Task SmtpRecusaTamanhoAceiteParcialEQuedaAposData()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var m = Mensagem("parcial");
        await using (var pequeno = lab.Sessao(limite: 20))
        {
            var excedeu = await pequeno.EnviarAsync(m, null, default);
            Assert.Equal(AceiteSmtp.Recusado, excedeu.Estado);
            Assert.Contains("limite", excedeu.Detalhe);
        }
        using var semAceite = Mensagem("recusa");
        semAceite.To.Clear();
        semAceite.Bcc.Clear();
        semAceite.To.Add(MailboxAddress.Parse("recusado@laboratorio.invalid"));
        var negado = await remoto.EnviarAsync(semAceite, null, default);
        Assert.Equal(AceiteSmtp.Recusado, negado.Estado);
        Assert.Equal("recusado@laboratorio.invalid", Assert.Single(negado.Recusados));
        m.To.Add(MailboxAddress.Parse("recusado@laboratorio.invalid"));
        var parcial = await remoto.EnviarAsync(m, null, default);
        Assert.Equal(AceiteSmtp.Parcial, parcial.Estado);
        Assert.Equal(2, parcial.Aceitos.Length);
        Assert.Equal("recusado@laboratorio.invalid", Assert.Single(parcial.Recusados));
        using var incerto = Mensagem("incerto", "INDEFINIDO");
        var entrega = new Entrega(new(Path.Combine(lab.Raiz, "cofre")), _ => remoto);
        Assert.Equal(EstadoEnvio.AConfirmar, (await entrega.EnviarAsync("0", incerto, null, null, default)).Estado);
        Assert.True(await entrega.BloquearReenvioAsync("0", incerto.MessageId!, default));
        Assert.Equal(EstadoEnvio.AConfirmar,
            (await entrega.ReconciliarAsync("0", incerto.MessageId!, true, default)).Estado);
        await using var destino = lab.Sessao(1);
        Assert.NotNull(await destino.ProcurarMessageIdAsync("INBOX", incerto.MessageId!, default));
        var contadores = await lab.EstatisticasAsync();
        Assert.Equal(2, contadores["submissoes"]);
        Assert.Equal(0, contadores.GetValueOrDefault("ccoVisivel"));
    }

    [ComServidor]
    public async Task AtualizaApenasUidsVisiveisSemConfundirFalhaComExclusao()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var principal = lab.Sessao();
        await using var outra = lab.Sessao();
        var caixa = (await principal.PaginaAsync("INBOX", null, 4, default)).Itens;
        var enviados = (await principal.PaginaAsync("Sent", null, 3, default)).Itens;
        var alvo = caixa[0].Chave;
        var removida = caixa[2].Chave;
        await outra.AlterarAsync(alvo, new(Estrela: true, Adicionar: ["resp-b"]), default);
        await outra.ExcluirAsync(removida, default);
        Chave[] chaves = [alvo, enviados[1].Chave, caixa[3].Chave, removida, enviados[0].Chave, alvo];
        var antes = await lab.EstatisticasAsync();
        var lote = await principal.AtualizarResumosAsync(chaves, default);
        var depois = await lab.EstatisticasAsync();
        Assert.Equal(chaves.Where(c => c != removida).Distinct(), lote.Select(i => i.Chave));
        Assert.True(lote[0].Estrela);
        Assert.Contains("resp-b", lote[0].Etiquetas);
        Assert.Equal(2, depois["FETCH"] - antes["FETCH"]);
        Assert.Equal(4, depois["envelopes"] - antes["envelopes"]);
        Assert.Equal(0, depois.GetValueOrDefault("corpos"));
        Assert.Empty(await principal.AtualizarResumosAsync([], default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            principal.AtualizarResumosAsync([alvo with { ContaId = "outra" }], default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            principal.AtualizarResumosAsync([alvo with { UidValidity = alvo.UidValidity + 1 }], default));
        await lab.ControlarAsync("cair", segundos: 3);
        await Assert.ThrowsAsync<IOException>(() => principal.AtualizarResumosAsync(chaves, default));
    }

    [ComServidor]
    public async Task IdleDistingueEtiquetaRemotaDeEdicaoLocalSemMudarUidNext()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--incremental");
        await using var principal = lab.Sessao();
        await using var outra = lab.Sessao();
        using var tempo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = tempo.Token;
        var alvo = (await principal.PaginaAsync("INBOX", null, 1, ct)).Itens.Single().Chave;
        var avisos = System.Threading.Channels.Channel.CreateUnbounded<AvisoCaixa>();
        var monitor = principal.MonitorarAsync(a => avisos.Writer.TryWrite(a), ct);
        var inicio = await avisos.Reader.ReadAsync(ct);
        while ((await lab.EstatisticasAsync()).GetValueOrDefault("IDLE") == 0)
            await Task.Delay(100, ct);
        await outra.AlterarAsync(alvo, new(Estrela: true, Adicionar: ["resp-a"]), ct);
        var mudanca = await avisos.Reader.ReadAsync(ct);
        Assert.True(mudanca.Online);
        Assert.Equal(inicio.ProximoUid, mudanca.ProximoUid);
        Assert.Equal(inicio.NaoLidas, mudanca.NaoLidas);
        Assert.True(mudanca.RevisaoRemota > inicio.RevisaoRemota);
        var resumo = Assert.Single(await principal.AtualizarResumosAsync([alvo], ct));
        Assert.Contains("resp-a", resumo.Etiquetas);
        Assert.True(resumo.Estrela);
        await principal.AlterarAsync(alvo, new(Estrela: false), ct);
        var local = await avisos.Reader.ReadAsync(ct);
        Assert.Equal(mudanca.RevisaoRemota, local.RevisaoRemota);
        await tempo.CancelAsync();
        await monitor.WaitAsync(TimeSpan.FromSeconds(6));
    }

    [ComServidor]
    public async Task IdleInterrompidoParaComandosERetomadoAposQueda()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var tempo = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var avisos = System.Threading.Channels.Channel.CreateUnbounded<AvisoCaixa>();
        var monitor = remoto.MonitorarAsync(a => avisos.Writer.TryWrite(a), tempo.Token);
        var inicio = await avisos.Reader.ReadAsync(tempo.Token);
        Assert.True(inicio.Online);
        Assert.Equal(2, inicio.NaoLidas);
        while ((await lab.EstatisticasAsync()).GetValueOrDefault("IDLE") == 0)
            await Task.Delay(100, tempo.Token);
        await lab.ControlarAsync("receber");
        var recepcao = await avisos.Reader.ReadAsync(tempo.Token);
        Assert.Equal(3, recepcao.NaoLidas);
        Assert.True(recepcao.ProximoUid > inicio.ProximoUid);
        Assert.True(recepcao.RevisaoRemota > inicio.RevisaoRemota);
        var operacoes = Enumerable.Range(0, 6).Select(i =>
            remoto.PaginaAsync(i % 2 == 0 ? "INBOX" : "Sent", null, 10, tempo.Token));
        foreach (var pagina in await Task.WhenAll(operacoes)) Assert.Equal(10, pagina.Itens.Count);
        await lab.ControlarAsync("cair", segundos: 2);
        AvisoCaixa aviso;
        do { aviso = await avisos.Reader.ReadAsync(tempo.Token); } while (aviso.Online);
        do { aviso = await avisos.Reader.ReadAsync(tempo.Token); } while (!aviso.Online);
        Assert.Equal(3, aviso.NaoLidas);
        Assert.True(aviso.RevisaoRemota > recepcao.RevisaoRemota);
        await remoto.DisposeAsync();
        await monitor.WaitAsync(TimeSpan.FromSeconds(6));
    }

    [ComServidor]
    public async Task EncerrarDurantePrimeiroAvisoOuEntradaNoIdleNaoVazaCancelamento()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        for (int i = 0; i < 12; i++)
        {
            await using var remoto = lab.Sessao();
            var primeiro = new TaskCompletionSource<AvisoCaixa>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool noAviso = i % 2 == 0;
            var monitor = remoto.MonitorarAsync(a =>
            {
                if (noAviso) _ = remoto.DisposeAsync().AsTask();
                primeiro.TrySetResult(a);
            }, prazo.Token);
            Assert.True((await primeiro.Task.WaitAsync(prazo.Token)).Online);
            if (i % 3 == 1) await Task.Delay(10, prazo.Token);
            await remoto.DisposeAsync().AsTask().WaitAsync(prazo.Token);
            await monitor.WaitAsync(prazo.Token);
            Assert.True(monitor.IsCompletedSuccessfully);
        }
    }

    [ComServidor]
    public async Task SincronizacaoIncrementalEConflitoDeModSeq()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--incremental");
        await using var inicial = lab.Sessao();
        await using var externa = lab.Sessao();
        var item = (await inicial.PaginaAsync("INBOX", null, 4, default)).Itens.First();
        Assert.NotNull(item.ModSeq);
        await inicial.PaginaAsync("Sent", null, 4, default);
        var modificado = await externa.AlterarAsync(item.Chave, new(Estrela: true, SeModSeq: item.ModSeq), default);
        Assert.True(modificado.ModSeq > item.ModSeq);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            inicial.AlterarAsync(item.Chave, new(Lida: true, SeModSeq: item.ModSeq), default));
        var atual = await inicial.ResumoAsync(item.Chave, default);
        Assert.False(atual.Lida);
        Assert.True(atual.Estrela);
        var atualizado = await inicial.AlterarAsync(item.Chave, new(Lida: true, SeModSeq: atual.ModSeq), default);
        Assert.True(atualizado.Estrela && atualizado.Lida);
        var estatisticas = await lab.EstatisticasAsync();
        Assert.Equal(0, estatisticas.GetValueOrDefault("incompativeis"));
    }

    [ComServidor]
    public async Task MiniaturaUsaPeekDaParteERecusaDozeMiBSemBuscarUmUnicoByteDoCorpo()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = prazo.Token;
        var itens = (await remoto.PaginaAsync("INBOX", null, 75, ct)).Itens;
        var parecer = itens.Single(m => m.MessageId == "parecer@laboratorio.invalid");
        var png = Assert.Single(parecer.Anexos, a => a.Tipo == "image/png");
        var grande = itens.Single(m => m.MessageId == "anexo@laboratorio.invalid");
        var anexo = Assert.Single(grande.Anexos);
        Assert.True(anexo.Bytes > ICorreioRemoto.LimiteMiniatura);
        // Deixar a pasta selecionada em escrita. Em EXAMINE, a ausência de \Seen não provaria PEEK.
        Assert.False((await remoto.AlterarAsync(grande.Chave, new(Lida: false), ct)).Lida);
        Assert.False((await remoto.ResumoAsync(parecer.Chave, ct)).Lida);
        var antes = await lab.EstatisticasAsync();
        using var destino = new MemoryStream();
        Assert.False(await remoto.ObterParaMiniaturaAsync(grande.Chave, anexo.Parte, destino, ct));
        Assert.Equal(0, destino.Length);
        var recusado = await lab.EstatisticasAsync();
        Assert.Equal(antes.GetValueOrDefault("corpos"), recusado.GetValueOrDefault("corpos"));
        Assert.Equal(antes.GetValueOrDefault("bytesCorpo"), recusado.GetValueOrDefault("bytesCorpo"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            remoto.ObterParaMiniaturaAsync(parecer.Chave, "2] BODY[]", destino, ct));
        Assert.True(await remoto.ObterParaMiniaturaAsync(parecer.Chave, png.Parte, destino, ct));
        var esperado = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        Assert.Equal(esperado, destino.ToArray());
        var recebido = await lab.EstatisticasAsync();
        Assert.Equal(1, recebido["corpos"] - recusado.GetValueOrDefault("corpos"));
        Assert.True(recebido["bytesCorpo"] - recusado.GetValueOrDefault("bytesCorpo") <= ICorreioRemoto.LimiteMiniatura);
        await using var outra = lab.Sessao();
        Assert.False((await outra.ResumoAsync(parecer.Chave, ct)).Lida);
        Assert.False((await outra.ResumoAsync(grande.Chave, ct)).Lida);
    }

    [ComServidor]
    public async Task AnexoDozeMiBEmBlocosCertificadoEInterrupcao()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var incorreto = lab.Sessao(certificado: new string('0', 64));
        await Assert.ThrowsAsync<InvalidOperationException>(() => incorreto.TestarAsync(default));
        await using var remoto = lab.Sessao();
        var item = Assert.Single((await remoto.BuscarAsync("INBOX", new(MessageId: "anexo@laboratorio.invalid"),
            null, 1, default)).Itens);
        var anexo = Assert.Single(item.Anexos);
        using var cancelar = new CancellationTokenSource();
        cancelar.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            remoto.SalvarAnexoAsync(item.Chave, anexo.Parte, Stream.Null, cancelar.Token));
        await using var destino = new FileStream(Path.Combine(lab.Raiz, "amostra.bin"), FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        await remoto.SalvarAnexoAsync(item.Chave, anexo.Parte, destino, default);
        Assert.Equal(12L * 1024 * 1024, destino.Length);
        destino.Position = 0;
        var bloco = new byte[65536];
        while (await destino.ReadAsync(bloco) is > 0) Assert.True(bloco.AsSpan().IndexOfAnyExcept((byte)0) < 0);
        Assert.True((await lab.EstatisticasAsync())["corpos"] > 48);
    }
}
