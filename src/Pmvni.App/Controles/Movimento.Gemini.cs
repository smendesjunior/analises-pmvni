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
        var conjunto = c.CreateContainerVisual();
        conjunto.Size = new Vector2((float)icone.Width, (float)icone.Height);
        conjunto.CenterPoint = new Vector3(conjunto.Size / 2, 0);
        var visual = c.CreateSpriteVisual();
        visual.RelativeSizeAdjustment = Vector2.One;
        conjunto.Children.InsertAtTop(visual);
        var logo = LoadedImageSurface.StartLoadFromUri(new Uri("ms-appx:///Recursos/Provedores/gemini.png"),
            new Windows.Foundation.Size(64, 64));
        var textura = LoadedImageSurface.StartLoadFromUri(new Uri("ms-appx:///Recursos/Provedores/gemini-cores.png"));
        var marca = c.CreateSurfaceBrush(logo);
        var cores = c.CreateSurfaceBrush(textura);
        marca.Stretch = cores.Stretch = CompositionStretch.Fill;
        var recorte = c.CreateMaskBrush();
        recorte.Mask = marca;
        recorte.Source = cores;
        var arco = BrilhoArcoIris.Gradiente(c);
        var halo = HaloGemini(c, marca, arco, conjunto.Size);
        conjunto.Children.InsertAtBottom(halo);
        bool pronta = false, colorida = false, animando = false;
        logo.LoadCompleted += (_, e) => { pronta = e.Status == LoadedImageSourceLoadStatus.Success; Atualizar(); };
        textura.LoadCompleted += (_, e) => { colorida = e.Status == LoadedImageSourceLoadStatus.Success; Atualizar(); };

        void Parar()
        {
            cores.StopAnimation(nameof(cores.RotationAngle));
            arco.StopAnimation(nameof(arco.Offset));
            conjunto.StopAnimation(nameof(conjunto.Scale));
            conjunto.Scale = Vector3.One;
            arco.Offset = Vector2.Zero;
            animando = false;
        }

        void Atualizar()
        {
            if (!icone.IsLoaded) return;
            var exibir = pronta && !Acessibilidade.HighContrast;
            var animar = exibir && colorida && Permitido;
            vetor.Visibility = exibir ? Visibility.Collapsed : Visibility.Visible;
            visual.Brush = animar ? recorte : marca;
            ElementCompositionPreview.SetElementChildVisual(icone, exibir ? conjunto : null);
            if (animar == animando) return;
            if (!animar) { Parar(); return; }
            animando = true;

            // Só o símbolo pulsa, entre 22 e 26 DIP. O botão e o texto ficam parados.
            var linear = CompositionEasingFunction.CreateLinearEasingFunction(c);
            var suave = c.CreateCubicBezierEasingFunction(new Vector2(.42f, 0), new Vector2(.58f, 1));
            cores.CenterPoint = conjunto.Size / 2;
            var giro = c.CreateScalarKeyFrameAnimation();
            giro.InsertKeyFrame(0, 0);
            giro.InsertKeyFrame(1, MathF.Tau, linear);
            var pulso = c.CreateVector3KeyFrameAnimation();
            pulso.InsertKeyFrame(0, Vector3.One);
            pulso.InsertKeyFrame(.5f, new Vector3(.85f, .85f, 1), suave);
            pulso.InsertKeyFrame(1, Vector3.One, suave);
            var deslize = c.CreateVector2KeyFrameAnimation();
            deslize.InsertKeyFrame(0, Vector2.Zero);
            deslize.InsertKeyFrame(1, arco.EndPoint, linear);
            giro.Duration = pulso.Duration = deslize.Duration = TimeSpan.FromSeconds(2.4);
            giro.IterationBehavior = pulso.IterationBehavior = deslize.IterationBehavior = AnimationIterationBehavior.Forever;
            cores.StartAnimation(nameof(cores.RotationAngle), giro);
            conjunto.StartAnimation(nameof(conjunto.Scale), pulso);
            arco.StartAnimation(nameof(arco.Offset), deslize);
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
            Parar();
            ElementCompositionPreview.SetElementChildVisual(icone, null);
        };
    }

    // Como no ContourGlow do WinStatusBar, o arco-íris desliza por trás de uma
    // máscara desfocada fixa. Os 3 DIP de cada lado cabem até na linha de 32 DIP.
    static SpriteVisual HaloGemini(Compositor c, CompositionSurfaceBrush marca,
        CompositionLinearGradientBrush arco, Vector2 tamanho)
    {
        var sombra = c.CreateDropShadow();
        sombra.Mask = marca;
        sombra.Offset = Vector3.Zero;
        sombra.BlurRadius = 4;
        var estrela = c.CreateSpriteVisual();
        estrela.Brush = c.CreateColorBrush(Microsoft.UI.Colors.Transparent);
        estrela.Shadow = sombra;
        estrela.Size = tamanho + new Vector2(2);
        estrela.Offset = new Vector3(2, 2, 0);
        var origem = c.CreateContainerVisual();
        origem.Size = tamanho + new Vector2(6);
        origem.Children.InsertAtTop(estrela);
        var superficie = c.CreateVisualSurface();
        superficie.SourceVisual = origem;
        superficie.SourceSize = origem.Size;
        var mascara = c.CreateMaskBrush();
        mascara.Mask = c.CreateSurfaceBrush(superficie);
        arco.StartPoint = Vector2.Zero;
        arco.EndPoint = new Vector2(origem.Size.X, 0);
        mascara.Source = arco;
        var halo = c.CreateSpriteVisual();
        halo.Brush = mascara;
        halo.Size = origem.Size;
        halo.Offset = new Vector3(-3, -3, 0);
        halo.Opacity = .8f;
        return halo;
    }
}
