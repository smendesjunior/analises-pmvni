using System.Globalization;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Pmvni.Composicao.Figuras;
using Pmvni.Revisao;
using Windows.System;
using Windows.UI;

namespace Pmvni.App;

/// <summary>Ferramenta ativa do editor de figura.</summary>
internal enum FerramentaFigura { Selecionar, Regiao, Seta, Texto, Remover }

/// <summary>Editor de marcações de uma figura (Etapa 4, especificação §9). Faixa com Concluir e as abas Marcações e Exibir sobre a
/// imagem, a camada de marcações desenhada em XAML por cima da imagem (que nunca é alterada) e, ao lado, os textos da figura e a lista das
/// marcações com a legenda e o vínculo aos itens. Cada gesto concluído vira um comando da janela principal (histórico, desfazer/refazer,
/// recomposição das folhas); durante o arrasto só a tela do editor muda. A geometria é a mesma do SVG do relatório
/// (<see cref="GeometriaFigura"/>), então o que se vê aqui é o que sai no A4 e no PDF.</summary>
internal sealed partial class JanelaFigura : Window
{
    static readonly Color Vermelho = Color.FromArgb(255, 0xC0, 0, 0);

    readonly IHostFiguras host;
    readonly SessaoEdicao sessao;
    string figuraId;
    readonly PainelMiniaturas miniaturas = new("figuras.miniaturas");
    (string Id, string Imagem, string Titulo)[] figurasDaLista = [];
    bool trocandoFigura;

    // ---------- controles ----------
    readonly TextBlock tituloPrancha = new() { Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"], TextWrapping = TextWrapping.Wrap };
    readonly TextBlock modoAtual = new() { Text = "Selecionar", Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] };
    readonly Grid raiz = new();
    readonly ScrollViewer rolagem = new() { ZoomMode = ZoomMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinZoomFactor = .1f, MaxZoomFactor = 8 };
    readonly Grid superficie = new() { Background = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Image imagem = new() { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly Canvas camada = new() { Background = new SolidColorBrush(Colors.Transparent) };
    readonly Dictionary<FerramentaFigura, AppBarToggleButton> botoes = new();
    readonly InfoBar avisoGravadas = new() { Severity = InfoBarSeverity.Informational, IsClosable = false, Title = "Marcações gravadas na imagem" };
    const string TituloErroImagem = "Não foi possível carregar a imagem";
    readonly InfoBar avisoErro = new() { Severity = InfoBarSeverity.Warning, IsClosable = true, Title = "A alteração não foi aplicada" };
    readonly TextBox caixaPrancha = new() { Header = "Prancha", TextWrapping = TextWrapping.Wrap };
    readonly TextBox caixaTitulo = new() { Header = "Título da figura", TextWrapping = TextWrapping.Wrap };
    readonly TextBox caixaFonte = new() { Header = "Fonte", TextWrapping = TextWrapping.Wrap };
    readonly TextBox caixaLegenda = new() { Header = "Legenda geral", TextWrapping = TextWrapping.Wrap, PlaceholderText = "Descreva a figura sem indicações" };
    readonly ListView listaMarcacoes = new() { SelectionMode = ListViewSelectionMode.Single, MaxHeight = 150 };
    readonly TextBlock resumoMarcacoes = new() { TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] };
    readonly StackPanel painelMarcacao = new() { Spacing = 8 };
    readonly TextBlock tituloMarcacao = new() { TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] };
    readonly TextBox caixaElemento = new() { Header = RotuloCampo("Título da indicação"), TextWrapping = TextWrapping.Wrap };
    readonly TextBox caixaTexto = new() { Header = RotuloCampo(""), TextWrapping = TextWrapping.Wrap };
    readonly Button botaoRemover = new() { Content = "Remover marcação" };
    // Um botão desabilitado não mostra dica: o motivo de não poder remover fica escrito embaixo dele.
    readonly TextBlock motivoRemover = new() { TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["PmvniAjusteAjuda"], Visibility = Visibility.Collapsed };
    readonly TextBlock estado = new() { HorizontalAlignment = HorizontalAlignment.Left, TextAlignment = TextAlignment.Left, Style = (Style)Application.Current.Resources["PmvniAjusteAjuda"] };
    readonly AppBarButton botaoDesfazer = new() { Icon = new FontIcon { Glyph = Glifos.Desfazer, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Desfazer" };
    readonly AppBarButton botaoRefazer = new() { Icon = new FontIcon { Glyph = Glifos.Refazer, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Refazer" };
    readonly AppBarButton botaoInserir = new() { Icon = new FontIcon { Glyph = Glifos.Recortar, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Novo recorte" };
    readonly AppBarButton botaoVincular = new() { Icon = new FontIcon { Glyph = Glifos.Anexar, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Vincular item" };
    readonly AppBarButton enquadrar = new() { Icon = new FontIcon { Glyph = Glifos.Regiao, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Enquadrar indicação" };
    readonly AppBarToggleButton original = new() { Icon = new FontIcon { Glyph = Glifos.Original, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Imagem original" };
    readonly CheckBox proximoVinculo = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(14, 0, 14, 4) };
    readonly TextBlock textoZoom = new() { Text = "100%", Style = (Style)Application.Current.Resources["PmvniRotuloFaixa"], MinWidth = 44, TextAlignment = TextAlignment.Center };

    // ---------- estado ----------
    FiguraRevisao? figura;
    MedidasFigura? medidas;
    string? imagemCarregada;
    string? selecionada;
    FerramentaFigura ferramenta = FerramentaFigura.Selecionar;
    bool preenchendo, aplicando, fechada;
    readonly SemaphoreSlim filaEdicoes = new(1, 1);
    int edicoesPendentes;
    // arrasto em curso
    readonly GestoFigura gesto = new();
    Rectangle? retanguloNovo;

    /// <param name="ferramentaInicial">Ferramenta ativa ao abrir (2026-11-29: a escolhida em "Indicação na figura" na janela do recorte).</param>
    public JanelaFigura(IHostFiguras host, SessaoEdicao sessao, string figuraId, FerramentaFigura ferramentaInicial = FerramentaFigura.Selecionar,
        string? itemInicial = null)
    {
        this.host = host;
        this.sessao = sessao;
        this.figuraId = figuraId;
        proximoVinculo.Tag = itemInicial;
        proximoVinculo.IsChecked = itemInicial is not null;
        MainWindow.AplicarIconeDaJanela(this);
        Title = "Editar figura — Editor de Relatórios PMVNI";
        Montar();
        SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
        Content = raiz;
        Baloes.Instalar(this);
        raiz.RequestedTheme = host.TemaAtual;
        sessao.Revisao.Registrado += AoRegistrar;
        sessao.TravaMudou += AoMudarTrava;
        AppWindow.Closing += (janela, e) =>
        {
            if (fechada || host.Sessao != sessao || sessao.SomenteLeitura) return;
            if (alterandoDisposicao) { e.Cancel = true; return; }
            if (FocoEmTexto()) rolagem.Focus(FocusState.Programmatic);
            if (edicoesPendentes == 0) return;
            e.Cancel = true;
            _ = ConcluirAsync();
        };
        Closed += (_, _) =>
        {
            fechada = true;
            miniaturas.Fechar();
            sessao.Revisao.Registrado -= AoRegistrar;
            sessao.TravaMudou -= AoMudarTrava;
            if (desenhoPendente) CompositionTarget.Rendering -= DesenharNoQuadro;
        };
        raiz.Loaded += (_, _) => PainelPrancha.Dimensionar(this);
        Atualizar();
        if (ferramentaInicial != FerramentaFigura.Selecionar) Escolher(ferramentaInicial);
    }

    static TextBlock RotuloCampo(string texto) => new()
    {
        Text = texto, TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None,
    };

    internal void ConferirFerramentasParaCaptura()
    {
        if (rolagem.ZoomFactor != 1f) throw new InvalidOperationException("A figura não abriu em 100%.");
        var original = ferramenta;
        var mensagem = estado.Text;
        var aberto = avisoErro.IsOpen;
        var titulo = avisoErro.Title;
        var erro = avisoErro.Message;
        try
        {
            var estiloDaFaixa = (Style)Application.Current.Resources[Pilulas.EstiloNaFaixa];
            if (botoes.Values.Append(this.original).Any(b => b.Style != estiloDaFaixa))
                throw new InvalidOperationException("As ferramentas das abas Marcações e Exibir devem usar o alternador da faixa.");
            foreach (var f in new[] { FerramentaFigura.Selecionar, FerramentaFigura.Regiao, FerramentaFigura.Seta, FerramentaFigura.Texto })
            {
                Escolher(f);
                if (botoes[f].IsChecked != true || botoes.Values.Count(b => b.IsChecked == true) != 1 || modoAtual.Text != botoes[f].Label)
                    throw new InvalidOperationException("Ferramenta da figura sem identificação correta: " + f);
            }
            if (new[] { caixaPrancha, caixaTitulo, caixaFonte, caixaElemento, caixaTexto }.Any(c => c.TextWrapping != TextWrapping.Wrap))
                throw new InvalidOperationException("Há uma caixa da figura sem quebra de linha.");
        }
        finally
        {
            Escolher(original);
            estado.Text = mensagem;
            avisoErro.Title = titulo;
            avisoErro.Message = erro;
            avisoErro.IsOpen = aberto;
        }
    }

    public string Figura => figuraId;
    internal bool TemEdicoesPendentes => edicoesPendentes > 0 || alterandoDisposicao;
    internal bool PertenceASessao(SessaoEdicao atual) => sessao == atual;

    internal async Task ConferirFechamentoParaCapturaAsync(Func<Task<bool>> tentarFechar)
    {
        // Simula a legenda que aguarda outra edição local. Reaplicar o título preserva a figura de teste.
        if (figura is not { } atual || !filaEdicoes.Wait(0)) throw new InvalidOperationException("O editor da figura está ocupado.");
        Task<bool> pendente;
        try
        {
            pendente = AplicarAsync(new DefinirTextoFigura(figuraId, "titulo", atual.TextoBase("titulo")));
            if (await tentarFechar()) throw new InvalidOperationException("O relatório fechou com uma edição de figura pendente.");
        }
        finally { filaEdicoes.Release(); }
        if (!await pendente || fechada || TemEdicoesPendentes)
            throw new InvalidOperationException("A edição da figura não prosseguiu depois da tentativa de fechar.");
    }

    void AoRegistrar(RegistroHistorico _) => DispatcherQueue.TryEnqueue(() => { if (!aplicando) Atualizar(); });

    void AoMudarTrava() => DispatcherQueue.TryEnqueue(Atualizar);

    async Task ConcluirAsync()
    {
        // A perda de foco pode ter enfileirado a legenda depois de um vínculo ainda em recomposição.
        var aguardou = edicoesPendentes > 0;
        await filaEdicoes.WaitAsync();
        filaEdicoes.Release();
        if (!fechada && (!aguardou || !avisoErro.IsOpen)) Close();
    }

    // ---------- montagem ----------

    void Montar()
    {
        raiz.Style = (Style)Application.Current.Resources["PmvniFundoJanelaStyle"]; // segue o RequestedTheme da janela, não o do Windows
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raiz.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raiz.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var colunaDetalhes = new ColumnDefinition();
        raiz.ColumnDefinitions.Add(colunaDetalhes);
        var linhaDetalhes = new RowDefinition { Height = new GridLength(0) };
        raiz.RowDefinitions.Insert(2, linhaDetalhes);

        // Barra de ferramentas
        // Faixa com as ferramentas de uso frequente e uma aba para inspecionar a imagem.
        // "Remover" deixou de ser ferramenta: a marcação selecionada sai pelo botão do painel ou pela tecla Del (eram três caminhos).
        var barra = new CommandBar { DefaultLabelPosition = CommandBarDefaultLabelPosition.Right, IsDynamicOverflowEnabled = true, HorizontalAlignment = HorizontalAlignment.Left };
        botaoInserir.Click += (_, _) => host.AbrirRecortePrancha(figuraId);
        barra.PrimaryCommands.Add(botaoInserir);
        barra.PrimaryCommands.Add(new AppBarSeparator());
        Botao(barra, FerramentaFigura.Selecionar, Glifos.Selecionar, "Selecionar", "Selecionar, mover e redimensionar marcações (arraste as alças)");
        Botao(barra, FerramentaFigura.Regiao, Glifos.Regiao, "Região", "Arraste um retângulo sobre o elemento: caixa vermelha, seta e número");
        Botao(barra, FerramentaFigura.Seta, Glifos.Avancar, "Seta", "Clique no ponto que a seta deve indicar: seta e número");
        Botao(barra, FerramentaFigura.Texto, Glifos.Texto, "Texto", "Clique onde o texto deve ficar e escreva no painel ao lado");
        barra.PrimaryCommands.Add(new AppBarSeparator());
        botaoVincular.Click += (_, _) => BuscarItem();
        AutomationNome(botaoVincular, botaoVincular.Label);
        Dicas.Aplicar(botaoVincular, botaoVincular.Label, "Localiza itens por número, título ou providência para a indicação selecionada.", "Ctrl+F");
        barra.PrimaryCommands.Add(botaoVincular);
        barra.PrimaryCommands.Add(new AppBarSeparator());
        botaoDesfazer.Click += async (_, _) => await HistoricoAsync(false);
        botaoRefazer.Click += async (_, _) => await HistoricoAsync(true);
        barra.PrimaryCommands.Add(botaoDesfazer);
        barra.PrimaryCommands.Add(botaoRefazer);
        var menos = new AppBarButton { Icon = new FontIcon { Glyph = Glifos.Diminuir, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Diminuir o zoom", LabelPosition = CommandBarLabelPosition.Collapsed };
        var mais = new AppBarButton { Icon = new FontIcon { Glyph = Glifos.Aumentar, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Aumentar o zoom", LabelPosition = CommandBarLabelPosition.Collapsed };
        var ajustar = new AppBarButton { Icon = new FontIcon { Glyph = Glifos.PaginaInteira, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Figura inteira" };
        foreach (var botao in new[] { botaoInserir, botaoDesfazer, botaoRefazer, menos, mais, ajustar })
            AutomationNome(botao, botao.Label);
        Dicas.Aplicar(menos, menos.Label, "Diminui o zoom da figura.");
        Dicas.Aplicar(mais, mais.Label, "Aumenta o zoom da figura.");
        Dicas.Aplicar(ajustar, ajustar.Label, "Ajusta o zoom para a figura inteira caber na janela.");
        menos.Click += (_, _) => rolagem.ChangeView(null, null, Math.Max(rolagem.MinZoomFactor, rolagem.ZoomFactor / 1.25f));
        mais.Click += (_, _) => rolagem.ChangeView(null, null, Math.Min(rolagem.MaxZoomFactor, rolagem.ZoomFactor * 1.25f));
        ajustar.Click += (_, _) => AjustarZoom();
        barra.PrimaryCommands.Add(new AppBarSeparator());
        barra.PrimaryCommands.Add(menos);
        barra.PrimaryCommands.Add(new AppBarElementContainer { Content = textoZoom, VerticalContentAlignment = VerticalAlignment.Center });
        barra.PrimaryCommands.Add(mais);
        barra.PrimaryCommands.Add(ajustar);
        var concluir = new Button { Content = "Concluir" };
        IconeDeAcao.SetGlifo(concluir, Glifos.Concluido);
        FaixaDeOpcoes.ComoComandoDaFaixa(concluir, destaque: true);
        AutomationNome(concluir, "Concluir");
        Dicas.Aplicar(concluir, "Concluir", "Fecha o editor. As alterações já ficam no relatório. Use Ctrl+Z na janela principal para desfazer.");
        concluir.Click += async (_, _) =>
        {
            concluir.Focus(FocusState.Programmatic);
            await ConcluirAsync();
        };
        var faixa = MontarFaixa(barra, concluir);
        Grid.SetColumnSpan(faixa, 2);
        raiz.Children.Add(faixa);
        estado.TextWrapping = TextWrapping.Wrap;
        estado.Margin = new Thickness(12, 8, 12, 8);
        Grid.SetRow(estado, 3);
        Grid.SetColumnSpan(estado, 2);
        raiz.Children.Add(estado);

        // Superfície: imagem + camada de marcações (mesmas coordenadas: pixels da figura composta)
        superficie.Children.Add(imagem);
        superficie.Children.Add(camada);
        rolagem.Content = superficie;
        // Focável: o clique na imagem tira o foco das caixas de texto (grava o que foi digitado) e deixa o Del chegar ao editor.
        rolagem.IsTabStop = true;
        rolagem.UseSystemFocusVisuals = false;
        rolagem.Style = (Style)Application.Current.Resources["PmvniRolagemFundoStyle"];
        var faixaPrancha = new Grid { ColumnSpacing = 12 };
        faixaPrancha.ColumnDefinitions.Add(new ColumnDefinition());
        faixaPrancha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        faixaPrancha.Children.Add(new ScrollViewer
        {
            Content = tituloPrancha, MaxHeight = 92, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        });
        Grid.SetColumn(modoAtual, 1);
        faixaPrancha.Children.Add(modoAtual);
        var desenho = PainelPrancha.Quadro(faixaPrancha, MontarPrevia(), Glifos.Recortar);
        desenho.Margin = new Thickness(6);
        var area = miniaturas.AoLadoDe(desenho);
        Grid.SetRow(area, 1);
        raiz.Children.Add(area);
        miniaturas.Escolheu += async indice => await TrocarFiguraAsync(indice);
        // As alças têm tamanho fixo na tela: redesenha ao terminar uma mudança de zoom.
        // Conserva o ajuste à janela ao empilhar o painel, sem substituir o zoom manual.
        rolagem.SizeChanged += (_, _) =>
        {
            if (Math.Abs(rolagem.ZoomFactor - zoomAjustado) < .001f)
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (!fechada && Math.Abs(rolagem.ZoomFactor - zoomAjustado) < .001f) AjustarZoom();
                });
        };
        rolagem.ViewChanged += (_, e) =>
        {
            textoZoom.Text = rolagem.ZoomFactor.ToString("P0", CultureInfo.CurrentCulture);
            if (!e.IsIntermediate && !gesto.Ativo) Desenhar();
        };
        camada.PointerPressed += AoPressionar;
        camada.PointerMoved += AoMover;
        camada.PointerReleased += AoSoltar;
        camada.PointerCanceled += (_, _) => CancelarArrasto();
        // 2026-11-29: perder a captura com o botão ainda apertado não cancela mais o arrasto (o AoMover descarta se o botão já foi solto).
        camada.PointerCaptureLost += (_, e) => { if (gesto.Ativo && !e.GetCurrentPoint(camada).Properties.IsLeftButtonPressed) CancelarArrasto(); };

        // Painel lateral
        var painel = new StackPanel { Spacing = 12, Padding = new Thickness(16) };
        painel.Children.Add(AcoesDeDisposicao());
        var dados = new StackPanel { Spacing = 8 };
        dados.Children.Add(caixaPrancha);
        dados.Children.Add(caixaTitulo);
        dados.Children.Add(caixaLegenda);
        dados.Children.Add(caixaFonte);
        painel.Children.Add(new Expander { Header = RotuloCampo("Dados e legenda da figura"), Padding = MotorInterface.SemRecuo, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = dados });
        LigarTextoFigura(caixaPrancha, "prancha");
        LigarTextoFigura(caixaTitulo, "titulo");
        LigarTextoFigura(caixaLegenda, "texto");
        LigarTextoFigura(caixaFonte, "fonte");
        painel.Children.Add(resumoMarcacoes);
        painel.Children.Add(avisoGravadas);
        listaMarcacoes.SelectionChanged += (_, _) =>
        {
            if (preenchendo) return;
            selecionada = (listaMarcacoes.SelectedItem as FrameworkElement)?.Tag as string;
            Desenhar();
            PreencherMarcacao();
        };
        AutomationNome(listaMarcacoes, "Marcações da figura");
        painel.Children.Add(listaMarcacoes);
        painelMarcacao.Children.Add(tituloMarcacao);
        AutomationNome(caixaElemento, ((TextBlock)caixaElemento.Header).Text);
        painelMarcacao.Children.Add(caixaElemento);
        painelMarcacao.Children.Add(caixaTexto);
        painelMarcacao.Children.Add(MontarVinculos());
        painelMarcacao.Children.Add(botaoRemover);
        painelMarcacao.Children.Add(motivoRemover);
        LigarLegenda(caixaElemento, elemento: true);
        LigarLegenda(caixaTexto, elemento: false);
        IconeDeAcao.SetGlifo(botaoRemover, Glifos.Excluir);
        botaoRemover.Click += async (_, _) => { if (selecionada is { } s) await AplicarAsync(new ExcluirMarcacao(figuraId, s)); };
        painel.Children.Add(painelMarcacao);
        var lateral = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        // A recusa fica fixa no alto da coluna, fora da rolagem: dentro dela, ficava escondida quando o painel estava rolado até o
        // "Remover marcação" e a alteração parecia simplesmente não acontecer.
        var coluna = new Grid { Style = (Style)Application.Current.Resources["PmvniPainelLateral"], Margin = new Thickness(6) };
        var alca = new AlcaDeLargura { Borda = HorizontalAlignment.Left, Minimo = 280, Maximo = 620, Chave = "figuras.dados" };
        alca.Ligar(coluna, 350, Dispor);
        coluna.Children.Add(alca);
        coluna.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        coluna.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        avisoErro.Margin = new Thickness(16, 12, 16, 0);
        coluna.Children.Add(avisoErro);
        Grid.SetRow(lateral, 1);
        lateral.Content = painel;
        coluna.Children.Add(lateral);
        Grid.SetRow(coluna, 1);
        Grid.SetColumn(coluna, 1);
        raiz.Children.Add(coluna);

        // Em meia tela a coluna fica abaixo da figura, com rolagem própria para as legendas.
        raiz.SizeChanged += (_, _) => Dispor();
        void Dispor()
        {
            var estreita = raiz.ActualWidth < 760;
            alca.Visibility = estreita ? Visibility.Collapsed : Visibility.Visible;
            coluna.Width = estreita ? double.NaN : Math.Min(alca.Preferida, raiz.ActualWidth * .44);
            colunaDetalhes.Width = estreita ? new GridLength(0) : GridLength.Auto;
            linhaDetalhes.Height = estreita ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetRow(coluna, estreita ? 2 : 1);
            Grid.SetColumn(coluna, estreita ? 0 : 1);
        }

        // Teclado: Delete remove; Esc volta a Selecionar; Ctrl+Z / Ctrl+Y.
        raiz.KeyDown += async (_, e) =>
        {
            if (FocoEmTexto()) return;
            if (e.Key == VirtualKey.Delete && original.IsChecked != true && selecionada is { } s && figura?.Buscar(s) is { } m && !sessao.SomenteLeitura)
            {
                e.Handled = true;
                if (m.Gravada) estado.Text = TextoGravadaNaoSai;
                else await AplicarAsync(new ExcluirMarcacao(figuraId, s));
            }
            else if (e.Key == VirtualKey.Escape) { e.Handled = true; Escolher(FerramentaFigura.Selecionar); }
        };
        var desfazer = new KeyboardAccelerator { Key = VirtualKey.Z, Modifiers = VirtualKeyModifiers.Control };
        desfazer.Invoked += async (_, a) => { if (FocoEmTexto()) return; a.Handled = true; await HistoricoAsync(false); };
        var refazer = new KeyboardAccelerator { Key = VirtualKey.Y, Modifiers = VirtualKeyModifiers.Control };
        refazer.Invoked += async (_, a) => { if (FocoEmTexto()) return; a.Handled = true; await HistoricoAsync(true); };
        raiz.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden; // sem a dica automática "Ctrl+Z" solta sobre a janela
        raiz.KeyboardAccelerators.Add(desfazer);
        raiz.KeyboardAccelerators.Add(refazer);
        var buscar = new KeyboardAccelerator { Key = VirtualKey.F, Modifiers = VirtualKeyModifiers.Control };
        buscar.Invoked += (_, a) => { if (botaoVincular.IsEnabled) { a.Handled = true; BuscarItem(); } };
        raiz.KeyboardAccelerators.Add(buscar);
        Escolher(FerramentaFigura.Selecionar);
    }

    static void AutomationNome(FrameworkElement e, string nome) => Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(e, nome);

    Grid MontarFaixa(CommandBar barra, Button concluir)
    {
        var abas = new SelectorBar { Padding = MotorInterface.SemRecuo, MinHeight = 36, VerticalAlignment = VerticalAlignment.Center };
        var marcar = new SelectorBarItem { Text = "Marcações" };
        var exibir = new SelectorBarItem { Text = "Exibir" };
        Dicas.Aplicar(exibir, exibir.Text, "Mostra as opções de visualização da figura.");
        abas.Items.Add(marcar);
        abas.Items.Add(exibir);
        abas.SelectedItem = marcar;
        AutomationNome(abas, "Ferramentas da figura");
        var vista = new CommandBar { DefaultLabelPosition = CommandBarDefaultLabelPosition.Right,
            HorizontalAlignment = HorizontalAlignment.Left, IsDynamicOverflowEnabled = true,
            Background = new SolidColorBrush(Colors.Transparent), Visibility = Visibility.Collapsed };
        AppBarButton Acao(string nome, string glifo, string dica, Action acao)
        {
            var b = new AppBarButton { Label = nome, Icon = new FontIcon { Glyph = glifo,
                Style = (Style)Application.Current.Resources["PmvniIconeAcao"] } };
            AutomationNome(b, nome);
            Dicas.Aplicar(b, nome, dica);
            b.Click += (_, _) => acao();
            return b;
        }
        barra.PrimaryCommands.Insert(0, Acao("Miniaturas", Glifos.Painel, "Mostra ou recolhe as figuras do relatório.", miniaturas.Alternar));
        vista.PrimaryCommands.Add(Acao("Miniaturas", Glifos.Painel, "Mostra ou recolhe as figuras do relatório.", miniaturas.Alternar));
        vista.PrimaryCommands.Add(Acao("Figura inteira", Glifos.PaginaInteira, "Ajusta a figura à janela.", AjustarZoom));
        vista.PrimaryCommands.Add(Acao("100%", Glifos.Zoom, "Volta o zoom para 100%.", () => rolagem.ChangeView(null, null, 1f)));
        vista.PrimaryCommands.Add(enquadrar);
        Dicas.Aplicar(enquadrar, enquadrar.Label, "Amplia a região, a ponta da seta ou o texto selecionado.");
        enquadrar.Click += (_, _) => EnquadrarIndicacao();
        vista.PrimaryCommands.Add(new AppBarSeparator());
        AutomationNome(original, original.Label);
        Dicas.Aplicar(original, original.Label, "Oculta temporariamente as marcações editáveis para conferir o desenho original.");
        original.Click += (_, _) =>
        {
            CancelarArrasto();
            camada.Visibility = original.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
            modoAtual.Text = original.IsChecked == true ? original.Label : botoes[ferramenta].Label;
        };
        vista.PrimaryCommands.Add(original);
        PainelPrancha.EstilarComandos(barra);
        PainelPrancha.EstilarComandos(vista);
        abas.SelectionChanged += (_, _) =>
        {
            var mostrar = abas.SelectedItem == exibir;
            barra.Visibility = mostrar ? Visibility.Collapsed : Visibility.Visible;
            vista.Visibility = mostrar ? Visibility.Visible : Visibility.Collapsed;
            if (!mostrar)
            {
                original.IsChecked = false;
                camada.Visibility = Visibility.Visible;
                modoAtual.Text = botoes[ferramenta].Label;
            }
        };

        // Concluir permanece acessível nas duas abas. Os comandos que não couberem na janela passam ao menu da barra.
        var comandos = new Grid();
        comandos.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        comandos.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        comandos.ColumnDefinitions.Add(new ColumnDefinition());
        var separador = PainelPrancha.Separador();
        Grid.SetColumn(separador, 1);
        Grid.SetColumn(barra, 2);
        Grid.SetColumn(vista, 2);
        comandos.Children.Add(concluir);
        comandos.Children.Add(separador);
        comandos.Children.Add(barra);
        comandos.Children.Add(vista);
        return PainelPrancha.FaixaDaJanela("Editor de figuras", Glifos.Figuras, comandos, abas);
    }

    void EnquadrarIndicacao()
    {
        if (medidas is not { } m || selecionada is null || rolagem.ViewportWidth <= 0 || rolagem.ViewportHeight <= 0 ||
            GeometriaFigura.Calcular(m, MarcasAtuais()).FirstOrDefault(x => x.Marca.Id == selecionada) is not { } forma) return;
        var marca = forma.Marca;
        var centro = forma.Texto ?? forma.PontaSeta ?? m.ParaPixel(.5, .5);
        var (w, h) = forma.Texto.HasValue ? GeometriaFigura.TamanhoCaixaTexto(m, marca.Texto ?? "") : (m.Fonte * 5d, m.Fonte * 5d);
        if (forma.Caixa is { } caixa)
        {
            centro = new Ponto((caixa.X0 + caixa.X1) / 2, (caixa.Y0 + caixa.Y1) / 2);
            w = caixa.X1 - caixa.X0;
            h = caixa.Y1 - caixa.Y0;
        }
        var x0 = centro.X - w / 2;
        var y0 = centro.Y - h / 2;
        var x1 = centro.X + w / 2;
        var y1 = centro.Y + h / 2;
        if (forma.Numero is { } numero)
        {
            // A indicação inclui o número na margem, mesmo quando o alvo fica longe dele.
            x0 = Math.Min(x0, numero.X - m.Raio);
            y0 = Math.Min(y0, numero.Y - m.Raio);
            x1 = Math.Max(x1, numero.X + m.Raio);
            y1 = Math.Max(y1, numero.Y + m.Raio);
        }
        var v = VistaPrancha.Enquadrar(m.LarguraTotal, m.AlturaTotal, rolagem.ViewportWidth, rolagem.ViewportHeight,
            rolagem.MinZoomFactor, rolagem.MaxZoomFactor, x0 - m.Fonte, y0 - m.Fonte, x1 - x0 + 2 * m.Fonte, y1 - y0 + 2 * m.Fonte);
        rolagem.ChangeView(v.Horizontal, v.Vertical, v.Zoom, disableAnimation: true);
    }

    void Botao(CommandBar barra, FerramentaFigura f, string glifo, string texto, string dica)
    {
        var b = new AppBarToggleButton { Icon = new FontIcon { Glyph = glifo, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = texto };
        Dicas.Aplicar(b, texto, dica.EndsWith('.') ? dica : dica + ".");
        AutomationNome(b, texto);
        b.Click += (_, _) => Escolher(f);
        botoes[f] = b;
        barra.PrimaryCommands.Add(b);
    }

    void Escolher(FerramentaFigura f)
    {
        CancelarArrasto();
        ferramenta = f;
        modoAtual.Text = botoes.TryGetValue(f, out var botao) ? botao.Label : f.ToString();
        foreach (var (k, b) in botoes) b.IsChecked = k == f;
        if (f is FerramentaFigura.Regiao or FerramentaFigura.Seta && SemVagaDeNumero()) return;
        estado.Text = f switch
        {
            FerramentaFigura.Regiao => "Marcar região: arraste um retângulo sobre o elemento (ou clique nele para uma região padrão).",
            FerramentaFigura.Seta => "Seta: clique no ponto a indicar.",
            FerramentaFigura.Texto => "Texto: clique onde o texto deve ficar.",
            FerramentaFigura.Remover => "Remover: clique na marcação a tirar.",
            _ => "Selecionar: clique numa marcação; arraste o número, a caixa, os cantos ou a ponta da seta.",
        };
    }

    const string TextoGravadaNaoSai = "Esta marcação está desenhada na imagem recebida do kit: o número não sai do desenho, por isso não pode ser removida "
        + "nem movida. A legenda e os itens ligados continuam editáveis. Para refazer as marcações desta figura, use \"Inserir região da prancha\" "
        + "(o recorte vem limpo), marque de novo e exclua esta figura.";

    /// <summary>A figura já tem os 6 números do kit: avisa (fixo, no alto do painel) em vez de deixar o gesto ser recusado sem explicação.</summary>
    bool SemVagaDeNumero()
    {
        if (figura is null || CamadaFiguras.VagasNumeradas(figura) > 0) return false;
        var max = CamadaFiguras.MaximoNumeradas.ToString(CultureInfo.InvariantCulture);
        Avisar("Esta figura já tem " + max + " números",
            "O kit aceita no máximo " + max + " números por figura. Remova uma marcação nova, use Texto (não tem número) ou faça um recorte "
            + "de detalhe com \"Inserir região da prancha\".");
        return true;
    }

    /// <summary>Mostra o aviso fixo no alto do painel e repete o texto no rodapé.</summary>
    void Avisar(string titulo, string mensagem)
    {
        avisoErro.Title = titulo;
        avisoErro.Message = mensagem;
        avisoErro.IsOpen = true;
        estado.Text = titulo + ": " + mensagem;
    }

    void LigarTextoFigura(TextBox caixa, string campo)
    {
        async Task Gravar()
        {
            if (preenchendo || figura is null || figura.TextoBase(campo) == caixa.Text) return;
            await AplicarAsync(new DefinirTextoFigura(figuraId, campo, caixa.Text));
        }
        // O LostFocus pode chegar só depois do fechamento. Enfileire a edição durante a troca
        // de foco, antes de Concluir ou do X da janela consultar as edições pendentes.
        caixa.LosingFocus += async (_, _) => await Gravar();
        caixa.KeyDown += async (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; await Gravar(); } };
    }

    void LigarLegenda(TextBox caixa, bool elemento)
    {
        async Task Gravar()
        {
            if (preenchendo || caixa.Tag is not string id || figura?.Buscar(id) is not { } m) return;
            var atual = elemento ? CamadaFiguras.Legenda(sessao.Revisao.Projeto, m).Elemento : m.Texto;
            if (atual == caixa.Text) return;
            await AplicarAsync(elemento ? new DefinirLegenda(figuraId, m.Id, caixa.Text, null) : new DefinirLegenda(figuraId, m.Id, null, caixa.Text));
        }
        caixa.LosingFocus += async (_, _) => await Gravar();
        caixa.KeyDown += async (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; await Gravar(); } };
    }

    // ---------- estado vindo do projeto ----------

    /// <summary>Relê a figura do projeto (depois de qualquer comando, aqui ou na janela principal) e redesenha.</summary>
    void Atualizar()
    {
        if (fechada || edicoesPendentes > 0) return;
        if (host.Sessao != sessao) { Close(); return; }
        var p = sessao.Revisao.Projeto;
        var camadaFiguras = p.Figuras ?? CamadaFiguras.Inicial(p);
        figura = camadaFiguras.FirstOrDefault(f => f.Id == figuraId);
        var atuais = camadaFiguras.Where(f => f.Incluida).Select(f => (f.Id, f.Imagem, f.TextoBase("titulo"))).ToArray();
        if (!figurasDaLista.SequenceEqual(atuais))
        {
            figurasDaLista = atuais;
            miniaturas.Definir(atuais.Length, i => $"Figura {i + 1} · {atuais[i].Item3}", async (i, token) =>
            {
                var arquivo = Pmvni.Composicao.CaminhoImagem.Resolver(sessao.Recompositor.PastaTrabalho, atuais[i].Imagem, soNaPasta: true);
                return arquivo is null ? null : await File.ReadAllBytesAsync(arquivo, token);
            });
        }
        miniaturas.Selecionar(Array.FindIndex(atuais, f => f.Id == figuraId));
        var disponivel = figura is { Incluida: true };
        var somenteLeitura = sessao.SomenteLeitura || !disponivel;
        botaoDispor.IsEnabled = botaoDuplicar.IsEnabled = !somenteLeitura && !alterandoDisposicao;
        foreach (var b in botoes.Values) b.IsEnabled = !somenteLeitura;
        botaoInserir.IsEnabled = !sessao.SomenteLeitura;
        caixaPrancha.IsReadOnly = caixaTitulo.IsReadOnly = caixaFonte.IsReadOnly = caixaLegenda.IsReadOnly =
            caixaElemento.IsReadOnly = caixaTexto.IsReadOnly = somenteLeitura;
        botaoDesfazer.IsEnabled = !sessao.SomenteLeitura && sessao.Revisao.PodeDesfazer;
        botaoRefazer.IsEnabled = !sessao.SomenteLeitura && sessao.Revisao.PodeRefazer;
        var bloqueio = sessao.SomenteLeitura ? sessao.MotivoSomenteLeitura ?? "O relatório está aberto somente para leitura." : null;
        Dicas.Aplicar(botaoInserir, botaoInserir.Label, "Recorta um PDF do projeto e insere uma nova figura depois desta.", motivo: bloqueio);
        Dicas.Aplicar(botaoDesfazer, botaoDesfazer.Label, "Desfaz a última alteração do relatório.", "Ctrl+Z",
            botaoDesfazer.IsEnabled ? null : bloqueio ?? "Não há alterações para desfazer.");
        Dicas.Aplicar(botaoRefazer, botaoRefazer.Label, "Refaz a última alteração desfeita do relatório.", "Ctrl+Y",
            botaoRefazer.IsEnabled ? null : bloqueio ?? "Não há alterações para refazer.");
        if (figura is null || !figura.Incluida)
        {
            CancelarArrasto();
            estado.Text = "Esta figura não está mais no relatório (foi excluída ou desfeita).";
            camada.Children.Clear();
            imagem.Source = null;
            imagemCarregada = null;
            medidas = null;
            selecionada = null;
            preenchendo = true;
            try { listaMarcacoes.Items.Clear(); }
            finally { preenchendo = false; }
            painelMarcacao.Visibility = Visibility.Collapsed;
            previaNota.Visibility = proximoVinculo.Visibility = Visibility.Collapsed;
            botaoVincular.IsEnabled = false;
            enquadrar.IsEnabled = false;
            avisoGravadas.IsOpen = false;
            return;
        }
        tituloPrancha.Text = string.Join("   ·   ", new[] { figura.TextoBase("prancha"), figura.TextoBase("titulo") }.Where(t => !string.IsNullOrWhiteSpace(t)));
        Title = MotorFigurasRotulo(p) + " — editar marcações";
        try
        {
            if (imagemCarregada != figura.Imagem)
            {
                CarregarImagem(figura.Imagem);
                if (avisoErro.Title == TituloErroImagem) avisoErro.IsOpen = false;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            imagem.Source = null;
            imagemCarregada = null;
            medidas = null;
            camada.Children.Clear();
            avisoErro.Title = TituloErroImagem;
            avisoErro.Message = e.Message;
            avisoErro.IsOpen = true;
        }
        if (selecionada is not null && figura.Buscar(selecionada) is null) selecionada = null;
        var gravadas = figura.Marcacoes.Count(m => m.Gravada);
        avisoGravadas.IsOpen = gravadas > 0;
        avisoGravadas.Title = gravadas == 1 ? "Indicação 1 fixa" : $"Indicações 1 a {gravadas} fixas";
        avisoGravadas.Message = "Selecione na lista para editar a legenda e os vínculos.";
        var item = proximoVinculo.Tag as string;
        if (item is not null && p.NumeroAtual(item) is { } n)
        {
            proximoVinculo.Content = $"Vincular a próxima região ou seta ao item {n:00}";
            proximoVinculo.Visibility = Visibility.Visible;
        }
        else
        {
            if (item is not null) estado.Text = "O item escolhido saiu do relatório. A próxima indicação ficará sem vínculo.";
            proximoVinculo.Tag = null;
            proximoVinculo.Visibility = Visibility.Collapsed;
        }
        preenchendo = true;
        try
        {
            AtualizarTexto(caixaPrancha, figura.TextoBase("prancha"));
            AtualizarTexto(caixaTitulo, figura.TextoBase("titulo"));
            AtualizarTexto(caixaLegenda, figura.TextoBase("texto"));
            AtualizarTexto(caixaFonte, figura.TextoBase("fonte"));
            PreencherLista();
        }
        finally { preenchendo = false; }
        PreencherMarcacao();
        Desenhar();
    }

    async Task TrocarFiguraAsync(int indice)
    {
        if (trocandoFigura || fechada || host.Sessao != sessao || (uint)indice >= figurasDaLista.Length) return;
        var destino = figurasDaLista[indice].Id;
        trocandoFigura = true;
        try
        {
            if (FocoEmTexto()) rolagem.Focus(FocusState.Programmatic);
            var aguardou = edicoesPendentes > 0;
            await filaEdicoes.WaitAsync();
            filaEdicoes.Release();
            // A espera permite voltar a digitar na figura atual. Mudar o ID com um campo focado
            // levaria o texto anterior para a próxima figura quando esse campo perdesse o foco.
            if (fechada || host.Sessao != sessao || FocoEmTexto() || edicoesPendentes > 0 || aguardou && avisoErro.IsOpen ||
                !figurasDaLista.Any(f => f.Id == destino)) return;
            CancelarArrasto();
            selecionada = null;
            proximoVinculo.Tag = null;
            proximoVinculo.IsChecked = false;
            original.IsChecked = false;
            camada.Visibility = Visibility.Visible;
            avisoErro.IsOpen = false;
            figuraId = destino;
            Escolher(FerramentaFigura.Selecionar);
            Atualizar();
            rolagem.ChangeView(0, 0, null, disableAnimation: true);
        }
        finally { trocandoFigura = false; }
    }

    internal async Task ConferirMiniaturasAsync()
    {
        if (figurasDaLista.Length == 0) throw new InvalidOperationException("Lista de figuras vazia.");
        var atual = miniaturas.IndiceSelecionado;
        if (atual < 0 || figurasDaLista[atual].Id != figuraId) throw new InvalidOperationException("Miniatura inicial incorreta.");
        miniaturas.Alternar();
        if (miniaturas.Visibility != Visibility.Collapsed) throw new InvalidOperationException("A barra de figuras não recolheu.");
        miniaturas.Alternar();
        for (var i = 0; i < 100 && !miniaturas.TemImagem; i++) await Task.Delay(50);
        if (!miniaturas.TemImagem) throw new InvalidOperationException("A figura não tem miniatura.");
        miniaturas.ConferirGeometriaParaCaptura();
        if (figurasDaLista.Length < 2) return;
        foreach (var indice in new[] { (atual + 1) % figurasDaLista.Length, atual })
        {
            miniaturas.AcionarParaCaptura(indice);
            if (figuraId != figurasDaLista[indice].Id || miniaturas.IndiceSelecionado != indice ||
                selecionada is not null || rolagem.ZoomFactor != 1f)
                throw new InvalidOperationException("A navegação por figuras perdeu a seleção ou o zoom.");
        }
    }

    internal async Task ConferirRetomadaDoTituloAsync()
    {
        if (figurasDaLista.Length < 2) return;
        var anterior = figuraId;
        var indice = miniaturas.IndiceSelecionado;
        if (!filaEdicoes.Wait(0)) throw new InvalidOperationException("Fila de edição da figura ocupada.");
        Task troca;
        try
        {
            troca = TrocarFiguraAsync((indice + 1) % figurasDaLista.Length);
            if (troca.IsCompleted || !caixaTitulo.Focus(FocusState.Programmatic))
                throw new InvalidOperationException("Não foi possível retomar a edição enquanto a troca aguardava.");
        }
        finally { filaEdicoes.Release(); }
        await troca;
        if (figuraId != anterior || miniaturas.IndiceSelecionado != indice || !FocoEmTexto())
            throw new InvalidOperationException("A troca de figura interrompeu a edição retomada.");
    }

    static void AtualizarTexto(TextBox caixa, string texto)
    {
        // Uma recomposição de outra alteração não pode apagar o campo que ainda está sendo digitado.
        if (caixa.FocusState == FocusState.Unfocused && caixa.Text != texto) caixa.Text = texto;
    }

    bool FocoEmTexto()
    {
        if (raiz.XamlRoot is null) return false;
        for (var alvo = FocusManager.GetFocusedElement(raiz.XamlRoot) as DependencyObject; alvo is not null; alvo = VisualTreeHelper.GetParent(alvo))
            if (alvo is TextBox) return true;
        return false;
    }

    string MotorFigurasRotulo(Projeto p)
    {
        var n = 0;
        foreach (var f in (p.Figuras ?? CamadaFiguras.Inicial(p)).Where(x => x.Incluida))
        {
            n++;
            if (f.Id == figuraId) return "Figura " + n.ToString(CultureInfo.InvariantCulture);
        }
        return "Figura";
    }

    void CarregarImagem(string chave)
    {
        var caminho = Pmvni.Composicao.CaminhoImagem.Resolver(sessao.Recompositor.PastaTrabalho, chave, soNaPasta: true)
            ?? throw new InvalidOperationException("O arquivo da imagem não pertence ao relatório.");
        var bytes = File.ReadAllBytes(caminho);
        var tam = TamanhoImagem.Ler(bytes) ?? throw new InvalidOperationException("Não foi possível ler o tamanho da imagem da figura.");
        medidas = MedidasFigura.De(tam.Largura, tam.Altura);
        superficie.Width = medidas.LarguraTotal;
        superficie.Height = medidas.AlturaTotal;
        camada.Width = medidas.LarguraTotal;
        camada.Height = medidas.AlturaTotal;
        imagem.Width = medidas.LarguraImagem;
        imagem.Height = medidas.AlturaImagem;
        imagem.Margin = new Thickness(medidas.Margem, 0, 0, 0);
        var bmp = new BitmapImage();
        using (var fluxo = new MemoryStream(bytes))
            bmp.SetSource(fluxo.AsRandomAccessStream());
        imagem.Source = bmp;
        imagemCarregada = chave;
        // O ScrollViewer abre em 100%. Atualizar a imagem durante a edição conserva o zoom da janela.
    }

    float zoomAjustado;

    void AjustarZoom()
    {
        if (fechada || medidas is null || rolagem.ViewportWidth <= 0 || rolagem.ViewportHeight <= 0) return;
        var z = (float)Math.Min(rolagem.ViewportWidth / medidas.LarguraTotal, rolagem.ViewportHeight / medidas.AlturaTotal) * .96f;
        zoomAjustado = Math.Clamp(z, rolagem.MinZoomFactor, rolagem.MaxZoomFactor);
        rolagem.ChangeView(0, 0, zoomAjustado, disableAnimation: true);
    }

    void PreencherLista()
    {
        listaMarcacoes.Items.Clear();
        if (figura is null) return;
        var numeradas = CamadaFiguras.Numeradas(figura);
        var numeros = numeradas.ToDictionary(x => x.Marcacao.Id, x => x.Numero, StringComparer.Ordinal);
        resumoMarcacoes.Text = figura.Marcacoes.Count == 0 ? "Use Região, Seta ou Texto para começar" :
            $"Indicações · {numeradas.Count} de {CamadaFiguras.MaximoNumeradas}";
        var ordem = numeradas.Select(x => x.Marcacao).Concat(figura.Marcacoes.Where(m => !m.Numerada));
        foreach (var m in ordem)
        {
            var linha = new Grid { ColumnSpacing = 8, Tag = m.Id, Padding = new Thickness(0, 4, 0, 4) };
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            linha.ColumnDefinitions.Add(new ColumnDefinition());
            var marca = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = new SolidColorBrush(m.Numerada ? Vermelho : Colors.Transparent),
                BorderBrush = new SolidColorBrush(Vermelho), BorderThickness = new Thickness(m.Numerada ? 0 : 1.5),
                Child = new TextBlock
                {
                    Text = m.Numerada && numeros.TryGetValue(m.Id, out var n) ? n.ToString(CultureInfo.InvariantCulture) : "T",
                    Foreground = new SolidColorBrush(m.Numerada ? Colors.White : Vermelho), FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 12,
                },
            };
            linha.Children.Add(marca);
            var legenda = CamadaFiguras.Legenda(sessao.Revisao.Projeto, m);
            var texto = m.Numerada ? legenda.Elemento : "Texto: " + m.Texto;
            var itens = m.Numerada && m.Itens.Length > 0 ? legenda.Itens + " · " : "";
            var rotulo = RotuloCampo(itens + texto);
            rotulo.VerticalAlignment = VerticalAlignment.Center;
            rotulo.TextAlignment = TextAlignment.Left;
            Grid.SetColumn(rotulo, 1);
            linha.Children.Add(rotulo);
            ToolTipService.SetToolTip(linha, new TextBlock { Text = itens + texto + (m.Numerada ? "\n" + legenda.Texto : ""), TextWrapping = TextWrapping.Wrap, MaxWidth = 380 });
            AutomationNome(linha, (m.Numerada && numeros.TryGetValue(m.Id, out var nn) ? "Marcação " + nn.ToString(CultureInfo.InvariantCulture) + ": " : "") + texto);
            listaMarcacoes.Items.Add(linha);
            if (m.Id == selecionada) listaMarcacoes.SelectedItem = linha;
        }
    }

    void PreencherMarcacao()
    {
        var m = selecionada is null ? null : figura?.Buscar(selecionada);
        painelMarcacao.Visibility = m is null ? Visibility.Collapsed : Visibility.Visible;
        botaoVincular.IsEnabled = m is { Numerada: true } && !sessao.SomenteLeitura;
        enquadrar.IsEnabled = m is { Gravada: false } && medidas is not null;
        previaNota.Visibility = painelVinculos.Visibility = m is { Numerada: true } ? Visibility.Visible : Visibility.Collapsed;
        if (m is null || figura is null) return;
        preenchendo = true;
        try
        {
            var numero = CamadaFiguras.Numero(figura, m.Id);
            tituloMarcacao.Text = m.Numerada ? "Marcação " + numero?.ToString(CultureInfo.InvariantCulture) + (m.Gravada ? " (gravada na imagem)" : "") : "Texto livre na imagem";
            caixaElemento.Visibility = m.Numerada ? Visibility.Visible : Visibility.Collapsed;
            var cabecalho = !m.Numerada ? "Texto escrito na imagem" : m.Itens.Length == 0 ? "Solução ou conferência" : "Observação da indicação";
            ((TextBlock)caixaTexto.Header).Text = cabecalho;
            AutomationNome(caixaTexto, cabecalho);
            caixaTexto.PlaceholderText = m.Numerada && m.Itens.Length > 0 ? "Complemento opcional" : "";
            var trocou = caixaTexto.Tag as string != m.Id;
            caixaElemento.Tag = caixaTexto.Tag = m.Id;
            var titulo = CamadaFiguras.Legenda(sessao.Revisao.Projeto, m).Elemento;
            if (trocou) { caixaElemento.Text = titulo; caixaTexto.Text = m.Texto; }
            else { AtualizarTexto(caixaElemento, titulo); AtualizarTexto(caixaTexto, m.Texto); }
            botaoRemover.IsEnabled = !m.Gravada && !sessao.SomenteLeitura;
            Dicas.Aplicar(botaoRemover, "Remover marcação", "Tira esta marcação da figura.", "Del",
                m.Gravada ? "O número está desenhado na imagem recebida e não sai dela." : null);
            motivoRemover.Text = m.Gravada ? TextoGravadaNaoSai : "";
            motivoRemover.Visibility = m.Gravada ? Visibility.Visible : Visibility.Collapsed;
            if (m.Numerada) PreencherVinculos(m, numero, trocou);
        }
        finally { preenchendo = false; }
    }

    // ---------- desenho da camada ----------

    IReadOnlyList<MarcaDesenho> MarcasAtuais()
    {
        if (figura is not { Incluida: true }) return Array.Empty<MarcaDesenho>();
        var lista = CamadaFiguras.Desenho(figura).ToList();
        if (gesto.Atual is { } atual) lista = lista.Select(x => x.Id == atual.Id ? atual : x).ToList();
        return lista;
    }

    double Escala => Math.Max(.05, rolagem.ZoomFactor);

    void Desenhar()
    {
        camada.Children.Clear();
        if (medidas is not { } m || figura is not { Incluida: true }) return;
        var formas = GeometriaFigura.Calcular(m, MarcasAtuais());
        var vermelho = new SolidColorBrush(Vermelho);
        var branco = new SolidColorBrush(Colors.White);

        foreach (var f in formas)
        {
            if (f.Caixa is not { } c) continue;
            var r = new Rectangle
            {
                Width = c.X1 - c.X0, Height = c.Y1 - c.Y0, RadiusX = f.RaioCaixa, RadiusY = f.RaioCaixa,
                Fill = new SolidColorBrush(Color.FromArgb(26, 0xC0, 0, 0)),
            };
            Canvas.SetLeft(r, c.X0);
            Canvas.SetTop(r, c.Y0);
            camada.Children.Add(r);
            var linhas = new PathGeometry();
            // Mesmo padrão do SVG impresso. Cada diagonal tem y - x constante nas coordenadas da figura.
            var passo = 9 * Math.Sqrt(2);
            for (var k = Math.Ceiling((c.Y0 - c.X1) / passo); k * passo < c.Y1 - c.X0; k++)
            {
                var delta = k * passo;
                var inicio = Math.Max(c.X0, c.Y0 - delta);
                var fim = Math.Min(c.X1, c.Y1 - delta);
                var diagonal = new PathFigure { StartPoint = new(inicio, inicio + delta), IsFilled = false };
                diagonal.Segments.Add(new LineSegment { Point = new(fim, fim + delta) });
                linhas.Figures.Add(diagonal);
            }
            camada.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = linhas, Stroke = vermelho, Opacity = .27,
                StrokeThickness = 1, IsHitTestVisible = false, Tag = "hachura" });
            foreach (var (cor, largura) in new[] { (branco, m.Halo), (vermelho, m.Traco) })
            {
                var contorno = new Rectangle { Width = r.Width, Height = r.Height, RadiusX = r.RadiusX, RadiusY = r.RadiusY,
                    Stroke = cor, StrokeThickness = largura, IsHitTestVisible = false };
                Canvas.SetLeft(contorno, c.X0);
                Canvas.SetTop(contorno, c.Y0);
                camada.Children.Add(contorno);
            }
        }
        foreach (var (cor, largura, abertura) in new[] { (branco, (double)m.Halo, .42), (vermelho, (double)m.Traco, .32) })
        {
            foreach (var f in formas)
            {
                if (f.InicioSeta is not { } a || f.PontaSeta is not { } p) continue;
                var fim = GeometriaFigura.FimDaHaste(a, p, m.Ponta);
                camada.Children.Add(new Line { X1 = a.X, Y1 = a.Y, X2 = fim.X, Y2 = fim.Y, Stroke = cor, StrokeThickness = largura, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                var (v1, v2, v3) = GeometriaFigura.Cabeca(a, p, m.Ponta, abertura);
                camada.Children.Add(new Polygon { Fill = cor, Points = { new(v1.X, v1.Y), new(v2.X, v2.Y), new(v3.X, v3.Y) } });
            }
        }
        foreach (var f in formas)
        {
            if (f.Numero is not { } c || f.Marca.Numero is not { } numero) continue;
            var circulo = new Grid { Width = 2 * (m.Raio + 2), Height = 2 * (m.Raio + 2) };
            circulo.Children.Add(new Ellipse { Fill = branco });
            circulo.Children.Add(new Ellipse { Fill = vermelho, Margin = new Thickness(2) });
            circulo.Children.Add(new TextBlock
            {
                Text = numero.ToString(CultureInfo.InvariantCulture), Foreground = branco, FontWeight = Microsoft.UI.Text.FontWeights.Bold, FontSize = m.Fonte,
                FontFamily = new FontFamily("Arial"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            });
            Canvas.SetLeft(circulo, c.X - m.Raio - 2);
            Canvas.SetTop(circulo, c.Y - m.Raio - 2);
            camada.Children.Add(circulo);
        }
        foreach (var f in formas)
        {
            if (f.Texto is not { } t) continue;
            var (w, h) = GeometriaFigura.TamanhoCaixaTexto(m, f.Marca.Texto ?? "");
            // Fundo branco opaco com contorno, igual ao SVG do relatório (SvgFigura).
            var caixa = new Border
            {
                Width = w, Height = h, Background = branco, BorderBrush = vermelho,
                BorderThickness = new Thickness(Math.Max(1, m.Traco / 2.0)), CornerRadius = new CornerRadius(m.Fonte * .2),
            };
            // A largura do desenho é estimada por caractere. Ajuste só o texto que excede
            // o contorno (por exemplo, maiúsculas largas), mantendo a posição e a área de seleção.
            caixa.Child = new Viewbox
            {
                Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
                Child = new TextBlock
                {
                    Text = f.Marca.Texto ?? "", Foreground = vermelho, FontWeight = Microsoft.UI.Text.FontWeights.Bold, FontSize = GeometriaFigura.FonteTexto(m, f.Marca.Texto ?? ""),
                    FontFamily = new FontFamily("Arial"), TextTrimming = TextTrimming.None,
                },
            };
            Canvas.SetLeft(caixa, t.X - caixa.Width / 2);
            Canvas.SetTop(caixa, t.Y - caixa.Height / 2);
            camada.Children.Add(caixa);
        }

        // Seleção: contorno tracejado e alças (do tamanho certo em qualquer zoom).
        if (selecionada is not null && formas.FirstOrDefault(f => f.Marca.Id == selecionada) is { } sel)
        {
            var alca = 10 / Escala;
            var azul = new SolidColorBrush(Color.FromArgb(255, 0x00, 0x67, 0xC0));
            void Alca(double x, double y, bool redonda = false)
            {
                Shape s = redonda ? new Ellipse() : new Rectangle();
                s.Width = s.Height = alca;
                s.Fill = branco;
                s.Stroke = azul;
                s.StrokeThickness = 1.5 / Escala;
                Canvas.SetLeft(s, x - alca / 2);
                Canvas.SetTop(s, y - alca / 2);
                camada.Children.Add(s);
            }
            if (sel.Caixa is { } c)
            {
                var contorno = new Rectangle { Width = c.X1 - c.X0, Height = c.Y1 - c.Y0, Stroke = azul, StrokeThickness = 1.5 / Escala, StrokeDashArray = { 4, 3 } };
                Canvas.SetLeft(contorno, c.X0);
                Canvas.SetTop(contorno, c.Y0);
                camada.Children.Add(contorno);
                Alca(c.X0, c.Y0); Alca(c.X1, c.Y0); Alca(c.X1, c.Y1); Alca(c.X0, c.Y1);
            }
            if (sel.Marca.Tipo == TiposMarcacao.Seta && sel.PontaSeta is { } ponta) Alca(ponta.X, ponta.Y, redonda: true);
            if (sel.Numero is { } n)
            {
                var anel = new Ellipse { Width = 2 * (m.Raio + 6), Height = 2 * (m.Raio + 6), Stroke = azul, StrokeThickness = 2 / Escala, StrokeDashArray = { 3, 2 } };
                Canvas.SetLeft(anel, n.X - m.Raio - 6);
                Canvas.SetTop(anel, n.Y - m.Raio - 6);
                camada.Children.Add(anel);
            }
            if (sel.Texto is { } t)
            {
                var (w, h) = GeometriaFigura.TamanhoCaixaTexto(m, sel.Marca.Texto ?? "");
                var contorno = new Rectangle { Width = w + 8, Height = h + 4, Stroke = azul, StrokeThickness = 1.5 / Escala, StrokeDashArray = { 4, 3 } };
                Canvas.SetLeft(contorno, t.X - w / 2 - 4);
                Canvas.SetTop(contorno, t.Y - h / 2 - 2);
                camada.Children.Add(contorno);
            }
        }
        // 2026-11-29: causa do arraste que não acontecia. As formas recebiam o clique (caixa, alças, número, texto) e o Desenhar, chamado
        // no próprio PointerPressed e a cada PointerMoved, as tirava da árvore com o botão apertado: o WinUI encerra a captura do
        // ponteiro (ou cancela o ponteiro) quando o elemento apertado sai da árvore, o PointerCaptureLost cancelava o gesto e nada se movia, embora a seleção aparecesse. Quem decide o que está
        // sob o mouse é a conta do InteracaoFigura.Acertar; as formas só se desenham e o clique cai sempre no fundo da camada, que não sai.
        foreach (var filho in camada.Children) filho.IsHitTestVisible = false;
        if (retanguloNovo is not null) camada.Children.Add(retanguloNovo);
    }

    // ---------- mouse ----------

    Ponto PontoDe(PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(camada).Position;
        return new Ponto(p.X, p.Y);
    }

    async void AoPressionar(object sender, PointerRoutedEventArgs e)
    {
        if (medidas is not { } m || figura is not { Incluida: true }) return;
        if (!e.GetCurrentPoint(camada).Properties.IsLeftButtonPressed) return;
        if (aplicando)
        {
            // 2026-11-29: antes saía calado enquanto a alteração anterior era aplicada (a recomposição leva alguns segundos) e o arraste
            // logo depois de pôr uma marcação parecia não funcionar.
            e.Handled = true;
            estado.Text = "Aplicando a alteração anterior… arraste de novo em seguida.";
            return;
        }
        e.Handled = true;
        rolagem.Focus(FocusState.Pointer);
        CancelarArrasto();
        var p = PontoDe(e);
        var (nx, ny) = m.ParaNormalizado(p);
        var dentro = InteracaoFigura.DentroDaImagem(m, p);
        var tolerancia = 12 / Escala;
        if (sessao.SomenteLeitura)
        {
            selecionada = InteracaoFigura.Acertar(m, CamadaFiguras.Desenho(figura), p, selecionada, tolerancia)?.Marcacao;
            SincronizarLista();
            Desenhar();
            return;
        }
        // 2026-11-29: com Marcar região, Seta ou Texto ativos (o editor abre assim pela "Indicação na figura" do recorte), apertar sobre a
        // marcação selecionada (a que acabou de ser posta) move ou redimensiona como no Selecionar, em vez de pôr outra marcação por cima.
        var ferramentaDoGesto = ferramenta;
        if (ferramenta is FerramentaFigura.Regiao or FerramentaFigura.Seta or FerramentaFigura.Texto && selecionada is not null
            && InteracaoFigura.Acertar(m, CamadaFiguras.Desenho(figura), p, selecionada, tolerancia) is { } sobre && sobre.Marcacao == selecionada)
            ferramentaDoGesto = FerramentaFigura.Selecionar;
        if (ferramentaDoGesto is FerramentaFigura.Regiao or FerramentaFigura.Seta or FerramentaFigura.Texto && !dentro)
        {
            estado.Text = "Clique sobre a imagem: as faixas dos lados são as margens onde ficam os números.";
            return;
        }
        if (ferramentaDoGesto is FerramentaFigura.Regiao or FerramentaFigura.Seta && SemVagaDeNumero()) return;
        switch (ferramentaDoGesto)
        {
            case FerramentaFigura.Selecionar:
            {
                PressionarSelecionar(m, p, tolerancia);
                if (gesto.Ativo && !camada.CapturePointer(e.Pointer)) CancelarArrasto();
                Desenhar();
                break;
            }
            case FerramentaFigura.Regiao when dentro:
                gesto.IniciarRegiao(m, p);
                retanguloNovo = new Rectangle { Stroke = new SolidColorBrush(Vermelho), StrokeThickness = 2 / Escala, StrokeDashArray = { 4, 3 }, Fill = new SolidColorBrush(Color.FromArgb(40, 0xC0, 0, 0)), IsHitTestVisible = false };
                if (!camada.CapturePointer(e.Pointer)) { CancelarArrasto(); break; }
                AtualizarRetangulo(p);
                break;
            case FerramentaFigura.Seta when dentro:
            {
                var id = Marcacao.NovoId();
                if (await AplicarAsync(new IncluirMarcacao(figuraId, id, TiposMarcacao.Seta, Alvo: [nx, ny]))) Selecionar(id);
                break;
            }
            case FerramentaFigura.Texto when dentro:
            {
                var id = Marcacao.NovoId();
                if (await AplicarAsync(new IncluirMarcacao(figuraId, id, TiposMarcacao.Texto, Posicao: [nx, ny], Texto: "Texto")))
                {
                    Selecionar(id);
                    caixaTexto.Focus(FocusState.Programmatic);
                    caixaTexto.SelectAll();
                }
                break;
            }
            case FerramentaFigura.Remover:
            {
                var acerto = InteracaoFigura.Acertar(m, CamadaFiguras.Desenho(figura), p, null, tolerancia);
                if (acerto is not null) await AplicarAsync(new ExcluirMarcacao(figuraId, acerto.Marcacao));
                break;
            }
        }
    }

    /// <summary>O aperto do Selecionar em <paramref name="p"/> (pixels da figura): acerta a parte sob o mouse, seleciona a marcação e começa
    /// o arrasto dela. Sem captura nem desenho, para o roteiro passar pelo mesmo caminho do mouse (2026-11-29).</summary>
    AcertoFigura? PressionarSelecionar(MedidasFigura m, Ponto p, double tolerancia)
    {
        if (figura is not { Incluida: true } f) return null;
        var marcas = CamadaFiguras.Desenho(f);
        var acerto = InteracaoFigura.Acertar(m, marcas, p, selecionada, tolerancia);
        selecionada = acerto?.Marcacao;
        SincronizarLista();
        if (acerto is null && f.TemGravadas)
            estado.Text = "Os números desenhados na imagem pelo kit não se selecionam na imagem: escolha-os na lista Marcações, ao lado.";
        if (acerto is not null && GeometriaFigura.Calcular(m, marcas).FirstOrDefault(x => x.Marca.Id == acerto.Marcacao) is { } forma)
            gesto.IniciarArrasto(m, InteracaoFigura.MarcaParaArrasto(m, forma, acerto.Alca), acerto.Alca, p);
        return acerto;
    }

    void AoMover(object sender, PointerRoutedEventArgs e)
    {
        if (medidas is null || !gesto.Ativo) return;
        // 2026-11-29: a captura pode ter sido perdida com o botão ainda apertado (o gesto continua); soltou fora da imagem: descarta.
        if (!e.GetCurrentPoint(camada).Properties.IsLeftButtonPressed) { CancelarArrasto(); return; }
        MoverGesto(PontoDe(e));
    }

    void MoverGesto(Ponto p)
    {
        if (retanguloNovo is not null) { AtualizarRetangulo(p); return; }
        gesto.Mover(p);
        // 2026-11-29: o mouse manda dezenas de movimentos por quadro e cada Desenhar refaz todas as formas: a seta ficava para trás.
        // O movimento só guarda a posição; o desenho sai uma vez por quadro (CompositionTarget.Rendering).
        if (desenhoPendente) return;
        desenhoPendente = true;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += DesenharNoQuadro;
    }

    bool desenhoPendente;

    void DesenharNoQuadro(object? sender, object e)
    {
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= DesenharNoQuadro;
        if (!desenhoPendente || fechada) { desenhoPendente = false; return; }
        desenhoPendente = false;
        Desenhar();
    }

    async void AoSoltar(object sender, PointerRoutedEventArgs e)
    {
        if (!gesto.Ativo) return;
        e.Handled = true;
        await SoltarGestoAsync(PontoDe(e), () => camada.ReleasePointerCapture(e.Pointer));
    }

    /// <summary>Conclui o gesto em <paramref name="p"/> e aplica o comando (um por arraste: desfazer/refazer). <paramref name="liberar"/> solta
    /// a captura depois de o gesto consumir o estado, antes de PointerCaptureLost disparar.</summary>
    async Task<bool> SoltarGestoAsync(Ponto p, Action? liberar = null)
    {
        var nova = gesto.NovaRegiao;
        var comando = gesto.Concluir(figuraId, p);
        retanguloNovo = null;
        liberar?.Invoke();
        Desenhar();
        if (comando is null)
        {
            if (nova) estado.Text = "Marque a região sobre a imagem (arraste ou clique no elemento).";
            return false;
        }
        var ok = await AplicarAsync(comando);
        if (ok && comando is IncluirMarcacao incluir) Selecionar(incluir.Marcacao);
        return ok;
    }

    void CancelarArrasto()
    {
        gesto.Cancelar();
        retanguloNovo = null;
        Desenhar();
    }

    void AtualizarRetangulo(Ponto p)
    {
        if (retanguloNovo is null || medidas is not { } m) return;
        var c = InteracaoFigura.CaixaDoArrasto(m, gesto.Inicio, p);
        var a = m.ParaPixel(c[0], c[1]);
        var b = m.ParaPixel(c[2], c[3]);
        var x0 = a.X;
        var y0 = a.Y;
        retanguloNovo.Width = b.X - a.X;
        retanguloNovo.Height = b.Y - a.Y;
        Canvas.SetLeft(retanguloNovo, x0);
        Canvas.SetTop(retanguloNovo, y0);
        if (!camada.Children.Contains(retanguloNovo)) camada.Children.Add(retanguloNovo);
    }

    void Selecionar(string id)
    {
        selecionada = id;
        Atualizar();
    }

    void SincronizarLista()
    {
        preenchendo = true;
        try { listaMarcacoes.SelectedItem = listaMarcacoes.Items.OfType<FrameworkElement>().FirstOrDefault(x => x.Tag as string == selecionada); }
        finally { preenchendo = false; }
        PreencherMarcacao();
    }

    // ---------- comandos ----------

    /// <summary>Manda o comando para a janela principal (fila, histórico, recomposição). Recusa: aviso aqui, nada muda.</summary>
    async Task<bool> AplicarAsync(Comando c)
    {
        var primeira = c is IncluirMarcacao { Tipo: TiposMarcacao.Regiao or TiposMarcacao.Seta } && proximoVinculo.Tag is string;
        if (primeira && proximoVinculo.IsChecked == true)
            c = ((IncluirMarcacao)c) with { ItemVinculado = (string)proximoVinculo.Tag };
        edicoesPendentes++;
        await filaEdicoes.WaitAsync();
        aplicando = true;
        try
        {
            if (fechada || host.Sessao != sessao || sessao.SomenteLeitura) return false;
            var erros = await host.AplicarFiguraAsync(() => c);
            if (fechada || host.Sessao != sessao) return false;
            if (primeira && erros.Count == 0) proximoVinculo.Tag = null;
            if (erros.Count > 0) Avisar("A alteração não foi aplicada", string.Join(Environment.NewLine, erros));
            else avisoErro.IsOpen = false;
            return erros.Count == 0;
        }
        catch (Exception e)
        {
            Avisar("A alteração não foi aplicada", e.Message);
            return false;
        }
        finally
        {
            aplicando = false;
            edicoesPendentes--;
            filaEdicoes.Release();
            Atualizar();
        }
    }

    internal async Task HistoricoAsync(bool refazer)
    {
        CancelarArrasto();
        edicoesPendentes++;
        await filaEdicoes.WaitAsync();
        var anterior = miniaturas.IndiceSelecionado;
        aplicando = true;
        try
        {
            if (fechada || host.Sessao != sessao || sessao.SomenteLeitura) return;
            if (refazer) await host.RefazerFiguraAsync();
            else await host.DesfazerFiguraAsync();
        }
        catch (Exception e)
        {
            Avisar(refazer ? "Não foi possível refazer" : "Não foi possível desfazer", e.Message);
        }
        finally
        {
            aplicando = false;
            edicoesPendentes--;
            filaEdicoes.Release();
            Atualizar();
        }
        // Ao desfazer a duplicação, a miniatura que estava aberta deixa de existir.
        if (figura is null && anterior >= 0 && figurasDaLista.Length > 0)
            await TrocarFiguraAsync(Math.Clamp(anterior - 1, 0, figurasDaLista.Length - 1));
    }
}
