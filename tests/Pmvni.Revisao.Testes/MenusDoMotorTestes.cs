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

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [InlineData("HighContrast")]
    public void cartoes_de_edicao_deixam_ver_o_material_unico_da_janela(string tema)
    {
        var recursos = Ler("Recursos/IconesModulos.xaml").Descendants().Single(e => (string?)e.Attribute(Chave) == tema);
        var estilos = Ler("Estilos.xaml");
        foreach (var chave in new[] { "PmvniJanelaLinha", "PmvniCartaoProcesso" })
            Assert.Equal("{ThemeResource PmvniCartaoSobreVidro}", Valor(Recurso(estilos, chave), "Background"));
        var cartao = Recurso(recursos, "PmvniCartaoSobreVidro");
        foreach (var chave in new[] { "PmvniAcrilicoFlutuante", "PmvniAcrilicoMenu", "VidroCorreio" })
        {
            var fundo = Recurso(recursos, chave);
            if (tema == "HighContrast")
            {
                Assert.Equal("{ThemeResource SystemColorWindowColor}", (string?)fundo.Attribute("Color"));
                Assert.Equal("{ThemeResource SystemColorWindowColor}", (string?)cartao.Attribute("Color"));
                continue;
            }
            if (chave == "PmvniAcrilicoMenu")
            {
                Assert.Equal("DesfoqueDoFundo", fundo.Name.LocalName);
                Assert.Equal(tema, fundo.Attribute("TemaMenu")!.Value);
                var baseMenu = fundo.Attribute("BaseAmostra")!.Value;
                Assert.Equal(baseMenu[1..3], baseMenu[3..5]);
                Assert.Equal(baseMenu[1..3], baseMenu[5..7]);
                Assert.NotNull(fundo.Attribute("FallbackColor"));
                continue;
            }
            Assert.Equal("AcrylicBrush", fundo.Name.LocalName);
            Assert.Matches("^#[0-9A-F]{6}$", fundo.Attribute("FallbackColor")!.Value);
            Assert.InRange((double)fundo.Attribute("TintLuminosityOpacity")!, .1, .38);
            Assert.InRange((double)fundo.Attribute("TintOpacity")!, .03, .17);
            Assert.InRange(Convert.ToInt32(cartao.Attribute("Color")!.Value.Substring(1, 2), 16), 60, 110);
            foreach (var tinta in new[] { fundo.Attribute("TintColor")!, fundo.Attribute("FallbackColor")!, cartao.Attribute("Color")! })
            {
                var rgb = tinta.Value[^6..];
                var canais = new[] { 0, 2, 4 }.Select(i => Convert.ToByte(rgb.Substring(i, 2), 16)).ToList();
                Assert.InRange(canais.Max() - canais.Min(), 0, 8);
            }
        }
    }

    [Fact]
    public void pastas_lista_e_cabecalho_do_correio_usam_o_mesmo_material_do_motor()
    {
        var correio = Ler("Correio/PaginaCorreio.xaml");
        var nome = Chave.Namespace + "Name";
        foreach (var painel in new[] { "Lateral", "PainelLista", "CabConversa" })
        {
            var elemento = correio.Descendants().Single(e => (string?)e.Attribute(nome) == painel);
            Assert.Equal(painel == "PainelLista" ? "{ThemeResource PmvniVidroCartao}" : "{ThemeResource PmvniVidroPainel}", (string?)elemento.Attribute("Background"));
        }
        Assert.DoesNotContain(correio.Descendants(), e => e.Name.LocalName == "AcrylicBrush");
    }

    [Fact]
    public void dicas_e_menus_compartilham_o_vidro_e_a_borda_neutra_do_motor()
    {
        var balao = Recurso(Ler("Estilos.xaml"), "PmvniBalao").Elements().Single();
        Assert.Equal("FlyoutPresenter", balao.Name.LocalName);
        Assert.Equal("{StaticResource PmvniBaseFlyoutPresenter}", (string?)balao.Attribute("Style"));
        var menu = Recurso(Ler("Interface/Motor.xaml"), "PmvniBaseMenuFlyoutPresenter");
        var apresentador = Recurso(Ler("Interface/Motor.xaml"), "PmvniBaseFlyoutPresenter");
        var web = Recurso(Ler("Estilos.xaml"), "PmvniFaixaWeb");
        foreach (var propriedade in new[] { "Background", "BorderBrush" })
        {
            Assert.Null(balao.Attribute(propriedade));
            Assert.Equal(Valor(menu, propriedade), Valor(apresentador, propriedade));
            Assert.Equal(Valor(menu, propriedade), Valor(web, propriedade));
        }
        foreach (var tema in new[] { "Light", "Dark" })
        {
            var cores = Ler("Recursos/IconesModulos.xaml").Descendants().Single(e => (string?)e.Attribute(Chave) == tema);
            var rgb = Recurso(cores, "PmvniBordaMenu").Attribute("Color")!.Value[^6..];
            Assert.Equal(rgb[..2], rgb[2..4]);
            Assert.Equal(rgb[..2], rgb[4..]);
        }
    }

    [Fact]
    public void tema_escuro_conserva_as_acoes_do_claro_e_os_fundos_neutros()
    {
        var cores = Ler("Recursos/IconesModulos.xaml");
        var claro = cores.Descendants().Single(e => (string?)e.Attribute(Chave) == "Light");
        var escuro = cores.Descendants().Single(e => (string?)e.Attribute(Chave) == "Dark");
        foreach (var chave in new[] { "PmvniAcaoUI", "PmvniBordaAcaoUI", "PmvniNavegacaoAtiva", "PmvniTextoNavegacaoAtiva", "PmvniBrilho" })
            Assert.True(XNode.DeepEquals(Recurso(claro, chave), Recurso(escuro, chave)), chave);
        foreach (var tema in new[] { claro, escuro })
        {
            var tons = Recurso(tema, "PmvniAcaoUI").Elements().Select(e => e.Attribute("Color")!.Value).ToArray();
            Assert.True(tons.Length >= 2);
            foreach (var estado in new[] { "", "PointerOver", "Pressed" })
            {
                var texto = Recurso(tema, "AccentButtonForeground" + estado).Attribute("Color")!.Value;
                Assert.Equal("#FFFFFF", texto);
            }
        }
        foreach (var estado in new[] { "", "PointerOver", "Pressed" })
        {
            // Os interruptores ligados seguem o verde institucional dos botões, com pino branco nos dois temas.
            foreach (var tema in new[] { claro, escuro })
            {
                var baseOn = Recurso(tema, "ToggleSwitchFillOn" + estado).Attribute("Color")!.Value;
                var pino = Recurso(tema, "ToggleSwitchKnobFillOn" + estado).Attribute("Color")!.Value;
                int r = Convert.ToInt32(baseOn[1..3], 16);
                int g = Convert.ToInt32(baseOn[3..5], 16);
                int b = Convert.ToInt32(baseOn[5..7], 16);
                Assert.True(g > r && g > b, $"ToggleSwitchFillOn{estado} deve seguir o verde institucional ({baseOn}).");
                Assert.Equal("#FFFFFF", pino);
            }
        }
        foreach (var item in new[] { "PmvniTonalTexto", "PmvniTonalFundo", "PmvniTonalBorda", "PmvniTonalFundoSobre" })
        {
            var rgb = Recurso(escuro, item).Attribute("Color")!.Value[^6..];
            int verde = Convert.ToInt32(rgb[2..4], 16);
            Assert.True(verde > Convert.ToInt32(rgb[..2], 16) && verde > Convert.ToInt32(rgb[4..], 16), item);
        }
        foreach (var item in new[] { "PmvniFundoPesquisa", "PmvniBordaPesquisa", "PmvniFundoSoltura", "PmvniBordaSoltura",
            "TextControlBackground", "TextControlBackgroundFocused", "TextControlBackgroundPointerOver", "TextControlBorderBrush",
            "ButtonBackground", "ToggleButtonBackground", "CardBackgroundFillColorDefaultBrush", "PmvniSuperficieSuave",
            "ContentDialogSmokeFill" })
        {
            var rgb = Recurso(escuro, item).Attribute("Color")!.Value[^6..];
            Assert.True(rgb[..2] == rgb[2..4] && rgb[2..4] == rgb[4..], item + " tem tinta colorida.");
        }
    }

    [Fact]
    public void amostra_do_acrilico_iguala_papel_e_margem_sem_perder_a_tinta()
    {
        // Margem, borda semitransparente, papel, fotografia, cor translúcida e texto preto.
        byte[] origem = [0,0,0,0, 126,126,126,126, 255,255,255,255, 216,54,89,255, 92,42,80,112, 0,0,0,255];
        var amostra = origem.ToArray();
        Pmvni.App.AmostraDoPapel.RetirarBranco(amostra);
        Assert.All(amostra[..12], canal => Assert.Equal(0, canal));
        Assert.Equal(new byte[] { 162,0,35,201, 50,0,38,70, 0,0,0,255 }, amostra[12..]);
        for (var i = 0; i < origem.Length; i += 4)
            for (var canal = i; canal < i + 3; canal++)
                Assert.Equal(origem[canal] + 255 - origem[i + 3], amostra[canal] + 255 - amostra[i + 3]);
    }

    [Fact]
    public void papel_branco_tem_correcao_neutra_so_sob_o_acrilico_escuro()
    {
        var amostra = Ler("Paginas/PaginaRelatorios.xaml").Descendants()
            .Single(e => (string?)e.Attribute(Chave.Namespace + "Name") == "FundoDaJanelaGrupo");
        Assert.Equal("{StaticResource PmvniRaioJanelaGrupo}", (string?)amostra.Parent!.Attribute("CornerRadius"));
        Assert.Equal(new[] { "{StaticResource PmvniDesfoqueDoFundo}", "{ThemeResource PmvniContrasteSobrePapel}" },
            amostra.Elements().Attributes("Background").Select(a => a.Value).ToArray());
        var cores = Ler("Recursos/IconesModulos.xaml");
        string Contraste(string tema) => Recurso(cores.Descendants().Single(e => (string?)e.Attribute(Chave) == tema),
            "PmvniContrasteSobrePapel").Attribute("Color")!.Value;
        Assert.Equal("Transparent", Contraste("Light"));
        Assert.Equal("Transparent", Contraste("HighContrast"));
        var escuro = Contraste("Dark");
        Assert.Matches("^#[0-9A-F]{8}$", escuro);
        Assert.InRange(Convert.ToInt32(escuro[1..3], 16), 144, 170);
        Assert.InRange(Convert.ToInt32(escuro[3..5], 16), 20, 36);
        Assert.Equal(escuro[3..5], escuro[5..7]);
        Assert.Equal(escuro[3..5], escuro[7..9]);
    }

    [Fact]
    public void moldura_e_recorte_do_relatorio_tem_o_mesmo_raio_e_folga_para_acoes()
    {
        var janela = Ler("Paginas/PaginaRelatorios.xaml").Descendants()
            .Single(e => (string?)e.Attribute(Chave.Namespace + "Name") == "JanelaGrupo");
        var camadas = janela.Elements().Where(e => e.Name.LocalName == "Border").ToArray();
        Assert.Equal(2, camadas.Length);
        Assert.Single(camadas, c => (string?)c.Attribute("Style") == "{StaticResource PmvniSuperficieFlutuante}");
        var motor = Ler("Interface/Motor.xaml");
        var superficieFlutuante = Recurso(motor, "PmvniSuperficieFlutuante");
        Assert.Equal("{StaticResource PmvniSuperficieElevada}", (string?)superficieFlutuante.Attribute("BasedOn"));
        Assert.Contains(Recurso(motor, "PmvniSuperficieElevada").Descendants(), e => e.Name.LocalName == "ThemeShadow");
        Assert.All(camadas, c => Assert.Equal("{StaticResource PmvniRaioJanelaGrupo}", (string?)c.Attribute("CornerRadius")));
        var externo = (int)Recurso(motor, "PmvniRaioJanelaGrupo");
        var acao = (int)Recurso(Ler("Interface/FormasDoMotor.xaml"), "PmvniRaioBotaoPadrao");
        Assert.InRange(externo - acao, 16, 22);
    }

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
