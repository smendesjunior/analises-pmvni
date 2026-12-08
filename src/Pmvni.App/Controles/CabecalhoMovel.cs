using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace Pmvni.App;

internal sealed class CabecalhoMovel : Grid
{
    public CabecalhoMovel()
    {
        Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        PointerPressed += (_, e) => Pressionar(e);
        PointerMoved += (_, e) => Arrastar(e);
        PointerReleased += (_, e) => Soltar(e);
        PointerCaptureLost += (_, e) => Cancelar(e);
        PointerCanceled += (_, e) => Cancelar(e);
    }
    public event Action<Point>? InicioDoArraste;
    public event Action? CliqueDoPonteiro;
    public event Action<double>? MovendoColuna;
    public event Action? ArrasteCancelado;
    public event Action<Point>? SoltouColuna;
    private uint? ponteiro;
    private Point inicio;
    private bool movendo;

    private void Pressionar(PointerRoutedEventArgs e)
    {
        if (ponteiro is not null || !e.GetCurrentPoint(this).Properties.IsPrimary ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !CapturePointer(e.Pointer))
        {
            return;
        }
        InicioDoArraste?.Invoke(e.GetCurrentPoint(null).Position);
        ponteiro = e.Pointer.PointerId;
        inicio = e.GetCurrentPoint(null).Position;
        movendo = false;
        e.Handled = true;
    }

    private void Arrastar(PointerRoutedEventArgs e)
    {
        if (ponteiro != e.Pointer.PointerId) { return; }
        var x = e.GetCurrentPoint(null).Position.X;
        if (Math.Abs(x - inicio.X) >= 5)
        {
            movendo = true;
            Opacity = .65;
        }
        if (movendo) MovendoColuna?.Invoke(x);
        e.Handled = true;
    }

    private void Cancelar(PointerRoutedEventArgs e)
    {
        if (ponteiro != e.Pointer.PointerId) return;
        ponteiro = null;
        movendo = false;
        Opacity = 1;
        ArrasteCancelado?.Invoke();
    }

    private void Soltar(PointerRoutedEventArgs e)
    {
        if (ponteiro != e.Pointer.PointerId) return;
        var destino = e.GetCurrentPoint(null).Position;
        var local = e.GetCurrentPoint(this).Position;
        var clique = !movendo && Math.Abs(destino.X - inicio.X) < 5;
        ponteiro = null;
        ReleasePointerCapture(e.Pointer);
        Opacity = 1;
        e.Handled = true;
        SoltouColuna?.Invoke(destino);
        if (clique && local.X >= 0 && local.X < ActualWidth && local.Y >= 0 && local.Y < ActualHeight) CliqueDoPonteiro?.Invoke();
    }

}
