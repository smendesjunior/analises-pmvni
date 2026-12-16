using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class DisposicaoVisorTestes
{
    [Theory]
    [InlineData(606, false)]
    [InlineData(916, true)]
    public void reserva_borda_e_espaco_entre_botoes_e_busca(int largura, bool ficha)
    {
        var d = new DisposicaoVisor(largura, 740, ficha);
        Assert.False(d.Estreita);
        Assert.Equal(ficha ? 310 : 0, d.Direita);
        Assert.Equal(10, d.Topo);
        Assert.Equal(50, d.TopoCamadas);
        Assert.Equal(118, d.InicioSatelite);
        Assert.Equal(222, d.InicioRua);
        Assert.Equal(349, d.RecuoBusca);
        Assert.Equal(8, d.RecuoBusca + DisposicaoVisor.Borda - (d.InicioRua + d.Rua));
        var menor = d with { Largura = largura - 1 };
        Assert.True(menor.Estreita);
        Assert.Equal(50, menor.Topo);
        Assert.Equal(90, menor.TopoCamadas);
    }

    [Theory]
    [InlineData(398, 100, 96, 120)]
    [InlineData(397, 100, 96, 36)]
    [InlineData(313, 100, 36, 36)]
    [InlineData(253, 36, 36, 36)]
    [InlineData(144, 36, 36, 36)]
    [InlineData(143, 36, 0, 36)]
    [InlineData(99, 36, 0, 0)]
    public void a_segunda_linha_preserva_os_icones_enquanto_couberem(int largura, int camadas, int satelite, int rua)
    {
        var d = new DisposicaoVisor(largura, 600, false);
        Assert.Equal((camadas, satelite, rua), (d.Camadas, d.Satelite, d.Rua));
        Assert.True(d.RecuoBusca + DisposicaoVisor.Borda <= largura);
    }

    [Fact]
    public void ficha_e_painel_respeitam_a_altura_e_a_largura_atuais_do_mapa()
    {
        var d = new DisposicaoVisor(560, 370, true);
        Assert.Equal(280, d.LarguraFicha);
        Assert.True(d.RodapeFixo);
        Assert.False((d with { Altura = 369 }).RodapeFixo);
        Assert.Equal(204, d.LarguraPainel);
        Assert.Equal(176, (d with { Altura = 350 }).LarguraPainel);
        Assert.Equal(264, (d with { FichaAberta = false }).LarguraPainel);
    }
}
