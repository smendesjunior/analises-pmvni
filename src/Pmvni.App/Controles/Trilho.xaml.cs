using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>Trilho de módulos com glifos e indicador de seleção. A janela troca a página ao receber
/// <see cref="ModuloEscolhido"/> e chama <see cref="Marcar"/> para atualizar o destaque.</summary>
public sealed partial class Trilho : UserControl
{
    const int EspacoIconeRotulo = 3;
    sealed record Item(Button Botao, Border Fundo, TextBlock Rotulo, IconeDeModulo Icone,
        Grid FaixaIcone, Border Selo, TextBlock SeloTexto);

    readonly Dictionary<Modulo, Item> itens = new();
    readonly HashSet<Modulo> sob = new();
    readonly HashSet<Modulo> pressionados = new();
    /// <summary>Os selos de pendentes pedidos (sobrevivem a um novo <see cref="Montar"/>).</summary>
    readonly Dictionary<Modulo, (int Quantidade, string? Descricao)> selos = new();
    readonly Vector3Transition transicaoDaSelecao = new() { Duration = IconeDeModulo.DuracaoDaTransicao };
    readonly BrushTransition transicaoDoFundo = new() { Duration = TimeSpan.FromMilliseconds(85) };
    readonly RectangleGeometry recorteDaSelecao = new();
    Modulo? atual;

    public Trilho()
    {
        InitializeComponent();
        Movimento.SetPressao(Alternar, true);
        AtualizarAlternador();
        Alternar.GotFocus += (_, _) =>
        {
            if (Alternar.FocusState == FocusState.Keyboard) FundoAlternar.Style = Estilo("PmvniTrilhoFundoFocoStyle");
        };
        Alternar.LostFocus += (_, _) => FundoAlternar.Style = null;
        Alternar.Click += (_, _) =>
        {
            Expandido = !Expandido;
            ExpansaoAlterada?.Invoke(Expandido);
        };
        Raiz.SizeChanged += (_, _) => AjustarBotoes();
        DestaqueDaSelecao.Clip = recorteDaSelecao;
        Raiz.LayoutUpdated += (_, _) => PosicionarDestaque(animar: false);
        Rolagem.ViewChanged += (_, _) =>
        {
            Baloes.FecharAoRolar(Rolagem);
            PosicionarDestaque(animar: false);
        };
    }

    public event Action<bool>? ExpansaoAlterada;

    public bool Expandido
    {
        get;
        set
        {
            if (field == value) return;
            Baloes.Fechar(this);
            field = value;
            Raiz.Width = value ? 104 : 52;
            AtualizarAlternador();
            foreach (var (m, i) in itens)
            {
                MoverIcone(i.FaixaIcone, 0, animar: false);
                AjustarConteudo(i, m == atual);
            }
            AjustarBotoes();
            MostrarModuloAtivo();
            // Uma única mudança de largura. As duas pilhas entram juntas, sem animar a medida de cada linha.
            Movimento.Trilho(Cima, value);
            Movimento.Trilho(Baixo, value);
        }
    }

    void AjustarConteudo(Item i, bool sim)
    {
        i.Rotulo.Visibility = Expandido && !sim ? Visibility.Visible : Visibility.Collapsed;
        var tamanho = Expandido ? 26 : 20;
        i.Icone.Height = i.Icone.Width = i.FaixaIcone.Height = tamanho;
        i.FaixaIcone.ColumnDefinitions[1].Width = new GridLength(tamanho);
        // No trilho estreito, o selo ocupa o canto sem disputar a largura da coluna do glifo.
        Grid.SetColumn(i.Selo, Expandido ? 2 : 0);
        Grid.SetColumnSpan(i.Selo, Expandido ? 1 : 3);
        i.Selo.HorizontalAlignment = Expandido ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        i.Selo.VerticalAlignment = Expandido ? VerticalAlignment.Center : VerticalAlignment.Top;
        i.Selo.Margin = Expandido ? new Thickness(2, 0, 0, 0) : new Thickness(0, -5, 0, 0);
        var circulo = (Border)i.Selo.Child;
        circulo.Height = circulo.Width = Expandido ? 17.6 : 16;
        i.SeloTexto.FontSize = Expandido ? 8.8 : 8.5;
    }

    void AtualizarAlternador()
    {
        var nome = Expandido ? "Recolher barra lateral" : "Expandir barra lateral";
        AutomationProperties.SetName(Alternar, nome);
        Dicas.Aplicar(Alternar, nome, Expandido
            ? "Mostra só os ícones e libera espaço para o trabalho."
            : "Mostra os nomes das ferramentas abaixo dos ícones.");
    }

    void AjustarBotoes()
    {
        if (itens.Count == 0 || Raiz.ActualHeight <= 0) return;

        var espacos = Math.Max(0, Cima.Children.Count - 1) * Cima.Spacing
            + Math.Max(0, Baixo.Children.Count - 1) * Baixo.Spacing;
        var alturaUtil = Raiz.ActualHeight - Cabecalho.ActualHeight - Raiz.Padding.Top - Raiz.Padding.Bottom - Baixo.Margin.Top - espacos;
        var alturaMinima = Expandido ? AlturaDoRotulo() + 30 : 32;
        // Quatro DIP de folga para o arredondamento quando a escala do monitor é fracionária.
        var altura = Math.Max(alturaMinima, Math.Min(Expandido ? 76 : 36, Math.Floor((alturaUtil - 4) / itens.Count)));
        foreach (var item in itens.Values)
            item.Botao.Height = altura;
    }

    double AlturaDoRotulo() => itens.Values.Select(i => Math.Max(12, i.Rotulo.ActualHeight)).DefaultIfEmpty(12).Max();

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
            var conteudo = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = EspacoIconeRotulo };
            var rotulo = new TextBlock { Text = Pmvni.App.Modulos.Rotulo(m), Style = Estilo("PmvniTrilhoRotuloStyle") };
            rotulo.SizeChanged += (_, _) => AjustarBotoes();

            var faixaIcone = new Grid
            {
                Height = icone.Height,
                ColumnDefinitions = { new(), new() { Width = new GridLength(icone.Width) }, new() },
                Children = { icone },
            };
            Grid.SetColumn(icone, 1);
            ElementCompositionPreview.SetIsTranslationEnabled(faixaIcone, true);

            // O selo acompanha o centro do glifo, com folga à direita.
            var seloTexto = new TextBlock { Style = (Style)Resources["PmvniSeloTextoStyle"] };
            var seloFundo = new Border { Style = (Style)Resources["PmvniSeloFundoStyle"], Child = seloTexto };
            var selo = new Border
            {
                Style = (Style)Resources["PmvniSeloContornoStyle"], Child = seloFundo,
            };
            AutomationProperties.SetAccessibilityView(selo, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            Canvas.SetZIndex(selo, 1);
            faixaIcone.Children.Add(selo);
            conteudo.Children.Add(faixaIcone);
            conteudo.Children.Add(rotulo);
            var fundo = new Border { Style = Estilo("PmvniTrilhoFundoInativoStyle"), Child = conteudo };
            var botao = new Button
            {
                Content = fundo,
                Style = Estilo("PmvniTrilhoItemStyle"),
                Tag = m,
                AccessKey = Pmvni.App.Modulos.Numero(m).ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            AutomationProperties.SetName(botao, Pmvni.App.Modulos.Rotulo(m));
            if (Pmvni.App.Modulos.TemAtalho(m))
                AutomationProperties.SetAcceleratorKey(botao, "Ctrl+" + Pmvni.App.Modulos.Numero(m));
            Dicas.AplicarComando(botao, Pmvni.App.Modulos.Comando(m), Pmvni.App.Modulos.Rotulo(m), m);
            botao.Loaded += (_, _) => { if (atual == m) MostrarModuloAtivo(); };
            botao.Click += (_, _) => ModuloEscolhido?.Invoke(m);
            botao.GotFocus += (_, _) => Pintar(m);
            botao.LostFocus += (_, _) => Pintar(m);
            botao.PointerEntered += (_, _) => { sob.Add(m); Pintar(m); };
            botao.PointerExited += (_, _) => { sob.Remove(m); pressionados.Remove(m); Pintar(m); };
            botao.PointerCaptureLost += (_, _) => { pressionados.Remove(m); Pintar(m); };
            // O Button marca PointerPressed/Released como tratados: o trilho os ouve mesmo assim (handledEventsToo).
            botao.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => { pressionados.Add(m); Pintar(m); }), true);
            botao.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => { pressionados.Remove(m); Pintar(m); }), true);
            (Pmvni.App.Modulos.Embaixo(m) ? Baixo : Cima).Children.Add(botao);
            itens[m] = new Item(botao, fundo, rotulo, icone, faixaIcone, selo, seloTexto);
            AjustarConteudo(itens[m], m == atual);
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
        var deslocamento = (float)((AlturaDoRotulo() + EspacoIconeRotulo) / 2);
        atual = ativo;
        foreach (var (m, i) in itens)
        {
            var sim = m == ativo;
            i.Icone.Style = Estilo(sim ? "PmvniGlifoModuloStyle" : "PmvniGlifoModuloInativoStyle");
            if (i.Icone.MostrarPreenchido(sim, animar) && Expandido)
                MoverIcone(i.FaixaIcone, sim ? -deslocamento : deslocamento, animar);
            AjustarConteudo(i, sim);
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

    static void MoverIcone(Grid faixa, float deslocamento, bool animar)
    {
        var visual = ElementCompositionPreview.GetElementVisual(faixa);
        const string eixo = "Translation.Y";
        if (!animar)
        {
            visual.StopAnimation(eixo);
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
            return;
        }
        var transicao = visual.Compositor.CreateScalarKeyFrameAnimation();
        transicao.SetScalarParameter("deslocamento", deslocamento);
        // A pilha é centralizada pelo layout. Compensa a mudança antes de animar até a nova posição.
        transicao.InsertExpressionKeyFrame(0f, "this.StartingValue + deslocamento");
        transicao.InsertKeyFrame(1f, 0f);
        transicao.Duration = IconeDeModulo.DuracaoDaTransicao;
        visual.StartAnimation(eixo, transicao);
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
