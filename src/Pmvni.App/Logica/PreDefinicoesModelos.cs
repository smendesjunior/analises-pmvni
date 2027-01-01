using System.Globalization;
using System.Text.RegularExpressions;
using Pmvni.Agentes;

namespace Pmvni.App;

/// <summary>Uma pré-definição de Ajustes › Modelos da análise: a família de modelos que ela usa em todas as etapas.</summary>
public sealed record PreDefinicaoModelos(string Id, string Nome, string Familia, string Descricao);

/// <summary>Perfis por família, padrão misto do plugin e configuração exata salva localmente por provedor.</summary>
public static class PreDefinicoesModelos
{
    public const string Personalizada = "personalizada";
    public const string Padrao = "padrao";
    public const string Salva = "salva";
    static readonly string[] Etapas = [.. Enumerable.Range(1, 15).Select(i => i.ToString(CultureInfo.InvariantCulture)), "auditoria"];

    internal static bool Completa(IEnumerable<string> etapas) => etapas.ToHashSet(StringComparer.Ordinal).SetEquals(Etapas);

    /// <summary>Uma configuração salva não deve ser convertida silenciosamente para outro modelo ou nível.</summary>
    internal static string? Impedimento(IReadOnlyDictionary<string, (string Modelo, string Esforco)> salva,
        IReadOnlyList<ModeloIa> catalogo, IReadOnlyDictionary<string, (string Modelo, string Esforco)> padroes)
    {
        if (salva.Count == 0) return "Use Salvar atual para guardar uma configuração deste plugin.";
        if (!Completa(salva.Keys)) return "A configuração salva não contém os 15 grupos e a auditoria final.";
        foreach (var (etapa, perfil) in salva)
        {
            var modelo = catalogo.FirstOrDefault(m => m.Id == perfil.Modelo);
            // Sem catálogo, o padrão do kit continua utilizável. Um catálogo confirmado
            // prevalece mesmo quando o perfil salvo coincide com o padrão antigo.
            if ((catalogo.Count == 0 || modelo?.Niveis.Count == 0) && padroes.TryGetValue(etapa, out var padrao) && padrao == perfil) continue;
            if (modelo is null) return $"O modelo {perfil.Modelo} da etapa {etapa} está indisponível.";
            if (!modelo.Niveis.Contains(perfil.Esforco)) return $"O catálogo não confirmou o nível salvo de {perfil.Modelo} na etapa {etapa}.";
        }
        return null;
    }

    static readonly PreDefinicaoModelos[] ChatGpt =
    [
        new("terra", "Terra", "terra", "GPT Terra em todos os grupos e na auditoria final."),
        new("sol", "Sol", "sol", "A mesma distribuição de níveis da Terra, com o GPT Sol, mais forte."),
        new("astra", "Astra", "astra", "A mesma distribuição de níveis da Terra, com o GPT Astra, o mais forte."),
    ];

    static readonly PreDefinicaoModelos[] Claude =
    [
        new("sonnet", "Sonnet", "sonnet", "Sonnet em todos os grupos e na auditoria final."),
        new("opus", "Opus", "opus", "A mesma distribuição de níveis do Sonnet, com o Opus, mais forte."),
        new("fable", "Fable", "fable", "A mesma distribuição de níveis do Sonnet, com o Fable, o mais forte."),
    ];

    static readonly PreDefinicaoModelos[] Antigravity =
    [
        new("carbon", "Carbon", "carbon", "Gemini Carbon em todos os grupos e na auditoria final."),
        new("hydrogen", "Hydrogen", "hydrogen", "A mesma distribuição de níveis do Carbon, com o Gemini Hydrogen, mais forte."),
        new("neon", "Neon", "neon", "A mesma distribuição de níveis do Carbon, com o Gemini Neon."),
    ];

    /// <summary>As pré-definições de família do provedor.</summary>
    public static IReadOnlyList<PreDefinicaoModelos> Do(bool claude) => Do(claude ? Provedor.Claude : Provedor.ChatGpt);

    /// <summary>As pré-definições do provedor (ChatGPT, Claude ou Antigravity).</summary>
    public static IReadOnlyList<PreDefinicaoModelos> Do(Provedor provedor) => provedor switch
    {
        Provedor.Claude => Claude,
        Provedor.Antigravity => Antigravity,
        _ => ChatGpt,
    };

    /// <summary>O nível de cada etapa ("1"…"15" ou "auditoria") nas pré-definições.</summary>
    public static string NivelDaEtapa(string etapa) => etapa switch
    {
        "1" or "2" => "low",
        "auditoria" => "high",
        _ => "medium",
    };

    static readonly string[] OrdemNiveis = ["none", "minimal", "low", "medium", "high", "xhigh", "max", "ultra"];

    /// <summary>O nível que o modelo aceita mais próximo do <paramref name="desejado"/>; no empate, o mais alto. Sem lista, o desejado.</summary>
    public static string NivelProximo(string desejado, IReadOnlyList<string> aceitos)
    {
        if (aceitos.Count == 0 || aceitos.Contains(desejado)) return desejado;
        var alvo = Array.IndexOf(OrdemNiveis, desejado);
        if (alvo < 0) return aceitos[0];
        return aceitos.Where(n => Array.IndexOf(OrdemNiveis, n) >= 0)
            .OrderBy(n => Math.Abs(Array.IndexOf(OrdemNiveis, n) - alvo))
            .ThenByDescending(n => Array.IndexOf(OrdemNiveis, n))
            .FirstOrDefault() ?? aceitos[0];
    }

    static readonly Regex SlugClaude = new(@"^claude-(?<f>[a-z]+)-(?<v>\d+)(?:-(?<s>\d{1,2}))?(?:-(?<d>\d{8}))?$", RegexOptions.CultureInvariant);

    /// <summary>O id mais novo da família entre os do catálogo: "gpt-6.2-sol" (família "sol") ou "claude-opus-5-5" (família "opus");
    /// null se a família não estiver na lista.</summary>
    public static string? MaisNovo(IEnumerable<string> ids, string familia, bool claude) =>
        MaisNovo(ids, familia, claude ? Provedor.Claude : Provedor.ChatGpt);

    static readonly Regex SlugGemini = new(@"^gemini-(?<v>\d+)(?:\.(?<s>\d+))?-(?<f>[a-z]+)$", RegexOptions.CultureInvariant);

    /// <summary>O id mais novo da família no catálogo do provedor; no Antigravity, "gemini-4-carbon" (família "carbon").</summary>
    public static string? MaisNovo(IEnumerable<string> ids, string familia, Provedor provedor)
    {
        if (provedor == Provedor.Antigravity)
            return ids.Select(id => (Id: id, M: SlugGemini.Match(id)))
                .Where(x => x.M.Success && x.M.Groups["f"].Value == familia)
                .OrderByDescending(x => Numero(x.M.Groups["v"].Value))
                .ThenByDescending(x => x.M.Groups["s"].Success ? Numero(x.M.Groups["s"].Value) : -1)
                .Select(x => x.Id).FirstOrDefault();
        if (provedor != Provedor.Claude) return ModelosInstalados.MaisNovo(ids, familia);
        return ids.Select(id => (Id: id, M: SlugClaude.Match(id)))
            .Where(x => x.M.Success && x.M.Groups["f"].Value == familia)
            .OrderByDescending(x => Numero(x.M.Groups["v"].Value))
            .ThenByDescending(x => x.M.Groups["s"].Success ? Numero(x.M.Groups["s"].Value) : -1)
            .ThenBy(x => x.M.Groups["d"].Success ? 1 : 0) // o apelido sem data antes da versão datada
            .ThenByDescending(x => x.M.Groups["d"].Value, StringComparer.Ordinal)
            .Select(x => x.Id).FirstOrDefault();
    }

    static int Numero(string s) => int.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>O modelo e o nível de cada etapa na pré-definição, com o modelo mais novo da família no <paramref name="catalogo"/>;
    /// null quando a família não está nele (a pré-definição fica indisponível).</summary>
    public static IReadOnlyDictionary<string, (string Modelo, string Esforco)>? Perfis(PreDefinicaoModelos pre, IReadOnlyList<ModeloIa> catalogo,
        IEnumerable<string> etapas, bool claude) => Perfis(pre, catalogo, etapas, claude ? Provedor.Claude : Provedor.ChatGpt);

    /// <summary>Como a outra sobrecarga, para qualquer provedor da análise.</summary>
    public static IReadOnlyDictionary<string, (string Modelo, string Esforco)>? Perfis(PreDefinicaoModelos pre, IReadOnlyList<ModeloIa> catalogo,
        IEnumerable<string> etapas, Provedor provedor)
    {
        if (MaisNovo(catalogo.Select(m => m.Id), pre.Familia, provedor) is not { } id) return null;
        var modelo = catalogo.First(m => m.Id == id);
        var niveis = modelo.Niveis.Count > 0 ? modelo.Niveis : CatalogoIa.NiveisPadrao;
        return etapas.ToDictionary(e => e, e => (id, NivelProximo(NivelDaEtapa(e), niveis)));
    }

    /// <summary>A pré-definição que as escolhas de agora reproduzem por inteiro, ou <see cref="Personalizada"/>.</summary>
    public static string Identificar(IReadOnlyDictionary<string, (string Modelo, string Esforco)> atuais, IReadOnlyList<ModeloIa> catalogo, bool claude) =>
        Identificar(atuais, catalogo, claude ? Provedor.Claude : Provedor.ChatGpt);

    /// <summary>Como a outra sobrecarga, para qualquer provedor da análise.</summary>
    public static string Identificar(IReadOnlyDictionary<string, (string Modelo, string Esforco)> atuais, IReadOnlyList<ModeloIa> catalogo,
        Provedor provedor, IReadOnlyDictionary<string, (string Modelo, string Esforco)>? padroes = null,
        IReadOnlyDictionary<string, (string Modelo, string Esforco)>? salva = null)
    {
        if (!Completa(atuais.Keys)) return Personalizada;
        bool Iguais(IReadOnlyDictionary<string, (string Modelo, string Esforco)>? perfis) =>
            perfis?.Count == atuais.Count && atuais.All(p => perfis.TryGetValue(p.Key, out var v) && v == p.Value);
        foreach (var pre in Do(provedor))
            if (Iguais(Perfis(pre, catalogo, Etapas, provedor))) return pre.Id;
        if (Iguais(padroes)) return Padrao;
        return Iguais(salva) ? Salva : Personalizada;
    }
}
