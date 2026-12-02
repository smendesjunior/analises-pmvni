using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Pmvni.App;

/// <summary>2026-12-02: cantos arredondados num elemento que desenha por conta própria (WebView2), por recorte na composição: o
/// CornerRadius do contêiner não recorta o navegador. O recorte acompanha o tamanho do elemento.</summary>
public static class CantosArredondados
{
    public static void Aplicar(FrameworkElement elemento, double raio)
    {
        ArgumentNullException.ThrowIfNull(elemento);
        void Recortar()
        {
            if (elemento.ActualWidth <= 0 || elemento.ActualHeight <= 0) return;
            var visual = ElementCompositionPreview.GetElementVisual(elemento);
            var compositor = visual.Compositor;
            var forma = compositor.CreateRoundedRectangleGeometry();
            forma.Size = new System.Numerics.Vector2((float)elemento.ActualWidth, (float)elemento.ActualHeight);
            forma.CornerRadius = new System.Numerics.Vector2((float)raio, (float)raio);
            visual.Clip = compositor.CreateGeometricClip(forma);
        }
        elemento.SizeChanged += (_, _) => Recortar();
        elemento.Loaded += (_, _) => Recortar();
    }
}
