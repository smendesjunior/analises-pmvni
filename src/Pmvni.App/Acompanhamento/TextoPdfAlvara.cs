using System.Text;
using Pmvni.Acompanhamento;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Pmvni.App;

internal static class TextoPdfAlvara
{
    internal sealed record Entrada(string Relativo, long Tamanho, long ModificadoUtc, string Texto, bool Incompleto, int PaginasOcr,
        string? Sha256 = null)
    {
        internal bool ValidaPara(string relativo, long tamanho, long modificadoUtc, string sha256) =>
            !Incompleto && !string.IsNullOrWhiteSpace(Texto) &&
            string.Equals(Relativo, relativo, StringComparison.OrdinalIgnoreCase) &&
            Tamanho == tamanho && ModificadoUtc == modificadoUtc && Sha256 is { Length: 64 } &&
            string.Equals(Sha256, sha256, StringComparison.OrdinalIgnoreCase);
    }

    internal static string PastaIndice(string raiz) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PMVNI", "IndiceAlfresco", "v2", IdentidadePdfAlfresco.Pasta(raiz));
    internal static string NomeEntrada(string relativo) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(relativo.ToUpperInvariant()))) + ".json";

    internal static async Task<Entrada> LerAsync(string arquivo, string relativo)
    {
        relativo = relativo.Replace('\\', '/');
        var info = new FileInfo(arquivo);
        var raiz = info.Directory;
        foreach (var _ in relativo.Split('/').Skip(1)) raiz = raiz?.Parent;
        if (raiz is null || !string.Equals(Path.GetRelativePath(raiz.FullName, info.FullName).Replace('\\', '/'), relativo, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("O PDF não corresponde ao caminho relativo no acervo.");
        var pasta = PastaIndice(raiz.FullName);
        using var leitura = File.OpenRead(arquivo);
        var sha256 = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(leitura));
        Directory.CreateDirectory(pasta);
        var nomeEntrada = NomeEntrada(relativo);
        var destino = Path.Combine(pasta, nomeEntrada);
        var tamanho = info.Length;
        var modificado = info.LastWriteTimeUtc.Ticks;
        if (File.Exists(destino))
        {
            try
            {
                var existente = System.Text.Json.JsonSerializer.Deserialize<Entrada>(await File.ReadAllTextAsync(destino));
                if (existente?.ValidaPara(relativo, tamanho, modificado, sha256) == true)
                    return existente;
            }
            // Outra leitura pode estar trocando a entrada (File.Move) neste instante: vale como cache ausente.
            catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException) { }
        }
        var pacote = Path.Combine(raiz.FullName, "indice-texto-alfresco-v1.zip");
        if (File.Exists(pacote))
        {
            try
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(pacote);
                if (zip.GetEntry(nomeEntrada) is { } item)
                {
                    using var fluxo = item.Open();
                    var compartilhada = await System.Text.Json.JsonSerializer.DeserializeAsync<Entrada>(fluxo);
                    if (compartilhada?.ValidaPara(relativo, tamanho, modificado, sha256) == true)
                        return compartilhada;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                System.Diagnostics.Trace.TraceWarning("Índice compartilhado do Alfresco: {0}", ex.GetType().Name);
            }
        }
        var resultado = await ExtrairAsync(arquivo);
        var entrada = new Entrada(relativo, tamanho, modificado, resultado.Texto,
            resultado.Incompleto || string.IsNullOrWhiteSpace(resultado.Texto), resultado.PaginasOcr, sha256);
        if (entrada.Incompleto) return entrada;
        var tmp = destino + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(tmp, System.Text.Json.JsonSerializer.Serialize(entrada));
            File.Move(tmp, destino, true);
        }
        // O cache local é só atalho: uma gravação disputada com outra leitura do mesmo PDF não derruba o texto já extraído.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("Índice local do Alfresco: {0}", ex.GetType().Name);
        }
        finally { try { File.Delete(tmp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
        return entrada;
    }

    static async Task<(string Texto, bool Incompleto, int PaginasOcr)> ExtrairAsync(string arquivo)
    {
        using var documento = UglyToad.PdfPig.PdfDocument.Open(arquivo);
        var texto = new StringBuilder();
        PdfDocument? imagens = null;
        OcrEngine? ocr = null;
        bool incompleto = false;
        int paginasOcr = 0;
        for (int n = 1; n <= documento.NumberOfPages; n++)
        {
            var trecho = ContentOrderTextExtractor.GetText(documento.GetPage(n));
            if (!string.IsNullOrWhiteSpace(trecho)) { texto.AppendLine(trecho); continue; }
            try
            {
                ocr ??= OcrEngine.TryCreateFromUserProfileLanguages();
                if (ocr is null) { incompleto = true; continue; }
                imagens ??= await PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(arquivo));
                using var pagina = imagens.GetPage((uint)n - 1);
                using var fluxo = new InMemoryRandomAccessStream();
                double escala = Math.Min(2.5, OcrEngine.MaxImageDimension / Math.Max(pagina.Size.Width, pagina.Size.Height));
                await pagina.RenderizarNoEditorAsync(fluxo, new PdfPageRenderOptions { DestinationWidth = (uint)Math.Max(1, pagina.Size.Width * escala) });
                fluxo.Seek(0);
                var decoder = await BitmapDecoder.CreateAsync(fluxo);
                using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
                var leitura = await ocr.RecognizeAsync(bitmap);
                paginasOcr++;
                foreach (var l in leitura.Lines) texto.AppendLine(l.Text);
                incompleto |= leitura.Lines.Count == 0;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                incompleto = true;
                System.Diagnostics.Trace.TraceWarning("OCR do Alfresco: {0}", ex.GetType().Name);
            }
        }
        return (texto.ToString(), incompleto, paginasOcr);
    }
}
