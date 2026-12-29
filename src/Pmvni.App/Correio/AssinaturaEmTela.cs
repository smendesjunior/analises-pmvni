using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Pmvni.Correio.Composicao;
using Windows.Graphics.Imaging;

namespace Pmvni.App;

// O PNG comprimido acompanha apenas o controle, nunca a cache das miniaturas.
// Cada escala parte do original, sem buscar o anexo outra vez nem ampliar uma redução.
internal sealed class AssinaturaEmTela(Image imagem, byte[] png)
{
    XamlRoot? raiz;
    int versao;
    (int W, int H) alvo;

    internal static async Task PrepararAsync(Image imagem, Stream origem, double escala, CancellationToken ct)
    {
        var bytes = new byte[checked((int)origem.Length)];
        origem.Position = 0;
        await origem.ReadExactlyAsync(bytes, ct);
        var tela = new AssinaturaEmTela(imagem, bytes);
        using var dados = new MemoryStream(bytes, false).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.PngDecoderId, dados).AsTask(ct);
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        if (w is 0 or > 12000 || h is 0 or > 12000 || (long)w * h > 12000000)
            throw new InvalidDataException("Dimensões inválidas da assinatura.");
        if (double.IsNaN(imagem.Width))
        {
            var medida = CartaoInstitucional.Medida((int)w, (int)h);
            imagem.MaxWidth = medida.Largura;
            imagem.MaxHeight = medida.Altura;
        }
        var largura = double.IsNaN(imagem.Width) ? imagem.MaxWidth : imagem.Width;
        var altura = double.IsNaN(imagem.Height) ? imagem.MaxHeight : imagem.Height;
        tela.alvo = Pixels(largura, altura, escala);
        await tela.DesenharAsync(decoder, 0, ct);
        imagem.Loaded += tela.Carregar;
        imagem.Unloaded += tela.Descarregar;
        imagem.SizeChanged += (_, _) => tela.Atualizar();
    }

    static (int, int) Pixels(double largura, double altura, double escala) =>
        (Math.Max(1, (int)Math.Round(largura * escala)), Math.Max(1, (int)Math.Round(altura * escala)));

    void Carregar(object sender, RoutedEventArgs e)
    {
        raiz = imagem.XamlRoot;
        if (raiz != null) raiz.Changed += Mudou;
        Atualizar();
    }

    void Descarregar(object sender, RoutedEventArgs e)
    {
        if (raiz != null) raiz.Changed -= Mudou;
        raiz = null;
        versao++;
        alvo = default;
    }

    void Mudou(XamlRoot sender, XamlRootChangedEventArgs args) => Atualizar();

    async void Atualizar()
    {
        if (raiz == null || imagem.ActualWidth <= 0 || imagem.ActualHeight <= 0) return;
        var novo = Pixels(imagem.ActualWidth, imagem.ActualHeight, raiz.RasterizationScale);
        if (novo == alvo) return;
        alvo = novo;
        int pedido = ++versao;
        try
        {
            await Task.Delay(90);
            if (pedido != versao) return;
            using var dados = new MemoryStream(png, false).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.PngDecoderId, dados);
            if (pedido == versao) await DesenharAsync(decoder, pedido, default);
        }
        catch (Exception) { RegistroErros.Aviso("correio.assinatura.escala"); }
    }

    async Task DesenharAsync(BitmapDecoder decoder, int pedido, CancellationToken ct)
    {
        var filtro = new BitmapTransform
        {
            ScaledWidth = Math.Min(decoder.PixelWidth, (uint)alvo.W),
            ScaledHeight = Math.Min(decoder.PixelHeight, (uint)alvo.H),
            InterpolationMode = BitmapInterpolationMode.Fant
        };
        using var pixels = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            filtro, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(ct);
        if (pedido != versao || ct.IsCancellationRequested) return;
        var fonte = new WriteableBitmap(pixels.PixelWidth, pixels.PixelHeight);
        pixels.CopyToBuffer(fonte.PixelBuffer);
        fonte.Invalidate();
        imagem.Source = fonte;
    }
}
