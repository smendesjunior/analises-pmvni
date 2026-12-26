using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Pmvni.Correio.Agenda;

namespace Pmvni.Correio.Testes.Agenda;

/// <summary>
/// Exercita TLS e HTTP reais com respostas WebDAV controladas. O segundo cliente ignora o
/// estado em memória do Editor e lê, do outro lado da conexão, os bytes e a revisão gravados.
/// </summary>
public class DavTlsTestes
{
    const string Senha = "senha-de-teste";
    static readonly string Credencial = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("leitor:" + Senha));

    [Theory]
    [InlineData(TipoProvedor.CardDav)]
    [InlineData(TipoProvedor.CalDav)]
    public async Task GravaReleEmOutroClienteRejeitaRevisaoAntigaEConfirmaExclusao(TipoProvedor tipo)
    {
        using var tempo = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = tempo.Token;
        using var chave = RSA.Create(2048);
        var emissao = new CertificateRequest("CN=localhost", chave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        emissao.CertificateExtensions.Add(san.Build());
        using var temporario = emissao.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddHours(1));
        using var certificado = X509CertificateLoader.LoadPkcs12(temporario.Export(X509ContentType.Pkcs12), null);
        using var servidor = new TcpListener(IPAddress.Loopback, 0);
        servidor.Start();
        int porta = ((IPEndPoint)servidor.LocalEndpoint).Port;
        string raiz = $"https://127.0.0.1:{porta}/dados/";
        // O certificado efêmero deve corresponder exatamente a esta sessão de loopback.
        HttpClientHandler Transporte() => new()
        {
            UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
            ServerCertificateCustomValidationCallback = (pedido, recebido, _, _) =>
                pedido.RequestUri?.AbsoluteUri.StartsWith(raiz, StringComparison.Ordinal) == true &&
                recebido != null && recebido.RawData.AsSpan().SequenceEqual(certificado.RawData)
        };
        bool cartao = tipo == TipoProvedor.CardDav;
        var provedor = new ProvedorCorreio("disp", tipo, "Laboratório", raiz, "leitor", "a", true);
        var dados = new Preferencias
        {
            Contas = [new("a", "a@exemplo.invalid", new("imap.invalid", 993, "a"), new("smtp.invalid", 465, "a"))],
            Provedores = [provedor]
        };
        string original = cartao
            ? "BEGIN:VCARD\r\nVERSION:4.0\r\nUID:123\r\nFN:Revisão A\r\nEMAIL:p@exemplo.invalid\r\nEND:VCARD\r\n"
            : "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nBEGIN:VEVENT\r\nUID:123\r\nSUMMARY:Revisão A\r\nDTSTART:20261208T120000Z\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        string alterado = original.Replace("Revisão A", "Revisão B");
        using var cliente = new ClienteAgendaDav(provedor, Senha, Transporte());
        using var segunda = new HttpClient(Transporte());
        segunda.DefaultRequestHeaders.Add("Authorization", Credencial);
        var atendente = AtenderAsync(servidor, certificado, cartao, ct);
        try
        {
            var a = await cliente.SalvarAsync("123", original, null, ct);
            Assert.Equal("\"1\"", a.ETag);
            string url = raiz + a.Recurso;
            Assert.Equal(original, await segunda.GetStringAsync(url, ct));
            var b = await cliente.SalvarAsync("123", alterado, a, ct);
            Assert.Equal("\"2\"", b.ETag);
            var leitura = await cliente.LerAsync(dados, null, ct);
            var atualizado = leitura.Aplicar(dados);
            Assert.Equal("Revisão B", cartao ? Assert.Single(atualizado.Pessoas).Nome : Assert.Single(atualizado.Agenda).Titulo);
            await Assert.ThrowsAsync<InvalidOperationException>(() => cliente.ExcluirAsync(a, ct));
            Assert.Equal(alterado, await segunda.GetStringAsync(url, ct));
            await cliente.ExcluirAsync(b, ct);
            using var resposta = await segunda.GetAsync(url, ct);
            Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
            await atendente;
        }
        finally
        {
            await tempo.CancelAsync();
            try { await atendente; } catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        }
    }

    static async Task AtenderAsync(TcpListener listener, X509Certificate2 certificado, bool cartao, CancellationToken ct)
    {
        string? registro = null, rota = null;
        string tipo = cartao ? "text/vcard" : "text/calendar";
        int revisao = 0;
        for (int i = 0; i < 9; i++)
        {
            using var cliente = await listener.AcceptTcpClientAsync(ct);
            using var tls = new SslStream(cliente.GetStream());
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificado }, ct);
            // A decodificação de um byte por caractere conserva o Content-Length em octetos.
            using var leitor = new StreamReader(tls, Encoding.Latin1, false, 4096, leaveOpen: true);
            var comando = (await leitor.ReadLineAsync(ct))!.Split(' ');
            var cabecalho = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            while (await leitor.ReadLineAsync(ct) is { Length: > 0 } linha)
            {
                var partes = linha.Split(':', 2);
                cabecalho.Add(partes[0], partes[1].Trim());
            }
            Assert.Equal(Credencial, cabecalho["Authorization"]);
            int tamanho = int.Parse(cabecalho.GetValueOrDefault("Content-Length", "0"));
            Assert.InRange(tamanho, 0, 16384);
            var bruto = new char[tamanho];
            if (tamanho > 0) Assert.Equal(tamanho, await leitor.ReadBlockAsync(bruto, ct));
            string conteudo = Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(bruto));
            string caminho = comando[1];
            if (comando[0] != "PROPFIND")
            {
                rota ??= caminho;
                Assert.Equal(rota, caminho);
                Assert.StartsWith("/dados/", caminho);
                Assert.EndsWith(cartao ? ".vcf" : ".ics", caminho);
            }
            string versao = $"\"{revisao}\"";
            string status, corpo = "", campos = "";
            switch (comando[0])
            {
                case "PUT":
                    Assert.StartsWith(tipo, cabecalho["Content-Type"]);
                    if (registro == null) Assert.Equal("*", cabecalho["If-None-Match"]);
                    else Assert.Equal(versao, cabecalho["If-Match"]);
                    status = registro == null ? "201 Created" : "204 No Content";
                    registro = conteudo;
                    campos = $"ETag: \"{++revisao}\"\r\n";
                    break;
                case "PROPFIND":
                    Assert.Equal("/dados/", caminho);
                    Assert.Equal("1", cabecalho["Depth"]);
                    Assert.Contains("getetag", conteudo);
                    status = "207 Multi-Status";
                    campos = "Content-Type: application/xml; charset=utf-8\r\n";
                    corpo = "<d:multistatus xmlns:d='DAV:'><d:response><d:href>/dados/</d:href></d:response>" +
                        $"<d:response><d:href>{rota}</d:href><d:propstat><d:prop><d:getetag>{versao}</d:getetag></d:prop>" +
                        "<d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response></d:multistatus>";
                    break;
                case "GET":
                    status = registro == null ? "404 Not Found" : "200 OK";
                    if (cabecalho.TryGetValue("If-Match", out string? etag)) Assert.Equal(versao, etag);
                    campos = $"Content-Type: {tipo}; charset=utf-8\r\nETag: {versao}\r\n";
                    corpo = registro ?? "";
                    break;
                case "DELETE":
                    if (!cartao) Assert.Equal("F", cabecalho["Schedule-Reply"]);
                    status = cabecalho["If-Match"] == versao ? "204 No Content" : "412 Precondition Failed";
                    if (status.StartsWith("204", StringComparison.Ordinal)) registro = null;
                    break;
                default: throw new InvalidDataException("Método não previsto no ensaio.");
            }
            var retorno = $"HTTP/1.1 {status}\r\n{campos}Connection: close\r\nContent-Length: {Encoding.UTF8.GetByteCount(corpo)}\r\n\r\n{corpo}";
            await tls.WriteAsync(Encoding.UTF8.GetBytes(retorno), ct);
            await tls.FlushAsync(ct);
        }
    }
}
