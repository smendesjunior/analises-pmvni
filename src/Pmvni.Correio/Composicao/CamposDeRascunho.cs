using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MimeKit;

namespace Pmvni.Correio.Composicao;

internal sealed record ConteudoEditado(string Texto = "", string? Html = null);

/// <summary>
/// Descreve as divisões da mensagem que o compositor poderá tornar a editar em separado.
/// Se outro aplicativo mudar o corpo, ele inteiro passa a ser o texto editável.
/// Nunca se extrai uma chave IMAP, conta, caminho, agendamento ou autorização de envio de um cabeçalho.
/// </summary>
internal sealed record CamposDeRascunho(
    Secoes Texto, Secoes? Html, string? Assinatura, string? Cid,
    bool Assinar, bool Criptografar, string? ParaIncompleto, string? CcIncompleto, string? CcoIncompleto,
    bool AssinaturaHerdada = false, bool ConferirAssinatura = false, bool OpenPgp = false)
{
    const string Cabecalho = "X-PMVNI-Rascunho-1";
    const int Maximo = 512 * 1024;

    internal void Gravar(MimeMessage mensagem)
    {
        var base64 = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this));
        if (base64.Length > Maximo) throw new AvisoComposicao("A lista de destinatários é extensa demais. Revise os endereços.");
        // Cabeçalhos curtos, inclusive quando um endereço ainda está pela metade.
        for (int i = 0; i < base64.Length; i += 60)
            mensagem.Headers.Add(Cabecalho, base64.Substring(i, Math.Min(60, base64.Length - i)));
    }

    internal static CamposDeRascunho? Ler(MimeMessage mensagem)
    {
        var valor = new StringBuilder();
        foreach (var h in mensagem.Headers)
        {
            if (!h.Field.Equals(Cabecalho, StringComparison.OrdinalIgnoreCase)) continue;
            if (h.Value.Length > 100 || valor.Length + h.Value.Length > Maximo) return null;
            valor.Append(h.Value.Trim());
        }
        if (valor.Length == 0) return null;
        try
        {
            var dados = JsonSerializer.Deserialize<CamposDeRascunho>(Convert.FromBase64String(valor.ToString()));
            return dados is { Texto: not null } && Valido(dados.ParaIncompleto) && Valido(dados.CcIncompleto)
                && Valido(dados.CcoIncompleto) ? dados : null;
        }
        catch (Exception erro) when (erro is FormatException or JsonException) { return null; }
        static bool Valido(string? s) => s == null || (s.Length <= 65536 && !s.Any(char.IsControl));
    }
}

internal sealed record Secoes(int Principal, int Assinatura, int Citacao, string Integridade)
{
    internal static (string Tudo, Secoes Divisoes) Juntar(string principal, string? assinatura, string? historia, string intervalo)
    {
        static string Normalizar(string? s) => (s ?? "").ReplaceLineEndings("\n");
        var a = Normalizar(principal);
        var b = Normalizar(assinatura);
        var c = Normalizar(historia);
        var texto = a + (b.Length > 0 ? intervalo + b : "") + (c.Length > 0 ? intervalo + c : "");
        return (texto, new(a.Length, b.Length, c.Length, Resumo(texto)));
    }

    internal (string Principal, string Assinatura, string Citacao)? Separar(string texto, string intervalo)
    {
        var s = texto.ReplaceLineEndings("\n");
        if (Principal < 0 || Assinatura < 0 || Citacao < 0) return null;
        long esperado = (long)Principal + Assinatura + Citacao + (Assinatura > 0 ? intervalo.Length : 0)
            + (Citacao > 0 ? intervalo.Length : 0);
        // Alguns servidores asseguram o CRLF terminal do corpo.
        if (s.Length == esperado + 1 && s.EndsWith('\n')) s = s[..^1];
        if (s.Length != esperado || Resumo(s) != Integridade) return null;
        if (Assinatura > 0 && !s.AsSpan(Principal).StartsWith(intervalo, StringComparison.Ordinal)) return null;
        if (Citacao > 0 && !s.AsSpan(s.Length - Citacao - intervalo.Length).StartsWith(intervalo, StringComparison.Ordinal)) return null;
        return (s[..Principal], Assinatura > 0 ? s.Substring(Principal + intervalo.Length, Assinatura) : "", s[^Citacao..]);
    }

    static string Resumo(string texto) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto)));
}
