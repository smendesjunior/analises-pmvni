using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Pmvni.Revisao;
using Windows.System;

namespace Pmvni.App;

/// <summary>O editor de texto do despacho (2026-12-02, pedido do usuário: "um editor de texto mais completo, com negrito, tamanho de fonte,
/// itálico, justificativa etc., em todos os tipos de despacho"): um <see cref="RichEditBox"/> nativo com a barra de formatação —
/// desfazer/refazer, tamanho, negrito, itálico, sublinhado, tachado, marca-texto com cor, alinhamento (esquerda, centro, direita,
/// justificado), listas e limpar formatação — e os atalhos do Word (Ctrl+B/I/U, Ctrl+L/E/R/J, Ctrl+Z/Y). O conteúdo entra e sai como
/// <see cref="TextoRico"/>, o modelo que vai ao DOCX (<see cref="TextoRicoDocx"/>). Colar traz só o texto (a formatação de outros
/// programas, com fontes e cores fora do modelo do kit, não entra).</summary>
internal sealed class EditorTextoDespacho
{
    /// <summary>Tamanhos oferecidos (pt).</summary>
    static readonly double[] Tamanhos = [8, 9, 10, 11, 12, 14, 16, 18, 20, 24];

    static readonly CorMarcaTexto[] Cores =
        [CorMarcaTexto.Amarelo, CorMarcaTexto.Verde, CorMarcaTexto.Ciano, CorMarcaTexto.Rosa, CorMarcaTexto.Vermelho, CorMarcaTexto.Azul, CorMarcaTexto.Cinza];

    readonly double tamanhoBase;
    readonly RichEditBox caixa;
    readonly ToggleButton negrito, italico, sublinhado, tachado;
    readonly ToggleButton[] alinhamentos;
    readonly ComboBox tamanho;
    readonly Button desfazer, refazer, confirmar;
    readonly ScrollViewer rolagem;
    readonly double larguraInicial;
    bool somenteLeitura;
    readonly Rectangle corAtual;
    readonly FontIcon iconeLista;
    CorMarcaTexto marca = CorMarcaTexto.Amarelo;
    bool sincronizando;
    readonly string fonte;
    readonly Grid moldura;
    readonly (double Largura, double Altura) maximo;
    readonly double alturaMinima;
    readonly TextBlock aviso;

    /// <summary>O tamanho que o usuário deu ao editor arrastando a alça: vale para os próximos trechos até fechar o app.</summary>
    static double? larguraSalva, alturaSalva;

    /// <summary>A IA do "Ajustar com IA": recebe a instrução e o texto em Markdown simples e devolve a resposta crua; null = sem a faixa da IA.</summary>
    readonly Func<string, string, CancellationToken, Task<string>>? pedirIa;
    TextBox? instrucao;
    Button? enviarIa, desfazerIa;
    ProgressRing? anelIa;
    TextBlock? estadoIa, erroIa;
    CancellationTokenSource? esperaIa;
    readonly Stack<(TextoRico Antes, TextoRico Depois)> antesDaIa = new();

    /// <summary>✓ (ou Ctrl+Enter): o texto vai para o despacho.</summary>
    public event Action? Confirmar;

    /// <summary>✗: descarta o que foi feito no editor.</summary>
    public event Action? Descartar;

    /// <summary>O painel inteiro (barra + caixa), para pôr no cartão de edição.</summary>
    public StackPanel Painel { get; }

    /// <summary>A caixa de texto (foco, leitura de tela e captura).</summary>
    public RichEditBox Caixa => caixa;


    /// <param name="fonte">A fonte do modelo do kit (a mesma da folha).</param>
    /// <param name="tamanhoPt">O tamanho do parágrafo no modelo: o texto sem tamanho próprio fica nele.</param>
    /// <param name="largura">Largura do conteúdo do cartão.</param>
    /// <param name="altura">Altura mínima e máxima da caixa (rolagem a partir da máxima).</param>
    /// <param name="maximo">O maior tamanho que a alça pode dar ao editor (o que cabe na janela).</param>
    /// <param name="pedirIa">O "Ajustar com IA" com instrução livre (null = sem a faixa da IA).</param>
    /// <param name="embutido">Dentro da janela flutuante do grupo (2026-12-06): sem o título e sem o rodapé Inserir/Descartar (quem aplica
    /// é o Concluir da janela), na largura da janela; a alça muda só a altura.</param>
    public EditorTextoDespacho(string nome, string fonte, double tamanhoPt, double largura, (double Minima, double Maxima) altura,
        (double Largura, double Altura) maximo, Func<string, string, CancellationToken, Task<string>>? pedirIa = null, bool embutido = false, StackPanel? ferramentas = null)
    {
        this.embutido = embutido;
        larguraInicial = largura;
        tamanhoBase = tamanhoPt;
        this.fonte = fonte;
        this.maximo = maximo;
        this.pedirIa = pedirIa;
        alturaMinima = altura.Minima;
        Painel = embutido ? new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch }
            : new StackPanel { Spacing = 8, Width = Math.Clamp(larguraSalva ?? largura, LarguraMinima, Math.Max(LarguraMinima, maximo.Largura)) };

        desfazer = BotaoIcone(Glifos.Desfazer, "Desfazer", "Desfaz a última mudança no texto.", "Ctrl+Z", () => Historico(false));
        refazer = BotaoIcone(Glifos.Refazer, "Refazer", "Refaz a mudança desfeita.", "Ctrl+Y", () => Historico(true));

        tamanho = new ComboBox { IsEditable = true, Width = 76, VerticalAlignment = VerticalAlignment.Center };
        foreach (var t in Tamanhos) tamanho.Items.Add(t.ToString(CultureInfo.GetCultureInfo("pt-BR")));
        AutomationProperties.SetName(tamanho, "Tamanho da letra");
        Dicas.Aplicar(tamanho, "Tamanho da letra", "Tamanho do texto selecionado, em pontos.");
        tamanho.TextSubmitted += (_, e) =>
        {
            e.Handled = true;
            if (Numero(e.Text) is { } v) DefinirTamanho(v);
            else Sincronizar();
        };
        tamanho.SelectionChanged += (_, _) =>
        {
            if (!sincronizando && tamanho.SelectedItem is string s && Numero(s) is { } v) DefinirTamanho(v);
        };

        negrito = Alternar(Glifos.Negrito, "Negrito", "Põe ou tira o negrito do texto selecionado.", "Ctrl+B", f => f.Bold = Inverter(f.Bold));
        italico = Alternar(Glifos.Italico, "Itálico", "Põe ou tira o itálico do texto selecionado.", "Ctrl+I", f => f.Italic = Inverter(f.Italic));
        sublinhado = Alternar(Glifos.Sublinhado, "Sublinhado", "Põe ou tira o sublinhado do texto selecionado.", "Ctrl+U",
            f => f.Underline = f.Underline == UnderlineType.Single ? UnderlineType.None : UnderlineType.Single);
        tachado = Alternar(Glifos.Tachado, "Tachado", "Risca ou tira o risco do texto selecionado.", null, f => f.Strikethrough = Inverter(f.Strikethrough));

        // Marca-texto: o botão aplica a cor atual (a faixa embaixo do ícone); a seta escolhe outra cor ou tira a marca.
        var icone = new FontIcon { Glyph = Glifos.MarcaTexto, FontSize = Tipografia.Glifo16 };
        AutomationProperties.SetAccessibilityView(icone, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        corAtual = new Rectangle { Width = 16, Height = 3, Margin = new Thickness(0, 1, 0, 0), RadiusX = 1, RadiusY = 1 };
        var marcaTexto = new SplitButton
        {
            Content = new StackPanel { Children = { icone, corAtual } }, Padding = MotorInterface.RecuoComandoDuplo, VerticalAlignment = VerticalAlignment.Center,
            Flyout = PaletaDeCores(), Background = Transparente, BorderThickness = MotorInterface.SemBorda,
        };
        AtualizarCorAtual();
        AutomationProperties.SetName(marcaTexto, "Marca-texto");
        Dicas.Aplicar(marcaTexto, "Marca-texto", "Realça o texto selecionado com a cor da faixa. A seta escolhe outra cor ou tira o realce.");
        marcaTexto.Click += (_, _) => Marcar(marca);

        alinhamentos =
        [
            AlternarAlinhamento(Glifos.AlinharEsquerda, null, "Alinhar à esquerda", "Ctrl+L", ParagraphAlignment.Left),
            AlternarAlinhamento(Glifos.Centralizar, null, "Centralizar", "Ctrl+E", ParagraphAlignment.Center),
            AlternarAlinhamento(Glifos.AlinharDireita, null, "Alinhar à direita", "Ctrl+R", ParagraphAlignment.Right),
            AlternarAlinhamento(null, IconeJustificado(), "Justificar", "Ctrl+J", ParagraphAlignment.Justify),
        ];

        iconeLista = new FontIcon { Glyph = Glifos.Lista, FontSize = Tipografia.Glifo16 };
        AutomationProperties.SetAccessibilityView(iconeLista, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var menuLista = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        menuLista.Items.Add(ItemLista("Lista com marcadores", MarkerType.Bullet));
        menuLista.Items.Add(ItemLista("Lista numerada", MarkerType.Arabic));
        menuLista.Items.Add(new MenuFlyoutSeparator());
        menuLista.Items.Add(ItemLista("Sem lista", MarkerType.None));
        var listas = new DropDownButton
        {
            Content = iconeLista, Flyout = menuLista, Padding = MotorInterface.RecuoComandoMenu, VerticalAlignment = VerticalAlignment.Center,
            Background = Transparente, BorderThickness = MotorInterface.SemBorda,
        };
        AutomationProperties.SetName(listas, "Listas");
        Dicas.Aplicar(listas, "Listas", "Transforma os parágrafos selecionados em lista com marcadores ou numerada.", "Ctrl+Shift+L");

        var tabela = new DropDownButton
        {
            Content = NovoIcone(Glifos.Tabela), Flyout = SeletorDeTabela(), Padding = MotorInterface.RecuoComandoMenu, VerticalAlignment = VerticalAlignment.Center,
            Background = Transparente, BorderThickness = MotorInterface.SemBorda,
        };
        AutomationProperties.SetName(tabela, "Inserir tabela");
        Dicas.Aplicar(tabela, "Inserir tabela", "Insere uma tabela no ponto do cursor. Tab passa para a célula seguinte; na última célula, cria uma linha nova.");

        var limpar = BotaoIcone(Glifos.LimparFormatacao, "Limpar formatação",
            "Volta o texto selecionado ao formato do modelo (sem negrito, itálico, sublinhado, tachado, marca-texto nem tamanho próprio).", "Ctrl+Espaço", LimparFormatacao);

        var barra = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        foreach (var e in new UIElement[]
                 {
                     desfazer, refazer, Separador(), tamanho, Separador(), negrito, italico, sublinhado, tachado, marcaTexto, Separador(),
                     alinhamentos[0], alinhamentos[1], alinhamentos[2], alinhamentos[3], Separador(), listas, tabela, limpar,
                 })
            barra.Children.Add(e);
        // A barra rola na horizontal quando o cartão é estreito (janela pequena); nada fica cortado.
        rolagem = new ScrollViewer
        {
            Content = barra, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollMode = ScrollMode.Disabled, Padding = MotorInterface.RecuoInferior,
        };
        AutomationProperties.SetName(barra, "Formatação do texto");
        if (!embutido) Painel.Children.Add(new TextBlock { Text = nome, Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] });
        (ferramentas ?? Painel).Children.Add(rolagem);

        // A caixa imita a folha: fundo branco e letra preta (tema claro), na fonte do modelo.
        caixa = new RichEditBox
        {
            FontFamily = new FontFamily(fonte), TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, IsSpellCheckEnabled = true,
            Height = embutido ? altura.Minima : Math.Clamp(alturaSalva ?? altura.Minima, altura.Minima, Math.Max(altura.Minima, maximo.Altura)),
            HorizontalAlignment = HorizontalAlignment.Stretch, RequestedTheme = ElementTheme.Light,
            ClipboardCopyFormat = RichEditClipboardFormat.AllFormats, DisabledFormattingAccelerators = DisabledFormattingAccelerators.All,
        };
        ScrollViewer.SetVerticalScrollBarVisibility(caixa, ScrollBarVisibility.Auto);
        AutomationProperties.SetName(caixa, nome);
        caixa.SelectionChanged += (_, _) => Sincronizar();
        caixa.TextChanged += (_, _) => { AtualizarDesfazer(); Mudou?.Invoke(); };
        caixa.Paste += ColarSoTexto;
        caixa.PreviewKeyDown += Atalhos;
        // A caixa com a alça de redimensionar no canto de baixo, à direita (largura e altura do editor).
        moldura = new Grid();
        moldura.Children.Add(caixa);
        var alca = new AlcaRedimensionar { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 2, 2) };
        AutomationProperties.SetName(alca, "Redimensionar o editor");
        Dicas.Aplicar(alca, "Redimensionar", "Arraste para deixar o editor maior ou menor.");
        alca.Arrastou += Redimensionar;
        moldura.Children.Add(alca);
        Painel.Children.Add(moldura);
        if (pedirIa is not null) (ferramentas ?? Painel).Children.Add(FaixaDaIa());

        // Rodapé: a dica, e ✓ (vai para o despacho) e ✗ (descarta).
        aviso = new TextBlock
        {
            Text = "Confira o texto e clique em ✓ para inserir no despacho (Ctrl+Enter). ✗ ou Esc descarta.",
            Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"], TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetLiveSetting(aviso, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        confirmar = new Button { Content = Rotulado(Glifos.Marca, "Inserir"), Style = (Style)Application.Current.Resources["PmvniBotaoPrimarioStyle"] };
        AutomationProperties.SetName(confirmar, "Inserir no despacho");
        Dicas.Aplicar(confirmar, "Inserir no despacho", "Confere e põe o texto formatado no despacho.", "Ctrl+Enter");
        confirmar.Click += (_, _) => Confirmar?.Invoke();
        var descartar = new Button { Content = Rotulado(Glifos.Fechar, "Descartar") };
        AutomationProperties.SetName(descartar, "Descartar a edição");
        Dicas.Aplicar(descartar, "Descartar", "Fecha o editor sem mudar o despacho.", "Esc");
        descartar.Click += (_, _) => { CancelarIa(); Descartar?.Invoke(); };
        var rodape = new Grid { ColumnSpacing = 8 };
        rodape.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rodape.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rodape.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rodape.Children.Add(aviso);
        Grid.SetColumn(confirmar, 1);
        Grid.SetColumn(descartar, 2);
        rodape.Children.Add(confirmar);
        rodape.Children.Add(descartar);
        if (!embutido) Painel.Children.Add(rodape);
        Painel.Unloaded += (_, _) => CancelarIa();
    }

    readonly bool embutido;

    /// <summary>O texto ou a formatação mudou na caixa (a janela do grupo marca a edição como pendente).</summary>
    public event Action? Mudou;

    const double LarguraMinima = 420;

    /// <summary>A alça mudou o tamanho: largura do cartão e altura da caixa, dentro da janela; o tamanho fica para os próximos trechos.</summary>
    void Redimensionar(double dx, double dy)
    {
        if (embutido) { caixa.Height = Math.Clamp(caixa.ActualHeight + dy, alturaMinima, Math.Max(alturaMinima, maximo.Altura)); return; }
        Painel.Width = Math.Clamp(Painel.Width + dx, LarguraMinima, Math.Max(LarguraMinima, maximo.Largura));
        caixa.Height = Math.Clamp(caixa.ActualHeight + dy, alturaMinima, Math.Max(alturaMinima, maximo.Altura));
        larguraSalva = Painel.Width;
        alturaSalva = caixa.Height;
    }

    /// <summary>Saiu do editor sem ✓ nem ✗ com o texto mudado: o cartão continua aberto e o rodapé avisa.</summary>
    public void AvisarPendente()
    {
        aviso.Text = "Há mudanças não inseridas: clique em ✓ para inserir no despacho ou em ✗ para descartar.";
        aviso.Style = (Style)Application.Current.Resources["PmvniTextoErroStyle"];
    }

    static StackPanel Rotulado(string glifo, string texto) =>
        new() { Orientation = Orientation.Horizontal, Spacing = 8, Children = { NovoIcone(glifo), new TextBlock { Text = texto } } };

    static FontIcon NovoIcone(string glifo)
    {
        var i = new FontIcon { Glyph = glifo, FontSize = Tipografia.Glifo16 };
        AutomationProperties.SetAccessibilityView(i, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        return i;
    }

    // ---------- IA com instrução livre ----------

    /// <summary>A faixa do "Ajustar com IA" (2026-12-02): o usuário escreve o que quer mudar. A IA devolve o texto
    /// formatado, que entra na caixa para conferir. "Desfazer a IA" volta o texto de antes.</summary>
    FrameworkElement FaixaDaIa()
    {
        instrucao = new TextBox
        {
            PlaceholderText = "Peça uma mudança à IA. Ex.: deixe mais formal e ponha os prazos em negrito.", BorderThickness = MotorInterface.SemBorda,
            Background = Transparente, TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, MaxHeight = 100, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(instrucao, "Instrução para a IA ajustar o texto");
        instrucao.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; if (!AguardandoIa) _ = PedirIaAsync(); } };
        enviarIa = new Button { Content = NovoIcone(Glifos.Avancar), Style = (Style)Application.Current.Resources["PmvniBotaoEnviarComumStyle"] };
        AtualizarBotaoIa(false);
        enviarIa.Click += (_, _) => _ = PedirIaAsync();
        anelIa = new ProgressRing { IsActive = false, Width = 18, Height = 18, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(anelIa, "Ajustando o texto com IA");
        var icone = NovoIcone(Glifos.Ia);
        icone.Style = (Style)Application.Current.Resources["PmvniIconeDestaqueStyle"];
        icone.VerticalAlignment = VerticalAlignment.Center;
        var linha = new Grid { ColumnSpacing = 6 };
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        linha.Children.Add(icone);
        Grid.SetColumn(instrucao, 1);
        linha.Children.Add(instrucao);
        Grid.SetColumn(anelIa, 2);
        linha.Children.Add(anelIa);
        Grid.SetColumn(enviarIa, 3);
        linha.Children.Add(enviarIa);
        // A mesma pílula da instrução para a IA da página (raio 22, respiro de 5 px em volta do botão).
        var pilula = new Border
        {
            Child = linha, Padding = new Thickness(14, 5, 5, 5), CornerRadius = MotorInterface.RaioPainelCompacto, BorderThickness = MotorInterface.Borda,
            BorderBrush = (Brush)Application.Current.Resources["ControlStrongStrokeColorDefaultBrush"],
            Background = (Brush)Application.Current.Resources["ControlFillColorDefaultBrush"],
        };
        estadoIa = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] };
        erroIa = new TextBlock { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["PmvniTextoErroStyle"] };
        AutomationProperties.SetLiveSetting(estadoIa, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(erroIa, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        desfazerIa = new Button { Content = Rotulado(Glifos.Desfazer, "Desfazer a IA"), Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(desfazerIa, "Desfazer o ajuste da IA");
        Dicas.Aplicar(desfazerIa, "Desfazer a IA", "Volta o texto de antes do último ajuste com IA.");
        desfazerIa.Click += (_, _) =>
        {
            if (caixa.IsReadOnly || !antesDaIa.TryPeek(out var ajuste)) return;
            if (GruposNaJanela.RicoMudou(Ler(), ajuste.Depois))
            {
                estadoIa.Text = "Desfaça primeiro as edições posteriores ao ajuste da IA.";
                estadoIa.Visibility = Visibility.Visible;
                return;
            }
            antesDaIa.Pop();
            Carregar(ajuste.Antes);
            erroIa.Visibility = Visibility.Collapsed;
            desfazerIa.Visibility = antesDaIa.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            estadoIa.Visibility = Visibility.Collapsed;
        };
        desfazerIa.HorizontalAlignment = HorizontalAlignment.Left;
        var situacao = new StackPanel { Spacing = 4, Children = { desfazerIa, estadoIa } };
        return new StackPanel { Spacing = 6, Children = { pilula, situacao, erroIa } };
    }

    void AtualizarBotaoIa(bool cancelar)
    {
        var nome = cancelar ? "Cancelar o ajuste com IA" : "Ajustar com IA";
        ((FontIcon)enviarIa!.Content).Glyph = cancelar ? Glifos.Fechar : Glifos.Avancar;
        AutomationProperties.SetName(enviarIa, nome);
        if (cancelar) Dicas.Aplicar(enviarIa, nome, "Interrompe a consulta e mantém o texto anterior.");
        else Dicas.Aplicar(enviarIa, nome, "Envia a instrução e o texto à IA configurada. Confira a resposta antes de inserir.", "Enter");
    }

    void BloquearEdicao(bool bloqueada)
    {
        caixa.IsReadOnly = bloqueada;
        rolagem.IsEnabled = confirmar.IsEnabled = !bloqueada;
        if (instrucao is not null) instrucao.IsReadOnly = bloqueada;
        if (desfazerIa is not null) desfazerIa.IsEnabled = !bloqueada;
        if (enviarIa is not null) enviarIa.IsEnabled = !somenteLeitura;
    }

    /// <summary>O botão vira Cancelar e todas as edições ficam bloqueadas até a resposta.</summary>
    void EsperandoIa(bool sim)
    {
        anelIa!.IsActive = sim;
        anelIa.Visibility = sim ? Visibility.Visible : Visibility.Collapsed;
        AtualizarBotaoIa(sim);
        BloquearEdicao(sim || somenteLeitura);
        if (sim)
        {
            estadoIa!.Text = "A IA está ajustando o texto…";
            estadoIa.Visibility = Visibility.Visible;
        }
    }

    async Task PedirIaAsync()
    {
        if (pedirIa is null || somenteLeitura) return;
        if (esperaIa is { } atual) { atual.Cancel(); return; }
        var pedido = instrucao!.Text.Trim();
        erroIa!.Visibility = Visibility.Collapsed;
        if (pedido.Length == 0)
        {
            erroIa.Text = "Escreva o que a IA deve mudar no texto.";
            erroIa.Visibility = Visibility.Visible;
            return;
        }
        var antes = Ler();
        var documento = caixa.Document;
        var selecao = documento.Selection;
        var inicio = selecao.StartPosition;
        var fim = selecao.EndPosition;
        var markdown = TextoRicoMarkdown.Escrever(antes);
        selecao.GetText(TextGetOptions.None, out var selecionado);
        var parcial = fim > inicio && !string.IsNullOrWhiteSpace(selecionado);
        if (parcial)
        {
            pedido += "\nAplicar a instrução somente à seleção. Devolver apenas o texto substituto. " +
                "O campo completo serve como contexto: " + System.Text.Json.JsonSerializer.Serialize(markdown);
            markdown = selecionado;
        }
        using var cts = new CancellationTokenSource();
        esperaIa = cts;
        EsperandoIa(true);
        try
        {
            var resposta = IaAjusteTexto.LerMarkdown(await pedirIa(pedido, markdown, cts.Token));
            cts.Token.ThrowIfCancellationRequested();
            var novoTexto = resposta is null ? null : TextoRicoMarkdown.Ler(resposta, parcial ? TextoRico.DeTexto(selecionado) : antes);
            if (novoTexto is null || string.IsNullOrWhiteSpace(novoTexto.TextoPlano))
            {
                erroIa.Text = "A IA não devolveu texto; nada mudou.";
                erroIa.Visibility = Visibility.Visible;
                estadoIa!.Visibility = Visibility.Collapsed;
                return;
            }
            if (GruposNaJanela.RicoMudou(Ler(), antes))
            {
                erroIa.Text = "O texto mudou durante a consulta. Confira a edição atual e repita o pedido à IA.";
                erroIa.Visibility = Visibility.Visible;
                estadoIa!.Visibility = Visibility.Collapsed;
                return;
            }
            caixa.IsReadOnly = false;
            if (parcial)
            {
                // O RichEdit converte o Markdown recebido em RTF usando a mesma rotina de carga do campo.
                // Recolocar o documento original antes de trocar apenas a faixa preserva o restante, inclusive tabelas.
                documento.GetText(TextGetOptions.FormatRtf, out var original);
                string substituto;
                try
                {
                    Carregar(novoTexto);
                    documento.GetText(TextGetOptions.None, out var plano);
                    documento.GetRange(0, plano.TrimEnd('\r').Length).GetText(TextGetOptions.FormatRtf, out substituto);
                }
                finally { documento.SetText(TextSetOptions.FormatRtf, original); }
                documento.GetRange(inicio, fim).SetText(TextSetOptions.FormatRtf, substituto);
            }
            else Carregar(novoTexto);
            var depois = Ler();
            if (!GruposNaJanela.RicoMudou(depois, antes))
            {
                estadoIa!.Text = "A IA manteve o texto. Especifique a alteração desejada.";
                estadoIa.Visibility = Visibility.Visible;
                return;
            }
            antesDaIa.Push((antes, depois));
            instrucao.Text = "";
            desfazerIa!.Visibility = Visibility.Visible;
            estadoIa!.Text = embutido ? "A IA ajustou o texto. Confira e clique em Concluir." : "A IA ajustou o texto. Confira e clique em Inserir.";
            estadoIa.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) { estadoIa!.Visibility = Visibility.Collapsed; }
        catch (Exception e)
        {
            var motivo = MensagensDeErro.ParaUsuario(e);
            erroIa.Text = (e is InvalidOperationException ? motivo : "A chamada à IA falhou: " + motivo) + (motivo.EndsWith('.') ? "" : ".");
            erroIa.Visibility = Visibility.Visible;
            estadoIa!.Visibility = Visibility.Collapsed;
        }
        finally
        {
            esperaIa = null;
            EsperandoIa(false);
        }
    }

    /// <summary>Captura (--captura): escreve a instrução e pede à IA, como o usuário; devolve o erro mostrado (null = ajustou).</summary>
    internal async Task<string?> PedirIaParaCapturaAsync(string pedido)
    {
        if (instrucao is null) return "sem a faixa da IA";
        instrucao.Text = pedido;
        await PedirIaAsync();
        return erroIa?.Visibility == Visibility.Visible ? erroIa.Text : null;
    }

    /// <summary>Captura (--captura): o mesmo que clicar em ✓.</summary>
    internal void ConfirmarParaCaptura() => Confirmar?.Invoke();

    /// <summary>Fechou o cartão com a IA trabalhando: o programa dela é encerrado e a resposta não entra.</summary>
    public void CancelarIa()
    {
        try { esperaIa?.Cancel(); } catch (ObjectDisposedException) { }
    }

    internal bool AguardandoIa => esperaIa is not null;

    // ---------- conteúdo ----------

    /// <summary>Põe o texto na caixa, com a formatação; o cursor vai para o fim (nada selecionado: digitar não apaga o texto).</summary>
    public void Carregar(TextoRico texto)
    {
        // O WinUI também impede SetText do próprio aplicativo quando IsReadOnly está ativo durante um pedido à IA.
        var bloqueada = caixa.IsReadOnly;
        try
        {
            if (bloqueada) caixa.IsReadOnly = false;
            CarregarDocumento(texto);
        }
        finally
        {
            if (bloqueada) caixa.IsReadOnly = true;
        }
    }

    void CarregarDocumento(TextoRico texto)
    {
        var doc = caixa.Document;
        // As tabelas entram depois, por RTF, no lugar de um parágrafo vazio (de trás para a frente, para as posições não mudarem).
        doc.SetText(TextSetOptions.None, string.Join("\r", texto.Paragrafos.Select(p => p.Tabela is null ? p.Texto : "")));
        var tudo = doc.GetRange(0, TextConstants.MaxUnitCount);
        var f = tudo.CharacterFormat;
        f.Size = (float)tamanhoBase;
        f.Bold = f.Italic = f.Strikethrough = FormatEffect.Off;
        f.Underline = UnderlineType.None;
        f.BackgroundColor = Colors.Transparent;
        f.ForegroundColor = Colors.Black;
        tudo.ParagraphFormat.Alignment = Alinhamento(AlinhamentoBase);
        var pos = 0;
        var tabelas = new List<(int Posicao, ParagrafoRico Tabela)>();
        foreach (var p in texto.Paragrafos)
        {
            if (p.Tabela is not null) { tabelas.Add((pos, p)); pos += 1; continue; }
            var paragrafo = doc.GetRange(pos, pos + p.Texto.Length);
            if (p.Alinhamento != AlinhamentoRico.Padrao) paragrafo.ParagraphFormat.Alignment = Alinhamento(p.Alinhamento);
            if (p.Lista != ListaRica.Nenhuma) DefinirLista(paragrafo.ParagraphFormat, p.Lista == ListaRica.Marcadores ? MarkerType.Bullet : MarkerType.Arabic);
            var i = pos;
            foreach (var t in p.Trechos)
            {
                var r = doc.GetRange(i, i + t.Texto.Length).CharacterFormat;
                if (t.Negrito) r.Bold = FormatEffect.On;
                if (t.Italico) r.Italic = FormatEffect.On;
                if (t.Sublinhado) r.Underline = UnderlineType.Single;
                if (t.Tachado) r.Strikethrough = FormatEffect.On;
                if (t.TamanhoPt is { } pt) r.Size = (float)pt;
                if (t.Marca != CorMarcaTexto.Nenhuma) r.BackgroundColor = Cor(t.Marca);
                i += t.Texto.Length;
            }
            pos += p.Texto.Length + 1;
        }
        for (var k = tabelas.Count - 1; k >= 0; k--)
            doc.GetRange(tabelas[k].Posicao, tabelas[k].Posicao).SetText(TextSetOptions.FormatRtf, RtfDaTabela(tabelas[k].Tabela.Tabela!));
        doc.Selection.SetRange(TextConstants.MaxUnitCount, TextConstants.MaxUnitCount);
        doc.ClearUndoRedoHistory();
        Sincronizar();
        AtualizarDesfazer();
    }

    /// <summary>O conteúdo da caixa como <see cref="TextoRico"/>: um parágrafo por parágrafo da caixa, trechos pela formatação de
    /// caractere (<see cref="TextRangeUnit.CharacterFormat"/>).</summary>
    public TextoRico Ler()
    {
        var doc = caixa.Document;
        doc.GetText(TextGetOptions.None, out var texto);
        var paragrafos = new List<ParagrafoRico>();
        var atual = new List<TrechoRico>();
        var inicioParagrafo = 0;
        List<List<IEnumerable<TrechoRico>>>? tabela = null;
        List<IEnumerable<TrechoRico>>? linha = null;
        List<TrechoRico>? celula = null;
        var depoisDaTabela = false;

        void FecharParagrafo(int proximo)
        {
            // O parágrafo vazio que segura a tabela (logo depois dela) não conta.
            if (!(depoisDaTabela && atual.Count == 0))
            {
                var pf = doc.GetRange(inicioParagrafo, inicioParagrafo).ParagraphFormat;
                var lista = pf.ListType switch
                {
                    MarkerType.None or MarkerType.Undefined => ListaRica.Nenhuma,
                    MarkerType.Bullet => ListaRica.Marcadores,
                    _ => ListaRica.Numerada,
                };
                paragrafos.Add(new ParagrafoRico(atual, Alinhamento(pf.Alignment), lista));
            }
            atual = [];
            inicioParagrafo = proximo;
            depoisDaTabela = false;
        }

        void FecharTabela(int proximo)
        {
            if (tabela is null) return;
            if (linha is { Count: > 0 }) tabela.Add(linha);
            if (tabela.Count > 0) paragrafos.Add(ParagrafoRico.DeTabela(tabela));
            tabela = null;
            linha = null;
            celula = null;
            inicioParagrafo = proximo;
            depoisDaTabela = true;
        }

        var i = 0;
        while (true)
        {
            var j = i;
            while (j < texto.Length && !Especial(texto[j])) j++;
            if (j > i)
            {
                if (linha is not null) (celula ??= []).AddRange(Trechos(texto, i, j));
                else atual.AddRange(Trechos(texto, i, j));
            }
            if (j >= texto.Length)
            {
                FecharTabela(j);
                if (atual.Count > 0 || paragrafos.Count == 0) FecharParagrafo(j);
                break;
            }
            switch (texto[j])
            {
                case InicioDeLinha:
                    if (tabela is null)
                    {
                        if (atual.Count > 0) FecharParagrafo(j);
                        tabela = [];
                    }
                    linha = [];
                    celula = null;
                    break;
                case FimDeCelula:
                    (linha ??= []).Add(celula ?? []);
                    celula = null;
                    break;
                case FimDeLinha:
                    if (linha is not null) tabela?.Add(linha);
                    linha = null;
                    celula = null;
                    break;
                default: // \r
                    if (j > 0 && texto[j - 1] == InicioDeLinha) break; // o \r que fecha o marcador de início da linha
                    if (linha is not null) { (celula ??= []).Add(new TrechoRico(" ")); break; } // parágrafo dentro da célula
                    if (tabela is not null)
                    {
                        // Depois do fim da linha: a tabela continua se vem outra linha; senão, acabou.
                        if (j + 1 >= texto.Length || texto[j + 1] != InicioDeLinha) FecharTabela(j + 1);
                        break;
                    }
                    FecharParagrafo(j + 1);
                    break;
            }
            i = j + 1;
        }
        return new TextoRico(paragrafos);
    }

    /// <summary>Os marcadores de tabela do RichEdit no texto: início de linha (U+FFF9), fim de célula (U+0007), fim de linha (U+FFFB); e o fim de parágrafo.</summary>
    const char InicioDeLinha = '\uFFF9', FimDeCelula = '\u0007', FimDeLinha = '\uFFFB';

    static bool Especial(char c) => c is '\r' or InicioDeLinha or FimDeCelula or FimDeLinha;

    /// <summary>Os trechos entre duas posições, pela formatação de caractere.</summary>
    List<TrechoRico> Trechos(string texto, int de, int ate)
    {
        // O texto vem de Ler (já lido uma vez): antes, cada trecho relia o documento inteiro.
        var doc = caixa.Document;
        var lista = new List<TrechoRico>();
        var pos = de;
        while (pos < ate)
        {
            var r = doc.GetRange(pos, pos);
            r.Expand(TextRangeUnit.CharacterFormat);
            var fim = Math.Min(Math.Max(r.EndPosition, pos + 1), ate);
            var cf = doc.GetRange(pos, fim).CharacterFormat;
            var tam = Math.Abs(cf.Size - tamanhoBase) < 0.26 || cf.Size <= 0 ? (double?)null : Math.Round(cf.Size * 2) / 2;
            lista.Add(new TrechoRico(texto[pos..fim], cf.Bold == FormatEffect.On, cf.Italic == FormatEffect.On,
                cf.Underline is not (UnderlineType.None or UnderlineType.Undefined), cf.Strikethrough == FormatEffect.On, tam,
                TextoRico.DeRgb(cf.BackgroundColor.A, cf.BackgroundColor.R, cf.BackgroundColor.G, cf.BackgroundColor.B)));
            pos = fim;
        }
        return lista;
    }

    /// <summary>O texto da caixa com os marcadores visíveis (captura: confere como o RichEdit guarda as tabelas).</summary>
    internal string TextoBruto
    {
        get
        {
            caixa.Document.GetText(TextGetOptions.None, out var t);
            return t.Replace('\r', '⏎').Replace(InicioDeLinha, '⟦').Replace(FimDeLinha, '⟧').Replace(FimDeCelula, '¦');
        }
    }

    // ---------- tabelas ----------

    /// <summary>Insere uma tabela vazia de <paramref name="linhas"/> × <paramref name="colunas"/> num parágrafo novo, depois do parágrafo do cursor.</summary>
    internal void InserirTabela(int linhas, int colunas)
    {
        if (caixa.IsReadOnly) return;
        var sel = caixa.Document.Selection;
        sel.EndOf(TextRangeUnit.Paragraph, false);
        // O cursor no fim do parágrafo (antes da quebra): a tabela entra num parágrafo próprio, logo abaixo.
        if (sel.StartPosition > 0) { sel.TypeText("\r"); }
        // O parágrafo novo não herda a lista nem o alinhamento do anterior (senão sobra um "•" depois da tabela).
        var pf = sel.ParagraphFormat;
        pf.ListType = MarkerType.None;
        pf.SetIndents(0, 0, 0);
        pf.Alignment = Alinhamento(AlinhamentoBase) is var a && a != ParagraphAlignment.Undefined ? a : ParagraphAlignment.Left;
        sel.ParagraphFormat = pf;
        var vazia = Enumerable.Range(0, linhas).Select(_ => (IReadOnlyList<IReadOnlyList<TrechoRico>>)Enumerable.Range(0, colunas).Select(_ => (IReadOnlyList<TrechoRico>)[]).ToList()).ToList();
        sel.SetText(TextSetOptions.FormatRtf, RtfDaTabela(vazia));
        caixa.Focus(FocusState.Programmatic);
    }

    /// <summary>A tabela em RTF (o RichEditBox desenha e edita): colunas iguais na largura da caixa, bordas finas, células com o texto
    /// formatado na fonte do modelo.</summary>
    string RtfDaTabela(IReadOnlyList<IReadOnlyList<IReadOnlyList<TrechoRico>>> linhas)
    {
        var colunas = Math.Max(1, linhas.Count == 0 ? 1 : linhas.Max(l => l.Count));
        // No editor embutido Width é Auto (NaN), inclusive quando o painel já está visível.
        var disponivel = Painel.ActualWidth > 0 ? Painel.ActualWidth : embutido ? larguraInicial : Painel.Width;
        var largura = (int)Math.Max(600, (disponivel - 48) * 15 / colunas);
        var meio = ((int)Math.Round(tamanhoBase * 2)).ToString(CultureInfo.InvariantCulture);
        var sb = new System.Text.StringBuilder();
        sb.Append(@"{\rtf1\ansi\deff0{\fonttbl{\f0 ").Append(Escapar(fonte)).Append(@";}}{\colortbl ;");
        foreach (var c in Cores) { var (r, g, b) = TextoRico.Rgb(c); sb.Append(CultureInfo.InvariantCulture, $@"\red{r}\green{g}\blue{b};"); }
        sb.Append('}');
        foreach (var l in linhas)
        {
            sb.Append(@"\trowd\trgaph80\trleft0");
            for (var c = 0; c < colunas; c++)
                sb.Append(@"\clbrdrt\brdrs\brdrw10\clbrdrl\brdrs\brdrw10\clbrdrb\brdrs\brdrw10\clbrdrr\brdrs\brdrw10\cellx")
                  .Append(((c + 1) * largura).ToString(CultureInfo.InvariantCulture));
            for (var c = 0; c < colunas; c++)
            {
                sb.Append(@"\pard\intbl\plain\f0\fs").Append(meio).Append(' ');
                foreach (var t in c < l.Count ? l[c] : [])
                {
                    sb.Append('{');
                    if (t.Negrito) sb.Append(@"\b ");
                    if (t.Italico) sb.Append(@"\i ");
                    if (t.Sublinhado) sb.Append(@"\ul ");
                    if (t.Tachado) sb.Append(@"\strike ");
                    if (t.TamanhoPt is { } pt) sb.Append(@"\fs").Append(((int)Math.Round(pt * 2)).ToString(CultureInfo.InvariantCulture)).Append(' ');
                    if (t.Marca != CorMarcaTexto.Nenhuma) sb.Append(@"\highlight").Append((Array.IndexOf(Cores, t.Marca) + 1).ToString(CultureInfo.InvariantCulture)).Append(' ');
                    sb.Append(Escapar(t.Texto)).Append('}');
                }
                sb.Append(@"\cell");
            }
            sb.Append(@"\row");
        }
        sb.Append('}');
        return sb.ToString();
    }

    static string Escapar(string texto)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var ch in texto)
        {
            if (ch is '\\' or '{' or '}') sb.Append('\\').Append(ch);
            else if (ch > 127) sb.Append(@"\u").Append(((int)(short)ch).ToString(CultureInfo.InvariantCulture)).Append('?');
            else sb.Append(ch);
        }
        return sb.ToString();
    }

    /// <summary>O seletor de tamanho da tabela (como no Bloco de Notas): passar o mouse marca linhas × colunas; clicar insere.</summary>
    Flyout SeletorDeTabela()
    {
        const int Max = 6;
        var titulo = new TextBlock { Text = "Inserir tabela", Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] };
        var grade = new Grid { RowSpacing = 4, ColumnSpacing = 4 };
        for (var k = 0; k < Max; k++)
        {
            grade.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grade.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }
        var fly = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var quadros = new Border[Max, Max];
        var normal = (Brush)Application.Current.Resources["ControlFillColorDefaultBrush"];
        var marcado = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        void Marcar(int l, int c)
        {
            for (var a = 0; a < Max; a++)
                for (var b = 0; b < Max; b++)
                    quadros[a, b].Background = a <= l && b <= c ? marcado : normal;
            titulo.Text = l < 0 ? "Inserir tabela" : $"Tabela {c + 1} × {l + 1}";
        }
        for (var l = 0; l < Max; l++)
            for (var c = 0; c < Max; c++)
            {
                var q = new Border
                {
                    Width = 22, Height = 22, CornerRadius = MotorInterface.RaioMarcador, BorderThickness = MotorInterface.Borda, Background = normal,
                    BorderBrush = (Brush)Application.Current.Resources["ControlStrongStrokeColorDefaultBrush"],
                };
                var (ll, cc) = (l, c);
                q.PointerEntered += (_, _) => Marcar(ll, cc);
                q.Tapped += (_, _) => { fly.Hide(); InserirTabela(ll + 1, cc + 1); };
                AutomationProperties.SetName(q, $"Tabela de {cc + 1} colunas e {ll + 1} linhas");
                Grid.SetRow(q, l);
                Grid.SetColumn(q, c);
                grade.Children.Add(q);
                quadros[l, c] = q;
            }
        grade.PointerExited += (_, _) => Marcar(-1, -1);
        fly.Content = new StackPanel { Spacing = 8, Children = { titulo, grade } };
        return fly;
    }

    /// <summary>O texto puro da caixa (para a IA), um parágrafo por linha.</summary>
    public string TextoPuro => Ler().TextoPlano;

    public bool SomenteLeitura
    {
        get => caixa.IsReadOnly;
        set
        {
            somenteLeitura = value;
            if (value) CancelarIa();
            BloquearEdicao(value || AguardandoIa);
        }
    }

    // ---------- ações ----------

    void Formatar(Action<ITextCharacterFormat> mudar)
    {
        if (caixa.IsReadOnly) return;
        var sel = caixa.Document.Selection;
        var f = sel.CharacterFormat;
        mudar(f);
        sel.CharacterFormat = f;
        caixa.Focus(FocusState.Programmatic);
        Sincronizar();
        Mudou?.Invoke();
    }

    static FormatEffect Inverter(FormatEffect e) => e == FormatEffect.On ? FormatEffect.Off : FormatEffect.On;

    void DefinirTamanho(double pt)
    {
        pt = Math.Round(Math.Clamp(pt, 6, 72) * 2) / 2;
        Formatar(f => f.Size = (float)pt);
    }

    void Marcar(CorMarcaTexto c)
    {
        if (c != CorMarcaTexto.Nenhuma) { marca = c; AtualizarCorAtual(); }
        Formatar(f => f.BackgroundColor = c == CorMarcaTexto.Nenhuma ? Colors.Transparent : Cor(c));
    }

    void Alinhar(ParagraphAlignment a)
    {
        if (caixa.IsReadOnly) return;
        var sel = caixa.Document.Selection;
        var pf = sel.ParagraphFormat;
        pf.Alignment = a;
        sel.ParagraphFormat = pf;
        caixa.Focus(FocusState.Programmatic);
        Sincronizar();
        Mudou?.Invoke();
    }

    void Listar(MarkerType tipo)
    {
        if (caixa.IsReadOnly) return;
        var sel = caixa.Document.Selection;
        var pf = sel.ParagraphFormat;
        DefinirLista(pf, tipo);
        sel.ParagraphFormat = pf;
        caixa.Focus(FocusState.Programmatic);
        Sincronizar();
        Mudou?.Invoke();
    }

    static void DefinirLista(ITextParagraphFormat pf, MarkerType tipo)
    {
        pf.ListType = tipo;
        if (tipo == MarkerType.None) { pf.SetIndents(0, 0, 0); return; }
        pf.ListStart = 1;
        pf.ListStyle = tipo == MarkerType.Bullet ? MarkerStyle.Plain : MarkerStyle.Period;
        pf.ListTab = 14;
        pf.SetIndents(-14, 18, 0);
    }

    void LimparFormatacao() => Formatar(f =>
    {
        f.Bold = f.Italic = f.Strikethrough = FormatEffect.Off;
        f.Underline = UnderlineType.None;
        f.Size = (float)tamanhoBase;
        f.BackgroundColor = Colors.Transparent;
    });

    /// <summary>Colar só o texto: fontes, cores e estilos de outros programas não entram no despacho.</summary>
    async void ColarSoTexto(object sender, TextControlPasteEventArgs e)
    {
        e.Handled = true;
        if (caixa.IsReadOnly) return;
        try
        {
            var conteudo = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
            if (!conteudo.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)) return;
            var selecao = caixa.Document.Selection;
            var limites = (selecao.StartPosition, selecao.EndPosition);
            var texto = await conteudo.GetTextAsync();
            if (caixa.IsReadOnly || !caixa.IsLoaded || limites != (selecao.StartPosition, selecao.EndPosition)) return;
            caixa.Document.Selection.SetText(TextSetOptions.None, texto.ReplaceLineEndings("\r"));
            caixa.Document.Selection.Collapse(false);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException) { /* área de transferência ocupada */ }
    }

    /// <summary>Os atalhos do Word, tratados aqui (os nativos da caixa estão desligados): a barra acompanha cada mudança.</summary>
    void Atalhos(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && (AguardandoIa || !embutido))
        {
            e.Handled = true;
            if (AguardandoIa) CancelarIa();
            else Descartar?.Invoke();
            return;
        }
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!ctrl) return;
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        Action? acao = (e.Key, shift) switch
        {
            (VirtualKey.B, false) => () => Formatar(f => f.Bold = Inverter(f.Bold)),
            (VirtualKey.I, false) => () => Formatar(f => f.Italic = Inverter(f.Italic)),
            (VirtualKey.U, false) => () => Formatar(f => f.Underline = f.Underline == UnderlineType.Single ? UnderlineType.None : UnderlineType.Single),
            (VirtualKey.L, false) => () => Alinhar(ParagraphAlignment.Left),
            (VirtualKey.E, false) => () => Alinhar(ParagraphAlignment.Center),
            (VirtualKey.R, false) => () => Alinhar(ParagraphAlignment.Right),
            (VirtualKey.J, false) => () => Alinhar(ParagraphAlignment.Justify),
            (VirtualKey.L, true) => () => Listar(caixa.Document.Selection.ParagraphFormat.ListType == MarkerType.Bullet ? MarkerType.None : MarkerType.Bullet),
            (VirtualKey.Z, false) => () => Historico(false),
            (VirtualKey.Y, false) or (VirtualKey.Z, true) => () => Historico(true),
            (VirtualKey.Space, false) => LimparFormatacao,
            (VirtualKey.Enter, false) when !embutido => () => Confirmar?.Invoke(),
            _ => null,
        };
        if (acao is null) return;
        e.Handled = true;
        if (!caixa.IsReadOnly) acao();
    }

    /// <summary>A barra mostra o formato do ponto do cursor (ou da seleção).</summary>
    void Sincronizar()
    {
        sincronizando = true;
        try
        {
            var f = caixa.Document.Selection.CharacterFormat;
            negrito.IsChecked = f.Bold == FormatEffect.On;
            italico.IsChecked = f.Italic == FormatEffect.On;
            sublinhado.IsChecked = f.Underline is not (UnderlineType.None or UnderlineType.Undefined);
            tachado.IsChecked = f.Strikethrough == FormatEffect.On;
            var t = f.Size > 0 ? Math.Round(f.Size * 2) / 2 : tamanhoBase;
            tamanho.Text = t.ToString(CultureInfo.GetCultureInfo("pt-BR"));
            var a = caixa.Document.Selection.ParagraphFormat.Alignment;
            var i = a switch { ParagraphAlignment.Center => 1, ParagraphAlignment.Right => 2, ParagraphAlignment.Justify => 3, _ => 0 };
            for (var k = 0; k < alinhamentos.Length; k++) alinhamentos[k].IsChecked = k == i;
            iconeLista.Glyph = Glifos.Lista;
        }
        finally { sincronizando = false; }
    }

    void Historico(bool refaz)
    {
        if (caixa.IsReadOnly) return;
        if (refaz && caixa.Document.CanRedo()) caixa.Document.Redo();
        else if (!refaz && caixa.Document.CanUndo()) caixa.Document.Undo();
        else return;
        caixa.Focus(FocusState.Programmatic);
        Sincronizar();
        AtualizarDesfazer();
        Mudou?.Invoke();
    }

    void AtualizarDesfazer()
    {
        desfazer.IsEnabled = caixa.Document.CanUndo();
        refazer.IsEnabled = caixa.Document.CanRedo();
    }

    // ---------- peças da barra ----------

    static Button BotaoIcone(string glifo, string nome, string descricao, string? atalho, Action acao)
    {
        var icone = new FontIcon { Glyph = glifo, FontSize = Tipografia.Glifo16 };
        AutomationProperties.SetAccessibilityView(icone, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var b = new Button { Content = icone, Width = MotorInterface.Altura, Height = MotorInterface.Altura, Padding = MotorInterface.SemRecuo, Style = (Style)Application.Current.Resources["PmvniBarraButtonStyle"] };
        AutomationProperties.SetName(b, nome);
        Dicas.Aplicar(b, nome, descricao, atalho);
        b.Click += (_, _) => acao();
        return b;
    }

    ToggleButton Alternar(string glifo, string nome, string descricao, string? atalho, Action<ITextCharacterFormat> mudar)
    {
        var t = NovoAlternador(new FontIcon { Glyph = glifo, FontSize = Tipografia.Glifo16 }, nome, descricao, atalho);
        t.Click += (_, _) => Formatar(mudar);
        return t;
    }

    ToggleButton AlternarAlinhamento(string? glifo, IconElement? desenho, string nome, string atalho, ParagraphAlignment a)
    {
        var t = NovoAlternador(desenho ?? new FontIcon { Glyph = glifo!, FontSize = Tipografia.Glifo16 }, nome, nome + " o parágrafo.", atalho);
        t.Click += (_, _) => Alinhar(a);
        return t;
    }

    static ToggleButton NovoAlternador(IconElement icone, string nome, string descricao, string? atalho)
    {
        AutomationProperties.SetAccessibilityView(icone, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        // Plano como os botões da barra; marcado, o fundo de destaque do app (o verde institucional).
        var t = new ToggleButton
        {
            Content = icone, Width = MotorInterface.Altura, Height = MotorInterface.Altura, Padding = MotorInterface.SemRecuo, VerticalAlignment = VerticalAlignment.Center,
            Background = Transparente, BorderThickness = MotorInterface.SemBorda,
        };
        AutomationProperties.SetName(t, nome);
        Dicas.Aplicar(t, nome, descricao, atalho);
        return t;
    }

    /// <summary>Quatro linhas do mesmo tamanho (o Segoe Fluent Icons não tem o ícone de justificar).</summary>
    static PathIcon IconeJustificado() => new()
    {
        Width = 16, Height = 16,
        Data = (Geometry)Microsoft.UI.Xaml.Markup.XamlBindingHelper.ConvertValue(typeof(Geometry),
            "M1,2.5 H15 V3.5 H1 Z M1,6 H15 V7 H1 Z M1,9.5 H15 V10.5 H1 Z M1,13 H15 V14 H1 Z"),
    };

    MenuFlyoutItem ItemLista(string texto, MarkerType tipo)
    {
        var i = new MenuFlyoutItem { Text = texto };
        Dicas.Aplicar(i, i.Text, tipo == MarkerType.None ? "Retira os marcadores ou números dos parágrafos selecionados." : "Formata os parágrafos selecionados com este estilo de lista.");
        if (tipo == MarkerType.Bullet) i.Icon = new FontIcon { Glyph = Glifos.Lista, FontSize = Tipografia.Glifo16 };
        i.Click += (_, _) => Listar(tipo);
        return i;
    }

    Flyout PaletaDeCores()
    {
        var grade = new StackPanel { Spacing = 8 };
        grade.Children.Add(new TextBlock { Text = "Cor do marca-texto", Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] });
        var linha = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var fly = new Flyout { Content = grade, Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        foreach (var c in Cores)
        {
            var amostra = new Border
            {
                Width = 20, Height = 20, CornerRadius = MotorInterface.RaioDetalhe, Background = new SolidColorBrush(Cor(c)),
                BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(60, 0, 0, 0)), BorderThickness = MotorInterface.Borda,
            };
            var b = new Button { Content = amostra, Width = MotorInterface.Altura, Height = MotorInterface.Altura, Padding = MotorInterface.SemRecuo, Style = (Style)Application.Current.Resources["PmvniBarraButtonStyle"] };
            AutomationProperties.SetName(b, "Marca-texto " + TextoRico.Nome(c).ToLower(CultureInfo.GetCultureInfo("pt-BR")));
            Dicas.Aplicar(b, TextoRico.Nome(c), "Realça o texto selecionado nesta cor.");
            var cor = c;
            b.Click += (_, _) => { fly.Hide(); Marcar(cor); };
            linha.Children.Add(b);
        }
        grade.Children.Add(linha);
        var icone = new FontIcon { Glyph = Glifos.NaoConfigurado, FontSize = Tipografia.Glifo16 };
        var sem = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { icone, new TextBlock { Text = "Sem marca-texto" } } },
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(sem, "Sem marca-texto");
        Dicas.Aplicar(sem, "Sem marca-texto", "Tira o realce do texto selecionado.");
        sem.Click += (_, _) => { fly.Hide(); Marcar(CorMarcaTexto.Nenhuma); };
        grade.Children.Add(sem);
        return fly;
    }

    void AtualizarCorAtual() => corAtual.Fill = new SolidColorBrush(Cor(marca));

    static Border Separador() => new()
    {
        Width = 1, Height = 20, Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
        Background = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
    };

    static Brush Transparente => (Brush)Application.Current.Resources["SubtleFillColorTransparentBrush"];

    // ---------- conversões ----------

    internal static Windows.UI.Color Cor(CorMarcaTexto c)
    {
        var (r, g, b) = TextoRico.Rgb(c);
        return Windows.UI.Color.FromArgb(255, r, g, b);
    }

    static ParagraphAlignment Alinhamento(AlinhamentoRico a) => a switch
    {
        AlinhamentoRico.Esquerda => ParagraphAlignment.Left,
        AlinhamentoRico.Centro => ParagraphAlignment.Center,
        AlinhamentoRico.Direita => ParagraphAlignment.Right,
        AlinhamentoRico.Justificado => ParagraphAlignment.Justify,
        _ => ParagraphAlignment.Undefined,
    };

    AlinhamentoRico Alinhamento(ParagraphAlignment a) => a switch
    {
        ParagraphAlignment.Left => AlinhamentoBase == AlinhamentoRico.Esquerda ? AlinhamentoRico.Padrao : AlinhamentoRico.Esquerda,
        ParagraphAlignment.Center => AlinhamentoBase == AlinhamentoRico.Centro ? AlinhamentoRico.Padrao : AlinhamentoRico.Centro,
        ParagraphAlignment.Right => AlinhamentoBase == AlinhamentoRico.Direita ? AlinhamentoRico.Padrao : AlinhamentoRico.Direita,
        ParagraphAlignment.Justify => AlinhamentoBase == AlinhamentoRico.Justificado ? AlinhamentoRico.Padrao : AlinhamentoRico.Justificado,
        _ => AlinhamentoRico.Padrao,
    };

    /// <summary>O alinhamento do parágrafo no modelo: a caixa abre com ele, e mantê-lo não conta como formatação.</summary>
    public AlinhamentoRico AlinhamentoBase { get; init; } = AlinhamentoRico.Esquerda;

    static double? Numero(string? s) =>
        double.TryParse((s ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v > 0 ? v : null;
}
