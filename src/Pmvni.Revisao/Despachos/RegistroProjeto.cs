namespace Pmvni.Revisao;

/// <summary>A página do QR só recebe o registro depois que o arquivo privado foi conferido.</summary>
public static class RegistroProjeto
{
    const string PrefixoImap = "pmvni_imap_";
    public static string ReservarImap() => PrefixoImap + Guid.NewGuid().ToString("N");
    const string PrefixoDespacho = "pmvni_desp_";
    static bool IdComPrefixo(string id, string prefixo) => id.StartsWith(prefixo, StringComparison.Ordinal)
        && Guid.TryParseExact(id.AsSpan(prefixo.Length), "N", out _);
    public static bool EhDespacho(string id) => IdComPrefixo(id, PrefixoDespacho);
    public static bool UsaImap(string id) => IdComPrefixo(id, PrefixoImap) || EhDespacho(id);
    public static string NovaUrlDespacho() => AutenticidadeProjeto.Base + "D-" + System.Security.Cryptography.RandomNumberGenerator.GetHexString(32);

    public static async Task<ViaConferida> ArquivarImapAsync(HttpClient http, byte[] pdf, byte[] chave,
        Func<ViaConferida, string, byte[], CancellationToken, Task> arquivar, CancellationToken ct = default)
    {
        var via = await Task.Run(() => AutenticidadeProjeto.Conferir(pdf, chave), ct);
        if (!IdComPrefixo(via.Id, PrefixoImap) || via.Dados is not { } dados)
            throw new InvalidDataException("Esta emissão não corresponde ao arquivo institucional de projetos.");
        if (via.Assinaturas != 1)
            throw new InvalidDataException("Selecione o PDF original emitido pelo Editor.");
        await arquivar(via, NomePdfAprovado.Montar(dados.Peticao, dados.Data, dados.Requerente), pdf, ct);
        await PublicarAsync(http, via, chave, ct);
        return via;
    }

    public static ViaConferida ViaDespacho(string url, string hash, bool assinado)
    {
        const string inicio = AutenticidadeProjeto.Base + "D-";
        if (!QrDoDespacho.UrlValida(url) || hash.Length != 64 || !hash.All(char.IsAsciiHexDigitLower))
            throw new InvalidDataException("Identificação do despacho inválida.");
        return new(PrefixoDespacho + url[inicio.Length..].ToLowerInvariant(), url, assinado ? 1 : 0, hash, hash);
    }

    public static Task PublicarDespachoAsync(HttpClient http, ViaConferida via, byte[] chave,
        DateOnly data, string emitente, CancellationToken ct = default)
    {
        if (via != ViaDespacho(via.Url, via.Hash, via.Assinaturas == 1))
            throw new InvalidDataException("O código do despacho não corresponde à emissão.");
        var dados = System.Text.Json.JsonSerializer.Serialize(new
        {
            data = data.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            emitente = DadosRegistroPrancha.NomeAprovador(emitente)
        });
        return PublicarDadosAsync(http, via, chave, dados, ct);
    }

    internal static Task PublicarAsync(HttpClient http, ViaConferida via, byte[] chave, CancellationToken ct = default) =>
        PublicarDadosAsync(http, via, chave, via.Dados?.Json(), ct);

    static async Task PublicarDadosAsync(HttpClient http, ViaConferida via, byte[] chave, string? json, CancellationToken ct)
    {
        // O verificador recebe só os campos públicos da via. O PDF fica no arquivo privado.
        var tag = via.Url[AutenticidadeProjeto.Base.Length..];
        using var registro = new HttpRequestMessage(HttpMethod.Put, via.Url);
        registro.Headers.Add("X-PMVNI-Hash", via.Hash);
        registro.Headers.Add("X-PMVNI-Count", via.Assinaturas.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var mensagem = $"registro:{tag}:{via.Assinaturas}:{via.Hash}";
        if (json != null)
        {
            var campos = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
            registro.Headers.Add("X-PMVNI-Dados", campos);
            mensagem += ":" + campos;
        }
        registro.Headers.Add("X-PMVNI-Proof", AutenticidadeProjeto.Hmac(chave, mensagem));
        using var resposta = await http.SendAsync(registro, ct);
        if (!resposta.IsSuccessStatusCode || await resposta.Content.ReadAsStringAsync(ct) != via.Hash)
            throw new IOException("PDF arquivado. Registro do QR pendente. Repita com o mesmo PDF.");
    }
}
