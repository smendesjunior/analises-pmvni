namespace Pmvni.Correio.Testes.Transporte;

public sealed class PaginaDaListaTestes
{
    [Fact]
    public async Task DatasAnterioresImportadasComUidMaiorNaoEscondemCorrespondenciaRecente()
    {
        var ids = Enumerable.Range(1, 210).Select(i => (uint)i).ToArray();
        var ordem = new OrdemDaLista("a", "INBOX", 4, ids);
        await using var servidor = new ServidorEmMemoria { Cronologia = ordem };
        var data = DateTimeOffset.UtcNow;
        foreach (var uid in ids)
        {
            var chave = new Chave("a", "INBOX", 4, uid);
            servidor.Itens.Add(chave, (new(chave, "Teste", "", data.AddDays(-uid)), ""));
        }
        servidor.Atualizacao = chaves => chaves.Where(servidor.Itens.ContainsKey).Reverse()
            .Select(chave => servidor.Itens[chave].Resumo).ToArray();
        var primeira = await PaginaDaLista.CarregarAsync(servidor, "INBOX", default, default);
        Assert.Equal(ids.Take(Buscador.PorPagina), primeira.Itens.Select(m => m.Chave.Uid));
        var cursor = Assert.IsType<CursorDaLista>(primeira.Proxima);
        Assert.Equal(uint.MaxValue, cursor.AntesNaoLidas);
        var segunda = await PaginaDaLista.CarregarAsync(servidor, "INBOX", cursor, default);
        var terceira = await PaginaDaLista.CarregarAsync(servidor, "INBOX",
            Assert.IsType<CursorDaLista>(segunda.Proxima), default);
        Assert.Null(terceira.Proxima);
        Assert.Equal(ids, primeira.Itens.Concat(segunda.Itens).Concat(terceira.Itens).Select(m => m.Chave.Uid));
        foreach (var chave in segunda.Itens.Select(m => m.Chave)) servidor.Itens.Remove(chave);
        var aposMover = await PaginaDaLista.CarregarAsync(servidor, "INBOX", cursor, default);
        Assert.Equal(terceira.Itens, aposMover.Itens);
        await Assert.ThrowsAsync<InvalidDataException>(() => PaginaDaLista.CarregarAsync(servidor, "Sent", cursor, default));
    }

    [Theory]
    [InlineData(2566, 2824)]
    [InlineData(2582, 2786)]
    [InlineData(2844, 2844)]
    public void UmaPaginaQuandoAListaRecalculaAsUltimasLinhas(double posicao, double limite)
    {
        var rolagem = new FimDaLista();
        rolagem.Reiniciar(0, limite);
        Assert.False(rolagem.Chegou(limite / 2, limite, false));
        Assert.False(rolagem.Chegou(posicao, limite, true));
        Assert.True(rolagem.Chegou(posicao, limite, false));
        Assert.False(rolagem.Chegou(limite, limite, false));
        rolagem.Reiniciar(posicao, limite);
        Assert.False(rolagem.Chegou(limite, limite, false));
        Assert.False(rolagem.Chegou(9000, 10000, false));
        Assert.True(rolagem.Chegou(9900, 10000, false));
    }

    [Fact]
    public void RolagemSoPedeUmaPaginaAoConcluirADescida()
    {
        var rolagem = new FimDaLista();
        rolagem.Reiniciar(0, 0);
        Assert.False(rolagem.Chegou(0, 0, false));
        Assert.False(rolagem.Chegou(0, 350, false));
        Assert.False(rolagem.Chegou(240, 350, false));
        Assert.False(rolagem.Chegou(350, 350, true));
        Assert.True(rolagem.Chegou(350, 350, false));
        Assert.False(rolagem.Chegou(350, 350, false));
        Assert.False(rolagem.Chegou(349, 350, true));
        Assert.False(rolagem.Chegou(350, 350, false));
        rolagem.Reiniciar(350, 1000);
        Assert.False(rolagem.Chegou(350, 1000, false));
        Assert.True(rolagem.Chegou(999.75, 1000, false));
    }

    [Fact]
    public void RestaurarPosicaoNoFimNaoEncadeiaPaginas()
    {
        var rolagem = new FimDaLista();
        rolagem.Reiniciar(900, 900);
        Assert.False(rolagem.Chegou(900, 900, false));
        Assert.False(rolagem.Chegou(899, 899, false));
        Assert.False(rolagem.Chegou(440, 899, false));
        Assert.True(rolagem.Chegou(899, 899, false));
        Assert.False(rolagem.Chegou(0, 0, false));
    }

    static Resumo Mensagem(uint uid, bool lida) =>
        new(new("a", "INBOX", 4, uid), "Projeto", "autor@teste.invalid", DateTimeOffset.UnixEpoch.AddMinutes(uid))
        { Lida = lida };

    [Theory]
    [InlineData(0)]
    [InlineData(Buscador.PorPagina)]
    [InlineData(Buscador.PorPagina + 1)]
    public async Task UmaDescidaAvancaAlemDoLoteJaExibidoComoNaoLido(int antigas)
    {
        const int tamanho = Buscador.PorPagina;
        var caixa = Enumerable.Range(1, antigas + 2 * tamanho)
            .Select(i => Mensagem((uint)i, i <= antigas || i > antigas + tamanho)).ToArray();
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (_, _, antes, limite) => new(caixa.Where(m => !m.Lida && m.Chave.Uid < antes)
                .Reverse().Take(limite).ToArray(), false, 4)
        };
        foreach (var m in caixa) servidor.Itens.Add(m.Chave, (m, ""));
        var primeira = await PaginaDaLista.CarregarAsync(servidor, "INBOX", default, default);
        var extra = await PaginaDaLista.NaoLidasAnterioresAsync(servidor, "INBOX",
            Assert.IsType<CursorDaLista>(primeira.Proxima), primeira.UidValidity, default);
        var conhecidas = primeira.Itens.Concat(extra.Itens).Select(m => m.Chave).ToHashSet();
        Assert.Equal(2 * tamanho, conhecidas.Count);

        var pagina = await PaginaDaLista.CarregarAsync(servidor, "INBOX", extra.Cursor, default, conhecidas);
        Assert.Equal(caixa.Take(antigas).Reverse().Take(tamanho),
            pagina.Itens.Where(m => !conhecidas.Contains(m.Chave)));
        Assert.Equal(antigas > tamanho, pagina.Proxima.HasValue);
        if (pagina.Proxima is { } cursor) Assert.Null(cursor.AntesNaoLidas);
    }

    [Fact]
    public void LocalizarDuranteComplementoNaoDuplicaNemReverteLeitura()
    {
        var localizada = Mensagem(12, false);
        var atualizada = localizada with { Lida = true };
        var resumos = new List<Resumo>();
        PaginaDaLista.IncluirAusentes(resumos, [atualizada]);
        PaginaDaLista.IncluirAusentes(resumos, [localizada]);
        Assert.Same(atualizada, Assert.Single(resumos));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(Buscador.PorPagina)]
    [InlineData(Buscador.PorPagina + 4)]
    [InlineData(180)]
    public async Task ComplementoDeNaoLidasAntigasNaoDeslocaAPaginaCronologica(int quantidade)
    {
        var caixa = Enumerable.Range(1, 180).Select(i => Mensagem((uint)(3 * i), i > quantidade)).ToArray();
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (pasta, consulta, antes, limite) =>
            {
                Assert.Equal("INBOX", pasta);
                Assert.True(consulta.NaoLidas);
                Assert.NotNull(antes);
                var grupo = caixa.Where(m => !m.Lida && m.Chave.Uid < antes)
                    .OrderByDescending(m => m.Chave.Uid).ToArray();
                return new(grupo.Take(limite).ToArray(), grupo.Length > limite, 4);
            }
        };
        foreach (var m in caixa) servidor.Itens.Add(m.Chave, (m, ""));
        CursorDaLista? cursor = new();
        var diretas = new List<Resumo>();
        var complementares = new List<Resumo>();
        while (cursor.HasValue)
        {
            var pagina = await PaginaDaLista.CarregarAsync(servidor, "INBOX", cursor.Value, default);
            Assert.InRange(pagina.Itens.Count, 1, Buscador.PorPagina);
            diretas.AddRange(pagina.Itens);
            Assert.True(diretas.Count <= caixa.Length);
            cursor = pagina.Proxima;
            if (cursor is not { } proxima) break;
            var extra = await PaginaDaLista.NaoLidasAnterioresAsync(servidor, "INBOX", proxima, pagina.UidValidity, default);
            Assert.All(extra.Itens, m =>
            {
                Assert.False(m.Lida);
                Assert.DoesNotContain(m, diretas);
                Assert.DoesNotContain(m, complementares);
            });
            complementares.AddRange(extra.Itens);
            cursor = extra.Cursor;
            if (diretas.Count == Buscador.PorPagina && quantidade == 1) Assert.Equal(caixa[0], Assert.Single(extra.Itens));
        }
        Assert.Equal(caixa.Reverse(), diretas);
        Assert.NotEmpty(servidor.Consultas);
        if (quantidade <= Buscador.PorPagina) Assert.Single(servidor.Consultas);
    }

    [Fact]
    public async Task TrocaDeGrupoNaoMisturaDuasGeracoesDaPasta()
    {
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (_, _, _, _) => new([], false, 5)
        };
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            PaginaDaLista.NaoLidasAnterioresAsync(servidor, "INBOX", new(8, 8), 4, default));
    }

    [Fact]
    public async Task RejeitaContinuacaoQueNaoAvancaOIdentificador()
    {
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (_, _, _, _) => new([Mensagem(21, false)], true, 4)
        };
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            PaginaDaLista.NaoLidasAnterioresAsync(servidor, "INBOX", new(30, 21), 4, default));
    }

    [Fact]
    public async Task CancelarAposConsultaDescartaOComplemento()
    {
        using var fim = new CancellationTokenSource();
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (_, _, _, _) =>
            {
                fim.Cancel();
                return new([Mensagem(2, false)], false, 4);
            }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PaginaDaLista.NaoLidasAnterioresAsync(servidor, "INBOX", new(8, 8), 4, fim.Token));
        Assert.True(Assert.Single(servidor.Consultas).NaoLidas);
    }

    [Fact]
    public async Task PesquisaLentaOuRecusadaNaoBloqueiaAberturaNemContinuacao()
    {
        var pendente = new TaskCompletionSource<PaginaRemota>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var servidor = new ServidorEmMemoria { ConsultarComToken = (_, _, _, _, _) => pendente.Task };
        for (uint i = 1; i <= 10000; i++)
        {
            var item = Mensagem(i, true);
            servidor.Itens.Add(item.Chave, (item, ""));
        }
        var pagina = await PaginaDaLista.CarregarAsync(servidor, "INBOX", default, default).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Empty(servidor.Consultas);
        Assert.Equal(Buscador.PorPagina, pagina.Itens.Count);
        var proxima = Assert.IsType<CursorDaLista>(pagina.Proxima);
        var extra = PaginaDaLista.NaoLidasAnterioresAsync(servidor, "INBOX", proxima, pagina.UidValidity, default);
        Assert.False(extra.IsCompleted);
        pendente.SetException(new IOException());
        await Assert.ThrowsAsync<IOException>(() => extra);
        var segunda = await PaginaDaLista.CarregarAsync(servidor, "INBOX", proxima, default);
        Assert.Equal(2 * Buscador.PorPagina, pagina.Itens.Concat(segunda.Itens).DistinctBy(m => m.Chave).Count());
        Assert.True(Assert.Single(servidor.Consultas).NaoLidas);
    }

    [ComServidor]
    public async Task PesquisaImapIncluiMensagemMuitoAnteriorAPrimeiraPaginaSemMarcarLeitura()
    {
        await ConferirImapAsync("");
        await ConferirImapAsync("--gmail");
    }

    static async Task ConferirImapAsync(string modo)
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(modo, quantidade: 160);
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = prazo.Token;
        var antiga = (await remoto.PaginaAsync("INBOX", 6, 1, ct)).Itens.Single();
        await remoto.AlterarAsync(antiga.Chave, new(Lida: false), ct);
        var antes = await lab.EstatisticasAsync();
        var primeira = await PaginaDaLista.CarregarAsync(remoto, "INBOX", default, ct);
        Assert.Equal(antes.GetValueOrDefault("SEARCH"), (await lab.EstatisticasAsync()).GetValueOrDefault("SEARCH"));
        Assert.Equal(Buscador.PorPagina, primeira.Itens.Count);
        Assert.DoesNotContain(primeira.Itens, m => m.Chave == antiga.Chave);
        Assert.Contains(primeira.Itens, m => m.Lida);
        var extra = await PaginaDaLista.NaoLidasAnterioresAsync(remoto, "INBOX",
            Assert.IsType<CursorDaLista>(primeira.Proxima), primeira.UidValidity, ct);
        Assert.Contains(extra.Itens, m => m.Chave == antiga.Chave);
        Assert.False((await remoto.ResumoAsync(antiga.Chave, ct)).Lida);
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("corpos"));
    }
}
