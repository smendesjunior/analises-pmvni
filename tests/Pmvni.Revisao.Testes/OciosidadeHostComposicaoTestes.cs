using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class OciosidadeHostComposicaoTestes
{
    [Fact]
    public void so_descarta_uma_vez_apos_um_minuto_sem_uso()
    {
        var host = new OciosidadeHostComposicao();
        Assert.False(host.DeveDescartar(90_000));
        host.IniciarUso();
        host.ConcluirUso(100_000);
        Assert.False(host.DeveDescartar(159_999));
        Assert.True(host.DeveDescartar(160_000));
        Assert.False(host.DeveDescartar(220_000));
    }

    [Fact]
    public void recompor_cancela_o_prazo_anterior_e_reinicia_a_contagem_ao_terminar()
    {
        var host = new OciosidadeHostComposicao();
        host.IniciarUso();
        host.ConcluirUso(10_000);
        host.IniciarUso();
        Assert.False(host.DeveDescartar(100_000));
        host.ConcluirUso(110_000);
        Assert.False(host.DeveDescartar(160_000));
        Assert.True(host.DeveDescartar(190_000));
    }
}
