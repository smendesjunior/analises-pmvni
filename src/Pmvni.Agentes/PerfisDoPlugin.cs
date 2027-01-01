using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

internal sealed record PerfilDoPlugin(string Modelo, string Esforco)
{
    public static PerfilDoPlugin Ler(JsonNode item) =>
        new(item["modelo"]?.GetValue<string>() ?? throw new InvalidDataException("Modelo ausente."),
            item["esforco"]?.GetValue<string>() ?? throw new InvalidDataException("Inteligência ausente."));

    public void Aplicar(JsonNode item)
    {
        item["modelo"] = Modelo;
        item["esforco"] = Esforco;
    }
}

internal static class PerfisDoPlugin
{
    static string Arquivo(Provedor provedor) => provedor switch
    {
        Provedor.Claude => "perfis-do-plugin-claude.local.json",
        Provedor.Antigravity => "perfis-do-plugin-antigravity.local.json",
        _ => "perfis-do-plugin.local.json",
    };
    internal const string Auditoria = "auditoria";
    // 2026-11-28: a cópia Claude da execução recebe nome próprio. O analise-claude do kit também fica instalado
    // para o usuário, e dois plugins com o mesmo nome deixavam ambíguos os subagent_type grupo-NN, auditor e grafico.
    internal const string NomeCopiaClaude = "analise-claude-exec";
    static readonly JsonSerializerOptions Opcoes = new() { WriteIndented = true, AllowDuplicateProperties = false };

    static void Validar(string etapa, PerfilDoPlugin? perfil)
    {
        if (string.IsNullOrWhiteSpace(etapa) || perfil is null || string.IsNullOrWhiteSpace(perfil.Modelo) || string.IsNullOrWhiteSpace(perfil.Esforco))
            throw new InvalidDataException("Cada etapa precisa de um modelo e de um nível de inteligência.");
    }

    internal static Dictionary<string, PerfilDoPlugin> Ler(string raiz, Provedor provedor = Provedor.ChatGpt) =>
        LerArquivo(Path.Combine(raiz, Arquivo(provedor)));

    // A pré-definição é uma cópia completa por provedor. Diferentemente das escolhas ativas, inclui os valores iguais ao padrão.
    static string ArquivoSalvo(string raiz, Provedor provedor) => Path.Combine(raiz, "predefinicao-" + Arquivo(provedor));

    internal static Dictionary<string, PerfilDoPlugin> LerPreDefinicao(string raiz, Provedor provedor) =>
        LerArquivo(ArquivoSalvo(raiz, provedor));

    internal static void SalvarPreDefinicao(string raiz, Provedor provedor, IReadOnlyDictionary<string, PerfilDoPlugin> perfis)
    {
        if (perfis.Count != 16 || !perfis.ContainsKey(Auditoria) ||
            Enumerable.Range(1, 15).Any(n => !perfis.ContainsKey(n.ToString(System.Globalization.CultureInfo.InvariantCulture))))
            throw new InvalidDataException("A pré-definição precisa dos 15 grupos e da auditoria final.");
        foreach (var (etapa, perfil) in perfis) Validar(etapa, perfil);
        Directory.CreateDirectory(raiz);
        GravarArquivo(ArquivoSalvo(raiz, provedor), perfis);
    }

    static Dictionary<string, PerfilDoPlugin> LerArquivo(string arquivo)
    {
        try
        {
            var escolhas = JsonSerializer.Deserialize<Dictionary<string, PerfilDoPlugin>>(File.ReadAllBytes(arquivo), Opcoes)
                ?? throw new InvalidDataException("Escolhas de modelos inválidas.");
            foreach (var (etapa, perfil) in escolhas) Validar(etapa, perfil);
            return escolhas;
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        catch (JsonException e) { throw new InvalidDataException("O arquivo de escolhas de modelos é inválido.", e); }
    }

    internal static void Escolher(string raiz, string etapa, PerfilDoPlugin perfil, PerfilDoPlugin padrao, Provedor provedor = Provedor.ChatGpt) =>
        Salvar(raiz, [(etapa, perfil, padrao)], provedor);

    /// <summary>Aplica uma pré-definição inteira em uma única troca de arquivo, mantendo as etapas fora do lote.</summary>
    internal static void EscolherTodos(string raiz, IReadOnlyDictionary<string, PerfilDoPlugin> perfis,
        IReadOnlyDictionary<string, PerfilDoPlugin> padroes, Provedor provedor) =>
        Salvar(raiz, perfis.Select(p => (p.Key, p.Value, padroes.GetValueOrDefault(p.Key))), provedor);

    static void Salvar(string raiz, IEnumerable<(string Etapa, PerfilDoPlugin Perfil, PerfilDoPlugin? Padrao)> alteracoes, Provedor provedor)
    {
        Directory.CreateDirectory(raiz);
        using var trava = new Mutex(false, @"Local\PMVNI.EscolhaDeModelos");
        try { if (!trava.WaitOne(TimeSpan.FromSeconds(2))) throw new IOException("Outra janela está salvando os modelos."); }
        catch (AbandonedMutexException) { }
        try
        {
            var escolhas = Ler(raiz, provedor);
            var mudou = false;
            foreach (var (etapa, perfil, padrao) in alteracoes)
            {
                Validar(etapa, perfil);
                if (padrao is null) throw new InvalidDataException("Falta o perfil padrão da etapa " + etapa + ".");
                Validar(etapa, padrao);
                if (perfil == padrao) mudou |= escolhas.Remove(etapa);
                else if (escolhas.GetValueOrDefault(etapa) != perfil)
                {
                    escolhas[etapa] = perfil;
                    mudou = true;
                }
            }
            if (mudou) GravarArquivo(Path.Combine(raiz, Arquivo(provedor)), escolhas);
        }
        finally { trava.ReleaseMutex(); }
    }

    static void GravarArquivo(string arquivo, IReadOnlyDictionary<string, PerfilDoPlugin> perfis)
    {
        var tmp = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(perfis, Opcoes));
            DiarioAnaliseChatGpt.Trocar(tmp, arquivo);
        }
        finally { File.Delete(tmp); }
    }

    // O registrador de grupos e o gerador do RPMVNI leem as referências relativas à própria skill.
    // A cópia é publicada de uma vez e compartilhada apenas entre as tentativas da mesma execução.
    /// <summary>Recriada: a retomada não achou a cópia desta execução e ela foi refeita a partir do plugin instalado (o texto vai no pedido).</summary>
    internal const string CopiaRecriada = "A cópia do plugin desta execução não foi encontrada e foi recriada a partir do plugin instalado, com os modelos escolhidos agora. "
        + "Aproveite os registros já gravados nesta pasta e confira, nos grupos já concluídos, se o perfil registrado continua o do plano.";

    /// <summary>2026-11-29: modelo dos perfis (grupos, auditoria, gráfica) que o Codex instalado não conhece vira o mais novo da mesma família
    /// no catálogo dele ("gpt-6.1-terra" → "gpt-5.6-terra" quando é esse que o Codex do PC lista). Modelo conhecido ou família ausente: fica.</summary>
    internal static void AjustarAoCodexInstalado(string refs, IReadOnlyList<ModeloCodex> instalados, Action<string>? informar = null)
    {
        bool Ajustar(JsonObject registro, string etapa)
        {
            if (registro["modelo"] == null || registro["esforco"] == null) return false;
            var solicitado = PerfilDoPlugin.Ler(registro);
            var efetivo = ModelosInstalados.Ajustar(solicitado, instalados);
            if (solicitado == efetivo) return false;
            efetivo.Aplicar(registro);
            informar?.Invoke($"{etapa} · {solicitado.Modelo} ({solicitado.Esforco}) substituído por {efetivo.Modelo} ({efetivo.Esforco}) conforme o catálogo da rota.");
            return true;
        }
        var plano = Path.Combine(refs, "grupos.json");
        if (File.Exists(plano))
        {
            var grupos = JsonNode.Parse(File.ReadAllBytes(plano))!.AsArray();
            var mudou = false;
            foreach (var g in grupos.OfType<JsonObject>())
                mudou |= Ajustar(g, $"Grupo {g["id"]}");
            if (mudou) File.WriteAllText(plano, grupos.ToJsonString(Opcoes));
        }
        foreach (var nome in new[] { "perfil-auditoria.json", "perfil-grafica.json" })
        {
            var arquivo = Path.Combine(refs, nome);
            if (!File.Exists(arquivo) || JsonNode.Parse(File.ReadAllBytes(arquivo)) is not JsonObject perfil) continue;
            if (Ajustar(perfil, nome)) File.WriteAllText(arquivo, perfil.ToJsonString(Opcoes));
        }
    }

    internal const string PastaDaCopia = "plugin-da-execucao";

    // O gerador resolve plugin.json a partir de skills/<nome>/scripts. A cópia antiga do Codex continha
    // só a skill na raiz. Numa retomada, publique o pacote dentro dela, preservando os arquivos antigos.
    internal static string PastaDoPacote(string copia, Provedor provedor) =>
        provedor == Provedor.ChatGpt && File.Exists(Path.Combine(copia, "SKILL.md")) ? Path.Combine(copia, "pacote") : copia;

    internal static string SkillDoPacote(string pacote, Provedor provedor) =>
        Path.Combine(pacote, "skills", OrquestradorAnalise.NomeDoPlugin(provedor));

    /// <param name="nomeDaCopia">2026-11-29: a pasta da cópia dentro da execução; a reauditoria com outro provedor usa uma cópia própria
    /// (<see cref="PastaDaCopiaDaReauditoria"/>) e não mexe na da análise.</param>
    internal static string PrepararExecucao(string skill, string pasta, string raizDados, bool retomadaAntiga, Provedor provedor = Provedor.ChatGpt,
        Action<string>? aoRecriar = null, IReadOnlyList<ModeloCodex>? instalados = null, string nomeDaCopia = PastaDaCopia, Action<string>? aoAjustar = null)
    {
        var raiz = Path.Combine(pasta, nomeDaCopia);
        var destino = PastaDoPacote(raiz, provedor);
        var migrarCodex = destino != raiz;
        bool claude = provedor == Provedor.Claude;
        // 2026-12-11: o analise-antigravity também é copiado inteiro (plugin.json na raiz, a skill em skills\analise-antigravity); os perfis
        // escolhidos vão para o grupos.json e o perfil-auditoria.json da cópia, que o scripts/delegar.mjs lê. Não há agentes a configurar.
        bool agy = provedor == Provedor.Antigravity;
        string SkillEm(string pacote) => SkillDoPacote(pacote, provedor);
        var pacoteOriginal = Directory.GetParent(skill)?.Parent?.FullName;
        var pacoteCompleto = claude || agy || (pacoteOriginal is not null
            && string.Equals(Path.TrimEndingDirectorySeparator(skill), SkillEm(pacoteOriginal), StringComparison.OrdinalIgnoreCase));
        var origem = pacoteCompleto ? pacoteOriginal! : skill;
        if (Directory.Exists(destino)) return SkillEm(destino);
        // Uma retomada sem a cópia (apagada, ou de antes das cópias): o ChatGPT usa o plugin instalado como antes; o Claude precisa da cópia
        // com nome próprio (os subagentes dela) e a recria a partir do plugin instalado, avisando no pedido. Nunca para a análise.
        if (retomadaAntiga && !claude && !agy && !migrarCodex) return skill;
        if (retomadaAntiga && !migrarCodex) aoRecriar?.Invoke(CopiaRecriada);
        var relativo = Path.GetRelativePath(origem, pasta);
        if (!Path.IsPathRooted(relativo) && relativo != ".." && !relativo.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("A pasta da execução não pode ficar dentro do plugin de origem.");
        Directory.CreateDirectory(pasta);
        var tmp = Directory.CreateDirectory(Path.Combine(pasta, ".plugin-" + Guid.NewGuid().ToString("N")));
        try
        {
            var baseCopia = pacoteCompleto ? tmp.FullName : SkillEm(tmp.FullName);
            foreach (var arquivo in Directory.EnumerateFiles(origem, "*", SearchOption.AllDirectories))
            {
                var copia = Path.Combine(baseCopia, Path.GetRelativePath(origem, arquivo));
                Directory.CreateDirectory(Path.GetDirectoryName(copia)!);
                File.Copy(arquivo, copia);
            }
            var escolhas = migrarCodex ? new Dictionary<string, PerfilDoPlugin>() : Ler(raizDados, provedor);
            if (claude || escolhas.Count > 0)
            {
                var refs = Path.Combine(SkillEm(tmp.FullName), "references");
                var plano = Path.Combine(refs, "grupos.json");
                var grupos = JsonNode.Parse(File.ReadAllBytes(plano))!.AsArray();
                foreach (var grupo in grupos.OfType<JsonObject>())
                {
                    var id = grupo["id"]!.GetValue<int>();
                    if (escolhas.TryGetValue(id.ToString(System.Globalization.CultureInfo.InvariantCulture), out var perfil)) perfil.Aplicar(grupo);
                    if (claude)
                    {
                        var nome = $"grupo-{id:00}";
                        PrepararAgenteClaude(tmp.FullName, "grupo", nome, PerfilDoPlugin.Ler(grupo)).Gravar();
                        grupo["subagente"] = $"{NomeCopiaClaude}:{nome}";
                    }
                }
                File.WriteAllText(plano, grupos.ToJsonString(Opcoes));
                if (escolhas.TryGetValue(Auditoria, out var auditor))
                {
                    var caminho = Path.Combine(refs, "perfil-auditoria.json");
                    var registro = JsonNode.Parse(File.ReadAllBytes(caminho))!.AsObject();
                    auditor.Aplicar(registro);
                    File.WriteAllText(caminho, registro.ToJsonString(Opcoes));
                }
            }
            if (migrarCodex)
            {
                foreach (var nome in new[] { "grupos.json", "perfil-auditoria.json", "perfil-grafica.json" })
                {
                    var anterior = Path.Combine(raiz, "references", nome);
                    if (File.Exists(anterior)) File.Copy(anterior, Path.Combine(SkillEm(tmp.FullName), "references", nome), true);
                }
            }
            else if (provedor == Provedor.ChatGpt && instalados is { Count: > 0 })
                AjustarAoCodexInstalado(Path.Combine(SkillEm(tmp.FullName), "references"), instalados, aoAjustar ?? aoRecriar);
            if (claude)
            {
                var arquivo = Path.Combine(SkillEm(tmp.FullName), "references", "perfil-auditoria.json");
                PrepararAgenteClaude(tmp.FullName, "auditor", "auditor", PerfilDoPlugin.Ler(JsonNode.Parse(File.ReadAllBytes(arquivo))!)).Gravar();
                RenomearCopiaClaude(tmp.FullName, SkillEm(tmp.FullName));
            }
            // 2026-12-21 (aprendizado do analista): as lições vão só para a cópia da execução (plugin-da-execucao), nunca para o plugin
            // instalado, para o kit nem para a cópia própria da reauditoria.
            if (nomeDaCopia == PastaDaCopia) AprendizadoDaExecucao.EntregarLicoes(raizDados, Path.Combine(SkillEm(tmp.FullName), "references"));
            // A troca falha por instantes quando o OneDrive ou o antivírus ainda seguram a pasta recém-escrita: tenta de novo.
            for (var tentativa = 1; ; tentativa++)
            {
                try { Directory.Move(tmp.FullName, destino); break; }
                catch (Exception e) when (tentativa < 6 && e is IOException or UnauthorizedAccessException && !Directory.Exists(destino))
                { Thread.Sleep(150 * tentativa); }
            }
            return SkillEm(destino);
        }
        finally { if (tmp.Exists && Directory.Exists(tmp.FullName)) Directory.Delete(tmp.FullName, true); }
    }

    /// <summary>A cópia do plugin de outro provedor que a reauditoria prepara na pasta da execução ("plugin-reauditoria-claude").</summary>
    internal static string PastaDaCopiaDaReauditoria(Provedor provedor) => "plugin-reauditoria-" + Provedores.Sufixo(provedor);

    /// <summary>2026-11-29 (reauditoria): grava o perfil escolhido para a auditoria final só na cópia desta execução
    /// (<c>references/perfil-auditoria.json</c>; no Claude também o agente <c>auditor</c>). Os Ajustes não mudam.</summary>
    internal static void DefinirAuditoria(string skillDaCopia, Provedor provedor, PerfilDoPlugin perfil) =>
        DefinirPerfil(skillDaCopia, provedor, perfil, "perfil-auditoria.json", "auditor");

    /// <summary>2026-11-30 (Refazer as vistas): o perfil escolhido para o agente gráfico, só na cópia (<c>references/perfil-grafica.json</c>;
    /// no Claude também o agente <c>grafico</c>).</summary>
    internal static void DefinirGrafica(string skillDaCopia, Provedor provedor, PerfilDoPlugin perfil) =>
        DefinirPerfil(skillDaCopia, provedor, perfil, "perfil-grafica.json", "grafico");

    static void DefinirPerfil(string skillDaCopia, Provedor provedor, PerfilDoPlugin perfil, string nomeArquivo, string agente)
    {
        if (string.IsNullOrWhiteSpace(perfil.Modelo) || !System.Text.RegularExpressions.Regex.IsMatch(perfil.Modelo, @"^[A-Za-z0-9][A-Za-z0-9._:\-]{0,99}$")
            || string.IsNullOrWhiteSpace(perfil.Esforco))
            throw new InvalidDataException("Modelo ou inteligência inválidos para a reauditoria.");
        var arquivo = Path.Combine(skillDaCopia, "references", nomeArquivo);
        var registro = File.Exists(arquivo) && JsonNode.Parse(File.ReadAllBytes(arquivo)) is JsonObject atual ? atual : new JsonObject();
        perfil.Aplicar(registro);
        // Valide também o modelo, o esforço e o cabeçalho Claude antes de alterar a cópia da execução.
        var agenteClaude = provedor == Provedor.Claude
            ? PrepararAgenteClaude(Directory.GetParent(skillDaCopia)!.Parent!.FullName, agente, agente, perfil)
            : null;
        File.WriteAllText(arquivo, registro.ToJsonString(Opcoes));
        agenteClaude?.Gravar();
    }

    // Nome do plugin da cópia, usado como prefixo dos subagent_type. Cópias gravadas antes de 2026-11-28 mantêm "analise-claude".
    internal static string NomeDaCopiaClaude(string skillDaCopia)
    {
        try
        {
            var manifesto = Path.Combine(Directory.GetParent(skillDaCopia)!.Parent!.FullName, ".claude-plugin", "plugin.json");
            return JsonNode.Parse(File.ReadAllBytes(manifesto))?["name"]?.ToString() is NomeCopiaClaude ? NomeCopiaClaude : OrquestradorAnalise.NomeAnaliseClaude;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return OrquestradorAnalise.NomeAnaliseClaude;
        }
    }

    static void RenomearCopiaClaude(string pacote, string skill)
    {
        var manifesto = Path.Combine(pacote, ".claude-plugin", "plugin.json");
        var registro = JsonNode.Parse(File.ReadAllBytes(manifesto))!.AsObject();
        registro["name"] = NomeCopiaClaude;
        File.WriteAllText(manifesto, registro.ToJsonString(Opcoes));
        // As instruções da skill citam os subagentes pelo nome do plugin; na cópia apontam para os agentes dela.
        foreach (var texto in Directory.EnumerateFiles(skill, "*.md", SearchOption.AllDirectories))
        {
            var original = File.ReadAllText(texto);
            var trocado = original.Replace(OrquestradorAnalise.NomeAnaliseClaude + ":", NomeCopiaClaude + ":", StringComparison.Ordinal);
            if (trocado != original) File.WriteAllText(texto, trocado);
        }
    }

    sealed record AgenteClaude(string Arquivo, string[] Linhas)
    {
        public void Gravar() => File.WriteAllLines(Arquivo, Linhas);
    }

    static AgenteClaude PrepararAgenteClaude(string pacote, string baseAgente, string nome, PerfilDoPlugin perfil)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(perfil.Modelo, @"^claude-[a-z0-9][a-z0-9.-]*$")
            || perfil.Esforco is not ("low" or "medium" or "high" or "xhigh" or "max"))
            throw new InvalidDataException($"Perfil Claude inválido para {nome}.");
        var agentes = Path.Combine(pacote, "agents");
        var linhas = File.ReadAllLines(Path.Combine(agentes, baseAgente + ".md"));
        int fim = linhas.FirstOrDefault() == "---" ? Array.IndexOf(linhas, "---", 1) : -1;
        if (fim < 1) throw new InvalidDataException("Cabeçalho do agente Claude inválido.");
        void Definir(string campo, string valor)
        {
            var i = Array.FindIndex(linhas, 1, fim - 1, l => l.StartsWith(campo + ":", StringComparison.Ordinal));
            if (i < 0) throw new InvalidDataException($"Campo {campo} ausente no agente {baseAgente}.");
            linhas[i] = campo + ": " + valor;
        }
        Definir("name", nome);
        Definir("model", perfil.Modelo);
        Definir("effort", perfil.Esforco);
        return new(Path.Combine(agentes, nome + ".md"), linhas);
    }
}
