namespace Pmvni.Correio.Testes;

public class ConsultaDeEnviosTestes
{
    static readonly DateTimeOffset Agora = new(2026, 12, 28, 12, 0, 0, TimeSpan.FromHours(-3));
    static Resumo Envio(uint uid, uint validade = 4, string pasta = "Sent") =>
        new(new("a", pasta, validade, uid), "Processo", "ana@exemplo.invalid", Agora);

    [Fact]
    public async Task PrimeiraLeituraUsaPastaConfiguradaEDevolveTodasAsPaginasSemAlterarMensagens()
    {
        PastaRemota[] pastas = [new("INBOX", FuncaoPasta.Entrada), new("Sent", FuncaoPasta.Enviados),
            new("Saída", UidValidity: 4)];
        var servidor = new ServidorEmMemoria
        {
            ListarPastas = _ => Task.FromResult<IReadOnlyList<PastaRemota>>(pastas),
            Consultar = (nome, consulta, antes, limite) =>
            {
                Assert.Equal("Saída", nome);
                Assert.Equal(new ConsultaRemota(Desde: Agora.LocalDateTime.Date.AddDays(-14)), consulta);
                Assert.Equal(Buscador.PorPagina, limite);
                return antes switch
                {
                    null => new([Envio(50, pasta: nome), Envio(43, pasta: nome)], true, 4),
                    43 => new([Envio(32, pasta: nome)], false, 4),
                    _ => throw new InvalidOperationException()
                };
            }
        };
        servidor.Conta.Pastas[FuncaoPasta.Enviados] = "Saída";
        var resultado = await ConsultaDeEnvios.BuscarAsync(servidor, null, Agora, default);
        Assert.Equal(new uint[] { 32, 43, 50 }, resultado.Envios.Select(m => m.Chave.Uid));
        Assert.Equal(new PosicaoEnvios("Saída", 4, 50, Agora), resultado.Posicao);
        Assert.Same(pastas, resultado.Pastas);
        Assert.Equal((0, 0, 0), (servidor.Submissoes, servidor.Alteracoes, servidor.Movimentos));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    public async Task RetomaPorUidMesmoQuandoACopiaFoiArquivadaComAtraso(int dias)
    {
        var anterior = new PosicaoEnvios("Sent", 4, 50, Agora.AddDays(-dias));
        var atrasado = Envio(53) with { Data = anterior.ConferidoEm.AddDays(-4) };
        var servidor = new ServidorEmMemoria
        {
            Consultar = (_, consulta, antes, _) =>
            {
                Assert.Null(consulta.Desde);
                Assert.Equal(51u, consulta.UidMinimo);
                return antes switch
                {
                    null => new([Envio(55)], true, 4),
                    55 => new([atrasado, Envio(50), Envio(49)], true, 4),
                    _ => throw new InvalidOperationException()
                };
            }
        };
        var resultado = await ConsultaDeEnvios.BuscarAsync(servidor, anterior, Agora, default);
        Assert.Equal(new uint[] { 53, 55 }, resultado.Envios.Select(m => m.Chave.Uid));
        Assert.Equal(new PosicaoEnvios("Sent", 4, 55, Agora), resultado.Posicao);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    public async Task SemUidConfirmadoRestringeAJanelaPorData(int dias)
    {
        var servidor = new ServidorEmMemoria { Consultar = (_, _, _, _) => new([], false, 4) };
        var anterior = new PosicaoEnvios("Sent", 4, 0, Agora.AddDays(-dias));
        var resultado = await ConsultaDeEnvios.BuscarAsync(servidor, anterior, Agora, default);
        var consulta = Assert.Single(servidor.Consultas);
        Assert.Null(consulta.UidMinimo);
        Assert.Equal(Agora.LocalDateTime.Date.AddDays(-Math.Max(14, dias + 1)), consulta.Desde);
        Assert.Equal(0u, resultado.Posicao.UltimoUid);
    }

    [Fact]
    public async Task UidMaximoNaoTransbordaNemFazNovaLeituraIntegral()
    {
        var servidor = new ServidorEmMemoria { Consultar = (_, _, _, _) => new([Envio(uint.MaxValue)], false, 4) };
        var anterior = new PosicaoEnvios("Sent", 4, uint.MaxValue, Agora.AddHours(-1));
        var resultado = await ConsultaDeEnvios.BuscarAsync(servidor, anterior, Agora, default);
        Assert.Equal(uint.MaxValue, Assert.Single(servidor.Consultas).UidMinimo);
        Assert.Empty(resultado.Envios);
        Assert.Equal(uint.MaxValue, resultado.Posicao.UltimoUid);
    }

    [Fact]
    public async Task SemNovidadesConservaUltimoUidMesmoSeFoiExcluido()
    {
        var servidor = new ServidorEmMemoria { Consultar = (_, _, _, _) => new([], false, 4) };
        var anterior = new PosicaoEnvios("Sent", 4, 50, Agora.AddHours(-1));
        var resultado = await ConsultaDeEnvios.BuscarAsync(servidor, anterior, Agora, default);
        Assert.Empty(resultado.Envios);
        Assert.Equal(anterior with { ConferidoEm = Agora }, resultado.Posicao);
    }

    [Theory]
    [InlineData("Sent", 3, 1)]
    [InlineData("Sent", 3, 30)]
    [InlineData("Antiga", 4, 1)]
    public async Task MudancaDePastaOuValidadeReabreJanelaESubstituiCursor(string pasta, int validade, int dias)
    {
        var servidor = new ServidorEmMemoria { Consultar = (_, _, _, _) => new([Envio(2)], false, 4) };
        var anterior = new PosicaoEnvios(pasta, (uint)validade, 50, Agora.AddDays(-dias));
        var resultado = await ConsultaDeEnvios.BuscarAsync(servidor, anterior, Agora, default);
        var final = servidor.Consultas.Last();
        Assert.Null(final.UidMinimo);
        Assert.Equal(Agora.LocalDateTime.Date.AddDays(-Math.Max(14, dias + 1)), final.Desde);
        Assert.Equal(2u, Assert.Single(resultado.Envios).Chave.Uid);
        Assert.Equal(new PosicaoEnvios("Sent", 4, 2, Agora), resultado.Posicao);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Ausente")]
    [InlineData("Indisponível")]
    public async Task NaoAdivinhaPastaAmbiguaOuConfiguracaoInvalida(string? configurada)
    {
        var servidor = new ServidorEmMemoria
        {
            ListarPastas = _ => Task.FromResult<IReadOnlyList<PastaRemota>>([new("Sent", FuncaoPasta.Enviados),
                new("Outra", FuncaoPasta.Enviados), new("Indisponível", Selecionavel: false)])
        };
        if (configurada != null) servidor.Conta.Pastas[FuncaoPasta.Enviados] = configurada;
        await Assert.ThrowsAsync<InvalidOperationException>(() => ConsultaDeEnvios.BuscarAsync(servidor, null, Agora, default));
        Assert.Empty(servidor.Consultas);
    }

    [Theory]
    [InlineData("conta")]
    [InlineData("pasta")]
    [InlineData("validade")]
    [InlineData("uid")]
    [InlineData("repeticao")]
    [InlineData("sem progresso")]
    [InlineData("geracao")]
    [InlineData("sem validade")]
    public async Task RejeitaPaginasInconsistentesSemDevolverPosicaoParcial(string falha)
    {
        var servidor = new ServidorEmMemoria
        {
            Consultar = (_, _, antes, _) => antes == null ? new([Envio(10)], true, 4) : falha switch
            {
                "conta" => new([Envio(9) with { Chave = new("b", "Sent", 4, 9) }], false, 4),
                "pasta" => new([Envio(9, pasta: "INBOX")], false, 4),
                "validade" => new([Envio(9, 5)], false, 4),
                "uid" => new([Envio(0)], false, 4),
                "repeticao" => new([Envio(10)], false, 4),
                "sem progresso" => new([], true, 4),
                "geracao" => new([Envio(9, 5)], false, 5),
                _ => new([], false, 0)
            }
        };
        await Assert.ThrowsAsync<InvalidDataException>(() => ConsultaDeEnvios.BuscarAsync(servidor, null, Agora, default));
    }

    [Fact]
    public async Task CancelamentoDuranteLeituraNaoAvancaCursor()
    {
        using var fonte = new CancellationTokenSource();
        var servidor = new ServidorEmMemoria
        {
            ConsultarComToken = (_, _, _, _, ct) =>
            {
                Assert.Equal(fonte.Token, ct);
                fonte.Cancel();
                return Task.FromResult(new PaginaRemota([Envio(8)], false, 4));
            }
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ConsultaDeEnvios.BuscarAsync(servidor, null, Agora, fonte.Token));
    }
}
