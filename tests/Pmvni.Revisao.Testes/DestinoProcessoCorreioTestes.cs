using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class DestinoProcessoCorreioTestes
{
    static readonly Processo Revisao = new("pasta-a", "3210 - 2026 - Consulta", 3210, 2026, "Consulta");
    static readonly Processo Encerrado = new("pasta-b", "FINALIZADO - 03210 - 2026 - Consulta", null, null, null);
    static readonly Processo Vizinho = new("pasta-c", "32101 - 2026 - Outro", 32101, 2026, "Outro");
    const string Assunto = "Re: Processo 003210/2026 · revisão de 3210 / 2026";

    [Theory]
    [InlineData("")]
    [InlineData("Reunião em 12/03/2026")]
    [InlineData("Reunião em 12-03-2026")]
    [InlineData("Decreto 3210/2026")]
    [InlineData("Lei Municipal nº 3210-2026")]
    [InlineData("Processo 0000/2026")]
    [InlineData("Processo 10-2026 e 3210/2026")]
    [InlineData("Processo 3210/2026 e 15-2026")]
    [InlineData("3210/2026 e 3211/2026")]
    [InlineData("3210/202")]
    public async Task ComposicaoSemProtocoloUnicoNaoListaPastas(string assunto)
    {
        Assert.Null(AnexosDoCorreio.DaLista(assunto, null));
        var destino = new DestinoProcessoCorreio(() => ("raiz", Modulo.Correio),
            () => throw new InvalidOperationException(), (_, _) => throw new InvalidOperationException());
        Assert.Null(await destino.ResolverAsync(assunto, false, Modulo.Correio, default));
    }

    [Theory]
    [InlineData("Processo 3210-2026")]
    [InlineData("Processo 3210/2026 e Ofício 31/2026")]
    [InlineData("Decreto 15/2026, protocolo nº 3210-2026")]
    public async Task ListaEAberturaSugeremOMesmoProcesso(string assunto)
    {
        var destino = new DestinoProcessoCorreio(() => ("raiz", Modulo.Correio),
            () => Task.FromResult<IReadOnlyList<Processo>>([Vizinho, Revisao]),
            (_, _) => throw new InvalidOperationException());
        Assert.Equal((3210, 2026), AnexosDoCorreio.DaLista(assunto, null));
        Assert.Same(Revisao, await destino.ResolverAsync(assunto, false, Modulo.Correio, default));
    }

    [Theory]
    [InlineData(Modulo.Processos)]
    [InlineData(Modulo.Despachos)]
    [InlineData(Modulo.Correio)]
    public async Task JanelaDestacadaResolveNoModuloEmQueFoiAcionada(Modulo modulo)
    {
        var destino = new DestinoProcessoCorreio(() => ("raiz", modulo),
            () => Task.FromResult<IReadOnlyList<Processo>>([Vizinho, Revisao]),
            (_, _) => throw new InvalidOperationException());
        Assert.Same(Revisao, await destino.ResolverAsync(Assunto, false, modulo, default));
    }

    [Fact]
    public async Task CartaoForaDoCorreioNaoAbreNemEnumera()
    {
        var destino = new DestinoProcessoCorreio(() => ("raiz", Modulo.Processos),
            () => throw new InvalidOperationException(), (_, _) => throw new InvalidOperationException());
        Assert.Null(await destino.ResolverAsync(Assunto, false, null, default));
        Assert.Null(await destino.ResolverAsync(Assunto, true, null, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DuasPastasExigemEscolhaOuCancelamento(bool cancelar)
    {
        var destino = new DestinoProcessoCorreio(() => ("raiz", Modulo.Relatorios),
            () => Task.FromResult<IReadOnlyList<Processo>>([Vizinho, Revisao, Encerrado]),
            (opcoes, criar) =>
            {
                Assert.False(criar);
                Assert.Equal([Revisao, Encerrado], opcoes);
                return Task.FromResult<Processo?>(cancelar ? null : Encerrado);
            });
        Assert.Same(cancelar ? null : Encerrado, await destino.ResolverAsync(Assunto, false, Modulo.Relatorios, default));
    }

    [Fact]
    public async Task NumeroSemPastaNaoAbreOutroProcesso()
    {
        var destino = new DestinoProcessoCorreio(() => ("raiz", Modulo.Correio),
            () => Task.FromResult<IReadOnlyList<Processo>>([Vizinho]),
            (_, _) => throw new InvalidOperationException());
        var erro = await Assert.ThrowsAsync<InvalidOperationException>(() => destino.ResolverAsync(Assunto, false, Modulo.Correio, default));
        Assert.Contains("não encontrada", erro.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfereRaizDepoisDaLeituraEDaEscolha(bool duranteLeitura)
    {
        string raiz = "raiz";
        var destino = new DestinoProcessoCorreio(() => (raiz, Modulo.Correio), () =>
        {
            if (duranteLeitura) raiz = "outra";
            return Task.FromResult<IReadOnlyList<Processo>>([Revisao, Encerrado]);
        }, (_, _) =>
        {
            Assert.False(duranteLeitura);
            raiz = "outra";
            return Task.FromResult<Processo?>(Revisao);
        });
        await Assert.ThrowsAsync<IOException>(() => destino.ResolverAsync(Assunto, false, Modulo.Correio, default));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Modulo.Ajustes)]
    public async Task NaoNavegaSeAJanelaFechouOuMudouDeModulo(Modulo? alterado)
    {
        Modulo? atual = Modulo.Processos;
        var destino = new DestinoProcessoCorreio(() => ("raiz", atual),
            () => Task.FromResult<IReadOnlyList<Processo>>([Revisao, Encerrado]), (_, _) =>
            {
                atual = alterado;
                return Task.FromResult<Processo?>(Revisao);
            });
        Assert.Null(await destino.ResolverAsync(Assunto, false, Modulo.Processos, default));
    }

    [Fact]
    public async Task NaoNavegaSeOAssuntoMudarDuranteALeitura()
    {
        using var cancelar = new CancellationTokenSource();
        var destino = new DestinoProcessoCorreio(() => ("raiz", Modulo.Correio), () =>
        {
            cancelar.Cancel();
            return Task.FromResult<IReadOnlyList<Processo>>([Revisao]);
        }, (_, _) => throw new InvalidOperationException());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => destino.ResolverAsync(Assunto, false, Modulo.Correio, cancelar.Token));
    }

    [Fact]
    public async Task SalvarAnexosAindaPermiteOutroDestinoComASugestaoPrimeiro()
    {
        var destino = new DestinoProcessoCorreio(() => ("raiz", Modulo.Correio),
            () => Task.FromResult<IReadOnlyList<Processo>>([Vizinho, Revisao]), (opcoes, criar) =>
            {
                Assert.True(criar);
                Assert.Equal([Revisao, Vizinho], opcoes);
                return Task.FromResult<Processo?>(Vizinho);
            });
        Assert.Same(Vizinho, await destino.ResolverAsync(Assunto, true, null, default));
    }

    [Fact]
    public async Task SalvarAnexosSemPastasAindaPermiteCriar()
    {
        var destino = new DestinoProcessoCorreio(() => ("raiz", Modulo.Correio),
            () => Task.FromResult<IReadOnlyList<Processo>>([]), (opcoes, criar) =>
            {
                Assert.True(criar);
                Assert.Empty(opcoes);
                return Task.FromResult<Processo?>(Revisao);
            });
        Assert.Same(Revisao, await destino.ResolverAsync("", true, null, default));
    }
}
