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
        Point? inicio = null;
        Point origem = default;
        cabecalho.PointerPressed += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject o && DentroDeBotao(o)) return;
            inicio = e.GetCurrentPoint(area).Position;
            origem = new Point(Canvas.GetLeft(janela), Canvas.GetTop(janela));
            cabecalho.CapturePointer(e.Pointer);
        };
        cabecalho.PointerMoved += (_, e) =>
        {
            if (inicio is not { } i) return;
            var agora = e.GetCurrentPoint(area).Position;
            mover(new Point(origem.X + agora.X - i.X, origem.Y + agora.Y - i.Y));
        };
        void Soltar(object _, PointerRoutedEventArgs e) { inicio = null; cabecalho.ReleasePointerCapture(e.Pointer); }
        cabecalho.PointerReleased += Soltar;
        cabecalho.PointerCaptureLost += (_, _) => inicio = null;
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
