using System.Xml.Linq;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class PilulasTestes
{
    [Theory]
    [InlineData(13, 24)]
    [InlineData(20, 20)]
    [InlineData(92, 20)]
    [InlineData(114, 26)]
    [InlineData(156, 32)]
    [InlineData(245, 45.3)]
    public void arco_circular_usa_a_menor_dimensao_real_sem_arredondar_o_raio(double largura, double altura)
    {
        foreach (var escala in new[] { 1, 1.25, 1.5, 1.75, 2 })
        {
            var x = Math.Round(largura * escala);
            var y = Math.Round(altura * escala);
            var raio = MedidasDaPilula.Raio(x / escala, y / escala);
            Assert.Equal(Math.Min(x, y), raio * 2 * escala, 6);
            Assert.Equal(raio, MedidasDaPilula.Raio(x / escala, y / escala, 999));
        }
    }

    [Fact]
    public void raio_unico_menor_e_elemento_recolhido_sao_respeitados()
    {
        Assert.Equal(6, MedidasDaPilula.Raio(120, 20, 6));
        Assert.Equal(0, MedidasDaPilula.Raio(120, 20, 0));
        Assert.Equal(0, MedidasDaPilula.Raio(0, 28));
        Assert.Equal(0, MedidasDaPilula.Raio(156, 0));
    }

    [Fact]
    public void selos_variaveis_usam_o_motor_e_categoria_mantem_sua_forma()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var app = Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App");
        var estilos = new[] { "Interface/Motor.xaml", "Interface/Variantes.xaml", "Estilos.xaml" }
            .SelectMany(nome => XDocument.Load(Path.Combine(app, nome)).Root!.Elements())
            .Where(e => e.Name.LocalName == "Style" && e.Attribute(x + "Key") != null)
            .ToDictionary(e => e.Attribute(x + "Key")!.Value);
        static bool Adapta(XElement estilo) => estilo.Elements().Any(s =>
            (string?)s.Attribute("Property") == "local:Pilulas.Adaptar" && (string?)s.Attribute("Value") == "True");
        Assert.Equal("{StaticResource PmvniPilulaVerde}", (string?)estilos["PmvniSeloProcesso"].Attribute("BasedOn"));
        foreach (var nome in new[] { "PmvniPilulaVerde", "PmvniSeloPesquisa", "PmvniEtiquetaSituacaoStyle",
                     "PmvniVarSeloResponsavelEmail", "PmvniVarFiltroEmail", "PmvniVarProcessoEmail" })
            Assert.True(Adapta(estilos[nome]), nome);
        Assert.False(Adapta(estilos["PmvniVarSeloCategoriaEmail"]));
        Assert.False(Adapta(estilos["PmvniGrupoCabecalho"]));
    }
}
