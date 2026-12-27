using MimeKit;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class RegressaoServidorTestes
{
    [ComServidor]
    public async Task PesquisaDeReferenciasRecuperaRamosSemOuCompostoSemPerderOsFiltros()
    {
        foreach (var modo in new[] { "sem-ou", "sem-grupo" })
        {
            await using var lab = await ServidorDeEnsaio.CriarAsync();
            await using var remoto = lab.Sessao();
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var ct = prazo.Token;
            await lab.ControlarAsync(modo);
            const string pasta = "Ramos";
            await remoto.CriarPastaAsync(null, pasta, ct);
            static string Id(int i) => $"serie{i}@laboratorio.invalid";
            for (int i = 1; i <= 9; i++)
            {
                using var m = new MimeMessage
                {
                    Subject = i == 4 ? "Outro" : "Parecer", MessageId = Id(i),
                    Date = DateTimeOffset.UtcNow.AddMinutes(i - 10),
                    Body = new TextPart("plain") { Text = $"Ramo {i}" }
                };
                m.From.Add(MailboxAddress.Parse("ana@laboratorio.invalid"));
                m.To.Add(MailboxAddress.Parse("bia@laboratorio.invalid"));
                if (i is > 1 and < 9)
                {
                    m.InReplyTo = Id(i - 1);
                    if (i <= 6)
                    {
                        m.References.Add(Id(1));
                        if (i > 2) m.References.Add(Id(i - 1));
                    }
                }
                await remoto.AnexarAsync(pasta, m, false, ct);
            }
            var alvo = (await remoto.PaginaAsync(pasta, null, 20, ct)).Itens.Single(m => m.MessageId == Id(1));
            var contagens = new List<int>();
            await foreach (var trecho in Buscador.EtapasHistoricoAsync(remoto, alvo, [new(pasta)], ct))
            {
                Assert.Empty(trecho.Avisos);
                Assert.DoesNotContain(trecho.Itens, m => m.MessageId == Id(9));
                contagens.Add(Assert.Single(Conversas.Agrupar(trecho.Itens, [])).Cartoes.Count);
            }
            Assert.Equal([6, 8], contagens);
            var filtro = new ConsultaRemota(Assunto: "Parecer", Referencias: [Id(1), Id(2), Id(3)]);
            var primeira = await remoto.BuscarAsync(pasta, filtro, null, 2, ct);
            Assert.True(primeira.HaMais);
            Assert.Equal(5, primeira.Total);
            Assert.Equal([Id(6), Id(5)], primeira.Itens.Select(m => m.MessageId));
            var segunda = await remoto.BuscarAsync(pasta, filtro, primeira.Itens.Last().Chave.Uid, 5, ct);
            Assert.False(segunda.HaMais);
            Assert.Equal([Id(3), Id(2), Id(1)], segunda.Itens.Select(m => m.MessageId));
            var dados = await lab.EstatisticasAsync();
            Assert.Equal(1, dados["recusasBusca"]);
            Assert.Equal(0, dados.GetValueOrDefault("corpos"));
        }
    }

    [ComServidor]
    public async Task PesquisaDeReferenciasNaoRepeteComandoSemPermissao()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await lab.ControlarAsync("sem-acesso-busca");
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.BuscarAsync(
            "INBOX", new(Referencias: ["teste@laboratorio.invalid"]), null, 20, prazo.Token));
        Assert.Equal(1, (await lab.EstatisticasAsync())["recusasBusca"]);
    }

    [ComServidor]
    public async Task ChegadasNaoAvancamSobreMensagemQueVeioSemEnvelope()
    {
        foreach (var modo in new[] { "", "--incremental" })
        {
            await using var lab = await ServidorDeEnsaio.CriarAsync(modo, quantidade: 160);
            await using var remoto = lab.Sessao();
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            foreach (var de in new uint[] { 159, 160 })
            {
                await lab.ControlarAsync("omitir-envelope");
                await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.ChegadasAsync(de, 161, prazo.Token));
                var completa = await remoto.ChegadasAsync(de, 161, prazo.Token);
                Assert.Equal(Enumerable.Range((int)de, 161 - (int)de).Select(i => (uint)i), completa.Itens.Select(m => m.Chave.Uid));
                Assert.Equal(161u, completa.ProximoUid);
            }
            var vazia = await remoto.ChegadasAsync(161, 15001, prazo.Token);
            Assert.Empty(vazia.Itens);
            Assert.Equal(15001u, vazia.ProximoUid);
        }
    }

    [ComServidor]
    public async Task HistoricoConfereTodosOsIdsEAtualizaSomenteResumosAindaNaoLidosNaExecucao()
    {
        foreach (var recusar in new[] { true, false })
        {
            await using var lab = await ServidorDeEnsaio.CriarAsync(quantidade: 160);
            await using var remoto = lab.Sessao();
            if (recusar) await lab.ControlarAsync("sem-prefixo");
            using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            var ct = prazo.Token;
            var pastas = await remoto.PastasAsync(ct);
            var alvo = (await remoto.PaginaAsync("INBOX", null, 75, ct)).Itens[1];
            var antes = await lab.EstatisticasAsync();
            await using var etapas = Buscador.EtapasHistoricoAsync(remoto, alvo, pastas, ct).GetAsyncEnumerator();
            Assert.True(await etapas.MoveNextAsync());
            Assert.True(etapas.Current.ConferindoHistorico);
            Assert.Equal(110, etapas.Current.Itens.Count);

            // Resposta nova sem References, apenas um In-Reply-To intermediário.
            using var nova = new MimeMessage
            {
                MessageId = "outra@laboratorio.invalid", InReplyTo = "conversa-18@laboratorio.invalid",
                Subject = "Novo assunto", Date = DateTimeOffset.UtcNow,
                Body = new TextPart("plain") { Text = "Exemplo fictício." }
            };
            nova.From.Add(MailboxAddress.Parse("ana@laboratorio.invalid"));
            nova.To.Add(MailboxAddress.Parse("bia@laboratorio.invalid"));
            await remoto.AnexarAsync("Sent", nova, false, ct);
            Assert.True(await etapas.MoveNextAsync());
            Assert.False(etapas.Current.Parcial);
            Assert.Equal(111, Assert.Single(Conversas.Agrupar(etapas.Current.Itens, [])).Cartoes.Count);
            Assert.Contains(etapas.Current.Itens, m => m.MessageId == nova.MessageId);
            Assert.False(await etapas.MoveNextAsync());
            var depois = await lab.EstatisticasAsync();
            Assert.Equal(111, depois["envelopes"] - antes["envelopes"]);
            Assert.Equal(0, depois.GetValueOrDefault("corpos"));
            Assert.Equal(recusar ? 1 : 0, depois.GetValueOrDefault("prefixosRecusados"));
        }
    }

    [ComServidor]
    public async Task HistoricoLimitaBytesDoComandoComUnicodeAspasEBarras()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(quantidade: 160);
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = prazo.Token;
        var origem = (await remoto.PaginaAsync("INBOX", null, 1, ct)).Itens[0];
        await lab.ControlarAsync("medir-busca");
        var alvo = origem with
        {
            Referencias = Enumerable.Range(0, 13)
                .Select(i => i + new string('甲', 170) + "\"\\@laboratorio.invalid")
                .Append(new string('甲', 920) + "@laboratorio.invalid").ToArray()
        };
        var historico = await Buscador.HistoricoAsync(remoto, alvo, [new("INBOX")], ct, true);
        Assert.False(historico.Parcial, string.Join(", ", historico.Avisos));
        Assert.Equal(origem.Chave, Assert.Single(historico.Itens).Chave);
        var dados = await lab.EstatisticasAsync();
        Assert.InRange(dados["maiorBusca"], 2000, 8192);
        Assert.True(dados["SEARCH"] >= 7);
        Assert.Equal(0, dados.GetValueOrDefault("corpos"));
    }

    [ComServidor]
    public async Task ChegadasSoBuscamNovosEnvelopesPorUidEmOrdemESaltamFaixaVazia()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(quantidade: 160);
        await using var remoto = lab.Sessao();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var uma = await remoto.ChegadasAsync(160, 161, cts.Token);
        Assert.Equal(160u, Assert.Single(uma.Itens).Chave.Uid);
        Assert.Equal(161u, uma.ProximoUid);
        var stats = await lab.EstatisticasAsync();
        Assert.Equal(1, stats["envelopes"]);
        Assert.Equal(0, stats.GetValueOrDefault("corpos"));

        var uids = new List<uint>();
        uint de = 3;
        while (de < 155)
        {
            var pagina = await remoto.ChegadasAsync(de, 155, cts.Token);
            Assert.Equal(uma.UidValidity, pagina.UidValidity);
            Assert.InRange(pagina.ProximoUid, de + 1, 155u);
            Assert.InRange(pagina.Itens.Count, 1, Buscador.PorPagina);
            uids.AddRange(pagina.Itens.Select(m => m.Chave.Uid));
            de = pagina.ProximoUid;
        }
        Assert.Equal(Enumerable.Range(3, 152).Select(n => (uint)n), uids);
        var ausentes = await remoto.ChegadasAsync(161, 15001, cts.Token);
        Assert.Empty(ausentes.Itens);
        Assert.Equal(15001u, ausentes.ProximoUid);
        stats = await lab.EstatisticasAsync();
        Assert.Equal(153, stats["envelopes"]);
        Assert.Equal(0, stats.GetValueOrDefault("corpos"));
    }

    [ComServidor]
    public async Task LeituraPorOutroClienteEntreStatusEIdleAtualizaContagemSemNovaMensagem()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--incremental");
        await using var remoto = lab.Sessao();
        await using var outra = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = prazo.Token;
        var alvo = (await outra.PaginaAsync("INBOX", null, 10, ct)).Itens.First(m => !m.Lida);
        using var liberar = new ManualResetEventSlim(false);
        var avisos = System.Threading.Channels.Channel.CreateUnbounded<AvisoCaixa>();
        var monitor = Task.Run(() => remoto.MonitorarAsync(aviso =>
        {
            avisos.Writer.TryWrite(aviso);
            liberar.Wait(ct);
        }, ct));
        try
        {
            var anterior = await avisos.Reader.ReadAsync(ct);
            await outra.AlterarAsync(alvo.Chave, new(Lida: true), ct);
            liberar.Set();
            var atual = await avisos.Reader.ReadAsync(ct).AsTask().WaitAsync(TimeSpan.FromSeconds(6));
            Assert.True(atual.Online);
            Assert.Equal(anterior.NaoLidas - 1, atual.NaoLidas);
            Assert.Equal(anterior.ProximoUid, atual.ProximoUid);
            Assert.True(atual.RevisaoRemota > anterior.RevisaoRemota);
        }
        finally
        {
            liberar.Set();
            await prazo.CancelAsync();
            await monitor;
        }
    }

    [ComServidor]
    public async Task EventoEntreStatusEIdleSemNovoEvento()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        using var liberado = new ManualResetEventSlim(false);
        var primeiro = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var segundo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var monitor = Task.Run(() => remoto.MonitorarAsync(aviso =>
        {
            if (aviso.ProximoUid == 65 && primeiro.TrySetResult())
                liberado.Wait(cts.Token);
            if (aviso.ProximoUid == 66) segundo.TrySetResult();
        }, cts.Token));
        try
        {
            await primeiro.Task.WaitAsync(cts.Token);
            await lab.ControlarAsync("receber");
            liberado.Set();
            await segundo.Task.WaitAsync(TimeSpan.FromSeconds(8));
        }
        finally
        {
            await cts.CancelAsync();
            liberado.Set();
            await monitor;
        }
    }

    [ComServidor]
    public Task VoltaSequencialATodasAsPastas() => VerificarMovimentacaoAsync("--incremental", "");

    [ComServidor]
    public Task VoltaComPrefixoPessoalEArvoresDelegadasSemMove() => VerificarMovimentacaoAsync("--espacos", "INBOX.");

    static async Task VerificarMovimentacaoAsync(string modo, string prefixo)
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(modo);
        await using var remoto = lab.Sessao();
        await using var outra = lab.Sessao();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = cts.Token;
        await remoto.CriarPastaAsync(null, "Revisão", ct);
        await remoto.RenomearPastaAsync(prefixo + "Revisão", null, "Projetos", ct);
        await remoto.CriarPastaAsync(prefixo + "Projetos", "Área Norte", ct);
        var todas = await remoto.PastasAsync(ct);
        Assert.All(todas, p => Assert.Equal(prefixo, p.PrefixoRaiz));
        Assert.Contains(todas, p => p.Nome == prefixo + "Projetos" + p.Delimitador + "Área Norte");
        Assert.Equal(prefixo + "Sent", Assert.Single(todas, p => p.Funcao == FuncaoPasta.Enviados).Nome);
        Assert.Equal(prefixo + "Drafts", Assert.Single(todas, p => p.Funcao == FuncaoPasta.Rascunhos).Nome);
        Assert.Equal(prefixo + "Trash", Assert.Single(todas, p => p.Funcao == FuncaoPasta.Lixeira).Nome);
        if (modo == "--espacos")
        {
            var alheias = todas.Where(p => p.Compartilhada).ToArray();
            Assert.Equal(8, alheias.Length);
            Assert.All(alheias, p => Assert.Equal(FuncaoPasta.Comum, p.Funcao));
            Assert.Contains(alheias, p => p.Nome == "Equipes.Projetos");
            Assert.Contains(alheias, p => p.Nome == "Coletivos.Decisoes");
            await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.RemoverPastaAsync("Equipes.Sent", ct));
        }
        var original = Assert.Single((await remoto.PaginaAsync("INBOX", null, 1, ct)).Itens);
        var op = new Operacoes(_ => remoto);
        foreach (var pasta in todas.Where(p => p.Selecionavel && p.Nome != "INBOX"))
        {
            var movida = await op.MoverAsync([original], pasta.Nome, false, ct);
            Assert.Empty(movida.Falhas);
            var atual = Assert.Single(movida.Confirmadas);
            Assert.Equal(pasta.Nome, atual.Chave.Pasta);
            Assert.Equal(original.Chave.ContaId, atual.Chave.ContaId);
            Assert.Equal(original.MessageId, (await outra.ResumoAsync(atual.Chave, ct)).MessageId);
            var desfeita = await op.DesfazerAsync(movida.Retornos, ct);
            Assert.Empty(desfeita.Falhas);
            var entrada = Assert.Single(desfeita.Confirmadas);
            Assert.Equal(original.MessageId, (await outra.ResumoAsync(entrada.Chave, ct)).MessageId);
            original = entrada;
        }
        Assert.Equal(64, (await outra.PaginaAsync("INBOX", null, 1, ct)).Total);
        if (modo == "--espacos")
        {
            var estatisticas = await lab.EstatisticasAsync();
            Assert.Equal(0, estatisticas.GetValueOrDefault("MOVE"));
            Assert.Equal(0, estatisticas.GetValueOrDefault("expurgoGeral"));
            Assert.Equal(2 * (todas.Count(p => p.Selecionavel) - 1), estatisticas["COPY"]);
            Assert.Equal(estatisticas["COPY"], estatisticas["EXPUNGE"]);
        }
    }

    [ComServidor]
    public async Task KeywordImapEmMaiusculasMantemResponsavelAplicadoHerdadoEPermiteDesfazer()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--espacos");
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = prazo.Token;
        var entrada = Assert.Single((await remoto.PaginaAsync("INBOX", null, 1, ct)).Itens);
        var tag = new Etiqueta(remoto.Conta.Id, "equipe-a", "Equipe de teste", "#157121", TipoEtiqueta.Responsavel, 3)
            { ImportadaImap = true };
        var pref = new Preferencias { Contas = [remoto.Conta], Etiquetas = [tag, tag with { ContaId = "outra" }] };
        var op = new Operacoes(_ => remoto);
        var gravacao = await op.AlterarAsync([entrada], new(Adicionar: [tag.Chave]), ct);
        var depois = Assert.Single(gravacao.Confirmadas);
        Assert.Contains("EQUIPE-A", depois.Etiquetas);
        Assert.DoesNotContain("equipe-a", depois.Etiquetas);
        var catalogo = pref.Catalogo(remoto.Conta.Id, [depois]).ToArray();
        Assert.Equal(tag, Assert.Single(catalogo, e => e.Tipo == TipoEtiqueta.Responsavel));
        Assert.DoesNotContain(catalogo, e => e.Chave == "EQUIPE-A");
        var resposta = entrada with { Chave = entrada.Chave with { Uid = 98 }, Etiquetas = [],
            MessageId = "resposta@laboratorio.invalid", EmRespostaA = entrada.MessageId, Data = entrada.Data.AddHours(1) };
        var cartoes = Assert.Single(Conversas.Agrupar([depois, resposta], pref.Etiquetas)).Cartoes;
        var analista = new EtiquetaAnalista(remoto.Conta.Id, "EQUIPE-A");
        Assert.Equal(tag.Chave, Assert.Single(EtiquetaAnalista.Configurar(pref, [analista], catalogo).AnalistasDosProcessos).Chave);
        Assert.All(cartoes, c =>
        {
            Assert.True(analista.Corresponde(c));
            Assert.True(new FiltroRapido("EQUIPE-A").Aceita(c));
            Assert.False(new EtiquetaAnalista("outra", tag.Chave).Corresponde(c));
            Assert.Equal(c.Mensagem.Chave != depois.Chave, Assert.Single(c.Marcas, m => m.Etiqueta == tag).Herdada);
        });
        var retorno = await op.DesfazerAsync(gravacao.Retornos, ct);
        var restaurada = Assert.Single(retorno.Confirmadas);
        Assert.DoesNotContain("EQUIPE-A", restaurada.Etiquetas);
        Assert.Contains("keyword-legada", restaurada.Etiquetas);
    }

    [ComServidor]
    public async Task MarcadoresGmailQueDiferemSomenteNaCaixaContinuamDistintos()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--gmail");
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = prazo.Token;
        var item = Assert.Single((await remoto.PaginaAsync("INBOX", null, 1, ct)).Itens);
        var a = new Etiqueta(remoto.Conta.Id, "Grupo/Projeto", "Projeto A", "#7722CC", TipoEtiqueta.Responsavel);
        var b = a with { Chave = "Grupo/PROJETO", Nome = "Projeto B" };
        var pref = new Preferencias { Contas = [remoto.Conta], Etiquetas = [a, b], ContasGmail = [remoto.Conta.Id] };
        var marcada = await remoto.AlterarAsync(item.Chave, new(Adicionar: [a.Chave, b.Chave]), ct);
        var op = new Operacoes(_ => remoto);
        var mudanca = await op.AlterarAsync([marcada], new(Remover: [a.Chave]), ct);
        var uma = Assert.Single(mudanca.Confirmadas);
        Assert.Contains(b.Chave, uma.Etiquetas);
        Assert.DoesNotContain(a.Chave, uma.Etiquetas);
        var catalogo = pref.Catalogo(remoto.Conta.Id, [uma]).ToArray();
        Assert.Contains(a, catalogo);
        Assert.Contains(b, catalogo);
        var cartao = Assert.Single(Conversas.Agrupar([uma], catalogo)).Ultima;
        Assert.False(new FiltroRapido(a.Chave).Aceita(cartao));
        Assert.True(new FiltroRapido(b.Chave).Aceita(cartao));
        Assert.False(new EtiquetaAnalista(a.ContaId, a.Chave).Corresponde(cartao));
        Assert.True(new EtiquetaAnalista(b.ContaId, b.Chave).Corresponde(cartao));
        var ambas = Assert.Single((await op.DesfazerAsync(mudanca.Retornos, ct)).Confirmadas);
        Assert.Contains(a.Chave, ambas.Etiquetas);
        Assert.Contains(b.Chave, ambas.Etiquetas);
    }

    [ComServidor]
    public async Task MensagemDistintaComMesmoIdNaoConfirmaEnvioPendente()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        await using var outra = lab.Sessao();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = cts.Token;
        var entrega = new Entrega(new(Path.Combine(lab.Raiz, "cofre")), _ => remoto);
        using var m = new MimeMessage { Subject = "Original", MessageId = "id-repetido@laboratorio.invalid", Date = DateTimeOffset.UtcNow,
            Body = new TextPart("plain") { Text = "conteúdo 1" } };
        m.From.Add(MailboxAddress.Parse("ana@laboratorio.invalid"));
        m.To.Add(MailboxAddress.Parse("bia@laboratorio.invalid"));
        var rascunho = await entrega.SalvarRascunhoAsync("0", m, null, 1, ct);
        await lab.ControlarAsync("falhar-copia");
        var resultado = await entrega.EnviarAsync("0", m, rascunho, null, ct);
        Assert.Equal(EstadoEnvio.CopiaPendente, resultado.Estado);
        m.Subject = "Outra mensagem";
        m.To.Clear();
        m.To.Add(MailboxAddress.Parse("outra@laboratorio.invalid"));
        await outra.AnexarAsync("Sent", m, false, ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => entrega.ReconciliarAsync("0", m.MessageId!, false, ct));
        Assert.Equal(m.MessageId, (await outra.ResumoAsync(rascunho, ct)).MessageId);
        Assert.Single(await entrega.PendentesAsync("0", ct));
    }

    [ComServidor]
    public async Task ConfirmaCopiaDoProvedorSemCcoEComNomesOrdemECabecalhosDeTransitoDiferentes()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        await using var outra = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = prazo.Token;
        var cofre = new CofreCorreio(Path.Combine(lab.Raiz, "cofre"));
        var entrega = new Entrega(cofre, _ => remoto);
        using var m = new MimeMessage { Subject = "Parecer técnico", MessageId = "transito@laboratorio.invalid",
            Date = DateTimeOffset.UtcNow, Body = new TextPart("plain") { Text = "conteúdo" } };
        m.From.Add(MailboxAddress.Parse("Ana <ana@laboratorio.invalid>"));
        m.To.Add(MailboxAddress.Parse("Bia <bia@laboratorio.invalid>"));
        m.To.Add(MailboxAddress.Parse("equipe@laboratorio.invalid"));
        m.Cc.Add(MailboxAddress.Parse("copia@laboratorio.invalid"));
        m.Bcc.Add(MailboxAddress.Parse("oculto@laboratorio.invalid"));
        await lab.ControlarAsync("falhar-copia");
        Assert.Equal(EstadoEnvio.CopiaPendente, (await entrega.EnviarAsync("0", m, null, null, ct)).Estado);
        m.Bcc.Clear();
        m.To.Clear();
        m.To.Add(MailboxAddress.Parse("Equipe <equipe@laboratorio.invalid>"));
        m.To.Add(MailboxAddress.Parse("bia@laboratorio.invalid"));
        m.From.Clear();
        m.From.Add(MailboxAddress.Parse("ana@laboratorio.invalid"));
        m.Headers.Add("Received", "by laboratorio.invalid");
        m.Date = m.Date.AddSeconds(10);
        await outra.AnexarAsync("Sent", m, false, ct);
        var retomada = new Entrega(cofre, _ => outra);
        var resultado = await retomada.ReconciliarAsync("0", m.MessageId!, false, ct);
        Assert.Equal(EstadoEnvio.Concluido, resultado.Estado);
        Assert.Empty(await retomada.PendentesAsync("0", ct));
        Assert.Equal(1, (await lab.EstatisticasAsync())["submissoes"]);
    }

    [Theory]
    [InlineData("autor")]
    [InlineData("assunto")]
    [InlineData("para")]
    [InlineData("cc")]
    [InlineData("rascunho")]
    public async Task RevisaoManualDeAceiteParcialRecusaSubstituicaoDeCopia(string campo)
    {
        using var pasta = new Temporarios();
        var cofre = new CofreCorreio(pasta.Pasta);
        var servidor = new ServidorEmMemoria { Aceite = AceiteSmtp.Parcial };
        servidor.Conta = servidor.Conta with { Identidades = [new("Outro", "outro@exemplo.invalid")] };
        var entrega = new Entrega(cofre, _ => servidor);
        using var m = new MimeMessage { Subject = "Assunto", MessageId = "revisao@exemplo.invalid", Date = DateTimeOffset.UtcNow,
            Body = new TextPart("plain") { Text = "texto" } };
        m.From.Add(MailboxAddress.Parse(servidor.Conta.Endereco));
        m.To.Add(MailboxAddress.Parse("bia@exemplo.invalid"));
        var rascunho = await entrega.SalvarRascunhoAsync("a", m, null, 1, default);
        Assert.Equal(EstadoEnvio.Parcial, (await entrega.EnviarAsync("a", m, rascunho, null, default)).Estado);
        var anterior = Assert.Single(await entrega.PendentesAsync("a", default));
        Assert.True(anterior.CopiaConfirmada);
        // Simular um diário anterior à introdução do resumo do envelope.
        await cofre.GravarAsync("envios/1/a", new[] { anterior with { ResumoEnvelope = null } });
        var chave = servidor.Itens.Keys.Single(k => k.Pasta == "Sent");
        var (original, texto) = servidor.Itens[chave];
        servidor.Itens[chave] = (campo switch
        {
            "autor" => original with { De = "outro@exemplo.invalid" },
            "assunto" => original with { Assunto = "Outra mensagem" },
            "para" => original with { Para = "alguem@exemplo.invalid" },
            "cc" => original with { Cc = "tambem@exemplo.invalid" },
            _ => original with { Rascunho = true }
        }, texto);
        await Assert.ThrowsAsync<InvalidOperationException>(() => entrega.ResolverAposRevisaoAsync("a", m.MessageId!, default));
        Assert.Single(await entrega.PendentesAsync("a", default));
        Assert.Contains(rascunho, servidor.Itens.Keys);
        servidor.Itens[chave] = (original, texto);
        await entrega.ResolverAposRevisaoAsync("a", m.MessageId!, default);
        Assert.Empty(await entrega.PendentesAsync("a", default));
        Assert.DoesNotContain(rascunho, servidor.Itens.Keys);
        Assert.Equal(1, servidor.Submissoes);
    }
}
