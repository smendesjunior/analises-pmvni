using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>Alça fina na borda de um painel lateral: arrastar muda a largura do painel (correção 2026-11-16).
/// Fica dentro do painel, na borda <see cref="Borda"/>; o painel é o pai (FrameworkElement) com Width definido, ou <see cref="Alvo"/>.
/// <para>2026-12-02: todos os painéis laterais (Seções, lista de processos, leis, painel do processo no Acompanhamento) usam esta alça;
/// com <see cref="Chave"/>, a largura escolhida fica nos Ajustes (<see cref="LarguraGuardada"/>, <see cref="LarguraMudou"/>) e volta ao
/// reabrir. Duplo clique volta à largura de fábrica.</para></summary>
public sealed partial class AlcaDeLargura : Grid
{
    public HorizontalAlignment Borda { get; set; } = HorizontalAlignment.Right;
    public double Minimo { get; set; } = 220;
    public double Maximo { get; set; } = 720;
    /// <summary>O painel redimensionado, quando não é o pai (ex.: um Border cujo filho é a grade onde a alça fica).</summary>
    public FrameworkElement? Alvo { get; set; }
    /// <summary>A chave da largura guardada nos Ajustes ("processos.lista"…); vazia = não guarda.</summary>
    public string Chave { get; set; } = "";

    /// <summary>A largura guardada para a chave (null = nenhuma). Ligado pela janela aos Ajustes.</summary>
    public static Func<string, double?>? LarguraGuardada { get; set; }
    /// <summary>A largura mudou pelo arraste (ou voltou à de fábrica: NaN). Ligado pela janela aos Ajustes.</summary>
    public static Action<string, double>? LarguraMudou { get; set; }

    /// <summary>O painel mudou de largura pela alça (quem depende dele, como uma coluna, acompanha).</summary>
    public event Action<double>? Redimensionado;

    double inicioX, inicioLargura, larguraDeFabrica = double.NaN;
    uint? ponteiro;

    public AlcaDeLargura()
    {
        Width = 8;
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        VerticalAlignment = VerticalAlignment.Stretch;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        ToolTipService.SetToolTip(this, "Arraste para ajustar a largura (duplo clique volta ao tamanho padrão)");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, "Ajustar a largura do painel");
        Loaded += (_, _) =>
        {
            HorizontalAlignment = Borda;
            Grid.SetRowSpan(this, 99);
            Grid.SetColumnSpan(this, 99);
            Canvas.SetZIndex(this, 100);
            if (Painel is { } p)
            {
                if (double.IsNaN(larguraDeFabrica)) larguraDeFabrica = p.Width;
                if (Chave.Length > 0 && LarguraGuardada?.Invoke(Chave) is { } guardada && !double.IsNaN(guardada))
                    Aplicar(p, Math.Clamp(guardada, Minimo, Maximo));
            }
        };
        PointerPressed += AoPressionar;
        PointerMoved += AoMover;
        PointerReleased += (_, e) => Soltar(e);
        PointerCaptureLost += (_, e) => { if (ponteiro == e.Pointer.PointerId) ponteiro = null; };
        PointerCanceled += (_, e) => { if (ponteiro == e.Pointer.PointerId) ponteiro = null; };
        DoubleTapped += (_, e) =>
        {
            if (Painel is not { } p || double.IsNaN(larguraDeFabrica)) return;
            Aplicar(p, larguraDeFabrica);
            if (Chave.Length > 0) LarguraMudou?.Invoke(Chave, double.NaN);
            e.Handled = true;
        };
    }

    FrameworkElement? Painel => Alvo ?? Parent as FrameworkElement;

    void Aplicar(FrameworkElement p, double largura)
    {
        p.Width = largura;
        Redimensionado?.Invoke(largura);
    }

    void AoPressionar(object sender, PointerRoutedEventArgs e)
    {
        if (ponteiro is not null || Painel is not { } p || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !CapturePointer(e.Pointer)) return;
        ponteiro = e.Pointer.PointerId;
        inicioX = e.GetCurrentPoint(null).Position.X;
        inicioLargura = p.ActualWidth;
        e.Handled = true;
    }

    void AoMover(object sender, PointerRoutedEventArgs e)
    {
        if (ponteiro != e.Pointer.PointerId || Painel is not { } p) return;
        var dx = e.GetCurrentPoint(null).Position.X - inicioX;
        if (Borda == HorizontalAlignment.Left) dx = -dx;
        // Auditoria 2026-11-16: cada painel fica com no máximo 40 % da janela, para os dois juntos nunca esmagarem as folhas.
        var teto = XamlRoot is { } raiz && raiz.Size.Width > 0 ? Math.Max(Minimo, Math.Min(Maximo, raiz.Size.Width * 0.4)) : Maximo;
        Aplicar(p, Math.Clamp(inicioLargura + dx, Minimo, teto));
        e.Handled = true;
    }

    void Soltar(PointerRoutedEventArgs e)
    {
        if (ponteiro != e.Pointer.PointerId) return;
        ponteiro = null;
        ReleasePointerCapture(e.Pointer);
        if (Chave.Length > 0 && Painel is { } p) LarguraMudou?.Invoke(Chave, p.Width);
        e.Handled = true;
    }
}
