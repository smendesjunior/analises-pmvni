using System.Numerics;
using System.Diagnostics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>Trilho de módulos com glifos e indicador de seleção. A janela troca a página ao receber
/// <see cref="ModuloEscolhido"/> e chama <see cref="Marcar"/> para atualizar o destaque.</summary>
public sealed partial class Trilho : UserControl
{
    const double LarguraCompacta = 52, LarguraAberta = 236;
    readonly DispatcherTimer espera = new() { Interval = TimeSpan.FromMilliseconds(260) };
    sealed record Item(Button Botao, Border Fundo, TextBlock Rotulo, IconeDeModulo Icone,
        Border Selo, TextBlock SeloTexto);

    readonly Dictionary<Modulo, Item> itens = new();
    readonly HashSet<Modulo> sob = new();
    readonly HashSet<Modulo> pressionados = new();
    /// <summary>Os selos de pendentes pedidos (sobrevivem a um novo <see cref="Montar"/>).</summary>
    readonly Dictionary<Modulo, (int Quantidade, string? Descricao)> selos = new();
    readonly Vector3Transition transicaoDaSelecao = new() { Duration = IconeDeModulo.DuracaoDaTransicao };
    readonly BrushTransition transicaoDoFundo = new() { Duration = TimeSpan.FromMilliseconds(85) };
    readonly RectangleGeometry recorteDaSelecao = new();
    InsetClip? recorteDaLista;
    CompositionScopedBatch? lote;
    readonly List<(UIElement Alvo, ICompositionAnimationBase Efeito)> efeitosDaBarra = new(24);
    readonly TransicaoDoTrilho transicao = new();
    readonly double limiteRaio;
    Modulo? atual;

    public Trilho()
    {
        InitializeComponent();
        limiteRaio = ((CornerRadius)Application.Current.Resources["PmvniRaioItemTrilho"]).TopLeft;
        Alternar.SizeChanged += (_, e) => AjustarArcos(Alternar, FundoAlternar, e.NewSize);
        Vidro.Width = LarguraAberta - Vidro.Margin.Left - Vidro.Margin.Right;
        AtualizarAlternador();
        Alternar.GotFocus += (_, _) => PintarAlternador();
        Alternar.LostFocus += (_, _) => PintarAlternador();
        Alternar.PointerEntered += (_, _) => PintarAlternador();
        Alternar.PointerExited += (_, _) => PintarAlternador();
        Alternar.Click += (_, _) => Expandido = !Expandido;
        // O ponteiro pode atravessar a barra a caminho da página. Só abra depois de uma breve pausa.
        Raiz.PointerEntered += (_, e) => AguardarPrevia(e);
        espera.Tick += (_, _) =>
        {
            // Não mover o botão de fixar para longe de quem se prepara para clicar nele.
            espera.Stop();
            if (!Alternar.IsPointerOver) AbrirPrevia();
        };
        Raiz.PointerExited += (_, _) => FecharPrevia();
        Raiz.PointerCanceled += (_, _) => FecharPrevia();
        Raiz.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => espera.Stop()), true);
        var preferencias = new Windows.UI.ViewManagement.UISettings();
        var fila = DispatcherQueue;
        void AoMudarMovimento(Windows.UI.ViewManagement.UISettings sender, object args) =>
            fila.TryEnqueue(() =>
            {
                if (IsLoaded && transicao.EmCurso && !Movimento.Permitido)
                    ConcluirTransicao(Expandido || EmPrevia);
            });
        Loaded += (_, _) =>
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return;
            preferencias.AnimationsEnabledChanged -= AoMudarMovimento;
            preferencias.AnimationsEnabledChanged += AoMudarMovimento;
        };
        Unloaded += (_, _) =>
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
                preferencias.AnimationsEnabledChanged -= AoMudarMovimento;
            espera.Stop();
            EmPrevia = false;
            ConcluirTransicao(Expandido);
        };
        Rolagem.SizeChanged += (_, _) =>
        {
            AjustarBotoes();
            AgendarDestaque();
        };
        DestaqueDaSelecao.Clip = recorteDaSelecao;
        // Alterações no documento ou nas listas não movem o trilho. Recalcular só
        // quando o espaço ocupado por um de seus grupos ou botões tiver mudado.
        CamadaDaSelecao.SizeChanged += (_, _) => AgendarDestaque();
        Cima.SizeChanged += (_, _) => AgendarDestaque();
        Baixo.SizeChanged += (_, _) => AgendarDestaque();
        Rolagem.ViewChanged += (_, _) =>
        {
            Baloes.FecharAoRolar(Rolagem);
            PosicionarDestaque(animar: false);
        };
    }

    public event Action<bool>? ExpansaoAlterada;

    void AguardarPrevia(PointerRoutedEventArgs e)
    {
        if (!Autoteste.Ativo && !Expandido && !EmPrevia && !espera.IsEnabled &&
            e.Pointer.PointerDeviceType != PointerDeviceType.Touch && !e.Pointer.IsInContact)
            espera.Start();
    }

    // Só a posição fixada reserva largura e é gravada nos ajustes.
    internal double LarguraReservada => Expandido ? LarguraAberta : LarguraCompacta;
    internal bool EmPrevia { get; private set; }

    public bool Expandido
    {
        get;
        set
        {
            if (field == value) return;
            espera.Stop();
            field = value;
            EmPrevia = false;
            AtualizarApresentacao();
            AtualizarAlternador();
            ExpansaoAlterada?.Invoke(value);
        }
    }

    internal void AbrirPrevia()
    {
        espera.Stop();
        if (!IsLoaded || Expandido || EmPrevia) return;
        EmPrevia = true;
        AtualizarApresentacao();
    }

    internal bool FecharPrevia()
    {
        espera.Stop();
        if (!EmPrevia) return false;
        EmPrevia = false;
        AtualizarApresentacao();
        return true;
    }

    void AtualizarApresentacao()
    {
        // A prévia abre antes da dica. Preserve a espera do ícone sob o ponteiro,
        // pois a expansão só acrescenta o rótulo à direita do mesmo botão.
        if (!EmPrevia) Baloes.Fechar(this);
        var aberta = Expandido || EmPrevia;
        if (transicao.EmCurso && transicao.Abrindo == aberta && Movimento.Permitido) return;
        // Uma inversão começa na posição atual, mesmo durante uma troca de módulo.
        if (lote != null) transicao.Avancar(Stopwatch.GetTimestamp());
        DesvincularLote();
        transicao.Iniciar(aberta);
        if (!IsLoaded || !Movimento.Permitido || !transicao.EmCurso)
        {
            ConcluirTransicao(aberta);
            return;
        }
        if (Vidro.Visibility != Visibility.Visible) DisporConteudo(true);
        // Aguarde a primeira medida dos nomes. Não há manipulador por quadro.
        CompositionTarget.Rendering -= AnimarBarra;
        CompositionTarget.Rendering += AnimarBarra;
    }

    void AnimarBarra(object? sender, object args)
    {
        CompositionTarget.Rendering -= AnimarBarra;
        transicao.Avancar(Stopwatch.GetTimestamp());
        if (!transicao.EmCurso || !Movimento.Permitido || !IsLoaded)
        {
            ConcluirTransicao(Expandido || EmPrevia);
            return;
        }
        var visual = ElementCompositionPreview.GetElementVisual(Lista);
        var c = visual.Compositor;
        var tempo = TimeSpan.FromMilliseconds(Math.Max(1, transicao.Duracao));
        var curva = c.CreateCubicBezierEasingFunction(new(1f / 3, 0), new(2f / 3, 1));
        var de = (float)transicao.Abertura;
        var ate = transicao.Abrindo ? 1f : 0f;
        var curso = (float)(LarguraAberta - 24 - Alternar.Width);
        var folga = Cima.Margin;
        recorteDaLista ??= c.CreateInsetClip(-(float)folga.Left, -(float)folga.Top, 0, -(float)folga.Bottom);
        visual.Clip = recorteDaLista;
        // Na inversão, os novos efeitos substituem os anteriores na mesma entrega
        // ao compositor. Não restaure o estado final entre os dois gestos.
        efeitosDaBarra.Clear();
        var grupo = lote = c.CreateScopedBatch(CompositionBatchTypes.Animation);
        grupo.Completed += AoConcluirLote;
        void Animar(UIElement alvo, ICompositionAnimationBase efeito)
        {
            alvo.StartAnimation(efeito);
            efeitosDaBarra.Add((alvo, efeito));
        }
        // A borda, a sombra, os contadores e o recorte têm o mesmo relógio.
        // A thread de interface fica livre para criar a página de destino.
        var borda = c.CreateScalarKeyFrameAnimation();
        borda.Duration = tempo;
        borda.InsertKeyFrame(0, curso * (1 - de) - (float)folga.Right);
        borda.InsertKeyFrame(1, curso * (1 - ate) - (float)folga.Right, curva);
        recorteDaLista.StartAnimation(nameof(InsetClip.RightInset), borda);
        var opacidade = c.CreateScalarKeyFrameAnimation();
        opacidade.Duration = tempo;
        opacidade.Target = nameof(Opacity);
        opacidade.InsertKeyFrame(0, de);
        opacidade.InsertKeyFrame(1, ate, curva);
        Animar(Vidro, opacidade);
        Vector3KeyFrameAnimation Deslocar(string propriedade, Vector3 baseAberta, Vector3 delta)
        {
            var animacao = c.CreateVector3KeyFrameAnimation();
            animacao.Target = propriedade;
            animacao.Duration = tempo;
            animacao.InsertKeyFrame(0, baseAberta + delta * (1 - de));
            animacao.InsertKeyFrame(1, baseAberta + delta * (1 - ate), curva);
            return animacao;
        }
        Animar(Vidro, Deslocar(nameof(Scale), Vector3.One, new(-curso / (float)Vidro.Width, 0, 0)));
        Animar(Alternar, Deslocar(nameof(Translation), Vector3.Zero, new(-curso, -37, 0)));
        var selo = Deslocar(nameof(Translation), Vector3.Zero, new(-curso + 12, -5, 0));
        var indice = 0;
        foreach (var i in itens.Values)
        {
            var temSelo = i.Selo.Visibility == Visibility.Visible;
            if (temSelo) Animar(i.Selo, selo);
            var reservado = temSelo ? 38 : i.Botao.Parent == Baixo ? 40 : 0;
            var minimo = (36 + i.Rotulo.DesiredSize.Width + reservado - Alternar.Width) / curso;
            var nome = c.CreateScalarKeyFrameAnimation();
            nome.Target = nameof(Opacity);
            nome.Duration = tempo;
            // Só o nome aparece gradualmente. A coluna dos glifos fica imóvel.
            for (int k = 0; k <= 12; k++)
            {
                var t = k / 12f;
                nome.InsertKeyFrame(t, (float)TransicaoDoTrilho.ProgressoRotulo(indice, transicao.Amostra(t), minimo));
            }
            Animar(i.Rotulo, nome);
            indice++;
        }
        grupo.End();
    }

    void DesvincularLote()
    {
        if (lote is not { } anterior) return;
        lote = null;
        anterior.Completed -= AoConcluirLote;
    }

    void AoConcluirLote(object? sender, CompositionBatchCompletedEventArgs args)
    {
        // Um evento já na fila pode chegar depois da inversão ou do descarregamento.
        if (lote is null || !ReferenceEquals(sender, lote)) return;
        efeitosDaBarra.Clear();
        ConcluirTransicao(Expandido || EmPrevia);
    }

    void ConcluirTransicao(bool aberta)
    {
        CompositionTarget.Rendering -= AnimarBarra;
        DesvincularLote();
        // Só há efeitos aqui quando a janela sai da árvore ou o usuário
        // desliga as animações durante o gesto.
        foreach (var (alvo, efeito) in efeitosDaBarra) alvo.StopAnimation(efeito);
        efeitosDaBarra.Clear();
        transicao.Concluir(aberta);
        if (recorteDaLista != null)
        {
            recorteDaLista.StopAnimation(nameof(InsetClip.RightInset));
            ElementCompositionPreview.GetElementVisual(Lista).Clip = null;
        }
        Alternar.Translation = Vector3.Zero;
        foreach (var i in itens.Values)
        {
            i.Selo.Translation = Vector3.Zero;
            i.Rotulo.Opacity = 1;
        }
        Vidro.Scale = Vector3.One;
        Vidro.Opacity = aberta ? 1 : 0;
        // A abertura já mediu todos os rótulos antes do primeiro quadro.
        // A abertura imediata (movimento reduzido) ainda precisa dispor a lista.
        if (!aberta || Vidro.Visibility != Visibility.Visible || Raiz.Width != LarguraAberta)
            DisporConteudo(aberta);
    }

    void DisporConteudo(bool aberta)
    {
        Raiz.Width = aberta ? LarguraAberta : LarguraCompacta;
        Vidro.Visibility = aberta ? Visibility.Visible : Visibility.Collapsed;
        var margem = Vidro.Margin.Left + 4;
        Lista.Margin = new Thickness(margem, margem, aberta ? margem : 4, margem);
        Grid.SetRow(Alternar, aberta ? 1 : 0);
        Grid.SetColumn(Alternar, aberta ? 1 : 0);
        Alternar.Margin = aberta ? new Thickness(4, 0, 0, 0) : default;
        foreach (var i in itens.Values) AjustarConteudo(i);
    }

    void AjustarConteudo(Item i)
    {
        var aberta = Expandido || EmPrevia;
        i.Rotulo.Visibility = aberta ? Visibility.Visible : Visibility.Collapsed;
        // Aberto, o selo termina a linha. Recolhido, ocupa o canto do ícone.
        Grid.SetColumn(i.Selo, aberta ? 2 : 0);
        i.Selo.HorizontalAlignment = HorizontalAlignment.Right;
        i.Selo.VerticalAlignment = aberta ? VerticalAlignment.Center : VerticalAlignment.Top;
        i.Selo.Margin = aberta ? new Thickness(6, 0, 12, 0) : new Thickness(0, -4, 0, 0);
        var circulo = (Border)i.Selo.Child;
        circulo.Height = circulo.Width = aberta ? 17.6 : 16;
        i.SeloTexto.FontSize = aberta ? Tipografia.SeloAberto : Tipografia.SeloFechado;
    }

    void AtualizarAlternador()
    {
        IndicadorFixado.Visibility = Expandido ? Visibility.Visible : Visibility.Collapsed;
        var nome = Expandido ? "Desafixar barra lateral" : "Fixar barra lateral";
        AutomationProperties.SetName(Alternar, nome);
        Dicas.Aplicar(Alternar, nome, Expandido
            ? "Recolhe a barra e mostra os nomes ao passar o ponteiro."
            : "Mantém os nomes dos módulos à vista ao lado da página.");
    }

    void PintarAlternador()
    {
        FundoAlternar.BackgroundTransition = Movimento.Permitido && ActualTheme != ElementTheme.Dark ? transicaoDoFundo : null;
        FundoAlternar.Style = Estilo(Alternar.FocusState == FocusState.Keyboard ? "PmvniTrilhoFundoFocoStyle" :
            Alternar.IsPointerOver ? "PmvniTrilhoFundoSobreStyle" : "PmvniTrilhoFundoInativoStyle");
    }

    void AjustarBotoes()
    {
        if (Cima.Children.Count == 0 || Rolagem.ActualHeight <= 0) return;
        var alturaUtil = Rolagem.ActualHeight - Cima.Margin.Top - Cima.Margin.Bottom -
            (Cima.Children.Count - 1) * Cima.Spacing;
        // Manter as linhas no lugar durante a expansão evita trocar o módulo sob o ponteiro.
        var altura = Math.Clamp(Math.Floor((alturaUtil - 4) / Cima.Children.Count), 32, 36);
        foreach (var botao in Cima.Children.OfType<Button>())
            botao.Height = altura;
    }

    // O WinUI limita cada eixo em separado. A medida final inclui a compactação
    // da lista e o arredondamento de pixels da escala do monitor.
    void AjustarArcos(Button botao, Border fundo, Size tamanho)
    {
        if (tamanho.Width <= 0 || tamanho.Height <= 0) return;
        var raio = MedidasDaPilula.Raio(tamanho.Width, tamanho.Height, limiteRaio);
        botao.CornerRadius = fundo.CornerRadius = new CornerRadius(raio);

        // As duas margens partem da raiz. A diferença já inclui a borda do vidro.
        var arcos = Vidro.CornerRadius;
        if (Cima.Children.FirstOrDefault() == botao)
        {
            var topo = GeometriaDoMotor.RaioExterno(raio, Lista.Margin.Top - Vidro.Margin.Top, 0);
            Vidro.CornerRadius = new(topo, topo, arcos.BottomRight, arcos.BottomLeft);
        }
        else if (botao == Alternar || botao.Parent == Baixo)
        {
            var pe = GeometriaDoMotor.RaioExterno(raio, Lista.Margin.Bottom - Vidro.Margin.Bottom, 0);
            Vidro.CornerRadius = botao == Alternar
                ? new(arcos.TopLeft, arcos.TopRight, pe, arcos.BottomLeft)
                : new(arcos.TopLeft, arcos.TopRight, arcos.BottomRight, pe);
        }
    }

    /// <summary>Quanto o trilho ainda rola (0 = todos os módulos cabem). Para o modo --captura.</summary>
    internal double SobraDeRolagem => Rolagem.ScrollableHeight;

    public event Action<Modulo>? ModuloEscolhido;

    /// <summary>Os módulos do trilho, na ordem dada (Ajustes vai para o pé).</summary>
    public IReadOnlyList<Modulo> Modulos => itens.Keys.ToList();

    /// <summary>O módulo marcado como ativo (fundo, glifo preenchido e "Selecionado" para o Narrador), ou null antes do primeiro <see cref="Marcar"/>.</summary>
    public Modulo? Ativo => atual;

    /// <summary>O botão do módulo (o roteiro foca e navega com as setas).</summary>
    internal Button? Botao(Modulo m) => itens.TryGetValue(m, out var i) ? i.Botao : null;

    static Style Estilo(string chave) => (Style)Application.Current.Resources[chave];

    public void Montar(IReadOnlyList<Modulo> modulos)
    {
        Baloes.Fechar(this);
        DestaqueDaSelecao.Visibility = Visibility.Collapsed;
        Cima.Children.Clear();
        Baixo.Children.Clear();
        itens.Clear();
        sob.Clear();
        pressionados.Clear();
        foreach (var m in modulos)
        {
            var icone = new IconeDeModulo { Modulo = m };
            icone.Height = icone.Width = m == Modulo.Gemini ? 26 : 20;
            if (m == Modulo.Gemini) Movimento.MarcaGemini(icone);
            var rotulo = new TextBlock { Text = Pmvni.App.Modulos.Rotulo(m), Style = Estilo("PmvniTrilhoRotuloStyle"), Margin = new Thickness(4, 0, 0, 0) };
            var conteudo = new Grid
            {
                VerticalAlignment = VerticalAlignment.Center,
                ColumnDefinitions = { new() { Width = new GridLength(36) }, new(), new() { Width = GridLength.Auto } },
                Children = { icone, rotulo },
            };
            Grid.SetColumn(rotulo, 1);
            var seloTexto = new TextBlock { Style = (Style)Resources["PmvniSeloTextoStyle"] };
            var seloFundo = new Border { Style = (Style)Resources["PmvniSeloFundoStyle"], Child = seloTexto };
            var selo = new Border
            {
                Style = (Style)Resources["PmvniSeloContornoStyle"], Child = seloFundo,
            };
            AutomationProperties.SetAccessibilityView(selo, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            Canvas.SetZIndex(selo, 1);
            conteudo.Children.Add(selo);
            // O selo de não lidas fica acima da curva no modo compacto.
            var fundo = new Border { Style = Estilo("PmvniTrilhoFundoInativoStyle"), IsHitTestVisible = false };
            var botao = new Button
            {
                Content = new Grid { Children = { fundo, conteudo } },
                Style = Estilo("PmvniTrilhoItemStyle"),
                Tag = m,
                AccessKey = Pmvni.App.Modulos.Numero(m).ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            AutomationProperties.SetName(botao, Pmvni.App.Modulos.Rotulo(m));
            if (Pmvni.App.Modulos.TemAtalho(m))
                AutomationProperties.SetAcceleratorKey(botao, "Ctrl+" + Pmvni.App.Modulos.Numero(m));
            Dicas.AplicarComando(botao, Pmvni.App.Modulos.Comando(m), Pmvni.App.Modulos.Rotulo(m), m);
            botao.SizeChanged += (_, e) =>
            {
                AjustarArcos(botao, fundo, e.NewSize);
                AgendarDestaque();
            };
            botao.Loaded += (_, _) =>
            {
                if (atual != m) return;
                MostrarModuloAtivo();
                AgendarDestaque();
            };
            botao.Click += (_, _) =>
            {
                FecharPrevia();
                ModuloEscolhido?.Invoke(m);
            };
            botao.GotFocus += (_, _) => Pintar(m);
            botao.LostFocus += (_, _) => Pintar(m);
            botao.PointerEntered += (_, e) => { AguardarPrevia(e); sob.Add(m); Pintar(m); };
            botao.PointerExited += (_, _) => { sob.Remove(m); pressionados.Remove(m); Pintar(m); };
            botao.PointerCaptureLost += (_, _) => { pressionados.Remove(m); Pintar(m); };
            // O Button marca PointerPressed/Released como tratados: o trilho os ouve mesmo assim (handledEventsToo).
            botao.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => { pressionados.Add(m); Pintar(m); }), true);
            botao.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => { pressionados.Remove(m); Pintar(m); }), true);
            (Pmvni.App.Modulos.Embaixo(m) ? Baixo : Cima).Children.Add(botao);
            itens[m] = new Item(botao, fundo, rotulo, icone, selo, seloTexto);
            AjustarConteudo(itens[m]);
            PintarSelo(m);
        }
        AjustarBotoes();
        if (atual is { } a) Marcar(a, reconstruido: true);
    }

    /// <summary>Selo de pendentes ao lado do ícone do módulo: círculo vermelho com a quantidade ("99+" acima de 99). Zero ou
    /// desconhecido (null) esconde o selo. A <paramref name="descricao"/> ("3 não lidas") entra no nome lido pelo Narrador.</summary>
    public void DefinirSelo(Modulo m, int? quantidade, string? descricao)
    {
        (int, string?)? novo = quantidade is > 0 ? (quantidade.Value, descricao) : null;
        (int, string?)? atualDoSelo = selos.TryGetValue(m, out var antes) ? antes : null;
        if (novo == atualDoSelo) return;
        if (novo is { } n) selos[m] = n; else selos.Remove(m);
        PintarSelo(m);
    }

    internal bool SeloComEspaco(Modulo m) => itens.TryGetValue(m, out var i)
        && i.SeloTexto.ActualWidth > 0 && i.SeloTexto.ActualHeight > 0 && !i.SeloTexto.IsTextTrimmed
        && i.Selo.ActualWidth >= i.SeloTexto.ActualWidth && i.Selo.ActualHeight >= i.SeloTexto.ActualHeight;

    /// <summary>O que o selo do módulo mostra agora (null = escondido). Para o modo --captura e os roteiros.</summary>
    internal string? TextoDoSelo(Modulo m) => itens.TryGetValue(m, out var i) && i.Selo.Visibility == Visibility.Visible ? i.SeloTexto.Text : null;

    void PintarSelo(Modulo m)
    {
        if (!itens.TryGetValue(m, out var i)) return;
        (int Quantidade, string? Descricao)? s = selos.TryGetValue(m, out var v) ? v : null;
        var texto = SeloDePendentes.Texto(s?.Quantidade);
        i.SeloTexto.Text = texto ?? "";
        i.Selo.Visibility = texto is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(i.Botao, SeloDePendentes.NomeAcessivel(Pmvni.App.Modulos.Rotulo(m), s?.Quantidade, s?.Descricao));
    }

    /// <summary>Marca o módulo ativo com o ícone preenchido e centralizado, fundo móvel e estado para o Narrador.</summary>
    public void Marcar(Modulo ativo) => Marcar(ativo, reconstruido: false);

    void Marcar(Modulo ativo, bool reconstruido)
    {
        Baloes.Fechar(this);
        var anterior = atual;
        var animar = anterior is not null && anterior != ativo && IsLoaded && Movimento.Permitido;
        atual = ativo;
        FundoDaSelecao.Style = Estilo(ativo == Modulo.Gemini ? "PmvniTrilhoGeminiAtivoStyle" : "PmvniTrilhoFundoAtivoStyle");
        foreach (var (m, i) in itens)
        {
            if (!reconstruido && anterior != null && m != anterior && m != ativo) continue;
            var sim = m == ativo;
            i.Icone.Style = Estilo(sim ? "PmvniTrilhoGlifoAtivoStyle" : "PmvniGlifoModuloInativoStyle");
            i.Rotulo.Style = Estilo(!sim ? "PmvniTrilhoRotuloStyle"
                : m == Modulo.Gemini ? "PmvniTrilhoRotuloGeminiStyle" : "PmvniTrilhoRotuloAtivoStyle");
            i.Icone.MostrarPreenchido(sim, animar);
            AutomationProperties.SetItemStatus(i.Botao, sim ? "Selecionado" : "");
            Pintar(m);
        }
        MostrarModuloAtivo();
        PosicionarDestaque(animar);
    }

    // A busca, o histórico e os atalhos podem selecionar um botão fora da área rolada.
    void MostrarModuloAtivo()
    {
        if (atual is { } ativo && !Pmvni.App.Modulos.Embaixo(ativo) && Botao(ativo) is { IsLoaded: true } botao)
            botao.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
    }

    bool destaquePendente;

    void AgendarDestaque()
    {
        if (destaquePendente) return;
        destaquePendente = DispatcherQueue.TryEnqueue(() =>
        {
            destaquePendente = false;
            if (IsLoaded) PosicionarDestaque(animar: false);
        });
    }

    void PosicionarDestaque(bool animar)
    {
        if (atual is not { } modulo || !itens.TryGetValue(modulo, out var item) || !item.Botao.IsLoaded || CamadaDaSelecao.ActualHeight <= 0)
            return;

        var botao = item.Botao;
        var posicao = botao.TransformToVisual(CamadaDaSelecao).TransformPoint(default);
        FrameworkElement area = Pmvni.App.Modulos.Embaixo(modulo) ? Baixo : Rolagem;
        var inicioDaArea = area.TransformToVisual(CamadaDaSelecao).TransformPoint(default).Y;
        var topo = Math.Max(posicao.Y, inicioDaArea);
        var fim = Math.Min(posicao.Y + botao.ActualHeight, inicioDaArea + area.ActualHeight);
        if (fim <= topo || botao.ActualWidth <= 0)
        {
            DestaqueDaSelecao.Visibility = Visibility.Collapsed;
            return;
        }

        // Ao rolar, só a janela de recorte diminui. Redimensionar o próprio
        // destaque achataria os arcos do item que cruza uma das bordas.
        var translacao = new Vector3((float)posicao.X, (float)posicao.Y, 0);
        var recorte = new Rect(0, topo - posicao.Y, botao.ActualWidth, fim - topo);
        var visivel = DestaqueDaSelecao.Visibility == Visibility.Visible;
        if (FundoDaSelecao.CornerRadius.TopLeft != botao.CornerRadius.TopLeft)
            FundoDaSelecao.CornerRadius = botao.CornerRadius;
        if (DestaqueDaSelecao.Width != botao.ActualWidth || DestaqueDaSelecao.Height != botao.ActualHeight)
        {
            DestaqueDaSelecao.Width = botao.ActualWidth;
            DestaqueDaSelecao.Height = botao.ActualHeight;
        }
        if (recorteDaSelecao.Rect != recorte) recorteDaSelecao.Rect = recorte;
        if (DestaqueDaSelecao.Translation != translacao)
        {
            DestaqueDaSelecao.TranslationTransition = animar && visivel ? transicaoDaSelecao : null;
            DestaqueDaSelecao.Translation = translacao;
        }
        DestaqueDaSelecao.Visibility = Visibility.Visible;
    }

    void Pintar(Modulo m)
    {
        if (!itens.TryGetValue(m, out var i)) return;
        var foco = i.Botao.FocusState == FocusState.Keyboard;
        var sobre = m != atual && sob.Contains(m);
        var chave = m switch
        {
            Modulo.Gemini when pressionados.Contains(m) => "PmvniTrilhoGeminiPressionadoStyle",
            Modulo.Gemini when foco || sob.Contains(m) => "PmvniTrilhoGeminiSobreStyle",
            Modulo.Gemini when m != atual => "PmvniTrilhoGeminiStyle",
            _ when pressionados.Contains(m) => "PmvniTrilhoFundoPressionadoStyle",
            // A seleção móvel é externa ao botão. Repita a cor no fundo que cresce junto com o ícone.
            _ when m == atual && sob.Contains(m) => "PmvniTrilhoFundoSelecionadoSobreStyle",
            _ when foco => "PmvniTrilhoFundoFocoStyle",
            _ when sobre => "PmvniTrilhoFundoSobreStyle",
            _ => "PmvniTrilhoFundoInativoStyle",
        };
        var estilo = Estilo(chave);
        if (i.Fundo.Style == estilo) return;
        i.Fundo.BackgroundTransition = Movimento.Permitido && ActualTheme != ElementTheme.Dark ? transicaoDoFundo : null;
        i.Fundo.Style = estilo;
    }
}
