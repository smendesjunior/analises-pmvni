using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class LayoutDaJanelaTestes
{
    [Theory]
    [InlineData(1350, 120, 1150, 1050, 0, 0, 1366, 768, 216, 0, 1150, 768)]
    [InlineData(-2200, -190, 960, 750, -1920, 0, 1920, 1080, -1920, 0, 960, 750)]
    [InlineData(100, 75, 1600, 980, 0, 40, 1920, 1040, 100, 75, 1600, 980)]
    [InlineData(80, 60, 3200, 1800, 40, 20, 1200, 900, 40, 20, 1200, 900)]
    public void restaurar_na_area_util_preserva_maximizacao(int x, int y, int l, int a, int esquerda, int topo,
        int largura, int altura, int novoX, int novoY, int novaL, int novaA)
    {
        foreach (var maximizada in new[] { true, false })
        {
            var salva = new JanelaGuardada(x, y, l, a, maximizada);
            var ajustada = LayoutDaJanela.Restaurar(salva, esquerda, topo, largura, altura);
            Assert.Equal(new JanelaGuardada(novoX, novoY, novaL, novaA, maximizada), ajustada);
            Assert.Equal(ajustada, LayoutDaJanela.Restaurar(ajustada, esquerda, topo, largura, altura));
        }
    }

    [Fact]
    public void mensagem_longa_no_cabecalho_deixa_espaco_para_digitar()
    {
        for (var largura = 140; largura <= 640; largura++)
        {
            var resultado = LayoutDaJanela.LimiteResultado(largura);
            Assert.InRange(resultado, 24d, 200d);
            Assert.True(largura - 22 - resultado >= (largura < 166 ? 94 : 120));
        }
    }

    [Theory]
    [InlineData(980, "automatico", true)]
    [InlineData(1000, "automatico", false)]
    [InlineData(1600, "icones", true)]
    [InlineData(800, "sempre", false)]
    public void recolher_e_expandir_a_faixa_pdf_partem_do_estado_que_o_usuario_ve(int largura, string rotulos, bool inicial)
    {
        Assert.Single(CatalogoPdf.Acoes, par => par.Value.Nome == "Recolher faixa");
        var atual = LayoutDaJanela.FaixaCompacta(largura, rotulos, Modulo.Pdf, null);
        Assert.Equal(inicial, atual);
        var aposClique = LayoutDaJanela.FaixaCompacta(largura, rotulos, Modulo.Pdf, !atual);
        Assert.NotEqual(inicial, aposClique);
        Assert.Equal(inicial, LayoutDaJanela.FaixaCompacta(largura, rotulos, Modulo.Pdf, !aposClique));
        Assert.Equal(inicial, LayoutDaJanela.FaixaCompacta(largura, rotulos, Modulo.Cad, aposClique));
    }
}
