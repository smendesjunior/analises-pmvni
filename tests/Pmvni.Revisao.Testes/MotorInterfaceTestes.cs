using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class MotorInterfaceTestes
{
    static readonly string App = Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App");
    static readonly XName Chave = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Key";
    static readonly string[] Ordem = ["Interface/Motor.xaml", "Estilos.xaml", "Interface/Variantes.xaml", "Recursos/TelasIniciais.xaml"];
    static XElement Ler(string arquivo) => XDocument.Load(Path.Combine(App, arquivo)).Root!;
    static IEnumerable<XElement> Estilos(XElement raiz) => raiz.Descendants().Where(e => e.Name.LocalName == "Style");

    [Fact]
    public void bases_e_variantes_estao_na_aplicacao_e_toda_familia_tem_estilo_implicito()
    {
        var carga = Ler("App.xaml").Descendants().Select(e => (string?)e.Attribute("Source"))
            .Where(s => Ordem.Contains(s)).ToArray();
        Assert.Equal(Ordem, carga);
        var todos = Ordem.SelectMany(a => Estilos(Ler(a))).ToArray();
        var bases = todos.Where(e => ((string?)e.Attribute(Chave))?.StartsWith("PmvniBase") == true)
            .Select(e => e.Attribute("TargetType")!.Value).Distinct().ToArray();
        foreach (var tipo in new[] { "Button", "ToggleButton", "ToggleSwitch", "CheckBox", "DropDownButton",
                "RadioButton", "AppBarButton", "AppBarToggleButton", "TextBox", "ComboBox", "ProgressRing", "ProgressBar" })
            Assert.Contains(tipo, bases);
        foreach (var tipo in bases)
            Assert.Single(todos, e => e.Attribute(Chave) == null && (string?)e.Attribute("TargetType") == tipo);
    }

    [Fact]
    public void cada_estilo_de_controle_chega_a_uma_base_central_do_mesmo_tipo()
    {
        var globais = Ordem.SelectMany(a => Estilos(Ler(a))).Where(e => e.Attribute(Chave) != null)
            .ToDictionary(e => (string)e.Attribute(Chave)!);
        var tipos = globais.Where(par => par.Key.StartsWith("PmvniBase", StringComparison.Ordinal))
            .Select(par => (string)par.Value.Attribute("TargetType")!).ToHashSet();
        foreach (string arquivo in Directory.EnumerateFiles(App, "*.xaml", SearchOption.AllDirectories))
        {
            var caminho = Path.GetRelativePath(App, arquivo).Replace('\\', '/');
            if (caminho.StartsWith("obj/") || caminho.StartsWith("bin/")) continue;
            var doc = Ler(arquivo);
            foreach (var estilo in Estilos(doc))
            {
                var tipo = estilo.Attribute("TargetType")!.Value;
                if (!tipos.Contains(tipo)) continue;
                if (caminho == Ordem[0] && estilo.Attribute(Chave) != null) continue;
                var atual = estilo;
                var vistos = new HashSet<string>();
                while (true)
                {
                    var origem = (string?)atual.Attribute("BasedOn") ?? "";
                    var nome = Regex.Match(origem, @"^\{StaticResource (\w+)\}$").Groups[1].Value;
                    var local = $"{caminho} {tipo} {estilo.Attribute(Chave)} -> {origem}";
                    Assert.True(vistos.Add(nome) && globais.ContainsKey(nome), local);
                    atual = globais[nome];
                    Assert.True(tipo == (string?)atual.Attribute("TargetType"), local);
                    if (nome.StartsWith("PmvniBase", StringComparison.Ordinal)) break;
                }
            }
            if (caminho == Ordem[0]) continue;
            foreach (var e in doc.Descendants().Where(e => tipos.Contains(e.Name.LocalName)))
            {
                Assert.DoesNotMatch(@"\{(?:Static|Theme)Resource (Default\w+|AccentButton|SubtleButton)Style\}", (string?)e.Attribute("Style") ?? "");
                foreach (var a in e.Attributes().Where(a => a.Name.LocalName is "Padding" or "BorderThickness" or
                    "CornerRadius" or "FontWeight" or "FontSize" or "Opacity" or "Background" or "Foreground" or "BorderBrush"))
                    Assert.True(a.Value.StartsWith('{'), $"{caminho} {e.Name.LocalName} {a}");
                if (e.Name.LocalName.EndsWith("Button", StringComparison.Ordinal))
                    Assert.False(e.Attributes().Any(a => a.Name.LocalName is "Height" or "MinHeight" && a.Value == "32"), $"{caminho} {e}");
            }
        }
    }

    [Fact]
    public void variantes_e_controles_internos_recebem_as_regras_gerais()
    {
        var carga = Ler("App.xaml").Descendants().ToList();
        var formas = carga.Single(e => e.Name.LocalName == "FormasDoMotor");
        Assert.True(carga.IndexOf(formas) < carga.FindIndex(e => (string?)e.Attribute("Source") == Ordem[0]));
        var motor = Ler(Ordem[0]);
        foreach (var estilo in Estilos(motor).Where(e => ((string?)e.Attribute(Chave))?.StartsWith("PmvniBase") == true))
            Assert.Contains(estilo.Elements(), e => (string?)e.Attribute("Property") == "Opacity" &&
                (string?)e.Attribute("Value") == "{StaticResource PmvniOpacidadeControle}");
        foreach (var estilo in Ordem.SelectMany(a => Estilos(Ler(a))))
        {
            if ((string?)estilo.Attribute("TargetType") is not ("Button" or "ToggleButton" or "DropDownButton" or
                "AppBarButton" or "AppBarToggleButton" or "HyperlinkButton" or "RepeatButton" or "SplitButton")) continue;
            foreach (var raio in estilo.Elements().Where(e => (string?)e.Attribute("Property") == "CornerRadius"))
                Assert.Matches(@"^\{(?:Static|Theme)Resource PmvniRaio(?:Botao\w*|Faixa|ItemTrilho|Seletor\w+)\}$",
                    (string)raio.Attribute("Value")!);
        }
    }

    [Fact]
    public void medidas_compartilhadas_acrilico_e_pilulas_seguem_os_temas()
    {
        var motor = Ler(Ordem[0]);
        XElement Valor(string chave) => motor.Elements().Single(e => (string?)e.Attribute(Chave) == chave);
        Assert.Equal(32, (int)Valor("PmvniAlturaControle"));
        Assert.True((int)Valor("ControlCornerRadius") > 0);
        Assert.Equal("PmvniRaioBotao", (string?)Valor("PmvniRaioFaixa").Attribute("ResourceKey"));
        Assert.Contains("PmvniTonalFundo", Valor("PmvniPilulaVerde").ToString());
        Assert.Contains("PmvniTonalTexto", Valor("PmvniTituloPilula").ToString());
        Assert.Contains(Valor("PmvniTituloPilula").Elements(), s =>
            (string?)s.Attribute("Property") == "FontWeight" && (string?)s.Attribute("Value") == "{StaticResource PmvniPesoNegrito}");
        var cores = Ler("Recursos/IconesModulos.xaml");
        foreach (var tema in new[] { "Light", "Dark", "HighContrast" })
        {
            var d = cores.Descendants().Single(e => (string?)e.Attribute(Chave) == tema);
            foreach (var nome in new[] { "PmvniTonalTexto", "PmvniTonalFundo", "PmvniAcrilicoFlutuante", "PmvniAcrilicoMenu", "VidroCorreio" })
                Assert.Contains(d.Elements(), e => (string?)e.Attribute(Chave) == nome);
        }
    }

    [Fact]
    public void formato_e_identidade_da_referencia_se_propagam_sem_aumentar_a_linha()
    {
        var motor = Ler(Ordem[0]);
        XElement Valor(string chave) => motor.Elements().Single(e => (string?)e.Attribute(Chave) == chave);
        Assert.Equal("PmvniRaioBotaoPadrao", (string?)Valor("PmvniRaioBotao").Attribute("ResourceKey"));
        Assert.Equal((double)Valor("PmvniAlturaControle") / 2, (double)Valor("PmvniRaioPilula"));
        Assert.True((double)Valor("PmvniRaioCartao") > (double)Valor("ControlCornerRadius"));
        Assert.DoesNotContain("PmvniCabecalhoPilula", Ler("Paginas/PaginaNovoRelatorio.xaml").ToString());
        Assert.Contains("PmvniPesoNegrito", Valor("PmvniTituloLivre").ToString());
        Assert.Contains("TextFillColorPrimaryBrush", Valor("PmvniTituloLivre").ToString());
        foreach (var nome in new[] { "MenuFlyoutItem", "MenuFlyoutSubItem", "RadioMenuFlyoutItem", "ToggleMenuFlyoutItem" })
            Assert.Contains(Valor("PmvniBase" + nome).Elements(), s =>
                (string?)s.Attribute("Property") == "local:Movimento.ItemMenu" && (string?)s.Attribute("Value") == "True");
        foreach (var nome in new[] { "PmvniTituloSecao", "PmvniTituloBlocoStyle", "PmvniTituloPaginaStyle" })
            Assert.Equal("{StaticResource PmvniTituloLivre}", (string?)Estilos(Ler(Ordem[1]))
                .Single(e => (string?)e.Attribute(Chave) == nome).Attribute("BasedOn"));
        var claro = Ler("Recursos/IconesModulos.xaml").Descendants().Single(e => (string?)e.Attribute(Chave) == "Light");
        string? Cor(string nome) => (string?)claro.Elements().Single(e => (string?)e.Attribute(Chave) == nome).Attribute("Color");
        Assert.NotEqual(Cor("AccentButtonBackground"), Cor("PmvniTonalFundo"));
        Assert.NotEqual(Cor("AccentButtonBackground"), Cor("AccentButtonForeground"));
    }

    [Fact]
    public void campos_calendario_pesquisa_e_soltura_usam_as_mesmas_regras()
    {
        var motor = Ler(Ordem[0]);
        XElement Valor(string chave) => motor.Elements().Single(e => (string?)e.Attribute(Chave) == chave);
        Assert.Contains("PmvniBaseCalendarView", Valor("PmvniBaseCalendarDatePicker").ToString());
        Assert.Contains("PmvniTipoLeitura", Valor("PmvniBaseCalendarView").ToString());
        Assert.Contains("TextControlBackground", Valor("PmvniBaseTextBox").ToString());
        var busca = Estilos(Ler(Ordem[1])).Single(s => (string?)s.Attribute(Chave) == "PmvniCampoPesquisa");
        Assert.Contains("PmvniRaioPesquisa", busca.ToString());
        var area = Ler("Controles/LinhaCategoriaAnexos.xaml");
        Assert.Contains("PmvniFundoSoltura", area.ToString());
        Assert.Contains("PmvniRaioSoltura", area.ToString());
        var destino = area.Descendants().Single(e => (string?)e.Attribute("AllowDrop") == "True");
        Assert.Equal("1", (string?)destino.Attribute("Grid.Row"));
        Assert.Null(destino.Parent!.Attribute("ColumnDefinitions"));
        Assert.Equal("{StaticResource PmvniAlturaSoltura}", (string?)destino.Elements().First().Attribute("MinHeight"));
        Assert.True((double)Valor("PmvniAlturaSoltura") >= 100);
        foreach (var tema in new[] { "Light", "Dark", "HighContrast" })
        {
            var cores = Ler("Recursos/IconesModulos.xaml").Descendants().Single(e => (string?)e.Attribute(Chave) == tema);
            foreach (var nome in new[] { "ToggleSwitchFillOff", "ToggleSwitchKnobFillOff", "ToggleSwitchFillOn",
                     "PmvniContornoAtivo", "PmvniFundoPesquisa", "TextControlBorderBrushFocused", "PmvniBordaSoltura" })
                Assert.Single(cores.Elements(), e => (string?)e.Attribute(Chave) == nome);
        }
    }

    [Fact]
    public void escala_de_texto_de_menu_e_de_glifo_tem_uma_unica_origem()
    {
        var tipos = Ler("Interface/Tipografia.xaml").Elements().ToDictionary(e => e.Attribute(Chave)!.Value);
        Assert.Equal("Bold", tipos["PmvniPesoNegrito"].Value);
        Assert.Equal("PmvniTipoLeitura", (string?)tipos["PmvniTipoMenu"].Attribute("ResourceKey"));
        Assert.Equal("PmvniTipoCorpo", (string?)tipos["PmvniTipoBotao"].Attribute("ResourceKey"));
        Assert.Equal(16, (int)tipos["PmvniGlifo16"]);
        var hierarquia = new[] { "Pagina", "TituloFaixa", "Secao", "Bloco", "Corpo", "Detalhe", "Legenda", "Indicador" }
            .Select(nivel => (double)tipos["PmvniTipo" + nivel]).ToArray();
        for (int i = 1; i < hierarquia.Length; i++) Assert.True(hierarquia[i - 1] > hierarquia[i]);

        foreach (var arquivo in Directory.EnumerateFiles(App, "*.xaml", SearchOption.AllDirectories))
        {
            var caminho = Path.GetRelativePath(App, arquivo).Replace('\\', '/');
            if (caminho.StartsWith("obj/") || caminho.StartsWith("bin/") ||
                caminho is "Interface/Tipografia.xaml" or "Recursos/IconesModulos.xaml") continue;
            foreach (var elemento in Ler(arquivo).Descendants())
            {
                foreach (var prop in new[] { "FontSize", "FontWeight", "FontFamily", "LineHeight" })
                {
                    var valor = (string?)elemento.Attribute("Property") == prop ?
                        (string?)elemento.Attribute("Value") : (string?)elemento.Attribute(prop);
                    if (valor != null) Assert.True(valor.StartsWith('{'), $"{caminho} {prop}={valor}");
                }
            }
        }
    }

    [Fact]
    public void menus_flyouts_janelas_e_superficies_passam_pelo_motor_central()
    {
        var motor = Ler(Ordem[0]);
        foreach (var chave in new[] { "PmvniSuperficieElevada", "PmvniSuperficieCartao", "PmvniSuperficieCartaoElevado",
            "PmvniSuperficiePainel", "PmvniSuperficieMenu", "PmvniSuperficieFlutuante", "PmvniPainelFlutuante" })
            Assert.Single(motor.Elements(), e => (string?)e.Attribute(Chave) == chave);

        var estilos = Ler(Ordem[1]);
        var etiqueta = Estilos(estilos).Single(e => (string?)e.Attribute(Chave) == "PmvniEtiquetaSituacaoStyle");
        Assert.Contains("ContornoDoBotao", etiqueta.ToString());

        foreach (var arquivo in Directory.EnumerateFiles(App, "*.cs", SearchOption.AllDirectories))
        {
            var caminho = Path.GetRelativePath(App, arquivo).Replace('\\', '/');
            if (caminho.StartsWith("obj/") || caminho.StartsWith("bin/") || caminho == "Interface/PartesDoMotor.cs") continue;
            var codigo = File.ReadAllText(arquivo);
            Assert.DoesNotMatch(@"\bnew\s+(?:MenuFlyout|Flyout)\b", codigo);
        }

        foreach (var janela in new[] { "Figuras/JanelaFigura.cs", "Figuras/JanelaPrancha.cs", "Despachos/JanelaAprovacao.cs",
            "Impressao/JanelaImpressao.cs", "Sites/JanelaPopupSite.cs", "MainWindow.Bci.cs", "Correio/Composicao/Compositor.cs" })
            Assert.Contains("JanelaDoMotor.", File.ReadAllText(Path.Combine(App, janela)));
    }
}
