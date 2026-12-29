using System.Xml.Linq;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Glifos dos módulos, temas e atalhos do trilho.</summary>
public class TrilhoTestes
{
    static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    [Fact]
    public void destaque_e_foco_acompanham_o_arco_da_barra_flutuante()
    {
        var app = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");
        var trilho = XDocument.Load(Path.Combine(app, "Controles", "Trilho.xaml"));
        XElement Elemento(string id) => trilho.Descendants().Single(e => (string?)e.Attribute(X + "Name") == id);
        var vidro = Elemento("Vidro");
        var margem = int.Parse(vidro.Attribute("Margin")!.Value);
        var lista = Elemento("Lista").Attribute("Margin")!.Value.Split(',').Select(int.Parse).ToArray();
        Assert.Equal(lista[0], lista[1]);
        Assert.Equal(lista[0], lista[3]);
        var estilos = XDocument.Load(Path.Combine(app, "Estilos.xaml"));
        var formas = XDocument.Load(Path.Combine(app, "Interface", "FormasDoMotor.xaml"));
        XElement Recurso(string id) => estilos.Descendants().Concat(formas.Descendants()).Single(e => (string?)e.Attribute(X + "Key") == id);
        var raio = int.Parse(Recurso("PmvniRaioItemTrilho").Value);
        Assert.Equal(int.Parse(Medida(app, vidro, "CornerRadius")), raio + lista[0] - margem);
        foreach (var id in new[] { "PmvniTrilhoItemStyle", "PmvniTrilhoFundoInativoStyle" })
            Assert.Contains(Recurso(id).Elements(), s => (string?)s.Attribute("Property") == "CornerRadius" &&
                (string?)s.Attribute("Value") == "{StaticResource PmvniRaioItemTrilho}");
    }

    static string Medida(string app, XElement elemento, string propriedade)
    {
        var valor = elemento.Attribute(propriedade)!.Value;
        Assert.StartsWith("{StaticResource ", valor);
        return new[] { "Motor.xaml", "FormasDoMotor.xaml" }.SelectMany(nome =>
            XDocument.Load(Path.Combine(app, "Interface", nome)).Root!.Elements())
            .Single(e => (string?)e.Attribute(X + "Key") == valor[16..^1]).Value;
    }

    static XDocument Dicionario() =>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App", "Recursos", "IconesModulos.xaml"));

    [Fact]
    public void toda_chave_de_icone_existe_no_dicionario()
    {
        var d = Dicionario();
        var modelos = d.Root!.Elements().Where(e => e.Name.LocalName == "DataTemplate").Select(e => (string?)e.Attribute(X + "Key")).ToHashSet();
        var chaves = Enum.GetValues<Modulo>().Select(Modulos.ChaveIcone).ToHashSet();
        foreach (var m in Enum.GetValues<Modulo>())
            Assert.Equal("PmvniIcone" + m, Modulos.ChaveIcone(m));
        // Todo desenho vetorial do dicionário é de um módulo (nenhum órfão). O E-mail (2026-12-02, 536a5f4) nasceu depois da troca para
        // imagens e só tem PNG: é o único módulo sem DataTemplate, e todo módulo novo precisa da imagem (teste abaixo), não do vetor.
        Assert.All(modelos, k => Assert.Contains(k!, chaves));
        Assert.Equal(new[] { Modulos.ChaveIcone(Modulo.Correio) }, chaves.Except(modelos!));
    }

    [Fact]
    public void faixa_tem_recuo_superior_igual_ao_lateral_sem_sobrepor_a_moldura()
    {
        var app = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");
        var janela = XDocument.Load(Path.Combine(app, "MainWindow.xaml"));
        var raiz = janela.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "Raiz");
        var moldura = raiz.Elements().Single(e => (string?)e.Attribute(X + "Name") == "MolduraBarras");
        var faixa = XDocument.Load(Path.Combine(app, "Controles", "FaixaDeOpcoes.xaml")).Descendants()
            .Single(e => (string?)e.Attribute(X + "Name") == "CartaoFaixa");
        var colunas = raiz.Attribute("ColumnDefinitions")!.Value.Split(',');
        var margem = moldura.Attribute("Margin")!.Value.Split(',').Select(int.Parse).ToArray();
        var lateral = int.Parse(colunas[1]) - margem[0];
        Assert.True(lateral > 0);
        Assert.Equal(lateral, int.Parse(colunas[3]) - margem[2]);
        Assert.Equal(lateral, int.Parse(faixa.Attribute("Margin")!.Value.Split(',')[1]));
        Assert.Equal("0", Medida(app, faixa, "BorderThickness").Split(',')[1]);
        Assert.Equal(lateral + int.Parse(Medida(app, faixa, "CornerRadius")), int.Parse(Medida(app, moldura, "CornerRadius")));

        // A linha final fica reservada para as barras de zoom. Os demais cartões terminam acima dela.
        var area = raiz.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "AreaPaginas");
        var reserva = int.Parse(area.Attribute("RowDefinitions")!.Value.Split(',')[1]);
        Assert.Equal(lateral, int.Parse(area.Attribute("Margin")!.Value.Split(',')[3]) + reserva - margem[3]);

        // No despacho sem a faixa comum, o painel de origem chega ao mesmo recuo nos dois eixos.
        var despacho = XDocument.Load(Path.Combine(app, "Paginas", "PaginaNovoDespacho.xaml"));
        var painel = despacho.Descendants().Single(e => (string?)e.Attribute(X + "Name") == "PainelOrigem");
        static int[] Lados(XElement e, string nome) => e.Attribute(nome)!.Value.Split(',').Select(int.Parse).ToArray();
        var pagina = Lados(painel.Parent!.Parent!, "Padding");
        var edicao = Lados(painel.Parent!, "Margin");
        var origem = Lados(painel, "Margin");
        Assert.Equal(lateral, pagina[1] + edicao[1] + origem[1]);
        Assert.Equal(0, pagina[2] + edicao[2] + origem[2]);
    }

    [Fact]
    public void rodapes_de_zoom_mantem_o_mesmo_recuo_das_pilulas_nos_dois_eixos()
    {
        var app = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");
        var janela = XDocument.Load(Path.Combine(app, "MainWindow.xaml"));
        XElement Elemento(string id) => janela.Descendants().Single(e => (string?)e.Attribute(X + "Name") == id);
        var moldura = Elemento("MolduraBarras");
        var colunas = Elemento("Raiz").Attribute("ColumnDefinitions")!.Value.Split(',');
        var margem = moldura.Attribute("Margin")!.Value.Split(',').Select(int.Parse).ToArray();
        var basePagina = int.Parse(Elemento("AreaPaginas").Attribute("Margin")!.Value.Split(',')[3]) - margem[3];
        var formas = XDocument.Load(Path.Combine(app, "Interface", "FormasDoMotor.xaml"));
        var raio = (int)formas.Root!.Elements().Single(e => (string?)e.Attribute(X + "Key") == "PmvniRaioBotaoPadrao");
        var recuo = int.Parse(Medida(app, moldura, "CornerRadius")) - raio;
        Assert.True(recuo > basePagina);
        foreach (var pagina in new[] { "PaginaRelatorios", "PaginaNovoDespacho", "PaginaLegislacao" })
        {
            var arquivo = XDocument.Load(Path.Combine(app, "Paginas", pagina + ".xaml"));
            var barra = arquivo.Descendants().Single(e => (string?)e.Attribute("Padding") == "{StaticResource PmvniRecuoRodapeZoom}");
            var lados = Medida(app, barra, "Padding").Split(',').Select(int.Parse).ToArray();
            var adicional = pagina == "PaginaNovoDespacho"
                ? int.Parse(arquivo.Root!.Elements().Single().Attribute("Padding")!.Value.Split(',')[0]) +
                  int.Parse(barra.Attribute("Margin")!.Value.Split(',')[0])
                : 0;
            Assert.Equal(recuo, int.Parse(colunas[1]) - margem[0] + adicional + lados[0]);
            Assert.Equal(recuo, int.Parse(colunas[3]) - margem[2] + lados[2]);
            Assert.Equal(recuo, basePagina + lados[3]);
            Assert.Equal(recuo, int.Parse(Medida(app, barra, "BorderThickness").Split(',')[1]) + lados[1]);
        }
    }

    [Fact]
    public void selo_e_botao_de_dica_seguem_os_dois_arcos_da_faixa()
    {
        var app = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");
        var janela = XDocument.Load(Path.Combine(app, "MainWindow.xaml"));
        XElement Elemento(string nome) => janela.Descendants().Single(e => (string?)e.Attribute(X + "Name") == nome);
        var faixa = Elemento("FaixaVoceSabia");
        var raio = int.Parse(Medida(app, faixa, "CornerRadius"));
        var borda = int.Parse(Medida(app, faixa, "BorderThickness"));
        Assert.Equal(2 * raio, int.Parse(faixa.Attribute("Height")!.Value));
        foreach (var (nome, lado) in new[] { ("SeloVoceSabia", 0), ("ProximaDica", 2) })
        {
            var filho = Elemento(nome);
            var margem = filho.Attribute("Margin")!.Value.Split(',').Select(int.Parse).ToArray();
            var recuo = margem.Length == 1 ? margem[0] : margem[lado];
            Assert.Equal(recuo, margem.Length == 1 ? margem[0] : margem[1]);
            Assert.Equal(recuo, margem[^1]);
            Assert.Equal(raio - borda - recuo, int.Parse(Medida(app, filho, "CornerRadius")));
        }
    }

    [Fact]
    public void sombra_superior_das_barras_fica_na_margem_sem_cobrir_os_comandos()
    {
        var app = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");
        var estilo = XDocument.Load(Path.Combine(app, "Estilos.xaml")).Descendants()
            .Single(e => (string?)e.Attribute(X + "Key") == "PmvniSombraTopoFaixa");
        string Valor(string nome) => estilo.Elements().Single(e => (string?)e.Attribute("Property") == nome).Attribute("Value")!.Value;
        Assert.Equal("False", Valor("IsHitTestVisible"));
        Assert.Equal("Top", Valor("VerticalAlignment"));
        Assert.Equal("{ThemeResource PmvniGradienteTopoFaixa}", Valor("Background"));
        var altura = int.Parse(Valor("Height"));
        Assert.InRange(altura, 1, 4);
        foreach (var arquivo in new[] { "Controles/FaixaDeOpcoes.xaml", "Paginas/PaginaLegislacao.xaml" })
        {
            var sombra = XDocument.Load(Path.Combine(app, arquivo)).Descendants()
                .Single(e => (string?)e.Attribute("Style") == "{StaticResource PmvniSombraTopoFaixa}");
            static int Topo(XElement e) => int.Parse(e.Attribute("Margin")!.Value.Split(',')[1]);
            var barra = sombra.ElementsAfterSelf().First();
            Assert.Contains(barra.Descendants(), e => e.Name.LocalName == "CommandBar");
            Assert.Equal(Topo(barra), Topo(sombra) + altura);
        }
        var temas = Dicionario().Descendants().Where(e => (string?)e.Attribute(X + "Key") == "PmvniGradienteTopoFaixa")
            .ToDictionary(e => e.Parent!.Attribute(X + "Key")!.Value);
        foreach (var tema in new[] { "Light", "Dark" })
        {
            var cores = temas[tema].Elements().Select(e => e.Attribute("Color")!.Value).ToArray();
            Assert.Equal("#00000000", cores.First());
            Assert.InRange(Convert.ToInt32(cores.Last().Substring(1, 2), 16), 1, 64);
        }
        Assert.Equal("{ThemeResource SystemColorWindowTextColor}", temas["HighContrast"].Elements().Last().Attribute("Color")!.Value);
    }

    [Fact]
    public void todos_usam_glifos_no_trilho_e_os_navegadores_dispensam_cabecalho()
    {
        var app = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");
        var glifos = File.ReadAllText(Path.Combine(app, "Controles", "IconeDeModulo.cs"));
        foreach (var modulo in Enum.GetValues<Modulo>())
            Assert.Equal(3, glifos.Split($"Modulo.{modulo} =>", StringSplitOptions.None).Length);

        var trilho = File.ReadAllText(Path.Combine(app, "Controles", "Trilho.xaml.cs"));
        Assert.Contains("new IconeDeModulo { Modulo = m }", trilho);
        Assert.DoesNotContain("Modulos26", trilho);
        Assert.Contains("i.Icone.MostrarPreenchido(sim, animar)", trilho);
        // Os rótulos agora ficam ao lado dos ícones, inclusive o do módulo selecionado.
        Assert.Contains("Grid.SetColumn(rotulo, 1)", trilho);
        Assert.Contains("i.Rotulo.Visibility = aberta ? Visibility.Visible : Visibility.Collapsed", trilho);

        var xaml = Directory.EnumerateFiles(Path.Combine(app, "Paginas"), "*.xaml")
            .Append(Path.Combine(app, "MainWindow.xaml"))
            .SelectMany(pagina => XDocument.Load(pagina).Descendants()
                .Where(e => e.Name.LocalName == "IconeDeModulo")
                .Select(e => (string?)e.Attribute("Modulo")))
            .ToHashSet();
        // O glifo da faixa compartilhada acompanha o módulo do cabeçalho ativo.
        var faixa = Path.Combine(app, "Controles", "FaixaDeOpcoes.xaml");
        Assert.Single(XDocument.Load(faixa).Descendants(), e => e.Name.LocalName == "IconeDeModulo"
            && (string?)e.Attribute(X + "Name") == "IconePagina");
        Assert.Contains("IconePagina.Modulo = ativo.Modulo", File.ReadAllText(faixa + ".cs"));
        // A faixa recebe os cabeçalhos permanentes na abertura e os demais na criação da página.
        var cadastro = new[] { "MainWindow.Cabecalhos.cs", "MainWindow.Paginas.cs" }
            .SelectMany(nome => File.ReadLines(Path.Combine(app, nome)))
            .Where(linha => linha.TrimStart().StartsWith("Faixa.Integrar(", StringComparison.Ordinal))
            .ToArray();
        foreach (var m in Enum.GetValues<Modulo>())
        {
            var temTopo = !Modulos.EhSite(m) && m is not (Modulo.WhatsApp or Modulo.Gemini);
            Assert.Equal(temTopo, cadastro.Any(linha => linha.Contains($", Modulo.{m})", StringComparison.Ordinal)));
            if (!temTopo) Assert.DoesNotContain(m.ToString(), xaml);
        }
        var area = XDocument.Load(Path.Combine(app, "MainWindow.xaml")).Descendants()
            .Single(e => (string?)e.Attribute(X + "Name") == "AreaWhatsApp");
        Assert.Empty(area.Elements());
        Assert.Null(area.Attribute("RowDefinitions"));
        Assert.DoesNotContain("PmvniCabecalhoModulo", File.ReadAllText(Path.Combine(app, "Paginas", "PaginaSites.cs")));
    }

    [Fact]
    public void gemini_tem_area_propria_e_abre_sob_demanda_fora_dos_portais_municipais()
    {
        Assert.Equal("https://gemini.google.com/app", Modulos.Endereco(Modulo.Gemini));
        Assert.False(Modulos.EhSite(Modulo.Gemini));
        var app = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");
        var area = XDocument.Load(Path.Combine(app, "MainWindow.xaml")).Descendants()
            .Single(e => (string?)e.Attribute(X + "Name") == "AreaGemini");
        Assert.Equal("Collapsed", (string?)area.Attribute("Visibility"));
        Assert.DoesNotContain(area.Descendants(), e => e.Name.LocalName == "WebView2");
    }

    [Fact]
    public void botoes_do_trilho_ampliam_com_folga_sem_deslocar_a_coluna_de_icones()
    {
        var app = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");
        var item = XDocument.Load(Path.Combine(app, "Estilos.xaml")).Root!.Elements()
            .Single(e => (string?)e.Attribute(X + "Key") == "PmvniTrilhoItemStyle");
        string Valor(string propriedade) => item.Elements().Single(e =>
            (string?)e.Attribute("Property") == "local:Movimento." + propriedade).Attribute("Value")!.Value;
        Assert.Equal("True", Valor("Pressao"));
        Assert.Equal("True", Valor("AmpliarAoApontar"));

        var trilho = XDocument.Load(Path.Combine(app, "Controles", "Trilho.xaml"));
        int[] Margens(string nome) => trilho.Descendants().Single(e => (string?)e.Attribute(X + "Name") == nome)
            .Attribute("Margin")!.Value.Split(',').Select(int.Parse).ToArray();
        var recorte = Margens("Rolagem");
        var botoes = Margens("Cima");
        Assert.Equal(4, botoes.Length);
        Assert.Equal(botoes, recorte.Select(v => -v));
        Assert.All(botoes, margem => Assert.InRange(margem, 2, 3));
        Assert.Equal(botoes[0], botoes[2]);
        Assert.Equal(botoes[1], botoes[3]);
    }

    [Fact]
    public void rotulo_longo_so_aparece_quando_cabe_inteiro_na_barra()
    {
        Assert.Equal(0, TransicaoDoTrilho.ProgressoRotulo(0, .9, .95));
        Assert.InRange(TransicaoDoTrilho.ProgressoRotulo(0, .975, .95), .49, .51);
        Assert.Equal(0, TransicaoDoTrilho.ProgressoRotulo(0, .999, 1));
        Assert.Equal(1, TransicaoDoTrilho.ProgressoRotulo(0, 1, 1));
    }

    [Fact]
    public void gemini_mantem_o_contorno_vetorial_fixo_enquanto_o_halo_pulsa()
    {
        var app = Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App");
        var marca = File.ReadAllText(Path.Combine(app, "Controles", "Movimento.Gemini.cs"));
        Assert.Contains("visual.Clip = ContornoGemini(", marca);
        Assert.Contains("visual.Brush = cores", marca);
        Assert.Contains("conjunto.Children.InsertAtBottom(halo)", marca);
        Assert.Contains("halo.StartAnimation(nameof(halo.Scale)", marca);
        Assert.DoesNotContain("conjunto.StartAnimation(nameof(conjunto.Scale)", marca);
        Assert.DoesNotContain("visual.StartAnimation(nameof(visual.Scale)", marca);
        Assert.Contains("cores.StartAnimation(nameof(cores.RotationAngle)", marca);
    }

    [Fact]
    public void gemini_tem_destaque_proprio_e_respeita_o_alto_contraste()
    {
        Assert.Equal(Modulo.Gemini, Faixas.Disponiveis[0]);
        var temas = Dicionario().Root!.Descendants().Where(e => e.Name.LocalName == "ResourceDictionary" && e.Attribute(X + "Key") != null)
            .ToDictionary(e => e.Attribute(X + "Key")!.Value);
        string Cor(string tema, string chave) =>
            temas[tema].Elements().Single(e => (string?)e.Attribute(X + "Key") == chave).Attribute("Color")!.Value;

        foreach (var tema in new[] { "Light", "Dark" })
        {
            Assert.NotEqual(Cor(tema, "PmvniTonalFundo"), Cor(tema, "PmvniGeminiAtivo"));
            var anterior = int.MaxValue;
            foreach (var estado in new[] { "Fundo", "Ativo", "Sobre", "Pressao" })
            {
                var cor = Cor(tema, "PmvniGemini" + estado);
                var r = Convert.ToInt32(cor.Substring(1, 2), 16);
                var g = Convert.ToInt32(cor.Substring(3, 2), 16);
                var b = Convert.ToInt32(cor.Substring(5, 2), 16);
                Assert.True(b > g && g > r && b - r >= 30, $"Azul insuficiente em {tema} {estado}.");
                Assert.True(r + g + b < anterior, $"O fundo deve escurecer em {tema} {estado}.");
                anterior = r + g + b;
            }
        }
        Assert.Equal("{ThemeResource SystemColorHighlightColor}", Cor("HighContrast", "PmvniGeminiBorda"));
        Assert.Equal("{ThemeResource SystemColorButtonTextColor}", Cor("HighContrast", "PmvniGeminiTexto"));
    }

    [Fact]
    public void baloes_do_trilho_tem_nome_descricao_e_atalho_quando_disponivel()
    {
        foreach (var m in Faixas.Disponiveis)
        {
            var dica = DicasComandos.DoComando(Modulos.Comando(m), Modulos.Rotulo(m), m);
            Assert.Equal(Modulos.TemAtalho(m) ? Modulos.Dica(m) : Modulos.Rotulo(m), dica.Titulo);
            Assert.False(string.IsNullOrWhiteSpace(dica.Descricao));
            Assert.NotEqual(Modulos.Rotulo(m), dica.Descricao);
        }
    }

    [Fact]
    public void paleta_nos_tres_temas_com_as_mesmas_chaves()
    {
        var temas = Dicionario().Root!.Descendants().Where(e => e.Name.LocalName == "ResourceDictionary" && e.Attribute(X + "Key") is not null)
            .ToDictionary(e => (string)e.Attribute(X + "Key")!, e => e.Elements().Select(b => (string)b.Attribute(X + "Key")!).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(new[] { "Dark", "HighContrast", "Light" }, temas.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(temas["Light"], temas["Dark"]);
        Assert.Equal(temas["Light"], temas["HighContrast"]);
        foreach (var chave in new[] { "PmvniIconeAzul", "PmvniIconeVerde", "PmvniIconeAmarelo", "PmvniIconeRosa", "PmvniIconeMarrom", "PmvniTrilhoSelecionado", "PmvniTonalFundo", "PmvniTonalTexto" })
            Assert.Contains(chave, temas["Light"]);
        // Todo pincel usado pelos ícones existe na paleta.
        var usados = Dicionario().Descendants().SelectMany(e => e.Attributes()).Select(a => a.Value)
            .Where(v => v.StartsWith("{ThemeResource Pmvni", StringComparison.Ordinal)).Select(v => v["{ThemeResource ".Length..^1]).Distinct();
        Assert.All(usados, u => Assert.Contains(u, temas["Light"]));
    }

    [Fact]
    public void alto_contraste_no_ativo_nao_pinta_o_icone_sobre_a_cor_de_selecao()
    {
        // Revisão I5: os ícones em alto contraste ficam na cor do texto dos botões; o fundo do ativo não pode ser a cor de seleção
        // (Highlight claro + ButtonText branco = sem contraste). O destaque vai para a borda.
        var hc = Dicionario().Root!.Descendants().First(e => e.Name.LocalName == "ResourceDictionary" && (string?)e.Attribute(X + "Key") == "HighContrast");
        string Cor(string chave) => (string)hc.Elements().First(b => (string?)b.Attribute(X + "Key") == chave).Attribute("Color")!;
        Assert.Equal("{ThemeResource SystemColorButtonFaceColor}", Cor("PmvniTrilhoSelecionado"));
        Assert.Equal("{ThemeResource SystemColorHighlightColor}", Cor("PmvniTrilhoSelecionadoBorda"));
    }

    [Fact]
    public void cada_modulo_tem_atalho_e_comando()
    {
        // Os sistemas da Prefeitura (2026-11-16) ficam no trilho sem atalho: Ctrl+1 … Ctrl+5 continuam os mesmos.
        // Gemini, E-mail e WhatsApp abrem o trilho. Acompanhamento vem logo depois de Processos.
        Assert.Equal(new[] { 16, 12, 14, 1, 2, 3, 10, 4, 11, 9, 13, 15, 6, 7, 8, 5 }, Faixas.Disponiveis.Select(Modulos.Numero));
        Assert.Equal(new[] { Modulo.Essencial, Modulo.Gpi, Modulo.Alfresco }, Faixas.Disponiveis.Where(Modulos.EhSite));
        Assert.All(Faixas.Disponiveis.Where(Modulos.EhSite), m => Assert.StartsWith("http", Modulos.Endereco(m), StringComparison.Ordinal));
        foreach (var m in Faixas.Disponiveis.Where(Modulos.TemAtalho))
        {
            var tecla = "Ctrl+" + Modulos.Numero(m);
            Assert.Equal(Modulos.Comando(m), Atalhos.Comando(tecla));
            Assert.Equal(Modulos.Comando(m), Atalhos.Comando(tecla, Modulo.Legislacao));
            Assert.Equal(tecla, Atalhos.Tecla(Modulos.Comando(m)));
            Assert.Equal(m, Modulos.DoComando(Modulos.Comando(m)));
            Assert.False(ComandosApp.SoDoRelatorio(Modulos.Comando(m)));
        }
        Assert.Equal("Relatórios (Ctrl+1)", Modulos.Dica(Modulo.Relatorios));
        Assert.Equal("Ajustes (Ctrl+5)", Modulos.Dica(Modulo.Ajustes));
        Assert.Equal("Acompanhamento", Modulos.Rotulo(Modulo.Acompanhamento));
        Assert.Equal("Alvarás", Modulos.Rotulo(Modulo.Alvaras));
        Assert.Null(Modulos.DoComando(ComandosApp.ArquivoAbrir));
    }
}
