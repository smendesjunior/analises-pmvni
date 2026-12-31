using System.Security.Cryptography;
using System.Text.Json;
using Pmvni.Legislacao;
using Windows.Data.Pdf;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace Pmvni.App;

/// <summary>Texto auxiliar para a pesquisa no computador. Não alimenta a leitura, as citações ou os índices do kit.</summary>
internal static class OcrLegislacao
{
    // A4 a 288 dpi, limitado também para anexos de mapas ou pranchas. Só uma página fica na memória.
    const int MaximoLado = 3200;
    const int MaximoCache = 8 * 1024 * 1024;

    internal static async Task<IReadOnlyDictionary<int, string>> LerAsync(
        string pastaCache, string pdf, Anexo anexo, CancellationToken ct, bool incluirVazias = false)
    {
        ct.ThrowIfCancellationRequested();
        var resultado = new Dictionary<int, string>();
        var paginas = anexo.PaginasSemTexto.Where(n => n >= 1 && n <= anexo.Paginas).Distinct().ToArray();
        if (paginas.Length == 0 || !VerificacaoPdf.TamanhoPermitido(anexo.Tamanho)) return resultado;

        try
        {
            // A lei pode ter sido substituída entre a leitura da lista e a abertura da cópia.
            // Confira o mesmo arquivo que será lido, sem bloquear uma exclusão ou substituição.
            using var arquivo = new FileStream(pdf, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, true);
            if (arquivo.Length != anexo.Tamanho) return resultado;
            var sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(arquivo, ct));
            if (!string.Equals(sha, anexo.Sha256, StringComparison.OrdinalIgnoreCase)) return resultado;
            var destino = Path.Combine(pastaCache, "v1", sha + ".json");
            var cache = await LerCacheAsync(destino, ct);
            // O texto vazio também é um resultado válido (por exemplo, uma folha em branco).
            foreach (var n in paginas)
                if (cache.TryGetValue(n, out var texto) && texto is not null &&
                    (incluirVazias || !string.IsNullOrWhiteSpace(texto))) resultado[n] = texto;

            var faltam = paginas.Where(n => cache.GetValueOrDefault(n) is null).ToArray();
            if (faltam.Length == 0) return resultado;
            var motor = OcrEngine.TryCreateFromLanguage(new Language("pt-BR")) ?? OcrEngine.TryCreateFromUserProfileLanguages();
            if (motor is null) return resultado;

            arquivo.Position = 0;
            using var fluxo = arquivo.AsRandomAccessStream();
            var documento = await PdfDocument.LoadFromStreamAsync(fluxo).AsTask(ct);
            if (documento.PageCount != anexo.Paginas) return resultado;
            var mudou = false;
            foreach (var n in faltam)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    limite.CancelAfter(TimeSpan.FromSeconds(30));
                    using var pagina = documento.GetPage((uint)n - 1);
                    var texto = await ReconhecerAsync(pagina, motor, limite.Token);
                    if (incluirVazias || texto.Length > 0) resultado[n] = texto;
                    cache[n] = texto;
                    mudou = true;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
                {
                    // A página que falhou pode ser tentada de novo na próxima montagem do índice.
                    System.Diagnostics.Trace.TraceWarning("OCR de legislação na página {0}: {1}", n, ex.GetType().Name);
                }
            }
            if (mudou) await GravarCacheAsync(destino, cache, ct);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ct.ThrowIfCancellationRequested();
            // A pesquisa pelo texto extraído do PDF continua disponível mesmo sem OCR ou cache.
            System.Diagnostics.Trace.TraceWarning("OCR de legislação: {0}", ex.GetType().Name);
        }
        return resultado;
    }

    static async Task<string> ReconhecerAsync(PdfPage pagina, OcrEngine motor, CancellationToken ct)
    {
        var tamanho = pagina.Size;
        double escala = Math.Min(3, Math.Min(MaximoLado, OcrEngine.MaxImageDimension) / Math.Max(tamanho.Width, tamanho.Height));
        var opcoes = new PdfPageRenderOptions
        {
            DestinationWidth = (uint)Math.Max(1, tamanho.Width * escala),
            DestinationHeight = (uint)Math.Max(1, tamanho.Height * escala),
        };
        using var fluxo = new InMemoryRandomAccessStream();
        await pagina.RenderizarNoEditorAsync(fluxo, opcoes).AsTask(ct);
        fluxo.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(fluxo).AsTask(ct);
        // Há mapas encadernados de lado. Só refaz a leitura se a primeira tentativa não encontrou texto.
        using (var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore).AsTask(ct))
        {
            var texto = await LerImagemAsync(bitmap);
            if (texto.Length > 0) return texto;
        }
        using var girada = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
            new BitmapTransform { Rotation = BitmapRotation.Clockwise90Degrees },
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage).AsTask(ct);
        return await LerImagemAsync(girada);

        async Task<string> LerImagemAsync(SoftwareBitmap imagem)
        {
            var leitura = await motor.RecognizeAsync(imagem).AsTask(ct);
            return string.Join('\n', leitura.Lines.Select(l => l.Text)).Trim();
        }
    }

    static async Task<Dictionary<int, string>> LerCacheAsync(string arquivo, CancellationToken ct)
    {
        try
        {
            if (new FileInfo(arquivo) is { Exists: true, Length: > 0 and <= MaximoCache })
                return JsonSerializer.Deserialize<Dictionary<int, string>>(await File.ReadAllBytesAsync(arquivo, ct)) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        return [];
    }

    static async Task GravarCacheAsync(string arquivo, Dictionary<int, string> cache, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(cache);
        if (bytes.Length > MaximoCache) return;
        Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
        var tmp = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(tmp, bytes, ct);
            File.Move(tmp, arquivo, overwrite: true);
        }
        finally { File.Delete(tmp); }
    }
}
