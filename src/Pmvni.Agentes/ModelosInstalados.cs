using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

/// <summary>2026-11-29: os modelos do Codex instalado no computador (<c>&lt;CODEX_HOME&gt;\models_cache.json</c>, que o próprio Codex mantém).
/// O coordenador e os perfis usam a família (terra, sol, luna) na versão mais nova que o Codex deste PC conhece, em vez de um nome fixo que
/// ele pode não ter ("Model metadata for … not found").</summary>
public static class ModelosInstalados
{
    static readonly Regex Familia = new(@"^gpt-(?<v>\d+(?:\.\d+)*)-(?<f>[a-z]+)$", RegexOptions.CultureInvariant);

    /// <summary>Os slugs do catálogo do Codex, na ordem do arquivo; vazio sem arquivo ou ilegível.</summary>
    public static IReadOnlyList<string> Codex(string? codexHome)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(codexHome)) return [];
            var arquivo = Path.Combine(codexHome, "models_cache.json");
            if (!File.Exists(arquivo)) return [];
            using var doc = JsonDocument.Parse(File.ReadAllBytes(arquivo));
            var lista = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement
                : doc.RootElement.TryGetProperty("models", out var m) ? m : default;
            if (lista.ValueKind != JsonValueKind.Array) return [];
            return lista.EnumerateArray().Select(x => x.TryGetProperty("slug", out var s) ? s.GetString() : null)
                .OfType<string>().Where(s => s.Length > 0).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// <summary>O modelo mais novo da família (<paramref name="familia"/> = "terra", "sol"…) entre <paramref name="slugs"/>; null se não houver.</summary>
    public static string? MaisNovo(IEnumerable<string> slugs, string familia) => slugs
        .Select(s => (Slug: s, M: Familia.Match(s)))
        .Where(x => x.M.Success && x.M.Groups["f"].Value == familia)
        .OrderByDescending(x => Versao(x.M.Groups["v"].Value))
        .Select(x => x.Slug).FirstOrDefault();

    /// <summary>A família de um slug ("gpt-6.1-terra" → "terra"); null se não seguir o padrão.</summary>
    public static string? FamiliaDe(string slug) => Familia.Match(slug) is { Success: true } m ? m.Groups["f"].Value : null;

    static Version Versao(string v)
    {
        var partes = v.Split('.').Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToList();
        while (partes.Count < 2) partes.Add(0);
        return new Version(partes[0], partes[1], partes.Count > 2 ? partes[2] : 0);
    }
}
