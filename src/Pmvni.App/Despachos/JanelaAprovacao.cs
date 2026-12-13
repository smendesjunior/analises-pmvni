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

/// <summary><see cref="LarguraCarimbo"/>: largura do carimbo em pontos (redimensionado na tela, na proporção da arte).</summary>
internal sealed record MarcacaoAprovacao(int Pagina, bool TemCarimbo, double X, double Y, PdfSharp.Drawing.XRect? Bloco, IReadOnlyList<ObservacaoPrancha> Observacoes,
    double LarguraCarimbo = CarimboAprovado.LarguraPt);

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
    double larguraSelo = LarguraPadraoSelo, larguraNotas = MarcasAprovacao.LarguraNotasDip;
    uint? ponteiroDoTamanho;
    FrameworkElement? redimensionada;
    bool puxandoEsquerda;
    double tamanhoInicioPonteiro, tamanhoInicioX, tamanhoInicioLargura;
    // Alças nas laterais do carimbo e das observações postos, para indicar que elas podem ser puxadas.
    readonly Microsoft.UI.Xaml.Shapes.Rectangle alcaEsquerda = Alca(), alcaDireita = Alca(), alcaNotasEsquerda = Alca(), alcaNotasDireita = Alca();
    double LarguraNotasNaFolha => Math.Min(larguraNotas, folha.Width > 0 ? folha.Width : larguraNotas);
    bool escolhendoNotas;
    Point inicioArraste;
    double inicioHorizontal, inicioVertical;
    readonly Image pagina = new();
    readonly Image selo = new() { IsHitTestVisible = false, Opacity = .9, Visibility = Visibility.Collapsed };
    // Centralizado, em Arial e na altura de linha do PDF (12 pt), na mesma largura do bloco: o PDF centraliza cada linha nessa largura.
    readonly TextBlock notas = new()
    {
        IsHitTestVisible = false, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, FontFamily = new FontFamily("Arial"),
        FontSize = 12, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = 16,
        Foreground = new SolidColorBrush(Colors.Black), Visibility = Visibility.Collapsed,
    };
    readonly ScrollViewer vista = new() { ZoomMode = ZoomMode.Enabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinZoomFactor = .1f, MaxZoomFactor = 5 };
    readonly TextBlock estado = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock orientacao = new() { TextAlignment = TextAlignment.Left, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock zoom = new() { Text = "100%" };
    readonly Button anterior, proxima;
    readonly bool apenasRevisao;
    readonly TaskCompletionSource<MarcacaoAprovacao?> fim = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly List<ObservacaoPrancha> personalizadas = [];
    List<ObservacaoPrancha> escolhidas = [];
    (double Largura, double Altura)[] dimensoes = [];
    PdfDocument? pdf;
    int indice, paginaSelo = -1, paginaNotas = -1;
    double x, y, nx, ny;
    enum Colocacao { Nenhuma, Selo, Notas }
    Colocacao modo;
    bool carregando;
    // Fechada pelo usuário durante o carregamento: o erro do carregamento interrompido vira cancelamento (null), sem um segundo Close().
    bool fechada;
    readonly Button confirmar = new() { Content = "Confirmar prancha", IsEnabled = false };
    const double DipPorPonto = MarcasAprovacao.DipPorPonto;

    JanelaAprovacao(string nome, ElementTheme tema, TaskCompletionSource<bool?>? revisao = null)
    {
        MainWindow.AplicarIconeDaJanela(this);
        Title = "Emitir processo aprovado — " + nome;
        raiz.RequestedTheme = tema;
        Content = raiz;
        Baloes.Instalar(this);
        apenasRevisao = revisao is not null;
        var estilos = Application.Current.Resources;
        raiz.Style = (Style)estilos["PmvniFundoJanelaStyle"];
        estado.Style = orientacao.Style = zoom.Style = (Style)estilos["PmvniSecondaryTextStyle"];
        AutomationProperties.SetLiveSetting(estado, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(orientacao, AutomationLiveSetting.Polite);
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        raiz.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        raiz.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var topo = new Grid { Padding = new Thickness(16, 8, 16, 8), ColumnSpacing = 12 };
        topo.ColumnDefinitions.Add(new ColumnDefinition());
        topo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var barra = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var ferramentas = new ScrollViewer { Content = barra, HorizontalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        topo.Children.Add(ferramentas);
        Grid.SetColumn(estado, 1);
        topo.Children.Add(estado);
        raiz.Children.Add(topo);
        Button Acao(string nomeBotao, string descricao, Func<Task> executar, string? glifo = null,
            bool apenasIcone = false, bool dicaQuandoDesabilitado = false)
        {
            var botao = new Button { Content = nomeBotao, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(botao, nomeBotao);
            Dicas.Aplicar(botao, nomeBotao, descricao);
            if (glifo is not null)
            {
                var icone = Icone(glifo);
                botao.Content = apenasIcone ? icone : new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, Children = { icone, new TextBlock { Text = nomeBotao } },
                };
            }
            if (apenasIcone)
            {
                botao.MinHeight = botao.Height = botao.Width = 32;
                botao.Padding = new Thickness(0);
            }
            botao.Click += async (_, _) =>
            {
                if (carregando) return;
                try { await executar(); }
                catch (Exception e) { estado.Text = e.Message; }
            };
            barra.Children.Add(dicaQuandoDesabilitado ? DicasDeBotoesDoDespacho.Suporte(botao) : botao);
            return botao;
        }
        anterior = Acao("Página anterior", "Mostra a página anterior da prancha.", () => ExibirAsync(indice - 1), Glifos.Voltar, dicaQuandoDesabilitado: true);
        proxima = Acao("Próxima página", "Mostra a próxima página da prancha.", () => ExibirAsync(indice + 1), Glifos.Avancar, dicaQuandoDesabilitado: true);
        Acao("Diminuir o zoom", "Reduz a ampliação da prancha.", () => { vista.ChangeView(null, null, Math.Max(.1f, vista.ZoomFactor / 1.25f)); return Task.CompletedTask; },
            Glifos.Diminuir, apenasIcone: true);
        barra.Children.Add(zoom);
        Acao("Aumentar o zoom", "Amplia a prancha.", () => { vista.ChangeView(null, null, Math.Min(5, vista.ZoomFactor * 1.25f)); return Task.CompletedTask; },
            Glifos.Aumentar, apenasIcone: true);
        if (revisao is not null)
        {
            void Finalizar(bool incluir)
            {
                revisao.TrySetResult(incluir);
                Close();
            }
            var aceitar = Acao("Aceitar prancha", "Aceita a prancha conferida.", () => { Finalizar(false); return Task.CompletedTask; });
            Brilho.SetAtivo(aceitar, false);
            aceitar.Style = (Style)estilos["PmvniBotaoPrimarioStyle"];
            Acao("Adicionar carimbo ou observações", "Abre as ferramentas de marcação da prancha.", () => { Finalizar(true); return Task.CompletedTask; });
            Closed += (_, _) => revisao.TrySetResult(null);
        }
        else
        {
            Brilho.SetAtivo(confirmar, false);
            confirmar.Style = (Style)estilos["PmvniBotaoPrimarioStyle"];
            confirmar.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(confirmar, "Confirmar prancha");
            Dicas.Aplicar(confirmar, "Confirmar prancha", "Confirma as marcações posicionadas na prancha.");
            barra.Children.Add(DicasDeBotoesDoDespacho.Suporte(confirmar));
            Acao("Posicionar carimbo", "Ativa o posicionamento do carimbo de aprovação.", () => { modo = Colocacao.Selo; Atualizar(); return Task.CompletedTask; });
            Acao("Adicionar observações…", "Abre a lista de observações para inserir na prancha.", EscolherNotasAsync);
            Acao("Desfazer", "Remove a última marcação desta página.", () =>
            {
                if (paginaNotas == indice) { paginaNotas = -1; escolhidas.Clear(); }
                else if (paginaSelo == indice) paginaSelo = -1;
                modo = Colocacao.Nenhuma; Atualizar(); return Task.CompletedTask;
            });
            IconeDeAcao.SetGlifo(confirmar, Glifos.Conferir);
            confirmar.Click += (_, _) =>
            {
                if (!confirmar.IsEnabled) return;
                // A posição atual das marcas (também depois de arrastadas) é a que vai para o PDF.
                var tamanho = dimensoes[indice];
                PdfSharp.Drawing.XRect? area = null;
                if (escolhidas.Count > 0)
                {
                    var bloco = MarcasAprovacao.NotasEmPontos(nx, ny, tamanho.Largura, tamanho.Altura, LarguraNotasNaFolha);
                    area = new PdfSharp.Drawing.XRect(bloco.X, bloco.Y, bloco.Largura, bloco.Altura);
                }
                var larguraPt = Math.Min(larguraSelo / DipPorPonto, Math.Min(tamanho.Largura, tamanho.Altura * CarimboAprovado.LarguraPt / CarimboAprovado.AlturaPt));
                var carimbo = MarcasAprovacao.CarimboEmPontos(x, y, tamanho.Largura, tamanho.Altura, larguraPt);
                fim.TrySetResult(new MarcacaoAprovacao(indice, paginaSelo == indice, carimbo.X, carimbo.Y, area, escolhidas.ToArray(), larguraPt));
                Close();
            };
        }
        var esc = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = Windows.System.VirtualKey.Escape };
        esc.Invoked += (_, a) =>
        {
            if (ponteiroDaMarca is not null) CancelarArrasteDaMarca(); // Esc no meio do arraste devolve a marca ao lugar
            if (ponteiroDoTamanho is not null) CancelarRedimensionamento();
            modo = Colocacao.Nenhuma; Atualizar(); a.Handled = true;
        };
        raiz.KeyboardAccelerators.Add(esc);
        Closed += (_, _) => { fechada = true; fim.TrySetResult(null); };
        folha.Background = new SolidColorBrush(Colors.White);
        folha.Children.Add(pagina); folha.Children.Add(selo); folha.Children.Add(alcaEsquerda); folha.Children.Add(alcaDireita); folha.Children.Add(notas);
        folha.Children.Add(alcaNotasEsquerda); folha.Children.Add(alcaNotasDireita);
        vista.Content = folha;
        vista.HorizontalContentAlignment = HorizontalAlignment.Center;
        vista.VerticalContentAlignment = VerticalAlignment.Center;
        vista.Style = (Style)Application.Current.Resources["PmvniRolagemFundoStyle"];
        vista.ViewChanged += (_, _) => { zoom.Text = vista.ZoomFactor.ToString("P0"); PosicionarAlcas(); };
        var titulo = new TextBlock
        {
            Text = "Prancha arquitetônica · PDF original",
            Style = (Style)estilos["PmvniTituloSecao"],
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        AutomationProperties.SetHeadingLevel(titulo, AutomationHeadingLevel.Level2);
        var iconePrancha = Icone(Glifos.Documento);
        iconePrancha.Style = (Style)estilos["PmvniIconeDestaqueStyle"];
        var cabecalho = new Grid { ColumnSpacing = 10, Padding = new Thickness(16, 12, 16, 12) };
        cabecalho.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cabecalho.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(titulo, 1);
        cabecalho.Children.Add(iconePrancha);
        cabecalho.Children.Add(titulo);
        var quadro = PainelPrancha.Cartao();
        quadro.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        quadro.RowDefinitions.Add(new RowDefinition());
        quadro.Children.Add(cabecalho);
        Grid.SetRow(vista, 1);
        quadro.Children.Add(vista);
        quadro.Margin = new Thickness(12);
        Grid.SetRow(quadro, 1);
        raiz.Children.Add(quadro);
        orientacao.Margin = new Thickness(20, 8, 20, 12);
        Grid.SetRow(orientacao, 2);
        raiz.Children.Add(orientacao);
        selo.Width = larguraSelo; selo.Height = CarimboAprovado.AlturaPara(larguraSelo);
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
            if (!p.Properties.IsLeftButtonPressed || carregando || pagina.Source is null) return;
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
        raiz.Loaded += (_, _) => PainelPrancha.Dimensionar(this);
        Atualizar();
    }

    static FontIcon Icone(string glifo)
    {
        var icone = new FontIcon { Glyph = glifo, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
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

    /// <summary>A marca já posta nesta página sob o ponto (as observações ficam por cima do carimbo).</summary>
    FrameworkElement? MarcaEm(Point p)
    {
        if (apenasRevisao || modo != Colocacao.Nenhuma) return null;
        if (paginaNotas == indice && escolhidas.Count > 0 && MarcasAprovacao.Contem(nx, ny, notas.ActualWidth, notas.ActualHeight, p.X, p.Y))
            return notas;
        if (paginaSelo == indice && MarcasAprovacao.Contem(x, y, selo.ActualWidth, selo.ActualHeight, p.X, p.Y)) return selo;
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
            if (marca == selo) { x = Canvas.GetLeft(selo); y = Canvas.GetTop(selo); }
            else { nx = Canvas.GetLeft(notas); ny = Canvas.GetTop(notas); }
            Atualizar();
        }
        else if (marca == notas) _ = ReabrirNotasAsync();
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
        if (apenasRevisao || modo != Colocacao.Nenhuma) return null;
        var alcance = MarcasAprovacao.AlcanceLateral / Math.Max(.1, vista.ZoomFactor);
        var comNotas = paginaNotas == indice && escolhidas.Count > 0;
        if (comNotas && MarcasAprovacao.LateralEm(Canvas.GetLeft(notas), Canvas.GetTop(notas), notas.ActualWidth, notas.ActualHeight, p.X, p.Y, alcance) is { } n)
            return (notas, n);
        if (paginaSelo != indice) return null;
        if (comNotas && MarcasAprovacao.Contem(nx, ny, notas.ActualWidth, notas.ActualHeight, p.X, p.Y)) return null;
        return MarcasAprovacao.LateralEm(Canvas.GetLeft(selo), Canvas.GetTop(selo), selo.Width, selo.Height, p.X, p.Y, alcance) is { } s ? (selo, s) : null;
    }

    void IniciarRedimensionamento(FrameworkElement marca, bool esquerda, double ponteiroX)
    {
        redimensionada = marca;
        puxandoEsquerda = esquerda;
        (tamanhoInicioPonteiro, tamanhoInicioX, tamanhoInicioLargura) = marca == selo ? (ponteiroX, x, larguraSelo) : (ponteiroX, nx, LarguraNotasNaFolha);
    }

    void Redimensionar(double ponteiroX)
    {
        if (redimensionada == selo)
        {
            var (novoX, novaLargura) = MarcasAprovacao.RedimensionarCarimbo(puxandoEsquerda, tamanhoInicioX, y, tamanhoInicioLargura,
                ponteiroX - tamanhoInicioPonteiro, folha.Width, folha.Height, LarguraPadraoSelo);
            selo.Width = novaLargura; selo.Height = CarimboAprovado.AlturaPara(novaLargura);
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
        Redimensionar(ponteiroX);
        ponteiroDoTamanho = null;
        if (redimensionada == selo) { x = Canvas.GetLeft(selo); larguraSelo = selo.Width; }
        else if (redimensionada == notas)
        {
            nx = Canvas.GetLeft(notas); larguraNotas = notas.Width;
            // Mais estreito, o texto fica mais alto: sobe o bloco só o necessário para continuar inteiro na folha.
            notas.Measure(new Windows.Foundation.Size(larguraNotas, double.PositiveInfinity));
            (nx, ny) = MarcasAprovacao.Limitar(nx, ny, folha.Width, folha.Height, larguraNotas, notas.DesiredSize.Height);
        }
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
        var livre = !apenasRevisao && modo == Colocacao.Nenhuma;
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
        Alcas(selo, livre && paginaSelo == indice && selo.Visibility == Visibility.Visible, selo.Width, selo.Height, alcaEsquerda, alcaDireita);
        var comNotas = livre && paginaNotas == indice && escolhidas.Count > 0 && notas.Visibility == Visibility.Visible;
        if (comNotas) notas.Measure(new Windows.Foundation.Size(notas.Width, double.PositiveInfinity));
        Alcas(notas, comNotas, notas.Width, notas.DesiredSize.Height, alcaNotasEsquerda, alcaNotasDireita);
    }

    async Task ReabrirNotasAsync()
    {
        try { await EscolherNotasAsync(); }
        catch (Exception e) { estado.Text = e.Message; }
    }

    void Posicionar(double px, double py, bool aceita)
    {
        bool carimbo = modo == Colocacao.Selo;
        FrameworkElement elemento = carimbo ? selo : notas;
        if (!carimbo && escolhidas.Count == 0) return;
        if (carimbo)
        {
            // Um carimbo ampliado numa página maior pode não caber nesta: encolhe só o necessário.
            larguraSelo = Math.Min(larguraSelo, Math.Min(folha.Width, folha.Height * CarimboAprovado.LarguraPt / CarimboAprovado.AlturaPt));
            selo.Width = larguraSelo; selo.Height = CarimboAprovado.AlturaPara(larguraSelo);
        }
        var largura = carimbo ? selo.Width : LarguraNotasNaFolha;
        if (largura > folha.Width || carimbo && selo.Height > folha.Height) return;
        elemento.Width = largura;
        elemento.Visibility = Visibility.Visible;
        if (!carimbo) notas.Measure(new Windows.Foundation.Size(largura, double.PositiveInfinity));
        (px, py) = MarcasAprovacao.Limitar(px, py, folha.Width, folha.Height, largura, carimbo ? selo.Height : notas.DesiredSize.Height);
        Canvas.SetLeft(elemento, px); Canvas.SetTop(elemento, py); elemento.Visibility = Visibility.Visible;
        if (!aceita) return;
        if (carimbo) { x = px; y = py; paginaSelo = indice; }
        else { nx = px; ny = py; paginaNotas = indice; }
        modo = Colocacao.Nenhuma;
        Atualizar();
    }

    void Atualizar()
    {
        folha.MostrarMao(modo == Colocacao.Nenhuma);
        selo.Visibility = paginaSelo == indice ? Visibility.Visible : Visibility.Collapsed;
        notas.Visibility = paginaNotas == indice ? Visibility.Visible : Visibility.Collapsed;
        selo.Width = larguraSelo; selo.Height = CarimboAprovado.AlturaPara(larguraSelo);
        if (paginaNotas == indice) notas.Width = LarguraNotasNaFolha;
        Canvas.SetLeft(selo, x); Canvas.SetTop(selo, y); Canvas.SetLeft(notas, nx); Canvas.SetTop(notas, ny);
        PosicionarAlcas();
        confirmar.IsEnabled = !carregando && (paginaSelo == indice || paginaNotas == indice)
            && (paginaSelo < 0 || paginaSelo == indice) && (escolhidas.Count == 0 || paginaNotas == indice);
        anterior.IsEnabled = !carregando && indice > 0;
        proxima.IsEnabled = !carregando && pdf is not null && indice + 1 < pdf.PageCount;
        string? aguarde = carregando || pdf is null ? "Aguarde o carregamento da prancha." : null;
        DicasDeBotoesDoDespacho.Atualizar(anterior, aguarde ?? "Esta é a primeira página.");
        DicasDeBotoesDoDespacho.Atualizar(proxima, aguarde ?? "Esta é a última página.");
        DicasDeBotoesDoDespacho.Atualizar(confirmar, aguarde ?? "Posicione as marcações na página para confirmar.");
        estado.Text = pdf is null ? "Carregando…" : $"Página {indice + 1} de {pdf.PageCount}";
        orientacao.Text = modo switch
        {
            Colocacao.Selo => "Clique na prancha para posicionar o carimbo de aprovação.",
            Colocacao.Notas => "Clique na prancha para posicionar as observações.",
            _ when apenasRevisao => "Confira a prancha e escolha se deseja acrescentar uma marcação.",
            _ when confirmar.IsEnabled => "Prancha preparada para confirmação. " + (paginaSelo == indice, paginaNotas == indice) switch
            {
                (true, true) => "Arraste o carimbo ou as observações para movê-los; puxe as laterais para mudar o tamanho do carimbo ou a largura das observações; clique nas observações para alterá-las.",
                (false, true) => "Arraste as observações para movê-las; puxe as laterais para mudar a largura; clique nelas para alterá-las.",
                _ => "Arraste o carimbo para movê-lo; puxe as laterais para mudar o tamanho.",
            },
            _ => "Arraste para mover a prancha. Use Shift + roda para ampliar ou reduzir. Selecione o carimbo ou as observações para posicioná-los.",
        };
    }

    /// <summary>Abre a escolha das observações com as atuais marcadas. Com o bloco já posto nesta página, a nova escolha o substitui na
    /// mesma posição (só sobe o necessário para caber na folha); sem bloco posto, a escolha passa a ser posicionada com um clique.</summary>
    async Task EscolherNotasAsync()
    {
        if (escolhendoNotas) return;
        escolhendoNotas = true;
        try
        {
            var noLugar = paginaNotas == indice && escolhidas.Count > 0;
            var painel = new StackPanel { Spacing = 8 };
            var itens = ObservacaoPrancha.Predefinidas.Concat(personalizadas).ToList();
            var marcadas = MarcasAprovacao.Marcadas(itens, escolhidas);
            var caixas = itens.Select((o, i) => new CheckBox { Content = new TextBlock { Text = o.Texto + " " + o.Referencia, TextWrapping = TextWrapping.Wrap }, IsChecked = marcadas[i] }).ToList();
            foreach (var c in caixas) painel.Children.Add(c);
            var nova = new TextBox { Header = "Criar nova observação", AcceptsReturn = true };
            var referencia = new TextBox { Header = "Referência (opcional)" };
            painel.Children.Add(nova); painel.Children.Add(referencia);
            var dialogo = new ContentDialog { XamlRoot = raiz.XamlRoot, Title = noLugar ? "Alterar observações" : "Adicionar observações",
                Content = new ScrollViewer { Content = painel, MaxHeight = 520 }, PrimaryButtonText = "Aplicar", CloseButtonText = "Cancelar" };
            if (await dialogo.ShowAsync() != ContentDialogResult.Primary) return;
            ObservacaoPrancha? criada = null;
            if (!string.IsNullOrWhiteSpace(nova.Text))
            {
                criada = new ObservacaoPrancha(nova.Text.Trim(), referencia.Text.Trim());
                if (!itens.Contains(criada)) personalizadas.Add(criada);
            }
            escolhidas = MarcasAprovacao.Reescolher(itens, caixas.Select(c => c.IsChecked == true).ToArray(), criada);
            PreencherNotas();
            if (escolhidas.Count == 0)
            {
                paginaNotas = -1; modo = Colocacao.Nenhuma;
            }
            else if (noLugar)
            {
                var largura = LarguraNotasNaFolha;
                notas.Width = largura;
                notas.Measure(new Windows.Foundation.Size(largura, double.PositiveInfinity));
                (nx, ny) = MarcasAprovacao.Limitar(nx, ny, folha.Width, folha.Height, largura, notas.DesiredSize.Height);
                modo = Colocacao.Nenhuma;
            }
            else
            {
                paginaNotas = -1; modo = Colocacao.Notas;
            }
            Atualizar();
        }
        finally { escolhendoNotas = false; }
    }

    void PreencherNotas()
    {
        notas.Inlines.Clear();
        notas.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = "OBSERVAÇÕES:", FontWeight = Microsoft.UI.Text.FontWeights.Bold });
        for (int i = 0; i < escolhidas.Count; i++)
        {
            if (i == 0) notas.Inlines.Add(new Microsoft.UI.Xaml.Documents.LineBreak());
            notas.Inlines.Add(new Microsoft.UI.Xaml.Documents.LineBreak());
            notas.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = $"{i + 1:00} – {escolhidas[i].Texto} " });
            notas.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = escolhidas[i].Referencia, FontWeight = Microsoft.UI.Text.FontWeights.Bold });
        }
    }

    async Task ExibirAsync(int nova)
    {
        if (carregando || pdf is null || nova < 0 || nova >= pdf.PageCount) return;
        carregando = true;
        try
        {
            using var p = pdf.GetPage((uint)nova);
            using var buffer = new InMemoryRandomAccessStream();
            var largura = (uint)Math.Clamp(p.Size.Width * 1.5, 1, 3200);
            await p.RenderizarNoEditorAsync(buffer, new PdfPageRenderOptions { DestinationWidth = largura });
            buffer.Seek(0);
            var imagem = new BitmapImage(); await imagem.SetSourceAsync(buffer);
            var tamanho = dimensoes[nova];
            folha.Width = pagina.Width = tamanho.Largura * DipPorPonto;
            folha.Height = pagina.Height = tamanho.Altura * DipPorPonto;
            pagina.Stretch = Stretch.Fill;
            pagina.Source = imagem; indice = nova; modo = Colocacao.Nenhuma;
            vista.ChangeView(0, 0, (float)Math.Clamp(Math.Min(Math.Max(1, vista.ActualWidth - 24) / folha.Width, Math.Max(1, vista.ActualHeight - 24) / folha.Height), .1, 1));
        }
        finally { carregando = false; Atualizar(); }
    }

    /// <summary>Desenvolvimento (modo --captura): uma prancha fictícia com o carimbo e as observações postos, depois arrastados (pelo mesmo
    /// caminho do ponteiro), a escolha das observações reaberta pelo clique no bloco, o bloco reescolhido no mesmo lugar e o PDF desenhado
    /// com a posição final (certificado autoassinado só da captura). Grava aprovacao-*.png e aprovacao.txt com as posições.</summary>
    internal static async Task CapturarAsync(string pasta, ElementTheme tema)
    {
        var relato = new List<string>();
        async Task Gravar(FrameworkElement elemento, string nome)
        {
            try { await CapturaXaml.CapturarXamlAsync(elemento, Path.Combine(pasta, nome)); }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException) { relato.Add($"{nome}: {e.Message}"); }
        }
        var prancha = PranchaDaCaptura();
        async Task Roteiro(JanelaAprovacao janela)
        {
            await Task.Delay(800);
            var f = janela.folha;
            janela.modo = Colocacao.Selo;
            janela.Posicionar(f.Width - janela.selo.Width - 60, f.Height - janela.selo.Height - 60, true);
            janela.escolhidas = [ObservacaoPrancha.Predefinidas[1], ObservacaoPrancha.Predefinidas[2], ObservacaoPrancha.Predefinidas[3]];
            janela.PreencherNotas();
            janela.modo = Colocacao.Notas;
            janela.Posicionar(f.Width - janela.selo.Width - MarcasAprovacao.LarguraNotasDip - 100, f.Height - 420, true);
            await Task.Delay(500);
            relato.Add($"postas: carimbo ({janela.x:0},{janela.y:0}) observações ({janela.nx:0},{janela.ny:0}) DIP");
            await Gravar(janela.raiz, "aprovacao-1-postas.png");

            // Redimensionamento pela lateral direita (mesmo caminho do ponteiro): amplia 40% na proporção da arte.
            var esquerdaAntes = janela.x;
            var (marcaLateral, lado) = janela.LateralEm(new Point(janela.x + janela.selo.Width, janela.y + janela.selo.Height / 2))
                ?? throw new InvalidOperationException("A lateral direita do carimbo não foi encontrada.");
            if (marcaLateral != janela.selo) throw new InvalidOperationException("A lateral pega não é a do carimbo.");
            janela.IniciarRedimensionamento(marcaLateral, lado, janela.x + janela.selo.Width);
            janela.ponteiroDoTamanho = 0;
            janela.ConcluirRedimensionamento(janela.x + janela.larguraSelo * 1.4);
            relato.Add($"redimensionado: lado {(lado ? "esquerdo" : "direito")}, {janela.larguraSelo / LarguraPadraoSelo:P0} do padrão, "
                + $"{janela.selo.Width:0}×{janela.selo.Height:0} DIP (proporção {janela.selo.Width / janela.selo.Height:0.0000}; arte {CarimboAprovado.LarguraPt / CarimboAprovado.AlturaPt:0.0000})"
                + (janela.x == esquerdaAntes ? ", esquerda parada" : ", ESQUERDA MOVEU"));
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
            Arrastar(janela.x + 20, janela.y + 20, 80, 80);
            Arrastar(janela.nx + 20, janela.ny + 10, 80, 80 + janela.selo.Height + 30);
            // Largura das observações pela lateral direita: de 420 para 300 DIP; a letra fica igual e o texto reflui.
            var notasAntes = (janela.nx, Altura: janela.notas.ActualHeight, Fonte: janela.notas.FontSize);
            var (marcaNotas, ladoNotas) = janela.LateralEm(new Point(janela.nx + janela.notas.ActualWidth, janela.ny + janela.notas.ActualHeight / 2))
                ?? throw new InvalidOperationException("A lateral direita das observações não foi encontrada.");
            if (marcaNotas != janela.notas) throw new InvalidOperationException("A lateral pega não é a das observações.");
            janela.IniciarRedimensionamento(marcaNotas, ladoNotas, janela.nx + janela.notas.ActualWidth);
            janela.ponteiroDoTamanho = 0;
            janela.ConcluirRedimensionamento(janela.nx + 300);
            janela.notas.UpdateLayout();
            relato.Add($"observações: largura {janela.larguraNotas:0} DIP, altura {notasAntes.Altura:0} -> {janela.notas.ActualHeight:0} DIP, letra {notasAntes.Fonte} -> {janela.notas.FontSize}"
                + (janela.nx == notasAntes.nx ? ", esquerda parada" : ", ESQUERDA MOVEU"));
            await Task.Delay(400);
            relato.Add($"arrastadas: carimbo ({janela.x:0},{janela.y:0}) observações ({janela.nx:0},{janela.ny:0}) DIP");
            await Gravar(janela.raiz, "aprovacao-2-arrastadas.png");

            // Clique simples no bloco: reabre a escolha com as atuais marcadas.
            var (antesX, antesY) = (janela.nx, janela.ny);
            var cliqueEm = new Point(janela.nx + 30, janela.ny + 8);
            janela.ponteiroDaMarca = 0; janela.marcaArrastada = janela.MarcaEm(cliqueEm);
            janela.arrasteMarca.Iniciar(janela.nx, janela.ny, cliqueEm.X, cliqueEm.Y);
            janela.ConcluirArrasteDaMarca(new Point(cliqueEm.X + 1, cliqueEm.Y + 1));
            await Task.Delay(900);
            var dialogo = VisualTreeHelper.GetOpenPopupsForXamlRoot(janela.raiz.XamlRoot).Select(p => p.Child).OfType<ContentDialog>().FirstOrDefault();
            if (dialogo is null) { relato.Add("ERRO: o clique no bloco não reabriu a escolha."); return; }
            var caixas = Descendentes(dialogo).OfType<CheckBox>().ToList();
            relato.Add($"reaberta: \"{dialogo.Title}\", {caixas.Count(c => c.IsChecked == true)} de {caixas.Count} marcadas");
            await Gravar(dialogo, "aprovacao-3-reaberta.png");
            caixas[2].IsChecked = false; caixas[0].IsChecked = true; caixas[6].IsChecked = true; // troca a escolha
            var aplicar = Descendentes(dialogo).OfType<Button>().First(b => b.Name == "PrimaryButton");
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(aplicar)).Invoke();
            await Task.Delay(700);
            relato.Add($"reescolhida: {janela.escolhidas.Count} observações; bloco ({janela.nx:0},{janela.ny:0}) DIP, antes ({antesX:0},{antesY:0})"
                + (janela.nx == antesX && janela.ny == antesY ? " — mesma posição" : " — MUDOU DE POSIÇÃO"));
            await Gravar(janela.raiz, "aprovacao-4-reescolhida.png");
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new ButtonAutomationPeer(janela.confirmar)).Invoke();
        }
        // Qualquer passo que falhe fecha a janela (a marcação volta nula) em vez de deixar a captura parada esperando.
        var marca = await SelecionarAsync(prancha, "PRANCHA FICTÍCIA.pdf", tema, async janela =>
        {
            try
            {
                await Roteiro(janela);
                await Task.WhenAny(janela.fim.Task, Task.Delay(3000));
            }
            catch (Exception e) { relato.Add("ERRO no roteiro: " + e); }
            finally { if (!janela.fim.Task.IsCompleted) janela.Close(); }
        });
        if (marca is null) { relato.Add("ERRO: a janela não devolveu a marcação."); }
        else
        {
            relato.Add($"PDF: carimbo ({marca.X:0.0},{marca.Y:0.0}) pt, largura {marca.LarguraCarimbo:0.0} pt; observações {marca.Bloco} pt; {marca.Observacoes.Count} itens");
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            var pedido = new System.Security.Cryptography.X509Certificates.CertificateRequest("CN=FULANO DE EXEMPLO (FICTICIO):00000000000, O=Captura, C=BR", rsa,
                System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
            using var certificado = pedido.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
            using var analista = new CertificadoAberto(certificado, []);
            var desenhada = await Task.Run(() => CarimboAprovado.Desenhar(prancha, marca.Pagina, marca.X, marca.Y, "00042/2026", analista,
                DateTimeOffset.Now, marca.Observacoes, marca.Bloco, marca.TemCarimbo, mostrarCertificado: true, matricula: "123456", largura: marca.LarguraCarimbo));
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
        await File.WriteAllLinesAsync(Path.Combine(pasta, "aprovacao.txt"), relato);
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
    static byte[] PranchaDaCaptura()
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
        using var saida = new MemoryStream();
        doc.Save(saida);
        return saida.ToArray();
    }

    public static async Task<bool?> RevisarAsync(byte[] bytes, string nome, int pagina, ElementTheme tema)
    {
        var revisao = new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var janela = new JanelaAprovacao(nome, tema, revisao);
        janela.Activate();
        try
        {
            using var stream = new MemoryStream(bytes).AsRandomAccessStream();
            janela.dimensoes = await Task.Run(() => CarimboAprovado.DimensoesVisiveis(bytes));
            janela.pdf = await PdfDocument.LoadFromStreamAsync(stream);
            await janela.ExibirAsync(pagina);
            return await revisao.Task;
        }
        catch (Exception) when (janela.fechada) { return null; }
        catch { janela.Close(); throw; }
    }

    public static async Task<MarcacaoAprovacao?> SelecionarAsync(byte[] bytes, string nome, ElementTheme tema,
        Func<JanelaAprovacao, Task>? aoCarregar = null)
    {
        var janela = new JanelaAprovacao(nome, tema);
        janela.Activate();
        try
        {
            using var stream = new MemoryStream(bytes).AsRandomAccessStream();
            janela.dimensoes = await Task.Run(() => CarimboAprovado.DimensoesVisiveis(bytes));
            janela.pdf = await PdfDocument.LoadFromStreamAsync(stream);
            using var arte = typeof(CarimboAprovado).Assembly.GetManifestResourceStream("Pmvni.CarimboAprovado.pdf")!;
            using var copia = new MemoryStream(); arte.CopyTo(copia); copia.Position = 0;
            using var modelo = copia.AsRandomAccessStream();
            var pdfSelo = await PdfDocument.LoadFromStreamAsync(modelo);
            using var pag = pdfSelo.GetPage(0);
            using var imagem = new InMemoryRandomAccessStream();
            await pag.RenderizarNoEditorAsync(imagem, new PdfPageRenderOptions { DestinationWidth = 700 });
            imagem.Seek(0); var bmp = new BitmapImage(); await bmp.SetSourceAsync(imagem); janela.selo.Source = bmp;
            await janela.ExibirAsync(0);
            if (aoCarregar is not null) await aoCarregar(janela);
            return await janela.fim.Task;
        }
        catch (Exception) when (janela.fechada) { return null; }
        catch { janela.Close(); throw; }
    }
}
