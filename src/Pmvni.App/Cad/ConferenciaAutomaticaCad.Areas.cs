using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.App.Cad;

// A leitura do quadro precisa distinguir os rótulos e as unidades antes de comparar com a geometria.
internal static partial class ConferenciaAutomaticaCad
{
    static readonly Regex NumeroNaLinha = new(@"(?<![\d.,M^])(?<n>\d{1,3}(?:\.\d{3})+(?:,\d+)?|\d+(?:[.,]\d+)?)(?![\d])\s*(?<u>(?:[CMK]?M(?:²|2|\^2|³|3|\^3)?|HA)(?![A-Z0-9])|%)?", RegexOptions.CultureInvariant);

    /// <summary>O texto para comparar com os rótulos: maiúsculas e sem acentos, com o MESMO comprimento do original (cada letra acentuada
    /// vira a letra-base), para os índices de um valerem no outro.</summary>
    internal static string Normal(string s) => string.Create(s.Length, s, static (destino, texto) =>
    {
        for (var i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            destino[i] = c < LetrasLatinas.Length ? LetrasLatinas[c] : LetraBase(c);
        }
    });

    // A mesma conversão atende textos do DWG e páginas inteiras das leis. A faixa mais usada só é decomposta uma vez.
    static readonly char[] LetrasLatinas = Enumerable.Range(0, 256).Select(i => LetraBase((char)i)).ToArray();

    static char LetraBase(char c)
    {
        if (char.IsAscii(c)) return char.ToUpperInvariant(c);
        if (char.IsSurrogate(c)) return c;
        var decomposto = c.ToString().Normalize(NormalizationForm.FormD);
        foreach (var letra in decomposto)
            if (CharUnicodeInfo.GetUnicodeCategory(letra) != UnicodeCategory.NonSpacingMark) return char.ToUpperInvariant(letra);
        return c;
    }

    /// <summary>O texto com os acentos compostos (um caractere por letra acentuada). Texto com caractere inválido fica como veio.</summary>
    static string Composto(string s)
    {
        try { return s.Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { return s; }
    }

    /// <summary>"1.234,56" → 1234.56; "360,00" → 360; "12.5" → 12.5. null se não for número.</summary>
    internal static double? LerNumero(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        s = Regex.IsMatch(s, @"^\d{1,3}(\.\d{3})+(,\d+)?$") ? s.Replace(".", "", StringComparison.Ordinal).Replace(',', '.') : s.Replace(',', '.');
        return double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v >= 0 ? v : null;
    }

    internal sealed record TipoDeArea(string Chave, bool Indice, Func<string, string> Rotulo);

    /// <summary>O que a linha declara, pelo rótulo (texto já em <see cref="Normal"/>): uma área (terreno, construída, projeção,
    /// permeável, computável, pavimento…) ou um índice (TO, CA, TP). null = não é linha de quadro de áreas.</summary>
    internal static TipoDeArea? RotuloDeArea(string normal)
    {
        static string DaPrancha(string original)
        {
            // O rótulo como está na prancha: o texto antes do número, sem pontuação no fim.
            var m = Regex.Match(original, @"[:=]|\d");
            var r = (m.Success && m.Index > 2 ? original[..m.Index] : original).Trim(' ', ':', '=', '-', '–', '.', '(');
            return r.Length > 60 ? r[..60] : r;
        }
        if (Regex.IsMatch(normal, @"^(?:TAXA\s+DE\s+OCUPACAO|T\.?\s?O\.?(?![A-Z0-9]))")) return new("to", true, _ => "Taxa de ocupação");
        if (Regex.IsMatch(normal, @"^(?:TAXA\s+DE\s+PERMEABILIDADE|T\.?\s?P\.?(?![A-Z0-9]))")) return new("tp", true, _ => "Taxa de permeabilidade");
        if (Regex.IsMatch(normal, @"^(?:COEFICIENTE\s+DE\s+APROVEITAMENTO|C\.?\s?A\.?(?![A-Z0-9]))")) return new("ca", true, _ => "Coeficiente de aproveitamento");
        if (!Regex.IsMatch(normal, @"^AREA(?![A-Z0-9])")) return null;
        if (Regex.IsMatch(normal, @"IMPERMEA|NAO[\s_.-]*(?:PERMEA|COMPUTA)")) return new("outra", false, DaPrancha);
        if (normal.Contains("PERMEAVEL", StringComparison.Ordinal)) return new("permeavel", false, _ => "Área permeável");
        if (normal.Contains("PROJECAO", StringComparison.Ordinal)) return new("projecao", false, _ => "Área de projeção");
        if (normal.Contains("COMPUTAVEL", StringComparison.Ordinal)) return new("computavel", false, _ => "Área computável");
        if (Regex.IsMatch(normal, @"PAVIMENTO|\bPAV\b|TERREO|SUPERIOR|SUBSOLO|COBERTURA|MEZANINO|PILOTIS|\bTIPO\b")) return new("pavimento", false, DaPrancha);
        if (Regex.IsMatch(normal, @"CONSTRUIDA|CONSTRUCAO|CONSTRUIR|EDIFICADA")) return new("construida", false, DaPrancha);
        if (Regex.IsMatch(normal, @"\b(?:TERRENO|LOTE)\b")) return new("terreno", false, _ => "Área do terreno");
        if (Regex.IsMatch(normal, @"\bTOTAL\b")) return new("construida", false, DaPrancha);
        return new("outra", false, DaPrancha);
    }

    /// <summary>O coeficiente é adimensional. "TO = 0,20" sem "%" pode ser 0,2 % ou 20 %.</summary>
    internal static double? SemTaxaAmbigua(TipoDeArea tipo, double? numero, string texto) => tipo.Chave switch
    {
        "ca" when texto.Contains('%') => null,
        "to" or "tp" when numero is > 0 and <= 1 && !texto.Contains('%') => null,
        _ => numero,
    };

    // "2º PAVIMENTO", "2O PAV." e "BLOCO 3A" são rótulos, não medidas.
    static bool OrdinalDaArea(string normal, Match m)
    {
        if (m.Groups["u"].Length > 0 || m.Groups["n"].Length > 2 || !m.Groups["n"].Value.All(char.IsAsciiDigit)) return false;
        var fim = m.Groups["n"].Index + m.Groups["n"].Length;
        return fim < normal.Length && (char.IsLetter(normal[fim]) || normal[fim] is 'º' or '°' or 'ª');
    }

    /// <summary>Uma medida ambígua ou incompatível não pode ser substituída pelo valor de outra linha.</summary>
    internal static bool RotuloSemMedida(string normal) =>
        !RestricaoOuUnidadeIncompativel(normal, RotuloDeArea(normal)?.Indice == true) &&
        NumeroNaLinha.Matches(normal).All(m => OrdinalDaArea(normal, m));

    static bool MedidaDeArea(string normal) =>
        Regex.IsMatch(normal, @"(?<![A-Z])(?:[CDMK]?M(?:²|2|\^2)|HA|HECTARES?)(?![A-Z0-9])");

    // A linha pode definir o limite urbanístico ou trazer a unidade no cabeçalho, antes do número.
    static bool RestricaoOuUnidadeIncompativel(string normal, bool indice)
    {
        if (Regex.IsMatch(normal, @"[<>≤≥]|\b(?:MIN(?:IM[OA]S?)?|MAX(?:IM[OA]S?)?|LIMITES?|EXIGID[AO]S?|PERMITID[AO]S?|OBRIGATORI[AO]S?|ADMISSIVE(?:L|IS))\b")) return true;
        if (Regex.IsMatch(normal, @"(?<![A-Z])(?:[CDMK]M(?:²|2|\^2|³|3|\^3)?|HA|HECTARES?|M(?:³|3|\^3))(?![A-Z0-9])")) return true;
        return indice ? Regex.IsMatch(normal, @"(?<![A-Z])M(?:²|2|\^2)?(?![A-Z0-9])")
                      : normal.Contains('%') || Regex.IsMatch(normal, @"[\[(]\s*M\s*[\])]");
    }

    /// <summary>Prioriza uma única medida com unidade compatível. Sem unidade aceita só um valor inequívoco, exceto ordinais.</summary>
    internal static double? NumeroDaArea(string normal, bool indice)
    {
        if (RestricaoOuUnidadeIncompativel(normal, indice)) return null;
        if (Regex.IsMatch(normal, @"(?<![A-Z0-9])[-−]\d|−\s*\d|[:=]\s*-\s*\d")) return null;
        // Não tome o último termo de uma conta ou faixa como a área declarada.
        if (Regex.IsMatch(normal, @"\d\s*(?:M(?:²|2|\^2)|%)?\s*(?:[X×*/÷+–−-]|\bA(?:TE)?\b)\s*\d")) return null;
        foreach (Match valor in Regex.Matches(normal, @"\d+(?:[.,]\d+){2,}"))
            if (LerNumero(valor.Value) is null) return null;
        // "1 234,56 M²" é milhar quando o número abre a linha, segue ":" ou "=", ou vem depois de um rótulo de área.
        // "PAVIMENTO 2 120,00 M²" continua sendo o pavimento 2.
        normal = Regex.Replace(normal,
            @"(?<=(?:^|[:=]|AREA|TOTAL|TERRENO|CONSTRUIDA|PERMEAVEL|COMPUTAVEL|PROJECAO|OCUPADA)\s?)(?<![\d.,])\d{1,3}(?:[   ]\d{3})+(?=(?:,\d+)?\s*(?:M²|M2|M\^2))",
            m => Regex.Replace(m.Value, @"\D", ""));
        var achados = NumeroNaLinha.Matches(normal).Where(m => LerNumero(m.Groups["n"].Value) is not null && !OrdinalDaArea(normal, m)).ToList();
        if (achados.Count == 0) return null;
        var compativeis = achados.Where(m => indice ? m.Groups["u"].Value == "%" : m.Groups["u"].Value is "M²" or "M2" or "M^2").ToList();
        if (compativeis.Count == 1) return LerNumero(compativeis[0].Groups["n"].Value);
        return achados.Count == 1 && !achados[0].Groups["u"].Success ? LerNumero(achados[0].Groups["n"].Value) : null;
    }
}
