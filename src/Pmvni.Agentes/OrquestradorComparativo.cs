using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

/// <summary>O modelo e a inteligência da IA do comparativo (Ajustes › Modelos da análise › Comparativo de projetos).</summary>
public sealed record PerfilComparativo(string Modelo, string Esforco);

/// <summary>2026-12-06: as escolhas do comparativo em Ajustes: o plugin (ChatGPT ou Claude) e o perfil de cada um. Ficam em
/// <c>comparativo.local.json</c> na pasta de dados do app, à parte dos perfis da análise técnica.</summary>
public static class AjustesDoComparativo
{
    const string Arquivo = "comparativo.local.json";
    static readonly JsonSerializerOptions Opcoes = new() { WriteIndented = true };

    public static PerfilComparativo Padrao(Provedor p) => p == Provedor.Claude
        ? new(OrquestradorComparativo.ModeloPadraoClaude, "medium")
        : new(OrquestradorComparativo.ModeloPadraoChatGpt, "medium");

    static JsonObject Ler(string raiz)
    {
        try { return JsonNode.Parse(File.ReadAllBytes(Path.Combine(raiz, Arquivo))) as JsonObject ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }

    /// <summary>O plugin escolhido (padrão: ChatGPT).</summary>
    public static Provedor Plugin(string raiz) => Provedores.DoSufixo(Ler(raiz)["plugin"]?.ToString()) ?? Provedor.ChatGpt;

    /// <summary>O perfil escolhido para o plugin; sem escolha válida, o <see cref="Padrao"/>.</summary>
    public static PerfilComparativo Perfil(string raiz, Provedor p)
    {
        var o = Ler(raiz)[Provedores.Sufixo(p)] as JsonObject;
        var modelo = o?["modelo"]?.ToString();
        var esforco = o?["esforco"]?.ToString();
        return modelo is not null && esforco is not null && OrquestradorComparativo.PerfilValido(p, new(modelo, esforco)) ? new(modelo, esforco) : Padrao(p);
    }

    public static void EscolherPlugin(string raiz, Provedor p) => Gravar(raiz, o => o["plugin"] = Provedores.Sufixo(p));

    public static void EscolherPerfil(string raiz, Provedor p, PerfilComparativo perfil) => Gravar(raiz, o =>
    {
        if (perfil == Padrao(p)) o.Remove(Provedores.Sufixo(p));
        else o[Provedores.Sufixo(p)] = new JsonObject { ["modelo"] = perfil.Modelo, ["esforco"] = perfil.Esforco };
    });

    static void Gravar(string raiz, Action<JsonObject> mudar)
    {
        Directory.CreateDirectory(raiz);
        using var trava = new Mutex(false, @"Local\PMVNI.AjustesDoComparativo");
        try { if (!trava.WaitOne(TimeSpan.FromSeconds(2))) throw new IOException("Outra janela está salvando os ajustes do comparativo."); }
        catch (AbandonedMutexException) { }
        try
        {
            var o = Ler(raiz);
            mudar(o);
            var arquivo = Path.Combine(raiz, Arquivo);
            var tmp = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, o.ToJsonString(Opcoes));
                File.Move(tmp, arquivo, true);
            }
            finally { File.Delete(tmp); }
        }
        finally { trava.ReleaseMutex(); }
    }
}

/// <summary>Tudo o que um comparativo precisa: o plugin, as peças achadas, a pasta de dados do app e os dados do pedido.</summary>
public sealed record PedidoComparativo(Provedor Provedor, Pecas Pecas, string RaizDados, DadosDoComparativo Dados)
{
    /// <summary>ChatGPT: a rota escolhida em Ajustes (<c>herdar</c>, <c>openai</c> ou <c>codex-lb</c>).</summary>
    public string? RotaCodex { get; init; }
    /// <summary>O kit dos Ajustes (vai em <see cref="AmbienteFilho.VariavelKit"/>).</summary>
    public string? PastaKitSessao { get; init; }
    /// <summary>null = o perfil escolhido em Ajustes (<see cref="AjustesDoComparativo.Perfil"/>).</summary>
    public PerfilComparativo? Perfil { get; init; }
}

/// <summary><c>Situacao</c>: <c>concluida</c> (a IA entregou), <c>sem_resultado</c> (o relatório saiu sem o resultado da IA, com o motivo) ou
/// <c>cancelada</c>. Fora o cancelamento, <c>Dados</c> sempre aponta o dados.json do relatório.</summary>
public sealed record FimComparativo(string Situacao, string? Dados, string Resultado, string? Mensagem, string Pasta);

/// <summary>2026-12-06 (Relatórios › Comparar projetos): roda o plugin do comparativo (comparativo-chatgpt no Codex ou comparativo-claude no
/// Claude Code) sobre os arquivos dos dois projetos e monta o relatório comparativo (<see cref="ModeloComparativo"/>). Só IA: o Editor não
/// compara nada; ele prepara a pasta, chama a IA, lê o <c>comparacao.json</c> e monta o dados.json. Nada impede o relatório: sem a entrega
/// da IA, o relatório sai inconclusivo com o motivo.</summary>
public sealed class OrquestradorComparativo
{
    public const string NomeChatGpt = "comparativo-chatgpt";
    public const string NomeClaude = "comparativo-claude";
    public const string VersaoMinima = "1.0.0";
    internal const string ModeloPadraoChatGpt = "gpt-6.1-terra";
    internal const string ModeloPadraoClaude = "claude-sonnet-5-5";
    internal const string NomeCopiaClaude = "comparativo-claude-exec";
    internal const string PastaDaCopia = "plugin-da-execucao";
    internal const string ArquivoEntrada = "entrada-comparativo.json";
    internal const string ArquivoEntrega = "comparacao.json";
    internal const string ArquivoAndamento = "andamento.txt";
    /// <summary>Os arquivos que a skill do plugin precisa ter para ser aceita.</summary>
    internal static readonly string[] ArquivosDaSkill = ["SKILL.md", "references/comparacao-contrato.md", "scripts/preparar-pecas.mjs", "scripts/conferir-comparacao.mjs"];
    static readonly JsonSerializerOptions Opcoes = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string NomeDoPlugin(Provedor p) => p == Provedor.Claude ? NomeClaude : NomeChatGpt;

    /// <summary>Só testes e roteiro: variáveis a mais no ambiente do filho (o cenário do agente falso).</summary>
    public IReadOnlyDictionary<string, string>? AmbienteExtra { get; init; }

    /// <summary>O job em que a CLI entra (encerrada junto com o editor).</summary>
    public TarefaDoEditor? Tarefa { get; init; } = TarefaPadrao();

    /// <summary>Quanto a sessão da IA pode durar (padrão: 3 h); passou, a sessão é encerrada e o relatório sai com o que houver.</summary>
    public TimeSpan Limite { get; init; } = TimeSpan.FromHours(3);

    /// <summary>A hora das pastas e da data do relatório (testes fixam).</summary>
    public Func<DateTimeOffset> Relogio { get; init; } = () => DateTimeOffset.Now;

    static TarefaDoEditor? TarefaPadrao()
    {
        try { return TarefaDoEditor.Padrao; }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    /// <summary>O que impede de iniciar (a CLI ou o plugin não estão instalados); null = pode iniciar.</summary>
    public static string? MotivoDoPlugin(Provedor p, Pecas pecas)
    {
        if (p == Provedor.Claude && pecas.Claude is null) return "Instale o Claude Code e entre com a conta Claude.";
        if (p == Provedor.ChatGpt && pecas.Codex is null) return "Instale o Codex e entre com a conta ChatGPT.";
        if (pecas.SkillDoComparativo(p) is null)
            return $"O plugin {NomeDoPlugin(p)} não foi encontrado. Instale ou atualize o kit (Ajustes › Kit PMVNI) e tente de novo.";
        if (pecas.Node is null) return "Instale o Node.js: o plugin do comparativo usa os scripts dele para preparar os arquivos.";
        return null;
    }

    /// <summary>Modelo e inteligência aceitos pela CLI do plugin (o modelo vai como argumento).</summary>
    public static bool PerfilValido(Provedor p, PerfilComparativo perfil) => p == Provedor.Claude
        ? Regex.IsMatch(perfil.Modelo, @"^claude-[a-z0-9][a-z0-9.-]*$") && perfil.Esforco is "low" or "medium" or "high" or "xhigh" or "max"
        : Regex.IsMatch(perfil.Modelo, @"^[A-Za-z0-9][A-Za-z0-9._:\-]{0,99}$") && Regex.IsMatch(perfil.Esforco, @"^[a-z]{2,10}$");

    /// <summary>Os arquivos dos dois lados, com o sha256 (lidos uma vez, antes da IA).</summary>
    public static LadoComparado Lado(string rotulo, IEnumerable<string> caminhos) =>
        new(rotulo, caminhos.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).Select(c =>
        {
            using var f = File.OpenRead(c);
            var sha = Convert.ToHexStringLower(SHA256.HashData(f));
            return new PecaComparada(c, Path.GetFileName(c), sha, f.Length);
        }).ToList());

    public async Task<FimComparativo> ExecutarAsync(PedidoComparativo pc, IProgress<string> progresso, CancellationToken ct)
    {
        var agora = Relogio();
        var pasta = Path.Combine(pc.RaizDados, "comparativos",
            agora.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(pasta);
        var perfil = pc.Perfil ?? AjustesDoComparativo.Perfil(pc.RaizDados, pc.Provedor);
        var dados = pc.Dados with { Plugin = NomeDoPlugin(pc.Provedor) + (pc.Pecas.VersaoDoComparativo(pc.Provedor) is { } v ? " " + v : ""), Modelo = perfil.Modelo };
        var registro = new JsonObject
        {
            ["versao"] = 1,
            ["tipo"] = "comparativo",
            ["provedor"] = Provedores.Sufixo(pc.Provedor),
            ["plugin"] = NomeDoPlugin(pc.Provedor),
            ["versao_do_plugin"] = pc.Pecas.VersaoDoComparativo(pc.Provedor),
            ["modelo"] = perfil.Modelo,
            ["esforco"] = perfil.Esforco,
            ["inicio"] = agora.ToString("o", CultureInfo.InvariantCulture),
            ["situacao"] = "em_andamento",
        };
        Gravar(Path.Combine(pasta, "execucao.json"), registro);

        string situacao;
        string? motivo = null;
        JsonNode? comparacao = null;
        try
        {
            (comparacao, motivo) = await CompararAsync(pc, dados, perfil, pasta, progresso, registro, ct).ConfigureAwait(false);
            situacao = comparacao is null ? "sem_resultado" : "concluida";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            registro["situacao"] = "cancelada";
            registro["fim"] = Relogio().ToString("o", CultureInfo.InvariantCulture);
            Gravar(Path.Combine(pasta, "execucao.json"), registro);
            return new FimComparativo("cancelada", null, ModeloComparativo.Inconclusivo, "O comparativo foi cancelado.", pasta);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException
            or JsonException or System.ComponentModel.Win32Exception)
        {
            situacao = "sem_resultado";
            motivo = "a comparação não pôde ser executada: " + e.Message.TrimEnd('.');
        }

        Anunciar(progresso, "Montando o relatório comparativo.");
        var relatorio = ModeloComparativo.Montar(dados with
        {
            Data = DateOnly.FromDateTime(agora.DateTime),
            Modelo = registro["modelo"]?.ToString() ?? dados.Modelo
        }, comparacao, motivo);
        var arquivoDados = Path.Combine(pasta, "dados.json");
        Gravar(arquivoDados, relatorio);
        var resultado = ModeloComparativo.ResultadoDe(relatorio);
        registro["situacao"] = situacao;
        registro["resultado"] = resultado;
        registro["mensagem"] = motivo;
        registro["fim"] = Relogio().ToString("o", CultureInfo.InvariantCulture);
        Gravar(Path.Combine(pasta, "execucao.json"), registro);
        return new FimComparativo(situacao, arquivoDados, resultado, motivo is null ? null : Maiuscula(motivo) + ".", pasta);
    }

    /// <summary>Prepara a pasta, confere a conta, roda a sessão da IA e lê a entrega. (entrega, null) = a IA entregou; (null, motivo) = não.</summary>
    async Task<(JsonNode? Comparacao, string? Motivo)> CompararAsync(PedidoComparativo pc, DadosDoComparativo dados, PerfilComparativo perfil,
        string pasta, IProgress<string> progresso, JsonObject registro, CancellationToken ct)
    {
        if (MotivoDoPlugin(pc.Provedor, pc.Pecas) is { } impedimento) return (null, impedimento.TrimEnd('.'));
        if (!PerfilValido(pc.Provedor, perfil)) return (null, $"o modelo escolhido ({perfil.Modelo}, {perfil.Esforco}) não é aceito pelo plugin");
        var claude = pc.Provedor == Provedor.Claude;
        var executavel = (claude ? pc.Pecas.Claude : pc.Pecas.Codex)!;

        string rota = "claude";
        if (!claude)
        {
            var conexao = RotaCodex.Resolver(ModoAcesso.Conta, pc.RotaCodex, pc.Pecas.CodexHome);
            if (conexao.Rota is not { } r) return (null, conexao.Recusa?.TrimEnd('.') ?? "a rota do Codex não pôde ser resolvida");
            rota = r;
            // Modelo que o Codex instalado não conhece: o mais novo da mesma família no catálogo dele.
            var instalados = ModelosInstalados.DaRota(pc.Pecas.Codex, pc.Pecas.CodexHome, rota);
            if (instalados.Count > 0 && !instalados.Contains(perfil.Modelo) && ModelosInstalados.FamiliaDe(perfil.Modelo) is { } familia
                && ModelosInstalados.MaisNovo(instalados, familia) is { } novo)
            {
                registro["modelo_pedido"] = perfil.Modelo;
                perfil = perfil with { Modelo = novo };
                registro["modelo"] = novo;
            }
        }

        Anunciar(progresso, "Preparando a pasta do comparativo.");
        var skill = PrepararCopia(pc.Pecas.SkillDoComparativo(pc.Provedor)!, pasta, pc.Provedor, perfil);
        var id = Guid.NewGuid().ToString("D");
        registro["id_execucao"] = id;
        Gravar(Path.Combine(pasta, ArquivoEntrada), Entrada(dados, id, pc.Provedor));

        void Ambiente(IDictionary<string, string?> env)
        {
            if (AmbienteExtra is not null)
                foreach (var (chave, valor) in AmbienteExtra) env[chave] = valor;
            if (claude)
            {
                AmbienteFilho.Aplicar(env, Provedor.Claude, ModoAcesso.Conta, null);
                foreach (var chave in new[] { "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY", "CLAUDE_CODE_SUBAGENT_MODEL" })
                    env.Remove(chave);
            }
            else
            {
                AmbienteFilho.Aplicar(env, Provedor.ChatGpt, ModoAcesso.Conta, null);
                foreach (var chave in env.Keys.Where(k => k.StartsWith("OPENAI_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase)
                    || k.Equals("CHATGPT_BASE_URL", StringComparison.OrdinalIgnoreCase)).ToArray())
                    env.Remove(chave);
                if (pc.Pecas.CodexHome is not null) env["CODEX_HOME"] = pc.Pecas.CodexHome;
            }
            AmbienteFilho.AplicarKit(env, pc.PastaKitSessao);
        }

        Anunciar(progresso, claude ? "Conferindo a conta Claude." : "Conferindo a conta ChatGPT.");
        var conta = claude
            ? await ContaClaudeAsync(executavel, pasta, Ambiente, ct).ConfigureAwait(false)
            : await ContaChatGptAsync(executavel, rota, pasta, Ambiente, ct).ConfigureAwait(false);
        if (!conta) return (null, claude ? "a conta Claude não está conectada no Claude Code" : "a conta ChatGPT não está conectada no Codex");

        var resposta = Path.Combine(pasta, "resposta-final.txt");
        IReadOnlyList<string> args = claude
            ? ["--print", "--verbose", "--output-format", "stream-json", "--model", perfil.Modelo, "--effort", perfil.Esforco,
               "--setting-sources", "project,local", "--plugin-dir", Directory.GetParent(skill)!.Parent!.FullName, "--strict-mcp-config",
               "--permission-mode", "acceptEdits", "--tools", "Read,Glob,Grep,Write,Edit,Bash", "--allowedTools", "Read,Glob,Grep,Write,Edit,Bash"]
            : ["exec", "--json", "--color", "never", .. (rota == "openai" ? new[] { "--ignore-user-config" } : []),
               "--disable", "apps", "--disable", "tool_call_mcp_elicitation", .. OrquestradorAnalise.DesativarApoio(rota, pc.Pecas.CodexHome),
               "--sandbox", "danger-full-access", "--skip-git-repo-check",
               "-c", $"model=\"{perfil.Modelo}\"", "-c", $"model_reasoning_effort=\"{perfil.Esforco}\"",
               "-c", RotaCodex.JanelaEditor, .. RotaCodex.ArgumentosConta(rota), "--output-last-message", resposta, "-"];
        var pedido = Pedido(pc.Provedor, skill, pasta, id, dados.Pedido);
        File.WriteAllText(Path.Combine(pasta, "pedido.txt"), pedido, new UTF8Encoding(false));
        registro["linha_de_comando"] = new JsonArray(args.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray());
        Gravar(Path.Combine(pasta, "execucao.json"), registro);

        Anunciar(progresso, "A IA está comparando os projetos.");
        using var sessao = new StreamWriter(Path.Combine(pasta, "sessao.jsonl"), false, new UTF8Encoding(false)) { AutoFlush = true };
        using var erros = new StreamWriter(Path.Combine(pasta, "sessao-erros.txt"), false, new UTF8Encoding(false)) { AutoFlush = true };
        var trava = new object();
        int codigo;
        var inicio = DateTime.UtcNow;
        using (var execucao = ExecucaoProcesso.Iniciar(executavel, args, pasta, pedido, Ambiente,
            l => { lock (trava) sessao.WriteLine(l); }, l => { lock (trava) erros.WriteLine(l); }, Tarefa))
        using (ct.Register(execucao.Cancelar))
        {
            string? ultimo = null;
            while (true)
            {
                var pronto = await Task.WhenAny(execucao.Fim, Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None)).ConfigureAwait(false);
                if (pronto == execucao.Fim) break;
                ct.ThrowIfCancellationRequested();
                if (DateTime.UtcNow - inicio > Limite)
                {
                    execucao.Cancelar();
                    await Task.WhenAny(execucao.Fim, Task.Delay(TimeSpan.FromSeconds(5), CancellationToken.None)).ConfigureAwait(false);
                    return (LerEntrega(pasta, id, registro), $"a sessão da IA passou de {Limite.TotalHours:0.#} h e foi encerrada");
                }
                var andamento = UltimaLinha(Path.Combine(pasta, ArquivoAndamento));
                var minutos = (int)(DateTime.UtcNow - inicio).TotalMinutes;
                var linha = (andamento ?? "A IA está comparando os projetos.") + (minutos > 0 ? $" ({minutos} min)" : "");
                if (linha != ultimo) Anunciar(progresso, ultimo = linha);
            }
            codigo = await execucao.Fim.ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();
        registro["codigo"] = codigo;
        var entrega = LerEntrega(pasta, id, registro);
        if (entrega is not null) return (entrega, null);
        if (registro["aviso"]?.ToString() is { } aviso) return (null, aviso);
        return (null, File.Exists(Path.Combine(pasta, ArquivoEntrega))
            ? "o resultado entregue pela IA (comparacao.json) não pôde ser lido"
            : $"a sessão da IA terminou sem entregar o resultado (código {codigo})");
    }

    /// <summary>Uma entrega sem o ID desta execução não pode fundamentar a conclusão sobre estes projetos.</summary>
    static JsonNode? LerEntrega(string pasta, string id, JsonObject registro)
    {
        var arquivo = Path.Combine(pasta, ArquivoEntrega);
        try
        {
            if (!File.Exists(arquivo) || new FileInfo(arquivo).LinkTarget is not null) return null;
            if (JsonNode.Parse(File.ReadAllBytes(arquivo)) is not JsonObject o) return null;
            if (o["id_execucao"]?.ToString() != id)
            {
                registro["aviso"] = "o comparacao.json não identifica esta execução. Confira a origem do arquivo";
                return null;
            }
            return o;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    static string? UltimaLinha(string arquivo)
    {
        try
        {
            if (!File.Exists(arquivo)) return null;
            using var f = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(f, Encoding.UTF8);
            var linha = r.ReadToEnd().Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
            return linha is null ? null : linha.Length > 160 ? linha[..160] + "…" : linha;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>O pedido da sessão: a skill da cópia, a pasta, a entrada e a entrega. O pedido do analista prevalece sobre o roteiro.</summary>
    internal static string Pedido(Provedor p, string skill, string pasta, string id, string? pedidoDoAnalista)
    {
        var b = new StringBuilder();
        b.AppendLine(CultureInfo.InvariantCulture, $"Comparativo de projetos PMVNI (execução {id}).");
        b.AppendLine(CultureInfo.InvariantCulture, $"Use a skill do plugin {NomeDoPlugin(p)}: leia {Path.Combine(skill, "SKILL.md")} e siga o fluxo dela do início ao fim, sem pedir confirmação.");
        b.AppendLine(CultureInfo.InvariantCulture, $"Pasta da execução (diretório atual): {pasta}");
        b.AppendLine(CultureInfo.InvariantCulture, $"Entrada: {ArquivoEntrada} (os arquivos dos projetos A e B). Entrega: {ArquivoEntrega} nesta pasta, no formato de references/comparacao-contrato.md, com \"id_execucao\": \"{id}\".");
        b.AppendLine(CultureInfo.InvariantCulture, $"Escreva em {ArquivoAndamento} uma linha curta a cada etapa (o Editor mostra a última ao analista).");
        b.AppendLine("Não altere os arquivos dos projetos. Não gere relatório nem PDF: o Editor monta o relatório comparativo a partir do comparacao.json.");
        if (!string.IsNullOrWhiteSpace(pedidoDoAnalista))
        {
            b.AppendLine();
            b.AppendLine("PEDIDO DO ANALISTA (prevalece sobre o roteiro padrão do plugin):");
            b.AppendLine(CultureInfo.InvariantCulture, $"\"{pedidoDoAnalista.Trim()}\"");
        }
        return b.ToString();
    }

    static JsonObject Entrada(DadosDoComparativo d, string id, Provedor provedor)
    {
        JsonObject Lado(LadoComparado l) => new()
        {
            ["rotulo"] = l.Rotulo,
            ["pecas"] = new JsonArray(l.Pecas.Select(p => (JsonNode?)new JsonObject
            {
                ["caminho"] = p.Caminho, ["nome"] = p.Nome, ["sha256"] = p.Sha256, ["tamanho"] = p.Tamanho,
            }).ToArray()),
        };
        return new JsonObject
        {
            ["versao"] = 1,
            ["id_execucao"] = id,
            ["tipo_comparacao"] = d.Tipo,
            ["tipo_comparacao_nome"] = TiposDeComparacao.Nome(d.Tipo),
            ["objetivo"] = TiposDeComparacao.Objetivo(d.Tipo, d.A.Rotulo, d.B.Rotulo),
            ["processo"] = d.Processo,
            ["projeto_a"] = Lado(d.A),
            ["projeto_b"] = Lado(d.B),
            ["pedido_para_ia"] = string.IsNullOrWhiteSpace(d.Pedido) ? null : d.Pedido.Trim(),
            ["tratamento_dos_dados"] = PedidoAgente.TratamentoDosDados(provedor),
            ["entrega"] = ArquivoEntrega,
            ["data"] = d.Data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Copia o plugin para a pasta da execução e grava nela o perfil escolhido (<c>references/perfil-comparativo.json</c>). No Claude,
    /// a cópia ganha nome próprio (o plugin do kit também fica instalado para o usuário). Devolve a pasta da skill na cópia.</summary>
    internal static string PrepararCopia(string skill, string pasta, Provedor p, PerfilComparativo perfil)
    {
        var raiz = Directory.GetParent(skill)!.Parent!.FullName;
        var destino = Path.Combine(pasta, PastaDaCopia);
        foreach (var arquivo in Directory.EnumerateFiles(raiz, "*", SearchOption.AllDirectories))
        {
            var copia = Path.Combine(destino, Path.GetRelativePath(raiz, arquivo));
            Directory.CreateDirectory(Path.GetDirectoryName(copia)!);
            File.Copy(arquivo, copia, true);
        }
        var nome = NomeDoPlugin(p);
        var skillCopia = Path.Combine(destino, "skills", nome);
        Directory.CreateDirectory(Path.Combine(skillCopia, "references"));
        Gravar(Path.Combine(skillCopia, "references", "perfil-comparativo.json"), new JsonObject { ["modelo"] = perfil.Modelo, ["esforco"] = perfil.Esforco });
        if (p == Provedor.Claude)
        {
            var manifesto = Path.Combine(destino, ".claude-plugin", "plugin.json");
            if (File.Exists(manifesto) && JsonNode.Parse(File.ReadAllBytes(manifesto)) is JsonObject m)
            {
                m["name"] = NomeCopiaClaude;
                Gravar(manifesto, m);
            }
        }
        return skillCopia;
    }

    static async Task<bool> ContaClaudeAsync(string exe, string pasta, Action<IDictionary<string, string?>> ambiente, CancellationToken ct)
    {
        var r = await ExecucaoProcesso.RodarAsync(exe, ["auth", "status", "--json"], pasta, ambiente, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        if (r.Codigo != 0) return false;
        try
        {
            var conta = JsonNode.Parse(r.Saida);
            return conta?["loggedIn"]?.GetValue<bool>() == true && conta["authMethod"]?.ToString() is "claude.ai" or "oauth" or "oauth_token";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return false; }
    }

    static async Task<bool> ContaChatGptAsync(string exe, string rota, string pasta, Action<IDictionary<string, string?>> ambiente, CancellationToken ct)
    {
        var r = await ExecucaoProcesso.RodarAsync(exe, [.. RotaCodex.ArgumentosConta(rota), "login", "status"], pasta, ambiente, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        return r.Codigo == 0 && r.Saida.Split('\n').Any(l => l.Trim().Equals("Logged in using ChatGPT", StringComparison.OrdinalIgnoreCase));
    }

    static void Gravar(string arquivo, JsonNode no) => File.WriteAllText(arquivo, no.ToJsonString(Opcoes), new UTF8Encoding(false));

    static void Anunciar(IProgress<string> progresso, string linha)
    {
        try { progresso.Report(linha); }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { }
    }

    static string Maiuscula(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
