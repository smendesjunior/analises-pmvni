using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

/// <summary>Motor central de animações no compositor da GPU: física de mola real para gestos
/// interrompíveis, curvas expo ease-out para entradas, saídas assimétricas mais rápidas e
/// preservação integral do layout, da elevação XAML e do foco.</summary>
public static partial class Movimento
{
    static readonly UISettings Preferencias = new();
    static readonly AccessibilitySettings Acessibilidade = new();
    internal static bool Permitido => AparenciaDoMotor.Animacoes && !Autoteste.Ativo && Preferencias.AnimationsEnabled && !Acessibilidade.HighContrast;
    internal static bool TransparenciaPermitida => AparenciaDoMotor.Transparencia && Preferencias.AdvancedEffectsEnabled && !Acessibilidade.HighContrast;

    // O compositor aplica o mesmo roteiro a vários controles, cada qual com seu próprio
    // StartingValue. Nunca guardar o elemento ou alterar um roteiro depois de publicado.
    sealed class Roteiros(Compositor c)
    {
        public readonly CompositionEasingFunction Curva = c.CreateCubicBezierEasingFunction(
            new Vector2(Ritmo.CurvaX1, Ritmo.CurvaY1), new Vector2(Ritmo.CurvaX2, Ritmo.CurvaY2));
        public readonly CompositionEasingFunction Pressao = c.CreateCubicBezierEasingFunction(
            new Vector2(Ritmo.PressaoX1, Ritmo.PressaoY1), new Vector2(Ritmo.PressaoX2, Ritmo.PressaoY2));
        public readonly CompositionEasingFunction Salto = c.CreateCubicBezierEasingFunction(
            new Vector2(Ritmo.SaltoX1, Ritmo.SaltoY1), new Vector2(Ritmo.SaltoX2, Ritmo.SaltoY2));
        public readonly CompositionEasingFunction Saida = c.CreateCubicBezierEasingFunction(
            new Vector2(Ritmo.SaidaX1, Ritmo.SaidaY1), new Vector2(Ritmo.SaidaX2, Ritmo.SaidaY2));
        public ScalarKeyFrameAnimation? OpacidadeMenu;
        public ScalarKeyFrameAnimation? OpacidadeConteudo;
        public ScalarKeyFrameAnimation? OpacidadeGlifo;
        public readonly Dictionary<(float Destino, int Ms), Vector3KeyFrameAnimation> BotoesPressao = [];
        public readonly Dictionary<(float Destino, float Amortecimento, int Periodo), SpringVector3NaturalMotionAnimation> MolasEscala = [];
        public readonly Dictionary<(float X, float Y, int Ms), Vector3KeyFrameAnimation> Entradas = [];
    }

    static readonly ConditionalWeakTable<Compositor, Roteiros> PorCompositor = new();
    static Roteiros RoteirosDe(Compositor c) => PorCompositor.GetValue(c, static compositor => new(compositor));

    internal static CompositionEasingFunction CurvaPadrao(Compositor compositor) => RoteirosDe(compositor).Curva;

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
        if (sender is not FrameworkElement menu) return;
        DesfoqueDoFundo.AplicarNoPopup(menu);
        if (!Permitido) return;
        // O modelo varia entre Flyout, MenuFlyout e submenus. Um único efeito na raiz
        // acompanha também a moldura e não mantém referências a comandos individuais.
        // Em ComboBox e AutoSuggestBox já recebemos a raiz visual da superfície.
        var alvo = menu is Control ? RaizDoModelo(menu) ?? menu : menu;
        alvo.Loaded -= AnimarMenu;
        if (alvo.IsLoaded) AnimarMenu(alvo, args);
        else alvo.Loaded += AnimarMenu;
    }

    /// <summary>Anima a entrada de um menu, balão ou lista suspensa já montada (ex.: balões reutilizados).</summary>
    internal static void AnimarSuperficieMenu(FrameworkElement menu)
    {
        // Balões podem mudar de posição sem outro Loaded, mesmo com animações desligadas.
        if (menu.IsLoaded) DesfoqueDoFundo.AplicarNoPopup(menu);
        if (!Permitido) return;
        var alvo = menu is Control ? RaizDoModelo(menu) ?? menu : menu;
        if (alvo.IsLoaded) AnimarMenu(alvo, null);
    }

    // No WinUI 3, RenderTransform devolve uma MatrixTransform identidade por padrão;
    // somente um valor local explícito (ex.: ScaleTransform do ContentDialog) bloqueia a fachada.
    static bool AceitaFachada(UIElement elemento) =>
        elemento.ReadLocalValue(UIElement.RenderTransformProperty) is not Transform;

    static void AnimarMenu(object sender, RoutedEventArgs? args)
    {
        var alvo = (FrameworkElement)sender;
        alvo.Loaded -= AnimarMenu;
        if (!PodeEntrar(alvo, Ritmo.Revelar)) return;
        try
        {
            var c = CompositionTarget.GetCompositorForCurrentThread();
            var roteiros = RoteirosDe(c);
            var curva = roteiros.Curva;

            // Opacidade rápida com desaceleração suave respeitando a opacidade do modelo.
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
            alvo.StartAnimation(aparecer);

            // Micro-escala em mola a partir do centro superior + leve acomodação vertical.
            // Usa apenas UIElement.StartAnimation, preservando sombras, acrílico e foco.
            if (AceitaFachada(alvo))
            {
                if (alvo.ActualSize is { X: > 0, Y: > 0 } tamanho)
                {
                    alvo.CenterPoint = new Vector3(tamanho.X / 2f, 0, 0);
                    var mola = c.CreateSpringVector3Animation();
                    mola.Target = nameof(UIElement.Scale);
                    mola.InitialValue = new Vector3(Ritmo.EscalaMenu, Ritmo.EscalaMenu, 1f);
                    mola.FinalValue = Vector3.One;
                    mola.DampingRatio = Ritmo.AmortecimentoMenu;
                    mola.Period = TimeSpan.FromMilliseconds(Ritmo.PeriodoMenu);
                    alvo.StartAnimation(mola);
                }
                Deslocar(alvo, 0, Ritmo.DeslocamentoMenu, Ritmo.Menu, c, curva);
            }
        }
        catch (Exception erro) when (ModeloIndisponivel(erro))
        {
            Debug.WriteLine(erro);
        }
    }

    /// <summary>Anima a abertura dos ContentDialogs com a mesma assinatura suave das janelas flutuantes.</summary>
    internal static void AnimarDialogo(ContentDialog dialogo)
    {
        if (!Permitido || !dialogo.IsLoaded) return;
        if (VisualTreeHelper.GetChildrenCount(dialogo) == 0 ||
            VisualTreeHelper.GetChild(dialogo, 0) is not FrameworkElement raiz ||
            raiz.FindName("BackgroundElement") is not FrameworkElement cartao) return;
        if (!PodeEntrar(cartao, Ritmo.Abrir)) return;
        try
        {
            var c = CompositionTarget.GetCompositorForCurrentThread();
            var roteiros = RoteirosDe(c);

            var opacidade = c.CreateScalarKeyFrameAnimation();
            opacidade.Target = nameof(UIElement.Opacity);
            opacidade.InsertKeyFrame(0, Ritmo.OpacidadeMenu * (float)cartao.Opacity);
            opacidade.InsertKeyFrame(1, (float)cartao.Opacity, roteiros.Curva);
            opacidade.Duration = TimeSpan.FromMilliseconds(Ritmo.Revelar);
            cartao.StartAnimation(opacidade);

            // BackgroundElement do ContentDialog usa RenderTransform nativo (ScaleTransform).
            // Animar o DialogSpace livre preserva o modelo nativo.
            var superficie = AceitaFachada(cartao) ? cartao : raiz.FindName("DialogSpace") as FrameworkElement;
            if (superficie is not null && AceitaFachada(superficie))
            {
                if (superficie.ActualSize is { X: > 0, Y: > 0 } tamanho)
                {
                    superficie.CenterPoint = new Vector3(tamanho / 2f, 0);
                    // Com a mola, o WinUI pode conservar a escala inicial na transformação
                    // dos botões. Termine a escala junto com o deslocamento do diálogo.
                    var escala = c.CreateVector3KeyFrameAnimation();
                    escala.Target = nameof(UIElement.Scale);
                    escala.InsertKeyFrame(0, new Vector3(Ritmo.EscalaFlutuanteAbrir, Ritmo.EscalaFlutuanteAbrir, 1f));
                    escala.InsertKeyFrame(1, Vector3.One, roteiros.Salto);
                    escala.Duration = TimeSpan.FromMilliseconds(Ritmo.Abrir);
                    superficie.StartAnimation(escala);
                }
                Deslocar(superficie, 0, Ritmo.DeslocamentoFlutuante, Ritmo.Abrir, c, roteiros.Curva);
            }
        }
        catch (Exception erro) when (ModeloIndisponivel(erro))
        {
            Debug.WriteLine(erro);
        }
    }

    // O estado nativo realça o fundo. A transição suave evita cortes bruscos entre itens.
    public static readonly DependencyProperty ItemMenuProperty = DependencyProperty.RegisterAttached(
        "ItemMenu", typeof(bool), typeof(Movimento), new PropertyMetadata(false, AoMudarFundo));
    public static bool GetItemMenu(DependencyObject o) => (bool)o.GetValue(ItemMenuProperty);
    public static void SetItemMenu(DependencyObject o, bool valor) => o.SetValue(ItemMenuProperty, valor);

    public static readonly DependencyProperty PressaoProperty = DependencyProperty.RegisterAttached(
        "Pressao", typeof(bool), typeof(Movimento), new PropertyMetadata(false, AoMudarPressao));
    public static bool GetPressao(DependencyObject o) => (bool)o.GetValue(PressaoProperty);
    public static void SetPressao(DependencyObject o, bool valor) => o.SetValue(PressaoProperty, valor);

    public static readonly DependencyProperty AmpliarAoApontarProperty = DependencyProperty.RegisterAttached(
        "AmpliarAoApontar", typeof(bool), typeof(Movimento), new PropertyMetadata(true, AoMudarAmpliacao));
    public static bool GetAmpliarAoApontar(DependencyObject o) => (bool)o.GetValue(AmpliarAoApontarProperty);
    public static void SetAmpliarAoApontar(DependencyObject o, bool valor) => o.SetValue(AmpliarAoApontarProperty, valor);

    // A elevação do modelo já usa UIElement.Translation. No mesmo elemento,
    // buscar o Visual de composição impede o WinUI de entregar a pressão do botão.
    sealed class EstadoEscala(FrameworkElement raiz, bool naFaixa)
    {
        public readonly FrameworkElement Raiz = raiz;
        public readonly Vector3 Centro = raiz.CenterPoint;
        public readonly Vector3 Escala = raiz.Scale;
        public ICompositionAnimationBase? Animacao;
        public Vector2 Tamanho;
        public float Destino = 1;
        public float Aplicado { get; private set; } = 1;
        bool pendente, pressionado, elastica;

        // A faixa pode mudar de tamanho e inverter um gesto várias vezes no mesmo
        // quadro. Iniciar molas e compressões sobrepostas nesse intervalo pode
        // derrubar o compositor ao retirar o controle da árvore visual.
        public void Agendar(float destino, bool pressao, bool mola)
        {
            Destino = destino;
            pressionado = pressao;
            elastica = mola;
            if (pendente) return;
            pendente = true;
            CompositionTarget.Rendering += AoQuadro;
        }

        public void Cancelar()
        {
            if (!pendente) return;
            CompositionTarget.Rendering -= AoQuadro;
            pendente = false;
        }

        void AoQuadro(object? sender, object args)
        {
            Cancelar();
            if (Aplicado == Destino || !Raiz.IsLoaded) return;
            try
            {
                var animacao = EscalaDoBotao(Escala, Destino, pressionado, elastica, naFaixa);
                Raiz.StartAnimation(animacao);
                Animacao = animacao;
                Aplicado = Destino;
            }
            catch (Exception erro) when (ModeloIndisponivel(erro))
            {
                Destino = Aplicado;
                Debug.WriteLine(erro);
            }
        }
    }
    [ThreadStatic] static ConditionalWeakTable<FrameworkElement, EstadoEscala>? escalas;
    static ConditionalWeakTable<FrameworkElement, EstadoEscala> Escalas => escalas ??= new();

    static void InterromperEscalas()
    {
        if (escalas is null) return;
        foreach (var item in escalas) RestaurarEscala(item.Key);
    }

    static readonly DependencyProperty RegistroProperty = DependencyProperty.RegisterAttached(
        "Registro", typeof(long), typeof(Movimento), new PropertyMetadata(0L));

    static readonly DependencyProperty RegistroSobreProperty = DependencyProperty.RegisterAttached(
        "RegistroSobre", typeof(long), typeof(Movimento), new PropertyMetadata(0L));

    static void AoMudarPressao(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is SelectorBarItem aba)
        {
            LigarAba(aba, e.NewValue is true);
            return;
        }
        if (o is not ButtonBase botao) return;
        // Observe o estado já atualizado pelo controle. O modelo de uma barra pode
        // tratar o evento de entrada antes de o botão receber PointerEntered.
        if (e.NewValue is true)
        {
            PartesDoMotor.RealceImediato(botao);
            botao.SetValue(RegistroProperty,
                botao.RegisterPropertyChangedCallback(ButtonBase.IsPressedProperty, AoMudarEstado));
            botao.SetValue(RegistroSobreProperty,
                botao.RegisterPropertyChangedCallback(ButtonBase.IsPointerOverProperty, AoMudarEstado));
            if (botao.IsPointerOver || botao.IsPressed) EscalarBotao(botao);
        }
        else
        {
            botao.UnregisterPropertyChangedCallback(ButtonBase.IsPressedProperty, (long)botao.GetValue(RegistroProperty));
            botao.UnregisterPropertyChangedCallback(ButtonBase.IsPointerOverProperty, (long)botao.GetValue(RegistroSobreProperty));
            botao.ClearValue(RegistroProperty);
            botao.ClearValue(RegistroSobreProperty);
            RestaurarEscala(botao);
        }
    }

    // SelectorBarItem não deriva de ButtonBase. A aba trata o pressionamento
    // para selecionar a página, portanto observe também os eventos já tratados.
    static readonly PointerEventHandler PonteiroAba = AoApontarAba;
    static void LigarAba(SelectorBarItem aba, bool ligar)
    {
        if (ligar)
        {
            aba.PointerEntered += AoApontarAba;
            aba.PointerExited += AoSairDaAba;
            aba.PointerCanceled += AoSairDaAba;
            aba.AddHandler(UIElement.PointerPressedEvent, PonteiroAba, true);
            aba.AddHandler(UIElement.PointerReleasedEvent, PonteiroAba, true);
        }
        else
        {
            aba.PointerEntered -= AoApontarAba;
            aba.PointerExited -= AoSairDaAba;
            aba.PointerCanceled -= AoSairDaAba;
            aba.RemoveHandler(UIElement.PointerPressedEvent, PonteiroAba);
            aba.RemoveHandler(UIElement.PointerReleasedEvent, PonteiroAba);
            RestaurarEscala(aba);
        }
    }

    static void AoSairDaAba(object sender, PointerRoutedEventArgs args)
    {
        var aba = (SelectorBarItem)sender;
        if (Permitido && aba.IsLoaded && aba.IsEnabled) AplicarEscalaBotao(aba, false, false);
        else RestaurarEscala(aba);
    }

    static void AoApontarAba(object sender, PointerRoutedEventArgs args)
    {
        var aba = (SelectorBarItem)sender;
        if (!Permitido || !aba.IsEnabled || !aba.IsLoaded || args.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Mouse)
        {
            RestaurarEscala(aba);
            return;
        }
        var ponto = args.GetCurrentPoint(aba);
        var posicao = ponto.Position;
        bool sobre = posicao.X >= 0 && posicao.Y >= 0 && posicao.X < aba.ActualWidth && posicao.Y < aba.ActualHeight;
        AplicarEscalaBotao(aba, sobre && ponto.Properties.IsLeftButtonPressed, sobre);
    }

    static void AoMudarAmpliacao(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is ButtonBase { IsPointerOver: true } botao) EscalarBotao(botao);
    }

    static FrameworkElement? RaizDoModelo(FrameworkElement controle) =>
        VisualTreeHelper.GetChildrenCount(controle) > 0 ? VisualTreeHelper.GetChild(controle, 0) as FrameworkElement : null;

    internal static void RestaurarEscala(FrameworkElement botao)
    {
        if (!Escalas.Remove(botao, out var estado)) return;
        estado.Cancelar();
        if (botao is Control b)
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

    static void HabilitarBotao(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false) LimparBotao(sender);
    }

    static void RedimensionarBotao(object sender, SizeChangedEventArgs e)
    {
        if (sender is ButtonBase botao && Escalas.TryGetValue(botao, out _))
        {
            // O trilho pode expandir sob o ponteiro. Não estique a nova largura
            // com a escala que havia sido calculada para o ícone recolhido.
            EscalarBotao(botao);
        }
    }

    static void DescarregarBotao(object sender, RoutedEventArgs e) => LimparBotao(sender);

    static void LimparBotao(object sender)
    {
        if (sender is Control b) RestaurarEscala(b);
    }

    static void AoMudarEstado(DependencyObject o, DependencyProperty propriedade)
    {
        // Soltar o botão não é o mesmo que tirar o mouse de cima dele.
        if (o is ButtonBase botao) EscalarBotao(botao);
    }

    static void EscalarBotao(ButtonBase botao)
    {
        if (!Permitido || !botao.IsLoaded || !botao.IsEnabled || !GetPressao(botao))
        {
            RestaurarEscala(botao);
            return;
        }
        AplicarEscalaBotao(botao, botao.IsPressed, botao.IsPointerOver);
    }

    internal static float EscalaDestino(FrameworkElement elemento) =>
        Escalas.TryGetValue(elemento, out var estado) ? estado.Destino : 1;

    internal static float EscalaEnviada(FrameworkElement elemento) =>
        Escalas.TryGetValue(elemento, out var estado) ? estado.Aplicado : 1;

    static bool AceitaEscala(FrameworkElement botao)
    {
        if (botao is AppBarButton { IsInOverflow: true } or AppBarToggleButton { IsInOverflow: true }) return false;
        // Um botão interno (fechar uma aba, por exemplo) já acompanha a escala
        // do comando externo. Não multiplicar as duas molas no mesmo gesto.
        for (var p = VisualTreeHelper.GetParent(botao); p != null; p = VisualTreeHelper.GetParent(p))
        {
            if (p is ButtonBase or SelectorBarItem && GetPressao(p)) return false;
            if (p is ScrollViewer or Popup) break;
        }
        return true;
    }

    internal static bool AplicarEscalaBotao(FrameworkElement elemento, bool pressionado, bool sobre)
    {
        try
        {
            var raiz = elemento is Border ? elemento : RaizDoModelo(elemento);
            // A faixa pode aplicar uma translação no conteúdo para centralizar
            // o rótulo. Preserve esse alinhamento e use a camada externa livre.
            if (raiz is not null && !AceitaFachada(raiz))
                raiz = elemento;
            if (raiz is not { IsLoaded: true, ActualSize: { X: > 0, Y: > 0 } tamanho } ||
                !AceitaFachada(raiz))
            {
                RestaurarEscala(elemento);
                return false;
            }
            if (!AceitaEscala(elemento))
            {
                RestaurarEscala(elemento);
                return true;
            }
            var ampliar = sobre && GetAmpliarAoApontar(elemento);
            if (!Escalas.TryGetValue(elemento, out var estado) || estado.Raiz != raiz)
            {
                if (estado is not null) RestaurarEscala(elemento);
                if (!pressionado && !ampliar) return true;
                estado = new EstadoEscala(raiz, NaFaixa(elemento));
                Escalas.Add(elemento, estado);
                // Não tratar o layout e a desmontagem de todos os botões da página
                // quando só o botão sob o ponteiro tem uma escala a restaurar.
                if (elemento is Control controle)
                {
                    controle.SizeChanged += RedimensionarBotao;
                    controle.IsEnabledChanged += HabilitarBotao;
                    controle.Unloaded += DescarregarBotao;
                }
            }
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
            // A soltura parte do valor corrente, mesmo quando o gesto se inverte.
            bool soltandoDaPressao = !pressionado && estado.Destino < 1;
            estado.Agendar(escala, pressionado, soltandoDaPressao || ampliar);
            return true;
        }
        catch (Exception erro) when (ModeloIndisponivel(erro))
        {
            Debug.WriteLine(erro);
            RestaurarEscala(elemento);
            return false;
        }
    }

    static bool NaFaixa(FrameworkElement elemento)
    {
        if (elemento is AppBarButton or AppBarToggleButton) return true;
        for (var p = VisualTreeHelper.GetParent(elemento); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is CommandBar or FaixaDeOpcoes) return true;
        return false;
    }

    static ICompositionAnimationBase EscalaDoBotao(Vector3 original, float escala, bool pressionado, bool elastica, bool naFaixa)
    {
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var roteiros = RoteirosDe(compositor);
        var destino = original * new Vector3(escala, escala, 1);

        // O WinUI move os comandos entre a barra e o menu. Uma mola nativa
        // ainda em andamento durante essa troca pode encerrar o dwmcorei.
        // Na faixa, a curva de salto do motor tem duração e fim definidos.
        if (pressionado || naFaixa)
        {
            var duracao = pressionado ? Ritmo.Pressionar : elastica ? Ritmo.Soltar : Ritmo.Sobre;
            var chave = (escala, duracao);
            if (original == Vector3.One && roteiros.BotoesPressao.TryGetValue(chave, out var pronta)) return pronta;
            var animacao = compositor.CreateVector3KeyFrameAnimation();
            animacao.Target = nameof(UIElement.Scale);
            animacao.Duration = TimeSpan.FromMilliseconds(duracao);
            animacao.InsertExpressionKeyFrame(0, "this.StartingValue");
            animacao.InsertKeyFrame(1, destino, pressionado ? roteiros.Pressao : elastica ? roteiros.Salto : roteiros.Curva);
            if (original == Vector3.One)
            {
                if (roteiros.BotoesPressao.Count >= 64) roteiros.BotoesPressao.Clear();
                roteiros.BotoesPressao[chave] = animacao;
            }
            return animacao;
        }

        // Mola nativa do compositor: sem InitialValue, o WinUI parte da escala e velocidade atuais.
        var amortecimento = elastica ? Ritmo.AmortecimentoBotao : Ritmo.AmortecimentoRepouso;
        var periodo = elastica ? Ritmo.PeriodoBotao : Ritmo.PeriodoRepouso;
        var chaveMola = (escala, amortecimento, periodo);
        if (original == Vector3.One && roteiros.MolasEscala.TryGetValue(chaveMola, out var molaPronta)) return molaPronta;
        var mola = compositor.CreateSpringVector3Animation();
        mola.Target = nameof(UIElement.Scale);
        mola.FinalValue = destino;
        mola.DampingRatio = amortecimento;
        mola.Period = TimeSpan.FromMilliseconds(periodo);
        if (original == Vector3.One)
        {
            if (roteiros.MolasEscala.Count >= 64) roteiros.MolasEscala.Clear();
            roteiros.MolasEscala[chaveMola] = mola;
        }
        return mola;
    }

    // Deslize em mola para pílulas de seleção (trilho de módulos e lista de pastas do correio).
    sealed class EstadoDeslize
    {
        public Vector3 Destino;
        public long Versao;
        public ICompositionAnimationBase? Animacao;
    }
    [ThreadStatic] static ConditionalWeakTable<UIElement, EstadoDeslize>? deslizes;
    static ConditionalWeakTable<UIElement, EstadoDeslize> Deslizes => deslizes ??= new();

    internal static void DeslizarPara(UIElement alvo, Vector3 destino, bool animar)
    {
        if (!AceitaFachada(alvo)) return;
        var estado = Deslizes.GetOrCreateValue(alvo);
        try
        {
            if (!animar || !Permitido)
            {
                estado.Versao++;
                if (estado.Animacao is not null)
                {
                    alvo.StopAnimation(estado.Animacao);
                    estado.Animacao = null;
                }
                estado.Destino = destino;
                if (alvo.Translation != destino) alvo.Translation = destino;
                return;
            }
            if (estado.Animacao is not null && estado.Destino == destino) return;
            if (estado.Animacao is null && alvo.Translation == destino)
            {
                estado.Destino = destino;
                return;
            }
            var versao = ++estado.Versao;
            estado.Destino = destino;
            var compositor = CompositionTarget.GetCompositorForCurrentThread();
            var mola = compositor.CreateSpringVector3Animation();
            mola.Target = nameof(UIElement.Translation);
            mola.FinalValue = destino;
            mola.DampingRatio = Ritmo.AmortecimentoSelecao;
            mola.Period = TimeSpan.FromMilliseconds(Ritmo.PeriodoSelecao);
            var lote = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            estado.Animacao = mola;
            alvo.StartAnimation(mola);
            lote.End();
            lote.Completed += (_, _) =>
            {
                if (estado.Versao != versao) return;
                estado.Animacao = null;
                try { if (alvo.Translation != destino) alvo.Translation = destino; }
                catch (Exception erro) when (ModeloIndisponivel(erro)) { Debug.WriteLine(erro); }
            };
        }
        catch (Exception erro) when (ModeloIndisponivel(erro))
        {
            Debug.WriteLine(erro);
        }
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
        entrada.InsertKeyFrame(1, visual.Opacity, Curva(visual.Compositor));
        entrada.Duration = TimeSpan.FromMilliseconds(Ritmo.Destino);
        visual.StartAnimation(nameof(Visual.Opacity), entrada);
    }

    /// <summary>Microinteração de mola na camada de composição (sem alterar o layout nem o eixo Z da sombra), respeitando Permitido.</summary>
    internal static void ElevarIndicador(FrameworkElement alvo)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(alvo, true);
        void Mover(float y)
        {
            var visual = ElementCompositionPreview.GetElementVisual(alvo);
            if (!Permitido)
            {
                visual.StopAnimation("Translation.Y");
                alvo.Translation = new Vector3(0f, 0f, alvo.Translation.Z);
                return;
            }
            var mola = visual.Compositor.CreateSpringScalarAnimation();
            mola.DampingRatio = Ritmo.AmortecimentoBotao;
            mola.Period = TimeSpan.FromMilliseconds(Ritmo.PeriodoBotao);
            mola.FinalValue = y;
            visual.StartAnimation("Translation.Y", mola);
        }
        alvo.PointerEntered += (_, _) => Mover(-2f);
        alvo.PointerExited += (_, _) => Mover(0f);
        alvo.PointerCanceled += (_, _) => Mover(0f);
        alvo.PointerCaptureLost += (_, _) => Mover(0f);
        alvo.PointerPressed += (_, _) => Mover(0f);
    }

    internal static void DeslocarSeta(Button botao, FrameworkElement seta)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(seta, true);
        void Deslocar(float x)
        {
            var visual = ElementCompositionPreview.GetElementVisual(seta);
            if (!Permitido)
            {
                visual.StopAnimation("Translation.X");
                seta.Translation = new Vector3(0f, 0f, seta.Translation.Z);
                return;
            }
            var compositor = visual.Compositor;
            var curva = compositor.CreateCubicBezierEasingFunction(new Vector2(Ritmo.CurvaX1, Ritmo.CurvaY1), new Vector2(Ritmo.CurvaX2, Ritmo.CurvaY2));
            var anim = compositor.CreateScalarKeyFrameAnimation();
            anim.InsertKeyFrame(1f, x, curva);
            anim.Duration = TimeSpan.FromMilliseconds(Ritmo.Sobre);
            visual.StartAnimation("Translation.X", anim);
        }
        botao.PointerEntered += (_, _) => Deslocar(2.5f);
        botao.PointerExited += (_, _) => Deslocar(0f);
        botao.PointerCanceled += (_, _) => Deslocar(0f);
    }

    internal static void Faixa(FrameworkElement alvo) => Entrar(alvo, 0, Ritmo.DeslocamentoFaixa, Ritmo.Faixa);
    internal static void Aba(FrameworkElement alvo, int sentido) => Entrar(alvo, Math.Sign(sentido) * Ritmo.DeslocamentoAba, 0, Ritmo.Aba);
    internal static void Lateral(FrameworkElement alvo, bool esquerda = false) => Entrar(alvo, esquerda ? -Ritmo.DeslocamentoLateral : Ritmo.DeslocamentoLateral, 0, Ritmo.Lateral);
    internal static void Painel(FrameworkElement alvo) => Entrar(alvo, 0, Ritmo.DeslocamentoPainel, Ritmo.Painel);

    // O centro é local à janela. Nem o arraste nem o tamanho da página mudam o ponto de expansão.
    internal static void CentralizarZoom(FrameworkElement alvo) =>
        ElementCompositionPreview.GetElementVisual(alvo).CenterPoint = new Vector3(alvo.ActualSize / 2, 0);

    internal static void JanelaFlutuante(FrameworkElement janela, bool mostrar, bool animar = true)
    {
        var destino = mostrar ? Visibility.Visible : Visibility.Collapsed;
        if (janela.Visibility == destino) return;
        var visual = ElementCompositionPreview.GetElementVisual(janela);
        var c = visual.Compositor;
        var roteiros = RoteirosDe(c);
        CompositionAnimationGroup? efeito = null;
        if (animar && janela.XamlRoot is not null && Permitido)
        {
            CentralizarZoom(janela);
            efeito = c.CreateAnimationGroup();
            var duracao = TimeSpan.FromMilliseconds(mostrar ? Ritmo.Abrir : Ritmo.Fechar);
            var curva = mostrar ? roteiros.Curva : roteiros.Saida;
            var escala = c.CreateVector3KeyFrameAnimation();
            escala.Target = nameof(Visual.Scale);
            escala.Duration = duracao;
            var menor = mostrar
                ? new Vector3(Ritmo.EscalaFlutuanteAbrir, Ritmo.EscalaFlutuanteAbrir, 1)
                : new Vector3(Ritmo.EscalaFlutuanteFechar, Ritmo.EscalaFlutuanteFechar, 1);
            if (mostrar) escala.InsertKeyFrame(0, menor);
            else escala.InsertExpressionKeyFrame(0, "this.StartingValue");
            escala.InsertKeyFrame(1, mostrar ? Vector3.One : menor, curva);
            efeito.Add(escala);
            var opacidade = c.CreateScalarKeyFrameAnimation();
            opacidade.Target = nameof(Visual.Opacity);
            opacidade.Duration = mostrar ? TimeSpan.FromMilliseconds(Ritmo.Revelar) : duracao;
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
        if (mostrar && animar && janela.IsLoaded && Permitido)
            Deslocar(janela, 0, Ritmo.DeslocamentoFlutuante, Ritmo.Abrir, c, roteiros.Curva);
    }

    internal static void Suspenso(FrameworkElement alvo) => Entrar(alvo, 0, Ritmo.DeslocamentoSuspenso, Ritmo.Revelar);

    /// <summary>Troca o glifo com micro-pop em mola + transição suave de opacidade (ex.: copiar -> visto ✓).</summary>
    internal static void TrocarGlifo(FontIcon icone, string glifo)
    {
        if (icone.Glyph == glifo) return;
        icone.Glyph = glifo;
        if (!PodeEntrar(icone, Ritmo.Glifo)) return;
        try
        {
            var c = CompositionTarget.GetCompositorForCurrentThread();
            var roteiros = RoteirosDe(c);
            if (AceitaFachada(icone) && icone.ActualSize is { X: > 0, Y: > 0 } tamanho)
            {
                icone.CenterPoint = new Vector3(tamanho / 2f, 0);
                var mola = c.CreateSpringVector3Animation();
                mola.Target = nameof(UIElement.Scale);
                mola.InitialValue = new Vector3(Ritmo.EscalaGlifo, Ritmo.EscalaGlifo, 1f);
                mola.FinalValue = Vector3.One;
                mola.DampingRatio = Ritmo.AmortecimentoGlifo;
                mola.Period = TimeSpan.FromMilliseconds(Ritmo.PeriodoGlifo);
                icone.StartAnimation(mola);
            }
            var opacidade = icone.Opacity == 1 ? roteiros.OpacidadeGlifo : null;
            if (opacidade is null)
            {
                opacidade = c.CreateScalarKeyFrameAnimation();
                opacidade.Target = nameof(UIElement.Opacity);
                opacidade.InsertKeyFrame(0, .35f * (float)icone.Opacity);
                opacidade.InsertKeyFrame(1, (float)icone.Opacity, roteiros.Curva);
                opacidade.Duration = TimeSpan.FromMilliseconds(Ritmo.Glifo);
                if (icone.Opacity == 1) roteiros.OpacidadeGlifo = opacidade;
            }
            icone.StartAnimation(opacidade);
        }
        catch (Exception erro) when (ModeloIndisponivel(erro))
        {
            Debug.WriteLine(erro);
        }
    }

    /// <summary>Transição suave de troca de texto/dica no compositor (saída rápida + entrada deslizante).</summary>
    internal static void TrocarConteudo(FrameworkElement alvo, Action atualizar, Action? aoConcluir = null)
    {
        if (!alvo.IsLoaded || !Permitido)
        {
            atualizar();
            alvo.Opacity = 1;
            aoConcluir?.Invoke();
            return;
        }
        var c = CompositionTarget.GetCompositorForCurrentThread();
        var roteiros = RoteirosDe(c);
        var sair = c.CreateScalarKeyFrameAnimation();
        sair.Target = nameof(UIElement.Opacity);
        sair.InsertExpressionKeyFrame(0, "this.StartingValue");
        sair.InsertKeyFrame(1, 0f, roteiros.Saida);
        sair.Duration = TimeSpan.FromMilliseconds(Ritmo.Fechar);
        var loteSaida = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        alvo.StartAnimation(sair);
        loteSaida.End();
        loteSaida.Completed += (_, _) =>
        {
            if (!alvo.IsLoaded) { aoConcluir?.Invoke(); return; }
            atualizar();
            var entrar = c.CreateScalarKeyFrameAnimation();
            entrar.Target = nameof(UIElement.Opacity);
            entrar.InsertKeyFrame(0, 0f);
            entrar.InsertKeyFrame(1, 1f, roteiros.Curva);
            entrar.Duration = TimeSpan.FromMilliseconds(Ritmo.Abrir);
            var loteEntrada = c.CreateScopedBatch(CompositionBatchTypes.Animation);
            alvo.StartAnimation(entrar);
            Deslocar(alvo, 0, Ritmo.DeslocamentoFaixa, Ritmo.Abrir, c, roteiros.Curva);
            loteEntrada.End();
            loteEntrada.Completed += (_, _) =>
            {
                alvo.Opacity = 1;
                aoConcluir?.Invoke();
            };
        };
    }

    static readonly DependencyProperty FimDaEntradaProperty = DependencyProperty.RegisterAttached(
        "FimDaEntrada", typeof(long), typeof(Movimento), new PropertyMetadata(0L));

    // Só o conteúdo recém-apresentado ganha a transição de opacidade.
    // Painéis persistentes e suas sombras continuam apenas se deslocando.
    internal static void Revelar(FrameworkElement alvo, float x = 0, float y = 0, int ms = Ritmo.Revelar,
        float inicial = Ritmo.OpacidadeConteudo)
    {
        if (!PodeEntrar(alvo, ms)) return;
        var compositor = CompositionTarget.GetCompositorForCurrentThread();
        var roteiros = RoteirosDe(compositor);
        var curva = roteiros.Curva;
        if (x != 0 || y != 0) Deslocar(alvo, x, y, ms, compositor, curva);
        var comum = ms == Ritmo.Revelar && inicial == Ritmo.OpacidadeConteudo && alvo.Opacity == 1;
        if (comum && roteiros.OpacidadeConteudo is { } pronta)
        {
            alvo.StartAnimation(pronta);
            return;
        }
        var mostrar = compositor.CreateScalarKeyFrameAnimation();
        mostrar.Target = nameof(UIElement.Opacity);
        mostrar.InsertKeyFrame(0, inicial * (float)alvo.Opacity);
        mostrar.InsertKeyFrame(1, (float)alvo.Opacity, curva);
        mostrar.Duration = TimeSpan.FromMilliseconds(ms * Ritmo.DuracaoRelativaOpacidade);
        if (comum) roteiros.OpacidadeConteudo = mostrar;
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
        if (!AceitaFachada(alvo)) return;
        try
        {
            // A sombra já usa UIElement.Translation. Misturar essa propriedade com
            // SetIsTranslationEnabled no Visual faz os cliques atravessarem o painel.
            var posicao = alvo.Translation;
            // Os deslocamentos pequenos do menu, das abas e dos ícones são constantes.
            // Preserve a cota Z de sombras e não acumule medidas variáveis de painéis.
            var entradas = RoteirosDe(compositor).Entradas;
            var comum = posicao == Vector3.Zero && Math.Abs(x) <= 14 && Math.Abs(y) <= 14;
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
            if (comum && entradas.Count < 48) entradas[(x, y, ms)] = deslocamento;
            alvo.StartAnimation(deslocamento);
        }
        catch (Exception erro) when (ModeloIndisponivel(erro))
        {
            Debug.WriteLine(erro);
        }
    }
}
