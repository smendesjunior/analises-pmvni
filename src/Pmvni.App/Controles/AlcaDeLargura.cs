using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>Alça fina na borda de um painel lateral: arrastar muda a largura do painel (correção 2026-11-16).
/// Fica dentro do painel, na borda <see cref="Borda"/>; o painel é o pai (FrameworkElement) com Width definido, ou <see cref="Alvo"/>.
/// <para>Os painéis laterais de Seções, lista de processos e leis usam esta alça;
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

    // Painéis sobre o conteúdo têm limites próprios, calculados em relação à área de trabalho.
    // A preferência sobrevive à redução temporária dessa área e só é gravada ao soltar a alça.
    Action? dispor;
    internal double Preferida => larguraPreferida;
    // A borda oposta de uma janela móvel limita o gesto e permanece fixa até a reversão ou a soltura.
    internal Func<double?>? LimiteDeAjuste { get; set; }
    internal double? LimiteAoPressionar { get; private set; }
    internal void Ligar(FrameworkElement painel, double padrao, Action atualizar, double? inicial = null)
    {
        // Nas páginas sob demanda o primeiro layout pode ser síncrono, antes de Loaded.
        PosicionarNaBorda();
        Alvo = painel;
        dispor = atualizar;
        larguraDeFabrica = padrao;
        larguraPreferida = Math.Clamp(inicial ?? LarguraGuardada?.Invoke(Chave) ?? padrao, Minimo, Maximo);
    }

    readonly Border traco;
    double antesDoArraste;
    double inicioX, inicioLargura, larguraDeFabrica = double.NaN, larguraPreferida = double.NaN;
    XamlRoot? raizObservada;
    bool ajusteAgendado;
    uint? ponteiro;

    public AlcaDeLargura()
    {
        Width = 10;
        Height = 72;
        traco = new Border { Style = (Style)Application.Current.Resources["PmvniIndicadorLargura"], Margin = new Thickness(2, 0, 2, 0) };
        Children.Add(traco);
        IsTabStop = true;
        UseSystemFocusVisuals = true;
        KeyDown += (_, e) =>
        {
            if (Painel is not { } p) return;
            if (e.Key == Windows.System.VirtualKey.Home) Restaurar(p);
            else if (e.Key is Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right)
            {
                var aumentar = (e.Key == Windows.System.VirtualKey.Right) == (Borda == HorizontalAlignment.Right);
                Aplicar(p, Math.Min(p.ActualWidth + (aumentar ? 16 : -16), LimiteDeAjuste?.Invoke() ?? Maximo));
                Guardar(p);
            }
            else return;
            e.Handled = true;
        };
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        VerticalAlignment = VerticalAlignment.Center;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        ToolTipService.SetToolTip(this, "Arraste para ajustar a largura (duplo clique volta ao tamanho padrão)");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, "Ajustar a largura do painel");
        Loaded += (_, _) =>
        {
            PosicionarNaBorda();
            if (dispor is not null || Painel is not { } p) return;
            if (double.IsNaN(larguraDeFabrica)) larguraDeFabrica = p.Width;
            if (double.IsNaN(larguraPreferida)) larguraPreferida = larguraDeFabrica;
            if (Chave.Length > 0 && LarguraGuardada?.Invoke(Chave) is { } guardada && double.IsFinite(guardada))
                larguraPreferida = guardada;
            if (raizObservada is not null) raizObservada.Changed -= AoMudarRaiz;
            raizObservada = XamlRoot;
            if (raizObservada is not null) raizObservada.Changed += AoMudarRaiz;
            Aplicar(p, larguraPreferida);
        };
        Unloaded += (_, _) =>
        {
            if (raizObservada is not null) raizObservada.Changed -= AoMudarRaiz;
            raizObservada = null;
            ponteiro = null;
            LimiteAoPressionar = null;
        };
        PointerPressed += AoPressionar;
        PointerMoved += AoMover;
        PointerReleased += (_, e) => Soltar(e);
        PointerCaptureLost += CancelarArraste;
        PointerCanceled += CancelarArraste;
        DoubleTapped += (_, e) =>
        {
            if (Painel is not { } p || double.IsNaN(larguraDeFabrica)) return;
            Restaurar(p);
            e.Handled = true;
        };
    }

    void PosicionarNaBorda()
    {
        Canvas.SetZIndex(this, 100);
        HorizontalAlignment = traco.HorizontalAlignment = Borda;
        Grid.SetRowSpan(this, 99);
        Grid.SetColumnSpan(this, 99);
        // A faixa de toque ocupa os primeiros 10 DIPs internos, inclusive quando há padding.
        if (Parent is Grid grade)
        {
            var recuo = grade.Padding;
            Margin = Borda == HorizontalAlignment.Left
                ? new Thickness(-recuo.Left, 0, 0, 0)
                : new Thickness(0, 0, -recuo.Right, 0);
        }
    }

    void Restaurar(FrameworkElement p)
    {
        larguraPreferida = larguraDeFabrica;
        Aplicar(p, larguraPreferida);
        if (Chave.Length > 0) LarguraMudou?.Invoke(Chave, double.NaN);
    }

    void Guardar(FrameworkElement p)
    {
        if (!double.IsFinite(p.Width)) return;
        if (dispor is null) larguraPreferida = p.Width;
        if (Chave.Length > 0) LarguraMudou?.Invoke(Chave, larguraPreferida);
    }

    FrameworkElement? Painel => Alvo ?? Parent as FrameworkElement;

    void AoMudarRaiz(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        // Fora do layout, inclusive quando a janela muda de monitor e de escala.
        if (ajusteAgendado) return;
        ajusteAgendado = DispatcherQueue.TryEnqueue(() =>
        {
            ajusteAgendado = false;
            if (raizObservada is not null && ponteiro is null && Painel is { } p)
                Aplicar(p, larguraPreferida);
        });
    }

    void Aplicar(FrameworkElement p, double largura)
    {
        // A janela limita a largura visível sem sobrescrever a preferência do usuário.
        if (!double.IsFinite(largura)) return;
        if (dispor is not null)
        {
            larguraPreferida = Math.Clamp(largura, Minimo, Maximo);
            dispor();
            return;
        }
        var janela = XamlRoot?.Size.Width ?? 0;
        var teto = janela > 0 ? Math.Min(Maximo, janela * 0.4) : Maximo;
        if (Chave == "relatorios.secoes" && janela is > 0 and < 1400)
            teto = Math.Min(teto, Math.Max(280, Math.Round(janela * 0.3)));
        largura = Math.Clamp(largura, Minimo, Math.Max(Minimo, teto));
        if (p.Width == largura) return;
        p.Width = largura;
        Redimensionado?.Invoke(largura);
    }

    void AoPressionar(object sender, PointerRoutedEventArgs e)
    {
        if (ponteiro is not null || Painel is not { } p || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !CapturePointer(e.Pointer)) return;
        ponteiro = e.Pointer.PointerId;
        antesDoArraste = larguraPreferida;
        LimiteAoPressionar = LimiteDeAjuste?.Invoke();
        inicioX = e.GetCurrentPoint(null).Position.X;
        inicioLargura = double.IsFinite(p.Width) ? p.Width : p.ActualWidth;
        e.Handled = true;
    }

    void AoMover(object sender, PointerRoutedEventArgs e)
    {
        if (ponteiro != e.Pointer.PointerId || Painel is not { } p) return;
        var dx = e.GetCurrentPoint(null).Position.X - inicioX;
        if (Borda == HorizontalAlignment.Left) dx = -dx;
        Aplicar(p, Math.Min(inicioLargura + dx, LimiteAoPressionar ?? Maximo));
        e.Handled = true;
    }

    void CancelarArraste(object sender, PointerRoutedEventArgs e)
    {
        if (ponteiro != e.Pointer.PointerId) return;
        ponteiro = null;
        if (Painel is { } p) Aplicar(p, antesDoArraste);
        LimiteAoPressionar = null;
    }

    void Soltar(PointerRoutedEventArgs e)
    {
        if (ponteiro != e.Pointer.PointerId) return;
        ponteiro = null;
        ReleasePointerCapture(e.Pointer);
        if (Painel is { } p)
        {
            if (p.Width != inicioLargura) Guardar(p);
            else Aplicar(p, antesDoArraste);
        }
        LimiteAoPressionar = null;
        e.Handled = true;
    }
}
