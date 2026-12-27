using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class FaixaVisualTestes
{
    static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    static XElement Ler(string nome) => XDocument.Load(Path.Combine(Ambiente.PastaTestes,
        "..", "src", "Pmvni.App", nome)).Root!;
    static XElement Recurso(XElement raiz, string chave) =>
        raiz.Elements().Single(e => (string?)e.Attribute(X + "Key") == chave);

    [Fact]
    public void faixa_e_mais_comandos_usam_o_modelo_com_borda_arredondada()
    {
        // Sem a base WinUI a faixa recebe outro modelo: o realce mede 42 em vez de
        // 32 e o menu pinta um Rectangle que não recebe o raio do AppBarButton.
        var motor = Ler("Interface/Motor.xaml");
        var estilo = Recurso(motor, "PmvniBaseCommandBar");
        Assert.Equal("{StaticResource DefaultCommandBarStyle}", (string?)estilo.Attribute("BasedOn"));
        Assert.Contains(estilo.Elements(), s => (string?)s.Attribute("Property") == "Padding" &&
            (string?)s.Attribute("Value") == "{StaticResource PmvniSemRecuo}");
        var formas = Ler("Interface/FormasDoMotor.xaml");
        Assert.Equal(Recurso(formas, "PmvniRaioBotaoPadrao").Value, Recurso(formas, "PmvniRaioBotaoMais").Value);
        var barra = Ler("Controles/FaixaDeOpcoes.xaml").Descendants()
            .Single(e => (string?)e.Attribute(X + "Name") == "Barra");
        Assert.Equal("True", (string?)barra.Attribute("IsDynamicOverflowEnabled"));
        Assert.Equal("Auto", (string?)barra.Attribute("OverflowButtonVisibility"));
        Assert.Equal("Center", (string?)barra.Attribute("VerticalAlignment"));
    }
}
