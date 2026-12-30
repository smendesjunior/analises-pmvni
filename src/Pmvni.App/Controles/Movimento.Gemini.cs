using System.Numerics;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

public static partial class Movimento
{
    // A silhueta é vetorial e fica na escala nativa. A textura opaca gira
    // dentro dela. A sombra e a pulsação ficam em outro visual, atrás da marca.
    internal static void MarcaGemini(IconeDeModulo icone)
    {
        var vetor = icone.Content;
        var fila = icone.DispatcherQueue;
        var c = ElementCompositionPreview.GetElementVisual(icone).Compositor;
        var conjunto = c.CreateContainerVisual();
        conjunto.Size = new Vector2((float)icone.Width, (float)icone.Height);
        var visual = c.CreateSpriteVisual();
        visual.RelativeSizeAdjustment = Vector2.One;
        visual.Clip = ContornoGemini(c, conjunto.Size);
        conjunto.Children.InsertAtTop(visual);
        var textura=LoadedImageSurface.StartLoadFromUri(new Uri("ms-appx:///Recursos/Provedores/gemini-cores.png"));
        var cores=c.CreateSurfaceBrush(textura);
        cores.Stretch=CompositionStretch.Fill;
        visual.Brush=cores;
        bool colorida=false,animando=false;
        void Parar(){
            cores.StopAnimation(nameof(cores.RotationAngle));
            cores.RotationAngle=0;
            animando=false;
        }
        void Atualizar(){
            if(!icone.IsLoaded)return;
            var exibir=colorida&&!Acessibilidade.HighContrast;
            vetor.Visibility=exibir?Visibility.Collapsed:Visibility.Visible;
            var tam=new Vector2((float)icone.ActualWidth,(float)icone.ActualHeight);
            if(tam.X>0 && tam.Y>0 && tam!=conjunto.Size){
                conjunto.Size=tam;
                visual.Clip=ContornoGemini(c,tam);
            }
            cores.CenterPoint=conjunto.Size/2;
            ElementCompositionPreview.SetElementChildVisual(icone,exibir?conjunto:null);
            bool animar=exibir&&Permitido&&Vidro.MovimentoAtivo;
            if(animar==animando)return;
            if(!animar){Parar();return;}
            animando=true;
            var giro=c.CreateScalarKeyFrameAnimation();
            giro.InsertKeyFrame(0,0);
            giro.InsertKeyFrame(1,MathF.Tau,CompositionEasingFunction.CreateLinearEasingFunction(c));
            giro.Duration=TimeSpan.FromSeconds(2.4);
            giro.IterationBehavior=AnimationIterationBehavior.Forever;
            cores.StartAnimation(nameof(cores.RotationAngle),giro);
        }
        textura.LoadCompleted+=(_,e)=>{colorida=e.Status==LoadedImageSourceLoadStatus.Success;Atualizar();};
        icone.SizeChanged+=(_,_)=>Atualizar();
        void PreferenciaMudou(UISettings sender, object args) => fila.TryEnqueue(Atualizar);

        icone.Loaded += (_, _) =>
        {
            TelaInicial.RevisarEstilosUI+=Atualizar;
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
            TelaInicial.RevisarEstilosUI-=Atualizar;
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                Preferencias.AnimationsEnabledChanged -= PreferenciaMudou;
            try { Preferencias.ColorValuesChanged -= PreferenciaMudou; }
            catch (System.Runtime.InteropServices.COMException) { }
            Parar();
            ElementCompositionPreview.SetElementChildVisual(icone, null);
        };
    }

    static CompositionGeometricClip ContornoGemini(Compositor c, Vector2 tamanho)
    {
        // Quatro curvas simétricas da marca, com 1 DIP de respiro na caixa de 26.
        Vector2 P(float x, float y) => new Vector2(x, y) * tamanho / 26;
        using var caminho = new CanvasPathBuilder(null);
        caminho.BeginFigure(P(13, 1));
        caminho.AddCubicBezier(P(14.7f, 7.8f), P(18.2f, 11.3f), P(25, 13));
        caminho.AddCubicBezier(P(18.2f, 14.7f), P(14.7f, 18.2f), P(13, 25));
        caminho.AddCubicBezier(P(11.3f, 18.2f), P(7.8f, 14.7f), P(1, 13));
        caminho.AddCubicBezier(P(7.8f, 11.3f), P(11.3f, 7.8f), P(13, 1));
        caminho.EndFigure(CanvasFigureLoop.Closed);
        var estrela = CanvasGeometry.CreatePath(caminho);
        return c.CreateGeometricClip(c.CreatePathGeometry(new CompositionPath(estrela)));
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
        halo.CenterPoint = new Vector3(halo.Size / 2, 0);
        halo.Offset = new Vector3(-3, -3, 0);
        halo.Opacity = .8f;
        return halo;
    }
}
