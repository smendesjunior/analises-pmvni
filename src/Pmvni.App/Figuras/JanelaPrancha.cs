using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Pmvni.Revisao;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.UI;

namespace Pmvni.App;

/// <summary>"Inserir região da prancha" (Etapa 4, especificação §9): abre um PDF do projeto (por padrão os da pasta do processo; ou
/// "Escolher arquivo…") numa janela própria, mostra a página escolhida (Windows.Data.Pdf, local), amplia, e o usuário delimita o recorte
/// arrastando o mouse. O recorte é renderizado em PNG sem perdas, guardado em <c>assets/&lt;sha256&gt;.png</c> do relatório e
/// entra como figura nova na seção IMAGENS DO PROJETO; o editor de marcações abre em seguida, já com a ferramenta da indicação escolhida no painel (região, seta ou texto). O PDF original nunca é alterado: só é lido.</summary>
internal sealed class JanelaPrancha : Window
{
    /// <summary>Lado maior da página mostrada na tela. O PNG é gerado diretamente do PDF em outra escala.</summary>
    const double LadoMaximoTela = 5000;

    // 2026-11-29: a página abria devagar porque era renderizada de uma vez a até 5000 px (prancha A1/A0 = 17 Mpx ou mais, multiplicado
    // pela escala do Windows) e codificada em PNG, depois de ler o PDF inteiro para o sha256. Agora a primeira imagem sai no tamanho da
    // tela (entre estes limites) e a de 5000 px vem depois, em segundo plano. Só a imagem da tela muda: as coordenadas do recorte
    // continuam em pixels da página de LadoMaximoTela, e o recorte final é renderizado à parte.
    const double LadoRapidoMinimo = 1200, LadoRapidoMaximo = 3000;

    readonly IHostFiguras host;
    readonly SessaoEdicao sessao;
    readonly string? depoisDe;

    readonly Grid vazio = PainelPrancha.Cartao();
    // Visual comum: o verde da janela é "Inserir no relatório", no rodapé.
    readonly Button abrirNoCentro = new() { Content = "Escolher arquivo…", HorizontalAlignment = HorizontalAlignment.Center };
    readonly Grid raiz = new();
    readonly ComboBox arquivos = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Escolha o PDF das pranchas" };
    readonly Button escolher = new() { Content = "Escolher arquivo…" };
    readonly PainelMiniaturas miniaturas = new("prancha.miniaturas");
    readonly AppBarButton alternarMiniaturas = new()
    {
        Label = "Miniaturas", LabelPosition = CommandBarLabelPosition.Collapsed,
        Icon = new FontIcon { Glyph = Glifos.Painel, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] },
    };
    readonly AppBarButton anterior = new() { Icon = new FontIcon { Glyph = Glifos.Anterior, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Página anterior" };
    readonly AppBarButton proxima = new() { Icon = new FontIcon { Glyph = Glifos.Proximo, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Próxima página" };
    readonly TextBlock textoPagina = new() { VerticalAlignment = VerticalAlignment.Center, Text = "Nenhuma página", Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] };
    readonly ScrollViewer rolagem = new() { ZoomMode = ZoomMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinZoomFactor = .1f, MaxZoomFactor = 8 }; // o WinUI recusa mínimo abaixo de 0,1 (a janela não abria)
    readonly Grid superficie = new() { Background = new SolidColorBrush(Colors.White), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Image pagina = new() { Stretch = Stretch.Fill };
    readonly Canvas camada = new() { Background = new SolidColorBrush(Colors.Transparent) };
    readonly Rectangle selecao = new() { Stroke = new SolidColorBrush(Color.FromArgb(255, 0, 0x67, 0xC0)), StrokeThickness = 2, StrokeDashArray = { 5, 3 }, Fill = new SolidColorBrush(Color.FromArgb(40, 0, 0x67, 0xC0)), Visibility = Visibility.Collapsed };
    readonly TextBox caixaPrancha = new() { Header = "Prancha", PlaceholderText = "Ex.: ARQ 01/04", TextWrapping = TextWrapping.Wrap };
    readonly TextBox caixaTitulo = new() { Header = "Título da figura", Text = "Recorte da prancha", TextWrapping = TextWrapping.Wrap };
    readonly ComboBox qualidade = new() { Header = "Qualidade da imagem", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly CheckBox vincular = new() { Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly Button inserir = new() { Content = "Inserir no relatório", IsEnabled = false };
    readonly Button cancelar = new() { Content = "Cancelar" };
    readonly TextBlock estado = new() { TextAlignment = TextAlignment.Left, HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)Application.Current.Resources["PmvniAjusteAjuda"] };
    readonly InfoBar aviso = new() { Severity = InfoBarSeverity.Warning, IsClosable = true };
    readonly Border progresso = Trabalhando.Quadro("Trabalhando…");
    readonly Viewbox previa = new() { Stretch = Stretch.Uniform, MaxHeight = 240, Visibility = Visibility.Collapsed };
    readonly TextBlock orientacao = new() { Text = "Arraste sobre a página para selecionar a região da figura.", Style = (Style)Application.Current.Resources["PmvniAjusteAjuda"] };
    readonly AppBarButton limpar = new() { Icon = new FontIcon { Glyph = Glifos.Limpar, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Limpar recorte" };
    readonly AppBarButton selecionarTudo = new() { Icon = new FontIcon { Glyph = Glifos.SelecionarTudo, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Selecionar página" };
    readonly AppBarButton verRecorte = new() { Icon = new FontIcon { Glyph = Glifos.Zoom, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Enquadrar recorte" };
    readonly TextBlock textoZoom = new() { Text = "100%", Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] };
    readonly CommandBar ferramentas = new() { HorizontalAlignment = HorizontalAlignment.Left, DefaultLabelPosition = CommandBarDefaultLabelPosition.Right, IsDynamicOverflowEnabled = true };
    // 2026-11-29: o tipo de indicação (região, seta, texto) se escolhe aqui de novo; o editor da figura abre com essa ferramenta ativa.
    readonly ComboBox tipoMarcacao = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    static readonly (string Texto, FerramentaFigura Ferramenta)[] TiposIndicacao =
    [
        ("Região (caixa, seta e número)", FerramentaFigura.Regiao),
        ("Seta e número", FerramentaFigura.Seta),
        ("Texto", FerramentaFigura.Texto),
        ("Nenhuma por enquanto", FerramentaFigura.Selecionar),
    ];

    PdfDocument? documento;
    IRandomAccessStream? fonteDocumento;
    // A coluna de miniaturas tem seu próprio leitor. O refino da página ativa e a exportação
    // podem acontecer ao mesmo tempo, sem mover a posição do fluxo das miniaturas.
    readonly SemaphoreSlim leitorMiniaturas = new(1, 1);
    PdfDocument? documentoMiniaturas;
    IRandomAccessStream? fonteMiniaturas;
    string? caminhoPdf;
    HashPrancha? hash;
    readonly CancellationTokenSource fechar = new();
    CancellationTokenSource? cancelarRefino;
    Task? refinamento; // renderização da página em LadoMaximoTela, depois da imagem rápida
    string? pedidoPendente; // PDF escolhido na lista enquanto outro ainda abria
    bool paginaNitida; // a imagem da tela já está em LadoMaximoTela
    uint indicePagina;
    Windows.Foundation.Size tamanhoPagina;
    Windows.Foundation.Point? inicio;
    Windows.Foundation.Rect? recorte; // em pixels da página mostrada
    bool ocupado, paginaPronta, fechada, iniciada, escolhendo;
    bool efetivandoInsercao;
    internal bool Inserindo { get; private set; }
    string ultimaSugestao = "";
    bool SessaoValida => !fechada && host.Sessao == sessao && !sessao.SomenteLeitura;

    public JanelaPrancha(IHostFiguras host, SessaoEdicao sessao, string? depoisDe, ItemRevisao? item = null)
    {
        this.host = host;
        this.sessao = sessao;
        this.depoisDe = depoisDe;
        if (item is not null && sessao.Revisao.Projeto.NumeroAtual(item.Id) is { } n)
        {
            var titulo = CamadaFiguras.CampoVinculado(sessao.Revisao.Projeto, item, "titulo");
            vincular.Tag = item.Id;
            vincular.Visibility = Visibility.Visible;
            vincular.Content = new TextBlock { TextAlignment = TextAlignment.Left, Text = $"Vincular a primeira indicação ao item {n:00}" +
                (titulo.Length == 0 ? "" : " — " + titulo), TextWrapping = TextWrapping.Wrap };
            vincular.Checked += AtualizarVinculo;
            vincular.Unchecked += AtualizarVinculo;
            void AtualizarVinculo(object sender, RoutedEventArgs args)
            {
                if (vincular.IsChecked == true && tipoMarcacao.SelectedIndex > 1) tipoMarcacao.SelectedIndex = 0;
                if (titulo.Length == 0) return;
                if (vincular.IsChecked == true && caixaTitulo.Text == "Recorte da prancha") caixaTitulo.Text = titulo;
                else if (vincular.IsChecked != true && caixaTitulo.Text == titulo) caixaTitulo.Text = "Recorte da prancha";
            }
        }
        MainWindow.AplicarIconeDaJanela(this);
        Title = "Inserir região da prancha — Editor de Relatórios PMVNI";
        Montar();
        SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
        Content = raiz;
        Baloes.Instalar(this);
        raiz.RequestedTheme = host.TemaAtual;
        sessao.TravaMudou += AoMudarTrava;
        AppWindow.Closing += (_, e) =>
        {
            if (!efetivandoInsercao || host.Sessao != sessao) return;
            e.Cancel = true;
            estado.Text = "Concluindo a inserção da figura. Aguarde o resultado.";
        };

        raiz.Loaded += async (_, _) =>
        {
            if (iniciada) return;
            iniciada = true;
            PainelPrancha.Dimensionar(this);
            await PreencherArquivosAsync();
        };
        Closed += (_, _) =>
        {
            fechada = true;
            sessao.TravaMudou -= AoMudarTrava;
            miniaturas.Fechar();
            fechar.Cancel();
            CancelarHash();
            // A abertura, a prévia rápida e a exportação também usam a fonte, além do refino.
            // Se houver operação em curso, seu finally libera o arquivo depois de descartar a página.
            if (!ocupado) FinalizarOperacao();
        };
        AtualizarControles();
    }

    internal bool PranchaParaCaptura => paginaPronta && !ocupado && SessaoValida;

    internal async Task ConferirPaginasParaCapturaAsync()
    {
        if (!PranchaParaCaptura || documento is null || documento.PageCount < 2) return;
        if (rolagem.ZoomFactor != 1f) throw new InvalidOperationException("A prancha não abriu em 100%.");
        async Task Aguardar(string comando, Func<bool> mudou)
        {
            var inicio = Environment.TickCount64;
            do
            {
                await Task.Delay(40);
                if (PranchaParaCaptura && mudou() && miniaturas.IndiceSelecionado == (int)indicePagina) return;
            } while (!fechada && Environment.TickCount64 - inicio < 10000);
            throw new InvalidOperationException(comando + " — " + estado.Text);
        }
        Task Acionar(AppBarButton botao, Func<bool> mudou)
        {
            if (!botao.IsEnabled) throw new InvalidOperationException("Comando indisponível: " + botao.Label);
            new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(botao).Invoke();
            return Aguardar(botao.Label, mudou);
        }
        static bool TemPrevia(DependencyObject elemento)
        {
            if (elemento is Image { Source: not null, ActualWidth: > 0 }) return true;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(elemento); i++)
                if (TemPrevia(VisualTreeHelper.GetChild(elemento, i))) return true;
            return false;
        }
        await Aguardar("Carregar a miniatura do PDF", () => miniaturas.Visibility == Visibility.Visible && TemPrevia(miniaturas));
        await Acionar(proxima, () => indicePagina == 1 && anterior.IsEnabled);
        await Acionar(anterior, () => indicePagina == 0 && !anterior.IsEnabled);
        await Acionar(selecionarTudo, () => recorte is not null && inserir.IsEnabled);
        var regiao = recorte;
        await Acionar(alternarMiniaturas, () => miniaturas.Visibility == Visibility.Collapsed);
        await Acionar(alternarMiniaturas, () => miniaturas.Visibility == Visibility.Visible && TemPrevia(miniaturas));
        miniaturas.AcionarParaCaptura(0);
        await Aguardar("Manter o recorte na página atual", () => indicePagina == 0 && Equals(recorte, regiao) && inserir.IsEnabled);
        await Acionar(limpar, () => recorte is null && !inserir.IsEnabled);
        miniaturas.AcionarParaCaptura(1);
        await Aguardar("Abrir a segunda página pela miniatura", () => indicePagina == 1 && anterior.IsEnabled);
        miniaturas.AcionarParaCaptura(0);
        await Aguardar("Voltar pela primeira miniatura", () => indicePagina == 0 && !anterior.IsEnabled && TemPrevia(miniaturas));
        if (rolagem.ZoomFactor != 1f)
            throw new InvalidOperationException("Navegar pelas miniaturas alterou o zoom da prancha.");
    }

    internal void EnquadrarParaCaptura() => AjustarZoom();

    internal void ConferirFerramentasParaCaptura()
    {
        var original = tipoMarcacao.SelectedIndex;
        var mensagem = estado.Text;
        var testarRecorte = paginaPronta && !ocupado && SessaoValida && recorte is null && inicio is null;
        try
        {
            for (var i = 0; i < TiposIndicacao.Length; i++)
            {
                tipoMarcacao.SelectedIndex = i;
                if (tipoMarcacao.SelectedIndex != i || tipoMarcacao.SelectedItem as string != TiposIndicacao[i].Texto)
                    throw new InvalidOperationException("Opção da prancha indisponível: " + TiposIndicacao[i].Texto);
            }
            if (caixaPrancha.TextWrapping != TextWrapping.Wrap || caixaTitulo.TextWrapping != TextWrapping.Wrap)
                throw new InvalidOperationException("Há uma caixa da prancha sem quebra de linha.");
            if (testarRecorte)
            {
                SelecionarRegiao(.2, .2, .4, .4);
                if (!inserir.IsEnabled || !limpar.IsEnabled || previa.Child is null)
                    throw new InvalidOperationException("A seleção da prancha não habilitou a prévia do recorte.");
            }
        }
        finally
        {
            if (testarRecorte) LimparRecorte();
            tipoMarcacao.SelectedIndex = original;
            estado.Text = mensagem;
        }
    }

    void CancelarHash()
    {
        if (hash is not null) _ = hash.DisposeAsync();
        hash = null;
    }

    void AoMudarTrava() => DispatcherQueue.TryEnqueue(AtualizarControles);

    void FinalizarOperacao()
    {
        ocupado = false;
        if (!fechada) { AtualizarControles(); return; }
        fechar.Dispose();
        _ = LiberarDocumentoAsync();
    }

    async Task LiberarDocumentoAsync()
    {
        CancelarHash();
        if (!fechada) miniaturas.Definir(0, _ => "", (_, _) => Task.FromResult<byte[]?>(null));
        await PararRefinamentoAsync();
        documento = null;
        await leitorMiniaturas.WaitAsync();
        try
        {
            documentoMiniaturas = null;
            fonteMiniaturas?.Dispose();
            fonteMiniaturas = null;
        }
        finally { leitorMiniaturas.Release(); }
        fonteDocumento?.Dispose();
        fonteDocumento = null;
        caminhoPdf = null;
    }

    async Task<byte[]?> CarregarMiniaturaAsync(PdfDocument origem, string caminho, int indice, CancellationToken cancelar)
    {
        await leitorMiniaturas.WaitAsync(cancelar);
        try
        {
            if (fechada || !ReferenceEquals(origem, documento)) return null;
            if (documentoMiniaturas is null)
            {
                var leitura = await Task.Run(() => File.OpenRead(caminho), cancelar);
                try
                {
                    fonteMiniaturas = leitura.AsRandomAccessStream();
                    documentoMiniaturas = await PdfDocument.LoadFromStreamAsync(fonteMiniaturas).AsTask(cancelar);
                }
                catch
                {
                    fonteMiniaturas?.Dispose();
                    fonteMiniaturas = null;
                    leitura.Dispose();
                    throw;
                }
            }
            cancelar.ThrowIfCancellationRequested();
            return await PainelMiniaturas.RenderizarAsync(documentoMiniaturas, (uint)indice, cancelar);
        }
        finally { leitorMiniaturas.Release(); }
    }

    void Montar()
    {
        raiz.Style = (Style)Application.Current.Resources["PmvniFundoJanelaStyle"]; // segue o RequestedTheme da janela, não o do Windows
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raiz.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        raiz.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var colunaDetalhes = new ColumnDefinition { Width = GridLength.Auto };
        raiz.ColumnDefinitions.Add(colunaDetalhes);
        var linhaDetalhes = new RowDefinition { Height = new GridLength(0) };
        raiz.RowDefinitions.Insert(3, linhaDetalhes);
        var topo = new StackPanel { Spacing = 4 };
        var arquivoLinha = new Grid { ColumnSpacing = 8, Margin = new Thickness(16, 2, 16, 8) };
        arquivoLinha.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        arquivoLinha.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        arquivoLinha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        arquivoLinha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        arquivoLinha.Children.Add(arquivos);
        Grid.SetColumn(escolher, 1);
        arquivoLinha.Children.Add(escolher);
        topo.Children.Add(new TextBlock { Text = "PDF das pranchas", Margin = new Thickness(16, 10, 16, 0),
            Style = (Style)Application.Current.Resources["PmvniPainelRotulo"] });
        topo.Children.Add(arquivoLinha);
        ferramentas.PrimaryCommands.Add(anterior);
        ferramentas.PrimaryCommands.Add(proxima);
        ferramentas.PrimaryCommands.Add(new AppBarSeparator());
        var menos = new AppBarButton { Icon = new FontIcon { Glyph = Glifos.Diminuir, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Diminuir o zoom", LabelPosition = CommandBarLabelPosition.Collapsed };
        var mais = new AppBarButton { Icon = new FontIcon { Glyph = Glifos.Aumentar, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Aumentar o zoom", LabelPosition = CommandBarLabelPosition.Collapsed };
        var ajustar = new AppBarButton { Icon = new FontIcon { Glyph = Glifos.PaginaInteira, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] }, Label = "Página inteira" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(menos, "Diminuir");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(mais, "Aumentar");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(anterior, "Página anterior");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(proxima, "Próxima página");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(arquivos, "PDF das pranchas");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ajustar, ajustar.Label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(verRecorte, verRecorte.Label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(selecionarTudo, selecionarTudo.Label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(limpar, limpar.Label);
        Dicas.Aplicar(escolher, "Escolher arquivo…", "Escolhe no computador outro PDF de prancha para recortar.");
        Dicas.Aplicar(abrirNoCentro, "Escolher arquivo…", "Escolhe no computador o PDF de prancha para recortar.");
        Dicas.Aplicar(menos, menos.Label, "Diminui o zoom da prancha.");
        Dicas.Aplicar(mais, mais.Label, "Aumenta o zoom da prancha, para recortar com mais precisão.");
        Dicas.Aplicar(ajustar, "Página inteira", "Ajusta o zoom para a página inteira caber na janela.");
        Dicas.Aplicar(cancelar, "Cancelar", "Fecha esta janela sem inserir nada.");
        menos.Click += (_, _) => rolagem.ChangeView(null, null, Math.Max(rolagem.MinZoomFactor, rolagem.ZoomFactor / 1.25f));
        mais.Click += (_, _) => rolagem.ChangeView(null, null, Math.Min(rolagem.MaxZoomFactor, rolagem.ZoomFactor * 1.25f));
        ajustar.Click += (_, _) => AjustarZoom();
        verRecorte.Click += (_, _) => { if (recorte is { } r) Enquadrar(r); };
        ferramentas.PrimaryCommands.Add(menos);
        ferramentas.PrimaryCommands.Add(new AppBarElementContainer { Content = textoZoom, VerticalContentAlignment = VerticalAlignment.Center });
        ferramentas.PrimaryCommands.Add(mais);
        ferramentas.PrimaryCommands.Add(ajustar);
        ferramentas.PrimaryCommands.Add(verRecorte);
        ferramentas.PrimaryCommands.Add(new AppBarSeparator());
        ferramentas.PrimaryCommands.Add(selecionarTudo);
        ferramentas.PrimaryCommands.Add(limpar);
        ferramentas.PrimaryCommands.Insert(0, new AppBarElementContainer { Content = textoPagina, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(alternarMiniaturas, alternarMiniaturas.Label);
        Dicas.Aplicar(alternarMiniaturas, alternarMiniaturas.Label, "Mostra ou recolhe as miniaturas das páginas do PDF.");
        alternarMiniaturas.Click += (_, _) => miniaturas.Alternar();
        ferramentas.PrimaryCommands.Insert(0, alternarMiniaturas);
        topo.Children.Add(PainelPrancha.Faixa(ferramentas));
        progresso.Margin = new Thickness(16, 6, 16, 6);
        topo.Children.Add(progresso);
        Grid.SetColumnSpan(topo, 2);
        raiz.Children.Add(topo);

        aviso.IsOpen = false;
        Grid.SetRow(aviso, 1);
        Grid.SetColumnSpan(aviso, 2);
        raiz.Children.Add(aviso);

        superficie.Children.Add(pagina);
        camada.Children.Add(selecao);
        superficie.Children.Add(camada);
        rolagem.Content = superficie;
        rolagem.Style = (Style)Application.Current.Resources["PmvniRolagemFundoStyle"];
        var area = new Grid();
        area.Children.Add(rolagem);
        vazio.HorizontalAlignment = HorizontalAlignment.Center;
        vazio.VerticalAlignment = VerticalAlignment.Center;
        vazio.MaxWidth = 520;
        vazio.Margin = new Thickness(12);
        vazio.Padding = new Thickness(16);
        var mensagem = new StackPanel { Spacing = 16 };
        mensagem.Children.Add(new FontIcon { Glyph = Glifos.Documento, FontSize = Tipografia.Glifo16 });
        mensagem.Children.Add(new TextBlock { Text = "Nenhum PDF carregado", TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None,
            Style = (Style)Application.Current.Resources["PmvniTituloPaginaStyle"] });
        mensagem.Children.Add(new TextBlock { Text = "Selecione o PDF das pranchas ou escolha um arquivo do computador para visualizar as páginas.",
            Style = (Style)Application.Current.Resources["PmvniAjusteAjuda"], TextAlignment = TextAlignment.Center });
        mensagem.Children.Add(abrirNoCentro);
        abrirNoCentro.Click += async (_, _) => await EscolherArquivoAsync();
        vazio.Children.Add(new ScrollViewer
        {
            Content = mensagem, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        });
        area.Children.Add(vazio);
        var desenho = PainelPrancha.Quadro(new TextBlock { Text = "Pré-visualização da prancha", Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] }, area, Glifos.Recortar);
        desenho.Margin = new Thickness(6);
        var previaComMiniaturas = miniaturas.AoLadoDe(desenho);
        Grid.SetRow(previaComMiniaturas, 2);
        raiz.Children.Add(previaComMiniaturas);

        var lateral = new StackPanel { Spacing = 12, Padding = new Thickness(16) };
        lateral.Children.Add(caixaPrancha);
        lateral.Children.Add(caixaTitulo);
        lateral.Children.Add(vincular);
        qualidade.Items.Add("Impressão automática");
        qualidade.Items.Add("Detalhes finos");
        qualidade.Items.Add("Compacta");
        qualidade.SelectedIndex = 0;
        qualidade.SelectionChanged += (_, _) => { if (recorte is not null && inicio is null) ConferirRecorte(); };
        Dicas.Aplicar(qualidade, "Qualidade da imagem", "Impressão automática ajusta a resolução à área. Detalhes finos preserva cotas pequenas. Compacta reduz o tamanho do arquivo.");
        lateral.Children.Add(qualidade);
        tipoMarcacao.Header = "Ao abrir a figura";
        foreach (var (texto, _) in TiposIndicacao) tipoMarcacao.Items.Add(texto);
        tipoMarcacao.SelectedIndex = 0;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tipoMarcacao, "Indicação na figura");
        lateral.Children.Add(tipoMarcacao);
        lateral.Children.Add(new TextBlock { Text = "Prévia do recorte", Style = (Style)Application.Current.Resources["PmvniAjusteTitulo"] });
        lateral.Children.Add(orientacao);
        lateral.Children.Add(previa);
        // 2026-11-29: sem rolagem horizontal, o conteúdo segue a largura da coluna (nada passa da borda direita).
        var painel = new ScrollViewer
        {
            Content = lateral, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        var dados = PainelPrancha.Quadro(new TextBlock { Text = "Nova figura", Style = (Style)Application.Current.Resources["PmvniTituloFlutuante"] }, painel, Glifos.Recortar);
        dados.Margin = new Thickness(6);
        var alca = new AlcaDeLargura { Borda = HorizontalAlignment.Left, Chave = "prancha.dados", Minimo = 275, Maximo = 560 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(alca, "Redimensionar dados da figura");
        dados.Children.Add(alca);
        void DimensionarDados()
        {
            var estreita = raiz.ActualWidth < 680;
            alca.Visibility = estreita ? Visibility.Collapsed : Visibility.Visible;
            dados.Width = estreita ? double.NaN : Math.Min(alca.Preferida, raiz.ActualWidth * .42);
        }
        alca.Ligar(dados, 360, DimensionarDados);
        Grid.SetRow(dados, 2);
        Grid.SetColumn(dados, 1);
        raiz.Children.Add(dados);
        var rodape = new Grid { ColumnSpacing = 16, Padding = new Thickness(12) };
        rodape.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rodape.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rodape.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rodape.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        estado.TextWrapping = TextWrapping.Wrap; // 2026-11-29: o texto longo quebra a linha em vez de empurrar os botões para fora
        estado.VerticalAlignment = VerticalAlignment.Center;
        rodape.Children.Add(estado);
        var acoes = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        inserir.Style = (Style)Application.Current.Resources["PmvniBotaoPrimarioStyle"];
        inserir.VerticalAlignment = cancelar.VerticalAlignment = VerticalAlignment.Bottom;
        acoes.Children.Add(inserir);
        acoes.Children.Add(cancelar);
        Grid.SetColumn(acoes, 1);
        rodape.Children.Add(acoes);
        Grid.SetRow(rodape, 4);
        Grid.SetColumnSpan(rodape, 2);
        raiz.Children.Add(rodape);
        raiz.SizeChanged += (_, e) =>
        {
            var estreita = e.NewSize.Width < 680;
            DimensionarDados();
            colunaDetalhes.Width = estreita ? new GridLength(0) : GridLength.Auto;
            linhaDetalhes.Height = estreita ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetRow(dados, estreita ? 3 : 2);
            Grid.SetColumn(dados, estreita ? 0 : 1);
            // Em larguras pequenas a mensagem e o caminho não disputam espaço com as ações.
            var empilhar = e.NewSize.Width < 560;
            Grid.SetColumn(escolher, empilhar ? 0 : 1);
            Grid.SetRow(escolher, empilhar ? 1 : 0);
            Grid.SetColumn(acoes, empilhar ? 0 : 1);
            Grid.SetRow(acoes, empilhar ? 1 : 0);
            acoes.HorizontalAlignment = HorizontalAlignment.Right;
            arquivoLinha.RowSpacing = rodape.RowSpacing = empilhar ? 6 : 0;
        };
        estado.Text = "Escolha a página, amplie se precisar e arraste o mouse sobre a região a recortar.";

        arquivos.SelectionChanged += async (_, _) =>
        {
            if (arquivos.SelectedItem is not ComboBoxItem { Tag: string c }) return;
            ToolTipService.SetToolTip(arquivos, c);
            // 2026-11-29: a escolha feita enquanto outro PDF abria era descartada em silêncio; agora abre logo depois.
            if (ocupado) { pedidoPendente = c; return; }
            await AbrirPdfAsync(c);
        };
        IconeDeAcao.SetGlifo(escolher, Glifos.Abrir);
        IconeDeAcao.SetGlifo(abrirNoCentro, Glifos.Abrir);
        IconeDeAcao.SetGlifo(inserir, Glifos.Adicionar);
        IconeDeAcao.SetGlifo(cancelar, Glifos.NaoConfigurado);
        escolher.Click += async (_, _) => await EscolherArquivoAsync();
        anterior.Click += async (_, _) => await IrParaPaginaAsync((int)indicePagina - 1);
        proxima.Click += async (_, _) => await IrParaPaginaAsync((int)indicePagina + 1);
        miniaturas.Escolheu += async indice => await IrParaPaginaAsync(indice);
        limpar.Click += (_, _) => LimparRecorte();
        selecionarTudo.Click += (_, _) =>
        {
            SelecionarRegiao(0, 0, 1, 1);
        };
        // Conserva o ajuste à janela ao empilhar o painel, sem substituir o zoom manual.
        rolagem.SizeChanged += (_, _) =>
        {
            if (Math.Abs(rolagem.ZoomFactor - zoomAjustado) < .001f)
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                {
                    if (!fechada && Math.Abs(rolagem.ZoomFactor - zoomAjustado) < .001f) AjustarZoom();
                });
        };
        rolagem.ViewChanged += (_, _) =>
        {
            textoZoom.Text = rolagem.ZoomFactor.ToString("P0", CultureInfo.CurrentCulture);
            selecao.StrokeThickness = 2 / Math.Max(.1, rolagem.ZoomFactor);
        };
        cancelar.Click += (_, _) => { if (!efetivandoInsercao) Close(); };
        inserir.Click += async (_, _) => await InserirAsync();
        camada.PointerPressed += (_, e) =>
        {
            if (!paginaPronta || ocupado || escolhendo || inicio is not null || !SessaoValida || !e.GetCurrentPoint(camada).Properties.IsLeftButtonPressed) return;
            e.Handled = true;
            LimparRecorte();
            inicio = e.GetCurrentPoint(camada).Position;
            if (!camada.CapturePointer(e.Pointer)) { LimparRecorte(); return; }
            AtualizarSelecao(inicio.Value);
        };
        camada.PointerMoved += (_, e) => { if (inicio is not null) AtualizarSelecao(e.GetCurrentPoint(camada).Position); };
        camada.PointerReleased += (_, e) =>
        {
            if (inicio is null) return;
            e.Handled = true;
            AtualizarSelecao(e.GetCurrentPoint(camada).Position);
            inicio = null;
            camada.ReleasePointerCapture(e.Pointer);
            ConferirRecorte();
        };
        camada.PointerCanceled += (_, _) => { if (inicio is not null) LimparRecorte(); };
        camada.PointerCaptureLost += (_, _) => { if (inicio is not null) LimparRecorte(); };
        raiz.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape && inicio is not null) { LimparRecorte(); e.Handled = true; }
        };
    }

    static string Medida(double dip) => (dip / 96 * 25.4).ToString("0", CultureInfo.InvariantCulture) + " mm";

    RecortePdf MedidasRecorte(Windows.Foundation.Rect r) => RecortePdf.ParaRelatorio(r.X, r.Y, r.Right, r.Bottom,
        camada.Width, camada.Height, tamanhoPagina.Width, tamanhoPagina.Height, (QualidadeRecorte)qualidade.SelectedIndex);

    void AtualizarControles()
    {
        if (fechada) return;
        var livre = !ocupado && !escolhendo && SessaoValida;
        cancelar.IsEnabled = !efetivandoInsercao;
        arquivos.IsEnabled = escolher.IsEnabled = abrirNoCentro.IsEnabled = livre;
        vazio.Visibility = documento is null && !ocupado ? Visibility.Visible : Visibility.Collapsed;
        ferramentas.IsEnabled = livre && documento is not null;
        miniaturas.IsHitTestVisible = livre && documento is not null;
        selecionarTudo.IsEnabled = livre && paginaPronta;
        anterior.IsEnabled = livre && documento is not null && indicePagina > 0;
        proxima.IsEnabled = livre && documento is not null && indicePagina + 1 < documento.PageCount;
        verRecorte.IsEnabled = livre && paginaPronta && inicio is null && recorte is { Width: > 8, Height: > 8 };
        inserir.IsEnabled = verRecorte.IsEnabled && previa.Child is not null;
        limpar.IsEnabled = livre && recorte is not null;
        var bloqueio = !SessaoValida ? "Abra um relatório editável para inserir o recorte."
            : !livre ? "Aguarde a operação atual."
            : !paginaPronta ? "Abra uma página do PDF." : null;
        Dicas.Aplicar(anterior, anterior.Label, "Volta para a página anterior do PDF.",
            motivo: anterior.IsEnabled ? null : bloqueio ?? "Esta é a primeira página.");
        Dicas.Aplicar(proxima, proxima.Label, "Avança para a próxima página do PDF.",
            motivo: proxima.IsEnabled ? null : bloqueio ?? "Esta é a última página.");
        Dicas.Aplicar(selecionarTudo, selecionarTudo.Label, "Seleciona a página inteira como região do recorte.",
            motivo: selecionarTudo.IsEnabled ? null : bloqueio);
        Dicas.Aplicar(limpar, limpar.Label, "Limpa a região selecionada na página.",
            motivo: limpar.IsEnabled ? null : bloqueio ?? "Nenhuma região selecionada.");
        Dicas.Aplicar(verRecorte, verRecorte.Label, "Centraliza e amplia a região marcada para conferir os detalhes.",
            motivo: verRecorte.IsEnabled ? null : bloqueio ?? "Selecione uma região para enquadrar.");
        Dicas.Aplicar(inserir, "Inserir no relatório", "Insere a região marcada como figura nova no relatório.",
            motivo: inserir.IsEnabled ? null : bloqueio ?? "Selecione uma região para inserir.");
        caixaPrancha.IsEnabled = caixaTitulo.IsEnabled = tipoMarcacao.IsEnabled = qualidade.IsEnabled = vincular.IsEnabled = livre;
        progresso.Visibility = ocupado ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void SelecionarRegiao(double esquerda, double topo, double direita, double baseRegiao)
    {
        inicio = new Windows.Foundation.Point(esquerda * camada.Width, topo * camada.Height);
        AtualizarSelecao(new Windows.Foundation.Point(direita * camada.Width, baseRegiao * camada.Height));
        inicio = null;
        ConferirRecorte();
    }

    internal bool PertenceASessao(SessaoEdicao atual) => sessao == atual;

    void LimparRecorte()
    {
        var capturando = inicio is not null;
        inicio = null;
        if (capturando) camada.ReleasePointerCaptures();
        recorte = null;
        selecao.Visibility = previa.Visibility = Visibility.Collapsed;
        previa.Child = null;
        orientacao.Text = "Arraste sobre a página para selecionar a região da figura.";
        if (paginaPronta && !ocupado) estado.Text = orientacao.Text;
        AtualizarControles();
    }

    void LimparPagina()
    {
        paginaPronta = paginaNitida = false;
        miniaturas.Selecionar(-1);
        pagina.Source = null;
        textoPagina.Text = "Sem página";
        LimparRecorte();
    }

    void ConferirRecorte()
    {
        if (recorte is not { Width: > 8, Height: > 8 } r)
        {
            LimparRecorte();
            estado.Text = "Arraste uma região maior para recortar.";
            return;
        }
        try
        {
            var medida = MedidasRecorte(r);
            var conteudo = new Canvas { Width = r.Width, Height = r.Height, Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, r.Width, r.Height) } };
            var imagem = new Image { Source = pagina.Source, Width = camada.Width, Height = camada.Height, Stretch = Stretch.Fill };
            Canvas.SetLeft(imagem, -r.X);
            Canvas.SetTop(imagem, -r.Y);
            conteudo.Children.Add(imagem);
            previa.Child = conteudo;
            previa.Visibility = Visibility.Visible;
            orientacao.Text = Medida(medida.Largura) + " × " + Medida(medida.Altura) + " · "
                + medida.PixelsLargura + " × " + medida.PixelsAltura + " px · " + medida.Dpi.ToString("0", CultureInfo.InvariantCulture) + " dpi";
            estado.Text = "Confira o recorte e o título antes de inserir no relatório.";
        }
        catch (ArgumentException e)
        {
            previa.Child = null;
            previa.Visibility = Visibility.Collapsed;
            estado.Text = e.Message;
        }
        AtualizarControles();
    }

    void Avisar(string titulo, Exception erro)
    {
        if (fechada) return;
        aviso.Title = titulo;
        aviso.Message = erro is UnauthorizedAccessException ? "O arquivo está protegido ou sem permissão de leitura." : erro.Message;
        aviso.IsOpen = true;
    }

    async Task EscolherArquivoAsync()
    {
        if (ocupado || escolhendo || !SessaoValida) return;
        escolhendo = true;
        AtualizarControles();
        try
        {
            // O seletor pertence à janela de recorte, não à principal que está atrás dela.
            var perguntas = Perguntas.Atual is PerguntasDaJanela ? new PerguntasDaJanela(this, () => raiz.XamlRoot) : Perguntas.Atual;
            var caminho = await perguntas.AbrirArquivoAsync(".pdf");
            if (caminho is null || !SessaoValida) return;
            var item = arquivos.Items.OfType<ComboBoxItem>().FirstOrDefault(x => string.Equals(x.Tag as string, caminho, StringComparison.OrdinalIgnoreCase));
            if (item is null)
            {
                item = new ComboBoxItem { Content = System.IO.Path.GetFileName(caminho), Tag = caminho };
                arquivos.Items.Add(item);
            }
            // Permite tentar novamente o mesmo arquivo após falha (SelectionChanged não dispararia).
            if (ReferenceEquals(arquivos.SelectedItem, item)) await AbrirPdfAsync(caminho);
            else arquivos.SelectedItem = item;
        }
        catch (Exception e) { Avisar("Não foi possível escolher o PDF", e); }
        finally { escolhendo = false; AtualizarControles(); }
    }

    void AtualizarSelecao(Windows.Foundation.Point p)
    {
        if (inicio is not { } a) return;
        var x0 = Math.Clamp(Math.Min(a.X, p.X), 0, camada.Width);
        var y0 = Math.Clamp(Math.Min(a.Y, p.Y), 0, camada.Height);
        var x1 = Math.Clamp(Math.Max(a.X, p.X), 0, camada.Width);
        var y1 = Math.Clamp(Math.Max(a.Y, p.Y), 0, camada.Height);
        recorte = new Windows.Foundation.Rect(x0, y0, x1 - x0, y1 - y0);
        selecao.Width = x1 - x0;
        selecao.Height = y1 - y0;
        selecao.StrokeThickness = 2 / Math.Max(.05, rolagem.ZoomFactor);
        Canvas.SetLeft(selecao, x0);
        Canvas.SetTop(selecao, y0);
        selecao.Visibility = Visibility.Visible;
    }

    /// <summary>Os PDFs do processo do relatório: as pastas PROJETO (e semelhantes) e a própria pasta do processo, sem descer demais.</summary>
    async Task PreencherArquivosAsync()
    {
        ocupado = true;
        estado.Text = "Procurando PDFs do processo…";
        AtualizarControles();
        try
        {
            var relatorio = sessao.Caminho;
            var caminhos = await Task.Run(() => PranchasDaFigura.Arquivos(relatorio), fechar.Token);
            if (!SessaoValida) return;
            foreach (var (caminho, rotulo) in caminhos)
                arquivos.Items.Add(new ComboBoxItem { Content = rotulo, Tag = caminho });
        }
        catch (Exception e) { Avisar("Não foi possível procurar os PDFs", e); }
        finally { FinalizarOperacao(); }
        if (!SessaoValida) return;
        if (arquivos.Items.Count > 0) arquivos.SelectedIndex = 0;
        else estado.Text = "Nenhum PDF encontrado. Use «Escolher arquivo…» para abrir a prancha.";
    }

    async Task AbrirPdfAsync(string caminho)
    {
        if (ocupado || !SessaoValida) return;
        ocupado = true;
        pedidoPendente = null;
        aviso.IsOpen = false;
        LimparPagina();
        estado.Text = "Abrindo o PDF…";
        try
        {
            await LiberarDocumentoAsync();
            if (!SessaoValida) return;
            var leitura = await Task.Run(() => File.OpenRead(caminho), fechar.Token);
            IRandomAccessStream? pendente = null;
            try
            {
                if (!SessaoValida) return;
                pendente = leitura.AsRandomAccessStream();
                var pdf = await PdfDocument.LoadFromStreamAsync(pendente).AsTask(fechar.Token);
                if (!SessaoValida) return;
                documento = pdf;
                fonteDocumento = pendente;
            }
            finally
            {
                if (fonteDocumento is null) { pendente?.Dispose(); leitura.Dispose(); }
            }
            caminhoPdf = caminho;
            hash = new HashPrancha(caminho);
            _ = hash.ObterAsync(); // Em paralelo com a primeira imagem, em um fluxo próprio.
            indicePagina = 0;
            var origem = documento;
            miniaturas.Definir((int)origem.PageCount, i => $"Página {i + 1}",
                (i, token) => CarregarMiniaturaAsync(origem, caminho, i, token));
            var sugestao = RecortePrancha.SugerirPrancha(caminho);
            if (string.IsNullOrWhiteSpace(caixaPrancha.Text) || caixaPrancha.Text == ultimaSugestao)
                caixaPrancha.Text = sugestao;
            ultimaSugestao = sugestao;
        }
        catch (Exception e)
        {
            await LiberarDocumentoAsync();
            if (!SessaoValida) return;
            LimparPagina();
            estado.Text = "Escolha outro PDF ou tente abrir o arquivo novamente.";
            Avisar("Não foi possível abrir o PDF", e);
        }
        finally { FinalizarOperacao(); }
        if (documento is not null) await MostrarPaginaAsync(novoDocumento: true);
        await AtenderPedidoPendenteAsync();
    }

    async Task AtenderPedidoPendenteAsync()
    {
        if (pedidoPendente is not { } c || ocupado || fechada) return;
        pedidoPendente = null;
        if (!string.Equals(c, caminhoPdf, StringComparison.OrdinalIgnoreCase)) await AbrirPdfAsync(c);
    }

    async Task IrParaPaginaAsync(int indice)
    {
        if (fechada || documento is null) return;
        if (!SessaoValida || ocupado || escolhendo || inicio is not null || (uint)indice >= documento.PageCount ||
            (paginaPronta && indicePagina == (uint)indice)) return;
        indicePagina = (uint)indice;
        await MostrarPaginaAsync();
        await AtenderPedidoPendenteAsync();
    }

    async Task MostrarPaginaAsync(bool novoDocumento = false)
    {
        if (documento is null || ocupado || !SessaoValida) return;
        ocupado = true;
        aviso.IsOpen = false;
        LimparPagina();
        estado.Text = "Carregando a página…";
        try
        {
            await PararRefinamentoAsync();
            if (!SessaoValida) return;
            using var p = documento.GetPage(indicePagina);
            var tamanho = p.Size; // DIPs (1/96 pol.), já com a rotação da página
            var escalaTela = Math.Min(2.0, LadoMaximoTela / Math.Max(tamanho.Width, tamanho.Height));
            var largura = Math.Max(1, Math.Round(tamanho.Width * escalaTela));
            var altura = Math.Max(1, Math.Round(tamanho.Height * escalaTela));
            // Primeiro a imagem no tamanho da tela. A superfície (e o recorte) já usa as medidas finais; a imagem só é esticada nela.
            var lado = Math.Max(largura, altura);
            var fator = Math.Min(lado, LadoRapido()) / lado;
            var bmp = await RenderizarAsync(p, Math.Max(1, Math.Round(largura * fator)), Math.Max(1, Math.Round(altura * fator)), fechar.Token);
            if (!SessaoValida) return;
            tamanhoPagina = tamanho;
            pagina.Source = bmp;
            superficie.Width = pagina.Width = camada.Width = largura;
            superficie.Height = pagina.Height = camada.Height = altura;
            recorte = null;
            selecao.Visibility = Visibility.Collapsed;
            inserir.IsEnabled = false;
            paginaPronta = true;
            miniaturas.Selecionar((int)indicePagina);
            textoPagina.Text = "Página " + (indicePagina + 1).ToString(CultureInfo.InvariantCulture) + " de " + documento.PageCount.ToString(CultureInfo.InvariantCulture);
            estado.Text = "Arraste sobre a prancha para recortar a nova figura.";
            // O zoom é de visualização. A resolução da imagem e as coordenadas normalizadas do recorte permanecem as mesmas.
            if (novoDocumento) zoomAjustado = 0;
            if (Math.Abs(rolagem.ZoomFactor - zoomAjustado) < .001f) AjustarZoom();
            else rolagem.ChangeView(0, 0, novoDocumento ? 1f : null, disableAnimation: true);
            paginaNitida = fator >= .95;
            if (!paginaNitida) IniciarRefinamento(documento, indicePagina, largura, altura);
        }
        catch (Exception e)
        {
            if (!SessaoValida) return;
            LimparPagina();
            estado.Text = "A página não foi carregada. Escolha outro PDF ou tente novamente.";
            Avisar("Não foi possível mostrar a página", e);
        }
        finally { FinalizarOperacao(); }
    }

    /// <summary>Lado maior da primeira imagem: a área visível em pixels físicos, com folga para um pouco de zoom.</summary>
    double LadoRapido()
    {
        var escala = raiz.XamlRoot?.RasterizationScale ?? 1;
        var vista = Math.Max(rolagem.ViewportWidth, rolagem.ViewportHeight);
        return Math.Clamp((vista > 0 ? vista : 1600) * escala * 1.25, LadoRapidoMinimo, LadoRapidoMaximo);
    }

    /// <summary>Renderiza a página para a tela. BMP em vez do PNG padrão: não há compressão a fazer e desfazer só para mostrar.</summary>
    static async Task<BitmapImage> RenderizarAsync(PdfPage p, double largura, double altura, CancellationToken cancelar)
    {
        using var fluxo = new InMemoryRandomAccessStream();
        await p.RenderizarNoEditorAsync(fluxo, new PdfPageRenderOptions { BitmapEncoderId = BitmapEncoder.BmpEncoderId, DestinationWidth = (uint)largura, DestinationHeight = (uint)altura }).AsTask(cancelar);
        cancelar.ThrowIfCancellationRequested();
        fluxo.Seek(0);
        var bmp = new BitmapImage();
        await bmp.SetSourceAsync(fluxo);
        return bmp;
    }

    void IniciarRefinamento(PdfDocument doc, uint indice, double largura, double altura)
    {
        var cts = new CancellationTokenSource();
        cancelarRefino = cts;
        refinamento = RefinarAsync(doc, indice, largura, altura, cts.Token);
    }

    /// <summary>Troca a imagem rápida pela de LadoMaximoTela, para ampliar sem borrar. Nunca lança: se falhar, a imagem rápida fica.</summary>
    async Task RefinarAsync(PdfDocument doc, uint indice, double largura, double altura, CancellationToken cancelar)
    {
        try
        {
            await Task.Delay(150, cancelar); // deixa a primeira imagem aparecer antes do trabalho pesado
            using var p = doc.GetPage(indice);
            var bmp = await RenderizarAsync(p, largura, altura, cancelar);
            if (cancelar.IsCancellationRequested || fechada || !ReferenceEquals(doc, documento) || indice != indicePagina || !paginaPronta) return;
            pagina.Source = bmp;
            paginaNitida = true;
            if (recorte is not null && inicio is null && previa.Child is not null) ConferirRecorte(); // a prévia passa a usar a imagem nítida
        }
        catch (Exception) { /* cancelada ou sem memória para a imagem grande: a imagem rápida continua; o recorte final não depende dela */ }
    }

    async Task PararRefinamentoAsync()
    {
        var cts = cancelarRefino;
        var tarefa = refinamento;
        cancelarRefino = null;
        refinamento = null;
        cts?.Cancel();
        if (tarefa is not null) await tarefa; // RefinarAsync não lança
        cts?.Dispose();
    }

    float zoomAjustado;

    void AjustarZoom()
    {
        if (paginaPronta && !fechada) Enquadrar(new Windows.Foundation.Rect(0, 0, superficie.Width, superficie.Height));
    }

    void Enquadrar(Windows.Foundation.Rect area)
    {
        if (!paginaPronta || fechada || rolagem.ViewportWidth <= 0 || rolagem.ViewportHeight <= 0 || area.Width <= 0 || area.Height <= 0) return;
        var vista = VistaPrancha.Enquadrar(superficie.Width, superficie.Height, rolagem.ViewportWidth, rolagem.ViewportHeight,
            rolagem.MinZoomFactor, rolagem.MaxZoomFactor, area.X, area.Y, area.Width, area.Height);
        zoomAjustado = area.Width == superficie.Width && area.Height == superficie.Height ? vista.Zoom : 0;
        rolagem.ChangeView(vista.Horizontal, vista.Vertical, vista.Zoom, disableAnimation: true);
    }

    async Task InserirAsync()
    {
        if (!paginaPronta || documento is null || hash is null || recorte is not { Width: > 8, Height: > 8 } r || caminhoPdf is null || ocupado || inicio is not null) return;
        if (!SessaoValida) { Close(); return; }
        Inserindo = ocupado = true;
        estado.Text = "Preparando a figura para o relatório…";
        AtualizarControles();
        var ferramentaInicial = TiposIndicacao[Math.Clamp(tipoMarcacao.SelectedIndex, 0, TiposIndicacao.Length - 1)].Ferramenta;
        var itemInicial = vincular.IsChecked == true ? vincular.Tag as string : null;
        try
        {
            // A imagem da tela não precisa mais ficar nítida: para o refino, que não disputa o documento com o recorte.
            await PararRefinamentoAsync();
            if (!SessaoValida) return;
            var shaPdf = await hash.ObterAsync();
            if (!SessaoValida) return;
            using var p = documento.GetPage(indicePagina);
            // Pixels da tela → DIPs da página na orientação mostrada → pixels de impressão.
            var medidas = MedidasRecorte(r);
            var fonte = new Windows.Foundation.Rect(medidas.X, medidas.Y, medidas.Largura, medidas.Altura);
            var largura = medidas.PixelsLargura;
            var altura = medidas.PixelsAltura;
            using var fluxo = new InMemoryRandomAccessStream();
            // Intermediário sem compressão. O PNG, com a densidade real do recorte, é codificado uma única vez.
            await p.RenderizarNoEditorAsync(fluxo, new PdfPageRenderOptions { BitmapEncoderId = BitmapEncoder.BmpEncoderId,
                SourceRect = fonte, DestinationWidth = largura, DestinationHeight = altura, IsIgnoringHighContrast = true }).AsTask(fechar.Token);
            if (!SessaoValida) return;
            var png = await CodificarRecorteAsync(fluxo, largura, altura, medidas.Dpi);
            if (!SessaoValida) return;
            if (png.LongLength > new LimitesPacote().PorEntrada)
                throw new InvalidOperationException("A imagem excede o limite do relatório. Escolha a qualidade Compacta ou recorte uma área menor.");
            var origem = new JsonObject
            {
                ["pdf"] = System.IO.Path.GetFileName(caminhoPdf),
                ["sha256"] = shaPdf,
                ["pagina"] = (int)indicePagina + 1,
                ["rotacao"] = (int)p.Rotation * 90,
                // Retângulo em pontos PDF (1/72 pol.) na orientação mostrada (com a rotação), origem no canto superior esquerdo.
                ["retangulo_pt"] = new JsonArray(Pt(fonte.X), Pt(fonte.Y), Pt(fonte.X + fonte.Width), Pt(fonte.Y + fonte.Height)),
                ["dpi"] = medidas.Dpi,
                ["largura_px"] = largura,
                ["altura_px"] = altura,
            };
            var prancha = string.IsNullOrWhiteSpace(caixaPrancha.Text) ? RecortePrancha.SugerirPrancha(caminhoPdf) : caixaPrancha.Text.Trim();
            var id = "fig_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant();
            var fonteTexto = prancha + ", página " + (indicePagina + 1).ToString(CultureInfo.InvariantCulture) + ".";
            var titulo = caixaTitulo.Text;
            var erros = await host.AplicarFiguraAsync(() =>
            {
                // Cancelar durante a espera da fila não deixa sequer um PNG na pasta de recuperação.
                if (!SessaoValida) return null;
                if (itemInicial is not null && sessao.Revisao.Projeto.Item(itemInicial) is not { Incluido: true })
                    throw new InvalidOperationException("O item selecionado saiu do relatório. Desmarque o vínculo ou restaure o item.");
                efetivandoInsercao = true;
                cancelar.IsEnabled = false;
                estado.Text = "Inserindo a figura no relatório…";
                var chave = sessao.AdicionarImagem(png);
                return new IncluirFigura(id, chave, prancha, titulo, fonteTexto, origem, depoisDe);
            });
            efetivandoInsercao = false;
            if (!SessaoValida) return;
            if (erros.Count > 0)
            {
                aviso.Title = "O recorte não foi inserido";
                aviso.Message = string.Join(Environment.NewLine, erros);
                aviso.IsOpen = true;
                return;
            }
            host.AbrirEditorFigura(id, ferramentaInicial, itemInicial);
            Close();
        }
        catch (Exception e)
        {
            Avisar("Não foi possível recortar a região", e);
        }
        finally
        {
            Inserindo = efetivandoInsercao = false;
            FinalizarOperacao();
            // Se a inserção não fechou a janela, retoma o refino da imagem que foi interrompido para recortar.
            if (!fechada && paginaPronta && !paginaNitida && refinamento is null && documento is not null)
                IniciarRefinamento(documento, indicePagina, camada.Width, camada.Height);
        }
    }

    // O renderizador de PDF pode multiplicar DestinationWidth/Height pela escala de exibição do Windows.
    // O recurso do relatório precisa das mesmas dimensões físicas em qualquer monitor.
    static async Task<byte[]> CodificarRecorteAsync(InMemoryRandomAccessStream render, uint largura, uint altura, double dpi)
    {
        render.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(render);
        var transformar = decoder.PixelWidth == largura && decoder.PixelHeight == altura ? new BitmapTransform()
            : new BitmapTransform { ScaledWidth = largura, ScaledHeight = altura, InterpolationMode = BitmapInterpolationMode.Fant };
        var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transformar,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        using var saida = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, saida);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, largura, altura, dpi, dpi, pixels.DetachPixelData());
        await encoder.FlushAsync();
        using var leitor = new DataReader(saida.GetInputStreamAt(0));
        var bytes = new byte[checked((int)saida.Size)];
        await leitor.LoadAsync((uint)bytes.Length);
        leitor.ReadBytes(bytes);
        return bytes;
    }

    static JsonNode Pt(double dip) => JsonValue.Create(Math.Round(dip * 72 / 96, 2))!;
}
