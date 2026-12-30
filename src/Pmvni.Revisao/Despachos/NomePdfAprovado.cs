using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Nome da via privada no Drive. O identificador do arquivo fica fora do nome.</summary>
public static class NomePdfAprovado
{
    public static string Montar(string? processo, string? data, string? requerente)
    {
        var numero = Limpar(Regex.Replace(processo ?? "", @"[/\\]+", "-"), 64, "Processo não informado");
        numero = Regex.Replace(numero, @" *- *", "-");
        var dia = DateOnly.TryParseExact(data?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var aprovacao)
            ? aprovacao.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "Data não informada";
        var nome = Limpar(requerente, 160, "Requerente não informado");
        return $"{numero} - {dia} - {nome}.pdf";
    }

    // Reserva espaço para os três campos e a extensão ao sincronizar a pasta no Windows.
    static string Limpar(string? texto, int limite, string ausente)
    {
        var limpo = Regex.Replace(texto ?? "", @"[\s\p{Cc}\p{Cf}<>:""/\\|?*]+", " ").Trim(' ', '.', '-', '_');
        if (limpo.Length > limite)
        {
            if (char.IsHighSurrogate(limpo[limite - 1])) limite--;
            limpo = limpo[..limite].TrimEnd(' ', '.', '-', '_');
        }
        return limpo.Length == 0 ? ausente : limpo;
    }
}
