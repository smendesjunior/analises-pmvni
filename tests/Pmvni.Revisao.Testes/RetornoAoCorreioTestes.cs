using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class RetornoAoCorreioTestes
{
    [Fact]
    public void AberturaComumNaoEsperaMesmoComPaginasAindaVivas()
    {
        var retorno = new RetornoAoCorreio();
        Assert.False(retorno.HaAcumulo(0));
        for (int i = 1; i <= 3; i++)
        {
            retorno.RegistrarSaida(new(this), 1000 * i);
            Assert.False(retorno.HaAcumulo(1000 * i));
        }
        GC.KeepAlive(this);
    }

    [Fact]
    public void PermanecerEmOutroModuloDispensaAEspera()
    {
        var retorno = new RetornoAoCorreio();
        for (int i = 1; i <= 4; i++) retorno.RegistrarSaida(new(this), 1000 * i);
        Assert.True(retorno.HaAcumulo(4100));
        Assert.False(retorno.HaAcumulo(5500));
        Assert.False(retorno.HaAcumulo(9000));
        GC.KeepAlive(this);
    }

    [Fact]
    public void ObjetosLiberadosOuForaDasSeisUltimasSaidasNaoContam()
    {
        var retorno = new RetornoAoCorreio();
        var primeira = new WeakReference(this);
        retorno.RegistrarSaida(primeira, 0);
        for (int i = 1; i <= 3; i++) retorno.RegistrarSaida(new(this), 0);
        primeira.Target = null;
        Assert.False(retorno.HaAcumulo(0));
        retorno.RegistrarSaida(new(null), 1000);
        retorno.RegistrarSaida(new(this), 2000);
        Assert.True(retorno.HaAcumulo(2000));
        retorno.RegistrarSaida(new(null), 3000);
        retorno.RegistrarSaida(new(null), 4000);
        Assert.False(retorno.HaAcumulo(4000));
        GC.KeepAlive(this);
    }

    [Fact]
    public async Task LiberacaoImediataNaoAcionaIndicador()
    {
        var retorno = new RetornoAoCorreio(() => Task.CompletedTask);
        await retorno.AguardarAsync(() => Assert.Fail("O indicador piscou."), CancellationToken.None);
    }

    [Fact]
    public async Task UmaFilaPresaNaoBloqueiaAJanelaNemMultiplicaTrabalhadores()
    {
        var pendente = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int consultas = 0, avisos = 0;
        var retorno = new RetornoAoCorreio(() => { consultas++; return pendente.Task; });
        using var cancelar = new CancellationTokenSource();
        try
        {
            await retorno.AguardarAsync(() => avisos++, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(1, avisos);
            Assert.False(pendente.Task.IsCompleted);
            var nova = retorno.AguardarAsync(() => { }, cancelar.Token);
            cancelar.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => nova);
            Assert.Equal(1, consultas);
        }
        finally { pendente.TrySetResult(); }
    }
}
