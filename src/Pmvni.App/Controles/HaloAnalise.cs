using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

/// <summary>Uma onda discreta se afasta do contorno da pílula durante a análise.</summary>
public sealed partial class HaloAnalise : Grid
{
    readonly Visual onda;
    readonly UISettings preferencias = new();
    bool ativo;
    bool pulsando;

    public HaloAnalise()
    {
        var borda = new Border
        {
            CornerRadius = MotorInterface.RaioCartao,
            BorderThickness = MotorInterface.BordaFoco,
            BorderBrush = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 17, 143, 70))
        };
        Children.Add(borda);
        onda = ElementCompositionPreview.GetElementVisual(borda);
        onda.Opacity = 0;
        Loaded += (_, _) =>
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            {
                preferencias.AnimationsEnabledChanged -= PreferenciaMudou;
                preferencias.AnimationsEnabledChanged += PreferenciaMudou;
            }
            Atualizar();
        };
        Unloaded += (_, _) =>
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                preferencias.AnimationsEnabledChanged -= PreferenciaMudou;
            Parar();
        };
        SizeChanged += (_, _) => Atualizar();
    }

    internal bool Ativo
    {
        set { ativo = value; Atualizar(); }
    }

    void PreferenciaMudou(UISettings sender, object args) => DispatcherQueue.TryEnqueue(Atualizar);

    void Parar()
    {
        if (!pulsando) return;
        pulsando = false;
        onda.Properties.StopAnimation("Fase");
        RadarAoVivo.Apagar(onda);
    }

    void Atualizar()
    {
        if (!IsLoaded || !ativo || !Movimento.Permitido || ActualWidth <= 0 || ActualHeight <= 0)
        {
            Parar();
            return;
        }
        var largura = (float)ActualWidth;
        var altura = (float)ActualHeight;
        onda.CenterPoint = new Vector3(largura / 2, altura / 2, 0);
        // Os segundos do relógio mudam a largura do botão. Atualize a amplitude em
        // cada eixo para manter os 5 DIP por borda sem reiniciar a onda em curso.
        const float alcance = 5;
        var pulso = onda.Properties;
        pulso.InsertVector3("Amplitude", new Vector3(2 * alcance / largura, 2 * alcance / altura, 0));
        if (pulsando) return;
        pulsando = true;
        pulso.InsertScalar("Fase", 0);
        var escala = onda.Compositor.CreateExpressionAnimation("Vector3(1, 1, 1) + pulso.Amplitude * pulso.Fase");
        escala.SetReferenceParameter("pulso", pulso);
        var expansao = onda.Compositor.CreateScalarKeyFrameAnimation();
        expansao.InsertKeyFrame(0, 0);
        expansao.InsertKeyFrame(.72f, 1);
        expansao.InsertKeyFrame(1, 1);
        var opacidade = onda.Compositor.CreateScalarKeyFrameAnimation();
        opacidade.InsertKeyFrame(0, 0);
        opacidade.InsertKeyFrame(.16f, .78f);
        opacidade.InsertKeyFrame(.72f, 0);
        opacidade.InsertKeyFrame(1, 0);
        expansao.Duration = opacidade.Duration = TimeSpan.FromSeconds(3.4);
        expansao.IterationBehavior = opacidade.IterationBehavior = AnimationIterationBehavior.Forever;
        pulso.StartAnimation("Fase", expansao);
        onda.StartAnimation("Scale", escala);
        onda.StartAnimation("Opacity", opacidade);
    }
}
