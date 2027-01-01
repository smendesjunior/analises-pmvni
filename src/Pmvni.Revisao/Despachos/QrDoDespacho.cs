using System.Buffers.Binary;
using System.IO.Compression;
using System.Xml.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using ZXing;

namespace Pmvni.Revisao;

/// <summary>Identifica todas as folhas da mesma via, já paginada pelo conversor e ainda sem assinatura.</summary>
public static class QrDoDespacho
{
    /// <summary>URL pública da via no dicionário Info do PDF, para conferir o registro após a gravação.</summary>
    public const string Campo = "/PMVNIDespachoQR";

    const double Mm = 72 / 25.4;
    const double Lado = 14 * Mm;
    const string Cabecalho = "word/header1.xml";
    internal const string Imagem = "word/media/pmvni-qr.png";
    static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    // O kit tem um QR neutro para a página de consulta. Só a cópia da emissão recebe o código
    // individual. A inscrição vertical e o brasão do cabeçalho ficam intactos.
    internal static byte[] PreencherModelo(byte[] modelo, string url)
    {
        if (!UrlValida(url)) throw new InvalidDataException("A URL de consulta do despacho é inválida.");
        using var saida = new MemoryStream();
        saida.Write(modelo);
        saida.Position = 0;
        using (var zip = new ZipArchive(saida, ZipArchiveMode.Update, leaveOpen: true))
        {
            if (zip.GetEntry(Imagem) is not { } imagem) return modelo;
            using var destino = imagem.Open();
            destino.SetLength(0);
            destino.Write(CarimboAprovado.GerarQr(url));
        }
        return saida.ToArray();
    }

    // O Word e o LibreOffice podem reamostrar o QR. Na cópia temporária entregue ao conversor
    // retire só esse desenho (ou o brasão dos modelos antigos). A inscrição divide o mesmo run.
    // Aplicar insere uma única matriz nítida na posição reservada, antes da assinatura digital.
    internal static byte[] ParaConversao(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx, writable: false), ZipArchiveMode.Read);
        var alteracoes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var cabecalhos = zip.Entries
            .Where(e => e.FullName.StartsWith("word/header", StringComparison.OrdinalIgnoreCase) &&
                        e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var entrada in cabecalhos)
        {
            using var fluxo = entrada.Open();
            var xml = XDocument.Load(fluxo, LoadOptions.PreserveWhitespace);
            var desenhos = xml.Descendants(PreenchimentoDocx.W + "drawing").Where(d =>
                EhSelo((string?)d.Element(Wp + "anchor")?.Element(Wp + "docPr")?.Attribute("name")
                    ?? (string?)d.Element(Wp + "inline")?.Element(Wp + "docPr")?.Attribute("name"))).ToArray();
            if (desenhos.Length == 0) continue;
            foreach (var desenho in desenhos) desenho.Remove();
            alteracoes[entrada.FullName] = xml.Root!.ToString(SaveOptions.DisableFormatting);
        }
        if (alteracoes.Count == 0)
        {
            if (zip.GetEntry(Imagem) != null) throw new InvalidDataException("A posição do QR lateral não foi encontrada no modelo.");
            return docx;
        }
        return PreenchimentoDocx.GravarPartes(docx, alteracoes);
    }

    /// <summary>Lê a URL de despacho já embutida no QR de um DOCX gravado (nulo se ausente ou neutra).</summary>
    public static string? LerUrlDoDocx(string caminhoDocx) => LerUrlDoDocx(File.ReadAllBytes(caminhoDocx));

    internal static string? LerUrlDoDocx(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx, writable: false), ZipArchiveMode.Read);
        if (zip.GetEntry("word/document.xml") is null) throw new InvalidDataException("O DOCX do despacho está incompleto.");
        if (zip.GetEntry(Imagem) is not { } entrada)
        {
            foreach (var vinculo in zip.Entries.Where(e => e.FullName.StartsWith("word/_rels/", StringComparison.OrdinalIgnoreCase)
                && e.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)))
            {
                using var fluxo = vinculo.Open();
                try
                {
                    if (XDocument.Load(fluxo).Descendants().Any(e =>
                        ((string?)e.Attribute("Target"))?.EndsWith("/pmvni-qr.png", StringComparison.OrdinalIgnoreCase) == true))
                        throw new InvalidDataException("A imagem do QR referenciada no DOCX está ausente.");
                }
                catch (System.Xml.XmlException erro) { throw new InvalidDataException("Não foi possível conferir os vínculos do DOCX.", erro); }
            }
            return null;
        }
        if (entrada.Length > 16 * 1024 * 1024 || zip.Entries.Count(e => e.FullName == Imagem) != 1)
            throw new InvalidDataException("A imagem do QR do despacho é inválida ou está duplicada.");
        using var ms = new MemoryStream();
        using (var s = entrada.Open()) s.CopyTo(ms);
        var url = DecodificarQrPng(ms.ToArray());
        if (string.Equals(url?.TrimEnd('/'), AutenticidadeProjeto.Base.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            return null; // código neutro do modelo
        if (url is null || !UrlValida(url))
            throw new InvalidDataException("O QR do DOCX não pôde ser confirmado. Confira o documento original e tente novamente.");
        return url;
    }

    /// <summary>Indica se o PDF contém o metadado <see cref="Campo"/> de um despacho com QR.</summary>
    public static bool TemQrDespacho(byte[] pdf) => LerUrlDoPdf(pdf) is not null;

    public static string? LerUrlDoPdf(byte[] pdf)
    {
        try
        {
            using var doc = PdfReader.Open(new MemoryStream(pdf, writable: false), PdfDocumentOpenMode.Import);
            return doc.Info.Elements.GetString(Campo) is { Length: > 0 } url && UrlValida(url) ? url : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    static string? DecodificarQrPng(byte[] png)
    {
        if (png.Length < 33 || png[0] != 0x89 || png[1] != 0x50 || png[2] != 0x4E || png[3] != 0x47) return null;
        int largura = 0, altura = 0, bits = 0, tipoCor = -1;
        byte[]? paleta = null;
        using var idat = new MemoryStream();
        int pos = 8;
        while (pos + 12 <= png.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos, 4));
            if (len < 0 || len > png.Length - pos - 12) return null;
            var tipo = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            var dados = png.AsSpan(pos + 8, len);
            if (tipo == "IHDR" && len >= 13)
            {
                largura = BinaryPrimitives.ReadInt32BigEndian(dados[0..4]);
                altura = BinaryPrimitives.ReadInt32BigEndian(dados[4..8]);
                bits = dados[8];
                tipoCor = dados[9];
                if (dados[10] != 0 || dados[11] != 0 || dados[12] != 0) return null;
            }
            else if (tipo == "PLTE") paleta = dados.ToArray();
            else if (tipo == "IDAT") idat.Write(dados);
            else if (tipo == "IEND") break;
            pos += 12 + len;
        }
        if (largura is < 21 or > 2048 || altura != largura) return null;
        int bytesPorLinha = tipoCor switch
        {
            3 when bits == 1 => (largura + 7) / 8,
            0 when bits == 8 => largura,
            2 when bits == 8 => largura * 3,
            6 when bits == 8 => largura * 4,
            _ => -1
        };
        if (bytesPorLinha <= 0) return null;
        idat.Position = 0;
        var bruto = new byte[altura * (bytesPorLinha + 1)];
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
        {
            int lidos = 0;
            while (lidos < bruto.Length)
            {
                int n = zlib.Read(bruto, lidos, bruto.Length - lidos);
                if (n <= 0) return null;
                lidos += n;
            }
        }
        // Remove filtro PNG (QRCoder usa filtro 0; suporta também Sub/Up/Average/Paeth para PNGs salvos externamente).
        int bpp = tipoCor switch { 2 => 3, 6 => 4, _ => 1 };
        var linhas = new byte[altura * bytesPorLinha];
        for (int y = 0; y < altura; y++)
        {
            byte filtro = bruto[y * (bytesPorLinha + 1)];
            int src = y * (bytesPorLinha + 1) + 1, dst = y * bytesPorLinha, acima = (y - 1) * bytesPorLinha;
            for (int x = 0; x < bytesPorLinha; x++)
            {
                byte v = bruto[src + x];
                byte a = x >= bpp ? linhas[dst + x - bpp] : (byte)0;
                byte b = y > 0 ? linhas[acima + x] : (byte)0;
                byte c = x >= bpp && y > 0 ? linhas[acima + x - bpp] : (byte)0;
                linhas[dst + x] = filtro switch
                {
                    0 => v,
                    1 => (byte)(v + a),
                    2 => (byte)(v + b),
                    3 => (byte)(v + ((a + b) >> 1)),
                    4 => (byte)(v + Paeth(a, b, c)),
                    _ => v
                };
            }
        }
        var cinza = new byte[largura * altura];
        for (int y = 0; y < altura; y++)
        {
            int linha = y * bytesPorLinha;
            for (int x = 0; x < largura; x++)
            {
                if (tipoCor == 3 && bits == 1)
                {
                    int idx = (linhas[linha + x / 8] >> (7 - (x % 8))) & 1;
                    cinza[y * largura + x] = paleta != null && idx * 3 + 2 < paleta.Length
                        ? (byte)((paleta[idx * 3] + paleta[idx * 3 + 1] + paleta[idx * 3 + 2]) / 3)
                        : idx == 0 ? (byte)0 : (byte)255;
                }
                else if (tipoCor == 0) cinza[y * largura + x] = linhas[linha + x];
                else
                {
                    int off = linha + x * bpp;
                    cinza[y * largura + x] = (byte)((linhas[off] + linhas[off + 1] + linhas[off + 2]) / 3);
                }
            }
        }
        var leitor = new BarcodeReaderGeneric { Options = { PossibleFormats = [BarcodeFormat.QR_CODE], PureBarcode = true } };
        return leitor.Decode(cinza, largura, altura, RGBLuminanceSource.BitmapFormat.Gray8)?.Text;

        static byte Paeth(byte a, byte b, byte c)
        {
            int p = a + b - c;
            int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }
    }

    internal static bool EhSelo(string? nome) => nome is "QR de autenticidade" or "Brasão lateral";

    // Na antiga faixa a imagem incluía espaço em branco assimétrico. O centro das letras
    // visíveis fica a 10,48 mm da borda direita. Em DOCX antigos o brasão girado usava outro eixo.
    // Para os modelos com QR, acompanhar a posição definida no próprio Word.
    static (double Recuo, double Topo) Posicao(LayoutDespacho? modelo)
    {
        var selo = modelo?.Imagens.SingleOrDefault(i => i.SeloLateral);
        var eixo = selo is null or { RotacaoGraus: 270 } ? 10.48 * Mm
            : modelo!.LarguraPt - (selo.XPt + selo.LarguraPt / 2);
        var topo = selo is null ? 196.35 * Mm : selo.YPt + (selo.AlturaPt - Lado) / 2;
        if (eixo < Lado / 2 || topo < 0 || modelo != null &&
            (eixo + Lado / 2 > modelo.MargemDireitaPt || topo < modelo.FimDoCabecalhoPt ||
                topo + Lado > modelo.AlturaPt - modelo.MargemBaixoPt ||
                modelo.Inscricoes.Any(i => i.XPt + i.LarguraPt > modelo.LarguraPt - eixo - Lado / 2 &&
                    i.XPt < modelo.LarguraPt - eixo + Lado / 2 && i.YPt + i.AlturaPt > topo && i.YPt < topo + Lado) ||
                modelo.Imagens.Any(i => !i.SeloLateral && i.XPt + i.LarguraPt > modelo.LarguraPt - eixo - Lado / 2 &&
                    i.XPt < modelo.LarguraPt - eixo + Lado / 2 && i.YPt + i.AlturaPt > topo && i.YPt < topo + Lado)))
            throw new InvalidDataException("A margem do modelo não tem espaço livre para o QR lateral.");
        return (eixo + Lado / 2, topo);
    }

    internal static bool UrlValida(string url)
    {
        const string prefixo = AutenticidadeProjeto.Base + "D-";
        return url.StartsWith(prefixo, StringComparison.Ordinal) && url.Length == prefixo.Length + 32 &&
            url[prefixo.Length..].All(char.IsAsciiHexDigitUpper);
    }

    internal static byte[] Aplicar(byte[] pdf, string urlQr, CancellationToken ct = default, LayoutDespacho? modelo = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!UrlValida(urlQr))
            throw new InvalidDataException("A URL de consulta do despacho é inválida.");

        using var entrada = new MemoryStream(pdf, writable: false);
        using var doc = PdfReader.Open(entrada, PdfDocumentOpenMode.Modify);
        if (doc.Internals.Catalog.Elements.ContainsKey("/Perms") ||
            doc.Internals.Catalog.Elements.GetDictionary("/AcroForm")?.Elements.GetInteger("/SigFlags") > 0 ||
            doc.Internals.GetAllObjects().OfType<PdfDictionary>().Any(d => d.Elements.GetName("/Type") == "/Sig" ||
                d.Elements.GetName("/FT") == "/Sig" && d.Elements.ContainsKey("/V")))
            throw new InvalidDataException("Não é possível inserir o QR em um despacho já assinado.");
        if (doc.Info.Elements.ContainsKey(Campo))
            throw new InvalidDataException("O PDF do despacho já contém um QR de emissão.");

        doc.Info.Elements.SetString(Campo, urlQr);
        using var png = new MemoryStream(CarimboAprovado.GerarQr(urlQr), writable: false);
        using var qr = XImage.FromStream(png);
        qr.Interpolate = false;
        var (recuo, topo) = Posicao(modelo);
        for (var i = 0; i < doc.PageCount; i++)
        {
            ct.ThrowIfCancellationRequested();
            var folha = doc.Pages[i];
            var media = folha.MediaBox;
            var crop = folha.Elements.ContainsKey("/CropBox") ? folha.CropBox : media;
            var esquerda = media.X2 - recuo;
            var baseY = media.Y2 - topo - Lado;
            // Só a faixa lateral do modelo foi reservada. Não mova o selo para o corpo em
            // páginas cortadas, giradas ou redimensionadas pelo conversor.
            if (folha.Rotate % 360 != 0 || media.X1 != 0 || media.Y1 != 0 ||
                folha.Elements.ContainsKey("/UserUnit") && folha.Elements.GetReal("/UserUnit") != 1 ||
                !double.IsFinite(esquerda + baseY) ||
                esquerda < Math.Max(media.X1, crop.X1) || esquerda + Lado > Math.Min(media.X2, crop.X2) ||
                baseY < Math.Max(media.Y1, crop.Y1) || baseY + Lado > Math.Min(media.Y2, crop.Y2) ||
                modelo != null && (Math.Abs(media.Width - modelo.LarguraPt) > 2 || Math.Abs(media.Height - modelo.AlturaPt) > 2))
                throw new InvalidDataException($"Não foi possível confirmar a área visível do QR na folha {i + 1}. Confira o tamanho, a rotação e o recorte da página.");
            using var desenho = XGraphics.FromPdfPage(folha, XGraphicsPdfPageOptions.Append);
            desenho.DrawImage(qr, esquerda, topo, Lado, Lado);
        }
        using var saida = new MemoryStream();
        doc.Save(saida);
        return saida.ToArray();
    }
}
