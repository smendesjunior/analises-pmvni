using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class TipografiaDoMotorTestes
{
    static readonly XName Chave = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Key";
    static readonly string App = Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App");

    [Theory]
    [InlineData("FontIcon", "PmvniGlifoPadrao", "{ThemeResource SymbolThemeFontFamily}", "PmvniGlifo20")]
    [InlineData("RichTextBlock", "PmvniTextoRico", "{StaticResource PmvniFonteInterface}", "PmvniTipoCorpo")]
    public void estilos_implicitos_e_variantes_derivam_da_tipografia_da_familia(
        string tipo, string baseEsperada, string fonte, string tamanho)
    {
        var estilos = Directory.EnumerateFiles(App, "*.xaml", SearchOption.AllDirectories)
            .Where(p => Path.GetRelativePath(App, p).Split(Path.DirectorySeparatorChar)[0] is not ("bin" or "obj"))
            .SelectMany(p => XDocument.Load(p).Descendants())
            .Where(e => e.Name.LocalName == "Style" && (string?)e.Attribute("TargetType") == tipo).ToArray();
        var nomeados = estilos.Where(e => e.Attribute(Chave) != null).ToDictionary(e => e.Attribute(Chave)!.Value);
        var padrao = nomeados[baseEsperada];
        Assert.Equal(fonte, Valor(padrao, "FontFamily"));
        Assert.Equal($"{{StaticResource {tamanho}}}", Valor(padrao, "FontSize"));
        Assert.Single(estilos, e => e.Attribute(Chave) == null);
        foreach (var estilo in estilos)
        {
            var atual = estilo;
            var vistos = new HashSet<XElement>();
            while (atual != padrao)
            {
                Assert.True(vistos.Add(atual), $"Ciclo de estilos em {atual}");
                var origem = (string?)atual.Attribute("BasedOn");
                Assert.StartsWith("{StaticResource ", origem);
                atual = nomeados[origem![16..^1]];
            }
        }
        if (tipo == "FontIcon")
        {
            Assert.Equal("{StaticResource PmvniGlifo16}", Valor(nomeados["PmvniIconeAcao"], "FontSize"));
            Assert.Equal("{StaticResource PmvniGlifo12}", Valor(nomeados["PmvniIconeSeloBase"], "FontSize"));
        }
        else
        {
            Assert.Equal("True", Valor(padrao, "IsTextSelectionEnabled"));
            Assert.Equal("Wrap", Valor(padrao, "TextWrapping"));
        }
    }

    static string? Valor(XElement estilo, string propriedade) => (string?)estilo.Elements()
        .Single(e => (string?)e.Attribute("Property") == propriedade).Attribute("Value");
}
