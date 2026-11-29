using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.App;

/// <summary>As opções do menu da prancha na janela da figura (docs/esbocos-janela/5-figura.png): a prancha sugerida de cada PDF do
/// processo (<see cref="RecortePrancha.SugerirPrancha"/>) e as pranchas já usadas nas figuras, sem repetição e em ordem natural
/// ("ARQ 2" antes de "ARQ 10"). O menu é editável: uma prancha fora da lista ainda pode ser digitada.</summary>
public static partial class PranchasDaFigura
{
    static readonly CompareInfo Comparador = CultureInfo.GetCultureInfo("pt-BR").CompareInfo;

    public static IReadOnlyList<string> Opcoes(string? pmvrel, IEnumerable<string?> pranchasExistentes)
    {
        var doProcesso = string.IsNullOrWhiteSpace(pmvrel) ? [] : RecortePrancha.PdfsDoProcesso(pmvrel).Select(RecortePrancha.SugerirPrancha);
        return doProcesso.Concat(pranchasExistentes)
            .Select(x => x?.Trim() ?? "")
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(Comparer<string>.Create(Comparar))
            .ToList();
    }

    [GeneratedRegex(@"[0-9]+|[^0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Pedacos();

    /// <summary>Ordem natural: os trechos de números se comparam pelo valor; os de letras, sem diferenciar maiúsculas.</summary>
    static int Comparar(string a, string b)
    {
        var pa = Pedacos().Matches(a);
        var pb = Pedacos().Matches(b);
        for (var i = 0; i < Math.Min(pa.Count, pb.Count); i++)
        {
            var (x, y) = (pa[i].Value, pb[i].Value);
            var c = char.IsAsciiDigit(x[0]) && char.IsAsciiDigit(y[0])
                ? decimal.Parse(x, CultureInfo.InvariantCulture).CompareTo(decimal.Parse(y, CultureInfo.InvariantCulture))
                : Comparador.Compare(x, y, CompareOptions.IgnoreCase);
            if (c != 0) return c;
        }
        return pa.Count != pb.Count ? pa.Count.CompareTo(pb.Count) : string.CompareOrdinal(a, b);
    }
}
