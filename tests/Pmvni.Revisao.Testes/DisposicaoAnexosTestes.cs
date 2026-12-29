using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class DisposicaoAnexosTestes
{
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public void EncurtarAPreviaComTresAnexosNaoFazOBalaoEncolherACadaMedida(double escala)
    {
        // Depois que a citação vai para o expansor, a faixa vira o item
        // mais largo do cartão. Confira também o caso da janela estreita.
        foreach (double largura in new[] { 1014d, 680, 510 })
        {
            double salvar = Math.Round((largura > 700 ? 138 : 34) * escala) / escala;
            double setas = Math.Round(26 * escala) * 2 / escala;
            var faixa = DisposicaoAnexos.Calcular(3, largura, escala, salvar, setas);
            double natural = faixa.Largura + salvar + (faixa.Visiveis < 3 ? setas : 0);
            Assert.InRange(natural, 443, largura + .001);
            Assert.Equal(faixa, DisposicaoAnexos.Calcular(3, natural, escala, salvar, setas));
            if (largura == 1014) Assert.Equal(new DisposicaoAnexos(3, 224), faixa);
        }
    }

    [Theory]
    [InlineData(1, 1014, 1.5, 1, 296)]
    [InlineData(3, 1014, 1.5, 3, 224)]
    [InlineData(18, 510, 1.25, 2, 212)]
    [InlineData(18, 310, 1.5, 1, 224)]
    public void RolagemUsaCelulasInteirasEDeixaAcessoAosComandos(int total, double largura, double escala,
        int visiveis, double passo)
    {
        var faixa = DisposicaoAnexos.Calcular(total, largura, escala, 34, 52);
        Assert.Equal(visiveis, faixa.Visiveis);
        Assert.Equal(passo, faixa.Passo);
        Assert.Equal(visiveis < total, DisposicaoAnexos.PrecisaRolar(total, largura, 34));
    }

    [Fact]
    public void TextoAmpliadoTemPreferenciaSobreARotulagemDoBotao()
    {
        Assert.True(DisposicaoAnexos.CabeRotulo(3, 712, 138));
        Assert.False(DisposicaoAnexos.CabeRotulo(3, 712, 198));
        Assert.False(DisposicaoAnexos.PrecisaRolar(3, 712, 34));
    }
}
