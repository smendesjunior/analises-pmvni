using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Pmvni.Correio.Instantaneas;

namespace Pmvni.Correio.Testes.Instantaneas;

/// <summary>Somente loopback. Nenhum certificado é instalado no computador.</summary>
internal sealed class ServidorInstantaneo : IDisposable
{
    readonly TcpListener ouvinte = new(IPAddress.Loopback, 0);
    readonly X509Certificate2 certificado;
    readonly CancellationTokenSource prazo = new(TimeSpan.FromSeconds(15));
    public CancellationToken Ct => prazo.Token;
    public string Sha256 => certificado.GetCertHashString(HashAlgorithmName.SHA256);

    public ServidorInstantaneo()
    {
        using var chave = RSA.Create(2048);
        var pedido = new CertificateRequest("CN=chat.invalid", chave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("chat.invalid");
        san.AddIpAddress(IPAddress.Loopback);
        pedido.CertificateExtensions.Add(san.Build());
        using var efemero = pedido.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        var pfx = efemero.Export(X509ContentType.Pfx);
        try { certificado = X509CertificateLoader.LoadPkcs12(pfx, null); }
        finally { CryptographicOperations.ZeroMemory(pfx); }
        ouvinte.Start(1);
    }

    public PerfilConversa Perfil(ProtocoloConversa protocolo, Tls tls = Tls.Direto) =>
        new("conexao", "Laboratório", "conta", protocolo, new Servidor("127.0.0.1",
            ((IPEndPoint)ouvinte.LocalEndpoint).Port,
            protocolo == ProtocoloConversa.Irc ? "ana" : "ana@chat.invalid", tls));

    public async Task AtenderAsync(Func<Stream, Task> script)
    {
        using var cliente = await ouvinte.AcceptTcpClientAsync(Ct);
        await using var fluxo = cliente.GetStream();
        await script(fluxo);
    }

    public async Task<SslStream> TlsAsync(Stream entrada)
    {
        var tls = new SslStream(entrada);
        try
        {
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificado }, Ct);
            return tls;
        }
        catch { await tls.DisposeAsync(); throw; }
    }

    public async Task EscreverAsync(Stream saida, string dados)
    {
        await saida.WriteAsync(Encoding.UTF8.GetBytes(dados), Ct);
        await saida.FlushAsync(Ct);
    }

    // Lê um único comando sem adiantar a leitura do ClientHello durante STARTTLS.
    public async Task<string> AteAsync(Stream entrada, string fim = "\r\n")
    {
        var buffer = new byte[16 * 1024];
        var esperado = Encoding.ASCII.GetBytes(fim);
        for (int i = 0; i < buffer.Length; i++)
        {
            await entrada.ReadExactlyAsync(buffer.AsMemory(i, 1), Ct);
            if (buffer.AsSpan(0, i + 1).EndsWith(esperado))
                return Encoding.UTF8.GetString(buffer, 0, i + 1).TrimEnd();
        }
        throw new InvalidDataException("A mensagem não terminou.");
    }

    public void Dispose()
    {
        prazo.Cancel();
        ouvinte.Stop();
        certificado.Dispose();
        prazo.Dispose();
    }
}
