using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

// O raio de AcrylicBrush é fixo. Suavizamos apenas o fundo das superfícies maiores,
// antes da tinta e da textura do Windows. O conteúdo e o foco ficam acima dos dois.
public sealed class DesfoqueDoFundo : XamlCompositionBrushBase
{
    // A tinta é aplicada depois do filtro, como no painel flutuante do mapa.
    public Windows.UI.Color Tinta { get; set; }
    CompositionEffectFactory? fabrica;
    CompositionBackdropBrush? fundo;

    protected override void OnConnected()
    {
        if (CompositionBrush != null || !Movimento.TransparenciaPermitida) return;
        try
        {
            var compositor = CompositionTarget.GetCompositorForCurrentThread();
            // O dicionário de estilos compartilha esta receita entre as janelas.
            // A abertura de outra superfície não precisa recompilar o efeito.
            if (fabrica == null || fabrica.Compositor != compositor)
            {
                using var filtro = new GaussianBlurEffect
                {
                    Source = new CompositionEffectSourceParameter("Fundo"),
                    BlurAmount = 18,
                    BorderMode = EffectBorderMode.Hard,
                    Optimization = EffectOptimization.Speed
                };
                if (Tinta.A == 0) fabrica = compositor.CreateEffectFactory(filtro);
                else
                {
                    using var cores = new SaturationEffect { Source = filtro, Saturation = 1.2f };
                    using var tinta = new ColorSourceEffect { Color = Tinta };
                    using var vidro = new CompositeEffect { Sources = { cores, tinta } };
                    fabrica = compositor.CreateEffectFactory(vidro);
                }
            }
            fundo = compositor.CreateBackdropBrush();
            var pincel = fabrica.CreateBrush();
            pincel.SetSourceParameter("Fundo", fundo);
            CompositionBrush = pincel;
        }
        catch (Exception erro) when (erro is System.Runtime.InteropServices.COMException
            or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            // Se o driver não aceitar o filtro, permanece a cor de segurança.
            fabrica = null;
            Liberar();
        }
    }

    protected override void OnDisconnected() => Liberar();

    void Liberar()
    {
        var pincel = CompositionBrush;
        CompositionBrush = null;
        pincel?.Dispose();
        fundo?.Dispose();
        fundo = null;
    }
}
