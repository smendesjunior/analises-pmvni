using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

/// <summary>Entradas transitórias. A composição não redimensiona o layout nem retém o foco.</summary>
internal static class Movimento
{
    static readonly UISettings Preferencias = new();
    static readonly AccessibilitySettings Acessibilidade = new();

    public static void Pagina(FrameworkElement alvo) => Entrar(alvo, 0, 0, 165, .72f);
    public static void Faixa(FrameworkElement alvo) => Entrar(alvo, 0, 3, 130, .65f);
    public static void Lateral(FrameworkElement alvo) => Entrar(alvo, 10, 0, 185, .55f);
    public static void Painel(FrameworkElement alvo) => Entrar(alvo, 0, 6, 165, .60f);

    static void Entrar(FrameworkElement alvo, float x, float y, int ms, float origem)
    {
        if (!alvo.IsLoaded || alvo.Visibility != Visibility.Visible || !Preferencias.AnimationsEnabled ||
            Acessibilidade.HighContrast || Autoteste.Ativo) return;
        var visual = ElementCompositionPreview.GetElementVisual(alvo);
        var compositor = visual.Compositor;
        var duracao = TimeSpan.FromMilliseconds(ms);
        var curva = compositor.CreateCubicBezierEasingFunction(new Vector2(.12f, .65f), new Vector2(.25f, 1));
        var opacidade = compositor.CreateScalarKeyFrameAnimation();
        opacidade.InsertKeyFrame(0, origem);
        opacidade.InsertKeyFrame(1, 1, curva);
        opacidade.Duration = duracao;
        visual.StartAnimation("Opacity", opacidade);
        // A área das páginas inclui WebView2 e janelas nativas. Nela só usamos opacidade.
        if (x == 0 && y == 0) return;
        ElementCompositionPreview.SetIsTranslationEnabled(alvo, true);
        var deslocamento = compositor.CreateVector3KeyFrameAnimation();
        deslocamento.InsertKeyFrame(0, new Vector3(x, y, 0));
        deslocamento.InsertKeyFrame(1, Vector3.Zero, curva);
        deslocamento.Duration = duracao;
        visual.StartAnimation("Translation", deslocamento);
    }
}
