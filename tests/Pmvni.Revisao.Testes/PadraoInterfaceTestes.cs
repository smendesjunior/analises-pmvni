using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Padrão da interface (3.2.2): botões, menus, chaves, rótulos e ícones iguais em todo o editor, no padrão do WinUI 3. Lê o XAML e
/// o C# que monta interface em <c>src\Pmvni.App</c> e falha apontando arquivo e linha de cada desvio, para nenhuma versão sair despadronizada.
/// Altura, peso de texto, raio dos cantos e hover dos botões vêm só dos estilos de <c>Estilos.xaml</c>.</summary>
public class PadraoInterfaceTestes
{
    static readonly string Fonte = Path.Combine(Ambiente.PastaTestes, "..", "src", "Pmvni.App");

    [Fact]
    public void monitor_mantem_log_e_detalhes_na_arvore_das_abas()
    {
        var pagina = XDocument.Load(Path.Combine(Fonte, "Paginas", "PaginaNovoRelatorio.xaml"));
        XName nome = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml") + "Name";
        XElement Controle(string id) => pagina.Descendants().Single(e => (string?)e.Attribute(nome) == id);
        var abas = Controle("AbasMonitor").Descendants().Where(e => e.Name.LocalName == "NavigationViewItem").Select(e => (string?)e.Attribute("Content"));
        Assert.Equal(new[] { "Resumo", "Etapas", "Consumo", "Log" }, abas); // a aba Detalhes saiu em 659f4e3; o painel fica para o monitor nativo
        var log = Controle("PainelLog");
        var detalhes = Controle("PainelDetalhes");
        foreach (var painel in new[] { log, detalhes })
            Assert.DoesNotContain(painel.Descendants(), e => e.Name.LocalName.Contains("Flyout") || e.Name.LocalName == "TeachingTip");
        foreach (var id in new[] { "AtividadeRecente", "ListaLinhas", "LinkLogCompleto", "BotaoEvidenciasPdf", "TextoContagem" })
            Assert.Contains(log, Controle(id).Ancestors());
        foreach (var id in new[] { "ExecutorDetalhes", "SituacaoDetalhes", "TextoProximaEtapa", "TextoUltimaMensagem" })
            Assert.Contains(detalhes, Controle(id).Ancestors());
    }

    // Arquivos que definem o padrão (os estilos) ou desenham ícones coloridos fixos; ficam fora das regras de uso.
    static readonly string[] Definicoes = ["Estilos.xaml", "App.xaml", "Trilho.xaml", "IconesModulos.xaml", "CoresTonais.xaml", "Glifos.cs", "Brilho.cs", "BrilhoArcoIris.cs", "AutotesteBrilho.cs"];

    const string Botao = "Button|DropDownButton|ToggleButton|SplitButton|RepeatButton|HyperlinkButton|AppBarButton|AppBarToggleButton";
    const string ItemMenu = "MenuFlyoutItem|ToggleMenuFlyoutItem|MenuFlyoutSubItem|RadioMenuFlyoutItem";

    public static TheoryData<string, string> Regras() => new()
    {
        { "botão com altura própria (o padrão é 32, do estilo)", $@"<({Botao})\b[^>]*\b(Min)?Height=""(?!32"")\d+""|new ({Botao})\s*\{{[^}}]*\b(Min)?Height\s*=\s*(?!32\b)\d+|\b\w+\.(Min)?Height\s*=\s*(36|40|44)\s*;" },
        { "botão com tamanho ou peso de texto próprio", $@"<({Botao})\b[^>]*\bFont(Size|Weight)=""|new ({Botao})\s*\{{[^}}]*\bFont(Size|Weight)\s*=" },
        { "botão com raio dos cantos próprio (o padrão é ControlCornerRadius)", $@"<({Botao})\b[^>]*\bCornerRadius=""(?!\{{)|new ({Botao})\s*\{{[^}}]*\bCornerRadius\s*=" },
        { "brilho decorativo ligado", @"Brilho\.Ativo=""True""|Brilho\.SetAtivo\([^,]+,\s*true\)" },
        { "item de menu com texto, espaçamento ou altura próprios", $@"<({ItemMenu})\b[^>]*\b(FontSize|FontWeight|Padding|Height|MinHeight)=""|new ({ItemMenu})\s*\{{[^}}]*\b(FontSize|FontWeight|Padding|Height|MinHeight)\s*=" },
        { "ícone fora do catálogo Fluent", @"<SymbolIcon\b|new SymbolIcon\s*\(|Glyph=""&#x|[\uE000-\uF8FF]|""\\u[EeFf][\da-fA-F]{3}""" },
        { "tipografia local em rótulo XAML", @"<TextBlock\b[^>]*\sFont(?:Size|Weight)=""(?!\{)" },
        { "ação textual XAML sem ícone", @"<Button\b(?=[^>]*\sContent=""[^""{]+"")(?![^>]*IconeDeAcao\.Glifo=)[^>]*>" },
        { "letras espaçadas", "CharacterSpacing" },
        { "ícone de menu fora de 16 px", @"\.Icon>\s*<FontIcon\b(?=[^>]*FontSize="")(?![^>]*FontSize=""16"")[^>]*/>" },
    };

    [Theory]
    [MemberData(nameof(Regras))]
    public void interface_sem_desvio_do_padrao(string regra, string padrao)
    {
        var desvios = new List<string>();
        foreach (var arquivo in Directory.EnumerateFiles(Fonte, "*.*", SearchOption.AllDirectories)
                     .Where(a => a.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) || a.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                     .Where(a => !a.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !a.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                     .Where(a => !Definicoes.Contains(Path.GetFileName(a), StringComparer.OrdinalIgnoreCase)))
        {
            var texto = File.ReadAllText(arquivo);
            foreach (Match m in Regex.Matches(texto, padrao))
                desvios.Add($"{Path.GetRelativePath(Fonte, arquivo)}:{texto.AsSpan(0, m.Index).Count('\n') + 1}");
        }
        Assert.True(desvios.Count == 0, $"{regra}: {string.Join(", ", desvios)}");
    }

    [Fact]
    public void icones_sao_uniformes_dentro_de_cada_menu_da_faixa()
    {
        foreach (var modulo in Pmvni.App.Faixas.Disponiveis)
        foreach (var comando in Pmvni.App.Faixas.Comandos(Pmvni.App.Faixas.Para(modulo)))
        {
            if (comando.Itens is not { Count: > 0 } itens) continue;
            Assert.True(itens.All(i => i.Glifo.Length == 0) || itens.All(i => i.Glifo.Length > 0),
                $"{modulo} › {comando.Rotulo}");
        }
    }

    [Fact]
    public void paineis_de_acoes_dos_avisos_recolhem_quando_vazios()
    {
        foreach (var arquivo in Directory.GetFiles(Path.Combine(Fonte, "Paginas"), "*.xaml"))
        {
            var documento = System.Xml.Linq.XDocument.Load(arquivo);
            var paineis = documento.Descendants().Where(e => e.Parent?.Name.LocalName == "InfoBar.Content"
                && e.Descendants().Any(b => b.Name.LocalName == "Button"));
            foreach (var painel in paineis)
                Assert.True(painel.Attributes().Any(a => a.Name.LocalName == "AcoesDeAviso.AutoOcultar" && a.Value == "True"), arquivo);
        }
    }

    [Fact]
    public void hover_e_concentrico_no_grupo_de_navegacao()
    {
        var estilos = System.Xml.Linq.XDocument.Load(Path.Combine(Fonte, "Estilos.xaml"));
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        int Medida(string estilo, string propriedade)
        {
            var bloco = estilos.Root!.Elements().Single(e => (string?)e.Attribute(x + "Key") == estilo);
            var setter = bloco.Elements().Single(e => (string?)e.Attribute("Property") == propriedade);
            return (int)setter.Attribute("Value")!;
        }

        const string grupo = "PmvniGrupoCabecalho";
        const string botao = "PmvniBotaoGrupoCabecalhoStyle";
        var recuo = Medida(grupo, "BorderThickness") + Medida(botao, "Margin");
        Assert.Equal(Medida(grupo, "Height") / 2, Medida(grupo, "CornerRadius"));
        Assert.Equal(Medida(grupo, "CornerRadius") - recuo, Medida(botao, "CornerRadius"));
        Assert.True(Medida(botao, "MinHeight") <= Medida(grupo, "Height") - 2 * recuo);
    }

    /// <summary>2026-11-29 ("corrija-os definitivamente e nunca mais deixe errados"): os botões de alternar da faixa (Painel lateral,
    /// Janela do grupo, Marcas…) usam o estilo único PmvniAlternadorFaixa, com a forma do AppBarButton em todos os estados. O modelo
    /// padrão do WinUI tem a borda interna em StaticResource 2,6,2,6 (o ligado ficava uma pílula de 20 px, menor que o hover de 32 px
    /// dos botões comuns), borda de 1 px e o ligado na cor de destaque (verde no app). O roteiro mede o mesmo na tela (10_faixa_por_modulo).</summary>
    [Fact]
    public void alternador_da_faixa_tem_a_forma_do_botao_comum()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var estilos = XDocument.Load(Path.Combine(Fonte, "Estilos.xaml"));
        var estilo = estilos.Root!.Elements().SingleOrDefault(e => (string?)e.Attribute(x + "Key") == "PmvniAlternadorFaixa");
        Assert.NotNull(estilo);
        Assert.Equal("AppBarToggleButton", (string?)estilo!.Attribute("TargetType"));
        Assert.Null(estilo.Attribute("BasedOn"));   // modelo próprio: nada herdado do padrão
        string? Propriedade(string nome) => estilo.Elements().Where(e => e.Name.LocalName == "Setter")
            .SingleOrDefault(e => (string?)e.Attribute("Property") == nome)?.Attribute("Value")?.Value;
        Assert.Equal("0", Propriedade("BorderThickness"));
        Assert.Equal("{ThemeResource PmvniRaioFaixa}", Propriedade("CornerRadius"));
        Assert.Equal("{ThemeResource AppBarButtonBackground}", Propriedade("Background"));
        Assert.Equal("{ThemeResource AppBarButtonForeground}", Propriedade("Foreground"));
        Assert.Equal("{ThemeResource AppBarButtonBorderBrush}", Propriedade("BorderBrush"));

        // O fundo interno usa a mesma margem do AppBarButton, por ThemeResource (a faixa a zera: hover e ligado nos 32 px).
        var fundo = estilo.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "AppBarToggleButtonInnerBorder");
        Assert.Equal("{ThemeResource AppBarButtonInnerBorderMargin}", (string?)fundo.Attribute("Margin"));
        Assert.Equal("{TemplateBinding CornerRadius}", (string?)fundo.Attribute("CornerRadius"));
        Assert.Equal("{TemplateBinding BorderThickness}", (string?)fundo.Attribute("BorderThickness"));

        // Nenhum pincel próprio do alternador nem de destaque; o ligado não troca o BackgroundSizing (que mudaria a área pintada).
        var valores = estilo.Descendants().Attributes().Select(a => a.Value).ToList();
        Assert.DoesNotContain(valores, v => Regex.IsMatch(v, @"AppBarToggleButton(Background|Foreground|BorderBrush)(Checked)?(PointerOver|Pressed|Disabled)?\}"));
        Assert.DoesNotContain(valores, v => v.Contains("Accent", StringComparison.Ordinal));
        Assert.DoesNotContain(estilo.Descendants(), e => (string?)e.Attribute("Target") == "AppBarToggleButtonInnerBorder.BackgroundSizing");

        // Cada estado ligado pinta o fundo igual ao estado desligado correspondente (o estado aparece pelo visto no lugar do ícone).
        string? FundoDoEstado(string nome) => estilo.Descendants().SingleOrDefault(e => e.Name.LocalName == "VisualState" && (string?)e.Attribute(x + "Name") == nome)
            ?.Descendants().SingleOrDefault(e => (string?)e.Attribute("Target") == "AppBarToggleButtonInnerBorder.Background")?.Attribute("Value")?.Value;
        Assert.Equal("{ThemeResource AppBarButtonBackground}", FundoDoEstado("Checked"));
        foreach (var (ligado, desligado) in new[] { ("CheckedPointerOver", "PointerOver"), ("CheckedPressed", "Pressed"), ("CheckedDisabled", "Disabled") })
        {
            Assert.NotNull(FundoDoEstado(desligado));
            Assert.Equal(FundoDoEstado(desligado), FundoDoEstado(ligado));
        }

        // Todo alternador criado na faixa passa pelo estilo único, com a mesma altura dos botões comuns.
        var faixa = File.ReadAllText(Path.Combine(Fonte, "Controles", "FaixaDeOpcoes.xaml.cs"));
        var criados = Regex.Matches(faixa, @"new AppBarToggleButton\s*\{[^}]*\}").Select(m => m.Value).ToList();
        Assert.NotEmpty(criados);
        Assert.All(criados, c => Assert.Matches(@"\bHeight\s*=\s*32\b", c));
        Assert.Matches(@"new AppBarButton\s*\{[^}]*\bHeight\s*=\s*32\b", faixa);
        Assert.Equal(criados.Count, Regex.Matches(faixa, @"Pilulas\.EstilizarNaFaixa\(").Count);
        var pilulas = File.ReadAllText(Path.Combine(Fonte, "Controles", "Pilulas.cs"));
        Assert.Contains(@"EstiloNaFaixa = ""PmvniAlternadorFaixa""", pilulas);
        Assert.Matches(@"EstilizarNaFaixa\(AppBarToggleButton b\)\s*\{\s*b\.Style = \(Style\)Application\.Current\.Resources\[EstiloNaFaixa\];", pilulas);

        // Recursos AppBarToggleButton…Checked na faixa não valem mais nada (o estilo não os lê) e esconderiam a causa de um desvio.
        var xamlFaixa = File.ReadAllText(Path.Combine(Fonte, "Controles", "FaixaDeOpcoes.xaml"));
        Assert.DoesNotMatch(@"x:Key=""AppBarToggleButton\w*Checked\w*""", xamlFaixa);
    }

    [Fact]
    public void estilos_de_botao_usam_a_mesma_altura_e_o_mesmo_raio()
    {
        var estilos = File.ReadAllText(Path.Combine(Fonte, "Estilos.xaml"));
        foreach (var chave in new[] { "PmvniBotaoPrimarioStyle", "PmvniBotaoTonalStyle", "PmvniFaixaMenuPrimarioStyle" })
        {
            var m = Regex.Match(estilos, $@"<Style x:Key=""{chave}""[\s\S]*?</Style>");
            Assert.True(m.Success, chave);
            Assert.DoesNotContain("FontWeight", m.Value);
            Assert.DoesNotContain("Brilho.Ativo", m.Value);
            Assert.Contains(@"Property=""MinHeight"" Value=""32""", m.Value);
            Assert.Contains(@"Property=""CornerRadius"" Value=""{ThemeResource ControlCornerRadius}""", m.Value);
        }
    }
}
