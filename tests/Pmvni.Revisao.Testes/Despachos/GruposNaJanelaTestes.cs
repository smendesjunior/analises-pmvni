using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>As contas da janela flutuante do grupo do despacho e o espaço antes da data na prévia (2026-12-06).</summary>
public sealed class GruposNaJanelaTestes
{
    [Fact]
    public void linha_mudou_ignora_quebras_e_pontas()
    {
        Assert.False(GruposNaJanela.LinhaMudou(" 1234/2099\n", "1234/2099"));
        Assert.True(GruposNaJanela.LinhaMudou("1234/2098", "1234/2099"));
    }

    [Fact]
    public void rico_mudou_ve_texto_e_formatacao()
    {
        var a = TextoRico.DeTexto("Texto");
        Assert.False(GruposNaJanela.RicoMudou(TextoRico.DeTexto("Texto"), a));
        Assert.True(GruposNaJanela.RicoMudou(new TextoRico([new ParagrafoRico([new("Texto", Negrito: true)])]), a));
        Assert.True(GruposNaJanela.RicoMudou(TextoRico.DeTexto("Outro"), a));
    }

    [Fact]
    public void intervencao_ida_e_volta()
    {
        var (marcadas, outro) = GruposNaJanela.LerIntervencao("obra nova, ampliação de obra e regularização");
        Assert.Equal(["obra nova", "ampliação de obra"], marcadas);
        Assert.Equal("regularização", outro);
        Assert.Equal("obra nova, ampliação de obra, regularização", GruposNaJanela.Intervencao(marcadas, outro));
        Assert.Equal("obra nova", GruposNaJanela.Intervencao(["obra nova"], "  "));
    }

    [Theory]
    [InlineData(0, "Sem edições pendentes")]
    [InlineData(1, "1 edição não aplicada")]
    [InlineData(3, "3 edições não aplicadas")]
    public void rodape_conta_as_pendentes(int n, string esperado) => Assert.Equal(esperado, GruposNaJanela.Rodape(n));

    /// <summary>"a data colada no parágrafo anterior": o espaço antes da data é o maior entre o "depois" do último parágrafo e o "antes"
    /// da data, como no Word.</summary>
    [Theory]
    [InlineData(16, 18, 18)]
    [InlineData(24, 18, 24)]
    [InlineData(double.NaN, 18, 18)]
    [InlineData(-3, 12, 12)]
    public void espaco_antes_da_data_e_o_maior(double depois, double antes, double esperado) =>
        Assert.Equal(esperado, FechoDaPrevia.Espaco(depois, antes));
}
