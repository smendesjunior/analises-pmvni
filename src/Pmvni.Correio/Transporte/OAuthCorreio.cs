using System.Net.Http.Json;
using System.Text.Json;

namespace Pmvni.Correio.Transporte;

public sealed record Renovacao(string Cliente, string RefreshToken, DateTimeOffset Vence, string? SegredoAplicativo = null)
{
    public override string ToString() => "[Autorização protegida]";
}
public sealed record CodigoMicrosoft(string Codigo, Uri Endereco, DateTimeOffset Expira)
{
    public override string ToString() => "[Código de acesso temporário]";
}
/// <summary>Fluxo para clientes cadastrados pelo administrador. Nenhum servidor HTTP local,
/// identidade implícita, URL de token fornecida pelo perfil ou telemetria.</summary>
public static class OAuthCorreio
{
    const string Base = "https://login.microsoftonline.com/common/oauth2/v2.0/";
    const string Escopo = "https://outlook.office.com/IMAP.AccessAsUser.All https://outlook.office.com/SMTP.Send offline_access";
    static readonly HttpClient cliente = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 128 * 1024 };

    public static bool Microsoft(Conta c) => c.Imap.Host.ToLowerInvariant() is ("outlook.office365.com" or "imap-mail.outlook.com") &&
        c.Smtp.Host.ToLowerInvariant() is ("smtp.office365.com" or "smtp-mail.outlook.com");
    public static bool Google(Conta c) => c.Imap.Host.Equals("imap.gmail.com", StringComparison.OrdinalIgnoreCase) &&
        c.Smtp.Host.Equals("smtp.gmail.com", StringComparison.OrdinalIgnoreCase);

    static bool OAuth(Conta conta) =>
        conta.Imap.Autenticacao == Autenticacao.OAuth2 && conta.Smtp.Autenticacao == Autenticacao.OAuth2;
    static bool TextoValido(string? valor) => !string.IsNullOrWhiteSpace(valor) && !valor.Any(char.IsControl);
    static string? Texto(JsonElement dados, string nome) =>
        dados.TryGetProperty(nome, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString() : null;
    static int Numero(JsonElement dados, string nome) =>
        dados.TryGetProperty(nome, out var valor) && valor.ValueKind == JsonValueKind.Number &&
        valor.TryGetInt32(out int n) ? n : 0;

    static async Task<JsonElement> PostAsync(string uri, Dictionary<string, string> campos, CancellationToken ct, HttpClient http)
    {
        ct.ThrowIfCancellationRequested();
        using var conteudo = new FormUrlEncodedContent(campos);
        using var resposta = await http.PostAsync(uri, conteudo, ct).ConfigureAwait(false);
        if (resposta.StatusCode is not (System.Net.HttpStatusCode.OK or System.Net.HttpStatusCode.BadRequest))
            throw new InvalidOperationException("O provedor recusou o acesso. Confira o cadastro do aplicativo.");
        JsonElement dados;
        try { dados = await resposta.Content.ReadFromJsonAsync<JsonElement>(ct).ConfigureAwait(false); }
        catch (JsonException) { throw new InvalidOperationException("A resposta de autorização não é válida."); }
        if (dados.ValueKind != JsonValueKind.Object || !resposta.IsSuccessStatusCode && !dados.TryGetProperty("error", out _))
            throw new InvalidOperationException("O provedor recusou o acesso. Confira o cadastro do aplicativo.");
        return dados;
    }

    public static Task<Autorizacao> MicrosoftAsync(Conta conta, string clientId,
        Func<CodigoMicrosoft, CancellationToken, Task<bool>> mostrar, CancellationToken ct) =>
        MicrosoftAsync(conta, clientId, mostrar, cliente, TimeProvider.System, ct);

    internal static async Task<Autorizacao> MicrosoftAsync(Conta conta, string clientId,
        Func<CodigoMicrosoft, CancellationToken, Task<bool>> mostrar, HttpClient http, TimeProvider relogio, CancellationToken ct)
    {
        if (!Microsoft(conta) || !OAuth(conta) || !Guid.TryParse(clientId, out var id) || id == Guid.Empty)
            throw new ArgumentException("Informe o ID público do aplicativo registrado no Microsoft Entra para esta conta.");
        var codigo = await PostAsync(Base + "devicecode", new() { ["client_id"] = clientId, ["scope"] = Escopo }, ct, http);
        var usuario = Texto(codigo, "user_code");
        var dispositivo = Texto(codigo, "device_code");
        int validade = Numero(codigo, "expires_in");
        if (codigo.TryGetProperty("error", out _) || !TextoValido(usuario) || !TextoValido(dispositivo) || validade <= 0 ||
            !Uri.TryCreate(Texto(codigo, "verification_uri"), UriKind.Absolute, out var endereco) ||
            !endereco.IsDefaultPort || endereco.Scheme != "https" || endereco.UserInfo.Length > 0 ||
            endereco.Query.Length > 0 || endereco.Fragment.Length > 0 ||
            endereco.Host is not ("microsoft.com" or "www.microsoft.com" or "login.microsoftonline.com"))
            throw new InvalidOperationException("Confira se o aplicativo aceita o fluxo de código de dispositivo.");
        var expira = relogio.GetUtcNow().AddSeconds(Math.Min(validade, 1800));
        var intervalo = Math.Max(Numero(codigo, "interval"), 5);
        if (!await mostrar(new(usuario!, endereco, expira), ct)) throw new OperationCanceledException();
        while (expira - relogio.GetUtcNow() > TimeSpan.FromSeconds(intervalo))
        {
            // RFC 8628 §3.5. Aguardar também antes da primeira consulta. A desaceleração é permanente.
            await Task.Delay(TimeSpan.FromSeconds(intervalo), relogio, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (relogio.GetUtcNow() >= expira) break;
            JsonElement resposta;
            try
            {
                resposta = await PostAsync(Base + "token", new() {
                    ["client_id"] = clientId, ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                    ["device_code"] = dispositivo! }, ct, http).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                intervalo *= 2;
                continue;
            }
            if (!resposta.TryGetProperty("error", out _))
                return Ler(resposta, new(clientId, "", default), relogio);
            if (Texto(resposta, "error") == "slow_down") intervalo += 5;
            else if (Texto(resposta, "error") != "authorization_pending") break;
        }
        throw new InvalidOperationException("O acesso não foi autorizado ou o código expirou. Solicite outro código.");
    }

    public static async Task<Autorizacao> RenovarAsync(Conta conta, Renovacao renovar, CancellationToken ct) =>
        await RenovarAsync(conta, renovar, cliente, ct).ConfigureAwait(false);

    internal static async Task<Autorizacao> RenovarAsync(Conta conta, Renovacao renovar, HttpClient http, CancellationToken ct)
    {
        if (!TextoValido(renovar.Cliente) || !TextoValido(renovar.RefreshToken) || !OAuth(conta))
            throw new InvalidOperationException("Refaça a autorização da conta.");
        var campos = new Dictionary<string, string>
        {
            ["client_id"] = renovar.Cliente,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = renovar.RefreshToken
        };
        string destino;
        if (Microsoft(conta)) { campos["scope"] = Escopo; destino = Base + "token"; }
        else if (Google(conta))
        {
            if (!string.IsNullOrEmpty(renovar.SegredoAplicativo)) campos["client_secret"] = renovar.SegredoAplicativo;
            destino = "https://oauth2.googleapis.com/token";
        }
        else throw new InvalidOperationException("A renovação de acesso está indisponível para estes servidores.");
        try
        {
            return Ler(await PostAsync(destino, campos, ct, http).ConfigureAwait(false), renovar, TimeProvider.System);
        }
        catch (HttpRequestException)
        {
            // Uma queda durante a renovação também deve acionar a reconexão do monitor IMAP.
            ct.ThrowIfCancellationRequested();
            throw new IOException("Conexão interrompida ao renovar o acesso ao correio.");
        }
    }

    static Autorizacao Ler(JsonElement dados, Renovacao anterior, TimeProvider relogio)
    {
        var acesso = Texto(dados, "access_token");
        int segundos = Numero(dados, "expires_in");
        if (dados.TryGetProperty("error", out _) || !TextoValido(acesso) || segundos <= 0 ||
            dados.TryGetProperty("token_type", out _) && !string.Equals(Texto(dados, "token_type"), "Bearer", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("A autorização não é mais válida. Reconecte a conta.");
        var refresh = dados.TryGetProperty("refresh_token", out _) ? Texto(dados, "refresh_token") : anterior.RefreshToken;
        if (!TextoValido(refresh)) throw new InvalidOperationException("Autorize o acesso offline para renovar a sessão.");
        return new(acesso!, acesso!) { Renovar = anterior with { RefreshToken = refresh!, Vence = relogio.GetUtcNow().AddSeconds(segundos) } };
    }
}
