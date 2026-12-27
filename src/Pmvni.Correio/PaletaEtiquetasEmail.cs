namespace Pmvni.Correio;

public enum OrigemCorEtiqueta { Anterior, Automatica, Importada, Local }

internal static class PaletaEtiquetasEmail
{
    // A paleta também sugere cores ainda livres ao criar uma etiqueta.
    internal static readonly (string Nome, string Cor)[] Paleta =
    [
        ("Azul", "#2563EB"), ("Esmeralda", "#008660"), ("Violeta", "#7940D4"),
        ("Laranja", "#DE630C"), ("Rosa", "#CF286B"), ("Petróleo", "#008AA3"),
        ("Vermelho", "#CD333C"), ("Oliva", "#669111"), ("Índigo", "#4748C9"),
        ("Âmbar", "#CF8B00"), ("Púrpura", "#AA32B3"), ("Ardósia", "#537E9C")
    ];

    internal static bool Valida(string? cor) => cor is { Length: 7 } && cor[0] == '#' &&
        cor.AsSpan(1).IndexOfAnyExcept("0123456789ABCDEFabcdef") < 0;

    internal static string Sugerir(IEnumerable<Etiqueta> catalogo)
    {
        var usos = catalogo.CountBy(e => e.Cor, StringComparer.OrdinalIgnoreCase).ToDictionary(StringComparer.OrdinalIgnoreCase);
        return Paleta.MinBy(p => usos.GetValueOrDefault(p.Cor)).Cor;
    }

    // A cor acompanha a chave, inclusive fora da página atual. GetHashCode e a
    // posição na lista mudariam de uma sessão ou de uma pesquisa para outra.
    internal static string Automatica(string chave, bool gmail)
    {
        uint hash = 2166136261;
        foreach (char c in chave)
            hash = unchecked((hash ^ (gmail ? c : char.ToUpperInvariant(c))) * 16777619);
        const int baixo = 22, alto = 202, faixa = alto - baixo;
        int matiz = (int)(hash % (6 * faixa));
        int sobe = baixo + matiz % faixa, desce = alto - matiz % faixa;
        var (r, g, b) = (matiz / faixa) switch
        {
            0 => (alto, sobe, baixo), 1 => (desce, alto, baixo),
            2 => (baixo, alto, sobe), 3 => (baixo, desce, alto),
            4 => (sobe, baixo, alto), _ => (alto, baixo, desce)
        };
        return $"#{r:X2}{g:X2}{b:X2}";
    }
}
