using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

/// <summary>Transições curtas no compositor, sem redimensionar o layout nem reter o foco.</summary>
public static class Movimento
{
    static readonly UISettings Preferencias = new();
    static readonly AccessibilitySettings Acessibilidade = new();
    internal static bool Permitido => !Autoteste.Ativo && Preferencias.AnimationsEnabled && !Acessibilidade.HighContrast;
    internal static bool TransparenciaPermitida => Preferencias.AdvancedEffectsEnabled && !Acessibilidade.HighContrast;

    public static readonly DependencyProperty MenuProperty = DependencyProperty.RegisterAttached(
        "Menu", typeof(bool), typeof(Movimento), new PropertyMetadata(false, (o, e) =>
        {
            if (o is not FrameworkElement menu) return;
            if (e.NewValue is true) menu.Loaded += AoAbrirMenu;
            else menu.Loaded -= AoAbrirMenu;
        }));
    public static bool GetMenu(DependencyObject o) => (bool)o.GetValue(MenuProperty);
    public static void SetMenu(DependencyObject o, bool valor) => o.SetValue(MenuProperty, valor);

    static void AoAbrirMenu(object sender, RoutedEventArgs args)
    {
        // O WinUI já anima a janela do menu. Mova apenas a lista dentro da moldura,
        // de uma vez, inclusive nos submenus e nas listas longas.
        if (sender is not FrameworkElement menu || RaizDoModelo(menu) is not Border { Child: FrameworkElement lista }) return;
        // Na primeira abertura o Loaded do apresentador pode vir antes do da lista.
        lista.Loaded -= AoCarregarLista;
        if (lista.IsLoaded) Suspenso(lista);
        else lista.Loaded += AoCarregarLista;
    }

    static void AoCarregarLista(object sender, RoutedEventArgs args)
    {
        var lista = (FrameworkElement)sender;
        lista.Loaded -= AoCarregarLista;
        Suspenso(lista);
    }

    public static readonly DependencyProperty PressaoProperty = DependencyProperty.RegisterAttached(
        "Pressao", typeof(bool), typeof(Movimento), new PropertyMetadata(false, AoMudarPressao));
    public static bool GetPressao(DependencyObject o) => (bool)o.GetValue(PressaoProperty);
    public static void SetPressao(DependencyObject o, bool valor) => o.SetValue(PressaoProperty, valor);

    static readonly DependencyProperty RegistroProperty = DependencyProperty.RegisterAttached(
        "Registro", typeof(long), typeof(Movimento), new PropertyMetadata(0L));

    static void AoMudarPressao(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not ButtonBase botao) return;
        // IsPressed acompanha também Espaço, cancelamento e perda da captura.
        if (e.NewValue is true)
        {
            var registro = botao.RegisterPropertyChangedCallback(ButtonBase.IsPressedProperty, AoPressionar);
            botao.SetValue(RegistroProperty, registro);
        }
        else
        {
            botao.UnregisterPropertyChangedCallback(ButtonBase.IsPressedProperty, (long)botao.GetValue(RegistroProperty));
            botao.ClearValue(RegistroProperty);
            if (RaizDoModelo(botao) is { } raiz) RestaurarEscala(raiz);
        }
    }

    static FrameworkElement? RaizDoModelo(FrameworkElement controle) =>
        VisualTreeHelper.GetChildrenCount(controle) > 0 ? VisualTreeHelper.GetChild(controle, 0) as FrameworkElement : null;

    static void RestaurarEscala(FrameworkElement alvo)
    {
        var visual = ElementCompositionPreview.GetElementVisual(alvo);
        visual.StopAnimation(nameof(Visual.Scale));
        visual.Scale = Vector3.One;
    }

    static void AoPressionar(DependencyObject o, DependencyProperty propriedade)
    {
        if (o is not ButtonBase botao || RaizDoModelo(botao) is not { } raiz) return;
        if (!Permitido || !botao.IsLoaded || !botao.IsEnabled || raiz.ActualWidth <= 0)
        {
            RestaurarEscala(raiz);
            return;
        }
        // Até 1,25 DIP de recuo por borda. O botão, sua âncora e o foco ficam parados.
        var visual = ElementCompositionPreview.GetElementVisual(raiz);
        var tamanho = raiz.ActualSize;
        visual.CenterPoint = new Vector3(tamanho / 2, 0);
        var escala = botao.IsPressed ? 1 - Math.Min(.045f, 2.5f / Math.Max(tamanho.X, tamanho.Y)) : 1;
        var animacao = visual.Compositor.CreateVector3KeyFrameAnimation();
        animacao.Duration = TimeSpan.FromMilliseconds(botao.IsPressed ? 65 : 115);
        animacao.InsertExpressionKeyFrame(0, "this.StartingValue");
        animacao.InsertKeyFrame(1, new Vector3(escala, escala, 1), Curva(visual.Compositor));
        visual.StartAnimation(nameof(Visual.Scale), animacao);
    }

    static CompositionEasingFunction Curva(Compositor compositor) =>
        compositor.CreateCubicBezierEasingFunction(new Vector2(.16f, .7f), new Vector2(.3f, 1));

    // A área das páginas inclui WebView2 e janelas nativas. Nela só usamos opacidade.
    internal static void Pagina(FrameworkElement alvo) => Entrar(alvo, 0, 0, 145, .76f);
    internal static void Faixa(FrameworkElement alvo) => Entrar(alvo, 0, 3, 125, .68f);
    internal static void Aba(FrameworkElement alvo, int sentido) => Entrar(alvo, Math.Sign(sentido) * 7, 0, 145, .66f);
    internal static void Lateral(FrameworkElement alvo, bool esquerda = false) => Entrar(alvo, esquerda ? -10 : 10, 0, 170, .6f);
    internal static void Painel(FrameworkElement alvo) => Entrar(alvo, 0, 6, 155, .64f);

    // O centro é local à janela. Nem o arraste nem o tamanho da página mudam o ponto de expansão.
    internal static void CentralizarZoom(FrameworkElement alvo) =>
        ElementCompositionPreview.GetElementVisual(alvo).CenterPoint = new Vector3(alvo.ActualSize / 2, 0);

    internal static void JanelaFlutuante(FrameworkElement janela, bool mostrar, bool animar = true)
    {
        var destino = mostrar ? Visibility.Visible : Visibility.Collapsed;
        if (janela.Visibility == destino) return;
        var visual = ElementCompositionPreview.GetElementVisual(janela);
        var c = visual.Compositor;
        CompositionAnimationGroup? efeito = null;
        if (animar && janela.XamlRoot is not null && Permitido)
        {
            CentralizarZoom(janela);
            efeito = c.CreateAnimationGroup();
            var duracao = TimeSpan.FromMilliseconds(mostrar ? 300 : 205);
            var curva = mostrar ? Curva(c) :
                c.CreateCubicBezierEasingFunction(new Vector2(.45f, 0), new Vector2(.85f, .45f));
            var escala = c.CreateVector3KeyFrameAnimation();
            escala.Target = nameof(Visual.Scale);
            escala.Duration = duracao;
            var menor = new Vector3(.58f, .58f, 1);
            if (mostrar) escala.InsertKeyFrame(0, menor);
            else escala.InsertExpressionKeyFrame(0, "this.StartingValue");
            escala.InsertKeyFrame(1, mostrar ? Vector3.One : menor, curva);
            efeito.Add(escala);
            var opacidade = c.CreateScalarKeyFrameAnimation();
            opacidade.Target = nameof(Visual.Opacity);
            opacidade.Duration = duracao;
            if (mostrar) opacidade.InsertKeyFrame(0, 0);
            else opacidade.InsertExpressionKeyFrame(0, "this.StartingValue");
            opacidade.InsertKeyFrame(mostrar ? .62f : 1, mostrar ? 1 : 0, curva);
            efeito.Add(opacidade);
        }

        // O WinUI descarta o alvo do ponteiro ao fechar e conserva a imagem apenas durante a animação.
        ElementCompositionPreview.SetImplicitShowAnimation(janela, mostrar ? efeito : null);
        ElementCompositionPreview.SetImplicitHideAnimation(janela, mostrar ? null : efeito);
        if (mostrar || efeito is null)
        {
            visual.Opacity = (float)janela.Opacity;
            visual.Scale = Vector3.One;
        }
        janela.Visibility = destino;
    }

    internal static void Suspenso(FrameworkElement alvo) => Entrar(alvo, 0, -4, 125, .62f);
    internal static void Dica(FrameworkElement alvo, bool lateral) => Entrar(alvo, lateral ? -2 : 0, lateral ? 0 : -2, 90, .8f);
    internal static void RotuloTrilho(FrameworkElement rotulo, int indice) =>
        Entrar(rotulo, -18, 0, 205, 0, 25 + Math.Min(indice, 14) * 7);

    // Só a superfície cresce a partir da esquerda. Os ícones e a área de clique não se deslocam.
    internal static void Trilho(FrameworkElement vidro, float proporcao)
    {
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var animar = Permitido && vidro.IsLoaded;
        CompositionAnimationGroup Criar(bool abrir)
        {
            var grupo = compositor.CreateAnimationGroup();
            var duracao = TimeSpan.FromMilliseconds(abrir ? 255 : 175);
            var curva = Curva(compositor);
            var largura = compositor.CreateScalarKeyFrameAnimation();
            largura.Target = "Scale.X";
            largura.Duration = duracao;
            largura.InsertKeyFrame(0, abrir ? proporcao : 1);
            largura.InsertKeyFrame(1, abrir ? 1 : proporcao, curva);
            grupo.Add(largura);
            var opacidade = compositor.CreateScalarKeyFrameAnimation();
            opacidade.Target = nameof(Visual.Opacity);
            opacidade.Duration = duracao;
            opacidade.InsertKeyFrame(0, abrir ? .35f : 1);
            opacidade.InsertKeyFrame(1, abrir ? 1 : 0, curva);
            grupo.Add(opacidade);
            return grupo;
        }
        ElementCompositionPreview.SetImplicitShowAnimation(vidro, animar ? Criar(true) : null);
        ElementCompositionPreview.SetImplicitHideAnimation(vidro, animar ? Criar(false) : null);
    }

    internal static void TrocarGlifo(FontIcon icone, string glifo)
    {
        if (icone.Glyph == glifo) return;
        icone.Glyph = glifo;
        Entrar(icone, 0, 0, 110, .38f);
    }

    static void Entrar(FrameworkElement alvo, float x, float y, int ms, float origem, int atraso = 0)
    {
        if (!alvo.IsLoaded || alvo.Visibility != Visibility.Visible || !Permitido) return;
        // A sombra já usa UIElement.Translation. Misturar essa propriedade com
        // SetIsTranslationEnabled no Visual faz os cliques atravessarem o painel.
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var duracao = TimeSpan.FromMilliseconds(ms);
        var curva = Curva(compositor);
        var opacidade = compositor.CreateScalarKeyFrameAnimation();
        var destino = (float)alvo.Opacity;
        opacidade.InsertKeyFrame(0, origem * destino);
        opacidade.InsertKeyFrame(1, destino, curva);
        opacidade.Duration = duracao;
        opacidade.DelayTime = TimeSpan.FromMilliseconds(atraso);
        opacidade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        opacidade.Target = nameof(UIElement.Opacity);
        alvo.StartAnimation(opacidade);
        if (x == 0 && y == 0) return;
        var posicao = alvo.Translation;
        var deslocamento = compositor.CreateVector3KeyFrameAnimation();
        deslocamento.Target = nameof(UIElement.Translation);
        deslocamento.InsertKeyFrame(0, posicao + new Vector3(x, y, 0));
        deslocamento.InsertKeyFrame(1, posicao, curva);
        deslocamento.Duration = duracao;
        deslocamento.DelayTime = opacidade.DelayTime;
        deslocamento.DelayBehavior = opacidade.DelayBehavior;
        alvo.StartAnimation(deslocamento);
    }
}
