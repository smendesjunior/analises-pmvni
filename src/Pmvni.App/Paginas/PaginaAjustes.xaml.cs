using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Pmvni.Legislacao;
using System.Runtime.CompilerServices;

namespace Pmvni.App;

/// <summary>Página do módulo Ajustes (desenho §9): só a parte visual. Quem a preenche e reage às escolhas é a janela
/// (<c>MainWindow.Ajustes.cs</c>), pelos elementos <c>internal</c> e pelos eventos das linhas da legislação. É criada uma vez e
/// trocada por Visibility.</summary>
public sealed partial class PaginaAjustes : UserControl
{
    readonly Dictionary<string, StackPanel> categorias = new(StringComparer.Ordinal);
    readonly Dictionary<string, NavigationViewItem> itensMenu = new(StringComparer.Ordinal);

    public PaginaAjustes()
    {
        InitializeComponent();
        // O menu sai de CategoriasAjustes.Menu (a ordem é testada); "Sistema" vai para o rodapé, como no WinStatusBar.
        foreach (var pagina in Paginas.Children.OfType<StackPanel>())
            categorias.Add((string)pagina.Tag, pagina);
        foreach (var c in CategoriasAjustes.Menu)
        {
            var item = new NavigationViewItem { Content = c.Titulo, Tag = c.Tag, Icon = new FontIcon { Glyph = c.Glifo } };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, c.Titulo);
            if (c.Pai is { } pai && itensMenu.TryGetValue(pai, out var mae)) { mae.MenuItems.Add(item); mae.IsExpanded = true; }
            else (c.Rodape ? Menu.FooterMenuItems : Menu.MenuItems).Add(item);
            itensMenu[c.Tag] = item;
        }
        Menu.SelectedItem = itensMenu[CategoriasAjustes.Geral];
        // Menu só com ícones abaixo de 860 px (como o WinStatusBar).
        SizeChanged += (_, e) => Menu.PaneDisplayMode = e.NewSize.Width < 860 ? NavigationViewPaneDisplayMode.LeftCompact : NavigationViewPaneDisplayMode.Left;
    }

    /// <summary>A categoria à vista (a etiqueta de <see cref="CategoriasAjustes"/>).</summary>
    public string CategoriaAtual { get; private set; } = CategoriasAjustes.Geral;

    /// <summary>Mostra a categoria e rola até uma seção dela (por exemplo, as leis anexadas em Legislação).</summary>
    public void MostrarSecao(string tag, FrameworkElement secao)
    {
        MostrarCategoria(tag);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () =>
            {
                if (CategoriaAtual != tag || !secao.IsLoaded || Rolagem.Content is not FrameworkElement conteudo) return;
                Rolagem.UpdateLayout();
                // A origem do conteúdo já exclui o recuo externo do painel.
                var y = secao.TransformToVisual(conteudo).TransformPoint(default).Y;
                Rolagem.ChangeView(null, Math.Clamp(y, 0, Rolagem.ScrollableHeight), null, disableAnimation: true);
            });
    }

    /// <summary>Mostra a categoria (pelo menu, pela pesquisa ou pelos botões "Abrir Ajustes" dos módulos).</summary>
    public void MostrarCategoria(string tag)
    {
        var c = CategoriasAjustes.De(tag).Tag;
        if (itensMenu.TryGetValue(c, out var item) && !ReferenceEquals(Menu.SelectedItem, item)) Menu.SelectedItem = item;
        else Trocar(c);
    }

    void AoEscolherCategoria(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem { Tag: string tag }) Trocar(tag);
    }

    // O XAML adia os formulários mais caros. A busca pode ler os rótulos sem
    // iniciar serviços, registrar eventos de edição ou mudar a página exibida.
    internal event Action<string>? CategoriaCriada;
    internal bool CategoriaPronta(string tag) => categorias.ContainsKey(tag);
    internal Action? MontarSites { private get; set; }

    // Os campos de cada site também entram no índice de pesquisa.
    void PrepararSites()
    {
        MontarSites?.Invoke();
        MontarSites = null;
    }

    StackPanel? ObterCategoria(string tag)
    {
        if (categorias.TryGetValue(tag, out var pagina)) return pagina;
        var nome = tag switch
        {
            CategoriasAjustes.Relatorios => nameof(CategoriaRelatorios),
            CategoriasAjustes.Modulos => nameof(CategoriaModulos),
            CategoriasAjustes.Ia => nameof(CategoriaIa),
            CategoriasAjustes.Sobre => nameof(CategoriaSobre),
            _ => null
        };
        return nome is null ? null : (StackPanel)FindName(nome);
    }

    internal void PrepararCategoria(string tag)
    {
        if (tag == CategoriasAjustes.Pastas) PrepararSites();
        if (CategoriaPronta(tag) || ObterCategoria(tag) is not { } pagina) return;
        categorias.Add(tag, pagina);
        CategoriaCriada?.Invoke(tag);
    }

    void Trocar(string tag)
    {
        PrepararCategoria(tag);
        var categoria = CategoriasAjustes.De(tag);
        TituloCategoria.Text = categoria.Titulo;
        DescricaoCategoria.Text = categoria.Ajuda;
        var mudou = CategoriaAtual != tag;
        CategoriaAtual = tag;
        bool correio = tag == CategoriasAjustes.Correio;
        AreaPreferenciasCorreio.Visibility = correio ? Visibility.Visible : Visibility.Collapsed;
        Rolagem.Visibility = correio ? Visibility.Collapsed : Visibility.Visible;
        TrilhaModelos.Visibility = tag == CategoriasAjustes.Modelos ? Visibility.Visible : Visibility.Collapsed;
        AtualizarEstadoSalvo();
        foreach (var (t, pagina) in categorias) pagina.Visibility = t == tag ? Visibility.Visible : Visibility.Collapsed;
        Rolagem.ChangeView(null, 0, null, disableAnimation: true);
        if (mudou && !correio) Movimento.Painel(Rolagem);
        CategoriaMostrada?.Invoke(tag);
    }

    bool falhaGravacao;
    void AtualizarEstadoSalvo()
    {
        AvisoDeGravacao.Visibility = falhaGravacao || CategoriaAtual is CategoriasAjustes.Modelos or CategoriasAjustes.Correio
            ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void InformarGravacao(string? erro)
    {
        if (falhaGravacao == (erro is not null)) return;
        falhaGravacao = erro is not null;
        if (falhaGravacao) RegistroErros.Aviso("ajustes.gravacao");
        AtualizarEstadoSalvo();
    }

    /// <summary>Uma categoria passou a ser vista (a de Inteligência artificial consulta os agentes sozinha).</summary>
    internal event Action<string>? CategoriaMostrada;

    /// <summary>Linha de cartão: controle à direita ou embaixo, conforme a largura (<see cref="LinhaAjuste"/>).</summary>
    void AoMudarTamanhoDaLinha(object sender, SizeChangedEventArgs e)
    {
        if (sender is Grid linha) LinhaAjuste.Ajustar(linha, e.NewSize.Width);
    }

    /// <summary>Título digitado numa linha (ao sair da caixa ou com Enter): devolve a mensagem de recusa, ou null se valeu.</summary>
    internal Func<string, string, Task<string?>>? TituloEditado { get; set; }

    /// <summary>O usuário saiu de uma caixa de título (aplicada ou não): a janela refaz a tela adiada durante a edição.</summary>
    internal event Action? TituloConcluido;

    /// <summary>Devolve false quando o acervo recusa a esfera escolhida.</summary>
    internal Func<string, Esfera, Task<bool>>? EsferaEscolhida { get; set; }

    /// <summary>"Substituir arquivo…" de uma linha (id).</summary>
    internal event Action<string>? SubstituirPedido;

    /// <summary>"Excluir" de uma linha (id).</summary>
    internal event Action<string>? ExcluirPedido;

    public static int IndiceDaEsfera(Esfera e) => Esferas.Indice(e);

    public static string NomeSubstituirArquivo(string titulo) => $"Substituir arquivo da lei {titulo}";

    public static string NomeExcluirLei(string titulo) => $"Excluir lei {titulo}";

    public static Visibility VisivelSe(string? texto) => string.IsNullOrEmpty(texto) ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>O modelo vincula o DataContext da grade à lei exibida, inclusive ao reciclar uma linha.</summary>
    static LinhaAnexo? LinhaDe(object sender) => (sender as FrameworkElement)?.DataContext as LinhaAnexo;

    async void AoSairDoTitulo(object sender, RoutedEventArgs e)
    {
        await AplicarTituloAsync(sender as TextBox);
        TituloConcluido?.Invoke();
    }

    async void AoTeclarNoTitulo(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Enter) return;
        e.Handled = true;
        await AplicarTituloAsync(sender as TextBox);
    }

    // O ItemsRepeater pode reutilizar o controle. A confirmação pertence à linha e dura até ela ser substituída.
    readonly ConditionalWeakTable<LinhaAnexo, EdicaoDeCampo<string>> titulos = new();
    readonly ConditionalWeakTable<LinhaAnexo, EdicaoDeCampo<Esfera>> esferas = new();

    sealed class EdicaoDeCampo<T>(T inicial)
    {
        T confirmado = inicial;
        T pedido = inicial;
        Task ultima = Task.CompletedTask;
        int geracao;

        public Task AplicarAsync(T valor, Func<Task<bool>> gravar, Action<T> reverter)
        {
            // Enter seguido de saída da caixa deve aguardar a mesma gravação.
            if (!ultima.IsCompleted && EqualityComparer<T>.Default.Equals(pedido, valor)) return ultima;
            pedido = valor;
            return ultima = GravarNaOrdemAsync(ultima, ++geracao);

            async Task GravarNaOrdemAsync(Task anterior, int vez)
            {
                await anterior;
                if (EqualityComparer<T>.Default.Equals(confirmado, valor)) return;
                // Uma falha do manipulador não pode impedir a próxima tentativa neste campo.
                bool aceito;
                try { aceito = await gravar(); }
                catch (Exception erro) { RegistroErros.Gravar("legislacao.editar", erro); aceito = false; }
                if (aceito) confirmado = valor;
                else if (vez == geracao) reverter(confirmado);
            }
        }
    }

    Task AplicarTituloAsync(TextBox? caixa)
    {
        if (caixa is null || LinhaDe(caixa) is not { } linha || TituloEditado is not { } editar) return Task.CompletedTask;
        var texto = caixa.Text;
        // A releitura mantém o registro original enquanto há foco. Compare com a última edição já aceita.
        return titulos.GetValue(linha, static l => new(l.Titulo)).AplicarAsync(texto.Trim(),
            async () => await editar(linha.Id, texto) is null,
            anterior =>
            {
                if (ReferenceEquals(LinhaDe(caixa), linha) && caixa.Text == texto) caixa.Text = anterior;
            });
    }

    async void AoMudarEsfera(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox caixa) await AplicarEsferaAsync(caixa);
    }

    Task AplicarEsferaAsync(ComboBox caixa)
    {
        var indice = caixa.SelectedIndex;
        if (indice < 0 || indice >= Esferas.Ordem.Count || LinhaDe(caixa) is not { } linha || EsferaEscolhida is not { } escolher)
            return Task.CompletedTask;
        var esfera = Esferas.Ordem[indice];
        return esferas.GetValue(linha, static l => new(l.Esfera)).AplicarAsync(esfera,
            () => escolher(linha.Id, esfera),
            anterior =>
            {
                if (ReferenceEquals(LinhaDe(caixa), linha) && caixa.SelectedIndex == indice)
                    caixa.SelectedIndex = IndiceDaEsfera(anterior);
            });
    }

    void AoSubstituir(object sender, RoutedEventArgs e) { if (LinhaDe(sender) is { } l) SubstituirPedido?.Invoke(l.Id); }

    void AoExcluir(object sender, RoutedEventArgs e) { if (LinhaDe(sender) is { } l) ExcluirPedido?.Invoke(l.Id); }
}
