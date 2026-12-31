using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class CoberturaVisualTestes
{
    static readonly string App = Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App");
    static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    static XElement Ler(string arquivo) => XDocument.Load(Path.Combine(App, arquivo)).Root!;
    static XElement Recurso(XElement dicionario, string chave) =>
        dicionario.Elements().Single(e => (string?)e.Attribute(X + "Key") == chave);
    static string Valor(XElement estilo, string propriedade) =>
        estilo.Elements().Single(e => (string?)e.Attribute("Property") == propriedade).Attribute("Value")!.Value;

    [Fact]
    public void mapa_miniaturas_e_dialogos_preservam_o_acrilico_nativo_sob_o_conteudo()
    {
        var motor = Ler("Interface/Motor.xaml");
        var mapa = Recurso(Ler("Estilos.xaml"), "PmvniPainelMapa");
        Assert.Equal("{StaticResource PmvniPainelFlutuante}", (string?)mapa.Attribute("BasedOn"));
        foreach (var chave in new[] { "PmvniPainelFlutuante", "PmvniSuperficieFlutuante", "PmvniBaseContentDialog" })
        {
            var estilo = Recurso(motor, chave);
            Assert.Equal("{ThemeResource PmvniAcrilicoFlutuante}", Valor(estilo, "Background"));
            Assert.Equal("{StaticResource PmvniRaioJanelaFlutuante}", Valor(estilo, "CornerRadius"));
        }
    }

    [Fact]
    public void paineis_e_selecao_usam_o_mesmo_material_nos_tres_temas()
    {
        var motor = Ler("Interface/Motor.xaml");
        Assert.Equal("{ThemeResource PmvniVidroPainel}", Valor(Recurso(motor, "PmvniSuperficiePainel"), "Background"));
        Assert.Equal("{ThemeResource PmvniVidroCartao}", Valor(Recurso(motor, "PmvniSuperficieCartaoElevado"), "Background"));
        Assert.Equal("{StaticResource PmvniRaioNavegacao}", Valor(Recurso(motor, "PmvniBaseNavigationViewItem"), "CornerRadius"));
        var paletas = Ler("Recursos/IconesModulos.xaml").Elements().Single(e => e.Name.LocalName.EndsWith(".ThemeDictionaries"));
        foreach (var nome in new[] { "Light", "Dark", "HighContrast" })
        {
            var paleta = Recurso(paletas, nome);
            Assert.Equal("PmvniNavegacaoAtiva", (string?)Recurso(paleta, "NavigationViewItemBackgroundSelected").Attribute("ResourceKey"));
            Assert.Equal("PmvniTextoNavegacaoAtiva", (string?)Recurso(paleta, "NavigationViewItemForegroundSelected").Attribute("ResourceKey"));
            foreach (var chave in new[] { "PmvniVidroCartao", "PmvniVidroPainel" })
            {
                var tinta = Recurso(paleta, chave);
                if (nome == "HighContrast") Assert.Equal("{ThemeResource SystemColorWindowColor}", (string?)tinta.Attribute("Color"));
                else if (nome == "Dark")
                {
                    Assert.Equal("SolidColorBrush", tinta.Name.LocalName);
                    Assert.Matches("^#[0-9A-Fa-f]{6}$", tinta.Attribute("Color")!.Value);
                }
                else Assert.True(tinta.Elements().Count(p => p.Name.LocalName == "GradientStop") >= 2);
            }
        }
    }

    [Theory]
    [InlineData("Paginas/PaginaRelatorios.xaml", "AbasPainel")]
    [InlineData("Paginas/PaginaLegislacao.xaml", "AbasPainel")]
    [InlineData("Paginas/PaginaLegislacao.xaml", "ModoLeitura")]
    [InlineData("Correio/PaginaCorreio.xaml", "Prioridades")]
    public void seletores_locais_preservam_o_componente_compartilhado(string arquivo, string nome)
    {
        var seletor = Ler(arquivo).Descendants().Single(e => (string?)e.Attribute(X + "Name") == nome);
        Assert.Equal("SelectorBar", seletor.Name.LocalName);
        Assert.Equal("{StaticResource PmvniSegmentos}", (string?)seletor.Attribute("Style"));
    }

    [Fact]
    public void conversa_seleciona_com_um_clique_e_abre_com_duplo_clique_ou_teclado()
    {
        var lista = Ler("Correio/PaginaCorreio.xaml").Descendants()
            .Single(e => e.Name.LocalName == "ListView" && (string?)e.Attribute(X + "Name") == "Lista");
        Assert.Equal("Single", (string?)lista.Attribute("SelectionMode"));
        Assert.Equal("False", (string?)lista.Attribute("IsItemClickEnabled"));
        Assert.Null(lista.Attribute("ItemClick"));
        foreach (var evento in new[] { "SelectionChanged", "DoubleTapped", "PreviewKeyDown", "RightTapped", "DragItemsStarting" })
            Assert.False(string.IsNullOrWhiteSpace((string?)lista.Attribute(evento)), evento);
        Assert.Contains("Enter", (string?)lista.Attribute("AutomationProperties.HelpText") ?? "");
    }

    [Fact]
    public void controles_de_entrada_compartilham_o_acabamento_do_texto()
    {
        var motor = Ler("Interface/Motor.xaml");
        var texto = Recurso(motor, "PmvniBaseTextBox");
        foreach (var nome in new[] { "PasswordBox", "RichEditBox", "ComboBox", "CalendarDatePicker", "DatePicker", "TimePicker" })
        {
            var estilo = Recurso(motor, "PmvniBase" + nome);
            foreach (var atributo in new[] { "FontFamily", "FontSize", "BorderBrush", "Background" })
                Assert.Equal(Valor(texto, atributo), Valor(estilo, atributo));
            if (nome is "PasswordBox" or "RichEditBox")
                Assert.Equal(Valor(texto, "SelectionHighlightColor"), Valor(estilo, "SelectionHighlightColor"));
        }
    }

    [Fact]
    public void os_cantos_e_as_elevacoes_dos_controles_vem_de_recursos_ou_do_modelo()
    {
        foreach (var arquivo in Directory.EnumerateFiles(App, "*.xaml", SearchOption.AllDirectories))
        {
            var caminho = Path.GetRelativePath(App, arquivo).Replace('\\', '/');
            if (caminho.StartsWith("obj/") || caminho.StartsWith("bin/")) continue;
            foreach (var e in Ler(caminho).DescendantsAndSelf())
            {
                var alvo = (string?)e.Attribute("Property") ?? (string?)e.Attribute("Target") ?? "";
                foreach (var a in e.Attributes())
                {
                    var propriedade = a.Name.LocalName == "Value" ? alvo : a.Name.LocalName;
                    if (propriedade != "CornerRadius" && !propriedade.Contains("Elevacao.Altura", StringComparison.Ordinal))
                        continue;
                    Assert.True(a.Value.StartsWith('{'), $"{caminho} {propriedade} {a.Value}");
                }
            }
        }
    }

    [Fact]
    public void monitor_e_correio_resolvem_suas_dependencias_sem_outra_pagina_aberta()
    {
        var carga = Ler("App.xaml").Descendants().Single(e => e.Name.LocalName == "ResourceDictionary.MergedDictionaries");
        var globais = carga.Elements().Select(e => (string?)e.Attribute("Source") ??
                (e.Name.LocalName == "FormasDoMotor" ? "Interface/FormasDoMotor.xaml" : null))
            .OfType<string>().SelectMany(a => Ler(a).Elements()).Attributes(X + "Key")
            .Select(a => a.Value).ToHashSet();
        foreach (var arquivo in new[] { "Recursos/MonitorNativo.xaml", "Correio/EstiloEmailRecursos.xaml",
                                       "Correio/Composicao/PainelDeEscrita.xaml" })
        {
            var pagina = Ler(arquivo);
            var locais = pagina.Descendants().Attributes(X + "Key").Select(a => a.Value).ToHashSet();
            const string inicio = "{StaticResource ";
            foreach (var a in pagina.Descendants().Attributes().Where(a => a.Value.StartsWith(inicio + "Pmvni", StringComparison.Ordinal)))
            {
                var chave = a.Value[inicio.Length..^1];
                Assert.True(globais.Contains(chave) || locais.Contains(chave), $"{arquivo} depende de {chave}");
            }
        }
    }

    [Fact]
    public void familias_da_interface_tem_base_com_propriedades_e_estilo_implicito()
    {
        // Inventário independente do dicionário. Inclui controles montados só em C#.
        const string inventario = """
            Button ToggleButton ToggleSwitch DropDownButton AppBarButton AppBarToggleButton HyperlinkButton
            SplitButton ToggleSplitButton RepeatButton CheckBox RadioButton RadioButtons TextBox ComboBox NumberBox ListViewItem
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
    public void resultados_da_pesquisa_abrem_em_popup_sem_tirar_o_foco_da_caixa()
    {
        var pesquisa = File.ReadAllText(Path.Combine(App, "MainWindow.PesquisaGeral.cs"));
        Assert.DoesNotContain("Raiz.Children.Add(molduraGeral)", pesquisa);
        Assert.Contains("new Popup", pesquisa);
        Assert.Contains("Child = molduraGeral", pesquisa);
        Assert.Contains("resultadosGeral.XamlRoot = Raiz.XamlRoot", pesquisa);
        Assert.Contains("resultadosGeral.IsOpen = true", pesquisa);

        var botao = Recurso(Ler("Estilos.xaml"), "PmvniAcaoResultadoPesquisa").Elements().Single();
        Assert.Equal("Button", botao.Name.LocalName);
        Assert.Equal("False", (string?)botao.Attribute("AllowFocusOnInteraction"));
        Assert.Equal("False", (string?)botao.Attribute("IsTabStop"));
    }

    [Fact]
    public void pesquisa_vazia_separa_acoes_e_modulos_com_titulos_acessiveis()
    {
        var sugestoes = File.ReadAllText(Path.Combine(App, "MainWindow.Identidade.cs"));
        Assert.Contains("Ações rápidas", sugestoes);
        Assert.Contains("\"Módulos\"", sugestoes);
        var pesquisa = File.ReadAllText(Path.Combine(App, "MainWindow.PesquisaGeral.cs"));
        Assert.Contains("if (g.Itens.Count > 0) listaGeral.Children.Add(CabecalhoGeral(g.Nome))", pesquisa);
        Assert.Contains("AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2)", pesquisa);
    }

    [Fact]
    public void realce_da_pesquisa_preserva_a_selecao_do_teclado_ao_sair_com_o_ponteiro()
    {
        var pesquisa = File.ReadAllText(Path.Combine(App, "MainWindow.PesquisaGeral.cs"));
        Assert.Contains("botao.PointerEntered += (_, _) => { apontadoGeral = indice; AtualizarRealceLinhasGeral(); };", pesquisa);
        Assert.Contains("botao.PointerExited += (_, _) => { if (apontadoGeral == indice) { apontadoGeral = -1; AtualizarRealceLinhasGeral(); } };", pesquisa);
        Assert.Contains("int AlvoGeral => apontadoGeral >= 0 ? apontadoGeral : selecionadoGeral;", pesquisa);
        Assert.Contains("int ativo = AlvoGeral;", pesquisa);
        Assert.Contains("case VirtualKey.Enter when AlvoGeral >= 0 && AlvoGeral < linhasGeral.Count", pesquisa);
        Assert.Contains("EscolherResultadoGeralAsync(linhasGeral[AlvoGeral].Item)", pesquisa);
    }

    [Fact]
    public void busca_e_trilho_conservam_o_destaque_no_motor()
    {
        var estilos = Ler("Estilos.xaml").Elements().Where(e => e.Attribute(X + "Key") != null)
            .ToDictionary(e => (string)e.Attribute(X + "Key")!);
        foreach (string alvo in new[] { "PmvniMolduraPesquisa", "PmvniCampoPesquisa" })
            Assert.Contains(estilos[alvo].Elements(), e => (string?)e.Attribute("Value") == "{ThemeResource PmvniBordaPesquisa}");
        var motor = Ler("Interface/Motor.xaml").Elements().Where(e => e.Attribute(X + "Key") != null)
            .ToDictionary(e => (string)e.Attribute(X + "Key")!);
        Assert.Contains("PmvniSuperficieMenu", estilos["PmvniResultadosPesquisa"].ToString());
        Assert.Contains("PmvniAcrilicoMenu", motor["PmvniSuperficieMenu"].ToString());
        Assert.Contains("PmvniBordaMenu", motor["PmvniSuperficieMenu"].ToString());
        Assert.Contains("PmvniRaioItemMenu", estilos["PmvniResultadoPesquisa"].ToString());
        Assert.Contains("PmvniContornoAtivo", estilos["PmvniLupaPesquisa"].ToString());
        var janela = Ler("MainWindow.xaml");
        var campo = janela.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "MolduraPesquisa");
        Assert.Equal("{StaticResource PmvniMolduraPesquisa}", (string?)campo.Attribute("Style"));
        Assert.Null(campo.Attribute("BorderBrush"));
        Assert.Contains(campo.Descendants(), e => (string?)e.Attribute(X + "Name") == "FocoPesquisa");
        var trilho = Ler("Controles/Trilho.xaml");
        Assert.DoesNotContain(trilho.Descendants(), e => (string?)e.Attribute(X + "Name") == "DestaqueDaSelecao");
        var controle = File.ReadAllText(Path.Combine(App, "Controles", "Trilho.xaml.cs"));
        Assert.Contains("PmvniTrilhoFundoInativoStyle", controle);
        Assert.Contains("FundoAtivo", controle);
        Assert.Contains("PmvniContornoAtivo", estilos["PmvniTrilhoItemStyle"].ToString());
    }
}
