using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Pmvni.App;

/// <summary>Grava em PNG o que um elemento XAML mostra (modos <c>--captura</c> e as capturas de desenvolvimento das janelas).</summary>
internal static class CapturaXaml
{
    // Com a folha centralizada e margem visível, amostra o lado esquerdo e o centro do papel.
    internal static async Task<(byte Margem, byte Papel)> MedirAlfaDaFolhaAsync(CoreWebView2 core)
    {
        await Task.Delay(250);
        using var imagem = new InMemoryRandomAccessStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, imagem);
        imagem.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(imagem);
        var pixels = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
        var linha = decoder.PixelHeight / 2 * decoder.PixelWidth;
        return (pixels[(linha + 1) * 4 + 3], pixels[(linha + decoder.PixelWidth / 2) * 4 + 3]);
    }

    internal static async Task CapturarXamlAsync(FrameworkElement elemento, string arquivo, Grid? fundoRecortado = null)
    {
        // O Mica não entra na captura. Simule-o dentro do recorte da superfície,
        // sem preencher de cinza os cantos transparentes de uma janela.
        // Reatribuir o pincel anterior congela o ThemeResource no primeiro tema.
        var grade = (fundoRecortado ?? elemento) is Grid { Background: null } g &&
            g.ReadLocalValue(Panel.BackgroundProperty) == DependencyProperty.UnsetValue ? g : null;
        var rtb = new RenderTargetBitmap();
        try
        {
            if (grade != null)
            {
                byte canal = elemento.ActualTheme == ElementTheme.Dark ? (byte)32 : (byte)243;
                grade.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, canal, canal, canal));
            }
            await rtb.RenderAsync(elemento);
        }
        finally { grade?.ClearValue(Panel.BackgroundProperty); }
        var pixels = await rtb.GetPixelsAsync();
        using var fluxo = new InMemoryRandomAccessStream();
        var codificador = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, fluxo);
        codificador.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, 96, 96, pixels.ToArray());
        await codificador.FlushAsync();
        fluxo.Seek(0);
        var bytes = new byte[fluxo.Size];
        await fluxo.ReadAsync(bytes.AsBuffer(), (uint)fluxo.Size, InputStreamOptions.None);
        await File.WriteAllBytesAsync(arquivo, bytes);
    }
}
