using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Pmvni.App;

public sealed partial class RadarAoVivo : Grid
{
    readonly Ellipse onda;
    bool ativo;
    bool animando;

    public RadarAoVivo()
    {
        Width = Height = 16;
        var verde = new SolidColorBrush((Windows.UI.Color)Application.Current.Resources["SystemAccentColor"]);
        // A opacidade da onda fica só na composição: com Opacity = 0 no XAML, o elemento seguiria invisível
        // mesmo com a animação de composição rodando.
        onda = new Ellipse { Width = 8, Height = 8, Stroke = verde, StrokeThickness = 1 };
        ElementCompositionPreview.GetElementVisual(onda).Opacity = 0;
        Children.Add(onda);
        Children.Add(new Ellipse { Width = 7, Height = 7, Fill = verde });
        Loaded += (_, _) =>
        {
            AparenciaDoMotor.MovimentoMudou -= Atualizar;
            AparenciaDoMotor.MovimentoMudou += Atualizar;
            Atualizar();
        };
        Unloaded += (_, _) =>
        {
            AparenciaDoMotor.MovimentoMudou -= Atualizar;
            Parar();
        };
    }

    internal bool Ativo
    {
        set { if (ativo != value) { ativo = value; Atualizar(); } }
    }

    void Atualizar()
    {
        if (!IsLoaded || !ativo || !Movimento.Permitido) { Parar(); return; }
        if (animando) return;
        var visual = ElementCompositionPreview.GetElementVisual(onda);
        visual.CenterPoint = new Vector3(4, 4, 0);
        Pulsar(visual, new Vector3(2, 2, 1));
        animando = true;
    }

    // A onda desaparece antes de voltar ao tamanho inicial. A mesma curva serve
    // para os pontos e para as etiquetas do monitor.
    internal static void Pulsar(Visual visual, Vector3 tamanhoFinal)
    {
        var escala = visual.Compositor.CreateVector3KeyFrameAnimation();
        escala.InsertKeyFrame(0, Vector3.One);
        escala.InsertKeyFrame(1, tamanhoFinal);
        var opacidade = visual.Compositor.CreateScalarKeyFrameAnimation();
        opacidade.InsertKeyFrame(0, 0);
        opacidade.InsertKeyFrame(.14f, .42f);
        opacidade.InsertKeyFrame(.85f, 0);
        opacidade.InsertKeyFrame(1, 0);
        escala.Duration = opacidade.Duration = TimeSpan.FromSeconds(2.1);
        escala.IterationBehavior = opacidade.IterationBehavior = AnimationIterationBehavior.Forever;
        visual.StartAnimation("Scale", escala);
        visual.StartAnimation("Opacity", opacidade);
    }

    void Parar()
    {
        if (!animando) return;
        Apagar(ElementCompositionPreview.GetElementVisual(onda));
        animando = false;
    }

    internal static void Apagar(Visual visual)
    {
        visual.StopAnimation("Scale");
        visual.StopAnimation("Opacity");
        visual.Opacity = 0;
        visual.Scale = Vector3.One;
    }
}
