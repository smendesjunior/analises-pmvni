using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class CoberturaVisualTestes
{
    static readonly string App = Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App");
    static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    static XElement Ler(string arquivo) => XDocument.Load(Path.Combine(App, arquivo)).Root!;

    [Fact]
    public void familias_da_interface_tem_base_com_propriedades_e_estilo_implicito()
    {
        // Inventário independente do dicionário. Inclui controles montados só em C#.
        const string inventario = """
            Button ToggleButton ToggleSwitch DropDownButton AppBarButton AppBarToggleButton HyperlinkButton
            SplitButton RepeatButton CheckBox RadioButton RadioButtons TextBox ComboBox NumberBox ListViewItem
            AutoSuggestBox PasswordBox RichEditBox ComboBoxItem Slider ProgressBar ProgressRing Expander InfoBar
            ListView GridView GridViewItem TreeView TreeViewItem SelectorBar SelectorBarItem NavigationView
            NavigationViewItem TabView TabViewItem CommandBar MenuFlyoutItem MenuFlyoutSubItem ToggleMenuFlyoutItem
            RadioMenuFlyoutItem CalendarView CalendarDatePicker DatePicker TimePicker ColorPicker RatingControl
            TeachingTip ScrollViewer PersonPicture ContentControl ItemsRepeater WebView2 AppBarElementContainer
            AppBarSeparator MenuFlyoutSeparator ToolTip ContentDialog FlyoutPresenter MenuFlyoutPresenter
            CommandBarOverflowPresenter
            """;
        var bases = Ler("Interface/Motor.xaml").Elements().Where(e => e.Name.LocalName == "Style").ToArray();
        var conjunto = bases.Concat(Ler("Estilos.xaml").Elements()).Concat(Ler("Interface/Variantes.xaml").Elements());
        var implicitos = conjunto.Where(e => e.Name.LocalName == "Style" && e.Attribute(X + "Key") == null)
            .Select(e => (string)e.Attribute("TargetType")!).ToHashSet();
        foreach (string nome in inventario.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var estilo = Assert.Single(bases, e => (string?)e.Attribute(X + "Key") == "PmvniBase" + nome);
            Assert.Equal(nome, (string?)estilo.Attribute("TargetType"));
            Assert.Contains(nome, implicitos);
            Assert.True(estilo.Elements().Any(e => (string?)e.Attribute("Property") != "Opacity"),
                $"O estilo de {nome} só propaga opacidade.");
        }
    }

    [Fact]
    public void busca_e_trilho_conservam_o_destaque_no_motor()
    {
        var estilos = Ler("Estilos.xaml").Elements().Where(e => e.Attribute(X + "Key") != null)
            .ToDictionary(e => (string)e.Attribute(X + "Key")!);
        foreach (string alvo in new[] { "PmvniMolduraPesquisa", "PmvniCampoPesquisa" })
            Assert.Contains(estilos[alvo].Elements(), e => (string?)e.Attribute("Value") == "{ThemeResource PmvniBordaPesquisa}");
        Assert.Contains("PmvniAcrilicoMenu", estilos["PmvniResultadosPesquisa"].ToString());
        Assert.Contains("PmvniRaioItemMenu", estilos["PmvniResultadoPesquisa"].ToString());
        Assert.Contains("PmvniContornoAtivo", estilos["PmvniLupaPesquisa"].ToString());
        var janela = Ler("MainWindow.xaml");
        var campo = janela.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "MolduraPesquisa");
        Assert.Equal("{StaticResource PmvniMolduraPesquisa}", (string?)campo.Attribute("Style"));
        Assert.Null(campo.Attribute("BorderBrush"));
        Assert.Contains(campo.Descendants(), e => (string?)e.Attribute(X + "Name") == "FocoPesquisa");
        var trilho = Ler("Controles/Trilho.xaml");
        var selecao = trilho.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "DestaqueDaSelecao");
        Assert.Equal("{StaticResource PmvniTrilhoFundoAtivoStyle}", (string?)Assert.Single(selecao.Elements()).Attribute("Style"));
        Assert.Contains("PmvniContornoAtivo", estilos["PmvniTrilhoItemStyle"].ToString());
    }
}
