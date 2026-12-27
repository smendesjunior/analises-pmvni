using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

public static partial class Movimento
{
    // A máscara é o PNG oficial. A textura estende as cores além das quatro pontas
    // para que só o preenchimento gire, sem deformar a estrela.
    internal static void MarcaGemini(IconeDeModulo icone)
    {
        var vetor = icone.Content;
        var fila = icone.DispatcherQueue;
        var c = ElementCompositionPreview.GetElementVisual(icone).Compositor;
        var visual = c.CreateSpriteVisual();
        visual.RelativeSizeAdjustment = Vector2.One;
        var logo = LoadedImageSurface.StartLoadFromUri(new Uri("ms-appx:///Recursos/Provedores/gemini.png"),
            new Windows.Foundation.Size(64, 64));
        var textura = LoadedImageSurface.StartLoadFromUri(new Uri("ms-appx:///Recursos/Provedores/gemini-cores.png"));
        var marca = c.CreateSurfaceBrush(logo);
        var cores = c.CreateSurfaceBrush(textura);
        marca.Stretch = cores.Stretch = CompositionStretch.Fill;
        var recorte = c.CreateMaskBrush();
        recorte.Mask = marca;
        recorte.Source = cores;
        bool pronta = false, colorida = false, animando = false;
        logo.LoadCompleted += (_, e) => { pronta = e.Status == LoadedImageSourceLoadStatus.Success; Atualizar(); };
        textura.LoadCompleted += (_, e) => { colorida = e.Status == LoadedImageSourceLoadStatus.Success; Atualizar(); };

        void Atualizar()
        {
            if (!icone.IsLoaded) return;
            var exibir = pronta && !Acessibilidade.HighContrast;
            var animar = exibir && colorida && Permitido;
            vetor.Visibility = exibir ? Visibility.Collapsed : Visibility.Visible;
            visual.Brush = animar ? recorte : marca;
            ElementCompositionPreview.SetElementChildVisual(icone, exibir ? visual : null);
            if (animar == animando) return;
            animando = animar;
            if (!animar) { cores.StopAnimation(nameof(cores.RotationAngle)); return; }

            // O compositor mantém o ciclo sem temporizador nem trabalho por quadro na interface.
            cores.CenterPoint = new Vector2((float)icone.Width, (float)icone.Height) / 2;
            var giro = c.CreateScalarKeyFrameAnimation();
            giro.InsertKeyFrame(0, 0);
            giro.InsertKeyFrame(1, MathF.Tau, CompositionEasingFunction.CreateLinearEasingFunction(c));
            giro.Duration = TimeSpan.FromSeconds(5);
            giro.IterationBehavior = AnimationIterationBehavior.Forever;
            cores.StartAnimation(nameof(cores.RotationAngle), giro);
        }

        void PreferenciaMudou(UISettings sender, object args) => fila.TryEnqueue(Atualizar);

        icone.Loaded += (_, _) =>
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            {
                Preferencias.AnimationsEnabledChanged -= PreferenciaMudou;
                Preferencias.AnimationsEnabledChanged += PreferenciaMudou;
            }
            try
            {
                Preferencias.ColorValuesChanged -= PreferenciaMudou;
                Preferencias.ColorValuesChanged += PreferenciaMudou;
            }
            catch (System.Runtime.InteropServices.COMException) { }
            Atualizar();
        };
        icone.Unloaded += (_, _) =>
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                Preferencias.AnimationsEnabledChanged -= PreferenciaMudou;
            try { Preferencias.ColorValuesChanged -= PreferenciaMudou; }
            catch (System.Runtime.InteropServices.COMException) { }
            cores.StopAnimation(nameof(cores.RotationAngle));
            animando = false;
            ElementCompositionPreview.SetElementChildVisual(icone, null);
        };
    }
}
