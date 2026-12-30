using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Pmvni.App;

/// <summary>As prévias só existem enquanto a lista realiza seus itens. A navegação é confirmada pelo visor.</summary>
internal sealed partial class PainelMiniaturas : Grid
{
    readonly ListView lista = new()
    {
        Name = "ListaMiniaturas",
        SelectionMode = ListViewSelectionMode.Single,
        ItemTemplate = (DataTemplate)Application.Current.Resources["PmvniMiniaturaFolha"],
        ItemContainerStyle = (Style)Application.Current.Resources["PmvniLinhaMiniatura"]
    };
    readonly SemaphoreSlim fila = new(1, 1);
    readonly Dictionary<Image, CancellationTokenSource> ativos = [];
    Func<int, CancellationToken, Task<byte[]?>>? carregar;
    Func<int, string>? titulo;
    int quantidade;
    bool recolhido, interno, fechado;
    internal bool TemImagem { get; private set; }
    internal int IndiceSelecionado { get; private set; } = -1;
    internal event Action<int>? Escolheu;

    internal PainelMiniaturas(string chave)
    {
        Style = (Style)Application.Current.Resources["PmvniPainelMapa"];
        Width = 132;
        Margin = new Thickness(6);
        // A margem do item e o realce nativo já somam 4 DIP em cada eixo.
        var externo = (CornerRadius)Application.Current.Resources["PmvniRaioJanelaFlutuante"];
        var item = (CornerRadius)Application.Current.Resources["PmvniRaioItemMenu"];
        Padding = new Thickness(GeometriaDoMotor.Recuo(externo.TopLeft, item.TopLeft, 4 + MotorInterface.Borda.Left));
        Visibility = Visibility.Collapsed;
        // O fundo do item selecionado já identifica a folha. Preserve o foco nativo e a alça de largura.
        lista.Resources["ListViewItemSelectionIndicatorVisualEnabled"] = false;
        AutomationProperties.SetName(lista, "Miniaturas");
        lista.ContainerContentChanging += AoPreparar;
        lista.SelectionChanged += (_, _) =>
        {
            if (interno || fechado) return;
            var alvo = lista.SelectedIndex;
            // Mantém o destaque na página atual até a nova abrir com sucesso, inclusive em caso de falha.
            Marcar(IndiceSelecionado);
            if (alvo >= 0 && alvo != IndiceSelecionado && IsHitTestVisible) Escolheu?.Invoke(alvo);
        };
        Children.Add(lista);
        Children.Add(new AlcaDeLargura { Borda = HorizontalAlignment.Right, Minimo = 92, Maximo = 220, Chave = chave });
    }

    // O painel flutua sobre o fundo da janela. Somente o documento recebe o cartão de pré-visualização.
    internal Grid AoLadoDe(FrameworkElement documento)
    {
        var area = new Grid();
        area.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        area.ColumnDefinitions.Add(new ColumnDefinition());
        area.Children.Add(this);
        Grid.SetColumn(documento, 1);
        area.Children.Add(documento);
        return area;
    }

    internal void Definir(int total, Func<int, string> nome, Func<int, CancellationToken, Task<byte[]?>> obter)
    {
        if (fechado) return;
        Cancelar();
        titulo = nome;
        carregar = obter;
        quantidade = total;
        IndiceSelecionado = -1;
        Exibir();
    }

    void Exibir()
    {
        TemImagem = false;
        var mostrar = !fechado && !recolhido && quantidade > 0;
        Visibility = mostrar ? Visibility.Visible : Visibility.Collapsed;
        interno = true;
        try
        {
            lista.ItemsSource = mostrar ? Enumerable.Range(0, quantidade).ToArray() : null;
            lista.SelectedIndex = mostrar ? IndiceSelecionado : -1;
        }
        finally { interno = false; }
        if (mostrar) Rolar();
    }

    void Marcar(int indice)
    {
        interno = true;
        try { lista.SelectedIndex = indice; }
        finally { interno = false; }
    }

    void Rolar()
    {
        if (lista.SelectedItem is { } item) lista.ScrollIntoView(item);
    }

    internal void Selecionar(int indice)
    {
        if (fechado || indice < -1 || indice >= quantidade || IndiceSelecionado == indice) return;
        IndiceSelecionado = indice;
        if (Visibility == Visibility.Visible) { Marcar(indice); Rolar(); }
    }

    internal void AcionarParaCaptura(int indice) => lista.SelectedIndex = indice;

    internal void ConferirGeometriaParaCaptura()
    {
        UpdateLayout();
        if (lista.ContainerFromIndex(IndiceSelecionado) is not ListViewItem { ContentTemplateRoot: Grid grade } item)
            throw new InvalidOperationException("A miniatura selecionada não está visível.");
        var papel = grade.Children.OfType<Border>().Single();
        var externo = CornerRadius.TopLeft - item.CornerRadius.TopLeft;
        var interno = item.CornerRadius.TopLeft - papel.CornerRadius.TopLeft;
        // O realce do ListViewItem começa em 4,2 dentro da área de clique.
        var origem = papel.TransformToVisual(item).TransformPoint(default);
        if (Math.Abs(Padding.Left + BorderThickness.Left + item.Margin.Left + 4 - externo) > 1 ||
            Math.Abs(Padding.Top + BorderThickness.Top + item.Margin.Top + 2 - externo) > 1 ||
            Math.Abs(origem.X - 4 - interno) > 1.5 || Math.Abs(origem.Y - 2 - interno) > 1.5 ||
            grade.ActualHeight < 129 || item.ActualHeight < 133)
            throw new InvalidOperationException($"Miniatura com recuos ou altura incorretos. Papel em {origem}, altura {item.ActualHeight}.");
    }

    internal void Alternar()
    {
        if (fechado) return;
        recolhido = !recolhido;
        if (recolhido) Cancelar();
        Exibir();
    }

    void Cancelar()
    {
        foreach (var pedido in ativos.Values.ToArray()) pedido.Cancel();
        ativos.Clear();
    }

    internal void Fechar()
    {
        fechado = true;
        Cancelar();
        carregar = null;
        titulo = null;
        Escolheu = null;
        lista.ItemsSource = null;
        lista.ContainerContentChanging -= AoPreparar;
    }

    async void AoPreparar(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.ItemContainer.ContentTemplateRoot is not Grid grade || grade.FindName("Previa") is not Image imagem) return;
        if (ativos.Remove(imagem, out var anterior)) anterior.Cancel();
        imagem.Source = null;
        var indice = args.ItemIndex;
        if (fechado || recolhido || args.InRecycleQueue || indice < 0 || indice >= quantidade || carregar is not { } obter) return;
        var nome = titulo!(indice);
        AutomationProperties.SetName(args.ItemContainer, nome);
        ToolTipService.SetToolTip(grade, nome);
        ((TextBlock)grade.FindName("Numero")).Text = (indice + 1).ToString(System.Globalization.CultureInfo.CurrentCulture);
        using var pedido = new CancellationTokenSource();
        ativos[imagem] = pedido;
        var token = pedido.Token;
        try
        {
            await fila.WaitAsync(token);
            try
            {
                var bytes = await obter(indice, token);
                if (token.IsCancellationRequested || bytes is not { Length: > 0 }) return;
                var bmp = new BitmapImage { DecodePixelWidth = 216 };
                using var fluxo = new MemoryStream(bytes, writable: false);
                await bmp.SetSourceAsync(fluxo.AsRandomAccessStream()).AsTask(token);
                if (!token.IsCancellationRequested) { imagem.Source = bmp; TemImagem = true; }
            }
            finally { fila.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested)
            {
                ToolTipService.SetToolTip(grade, nome + " · Prévia indisponível");
                RegistroErros.Gravar("miniaturas", ex);
            }
        }
        finally
        {
            if (ativos.TryGetValue(imagem, out var atual) && atual == pedido) ativos.Remove(imagem);
        }
    }

    internal static async Task<byte[]?> RenderizarAsync(PdfDocument pdf, uint pagina, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var folha = pdf.GetPage(pagina);
        using var fluxo = new InMemoryRandomAccessStream();
        var escala = 240 / Math.Max(1.0, Math.Max(folha.Size.Width, folha.Size.Height));
        await folha.RenderizarNoEditorAsync(fluxo, new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, Math.Round(escala * folha.Size.Width)),
            DestinationHeight = (uint)Math.Max(1, Math.Round(escala * folha.Size.Height)),
            BitmapEncoderId = BitmapEncoder.PngEncoderId
        }).AsTask(token);
        using var leitor = new DataReader(fluxo.GetInputStreamAt(0));
        var bytes = new byte[checked((int)fluxo.Size)];
        await leitor.LoadAsync((uint)bytes.Length).AsTask(token);
        leitor.ReadBytes(bytes);
        return bytes;
    }
}
