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
    readonly Popup popup = new() { IsHitTestVisible = false, ShouldConstrainToRootBounds = false };
    readonly Border cartao = (Border)((DataTemplate)Application.Current.Resources["PmvniBalao"]).LoadContent();
    FrameworkElement? alvo;
    object? dicaNativa;
    bool porTeclado;

    Baloes()
    {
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

    // Os botões com dicas do catálogo já respondem ao primeiro PointerEntered, sem esperar movimento.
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
        }), true);
        area.PointerExited += (_, _) => origem = null;
        area.Unloaded += (_, _) => { origem = null; Fechar(area); };
        area.GotFocus += (_, e) =>
        {
            if (Encontrar(e.OriginalSource) is { FocusState: FocusState.Keyboard } botao) Abrir(botao, teclado: true);
        };
        area.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => Fechar(area)), true);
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
        if (baloes.alvo == botao) return;
        baloes.Ocultar();
        if (Conteudo(botao) is not { } dica) return;
        baloes.Mostrar(botao, dica, teclado);
    }

    void Mostrar(FrameworkElement botao, TextoDica dica, bool teclado)
    {
        alvo = botao;
        porTeclado = teclado;
        // Alguns controles antigos recebem uma string pelo ToolTipService. Não abrir uma segunda dica após a espera nativa.
        dicaNativa = ToolTipService.GetToolTip(botao);
        if (dicaNativa is not null) ToolTipService.SetToolTip(botao, null);
        var lateral = botao is MenuFlyoutItemBase || NoTrilho(botao);
        cartao.Margin = lateral ? new Thickness(8, 0, 8, 0) : new Thickness(0, 7, 0, 7);
        cartao.RequestedTheme = botao.ActualTheme;
        ((TextBlock)cartao.FindName("Titulo")).Text = dica.Titulo;
        ((TextBlock)cartao.FindName("Descricao")).Text = dica.Descricao;
        var motivo = (TextBlock)cartao.FindName("Motivo");
        motivo.Text = dica.Motivo ?? "";
        motivo.Visibility = motivo.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        popup.XamlRoot = botao.XamlRoot;
        popup.Child = cartao;
        popup.DesiredPlacement = lateral ? PopupPlacementMode.Right : PopupPlacementMode.Bottom;
        popup.PlacementTarget = botao;
        botao.PointerExited += AoSair;
        botao.LostFocus += AoPerderFoco;
        botao.Unloaded += AoPerderFoco;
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
