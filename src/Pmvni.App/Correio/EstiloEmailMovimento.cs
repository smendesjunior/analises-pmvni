using System.Diagnostics;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;

namespace Pmvni.App;

/// <summary>Realce dos objetos que podem ser abertos ou editados. A geometria da
/// lista, o alvo de foco e a âncora de menus não mudam com a aproximação do mouse.</summary>
internal static class EstiloEmailMovimento
{
    static readonly DependencyProperty FimDaTransicaoProperty = DependencyProperty.RegisterAttached(
        "FimDaTransicao", typeof(long), typeof(EstiloEmailMovimento), new PropertyMetadata(0L));

    // Só o conteúdo novo é revelado. O acrílico, a sombra e o tamanho do painel
    // permanecem no lugar, inclusive ao trocar de pasta pela segunda vez.
    internal static void Revelar(FrameworkElement alvo, float x, float y, int ms, float inicial)
    {
        if (!alvo.IsLoaded || alvo.Visibility != Visibility.Visible || !Movimento.Permitido) return;
        long agora = Stopwatch.GetTimestamp();
        if (agora < (long)alvo.GetValue(FimDaTransicaoProperty)) return;
        alvo.SetValue(FimDaTransicaoProperty, agora + ms * Stopwatch.Frequency / 1000);
        var visual = ElementCompositionPreview.GetElementVisual(alvo);
        var c = visual.Compositor;
        var curva = c.CreateCubicBezierEasingFunction(new(.15f, .1f), new(.23f, 1));
        var destino = alvo.Translation;
        var deslocamento = c.CreateVector3KeyFrameAnimation();
        deslocamento.Target = nameof(UIElement.Translation);
        deslocamento.InsertKeyFrame(0, destino + new Vector3(x, y, 0));
        deslocamento.InsertKeyFrame(1, destino, curva);
        deslocamento.Duration = TimeSpan.FromMilliseconds(ms);
        var mostrar = c.CreateScalarKeyFrameAnimation();
        mostrar.InsertKeyFrame(0, inicial);
        mostrar.InsertKeyFrame(1, (float)alvo.Opacity, curva);
        mostrar.Duration = TimeSpan.FromMilliseconds(ms * .85);
        alvo.StartAnimation(deslocamento);
        visual.StartAnimation(nameof(Visual.Opacity), mostrar);
    }

    internal static void Realcar(Button botao)
    {
        botao.PointerEntered += Aproximar;
        botao.PointerExited += Afastar;
        botao.PointerCanceled += Afastar;
    }

    static void Aproximar(object sender, PointerRoutedEventArgs args)
    {
        if (args.Pointer.PointerDeviceType == PointerDeviceType.Mouse)
            Ampliar((Button)sender, true);
    }

    static void Afastar(object sender, PointerRoutedEventArgs args) => Ampliar((Button)sender, false);

    static void Restaurar(object sender, RoutedEventArgs? args)
    {
        var alvo = (Button)sender;
        alvo.Unloaded -= Restaurar;
        var visual = ElementCompositionPreview.GetElementVisual(alvo);
        visual.StopAnimation(nameof(Visual.Scale));
        visual.Scale = Vector3.One;
    }

    static void Ampliar(Button alvo, bool aproximar)
    {
        if (!Movimento.Permitido || !alvo.IsLoaded || !alvo.IsEnabled || alvo.ActualWidth <= 0)
        {
            if (!aproximar) Restaurar(alvo, null);
            return;
        }

        alvo.Unloaded -= Restaurar;
        if (aproximar) alvo.Unloaded += Restaurar;
        // A pressão do estilo PMVNI age no conteúdo, independentemente deste
        // realce da moldura. No máximo 1 DIP de expansão de cada lado.
        var visual = ElementCompositionPreview.GetElementVisual(alvo);
        visual.CenterPoint = new Vector3(alvo.ActualSize / 2, 0);
        var c = visual.Compositor;
        var escala = aproximar ? 1 + Math.Min(.025f, 2 / alvo.ActualSize.X) : 1;
        var animacao = c.CreateVector3KeyFrameAnimation();
        animacao.Duration = TimeSpan.FromMilliseconds(aproximar ? 145 : 180);
        animacao.InsertExpressionKeyFrame(0, "this.StartingValue");
        animacao.InsertKeyFrame(1, new Vector3(escala, escala, 1),
            c.CreateCubicBezierEasingFunction(new(.2f, .05f), new(.24f, 1)));
        visual.StartAnimation(nameof(Visual.Scale), animacao);
    }
}

public sealed partial class CartaoEmail
{
    long reposicionarAte;

    void PrepararRodape() => reposicionarAte = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 3;

    void AjustarCartao(object sender, SizeChangedEventArgs args)
    {
        RotuloResponder.Visibility = args.NewSize.Width < 420 ? Visibility.Collapsed : Visibility.Visible;
        if (Stopwatch.GetTimestamp() >= reposicionarAte) return;
        reposicionarAte = 0;
        float y = (float)Math.Clamp(args.PreviousSize.Height - args.NewSize.Height, -18, 18);
        if (Math.Abs(y) > 1) EstiloEmailMovimento.Revelar(RodapeCartao, 0, y, 255, .44f);
    }
}
