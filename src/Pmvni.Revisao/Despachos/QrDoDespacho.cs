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
    const double Folga = 3 * Mm;

    // Use o eixo do brasão e a borda superior da inscrição, ambos no sistema de coordenadas
    // do modelo. A caixa de 14 mm já inclui a zona de silêncio do código.
    static (double Recuo, double Topo) Posicao(LayoutDespacho? modelo)
    {
        var brasao = modelo?.Imagens.FirstOrDefault(i => i.RotacaoGraus != 0 && i.XPt > modelo.LarguraPt / 2);
        var faixa = modelo?.Imagens.FirstOrDefault(i => i.RotacaoGraus == 0 && i.XPt > modelo.LarguraPt / 2 &&
            i.AlturaPt > i.LarguraPt * 2);
        // Modelos antigos sem a arte lateral usam as medidas da faixa institucional em A4.
        var eixo = brasao is null ? 12.15 * Mm : modelo!.LarguraPt - (brasao.XPt + brasao.LarguraPt / 2);
        var topo = (faixa?.YPt ?? 96.08 * Mm) - Folga - Lado;
        if (eixo < Lado / 2 || topo < 0 || modelo != null &&
            (eixo + Lado / 2 > modelo.MargemDireitaPt || topo < modelo.FimDoCabecalhoPt))
            throw new InvalidDataException("A margem do modelo não tem espaço livre para o QR acima da inscrição lateral.");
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
