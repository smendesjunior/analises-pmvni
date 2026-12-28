using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Pmvni.App;

/// <summary>Recorta o contêiner do WebView2 na composição e acompanha seu tamanho em DIP.</summary>
public static class CantosArredondados
{
    public static void Aplicar(FrameworkElement elemento, double raio)
    {
        ArgumentNullException.ThrowIfNull(elemento);
        void Recortar()
        {
            var largura = elemento.ActualWidth;
            var altura = elemento.ActualHeight;
            if (largura <= 0 || altura <= 0) return;
            var visual = ElementCompositionPreview.GetElementVisual(elemento);
            if (visual.Clip is not CompositionGeometricClip { Geometry: CompositionRoundedRectangleGeometry forma })
            {
                forma = visual.Compositor.CreateRoundedRectangleGeometry();
                visual.Clip = visual.Compositor.CreateGeometricClip(forma);
            }
            forma.Size = new System.Numerics.Vector2((float)largura, (float)altura);
            forma.CornerRadius = new System.Numerics.Vector2((float)Math.Clamp(raio, 0, Math.Min(largura, altura) / 2));
        }
        elemento.SizeChanged += (_, _) => Recortar();
        elemento.Loaded += (_, _) => Recortar();
    }
}
