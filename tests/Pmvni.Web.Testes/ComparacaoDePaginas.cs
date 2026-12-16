using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Data.Pdf;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class ComparacaoDePaginas
{
    internal static async Task ConferirAsync(PdfDocument da, PdfDocument db, byte[] a, byte[] b)
    {
        Assert.Equal(da.PageCount, db.PageCount);
        for (uint i = 0; i < da.PageCount; i++)
        {
            var antes = await PixelsAsync(da, i);
            var depois = await PixelsAsync(db, i);
            if (antes == depois) continue;
            // O renderizador do Windows pode variar mesmo para o mesmo PDF do WebView.
            // Só aceite a divergência se todos os bytes, salvo os dois horários do Info do Skia, coincidirem.
            Assert.True(MesmaImpressao(a, b), $"Página {i + 1} diferente. Antes {antes}. Depois {depois}.");
        }
    }

    static bool MesmaImpressao(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        if (a.AsSpan().SequenceEqual(b)) return true;
        // Não procure datas no corpo, nem em um fluxo de conteúdo da página.
        var fim = a.AsSpan(0, Math.Min(a.Length, 4096)).IndexOf("\nendobj"u8);
        if (fim < 0 || !a.AsSpan(fim).SequenceEqual(b.AsSpan(fim))) return false;
        static string Info(byte[] dados, int tamanho) => Regex.Replace(
            Encoding.Latin1.GetString(dados, 0, tamanho),
            @"(?<=\n/CreationDate \(D:|\n/ModDate \(D:)\d{14}(?=\+00'00'\))", "000000000000");
        var info = Info(a, fim);
        return info.Contains("\n1 0 obj\n<<") && info.Contains("\n/Producer (Skia/PDF ") &&
            !info.Contains("stream") && info == Info(b, fim);
    }

    [Fact]
    public void apenas_os_horarios_do_primeiro_objeto_info_podem_variar()
    {
        const string modelo = "%PDF-1.4\n1 0 obj\n<</Title (Teste)\n/Producer (Skia/PDF m158)\n" +
            "/CreationDate (D:20261214172153+00'00')\n/ModDate (D:20261214172153+00'00')>>\nendobj\n" +
            "2 0 obj\nstream\n/ModDate (D:20261214173000+00'00')\nendstream\nendobj";
        var original = Encoding.Latin1.GetBytes(modelo);
        bool Iguais(string texto) => MesmaImpressao(original, Encoding.Latin1.GetBytes(texto));
        Assert.True(Iguais(modelo.Replace("172153", "172154")));
        Assert.False(Iguais(modelo.Replace("173000", "173001")));
        Assert.False(Iguais(modelo.Replace("Teste", "Outro")));
        Assert.False(Iguais(modelo + "x"));
    }

    static async Task<string> PixelsAsync(Windows.Data.Pdf.PdfDocument doc, uint i)
    {
        using var pagina = doc.GetPage(i);
        using var fluxo = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await pagina.RenderToStreamAsync(fluxo);
        fluxo.Seek(0);
        var dec = await Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(fluxo);
        var px = await dec.GetPixelDataAsync(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore,
            new Windows.Graphics.Imaging.BitmapTransform(), Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation,
            Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage);
        return dec.PixelWidth + "x" + dec.PixelHeight + ":" + Convert.ToHexString(SHA256.HashData(px.DetachPixelData()));
    }
}
