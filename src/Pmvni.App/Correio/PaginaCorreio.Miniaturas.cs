using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Pmvni.Correio;
using Pmvni.Correio.Composicao;
using Windows.Data.Pdf;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    // Apenas o conteúdo visível do cartão expandido pode solicitar esta prévia.
    // Nunca guardar o arquivo original, o documento PDF ou a imagem em resolução integral.
    const int LadoMiniatura = 96;
    // Uma única prévia por vez, inclusive quando a página anterior ainda está saindo.
    static readonly SemaphoreSlim filaMiniaturas = new(1, 1);
    readonly Dictionary<(Chave, string), ImageSource> cacheMiniaturas = [];

    internal async Task<ImageSource?> MiniaturaAsync(Resumo mensagem, AnexoRemoto anexo, CancellationToken ct,
        Microsoft.UI.Xaml.Controls.Image? assinatura = null)
    {
        if (!Ativa || ct.IsCancellationRequested || anexo.Bytes is not (> 0 and <= ICorreioRemoto.LimiteMiniatura) ||
            string.IsNullOrEmpty(anexo.Parte) || (!Imagem(anexo) && !Pdf(anexo))) return null;
        var id = (mensagem.Chave, anexo.Parte);
        // A assinatura precisa de mais pixels do que a miniatura de anexo.
        // O cartão visível mantém essa imagem só até sair da área de leitura.
        if (assinatura == null && cacheMiniaturas.TryGetValue(id, out var pronta)) return pronta;

        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct, vida.Token);
        limite.CancelAfter(TimeSpan.FromSeconds(12));
        var token = limite.Token;
        await Task.Delay(140, token);
        await filaMiniaturas.WaitAsync(token);
        try
        {
            if (assinatura == null && cacheMiniaturas.TryGetValue(id, out pronta)) return pronta;
            // O decodificador recebe um único fluxo nativo. A leitura IMAP já limita a parte
            // a 1,5 MiB e o semáforo permite apenas uma miniatura de cada vez.
            using var dados = new InMemoryRandomAccessStream();
            await using var tmp = dados.AsStream(0);
            if (!await Sessao(mensagem.Chave).ObterParaMiniaturaAsync(mensagem.Chave, anexo.Parte, tmp, token) ||
                tmp.Length is < 12 or > ICorreioRemoto.LimiteMiniatura) return null;
            if (assinatura != null)
            {
                await AssinaturaEmTela.PrepararAsync(assinatura, tmp, XamlRoot?.RasterizationScale ?? 1, token);
                return assinatura.Source;
            }
            var fonte = await DecodificarMiniaturaAsync(dados, tmp, Pdf(anexo), Imagem(anexo), token);
            if (fonte == null) return null;
            if (cacheMiniaturas.Count >= 32) cacheMiniaturas.Remove(cacheMiniaturas.Keys.First());
            cacheMiniaturas[id] = fonte;
            return fonte;
        }
        finally { filaMiniaturas.Release(); }
    }

    internal static bool AdmiteMiniatura(ArquivoDaMensagem arquivo) =>
        arquivo.Tamanho is >= 12 and <= ICorreioRemoto.LimiteMiniatura &&
        (arquivo.Imagem || arquivo.Tipo == "application/pdf" ||
            Path.GetExtension(arquivo.Nome).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".pdf");

    // A escrita usa a mesma fila do leitor. A cópia no cofre é a única origem,
    // mesmo que o arquivo escolhido seja renomeado ou substituído nesse intervalo.
    internal static async Task<ImageSource?> MiniaturaLocalAsync(ArquivoDaMensagem arquivo, CancellationToken ct)
    {
        if (!AdmiteMiniatura(arquivo) || ct.IsCancellationRequested) return null;
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromSeconds(12));
        var token = limite.Token;
        await Task.Delay(140, token);
        await filaMiniaturas.WaitAsync(token);
        try
        {
            using var dados = new InMemoryRandomAccessStream();
            await using var tmp = dados.AsStream(0);
            using (var leitura = arquivo.AbrirLeitura())
                await leitura.CopyToAsync(tmp, 65536, token);
            if (tmp.Length != arquivo.Tamanho) return null;
            bool pdf = arquivo.Tipo == "application/pdf" || arquivo.Nome.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
            return await DecodificarMiniaturaAsync(dados, tmp, pdf, !pdf || arquivo.Imagem, token);
        }
        finally { filaMiniaturas.Release(); }
    }

    static async Task<ImageSource?> DecodificarMiniaturaAsync(IRandomAccessStream dados, Stream tmp,
        bool pdf, bool imagem, CancellationToken ct)
    {
        if (tmp.Length is < 12 or > ICorreioRemoto.LimiteMiniatura) return null;
        var assinatura = new byte[12];
        tmp.Position = 0;
        await tmp.ReadExactlyAsync(assinatura, ct);
        dados.Seek(0);
        using var bitmap = pdf && assinatura.AsSpan().StartsWith("%PDF-"u8)
            ? await Task.Run(() => MiniaturaPdfAsync(dados, ct), ct)
            : imagem && AssinaturaImagem(assinatura) ? await ReduzirAsync(dados, LadoMiniatura, ct) : null;
        if (bitmap == null) return null;
        ct.ThrowIfCancellationRequested();
        var fonte = CopiarPixels(bitmap);
        ct.ThrowIfCancellationRequested();
        return fonte;
    }

    // SoftwareBitmapSource pode voltar a consultar o bitmap original quando a célula
    // reaparece. O WriteableBitmap tem a própria cópia e independe do fluxo e do decoder.
    static WriteableBitmap CopiarPixels(SoftwareBitmap bitmap)
    {
        var destino = new WriteableBitmap(bitmap.PixelWidth, bitmap.PixelHeight);
        bitmap.CopyToBuffer(destino.PixelBuffer);
        destino.Invalidate();
        return destino;
    }

    static bool AssinaturaImagem(ReadOnlySpan<byte> dados) =>
        dados[0] == 0x89 && dados[1..].StartsWith("PNG\r\n\u001a\n"u8) ||
        dados[0] == 0xff && dados[1] == 0xd8 && dados[2] == 0xff || dados.StartsWith("BM"u8) ||
        dados.StartsWith("GIF87a"u8) || dados.StartsWith("GIF89a"u8) ||
        (dados.StartsWith("RIFF"u8) && dados[8..].StartsWith("WEBP"u8));

    static async Task<SoftwareBitmap?> MiniaturaPdfAsync(IRandomAccessStream dados, CancellationToken ct)
    {
        var documento = await PdfDocument.LoadFromStreamAsync(dados).AsTask(ct);
        if (documento.PageCount == 0 || documento.IsPasswordProtected) return null;
        using var pagina = documento.GetPage(0);
        var tamanho = pagina.Size;
        if (!(tamanho.Width > 0 && tamanho.Height > 0 && double.IsFinite(tamanho.Width) && double.IsFinite(tamanho.Height))) return null;
        double escala = LadoMiniatura / Math.Max(tamanho.Width, tamanho.Height);
        ct.ThrowIfCancellationRequested();
        return pagina.Miniatura((int)Math.Clamp(tamanho.Width * escala, 1, LadoMiniatura),
            (int)Math.Clamp(tamanho.Height * escala, 1, LadoMiniatura));
    }

    static async Task<SoftwareBitmap?> ReduzirAsync(IRandomAccessStream dados, int lado, CancellationToken ct)
    {
        var decoder = await BitmapDecoder.CreateAsync(dados).AsTask(ct);
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        if (w is 0 or > 12000 || h is 0 or > 12000 || (long)w * h > 12000000) return null;
        double escala = Math.Min(1, (double)lado / Math.Max(w, h));
        var fator = new BitmapTransform { ScaledWidth = (uint)Math.Max(1, w * escala), ScaledHeight = (uint)Math.Max(1, h * escala) };
        return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            fator, ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(ct);
    }
}
