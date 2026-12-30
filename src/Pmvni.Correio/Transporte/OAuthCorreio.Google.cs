using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pmvni.Correio.Transporte;

internal sealed record CadastroGoogle(string Cliente, string Segredo)
{
    public override string ToString() => "[Aplicativo do Google]";

    // O Editor configura o acesso diretamente, sem o kit. O binário público só
    // identifica o arquivo aprovado. A primeira leitura é pela unidade interna.
    const string Caminho = @"10 - SOFTWARES E INSTALADORES\Editor de Relatorios PMVNI\google-oauth-desktop.json";
    // As estações mapeiam a pasta Engenharia diretamente ou a partir de Obras.
    // A origem é sempre o arquivo aprovado, nunca uma URL ou pasta fornecida pelo remetente.
    static readonly string[] Fontes =
    [
        @"Z:\" + Caminho, @"Z:\Engenharia\" + Caminho, @"O:\" + Caminho,
        @"\\srv-fileserver.PMVNI.PREF\pmvni\Obras\Engenharia\" + Caminho,
        @"\\srv-fileserver\PMVNI\Obras\Engenharia\" + Caminho,
        @"\\172.16.100.210\pmvni\Obras\Engenharia\" + Caminho
    ];
    const string HashCadastro = "901777CD1D03DA4F45F0159DB342BFF26A733ACB3784E315EA58A6D9CADE13F6";

    internal static Task<CadastroGoogle?> DaEstacaoAsync(string idManual, string segredoManual, CancellationToken ct)
    {
        const string nome = "google-oauth-desktop.json";
        static string Pasta(Environment.SpecialFolder pasta) => Path.Combine(Environment.GetFolderPath(pasta), "PMVNI");
        var local = Pasta(Environment.SpecialFolder.LocalApplicationData);
        var pc = Path.Combine(Pasta(Environment.SpecialFolder.CommonApplicationData), nome);
        var usuario = Path.Combine(local, nome);
        var ambiente = Environment.GetEnvironmentVariable("PMVNI_GOOGLE_CLIENT_ID");
        return CarregarAsync(idManual, segredoManual, ambiente, pc, usuario, Fontes,
            HashCadastro, Path.Combine(local, "GoogleDesktop"), ct);
    }

    internal static async Task<CadastroGoogle?> CarregarAsync(string idManual, string segredoManual,
        string? ambiente, string pc, string usuario, IReadOnlyList<string> fontes, string hash, string pasta, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var indicado = Resolver(idManual, segredoManual, ambiente, pc, usuario);
        // Uma escolha manual nunca pode ser redirecionada para outro aplicativo.
        if (!string.IsNullOrWhiteSpace(idManual) || indicado is { Segredo.Length: > 0 }) return indicado;
        var integrado = await IntegradoAsync(fontes, hash, pasta, ct).ConfigureAwait(false);
        return indicado == null || integrado?.Cliente == indicado.Cliente ? integrado : indicado;
    }

    internal static Task<CadastroGoogle?> IntegradoAsync(string fonte, string hash, string pasta, CancellationToken ct) =>
        IntegradoAsync([fonte], hash, pasta, ct);

    internal static async Task<CadastroGoogle?> IntegradoAsync(IReadOnlyList<string> fontes, string hash, string pasta, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var chave = "google-desktop/" + hash;
        static bool FalhaLocal(Exception ex) => ex is IOException or JsonException or UnauthorizedAccessException
            or CryptographicException or InvalidDataException;
        CofreCorreio? cofre = null;
        try
        {
            cofre = new CofreCorreio(pasta);
            if (await cofre.LerAsync<byte[]>(chave, ct).ConfigureAwait(false) is { } cache &&
                Conferir(cache) is { } salvo) return salvo;
        }
        catch (Exception ex) when (FalhaLocal(ex)) { /* Repor o cadastro a partir da rede. */ }

        // Um mapeamento SMB desconectado pode bloquear a própria abertura.
        // Escalone os pedidos e use um prazo único, inclusive sem letra de unidade.
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        prazo.CancelAfter(TimeSpan.FromSeconds(8));
        var token = prazo.Token;
        async Task<byte[]?> LerFonteAsync(string fonte, int ordem)
        {
            try
            {
                if (ordem > 0) await Task.Delay(ordem * 150, token).ConfigureAwait(false);
                return await Task.Run(() =>
                {
                    using var entrada = File.OpenRead(fonte);
                    if (entrada.Length is 0 or > 65536) return null;
                    var bytes = new byte[(int)entrada.Length];
                    entrada.ReadExactly(bytes);
                    return bytes;
                }, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (FalhaLocal(ex) || ex is OperationCanceledException) { return null; }
        }
        var leituras = fontes.Select(LerFonteAsync).ToList();
        try
        {
            while (leituras.Count != 0)
            {
                var concluida = await Task.WhenAny(leituras).WaitAsync(token).ConfigureAwait(false);
                leituras.Remove(concluida);
                var dados = await concluida.ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (dados == null || Conferir(dados) is not { } cadastro) continue;
                prazo.Cancel();
                if (cofre != null)
                {
                    try { await cofre.GravarAsync(chave, dados, ct).ConfigureAwait(false); }
                    catch (Exception ex) when (FalhaLocal(ex)) { /* A autorização atual ainda pode prosseguir. */ }
                }
                return cadastro;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        finally { prazo.Cancel(); }
        return null;

        CadastroGoogle? Conferir(byte[] bytes)
        {
            if (bytes.Length is 0 or > 65536 || Convert.ToHexString(SHA256.HashData(bytes)) != hash) return null;
            using var entrada = new MemoryStream(bytes, writable: false);
            return Ler(entrada, "") is { Segredo.Length: > 0 } aprovado ? aprovado : null;
        }
    }

    // O arquivo da estação prevalece sobre o individual. Apenas a identificação do aplicativo
    // desktop é importada. URLs, portas e redirecionamentos vêm do fluxo local de autorização.
    internal static CadastroGoogle? Resolver(string idManual, string segredoManual, string? ambiente,
        string computador, string usuario)
    {
        var id = string.IsNullOrWhiteSpace(idManual) ? ambiente?.Trim() : idManual.Trim();
        if (!string.IsNullOrEmpty(id))
            return OAuthCorreio.ClienteGoogleValido(id) ? new(id, segredoManual) : null;
        try
        {
            var arquivo = File.Exists(computador) ? computador : usuario;
            if (!File.Exists(arquivo) || (File.GetAttributes(arquivo) & FileAttributes.ReparsePoint) != 0) return null;
            using var entrada = File.OpenRead(arquivo);
            if (entrada.Length is 0 or > 65536) return null;
            return Ler(entrada, segredoManual);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    static CadastroGoogle? Ler(Stream entrada, string segredoManual)
    {
        using var json = JsonDocument.Parse(entrada, new JsonDocumentOptions { MaxDepth = 8 });
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("installed", out var app) || app.ValueKind != JsonValueKind.Object ||
            !app.TryGetProperty("client_id", out var valor) || valor.ValueKind != JsonValueKind.String ||
            valor.GetString() is not { } cliente || !OAuthCorreio.ClienteGoogleValido(cliente)) return null;
        if (!string.IsNullOrWhiteSpace(segredoManual)) return new(cliente, segredoManual);
        if (!app.TryGetProperty("client_secret", out var segredo)) return new(cliente, "");
        return segredo.ValueKind == JsonValueKind.String && segredo.GetString() is { Length: <= 1024 } texto &&
            !texto.Any(char.IsControl) ? new(cliente, texto) : null;
    }
}

public static partial class OAuthCorreio
{
    const string TokenGoogle = "https://oauth2.googleapis.com/token";
    const string EscopoGoogle = "https://mail.google.com/";

    internal static bool ClienteGoogleValido(string? id)
    {
        const string sufixo = ".apps.googleusercontent.com";
        return id is { Length: <= 256 } && id.Length > sufixo.Length && id.EndsWith(sufixo, StringComparison.Ordinal) &&
            id[..^sufixo.Length].All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
    }

    internal static string? SenhaDeAppGoogle(string texto)
    {
        // A página do Google separa os quatro grupos, inclusive com espaços não separáveis.
        var senha = string.Concat(texto.Where(c => !char.IsWhiteSpace(c)));
        return senha.Length == 16 && senha.All(char.IsAsciiLetterOrDigit) ? senha : null;
    }

    // O navegador do sistema recebe somente dados públicos, o desafio PKCE e o estado desta
    // tentativa. O verificador fica no processo até a troca única do código pelo acesso offline.
    internal static async Task<Autorizacao> GoogleAsync(Conta conta, string id, string segredo,
        Func<Uri, Task<bool>> abrir, CancellationToken ct, HttpClient? transporte = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!Google(conta) || !OAuth(conta) || !ClienteGoogleValido(id) ||
            !TextoValido(conta.Imap.Usuario) || conta.Imap.Usuario != conta.Smtp.Usuario)
            throw new ArgumentException("Confira os servidores, o usuário e o ID do aplicativo Google.");

        return await AutorizarGoogleAsync(conta.Imap.Usuario, EscopoGoogle, id, segredo, abrir, ct, transporte);
    }

    internal const string EscopoDrive = "https://www.googleapis.com/auth/drive.file";
    internal const string ContaDrive = "arquiteturavni@gmail.com";

    internal static Task<Autorizacao> DriveAsync(CadastroGoogle app, Func<Uri, Task<bool>> abrir, CancellationToken ct) =>
        AutorizarGoogleAsync(ContaDrive, EscopoDrive, app.Cliente, app.Segredo, abrir, ct, null);

    internal static async Task<Autorizacao> RenovarDriveAsync(Renovacao dados, CancellationToken ct)
    {
        var campos = new Dictionary<string, string>
        {
            ["client_id"] = dados.Cliente, ["client_secret"] = dados.SegredoAplicativo ?? "",
            ["refresh_token"] = dados.RefreshToken, ["grant_type"] = "refresh_token"
        };
        return Ler(await PostAsync(TokenGoogle, campos, ct, cliente).ConfigureAwait(false), dados, TimeProvider.System);
    }

    static async Task<Autorizacao> AutorizarGoogleAsync(string email, string escopo, string id, string segredo,
        Func<Uri, Task<bool>> abrir, CancellationToken ct, HttpClient? transporte)
    {
        string verificador = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        string desafio = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verificador)));
        string estado = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        prazo.CancelAfter(TimeSpan.FromMinutes(5));
        string retorno, codigo;
        using (var local = new RetornoGoogle())
        {
            retorno = local.Endereco;
            var url = new Uri("https://accounts.google.com/o/oauth2/v2/auth?response_type=code" +
                "&client_id=" + Uri.EscapeDataString(id) + "&redirect_uri=" + Uri.EscapeDataString(retorno) +
                "&scope=" + Uri.EscapeDataString(escopo) + "&access_type=offline&prompt=consent" +
                "&login_hint=" + Uri.EscapeDataString(email) + "&state=" + estado +
                "&code_challenge_method=S256&code_challenge=" + desafio);
            if (!await abrir(url).WaitAsync(prazo.Token).ConfigureAwait(false))
                throw new InvalidOperationException("Não foi possível abrir o navegador padrão.");
            codigo = await local.ReceberAsync(estado, prazo.Token).ConfigureAwait(false);
        }

        var campos = new Dictionary<string, string>
        {
            ["client_id"] = id, ["grant_type"] = "authorization_code", ["code"] = codigo,
            ["code_verifier"] = verificador, ["redirect_uri"] = retorno
        };
        if (!string.IsNullOrWhiteSpace(segredo)) campos["client_secret"] = segredo;
        var resposta = await PostAsync(TokenGoogle, campos, prazo.Token, transporte ?? cliente).ConfigureAwait(false);
        if (Texto(resposta, "scope") is { } escopos && !escopos.Split(' ').Contains(escopo))
            throw new UnauthorizedAccessException(escopo == EscopoDrive ? "Acesso ao Drive recusado." : "O acesso ao Gmail não foi autorizado.");
        return Ler(resposta, new(id, "", default, campos.GetValueOrDefault("client_secret")), TimeProvider.System);
    }
}
