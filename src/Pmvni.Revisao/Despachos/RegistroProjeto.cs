namespace Pmvni.Revisao;

/// <summary>A página do QR só recebe o registro depois que o arquivo privado foi conferido.</summary>
public static class RegistroProjeto
{
    const string PrefixoImap = "pmvni_imap_";
    public static string ReservarImap() => PrefixoImap + Guid.NewGuid().ToString("N");
    public static bool UsaImap(string id) => id.StartsWith(PrefixoImap, StringComparison.Ordinal)
        && Guid.TryParseExact(id.AsSpan(PrefixoImap.Length), "N", out _);

    public static async Task<ViaConferida> ArquivarImapAsync(HttpClient http, byte[] pdf, byte[] chave,
        Func<ViaConferida, string, byte[], CancellationToken, Task> arquivar, CancellationToken ct = default)
    {
        var via = await Task.Run(() => AutenticidadeProjeto.Conferir(pdf, chave), ct);
        if (!UsaImap(via.Id) || via.Dados is not { } dados)
            throw new InvalidDataException("Esta emissão não corresponde ao arquivo institucional de projetos.");
        await arquivar(via, NomePdfAprovado.Montar(dados.Peticao, dados.Data, dados.Requerente), pdf, ct);
        await PublicarAsync(http, via, chave, ct);
        return via;
    }

    internal static async Task PublicarAsync(HttpClient http, ViaConferida via, byte[] chave, CancellationToken ct = default)
    {
        // A consulta pública recebe apenas os cinco campos da primeira via. PDF e ID ficam no arquivo privado.
        var tag = via.Url[AutenticidadeProjeto.Base.Length..];
        using var registro = new HttpRequestMessage(HttpMethod.Put, via.Url);
        registro.Headers.Add("X-PMVNI-Hash", via.Hash);
        registro.Headers.Add("X-PMVNI-Count", via.Assinaturas.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var mensagem = $"registro:{tag}:{via.Assinaturas}:{via.Hash}";
        if (via.Dados is { } dados)
        {
            var campos = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(dados.Json()));
            registro.Headers.Add("X-PMVNI-Dados", campos);
            mensagem += ":" + campos;
        }
        registro.Headers.Add("X-PMVNI-Proof", AutenticidadeProjeto.Hmac(chave, mensagem));
        using var resposta = await http.SendAsync(registro, ct);
        if (!resposta.IsSuccessStatusCode || await resposta.Content.ReadAsStringAsync(ct) != via.Hash)
            throw new IOException("PDF arquivado. Registro do QR pendente. Repita com a mesma via assinada.");
    }
}
