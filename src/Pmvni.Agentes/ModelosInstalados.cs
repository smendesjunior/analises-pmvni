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
            return Slugs(doc.RootElement);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    static readonly Dictionary<string, (DateTime Lida, IReadOnlyList<string> Slugs)> daRota = new();

    /// <summary>2026-11-30: os modelos que a conta oferece <b>pela rota da análise</b> (<c>codex debug models</c> com o provedor da rota).
    /// O <c>models_cache.json</c> é do provedor do config.toml: com o Codex-LB ali, ele só lista os 5.x, enquanto a análise roda pela
    /// OpenAI direta, que oferece os 6.x. Guarda por 30 minutos; sem rota, vale o <see cref="Codex"/>; com rota e sem Codex ou sem resposta, lista vazia (nada é ajustado).</summary>
    public static IReadOnlyList<string> DaRota(string? exe, string? codexHome, string? rota)
    {
        if (string.IsNullOrWhiteSpace(rota)) return Codex(codexHome);
        // Com rota, o models_cache.json (do provedor do config.toml) não serve: sem Codex ou sem resposta, lista vazia (nada é ajustado).
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) return [];
        var chave = exe + "|" + codexHome + "|" + rota;
        lock (daRota)
            if (daRota.TryGetValue(chave, out var guardada) && DateTime.UtcNow - guardada.Lida < TimeSpan.FromMinutes(30)) return guardada.Slugs;
        // 2026-11-30: a resposta da conta já veio incompleta (sem os 6.2); duas leituras ao mesmo tempo, unidas.
        var duas = new[] { Task.Run(() => LerDaRota(exe, codexHome, rota)), Task.Run(() => LerDaRota(exe, codexHome, rota)) };
        Task.WaitAll(duas);
        IReadOnlyList<string> lidos = [.. duas[0].Result, .. duas[1].Result.Except(duas[0].Result)];
        if (lidos.Count == 0) return [];
        lock (daRota) daRota[chave] = (DateTime.UtcNow, lidos);
        return lidos;
    }

    static IReadOnlyList<string> LerDaRota(string exe, string? codexHome, string rota)
    {
        try
        {
            var viaCmd = exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
            var si = new System.Diagnostics.ProcessStartInfo(viaCmd ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : exe)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                RedirectStandardInput = true, StandardOutputEncoding = System.Text.Encoding.UTF8,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            };
            if (viaCmd) { si.ArgumentList.Add("/d"); si.ArgumentList.Add("/c"); si.ArgumentList.Add(exe); }
            foreach (var a in RotaCodex.ArgumentosConta(rota)) si.ArgumentList.Add(a);
            si.ArgumentList.Add("debug");
            si.ArgumentList.Add("models");
            if (!string.IsNullOrWhiteSpace(codexHome)) si.Environment["CODEX_HOME"] = codexHome;
            using var p = System.Diagnostics.Process.Start(si);
            if (p is null) return [];
            p.StandardInput.Close();
            _ = p.StandardError.ReadToEndAsync();
            var saida = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(40_000)) { try { p.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { } return []; }
            return Slugs(saida.GetAwaiter().GetResult());
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { return []; }
    }

    /// <summary>Os slugs de uma resposta no formato do catálogo do Codex (objeto com <c>models</c> ou lista).</summary>
    internal static IReadOnlyList<string> Slugs(string json)
    {
        // O CLI pode escrever avisos como "[WARN] ..." antes do catálogo, que pode ocupar várias linhas.
        var posicao = 0;
        while (posicao < json.Length)
        {
            var inicio = json.IndexOfAny(['{', '['], posicao);
            if (inicio < 0) return [];
            try
            {
                using var doc = JsonDocument.Parse(json.AsMemory(inicio));
                return Slugs(doc.RootElement);
            }
            catch (JsonException)
            {
                var fimDaLinha = json.IndexOf('\n', inicio);
                if (fimDaLinha < 0) return [];
                posicao = fimDaLinha + 1;
            }
        }
        return [];
    }

    static IReadOnlyList<string> Slugs(JsonElement raiz)
    {
        var lista = raiz.ValueKind == JsonValueKind.Object && raiz.TryGetProperty("models", out var modelos) ? modelos : raiz;
        if (lista.ValueKind != JsonValueKind.Array) return [];
        var nomes = new List<string>();
        foreach (var item in lista.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("slug", out var slug)
                && slug.ValueKind == JsonValueKind.String && slug.GetString() is { Length: > 0 } nome)
                nomes.Add(nome);
        return nomes;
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
