using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace Pmvni.App;

/// <summary>Um cartão de ação da tela inicial: o id do comando (o mesmo da faixa), o título, a descrição curta e o nome do glifo em
/// <c>Recursos/Acoes48</c> (PNG com as escalas 100 a 400 %, escolhidas pelo Windows conforme o DPI).</summary>
public sealed record CartaoAcao(string Id, string Titulo, string Descricao, string Glifo);

/// <summary>Tela inicial de Despachos e Relatórios (sem documento aberto). Só apresentação: os cliques viram
/// <see cref="ComandoEscolhido"/> (id do comando da faixa) e <see cref="RecenteEscolhido"/> (caminho), tratados pela janela.</summary>
public sealed partial class TelaInicial : UserControl
{
    readonly Dictionary<string, (Button Botao, string Rotulo)> cartoes = new(StringComparer.Ordinal);
    readonly List<string> ordem = [];
    Modulo modulo = Modulo.Relatorios;
    string? idRodape;

    public TelaInicial()
    {
        InitializeComponent();
        BotaoRodape.Click += (_, _) => { if (idRodape is not null) Escolher(idRodape); };
    }

    /// <summary>Um cartão foi clicado (ou o atalho do rodapé): o id do comando.</summary>
    public event Action<string>? ComandoEscolhido;

    /// <summary>Um recente foi clicado: o caminho.</summary>
    public event Action<string>? RecenteEscolhido;

    public string TextoTitulo => Titulo.Text;
    public string TextoFrase => Frase.Text;

    /// <summary>Os títulos dos cartões, na ordem da tela (roteiro).</summary>
    internal IEnumerable<string> RotulosDasAcoes => ordem.Select(id => cartoes[id].Rotulo);

    /// <summary>Título e frase da tela, e o módulo (para as dicas e atalhos dos comandos).</summary>
    public void Definir(Modulo m, string titulo, string frase)
    {
        modulo = m;
        Titulo.Text = titulo;
        Frase.Text = frase;
        Frase.Visibility = frase.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Acrescenta uma seção: o rótulo e a quantidade de ações e os cartões numa grade de até <paramref name="maxColunas"/>
    /// colunas de pelo menos <paramref name="larguraMinima"/>. <paramref name="vertical"/>: glifo em cima (Relatórios); senão, à esquerda.</summary>
    public void AdicionarSecao(string? rotulo, IEnumerable<CartaoAcao> itens, int maxColunas, double larguraMinima, bool vertical = false)
    {
        var secao = new StackPanel { Spacing = 10 };
        var acoes = itens.ToArray();
        if (!string.IsNullOrEmpty(rotulo))
        {
            var r = new TextBlock { Text = rotulo, Style = Estilo("PmvniTelaInicialRotuloSecao") };
            AutomationProperties.SetHeadingLevel(r, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
            AutomationProperties.SetName(r, rotulo);
            var cabecalho = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9 };
            cabecalho.Children.Add(r);
            if (acoes.Length > 1)
            {
                var quantidade = new Border
                {
                    Style = Estilo("PmvniContagemSecao"),
                    Child = new TextBlock { Text = acoes.Length.ToString(Formatos.Cultura), Style = Estilo("PmvniTextoLegenda") }
                };
                AutomationProperties.SetName(quantidade, $"{acoes.Length} opções");
                cabecalho.Children.Add(quantidade);
            }
            secao.Children.Add(cabecalho);
        }
        var grade = new GradeAdaptavel
        {
            MaxColunas = maxColunas, LarguraMinima = larguraMinima, Espaco = (double)Application.Current.Resources["PmvniTelaInicialEspacoCartoes"],
        };
        foreach (var c in acoes) grade.Children.Add(NovoCartao(c, vertical));
        secao.Children.Add(grade);
        Secoes.Children.Add(secao);
    }

    Button NovoCartao(CartaoAcao c, bool vertical)
    {
        var glifo = new Image
        {
            Source = new BitmapImage(new Uri($"ms-appx:///Recursos/Acoes48/{c.Glifo}.png")),
            Width = 48, Height = 48, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAccessibilityView(glifo, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var titulo = new TextBlock { Text = c.Titulo, Style = Estilo("PmvniCartaoAcaoTitulo") };
        var descricao = new TextBlock { Text = c.Descricao, Style = Estilo("PmvniCartaoAcaoDescricao") };
        var seta = new FontIcon { Glyph = Glifos.ExpandirLinha, FontSize = Tipografia.Glifo12, Style = Estilo("PmvniIconeAcaoSecundario"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(seta, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);

        FrameworkElement conteudo;
        if (vertical)
        {
            var linhaTitulo = new Grid { ColumnSpacing = 8 };
            linhaTitulo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            linhaTitulo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            linhaTitulo.Children.Add(titulo);
            Grid.SetColumn(seta, 1);
            linhaTitulo.Children.Add(seta);
            var pilha = new StackPanel { Spacing = 4 };
            glifo.Margin = new Thickness(0, 0, 0, 12);
            pilha.Children.Add(glifo);
            pilha.Children.Add(linhaTitulo);
            pilha.Children.Add(descricao);
            conteudo = pilha;
        }
        else
        {
            var g = new Grid { ColumnSpacing = 16 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(glifo);
            var textos = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            textos.Children.Add(titulo);
            textos.Children.Add(descricao);
            Grid.SetColumn(textos, 1);
            g.Children.Add(textos);
            Grid.SetColumn(seta, 2);
            g.Children.Add(seta);
            conteudo = g;
        }

        var botao = new Button { Content = conteudo, Style = Estilo(vertical ? "PmvniCartaoAcaoVertical" : "PmvniCartaoAcao") };
        AutomationProperties.SetName(botao, c.Titulo);
        Dicas.AplicarComando(botao, c.Id, c.Titulo, modulo);
        botao.Click += (_, _) => Escolher(c.Id);
        cartoes[c.Id] = (botao, c.Titulo);
        ordem.Add(c.Id);
        // O WinUI só começa a decodificar o PNG quando mede a imagem. Prepare os
        // cartões da página oculta no tempo livre, mantendo a escala escolhida pelo Windows.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!glifo.IsLoaded) glifo.Measure(new Windows.Foundation.Size(glifo.Width, glifo.Height));
        });
        // A área de clique e a posição do texto ficam estáveis. Só a seta acompanha o gesto.
        Movimento.DeslocarSeta(botao, seta);
        botao.GotFocus += (_, _) =>
        {
            if (botao.FocusState == FocusState.Keyboard) Movimento.Revelar(seta, -5, 0, Ritmo.Aba);
        };
        botao.Loaded += (_, _) => Movimento.Revelar(glifo, 0, 5, Ritmo.Abrir);
        return botao;
    }

    /// <summary>O cartão segue o comando da faixa: desabilitado, com o motivo na dica; <paramref name="motivo"/> null = habilitado.
    /// Id que não é cartão da tela: nada muda.</summary>
    internal void HabilitarAcao(string id, string? motivo)
    {
        if (!cartoes.TryGetValue(id, out var c) || (c.Botao.IsEnabled == (motivo is null) && Equals(c.Botao.Tag, motivo))) return;
        c.Botao.IsEnabled = motivo is null;
        c.Botao.Tag = motivo;
        Dicas.AplicarComando(c.Botao, id, c.Rotulo, modulo, motivo);
    }

    /// <summary>A nota do rodapé e, se houver, o atalho (rótulo, glifo e id de um comando que já existe).</summary>
    public void DefinirRodape(string texto, (string Rotulo, string Glifo, string Id)? atalho = null)
    {
        TextoRodape.Text = texto;
        idRodape = atalho?.Id;
        if (atalho is { } a)
        {
            BotaoRodape.Content = a.Rotulo;
            IconeDeAcao.SetGlifo(BotaoRodape, a.Glifo);
            AutomationProperties.SetName(BotaoRodape, a.Rotulo);
            Dicas.AplicarComando(BotaoRodape, a.Id, a.Rotulo, modulo);
            BotaoRodape.Visibility = Visibility.Visible;
        }
        else BotaoRodape.Visibility = Visibility.Collapsed;
        Rodape.Visibility = texto.Length > 0 || atalho is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Mostra a seção Recentes (com a área de três linhas reservada).</summary>
    public void MostrarRecentes() => PainelRecentes.Visibility = Visibility.Visible;

    /// <summary>Os recentes que ainda existem, do acesso mais recente ao mais antigo; no máximo três. Cada linha: o nome do arquivo e a
    /// pasta do processo (o caminho inteiro na dica); a linha inteira abre o relatório.</summary>
    public void DefinirRecentes(IReadOnlyList<(string Texto, string Caminho)> recentes)
    {
        ListaRecentes.Children.Clear();
        foreach (var (texto, caminho) in recentes.Take(3))
        {
            var pasta = Path.GetFileName(Path.GetDirectoryName(caminho) ?? "") ?? "";
            var textos = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            textos.Children.Add(new TextBlock { Text = Path.GetFileName(caminho), Style = Estilo("PmvniLinhaRecenteNome") });
            if (pasta.Length > 0) textos.Children.Add(new TextBlock { Text = pasta, Style = Estilo("PmvniLinhaRecenteDetalhe") });
            var b = new Button { Content = textos, Style = Estilo("PmvniLinhaRecente") };
            AutomationProperties.SetName(b, "Abrir " + texto);
            Dicas.Aplicar(b, texto, "Abre este relatório aberto há pouco: " + caminho);
            b.Click += (_, _) => { if (Interceptar is { } i) i("recente:" + caminho); else RecenteEscolhido?.Invoke(caminho); };
            ListaRecentes.Children.Add(b);
        }
        SemRecentes.Visibility = ListaRecentes.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Escolher(string id)
    {
        if (Interceptar is { } i) i(id);
        else ComandoEscolhido?.Invoke(id);
    }

    /// <summary>Desenvolvimento (modo --captura): recebe os cliques no lugar da janela, para conferir que cada cartão e cada recente
    /// chegam ao comando certo sem abrir seletores nem diálogos. Recentes chegam como "recente:caminho".</summary>
    internal Action<string>? Interceptar { get; set; }

    /// <summary>Todos os botões clicáveis da tela, na ordem (cartões, recentes e o atalho do rodapé), para o modo --captura.</summary>
    internal IEnumerable<Button> Clicaveis => ordem.Select(id => cartoes[id].Botao).Concat(ListaRecentes.Children.OfType<Button>())
        .Concat(BotaoRodape.Visibility == Visibility.Visible ? [BotaoRodape] : []);

    /// <summary>Desenvolvimento (modo --captura): largura e posição do conteúdo, colunas de cada seção, caixas dos cartões, tamanho e
    /// resolução carregada de cada glifo e as linhas de Recentes, em DIP relativos a <paramref name="raiz"/>.</summary>
    internal System.Text.Json.Nodes.JsonObject Medir(UIElement raiz)
    {
        System.Text.Json.Nodes.JsonObject Caixa(FrameworkElement e)
        {
            var r = e.TransformToVisual(raiz).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
            return new() { ["x"] = Math.Round(r.X, 1), ["y"] = Math.Round(r.Y, 1), ["w"] = Math.Round(r.Width, 1), ["h"] = Math.Round(r.Height, 1) };
        }
        var secoes = new System.Text.Json.Nodes.JsonArray();
        foreach (var grade in Secoes.Children.OfType<StackPanel>().Select(s => s.Children.OfType<GradeAdaptavel>().First()))
        {
            var cartoesJson = new System.Text.Json.Nodes.JsonArray();
            foreach (var b in grade.Children.OfType<Button>())
            {
                var c = Caixa(b);
                c["nome"] = AutomationProperties.GetName(b);
                c["habilitado"] = b.IsEnabled;
                if (FindImage(b) is { } img)
                {
                    c["glifo_dip"] = img.ActualWidth;
                    c["glifo_px_carregado"] = (img.Source as BitmapImage)?.PixelWidth ?? 0;
                }
                cartoesJson.Add(c);
            }
            secoes.Add(new System.Text.Json.Nodes.JsonObject { ["colunas"] = grade.ColunasAtuais, ["cartoes"] = cartoesJson });
        }
        var recentes = new System.Text.Json.Nodes.JsonArray();
        foreach (var b in ListaRecentes.Children.OfType<Button>()) { var c = Caixa(b); c["nome"] = AutomationProperties.GetName(b); recentes.Add(c); }
        return new()
        {
            ["conteudo"] = Caixa(Coluna), ["titulo"] = Titulo.Text, ["secoes"] = secoes, ["recentes"] = recentes,
            ["recentes_area"] = PainelRecentes.Visibility == Visibility.Visible ? Caixa((FrameworkElement)ListaRecentes.Parent) : null,
            ["escala"] = XamlRoot?.RasterizationScale ?? 1, ["tema"] = ActualTheme.ToString(),
        };
    }

    static Image? FindImage(DependencyObject d)
    {
        if (d is Image i) return i;
        for (var k = 0; k < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(d); k++)
            if (FindImage(Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(d, k)) is { } achada) return achada;
        return null;
    }

    static Style Estilo(string chave) => (Style)Application.Current.Resources[chave];
}
