using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class DisposicaoVisorTestes
{
    [Theory]
    [InlineData(606, false)]
    [InlineData(912, true)]
    public void reserva_borda_e_espaco_entre_botoes_e_busca(int largura, bool ficha)
    {
        var d = new DisposicaoVisor(largura, 740, ficha);
        Assert.False(d.Estreita);
        Assert.Equal(ficha ? 306 : 0, d.Direita);
        Assert.Equal(6, d.Topo);
        Assert.Equal(46, d.TopoCamadas);
        Assert.Equal(114, d.InicioSatelite);
        Assert.Equal(218, d.InicioRua);
        Assert.Equal(345, d.RecuoBusca);
        Assert.Equal(8, d.RecuoBusca + DisposicaoVisor.Borda - (d.InicioRua + d.Rua));
        var menor = d with { Largura = largura - 1 };
        Assert.True(menor.Estreita);
        Assert.Equal(46, menor.Topo);
        Assert.Equal(86, menor.TopoCamadas);
    }

    [Theory]
    [InlineData(390, 100, 96, 120)]
    [InlineData(389, 100, 96, 36)]
    [InlineData(305, 100, 36, 36)]
    [InlineData(245, 36, 36, 36)]
    [InlineData(136, 36, 36, 36)]
    [InlineData(135, 36, 0, 36)]
    [InlineData(91, 36, 0, 0)]
    public void a_segunda_linha_preserva_os_icones_enquanto_couberem(int largura, int camadas, int satelite, int rua)
    {
        var d = new DisposicaoVisor(largura, 600, false);
        Assert.Equal((camadas, satelite, rua), (d.Camadas, d.Satelite, d.Rua));
        Assert.True(d.RecuoBusca + DisposicaoVisor.Borda <= largura);
    }

    [Fact]
    public void ficha_e_painel_respeitam_a_altura_e_a_largura_atuais_do_mapa()
    {
        var d = new DisposicaoVisor(560, 362, true);
        Assert.Equal(280, d.LarguraFicha);
        Assert.True(d.RodapeFixo);
        Assert.False((d with { Altura = 361 }).RodapeFixo);
        Assert.Equal(216, d.LarguraPainel);
        Assert.Equal(188, (d with { Altura = 350 }).LarguraPainel);
        Assert.Equal(264, (d with { FichaAberta = false }).LarguraPainel);
    }
    [Fact]
    public void os_paineis_se_ajustam_ao_espaco_sem_perder_a_preferencia()
    {
        var ampla = new DisposicaoVisor(1400, 900, true, 508, 430);
        Assert.Equal((508, 430, 514), (ampla.LarguraFicha, ampla.LarguraPainel, ampla.Direita));
        var estreita = ampla with { Largura = 560, Altura = 330 };
        Assert.Equal((280, 188, 286), (estreita.LarguraFicha, estreita.LarguraPainel, estreita.Direita));
        Assert.Equal(ampla, estreita with { Largura = 1400, Altura = 900 });
        Assert.Equal(0, (estreita with { FichaAberta = false }).Direita);
    }
}
