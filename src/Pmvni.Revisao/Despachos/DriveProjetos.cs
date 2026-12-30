using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

public sealed class DriveProjetos(HttpClient http, string acesso, string pasta)
{
    public const string Conta = "arquiteturavni@gmail.com";
    const string Api = "https://www.googleapis.com/drive/v3/";
    const string Upload = "https://www.googleapis.com/upload/drive/v3/files";
    const string Campos = "id,version,mimeType,ownedByMe,shared,trashed,parents,sha256Checksum,appProperties";
    static readonly Regex Id = new(@"\A[A-Za-z0-9_-]{10,100}\z");

    async Task<(JsonElement Dados, string? Etag)> Google(HttpMethod metodo, string destino, HttpContent? corpo = null,
        string? etag = null, bool aceitarAusente = false)
    {
        using var pedido = new HttpRequestMessage(metodo, destino) { Content = corpo };
        pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", acesso);
        if (etag != null) pedido.Headers.IfMatch.ParseAdd(etag);
        using var resposta = await http.SendAsync(pedido).ConfigureAwait(false);
        if (aceitarAusente && resposta.StatusCode == HttpStatusCode.NotFound) return default;
        if (!resposta.IsSuccessStatusCode)
            throw new IOException(resposta.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Reconecte o Google Drive nos Ajustes.",
                HttpStatusCode.NotFound => "A pasta ou o projeto não está acessível a este aplicativo. Confira a pasta e a autorização do Google Drive.",
                HttpStatusCode.Forbidden => "Acesso recusado. Confira a autorização, a cota e a ativação da API Google Drive.",
                HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict => "O arquivo mudou no Drive. Confira a versão antes de repetir.",
                _ => $"O Drive não confirmou a operação (HTTP {(int)resposta.StatusCode})."
            });
        return (await resposta.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false), resposta.Headers.ETag?.ToString());
    }

    static void Privado(JsonElement arquivo, string id)
    {
        if (arquivo.GetProperty("id").GetString() != id || !arquivo.GetProperty("ownedByMe").GetBoolean() ||
            arquivo.GetProperty("trashed").GetBoolean() || arquivo.GetProperty("shared").GetBoolean())
            throw new InvalidDataException("O destino precisa estar privado, fora da lixeira e pertencer à conta da Secretaria.");
    }

    async Task ConferirContaAsync()
    {
        var (conta, _) = await Google(HttpMethod.Get, Api+"about?fields=user(emailAddress)");
        if (!Conta.Equals(conta.GetProperty("user").GetProperty("emailAddress").GetString(), StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException($"Conecte a conta {Conta}.");
    }

    // drive.file não enxerga pastas criadas fora do aplicativo. A pasta criada aqui pode
    // ser movida pelo titular no Drive sem perder o ID ou ampliar o escopo do OAuth.
    public async Task<string> CriarPastaAsync()
    {
        await ConferirContaAsync();
        var (nova, _) = await Google(HttpMethod.Post, Api+"files?fields="+Campos, JsonContent.Create(new
        {
            name = "Documentos do Editor PMVNI", mimeType = "application/vnd.google-apps.folder"
        }));
        string id = nova.GetProperty("id").GetString()!;
        Privado(nova, id);
        return id;
    }

    public async Task ConferirPastaAsync()
    {
        if (!Id.IsMatch(pasta)) throw new ArgumentException("Confira o identificador da pasta.");
        await ConferirContaAsync();
        var (p, _) = await Google(HttpMethod.Get, Api+"files/"+pasta+"?fields="+Campos);
        Privado(p, pasta);
        if (p.GetProperty("mimeType").GetString() != "application/vnd.google-apps.folder")
            throw new InvalidDataException("Selecione uma pasta no Google Drive.");
    }

    // generateIds não grava rascunhos no Drive se o usuário abandonar a prévia.
    public async Task<string> ReservarAsync()
    {
        var (dados, _) = await Google(HttpMethod.Get, Api+"files/generateIds?count=1&space=drive");
        var id = dados.GetProperty("ids")[0].GetString()!;
        return Id.IsMatch(id) ? id : throw new InvalidDataException("O Drive não reservou o identificador.");
    }

    static ByteArrayContent Conteudo(byte[] bytes, string tipo)
    {
        var corpo = new ByteArrayContent(bytes);
        corpo.Headers.ContentType = new(tipo);
        return corpo;
    }

    void ConferirArquivo(JsonElement dados, string id)
    {
        Privado(dados, id);
        var pais = dados.GetProperty("parents");
        if (pais.GetArrayLength() != 1 || pais[0].GetString() != pasta)
            throw new InvalidDataException("O arquivo não pertence à pasta de autenticação.");
    }

    async Task Criar(string id, string nome, byte[] bytes, string hash, string? primeiro)
    {
        var tipo = primeiro == null ? "application/octet-stream" : "application/pdf";
        var metadados = new { id, name = nome, parents = new[] { pasta }, mimeType = tipo,
            appProperties = primeiro == null ? new Dictionary<string,string>() : new() { ["primeiraVia"] = primeiro } };
        using var partes = new MultipartContent("related") { JsonContent.Create(metadados), Conteudo(bytes, tipo) };
        var (dados, _) = await Google(HttpMethod.Post, Upload+"?uploadType=multipart&fields="+Campos, partes);
        ConferirArquivo(dados, id);
        ConferirHash(dados, hash);
    }

    static void ConferirHash(JsonElement dados, string hash)
    {
        if (dados.GetProperty("sha256Checksum").GetString() != hash)
            throw new InvalidDataException("O hash do Drive difere do arquivo local. Registro público interrompido.");
    }

    public async Task AnexarAsync(string caminho)
    {
        var bytes = await File.ReadAllBytesAsync(caminho);
        await ConferirPastaAsync();
        await Criar(await ReservarAsync(), Path.GetFileName(caminho), bytes, Convert.ToHexStringLower(SHA256.HashData(bytes)), null);
    }

    public async Task<ViaConferida> PublicarAsync(byte[] pdf, byte[] chave, string? peticao = null)
    {
        var via = await Task.Run(() => AutenticidadeProjeto.Conferir(pdf, chave));
        await ConferirPastaAsync();
        var (atual, etag) = await Google(HttpMethod.Get, Api+"files/"+via.Id+"?fields="+Campos, aceitarAusente:true);
        if (atual.ValueKind == JsonValueKind.Undefined)
        {
            var nome = Regex.Replace(string.IsNullOrWhiteSpace(peticao) ? via.Id : peticao.Trim(), "[^A-Za-z0-9_-]", "_");
            await Criar(via.Id, $"PMVNI_Peticao_{nome}.pdf", pdf, via.Hash, via.PrimeiroHash);
        }
        else
        {
            ConferirArquivo(atual, via.Id);
            if (atual.GetProperty("mimeType").GetString() != "application/pdf" ||
                atual.GetProperty("appProperties").GetProperty("primeiraVia").GetString() != via.PrimeiroHash)
                throw new InvalidDataException("A primeira assinatura não corresponde à via reservada.");
            if (atual.GetProperty("sha256Checksum").GetString() != via.Hash)
            {
                if (via.Assinaturas != 2)
                    throw new InvalidDataException("A via atual não pode ser substituída por esta revisão.");
                ConferirHash(atual, via.PrimeiroHash);
                // A API v3 nem sempre fornece ETag. Nesse caso releia a versão imediatamente
                // antes do envio. Essa verificação não é um bloqueio entre estações.
                if (etag is null || etag.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
                {
                    var (recente, _) = await Google(HttpMethod.Get, Api+"files/"+via.Id+"?fields="+Campos);
                    ConferirArquivo(recente, via.Id);
                    ConferirHash(recente, via.PrimeiroHash);
                    var versao = atual.GetProperty("version").GetString();
                    if (string.IsNullOrWhiteSpace(versao) || recente.GetProperty("version").GetString() != versao ||
                        recente.GetProperty("appProperties").GetProperty("primeiraVia").GetString() != via.PrimeiroHash)
                        throw new InvalidDataException("O arquivo mudou no Drive. Confira a versão antes de repetir.");
                    etag = null;
                }
                var (novo, _) = await Google(HttpMethod.Patch, Upload+"/"+via.Id+"?uploadType=media&fields="+Campos,
                    Conteudo(pdf, "application/pdf"), etag);
                ConferirArquivo(novo, via.Id);
                ConferirHash(novo, via.Hash);
                var (gravado, _) = await Google(HttpMethod.Get, Api+"files/"+via.Id+"?fields="+Campos);
                ConferirArquivo(gravado, via.Id);
                ConferirHash(gravado, via.Hash);
            }
        }
        // Este pedido não recebe o token Google, o PDF, o fileId, nem o nome do processo.
        var tag = via.Url[AutenticidadeProjeto.Base.Length..];
        using var registro = new HttpRequestMessage(HttpMethod.Put, via.Url);
        registro.Headers.Add("X-PMVNI-Hash", via.Hash);
        registro.Headers.Add("X-PMVNI-Count", via.Assinaturas.ToString(System.Globalization.CultureInfo.InvariantCulture));
        registro.Headers.Add("X-PMVNI-Proof", AutenticidadeProjeto.Hmac(chave, $"registro:{tag}:{via.Assinaturas}:{via.Hash}"));
        using var resposta = await http.SendAsync(registro);
        if (!resposta.IsSuccessStatusCode || await resposta.Content.ReadAsStringAsync() != via.Hash)
            throw new IOException("PDF privado salvo no Drive. Registro do hash pendente. Repita com a mesma via assinada.");
        return via;
    }
}
