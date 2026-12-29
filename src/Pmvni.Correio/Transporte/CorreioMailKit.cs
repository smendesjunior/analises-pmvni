using System.Net.Sockets;
using System.Security.Cryptography;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Security;

namespace Pmvni.Correio.Transporte;

/// <summary>
/// Uma sessão por conta, com uma fila por conexão IMAP. A conexão SMTP só existe no teste e no envio.
/// O provedor de segredo recebe true para SMTP e false para IMAP. Para OAuth, fornece o token de acesso
/// vigente a cada conexão. Senhas e tokens não são gravados nem incluídos em exceções de protocolo.
/// </summary>
public sealed partial class CorreioMailKit : ICorreioRemoto
{
    readonly Func<bool, CancellationToken, Task<string>> _obterSegredo;
    readonly CancellationTokenSource _vida = new();
    readonly SemaphoreSlim _imap = new(1, 1), _smtp = new(1, 1);
    readonly Lock _ordem = new();
    readonly byte[]? _certificadoDeTeste;
    readonly CorreioMailKit? _principal;
    CorreioMailKit? _consultas;
    ImapClient? _cliente;
    CancellationTokenSource? _sairDoIdle;
    Task? _encerramento;
    int _aguardando;
    bool _qresync;

    public Conta Conta { get; }

    public CorreioMailKit(Conta conta, Func<bool, CancellationToken, Task<string>> obterSegredo)
    {
        ArgumentNullException.ThrowIfNull(conta);
        ArgumentException.ThrowIfNullOrWhiteSpace(conta.Id);
        ArgumentNullException.ThrowIfNull(obterSegredo);
        ContaProvedor.Validar(conta.Imap);
        ContaProvedor.Validar(conta.Smtp);
        Conta = conta;
        _obterSegredo = obterSegredo;
    }

    CorreioMailKit(Conta conta, string senha, byte[] certificado) : this(conta, (_, _) => Task.FromResult(senha)) =>
        _certificadoDeTeste = certificado;

    // Um SEARCH lento não pode prender o corpo, a resposta ou os anexos. Só
    // a conexão principal monitora e altera a conta. As leituras auxiliares
    // compartilham a renovação da credencial e mantêm seu próprio ImapClient.
    CorreioMailKit(CorreioMailKit principal) : this(principal.Conta, principal._obterSegredo)
    {
        _principal = principal;
        _certificadoDeTeste = principal._certificadoDeTeste;
    }

    internal CorreioMailKit Consultas
    {
        get
        {
            lock (_ordem)
            {
                ObjectDisposedException.ThrowIf(_encerramento != null, this);
                return _principal != null ? this : _consultas ??= new CorreioMailKit(this);
            }
        }
    }

    // Laboratório do próprio Editor. A exceção não pode ser ativada pela configuração normal
    // de uma conta e não instala nenhuma raiz de confiança no Windows.
    internal static CorreioMailKit CriarLaboratorio(Conta conta, string senha, string sha256)
    {
        if (conta.Imap.Host != "127.0.0.1" || conta.Smtp.Host != "127.0.0.1" ||
            !Ficticio(conta.Endereco) || !Ficticio(conta.Imap.Usuario) || !Ficticio(conta.Smtp.Usuario) ||
            conta.Identidades.Any(i => !Ficticio(i.Endereco)) || sha256.Length != 64)
            throw new ArgumentException("O laboratório exige loopback, endereços .invalid e certificado identificado.");
        return new CorreioMailKit(conta, senha, Convert.FromHexString(sha256));
    }

    static bool Ficticio(string endereco) => endereco.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);

    async Task AutenticarAsync(IMailService cliente, bool smtp, CancellationToken ct)
    {
        var servidor = smtp ? Conta.Smtp : Conta.Imap;
        cliente.Timeout = 45_000;
        if (_certificadoDeTeste is not null)
            cliente.ServerCertificateValidationCallback = (_, cert, _, _) =>
                cert is not null && CryptographicOperations.FixedTimeEquals(
                    cert.GetCertHash(HashAlgorithmName.SHA256), _certificadoDeTeste);

        var tls = servidor.Tls == Tls.Direto ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        using var inicial = CancellationTokenSource.CreateLinkedTokenSource(ct);
        inicial.CancelAfter(TimeSpan.FromSeconds(45));
        await cliente.ConnectAsync(servidor.Host, servidor.Porta, tls, inicial.Token).ConfigureAwait(false);
        if (!cliente.IsSecure)
            throw new InvalidOperationException("A conexão segura com o servidor não foi estabelecida.");
        var segredo = await _obterSegredo(smtp, inicial.Token).ConfigureAwait(false);
        if (string.IsNullOrEmpty(segredo))
            throw new InvalidOperationException("Autentique a conta para iniciar o correio.");
        if (servidor.Autenticacao == Autenticacao.OAuth2)
        {
            SaslMechanism mecanismo = cliente.AuthenticationMechanisms.Contains("XOAUTH2")
                ? new SaslMechanismOAuth2(servidor.Usuario, segredo)
                : cliente.AuthenticationMechanisms.Contains("OAUTHBEARER")
                    ? new SaslMechanismOAuthBearer(servidor.Usuario, segredo)
                    : throw new InvalidOperationException("O servidor não anunciou suporte a OAuth 2.0.");
            await cliente.AuthenticateAsync(mecanismo, inicial.Token).ConfigureAwait(false);
        }
        else
            await cliente.AuthenticateAsync(servidor.Usuario, segredo, inicial.Token).ConfigureAwait(false);
    }

    async Task<ImapClient> ConexaoAsync(CancellationToken ct)
    {
        if (_cliente is { IsConnected: true, IsAuthenticated: true }) return _cliente;
        Invalidar();
        var cliente = new ImapClient();
        try
        {
            await AutenticarAsync(cliente, smtp: false, ct).ConfigureAwait(false);
            if (cliente.Capabilities.Contains(ImapCapability.QuickResync) &&
                cliente.Capabilities.Contains(ImapCapability.Enable))
            {
                try
                {
                    await cliente.EnableAsync(ImapFeatures.QuickResync, ct).ConfigureAwait(false);
                    _qresync = true;
                }
                catch (ImapCommandException) { _qresync = false; }
            }
            _cliente = cliente;
            return cliente;
        }
        catch
        {
            cliente.Dispose();
            throw;
        }
    }

    void Invalidar()
    {
        _cliente?.Dispose();
        _cliente = null;
        _qresync = false;
        _prefixoProvado = null;
        _separarCabecalhos = false;
    }

    static bool PerdaDeConexao(Exception ex) => ex is IOException or SocketException or ProtocolException
        or ServiceNotConnectedException or ServiceNotAuthenticatedException;

    // Não expor o texto livre das respostas do servidor, que pode repetir endereços ou outras informações.
    static Exception Traduzir(Exception ex) => ex switch
    {
        AuthenticationException or ServiceNotAuthenticatedException =>
            new InvalidOperationException("O servidor recusou a autenticação. Confira a conta e a credencial."),
        SslHandshakeException or System.Security.Authentication.AuthenticationException =>
            new InvalidOperationException("Não foi possível validar o certificado ou estabelecer TLS com o servidor."),
        FolderNotFoundException or FolderNotOpenException =>
            new InvalidOperationException("A pasta remota mudou ou não está disponível. Atualize a lista de pastas."),
        MessageNotFoundException => MensagemMudou(),
        MailKit.Net.Smtp.SmtpCommandException => new RecusaExplicita(),
        CommandException => new InvalidOperationException("O servidor não aceitou a operação. Confira as permissões da conta."),
        OperationCanceledException or TimeoutException => new TimeoutException("O servidor demorou para responder. Tente novamente."),
        _ when PerdaDeConexao(ex) => new IOException("Conexão interrompida. Atualize a pasta antes de repetir uma alteração."),
        _ => ex
    };

    static InvalidOperationException MensagemMudou() =>
        new("A mensagem mudou ou não existe mais nesta pasta. Atualize a lista.");

    async Task<T> NaFilaAsync<T>(Func<ImapClient, CancellationToken, Task<T>> operacao, CancellationToken ct,
        bool leitura = false, bool monitor = false, bool transferencia = false)
    {
        // O monitor já recebe um token ligado à vida da conta. Não registrá-lo uma segunda
        // vez na origem, pois um cancelamento assíncrono poderia cancelar a fila antes do monitor.
        using var vida = monitor ? null : CancellationTokenSource.CreateLinkedTokenSource(ct, _vida.Token);
        var token = vida?.Token ?? ct;
        lock (_ordem)
        {
            // A verificação em MonitorarAsync e este cancelamento usam o mesmo lock.
            // Assim, entre entrar na fila e adquirir o semáforo não se perde o DONE do IDLE.
            if (!monitor)
            {
                _aguardando++;
                _sairDoIdle?.Cancel();
            }
        }
        try { await _imap.WaitAsync(token).ConfigureAwait(false); }
        finally { if (!monitor) lock (_ordem) _aguardando--; }
        try
        {
            for (var tentativa = 0; ; tentativa++)
            {
                using var prazo = CancellationTokenSource.CreateLinkedTokenSource(token);
                prazo.CancelAfter(TimeSpan.FromSeconds(monitor ? 600 : transferencia ? 1_800 : 90));
                try
                {
                    var cliente = await ConexaoAsync(prazo.Token).ConfigureAwait(false);
                    return await operacao(cliente, prazo.Token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    if (PerdaDeConexao(ex) || ex is OperationCanceledException) Invalidar();
                    token.ThrowIfCancellationRequested();
                    // Escritas, fluxos parcialmente entregues e SMTP nunca se repetem por perda de conexão.
                    if (leitura && tentativa == 0 && PerdaDeConexao(ex))
                    {
                        await Task.Delay(400, token).ConfigureAwait(false);
                        continue;
                    }
                    var erro = Traduzir(ex);
                    if (ReferenceEquals(erro, ex)) throw;
                    throw erro;
                }
            }
        }
        finally { _imap.Release(); }
    }

    public async Task TestarAsync(CancellationToken ct)
    {
        await NaFilaAsync(async (cliente, token) =>
        {
            await cliente.NoOpAsync(token).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
        await NoSmtpAsync((_, _) => Task.FromResult(true), ct).ConfigureAwait(false);
    }

    static async Task DesconectarAsync(IMailService cliente)
    {
        if (!cliente.IsConnected) return;
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await cliente.DisconnectAsync(true, prazo.Token).ConfigureAwait(false); }
        catch (Exception ex) when (PerdaDeConexao(ex) || ex is OperationCanceledException or CommandException)
        {
            // QUIT/LOGOUT não altera o aceite de uma mensagem já confirmada.
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (_ordem)
            return new ValueTask(_encerramento ??= _consultas == null ? EncerrarAsync() :
                Task.WhenAll(EncerrarAsync(), _consultas.DisposeAsync().AsTask()));
    }

    async Task EncerrarAsync()
    {
        _sairDoIdle?.Cancel();
        await _vida.CancelAsync().ConfigureAwait(false);
        await _imap.WaitAsync().ConfigureAwait(false);
        try { if (_cliente is not null) await DesconectarAsync(_cliente).ConfigureAwait(false); }
        finally { Invalidar(); _imap.Release(); }
        await _smtp.WaitAsync().ConfigureAwait(false);
        _smtp.Release();
        _vida.Dispose();
    }
}
