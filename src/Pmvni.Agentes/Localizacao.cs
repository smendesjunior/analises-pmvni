using System.Text.Json;

namespace Pmvni.Agentes;

/// <summary>De onde ler as peças. Tudo é injetável (os testes montam pastas inteiras em <c>tests/saida</c>). <paramref name="PastaClaude"/> (a pasta
/// <c>.claude</c> do Claude Code: plugins e credenciais) e <paramref name="PerfilClaude"/> (o <c>.claude.json</c>) só servem para mostrar a conta e achar o
/// plugin analise-claude instalado; null = não ler (o roteiro e os testes nunca leem a conta de verdade).</summary>
public sealed record OpcoesLocalizacao(string LocalAppData, string CodexHome, IReadOnlyList<string> Path, string PastaKit, string? CodexEscolhido,
    string? PastaClaude = null, string? PerfilClaude = null)
{
    public IReadOnlyList<string> KitsAlternativos { get; init; } = [];
    public string? PastaKitAnalise { get; init; }
    /// <summary>2026-12-05: as pastas de instalação do app Codex (pacote OpenAI.Codex da Store). Desde o runtime 26.1205 o app deixou de copiar a
    /// CLI para <c>%LOCALAPPDATA%\OpenAI\Codex\bin</c> (a pasta ficou vazia) e roda o <c>app\resources\codex.exe</c> do próprio pacote, que
    /// também executa fora dele. Lidas do registro do usuário (o Explorer não lista WindowsApps); null = não procurar (testes).</summary>
    public IReadOnlyList<string>? PastasAppCodex { get; init; }
    /// <summary>2026-12-11: a pasta <c>.gemini</c> do usuário (os plugins instalados no Antigravity ficam em <c>config\plugins</c>); null = não
    /// procurar (testes).</summary>
    public string? PastaGemini { get; init; }
    /// <summary>O ambiente real: <c>%LOCALAPPDATA%</c>, <c>CODEX_HOME</c> (ou <c>%USERPROFILE%\.codex</c>), o <c>PATH</c> e o Claude Code
    /// (<c>CLAUDE_CONFIG_DIR</c>, ou <c>%USERPROFILE%\.claude</c> e <c>%USERPROFILE%\.claude.json</c>).</summary>
    public static OpcoesLocalizacao DoAmbiente(string pastaKit, string? codex)
    {
        var home = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(home))
            home = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var perfil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var oneDrive = Environment.GetEnvironmentVariable("OneDriveConsumer") ?? System.IO.Path.Combine(perfil, "OneDrive");
        var configClaude = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var (pastaClaude, perfilClaude) = string.IsNullOrWhiteSpace(configClaude)
            ? (System.IO.Path.Combine(perfil, ".claude"), System.IO.Path.Combine(perfil, ".claude.json"))
            : (configClaude, System.IO.Path.Combine(configClaude, ".claude.json"));
        return new OpcoesLocalizacao(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), home, path, pastaKit, codex, pastaClaude, perfilClaude)
        {
            KitsAlternativos = [Localizacao.KitNaRede, System.IO.Path.Combine(oneDrive, "PMVNI", "SIDNEY JUNIOR", System.IO.Path.GetFileName(Localizacao.KitNaRede))],
            PastasAppCodex = PastasDoPacoteCodex(),
            PastaGemini = System.IO.Path.Combine(perfil, ".gemini"),
        };
    }

    /// <summary>As pastas dos pacotes <c>OpenAI.Codex_*</c> registrados para o usuário (valor <c>PackageRootFolder</c> no repositório do AppModel).</summary>
    static IReadOnlyList<string> PastasDoPacoteCodex()
    {
        if (!OperatingSystem.IsWindows()) return [];
        try
        {
            using var pacotes = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            if (pacotes is null) return [];
            var pastas = new List<string>();
            foreach (var nome in pacotes.GetSubKeyNames())
            {
                if (!nome.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase)) continue;
                using var k = pacotes.OpenSubKey(nome);
                if (k?.GetValue("PackageRootFolder") is string raiz && !string.IsNullOrWhiteSpace(raiz)) pastas.Add(raiz);
            }
            return pastas;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return []; }
    }
}

/// <summary>O que foi achado neste computador. <c>null</c> = não achado.</summary>
public sealed record Pecas(string? Codex, string? Claude)
{
    /// <summary>A pasta da skill do plugin analise-chatgpt achado (no kit, na rede, no OneDrive ou no cache do Codex); null = não achado.</summary>
    public string? AnaliseChatGpt { get; init; }
    public string? VersaoAnaliseChatGpt { get; init; }
    /// <summary>A pasta da skill do plugin analise-claude achado (no kit ou no Claude Code); null = não achado.</summary>
    public string? AnaliseClaude { get; init; }
    public string? VersaoAnaliseClaude { get; init; }
    internal string? FalhaAnaliseClaude { get; init; }
    /// <summary>2026-12-11: o Antigravity CLI (<c>agy.exe</c>, em <c>%LOCALAPPDATA%\agy\bin</c> ou no PATH); null = não achado.</summary>
    public string? Antigravity { get; init; }
    /// <summary>2026-12-11: a pasta da skill do plugin analise-antigravity achado (no kit ou nos plugins do Antigravity); null = não achado.</summary>
    public string? AnaliseAntigravity { get; init; }
    public string? VersaoAnaliseAntigravity { get; init; }
    internal string? SkillDoPlugin(Provedor p) => p switch { Provedor.Claude => AnaliseClaude, Provedor.Antigravity => AnaliseAntigravity, _ => AnaliseChatGpt };
    internal string? VersaoDoPluginAtual(Provedor p) => p switch { Provedor.Claude => VersaoAnaliseClaude, Provedor.Antigravity => VersaoAnaliseAntigravity, _ => VersaoAnaliseChatGpt };
    /// <summary>O programa que roda a análise do provedor (Codex, Claude Code ou agy); null = não achado.</summary>
    internal string? Executavel(Provedor p) => p switch { Provedor.Claude => Claude, Provedor.Antigravity => Antigravity, _ => Codex };
    /// <summary>2026-12-06: a pasta da skill do plugin comparativo-chatgpt (Relatórios › Comparar projetos); null = não achado.</summary>
    public string? ComparativoChatGpt { get; init; }
    public string? VersaoComparativoChatGpt { get; init; }
    /// <summary>2026-12-06: a pasta da skill do plugin comparativo-claude; null = não achado.</summary>
    public string? ComparativoClaude { get; init; }
    public string? VersaoComparativoClaude { get; init; }
    /// <summary>2026-12-21: a pasta da skill do plugin comparativo-antigravity (no kit ou nos plugins do Antigravity); null = não achado.</summary>
    public string? ComparativoAntigravity { get; init; }
    public string? VersaoComparativoAntigravity { get; init; }
    internal string? SkillDoComparativo(Provedor p) => p switch
    {
        Provedor.Claude => ComparativoClaude, Provedor.ChatGpt => ComparativoChatGpt, Provedor.Antigravity => ComparativoAntigravity, _ => null,
    };
    internal string? VersaoDoComparativo(Provedor p) => p switch
    {
        Provedor.Claude => VersaoComparativoClaude, Provedor.ChatGpt => VersaoComparativoChatGpt, Provedor.Antigravity => VersaoComparativoAntigravity, _ => null,
    };
    /// <summary>O programa que roda o comparativo do provedor (Codex, Claude Code ou agy); null = não achado.</summary>
    internal string? ExecutavelDoComparativo(Provedor p) => p switch
    {
        Provedor.Claude => Claude, Provedor.ChatGpt => Codex, Provedor.Antigravity => Antigravity, _ => null,
    };
    public string? Node { get; init; }

    /// <summary>A pasta do Codex (<c>CODEX_HOME</c> ou <c>%USERPROFILE%\.codex</c>): o <c>config.toml</c> que a rota "herdar" lê (<see cref="RotaCodex"/>).</summary>
    public string? CodexHome { get; init; }
}

/// <summary>Onde estão o Codex, o Claude Code, o Node.js e os plugins de análise do kit (desenho §12.4–§12.5). Só lê; nada falha: peça ilegível é
/// peça ausente.</summary>
public static class Localizacao
{
    internal const string KitNaRede = @"\\srv-fileserver\PMVNI\Obras\Engenharia\KIT DE TREINAMENTO DE IA (PMVNI)";

    static Version VersaoComparavel(string? versao) => Version.TryParse(versao?.Split('-', '+')[0], out var v) ? v : new Version(0, 0);

    public static Pecas Ler(OpcoesLocalizacao o)
    {
        var codex = AcharCodex(o);
        var claude = NoPath(o, "claude.exe");

        // Os plugins atuais: analise-chatgpt (Codex) e analise-claude (Claude Code). O antigo plugin "analise" não é mais procurado: um kit que só
        // tem ele fica sem plugin, e a análise pede para atualizar o kit (OrquestradorAnalise.MotivoDoPlugin).
        var cacheKit = Path.Combine(o.CodexHome, "plugins", "cache", "pmvni-kit");
        var nomeChatGpt = OrquestradorAnalise.NomeAnaliseChatGpt;
        string?[] raizes = [o.PastaKitAnalise, .. o.KitsAlternativos];
        var fontes = raizes.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.Combine(p!, "01 - PLUGINS", "plugins", nomeChatGpt));
        var (_, repositorioChatGpt) = MaiorVersao(Path.Combine(cacheKit, nomeChatGpt));
        // 2026-11-28: entre as origens válidas (kit configurado, rede, OneDrive, cache) vale a maior versão; no empate, a ordem acima.
        var (skillChatGpt, versaoChatGpt) = fontes.Append(repositorioChatGpt).Where(p => p is not null)
            .Select(p => (Skill: Path.Combine(p!, "skills", nomeChatGpt), Versao: VersaoInstalada(p)))
            .Where(p => p.Versao is not null && new[] { "SKILL.md", "references/grupos.json", "scripts/resolver-kit.mjs", "scripts/gerar-rpmvni.mjs" }
                .All(arquivo => File.Exists(Path.Combine(p.Skill, arquivo))))
            .OrderByDescending(p => VersaoComparavel(p.Versao)).FirstOrDefault();
        const string nomeClaude = OrquestradorAnalise.NomeAnaliseClaude;
        var fontesClaude = raizes.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.Combine(p!, "01 - PLUGINS", "plugins", nomeClaude));
        if (o.PastaClaude is not null)
            fontesClaude = fontesClaude.Concat(PastasDeVersoes(Path.Combine(o.PastaClaude, "plugins", "cache", "pmvni-local", nomeClaude)));
        var falhasClaude = new List<string>();
        bool RecursosClaude(string skill, string versao)
        {
            // A preparação sempre cria os agentes dos grupos e o auditor a partir destes modelos.
            var pacote = Directory.GetParent(skill)!.Parent!.FullName;
            var faltam = new[] { "SKILL.md", "references/grupos.json", "references/perfil-auditoria.json" }
                .Where(a => !File.Exists(Path.Combine(skill, a)))
                .Concat(new[] { "agents/grupo.md", "agents/auditor.md" }.Where(a => !File.Exists(Path.Combine(pacote, a)))).ToArray();
            if (faltam.Length == 0) return true;
            falhasClaude.Add($"Versão {versao} em {pacote}. Arquivos ausentes ou inacessíveis — {string.Join(", ", faltam)}.");
            return false;
        }
        var (skillClaude, versaoClaude) = fontesClaude
            .Select(p => (Skill: Path.Combine(p, "skills", nomeClaude), Versao: VersaoDoPluginJson(Path.Combine(p, ".claude-plugin", "plugin.json"))))
            .Where(p => Version.TryParse(p.Versao, out var v) && v >= new Version(OrquestradorAnalise.VersaoMinimaAnaliseClaude)
                && RecursosClaude(p.Skill, p.Versao!))
            .OrderByDescending(p => VersaoComparavel(p.Versao)).FirstOrDefault();
        // 2026-12-11: o analise-antigravity, no kit (raízes acima) ou instalado nos plugins do Antigravity (~\.gemini\config\plugins); o manifesto
        // é o plugin.json da raiz do plugin, como o agy lê.
        const string nomeAgy = OrquestradorAnalise.NomeAnaliseAntigravity;
        var fontesAgy = raizes.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => Path.Combine(p!, "01 - PLUGINS", "plugins", nomeAgy));
        if (o.PastaGemini is not null) fontesAgy = fontesAgy.Append(Path.Combine(o.PastaGemini, "config", "plugins", nomeAgy));
        var (skillAgy, versaoAgy) = fontesAgy
            .Select(p => (Skill: Path.Combine(p, "skills", nomeAgy), Versao: VersaoDoPluginJson(Path.Combine(p, "plugin.json"))))
            .Where(p => Version.TryParse(p.Versao, out var v) && v >= new Version(OrquestradorAnalise.VersaoMinimaAnaliseAntigravity)
                && new[] { "SKILL.md", "references/grupos.json", "scripts/delegar.mjs", "scripts/gerar-rpmvni.mjs" }.All(a => File.Exists(Path.Combine(p.Skill, a))))
            .OrderByDescending(p => VersaoComparavel(p.Versao)).FirstOrDefault();
        var node = NoPath(o, "node.exe");
        var (cmpChatGpt, versaoCmpChatGpt) = Comparativo(o, raizes, Provedor.ChatGpt);
        var (cmpClaude, versaoCmpClaude) = Comparativo(o, raizes, Provedor.Claude);
        var (cmpAgy, versaoCmpAgy) = Comparativo(o, raizes, Provedor.Antigravity);
        return new Pecas(codex, claude)
        {
            FalhaAnaliseClaude = skillClaude is null && falhasClaude.Count > 0
                ? "Plugin analise-claude incompleto. Atualize o kit PMVNI. " + string.Join(" ", falhasClaude) : null,
            Antigravity = AcharAntigravity(o), AnaliseAntigravity = skillAgy, VersaoAnaliseAntigravity = versaoAgy,
            CodexHome = o.CodexHome, AnaliseChatGpt = skillChatGpt, VersaoAnaliseChatGpt = versaoChatGpt, AnaliseClaude = skillClaude, VersaoAnaliseClaude = versaoClaude, Node = node,
            ComparativoChatGpt = cmpChatGpt, VersaoComparativoChatGpt = versaoCmpChatGpt, ComparativoClaude = cmpClaude, VersaoComparativoClaude = versaoCmpClaude,
            ComparativoAntigravity = cmpAgy, VersaoComparativoAntigravity = versaoCmpAgy,
        };
    }

    /// <summary>2026-12-06: o plugin do comparativo de projetos (comparativo-chatgpt no Codex, comparativo-claude no Claude Code e, desde
    /// 2026-12-21, comparativo-antigravity no agy), achado nas mesmas origens dos plugins de análise (kit configurado, rede, OneDrive e a
    /// instalação local); vale a maior versão. O manifesto é o que cada programa lê: <c>.codex-plugin</c>, <c>.claude-plugin</c> ou, no agy,
    /// o <c>plugin.json</c> da raiz do plugin.</summary>
    static (string? Skill, string? Versao) Comparativo(OpcoesLocalizacao o, string?[] raizes, Provedor p)
    {
        var nome = OrquestradorComparativo.NomeDoPlugin(p);
        var fontes = raizes.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => Path.Combine(r!, "01 - PLUGINS", "plugins", nome)).ToList();
        // A instalação local: o cache do Codex e o do Claude Code guardam uma pasta por versão; o agy guarda o plugin direto em config\plugins.
        var instalado = p switch
        {
            Provedor.ChatGpt => MaiorVersao(Path.Combine(o.CodexHome, "plugins", "cache", "pmvni-kit", nome)).Pasta,
            Provedor.Claude => o.PastaClaude is null ? null : MaiorVersao(Path.Combine(o.PastaClaude, "plugins", "cache", "pmvni-local", nome)).Pasta,
            Provedor.Antigravity => o.PastaGemini is null ? null : Path.Combine(o.PastaGemini, "config", "plugins", nome),
            _ => throw new ArgumentOutOfRangeException(nameof(p)),
        };
        if (instalado is not null) fontes.Add(instalado);
        var manifesto = p switch
        {
            Provedor.ChatGpt => ".codex-plugin",
            Provedor.Claude => ".claude-plugin",
            Provedor.Antigravity => "",
            _ => throw new ArgumentOutOfRangeException(nameof(p)),
        };
        return fontes
            .Select(f => (Skill: Path.Combine(f, "skills", nome), Versao: VersaoDoPluginJson(Path.Combine(f, manifesto, "plugin.json"))))
            .Where(f => Version.TryParse(f.Versao, out var v) && v >= new Version(OrquestradorComparativo.VersaoMinima)
                && OrquestradorComparativo.ArquivosDaSkill.All(a => File.Exists(Path.Combine(f.Skill, a))))
            .OrderByDescending(f => VersaoComparavel(f.Versao)).FirstOrDefault();
    }

    /// <summary>A versão que o próprio plugin instalado declara (<c>.codex-plugin\plugin.json</c>); null sem o arquivo (vale o nome da pasta).</summary>
    static string? VersaoInstalada(string? pastaPlugin) =>
        pastaPlugin is null ? null : VersaoDoPluginJson(Path.Combine(pastaPlugin, ".codex-plugin", "plugin.json"));

    static bool EhExe(string caminho) => caminho.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>2026-12-11: o Antigravity CLI do instalador oficial (<c>%LOCALAPPDATA%\agy\bin\agy.exe</c>); senão <c>agy.exe</c> no PATH.</summary>
    static string? AcharAntigravity(OpcoesLocalizacao o)
    {
        try
        {
            var oficial = Path.Combine(o.LocalAppData, "agy", "bin", "agy.exe");
            if (File.Exists(oficial)) return oficial;
        }
        catch (ArgumentException) { }
        return NoPath(o, "agy.exe");
    }

    static string? NoPath(OpcoesLocalizacao o, string nome)
    {
        foreach (var dir in o.Path)
        {
            try
            {
                var f = Path.Combine(dir, nome);
                if (File.Exists(f)) return f;
            }
            catch (ArgumentException) { /* entrada inválida no PATH */ }
        }
        return null;
    }

    /// <summary>O escolhido em Ajustes (se não existir, nada: não cai no padrão); senão o mais novo de <c>%LOCALAPPDATA%\OpenAI\Codex\bin\*\codex.exe</c>;
    /// senão o <c>app\resources\codex.exe</c> do app Codex instalado (<see cref="OpcoesLocalizacao.PastasAppCodex"/>); senão <c>codex.exe</c> no PATH. Shims <c>.cmd</c>/<c>.ps1</c> (npm) nunca são executados.</summary>
    static string? AcharCodex(OpcoesLocalizacao o)
    {
        if (!string.IsNullOrWhiteSpace(o.CodexEscolhido))
            return EhExe(o.CodexEscolhido) && File.Exists(o.CodexEscolhido) ? o.CodexEscolhido : null;

        var bin = Path.Combine(o.LocalAppData, "OpenAI", "Codex", "bin");
        try
        {
            if (Directory.Exists(bin))
            {
                var maisNovo = Directory.EnumerateDirectories(bin)
                    .Select(d => Path.Combine(d, "codex.exe"))
                    .Where(File.Exists)
                    .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                    .ThenByDescending(f => f, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (maisNovo is not null) return maisNovo;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        // Sem cópia em bin (runtime 26.1205 em diante): a CLI do próprio app.
        try
        {
            var doApp = (o.PastasAppCodex ?? [])
                .Select(p => Path.Combine(p, "app", "resources", "codex.exe"))
                .Where(File.Exists)
                .OrderByDescending(f => File.GetLastWriteTimeUtc(f))
                .ThenByDescending(f => f, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (doApp is not null) return doApp;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return NoPath(o, "codex.exe");
    }

    static string[] PastasDeVersoes(string pasta)
    {
        try
        {
            return Directory.EnumerateDirectories(pasta).Where(d => Version.TryParse(Path.GetFileName(d), out _)).ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>A maior versão (por <see cref="Version"/>, não por texto) entre as subpastas de nome numérico.</summary>
    internal static (string? Versao, string? Pasta) MaiorVersao(string pasta)
    {
        var melhor = PastasDeVersoes(pasta).MaxBy(d => Version.Parse(Path.GetFileName(d)));
        return (Path.GetFileName(melhor), melhor);
    }

    internal static string? VersaoDaSkill(string skill, Provedor provedor)
    {
        var pacote = Directory.GetParent(skill)?.Parent?.FullName;
        if (pacote is null || !string.Equals(PerfisDoPlugin.SkillDoPacote(pacote, provedor),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(skill)), StringComparison.OrdinalIgnoreCase)) return null;
        var pasta = provedor switch { Provedor.ChatGpt => ".codex-plugin", Provedor.Claude => ".claude-plugin", _ => "" };
        return VersaoDoPluginJson(Path.Combine(pacote, pasta, "plugin.json"));
    }

    static string? VersaoDoPluginJson(string json)
    {
        try
        {
            if (!File.Exists(json)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(json));
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
