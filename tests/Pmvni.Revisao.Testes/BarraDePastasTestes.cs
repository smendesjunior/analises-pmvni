using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class BarraDePastasTestes
{
    static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    static XElement Pagina() => XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src",
        "Pmvni.App", "Correio", "PaginaCorreio.xaml")).Root!;

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public void ContagemDePastasEEtiquetasTemContrasteEComportaVariosDigitos(string tema)
    {
        var pagina = Pagina();
        var pastas = pagina.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "Pastas");
        var texto = pastas.Descendants().Single(e => (string?)e.Attribute("Text") == "{Binding Contagem}");
        var selo = texto.Parent!;
        Assert.Equal("{Binding TemContagem}", (string?)selo.Attribute("Visibility"));
        Assert.Null(selo.Attribute("Width"));
        Assert.Equal("{ThemeResource ContadorPastasFundo}", (string?)selo.Attribute("Background"));
        Assert.Equal("{ThemeResource ContadorPastasTexto}", (string?)texto.Attribute("Foreground"));
        var recursos = pagina.Descendants().First(e => (string?)e.Attribute(X + "Key") == tema);
        string Cor(string nome) => recursos.Elements()
            .Single(e => (string?)e.Attribute(X + "Key") == nome).Attribute("Color")!.Value;
        var fundo = Cor("ContadorPastasFundo");
        if (tema == "HighContrast")
        {
            Assert.Equal("{ThemeResource SystemColorHighlightColor}", fundo);
            Assert.Equal("{ThemeResource SystemColorHighlightTextColor}", Cor("ContadorPastasTexto"));
            return;
        }
        static double Luminancia(string cor)
        {
            double Canal(int inicio)
            {
                double valor = Convert.ToByte(cor.Substring(inicio, 2), 16) / 255.0;
                return valor <= .04045 ? valor / 12.92 : Math.Pow((valor + .055) / 1.055, 2.4);
            }
            return .2126 * Canal(1) + .7152 * Canal(3) + .0722 * Canal(5);
        }
        var l1 = Luminancia(fundo);
        var l2 = Luminancia(Cor("ContadorPastasTexto"));
        Assert.True((Math.Max(l1, l2) + .05) / (Math.Min(l1, l2) + .05) >= 4.5);
        var canais = new[] { 1, 3, 5 }.Select(i => Convert.ToByte(fundo.Substring(i, 2), 16)).ToList();
        Assert.InRange(canais.Max() - canais.Min(), 0, 15);
    }

    [Fact]
    public void PastasReservamEspacoParaRolagemEUsamAMesmaCurvaParaSelecaoEHover()
    {
        var pagina = Pagina();
        XElement Elemento(string nome) => pagina.Descendants().Single(e => (string?)e.Attribute(X + "Name") == nome);
        var fundo = Elemento("FundoDaPasta");
        var alvo = fundo.Parent!;
        Assert.Equal("Grid", alvo.Name.LocalName);
        Assert.NotNull(alvo.Attribute("PointerEntered"));
        Assert.NotNull(alvo.Attribute("PointerExited"));
        Assert.NotNull(alvo.Attribute("Unloaded"));
        Assert.Null(fundo.Attribute("PointerEntered"));
        var margem = fundo.Attribute("Margin")!.Value.Split(',').Select(int.Parse).ToArray();
        // A ampliação avança até 2 DIP de cada lado e a barra do Windows ocupa a direita.
        Assert.True(margem[0] > 2 && margem[2] >= 16);
        var contador = fundo.Descendants().Single(e => (string?)e.Attribute("Text") == "{Binding Contagem}").Parent!;
        var ajuste = fundo.Attribute("SizeChanged")!.Value;
        Assert.Equal(ajuste, Elemento("DestaqueDaPasta").Attribute("SizeChanged")?.Value);
        Assert.Equal(ajuste, contador.Attribute("SizeChanged")?.Value);
    }

    [Fact]
    public void PressaoSoPintaAPilulaEAsLinhasTemEspacoParaOTexto()
    {
        var pagina = Pagina();
        XElement Recurso(string nome) => pagina.Descendants().Single(e => (string?)e.Attribute(X + "Key") == nome);
        var pastas = pagina.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "Pastas");
        var recursosPastas = pastas.Elements().Single(e => e.Name.LocalName == "ListView.Resources");
        var fundo = pastas.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "FundoDaPasta");
        var alvo = fundo.Parent!;
        Assert.NotNull(alvo.Attribute("PointerPressed"));
        Assert.Equal("{Binding Divisoria}", (string?)alvo.Attribute("BorderThickness"));
        foreach (var estado in new[] { "Pressed", "SelectedPressed", "SelectedPointerOver", "Selected", "PointerOver" })
        {
            var pincel = recursosPastas.Elements().Single(e => (string?)e.Attribute(X + "Key") == "ListViewItemBackground" + estado);
            Assert.Equal("Transparent", (string?)pincel.Attribute("Color"));
        }
        Assert.Equal("36", Recurso("AlturaBotaoPasta").Value);
        Assert.Equal("{StaticResource AlturaBotaoPasta}", (string?)fundo.Elements().Single().Attribute("MinHeight"));
        Assert.Equal("40", (string?)Recurso("LinhaPasta").Elements()
            .Single(e => (string?)e.Attribute("Property") == "MinHeight").Attribute("Value"));
    }

    [Fact]
    public void RealceDaMensagemFicaRestritoAListaComCorSuaveNosDoisTemas()
    {
        var lista = Pagina().Descendants().Single(e => (string?)e.Attribute(X + "Name") == "Lista");
        var temas = lista.Elements().Single(e => e.Name.LocalName == "ListView.Resources")
            .Descendants().Single(e => e.Name.LocalName == "ResourceDictionary.ThemeDictionaries");
        foreach (var tema in new[] { "Light", "Dark" })
        {
            var paleta = temas.Elements().Single(e => (string?)e.Attribute(X + "Key") == tema);
            int Alfa(string estado)
            {
                var pincel = paleta.Elements().Single(e => (string?)e.Attribute(X + "Key") == "ListViewItemBackground" + estado);
                var cor = pincel.Attribute("Color")!.Value;
                Assert.Matches("^#[0-9A-F]{8}$", cor);
                return Convert.ToInt32(cor.Substring(1, 2), 16);
            }
            var sobre = Alfa("PointerOver");
            Assert.InRange(sobre, 1, 25);
            Assert.InRange(Alfa("SelectedPointerOver"), sobre + 1, 45);
        }
        Assert.DoesNotContain(temas.Elements(), t => (string?)t.Attribute(X + "Key") == "HighContrast");
    }

    [Fact]
    public void RealceCompartilhaOEstiloDoTrilhoSemInterferirNosCliques()
    {
        var pagina = Pagina();
        var destaque = pagina.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "DestaqueDaPasta");
        Assert.Equal("{StaticResource PmvniTrilhoFundoAtivoStyle}", (string?)destaque.Attribute("Style"));
        Assert.Equal("False", (string?)destaque.Parent!.Attribute("IsHitTestVisible"));
        var pastas = pagina.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "Pastas");
        Assert.Contains(pastas.Descendants().Attributes(), a =>
            a.Name.LocalName == "Movimento.TransicaoFundo" && a.Value == "True");
    }
}
