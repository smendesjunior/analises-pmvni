using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;

namespace Pmvni.Revisao;

/// <summary>Somente os dados públicos da primeira via. A coassinatura não muda a identificação da aprovação.</summary>
public sealed record DadosRegistroPrancha(string Peticao, string Profissional, string Requerente, string Data, string Aprovador)
{
    const string Campo = "/PMVNIRegistroQR";
    internal string Json() => JsonSerializer.Serialize(this, JsonSerializerOptions.Web);

    static string Numero(string? valor)
    {
        var numero = Regex.Replace(valor?.Trim() ?? "", @"\s+", " ");
        return numero.Length <= 80 && Regex.IsMatch(numero, @"\A[\p{L}\p{Nd}][\p{L}\p{Nd} ./_-]*\z") &&
            !Regex.IsMatch(numero, @"(?<!\d)(?:\d{3}\.?\d{3}\.?\d{3}-?\d{2}|\d{2}\.?\d{3}\.?\d{3}/?\d{4}-?\d{2})(?!\d)")
            ? numero : "";
    }

    public static string NomeAprovador(string? titular)
    {
        // O CN pessoal ICP-Brasil pode terminar em dois-pontos e CPF.
        var nome = (titular ?? "").Split(':', 2)[0].Trim();
        return nome.Equals(CertificadoDoSetor.Titular, StringComparison.OrdinalIgnoreCase)
            ? "Setor de Análise e Aprovação de Projetos" : LeitorDadosPrancha.NomeSeguro(nome);
    }

    static DadosRegistroPrancha Criar(string? numero, string? profissional, string? requerente,
        string data, string? titular) => new(Numero(numero), LeitorDadosPrancha.NomeSeguro(profissional),
            LeitorDadosPrancha.NomeSeguro(requerente), data, NomeAprovador(titular));

    internal static void Gravar(PdfDocument pdf, string peticao, string? profissional, string? requerente,
        DateTimeOffset emissao, string titular)
    {
        var dados = Criar(peticao, profissional, requerente, emissao.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), titular);
        pdf.Info.Elements.SetString(Campo, dados.Json());
    }

    internal static DadosRegistroPrancha? Ler(PdfDocument primeira)
    {
        var texto = primeira.Info.Elements.GetString(Campo);
        if (string.IsNullOrEmpty(texto)) return null; // Emissões anteriores ao registro dos campos.
        try
        {
            var d = texto.Length <= 8192 ? JsonSerializer.Deserialize<DadosRegistroPrancha>(texto, JsonSerializerOptions.Web) : null;
            if (d != null && DateOnly.TryParseExact(d.Data, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                return Criar(d.Peticao, d.Profissional, d.Requerente, d.Data, d.Aprovador);
        }
        catch (JsonException) { }
        throw new InvalidDataException("Os dados de aprovação do QR estão incompletos. Confira a primeira via assinada.");
    }
}
