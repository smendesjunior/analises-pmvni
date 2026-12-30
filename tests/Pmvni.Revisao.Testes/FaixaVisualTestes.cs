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

    [Theory]
    [InlineData("PmvniBaseButton", "Button")]
    [InlineData("PmvniBaseDiscreto", "SubtleButton")]
    [InlineData("PmvniBaseDropDownButton", "Button")]
    [InlineData("PmvniFaixaMenuPrimarioStyle", "AccentButton")]
    [InlineData("PmvniBaseDestaque", "AccentButton")]
    [InlineData("PmvniBaseToggleButton", "ToggleButton")]
    public void motor_compartilha_contorno_e_preserva_as_cores_dos_estados(string nome, string tema)
    {
        var estilo = Recurso(Ler(nome == "PmvniFaixaMenuPrimarioStyle" ? "Estilos.xaml" : "Interface/Motor.xaml"), nome);
        var modelo = estilo.Elements().Single(e => (string?)e.Attribute("Property") == "Template");
        var chave = modelo.Attribute("Value")!.Value.Split(' ')[1].TrimEnd('}');
        var xaml = Recurso(Ler("Interface/BotoesDoMotor.xaml"), chave);
        var contorno = xaml.Descendants().Single(e => e.Name.LocalName == "ContornoDoBotao");
        Assert.Equal("{TemplateBinding CornerRadius}", (string?)contorno.Attribute("Raio"));
        Assert.Equal("{TemplateBinding BorderThickness}", (string?)contorno.Attribute("Espessura"));
        var prefixos = tema == "ToggleButton" ? new[] { "", "Checked", "Indeterminate" } : new[] { "" };
        foreach (var prefixo in prefixos)
        foreach (var sufixo in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            var estado = prefixo + sufixo;
            if (estado == "") estado = "Normal";
            var visual = xaml.Descendants().Single(e => (string?)e.Attribute(X + "Name") == estado);
            if (estado == "Normal") continue;
            foreach (var cor in new[] { "Background", "Foreground", "BorderBrush" })
            {
                var chaveEstado = tema == "AccentButton" && estado != "Disabled" && cor != "Foreground"
                    ? cor == "Background" ? "PmvniAcaoUI" : "PmvniBordaAcaoUI"
                    : tema + cor + estado;
                Assert.Contains(visual.Descendants(), e => (string?)e.Attribute("Value") == $"{{ThemeResource {chaveEstado}}}");
            }
        }
    }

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
