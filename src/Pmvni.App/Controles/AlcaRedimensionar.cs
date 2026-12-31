using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Pmvni.App;

/// <summary>A alça de redimensionar do editor de texto do despacho (2026-12-02, "essa caixa precisa ser redimensionável"): três riscos em
/// diagonal no canto de baixo, à direita, com o cursor de redimensionar; arrastar informa o deslocamento (<see cref="Arrastou"/>).</summary>
internal sealed partial class AlcaRedimensionar : Grid
{
    uint? ponteiro;
    Windows.Foundation.Point anterior;

    /// <summary>Deslocamento horizontal e vertical desde o último movimento (DIP).</summary>
    public event Action<double, double>? Arrastou;

    public AlcaRedimensionar()
    {
        Width = 16;
        Height = 16;
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeNorthwestSoutheast);
        var riscos = new List<Line>(3);
        foreach (var (x1, y1, x2, y2) in new[] { (14.0, 4.0, 4.0, 14.0), (14.0, 8.0, 8.0, 14.0), (14.0, 12.0, 12.0, 14.0) })
        {
            var linha = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, StrokeThickness = 1.2, IsHitTestVisible = false };
            riscos.Add(linha);
            Children.Add(linha);
        }
        void PintarRiscos()
        {
            var traco = AparenciaDoMotor.Pincel(this, "ControlStrongStrokeColorDefaultBrush");
            foreach (var l in riscos) l.Stroke = traco;
        }
        PintarRiscos();
        Loaded += (_, _) => PintarRiscos();
        ActualThemeChanged += (_, _) => PintarRiscos();
        PointerPressed += (_, e) =>
        {
            if (ponteiro is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || !CapturePointer(e.Pointer)) return;
            ponteiro = e.Pointer.PointerId;
            anterior = e.GetCurrentPoint(null).Position;
            e.Handled = true;
        };
        PointerMoved += (_, e) =>
        {
            if (ponteiro != e.Pointer.PointerId) return;
            var a = anterior;
            var agora = e.GetCurrentPoint(null).Position;
            anterior = agora;
            Arrastou?.Invoke(agora.X - a.X, agora.Y - a.Y);
            e.Handled = true;
        };
        PointerReleased += (_, e) =>
        {
            if (ponteiro != e.Pointer.PointerId) return;
            ponteiro = null;
            ReleasePointerCapture(e.Pointer);
            e.Handled = true;
        };
        PointerCaptureLost += (_, e) => { if (ponteiro == e.Pointer.PointerId) ponteiro = null; };
        PointerCanceled += (_, e) => { if (ponteiro == e.Pointer.PointerId) ponteiro = null; };
    }
}
