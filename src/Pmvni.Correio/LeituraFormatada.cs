using AngleSharp.Html.Parser;
using System.Net;
using System.Net.Sockets;

namespace Pmvni.Correio;

public sealed record FonteImagem(AnexoRemoto? Incorporada = null, Uri? Remota = null);
public sealed record LeituraFormatada(string Html, IReadOnlyList<FonteImagem> Fontes, int Bloqueadas)
{
    public bool PodeAutorizarExternas { get; private init; }
    internal static bool TipoPermitido(string tipo) => tipo is "image/jpeg" or "image/png" or "image/gif" or "image/webp";

    public static LeituraFormatada Preparar(string conteudo, IReadOnlyList<AnexoRemoto> anexos, bool externas, string? texto = null)
    {
        var seguro = HtmlSeguro.Limpar(conteudo, imagensExternas: true);
        using var doc = new HtmlParser().ParseDocument(seguro);
        // A limpeza remove as dimensões do remetente. Restaure apenas as do cartão
        // identificado pelo mesmo texto alternativo e CID usados na conversa.
        var cartao = texto == null ? null : PartesDoTexto.Separar(texto).ImagemDaAssinatura(conteudo, anexos.ToArray());
        const int limiteFontes = 24;
        int bloqueadas = 0;
        bool podeAutorizar = false;
        var fontes = new List<FonteImagem>();
        // O resumo é plano. Se duas seções usam o mesmo Content-ID, não há como
        // distinguir a parte correta para o HTML pela ordem em que vieram.
        var porCid = new Dictionary<string, AnexoRemoto?>(StringComparer.Ordinal);
        foreach (var anexo in anexos)
            if (anexo.Cid is { Length: > 0 } id && !porCid.TryAdd(id, anexo)) porCid[id] = null;
        foreach (var img in doc.QuerySelectorAll("img"))
        {
            string origem = img.GetAttribute("src") ?? "";
            FonteImagem? recurso = null;
            if (fontes.Count < limiteFontes && origem.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
            {
                var cid = Uri.UnescapeDataString(origem[4..]).Trim('<', '>');
                if (porCid.GetValueOrDefault(cid) is { Bytes: > 0 and <= 8 * 1024 * 1024 } parte &&
                    TipoPermitido(parte.Tipo)) recurso = new(parte);
            }
            else if (fontes.Count < limiteFontes && Uri.TryCreate(origem, UriKind.Absolute, out var url) && UrlValida(url))
            {
                if (externas) recurso = new(Remota: url);
                else podeAutorizar = true;
            }
            if (recurso == null)
            {
                bloqueadas++;
                img.RemoveAttribute("src");
                img.SetAttribute("alt", img.GetAttribute("alt") ?? "[Imagem bloqueada]");
                continue;
            }
            img.SetAttribute("src", "imagem/" + fontes.Count);
            if (cartao != null && recurso.Incorporada == cartao)
                img.SetAttribute("style", $"height:{Composicao.CartaoInstitucional.AlturaCartao}px;width:auto;max-width:100%;object-fit:contain;object-position:left");
            fontes.Add(recurso);
        }
        return new("<!doctype html><html lang=\"pt-BR\"><meta charset=\"utf-8\"><meta name=\"referrer\" content=\"no-referrer\">" +
            "<style>body{font:15px/1.55 'Segoe UI',sans-serif;overflow-wrap:anywhere;margin:20px;color:#17221f;background:#fff}" +
            "img,table{max-width:100%}table{border-collapse:collapse}td,th{border:1px solid #bbb;padding:5px}pre{white-space:pre-wrap}" +
            "blockquote{border-left:3px solid #68897c;margin-left:8px;padding-left:14px}a{color:#126340}</style><body>" +
            (doc.Body?.InnerHtml ?? "") + "</body></html>", fontes, bloqueadas) { PodeAutorizarExternas = podeAutorizar };
    }

    internal static bool UrlValida(Uri url) => url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo == "" &&
        url.HostNameType == UriHostNameType.Dns && url.Host.Contains('.') && !url.IsLoopback &&
        !url.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);

    internal static bool Publico(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return false;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return (b[0] & 0xE0) == 0x20 && !(b[0] == 0x20 && b[1] == 2);
        return b[0] is not (0 or 10 or 127) && b[0] < 224 &&
            !(b[0] == 100 && b[1] is >= 64 and <= 127) &&
            !(b[0] == 169 && b[1] == 254) && !(b[0] == 172 && b[1] is >= 16 and <= 31) &&
            !(b[0] == 192 && b[1] is 0 or 168) && !(b[0] == 198 && b[1] is 18 or 19);
    }

    static readonly HttpClient imagens = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false, MaxConnectionsPerServer = 2,
        PooledConnectionLifetime = TimeSpan.FromMinutes(1), ConnectTimeout = TimeSpan.FromSeconds(8),
        ConnectCallback = async (contexto, ct) =>
        {
            var ips = await Dns.GetHostAddressesAsync(contexto.DnsEndPoint.Host, ct);
            if (ips.Length == 0 || ips.Any(ip => !Publico(ip))) throw new IOException("Endereço indisponível.");
            var conexao = new Socket(SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await conexao.ConnectAsync(ips, contexto.DnsEndPoint.Port, ct);
                return new NetworkStream(conexao, ownsSocket: true);
            }
            catch { conexao.Dispose(); throw; }
        }
    }) { Timeout = TimeSpan.FromSeconds(15) };

    public static async Task<string> BaixarImagemAsync(Uri url, Stream destino, CancellationToken ct)
    {
        if (!UrlValida(url)) throw new InvalidDataException();
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        prazo.CancelAfter(TimeSpan.FromSeconds(20));
        using var resposta = await imagens.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, prazo.Token).ConfigureAwait(false);
        var tipo = resposta.Content.Headers.ContentType?.MediaType;
        const int max = 5 * 1024 * 1024;
        if (resposta.StatusCode != HttpStatusCode.OK || tipo == null || !TipoPermitido(tipo) ||
            resposta.Content.Headers.ContentLength > max) throw new InvalidDataException();
        await using var leitura = await resposta.Content.ReadAsStreamAsync(prazo.Token).ConfigureAwait(false);
        byte[] buf = new byte[65536];
        int total = 0, n;
        while ((n = await leitura.ReadAsync(buf, prazo.Token).ConfigureAwait(false)) > 0)
        {
            total += n;
            if (total > max) throw new InvalidDataException();
            await destino.WriteAsync(buf.AsMemory(0, n), prazo.Token).ConfigureAwait(false);
        }
        return tipo;
    }
}
