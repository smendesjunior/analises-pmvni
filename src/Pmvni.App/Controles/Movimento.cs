using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Input;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

/// <summary>Transições curtas no compositor, sem redimensionar o layout nem reter o foco.</summary>
public static partial class Movimento
{
    static readonly UISettings Preferencias = new();
    static readonly AccessibilitySettings Acessibilidade = new();
    internal static bool Permitido => !Autoteste.Ativo && Preferencias.AnimationsEnabled && !Acessibilidade.HighContrast;
    internal static bool TransparenciaPermitida => Preferencias.AdvancedEffectsEnabled && !Acessibilidade.HighContrast;

    // O compositor aplica o mesmo roteiro a vários controles, cada qual com seu próprio
    // StartingValue. Nunca guardar o elemento ou alterar um roteiro depois de publicado.
    sealed class Roteiros(Compositor c)
    {
        public readonly CompositionEasingFunction Curva = c.CreateCubicBezierEasingFunction(
            new Vector2(Ritmo.CurvaX1, Ritmo.CurvaY1), new Vector2(Ritmo.CurvaX2, Ritmo.CurvaY2));
        public Vector3KeyFrameAnimation? ZoomMenu;
        public ScalarKeyFrameAnimation? OpacidadeMenu;
        public readonly Dictionary<(float Destino, int Ms), Vector3KeyFrameAnimation> Botoes = [];
        public readonly Dictionary<(float X, float Y, int Ms), Vector3KeyFrameAnimation> Entradas = [];
    }

    static readonly ConditionalWeakTable<Compositor, Roteiros> PorCompositor = new();
    static Roteiros RoteirosDe(Compositor c) => PorCompositor.GetValue(c, static compositor => new(compositor));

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
        if (!Permitido || sender is not FrameworkElement menu) return;
        // O modelo varia entre Flyout, MenuFlyout e submenus. Um único efeito na raiz
        // acompanha também a moldura e não mantém referências a comandos individuais.
        // Em ComboBox e AutoSuggestBox já recebemos a raiz visual da superfície.
        var alvo = menu is Control ? RaizDoModelo(menu) ?? menu : menu;
        alvo.Loaded -= AnimarMenu;
        if (alvo.IsLoaded) AnimarMenu(alvo, args);
        else alvo.Loaded += AnimarMenu;
    }

    static void AnimarMenu(object sender, RoutedEventArgs args)
    {
        var alvo = (FrameworkElement)sender;
        alvo.Loaded -= AnimarMenu;
        // Loaded pode se repetir na mesma abertura. Reserve os três efeitos juntos.
        if (!PodeEntrar(alvo, Ritmo.Menu)) return;
        var c = CompositionTarget.GetCompositorForCurrentThread();
        var roteiros = RoteirosDe(c);
        var curva = roteiros.Curva;
        alvo.CenterPoint = new Vector3(alvo.ActualSize.X / 2, 0, 0);
        if (roteiros.ZoomMenu is not { } zoom)
        {
            zoom = c.CreateVector3KeyFrameAnimation();
            zoom.Target = nameof(UIElement.Scale);
            zoom.InsertKeyFrame(0, new Vector3(Ritmo.EscalaMenuX, Ritmo.EscalaMenuY, 1));
            zoom.InsertKeyFrame(1, Vector3.One, curva);
            zoom.Duration = TimeSpan.FromMilliseconds(Ritmo.Menu);
            roteiros.ZoomMenu = zoom;
        }
        var aparecer = alvo.Opacity == 1 ? roteiros.OpacidadeMenu : null;
        if (aparecer is null)
        {
            aparecer = c.CreateScalarKeyFrameAnimation();
            aparecer.Target = nameof(UIElement.Opacity);
            aparecer.InsertKeyFrame(0, Ritmo.OpacidadeMenu * (float)alvo.Opacity);
            aparecer.InsertKeyFrame(1, (float)alvo.Opacity, curva);
            aparecer.Duration = TimeSpan.FromMilliseconds(Ritmo.Revelar);
            if (alvo.Opacity == 1) roteiros.OpacidadeMenu = aparecer;
        }
        alvo.StartAnimation(zoom);
        alvo.StartAnimation(aparecer);
        Deslocar(alvo, 0, Ritmo.AlturaMenu, Ritmo.Menu, c, curva);
    }

    // O estado nativo realça o fundo. Deslocar toda a linha a cada entrada também
    // deslocava o texto e a área sob o ponteiro nas bordas do item.
    public static readonly DependencyProperty ItemMenuProperty = DependencyProperty.RegisterAttached(
        "ItemMenu", typeof(bool), typeof(Movimento), new PropertyMetadata(false, AoMudarFundo));
    public static bool GetItemMenu(DependencyObject o) => (bool)o.GetValue(ItemMenuProperty);
    public static void SetItemMenu(DependencyObject o, bool valor) => o.SetValue(ItemMenuProperty, valor);

    public static readonly DependencyProperty PressaoProperty = DependencyProperty.RegisterAttached(
        "Pressao", typeof(bool), typeof(Movimento), new PropertyMetadata(false, AoMudarPressao));
    public static bool GetPressao(DependencyObject o) => (bool)o.GetValue(PressaoProperty);
    public static void SetPressao(DependencyObject o, bool valor) => o.SetValue(PressaoProperty, valor);

    public static readonly DependencyProperty AmpliarAoApontarProperty = DependencyProperty.RegisterAttached(
        "AmpliarAoApontar", typeof(bool), typeof(Movimento), new PropertyMetadata(false, AoMudarAmpliacao));
    public static bool GetAmpliarAoApontar(DependencyObject o) => (bool)o.GetValue(AmpliarAoApontarProperty);
    public static void SetAmpliarAoApontar(DependencyObject o, bool valor) => o.SetValue(AmpliarAoApontarProperty, valor);

    // A elevação do modelo já usa UIElement.Translation. No mesmo elemento,
    // buscar o Visual de composição impede o WinUI de entregar a pressão do botão.
    sealed class EstadoEscala(FrameworkElement raiz)
    {
        public readonly FrameworkElement Raiz = raiz;
        public readonly Vector3 Centro = raiz.CenterPoint;
        public readonly Vector3 Escala = raiz.Scale;
        public Vector3KeyFrameAnimation? Animacao;
        public Vector2 Tamanho;
        public bool MouseSobre;
        public float Destino = 1;
    }
    static readonly ConditionalWeakTable<FrameworkElement, EstadoEscala> Escalas = new();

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
            RestaurarEscala(botao);
        }
    }

    // A maioria dos botões já destaca o fundo em PointerOver. Só os comandos
    // que pedem realce de ícone precisam acompanhar a passagem do ponteiro.
    static void AoMudarAmpliacao(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not ButtonBase botao) return;
        if (e.NewValue is true)
        {
            botao.PointerEntered += ApontarBotao;
            botao.PointerExited += SairBotao;
        }
        else
        {
            botao.PointerEntered -= ApontarBotao;
            botao.PointerExited -= SairBotao;
            RestaurarEscala(botao);
        }
    }

    static FrameworkElement? RaizDoModelo(FrameworkElement controle) =>
        VisualTreeHelper.GetChildrenCount(controle) > 0 ? VisualTreeHelper.GetChild(controle, 0) as FrameworkElement : null;

    static void RestaurarEscala(FrameworkElement botao)
    {
        if (!Escalas.Remove(botao, out var estado)) return;
        if (botao is ButtonBase b)
        {
            b.SizeChanged -= RedimensionarBotao;
            b.IsEnabledChanged -= HabilitarBotao;
            b.Unloaded -= DescarregarBotao;
        }
        try
        {
            if (estado.Animacao is not null) estado.Raiz.StopAnimation(estado.Animacao);
            estado.Raiz.Scale = estado.Escala;
            estado.Raiz.CenterPoint = estado.Centro;
        }
        catch (Exception erro) when (ModeloIndisponivel(erro))
        {
            Debug.WriteLine(erro);
        }
    }

    // O WinUI pode trocar ou fechar o modelo durante um evento de ponteiro.
    // A animação opcional não deve interromper a entrega de Click.
    static bool ModeloIndisponivel(Exception erro) =>
        erro is UnauthorizedAccessException or ObjectDisposedException ||
        erro.HResult == unchecked((int)0x80000013); // RO_E_CLOSED

    static void ApontarBotao(object sender, PointerRoutedEventArgs e)
    {
        if (sender is ButtonBase b &&
            e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
            EscalarBotao(b, true);
    }

    static void SairBotao(object sender, PointerRoutedEventArgs e)
    {
        if (sender is ButtonBase b && e.Pointer.PointerDeviceType == Microsoft.UI.Input.PointerDeviceType.Mouse)
            EscalarBotao(b, false);
    }

    static void HabilitarBotao(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false) LimparBotao(sender);
    }

    static void RedimensionarBotao(object sender, SizeChangedEventArgs e)
    {
        if (sender is ButtonBase botao && Escalas.TryGetValue(botao, out var estado) &&
            (estado.MouseSobre || botao.IsPressed))
        {
            // O trilho pode expandir sob o ponteiro. Não estique a nova largura
            // com a escala que havia sido calculada para o ícone recolhido.
            EscalarBotao(botao, estado.MouseSobre);
        }
    }

    static void DescarregarBotao(object sender, RoutedEventArgs e) => LimparBotao(sender);

    static void LimparBotao(object sender)
    {
        if (sender is ButtonBase b) RestaurarEscala(b);
    }

    static void AoPressionar(DependencyObject o, DependencyProperty propriedade)
    {
        // Soltar o botão não é o mesmo que tirar o mouse de cima dele.
        if (o is ButtonBase botao) EscalarBotao(botao);
    }

    static void EscalarBotao(ButtonBase botao, bool? mouseSobre = null)
    {
        if (!Permitido || !botao.IsLoaded || !botao.IsEnabled || !GetPressao(botao))
        {
            RestaurarEscala(botao);
            return;
        }
        bool mouse = mouseSobre ?? (Escalas.TryGetValue(botao, out var anterior) && anterior.MouseSobre);
        AplicarEscalaBotao(botao, botao.IsPressed, mouse && botao.IsPointerOver);
    }

    internal static bool AplicarEscalaBotao(ButtonBase botao, bool pressionado, bool sobre)
        => AplicarEscala(botao, pressionado, sobre);

    // Nas pastas do correio a linha externa permanece fixa para receber o ponteiro.
    // A pílula interna compartilha a mesma curva e os limites dos botões.
    internal static void SaltoLateral(FrameworkElement alvo, bool sobre)
    {
        if (Permitido) AplicarEscala(alvo, false, sobre);
        else RestaurarSalto(alvo);
    }

    internal static void RestaurarSalto(FrameworkElement alvo) => RestaurarEscala(alvo);

    internal static float EscalaDestino(FrameworkElement elemento) =>
        Escalas.TryGetValue(elemento, out var estado) ? estado.Destino : 1;

    static bool IconeCompacto(ButtonBase botao, Vector2 tamanho) => botao switch
    {
        AppBarButton b => !b.IsInOverflow && b.LabelPosition == CommandBarLabelPosition.Collapsed,
        AppBarToggleButton b => !b.IsInOverflow && b.LabelPosition == CommandBarLabelPosition.Collapsed,
        // Os botões do trilho ganham rótulos na expansão.
        _ => tamanho.X <= tamanho.Y * 1.5f,
    };

    internal static bool AplicarEscala(FrameworkElement elemento, bool pressionado, bool sobre)
    {
        try
        {
            var raiz = elemento is ButtonBase ? RaizDoModelo(elemento) : elemento;
            if (raiz is not { IsLoaded: true, ActualSize: { X: > 0, Y: > 0 } tamanho } ||
                raiz.ReadLocalValue(UIElement.RenderTransformProperty) is Transform)
            {
                RestaurarEscala(elemento);
                return false;
            }
            var ampliar = sobre && (elemento is not ButtonBase b ||
                (GetAmpliarAoApontar(b) && IconeCompacto(b, tamanho)));
            if (!Escalas.TryGetValue(elemento, out var estado) || estado.Raiz != raiz)
            {
                if (estado is not null) RestaurarEscala(elemento);
                if (!pressionado && !ampliar) return true;
                estado = new EstadoEscala(raiz);
                Escalas.Add(elemento, estado);
                // Não tratar o layout e a desmontagem de todos os botões da página
                // quando só o botão sob o ponteiro tem uma escala a restaurar.
                if (elemento is ButtonBase botao)
                {
                    botao.SizeChanged += RedimensionarBotao;
                    botao.IsEnabledChanged += HabilitarBotao;
                    botao.Unloaded += DescarregarBotao;
                }
            }
            estado.MouseSobre = sobre;
            // O teto em DIP preserva a distância entre os comandos. A âncora e o foco ficam parados.
            var lado = Math.Max(tamanho.X, tamanho.Y);
            var escala = pressionado ? 1 - Math.Min(Ritmo.RecuoMaximo, Ritmo.RecuoBordas / lado)
                : ampliar ? 1 + Math.Min(Ritmo.AmpliacaoMaxima, Ritmo.AmpliacaoBordas / lado) : 1;
            var mudouTamanho = estado.Tamanho != tamanho;
            if (mudouTamanho)
            {
                raiz.CenterPoint = new Vector3(tamanho / 2, 0);
                estado.Tamanho = tamanho;
            }
            if (estado.Destino == escala) return true;
            // Inverta a partir do valor apresentado, sem ultrapassar o destino.
            var ms = pressionado ? Ritmo.Pressionar : ampliar ? Ritmo.Sobre : Ritmo.Soltar;
            var animacao = EscalaDoBotao(estado.Escala, escala, ms);
            raiz.StartAnimation(animacao);
            estado.Animacao = animacao;
            estado.Destino = escala;
            return true;
        }
        catch (Exception erro) when (ModeloIndisponivel(erro))
        {
            Debug.WriteLine(erro);
            RestaurarEscala(elemento);
            return false;
        }
    }

    static Vector3KeyFrameAnimation EscalaDoBotao(Vector3 original, float escala, int ms)
    {
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var roteiros = RoteirosDe(compositor);
        var chave = (escala, ms);
        if (original == Vector3.One && roteiros.Botoes.TryGetValue(chave, out var pronta)) return pronta;
        var animacao = compositor.CreateVector3KeyFrameAnimation();
        animacao.Target = nameof(UIElement.Scale);
        animacao.Duration = TimeSpan.FromMilliseconds(ms);
        animacao.InsertExpressionKeyFrame(0, "this.StartingValue");
        animacao.InsertKeyFrame(1, original * new Vector3(escala, escala, 1), roteiros.Curva);
        if (original == Vector3.One)
        {
            // Larguras dos controles variam durante o redimensionamento da janela.
            if (roteiros.Botoes.Count >= 64) roteiros.Botoes.Clear();
            roteiros.Botoes[chave] = animacao;
        }
        return animacao;
    }

    static CompositionEasingFunction Curva(Compositor compositor) => RoteirosDe(compositor).Curva;

    // A camada de realce não recebe cliques. O DragOver se repete enquanto o ponteiro se move.
    internal static void Destino(FrameworkElement realce, bool aceita)
    {
        var destino = aceita ? Visibility.Visible : Visibility.Collapsed;
        if (realce.Visibility == destino) return;
        realce.Visibility = destino;
        if (!realce.IsLoaded) return;
        var visual = ElementCompositionPreview.GetElementVisual(realce);
        visual.StopAnimation(nameof(Visual.Opacity));
        visual.Opacity = (float)realce.Opacity;
        if (!aceita || !Permitido) return;
        var entrada = visual.Compositor.CreateScalarKeyFrameAnimation();
        entrada.InsertKeyFrame(0, Ritmo.OpacidadeDestino * visual.Opacity);
        entrada.InsertKeyFrame(1, visual.Opacity);
        entrada.Duration = TimeSpan.FromMilliseconds(Ritmo.Destino);
        visual.StartAnimation(nameof(Visual.Opacity), entrada);
    }

    internal static void Faixa(FrameworkElement alvo) => Entrar(alvo, 0, 3, Ritmo.Faixa);
    internal static void Aba(FrameworkElement alvo, int sentido) => Entrar(alvo, Math.Sign(sentido) * 5, 0, Ritmo.Aba);
    internal static void Lateral(FrameworkElement alvo, bool esquerda = false) => Entrar(alvo, esquerda ? -7 : 7, 0, Ritmo.Lateral);
    internal static void Painel(FrameworkElement alvo) => Entrar(alvo, 0, 4, Ritmo.Painel);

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
            var duracao = TimeSpan.FromMilliseconds(mostrar ? Ritmo.Abrir : Ritmo.Fechar);
            var curva = mostrar ? Curva(c) :
                c.CreateCubicBezierEasingFunction(new Vector2(.45f, 0), new Vector2(.85f, .45f));
            var escala = c.CreateVector3KeyFrameAnimation();
            escala.Target = nameof(Visual.Scale);
            escala.Duration = duracao;
            var menor = new Vector3(.96f, .96f, 1);
            if (mostrar) escala.InsertKeyFrame(0, menor);
            else escala.InsertExpressionKeyFrame(0, "this.StartingValue");
            escala.InsertKeyFrame(1, mostrar ? Vector3.One : menor, curva);
            efeito.Add(escala);
            var opacidade = c.CreateScalarKeyFrameAnimation();
            opacidade.Target = nameof(Visual.Opacity);
            opacidade.Duration = duracao;
            if (mostrar) opacidade.InsertKeyFrame(0, 0);
            else opacidade.InsertExpressionKeyFrame(0, "this.StartingValue");
            opacidade.InsertKeyFrame(1, mostrar ? (float)janela.Opacity : 0, curva);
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

    internal static void Suspenso(FrameworkElement alvo) => Entrar(alvo, 0, -2, Ritmo.Revelar);
    internal static void Dica(FrameworkElement alvo) => Revelar(alvo, 0, 0, Ritmo.Dica);

    internal static void TrocarGlifo(FontIcon icone, string glifo)
    {
        if (icone.Glyph == glifo) return;
        icone.Glyph = glifo;
        Entrar(icone, 0, 1.5f, Ritmo.Glifo);
    }

    static readonly DependencyProperty FimDaEntradaProperty = DependencyProperty.RegisterAttached(
        "FimDaEntrada", typeof(long), typeof(Movimento), new PropertyMetadata(0L));

    // Só o conteúdo recém-apresentado ganha a transição de opacidade.
    // Painéis persistentes e suas sombras continuam apenas se deslocando.
    internal static void Revelar(FrameworkElement alvo, float x, float y, int ms = Ritmo.Abrir,
        float inicial = Ritmo.OpacidadeConteudo)
    {
        if (!PodeEntrar(alvo, ms)) return;
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var curva = Curva(compositor);
        if (x != 0 || y != 0) Deslocar(alvo, x, y, ms, compositor, curva);
        var mostrar = compositor.CreateScalarKeyFrameAnimation();
        mostrar.Target = nameof(UIElement.Opacity);
        mostrar.InsertKeyFrame(0, inicial * (float)alvo.Opacity);
        mostrar.InsertKeyFrame(1, (float)alvo.Opacity, curva);
        mostrar.Duration = TimeSpan.FromMilliseconds(ms * Ritmo.DuracaoRelativaOpacidade);
        alvo.StartAnimation(mostrar);
    }

    static bool PodeEntrar(FrameworkElement alvo, int ms)
    {
        if (!alvo.IsLoaded || alvo.Visibility != Visibility.Visible || !Permitido) return false;
        // Não reiniciar a transição no meio de seleções rápidas.
        var agora = Stopwatch.GetTimestamp();
        if (agora < (long)alvo.GetValue(FimDaEntradaProperty)) return false;
        alvo.SetValue(FimDaEntradaProperty, agora + ms * Stopwatch.Frequency / 1000);
        return true;
    }

    static void Entrar(FrameworkElement alvo, float x, float y, int ms)
    {
        if (!PodeEntrar(alvo, ms)) return;
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        Deslocar(alvo, x, y, ms, compositor, Curva(compositor));
    }

    static void Deslocar(FrameworkElement alvo, float x, float y, int ms,
        Compositor compositor, CompositionEasingFunction curva)
    {
        // A sombra já usa UIElement.Translation. Misturar essa propriedade com
        // SetIsTranslationEnabled no Visual faz os cliques atravessarem o painel.
        var posicao = alvo.Translation;
        // Os deslocamentos pequenos do menu, das abas e dos ícones são constantes.
        // Preserve a cota Z de sombras e não acumule medidas variáveis de painéis.
        var entradas = RoteirosDe(compositor).Entradas;
        var comum = posicao == Vector3.Zero && Math.Abs(x) <= 8 && Math.Abs(y) <= 8;
        if (comum && entradas.TryGetValue((x, y, ms), out var pronta))
        {
            alvo.StartAnimation(pronta);
            return;
        }
        var deslocamento = compositor.CreateVector3KeyFrameAnimation();
        deslocamento.Target = nameof(UIElement.Translation);
        deslocamento.InsertKeyFrame(0, posicao + new Vector3(x, y, 0));
        deslocamento.InsertKeyFrame(1, posicao, curva);
        deslocamento.Duration = TimeSpan.FromMilliseconds(ms);
        if (comum && entradas.Count < 32) entradas[(x, y, ms)] = deslocamento;
        alvo.StartAnimation(deslocamento);
    }
}
