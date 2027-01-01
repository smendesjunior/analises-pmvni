using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

/// <summary>O modelo e a inteligência da IA do comparativo (Ajustes › Modelos da análise › Comparativo de projetos).</summary>
public sealed record PerfilComparativo(string Modelo, string Esforco);

/// <summary>2026-12-06: as escolhas do comparativo em Ajustes: o plugin (ChatGPT, Claude ou, desde 2026-12-21, Antigravity) e o perfil de
/// cada um. Ficam em <c>comparativo.local.json</c> na pasta de dados do app, à parte dos perfis da análise técnica.</summary>
public static class AjustesDoComparativo
{
    const string Arquivo = "comparativo.local.json";
    static readonly JsonSerializerOptions Opcoes = new() { WriteIndented = true };

    public static PerfilComparativo Padrao(Provedor p) => p switch
    {
        Provedor.ChatGpt => new(OrquestradorComparativo.ModeloPadraoChatGpt, "medium"),
        Provedor.Claude => new(OrquestradorComparativo.ModeloPadraoClaude, "medium"),
        Provedor.Antigravity => new(OrquestradorComparativo.ModeloPadraoAntigravity, "medium"),
        _ => throw new ArgumentOutOfRangeException(nameof(p)),
    };

    static JsonObject Ler(string raiz, bool paraGravar = false)
    {
        try
        {
            // Valide inclusive os objetos de cada provedor antes de consultar qualquer chave.
            var dados = File.ReadAllBytes(Path.Combine(raiz, Arquivo));
            return JsonNode.Parse(dados, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })
                as JsonObject ?? throw new JsonException("Era esperado um objeto com os ajustes.");
        }
        catch (FileNotFoundException) { return []; }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            if (paraGravar) throw new IOException($"O arquivo {Arquivo} está inválido. Corrija-o antes de salvar.", e);
            return [];
        }
        // Os padrões permitem abrir a tela, mas não podem substituir um perfil sem leitura.
        catch (Exception e) when (!paraGravar && e is IOException or UnauthorizedAccessException) { return []; }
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
            var o = Ler(raiz, paraGravar: true);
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
    internal string? Destino { get; init; }
    /// <summary>ChatGPT: a rota escolhida em Ajustes (<c>herdar</c>, <c>openai</c> ou <c>codex-lb</c>).</summary>
    public string? RotaCodex { get; init; }
    /// <summary>O kit dos Ajustes (vai em <see cref="AmbienteFilho.VariavelKit"/>).</summary>
    public string? PastaKitSessao { get; init; }
    /// <summary>null = o perfil escolhido em Ajustes (<see cref="AjustesDoComparativo.Perfil"/>).</summary>
    public PerfilComparativo? Perfil { get; init; }
}

/// <summary><c>Situacao</c>: <c>concluida</c> (a IA entregou), <c>sem_resultado</c> (o relatório saiu sem o resultado da IA, com o motivo) ou
/// <c>cancelada</c>. Fora o cancelamento, <c>Dados</c> sempre aponta o dados.json do relatório.</summary>
public sealed record FimComparativo(string Situacao, string? Dados, string Resultado, string? Mensagem, string Pasta)
{
    internal EntregaDoComparativo? Entrega { get; init; }
}

/// <summary>2026-12-06 (Relatórios › Comparar projetos): roda o plugin do comparativo (comparativo-chatgpt no Codex, comparativo-claude no
/// Claude Code ou, desde 2026-12-21, comparativo-antigravity no Antigravity CLI) sobre os arquivos dos dois projetos e monta o relatório
/// comparativo (<see cref="ModeloComparativo"/>). Só IA: o Editor não compara nada; ele prepara a pasta, chama a IA, lê o
/// <c>comparacao.json</c> e monta o dados.json. Nada impede o relatório: sem a entrega da IA, o relatório sai inconclusivo com o motivo.</summary>
public sealed class OrquestradorComparativo
{
    public const string NomeChatGpt = "comparativo-chatgpt";
    public const string NomeClaude = "comparativo-claude";
    public const string NomeAntigravity = "comparativo-antigravity";
    public const string VersaoMinima = "1.0.0";
    internal const string ModeloPadraoChatGpt = "gpt-6.1-terra";
    internal const string ModeloPadraoClaude = "claude-sonnet-5-5";
    /// <summary>A família do Gemini no agy; o nível de inteligência entra no nome do modelo (<see cref="OrquestradorAnalise.ModeloAgy"/>).</summary>
    internal const string ModeloPadraoAntigravity = "gemini-4-carbon";
    internal const string NomeCopiaClaude = "comparativo-claude-exec";
    internal const string PastaDaCopia = "plugin-da-execucao";
    internal const string ArquivoEntrada = "entrada-comparativo.json";
    internal const string ArquivoEntrega = "comparacao.json";
    internal const string ArquivoAndamento = "andamento.txt";
    /// <summary>Os arquivos que a skill do plugin precisa ter para ser aceita.</summary>
    internal static readonly string[] ArquivosDaSkill = ["SKILL.md", "references/comparacao-contrato.md", "scripts/preparar-pecas.mjs", "scripts/conferir-comparacao.mjs"];
    static readonly JsonSerializerOptions Opcoes = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string NomeDoPlugin(Provedor p) => p switch
    {
        Provedor.ChatGpt => NomeChatGpt,
        Provedor.Claude => NomeClaude,
        Provedor.Antigravity => NomeAntigravity,
        _ => throw new ArgumentOutOfRangeException(nameof(p)),
    };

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
        if (pecas.ExecutavelDoComparativo(p) is null)
            return p switch
            {
                Provedor.ChatGpt => "Instale o Codex e entre com a conta ChatGPT.",
                Provedor.Claude => "Instale o Claude Code e entre com a conta Claude.",
                Provedor.Antigravity => "Instale o Antigravity CLI (agy) e entre com a conta Google pelo navegador.",
                _ => throw new ArgumentOutOfRangeException(nameof(p)),
            };
        if (pecas.SkillDoComparativo(p) is null)
            return $"O plugin {NomeDoPlugin(p)} não foi encontrado. Instale ou atualize o kit (Ajustes › Kit PMVNI) e tente de novo.";
        if (pecas.Node is null) return "Instale o Node.js: o plugin do comparativo usa os scripts dele para preparar os arquivos.";
        return null;
    }

    /// <summary>Modelo e inteligência aceitos pela CLI do plugin (o modelo vai como argumento).</summary>
    public static bool PerfilValido(Provedor p, PerfilComparativo perfil) => p switch
    {
        Provedor.ChatGpt => Regex.IsMatch(perfil.Modelo, @"^[A-Za-z0-9][A-Za-z0-9._:\-]{0,99}$") && Regex.IsMatch(perfil.Esforco, @"^[a-z]{2,10}$"),
        Provedor.Claude => Regex.IsMatch(perfil.Modelo, @"^claude-[a-z0-9][a-z0-9.-]*$") && perfil.Esforco is "low" or "medium" or "high" or "xhigh" or "max",
        // No agy o nível vai no nome do modelo (gemini-4-carbon-medium): a família não traz o nível, e os níveis são os quatro do Gemini.
        Provedor.Antigravity => Regex.IsMatch(perfil.Modelo, @"^gemini-[a-z0-9][a-z0-9.-]*$") && !Regex.IsMatch(perfil.Modelo, "-(low|medium|high|xhigh)$")
            && perfil.Esforco is "low" or "medium" or "high" or "xhigh",
        _ => false,
    };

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
            ct.ThrowIfCancellationRequested();
            (comparacao, motivo) = await CompararAsync(pc, dados, perfil, pasta, progresso, registro, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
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
        var fim = new FimComparativo(situacao, arquivoDados, resultado, motivo is null ? null : Maiuscula(motivo) + ".", pasta);
        if (pc.Destino is { } destino) fim = fim with { Entrega = EntregaDoComparativo.Preparar(fim, destino, dados.Processo) };
        return fim;
    }

    /// <summary>Prepara a pasta, confere a conta, roda a sessão da IA e lê a entrega. (entrega, null) = a IA entregou; (null, motivo) = não.</summary>
    async Task<(JsonNode? Comparacao, string? Motivo)> CompararAsync(PedidoComparativo pc, DadosDoComparativo dados, PerfilComparativo perfil,
        string pasta, IProgress<string> progresso, JsonObject registro, CancellationToken ct)
    {
        if (MotivoDoPlugin(pc.Provedor, pc.Pecas) is { } impedimento) return (null, impedimento.TrimEnd('.'));
        if (!PerfilValido(pc.Provedor, perfil)) return (null, $"o modelo escolhido ({perfil.Modelo}, {perfil.Esforco}) não é aceito pelo plugin");
        var provedor = pc.Provedor;
        var executavel = pc.Pecas.ExecutavelDoComparativo(provedor)!;

        // Só o Codex tem rota (herdar, openai ou codex-lb) e catálogo de modelos instalados; o Claude Code e o agy usam a conta direto.
        var rota = "";
        if (provedor == Provedor.ChatGpt)
        {
            var conexao = RotaCodex.Resolver(ModoAcesso.Conta, pc.RotaCodex, pc.Pecas.CodexHome);
            if (conexao.Rota is not { } r) return (null, conexao.Recusa?.TrimEnd('.') ?? "a rota do Codex não pôde ser resolvida");
            rota = r;
            // Modelo que o Codex instalado não conhece: o mais novo da mesma família no catálogo dele.
            var instalados = ModelosInstalados.CatalogoDaRota(pc.Pecas.Codex, pc.Pecas.CodexHome, rota);
            var solicitado = new PerfilDoPlugin(perfil.Modelo, perfil.Esforco);
            PerfilDoPlugin efetivo;
            try { efetivo = ModelosInstalados.Ajustar(solicitado, instalados); }
            catch (InvalidDataException erro) { return (null, erro.Message); }
            if (efetivo != solicitado)
            {
                registro["modelo_pedido"] = perfil.Modelo;
                registro["esforco_pedido"] = perfil.Esforco;
                perfil = new(efetivo.Modelo, efetivo.Esforco);
                registro["modelo"] = perfil.Modelo;
                registro["esforco"] = perfil.Esforco;
                Anunciar(progresso, $"O catálogo da rota ajustou o perfil para {perfil.Modelo} ({perfil.Esforco}).");
            }
        }

        Anunciar(progresso, "Preparando a pasta do comparativo.");
        var skill = PrepararCopia(pc.Pecas.SkillDoComparativo(provedor)!, pasta, provedor, perfil);
        var id = Guid.NewGuid().ToString("D");
        registro["id_execucao"] = id;
        Gravar(Path.Combine(pasta, ArquivoEntrada), Entrada(dados, id, provedor));
        registro["entrada_sha256"] = HashComparativo(Path.Combine(pasta, ArquivoEntrada));

        void Ambiente(IDictionary<string, string?> env)
        {
            if (AmbienteExtra is not null)
                foreach (var (chave, valor) in AmbienteExtra) env[chave] = valor;
            switch (provedor)
            {
                case Provedor.ChatGpt:
                    AmbienteFilho.Aplicar(env, Provedor.ChatGpt, ModoAcesso.Conta, null);
                    foreach (var chave in env.Keys.Where(k => k.StartsWith("OPENAI_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase)
                        || k.Equals("CHATGPT_BASE_URL", StringComparison.OrdinalIgnoreCase)).ToArray())
                        env.Remove(chave);
                    if (pc.Pecas.CodexHome is not null) env["CODEX_HOME"] = pc.Pecas.CodexHome;
                    break;
                case Provedor.Claude:
                    AmbienteFilho.Aplicar(env, Provedor.Claude, ModoAcesso.Conta, null);
                    foreach (var chave in new[] { "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY", "CLAUDE_CODE_SUBAGENT_MODEL" })
                        env.Remove(chave);
                    break;
                case Provedor.Antigravity:
                    // O mesmo ambiente da análise: só a conta Google do agy (sem chave de API, Vertex ou projeto do Google Cloud).
                    OrquestradorAnalise.LimparAmbienteAntigravity(env, executavel);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(pc), provedor, "Provedor sem comparativo.");
            }
            AmbienteFilho.AplicarKit(env, pc.PastaKitSessao);
        }

        Anunciar(progresso, provedor switch
        {
            Provedor.ChatGpt => "Conferindo a conta ChatGPT.",
            Provedor.Claude => "Conferindo a conta Claude.",
            Provedor.Antigravity => "Conferindo a conta Google do Antigravity.",
            _ => throw new ArgumentOutOfRangeException(nameof(pc)),
        });
        var conta = provedor switch
        {
            Provedor.ChatGpt => await ContaChatGptAsync(executavel, rota, pasta, Ambiente, ct).ConfigureAwait(false),
            Provedor.Claude => await OrquestradorAnalise.ContaClaudeConfirmadaAsync(executavel, pasta, Ambiente, ct).ConfigureAwait(false),
            Provedor.Antigravity => await OrquestradorAnalise.ContaAntigravityConfirmadaAsync(executavel, pasta, Ambiente, ct).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(pc)),
        };
        if (!conta)
            return (null, provedor switch
            {
                Provedor.ChatGpt => "a conta ChatGPT não está conectada no Codex",
                Provedor.Claude => "a conta Claude não está conectada no Claude Code",
                Provedor.Antigravity => "a conta Google não está conectada no Antigravity (agy). Entre com a conta pelo navegador e compare de novo",
                _ => throw new ArgumentOutOfRangeException(nameof(pc)),
            });

        var resposta = Path.Combine(pasta, "resposta-final.txt");
        IReadOnlyList<string> args = provedor switch
        {
            Provedor.ChatGpt =>
                ["exec", "--json", "--color", "never", .. (rota == "openai" ? new[] { "--ignore-user-config" } : []),
                 "--disable", "apps", "--disable", "tool_call_mcp_elicitation", .. OrquestradorAnalise.DesativarApoio(rota, pc.Pecas.CodexHome),
                 "--sandbox", "danger-full-access", "--skip-git-repo-check",
                 "-c", $"model=\"{perfil.Modelo}\"", "-c", $"model_reasoning_effort=\"{perfil.Esforco}\"",
                 "-c", RotaCodex.JanelaEditor, .. RotaCodex.ArgumentosConta(rota), "--output-last-message", resposta, "-"],
            Provedor.Claude =>
                ["--print", "--verbose", "--output-format", "stream-json", "--model", perfil.Modelo, "--effort", perfil.Esforco,
                 "--setting-sources", "project,local", "--plugin-dir", Directory.GetParent(skill)!.Parent!.FullName, "--strict-mcp-config",
                 "--permission-mode", "acceptEdits", "--tools", "Read,Glob,Grep,Write,Edit,Bash", "--allowedTools", "Read,Glob,Grep,Write,Edit,Bash"],
            // O agy em modo de impressão, como na análise: o modelo com o nível no nome, o pedido pela entrada padrão em stream-json e a
            // saída em stream-json; as ferramentas são aprovadas sozinhas (não há ninguém para responder).
            Provedor.Antigravity => [.. OrquestradorAnalise.ArgumentosAgy(perfil.Modelo, perfil.Esforco), "-p="],
            _ => throw new ArgumentOutOfRangeException(nameof(pc)),
        };
        var pedido = Pedido(provedor, skill, pasta, id, dados.Pedido);
        File.WriteAllText(Path.Combine(pasta, "pedido.txt"), pedido, new UTF8Encoding(false));
        registro["linha_de_comando"] = new JsonArray(args.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray());
        Gravar(Path.Combine(pasta, "execucao.json"), registro);

        Anunciar(progresso, "A IA está comparando os projetos.");
        using var sessao = new StreamWriter(Path.Combine(pasta, "sessao.jsonl"), false, new UTF8Encoding(false)) { AutoFlush = true };
        using var erros = new StreamWriter(Path.Combine(pasta, "sessao-erros.txt"), false, new UTF8Encoding(false)) { AutoFlush = true };
        var trava = new object();
        var leitura = new LeituraDaSessao(provedor);
        int codigo;
        var inicio = DateTime.UtcNow;
        using (var execucao = ExecucaoProcesso.Iniciar(executavel, args, pasta, OrquestradorAnalise.EntradaDoCoordenador(provedor, pedido), Ambiente,
            l => { lock (trava) { if (leitura.Saida(l)) sessao.WriteLine(l); } }, l => { lock (trava) { leitura.Erro(l); erros.WriteLine(l); } }, Tarefa))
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
        bool cota;
        string? erroDoServico;
        lock (trava)
        {
            (cota, erroDoServico) = (leitura.Cota, leitura.ErroDoServico);
            if (leitura.Sessao is not null) registro["sessao"] = leitura.Sessao;
            if (leitura.ModeloEfetivo is not null) registro["modelo_efetivo"] = leitura.ModeloEfetivo;
            if (cota) registro["cota_esgotada"] = true;
            if (erroDoServico is not null) registro["erro_do_servico"] = erroDoServico;
        }
        var entrega = LerEntrega(pasta, id, registro);
        if (entrega is not null) return (entrega, null);
        if (registro["aviso"]?.ToString() is { } aviso) return (null, aviso);
        if (File.Exists(Path.Combine(pasta, ArquivoEntrega))) return (null, "o resultado entregue pela IA (comparacao.json) não pôde ser lido");
        // Sem entrega: o que a própria sessão disse (a cota da conta ou o erro do serviço) explica melhor do que o código de saída.
        if (cota)
            return (null, provedor switch
            {
                Provedor.ChatGpt => "a cota da conta ChatGPT no Codex se esgotou antes de a IA entregar o resultado. Compare de novo quando a cota voltar",
                Provedor.Claude => "a cota da conta Claude no Claude Code se esgotou antes de a IA entregar o resultado. Compare de novo quando a cota voltar",
                Provedor.Antigravity => "a cota da conta Google no Antigravity (agy) se esgotou antes de a IA entregar o resultado. Compare de novo quando a cota voltar ou troque o modelo em Ajustes",
                _ => throw new ArgumentOutOfRangeException(nameof(pc)),
            });
        if (erroDoServico is not null)
            return (null, $"o {OrquestradorAnalise.ServicoDo(provedor)} encerrou a sessão com erro antes de entregar o resultado: {erroDoServico}");
        return (null, $"a sessão da IA terminou sem entregar o resultado (código {codigo})");
    }

    /// <summary>2026-12-21: o que o Editor tira da saída da sessão (stream-json do agy e do Claude Code, JSONL do Codex), como o diário da
    /// análise: a recusa de cota (<see cref="DiarioAnaliseChatGpt.RecusaCota"/>), a conversa e o modelo que o agy informa no <c>init</c> e o
    /// erro do <c>result</c> dele. O andamento continua vindo do <c>andamento.txt</c> que o plugin escreve.</summary>
    internal sealed class LeituraDaSessao(Provedor provedor)
    {
        public bool Cota { get; private set; }
        public string? Sessao { get; private set; }
        public string? ModeloEfetivo { get; private set; }
        /// <summary>O motivo do <c>result</c> com <c>status</c> ERROR do agy, numa linha (até 300 caracteres).</summary>
        public string? ErroDoServico { get; private set; }

        /// <summary>Lê uma linha da saída. false = a linha não entra no <c>sessao.jsonl</c>: o agy manda cada trecho de texto num
        /// <c>step_update</c> ACTIVE, e a resposta inteira vem no <c>result</c>.</summary>
        public bool Saida(string linha)
        {
            JsonObject? evento;
            try { evento = JsonNode.Parse(linha) as JsonObject; }
            catch (JsonException) { return true; }
            if (evento is null) return true;
            if (DiarioAnaliseChatGpt.RecusaCota(evento)) Cota = true;
            if (provedor != Provedor.Antigravity) return true;
            if (evento["step_update"] is JsonObject passo && passo["state"]?.ToString() == "ACTIVE" && passo["tool_name"] is null) return false;
            switch (evento["event"]?.ToString())
            {
                case "init":
                    Sessao = DiarioAnaliseChatGpt.SessaoDoEvento(evento) ?? Sessao;
                    ModeloEfetivo = (evento["init"] as JsonObject)?["model"]?.ToString() ?? ModeloEfetivo;
                    break;
                case "result" when evento["result"] is JsonObject fim && fim["status"]?.ToString() == "ERROR":
                    var motivo = Regex.Replace(fim["error"]?.ToString() ?? "", @"\s+", " ").Trim().TrimEnd('.');
                    ErroDoServico = motivo.Length == 0 ? "sem descrição" : motivo.Length > 300 ? motivo[..300] + "…" : motivo;
                    break;
            }
            return true;
        }

        /// <summary>No agy a recusa de cota pode vir só no canal de erros (o delegar.mjs do analise-antigravity também olha esse canal).</summary>
        public void Erro(string linha)
        {
            if (provedor == Provedor.Antigravity && Regex.IsMatch(linha,
                @"RESOURCE_EXHAUSTED|\bquota\b.*\b(exceeded|exhausted|reached)\b|\b(exceeded|exhausted|reached)\b.*\bquota\b", RegexOptions.IgnoreCase))
                Cota = true;
        }
    }

    static bool ExigeComprovante(JsonObject registro)
    {
        if (!Version.TryParse(registro["versao_do_plugin"]?.ToString(), out var v)) return true;
        return v >= (registro["plugin"]?.ToString() == "comparativo-antigravity" ? new Version(1, 0, 1) : new Version(1, 0, 4));
    }

    static string? HashComparativo(string arquivo)
    {
        var f = new FileInfo(arquivo);
        if (!f.Exists || f.LinkTarget is not null || f.Length is <= 0 or > 64 * 1024 * 1024) return null;
        using var bytes = f.OpenRead();
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    static readonly JsonDocumentOptions JsonEstrito = new() { AllowDuplicateProperties = false };

    static bool ConferenciaDaEntrega(string pasta, string id, JsonObject registro, byte[] bytes)
    {
        var arquivo = new FileInfo(Path.Combine(pasta, "comparacao.validada.json"));
        if (!arquivo.Exists || arquivo.LinkTarget is not null || arquivo.Length is <= 0 or > 1024 * 1024 ||
            JsonNode.Parse(File.ReadAllBytes(arquivo.FullName), documentOptions: JsonEstrito) is not JsonObject recibo ||
            recibo["versao"]?.GetValue<int>() != 1 || recibo["id_execucao"]?.GetValue<string>() != id ||
            recibo["arquivos"] is not JsonObject hashes ||
            hashes[ArquivoEntrega]?.GetValue<string>() != Convert.ToHexStringLower(SHA256.HashData(bytes))) return false;
        if (registro["entrada_sha256"]?.GetValue<string>() is { } original && original != hashes[ArquivoEntrada]?.GetValue<string>()) return false;
        foreach (var nome in new[] { ArquivoEntrada, "comparacao.rascunho.json", "pares.json", "inventario.json" })
            if (hashes[nome]?.GetValue<string>() is not { Length: 64 } hash || hash != HashComparativo(Path.Combine(pasta, nome))) return false;
        foreach (var (nome, valor) in hashes)
        {
            if (nome is ArquivoEntrega or ArquivoEntrada or "comparacao.rascunho.json" or "pares.json" or "inventario.json") continue;
            // Apenas os indícios dos pares lidos pelo validador. O recibo não pode indicar caminhos arbitrários.
            if (!Regex.IsMatch(nome, @"\Acomparacoes/P[0-9]{2,3}\.json\z") ||
                new DirectoryInfo(Path.Combine(pasta, "comparacoes")).LinkTarget is not null ||
                valor?.GetValue<string>() is not { Length: 64 } hash || hash != HashComparativo(Path.Combine(pasta, nome))) return false;
        }
        return true;
    }

    /// <summary>Confere o ID e o comprovante do validador. Versões antigas ainda não emitiam comprovante.</summary>
    internal static JsonNode? LerEntrega(string pasta, string id, JsonObject registro)
    {
        var arquivo = Path.Combine(pasta, ArquivoEntrega);
        try
        {
            var f = new FileInfo(arquivo);
            if (!f.Exists || f.LinkTarget is not null || f.Length is <= 0 or > 64 * 1024 * 1024) return null;
            var bytes = File.ReadAllBytes(arquivo);
            if (JsonNode.Parse(bytes, documentOptions: JsonEstrito) is not JsonObject o) return null;
            if (o["id_execucao"]?.ToString() != id)
            {
                registro["aviso"] = "o comparacao.json não identifica esta execução. Confira a origem do arquivo";
                return null;
            }
            if (ExigeComprovante(registro))
            {
                registro["aviso"] = "a validação da comparação está ausente ou os arquivos mudaram após a conferência";
                if (!ConferenciaDaEntrega(pasta, id, registro, bytes)) return null;
                registro.Remove("aviso");
            }
            return o;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or
            InvalidOperationException or FormatException or OverflowException) { return null; }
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
            ["tratamento_dos_dados"] = PedidoAgente.TratamentoDosDados(provedor, NomeDoPlugin(provedor)),
            ["entrega"] = ArquivoEntrega,
            ["data"] = d.Data.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Copia o plugin para a pasta da execução e grava nela o perfil escolhido (<c>references/perfil-comparativo.json</c>). No Claude,
    /// a cópia ganha nome próprio (o plugin do kit também fica instalado para o usuário e a cópia entra por <c>--plugin-dir</c>). O Codex e o
    /// agy não carregam a cópia como plugin: o pedido manda ler o SKILL.md dela. Devolve a pasta da skill na cópia.</summary>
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
