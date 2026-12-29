using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Pmvni.Composicao.Figuras;
using Pmvni.Revisao;
using Windows.UI;

namespace Pmvni.App;

internal sealed partial class JanelaFigura
{
    readonly Button botaoDuplicar = new() { Content = "Duplicar" };
    readonly Button botaoDispor = new() { Content = "Posição e moldura" };
    bool alterandoDisposicao;

    PainelQuebra AcoesDeDisposicao()
    {
        IconeDeAcao.SetGlifo(botaoDuplicar, Glifos.Copiar);
        IconeDeAcao.SetGlifo(botaoDispor, Glifos.Mover);
        Dicas.Aplicar(botaoDuplicar, "Duplicar figura", "Cria uma cópia independente com as mesmas marcações, legendas e campos ocultos.");
        Dicas.Aplicar(botaoDispor, "Posição e moldura", "Move, redimensiona ou muda a ordem da figura e ajusta a borda do bloco.");
        botaoDuplicar.Click += async (_, _) => await AlterarDisposicaoAsync(true);
        botaoDispor.Click += async (_, _) => await AlterarDisposicaoAsync(false);
        return new PainelQuebra { Children = { botaoDispor, botaoDuplicar } };
    }

    async Task AlterarDisposicaoAsync(bool duplicar)
    {
        if (alterandoDisposicao || !botaoDispor.IsEnabled) return;
        var id = figuraId;
        alterandoDisposicao = true;
        try
        {
            if (FocoEmTexto()) rolagem.Focus(FocusState.Programmatic);
            var pendente = edicoesPendentes > 0;
            await filaEdicoes.WaitAsync();
            filaEdicoes.Release();
            if (fechada || host.Sessao != sessao || sessao.SomenteLeitura || id != figuraId ||
                figura is not { Incluida: true } atual || pendente && avisoErro.IsOpen) return;
            botaoDuplicar.IsEnabled = botaoDispor.IsEnabled = false;
            CancelarArrasto();
            if (duplicar)
            {
                var nova = "fig_" + Guid.NewGuid().ToString("N")[..10];
                if (await AplicarAsync(CamadaFiguras.Duplicar(sessao.Revisao.Projeto, id, nova)))
                    await TrocarFiguraAsync(Array.FindIndex(figurasDaLista, x => x.Id == nova));
                return;
            }

            var lista = figurasDaLista;
            var ordem = 1 + Array.FindIndex(lista, x => x.Id == id);
            var editor = new DisposicaoDaFigura(atual, imagem.Source, ordem, lista.Length);
            var alteracao = await editor.PedirAsync(raiz);
            if (alteracao is null || fechada || host.Sessao != sessao || sessao.SomenteLeitura || figuraId != id) return;
            if (figura?.Aparencia != atual.Aparencia || !lista.Select(x => x.Id).SequenceEqual(figurasDaLista.Select(x => x.Id)))
            {
                Avisar("As figuras mudaram", "Abra novamente Posição e moldura para conferir a disposição atual.");
                return;
            }
            if (alteracao.Aparencia != atual.Aparencia || alteracao.Ordem != ordem)
                await AplicarAsync(alteracao);
        }
        catch (Exception e) { Avisar("Não foi possível alterar a figura", e.Message); }
        finally
        {
            alterandoDisposicao = false;
            Atualizar();
        }
    }
}

/// <summary>A miniatura representa a área útil, com a legenda acompanhando a imagem.
/// O relatório só muda ao aplicar. A paginação continua responsável pela altura final.</summary>
internal sealed class DisposicaoDaFigura
{
    readonly string id;
    readonly NumberBox ordem, largura, esquerda, recuo, espessura, raio;
    readonly ComboBox traco = new() { Header = "Traço", HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly Button cor = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    readonly ColorPicker paleta = new() { IsAlphaEnabled = false, IsAlphaSliderVisible = false,
        IsMoreButtonVisible = false, IsColorChannelTextInputVisible = false, IsHexInputVisible = true };
    readonly Canvas folha = new() { Height = 178, Background = new SolidColorBrush(Colors.White) };
    readonly Grid bloco = new() { Height = 60, Background = new SolidColorBrush(Colors.White) };
    readonly Rectangle contorno = new() { IsHitTestVisible = false };
    readonly StackPanel painel = new() { Spacing = 10 };
    static readonly string[] Tracos = ["solid", "dashed", "dotted"];
    string corHex = "";
    bool carregando;
    (uint Id, double X, double Y, AparenciaFigura Inicio, bool Redimensionar)? gesto;

    public DisposicaoDaFigura(FiguraRevisao figura, ImageSource? imagem, int posicao, int quantidade)
    {
        id = figura.Id;
        ordem = Numero("Ordem no relatório", 1, quantidade, posicao);
        largura = Numero("Largura (%)", AparenciaFigura.LarguraMinima, 100, 100);
        esquerda = Numero("À esquerda (%)", 0, 100, 0);
        recuo = Numero("Acima (mm)", 0, AparenciaFigura.RecuoMaximo, 0);
        espessura = Numero("Espessura (px)", 0, 6, 1);
        raio = Numero("Raio (px)", 0, 32, 11);
        foreach (var t in new[] { "Contínuo", "Tracejado", "Pontilhado" }) traco.Items.Add(t);
        traco.SelectionChanged += (_, _) => Redesenhar();
        cor.Flyout = new Flyout { ShouldConstrainToRootBounds = true, Content = paleta };
        paleta.ColorChanged += (_, e) =>
        {
            if (carregando) return;
            corHex = $"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}";
            Redesenhar();
        };
        var conteudo = new Grid { Margin = new Thickness(10, 6, 12, 6), ColumnSpacing = 6 };
        conteudo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(57, GridUnitType.Star) });
        conteudo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(43, GridUnitType.Star) });
        conteudo.Children.Add(new Image { Source = imagem, Stretch = Stretch.Uniform });
        var titulo = new TextBlock { Text = figura.TextoBase("titulo"), FontSize = 11, MaxLines = 3,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = new SolidColorBrush(Colors.Black), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(titulo, 1);
        conteudo.Children.Add(titulo);
        bloco.Children.Add(conteudo);
        bloco.Children.Add(contorno);
        bloco.Children.Add(new Rectangle { Width = 6, Height = 22, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Fill = new SolidColorBrush(Color.FromArgb(255, 4, 103, 110)) });
        folha.Children.Add(bloco);
        folha.SizeChanged += (_, _) => Redesenhar();
        bloco.PointerPressed += Iniciar;
        bloco.PointerMoved += Mover;
        bloco.PointerReleased += (_, e) => { if (gesto?.Id == e.Pointer.PointerId) { Mover(bloco, e); gesto = null; bloco.ReleasePointerCapture(e.Pointer); } };
        bloco.PointerCaptureLost += (_, _) => gesto = null;
        bloco.PointerCanceled += (_, _) => gesto = null;
        painel.Children.Add(VisualDialogos.Texto("Arraste a figura para posicioná-la e a alça direita para mudar a largura. O espaço acima começa após o conteúdo anterior."));
        painel.Children.Add(new Border { CornerRadius = MotorInterface.RaioDetalhe, Padding = new Thickness(6),
            Background = new SolidColorBrush(Colors.White), Child = folha });
        painel.Children.Add(Par(ordem, largura));
        painel.Children.Add(Par(esquerda, recuo));
        painel.Children.Add(Par(espessura, raio));
        var rotuloCor = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Bottom,
            Children = { new TextBlock { Text = "Cor da moldura" }, cor } };
        painel.Children.Add(Par(traco, rotuloCor));
        var padrao = new Button { Content = "Restaurar posição e moldura" };
        padrao.Click += (_, _) => { ordem.Value = posicao; Carregar(AparenciaFigura.Padrao); };
        painel.Children.Add(padrao);
        Carregar(figura.Aparencia);
    }

    static Grid Par(FrameworkElement a, FrameworkElement b)
    {
        var linha = new Grid { ColumnSpacing = 10 };
        linha.ColumnDefinitions.Add(new ColumnDefinition());
        linha.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(b, 1);
        linha.Children.Add(a);
        linha.Children.Add(b);
        return linha;
    }

    NumberBox Numero(string nome, int min, int max, int valor)
    {
        var caixa = new NumberBox { Header = nome, Minimum = min, Maximum = max, Value = valor,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        caixa.ValueChanged += (_, _) => Redesenhar();
        return caixa;
    }

    static int Ler(NumberBox n) => (int)Math.Round(double.IsFinite(n.Value) ? n.Value : n.Minimum);
    AparenciaFigura Atual() => new(Ler(largura), Ler(esquerda), Ler(recuo), corHex, Ler(espessura), Ler(raio),
        Tracos[Math.Max(0, traco.SelectedIndex)]);

    void Carregar(AparenciaFigura a)
    {
        carregando = true;
        largura.Value = a.Largura;
        esquerda.Maximum = 100 - a.Largura;
        esquerda.Value = a.Esquerda;
        recuo.Value = a.Recuo;
        espessura.Value = a.Espessura;
        raio.Value = a.Raio;
        traco.SelectedIndex = Array.IndexOf(Tracos, a.Traco);
        corHex = a.Cor;
        var rgb = Convert.FromHexString(corHex == "" ? "CED9D3" : corHex[1..]);
        paleta.Color = Color.FromArgb(255, rgb[0], rgb[1], rgb[2]);
        carregando = false;
        Redesenhar();
    }

    void Redesenhar()
    {
        if (carregando) return;
        esquerda.Maximum = 100 - Ler(largura);
        var a = Atual();
        var pincel = new SolidColorBrush(paleta.Color);
        cor.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children =
        {
            new Border { Background = pincel, Width = 16, Height = 16, CornerRadius = MotorInterface.RaioDetalhe },
            new TextBlock { Text = corHex == "" ? "Padrão" : corHex }
        } };
        bloco.Width = folha.ActualWidth * a.Largura / 100;
        Canvas.SetLeft(bloco, folha.ActualWidth * a.Esquerda / 100);
        Canvas.SetTop(bloco, (folha.Height - bloco.Height) * a.Recuo / AparenciaFigura.RecuoMaximo);
        contorno.Stroke = pincel;
        contorno.StrokeThickness = a.Espessura;
        contorno.RadiusX = contorno.RadiusY = a.Raio;
        contorno.StrokeDashArray = a.Traco switch { "dashed" => new DoubleCollection { 3, 2 },
            "dotted" => new DoubleCollection { 1, 1 }, _ => new DoubleCollection() };
    }

    void Iniciar(object sender, PointerRoutedEventArgs e)
    {
        if (gesto is not null || !e.GetCurrentPoint(bloco).Properties.IsLeftButtonPressed || !bloco.CapturePointer(e.Pointer)) return;
        var p = e.GetCurrentPoint(folha).Position;
        gesto = (e.Pointer.PointerId, p.X, p.Y, Atual(), e.GetCurrentPoint(bloco).Position.X >= bloco.ActualWidth - 14);
        e.Handled = true;
    }

    void Mover(object sender, PointerRoutedEventArgs e)
    {
        if (gesto is not { } g || g.Id != e.Pointer.PointerId || folha.ActualWidth <= 0) return;
        var p = e.GetCurrentPoint(folha).Position;
        var dx = Math.Round(100 * (p.X - g.X) / folha.ActualWidth);
        if (g.Redimensionar)
            largura.Value = Math.Clamp(g.Inicio.Largura + dx, AparenciaFigura.LarguraMinima, 100 - g.Inicio.Esquerda);
        else
        {
            esquerda.Value = Math.Clamp(g.Inicio.Esquerda + dx, 0, 100 - g.Inicio.Largura);
            var dy = Math.Round(AparenciaFigura.RecuoMaximo * (p.Y - g.Y) / (folha.Height - bloco.Height));
            recuo.Value = Math.Clamp(g.Inicio.Recuo + dy, 0, AparenciaFigura.RecuoMaximo);
        }
        e.Handled = true;
    }

    internal async Task<DisporFigura?> PedirAsync(FrameworkElement raiz)
    {
        var dialogo = new ContentDialog { XamlRoot = raiz.XamlRoot, RequestedTheme = raiz.ActualTheme,
            Title = "Posição e moldura", PrimaryButtonText = "Aplicar", CloseButtonText = "Cancelar",
            Content = new ScrollViewer { Content = painel, Style = VisualDialogos.Estilo("PmvniRolagemFlutuante"),
                MaxHeight = Math.Clamp(raiz.ActualHeight - 205, 130, 650), Padding = MotorInterface.RecuoRolagemDialogo } };
        VisualDialogos.Preparar(dialogo, Glifos.Figuras);
        var medidas = new[] { ordem, largura, esquerda, recuo, espessura, raio };
        var aviso = VisualDialogos.Texto("Preencha todas as medidas com números inteiros.");
        aviso.Visibility = Visibility.Collapsed;
        painel.Children.Insert(2, aviso);
        dialogo.PrimaryButtonClick += (_, evento) =>
        {
            if (medidas.FirstOrDefault(n => !double.IsInteger(n.Value)) is not { } invalida) return;
            evento.Cancel = true;
            aviso.Visibility = Visibility.Visible;
            invalida.Focus(FocusState.Programmatic);
            invalida.StartBringIntoView();
        };
        return await dialogo.ShowAsync() == ContentDialogResult.Primary ? new DisporFigura(id, Atual(), Ler(ordem)) : null;
    }
}
