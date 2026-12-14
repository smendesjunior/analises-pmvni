using System.Runtime.CompilerServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Pmvni.App;

/// <summary>Um balão reutilizável por janela. O conteúdo nunca captura o ponteiro ou o foco.</summary>
internal sealed class Baloes
{
    static readonly ConditionalWeakTable<UIElement, Baloes> janelas = new();
    readonly Popup popup = new() { IsHitTestVisible = false, ShouldConstrainToRootBounds = true, IsLightDismissEnabled = false };
    readonly DispatcherTimer espera = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly Border cartao = (Border)((DataTemplate)Application.Current.Resources["PmvniBalao"]).LoadContent();
    FrameworkElement? alvo;
    object? dicaNativa;
    TextoDica? dicaPendente;
    bool porTeclado;

    Baloes()
    {
        espera.Tick += (_, _) => Exibir();
        cartao.Loaded += (_, _) => Movimento.Dica(cartao, popup.DesiredPlacement == PopupPlacementMode.Right);
    }

    internal static bool EhBotao(FrameworkElement elemento) =>
        elemento is ButtonBase or SplitButton or ToggleSwitch or MenuFlyoutItemBase or SelectorBarItem or NavigationViewItem or CabecalhoMovel;

    internal static void Instalar(Window janela)
    {
        var raiz = (FrameworkElement)janela.Content;
        Acompanhar(raiz);
        janela.Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) Fechar(raiz);
        };
        raiz.SizeChanged += (_, _) => Fechar(raiz);
    }

    // PointerEntered e a delegação da janela usam a mesma espera cancelável por alvo.
    internal static void Preparar(FrameworkElement botao)
    {
        botao.PointerEntered += (_, e) =>
        {
            if (PodeMostrar(e)) Abrir(botao, teclado: false);
        };
    }

    // Delegação para controles criados pelos modelos do WinUI, listas virtualizadas e botões sem dica explícita.
    internal static void Acompanhar(FrameworkElement area)
    {
        object? origem = null;
        area.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            if (!PodeMostrar(e) || origem == e.OriginalSource) return;
            origem = e.OriginalSource;
            if (Encontrar(origem) is { } botao) Abrir(botao, teclado: false);
            else FecharAoRolar(area);
        }), true);
        area.PointerExited += (_, _) => { origem = null; FecharAoRolar(area); };
        area.Unloaded += (_, _) => { origem = null; Fechar(area); };
        area.GotFocus += (_, e) =>
        {
            if (Encontrar(e.OriginalSource) is { FocusState: FocusState.Keyboard } botao) Abrir(botao, teclado: true);
        };
        area.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => CancelarClique(area)), true);
        area.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, _) => Fechar(area)), true);
        area.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) => FecharAoRolar(area)), true);
        area.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Escape or VirtualKey.Enter or VirtualKey.Space) Fechar(area);
        };
    }

    static bool PodeMostrar(PointerRoutedEventArgs e) =>
        e.Pointer.PointerDeviceType != PointerDeviceType.Touch && !e.Pointer.IsInContact;

    static FrameworkElement? Encontrar(object origem)
    {
        for (DependencyObject? o = origem as UIElement; o is not null; o = VisualTreeHelper.GetParent(o))
        {
            if (o is FrameworkElement elemento && (EhBotao(elemento) ||
                elemento is Border && Dicas.De(elemento) is not null)) return elemento;
            if (o is ScrollViewer or ListViewItem) break;
        }
        return null;
    }

    internal static TextoDica? Conteudo(FrameworkElement botao)
    {
        var nome = Dicas.NomeDe(botao)?.Trim() ?? "";
        var dica = Dicas.De(botao);
        if (dica is not null)
        {
            // O rótulo de um mesmo botão pode mudar, por exemplo de "Expandir" para "Recolher".
            if (nome.Length > 0 && Dicas.GetDescricao(botao) == dica.Descricao)
                dica = dica with { Titulo = DicasComandos.Titulo(nome, Dicas.GetAtalho(botao)) };
            if (dica.Titulo.Length > 0 && dica.Descricao.Length > 0) return dica;
        }
        var texto = Dicas.Texto(botao).Trim();
        if (nome.Length == 0) nome = texto;
        if (nome.Length == 0) return null;
        var descricao = texto.Length > 0 && texto != nome ? texto : AutomationProperties.GetHelpText(botao);
        if (string.IsNullOrWhiteSpace(descricao) || descricao == nome)
            descricao = DescricoesDeBotoes.Para(nome) ?? botao switch
            {
                RadioButton => "Seleciona esta opção no grupo.",
                CheckBox or ToggleSwitch => "Ativa ou desativa esta opção.",
                ToggleButton { Name: "ExpanderHeader" } => "Mostra ou recolhe as opções desta seção.",
                SelectorBarItem => $"Mostra o conteúdo da aba {nome}.",
                NavigationViewItem => $"Mostra as opções de {nome}.",
                DropDownButton or MenuFlyoutSubItem => $"Abre o menu de {nome}.",
                _ => null,
            };
        if (string.IsNullOrWhiteSpace(descricao)) return null;
        return DicasComandos.Livre(nome, descricao, AutomationProperties.GetAcceleratorKey(botao));
    }

    static void Abrir(FrameworkElement botao, bool teclado)
    {
        if (!botao.IsLoaded || botao.XamlRoot?.Content is not { } raiz) return;
        var baloes = janelas.GetValue(raiz, _ => new Baloes());
        if (baloes.alvo == botao)
        {
            if (teclado && !baloes.porTeclado)
            {
                baloes.porTeclado = true;
                if (baloes.espera.IsEnabled) baloes.Exibir();
            }
            return;
        }
        baloes.Ocultar();
        if (Conteudo(botao) is not { } dica) return;
        baloes.dicaPendente = dica;
        baloes.Agendar(botao, teclado);
    }

    void Agendar(FrameworkElement botao, bool teclado)
    {
        alvo = botao;
        porTeclado = teclado;
        // Alguns controles antigos recebem uma string pelo ToolTipService. Não abrir uma segunda dica após a espera nativa.
        dicaNativa = ToolTipService.GetToolTip(botao);
        if (dicaNativa is not null) ToolTipService.SetToolTip(botao, null);
        botao.PointerExited += AoSair;
        botao.LostFocus += AoPerderFoco;
        botao.Unloaded += AoPerderFoco;
        if (teclado) Exibir();
        else espera.Start();
    }

    void Exibir()
    {
        espera.Stop();
        if (alvo is not { IsLoaded: true, Visibility: Visibility.Visible, XamlRoot: { } raiz } botao ||
            botao.ActualWidth <= 0 || botao.ActualHeight <= 0)
        {
            Ocultar();
            return;
        }
        // A dica nativa pode conter a única descrição do botão. Ela foi retirada durante a espera.
        var dica = dicaPendente;
        if (dica is null) { Ocultar(); return; }
        var lateral = botao is MenuFlyoutItemBase || NoTrilho(botao);
        cartao.Margin = new Thickness(8);
        cartao.RequestedTheme = botao.ActualTheme;
        ((TextBlock)cartao.FindName("Titulo")).Text = dica.Titulo;
        ((TextBlock)cartao.FindName("Descricao")).Text = dica.Descricao;
        var motivo = (TextBlock)cartao.FindName("Motivo");
        motivo.Text = dica.Motivo ?? "";
        motivo.Visibility = motivo.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Não criar uma janela nativa sobre os controles vizinhos. Só abrir quando houver um
        // lado livre na própria janela, inclusive em escalas maiores e em menus estreitos.
        var janela = raiz.Size;
        cartao.Measure(new Windows.Foundation.Size(janela.Width, double.PositiveInfinity));
        var tam = cartao.DesiredSize;
        var caixa = botao.TransformToVisual(raiz.Content).TransformBounds(
            new Windows.Foundation.Rect(0, 0, botao.ActualWidth, botao.ActualHeight));
        var direita = janela.Width - caixa.Right >= tam.Width;
        var esquerda = caixa.Left >= tam.Width;
        var abaixo = janela.Height - caixa.Bottom >= tam.Height;
        var acima = caixa.Top >= tam.Height;
        if (tam.Height > janela.Height || tam.Width > janela.Width || caixa.Right <= 0 || caixa.Bottom <= 0 ||
            caixa.Left >= janela.Width || caixa.Top >= janela.Height || !(direita || esquerda || abaixo || acima))
        {
            Ocultar();
            return;
        }
        popup.XamlRoot = raiz;
        popup.Child = cartao;
        popup.DesiredPlacement = (lateral && (direita || esquerda)) || !(abaixo || acima)
            ? (direita ? PopupPlacementMode.Right : PopupPlacementMode.Left)
            : (abaixo ? PopupPlacementMode.Bottom : PopupPlacementMode.Top);
        popup.PlacementTarget = botao;
        popup.IsOpen = true;
    }

    static bool NoTrilho(FrameworkElement botao)
    {
        for (DependencyObject? o = botao; o is not null; o = VisualTreeHelper.GetParent(o))
            if (o is Trilho) return true;
        return false;
    }

    void AoSair(object sender, PointerRoutedEventArgs e) => Ocultar();
    void AoPerderFoco(object sender, RoutedEventArgs e) => Ocultar();

    void Ocultar()
    {
        if (alvo is not { } botao) return;
        espera.Stop();
        dicaPendente = null;
        alvo = null;
        botao.PointerExited -= AoSair;
        botao.LostFocus -= AoPerderFoco;
        botao.Unloaded -= AoPerderFoco;
        popup.IsOpen = false;
        popup.PlacementTarget = null;
        if (dicaNativa is not null && ToolTipService.GetToolTip(botao) is null)
            ToolTipService.SetToolTip(botao, dicaNativa);
        dicaNativa = null;
    }

    static void CancelarClique(FrameworkElement area)
    {
        if (area.XamlRoot?.Content is not { } raiz || !janelas.TryGetValue(raiz, out var b)) return;
        // Mantém o alvo até PointerExited para não reabrir ao mover do ícone ao texto durante o clique.
        // Não consumir o evento nem tocar no foco ou na captura do botão.
        b.espera.Stop();
        b.popup.IsOpen = false;
        b.porTeclado = false;
    }

    internal static async Task ConferirAsync(Button botao)
    {
        var raiz = botao.XamlRoot.Content;
        var b = janelas.GetValue(raiz, _ => new Baloes());
        try
        {
            b.Ocultar();
            Abrir(botao, teclado: false);
            if (!b.espera.IsEnabled || b.popup.IsOpen) throw new InvalidOperationException("Dica de ponteiro sem espera.");
            CancelarClique(botao);
            Abrir(botao, teclado: false);
            if (b.espera.IsEnabled || b.popup.IsOpen) throw new InvalidOperationException("Dica reabriu durante o clique.");
            b.Ocultar();
            Abrir(botao, teclado: false);
            await Task.Delay(750);
            if (!b.popup.IsOpen || b.popup.IsHitTestVisible || b.cartao.IsHitTestVisible || b.popup.IsLightDismissEnabled)
                throw new InvalidOperationException("Dica ausente ou interativa.");
            var centro = botao.TransformToVisual(raiz).TransformPoint(
                new Windows.Foundation.Point(botao.ActualWidth / 2, botao.ActualHeight / 2));
            if (!VisualTreeHelper.FindElementsInHostCoordinates(centro, raiz).Contains(botao))
                throw new InvalidOperationException("O botão não recebe o ponteiro com a dica aberta.");
            CancelarClique(botao);
            if (b.popup.IsOpen) throw new InvalidOperationException("Dica continuou aberta após o clique.");
            b.Ocultar();
            Abrir(botao, teclado: true);
            if (!b.popup.IsOpen || b.espera.IsEnabled) throw new InvalidOperationException("A ajuda por teclado não foi imediata.");
        }
        finally { b.Ocultar(); }
    }

    internal static void Fechar(FrameworkElement area)
    {
        if (area.XamlRoot?.Content is { } raiz && janelas.TryGetValue(raiz, out var baloes)) baloes.Ocultar();
    }

    internal static void FecharAoRolar(FrameworkElement area)
    {
        if (area.XamlRoot?.Content is { } raiz && janelas.TryGetValue(raiz, out var baloes) && !baloes.porTeclado)
            baloes.Ocultar();
    }
}
