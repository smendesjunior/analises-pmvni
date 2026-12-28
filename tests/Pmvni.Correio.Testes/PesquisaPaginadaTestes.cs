namespace Pmvni.Correio.Testes;

public class PesquisaPaginadaTestes
{
    static readonly Pesquisa consulta = Pesquisa.Interpretar("projeto");
    static readonly TimeSpan prazo = TimeSpan.FromSeconds(1);
    static readonly TimeSpan guarda = TimeSpan.FromSeconds(10);

    static Resumo Mensagem(string pasta, uint uid = 1, string conta = "a") =>
        new(new(conta, pasta, 4, uid), "Projeto", "autor@teste.invalid", DateTimeOffset.UnixEpoch.AddMinutes(uid));

    [Theory]
    [InlineData("prazo")]
    [InlineData("adiado")]
    [InlineData("aguardando")]
    [InlineData("silenciada")]
    [InlineData("fixada")]
    public async Task EstadoLocalVazioNaoConsultaOServidor(string estado)
    {
        await using var servidor = new ServidorEmMemoria { ListarPastas = _ => throw new IOException() };
        var agora = DateTimeOffset.UtcNow;
        var opcoes = new Preferencias { Conversas = [new("expirada", Adiada: agora)] };
        var busca = Pesquisa.Interpretar("estado:" + estado).ComEstadosDe(opcoes, agora);
        var pagina = await Buscador.BuscarAsync([servidor], busca, null, default);
        Assert.False(pagina.Parcial);
        Assert.Empty(pagina.Itens);
        Assert.Empty(servidor.Consultas);
    }

    [Fact]
    public async Task AcompanharLeSomenteReferenciasDaContaEmLotesSemVarrerAEntrada()
    {
        await using var servidor = new ServidorEmMemoria { ListarPastas = _ => throw new IOException() };
        await using var outra = new ServidorEmMemoria { Conta = servidor.Conta with { Id = "b" }, ListarPastas = _ => throw new IOException() };
        var agora = DateTimeOffset.UtcNow;
        var itens = Enumerable.Range(1, 80).Select(i => Mensagem("INBOX", (uint)i)).ToArray();
        foreach (var m in itens) servidor.Itens[m.Chave] = (m, "");
        var opcoes = new Preferencias { Conversas = itens.Select(m =>
            new PreferenciaConversa(m.Chave.Uid.ToString(), Prazo: agora, Referencia: m.Chave)).ToArray() };
        var busca = Pesquisa.Interpretar("estado:prazo").ComEstadosDe(opcoes, agora);
        var inicio = await Buscador.BuscarAsync([servidor, outra], busca, null, default);
        Assert.Equal(Buscador.PorPagina, inicio.Itens.Count);
        Assert.Empty(inicio.Avisos);
        var fim = await Buscador.BuscarAsync([servidor, outra], busca, null, default, inicio.Proximas);
        Assert.False(fim.Parcial);
        Assert.Equal(80, inicio.Itens.Concat(fim.Itens).Distinct().Count());
        Assert.Empty(servidor.Consultas);
        Assert.Empty(outra.Consultas);
    }

    static PreferenciaConversa Acompanhada(Resumo envio) =>
        new(envio.Chave.Uid.ToString(), Referencia: envio.Chave)
        {
            EnvioAutomatico = envio.Data, PrazoAutomatico = envio.Data.AddDays(7)
        };

    [Theory]
    [InlineData("prazo")]
    [InlineData("aguardando")]
    public async Task AcompanhamentosComecamPelosMaisAntigosEAvancamAteOUltimoEnvio(string estado)
    {
        await using var servidor = new ServidorEmMemoria { ListarPastas = _ => throw new IOException() };
        var itens = Enumerable.Range(1, 153).Select(i => Mensagem("Sent", (uint)i)).ToArray();
        foreach (var m in itens) servidor.Itens[m.Chave] = (m, "");
        var opcoes = new Preferencias { Conversas = itens.Reverse().Select(Acompanhada).ToArray() };
        var busca = Pesquisa.Interpretar("estado:" + estado).ComEstadosDe(opcoes, DateTimeOffset.UtcNow);
        var lotes = await Buscador.EtapasPesquisaAsync([servidor], busca, null, null, default).ToListAsync();
        Assert.Equal([75, 75, 3], lotes.Select(l => l.Itens.Count));
        Assert.Equal(itens.Take(75), lotes[0].Itens);
        Assert.Equal(itens, lotes.SelectMany(l => l.Itens));
        Assert.Equal([true, true, false], lotes.Select(l => l.ProximaEtapaAutomatica));
        Assert.False(lotes[^1].Parcial);
        Assert.Empty(servidor.Consultas);
    }

    [Fact]
    public async Task AcompanhamentosDeOutraContaChegamEnquantoALentaEsperaEAListaRetomaSemRepetir()
    {
        using var parar = new CancellationTokenSource();
        var pendente = new TaskCompletionSource<IReadOnlyList<PastaRemota>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var movida = Mensagem("Arquivo", 99) with { GmailThreadId = 37 };
        await using var lenta = new ServidorEmMemoria
        {
            ListarPastas = _ => pendente.Task,
            Consultar = (_, busca, _, _) => busca.GmailThreadId == 37 ? new([movida], false, 4) : throw new IOException()
        };
        await using var rapida = new ServidorEmMemoria { Conta = lenta.Conta with { Id = "b" } };
        var itens = Enumerable.Range(1, 76).Select(i => Mensagem("Sent", (uint)i, "b")).ToArray();
        foreach (var m in itens) rapida.Itens[m.Chave] = (m, "");
        var opcoes = new Preferencias { Conversas = [Acompanhada(Mensagem("Sent")) with { GmailThreadId = 37 },
            .. itens.Select(Acompanhada)] };
        var busca = Pesquisa.Interpretar("estado:prazo").ComEstadosDe(opcoes, DateTimeOffset.UtcNow);
        await using var lotes = Buscador.EtapasPesquisaAsync([lenta, rapida], busca, null, null, parar.Token)
            .GetAsyncEnumerator();
        try
        {
            Assert.True(await lotes.MoveNextAsync().AsTask().WaitAsync(prazo));
            Assert.Equal(itens.Take(75), lotes.Current.Itens);
            var posicao = lotes.Current.Proximas;
            parar.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lotes.MoveNextAsync().AsTask());
            pendente.SetResult([new("Arquivo")]);
            var fim = await Buscador.EtapasPesquisaAsync([lenta, rapida], busca, null, posicao, default).ToListAsync();
            Assert.Equal([itens[^1], movida], fim.SelectMany(l => l.Itens).OrderBy(m => m.Data));
            Assert.False(fim[^1].Parcial);
        }
        finally
        {
            parar.Cancel();
            pendente.TrySetResult([]);
        }
    }

    [Fact]
    public async Task FalhaNaLocalizacaoDaMovidaPreservaRetomadaESegueComProximoLoteDireto()
    {
        var listagens = 0;
        var movida = Mensagem("Arquivo", 77) with { GmailThreadId = 42 };
        await using var servidor = new ServidorEmMemoria
        {
            ListarPastas = _ => ++listagens == 1 ? throw new IOException() :
                Task.FromResult<IReadOnlyList<PastaRemota>>([new("Arquivo")]),
            Consultar = (_, busca, _, _) => busca.GmailThreadId == 42 ? new([movida], false, 4) : throw new IOException()
        };
        var itens = Enumerable.Range(2, 75).Select(i => Mensagem("Sent", (uint)i)).ToArray();
        foreach (var m in itens) servidor.Itens[m.Chave] = (m, "");
        var opcoes = new Preferencias { Conversas = [Acompanhada(Mensagem("Sent")) with { GmailThreadId = 42 },
            .. itens.Select(Acompanhada)] };
        var busca = Pesquisa.Interpretar("estado:aguardando").ComEstadosDe(opcoes, DateTimeOffset.UtcNow);
        var lotes = await Buscador.EtapasPesquisaAsync([servidor], busca, null, null, default).ToListAsync();
        Assert.Equal(itens, lotes.SelectMany(l => l.Itens));
        Assert.Single(lotes.SelectMany(l => l.Avisos));
        Assert.Single(lotes[^1].Proximas);
        Assert.False(lotes[^1].ProximaEtapaAutomatica);
        Assert.Equal(1, listagens);
        var fim = await Buscador.EtapasPesquisaAsync([servidor], busca, null, lotes[^1].Proximas, default).ToListAsync();
        Assert.Equal(movida, Assert.Single(fim.SelectMany(l => l.Itens)));
        Assert.False(fim[^1].Parcial);
    }

    [Fact]
    public async Task ConexaoInterrompidaNaoReiniciaOLoteEmLoopNemDescartaAsReferencias()
    {
        int chamadas = 0;
        var m = Mensagem("Sent");
        await using var servidor = new ServidorEmMemoria
        {
            Atualizacao = _ => ++chamadas == 1 ? throw new IOException() : [m]
        };
        var busca = Pesquisa.Interpretar("estado:prazo").ComEstadosDe(
            new Preferencias { Conversas = [Acompanhada(m)] }, DateTimeOffset.UtcNow);
        var falha = Assert.Single(await Buscador.EtapasPesquisaAsync([servidor], busca, null, null, default).ToListAsync());
        Assert.Single(falha.Avisos);
        Assert.Single(falha.Proximas);
        Assert.False(falha.ProximaEtapaAutomatica);
        Assert.Equal(1, chamadas);
        var fim = Assert.Single(await Buscador.EtapasPesquisaAsync([servidor], busca, null, falha.Proximas, default).ToListAsync());
        Assert.Equal(m, Assert.Single(fim.Itens));
        Assert.False(fim.Parcial);
    }

    [Fact]
    public async Task FiltroDeRemetenteNoAcompanhamentoPassaPeloServidor()
    {
        var opcoes = new Preferencias { Conversas = [Acompanhada(Mensagem("Sent"))] };
        var busca = Pesquisa.Interpretar("estado:aguardando de:ana").ComEstadosDe(opcoes, DateTimeOffset.UtcNow);
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (_, _, _, _) => new([], false, 4)
        };
        var lote = Assert.Single(await Buscador.EtapasPesquisaAsync([servidor], busca, null, null, default).ToListAsync());
        Assert.False(lote.Parcial);
        Assert.NotEmpty(servidor.Consultas);
        Assert.All(servidor.Consultas, q => Assert.Equal("ana", q.De));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReencontraMensagemMovidaPelosVinculosOuThreadSemBuscaVazia(bool gmail)
    {
        var atual = Mensagem("Sent") with { MessageId = "id@teste.invalid", GmailThreadId = gmail ? 123UL : null };
        var anterior = atual with { Chave = new("a", "INBOX", 4, 72) };
        var conversa = Assert.Single(Conversas.Agrupar([anterior], []));
        var opcoes = new Preferencias().Alterar(conversa, p => p with { Aguardando = true });
        var busca = Pesquisa.Interpretar("estado:aguardando").ComEstadosDe(opcoes, DateTimeOffset.UtcNow);
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (pasta, _, _, _) => new(pasta == "Sent" ? [atual] : [], false, 4)
        };
        var pagina = await Buscador.BuscarAsync([servidor], busca, null, default);
        Assert.False(pagina.Parcial);
        Assert.Equal(atual, Assert.Single(pagina.Itens));
        Assert.All(servidor.Consultas, c =>
        {
            if (gmail) Assert.Equal(123UL, c.GmailThreadId);
            else Assert.Equal(atual.MessageId, Assert.Single(c.Referencias ?? []));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RetomaListagemDeMovidasSemPerderPaginacaoDeOutraConversa(bool listarPrimeiro)
    {
        await using var servidor = new ServidorEmMemoria { Consultar = (_, _, _, _) => new([], false, 4) };
        var listar = new CursorPesquisa("a", "", null, null) { Conversa = new(GmailThreadId: 1) };
        var pagina = new CursorPesquisa("a", "Sent", 4, 20) { Conversa = new(GmailThreadId: 2) };
        var resultado = await Buscador.BuscarAsync([servidor], Pesquisa.Interpretar("estado:prazo"), null, default,
            listarPrimeiro ? [listar, pagina] : [pagina, listar]);
        Assert.False(resultado.Parcial);
        Assert.Equal(3, servidor.Consultas.Count(c => c.GmailThreadId == 1));
        Assert.Single(servidor.Consultas, c => c.GmailThreadId == 2);
    }

    [Fact]
    public async Task EstadoComFiltrosNaoIgnoraCriteriosDoServidor()
    {
        var opcoes = new Preferencias { Conversas = [new("p", Fixada: true, Referencia: Mensagem("INBOX").Chave)] };
        var busca = Pesquisa.Interpretar("estado:fixada de:ana").ComEstadosDe(opcoes, DateTimeOffset.UtcNow);
        await using var servidor = new ServidorEmMemoria { Consultar = (_, _, _, _) => new([], false, 4) };
        var pagina = await Buscador.BuscarAsync([servidor], busca, "INBOX", default);
        Assert.Empty(pagina.Itens);
        Assert.Equal("ana", Assert.Single(servidor.Consultas).De);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task PastaRecriadaEntreListagemEPesquisaNaoMisturaMensagensNemContinua(int validade)
    {
        await using var servidor = new ServidorEmMemoria
        {
            ListarPastas = _ => Task.FromResult<IReadOnlyList<PastaRemota>>(
                [new("INBOX", UidValidity: validade == 0 ? null : 4u), new("Sent", UidValidity: 4)]),
            Consultar = (nome, _, _, _) => nome == "INBOX"
                ? new([Mensagem(nome) with { Chave = new("a", nome, (uint)validade, 1) }], true, (uint)validade)
                : new([Mensagem(nome)], false, 4)
        };
        var pagina = await Buscador.BuscarAsync([servidor], consulta, null, default);
        Assert.Equal("Sent", Assert.Single(pagina.Itens).Chave.Pasta);
        Assert.Contains("INBOX", Assert.Single(pagina.Avisos));
        Assert.Empty(pagina.Proximas);
    }

    [Fact]
    public async Task MuitasPastasVaziasNaoBloqueiamAPrimeiraEtapaNemPerdemAUnicaOcorrencia()
    {
        var pastas = Enumerable.Range(1, 90).Select(i => new PastaRemota($"Arquivo/{i}")).ToList();
        pastas.AddRange([new("Sent", FuncaoPasta.Enviados), new("INBOX", FuncaoPasta.Entrada),
            new("Arquivo", Selecionavel: false), new("Arquivo/1")]);
        var chamadas = new List<string>();
        int listagens = 0;
        await using var servidor = new ServidorEmMemoria
        {
            ListarPastas = _ => { listagens++; return Task.FromResult<IReadOnlyList<PastaRemota>>(pastas); },
            Consultar = (nome, _, _, _) =>
            {
                chamadas.Add(nome);
                return new(nome == "Arquivo/90" ? [Mensagem(nome)] : [], false, 4);
            }
        };
        var pagina = await Buscador.BuscarAsync([servidor], consulta, null, default);
        Assert.Empty(pagina.Itens);
        Assert.True(pagina.Parcial);
        Assert.Empty(pagina.Avisos);
        Assert.Equal(["INBOX", "Sent", "Arquivo/1", "Arquivo/2"], chamadas);
        while (pagina.Proximas.Count > 0)
        {
            int antes = chamadas.Count;
            pagina = await Buscador.BuscarAsync([servidor], consulta, null, default, pagina.Proximas);
            Assert.InRange(chamadas.Count - antes, 1, 4);
            Assert.InRange(chamadas.Count, 1, 92);
        }
        Assert.False(pagina.Parcial);
        Assert.Equal("Arquivo/90", Assert.Single(pagina.Itens).Chave.Pasta);
        Assert.Equal(92, chamadas.Distinct().Count());
        Assert.Equal(1, listagens);
        Assert.All(servidor.Consultas, c => Assert.Equal("projeto", c.Texto));
    }

    [Fact]
    public async Task ContasNovasTemPrioridadeSemDuplicarUmaSessaoNemAvancarUidDeOutraConta()
    {
        var servidores = Enumerable.Range(1, 7).Select(i =>
        {
            var id = $"conta{i}";
            var s = new ServidorEmMemoria
            {
                Consultar = (nome, _, antes, _) => antes == null
                    ? new([Mensagem(nome, 2, id)], true, 4) : new([Mensagem(nome, 1, id)], false, 4)
            };
            s.Conta = s.Conta with { Id = id };
            return s;
        }).ToArray();
        var sessoes = servidores.Append(servidores[0]).ToArray();
        var primeira = await Buscador.BuscarAsync(sessoes, consulta, "INBOX", default);
        Assert.Equal(["conta1", "conta2", "conta3"], primeira.Itens.Select(m => m.Chave.ContaId));
        Assert.All(servidores.Skip(3), s => Assert.Empty(s.Consultas));
        var segunda = await Buscador.BuscarAsync(sessoes, consulta, "INBOX", default, primeira.Proximas);
        Assert.Equal(["conta4", "conta5", "conta6"], segunda.Itens.Select(m => m.Chave.ContaId));
        Assert.All(servidores.Take(6), s => Assert.Single(s.Consultas));
        var chaves = primeira.Itens.Concat(segunda.Itens).Select(m => m.Chave).ToList();
        var pagina = segunda;
        while (pagina.Proximas.Count > 0)
        {
            pagina = await Buscador.BuscarAsync(sessoes, consulta, "INBOX", default, pagina.Proximas);
            Assert.InRange(pagina.Itens.Count, 1, 3);
            chaves.AddRange(pagina.Itens.Select(m => m.Chave));
            Assert.True(chaves.Count <= 14);
        }
        Assert.Equal(14, chaves.Distinct().Count());
        Assert.All(servidores, s => Assert.Equal(2, s.Consultas.Count));
    }

    [Fact]
    public async Task LimiteDeResumosReparteAPaginaSemSaltarMensagensOuRepetirPastasConcluidas()
    {
        await using var servidor = new ServidorEmMemoria();
        foreach (var pasta in new[] { "INBOX", "Sent", "Drafts" })
            for (uint uid = 1; uid <= (pasta == "Sent" ? 12 : 160); uid++)
            {
                var item = Mensagem(pasta, uid);
                servidor.Itens.Add(item.Chave, (item, ""));
            }
        var simples = new Pesquisa(new());
        var pagina = await Buscador.BuscarAsync([servidor], simples, null, default);
        Assert.Equal(150, pagina.Itens.Count);
        Assert.Equal(63, pagina.Itens.Count(m => m.Chave.Pasta == "Drafts"));
        Assert.DoesNotContain(pagina.Proximas, c => c.Pasta == "Sent");
        var chaves = pagina.Itens.Select(m => m.Chave).ToList();
        while (pagina.Proximas.Count > 0)
        {
            pagina = await Buscador.BuscarAsync([servidor], simples, null, default, pagina.Proximas);
            Assert.InRange(pagina.Itens.Count, 1, 150);
            chaves.AddRange(pagina.Itens.Select(m => m.Chave));
            Assert.True(chaves.Count <= servidor.Itens.Count);
        }
        Assert.Equal(servidor.Itens.Count, chaves.Distinct().Count());
    }

    [Fact]
    public async Task PrazoPreservaPrimeiroResultadoERetomaPastaLentaDepoisDasNaoVisitadas()
    {
        var lenta = new TaskCompletionSource<PaginaRemota>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ordem = new List<string>();
        CancellationToken recebido = default;
        await using var servidor = new ServidorEmMemoria
        {
            ConsultarComToken = (nome, _, _, _, ct) =>
            {
                ordem.Add(nome);
                if (nome == "Sent" && ordem.Count == 2)
                {
                    recebido = ct;
                    return lenta.Task; // Simula um comando que ainda não devolveu a conexão.
                }
                return Task.FromResult(new PaginaRemota([Mensagem(nome)], false, 4));
            }
        };
        var inicio = await Buscador.BuscarPaginaAsync([servidor], consulta, null, default, null, prazo).WaitAsync(guarda);
        Assert.True(recebido.IsCancellationRequested);
        Assert.Equal("INBOX", Assert.Single(inicio.Itens).Chave.Pasta);
        Assert.Equal(["Drafts", "Sent"], inicio.Proximas.Select(c => c.Pasta));
        Assert.Single(inicio.Avisos);
        lenta.SetResult(new([Mensagem("Sent", 77)], false, 4));
        Assert.Single(inicio.Itens);
        var fim = await Buscador.BuscarAsync([servidor], consulta, null, default, inicio.Proximas);
        Assert.False(fim.Parcial);
        Assert.Equal(["INBOX", "Sent", "Drafts", "Sent"], ordem);
        Assert.Equal(2, fim.Itens.Count);
        Assert.All(fim.Itens, m => Assert.Equal(1u, m.Chave.Uid));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ListagemPendenteNaoInterfereNaContaRapidaNemSomeDaContinuacao(bool expirar)
    {
        int listagens = 0;
        var pendente = new TaskCompletionSource<IReadOnlyList<PastaRemota>>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var lenta = new ServidorEmMemoria
        {
            ListarPastas = _ => ++listagens > 1 ? Task.FromResult<IReadOnlyList<PastaRemota>>([new("Arquivo")])
                : expirar ? pendente.Task : throw new IOException(),
            Consultar = (nome, _, _, _) => new([Mensagem(nome)], false, 4)
        };
        await using var rapida = new ServidorEmMemoria
        {
            Conta = lenta.Conta with { Id = "b" },
            Consultar = (nome, _, _, _) => new([Mensagem(nome, 1, "b")], false, 4)
        };
        var inicio = await Buscador.BuscarPaginaAsync([lenta, rapida], consulta, null, default, null, prazo).WaitAsync(guarda);
        Assert.Equal(3, inicio.Itens.Count);
        Assert.Single(inicio.Avisos);
        Assert.Equal(new CursorPesquisa("a", "", null, null), Assert.Single(inicio.Proximas));
        if (expirar) pendente.SetException(new IOException());
        var fim = await Buscador.BuscarAsync([lenta, rapida], consulta, null, default, inicio.Proximas);
        Assert.False(fim.Parcial);
        Assert.Equal("Arquivo", Assert.Single(fim.Itens).Chave.Pasta);
        Assert.Equal(3, rapida.Consultas.Count);
        Assert.Equal(2, listagens);
    }

    [Fact]
    public async Task CancelarPeloUsuarioNaoDevolveUmaPaginaAntigaMesmoSeOTransporteDemorar()
    {
        using var cancelamento = new CancellationTokenSource();
        var pendente = new TaskCompletionSource<PaginaRemota>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entrou = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var servidor = new ServidorEmMemoria
        {
            ConsultarComToken = (_, _, _, _, token) => { entrou.SetResult(token); return pendente.Task; }
        };
        var busca = Buscador.BuscarAsync([servidor], consulta, null, cancelamento.Token);
        var recebido = await entrou.Task.WaitAsync(guarda);
        cancelamento.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => busca.WaitAsync(guarda));
        Assert.True(recebido.IsCancellationRequested);
        pendente.SetResult(new([Mensagem("INBOX")], false, 4));
        Assert.Single(servidor.Consultas);
        Assert.Equal(0, servidor.Alteracoes);
        Assert.Equal(0, servidor.Movimentos);
    }
}
