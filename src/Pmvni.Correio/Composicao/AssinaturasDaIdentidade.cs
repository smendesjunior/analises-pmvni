using System.Buffers.Binary;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using MimeKit;

namespace Pmvni.Correio.Composicao;

/// <summary>Somente imagens estáticas incluídas na assinatura local são transferidas para o MIME.
/// Nunca consulta arquivo, URL, CID de terceiros ou credencial a partir do HTML.</summary>
internal static partial class AssinaturasDaIdentidade
{
    const int Maximo = 2 * 1024 * 1024;
    internal sealed record Imagem(string Cid, string Tipo, byte[] Dados)
    {
        internal MimePart CriarParte() => new(ContentType.Parse(Tipo))
        {
            ContentId = Cid,
            ContentDisposition = new ContentDisposition(ContentDisposition.Inline),
            ContentTransferEncoding = ContentEncoding.Base64,
            FileName = "assinatura." + (Tipo == "image/jpeg" ? "jpg" : Tipo[6..]),
            Content = new MimeContent(new MemoryStream(Dados, writable: false))
        };
    }

    internal static bool Html(Identidade identidade) =>
        identidade.AssinaturaHtml ?? Marcacao().IsMatch(identidade.Assinatura);

    // Aplicado antes de guardar os dados no cofre. A versão local mantém a imagem validada
    // para reabrir a identidade mesmo que o arquivo original se torne indisponível.
    internal static string PrepararHtml(string html) => Converter(html, armazenar: true).Html;

    internal static (string Html, Imagem[] Imagens) ParaMensagem(string html) => Converter(html, armazenar: false);

    static (string Html, Imagem[] Imagens) Converter(string html, bool armazenar)
    {
        if (html.Length > 8 * 1024 * 1024) throw Invalida();
        if (!html.Contains("<img", StringComparison.OrdinalIgnoreCase)) return (HtmlSeguro.Limpar(html), []);
        using var doc = new HtmlParser().ParseDocument(html);
        var imagens = new List<Imagem>();
        int total = 0;
        foreach (var img in doc.QuerySelectorAll("img"))
        {
            string src = img.GetAttribute("src")?.Trim() ?? "";
            if (!src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                img.Replace(doc.CreateTextNode(img.GetAttribute("alt") ?? "[Imagem bloqueada]"));
                continue;
            }
            int separador = src.IndexOf(',');
            if (separador is < 6 or > 48 || src.Length > Maximo * 3 / 2 || imagens.Count >= 8) throw Invalida();
            var tipo = src[5..separador].ToLowerInvariant() switch
            {
                "image/png;base64" => "image/png",
                "image/jpeg;base64" or "image/jpg;base64" => "image/jpeg",
                "image/gif;base64" => "image/gif",
                _ => throw Invalida()
            };
            byte[] bytes;
            try { bytes = Convert.FromBase64String(src[(separador + 1)..]); }
            catch (FormatException) { throw Invalida(); }
            total += bytes.Length;
            if (bytes.Length is < 10 or > Maximo || total > 2 * Maximo || !Valida(tipo, bytes)) throw Invalida();
            var imagem = new Imagem(ArquivoDaMensagem.NovoCid(), tipo, bytes);
            imagens.Add(imagem);
            img.SetAttribute("src", "cid:" + imagem.Cid);
        }
        var corpo = HtmlSeguro.Limpar(doc.Body?.InnerHtml ?? "");
        var usadas = imagens.Where(i => corpo.Contains("src=\"cid:" + i.Cid + "\"", StringComparison.Ordinal)).ToArray();
        if (!armazenar) return (corpo, usadas);
        foreach (var i in usadas)
            corpo = corpo.Replace("src=\"cid:" + i.Cid + "\"",
                $"src=\"data:{i.Tipo};base64,{Convert.ToBase64String(i.Dados)}\"", StringComparison.Ordinal);
        return (corpo, []);
    }

    static bool Valida(string tipo, ReadOnlySpan<byte> dados) => tipo switch
    {
        "image/png" => dados.Length >= 33 && dados[..8].SequenceEqual((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10]) &&
            dados[12..16].SequenceEqual("IHDR"u8) &&
            BinaryPrimitives.ReadUInt32BigEndian(dados[16..]) is > 0 and <= 4096 &&
            BinaryPrimitives.ReadUInt32BigEndian(dados[20..]) is > 0 and <= 4096,
        "image/gif" => (dados.StartsWith("GIF87a"u8) || dados.StartsWith("GIF89a"u8)) &&
            BinaryPrimitives.ReadUInt16LittleEndian(dados[6..]) is > 0 and <= 4096 &&
            BinaryPrimitives.ReadUInt16LittleEndian(dados[8..]) is > 0 and <= 4096,
        "image/jpeg" => Jpeg(dados),
        _ => false
    };

    static bool Jpeg(ReadOnlySpan<byte> dados)
    {
        if (dados[0] != 0xff || dados[1] != 0xd8) return false;
        for (int pos = 2; pos + 9 < dados.Length;)
        {
            if (dados[pos++] != 0xff) return false;
            while (pos < dados.Length && dados[pos] == 0xff) pos++;
            if (pos + 8 >= dados.Length) return false;
            byte marcador = dados[pos++];
            int tamanho = BinaryPrimitives.ReadUInt16BigEndian(dados[pos..]);
            if (tamanho < 2 || pos + tamanho > dados.Length) return false;
            if (marcador is 0xc0 or 0xc1 or 0xc2 or 0xc3)
                return tamanho >= 8 && BinaryPrimitives.ReadUInt16BigEndian(dados[(pos + 3)..]) is > 0 and <= 4096 &&
                    BinaryPrimitives.ReadUInt16BigEndian(dados[(pos + 5)..]) is > 0 and <= 4096;
            pos += tamanho;
        }
        return false;
    }

    static InvalidDataException Invalida() =>
        new("Confira as imagens da assinatura. Use até oito PNG, JPEG ou GIF de 4096 × 4096 pixels, 2 MiB cada e 4 MiB no total.");

    [GeneratedRegex(@"<\s*(?:html|body|div|p|br|b|i|em|strong|table|img|span|ul|font|a|hr|style|script)(?=[\s/>])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Marcacao();
}
