using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Pmvni.Correio.Transporte;

/// <summary>Retorno temporário da autorização no navegador. A porta é exclusiva desta
/// tentativa no próprio computador. Nenhum dado da consulta volta para o navegador.</summary>
internal sealed class RetornoGoogle : IDisposable
{
    readonly TcpListener ouvinte = new(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
    readonly string destino;
    internal string Endereco { get; }

    internal RetornoGoogle()
    {
        ouvinte.Start(8);
        destino = ouvinte.LocalEndpoint.ToString()!;
        Endereco = $"http://{destino}/";
    }

    public void Dispose() => ouvinte.Dispose();

    internal async Task<string> ReceberAsync(string estado, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(estado);
        while (true)
        {
            using var cliente = await ouvinte.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
            prazo.CancelAfter(TimeSpan.FromSeconds(3));
            var fluxo = cliente.GetStream();
            string? codigo = null;
            try
            {
                var pedido = await LerCabecalhoAsync(fluxo, prazo.Token).ConfigureAwait(false);
                codigo = Interpretar(pedido, estado);
                var resposta = Resposta(codigo);
                await fluxo.WriteAsync(resposta, prazo.Token).ConfigureAwait(false);
            }
            // O navegador pode abrir uma conexão antecipada, fechá-la sem ler a resposta
            // ou pedir um favicon. A tentativa só termina se o retorno for reconhecido.
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException) { }
            ct.ThrowIfCancellationRequested();
            if (codigo == null) continue;
            if (codigo.Length == 0) throw new UnauthorizedAccessException("O acesso ao Google não foi autorizado.");
            return codigo;
        }
    }

    static async Task<string> LerCabecalhoAsync(NetworkStream fluxo, CancellationToken ct)
    {
        var dados = new byte[16 * 1024];
        int lidos = 0;
        while (lidos < dados.Length)
        {
            var n = await fluxo.ReadAsync(dados.AsMemory(lidos), ct).ConfigureAwait(false);
            if (n == 0) break;
            int inicio = Math.Max(0, lidos - 3);
            lidos += n;
            int fim = dados.AsSpan(inicio, lidos - inicio).IndexOf("\r\n\r\n"u8);
            if (fim >= 0) return Encoding.ASCII.GetString(dados, 0, inicio + fim);
        }
        return "";
    }

    // null indica um pedido estranho à sessão. Uma cadeia vazia indica recusa do titular.
    string? Interpretar(string pedido, string estado)
    {
        string[] linhas = pedido.Split("\r\n");
        if (linhas.Length is < 2 or > 100 ||
            linhas[0].Split(' ') is not ["GET", var alvo, "HTTP/1.1"] ||
            !alvo.StartsWith("/?", StringComparison.Ordinal) || alvo.Length > 8192 ||
            alvo.Contains('#') || alvo.Any(char.IsControl)) return null;

        bool host = false;
        foreach (var linha in linhas.Skip(1))
        {
            int separador = linha.IndexOf(':');
            if (separador <= 0 || linha[..separador].Any(char.IsWhiteSpace)) return null;
            if (!linha[..separador].Equals("Host", StringComparison.OrdinalIgnoreCase)) continue;
            if (host || linha[(separador + 1)..].Trim() != destino) return null;
            host = true;
        }
        if (!host) return null;
        var campos = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var par in alvo[2..].Split('&'))
        {
            int i = par.IndexOf('=');
            if (i <= 0 || !campos.TryAdd(WebUtility.UrlDecode(par[..i]), WebUtility.UrlDecode(par[(i + 1)..])))
                return null;
        }
        if (campos.GetValueOrDefault("state") != estado) return null;
        var codigo = campos.GetValueOrDefault("code");
        if (campos.TryGetValue("error", out var erro)) return codigo == null && !string.IsNullOrWhiteSpace(erro) ? "" : null;
        return codigo is { Length: > 0 and <= 4096 } && !codigo.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
            ? codigo : null;
    }

    static byte[] Resposta(string? codigo)
    {
        var texto = codigo switch
        {
            null => "Esta solicitação não corresponde ao acesso em andamento.",
            "" => "Acesso não autorizado. Feche esta guia e volte ao Editor.",
            _ => "Autorização recebida. Feche esta guia e volte ao Editor para conferir a conexão."
        };
        var status = codigo == null ? "400 Bad Request" : "200 OK";
        return Encoding.UTF8.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/plain; charset=utf-8\r\n" +
            "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\n" +
            "Content-Security-Policy: default-src 'none'; frame-ancestors 'none'\r\nConnection: close\r\n" +
            $"Content-Length: {Encoding.UTF8.GetByteCount(texto)}\r\n\r\n{texto}");
    }
}
