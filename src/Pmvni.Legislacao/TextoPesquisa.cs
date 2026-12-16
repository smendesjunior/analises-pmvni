using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.Legislacao;

/// <summary>Regra de caixa e acento da pesquisa: NFD sem marcas combinantes, minúsculas invariantes, hífen suave removido,
/// espaços (inclusive NBSP e quebras de linha) colapsados e pontas aparadas. Trabalha por <see cref="Rune"/> (pares de
/// surrogates, como emoji e letras matemáticas, são um caractere só); um surrogate solto (texto de PDF mal formado) passa
/// sem alteração, nunca é normalizado.</summary>
public static partial class TextoPesquisa
{
    public static string Normalizar(string s) => ComMapa(s).Normalizado;

    /// <summary><c>Origem[i]</c> é o índice (em unidades UTF-16), no texto original, do início do caractere que gerou o i-ésimo
    /// caractere UTF-16 do texto normalizado; <c>Origem.Length == Normalizado.Length</c>.</summary>
    public static (string Normalizado, int[] Origem) ComMapa(string s) => ComMapa(s, busca: false);

    /// <summary>Chave para pesquisa no conteúdo. O catálogo e a identificação de arquivos continuam usando Normalizar.</summary>
    public static string ChaveBusca(string texto) => ComMapa(texto, busca: true).Normalizado;

    static (string Normalizado, int[] Origem) ComMapa(string s, bool busca)
    {
        ArgumentNullException.ThrowIfNull(s);
        var sb = new StringBuilder(s.Length);
        var origem = new List<int>(s.Length);
        for (var j = 0; j < s.Length;)
        {
            var c = s[j];
            if (busca)
            {
                if (c is '\u200B' or '\u2060' or '\uFEFF') { j++; continue; }
                // A extração traz tanto "equipa-\nmentos" quanto "corta-\nfogo". A leitura
                // padronizada pode já ter unido as linhas. O trecho exibido mantém a grafia da fonte.
                if (c is '-' or '‐' or '‑' or '\u00AD' && sb.Length > 0 && char.IsLetter(sb[^1]) &&
                    sb[^1] != 'º' && !(sb[^1] == 'o' && sb.Length > 1 && char.IsDigit(sb[^2])))
                {
                    var k = j + 1;
                    while (k < s.Length && char.IsWhiteSpace(s[k])) k++;
                    if (k < s.Length && char.IsLetter(s[k])) { j = k; continue; }
                }
                if (c is >= 'ﬀ' and <= 'ﬆ')
                {
                    var letras = c.ToString().Normalize(NormalizationForm.FormKD);
                    sb.Append(letras);
                    for (var k = 0; k < letras.Length; k++) origem.Add(j);
                    j++;
                    continue;
                }
                c = c switch { '’' or '‘' or '´' or 'ʼ' => '\'', '²' => '2', '³' => '3', '°' => 'º', _ => c };
            }
            if (char.IsHighSurrogate(c) && j + 1 < s.Length && char.IsLowSurrogate(s[j + 1]))
            {
                AcrescentarRune(sb, origem, new Rune(c, s[j + 1]), j);
                j += 2;
                continue;
            }
            if (char.IsSurrogate(c)) { sb.Append(c); origem.Add(j); j++; continue; } // surrogate solto: como está
            if (c == '­') { j++; continue; }
            if (c < 0x80) Acrescentar(sb, origem, new Rune(char.ToLowerInvariant(c)), j);
            else AcrescentarRune(sb, origem, new Rune(c), j);
            j++;
        }
        if (sb.Length > 0 && sb[^1] == ' ') { sb.Length--; origem.RemoveAt(origem.Count - 1); }
        return (sb.ToString(), origem.ToArray());
    }

    // Só uma consulta por dispositivo usa padrão variável. Demais consultas são literais.
    [GeneratedRegex(@"^(art(?:igo)?\.?|§) *([0-9]{1,6}(?:\.[0-9]{3})*)(?: *º|o\b)?", RegexOptions.CultureInvariant)]
    private static partial Regex Dispositivo();

    internal static IEnumerable<(int Inicio, int Tamanho)> Localizar(string normalizado, string chave)
    {
        if (chave.Length == 0) yield break;
        var rotulo = Dispositivo().Match(chave);
        if (rotulo.Success)
        {
            var prefixo = rotulo.Groups[1].Value == "§" ? "§" : @"(?<![\p{L}\d])art(?:igo)?\.?";
            var numero = rotulo.Groups[2].Value.Replace(".", "");
            var milhar = numero.Length is >= 4 and <= 6 ? numero[..^3] + @"\.?" + numero[^3..] : numero;
            // O ordinal pode ser um "o" separado na extração. Em "Art. 10 O lote" o O já é do corpo.
            var ordinal = numero.Length == 1 ? @"(?: *º| *o\b)?" : @"(?: *º|o\b)?";
            var complemento = chave[rotulo.Length..];
            var resto = numero.Length == 1 && complemento == " o" ? "" : Regex.Escape(complemento);
            var padrao = prefixo + " *" + milhar + @"(?!\d|\.\d{3})" + ordinal + resto;
            foreach (Match alvo in Regex.Matches(normalizado, padrao, RegexOptions.CultureInvariant))
                yield return (alvo.Index, alvo.Length);
            yield break;
        }
        for (var i = normalizado.IndexOf(chave, StringComparison.Ordinal); i >= 0;
            i = normalizado.IndexOf(chave, i + chave.Length, StringComparison.Ordinal))
            yield return (i, chave.Length);
    }

    /// <summary>Ocorrências de uma <see cref="ChaveBusca"/> no texto original, em unidades UTF-16.</summary>
    public static IEnumerable<(int Inicio, int Tamanho)> Ocorrencias(string texto, string chave)
    {
        var (normalizado, mapa) = ComMapa(texto, busca: true);
        foreach (var (inicio, tamanho) in Localizar(normalizado, chave))
        {
            var ultimo = mapa[inicio + tamanho - 1];
            var fim = ultimo + (char.IsSurrogatePair(texto, ultimo) ? 2 : 1);
            while (fim < texto.Length && char.GetUnicodeCategory(texto[fim]) == UnicodeCategory.NonSpacingMark) fim++;
            yield return (mapa[inicio], fim - mapa[inicio]);
        }
    }

    /// <summary>Decompõe (NFD) um caractere válido, tira as marcas combinantes e o hífen suave e põe em minúsculas.</summary>
    static void AcrescentarRune(StringBuilder sb, List<int> origem, Rune r, int j)
    {
        foreach (var d in r.ToString().Normalize(NormalizationForm.FormD).EnumerateRunes())
        {
            if (d.Value == 0x00AD || Rune.GetUnicodeCategory(d) == UnicodeCategory.NonSpacingMark) continue;
            Acrescentar(sb, origem, Rune.ToLowerInvariant(d), j);
        }
    }

    static void Acrescentar(StringBuilder sb, List<int> origem, Rune r, int j)
    {
        if (Rune.IsWhiteSpace(r))
        {
            if (sb.Length == 0 || sb[^1] == ' ') return;
            r = new Rune(' ');
        }
        for (var k = 0; k < r.Utf16SequenceLength; k++) origem.Add(j);
        sb.Append(r.ToString());
    }

    /// <summary>Texto com os espaços (inclusive NBSP e quebras) colapsados num espaço e as pontas aparadas; o resto fica como está.</summary>
    internal static string ColapsarEspacos(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (char.IsWhiteSpace(c)) { if (sb.Length > 0 && sb[^1] != ' ') sb.Append(' '); }
            else sb.Append(c);
        }
        if (sb.Length > 0 && sb[^1] == ' ') sb.Length--;
        return sb.ToString();
    }
}
