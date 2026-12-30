using System.IO.Compression;
using System.Xml.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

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
        if (zip.GetEntry(Cabecalho) is not { } entrada) return docx;
        using var fluxo = entrada.Open();
        var xml = XDocument.Load(fluxo, LoadOptions.PreserveWhitespace);
        var desenho = xml.Descendants(PreenchimentoDocx.W + "drawing").SingleOrDefault(d =>
            EhSelo((string?)d.Element(Wp + "anchor")?.Element(Wp + "docPr")?.Attribute("name")));
        if (desenho is null)
        {
            if (zip.GetEntry(Imagem) != null) throw new InvalidDataException("A posição do QR lateral não foi encontrada no modelo.");
            return docx;
        }
        desenho.Remove();
        return PreenchimentoDocx.GravarPartes(docx, new Dictionary<string, string>
        {
            [Cabecalho] = xml.Root!.ToString(SaveOptions.DisableFormatting)
        });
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
        foreach (PdfPage folha in doc.Pages)
        {
            ct.ThrowIfCancellationRequested();
            using var desenho = XGraphics.FromPdfPage(folha, XGraphicsPdfPageOptions.Append);
            desenho.DrawImage(qr, folha.Width.Point - recuo, topo, Lado, Lado);
        }
        using var saida = new MemoryStream();
        doc.Save(saida);
        return saida.ToArray();
    }
}
