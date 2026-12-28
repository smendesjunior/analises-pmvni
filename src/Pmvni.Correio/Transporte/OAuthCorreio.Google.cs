using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pmvni.Correio.Transporte;

internal sealed record CadastroGoogle(string Cliente, string Segredo)
{
    public override string ToString() => "[Aplicativo do Google]";

    internal static CadastroGoogle? DaEstacao(string idManual, string segredoManual)
    {
        const string nome = "google-oauth-desktop.json";
        static string Caminho(Environment.SpecialFolder pasta) => Path.Combine(Environment.GetFolderPath(pasta), "PMVNI", nome);
        return Resolver(idManual, segredoManual, Environment.GetEnvironmentVariable("PMVNI_GOOGLE_CLIENT_ID"),
            Caminho(Environment.SpecialFolder.CommonApplicationData), Caminho(Environment.SpecialFolder.LocalApplicationData));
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
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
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
                "&scope=" + Uri.EscapeDataString(EscopoGoogle) + "&access_type=offline&prompt=consent" +
                "&login_hint=" + Uri.EscapeDataString(conta.Imap.Usuario) + "&state=" + estado +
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
        if (Texto(resposta, "scope") is { } escopos && !escopos.Split(' ').Contains(EscopoGoogle))
            throw new UnauthorizedAccessException("O acesso ao Gmail não foi autorizado.");
        return Ler(resposta, new(id, "", default, campos.GetValueOrDefault("client_secret")), TimeProvider.System);
    }
}
