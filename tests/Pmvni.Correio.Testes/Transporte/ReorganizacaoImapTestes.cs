using MimeKit;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class ReorganizacaoImapTestes
{
    [ComServidor]
    public async Task AssinaturaCanceladaNaOutraSessaoDesapareceAoAtualizarSemReconectar()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--incremental");
        await using var principal = lab.Sessao();
        await using var outra = lab.Sessao();
        const string nome = "Equipe";
        await principal.CriarPastaAsync(null, nome, default);
        foreach (bool assinar in new[] { true, false, true })
        {
            await principal.AssinarAsync(nome, assinar, default);
            var pasta = Assert.Single(await outra.PastasAsync(default), p => p.Nome == nome);
            Assert.Equal(assinar, pasta.Assinada);
        }
    }

    [ComServidor]
    public async Task DescobreEtiquetasAnunciadasSemVarreduraMesmoComEntradaAbertaParaEscrita()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = prazo.Token;
        var origem = (await remoto.PaginaAsync("INBOX", null, 1, ct)).Itens.Single();
        await remoto.AlterarAsync(origem.Chave, new(Estrela: !origem.Estrela), ct);
        var antes = await lab.EstatisticasAsync();
        IMigracaoDePastas migracao = remoto;
        var chaves = await migracao.ChavesDaEntradaAsync(ct);
        Assert.Equal("keyword-legada", Assert.Single(chaves));
        var depois = await lab.EstatisticasAsync();
        Assert.Equal(antes.GetValueOrDefault("EXAMINE") + 1, depois["EXAMINE"]);
        foreach (string comando in new[] { "FETCH", "SEARCH", "SELECT", "EXPUNGE", "STORE", "corpos" })
            Assert.Equal(antes.GetValueOrDefault(comando), depois.GetValueOrDefault(comando));
        await using var gmail = await ServidorDeEnsaio.CriarAsync("--gmail");
        await using var outra = gmail.Sessao();
        Assert.Empty(await outra.ChavesDaEntradaAsync(ct));
    }

    [Theory]
    [InlineData("processo=20lu=C3=ADs", true)]
    [InlineData("Processos=20Ana", true)]
    [InlineData("Junk", false)]
    [InlineData("NONJUNK", false)]
    [InlineData("$Forwarded", false)]
    [InlineData(@"\Answered", false)]
    [InlineData("a b", false)]
    public void ApenasChavesDeUsuarioValidas(string chave, bool valida) =>
        Assert.Equal(valida, CorreioMailKit.ChaveDeUsuario(chave));

    static async Task<Chave> PrepararAsync(CorreioMailKit remoto, string pasta, CancellationToken ct)
    {
        await remoto.CriarPastaAsync(null, pasta, ct);
        await remoto.AssinarAsync(pasta, true, ct);
        using var mensagem = new MimeMessage
        {
            Subject = "Análise de laboratório",
            MessageId = "analista-" + pasta.Replace(' ', '-') + "@laboratorio.invalid",
            Date = DateTimeOffset.Now,
            Body = new TextPart("plain") { Text = "Mensagem fictícia." }
        };
        mensagem.From.Add(MailboxAddress.Parse("ana@laboratorio.invalid"));
        mensagem.To.Add(MailboxAddress.Parse("bia@laboratorio.invalid"));
        var origem = await remoto.AnexarAsync(pasta, mensagem, false, ct);
        Assert.NotNull(origem);
        await remoto.AlterarAsync(origem.Value, new(Lida: false, Estrela: true, Respondida: true,
            Adicionar: ["keyword-legada"]), ct);
        return origem.Value;
    }

    [ComServidor]
    public async Task PreservaResumoMarcasEConteudoRemotoAntesDeRemoverPastaConfirmada()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--incremental");
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = prazo.Token;
        IMigracaoDePastas migracao = remoto;
        var chave = await PrepararAsync(remoto, "Processos Ana", ct);
        var antes = await remoto.ResumoAsync(chave, ct);
        var destino = await migracao.MoverParaEntradaAsync(chave, "resp-ana", ct);
        Assert.Equal("INBOX", destino.Pasta);
        Assert.Equal(chave.ContaId, destino.ContaId);
        var depois = await remoto.ResumoAsync(destino, ct);
        Assert.Equal(antes.MessageId, depois.MessageId);
        Assert.Equal(antes.Bytes, depois.Bytes);
        Assert.False(depois.Lida);
        Assert.True(depois.Estrela);
        Assert.True(depois.Respondida);
        Assert.Contains("keyword-legada", depois.Etiquetas);
        Assert.Contains("resp-ana", depois.Etiquetas);
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.ResumoAsync(chave, ct));
        Assert.Contains(await remoto.PastasAsync(ct), p => p.Nome == chave.Pasta);
        await migracao.RemoverSeVaziaAsync(chave.Pasta, chave.UidValidity, ct);
        Assert.DoesNotContain(await remoto.PastasAsync(ct), p => p.Nome == chave.Pasta);
        var dados = await lab.EstatisticasAsync();
        Assert.Equal(1, dados["MOVE"]);
        Assert.Equal(1, dados["RENAME"]);
        Assert.Equal(1, dados["DELETE"]);
        Assert.Equal(1, dados["deleteTemporaria"]);
        Assert.Equal(0, dados.GetValueOrDefault("deleteInseguro"));
        Assert.Equal(0, dados.GetValueOrDefault("COPY"));
        Assert.Equal(0, dados.GetValueOrDefault("EXPUNGE"));
        Assert.Equal(0, dados.GetValueOrDefault("corpos"));
    }

    [ComServidor]
    public async Task RegistraPendenciaUmaVezDepoisDaEtiquetaEAntesDoMove()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = prazo.Token;
        var chave = await PrepararAsync(remoto, "Processos Ana", ct);
        IMigracaoDePastas migracao = remoto;
        int chamadas = 0;
        Task Registrar(CancellationToken _) { chamadas++; return Task.CompletedTask; }
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            migracao.MoverParaEntradaAsync(chave with { UidValidity = chave.UidValidity + 1 }, "resp", Registrar, ct));
        Assert.Equal(0, chamadas);
        await Assert.ThrowsAsync<IOException>(() =>
            migracao.MoverParaEntradaAsync(chave, "resp", _ => throw new IOException(), ct));
        Assert.Contains("resp", (await remoto.ResumoAsync(chave, ct)).Etiquetas);
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("MOVE"));
        Assert.Equal("INBOX", (await migracao.MoverParaEntradaAsync(chave, "resp", Registrar, ct)).Pasta);
        Assert.Equal(1, chamadas);
        Assert.Equal(1, (await lab.EstatisticasAsync())["MOVE"]);
    }

    [ComServidor]
    public async Task EntregaEntreStatusERenameRestauraNomeInscricaoEMensagemNoMesmoPai()
    {
        foreach (string modo in new[] { "", "--espacos" })
        {
            await using var lab = await ServidorDeEnsaio.CriarAsync(modo);
            await using var remoto = lab.Sessao();
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var ct = prazo.Token;
            var nome = modo == "" ? "Processos Ana" : "INBOX.Processos Ana";
            await remoto.CriarPastaAsync(null, "Processos Ana", ct);
            await remoto.AssinarAsync(nome, true, ct);
            var pagina = await remoto.PaginaAsync(nome, null, 1, ct);
            await lab.ControlarAsync("receber-no-rename", pasta: nome);
            var erro = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                remoto.RemoverSeVaziaAsync(nome, pagina.UidValidity, ct));
            Assert.Contains("restaurada", erro.Message);
            var pastas = await remoto.PastasAsync(ct);
            Assert.Contains(pastas, p => p.Nome == nome && p.Assinada);
            Assert.DoesNotContain(pastas, p => p.Nome.Contains("PMVNI-recuperar-"));
            var restaurada = await remoto.PaginaAsync(nome, null, 1, ct);
            Assert.Equal(pagina.UidValidity, restaurada.UidValidity);
            Assert.Equal("Entrega simultânea", Assert.Single(restaurada.Itens).Assunto);
            var dados = await lab.EstatisticasAsync();
            Assert.Equal(2, dados["RENAME"]);
            Assert.Equal(0, dados.GetValueOrDefault("DELETE"));
        }
    }

    [ComServidor]
    public async Task QuedaColisaoOuGeracaoInesperadaPreservaTemporariaEInformaCaminho()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = prazo.Token;
        int i = 0;
        foreach (var falha in new[] { "recriar-no-rename", "cair-apos-rename", "trocar-no-rename" })
        {
            string nome = "Processos Analista" + ++i;
            await remoto.CriarPastaAsync(null, nome, ct);
            await remoto.AssinarAsync(nome, true, ct);
            var pagina = await remoto.PaginaAsync(nome, null, 1, ct);
            await lab.ControlarAsync(falha, pasta: nome);
            var erro = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                remoto.RemoverSeVaziaAsync(nome, pagina.UidValidity, ct));
            var pastas = await remoto.PastasAsync(ct);
            var temp = Assert.Single(pastas, p => p.Nome.StartsWith($"PMVNI-recuperar-{nome}-", StringComparison.Ordinal));
            Assert.Contains(temp.Nome, erro.Message);
            if (falha == "recriar-no-rename")
                Assert.NotEqual(pagina.UidValidity, (await remoto.PaginaAsync(nome, null, 1, ct)).UidValidity);
            else Assert.DoesNotContain(pastas, p => p.Nome == nome);
            if (falha != "trocar-no-rename")
                Assert.Equal("Entrega simultânea", Assert.Single((await remoto.PaginaAsync(temp.Nome, null, 1, ct)).Itens).Assunto);
            var dados = await lab.EstatisticasAsync();
            Assert.Equal(i, dados["RENAME"]);
            Assert.Equal(0, dados.GetValueOrDefault("DELETE"));
        }
    }

    [ComServidor]
    public async Task FalhaAposMoveNaoAutorizaRepetirNemRemoverMesmoAposReconectar()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct = prazo.Token;
        int i = 0;
        foreach (var falha in new[] { "omitir-copyuid", "perder-etiquetas", "copiar-sem-mover", "cair-apos-move" })
        {
            var chave = await PrepararAsync(remoto, "Processos Analista" + ++i, ct);
            await lab.ControlarAsync(falha, pasta: chave.Pasta);
            var erro = await Record.ExceptionAsync(() => remoto.MoverParaEntradaAsync(chave, "resp", ct));
            Assert.True(erro is InvalidOperationException or IOException, falha);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                remoto.MoverParaEntradaAsync(chave, "resp", ct));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                remoto.RemoverSeVaziaAsync(chave.Pasta, chave.UidValidity, ct));
            Assert.Contains(await remoto.PastasAsync(ct), p => p.Nome == chave.Pasta);
            var dados = await lab.EstatisticasAsync();
            Assert.Equal(i, dados["MOVE"]);
            Assert.Equal(0, dados.GetValueOrDefault("DELETE"));
            Assert.Equal(0, dados.GetValueOrDefault("COPY"));
        }
    }

    [Theory]
    [InlineData(false, "Processos Ana", "id-1", "Ausente")]
    [InlineData(false, "Temporaria", "id-1", "Ausente")]
    [InlineData(true, "Outra", "id-2", "Ausente")]
    [InlineData(true, "Outra", "id-1", "Incerta")]
    [InlineData(true, "PROCESSOS ANA", "id-2", "Incerta")]
    [InlineData(true, "Temporaria", null, "Incerta")]
    [InlineData(true, "Temporaria", "id-2", "Incerta")]
    [InlineData(true, "TEMPORARIA", "id-1", "Incerta")]
    [InlineData(true, "Temporaria", "id-1", "Presente")]
    public void ConfereNomesEIdentidadeAposDelete(bool existe, string nome, string? id, string resultado)
    {
        var reserva = new CorreioMailKit.Reserva("Processos Ana", "Temporaria", "id-1");
        Assert.Equal(resultado, reserva.Conferir([(existe, nome, id)]).ToString());
        Assert.Equal(CorreioMailKit.SituacaoReserva.Incerta,
            reserva.Conferir([(true, "Temporaria", "id-1"), (true, "Processos Ana", "id-2")]));
    }

    [ComServidor]
    public async Task RevalidaEmStatusFinalEConfereRemocaoNoServidor()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = prazo.Token;
        int i = 0;
        foreach (var falha in new[] { "receber-no-status", "trocar-no-status", "ignorar-delete" })
        {
            string nome = "Processos Analista" + ++i;
            await remoto.CriarPastaAsync(null, nome, ct);
            await remoto.AssinarAsync(nome, true, ct);
            var pagina = await remoto.PaginaAsync(nome, null, 1, ct);
            await lab.ControlarAsync(falha, pasta: nome);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                remoto.RemoverSeVaziaAsync(nome, pagina.UidValidity, ct));
            Assert.Contains(await remoto.PastasAsync(ct), p => p.Nome == nome);
        }
        Assert.Equal(1, (await lab.EstatisticasAsync())["DELETE"]);
    }

    [ComServidor]
    public async Task RejeitaContaAlheiaGeracaoTrocadaFilhasNaoInscritasEPastasEspeciais()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = prazo.Token;
        var chave = await PrepararAsync(remoto, "Processo Ana", ct);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(async () =>
            await remoto.MoverParaEntradaAsync(chave with { ContaId = "1" }, "resp", ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            remoto.MoverParaEntradaAsync(chave with { UidValidity = chave.UidValidity + 1 }, "resp", ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            remoto.RemoverSeVaziaAsync(chave.Pasta, chave.UidValidity, ct));
        await remoto.CriarPastaAsync(chave.Pasta, "Documentos", ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.MoverParaEntradaAsync(chave, "resp", ct));
        await remoto.CriarPastaAsync(null, "Processo Bia", ct);
        foreach (string nome in new[] { "Bia", "Processos Ana", "Processos Carla" })
        {
            await remoto.CriarPastaAsync(null, nome, ct);
            await remoto.AssinarAsync(nome, true, ct);
        }
        remoto.Conta.Pastas[FuncaoPasta.Modelos] = "Processos Carla";
        foreach (string nome in new[] { "INBOX", "Sent", "Drafts", "Bia", "Processo Bia", "Processo Ana/Documentos",
            "Processos Ana", "Processos Carla" })
        {
            var pagina = await remoto.PaginaAsync(nome, null, 1, ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.RemoverSeVaziaAsync(nome, pagina.UidValidity, ct));
        }
        var dados = await lab.EstatisticasAsync();
        Assert.Equal(0, dados.GetValueOrDefault("MOVE"));
        Assert.Equal(0, dados.GetValueOrDefault("DELETE"));
        Assert.DoesNotContain("resp", (await remoto.ResumoAsync(chave, ct)).Etiquetas);
    }

    [ComServidor]
    public async Task RejeitaGmailEspacosDelegadosServidorSemMoveEEntradaRestrita()
    {
        foreach (string modo in new[] { "--gmail", "--espacos", "" })
        {
            await using var lab = await ServidorDeEnsaio.CriarAsync(modo);
            await using var remoto = lab.Sessao();
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var ct = prazo.Token;
            var nome = modo == "--espacos" ? "INBOX.Processos Ana" : "Processos Ana";
            await remoto.CriarPastaAsync(null, "Processos Ana", ct);
            await remoto.AssinarAsync(nome, true, ct);
            if (modo == "--espacos")
            {
                var externa = await remoto.PaginaAsync("Equipes.Projetos", null, 1, ct);
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    remoto.RemoverSeVaziaAsync("Equipes.Projetos", externa.UidValidity, ct));
            }
            if (modo == "") await lab.ControlarAsync("restringir");
            var fonte = (await remoto.PaginaAsync("INBOX", null, 1, ct)).Itens.Single().Chave;
            var chave = await remoto.MoverAsync(fonte, nome, true, ct);
            Assert.NotNull(chave);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                remoto.MoverParaEntradaAsync(chave.Value, "resp", ct));
            Assert.NotNull(await remoto.ResumoAsync(chave.Value, ct));
            var dados = await lab.EstatisticasAsync();
            Assert.Equal(1, dados["COPY"]);
            Assert.Equal(0, dados.GetValueOrDefault("MOVE"));
            Assert.Equal(0, dados.GetValueOrDefault("STORE"));
            Assert.Equal(0, dados.GetValueOrDefault("DELETE"));
        }
    }
}
