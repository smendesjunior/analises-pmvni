using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>Arraste pelo cabeçalho de uma janela em <see cref="Canvas"/>, preservando os botões.</summary>
internal static class ArrasteDeJanela
{
    /// <param name="mover">Mostra a última posição pedida, no máximo uma vez por quadro.</param>
    /// <param name="confirmar">Consolida a posição ao soltar ou perder a captura, mesmo antes do próximo quadro.</param>
    public static void Ligar(UIElement cabecalho, FrameworkElement janela, UIElement area, Action<Point> mover, Action<Point> confirmar)
    {
        uint? ponteiro = null;
        Point inicio = default;
        Point origem = default;
        Point? destino = null;
        bool quadroPendente = false;

        Point Canto(Point agora) => new(origem.X + agora.X - inicio.X, origem.Y + agora.Y - inicio.Y);

        void RetirarQuadro()
        {
            if (!quadroPendente) return;
            CompositionTarget.Rendering -= AoQuadro;
            quadroPendente = false;
        }
        void AoQuadro(object? sender, object e)
        {
            RetirarQuadro();
            if (destino is { } p) mover(p);
        }
        void Encerrar()
        {
            ponteiro = null;
            RetirarQuadro();
            if (destino is not { } p) return;
            destino = null;
            confirmar(p);
        }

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
            destino = Canto(e.GetCurrentPoint(area).Position);
            if (quadroPendente) return;
            quadroPendente = true;
            CompositionTarget.Rendering += AoQuadro;
        };
        cabecalho.PointerReleased += (_, e) =>
        {
            if (ponteiro != e.Pointer.PointerId) return;
            var fim = e.GetCurrentPoint(area).Position;
            if (destino is not null || !fim.Equals(inicio)) destino = Canto(fim);
            Encerrar();
            cabecalho.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
        };
        void Cancelar(object _, PointerRoutedEventArgs e)
        {
            if (ponteiro == e.Pointer.PointerId) Encerrar();
        }
        cabecalho.PointerCanceled += Cancelar;
        cabecalho.PointerCaptureLost += Cancelar;
        janela.Unloaded += (_, _) => Encerrar();
        janela.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) =>
        {
            if (janela.Visibility != Visibility.Visible && ponteiro is not null)
            {
                Encerrar();
                cabecalho.ReleasePointerCaptures();
            }
        });
    }

    /// <summary>O canto da janela dentro da área (nada sai para fora; numa área menor que a janela, encosta no canto de cima, à esquerda).</summary>
    public static Point Limitar(Point desejado, double largura, double altura, double larguraArea, double alturaArea) =>
        new(Math.Clamp(desejado.X, 0, Math.Max(0, larguraArea - largura)), Math.Clamp(desejado.Y, 0, Math.Max(0, alturaArea - altura)));

    static bool DentroDeBotao(DependencyObject o)
    {
        for (var a = o; a is not null; a = VisualTreeHelper.GetParent(a))
            if (a is Button) return true;
        return false;
    }
}
