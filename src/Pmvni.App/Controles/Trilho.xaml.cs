using System.Numerics;
using System.Diagnostics;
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
    readonly RectangleGeometry recorteDaLista = new();
    double abertura, origemDaTransicao, destinoDaTransicao;
    long inicioDaTransicao;
    Modulo? atual;

    public Trilho()
    {
        InitializeComponent();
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
        Unloaded += (_, _) =>
        {
            espera.Stop();
            EmPrevia = false;
            ConcluirTransicao(Expandido);
        };
        Rolagem.SizeChanged += (_, _) => AjustarBotoes();
        DestaqueDaSelecao.Clip = recorteDaSelecao;
        Raiz.LayoutUpdated += (_, _) => PosicionarDestaque(animar: false);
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
        Baloes.Fechar(this);
        var aberta = Expandido || EmPrevia;
        var destino = aberta ? 1 : 0;
        if (!IsLoaded || !Movimento.Permitido || abertura == destino)
        {
            ConcluirTransicao(aberta);
            return;
        }
        if (inicioDaTransicao != 0 && destinoDaTransicao == destino) return;
        // O espaço do HWND do correio só muda duas vezes: ao iniciar a abertura e ao terminar a saída.
        if (Vidro.Visibility != Visibility.Visible) DisporConteudo(true);
        origemDaTransicao = abertura;
        destinoDaTransicao = destino;
        inicioDaTransicao = Stopwatch.GetTimestamp();
        Lista.Clip = recorteDaLista;
        AplicarAbertura();
        CompositionTarget.Rendering -= AnimarBarra;
        CompositionTarget.Rendering += AnimarBarra;
    }

    void AnimarBarra(object? sender, object args)
    {
        var abrindo = destinoDaTransicao == 1;
        var duracao = (abrindo ? 255 : 175) * Math.Abs(destinoDaTransicao - origemDaTransicao);
        var t = Stopwatch.GetElapsedTime(inicioDaTransicao).TotalMilliseconds / duracao;
        if (t >= 1 || !Movimento.Permitido || !IsLoaded)
        {
            ConcluirTransicao(abrindo);
            return;
        }
        // Inverter o gesto parte do quadro atual, sem saltar para o outro extremo.
        var curva = abrindo ? 1 - Math.Pow(1 - t, 3) : t * t * (3 - 2 * t);
        abertura = origemDaTransicao + (destinoDaTransicao - origemDaTransicao) * curva;
        AplicarAbertura();
    }

    void AplicarAbertura()
    {
        // A lista expandida mede 212 e a coluna de glifos 36. O recorte mantém a seleção, os
        // fundos dos botões e os nomes dentro do vidro, sem esticar ícones ou texto.
        const double larguraLista = LarguraAberta - 24;
        var falta = (float)(1 - abertura);
        var deslocamento = (float)(larguraLista - Alternar.Width) * falta;
        Vidro.Width = larguraLista + 8 - deslocamento;
        Vidro.Opacity = abertura;
        recorteDaLista.Rect = new Rect(0, 0, larguraLista - deslocamento, Math.Max(0, Raiz.ActualHeight));
        Alternar.Translation = new Vector3(-deslocamento, -37 * falta, 0);
        var indice = 0;
        foreach (var i in itens.Values)
        {
            // No modo compacto o selo fica junto ao ícone, 12 unidades mais à direita em relação à borda.
            i.Selo.Translation = new Vector3(-deslocamento + 12 * falta, -5 * falta, 0);
            // A faixa disponível para o texto termina antes do contador ou do botão de fixar.
            var reservado = i.Selo.Visibility == Visibility.Visible ? 38 :
                i.Botao.Parent == Baixo ? 40 : 0;
            var inicio = (36 + i.Rotulo.DesiredSize.Width + reservado - Alternar.Width) / (larguraLista - Alternar.Width);
            Movimento.RotuloTrilho(i.Rotulo, indice++, abertura, inicio);
        }
    }

    void ConcluirTransicao(bool aberta)
    {
        CompositionTarget.Rendering -= AnimarBarra;
        inicioDaTransicao = 0;
        abertura = aberta ? 1 : 0;
        Lista.Clip = null;
        Alternar.Translation = Vector3.Zero;
        foreach (var i in itens.Values)
        {
            i.Selo.Translation = i.Rotulo.Translation = Vector3.Zero;
            i.Rotulo.Opacity = 1;
        }
        Vidro.Width = LarguraAberta - Vidro.Margin.Left - Vidro.Margin.Right;
        Vidro.Opacity = 1;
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
        i.SeloTexto.FontSize = aberta ? 8.8 : 8.5;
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
        FundoAlternar.BackgroundTransition = Movimento.Permitido ? transicaoDoFundo : null;
        FundoAlternar.Style = Estilo(Alternar.FocusState == FocusState.Keyboard ? "PmvniTrilhoFundoFocoStyle" :
            Alternar.IsPointerOver ? "PmvniTrilhoFundoSobreStyle" : "PmvniTrilhoFundoInativoStyle");
    }

    void AjustarBotoes()
    {
        if (Cima.Children.Count == 0 || Rolagem.ActualHeight <= 0) return;
        var alturaUtil = Rolagem.ActualHeight - (Cima.Children.Count - 1) * Cima.Spacing;
        // Manter as linhas no lugar durante a expansão evita trocar o módulo sob o ponteiro.
        var altura = Math.Clamp(Math.Floor((alturaUtil - 4) / Cima.Children.Count), 32, 36);
        foreach (var botao in Cima.Children.OfType<Button>())
            botao.Height = altura;
    }

    /// <summary>Quanto o trilho ainda rola (0 = todos os módulos cabem). Para o modo --captura.</summary>
    internal double SobraDeRolagem => Rolagem.ScrollableHeight;

    public event Action<Modulo>? ModuloEscolhido;

    /// <summary>Os módulos do trilho, na ordem dada (Ajustes vai para o pé).</summary>
    public IReadOnlyList<Modulo> Modulos => itens.Keys.ToList();

    /// <summary>O módulo marcado como ativo (fundo, barrinha e "Selecionado" para o Narrador), ou null antes do primeiro <see cref="Marcar"/>.</summary>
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
            icone.Height = icone.Width = 20;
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
            botao.Loaded += (_, _) => { if (atual == m) MostrarModuloAtivo(); };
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
        if (atual is { } a) Marcar(a);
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

    /// <summary>Marca o módulo ativo com o ícone preenchido e centralizado, indicador e estado para o Narrador.</summary>
    public void Marcar(Modulo ativo)
    {
        Baloes.Fechar(this);
        var animar = atual is not null && atual != ativo && IsLoaded && Movimento.Permitido;
        atual = ativo;
        foreach (var (m, i) in itens)
        {
            var sim = m == ativo;
            i.Icone.Style = Estilo(sim ? "PmvniTrilhoGlifoAtivoStyle" : "PmvniGlifoModuloInativoStyle");
            i.Rotulo.Style = Estilo(sim ? "PmvniTrilhoRotuloAtivoStyle" : "PmvniTrilhoRotuloStyle");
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

        var altura = fim - topo;
        var translacao = new Vector3((float)posicao.X, (float)topo, 0);
        var visivel = DestaqueDaSelecao.Visibility == Visibility.Visible;
        if (DestaqueDaSelecao.Width != botao.ActualWidth || DestaqueDaSelecao.Height != altura)
        {
            DestaqueDaSelecao.Width = botao.ActualWidth;
            DestaqueDaSelecao.Height = altura;
            recorteDaSelecao.Rect = new Rect(0, 0, botao.ActualWidth, altura);
        }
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
        var chave = pressionados.Contains(m) ? "PmvniTrilhoFundoPressionadoStyle"
            : i.Botao.FocusState == FocusState.Keyboard ? "PmvniTrilhoFundoFocoStyle"
            : m != atual && sob.Contains(m) ? "PmvniTrilhoFundoSobreStyle" : "PmvniTrilhoFundoInativoStyle";
        var estilo = Estilo(chave);
        if (i.Fundo.Style == estilo) return;
        i.Fundo.BackgroundTransition = Movimento.Permitido ? transicaoDoFundo : null;
        i.Fundo.Style = estilo;
    }
}
