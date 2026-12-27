using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class MenusDoMotorTestes
{
    static readonly XName Chave = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Key";
    static XElement Ler(string nome) =>
        XDocument.Load(Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App", nome)).Root!;
    static XElement Recurso(XElement dicionario, string chave) =>
        dicionario.Elements().Single(e => (string?)e.Attribute(Chave) == chave);
    static string? Valor(XElement estilo, string propriedade) =>
        (string?)estilo.Elements().Single(e => (string?)e.Attribute("Property") == propriedade).Attribute("Value");

    [Fact]
    public void curvas_de_menu_e_seletor_descontam_a_margem_do_modelo_do_winui()
    {
        var motor = Ler("Interface/Motor.xaml");
        int diferenca = (int)Recurso(motor, "PmvniRaioMenu") - (int)Recurso(motor, "PmvniRaioItemMenu");
        int borda = (int)Recurso(motor, "PmvniBorda");
        // Margens do WinUI 1.8. O ComboBox tem mais 4 DIP verticais no ItemsPresenter.
        foreach (var (chave, x, y) in new[] { ("PmvniRecuoMenu", 4, 2), ("ComboBoxDropdownBorderPadding", 5, 6) })
        {
            var recuo = Recurso(motor, chave).Value.Split(',').Select(int.Parse).ToArray();
            Assert.Equal(diferenca, borda + x + recuo[0]);
            Assert.Equal(diferenca, borda + y + recuo[1]);
        }
        Assert.Equal("PmvniRaioMenu", (string?)Recurso(motor, "OverlayCornerRadius").Attribute("ResourceKey"));
        Assert.Equal("PmvniRaioItemMenu", (string?)Recurso(motor, "ListViewItemCornerRadius").Attribute("ResourceKey"));
        Assert.Equal(diferenca, borda + (int)Recurso(motor, "PmvniRecuoMenuNumerico"));
    }

    [Fact]
    public void calendario_flutuante_preserva_a_moldura_sem_sobrepor_o_fundo_de_cartao()
    {
        var motor = Ler("Interface/Motor.xaml");
        var painel = Recurso(motor, "PmvniCalendarioMenu");
        Assert.Equal("{StaticResource PmvniBaseFlyoutPresenter}", (string?)painel.Attribute("BasedOn"));
        Assert.Equal("{StaticResource PmvniSemRecuo}", Valor(painel, "Padding"));
        Assert.Equal("{StaticResource PmvniBaseCalendarViewFlutuante}",
            Valor(Recurso(motor, "PmvniBaseCalendarDatePicker"), "CalendarViewStyle"));
        var calendario = Recurso(motor, "PmvniBaseCalendarViewFlutuante");
        Assert.Equal("{StaticResource PmvniBaseCalendarView}", (string?)calendario.Attribute("BasedOn"));
        Assert.Equal("{StaticResource PmvniRaioMenu}", Valor(calendario, "CornerRadius"));
        Assert.Equal("{StaticResource PmvniFundoTransparente}", Valor(calendario, "Background"));
        Assert.Equal("{StaticResource PmvniSemRecuo}", Valor(calendario, "BorderThickness"));
    }

    [Fact]
    public void seletores_de_hora_e_data_usam_a_superficie_e_os_comandos_do_menu()
    {
        var motor = Ler("Interface/Motor.xaml");
        foreach (var tipo in new[] { "TimePickerFlyoutPresenter", "DatePickerFlyoutPresenter" })
        {
            var estilo = Recurso(motor, "PmvniBase" + tipo);
            Assert.Equal("{StaticResource PmvniRaioMenu}", Valor(estilo, "CornerRadius"));
            Assert.Equal("{ThemeResource PmvniAcrilicoMenu}", Valor(estilo, "Background"));
            Assert.Equal("{ThemeResource PmvniBordaMenu}", Valor(estilo, "BorderBrush"));
            Assert.Equal("True", Valor(estilo, "local:Movimento.Menu"));
            Assert.Equal("True", Valor(estilo, "local:PartesDoMotor.Integrar"));
            Assert.DoesNotContain(estilo.Descendants(), e => e.Name.LocalName == "ControlTemplate");
        }
    }

    [Fact]
    public void seletores_e_mais_comandos_mantem_modelos_nativos_e_movimento_do_motor()
    {
        var motor = Ler("Interface/Motor.xaml");
        foreach (var tipo in new[] { "ComboBoxItem", "MenuFlyoutItem", "MenuFlyoutSubItem", "ToggleMenuFlyoutItem", "RadioMenuFlyoutItem" })
        {
            var item = Recurso(motor, "PmvniBase" + tipo);
            Assert.Equal($"{{StaticResource Default{tipo}Style}}", (string?)item.Attribute("BasedOn"));
            Assert.Equal("{StaticResource PmvniRaioItemMenu}", Valor(item, "CornerRadius"));
            Assert.Equal("True", Valor(item, "local:Movimento.ItemMenu"));
        }
        Assert.Equal("{StaticResource PmvniItemSugestaoMenu}", Valor(Recurso(motor, "PmvniBaseAutoSuggestBox"), "ItemContainerStyle"));
        Assert.Equal("True", Valor(Recurso(motor, "PmvniItemSugestaoMenu"), "local:Movimento.ItemMenu"));
        Assert.Equal("{StaticResource PmvniBaseCommandBarOverflowPresenter}", Valor(Recurso(motor, "PmvniBaseCommandBar"), "CommandBarOverflowPresenterStyle"));
        foreach (var tipo in new[] { "Button", "DropDownButton", "AppBarButton", "AppBarToggleButton" })
            Assert.Equal("True", Valor(Recurso(motor, "PmvniBase" + tipo), "local:Movimento.Pressao"));
    }

    [Fact]
    public void grupos_itens_e_superficies_passam_pelo_motor_sem_copiar_modelos()
    {
        var motor = Ler("Interface/Motor.xaml");
        foreach (var tipo in new[] { "RadioButtons", "TreeViewItem", "PersonPicture", "ToolTip", "MenuFlyoutSeparator",
                     "AppBarSeparator", "AppBarElementContainer", "ContentDialog", "ContentControl", "ItemsRepeater", "WebView2" })
        {
            var estilo = Recurso(motor, "PmvniBase" + tipo);
            Assert.Equal(tipo, (string?)estilo.Attribute("TargetType"));
            Assert.Equal("{StaticResource PmvniOpacidadeControle}", Valor(estilo, "Opacity"));
            Assert.DoesNotContain(estilo.Descendants(), e => e.Name.LocalName == "ControlTemplate");
        }
    }

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public void superficies_dos_seletores_usam_o_material_de_menu_do_tema(string tema)
    {
        var cores = Ler("Recursos/IconesModulos.xaml").Descendants().Single(e => (string?)e.Attribute(Chave) == tema);
        foreach (var controle in new[] { "ComboBoxDropDown", "AutoSuggestBoxSuggestionsList", "NumberBoxPopup" })
        {
            Assert.Equal("PmvniAcrilicoMenu", (string?)Recurso(cores, controle + "Background").Attribute("ResourceKey"));
            Assert.Equal("PmvniBordaMenu", (string?)Recurso(cores, controle + "BorderBrush").Attribute("ResourceKey"));
        }
        var fundo = Recurso(cores, "PmvniAcrilicoMenu");
        if (tema == "HighContrast") Assert.Equal("{ThemeResource SystemColorWindowColor}", (string?)fundo.Attribute("Color"));
        else Assert.NotNull(fundo.Attribute("FallbackColor"));
    }
}
