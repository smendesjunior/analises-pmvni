using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni;

/// <summary>Identidade de um processo para comparar pastas, linhas e capas. A grafia apresentada ao usuário fica na origem.</summary>
public readonly record struct ProtocoloProcesso
{
    public string Identificador { get; }
    public int Ano { get; }
    public int? Numero { get; }

    public ProtocoloProcesso(string identificador, int ano)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identificador);
        identificador = identificador.Trim();
        Numero = NumeroDe(identificador);
        Identificador = Numero?.ToString(CultureInfo.InvariantCulture) ?? identificador.ToUpperInvariant();
        Ano = ano;
    }

    // Ponto é separador de milhar só quando todos os grupos têm o tamanho correto.
    public static int? NumeroDe(string identificador)
    {
        if (identificador.Contains('.') && Regex.IsMatch(identificador, @"\A[0-9]{1,3}(?:\.[0-9]{3})+\z"))
            identificador = identificador.Replace(".", "");
        return int.TryParse(identificador, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : null;
    }

    public static ProtocoloProcesso? Ler(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        // O identificador livre pode conter barras. O ano precisa encerrar o valor completo.
        var valor = texto.Trim();
        var barra = valor.LastIndexOf('/');
        if (barra > 0 && valor[..barra].Trim() is { Length: > 0 } id)
        {
            var ano = valor[(barra + 1)..].Trim();
            if (ano.Length == 4 && int.TryParse(ano, NumberStyles.None, CultureInfo.InvariantCulture, out var a) && a is >= 1900 and <= 2099)
                return new(id, a);
        }
        // Capas antigas também separam número e ano com um hífen ou um espaço.
        var m = Regex.Match(valor, @"\A([0-9.]+)\s*(?:-|\s)\s*((?:19|20)[0-9]{2})\z");
        return m.Success && NumeroDe(m.Groups[1].Value) is not null
            ? new(m.Groups[1].Value, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) : null;
    }

    public override string ToString() => FormattableString.Invariant($"{Identificador}/{Ano}");
}
