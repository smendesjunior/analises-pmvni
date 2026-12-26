using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Pmvni.Correio.Instantaneas;

/// <summary>Uma conexão de texto por vez, sempre iniciada explicitamente. Não há fila offline nem
/// repetição automática de mensagens cujo recebimento pelo servidor não foi confirmado.</summary>
internal abstract class SessaoInstantanea : IAsyncDisposable
{
    protected readonly PerfilConversa Perfil;
    readonly TcpClient cliente = new();
    readonly SemaphoreSlim escrita = new(1, 1);
    readonly CancellationTokenSource vida = new();
    readonly CancellationTokenRegistration fechar;
    readonly byte[]? certificadoTeste;
    int encerrada, lendo;
    protected Stream Rede { get; private set; } = Stream.Null;
    protected static readonly UTF8Encoding Utf8 = new(false, true);

    protected SessaoInstantanea(PerfilConversa perfil, CancellationToken ct, byte[]? certificadoTeste)
    {
        Perfil = perfil;
        this.certificadoTeste = certificadoTeste;
        fechar = ct.Register(Interromper);
    }

    internal static Task<SessaoInstantanea> ConectarAsync(PerfilConversa perfil, string senha, CancellationToken ct) =>
        IniciarAsync(perfil, senha, null, ct);

    internal static Task<SessaoInstantanea> LaboratorioAsync(PerfilConversa perfil, string senha, string sha256,
        CancellationToken ct)
    {
        if (perfil.Servidor.Host != "127.0.0.1" || sha256.Length != 64 ||
            perfil.Protocolo == ProtocoloConversa.Xmpp && !perfil.Servidor.Usuario.EndsWith(".invalid", StringComparison.Ordinal))
            throw new ArgumentException("A conexão de teste exige um servidor local e uma identidade fictícia.");
        return IniciarAsync(perfil, senha, Convert.FromHexString(sha256), ct);
    }

    static async Task<SessaoInstantanea> IniciarAsync(PerfilConversa perfil, string senha, byte[]? certificado,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        perfil.Validar();
        if (senha.Length > 4096 || senha.Contains('\0') || perfil.Protocolo == ProtocoloConversa.Xmpp && senha.Length == 0)
            throw new ArgumentException("Confira a senha da conversa.");
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        prazo.CancelAfter(TimeSpan.FromSeconds(30));
        SessaoInstantanea sessao = perfil.Protocolo == ProtocoloConversa.Irc
            ? new SessaoIrc(perfil, ct, certificado) : new SessaoXmpp(perfil, ct, certificado);
        try
        {
            await sessao.cliente.ConnectAsync(perfil.Servidor.Host, perfil.Servidor.Porta, prazo.Token)
                .ConfigureAwait(false);
            sessao.Rede = sessao.cliente.GetStream();
            if (perfil.Servidor.Tls == Tls.Direto)
                await sessao.ProtegerAsync(prazo.Token).ConfigureAwait(false);
            await sessao.AutenticarAsync(senha, prazo.Token).ConfigureAwait(false);
            return sessao;
        }
        catch (Exception e)
        {
            await sessao.DisposeAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (prazo.IsCancellationRequested) throw new TimeoutException("A conexão não respondeu a tempo.", e);
            throw;
        }
    }

    protected async Task ProtegerAsync(CancellationToken ct)
    {
        if (Rede is SslStream) throw new InvalidOperationException();
        var tls = new SslStream(Rede, false);
        var opcoes = new SslClientAuthenticationOptions
        {
            TargetHost = Perfil.Protocolo == ProtocoloConversa.Xmpp
                ? Perfil.Servidor.Usuario.Split('@')[1] : Perfil.Servidor.Host,
            CertificateRevocationCheckMode = X509RevocationMode.Online
        };
        if (certificadoTeste != null)
        {
            opcoes.CertificateRevocationCheckMode = X509RevocationMode.NoCheck;
            opcoes.RemoteCertificateValidationCallback = (_, cert, _, _) => cert != null &&
                CryptographicOperations.FixedTimeEquals(cert.GetCertHash(HashAlgorithmName.SHA256), certificadoTeste);
        }
        Rede = tls;
        await tls.AuthenticateAsClientAsync(opcoes, ct).ConfigureAwait(false);
        if (!tls.IsAuthenticated || !tls.IsEncrypted) throw new IOException("A sessão não foi protegida por TLS.");
    }

    protected async Task EscreverAsync(string dados, CancellationToken ct)
    {
        var bytes = Utf8.GetBytes(dados);
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct, vida.Token);
        prazo.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            await escrita.WaitAsync(prazo.Token).ConfigureAwait(false);
            try
            {
                await Rede.WriteAsync(bytes, prazo.Token).ConfigureAwait(false);
                await Rede.FlushAsync(prazo.Token).ConfigureAwait(false);
            }
            catch
            {
                // Um comando pode estar incompleto. Não reutilizar o fluxo nem repetir um envio.
                Interromper();
                throw;
            }
            finally { escrita.Release(); }
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal async IAsyncEnumerable<LinhaConversa> ReceberAsync([EnumeratorCancellation] CancellationToken ct)
    {
        if (Interlocked.Exchange(ref lendo, 1) != 0) throw new InvalidOperationException("A sessão já está em leitura.");
        using var parar = CancellationTokenSource.CreateLinkedTokenSource(ct, vida.Token);
        try
        {
            while (!parar.IsCancellationRequested)
            {
                var linha = await LerAsync(parar.Token).ConfigureAwait(false);
                if (linha != null) yield return linha;
            }
        }
        finally { Interromper(); }
    }

    internal async Task<LinhaConversa> EnviarAsync(string destino, string texto, bool sala, CancellationToken ct)
    {
        Perfil.ValidarDestino(destino, sala);
        if (string.IsNullOrWhiteSpace(texto) || texto.Length > 4096 || texto.Any(char.IsControl))
            throw new ArgumentException("Envie uma única linha de texto com até 4.096 caracteres.");
        await MensagemAsync(destino, texto, sala, ct).ConfigureAwait(false);
        return new(TipoLinha.Enviada, destino, "Você", texto, sala);
    }

    internal Task SalaAsync(string sala, bool entrar, CancellationToken ct)
    {
        Perfil.ValidarDestino(sala, true);
        return ParticiparAsync(sala, entrar, ct);
    }

    protected abstract Task AutenticarAsync(string senha, CancellationToken ct);
    protected abstract Task<LinhaConversa?> LerAsync(CancellationToken ct);
    protected abstract Task MensagemAsync(string destino, string texto, bool sala, CancellationToken ct);
    protected abstract Task ParticiparAsync(string sala, bool entrar, CancellationToken ct);
    protected virtual void Liberar() { }

    void Interromper()
    {
        if (Interlocked.Exchange(ref encerrada, 1) != 0) return;
        vida.Cancel();
        cliente.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        Interromper();
        await fechar.DisposeAsync().ConfigureAwait(false);
        await Rede.DisposeAsync().ConfigureAwait(false);
        Liberar();
        vida.Dispose();
    }
}
