using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Pmvni.Revisao;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Pmvni.App;

internal sealed class JanelaAprovacao : Window
{
    readonly Grid raiz = new();
    sealed partial class FolhaInterativa : Canvas
    {
        readonly InputSystemCursor mao = InputSystemCursor.Create(InputSystemCursorShape.Hand);
        readonly InputSystemCursor mira = InputSystemCursor.Create(InputSystemCursorShape.Cross);
        readonly InputSystemCursor mover = InputSystemCursor.Create(InputSystemCursorShape.SizeAll);
        readonly InputSystemCursor lateral = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        internal void MostrarMao(bool navegar, bool sobreMarca = false, bool sobreLateral = false) =>
            ProtectedCursor = !navegar ? mira : sobreLateral ? lateral : sobreMarca ? mover : mao;
    }

    readonly FolhaInterativa folha = new();
    uint? ponteiroDeArraste;
    // Arraste de uma marca já posta (carimbo ou observações): a posição só é gravada ao soltar; perder a captura devolve a marca ao lugar.
    readonly ArrasteMarca arrasteMarca = new();
    FrameworkElement? marcaArrastada;
    uint? ponteiroDaMarca;
    // Redimensionamento pelas laterais (2026-12-07): o carimbo muda de tamanho na proporção da arte; as observações mudam só de largura
    // (a letra fica do mesmo tamanho e o texto reflui). O tamanho só é gravado ao soltar; perder a captura volta ao tamanho gravado.
    const double LarguraPadraoSelo = CarimboAprovado.LarguraPt * MarcasAprovacao.DipPorPonto;
    uint? ponteiroDoTamanho;
    FrameworkElement? redimensionada;
    bool puxandoEsquerda;
    double tamanhoInicioPonteiro, tamanhoInicioX, tamanhoInicioLargura;
    // Alças nas laterais do carimbo e das observações postos, para indicar que elas podem ser puxadas.
    readonly Microsoft.UI.Xaml.Shapes.Rectangle alcaEsquerda = Alca(), alcaDireita = Alca(), alcaNotasEsquerda = Alca(), alcaNotasDireita = Alca();
    double LarguraNotasNaFolha => Math.Min(Atual.LarguraNotas, folha.Width > 0 ? folha.Width : Atual.LarguraNotas);
    bool escolhendoNotas;
    Point inicioArraste;
    double inicioHorizontal, inicioVertical;
    readonly Image pagina = new();
    // O Canvas mede a caixa depois do giro. A arte gira dentro dele sem alterar o cálculo do arraste e das alças.
    readonly Canvas selo = new() { IsHitTestVisible = false, Opacity = .9, Visibility = Visibility.Collapsed };
    readonly Image arteSelo = new() { Stretch = Stretch.Uniform };
    readonly Image qrSelo = new();
    string? urlDoSelo;
    readonly Canvas conjuntoSelo = new();
    readonly RotateTransform giro = new();
    // Centralizado, em Arial e na altura de linha do PDF (12 pt), na mesma largura do bloco: o PDF centraliza cada linha nessa largura.
    readonly TextBlock notas = new()
    {
        IsHitTestVisible = false, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontFamily = new FontFamily("Arial"),
        FontSize = 12, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = 16,
        Foreground = new SolidColorBrush(Colors.Black), Visibility = Visibility.Collapsed,
    };
    readonly ScrollViewer vista = new() { ZoomMode = ZoomMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinZoomFactor = .1f, MaxZoomFactor = 5 };
    readonly TextBlock estado = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly InfoBar pendencia = new() { Visibility = Visibility.Collapsed, IsClosable = true };
    readonly TextBlock orientacao = new() { TextAlignment = TextAlignment.Left, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock zoom = new() { Text = "100%" };
    readonly Button mostrarMiniaturas, anterior, proxima, conferir, emitir, editar, posicionar, girar, adicionarNotas, desfazer, refazer;
    readonly PainelMiniaturas miniaturas = new("aprovacao.miniaturas");
    readonly ComboBox seletor = new() { Header = "Folha e arquivo", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly TextBox alvara = new() { Header = "Data do alvará", PlaceholderText = "dd/mm/aaaa" };
    readonly TextBox peticao = new() { Header = "Petição", PlaceholderText = "Número/ano", MaxLength = 80 };
    readonly TextBox profissional = new() { Header = "Profissional", PlaceholderText = "Apenas o nome", MaxLength = 160 };
    readonly TextBox requerente = new() { Header = "Requerente ou proprietário", PlaceholderText = "Apenas o nome", MaxLength = 160 };
    readonly TextBlock resumoQr = new() { TextWrapping = TextWrapping.Wrap };
    readonly LoteAprovacao lote;
    string titular;
    string NomeDoAnalista => DadosRegistroPrancha.NomeAprovador(titular);
    Func<Task<string>>? prepararQr;
    readonly Func<PranchaAprovacao, MarcacaoAprovacao[], byte[]> desenhar;
    readonly TaskCompletionSource<EmissaoAprovacao?> fim = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly List<ObservacaoPrancha> personalizadas = [];
    PreviasDePranchas? previas;
    bool EmRevisao => previas is not null;
    int indice;
    FolhaAprovacao Atual => lote.Folhas[indice];
    PdfDocument? pdf;
    IRandomAccessStream? fluxo;
    byte[]? origem;
    enum Colocacao { Nenhuma, Selo, Notas }
    Colocacao modo;
    bool carregando, fechada, corrigirData;
    const double DipPorPonto = MarcasAprovacao.DipPorPonto;

    JanelaAprovacao(LoteAprovacao lote, ElementTheme tema, string titular, Func<PranchaAprovacao, MarcacaoAprovacao[], byte[]> desenhar)
    {
        this.lote = lote;
        this.titular = titular;
        this.desenhar = desenhar;
        Title = "Emitir processo aprovado";
        JanelaDoMotor.Configurar(this, raiz, tema);
        var estilos = Application.Current.Resources;
        estado.Style = orientacao.Style = zoom.Style = (Style)estilos["PmvniSecondaryTextStyle"];
        AutomationProperties.SetLiveSetting(estado, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(orientacao, AutomationLiveSetting.Polite);
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raiz.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // Mantém a ação principal, a navegação e o zoom juntos. Quando faltar espaço,
        // as ferramentas de marcação descem para uma segunda linha, sem cortar os rótulos.
        var barra = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        var marcas = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        Button Acao(StackPanel grupo, string nome, string glifo, string descricao, Func<Task> executar,
            bool destaque = false, bool apenasIcone = false, bool dicaQuandoDesabilitado = false, string? atalho = null)
        {
            var botao = new Button { Content = nome, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(botao, nome);
            Dicas.Aplicar(botao, nome, descricao, atalho);
            if (apenasIcone)
            {
                botao.Style = (Style)estilos["PmvniComandoFaixa"];
                botao.Content = Icone(glifo);
                botao.Height = MotorInterface.Altura;
                botao.Width = 40;
                botao.Padding = MotorInterface.SemRecuo;
            }
            else
            {
                IconeDeAcao.SetGlifo(botao, glifo);
                FaixaDeOpcoes.ComoComandoDaFaixa(botao, destaque);
                if (destaque) Brilho.SetAtivo(botao, false);
            }
            botao.Click += async (_, _) => await ExecutarAsync(executar);
            grupo.Children.Add(dicaQuandoDesabilitado ? DicasDeBotoesDoDespacho.Suporte(botao) : botao);
            return botao;
        }
        conferir = Acao(barra, "Conferir pranchas", Glifos.Conferir, "Verifica as marcações e abre a prévia de todos os PDFs sem assinar.", ConferirAsync, destaque: true);
        emitir = Acao(barra, "Escolher pasta…", Glifos.AbrirPasta, "Escolha o destino e confirme a emissão do conjunto.", EmitirAsync, destaque: true);
        barra.Children.Add(PainelPrancha.Separador());
        mostrarMiniaturas = Acao(barra, "Miniaturas", Glifos.Painel, "Mostra ou recolhe a lista de folhas de todos os PDFs.", () =>
        {
            miniaturas.Alternar();
            return Task.CompletedTask;
        }, apenasIcone: true);
        anterior = Acao(barra, "Página anterior", Glifos.Voltar, "Volta uma folha mantendo as marcações.", () => NavegarAsync(indice - 1),
            apenasIcone: true, dicaQuandoDesabilitado: true);
        proxima = Acao(barra, "Próxima página", Glifos.Avancar, "Avança uma folha, inclusive para o próximo PDF.", () => NavegarAsync(indice + 1),
            apenasIcone: true, dicaQuandoDesabilitado: true);
        barra.Children.Add(PainelPrancha.Separador());
        Acao(barra, "Diminuir o zoom", Glifos.Diminuir, "Reduz a ampliação da prancha.", () => { vista.ChangeView(null, null, Math.Max(.1f, vista.ZoomFactor / 1.25f)); return Task.CompletedTask; },
            apenasIcone: true);
        zoom.Style = (Style)estilos["PmvniRotuloFaixa"];
        zoom.MinWidth = 44;
        zoom.TextAlignment = TextAlignment.Center;
        barra.Children.Add(zoom);
        Acao(barra, "Aumentar o zoom", Glifos.Aumentar, "Amplia a prancha.", () => { vista.ChangeView(null, null, Math.Min(5, vista.ZoomFactor * 1.25f)); return Task.CompletedTask; },
            apenasIcone: true);
        Acao(barra, "Página inteira", Glifos.PaginaInteira, "Ajusta a prancha à janela para ver todas as marcações.", () =>
        {
            AjustarPagina();
            return Task.CompletedTask;
        }, apenasIcone: true);
        var separador = PainelPrancha.Separador();
        barra.Children.Add(separador);
        editar = Acao(marcas, "Voltar à edição", Glifos.Editar, "Ajuste qualquer folha e confira novamente.", () => ExibirAsync(indice, null));
        posicionar = Acao(marcas, "Posicionar carimbo", Glifos.EmitirProcessoAprovado, "Coloca ou move o carimbo nesta folha.", () => { modo = Colocacao.Selo; return Task.CompletedTask; });
        girar = Acao(marcas, "Girar carimbo", Glifos.Girar, "Gira o carimbo desta folha 90° no sentido horário.",
            () => AlterarMarcas(Atual.GirarCarimbo), dicaQuandoDesabilitado: true);
        adicionarNotas = Acao(marcas, "Observações…", Glifos.Comentario, "Inclua ou altere as observações desta folha.", EscolherNotasAsync);
        desfazer = Acao(marcas, "Desfazer", Glifos.Desfazer, "Desfaz a última alteração das marcações desta folha.",
            () => AlterarMarcas(Atual.Desfazer), dicaQuandoDesabilitado: true, atalho: "Ctrl+Z");
        refazer = Acao(marcas, "Refazer", Glifos.Refazer, "Refaz a última alteração desfeita nesta folha.",
            () => AlterarMarcas(Atual.Refazer), dicaQuandoDesabilitado: true, atalho: "Ctrl+Y");
        void AtalhoHistorico(VirtualKey tecla, VirtualKeyModifiers modificadores, bool repetir)
        {
            var atalho = new KeyboardAccelerator { Key = tecla, Modifiers = modificadores };
            atalho.Invoked += async (_, e) =>
            {
                // Os campos da prancha e as caixas do diálogo mantêm o histórico de texto nativo.
                if (carregando || EmRevisao || FocusManager.GetFocusedElement(raiz.XamlRoot) is TextBox ||
                    !(repetir ? refazer : desfazer).IsEnabled) return;
                e.Handled = true;
                await ExecutarAsync(() => AlterarMarcas(repetir ? Atual.Refazer : Atual.Desfazer));
            };
            raiz.KeyboardAccelerators.Add(atalho);
        }
        AtalhoHistorico(VirtualKey.Z, VirtualKeyModifiers.Control, false);
        AtalhoHistorico(VirtualKey.Y, VirtualKeyModifiers.Control, true);
        AtalhoHistorico(VirtualKey.Z, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, true);
        var comandos = new StackPanel { Orientation = Orientation.Horizontal, Children = { barra, marcas } };
        var ferramentas = new ScrollViewer { Content = comandos, HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        void Organizar()
        {
            var duasLinhas = barra.ActualWidth + marcas.ActualWidth > ferramentas.ActualWidth - (separador.Visibility == Visibility.Visible ? 0 : 13);
            comandos.Orientation = duasLinhas ? Orientation.Vertical : Orientation.Horizontal;
            separador.Visibility = duasLinhas ? Visibility.Collapsed : Visibility.Visible;
        }
        ferramentas.SizeChanged += (_, _) => Organizar();
        marcas.SizeChanged += (_, _) => Organizar();
        raiz.Children.Add(PainelPrancha.FaixaDaJanela("Pranchas", Glifos.EmitirProcessoAprovado, ferramentas, estado: estado));
        var esc = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        esc.Invoked += (_, a) =>
        {
            if (carregando || EmRevisao) return;
            if (Atual.FaltaPosicionar) Atual.Alterar(() => Atual.Escolhidas.Clear());
            pendencia.IsOpen = false;
            if (ponteiroDaMarca is not null) CancelarArrasteDaMarca(); // Esc no meio do arraste devolve a marca ao lugar
            if (ponteiroDoTamanho is not null) CancelarRedimensionamento();
            modo = Colocacao.Nenhuma; Atualizar(); a.Handled = true;
        };
        raiz.KeyboardAccelerators.Add(esc);
        Closed += (_, _) =>
        {
            fechada = true;
            miniaturas.Fechar();
            if (!carregando) fim.TrySetResult(null);
        };
        folha.Background = new SolidColorBrush(Colors.White);
        conjuntoSelo.RenderTransform = giro;
        conjuntoSelo.Children.Add(arteSelo);
        conjuntoSelo.Children.Add(qrSelo);
        selo.Children.Add(conjuntoSelo);
        folha.Children.Add(pagina); folha.Children.Add(selo); folha.Children.Add(alcaEsquerda); folha.Children.Add(alcaDireita); folha.Children.Add(notas);
        folha.Children.Add(alcaNotasEsquerda); folha.Children.Add(alcaNotasDireita);
        vista.Content = folha;
        vista.HorizontalContentAlignment = HorizontalAlignment.Center;
        vista.VerticalContentAlignment = VerticalAlignment.Center;
        vista.Style = (Style)Application.Current.Resources["PmvniRolagemFundoStyle"];
        vista.ViewChanged += (_, _) => { zoom.Text = vista.ZoomFactor.ToString("P0"); PosicionarAlcas(); };
        AutomationProperties.SetName(seletor, "Ir para a folha");
        AutomationProperties.SetName(peticao, "Petição deste PDF, opcional");
        AutomationProperties.SetName(profissional, "Profissional deste PDF, opcional");
        AutomationProperties.SetName(requerente, "Requerente ou proprietário deste PDF, opcional");
        foreach (var item in lote.Folhas)
            seletor.Items.Add(new ComboBoxItem { Content = Rotulo(item) });
        seletor.SelectionChanged += async (_, _) =>
        {
            int destino = seletor.SelectedIndex;
            if (!carregando && destino >= 0 && destino != indice)
                await ExecutarAsync(() => NavegarAsync(destino));
        };
        miniaturas.Escolheu += async destino =>
        {
            if (destino != indice && !carregando && !fechada)
                await ExecutarAsync(() => NavegarAsync(destino));
        };
        var recuo = MotorInterface.RecuoEditor.Bottom;
        var cabecalho = new Grid { ColumnSpacing = 8 };
        // O seletor precisa de mais espaço que o número e a data. Ao estreitar, mantenha a ordem de tabulação.
        for (int i = 0; i < 16; i++) cabecalho.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 5; i++) cabecalho.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Control[] campos = [seletor, alvara, peticao, profissional, requerente];
        foreach (var campo in campos)
        {
            campo.VerticalAlignment = VerticalAlignment.Bottom;
            campo.Margin = new Thickness(0, 0, 0, 6);
            cabecalho.Children.Add(campo);
        }
        void DistribuirCampos(double largura)
        {
            int[] espacos = largura switch
            {
                >= 1080 => [5, 2, 2, 3, 4],
                >= 640 => [8, 4, 4, 8, 8],
                >= 420 => [16, 8, 8, 8, 8],
                _ => [16, 16, 16, 16, 16]
            };
            int posicao = 0;
            for (int i = 0; i < campos.Length; i++)
            {
                Grid.SetRow(campos[i], posicao / 16);
                Grid.SetColumn(campos[i], posicao % 16);
                Grid.SetColumnSpan(campos[i], espacos[i]);
                posicao += espacos[i];
            }
        }
        DistribuirCampos(1080);
        cabecalho.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width != e.PreviousSize.Width) DistribuirCampos(e.NewSize.Width);
        };
        resumoQr.Style = (Style)estilos["PmvniSecondaryTextStyle"];
        var painelDados = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Padding = new Thickness(recuo), Children = { cabecalho, resumoQr } }
        };
        AutomationProperties.SetName(alvara, "Data de emissão do alvará deste PDF, opcional");
        alvara.TextChanging += (_, _) =>
        {
            if (!carregando && corrigirData) pendencia.IsOpen = false;
        };
        var quadro = PainelPrancha.Cartao();
        var raioTopo = GeometriaDoMotor.RaioExterno(MotorInterface.RaioCampo.TopLeft, recuo, quadro.BorderThickness.Top);
        quadro.CornerRadius = new CornerRadius(raioTopo, raioTopo, quadro.CornerRadius.BottomRight, quadro.CornerRadius.BottomLeft);
        quadro.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        quadro.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        quadro.RowDefinitions.Add(new RowDefinition());
        quadro.SizeChanged += (_, e) => painelDados.MaxHeight = Math.Clamp(e.NewSize.Height * .4, 90, 240);
        quadro.Children.Add(painelDados);
        // A conferência precisa exibir também erros, que a área de avisos das páginas filtra.
        pendencia.Margin = new Thickness(recuo, 0, recuo, recuo);
        pendencia.Closed += (_, _) =>
        {
            if (pendencia.IsOpen) return;
            pendencia.Visibility = Visibility.Collapsed;
            corrigirData = false;
        };
        Grid.SetRow(pendencia, 1);
        quadro.Children.Add(pendencia);
        Grid.SetRow(vista, 2);
        quadro.Children.Add(vista);
        quadro.Margin = new Thickness(6);
        var area = miniaturas.AoLadoDe(quadro);
        Grid.SetRow(area, 1);
        raiz.Children.Add(area);
        orientacao.Margin = new Thickness(20, 8, 20, 12);
        Grid.SetRow(orientacao, 2);
        raiz.Children.Add(orientacao);
        folha.PointerWheelChanged += (_, e) =>
        {
            if (!e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift) || carregando || pagina.Source is null) return;
            var ponto = e.GetCurrentPoint(folha);
            ZoomNoPonto(ponto.Position, e.GetCurrentPoint(vista).Position, ponto.Properties.MouseWheelDelta);
            e.Handled = true;
        };
        folha.PointerMoved += (_, e) =>
        {
            if (ponteiroDoTamanho == e.Pointer.PointerId)
            {
                Redimensionar(e.GetCurrentPoint(folha).Position.X);
                e.Handled = true;
            }
            else if (ponteiroDaMarca == e.Pointer.PointerId && marcaArrastada is { } marca)
            {
                var p = e.GetCurrentPoint(folha).Position;
                if (arrasteMarca.Mover(p.X, p.Y, folha.Width, folha.Height, marca.ActualWidth, marca.ActualHeight) is { } nova)
                {
                    Canvas.SetLeft(marca, nova.X); Canvas.SetTop(marca, nova.Y);
                    PosicionarAlcas();
                }
                e.Handled = true;
            }
            else if (ponteiroDeArraste == e.Pointer.PointerId)
            {
                ArrastarAte(e.GetCurrentPoint(vista).Position);
                e.Handled = true;
            }
            else if (modo != Colocacao.Nenhuma && !carregando)
            {
                var p = e.GetCurrentPoint(folha).Position;
                Posicionar(p.X, p.Y, false);
            }
            else if (!carregando)
            {
                var p = e.GetCurrentPoint(folha).Position;
                folha.MostrarMao(true, MarcaEm(p) is not null, LateralEm(p) is not null);
            }
        };
        folha.PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(folha);
            if (!p.Properties.IsLeftButtonPressed || carregando || pagina.Source is null ||
                ponteiroDaMarca is not null || ponteiroDoTamanho is not null || ponteiroDeArraste is not null) return;
            if (modo != Colocacao.Nenhuma) Posicionar(p.Position.X, p.Position.Y, true);
            else if (LateralEm(p.Position) is { } lateral && folha.CapturePointer(e.Pointer))
            {
                // Lateral do carimbo (tamanho, na proporção da arte) ou das observações (só a largura).
                ponteiroDoTamanho = e.Pointer.PointerId;
                IniciarRedimensionamento(lateral.Marca, lateral.Esquerda, p.Position.X);
            }
            else if (MarcaEm(p.Position) is { } marca && folha.CapturePointer(e.Pointer))
            {
                // Marca já posta: arrastar move; soltar sem arrastar é clique (nas observações, reabre a escolha).
                ponteiroDaMarca = e.Pointer.PointerId;
                marcaArrastada = marca;
                arrasteMarca.Iniciar(Canvas.GetLeft(marca), Canvas.GetTop(marca), p.Position.X, p.Position.Y);
            }
            else if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse && folha.CapturePointer(e.Pointer))
            {
                ponteiroDeArraste = e.Pointer.PointerId;
                IniciarArraste(e.GetCurrentPoint(vista).Position);
            }
            else return;
            e.Handled = true;
        };
        folha.PointerReleased += (_, e) =>
        {
            if (ponteiroDoTamanho == e.Pointer.PointerId)
            {
                ConcluirRedimensionamento(e.GetCurrentPoint(folha).Position.X);
                folha.ReleasePointerCapture(e.Pointer);
                e.Handled = true;
                return;
            }
            if (ponteiroDaMarca == e.Pointer.PointerId)
            {
                ConcluirArrasteDaMarca(e.GetCurrentPoint(folha).Position);
                folha.ReleasePointerCapture(e.Pointer);
                e.Handled = true;
                return;
            }
            if (ponteiroDeArraste != e.Pointer.PointerId) return;
            ArrastarAte(e.GetCurrentPoint(vista).Position);
            ponteiroDeArraste = null;
            folha.ReleasePointerCapture(e.Pointer);
            e.Handled = true;
        };
        folha.PointerCaptureLost += (_, e) =>
        {
            if (ponteiroDoTamanho == e.Pointer.PointerId) CancelarRedimensionamento();
            if (ponteiroDaMarca == e.Pointer.PointerId) CancelarArrasteDaMarca();
            if (ponteiroDeArraste == e.Pointer.PointerId) ponteiroDeArraste = null;
        };
        folha.PointerCanceled += (_, e) =>
        {
            if (ponteiroDoTamanho == e.Pointer.PointerId) CancelarRedimensionamento();
            if (ponteiroDaMarca == e.Pointer.PointerId) CancelarArrasteDaMarca();
            if (ponteiroDeArraste == e.Pointer.PointerId) ponteiroDeArraste = null;
        };
        Atualizar();
    }

    static FontIcon Icone(string glifo)
    {
        var icone = new FontIcon { Glyph = glifo, FontSize = Tipografia.Glifo16, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(icone, AccessibilityView.Raw);
        return icone;
    }

    void ZoomNoPonto(Point naFolha, Point naVista, int delta)
    {
        var fator = (float)Math.Clamp(vista.ZoomFactor * Math.Pow(1.25, delta / 120.0), vista.MinZoomFactor, vista.MaxZoomFactor);
        var horizontal = Math.Clamp(naFolha.X * fator - naVista.X, 0, Math.Max(0, folha.Width * fator - vista.ViewportWidth));
        var vertical = Math.Clamp(naFolha.Y * fator - naVista.Y, 0, Math.Max(0, folha.Height * fator - vista.ViewportHeight));
        vista.ChangeView(horizontal, vertical, fator, disableAnimation: true);
    }

    void IniciarArraste(Point ponto)
    {
        inicioArraste = ponto;
        inicioHorizontal = vista.HorizontalOffset;
        inicioVertical = vista.VerticalOffset;
    }

    void ArrastarAte(Point ponto) => vista.ChangeView(inicioHorizontal + inicioArraste.X - ponto.X,
        inicioVertical + inicioArraste.Y - ponto.Y, null, disableAnimation: true);

    Task AlterarMarcas(Action acao)
    {
        acao();
        modo = Atual.FaltaPosicionar ? Colocacao.Notas : Colocacao.Nenhuma;
        PreencherNotas();
        return Task.CompletedTask;
    }

    void DimensionarSelo(double largura)
    {
        var caixa = CarimboAprovado.Caixa(largura, Atual.RotacaoSelo);
        selo.Width = caixa.Largura;
        selo.Height = caixa.Altura;
        arteSelo.Width = largura;
        arteSelo.Height = CarimboAprovado.AlturaPara(largura);
        giro.Angle = Atual.RotacaoSelo;
        Canvas.SetLeft(conjuntoSelo, caixa.OrigemX);
        Canvas.SetTop(conjuntoSelo, caixa.OrigemY);
        conjuntoSelo.Width = largura;
        conjuntoSelo.Height = arteSelo.Height;
        qrSelo.Width = qrSelo.Height = largura * CarimboAprovado.QrLado;
        Canvas.SetLeft(qrSelo, largura * CarimboAprovado.QrX);
        Canvas.SetTop(qrSelo, largura * CarimboAprovado.QrY);
    }

    /// <summary>A marca já posta nesta página sob o ponto (as observações ficam por cima do carimbo).</summary>
    FrameworkElement? MarcaEm(Point p)
    {
        if (EmRevisao || modo != Colocacao.Nenhuma) return null;
        if (Atual.TemNotas && MarcasAprovacao.Contem(Atual.Nx, Atual.Ny, notas.ActualWidth, notas.ActualHeight, p.X, p.Y))
            return notas;
        if (Atual.TemCarimbo && MarcasAprovacao.Contem(Atual.X, Atual.Y, selo.Width, selo.Height, p.X, p.Y)) return selo;
        return null;
    }

    void ConcluirArrasteDaMarca(Point p)
    {
        var marca = marcaArrastada;
        if (marca is not null && arrasteMarca.Mover(p.X, p.Y, folha.Width, folha.Height, marca.ActualWidth, marca.ActualHeight) is { } final)
        {
            Canvas.SetLeft(marca, final.X); Canvas.SetTop(marca, final.Y);
        }
        arrasteMarca.Encerrar();
        ponteiroDaMarca = null;
        marcaArrastada = null;
        if (marca is null) return;
        if (arrasteMarca.Moveu)
        {
            pendencia.IsOpen = false;
            Atual.Alterar(() =>
            {
                if (marca == selo) { Atual.X = Canvas.GetLeft(selo); Atual.Y = Canvas.GetTop(selo); }
                else { Atual.Nx = Canvas.GetLeft(notas); Atual.Ny = Canvas.GetTop(notas); }
            });
            Atualizar();
        }
        else if (marca == notas) _ = ExecutarAsync(EscolherNotasAsync);
    }

    void CancelarArrasteDaMarca()
    {
        arrasteMarca.Encerrar();
        ponteiroDaMarca = null;
        marcaArrastada = null;
        folha.ReleasePointerCaptures();
        Atualizar(); // devolve a marca à posição gravada
    }

    static Microsoft.UI.Xaml.Shapes.Rectangle Alca() => new()
    {
        IsHitTestVisible = false, Visibility = Visibility.Collapsed, RadiusX = 2, RadiusY = 2,
        Fill = new SolidColorBrush(Colors.White), Stroke = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 20, 92, 59)),
    };

    /// <summary>A lateral de uma marca posta nesta página sob o ponto (Esquerda = lateral esquerda), com alcance fixo na tela qualquer que
    /// seja o zoom. As observações ficam por cima do carimbo: as laterais delas vêm primeiro, e sobre elas o carimbo não é pego.</summary>
    (FrameworkElement Marca, bool Esquerda)? LateralEm(Point p)
    {
        if (EmRevisao || modo != Colocacao.Nenhuma) return null;
        var alcance = MarcasAprovacao.AlcanceLateral / Math.Max(.1, vista.ZoomFactor);
        var comNotas = Atual.TemNotas;
        if (comNotas && MarcasAprovacao.LateralEm(Canvas.GetLeft(notas), Canvas.GetTop(notas), notas.ActualWidth, notas.ActualHeight, p.X, p.Y, alcance) is { } n)
            return (notas, n);
        if (!Atual.TemCarimbo) return null;
        if (comNotas && MarcasAprovacao.Contem(Atual.Nx, Atual.Ny, notas.ActualWidth, notas.ActualHeight, p.X, p.Y)) return null;
        return MarcasAprovacao.LateralEm(Canvas.GetLeft(selo), Canvas.GetTop(selo), selo.Width, selo.Height, p.X, p.Y, alcance) is { } s ? (selo, s) : null;
    }

    void IniciarRedimensionamento(FrameworkElement marca, bool esquerda, double ponteiroX)
    {
        redimensionada = marca;
        puxandoEsquerda = esquerda;
        (tamanhoInicioPonteiro, tamanhoInicioX, tamanhoInicioLargura) = marca == selo ? (ponteiroX, Atual.X, Atual.LarguraSelo) : (ponteiroX, Atual.Nx, LarguraNotasNaFolha);
    }

    void Redimensionar(double ponteiroX)
    {
        if (redimensionada == selo)
        {
            var (novoX, novaLargura) = MarcasAprovacao.RedimensionarCarimbo(puxandoEsquerda, tamanhoInicioX, Atual.Y, tamanhoInicioLargura,
                ponteiroX - tamanhoInicioPonteiro, folha.Width, folha.Height, LarguraPadraoSelo, Atual.RotacaoSelo);
            DimensionarSelo(novaLargura);
            Canvas.SetLeft(selo, novoX);
            estado.Text = $"Carimbo: {novaLargura / LarguraPadraoSelo:P0} do tamanho padrão";
        }
        else if (redimensionada == notas)
        {
            var (novoX, novaLargura) = MarcasAprovacao.RedimensionarNotas(puxandoEsquerda, tamanhoInicioX, tamanhoInicioLargura,
                ponteiroX - tamanhoInicioPonteiro, folha.Width);
            notas.Width = novaLargura;
            Canvas.SetLeft(notas, novoX);
            estado.Text = $"Observações: {novaLargura / MarcasAprovacao.LarguraNotasDip:P0} da largura padrão";
        }
        PosicionarAlcas();
    }

    void ConcluirRedimensionamento(double ponteiroX)
    {
        pendencia.IsOpen = false;
        Redimensionar(ponteiroX);
        ponteiroDoTamanho = null;
        Atual.Alterar(() =>
        {
            if (redimensionada == selo) { Atual.X = Canvas.GetLeft(selo); Atual.LarguraSelo = arteSelo.Width; }
            else if (redimensionada == notas)
            {
                Atual.Nx = Canvas.GetLeft(notas); Atual.LarguraNotas = notas.Width;
                // Mais estreito, o texto fica mais alto: sobe o bloco só o necessário para continuar inteiro na folha.
                notas.Measure(new Windows.Foundation.Size(Atual.LarguraNotas, double.PositiveInfinity));
                (Atual.Nx, Atual.Ny) = MarcasAprovacao.Limitar(Atual.Nx, Atual.Ny, folha.Width, folha.Height, Atual.LarguraNotas, notas.DesiredSize.Height);
            }
        });
        redimensionada = null;
        Atualizar();
    }

    void CancelarRedimensionamento()
    {
        ponteiroDoTamanho = null;
        redimensionada = null;
        folha.ReleasePointerCaptures();
        Atualizar(); // devolve a marca ao tamanho gravado
    }

    /// <summary>As alças no meio das laterais do carimbo e das observações, com tamanho fixo na tela qualquer que seja o zoom.</summary>
    void PosicionarAlcas()
    {
        var livre = !EmRevisao && modo == Colocacao.Nenhuma;
        var fator = 1 / Math.Max(.1, vista.ZoomFactor);
        void Alcas(FrameworkElement marca, bool visivel, double largura, double altura, Microsoft.UI.Xaml.Shapes.Rectangle esquerda, Microsoft.UI.Xaml.Shapes.Rectangle direita)
        {
            if (!visivel || !double.IsFinite(largura) || !double.IsFinite(altura))
            {
                esquerda.Visibility = direita.Visibility = Visibility.Collapsed;
                return;
            }
            double l = 6 * fator, a = Math.Min(28 * fator, altura * .6);
            double mx = Canvas.GetLeft(marca), my = Canvas.GetTop(marca);
            foreach (var (alca, cx) in new[] { (esquerda, mx), (direita, mx + largura) })
            {
                alca.Visibility = visivel ? Visibility.Visible : Visibility.Collapsed;
                alca.Width = l; alca.Height = Math.Max(0, a); alca.StrokeThickness = 1.2 * fator;
                Canvas.SetLeft(alca, cx - l / 2); Canvas.SetTop(alca, my + (altura - a) / 2);
            }
        }
        Alcas(selo, livre && Atual.TemCarimbo && selo.Visibility == Visibility.Visible, selo.Width, selo.Height, alcaEsquerda, alcaDireita);
        var comNotas = livre && Atual.TemNotas && notas.Visibility == Visibility.Visible;
        if (comNotas) notas.Measure(new Windows.Foundation.Size(notas.Width, double.PositiveInfinity));
        Alcas(notas, comNotas, notas.Width, notas.DesiredSize.Height, alcaNotasEsquerda, alcaNotasDireita);
    }

    void Posicionar(double px, double py, bool aceita)
    {
        if (EmRevisao || modo == Colocacao.Nenhuma) return;
        bool carimbo = modo == Colocacao.Selo;
        FrameworkElement elemento = carimbo ? selo : notas;
        if (!carimbo && Atual.Escolhidas.Count == 0) return;
        // Mover o ponteiro antes do clique ainda não altera o tamanho gravado ou o histórico.
        if (carimbo) DimensionarSelo(MarcasAprovacao.AjustarLarguraCarimbo(Atual.LarguraSelo, folha.Width, folha.Height, Atual.RotacaoSelo));
        var largura = carimbo ? selo.Width : LarguraNotasNaFolha;
        if (largura > folha.Width || carimbo && selo.Height > folha.Height) return;
        elemento.Width = largura;
        elemento.Visibility = Visibility.Visible;
        if (!carimbo) notas.Measure(new Windows.Foundation.Size(largura, double.PositiveInfinity));
        (px, py) = MarcasAprovacao.Limitar(px, py, folha.Width, folha.Height, largura, carimbo ? selo.Height : notas.DesiredSize.Height);
        Canvas.SetLeft(elemento, px); Canvas.SetTop(elemento, py); elemento.Visibility = Visibility.Visible;
        if (!aceita) return;
        pendencia.IsOpen = false;
        Atual.Alterar(() =>
        {
            if (carimbo) { Atual.X = px; Atual.Y = py; Atual.LarguraSelo = arteSelo.Width; Atual.TemCarimbo = true; }
            else { Atual.Nx = px; Atual.Ny = py; Atual.NotasPosicionadas = true; }
        });
        modo = Atual.FaltaPosicionar ? Colocacao.Notas : Colocacao.Nenhuma;
        Atualizar();
    }

    static string Rotulo(FolhaAprovacao item)
    {
        var marcas = item.FaltaPosicionar ? "Posicione as observações" : (item.TemCarimbo, item.TemNotas) switch
        {
            (true, true) => "Carimbo e observações",
            (true, false) => "Carimbo",
            (false, true) => "Observações",
            _ => "Sem marcações",
        };
        return $"Pág. {item.Pagina + 1}/{item.Arquivo.Folhas.Length} · {marcas} · {item.Arquivo.Nome}";
    }

    void MostrarAviso(InfoBarSeverity gravidade, string titulo, string mensagem)
    {
        if (fechada) return;
        pendencia.Severity = gravidade;
        pendencia.Title = titulo;
        pendencia.Message = mensagem;
        pendencia.Visibility = Visibility.Visible;
        pendencia.IsOpen = true;
    }

    async Task ExecutarAsync(Func<Task> acao)
    {
        if (carregando || fechada || pagina.Source is null || fim.Task.IsCompleted) return;
        carregando = true;
        pendencia.IsOpen = false;
        corrigirData = false;
        try
        {
            // Um segundo toque ou atalho não pode soltar uma marca na folha de destino.
            if (ponteiroDaMarca is not null) CancelarArrasteDaMarca();
            if (ponteiroDoTamanho is not null) CancelarRedimensionamento();
            if (ponteiroDeArraste is not null) { ponteiroDeArraste = null; folha.ReleasePointerCaptures(); }
            if (!EmRevisao)
            {
                Atual.Arquivo.Peticao = peticao.Text.Trim();
                Atual.Arquivo.Profissional = profissional.Text.Trim();
                Atual.Arquivo.Requerente = requerente.Text.Trim();
                Atual.Arquivo.DataAlvara = alvara.Text;
                if (alvara.Text != Atual.Arquivo.DataAlvara) alvara.Text = Atual.Arquivo.DataAlvara;
            }
            conferir.IsEnabled = emitir.IsEnabled = false;
            miniaturas.IsHitTestVisible = mostrarMiniaturas.IsEnabled = seletor.IsEnabled = false;
            alvara.IsEnabled = peticao.IsEnabled = profissional.IsEnabled = requerente.IsEnabled = false;
            await acao();
        }
        catch (Exception e)
        {
            if (!fechada)
            {
                RegistroErros.Gravar("aprovacao.conferencia", e);
                MostrarAviso(InfoBarSeverity.Error, "Não foi possível concluir a operação", e.Message);
            }
        }
        finally
        {
            carregando = false;
            if (fechada) fim.TrySetResult(null);
            else if (!fim.Task.IsCompleted)
            {
                Atualizar();
                if (corrigirData && pendencia.IsOpen)
                {
                    alvara.Focus(FocusState.Programmatic);
                    alvara.SelectAll();
                }
            }
        }
    }

    void Atualizar()
    {
        if (fechada) return;
        folha.MostrarMao(modo == Colocacao.Nenhuma);
        selo.Visibility = !EmRevisao && Atual.TemCarimbo ? Visibility.Visible : Visibility.Collapsed;
        notas.Visibility = !EmRevisao && Atual.TemNotas ? Visibility.Visible : Visibility.Collapsed;
        DimensionarSelo(Atual.LarguraSelo);
        if (Atual.TemNotas) notas.Width = LarguraNotasNaFolha;
        Canvas.SetLeft(selo, Atual.X); Canvas.SetTop(selo, Atual.Y); Canvas.SetLeft(notas, Atual.Nx); Canvas.SetTop(notas, Atual.Ny);
        PosicionarAlcas();
        bool pronta = !carregando && pagina.Source is not null;
        miniaturas.IsHitTestVisible = mostrarMiniaturas.IsEnabled = pronta;
        anterior.IsEnabled = pronta && indice > 0;
        proxima.IsEnabled = pronta && indice + 1 < lote.Folhas.Length;
        DicasDeBotoesDoDespacho.Atualizar(anterior, pronta ? "Esta é a primeira folha." : "Aguarde o carregamento.");
        DicasDeBotoesDoDespacho.Atualizar(proxima, pronta ? "Esta é a última folha." : "Aguarde o carregamento.");
        conferir.Visibility = posicionar.Visibility = girar.Visibility = adicionarNotas.Visibility = desfazer.Visibility = refazer.Visibility =
            EmRevisao ? Visibility.Collapsed : Visibility.Visible;
        editar.Visibility = emitir.Visibility = EmRevisao ? Visibility.Visible : Visibility.Collapsed;
        alvara.IsReadOnly = peticao.IsReadOnly = profissional.IsReadOnly = requerente.IsReadOnly = EmRevisao;
        conferir.IsEnabled = posicionar.IsEnabled = adicionarNotas.IsEnabled = editar.IsEnabled = emitir.IsEnabled =
            seletor.IsEnabled = pronta;
        alvara.IsEnabled = peticao.IsEnabled = profissional.IsEnabled = requerente.IsEnabled = pronta;
        girar.IsEnabled = pronta && !EmRevisao && Atual.TemCarimbo;
        desfazer.IsEnabled = pronta && !EmRevisao && Atual.PodeDesfazer;
        refazer.IsEnabled = pronta && !EmRevisao && Atual.PodeRefazer;
        DicasDeBotoesDoDespacho.Atualizar(girar, "Posicione um carimbo nesta folha para girá-lo.");
        DicasDeBotoesDoDespacho.Atualizar(desfazer, "Não há alterações para desfazer nesta folha.");
        DicasDeBotoesDoDespacho.Atualizar(refazer, "Não há alterações para refazer nesta folha.");
        var opcao = (ComboBoxItem)seletor.Items[indice];
        var rotulo = Rotulo(Atual);
        if (opcao.Content as string != rotulo)
        {
            // O ComboBox mantém uma cópia do texto fechado enquanto a seleção não muda.
            if (seletor.SelectedIndex == indice) seletor.SelectedIndex = -1;
            opcao.Content = rotulo;
        }
        seletor.SelectedIndex = indice;
        if (pronta) miniaturas.Selecionar(indice);
        estado.Text = pagina.Source is null ? "Carregando…" : $"Folha {indice + 1} de {lote.Folhas.Length} · {lote.Folhas.Count(f => f.TemCarimbo)} com carimbo";
        orientacao.Text = modo switch
        {
            Colocacao.Selo => "Clique na folha para posicionar o carimbo de aprovação.",
            Colocacao.Notas => "Clique na folha para posicionar as observações. Esc descarta a seleção ainda sem posição.",
            _ when EmRevisao => "Prévia dos PDFs. Confira as folhas, volte à edição se precisar ou escolha a pasta para confirmar a emissão.",
            _ when Atual.Marcada => "Arraste as marcas para movê-las ou puxe as laterais para ajustar a largura. Clique nas observações para alterá-las. Desfazer e Refazer atuam nesta folha.",
            _ => "Posicione o carimbo e as observações nas folhas desejadas. Use as miniaturas, as setas ou a lista para navegar e confira o conjunto ao final.",
        };
    }

    /// <summary>Abre a escolha das observações com as atuais marcadas. Com o bloco já posto nesta página, a nova escolha o substitui na
    /// mesma posição (só sobe o necessário para caber na folha); sem bloco posto, a escolha passa a ser posicionada com um clique.
    /// Quando outra folha, antes desta, já tem observações, um botão no rodapé traz a mesma seleção para esta folha, no lugar de escolher
    /// de novo: a posição continua sendo escolhida nesta folha e nenhuma outra folha muda.</summary>
    async Task EscolherNotasAsync()
    {
        if (escolhendoNotas) return;
        escolhendoNotas = true;
        try
        {
            var noLugar = Atual.TemNotas;
            var painel = new StackPanel { Spacing = 8 };
            var itens = ObservacaoPrancha.Predefinidas.Concat(personalizadas).ToList();
            var marcadas = MarcasAprovacao.Marcadas(itens, Atual.Escolhidas);
            var caixas = itens.Select((o, i) => new CheckBox { Content = new TextBlock { Text = o.Texto + " " + o.Referencia, TextWrapping = TextWrapping.Wrap }, IsChecked = marcadas[i] }).ToList();
            foreach (var c in caixas) painel.Children.Add(c);
            var nova = new TextBox { Header = "Criar nova observação", AcceptsReturn = true };
            var referencia = new TextBox { Header = "Referência (opcional)" };
            painel.Children.Add(nova); painel.Children.Add(referencia);
            var rolagem = new ScrollViewer { Content = painel, MaxHeight = 520, VerticalAlignment = VerticalAlignment.Top };
            var conteudo = new Grid { RowSpacing = 12 };
            conteudo.RowDefinitions.Add(new RowDefinition());
            conteudo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            conteudo.Children.Add(rolagem);
            var dialogo = new ContentDialog { XamlRoot = raiz.XamlRoot, RequestedTheme = raiz.ActualTheme, Title = noLugar ? "Alterar observações" : "Adicionar observações",
                Content = conteudo, PrimaryButtonText = "Aplicar", CloseButtonText = "Cancelar" };
            // O botão fica fora da rolagem, sempre à vista acima de Aplicar e Cancelar, e só existe quando há de onde repetir.
            var origem = lote.PrimeiraComNotas(Atual);
            var repetirDaOrigem = false;
            if (origem is not null)
            {
                var numero = Array.IndexOf(lote.Folhas, origem) + 1;
                var repetir = new Button { Name = NomeDoBotaoRepetir, Content = $"Repetir as observações da folha {numero}", HorizontalAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(repetir, $"Repetir as observações da folha {numero}");
                ToolTipService.SetToolTip(repetir, noLugar
                    ? $"Troca as observações desta folha pelas mesmas da folha {numero}, no lugar em que o bloco já está."
                    : $"Traz as mesmas observações da folha {numero} para você posicionar nesta folha.");
                repetir.Click += (_, _) => { repetirDaOrigem = true; dialogo.Hide(); };
                Grid.SetRow(repetir, 1);
                conteudo.Children.Add(repetir);
            }
            VisualDialogos.Preparar(dialogo, Glifos.Editar);
            var resposta = await VisualDialogos.ExibirAsync(dialogo);
            if (!repetirDaOrigem && resposta != ContentDialogResult.Primary) return;
            Atual.Alterar(() =>
            {
                if (repetirDaOrigem && origem is not null) Atual.RepetirNotasDe(origem);
                else
                {
                    ObservacaoPrancha? criada = null;
                    if (!string.IsNullOrWhiteSpace(nova.Text))
                    {
                        criada = new ObservacaoPrancha(nova.Text.Trim(), referencia.Text.Trim());
                        if (!itens.Contains(criada)) personalizadas.Add(criada);
                    }
                    Atual.Escolhidas = MarcasAprovacao.Reescolher(itens, caixas.Select(c => c.IsChecked == true).ToArray(), criada);
                }
                PreencherNotas();
                Atual.NotasPosicionadas = noLugar && Atual.Escolhidas.Count > 0;
                if (Atual.TemNotas)
                {
                    var largura = LarguraNotasNaFolha;
                    notas.Width = largura;
                    notas.Measure(new Windows.Foundation.Size(largura, double.PositiveInfinity));
                    (Atual.Nx, Atual.Ny) = MarcasAprovacao.Limitar(Atual.Nx, Atual.Ny, folha.Width, folha.Height, largura, notas.DesiredSize.Height);
                }
            });
            modo = Atual.FaltaPosicionar ? Colocacao.Notas : Colocacao.Nenhuma;
        }
        finally { escolhendoNotas = false; }
    }

    const string NomeDoBotaoRepetir = "RepetirObservacoes";
    const string AbrindoSeletor = "Abrindo a janela do Windows para escolher a pasta…";

    void PreencherNotas()
    {
        notas.Inlines.Clear();
        notas.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "OBSERVAÇÕES:", FontWeight = Microsoft.UI.Text.FontWeights.Bold });
        for (int i = 0; i < Atual.Escolhidas.Count; i++)
        {
            if (i == 0) notas.Inlines.Add(new Microsoft.UI.Xaml.Documents.LineBreak());
            notas.Inlines.Add(new Microsoft.UI.Xaml.Documents.LineBreak());
            notas.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = $"{i + 1:00} – {Atual.Escolhidas[i].Texto} " });
            notas.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = Atual.Escolhidas[i].Referencia, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
        }
    }

    Task NavegarAsync(int nova) => ExibirAsync(nova, previas);

    // A fila de miniaturas trabalha com o mesmo conjunto exibido (original ou conferido).
    // Cada leitura tem seu próprio fluxo. Trocar de PDF no visor não interrompe uma miniatura em curso.
    void DefinirMiniaturas(PreviasDePranchas? revisao)
    {
        miniaturas.Definir(lote.Folhas.Length, i =>
        {
            var item = lote.Folhas[i];
            return $"{item.Arquivo.Nome} · página {item.Pagina + 1} de {item.Arquivo.Folhas.Length}";
        }, async (i, cancelar) =>
        {
            cancelar.ThrowIfCancellationRequested();
            var item = lote.Folhas[i];
            var dados = await Task.Run(() => revisao is null ? item.Arquivo.Original : revisao[item.Arquivo], cancelar);
            using var entrada = new MemoryStream(dados, writable: false).AsRandomAccessStream();
            var documento = await PdfDocument.LoadFromStreamAsync(entrada).AsTask(cancelar);
            return await PainelMiniaturas.RenderizarAsync(documento, (uint)item.Pagina, cancelar);
        });
    }

    void AjustarPagina()
    {
        if (pagina.Source is null) return;
        var escala = Math.Min(Math.Max(1, vista.ActualWidth - 24) / folha.Width, Math.Max(1, vista.ActualHeight - 24) / folha.Height);
        vista.ChangeView(0, 0, (float)Math.Clamp(escala, vista.MinZoomFactor, 1), disableAnimation: true);
    }

    // Só troca a folha e o modo depois de renderizar. Se a prévia falhar, a edição continua utilizável.
    async Task ExibirAsync(int nova, PreviasDePranchas? revisao)
    {
        if (fechada || nova < 0 || nova >= lote.Folhas.Length) return;
        var item = lote.Folhas[nova];
        var bytes = origem != null && ReferenceEquals(Atual.Arquivo, item.Arquivo) && ReferenceEquals(previas, revisao)
            ? origem : await Task.Run(() => revisao is null ? item.Arquivo.Original : revisao[item.Arquivo]);
        if (fechada) return;
        IRandomAccessStream? novoFluxo = null;
        try
        {
            var documento = pdf;
            if (documento is null || origem != bytes)
            {
                novoFluxo = new MemoryStream(bytes, writable: false).AsRandomAccessStream();
                documento = await PdfDocument.LoadFromStreamAsync(novoFluxo);
            }
            using var p = documento.GetPage((uint)item.Pagina);
            using var buffer = new InMemoryRandomAccessStream();
            var largura = (uint)Math.Clamp(p.Size.Width * 1.5, 1, 3200);
            await p.RenderizarNoEditorAsync(buffer, new PdfPageRenderOptions { DestinationWidth = largura });
            buffer.Seek(0);
            var imagem = new BitmapImage(); await imagem.SetSourceAsync(buffer);
            if (fechada) return;
            if (novoFluxo is not null)
            {
                fluxo?.Dispose();
                fluxo = novoFluxo;
                novoFluxo = null;
                pdf = documento;
                origem = bytes;
            }
            var outroArquivo = pagina.Source is null || !ReferenceEquals(Atual.Arquivo, item.Arquivo);
            // O primeiro QR é preparado durante a conferência, inclusive no PDF que já está aberto.
            if (urlDoSelo != item.Arquivo.Url)
            {
                BitmapImage? bitmap = null;
                if (item.Arquivo.Url is { } url)
                {
                    using var dadosQr = new MemoryStream(CarimboAprovado.GerarQr(url));
                    using var fluxoQr = dadosQr.AsRandomAccessStream();
                    bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(fluxoQr);
                    if (fechada) return;
                }
                qrSelo.Source = bitmap;
                urlDoSelo = item.Arquivo.Url;
            }
            var outraPagina = nova != indice;
            var trocarMiniaturas = pagina.Source is null || !ReferenceEquals(previas, revisao);
            indice = nova;
            previas = revisao;
            modo = item.FaltaPosicionar ? Colocacao.Notas : Colocacao.Nenhuma;
            Title = (EmRevisao ? "Conferir pranchas — " :
                prepararQr is not null ? "Editar pranchas · Aprovação com QR — " : "Emitir processo aprovado — ") + item.Arquivo.Nome;
            peticao.Text = item.Arquivo.Peticao;
            alvara.Text = item.Arquivo.DataAlvara;
            profissional.Text = EmRevisao ? item.Arquivo.ProfissionalPublico : item.Arquivo.Profissional;
            requerente.Text = EmRevisao ? item.Arquivo.RequerentePublico : item.Arquivo.Requerente;
            resumoQr.Text = EmRevisao
                ? "O QR exibirá a petição e os nomes preenchidos, com a data de aprovação definida na emissão. " +
                    (NomeDoAnalista is { Length: > 0 } nome ? $"Analista signatário · {nome}." : "O certificado não informa um nome publicável.")
                : "Campos opcionais. O QR exibirá a petição, o profissional e o requerente ou proprietário, a data de aprovação (emissão) e o nome do analista signatário.";
            if (EmRevisao && (profissional.Text != item.Arquivo.Profissional || requerente.Text != item.Arquivo.Requerente))
                resumoQr.Text += " Alguns dados foram omitidos. Para corrigir, volte à edição e informe apenas os nomes.";
            if (!EmRevisao && item.Arquivo.AvisoPeticao is { } aviso) resumoQr.Text = aviso + " " + resumoQr.Text;
            PreencherNotas();
            folha.Width = pagina.Width = item.Largura * DipPorPonto;
            folha.Height = pagina.Height = item.Altura * DipPorPonto;
            pagina.Stretch = Stretch.Fill;
            pagina.Source = imagem;
            if (trocarMiniaturas) DefinirMiniaturas(revisao);
            if (outroArquivo || outraPagina)
            {
                // As dimensões da folha e a fonte da imagem invalidam a medida. O ScrollViewer pode
                // descartar o novo zoom durante esse layout, sobretudo logo após "Página inteira".
                vista.UpdateLayout();
                vista.ChangeView(0, 0, outroArquivo ? 1f : null, disableAnimation: true);
            }
        }
        finally { novoFluxo?.Dispose(); }
    }

    async Task MostrarPendenciaAsync(FolhaAprovacao item, string motivo, LoteAprovacao.Campo alvo = LoteAprovacao.Campo.Marcacoes)
    {
        // A data vale para o PDF inteiro. Se a folha serve para a correção, mantenha o zoom e a posição.
        var data = alvo == LoteAprovacao.Campo.Alvara;
        if (data && ReferenceEquals(Atual.Arquivo, item.Arquivo)) item = Atual;
        if (!ReferenceEquals(Atual, item) || EmRevisao)
            await ExibirAsync(Array.IndexOf(lote.Folhas, item), null);
        if (fechada) return;
        modo = item.FaltaPosicionar ? Colocacao.Notas : Colocacao.Nenhuma;
        corrigirData = data;
        var titulo = data ? item.Arquivo.Nome : $"{item.Arquivo.Nome} · página {item.Pagina + 1}";
        MostrarAviso(InfoBarSeverity.Warning, titulo, motivo);
    }

    async Task ConferirAsync()
    {
        if (lote.Pendencia(exigirQr: prepararQr is not null) is { } pendente)
        {
            await MostrarPendenciaAsync(pendente.Folha, pendente.Motivo, pendente.Alvo);
            return;
        }
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        foreach (var arquivo in lote.Arquivos)
        {
            if (arquivo.AvisoPeticao is { } aviso)
            {
                var atual = arquivo.Peticao.Length == 0 ? "deixar a petição em branco" : $"usar a petição {arquivo.Peticao}";
                var confirmado = await new PerguntasDaJanela(this, () => raiz.XamlRoot).ConfirmarAsync("Conferir a petição",
                    $"{arquivo.Nome}\n{aviso}\nDeseja {atual}?", "Confirmar", "Revisar");
                if (fechada) return;
                if (!confirmado)
                {
                    await MostrarPendenciaAsync(arquivo.Folhas[0], aviso);
                    return;
                }
            }
            if (arquivo.Alvara is not { } data || data <= hoje) continue;
            var perguntas = new PerguntasDaJanela(this, () => raiz.XamlRoot);
            var manter = await perguntas.ConfirmarAsync("A data do alvará é futura",
                $"O alvará de {arquivo.Nome} está com a data {arquivo.DataAlvara}. Deseja mantê-la no carimbo?",
                "Usar esta data", "Corrigir data");
            if (fechada) return;
            if (!manter)
            {
                await MostrarPendenciaAsync(arquivo.Folhas[0],
                    "Corrija a data do alvará ou deixe o campo em branco.", LoteAprovacao.Campo.Alvara);
                return;
            }
        }
        if (prepararQr != null)
        {
            estado.Text = "Preparando o QR e a assinatura…";
            titular = await prepararQr();
            if (fechada) return;
            if (lote.Arquivos.Any(a=>string.IsNullOrWhiteSpace(a.Url)))
                throw new InvalidOperationException("Não foi possível preparar o QR de todas as pranchas.");
        }
        var resultado = new PreviasDePranchas();
        foreach (var arquivo in lote.Arquivos)
        {
            if (fechada) return;
            estado.Text = $"Conferindo PDF {resultado.Count + 1} de {lote.Arquivos.Count}…";
            try
            {
                var marcas = arquivo.Marcacoes();
                await Task.Run(() => resultado.Guardar(arquivo, desenhar(arquivo, marcas)));
            }
            catch (MarcacaoInvalidaException erro)
            {
                await MostrarPendenciaAsync(arquivo.Folhas[erro.Pagina], erro.Message);
                return;
            }
        }
        await ExibirAsync(0, resultado);
        MostrarAviso(InfoBarSeverity.Success, "Prévia pronta", "Confira as pranchas e os dados públicos de cada PDF antes de escolher a pasta de destino.");
    }

    Task EmitirAsync() => EmitirAsync(null);

    async Task EmitirAsync(VigiaDoSeletor.Captura? captura)
    {
        if (previas is null) return;
        // A janela de escolha é do Windows e pode demorar com unidade de rede fora do ar: diga o que está acontecendo.
        estado.Text = AbrindoSeletor;
        var perguntas = new PerguntasDaJanela(this, () => raiz.XamlRoot);
        var pasta = await perguntas.EscolherPastaAsync(captura);
        if (pasta is null || fechada || captura is not null) return;
        await ConfirmarAsync(pasta);
    }

    async Task ConfirmarAsync(string pasta)
    {
        var conferidas = previas!;
        estado.Text = "Conferindo os arquivos de destino…";
        if (await Task.Run(() => DiarioPranchas.HaPendencias(pasta)))
        {
            if (fechada) return;
            var recuperar = await new PerguntasDaJanela(this, () => raiz.XamlRoot).ConfirmarAsync(
                "Recuperar a emissão anterior?",
                $"Foi encontrado um registro de emissão em {pasta}. A recuperação desfaz as trocas não concluídas e limpa cópias temporárias de emissões concluídas. Arquivos divergentes serão preservados.",
                "Recuperar", "Cancelar");
            if (!recuperar || fechada) return;
            await Task.Run(() => DiarioPranchas.Recuperar(pasta));
        }
        if (fechada) return;
        var emissao = await Task.Run(() => lote.PrepararEmissao(pasta, conferidas.De));
        if (fechada || !ReferenceEquals(conferidas, previas)) return;
        var substituir = emissao.Itens.Where(i => i.Substituir).Select(i => Path.GetFileName(i.Destino)).ToArray();
        var resumo = string.Join("\n\n", lote.Arquivos.Select(a => a.Resumo()));
        var assinatura = NomeDoAnalista is { Length: > 0 } nome ? $"Assinatura digital de {nome}." : "Assinatura digital com o certificado selecionado.";
        var texto = $"{pasta}\n\n{resumo}\n\n{assinatura} A data e a hora da prévia serão atualizadas no momento da assinatura.";
        if (emissao.Itens.Any(i => i.Url != null))
            texto += "\n\nConfira os dados antes de assinar. A consulta pública do QR mostrará a petição e os nomes informados em cada PDF, a data da emissão e o nome do analista signatário. O site consulta o registro sem pedir o PDF e não verifica a integridade da cópia. Para imprimir, use alta resolução e teste a leitura.";
        if (substituir.Length > 0)
            texto += "\n\nAs cópias abaixo serão substituídas.\n" + string.Join("\n", substituir);
        var dialogo = new ContentDialog
        {
            XamlRoot = raiz.XamlRoot, RequestedTheme = raiz.ActualTheme, Title = "Emitir as pranchas aprovadas?",
            Content = new ScrollViewer { MaxHeight = 440, Content = new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Left } },
            PrimaryButtonText = substituir.Length > 0 ? "Substituir e emitir" : "Emitir",
            CloseButtonText = "Voltar",
            DefaultButton = substituir.Length > 0 ? ContentDialogButton.Close : ContentDialogButton.Primary,
        };
        VisualDialogos.Preparar(dialogo, Glifos.Conferir);
        if (await VisualDialogos.ExibirAsync(dialogo) == ContentDialogResult.Primary && !fechada)
            fim.TrySetResult(emissao);
    }

    /// <summary>Desenvolvimento (modo --captura): uma prancha fictícia com o carimbo e as observações postos, depois arrastados (pelo mesmo
    /// caminho do ponteiro), a escolha das observações reaberta pelo clique no bloco, o bloco reescolhido no mesmo lugar e o PDF desenhado
    /// com a posição final (certificado autoassinado só da captura). Grava aprovacao-*.png e aprovacao.txt com as posições.</summary>
    internal static async Task CapturarAsync(string pasta, ElementTheme tema)
    {
        try
        {
            await CapturarAprovacaoAsync(pasta, tema);
            await File.WriteAllTextAsync(Path.Combine(pasta, "aprovacao.ok"), "Três folhas conferidas e dois PDFs confirmados.");
        }
        catch (Exception e)
        {
            if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_APENAS") == "aprovacao")
                await File.WriteAllTextAsync(Path.Combine(pasta, "falha.txt"), e.ToString());
            throw;
        }
    }

    static async Task CapturarAprovacaoAsync(string pasta, ElementTheme tema)
    {
        var relato = new List<string>();
        async Task Gravar(FrameworkElement elemento, string nome)
        {
            try { await CapturaXaml.CapturarXamlAsync(elemento, Path.Combine(pasta, nome)); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException) { relato.Add($"{nome}: {e.Message}"); }
        }
        static async Task AcionarNaJanela(JanelaAprovacao janela, Button botao)
        {
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
            await Task.Delay(200);
            for (int i = 0; i < 100 && janela.carregando; i++) await Task.Delay(100);
            if (janela.carregando || janela.fechada) throw new InvalidOperationException("A ação não terminou com a janela aberta.");
        }
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var pedido = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=FULANO DE EXEMPLO (FICTICIO):00000000000, O=Captura, C=BR", rsa,
            System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var certificado = pedido.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        using var analista = new CertificadoAberto(certificado, []);
        var prancha = PranchaDaCaptura(duasFolhas: true);
        var escolhido = Path.Combine(pasta, "entrada-" + Guid.NewGuid().ToString("N") + ".pdf");
        await File.WriteAllBytesAsync(escolhido, prancha);
        try
        {
            var entrada = await Task.Run(() => PranchaAprovacao.Abrir(escolhido, DateTimeOffset.Now));
            int preparos = 0;
            bool conferiu = false;
            await SelecionarAsync(new LoteAprovacao([entrada]), tema, "",
                (a, marcas) => CarimboAprovado.DesenharLote(a.Original, marcas, a.Peticao, analista,
                    DateTimeOffset.Now, alvara: a.Alvara, url: a.Url, profissional: a.ProfissionalPublico, requerente: a.RequerentePublico),
                async janela =>
                {
                    if (janela.pagina.Source is null || janela.lote.Folhas.Length != 2 || preparos != 0 ||
                        janela.miniaturas.IndiceSelecionado != 0 || !janela.Title.Contains("QR", StringComparison.Ordinal))
                        throw new InvalidOperationException("A edição com QR não mostrou a primeira folha antes de preparar o QR.");
                    await Gravar(janela.raiz, "aprovacao-entrada-qr.png");
                    janela.modo = Colocacao.Selo;
                    janela.Posicionar(128, 120, true);
                    janela.peticao.Text = "";
                    janela.alvara.Text = "31/02/2026";
                    await AcionarNaJanela(janela, janela.conferir);
                    janela.raiz.UpdateLayout();
                    await Gravar(janela.raiz, "aprovacao-pendencia.png");
                    var aviso = janela.pendencia;
                    if (preparos != 0 || janela.EmRevisao || !aviso.IsOpen || aviso.Severity != InfoBarSeverity.Warning ||
                        aviso.ActualHeight <= 0 ||
                        aviso.TransformToVisual(janela.vista).TransformPoint(new Point(0, aviso.ActualHeight)).Y > 1 ||
                        !aviso.Message.Contains("alvará", StringComparison.OrdinalIgnoreCase) ||
                        janela.orientacao.Text.Contains("alvará", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("A data inválida deve ser indicada acima da prancha, antes da preparação do QR.");
                    if (!ReferenceEquals(FocusManager.GetFocusedElement(janela.raiz.XamlRoot), janela.alvara) ||
                        janela.alvara.SelectedText != "31/02/2026")
                        throw new InvalidOperationException("A data inválida não recebeu foco e seleção para correção.");
                    janela.alvara.Text = "";
                    await AcionarNaJanela(janela, janela.conferir);
                    if (preparos != 1 || janela.EmRevisao || !aviso.IsOpen || aviso.Severity != InfoBarSeverity.Error ||
                        !aviso.Message.Contains("Drive", StringComparison.Ordinal) || !janela.conferir.IsEnabled ||
                        janela.orientacao.Text.Contains("Drive", StringComparison.Ordinal))
                        throw new InvalidOperationException("A falha do Drive precisa aparecer na faixa e permitir nova tentativa.");
                    await Gravar(janela.raiz, "aprovacao-erro.png");
                    await AcionarNaJanela(janela, janela.conferir);
                    if (preparos != 2 || !janela.EmRevisao || janela.previas is not { } previas || entrada.Peticao != "" ||
                        entrada.DataAlvara != "" || !ReferenceEquals(janela.origem, previas[entrada]) ||
                        !aviso.IsOpen || aviso.Severity != InfoBarSeverity.Success ||
                        janela.emitir.Visibility != Visibility.Visible || !janela.emitir.IsEnabled)
                        throw new InvalidOperationException($"Falha na prévia com data e petição em branco. {aviso.Message}");
                    await Gravar(janela.raiz, "aprovacao-previa-qr.png");
                    await File.WriteAllBytesAsync(Path.Combine(pasta, "aprovacao-qr-teste.pdf"), previas[entrada]);
                    await AcionarNaJanela(janela, janela.editar);
                    if (janela.EmRevisao || janela.qrSelo.Source is null || janela.selo.Visibility != Visibility.Visible ||
                        (janela.Atual.X, janela.Atual.Y) != (128d, 120d))
                        throw new InvalidOperationException("Ao voltar à edição, o QR deve permanecer no carimbo e na posição escolhida.");
                    conferiu = true;
                    janela.fim.TrySetResult(null);
                }, prepararQr: () =>
                {
                    // Mesmo tamanho e alfabeto da emissão. A captura não acessa o Drive nem o validador.
                    if (++preparos == 1)
                        throw new InvalidOperationException("Confira a conexão do Google Drive nos Ajustes e tente novamente.");
                    entrada.Url = "HTTPS://EXAMPLE.INVALID/PMVNI/AMOSTRA-SEM-VALIDADE/592F2A930297D6839AF4567303B5016D";
                    return Task.FromResult(analista.Info.Titular);
                });
            if (!conferiu) throw new InvalidOperationException("A edição com QR foi encerrada antes de concluir a conferência.");
            if (!(await File.ReadAllBytesAsync(escolhido)).SequenceEqual(prancha))
                throw new InvalidOperationException("O fluxo de seleção do PDF não preservou a prancha.");
            relato.Add("PDF com duas folhas aberto para editar antes da conexão com o Drive. Original preservado.");
            relato.Add("Conferir pranchas deu foco à data inválida com aviso superior, permitiu nova tentativa após falha simulada do Drive, abriu a prévia com QR sem data nem petição e preservou o carimbo na reedição.");
        }
        finally { File.Delete(escolhido); }
        async Task Roteiro(JanelaAprovacao janela)
        {
            var recursos = Application.Current.Resources;
            if (janela.posicionar.Style != (Style)recursos["PmvniComandoFaixa"] ||
                janela.girar.Style != janela.posicionar.Style || janela.desfazer.Style != janela.posicionar.Style ||
                janela.refazer.Style != janela.posicionar.Style ||
                janela.anterior.Style != (Style)recursos["PmvniComandoFaixa"] ||
                janela.editar.Style != (Style)recursos["PmvniComandoFaixa"] ||
                janela.conferir.Style != (Style)recursos["PmvniBotaoPrimarioStyle"] ||
                janela.emitir.Style != (Style)recursos["PmvniBotaoPrimarioStyle"])
                throw new InvalidOperationException("Confira a barra de marcações e a barra de prévia das pranchas.");
            await Task.Delay(800);
            if (janela.girar.IsEnabled || janela.desfazer.IsEnabled || janela.refazer.IsEnabled)
                throw new InvalidOperationException("A folha vazia não deve permitir girar, desfazer ou refazer.");
            if (janela.vista.ZoomFactor != 1f) throw new InvalidOperationException("A prancha de aprovação não abriu em 100%.");
            if (janela.miniaturas.Visibility != Visibility.Visible || janela.miniaturas.IndiceSelecionado != 0)
                throw new InvalidOperationException("As miniaturas da aprovação não acompanharam a primeira folha.");
            await Acionar(janela.mostrarMiniaturas);
            if (janela.miniaturas.Visibility != Visibility.Collapsed) throw new InvalidOperationException("As miniaturas não recolheram.");
            await Acionar(janela.mostrarMiniaturas);
            if (janela.miniaturas.Visibility != Visibility.Visible || janela.vista.ZoomFactor != 1f)
                throw new InvalidOperationException("Reabrir as miniaturas alterou o zoom ou não devolveu a lista.");
            async Task ConferirImagemAsync()
            {
                for (var tentativa = 0; tentativa < 50; tentativa++)
                {
                    if (Descendentes(janela.miniaturas).OfType<Image>().Any(i => i.Source is not null && i.ActualWidth > 0)) return;
                    await Task.Delay(100);
                }
                throw new InvalidOperationException("A barra lateral abriu sem renderizar as miniaturas de aprovação.");
            }
            await ConferirImagemAsync();
            await Gravar(janela.miniaturas, "aprovacao-miniaturas.png");
            janela.AjustarPagina();
            var f = janela.folha;
            janela.modo = Colocacao.Selo;
            janela.Posicionar(f.Width - janela.selo.Width - 60, f.Height - janela.selo.Height - 60, true);
            janela.Atual.Escolhidas = [ObservacaoPrancha.Predefinidas[1], ObservacaoPrancha.Predefinidas[2], ObservacaoPrancha.Predefinidas[3]];
            janela.PreencherNotas();
            janela.modo = Colocacao.Notas;
            janela.Posicionar(f.Width - janela.selo.Width - MarcasAprovacao.LarguraNotasDip - 100, f.Height - 420, true);
            await Task.Delay(500);
            // Antes de posicionar a marca, o XAML ainda pode não ter decodificado a imagem.
            var arte = janela.arteSelo;
            if (arte.Source is not BitmapImage bitmap || arte.Stretch != Stretch.Uniform ||
                bitmap.PixelWidth == 0 || Math.Abs(bitmap.PixelHeight - CarimboAprovado.AlturaPara(bitmap.PixelWidth)) > 1 ||
                Math.Abs(arte.ActualHeight - CarimboAprovado.AlturaPara(arte.ActualWidth)) > 1)
                throw new InvalidOperationException("A prévia deve preservar as proporções da arte do carimbo.");
            relato.Add($"Arte {bitmap.PixelWidth} × {bitmap.PixelHeight} px, prévia {arte.ActualWidth:0.0} × {arte.ActualHeight:0.0} DIP.");
            relato.Add($"postas: carimbo ({janela.Atual.X:0},{janela.Atual.Y:0}) observações ({janela.Atual.Nx:0},{janela.Atual.Ny:0}) DIP");
            await Gravar(janela.raiz, "aprovacao-1-postas.png");

            // Redimensionamento pela lateral direita (mesmo caminho do ponteiro): amplia 40% na proporção da arte.
            var esquerdaAntes = janela.Atual.X;
            var (marcaLateral, lado) = janela.LateralEm(new Point(janela.Atual.X + janela.selo.Width, janela.Atual.Y + janela.selo.Height / 2))
                ?? throw new InvalidOperationException("A lateral direita do carimbo não foi encontrada.");
            if (marcaLateral != janela.selo) throw new InvalidOperationException("A lateral pega não é a do carimbo.");
            janela.IniciarRedimensionamento(marcaLateral, lado, janela.Atual.X + janela.selo.Width);
            janela.ponteiroDoTamanho = 0;
            janela.ConcluirRedimensionamento(janela.Atual.X + janela.Atual.LarguraSelo * 1.4);
            relato.Add($"redimensionado: lado {(lado ? "esquerdo" : "direito")}, {janela.Atual.LarguraSelo / LarguraPadraoSelo:P0} do padrão, "
                + $"{janela.selo.Width:0}×{janela.selo.Height:0} DIP (proporção {janela.selo.Width / janela.selo.Height:0.0000}; arte {CarimboAprovado.LarguraPt / CarimboAprovado.AlturaPt:0.0000})"
                + (janela.Atual.X == esquerdaAntes ? ", esquerda parada" : ", ESQUERDA MOVEU"));
            // Arraste: o carimbo para o alto à esquerda e as observações para logo abaixo dele.
            void Arrastar(double deX, double deY, double ateX, double ateY)
            {
                var alvo = janela.MarcaEm(new Point(deX, deY)) ?? throw new InvalidOperationException($"Nenhuma marca em ({deX:0},{deY:0}).");
                janela.ponteiroDaMarca = 0; janela.marcaArrastada = alvo;
                janela.arrasteMarca.Iniciar(Canvas.GetLeft(alvo), Canvas.GetTop(alvo), deX, deY);
                if (janela.arrasteMarca.Mover((deX + ateX) / 2, (deY + ateY) / 2, f.Width, f.Height, alvo.ActualWidth, alvo.ActualHeight) is { } meio)
                {
                    Canvas.SetLeft(alvo, meio.X); Canvas.SetTop(alvo, meio.Y);
                }
                janela.ConcluirArrasteDaMarca(new Point(ateX, ateY));
            }
            Arrastar(janela.Atual.X + 20, janela.Atual.Y + 20, 80, 80);
            Arrastar(janela.Atual.Nx + 20, janela.Atual.Ny + 10, 80, 80 + janela.selo.Height + 30);
            // Largura das observações pela lateral direita: de 420 para 300 DIP; a letra fica igual e o texto reflui.
            var notasAntes = (janela.Atual.Nx, Altura: janela.notas.ActualHeight, Fonte: janela.notas.FontSize);
            var (marcaNotas, ladoNotas) = janela.LateralEm(new Point(janela.Atual.Nx + janela.notas.ActualWidth, janela.Atual.Ny + janela.notas.ActualHeight / 2))
                ?? throw new InvalidOperationException("A lateral direita das observações não foi encontrada.");
            if (marcaNotas != janela.notas) throw new InvalidOperationException("A lateral pega não é a das observações.");
            janela.IniciarRedimensionamento(marcaNotas, ladoNotas, janela.Atual.Nx + janela.notas.ActualWidth);
            janela.ponteiroDoTamanho = 0;
            janela.ConcluirRedimensionamento(janela.Atual.Nx + 300);
            janela.notas.UpdateLayout();
            relato.Add($"observações: largura {janela.Atual.LarguraNotas:0} DIP, altura {notasAntes.Altura:0} -> {janela.notas.ActualHeight:0} DIP, letra {notasAntes.Fonte} -> {janela.notas.FontSize}"
                + (janela.Atual.Nx == notasAntes.Nx ? ", esquerda parada" : ", ESQUERDA MOVEU"));
            await Task.Delay(400);
            relato.Add($"arrastadas: carimbo ({janela.Atual.X:0},{janela.Atual.Y:0}) observações ({janela.Atual.Nx:0},{janela.Atual.Ny:0}) DIP");
            await Gravar(janela.raiz, "aprovacao-2-arrastadas.png");

            // Clique simples no bloco: reabre a escolha com as atuais marcadas.
            var (antesX, antesY) = (janela.Atual.Nx, janela.Atual.Ny);
            var cliqueEm = new Point(janela.Atual.Nx + 30, janela.Atual.Ny + 8);
            janela.ponteiroDaMarca = 0; janela.marcaArrastada = janela.MarcaEm(cliqueEm);
            janela.arrasteMarca.Iniciar(janela.Atual.Nx, janela.Atual.Ny, cliqueEm.X, cliqueEm.Y);
            janela.ConcluirArrasteDaMarca(new Point(cliqueEm.X + 1, cliqueEm.Y + 1));
            await Task.Delay(900);
            var dialogo = VisualTreeHelper.GetOpenPopupsForXamlRoot(janela.raiz.XamlRoot).Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault();
            if (dialogo is null) { relato.Add("ERRO: o clique no bloco não reabriu a escolha."); return; }
            var caixas = Descendentes(dialogo).OfType<CheckBox>().ToList();
            var livre = Descendentes(dialogo).OfType<TextBox>().First(t => t.AcceptsReturn);
            livre.Focus(FocusState.Programmatic);
            livre.Text = "Nota livre da captura.";
            relato.Add($"reaberta: \"{dialogo.Title}\", {caixas.Count(c => c.IsChecked == true)} de {caixas.Count} marcadas");
            await Gravar(dialogo, "aprovacao-3-reaberta.png");
            caixas[2].IsChecked = false; caixas[0].IsChecked = true; caixas[6].IsChecked = true; // troca a escolha
            var aplicar = Descendentes(dialogo).OfType<Button>().First(b => b.Name == "PrimaryButton");
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(aplicar)).Invoke();
            await Task.Delay(700);
            relato.Add($"reescolhida: {janela.Atual.Escolhidas.Count} observações; bloco ({janela.Atual.Nx:0},{janela.Atual.Ny:0}) DIP, antes ({antesX:0},{antesY:0})"
                + (janela.Atual.Nx == antesX && janela.Atual.Ny == antesY ? " — mesma posição" : " — MUDOU DE POSIÇÃO"));
            await Gravar(janela.raiz, "aprovacao-4-reescolhida.png");
            // Um só fluxo de três folhas em dois PDFs. A segunda nota sem posição precisa devolver à folha correta.
            Task Acionar(Button botao) => AcionarNaJanela(janela, botao);
            async Task EscolherMiniatura(int destino)
            {
                janela.miniaturas.AcionarParaCaptura(destino);
                for (var i = 0; i < 100 && (janela.carregando || janela.indice != destino); i++) await Task.Delay(100);
                if (janela.carregando || janela.indice != destino || janela.miniaturas.IndiceSelecionado != destino ||
                    janela.seletor.SelectedIndex != destino)
                    throw new InvalidOperationException($"A miniatura da folha {destino + 1} não acompanhou a navegação.");
            }
            var primeira = janela.Atual.ParaPdf();
            var zoomPrimeira = janela.vista.ZoomFactor;
            janela.profissional.Text = "Ana Duarte";
            janela.requerente.Text = "Lucas Maia";
            await EscolherMiniatura(1);
            if (janela.indice != 1 || janela.Atual.Marcada) throw new InvalidOperationException("A segunda folha herdou marcas.");
            if (janela.profissional.Text != "Ana Duarte" || janela.requerente.Text != "Lucas Maia")
                throw new InvalidOperationException("A troca de folha perdeu os dados públicos do mesmo PDF.");
            if (janela.vista.ZoomFactor != zoomPrimeira) throw new InvalidOperationException("A troca entre folhas do mesmo PDF alterou o zoom.");
            janela.modo = Colocacao.Selo; janela.Posicionar(80, 80, true);
            janela.Atual.Escolhidas = [new("Anotação da segunda folha.", "")];
            await EscolherMiniatura(2);
            if (janela.indice != 2 || janela.Atual.Pagina != 0) throw new InvalidOperationException("Não avançou ao segundo PDF.");
            if (janela.profissional.Text != "" || janela.requerente.Text != "")
                throw new InvalidOperationException("O segundo PDF herdou os nomes do primeiro.");
            janela.requerente.Text = "Marina Leal";
            // ChangeView pode concluir no próximo ciclo de composição, mesmo sem animação.
            for (var i = 0; i < 40 && janela.vista.ZoomFactor != 1f; i++) await Task.Delay(50);
            if (janela.peticao.Text != "00043/2026" || janela.vista.ZoomFactor != 1f)
                throw new InvalidOperationException($"Troca de PDF por miniatura: petição '{janela.peticao.Text}', zoom {janela.vista.ZoomFactor:P2}. {janela.pendencia.Message}");
            janela.modo = Colocacao.Selo; janela.Posicionar(110, 90, true);
            await Acionar(janela.girar);
            var girado = janela.Atual.ParaPdf();
            if (girado.RotacaoCarimbo != 90 || janela.giro.Angle != 90 || janela.selo.Width >= janela.selo.Height ||
                janela.selo.Height != janela.arteSelo.Width || janela.lote.Folhas[0].RotacaoSelo != 0)
                throw new InvalidOperationException("O carimbo não girou individualmente na terceira folha.");
            await Acionar(janela.desfazer);
            if (janela.Atual.RotacaoSelo != 0 || !janela.refazer.IsEnabled || (janela.Atual.X, janela.Atual.Y) != (110d, 90d))
                throw new InvalidOperationException("Desfazer o giro não recuperou o carimbo original.");
            await Acionar(janela.refazer);
            if (janela.Atual.RotacaoSelo != 90 || janela.refazer.IsEnabled)
                throw new InvalidOperationException("Refazer não recuperou o giro.");
            var direita = janela.Atual.X + janela.selo.Width;
            janela.IniciarRedimensionamento(janela.selo, false, direita);
            janela.ponteiroDoTamanho = 0;
            janela.ConcluirRedimensionamento(direita + 30);
            janela.selo.UpdateLayout();
            if (Math.Abs(janela.Atual.X + janela.selo.Width - direita - 30) > .01)
                throw new InvalidOperationException("A alça do carimbo girado não acompanhou o ponteiro.");
            Arrastar(janela.Atual.X + 20, janela.Atual.Y + 20, 120, 120);
            if (Math.Abs(janela.Atual.X - 100) > .01 || Math.Abs(janela.Atual.Y - 100) > .01)
                throw new InvalidOperationException("O carimbo girado não acompanhou o arraste.");
            await Gravar(janela.raiz, "aprovacao-11-giro.png");
            await Acionar(janela.conferir);
            if (janela.indice != 1 || janela.miniaturas.IndiceSelecionado != 1 || janela.modo != Colocacao.Notas || janela.EmRevisao)
                throw new InvalidOperationException("Não retornou à nota sem posição.");
            // Altura e sobreposição são verificadas pelo próprio desenho. Um erro não pode fechar a janela.
            janela.Posicionar(85, 85, true);
            await Acionar(janela.conferir);
            if (janela.indice != 1 || janela.EmRevisao || !janela.pendencia.IsOpen ||
                janela.pendencia.Severity != InfoBarSeverity.Warning || !janela.pendencia.Message.Contains("sobrepõem"))
                throw new InvalidOperationException("A sobreposição não foi informada na folha correta.");
            janela.modo = Colocacao.Notas;
            janela.Posicionar(100, 380, true);
            await Acionar(janela.anterior);
            var volta = janela.Atual.ParaPdf();
            if (janela.indice != 0 || volta.X != primeira.X || volta.LarguraCarimbo != primeira.LarguraCarimbo ||
                volta.Bloco != primeira.Bloco || !volta.Observacoes.SequenceEqual(primeira.Observacoes) ||
                !volta.Observacoes.Any(o => o.Texto == "Nota livre da captura."))
                throw new InvalidOperationException("A primeira folha perdeu as marcações.");
            await Acionar(janela.conferir);
            if (!janela.EmRevisao || janela.previas?.Count != 2) throw new InvalidOperationException(janela.pendencia.Message);
            await ConferirImagemAsync();
            if (janela.miniaturas.IndiceSelecionado != 0) throw new InvalidOperationException("A conferência não voltou à primeira miniatura.");
            await EscolherMiniatura(2);
            if (!janela.EmRevisao || !janela.peticao.IsReadOnly || !janela.profissional.IsReadOnly || !janela.requerente.IsReadOnly ||
                janela.profissional.Text != "" || janela.requerente.Text != "Marina Leal")
                throw new InvalidOperationException("A conferência não preservou os dados públicos do segundo PDF.");
            if (janela.girar.IsEnabled || janela.desfazer.IsEnabled || janela.refazer.IsEnabled || janela.Atual.RotacaoSelo != 90)
                throw new InvalidOperationException("A conferência perdeu o giro ou permitiu mudar as marcas.");
            await Gravar(janela.raiz, "aprovacao-12-giro-conferido.png");
            await EscolherMiniatura(0);
            await ConferirImagemAsync();
            await Gravar(janela.raiz, "aprovacao-7-conferencia.png");
            await Acionar(janela.proxima);
            await Acionar(janela.editar);
            if (janela.EmRevisao || janela.indice != 1 || janela.miniaturas.IndiceSelecionado != 1 || !janela.Atual.TemNotas)
                throw new InvalidOperationException("O retorno à edição perdeu as anotações.");
            janela.modo = Colocacao.Selo; janela.Posicionar(120, 110, true);
            await Acionar(janela.conferir);
            if (!janela.EmRevisao) throw new InvalidOperationException(janela.pendencia.Message);
            // O seletor de pasta de verdade, pelo mesmo caminho do botão "Escolher pasta…": quanto tempo leva para aparecer. É fechado
            // sem escolher nada (a confirmação abaixo usa a pasta da captura).
            // Com o limite do vigia em zero, esta abertura também prova que a demora de um seletor fica registrada em logs.
            var captura = new VigiaDoSeletor.Captura();
            var dona = WinRT.Interop.WindowNative.GetWindowHandle(janela);
            var inicioDoSeletor = DateTime.UtcNow.AddSeconds(-1);
            var relogio = System.Diagnostics.Stopwatch.StartNew();
            var escolhendo = janela.ExecutarAsync(() => janela.EmitirAsync(captura));
            if (janela.estado.Text != AbrindoSeletor) throw new InvalidOperationException("A janela não avisou que o seletor de pasta estava abrindo.");
            // Se o roteiro procurasse a janela por conta própria, poderia fechá-la entre duas leituras do vigia.
            var concluida = await Task.WhenAny(captura.Visivel.Task, escolhendo).WaitAsync(TimeSpan.FromMinutes(3));
            var seletor = concluida == captura.Visivel.Task ? await captura.Visivel.Task : 0;
            if (seletor == 0) throw new InvalidOperationException("A seleção terminou antes que o vigia observasse a janela da aprovação.");
            relato.Add($"seletor de pasta: visível em {relogio.Elapsed.TotalSeconds:0.0} s");
            if (VigiaDoSeletor.Fechar(seletor, seletor) || !VigiaDoSeletor.Fechar(seletor, dona))
                throw new InvalidOperationException("O cancelamento do seletor precisa conferir a janela que o abriu.");
            await escolhendo.WaitAsync(TimeSpan.FromSeconds(30));
            relato.Add($"seletor de pasta: devolvido em {relogio.Elapsed.TotalSeconds:0.0} s");
            await captura.RegistroConcluido.Task.WaitAsync(TimeSpan.FromSeconds(45));
            var registro = Directory.Exists(RegistroErros.Pasta)
                ? new DirectoryInfo(RegistroErros.Pasta).EnumerateFiles("erro-*.txt")
                    .Where(f => RegistroErros.NomeDeRegistro(f.Name) && f.LastWriteTimeUtc >= inicioDoSeletor)
                    .Select(f => File.ReadAllText(f.FullName)).FirstOrDefault(t => t.Contains("origem: " + VigiaDoSeletor.Origem))
                : null;
            var raizSistema = Path.GetPathRoot(Environment.SystemDirectory);
            if (registro is null || !registro.Contains("seletor: escolher pasta") || !registro.Contains("janela: visível em ")
                || !registro.Contains("PickerHost") || !registro.Contains("tela do Editor respondeu")
                || string.IsNullOrEmpty(raizSistema) || !registro.Split('\n').Any(l => l.StartsWith("unidades: ") && l.Contains(raizSistema, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("O vigia não registrou a abertura do seletor de pasta:\n" + registro);
            relato.Add("vigia do seletor: " + string.Join(" | ", registro.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("janela:") || l.StartsWith("aos ") || l.StartsWith("unidades:"))));
            var confirmacao = janela.ExecutarAsync(() => janela.ConfirmarAsync(pasta));
            await Task.Delay(600);
            var final = VisualTreeHelper.GetOpenPopupsForXamlRoot(janela.raiz.XamlRoot).Select(p => p.Child).OfType<ContentDialog>().Single();
            await Gravar(final, "aprovacao-8-resumo.png");
            var emitir = Descendentes(final).OfType<Button>().First(b => b.Name == "PrimaryButton");
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(emitir)).Invoke();
            await confirmacao.WaitAsync(TimeSpan.FromSeconds(4));
            relato.Add("Três folhas em dois PDFs, nota livre, ida e volta, pendência e sobreposição na segunda folha, conferência, reedição e confirmação única.");
        }
        var outra = PranchaDaCaptura();
        var lote = new LoteAprovacao([
            new("PRANCHA FICTÍCIA.pdf", prancha, "00042/2026", CarimboAprovado.DimensoesVisiveis(prancha)),
            new("OUTRA PRANCHA.pdf", outra, "00043/2026", CarimboAprovado.DimensoesVisiveis(outra))]);
        var emissao = await SelecionarAsync(lote, tema, analista.Info.Titular,
            (a, marcas) => CarimboAprovado.DesenharLote(a.Original, marcas, a.Peticao, analista,
                DateTimeOffset.Now, mostrarCertificado: true, matricula: "123456"), async janela =>
        {
            try { await Roteiro(janela); }
            catch (Exception e) { relato.Add("ERRO no roteiro: " + e); }
            finally { janela.fim.TrySetResult(null); }
        });
        if (emissao?.Itens.Count != 2) { relato.Add("ERRO: a janela não devolveu as pranchas."); }
        else
        {
            if (emissao.Itens[1].Marcas.Single().RotacaoCarimbo != 90 || emissao.Itens[0].Marcas.Any(m => m.RotacaoCarimbo != 0))
                throw new InvalidOperationException("A emissão não preservou a rotação de cada folha.");
            if (emissao.Itens[0].Profissional != "Ana Duarte" || emissao.Itens[0].Requerente != "Lucas Maia" ||
                emissao.Itens[1].Profissional != "" || emissao.Itens[1].Requerente != "Marina Leal")
                throw new InvalidOperationException("A emissão não preservou os dados públicos individuais dos PDFs.");
            relato.Add("Nomes por PDF mantidos entre folhas e separados entre arquivos até a confirmação.");
            relato.Add("Giro individual de 90° no segundo PDF, Desfazer e Refazer, tamanho, arraste e conferência verificados.");
            var marca = lote.Folhas[0].ParaPdf();
            var desenhada = emissao.Itens[0].Desenhada;
            relato.Add($"PDF: carimbo ({marca.X:0.0},{marca.Y:0.0}) pt, largura {marca.LarguraCarimbo:0.0} pt; observações {marca.Bloco} pt; {marca.Observacoes.Count} itens");
            using var fluxo = new MemoryStream(desenhada).AsRandomAccessStream();
            var pdf = await PdfDocument.LoadFromStreamAsync(fluxo);
            using var pagina = pdf.GetPage(0);
            using (var arquivo = File.Create(Path.Combine(pasta, "aprovacao-5-pdf.png")))
                await pagina.RenderizarNoEditorAsync(arquivo.AsRandomAccessStream(), new PdfPageRenderOptions { DestinationWidth = 1600 });
            // O carimbo ampliado, para conferir a data, a petição e o visto do analista no campo "Analista Técnico".
            using (var arquivo = File.Create(Path.Combine(pasta, "aprovacao-6-carimbo.png")))
                await pagina.RenderizarNoEditorAsync(arquivo.AsRandomAccessStream(), new PdfPageRenderOptions
                {
                    SourceRect = new Rect((float)(marca.X * DipPorPonto - 8), (float)(marca.Y * DipPorPonto - 8),
                        (float)(marca.LarguraCarimbo * DipPorPonto + 16), (float)(CarimboAprovado.AlturaPara(marca.LarguraCarimbo) * DipPorPonto + 16)),
                    DestinationWidth = 1400,
                });
        }
        // Repetir numa folha as observações da primeira (três folhas em dois PDFs, a segunda de outro tamanho e a terceira com nota própria).
        async Task RoteiroRepetir(JanelaAprovacao janela)
        {
            await Task.Delay(800);
            var folhas = janela.lote.Folhas;
            async Task<(ContentDialog Dialogo, List<CheckBox> Caixas, Button? Repetir, Task Escolha)> Abrir()
            {
                var escolha = janela.ExecutarAsync(janela.EscolherNotasAsync);
                await Task.Delay(900);
                var dialogo = VisualTreeHelper.GetOpenPopupsForXamlRoot(janela.raiz.XamlRoot).Select(p => p.Child).OfType<ContentDialog>().Single();
                return (dialogo, Descendentes(dialogo).OfType<CheckBox>().ToList(),
                    Descendentes(dialogo).OfType<Button>().SingleOrDefault(b => b.Name == NomeDoBotaoRepetir), escolha);
            }
            static async Task Acionar(Button botao, Task escolha)
            {
                ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(botao)).Invoke();
                await escolha.WaitAsync(TimeSpan.FromSeconds(4));
                await Task.Delay(300);
            }
            static Button Aplicar(ContentDialog dialogo) => Descendentes(dialogo).OfType<Button>().First(b => b.Name == "PrimaryButton");
            async Task Avancar()
            {
                ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(janela.proxima)).Invoke();
                await Task.Delay(200);
                for (int i = 0; i < 100 && janela.carregando; i++) await Task.Delay(100);
                await Task.Delay(400);
            }
            // Primeira folha: escolha comum. Sem observações em nenhuma folha, não há botão de repetir.
            var (dialogo, caixas, repetir, escolha) = await Abrir();
            if (repetir is not null) throw new InvalidOperationException("O botão de repetir apareceu sem haver de onde repetir.");
            caixas[1].IsChecked = caixas[2].IsChecked = true;
            await Acionar(Aplicar(dialogo), escolha);
            var f = janela.folha;
            janela.Posicionar(f.Width - 500, f.Height - 420, true);
            folhas[0].LarguraNotas = 360;
            var primeira = (folhas[0].Nx, folhas[0].Ny, Escolhidas: folhas[0].Escolhidas.ToArray());
            var propria = new ObservacaoPrancha("Nota própria da terceira folha.", "");
            folhas[2].Escolhidas = [propria];
            folhas[2].NotasPosicionadas = true;
            folhas[2].Nx = 90; folhas[2].Ny = 70;
            // Segunda folha, sem observações: o botão traz as da primeira para posicionar aqui; as outras folhas não mudam.
            await Avancar();
            (dialogo, caixas, repetir, escolha) = await Abrir();
            if (repetir is null || (string)repetir.Content != "Repetir as observações da folha 1")
                throw new InvalidOperationException("O botão de repetir não aponta para a primeira folha.");
            // O botão fica fora da rolagem: inteiro à vista, abaixo da lista e acima de Aplicar e Cancelar.
            var limite = repetir.TransformToVisual(dialogo).TransformBounds(new Rect(0, 0, repetir.ActualWidth, repetir.ActualHeight));
            var rolagem = Descendentes(dialogo).OfType<ScrollViewer>().First(s => s.Content is StackPanel);
            var baseDaLista = rolagem.TransformToVisual(dialogo).TransformBounds(new Rect(0, 0, rolagem.ActualWidth, rolagem.ActualHeight)).Bottom;
            var topoDosBotoes = Aplicar(dialogo).TransformToVisual(dialogo).TransformPoint(new Point(0, 0)).Y;
            if (repetir.ActualHeight <= 0 || limite.Top < baseDaLista || limite.Bottom > topoDosBotoes)
                throw new InvalidOperationException($"O botão de repetir ficou cortado no diálogo: lista até {baseDaLista:0}, botão {limite.Top:0}–{limite.Bottom:0}, Aplicar em {topoDosBotoes:0}.");
            relato.Add($"repetir: \"{repetir.Content}\"");
            await Gravar(dialogo, "aprovacao-9-repetir.png");
            await Acionar(repetir, escolha);
            if (janela.indice != 1 || janela.modo != Colocacao.Notas || !janela.Atual.FaltaPosicionar || janela.Atual.LarguraNotas != 360 ||
                !janela.Atual.Escolhidas.SequenceEqual(primeira.Escolhidas))
                throw new InvalidOperationException("O botão não trouxe as observações da primeira folha para posicionar nesta.");
            janela.Posicionar(60, 60, true);
            await Task.Delay(400);
            if (!janela.Atual.TemNotas || janela.Atual.Nx != 60 || janela.Atual.Ny != 60 || janela.notas.Visibility != Visibility.Visible)
                throw new InvalidOperationException("As observações repetidas não ficaram na posição escolhida nesta folha.");
            if ((folhas[0].Nx, folhas[0].Ny) != (primeira.Nx, primeira.Ny) || !folhas[0].Escolhidas.SequenceEqual(primeira.Escolhidas) || !folhas[0].TemNotas ||
                folhas[2].Escolhidas.Single() != propria)
                throw new InvalidOperationException("Repetir numa folha alterou as outras.");
            await Gravar(janela.raiz, "aprovacao-10-repetida.png");
            relato.Add($"repetida: {janela.Atual.Escolhidas.Count} observações da folha 1 na folha 2, em ({janela.Atual.Nx:0},{janela.Atual.Ny:0}) DIP; folha 1 em ({folhas[0].Nx:0},{folhas[0].Ny:0})");
            // Terceira folha, com nota própria já posta: o botão troca a seleção e o bloco fica onde estava.
            await Avancar();
            (dialogo, caixas, repetir, escolha) = await Abrir();
            if (repetir is null) throw new InvalidOperationException("A terceira folha não oferece repetir.");
            await Acionar(repetir, escolha);
            if (janela.indice != 2 || janela.modo != Colocacao.Nenhuma || !janela.Atual.TemNotas || janela.Atual.Nx != 90 || janela.Atual.Ny != 70 ||
                !janela.Atual.Escolhidas.SequenceEqual(primeira.Escolhidas))
                throw new InvalidOperationException("A nota própria não foi trocada no mesmo lugar.");
            // A escolha comum continua valendo só para a folha em que é feita.
            (dialogo, caixas, repetir, escolha) = await Abrir();
            caixas[2].IsChecked = false;
            await Acionar(Aplicar(dialogo), escolha);
            if (janela.Atual.Escolhidas.Count != 1 || folhas[0].Escolhidas.Count != 2 || folhas[1].Escolhidas.Count != 2)
                throw new InvalidOperationException("A escolha individual alterou as outras folhas.");
            relato.Add("Botão de repetir: ausente sem origem, posiciona na folha sem bloco, troca no lugar na folha com bloco; outras folhas intactas.");
        }
        var repetida = PranchaDaCaptura(duasFolhas: true);
        await SelecionarAsync(new LoteAprovacao([
            new("PRANCHA REPETIDA.pdf", repetida, "00044/2026", CarimboAprovado.DimensoesVisiveis(repetida)),
            new("OUTRA REPETIDA.pdf", outra, "00045/2026", CarimboAprovado.DimensoesVisiveis(outra))]), tema, analista.Info.Titular,
            (a, marcas) => CarimboAprovado.DesenharLote(a.Original, marcas, a.Peticao, analista,
                DateTimeOffset.Now, mostrarCertificado: true, matricula: "123456"), async janela =>
        {
            try { await RoteiroRepetir(janela); }
            catch (Exception e) { relato.Add("ERRO no roteiro de repetir: " + e); }
            finally { janela.fim.TrySetResult(null); }
        });
        await File.WriteAllLinesAsync(Path.Combine(pasta, "aprovacao.txt"), relato);
        if (relato.Any(linha => linha.StartsWith("ERRO", StringComparison.Ordinal)))
            throw new InvalidOperationException(string.Join(Environment.NewLine, relato));
    }

    static IEnumerable<DependencyObject> Descendentes(DependencyObject raiz)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(raiz); i++)
        {
            var filho = VisualTreeHelper.GetChild(raiz, i);
            yield return filho;
            foreach (var neto in Descendentes(filho)) yield return neto;
        }
    }

    /// <summary>Uma prancha A3 deitada, fictícia, só com moldura e um retângulo de desenho (sem texto, sem depender de fontes), para a captura.</summary>
    static byte[] PranchaDaCaptura(bool duasFolhas = false)
    {
        using var doc = new PdfSharp.Pdf.PdfDocument();
        var folha = doc.AddPage();
        folha.Width = PdfSharp.Drawing.XUnit.FromMillimeter(420);
        folha.Height = PdfSharp.Drawing.XUnit.FromMillimeter(297);
        using (var g = PdfSharp.Drawing.XGraphics.FromPdfPage(folha))
        {
            var largura = folha.Width.Point; var altura = folha.Height.Point;
            g.DrawRectangle(new PdfSharp.Drawing.XPen(PdfSharp.Drawing.XColors.Black, 1.5), 28, 14, largura - 42, altura - 28);
            g.DrawRectangle(new PdfSharp.Drawing.XPen(PdfSharp.Drawing.XColors.Gray, .8), 80, 60, 420, 300);
        }
        if (duasFolhas) doc.AddPage();
        using var saida = new MemoryStream();
        doc.Save(saida);
        return saida.ToArray();
    }

    public static async Task<EmissaoAprovacao?> SelecionarAsync(LoteAprovacao lote, ElementTheme tema, string titular,
        Func<PranchaAprovacao, MarcacaoAprovacao[], byte[]> desenhar, Func<JanelaAprovacao, Task>? aoCarregar = null, Func<Task<string>>? prepararQr = null, Window? origem = null)
    {
        var janela = new JanelaAprovacao(lote, tema, titular, desenhar) { prepararQr = prepararQr };
        if (prepararQr is not null) janela.Title = "Editar pranchas · Aprovação com QR";
        if (origem is null) janela.raiz.Loaded += (_, _) => PainelPrancha.Dimensionar(janela);
        else PainelPrancha.Dimensionar(janela, origem);
        App.MostrarJanela(janela);
        try
        {
            using var arte = typeof(CarimboAprovado).Assembly.GetManifestResourceStream("Pmvni.CarimboAprovado.pdf")!;
            using var copia = new MemoryStream(); arte.CopyTo(copia); copia.Position = 0;
            using var modelo = copia.AsRandomAccessStream();
            var pdfSelo = await PdfDocument.LoadFromStreamAsync(modelo);
            using var pag = pdfSelo.GetPage(0);
            using var imagem = new InMemoryRandomAccessStream();
            // Rasterização na proporção exata da arte. O mesmo fator escala os dois eixos em qualquer DPI.
            await pag.RenderizarNoEditorAsync(imagem, new PdfPageRenderOptions
            {
                DestinationWidth = CarimboAprovado.LarguraArte,
                DestinationHeight = CarimboAprovado.AlturaArte
            });
            imagem.Seek(0);
            var bmp = new BitmapImage { DecodePixelWidth = CarimboAprovado.LarguraArte };
            await bmp.SetSourceAsync(imagem);
            if (janela.fechada) return null;
            janela.arteSelo.Source = bmp;
            await janela.NavegarAsync(0);
            janela.Atualizar();
            if (aoCarregar is not null && !janela.fechada) await aoCarregar(janela);
            return await janela.fim.Task;
        }
        catch (Exception) when (janela.fechada) { return null; }
        finally
        {
            if (!janela.fechada) janela.Close();
            janela.fluxo?.Dispose();
        }
    }
}
