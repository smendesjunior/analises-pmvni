using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;

namespace Pmvni.App;

/// <summary>Recorta o contêiner do WebView2 na composição e acompanha seu tamanho em DIP.</summary>
public static class CantosArredondados
{
    public static void Aplicar(FrameworkElement elemento, double raio, bool somenteEmbaixo = false)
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
            var r = (float)Math.Clamp(raio, 0, Math.Min(largura, altura) / 2);
            var topo = somenteEmbaixo ? r : 0;
            forma.Offset = new System.Numerics.Vector2(0, -topo);
            forma.Size = new System.Numerics.Vector2((float)largura, (float)altura + topo);
            forma.CornerRadius = new System.Numerics.Vector2(r);
        }
        elemento.SizeChanged += (_, _) => Recortar();
        elemento.Loaded += (_, _) => Recortar();
    }
}
