using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Pmvni.App;

/// <summary>Uma caixa de texto da janela do grupo (28/11/2026, docs/esbocos-janela/0-padroes.png): à esquerda a marca "aparece no
/// relatório"; no meio o rótulo, a caixa, o pedido à IA (quando aberto), a orientação de preenchimento e, com Original ⇄, o texto
/// original; à direita os botões de 32 px ✓ (validar) e IA. Digitar não aplica nada: só o ✓ ou o Enter (<see cref="AoValidar"/>);
/// o Esc volta ao texto gravado. Quem decide o que é pendente é a janela (<see cref="EdicoesPendentes"/>), que chama
/// <see cref="DefinirPendente"/>.</summary>
public sealed partial class LinhaDeCampo : UserControl
{
    static Style Estilo(string chave) => (Style)Application.Current.Resources[chave];

    public string Campo { get; }
    public TextBox Caixa { get; }
    public CheckBox? Visivel { get; }
    public Button Validar { get; }
    public Button Ia { get; }
    public Button Restaurar { get; }

    readonly Border marcaPendente, marcaAlterado;
    readonly StackPanel pedidoIa;
    readonly Button melhorar;
    bool enviandoPedido;
    readonly TextBox caixaPedido;
    readonly TextBlock textoOriginal;
    readonly StackPanel blocoOriginal;
    readonly StackPanel meio;
    string gravado = "";
    // TextChanging registra a edição antes de outro comando poder fechar ou remontar o grupo.
    bool trocando, validando;

    /// <summary>O texto mudou na caixa por digitação (não pela janela): campo e texto.</summary>
    public event Action<string, string>? AoDigitar;
    /// <summary>✓ ou Enter: campo e texto a aplicar.</summary>
    public event Func<string, string, Task>? AoValidar;
    /// <summary>"Melhorar" no pedido à IA: campo e pedido.</summary>
    public event Func<string, string, Task>? AoPedirIa;
    /// <summary>A marca da esquerda mudou: campo e se aparece.</summary>
    public event Func<string, bool, Task>? AoMudarVisibilidade;
    /// <summary>"Restaurar" (volta o campo ao original recebido).</summary>
    public event Func<string, Task>? AoRestaurar;

    /// <param name="semColunaDaMarca">Sem a coluna da marca "aparece" (a janela do grupo do despacho, 2026-12-06): a caixa alinha com os
    /// cartões do editor de texto. Na janela do relatório a coluna fica, para as linhas com e sem marca alinharem entre si.</param>
    public LinhaDeCampo(string campo, string rotulo, string orientacao, bool editavel, bool podeOcultar, bool semColunaDaMarca = false)
    {
        Campo = campo;

        var grade = new Grid { ColumnSpacing = 12 };
        var c0 = podeOcultar ? 1 : 0;
        if (c0 == 1) grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = semColunaDaMarca ? GridLength.Auto : new GridLength(32) });

        if (podeOcultar)
        {
            Visivel = new CheckBox { MinWidth = 0, Padding = MotorInterface.SemRecuo, VerticalAlignment = VerticalAlignment.Top, IsEnabled = editavel };
            AutomationProperties.SetName(Visivel, "Mostrar " + rotulo + " no relatório");
            Dicas.Aplicar(Visivel, "Aparece no relatório", "Desmarcado, este texto sai do relatório; a alteração pode ser desfeita.");
            Visivel.Click += async (_, _) => { if (AoMudarVisibilidade is { } f) await f(Campo, Visivel.IsChecked == true); };
            grade.Children.Add(Visivel);
        }

        meio = new StackPanel { Spacing = 6 };
        // 5.2.1: o rótulo e as etiquetas quebram para a linha de baixo numa janela estreita (antes eram cortados).
        var cabecalho = new PainelQuebra { Espaco = 8, EspacoLinhas = 4, CentrarNaLinha = true, MinHeight = 20 };
        cabecalho.Children.Add(new TextBlock { Text = rotulo, Style = Estilo("PmvniJanelaRotulo") });
        marcaPendente = new Border { Style = Estilo("PmvniJanelaMarcaPendente"), Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "Não validado", Style = Estilo("PmvniPainelMarcaTexto") } };
        marcaAlterado = new Border { Style = Estilo("PmvniPainelMarca"), Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "Alterado", Style = Estilo("PmvniPainelMarcaTexto") } };
        cabecalho.Children.Add(marcaPendente);
        cabecalho.Children.Add(marcaAlterado);
        Restaurar = CartoesDePainel.BotaoPequeno(Glifos.Restaurar, "Restaurar", "Restaurar " + rotulo, "Volta este texto ao original recebido.");
        Restaurar.Visibility = Visibility.Collapsed;
        Restaurar.Click += async (_, _) => { if (AoRestaurar is { } f) await f(Campo); };
        cabecalho.Children.Add(Restaurar);
        GradeDoCampo.Montar(grade, cabecalho, c0, meio);

        Caixa = CartoesDePainel.Caixa("", rotulo, editavel);
        Caixa.TextChanging += (_, _) =>
        {
            if (!trocando && Menu is null && !Caixa.IsReadOnly) AoDigitar?.Invoke(Campo, Caixa.Text);
        };
        Caixa.KeyDown += async (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await ValidarAgoraAsync(); }
            else if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; Caixa.Text = gravado; }
        };
        meio.Children.Add(Caixa);

        caixaPedido = new TextBox { PlaceholderText = "Instrução opcional", TextWrapping = TextWrapping.Wrap, IsSpellCheckEnabled = false };
        AutomationProperties.SetName(caixaPedido, "Pedido à IA para " + rotulo);
        caixaPedido.KeyDown += async (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await PedirAsync(); }
            else if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; FecharPedidoIa(); }
        };
        melhorar = new Button { Content = "Melhorar", Style = Estilo("PmvniBotaoPrimarioStyle"), VerticalAlignment = VerticalAlignment.Top };
        IconeDeAcao.SetGlifo(melhorar, Glifos.Enviar);
        Dicas.Aplicar(melhorar, "Melhorar", "Sem instrução, a IA faz uma revisão geral. Confira o resultado e valide a alteração.");
        melhorar.Click += async (_, _) => await PedirAsync();
        var gradePedido = new Grid { ColumnSpacing = 8 };
        gradePedido.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        gradePedido.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        gradePedido.Children.Add(caixaPedido);
        Grid.SetColumn(melhorar, 1);
        gradePedido.Children.Add(melhorar);
        pedidoIa = new StackPanel { Visibility = Visibility.Collapsed };
        gradePedido.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        gradePedido.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        gradePedido.SizeChanged += (_, e) =>
        {
            var estreita = e.NewSize.Width < 320;
            Grid.SetColumnSpan(caixaPedido, estreita ? 2 : 1);
            Grid.SetColumn(melhorar, estreita ? 0 : 1);
            Grid.SetRow(melhorar, estreita ? 1 : 0);
            gradePedido.RowSpacing = estreita ? 6 : 0;
        };
        pedidoIa.Children.Add(gradePedido);
        meio.Children.Add(pedidoIa);

        if (!string.IsNullOrWhiteSpace(orientacao)) meio.Children.Add(Orientacao(orientacao));

        textoOriginal = CartoesDePainel.Valor("");
        textoOriginal.Opacity = 0.75;
        blocoOriginal = new StackPanel { Spacing = 2, Visibility = Visibility.Collapsed };
        blocoOriginal.Children.Add(CartoesDePainel.Apoio("Original"));
        blocoOriginal.Children.Add(textoOriginal);
        meio.Children.Add(blocoOriginal);
        grade.Children.Add(meio);

        Validar = BotaoIcone(Glifos.Validar, "Validar " + rotulo, "Validar", "Aplica o texto da caixa ao relatório (também com Enter). A alteração pode ser desfeita.");
        Validar.Click += async (_, _) => await ValidarAgoraAsync();
        Grid.SetColumn(Validar, c0 + 1);
        grade.Children.Add(Validar);
        Ia = BotaoIcone(Glifos.Ia, "Editar " + rotulo + " com a IA", "Editar com a IA", "Abre um pedido abaixo da caixa; a IA reescreve o texto e você valida.");
        Ia.Click += (_, _) => AlternarPedidoIa();
        Grid.SetColumn(Ia, c0 + 2);
        grade.Children.Add(Ia);

        Validar.IsEnabled = Ia.IsEnabled = editavel;
        Content = new Border { Style = Estilo("PmvniJanelaLinha"), Child = grade };
    }

    /// <summary>A linha de orientação "como preencher" (ícone ⓘ + texto), usada também fora da linha.</summary>
    /// <remarks>5.2.1: uma grade (ícone e texto no resto), para o texto quebrar na largura da janela; num painel horizontal ele não
    /// quebrava e era cortado na borda.</remarks>
    public static Grid Orientacao(string texto)
    {
        var p = new Grid { ColumnSpacing = 6 };
        p.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        p.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        p.Children.Add(new FontIcon { Glyph = Glifos.Sobre, Style = Estilo("PmvniIconeAcaoSecundario"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) });
        var t = new TextBlock { Text = texto, Style = Estilo("PmvniJanelaOrientacao") };
        Grid.SetColumn(t, 1);
        p.Children.Add(t);
        return p;
    }

    static Button BotaoIcone(string glifo, string nomeAcessivel, string nome, string descricao)
    {
        var b = new Button { Style = Estilo("PmvniJanelaBotaoIcone"),
            Content = new FontIcon { Glyph = glifo, Style = Estilo("PmvniIconeAcao") } };
        AutomationProperties.SetName(b, nomeAcessivel);
        Dicas.Aplicar(b, nome, descricao);
        return b;
    }

    /// <summary>O menu editável que substitui a caixa (a prancha da figura); null numa caixa comum.</summary>
    public ComboBox? Menu { get; private set; }

    /// <summary>O texto está sendo posto no menu pela linha (não pelo usuário): os eventos do menu não viram digitação.</summary>
    bool sincronizandoMenu;

    /// <summary>Troca a caixa por um menu editável com <paramref name="opcoes"/> (docs/esbocos-janela/5-figura.png): escolher, digitar ou
    /// enviar no menu fica pendente como na caixa; Enter ou ✓ aplicam, Esc volta ao gravado. A caixa escondida guarda o texto da linha,
    /// mas não é a fonte dos eventos (escondida, ela não avisa a troca de texto): o menu avisa a janela direto.</summary>
    public void UsarMenu(IReadOnlyList<string> opcoes)
    {
        if (Menu is null)
        {
            var menu = new ComboBox { IsEditable = true, HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0, IsEnabled = !Caixa.IsReadOnly, Text = Caixa.Text };
            AutomationProperties.SetName(menu, AutomationProperties.GetName(Caixa));
            meio.Children.Insert(meio.Children.IndexOf(Caixa), menu);
            Caixa.Visibility = Visibility.Collapsed;
            menu.SelectionChanged += (_, _) => { if (!sincronizandoMenu && menu.SelectedItem is string escolhida) DigitadoNoMenu(escolhida); };
            menu.TextSubmitted += (_, e) => { if (!sincronizandoMenu) DigitadoNoMenu(e.Text); };
            // A digitação letra a letra: a caixa de texto interna do menu (parte "EditableText" do modelo do ComboBox).
            menu.Loaded += (_, _) =>
            {
                if (Descendente<TextBox>(menu) is not { } interna || interna.Tag is "ligada") return;
                interna.Tag = "ligada";
                interna.TextChanging += (_, _) => { if (!sincronizandoMenu && interna.FocusState != FocusState.Unfocused) DigitadoNoMenu(interna.Text); };
            };
            menu.AddHandler(KeyDownEvent, new KeyEventHandler(async (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await ValidarAgoraAsync(); }
                else if (e.Key == Windows.System.VirtualKey.Escape && !menu.IsDropDownOpen) { e.Handled = true; DigitadoNoMenu(gravado); }
            }), true);
            Menu = menu;
        }
        Menu.IsEnabled = !Caixa.IsReadOnly;
        if (!Menu.Items.OfType<string>().SequenceEqual(opcoes))
        {
            var texto = Caixa.Text;
            sincronizandoMenu = true;
            try
            {
                Menu.Items.Clear();
                foreach (var o in opcoes) Menu.Items.Add(o);
                Menu.SelectedItem = opcoes.FirstOrDefault(o => o == texto);
                Menu.Text = texto;
            }
            finally { sincronizandoMenu = false; }
        }
    }

    /// <summary>O usuário escolheu ou digitou no menu: o texto vai para a linha e para a janela (pendente até o ✓).</summary>
    void DigitadoNoMenu(string texto)
    {
        MostrarNoMenu(texto);
        if (Caixa.Text != texto) Caixa.Text = texto;
        AoDigitar?.Invoke(Campo, texto);
    }

    void MostrarNoMenu(string texto)
    {
        if (Menu is null || Menu.Text == texto) return;
        sincronizandoMenu = true;
        try
        {
            Menu.SelectedItem = Menu.Items.OfType<string>().FirstOrDefault(o => o == texto);
            Menu.Text = texto;
        }
        finally { sincronizandoMenu = false; }
    }

    static T? Descendente<T>(DependencyObject raiz) where T : DependencyObject
    {
        for (var i = 0; i < Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(raiz); i++)
        {
            var filho = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(raiz, i);
            if (filho is T t) return t;
            if (Descendente<T>(filho) is { } achado) return achado;
        }
        return null;
    }

    bool TemFoco => XamlRoot is not null && ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), Caixa);

    /// <summary>Os valores gravados: a caixa só é trocada se o usuário não estiver nela e sem pendência (quem digita não perde o texto).</summary>
    public void Mostrar(string textoGravado, bool alterado, bool? visivel, bool pendente)
    {
        var semDigitacao = Caixa.Text == gravado;
        gravado = textoGravado;
        Caixa.Tag = textoGravado;
        if (!pendente && (!TemFoco || semDigitacao)) TrocarTexto(textoGravado);
        marcaAlterado.Visibility = Restaurar.Visibility = alterado ? Visibility.Visible : Visibility.Collapsed;
        if (Visivel is not null && visivel is { } v) Visivel.IsChecked = v;
        DefinirPendente(pendente);
    }

    /// <summary>Põe na caixa um texto vindo de fora (a resposta da IA) sem passar pelo teclado; a janela o registra como pendente.</summary>
    public void TrocarTexto(string texto)
    {
        MostrarNoMenu(texto);
        if (Caixa.Text == texto) return;
        trocando = true;
        try { Caixa.Text = texto; }
        finally { trocando = false; }
    }

    public void Focar() => ((Control?)Menu ?? Caixa).Focus(FocusState.Programmatic);

    public void DefinirPendente(bool pendente)
    {
        marcaPendente.Visibility = pendente ? Visibility.Visible : Visibility.Collapsed;
        Validar.Style = Estilo(pendente ? "PmvniJanelaBotaoIconeDestaque" : "PmvniJanelaBotaoIcone");
    }

    public void MostrarOriginal(string? texto)
    {
        blocoOriginal.Visibility = texto is null ? Visibility.Collapsed : Visibility.Visible;
        textoOriginal.Text = texto ?? "";
    }

    public void FecharPedidoIa()
    {
        caixaPedido.Text = "";
        pedidoIa.Visibility = Visibility.Collapsed;
        Ia.Style = Estilo("PmvniJanelaBotaoIcone");
    }

    void AlternarPedidoIa()
    {
        if (pedidoIa.Visibility == Visibility.Visible) { FecharPedidoIa(); return; }
        pedidoIa.Visibility = Visibility.Visible;
        Ia.Style = Estilo("PmvniJanelaBotaoIconeDestaque");
        caixaPedido.Focus(FocusState.Programmatic);
    }

    async Task PedirAsync()
    {
        var pedido = caixaPedido.Text.Trim();
        if (enviandoPedido || Caixa.IsReadOnly || !Ia.IsEnabled || AoPedirIa is not { } f) return;
        if (pedido.Length == 0) pedido = "Revisar o texto com linguagem simples e usar o infinitivo nas ações.";
        enviandoPedido = true;
        caixaPedido.IsReadOnly = true;
        melhorar.IsEnabled = false;
        try { await f(Campo, pedido); }
        finally
        {
            enviandoPedido = false;
            caixaPedido.IsReadOnly = false;
            melhorar.IsEnabled = true;
        }
    }

    /// <summary>O mesmo que clicar no ✓ (o roteiro usa).</summary>
    public Task ValidarAsync() => ValidarAgoraAsync();

    async Task ValidarAgoraAsync()
    {
        if (validando || Caixa.IsReadOnly || !Validar.IsEnabled || AoValidar is not { } f) return;
        // No menu editável, o texto digitado e ainda não enviado também vale.
        if (Menu is { Text: { } doMenu } && doMenu != Caixa.Text) DigitadoNoMenu(doMenu);
        validando = true;
        try { await f(Campo, Caixa.Text); }
        finally { validando = false; }
    }
}

/// <summary>O cabeçalho reúne visibilidade, rótulo e ações. O editor, a orientação e a IA usam a largura completa do cartão.</summary>
internal static class GradeDoCampo
{
    public static void Montar(Grid grade, FrameworkElement cabecalho, int colunaDoCampo, FrameworkElement corpo)
    {
        grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grade.ColumnSpacing = 8;
        grade.RowSpacing = 6;
        cabecalho.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(cabecalho, colunaDoCampo);
        Grid.SetRow(corpo, 1);
        Grid.SetColumnSpan(corpo, grade.ColumnDefinitions.Count);
        grade.Children.Add(cabecalho);
    }
}
