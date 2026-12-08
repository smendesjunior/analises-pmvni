using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>Arrastar uma janela flutuante (posta num <see cref="Canvas"/>) pelo cabeçalho; os botões do cabeçalho continuam clicáveis.
/// Usado pela janela do grupo dos relatórios e pela dos despachos (2026-12-06).</summary>
internal static class ArrasteDeJanela
{
    /// <param name="mover">Recebe o canto de cima, à esquerda, pedido pelo arraste (quem chama limita à área e posiciona).</param>
    public static void Ligar(UIElement cabecalho, FrameworkElement janela, UIElement area, Action<Point> mover)
    {
        uint? ponteiro = null;
        Point inicio = default;
        Point origem = default;
        cabecalho.PointerPressed += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject o && DentroDeBotao(o)) return;
            var ponto = e.GetCurrentPoint(area);
            if (ponteiro is not null || !ponto.Properties.IsLeftButtonPressed || !cabecalho.CapturePointer(e.Pointer)) return;
            ponteiro = e.Pointer.PointerId;
            inicio = ponto.Position;
            origem = new Point(Canvas.GetLeft(janela), Canvas.GetTop(janela));
            e.Handled = true;
        };
        cabecalho.PointerMoved += (_, e) =>
        {
            if (ponteiro != e.Pointer.PointerId) return;
            var agora = e.GetCurrentPoint(area).Position;
            mover(new Point(origem.X + agora.X - inicio.X, origem.Y + agora.Y - inicio.Y));
        };
        cabecalho.PointerReleased += (_, e) =>
        {
            if (ponteiro != e.Pointer.PointerId) return;
            ponteiro = null;
            cabecalho.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
        };
        void Cancelar(object _, PointerRoutedEventArgs e)
        {
            if (ponteiro == e.Pointer.PointerId) ponteiro = null;
        }
        cabecalho.PointerCanceled += Cancelar;
        cabecalho.PointerCaptureLost += Cancelar;
    }

    /// <summary>O canto da janela dentro da área (nada sai para fora; numa área menor que a janela, encosta no canto de cima, à esquerda).</summary>
    public static Point Limitar(Point desejado, double largura, double altura, double larguraArea, double alturaArea) =>
        new(Math.Clamp(desejado.X, 0, Math.Max(0, larguraArea - largura)), Math.Clamp(desejado.Y, 0, Math.Max(0, alturaArea - altura)));

    static bool DentroDeBotao(DependencyObject o)
    {
        for (var a = o; a is not null; a = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(a))
            if (a is Button) return true;
        return false;
    }
}
