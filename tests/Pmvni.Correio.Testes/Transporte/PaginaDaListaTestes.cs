namespace Pmvni.Correio.Testes.Transporte;

public sealed class PaginaDaListaTestes
{
    static Resumo Mensagem(uint uid, bool lida) =>
        new(new("a", "INBOX", 4, uid), "Projeto", "autor@teste.invalid", DateTimeOffset.UnixEpoch.AddMinutes(uid))
        { Lida = lida };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(Buscador.PorPagina)]
    [InlineData(Buscador.PorPagina + 4)]
    [InlineData(180)]
    public async Task NaoLidasAntigasVemAntesDasLidasRecentesSemRepetirOuSaltarUids(int quantidade)
    {
        var caixa = Enumerable.Range(1, 180).Select(i => Mensagem((uint)(3 * i), i > quantidade)).ToArray();
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (pasta, consulta, antes, limite) =>
            {
                Assert.Equal("INBOX", pasta);
                Assert.NotEqual(consulta.NaoLidas, consulta.SomenteLidas);
                var grupo = caixa.Where(m => m.Lida == consulta.SomenteLidas && (antes == null || m.Chave.Uid < antes))
                    .OrderByDescending(m => m.Chave.Uid).ToArray();
                return new(grupo.Take(limite).ToArray(), grupo.Length > limite, 4);
            }
        };
        CursorDaLista? cursor = new();
        var itens = new List<Resumo>();
        while (cursor.HasValue)
        {
            var pagina = await PaginaDaLista.CarregarAsync(servidor, "INBOX", cursor.Value, default);
            Assert.InRange(pagina.Itens.Count, 1, Buscador.PorPagina);
            itens.AddRange(pagina.Itens);
            Assert.True(itens.Count <= caixa.Length);
            cursor = pagina.Proxima;
        }
        Assert.Equal(caixa.OrderBy(m => m.Lida).ThenByDescending(m => m.Chave.Uid), itens);
    }

    [Fact]
    public async Task TrocaDeGrupoNaoMisturaDuasGeracoesDaPasta()
    {
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (_, c, _, _) => c.NaoLidas ? new([Mensagem(1, false)], false, 4) : new([], false, 5)
        };
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            PaginaDaLista.CarregarAsync(servidor, "INBOX", default, default));
    }

    [Fact]
    public async Task RejeitaContinuacaoQueNaoAvancaOIdentificador()
    {
        await using var servidor = new ServidorEmMemoria
        {
            Consultar = (_, _, _, _) => new([Mensagem(21, false)], true, 4)
        };
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            PaginaDaLista.CarregarAsync(servidor, "INBOX", new(false, 21), default));
    }

    [Fact]
    public async Task CancelarNoPrimeiroLoteDispensaConsultaDasLidas()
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
            PaginaDaLista.CarregarAsync(servidor, "INBOX", default, fim.Token));
        Assert.True(Assert.Single(servidor.Consultas).NaoLidas);
    }

    [ComServidor]
    public async Task PesquisaImapIncluiMensagemMuitoAnteriorAPrimeiraPaginaSemMarcarLeitura()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(quantidade: 160);
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = prazo.Token;
        var antiga = (await remoto.PaginaAsync("INBOX", 6, 1, ct)).Itens.Single();
        await remoto.AlterarAsync(antiga.Chave, new(Lida: false), ct);
        var primeira = await PaginaDaLista.CarregarAsync(remoto, "INBOX", default, ct);
        Assert.Equal(Buscador.PorPagina, primeira.Itens.Count);
        Assert.Contains(primeira.Itens.TakeWhile(m => !m.Lida), m => m.Chave == antiga.Chave);
        Assert.Contains(primeira.Itens, m => m.Lida);
        Assert.False((await remoto.ResumoAsync(antiga.Chave, ct)).Lida);
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("corpos"));
    }
}
