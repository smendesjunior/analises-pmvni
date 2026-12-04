using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Pmvni.App;

/// <summary>Trilho à esquerda com os módulos de <see cref="Faixas.Disponiveis"/> (só os que funcionam), no estilo do Gmail: ícone
/// colorido (<see cref="Modulos.ChaveIcone"/>) sobre um fundo arredondado que só aparece no ativo (e ao passar o mouse), barrinha de
/// destaque e rótulo. Clicar avisa por <see cref="ModuloEscolhido"/>; quem troca a página e a faixa é a janela, que depois chama
/// <see cref="Marcar"/>.</summary>
public sealed partial class Trilho : UserControl
{
    sealed record Item(Button Botao, Border Fundo, Border Indicador, TextBlock Rotulo, FrameworkElement? Icone, Grid FaixaIcone, StackPanel Conteudo,
        Border Selo, Border SeloFundo, TextBlock SeloTexto);

    readonly Dictionary<Modulo, Item> itens = new();
    readonly HashSet<Modulo> sob = new();
    readonly HashSet<Modulo> pressionados = new();
    /// <summary>Os selos de pendentes pedidos (sobrevivem a um novo <see cref="Montar"/>).</summary>
    readonly Dictionary<Modulo, (int Quantidade, string? Descricao)> selos = new();
    Modulo? atual;

    public Trilho()
    {
        InitializeComponent();
        Rolagem.SizeChanged += (_, _) => AjustarAlturaDosItens();
    }

    /// <summary>Quanto o trilho ainda rola (0 = todos os módulos cabem). Para o modo --captura.</summary>
    internal double SobraDeRolagem => Rolagem.ScrollableHeight;

    /// <summary>Rótulo em duas linhas: o item ganha 12 de altura.</summary>
    static bool DuasLinhas(Modulo m) => m is Modulo.Acompanhamento or Modulo.Alvaras;

    /// <summary>2026-12-02: a altura dos itens de cima é a que faz todos caberem na área do trilho (descontados os itens de duas linhas
    /// e os espaços entre eles), preservando ícones e rótulos nas janelas baixas. Ajustes fica no pé.</summary>
    void AjustarAlturaDosItens()
    {
        if (itens.Count == 0 || Rolagem.ActualHeight <= 0) return;
        var cima = itens.Where(p => !Pmvni.App.Modulos.Embaixo(p.Key)).ToList();
        if (cima.Count == 0) return;
        var duas = cima.Count(p => DuasLinhas(p.Key));
        var espacos = Cima.Spacing * (cima.Count - 1);
        // 8 de folga para os arredondamentos da escala do monitor (sem ela sobravam 3 px de rolagem).
        double Altura(double extraPorItem) => Math.Floor((Rolagem.ActualHeight - 8 - duas * extraPorItem - espacos) / cima.Count);
        var altura = Altura(12);
        // Abaixo de 48 (ícone 30 + 3 + rótulo 15) o item compacta: a faixa do ícone cai para 26 e o espaço some; o rótulo de duas
        // linhas (26 + 30) ganha 18 em vez de 12.
        var compacto = altura < 48;
        var extraDuas = compacto ? 18 : 12;
        altura = Math.Max(38, compacto ? Altura(18) : altura);
        foreach (var (modulo, item) in itens)
        {
            var base_ = Pmvni.App.Modulos.Embaixo(modulo) ? 60 : altura;
            item.Fundo.Height = DuasLinhas(modulo) ? base_ + (Pmvni.App.Modulos.Embaixo(modulo) ? 12 : extraDuas) : base_;
            var compactar = compacto && !Pmvni.App.Modulos.Embaixo(modulo);
            item.FaixaIcone.Height = compactar ? 26 : 30;
            item.Conteudo.Spacing = compactar ? 0 : 3;
        }
    }

    public event Action<Modulo>? ModuloEscolhido;

    /// <summary>Os módulos do trilho, na ordem dada (Ajustes vai para o pé).</summary>
    public IReadOnlyList<Modulo> Modulos => itens.Keys.ToList();

    /// <summary>O módulo marcado como ativo (fundo, barrinha e "Selecionado" para o Narrador), ou null antes do primeiro <see cref="Marcar"/>.</summary>
    public Modulo? Ativo => atual;

    internal static bool IconeDesenhado(FrameworkElement? icone) =>
        icone is Image { ActualWidth: 26, ActualHeight: 26, Source: Microsoft.UI.Xaml.Media.Imaging.BitmapImage };

    /// <summary>O botão do módulo (o roteiro foca e navega com as setas).</summary>
    internal Button? Botao(Modulo m) => itens.TryGetValue(m, out var i) ? i.Botao : null;

    static Style Estilo(string chave) => (Style)Application.Current.Resources[chave];

    public void Montar(IReadOnlyList<Modulo> modulos)
    {
        Cima.Children.Clear();
        Baixo.Children.Clear();
        itens.Clear();
        foreach (var m in modulos)
        {
            var icone = NovoIcone(m);
            // Como o Gmail (correções 2026-11-15): o fundo arredondado cobre o ícone e o rótulo juntos; a barrinha fica na borda esquerda.
            var conteudo = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 3 };
            var rotulo = new TextBlock { Text = RotuloNoTrilho(m), Style = Estilo("PmvniTrilhoRotuloStyle"), TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 110, LineHeight = 15, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
            var duasLinhas = rotulo.Text.Contains('\n');
            var faixaIcone = new Grid { Width = 114, Height = 30 };
            if (m == Modulo.Alvaras)
                faixaIcone.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse { Style = Estilo("PmvniSombraIconeAlvaras") });
            faixaIcone.Children.Add(icone);
            // Selo de pendentes: no canto superior direito do ícone (26 no meio da faixa de 114: de 44 a 70), saindo 4 para fora. Fica
            // por cima, com margem negativa no alto; a faixa tem tamanho fixo, então ícone, rótulo e altura do item não mudam. A pílula
            // cresce para a direita. Fora da árvore de acessibilidade: o Narrador lê os pendentes no nome do botão.
            var seloTexto = new TextBlock { Style = (Style)Resources["PmvniSeloTextoStyle"] };
            var seloFundo = new Border { Style = (Style)Resources["PmvniSeloFundoStyle"], Child = seloTexto };
            var selo = new Border { Style = (Style)Resources["PmvniSeloContornoStyle"], Child = seloFundo, Margin = new Thickness(65, -6, 0, 0) };   // 2026-12-04 (usuário: cobria muito o ícone): só o canto do ícone fica sob o selo
            AutomationProperties.SetAccessibilityView(selo, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            faixaIcone.Children.Add(selo);
            conteudo.Children.Add(faixaIcone);
            conteudo.Children.Add(rotulo);
            var fundo = new Border
            {
                Width = 114, Height = duasLinhas ? 72 : 60, CornerRadius = (CornerRadius)Application.Current.Resources["ControlCornerRadius"],
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Style = Estilo("PmvniTrilhoFundoInativoStyle"),
                Child = conteudo,
            };
            // Indicador de seleção no padrão do NavigationView do WinUI 3: pílula de 3 x 16 (PmvniRailIndicatorStyle), dentro do fundo
            // arredondado, junto da borda esquerda e centralizada na vertical.
            var indicador = new Border { Style = Estilo("PmvniRailIndicatorStyle"), Visibility = Visibility.Collapsed, Margin = new Thickness(4, 0, 0, 0), IsHitTestVisible = false };
            var grade = new Grid { Width = 114, HorizontalAlignment = HorizontalAlignment.Center };
            grade.Children.Add(fundo);
            grade.Children.Add(indicador);
            var botao = new Button
            {
                Width = 118,
                Content = grade,
                Style = Estilo("PmvniTrilhoItemStyle"),
                Tag = m,
                AccessKey = Pmvni.App.Modulos.Numero(m).ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            AutomationProperties.SetName(botao, Pmvni.App.Modulos.Rotulo(m));
            if (Pmvni.App.Modulos.TemAtalho(m))
                AutomationProperties.SetAcceleratorKey(botao, "Ctrl+" + Pmvni.App.Modulos.Numero(m));
            Dicas.AplicarComando(botao, Pmvni.App.Modulos.Comando(m), Pmvni.App.Modulos.Rotulo(m));
            botao.Click += (_, _) => ModuloEscolhido?.Invoke(m);
            botao.PointerEntered += (_, _) => { sob.Add(m); Pintar(m); };
            botao.PointerExited += (_, _) => { sob.Remove(m); pressionados.Remove(m); Pintar(m); };
            botao.PointerCaptureLost += (_, _) => { pressionados.Remove(m); Pintar(m); };
            // O Button marca PointerPressed/Released como tratados: o trilho os ouve mesmo assim (handledEventsToo).
            botao.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => { pressionados.Add(m); Pintar(m); }), true);
            botao.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => { pressionados.Remove(m); Pintar(m); }), true);
            (Pmvni.App.Modulos.Embaixo(m) ? Baixo : Cima).Children.Add(botao);
            itens[m] = new Item(botao, fundo, indicador, rotulo, icone, faixaIcone, conteudo, selo, seloFundo, seloTexto);
            PintarSelo(m);
        }
        AjustarAlturaDosItens();
        if (atual is { } a) Marcar(a);
    }

    /// <summary>Selo de pendentes sobre o ícone do módulo (2026-12-04): círculo vermelho com a quantidade ("99+" acima de 99). Zero ou
    /// desconhecido (null) esconde o selo. A <paramref name="descricao"/> ("3 não lidas") entra no nome lido pelo Narrador.</summary>
    public void DefinirSelo(Modulo m, int? quantidade, string? descricao)
    {
        (int, string?)? novo = quantidade is > 0 ? (quantidade.Value, descricao) : null;
        (int, string?)? atualDoSelo = selos.TryGetValue(m, out var antes) ? antes : null;
        if (novo == atualDoSelo) return;
        if (novo is { } n) selos[m] = n; else selos.Remove(m);
        PintarSelo(m);
    }

    /// <summary>O que o selo do módulo mostra agora (null = escondido). Para o modo --captura e os roteiros.</summary>
    internal string? TextoDoSelo(Modulo m) => itens.TryGetValue(m, out var i) && i.Selo.Visibility == Visibility.Visible ? i.SeloTexto.Text : null;

    void PintarSelo(Modulo m)
    {
        if (!itens.TryGetValue(m, out var i)) return;
        (int Quantidade, string? Descricao)? s = selos.TryGetValue(m, out var v) ? v : null;
        var texto = SeloDePendentes.Texto(s?.Quantidade);
        i.SeloTexto.Text = texto ?? "";
        // Um algarismo: círculo de 16. Dois ou mais: pílula com 4 de cada lado.
        i.SeloFundo.Padding = new Thickness(texto is { Length: > 1 } ? 4 : 0, 0, texto is { Length: > 1 } ? 4 : 0, 0);
        i.Selo.Visibility = texto is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(i.Botao, SeloDePendentes.NomeAcessivel(Pmvni.App.Modulos.Rotulo(m), s?.Quantidade, s?.Descricao));
    }

    /// <summary>O rótulo na largura do item do trilho (104): "Acompanhamento de processos" em duas linhas; os outros ficam como são.</summary>
    internal static string RotuloNoTrilho(Modulo m) => m switch
    {
        Modulo.Acompanhamento => "Acompanhamento\nde processos",
        Modulo.Alvaras => "Consulta\nde alvarás",
        _ => Pmvni.App.Modulos.Rotulo(m),
    };

    internal static Image NovoIcone(Modulo m)
    {
        return new Image
        {
            Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri($"ms-appx:///Recursos/Modulos26/{m}.png")),
            Width = 26, Height = 26, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform, IsHitTestVisible = false
        };
    }

    /// <summary>Marca o módulo ativo (e só ele): fundo arredondado, barrinha, rótulo forte e "Selecionado" para o Narrador.</summary>
    public void Marcar(Modulo ativo)
    {
        atual = ativo;
        foreach (var (m, i) in itens)
        {
            var sim = m == ativo;
            i.Indicador.Visibility = sim ? Visibility.Visible : Visibility.Collapsed;
            i.Rotulo.Style = Estilo(sim ? "PmvniTrilhoRotuloAtivoStyle" : "PmvniTrilhoRotuloStyle");
            AutomationProperties.SetItemStatus(i.Botao, sim ? "Selecionado" : "");
            Pintar(m);
        }
    }

    void Pintar(Modulo m)
    {
        if (!itens.TryGetValue(m, out var i)) return;
        var chave = pressionados.Contains(m) ? "PmvniTrilhoFundoPressionadoStyle"
            : sob.Contains(m) ? "PmvniTrilhoFundoSobreStyle"
            : m == atual ? "PmvniTrilhoFundoAtivoStyle" : "PmvniTrilhoFundoInativoStyle";
        var estilo = Estilo(chave);
        if (i.Fundo.Style != estilo) i.Fundo.Style = estilo;
    }
}
