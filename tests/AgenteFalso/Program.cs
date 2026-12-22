using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgenteFalso;

/// <summary>Agente de mentira dos testes e do roteiro (desenho §12.12): faz o papel do <c>codex.exe</c> (<c>exec</c>, <c>--version</c>, <c>login status</c>),
/// do <c>claude.exe</c> (<c>--version</c>, <c>auth status</c>) e do <c>python.exe</c> com o <c>pro_runtime.py</c> (<c>--case P iniciar|situacao|auto</c>).
/// Nunca fala com rede nem com modelo. O cenário vem do JSON indicado por <c>AGENTE_FALSO_CENARIO</c> (campos em tests/corpus/agentes).
/// O que recebeu fica em <c>&lt;cwd&gt;\.pmvni-ai\agente-falso\recebido.json</c> (exec) e <c>chamadas.txt</c> (python); só o início do sha256 de uma chave
/// é informado, nunca a chave.</summary>
static class Program
{
    static readonly JsonSerializerOptions Opcoes = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static readonly UTF8Encoding Utf8 = new(false);
    static JsonObject cenario = new();
    static string pastaCenario = "";
    static StreamWriter saida = null!;

    static int Main(string[] args)
    {
        Console.InputEncoding = Utf8;
        saida = new StreamWriter(Console.OpenStandardOutput(), Utf8) { AutoFlush = true, NewLine = "\n" };
        Console.SetError(new StreamWriter(Console.OpenStandardError(), Utf8) { AutoFlush = true, NewLine = "\n" });
        CarregarCenario();
        try
        {
            if (args.Length == 0) return Uso();
            if (args is ["teste-entrada-bloqueada"]) { Thread.Sleep(7000); return 0; }
            if (args is ["teste-linha-grande"])
            {
                saida.WriteLine(new string('x', 100_000));
                saida.WriteLine("próxima");
                return 0;
            }
            if (args is [var script, "diario", _, _] && Path.GetFileName(script) == "sessoes.mjs" && cenario["telemetria_sessoes"] is JsonObject telemetria)
            {
                saida.WriteLine(telemetria.ToJsonString());
                return 0;
            }
            if (args is [var matriz, "--verificar-retomada"] && Path.GetFileName(matriz) == "matriz.mjs")
            {
                File.AppendAllText("verificacoes-matriz.txt", "1\n");
                return 0; // O teste fornece os JSONs como ficaram depois da verificação seletiva.
            }
            if (args is [var gerador, _, _, _] && Path.GetFileName(gerador) == "gerar-rpmvni.mjs" && File.Exists("vigiar-gerador.txt"))
            {
                File.AppendAllText("chamadas-gerador.txt", "1\n");
                return 1;
            }
            if (args is [var montar, _, _, var arquivo] && Path.GetFileName(montar) == "gerar-rpmvni.mjs" &&
                Path.GetFileName(arquivo).StartsWith("remontagem-") && cenario["analise_claude"] is JsonValue pacote)
            {
                File.AppendAllText("montagens-locais.txt", "1\n");
                File.Copy(pacote.GetValue<string>(), arquivo);
                return 0;
            }
            // 2026-11-30: no papel do node, o registro da sessão do auditor direto e a remontagem da entrega da reauditoria (a entrega
            // fictícia já está na pasta).
            if (args[0].EndsWith("gerar-rpmvni.mjs", StringComparison.OrdinalIgnoreCase)
                && (args.Contains("--anotar-sessao") || args is [_, "dados.json", "conferencia.json", "entrega-plugin.rpmvni"])) return 0;
            if (cenario["comparativo"] is JsonObject comparativo) return Comparativo(args, comparativo);
            if (cenario["analise_claude"] is JsonValue pacoteClaude) return AnaliseClaude(args, pacoteClaude.GetValue<string>());
            if (cenario["analise_chatgpt"] is JsonObject chatgpt) return AnaliseChatGpt(args, chatgpt);
            if (args[0] == "dormir") { Dormir(60000); return 0; }
            if (args.Contains("--contas") && args.Any(a => Path.GetFileName(a) == "orcamento_lb.py"))
            {
                saida.WriteLine("Conta fictícia · 5 h 80% livres · semana 15% livres");
                return 0;
            }
            if (args.Any(a => a.EndsWith("executar_analise_62.py", StringComparison.OrdinalIgnoreCase))) return Analise62(args);
            if (Array.IndexOf(args, "--case") >= 0) return Python(args);
            if (args[0] == "exec" || args is ["-a", "never", "exec", ..]) return Exec(args);
            if (args.TakeLast(3).SequenceEqual(new[] { "mcp", "list", "--json" }))
            {
                if (cenario["aviso_mcp"] is JsonValue avisoMcp) Console.Error.WriteLine(avisoMcp.GetValue<string>());
                saida.WriteLine("[]");
                return 0;
            }
            if (Array.IndexOf(args, "--version") >= 0 || Array.IndexOf(args, "-V") >= 0) return Versao();
            if (args.Length == 2 && args[0] == "login" && args[1] == "status") return LoginStatus();
            if (args.Length == 2 && args[0] == "auth" && args[1] == "status") return AuthStatus();
            return Uso();
        }
        finally { saida.Flush(); }
    }

    /// <summary>2026-12-06: o papel do codex e do claude no comparativo de projetos; 2026-12-21: também o do agy (Antigravity CLI: <c>usage</c>
    /// e a sessão em modo de impressão, com o pedido numa mensagem stream-json pela entrada padrão e a saída em stream-json). Grava o que
    /// recebeu em chamadas-comparativo.jsonl e, conforme o cenário, entrega o comparacao.json do cenário (com o id da entrada), sai com erro
    /// ("falhar"), fica parado ("dormir") ou, no agy, encerra o turno com a recusa de cota ("cota", no result; "cota_no_erro", só no canal
    /// de erros) ou com outro erro do serviço ("erro").</summary>
    static int Comparativo(string[] args, JsonObject cmp)
    {
        var semConta = cmp["sem_conta"]?.GetValue<bool>() == true;
        if (args is ["auth", "status", "--json"])
        {
            saida.WriteLine(semConta ? """{"loggedIn":false}""" : """{"loggedIn":true,"authMethod":"claude.ai"}""");
            return 0;
        }
        if (args.TakeLast(2).SequenceEqual(new[] { "login", "status" }))
        {
            saida.WriteLine(semConta ? "Not logged in" : "Logged in using ChatGPT");
            return 0;
        }
        if (args is ["usage"])
        {
            if (semConta) { Console.Error.WriteLine("Not signed in. Run agy to sign in."); return 1; }
            saida.WriteLine("Gemini Models");
            saida.WriteLine("  Weekly Limit       Remaining 80%");
            saida.WriteLine("  Five Hour Limit    Remaining 100%");
            return 0;
        }
        var claude = args.Contains("--print");
        var agy = args.LastOrDefault() == "-p=";
        if (!claude && !agy && args.FirstOrDefault() != "exec") return Uso();
        var entradaPadrao = Console.In.ReadToEnd();
        var prompt = entradaPadrao;
        if (agy)
        {
            // O agy só aceita o pedido como uma linha stream-json {"event":"user","message":{"content":...}}.
            JsonNode? mensagem = null;
            try { mensagem = JsonNode.Parse(entradaPadrao); } catch (JsonException) { }
            if (mensagem?["event"]?.ToString() != "user" || mensagem["message"]?["content"]?.ToString() is not { } conteudo || !entradaPadrao.EndsWith('\n'))
            {
                Console.Error.WriteLine("entrada inválida: esperava uma mensagem stream-json do usuário");
                return 2;
            }
            prompt = conteudo;
        }
        File.AppendAllText("chamadas-comparativo.jsonl", JsonSerializer.Serialize(new
        {
            args, kit = Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ"), pedido = prompt, entrada = entradaPadrao,
            agy = Environment.GetEnvironmentVariable("PMVNI_AGY"),
            chaves = new[] { "GEMINI_API_KEY", "GOOGLE_API_KEY", "GOOGLE_CLOUD_PROJECT" }.Where(v => Environment.GetEnvironmentVariable(v) is not null).ToArray(),
        }, Opcoes) + Environment.NewLine);
        var conversa = Guid.NewGuid().ToString("D");
        void EventoAgy(string nome, object corpo) => saida.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object> { ["event"] = nome, [nome] = corpo }, Opcoes));
        if (agy)
        {
            var modelo = Array.IndexOf(args, "--model") is var m and >= 0 && m + 1 < args.Length ? args[m + 1] : "";
            saida.WriteLine(JsonSerializer.Serialize(new { @event = "init", conversation_id = conversa, init = new { model = modelo, cwd = Environment.CurrentDirectory } }, Opcoes));
            EventoAgy("step_update", new { conversation_id = conversa, step_index = 1, state = "ACTIVE", step_type = "agent_response", text_delta = "trecho em andamento" });
            EventoAgy("step_update", new { conversation_id = conversa, step_index = 1, state = "DONE", step_type = "agent_response", usage = new { input_tokens = 120, output_tokens = 12 } });
        }
        else
            saida.WriteLine(claude ? JsonSerializer.Serialize(new { type = "system", subtype = "init", session_id = conversa })
                : """{"type":"thread.started","thread_id":"falso"}""");
        File.AppendAllText("andamento.txt", "Comparando as pranchas (agente falso)" + Environment.NewLine);
        if (cmp["dormir"]?.GetValue<bool>() == true) { Dormir(60000); return 0; }
        if (cmp["falhar"]?.GetValue<bool>() == true) { Console.Error.WriteLine("falha fictícia do comparativo"); return 1; }
        if (agy && cmp["cota_no_erro"]?.GetValue<bool>() == true) { Console.Error.WriteLine("Error: RESOURCE_EXHAUSTED: quota exceeded for this model"); return 1; }
        if (agy && (cmp["cota"]?.GetValue<bool>() == true ? "RESOURCE_EXHAUSTED: quota exhausted" : cmp["erro"]?.ToString()) is { } erro)
        {
            EventoAgy("result", new { conversation_id = conversa, status = "ERROR", error = erro });
            return 1;
        }
        if (cmp["comparacao"] is JsonObject entrega)
        {
            var copia = entrega.DeepClone().AsObject();
            var entrada = JsonNode.Parse(File.ReadAllText("entrada-comparativo.json"))!;
            copia["id_execucao"] = entrada["id_execucao"]?.ToString();
            GravarJson("comparacao.json", copia);
        }
        else if (cmp["comparacao_texto"]?.ToString() is { } texto) File.WriteAllText("comparacao.json", texto);
        if (agy) EventoAgy("result", new { conversation_id = conversa, status = "SUCCESS", response = "Comparativo fictício pronto", usage = new { input_tokens = 240, output_tokens = 24 } });
        else saida.WriteLine(claude ? """{"type":"result","subtype":"success","result":"Comparativo fictício pronto"}""" : """{"type":"turn.completed"}""");
        return 0;
    }

    static int AnaliseClaude(string[] args, string pacote)
    {
        if (args is ["auth", "status", "--json"])
        {
            saida.WriteLine("""{"loggedIn":true,"authMethod":"claude.ai"}""");
            return 0;
        }
        int i = Array.IndexOf(args, "--plugin-dir");
        if (!args.Contains("--print") || i < 0 || !File.Exists(Path.Combine(args[i + 1], ".claude-plugin", "plugin.json"))) return Uso();
        var prompt = Console.In.ReadToEnd();
        // 2026-11-29: cada chamada fica registrada (argumentos e o kit recebido em PMVNI_KIT_RAIZ) para os testes da retomada e do modelo.
        int r = Array.IndexOf(args, "--resume");
        var sessao = r >= 0 ? args[r + 1] : Guid.NewGuid().ToString("D");
        File.AppendAllText("chamadas-claude.jsonl", JsonSerializer.Serialize(new { args, kit = Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ"), pedido = prompt }, Opcoes) + "\n");
        saida.WriteLine(JsonSerializer.Serialize(new { type = "system", subtype = "init", session_id = sessao }));
        // A cópia da execução tem nome próprio; o pedido completo precisa citar o auditor dela, não o do plugin instalado (a retomada é curta).
        var nome = JsonNode.Parse(File.ReadAllText(Path.Combine(args[i + 1], ".claude-plugin", "plugin.json")))?["name"]?.ToString();
        // 2026-11-29: a reauditoria pede só a auditoria final pelo auditor da cópia; grava auditoria-final.json e a nova entrega.
        var refazVistas = prompt.StartsWith("Vistas refeitas na execu", StringComparison.Ordinal);
        if (refazVistas || prompt.StartsWith("Reauditoria da execu", StringComparison.Ordinal))
        {
            // 2026-11-30: reauditoria de itens = a própria sessão é o auditor (sem subagente); a do relatório inteiro delega ao auditor da cópia.
            var auditorDireto = !prompt.Contains(":auditor") && prompt.Contains("references/auditoria-final.md") && prompt.Contains("gerar-rpmvni.mjs");
            if (refazVistas ? !prompt.Contains($"{nome}:grafico")
                : !auditorDireto && (!prompt.Contains($"{nome}:auditor") || !prompt.Contains("Rode apenas a auditoria final"))) return Uso();
            if (prompt.Contains("spawn_agent")) return Uso();
            var execucao = File.ReadAllText("id-execucao.txt");
            if (refazVistas) GravarJson("grafica.json", JsonSerializer.SerializeToNode(new { modelo = "x", esforco = "y" })!.AsObject());
            else GravarJson("auditoria-final.json", JsonSerializer.SerializeToNode(new { situacao = "concluida", id_execucao = execucao, itens = Array.Empty<object>() })!.AsObject());
            var todos = Enumerable.Range(1, 15).Select(n => new { id = n, id_execucao = execucao });
            GravarJson("conferencia.json", JsonSerializer.SerializeToNode(new { grupos = todos, auditoria = new { id_execucao = execucao }, consulta_qgis = new { resultado = "SEM_ACESSO" } })!.AsObject());
            if (!auditorDireto || !prompt.Contains("Não gere o pacote.")) File.Copy(pacote, "entrega-plugin.rpmvni");
            saida.WriteLine("""{"type":"result","subtype":"success","result":"Reauditoria fictícia pronta"}""");
            return 0;
        }
        if (r < 0 && (prompt.Contains("spawn_agent") || !prompt.Contains($"{nome}:auditor") || !prompt.Contains($"{nome}:grafico") || !prompt.Contains("subagent_type"))) return Uso();
        if (r >= 0 && (!File.Exists("sessao-coordenador.txt") || File.ReadAllText("sessao-coordenador.txt").Trim() != sessao || !prompt.Contains("Continue a execu"))) return Uso();
        // Cenário "claude_falhar": a primeira sessão sai com erro e sem entrega (a análise não pode parar; a seguinte retoma a sessão).
        if (cenario["claude_falhar"]?.ToString() is { } falhar && File.Exists(falhar))
        {
            File.Delete(falhar);
            if (cenario["claude_contexto"] is JsonValue contexto && contexto.TryGetValue<long>(out var tokens))
                saida.WriteLine(JsonSerializer.Serialize(new { type = "result", subtype = "error_during_execution", usage = new { input_tokens = 10, cache_read_input_tokens = tokens } }));
            Console.Error.WriteLine("falha fictícia da sessão");
            return 1;
        }
        var id = File.ReadAllText("id-execucao.txt");
        var grupos = Enumerable.Range(1, 15).Select(n => new { id = n, id_execucao = id });
        GravarJson("conferencia.json", JsonSerializer.SerializeToNode(new { grupos, auditoria = new { id_execucao = id }, consulta_qgis = new { resultado = "SEM_ACESSO" } })!.AsObject());
        File.Copy(pacote, "entrega-plugin.rpmvni");
        saida.WriteLine("""{"type":"result","subtype":"success","result":"Relatório fictício pronto"}""");
        return 0;
    }

    static int AnaliseChatGpt(string[] args, JsonObject dados)
    {
        if (dados["rota"]?.ToString() is { } rota && !args.Contains("--version"))
        {
            if (!args.Contains($"model_provider=\"{rota}\"")) return Uso();
            if (args[0] == "exec" && args.Contains("--ignore-user-config") != (rota == "openai")) return Uso();
        }
        if (args.TakeLast(2).SequenceEqual(new[] { "login", "status" })) return LoginStatus();
        if (args is ["--version"]) return Versao();
        if (args.LastOrDefault() == "app-server")
        {
            while (Console.ReadLine() is { } pedido)
            {
                var rpc = JsonNode.Parse(pedido)!;
                if (rpc["method"]?.ToString() == "initialize") saida.WriteLine("""{"id":1,"result":{}}""");
                if (rpc["method"]?.ToString() == "account/rateLimits/read")
                {
                    saida.WriteLine("""{"id":2,"result":{"accountId":"conta-ficticia","rateLimits":{"limitId":"codex","planType":"pro","primary":{"windowDurationMins":10080,"usedPercent":8,"resetsAt":1900000000},"secondary":null}}}""");
                    break;
                }
            }
            return 0;
        }
        if (args[0] != "exec" || !args.Contains("--json")) return Uso();
        var prompt = Console.In.ReadToEnd();
        if (!prompt.Contains("SKILL.md") || !prompt.Contains("entrega-plugin.rpmvni")) return Uso();
        File.WriteAllText("pedido-recebido-codex.txt", prompt, Utf8);
        if (File.Exists(dados["recusa_cota"]?.ToString()))
        {
            saida.WriteLine("""{"type":"turn.failed","error":{"code":"usage_limit_reached","message":"Quota exhausted"}}""");
            return 1;
        }
        File.AppendAllLines(dados["rodadas"]!.GetValue<string>(), ["exec"]);
        if (File.Exists(dados["pausa"]!.GetValue<string>())) Dormir(30000);
        if (File.Exists(dados["montagem_invalida"]!.GetValue<string>()))
            File.WriteAllText("entrega-plugin.rpmvni", "pacote incompleto");
        else
        {
            var id = File.ReadAllText("id-execucao.txt");
            var falhaHost = File.Exists(dados["host_ausente"]?.ToString());
            if (falhaHost) Console.Error.WriteLine("ERROR failed to spawn code-mode host codex-code-mode-host.exe: host executable was not found");
            var gruposAtuais = Enumerable.Range(1, falhaHost ? 2 : 15).Select(numero => new { id = numero, id_execucao = id });
            File.WriteAllText("conferencia.json", JsonSerializer.Serialize(new
            {
                grupos = gruposAtuais, auditoria = new { id_execucao = id, situacao = falhaHost ? "pendente" : "concluida" },
                consulta_qgis = new { resultado = "SEM_ACESSO" }
            }));
            File.Copy(dados["pacote"]!.GetValue<string>(), "entrega-plugin.rpmvni");
        }
        saida.WriteLine("""{"type":"item.completed","item":{"type":"command_execution","command":"ler planta fictícia","aggregated_output":"resultado integral fictício"}}""");
        Console.Error.WriteLine("diagnóstico fictício");
        saida.WriteLine("""{"type":"turn.completed","usage":{"input_tokens":120,"cached_input_tokens":85,"output_tokens":12}}""");
        return 0;
    }
    static int Uso()
    {
        Console.Error.WriteLine("agente falso: argumentos não reconhecidos");
        return 64;
    }

    static void CarregarCenario()
    {
        var caminho = Environment.GetEnvironmentVariable("AGENTE_FALSO_CENARIO");
        if (string.IsNullOrWhiteSpace(caminho) || !File.Exists(caminho)) return;
        cenario = JsonNode.Parse(File.ReadAllText(caminho, Utf8))!.AsObject();
        pastaCenario = Path.GetDirectoryName(Path.GetFullPath(caminho))!;
    }

    static string Texto(JsonNode? n, string padrao) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : padrao;
    static int Inteiro(JsonNode? n, int padrao) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : padrao;

    static void Dormir(int ms)
    {
        // Sempre termina sozinho (no máximo o pedido): se o teste esquecer de matar, não sobra processo.
        var fim = Stopwatch.StartNew();
        while (fim.ElapsedMilliseconds < ms) Thread.Sleep(50);
    }

    static string Sha8(string v) => Convert.ToHexStringLower(SHA256.HashData(Utf8.GetBytes(v)))[..8];

    /// <summary>"CHAVE_PRESENTE &lt;8 hex do sha256&gt;" ou "CHAVE_AUSENTE"; devolve também o nome da variável.</summary>
    static (string Texto, string? Variavel) Chave()
    {
        foreach (var nome in new[] { "CODEX_API_KEY", "ANTHROPIC_API_KEY", "OPENAI_API_KEY", "ANTHROPIC_AUTH_TOKEN", "GEMINI_API_KEY", "GOOGLE_API_KEY" })
        {
            var v = Environment.GetEnvironmentVariable(nome);
            if (!string.IsNullOrEmpty(v)) return ("CHAVE_PRESENTE " + Sha8(v), nome);
        }
        return ("CHAVE_AUSENTE", null);
    }

    static int Versao()
    {
        if (Texto(cenario["trava"], "") == "versao")
        {
            var pidArquivo = Texto(cenario["pid_arquivo"], "");
            if (pidArquivo.Length > 0) File.WriteAllText(pidArquivo, Environment.ProcessId.ToString(), Utf8);
            Dormir(60000);
            return 0;
        }
        string[] padrao = { "codex-cli 0.99.0", "2.9.0 (Claude Code)", "Python 3.14.0" };
        var versoes = cenario["versoes"] is JsonArray a ? a.Select(x => x?.GetValue<string>() ?? "").ToArray() : padrao;
        foreach (var v in versoes) saida.WriteLine(v);
        return 0;
    }

    static bool Logado() => Texto(cenario["login"], "sim") != "nao";

    static int LoginStatus()
    {
        saida.WriteLine(Logado() ? "Logged in using ChatGPT" : "Not logged in");
        return Logado() ? 0 : 1;
    }

    static int AuthStatus()
    {
        var obj = new JsonObject
        {
            ["loggedIn"] = Logado(),
            ["authMethod"] = Logado() ? "claude.ai" : "none",
            ["apiProvider"] = "firstParty",
        };
        saida.WriteLine(obj.ToJsonString(Opcoes));
        return Logado() ? 0 : 1;
    }

    // ---------------------------------------------------------------- codex exec

    static string? Valor(string[] args, params string[] nomes)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (nomes.Contains(args[i])) return args[i + 1];
        return null;
    }

    static int Exec(string[] args)
    {
        var cd = Valor(args, "--cd", "-C");
        var ultima = Valor(args, "--output-last-message", "-o");
        string entrada;
        using (var stdin = new StreamReader(Console.OpenStandardInput(), Utf8)) entrada = stdin.ReadToEnd();

        var cwd = Environment.CurrentDirectory;
        var controle = Path.Combine(cwd, ".pmvni-ai", "agente-falso");
        Directory.CreateDirectory(controle);
        var pids = new JsonObject { ["pai"] = Environment.ProcessId };
        Process? filho = null;
        if (cenario["filho"]?.GetValue<bool>() == true)
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("dormir");
            filho = Process.Start(psi);
            if (filho is not null) pids["filho"] = filho.Id;
        }
        GravarJson(Path.Combine(controle, "pids.json"), pids);

        var (textoChave, variavel) = Chave();
        GravarJson(Path.Combine(controle, "recebido.json"), new JsonObject
        {
            ["argv"] = new JsonArray(args.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
            ["cwd"] = cwd,
            ["cd"] = cd,
            ["entrada"] = entrada,
            ["chave"] = textoChave,
            ["variavel"] = variavel,
        });

        var intervalo = Inteiro(cenario["intervalo_ms"], 0);
        if (cenario["eventos"] is JsonArray eventos)
            foreach (var e in eventos)
            {
                saida.WriteLine(e?.GetValue<string>() ?? "");
                if (intervalo > 0) Thread.Sleep(intervalo);
            }
        var linhas = Inteiro(cenario["linhas"], 0);
        for (var i = 1; i <= linhas; i++)
            saida.WriteLine("{\"type\":\"item.completed\",\"item\":{\"type\":\"agent_message\",\"text\":\"linha " + i + "\"}}");
        if (cenario["erro"] is JsonArray erros)
            foreach (var e in erros) Console.Error.WriteLine(e?.GetValue<string>() ?? "");

        // Agente que repete a própria chave (um "echo" do shell dele): crua e escapada como JSON, na saída, no erro e na última mensagem.
        var eco = "";
        if (cenario["ecoar_chave"]?.GetValue<bool>() == true)
        {
            var valor = new[] { "CODEX_API_KEY", "ANTHROPIC_API_KEY", "OPENAI_API_KEY", "ANTHROPIC_AUTH_TOKEN" }
                .Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
            eco = valor;
            saida.WriteLine("eco cru: " + valor);
            saida.WriteLine("{\"type\":\"item.completed\",\"item\":{\"type\":\"agent_message\",\"text\":" + JsonSerializer.Serialize("eco json padrão: " + valor) + "}}");
            saida.WriteLine("{\"type\":\"item.completed\",\"item\":{\"type\":\"agent_message\",\"text\":" + JsonSerializer.Serialize("eco json relaxado: " + valor, Opcoes) + "}}");
            Console.Error.WriteLine("eco erro: " + valor);
        }

        // Inundações: uma linha enorme sem quebra; muitas linhas na saída; muitas linhas no erro.
        var semQuebra = Inteiro(cenario["inundacao_sem_quebra_mb"], 0);
        if (semQuebra > 0)
        {
            var bloco = new string('x', 64 * 1024);
            for (var i = 0; i < semQuebra * 16; i++) saida.Write(bloco);
            saida.Write("\nfim da inundação sem quebra\n");
        }
        var linhasMb = Inteiro(cenario["inundacao_linhas_mb"], 0);
        if (linhasMb > 0)
        {
            var linha = new string('y', 1000);
            for (var i = 0; i < linhasMb * 1024; i++) saida.WriteLine(linha);
            saida.WriteLine("fim da inundação de linhas");
        }
        var erroMb = Inteiro(cenario["inundacao_erro_mb"], 0);
        if (erroMb > 0)
        {
            var linha = new string('e', 1000);
            for (var i = 0; i < erroMb * 1024; i++) Console.Error.WriteLine(linha);
        }

        Dormir(Inteiro(cenario["dormir_ms"], 0));

        if (ultima is not null && (cenario["ultima_mensagem"] is not null || eco.Length > 0))
            File.WriteAllText(ultima, Texto(cenario["ultima_mensagem"], "") + (eco.Length > 0 ? "ultima: " + eco : ""), Utf8);
        Entregar(Path.Combine(cwd, ".pmvni-ai", "analise"), pdf: false);
        return Inteiro(cenario["codigo"], 0);
    }

    static string CaminhoRelatorio()
    {
        var r = Texto(cenario["relatorio"], "relatorio_dados_0001.json");
        return Path.IsPathRooted(r) ? r : Path.Combine(pastaCenario, r);
    }

    /// <summary>Grava o relatório e o delivery.json como o cenário manda ("ok" é o padrão).</summary>
    static void Entregar(string pasta, bool pdf)
    {
        var modo = Texto(cenario["delivery"], pastaCenario.Length > 0 ? "ok" : "ausente");
        if (modo == "ausente") return;
        Directory.CreateDirectory(pasta);
        var delivery = Path.Combine(pasta, "delivery.json");
        if (modo == "json_invalido") { File.WriteAllText(delivery, "{ isso não é json", Utf8); return; }
        if (modo == "sem_document") { GravarJson(delivery, new JsonObject { ["registry"] = "x" }); return; }

        var local = Environment.GetEnvironmentVariable("PMVNI_PROCESSO_ORIGEM") is not null;
        if (local) pdf = true;
        var documento = Path.Combine(pasta, "relatorio_dados.json");
        File.Copy(CaminhoRelatorio(), documento, overwrite: true);
        var obj = new JsonObject { ["registry"] = Path.Combine(pasta, "registry.json"), ["document"] = modo == "fora" ? CaminhoRelatorio() : documento };
        if (pdf)
        {
            var arquivoPdf = Path.Combine(pasta, "relatorio.pdf");
            File.WriteAllText(arquivoPdf, "%PDF-1.4 falso", Utf8);
            obj["pdf"] = arquivoPdf;
        }
        obj["visual_audit"] = Path.Combine(pasta, "auditoria_visual.json");
        GravarJson(delivery, obj);
        if (local && modo == "ok")
        {
            // Recibos sintéticos com o mesmo vínculo entre entrega, montagem e estado que o controlador em produção.
            static string Sha(string caminho) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(caminho)));
            var arquivo = obj["pdf"]!.GetValue<string>();
            var montagem = Path.Combine(pasta, "montagem.json");
            GravarJson(montagem, new JsonObject { ["pdf_sha256"] = Sha(arquivo), ["document_sha256"] = Sha(documento),
                ["delivery_sha256"] = Sha(delivery) });
            GravarJson(Path.Combine(pasta, "engine_state.json"), new JsonObject
            {
                ["case"] = Directory.GetParent(pasta)!.Parent!.FullName,
                ["editor_execution"] = Environment.GetEnvironmentVariable("PMVNI_EXECUCAO_ID"),
                ["gate"] = new JsonObject { ["validators"] = "ALL_PASSED", ["pdf"] = arquivo, ["pdf_sha256"] = Sha(arquivo) },
                ["stages"] = new JsonObject { ["produce"] = new JsonObject { ["evidence"] = new JsonArray(
                    new JsonObject { ["path"] = montagem, ["sha256"] = Sha(montagem) }) } },
            });
        }
    }

    static void GravarJson(string caminho, JsonNode obj)
    {
        var tmp = caminho + "." + Environment.ProcessId + ".tmp";
        File.WriteAllText(tmp, obj.ToJsonString(Opcoes), Utf8);
        // Quem lê o arquivo naquele instante (o situacao, o editor, o antivírus) o segura por milissegundos: a troca espera, nunca derruba o agente.
        for (var i = 1; ; i++)
        {
            try { File.Move(tmp, caminho, overwrite: true); return; }
            catch (Exception e) when ((e is IOException or UnauthorizedAccessException) && i < 3000) { Thread.Sleep(10); }
        }
    }

    // ---------------------------------------------------------------- python + executar_analise_62.py (rota ChatGPT, Tarefa 12)

    /// <summary>O papel do controlador do analise (<c>python -B -X utf8 executar_analise_62.py --case P [--inputs …]</c>), no contrato da Tarefa 2: saída
    /// 0 (ENTREGUE ou ETAPA_OK), 20 (AGUARDANDO_COTA), 21 (DECISAO) ou 1 (FALHA), com o JSON da situação na última linha. Cada chamada usa o passo seguinte de
    /// <c>analise62</c> do cenário (o último se repete); o que o passo não diz vem do topo do cenário (eventos, erro, filho, dormir_ms, delivery…).
    /// Grava <c>recebido.json</c> e <c>pids.json</c> como o <c>exec</c> e acrescenta uma linha <c>analise62</c> ao <c>chamadas.txt</c>.</summary>
    static int Analise62(string[] args)
    {
        var caso = Valor(args, "--case") ?? Environment.CurrentDirectory;
        var cwd = Environment.CurrentDirectory;
        var controle = Path.Combine(caso, ".pmvni-ai", "agente-falso");
        Directory.CreateDirectory(controle);
        var contador = Path.Combine(controle, "analise62-chamadas.txt");
        File.AppendAllText(contador, "x\n", Utf8);
        var n = File.ReadAllLines(contador, Utf8).Length;
        var passos = cenario["analise62"] as JsonArray;
        var passo = passos is { Count: > 0 } ? passos[Math.Min(n, passos.Count) - 1] as JsonObject : null;
        JsonNode? Campo(string nome) => passo is not null && passo.ContainsKey(nome) ? passo[nome] : cenario[nome];

        string entrada;
        using (var stdin = new StreamReader(Console.OpenStandardInput(), Utf8)) entrada = stdin.ReadToEnd();
        var pids = new JsonObject { ["pai"] = Environment.ProcessId };
        if (Campo("filho")?.GetValue<bool>() == true)
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            psi.ArgumentList.Add("dormir");
            var filho = Process.Start(psi);
            if (filho is not null) pids["filho"] = filho.Id;
        }
        GravarJson(Path.Combine(controle, "pids.json"), pids);

        var (textoChave, variavel) = Chave();
        var rota = Environment.GetEnvironmentVariable("PMVNI_ANALISE_ROTA_CODEX") ?? "-";
        var primeiroDoPath = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).FirstOrDefault() ?? "";
        GravarJson(Path.Combine(controle, "recebido.json"), new JsonObject
        {
            ["argv"] = new JsonArray(args.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
            ["cwd"] = cwd, ["cd"] = caso, ["entrada"] = entrada, ["chave"] = textoChave, ["variavel"] = variavel, ["rota"] = rota,
            ["path0"] = primeiroDoPath,
            // Tarefa 19: a tabela de modelos que o editor passou (o caminho do arquivo no registro); null sem ela.
            ["modelos"] = Environment.GetEnvironmentVariable("PMVNI_MODELOS_POR_ROTA"),
        });
        File.AppendAllText(Path.Combine(controle, "chamadas.txt"),
            "analise62\t" + JsonSerializer.Serialize(args, Opcoes) + "\t" + textoChave + "\t" + rota + "\t"
            + DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "\n", Utf8);

        var intervalo = Inteiro(Campo("intervalo_ms"), 0);
        if (Campo("eventos") is JsonArray eventos)
            foreach (var e in eventos)
            {
                saida.WriteLine(e?.GetValue<string>() ?? "");
                if (intervalo > 0) Thread.Sleep(intervalo);
            }
        var linhas = Inteiro(Campo("linhas"), 0);
        for (var i = 1; i <= linhas; i++) saida.WriteLine("linha " + i);
        if (Campo("erro") is JsonArray erros)
            foreach (var e in erros) Console.Error.WriteLine(e?.GetValue<string>() ?? "");

        // Controlador que repete a chave (um "echo" de um filho dele): crua e escapada como JSON, na saída e no erro.
        if (Campo("ecoar_chave")?.GetValue<bool>() == true)
        {
            var valor = new[] { "CODEX_API_KEY", "ANTHROPIC_API_KEY", "OPENAI_API_KEY", "ANTHROPIC_AUTH_TOKEN" }
                .Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? "";
            saida.WriteLine("eco cru: " + valor);
            saida.WriteLine("eco json padrão: " + JsonSerializer.Serialize(valor));
            saida.WriteLine("eco json relaxado: " + JsonSerializer.Serialize(valor, Opcoes));
            Console.Error.WriteLine("eco erro: " + valor);
        }
        var semQuebra = Inteiro(Campo("inundacao_sem_quebra_mb"), 0);
        if (semQuebra > 0)
        {
            var bloco = new string('x', 64 * 1024);
            for (var i = 0; i < semQuebra * 16; i++) saida.Write(bloco);
            saida.Write("\nfim da inundação sem quebra\n");
        }
        var linhasMb = Inteiro(Campo("inundacao_linhas_mb"), 0);
        if (linhasMb > 0)
        {
            var linha = new string('y', 1000);
            for (var i = 0; i < linhasMb * 1024; i++) saida.WriteLine(linha);
            saida.WriteLine("fim da inundação de linhas");
        }
        var erroMb = Inteiro(Campo("inundacao_erro_mb"), 0);
        if (erroMb > 0)
        {
            var linha = new string('e', 1000);
            for (var i = 0; i < erroMb * 1024; i++) Console.Error.WriteLine(linha);
        }
        Dormir(Inteiro(Campo("dormir_ms"), 0));

        var codigoCenario = Inteiro(Campo("codigo"), 0);
        var situacao = Texto(Campo("situacao"), codigoCenario == 0 ? "ENTREGUE" : "FALHA");
        var motivo = Texto(Campo("motivo"), situacao == "FALHA" ? "falhou de propósito" : "");
        // Decisão respondida pelo editor: o arquivo que a decisão anterior nomeou tem de existir; o conteúdo vai para o chamadas.txt.
        if (Texto(Campo("exigir_resposta"), "") is { Length: > 0 } exigida)
        {
            var arquivo = Path.IsPathRooted(exigida) ? exigida : Path.Combine(caso, ".pmvni-ai", "analise", exigida);
            if (File.Exists(arquivo))
                File.AppendAllText(Path.Combine(controle, "chamadas.txt"), "resposta\t" + File.ReadAllText(arquivo, Utf8).ReplaceLineEndings(" ") + "\n", Utf8);
            else { situacao = "FALHA"; motivo = "a resposta da decisão não foi gravada: " + arquivo; }
        }
        if (situacao == "ENTREGUE") Entregar(Path.Combine(caso, ".pmvni-ai", "analise"), pdf: false);
        var retomar = Campo("retomar_em_s") is JsonValue v && v.TryGetValue<double>(out var s)
            ? (JsonNode?)DateTime.UtcNow.AddSeconds(s).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture) : null;
        var final = new JsonObject
        {
            ["situacao"] = situacao, ["etapa"] = Texto(Campo("etapa"), "final_review"), ["retomar_em_utc"] = retomar, ["motivo"] = motivo,
            ["decisao"] = Campo("decisao")?.DeepClone(),
        };
        if (!(Campo("sem_json")?.GetValue<bool>() ?? false)) saida.WriteLine(final.ToJsonString(Opcoes));
        if (passo?["codigo"] is null && situacao != "FALHA")
            return situacao switch { "AGUARDANDO_COTA" => 20, "DECISAO" => 21, _ => 0 };
        return situacao == "FALHA" && codigoCenario == 0 ? 1 : codigoCenario;
    }

    // ---------------------------------------------------------------- python + pro_runtime.py

    static readonly string[] Etapas = { "prepare", "analyze", "technical_audit", "produce", "audit", "final_review" };

    static readonly Dictionary<string, string> Rotulos = new()
    {
        ["CONCLUIDO"] = "concluída", ["FALHOU"] = "parou com erro", ["OBJECOES"] = "parou com objeções da revisão final",
        ["PAUSADO_COTA"] = "pausada: cota do Claude esgotada", ["CANCELADO"] = "cancelada", ["EM_ANDAMENTO"] = "em andamento",
        ["AGUARDANDO_COTA"] = "aguardando a renovação da cota", ["INTERROMPIDA"] = "interrompida (processo encerrado)",
        ["INICIANDO"] = "iniciando", ["NAO_PARTIU"] = "não partiu (a janela não abriu)",
        ["DECISAO"] = "aguardando a decisão do analista", ["FALHA"] = "parou com erro",
    };

    static string Agora() => DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");

    static bool Vivo(int pid)
    {
        if (pid <= 0) return false;
        try { return !Process.GetProcessById(pid).HasExited; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    static JsonObject? LerStatus(string controle)
    {
        var caminho = Path.Combine(controle, "auto-status.json");
        for (var i = 0; i < 20; i++)
        {
            try
            {
                if (!File.Exists(caminho)) return null;
                using var fs = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);   // não segura o arquivo contra a troca
                using var leitor = new StreamReader(fs, Utf8);
                return JsonNode.Parse(leitor.ReadToEnd())!.AsObject();
            }
            catch (IOException) { Thread.Sleep(20); }
            catch (JsonException) { Thread.Sleep(20); }
        }
        return null;
    }

    static void GravarStatus(string controle, JsonObject status)
    {
        Directory.CreateDirectory(controle);
        status["atualizado_em"] = Agora();
        GravarJson(Path.Combine(controle, "auto-status.json"), status);
    }

    static void Evento(JsonObject status, string texto)
    {
        var lista = status["eventos"] as JsonArray ?? new JsonArray();
        lista.Add(new JsonObject { ["quando"] = Agora(), ["texto"] = texto });
        status["eventos"] = lista;
    }

    static void AcrescentarLog(string controle, string linha) =>
        File.AppendAllText(Path.Combine(controle, "auto-log.txt"), linha + "\n", Utf8);

    static int Python(string[] args)
    {
        var i = Array.IndexOf(args, "--case");
        var caso = args[i + 1];
        var acao = args.Length > i + 2 ? args[i + 2] : "";
        var controle = Path.Combine(caso, ".pmvni-ai", "analise-pro");
        var pastaFalso = Path.Combine(caso, ".pmvni-ai", "agente-falso");
        Directory.CreateDirectory(pastaFalso);
        File.AppendAllText(Path.Combine(pastaFalso, "chamadas.txt"),
            acao + "\t" + JsonSerializer.Serialize(args, Opcoes) + "\t" + Chave().Texto + "\t"
            + (Environment.GetEnvironmentVariable("PMVNI_ANALISE_PRO_ROTA") ?? "-")   // a rota que o editor declarou
            + "\n", Utf8);
        // Tarefa 19: a tabela de modelos que o editor passou a esta ação (o caminho; "-" sem ela), num arquivo à parte para não mudar as colunas acima.
        File.AppendAllText(Path.Combine(pastaFalso, "modelos.txt"), acao + "\t" + (Environment.GetEnvironmentVariable("PMVNI_MODELOS_POR_ROTA") ?? "-") + "\n", Utf8);

        try
        {
            switch (acao)
            {
                case "iniciar": return Iniciar(caso, controle);
                case "situacao": return Situacao(caso, controle);
                case "auto": return Auto(caso, controle, Pai(args));
                default: return Uso();
            }
        }
        catch (Exception e)
        {
            // Um processo que cai em silêncio deixa o teste esperando por um status que nunca vem: o motivo fica ao lado das chamadas.
            try { File.AppendAllText(Path.Combine(pastaFalso, "erros.txt"), acao + "\t" + e + "\n", Utf8); } catch (IOException) { }
            throw;
        }
    }

    /// <summary>Um registro de como a análise automática partiu (ao lado das chamadas), para um teste que espera por ela saber o que houve.</summary>
    static void DiagnosticoDaPartida(string caso, string texto)
    {
        try
        {
            var pasta = Path.Combine(caso, ".pmvni-ai", "agente-falso");
            Directory.CreateDirectory(pasta);
            File.AppendAllText(Path.Combine(pasta, "partidas.txt"), Agora() + " " + texto + "\n", Utf8);
        }
        catch (IOException) { }
    }

    const int TentativasDeSubida = 3;
    const int PrazoDaSubidaMs = 10_000;

    /// <summary>O arquivo que o auto grava ao subir (o pid dele): é o que o iniciar espera antes de responder.</summary>
    static string MarcaDoAuto(string controle) => Path.Combine(controle, "auto-subiu.txt");

    static int Iniciar(string caso, string controle)
    {
        var atual = LerStatus(controle);
        var situacaoAtual = Texto(atual?["situacao"], "");
        if (atual is not null && (situacaoAtual is "EM_ANDAMENTO" or "AGUARDANDO_COTA") && Vivo(Inteiro(atual["pid"], 0)))
        {
            saida.WriteLine(new JsonObject { ["situacao"] = "JA_EM_ANDAMENTO", ["etapa"] = atual["etapa"]?.DeepClone() }.ToJsonString(Opcoes));
            return 0;
        }
        var inicio = Agora();
        var status = new JsonObject { ["case"] = caso, ["situacao"] = "INICIANDO", ["pid"] = null, ["inicio"] = inicio };
        Evento(status, "Partida pedida pela conversa");
        GravarStatus(controle, status);

        // Parte a si mesmo desanexado (sem herdar os canais deste processo): UseShellExecute, como o kit abre o executar-auto.cmd pelo Explorer.
        // O auto confirma que subiu gravando a marca (antes de qualquer status); sem a marca no prazo (um processo que o sistema não deixou
        // subir, sob carga), parte de novo. Só depois de confirmado o iniciar responde, e o auto só grava EM_ANDAMENTO quando este processo sair:
        // quem acompanha nunca vê a análise andando enquanto o iniciar ainda existe (cancelar o iniciar levaria a árvore dele junto).
        var marca = MarcaDoAuto(controle);
        for (var tentativa = 1; tentativa <= TentativasDeSubida; tentativa++)
        {
            try { File.Delete(marca); } catch (IOException) { }
            var psi = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = "--case \"" + caso + "\" auto --pai " + Environment.ProcessId,
            };
            var filho = Process.Start(psi);
            DiagnosticoDaPartida(caso, "tentativa " + tentativa + ": filho pid=" + (filho?.Id.ToString() ?? "nenhum"));
            var espera = Stopwatch.StartNew();
            while (espera.ElapsedMilliseconds < PrazoDaSubidaMs && !File.Exists(marca) && filho is { HasExited: false }) Thread.Sleep(20);
            if (File.Exists(marca))
            {
                DiagnosticoDaPartida(caso, "tentativa " + tentativa + ": subiu em " + espera.ElapsedMilliseconds + " ms");
                break;
            }
            DiagnosticoDaPartida(caso, "tentativa " + tentativa + ": não subiu em " + espera.ElapsedMilliseconds + " ms (saiu=" + (filho?.HasExited ?? true)
                + (filho is { HasExited: true } ? ", código " + filho.ExitCode : "") + ")");
            try { if (filho is { HasExited: false }) filho.Kill(true); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            if (tentativa == TentativasDeSubida)
            {
                saida.WriteLine(new JsonObject { ["situacao"] = "FALHOU", ["erro"] = "O processo da análise não subiu depois de " + TentativasDeSubida + " tentativas." }.ToJsonString(Opcoes));
                return 1;
            }
        }
        saida.WriteLine(new JsonObject
        {
            ["situacao"] = "INICIADA", ["processo"] = caso, ["acompanhamento"] = Path.Combine(controle, "auto-status.json"),
            ["aviso"] = "A análise roda sozinha, numa janela minimizada.",
        }.ToJsonString(Opcoes));
        return 0;
    }

    static int Situacao(string caso, string controle)
    {
        var falha = Inteiro(cenario["codigo_consulta_situacao"], 0);
        if (falha != 0)
        {
            saida.WriteLine("Consulta ao registro indisponível.");
            return falha;
        }
        var st = LerStatus(controle);
        // O auto pode gravar o status final e sair entre a leitura e a conferência do pid: com o pid morto, relê antes de dizer "interrompida".
        if (st is not null && Texto(st["situacao"], "") is "EM_ANDAMENTO" or "AGUARDANDO_COTA" && !Vivo(Inteiro(st["pid"], 0)))
            st = LerStatus(controle) ?? st;
        if (st is null)
        {
            saida.WriteLine(new JsonObject { ["case"] = caso, ["situacao"] = "NAO_INICIADA" }.ToJsonString(Opcoes));
            return 0;
        }
        var situacao = Texto(st["situacao"], "");
        if (situacao == "INICIANDO")
        {
            if (DateTime.TryParse(Texto(st["inicio"], ""), out var inicio) && (DateTime.Now - inicio).TotalSeconds > 180)
            {
                st["situacao"] = "NAO_PARTIU";
                st["erro"] = "A janela da análise não abriu.";
            }
        }
        else if ((situacao is "EM_ANDAMENTO" or "AGUARDANDO_COTA") && !Vivo(Inteiro(st["pid"], 0)))
        {
            st["situacao"] = "INTERROMPIDA";
            st["erro"] = "O processo da análise foi encerrado antes de concluir. Rodar iniciar de novo continua de onde parou.";
        }
        var final = Texto(st["situacao"], "");
        st["rotulo"] = Rotulos.TryGetValue(final, out var rotulo) ? rotulo : final;
        var eventos = st["eventos"] as JsonArray ?? new JsonArray();
        var ultimos = new JsonArray(eventos.Skip(Math.Max(0, eventos.Count - 8)).Select(e => e?.DeepClone()).ToArray());
        st["eventos"] = ultimos;
        saida.WriteLine(st.ToJsonString(Opcoes));
        return 0;
    }

    /// <summary>O pid do iniciar que partiu este auto (<c>--pai N</c>), ou 0.</summary>
    static int Pai(string[] args)
    {
        var i = Array.IndexOf(args, "--pai");
        return i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out var pid) ? pid : 0;
    }

    static int Auto(string caso, string controle, int pai)
    {
        // Confirma a subida ao iniciar e espera ele sair (no máximo 15 s) antes de gravar qualquer status.
        Directory.CreateDirectory(controle);
        File.WriteAllText(MarcaDoAuto(controle), Environment.ProcessId.ToString(), Utf8);
        var esperaPai = Stopwatch.StartNew();
        while (pai > 0 && Vivo(pai) && esperaPai.ElapsedMilliseconds < 15_000) Thread.Sleep(20);
        var auto = cenario["auto"] as JsonObject ?? new JsonObject();
        var etapaMs = Inteiro(auto["etapa_ms"], 300);
        var parar = Texto(auto["parar_na_etapa"], "");
        var status = LerStatus(controle) ?? new JsonObject { ["case"] = caso, ["inicio"] = Agora() };
        status["situacao"] = "EM_ANDAMENTO";
        status["pid"] = Environment.ProcessId;
        GravarStatus(controle, status);
        AcrescentarLog(controle, "[" + Agora() + "] análise iniciada");

        foreach (var etapa in Etapas)
        {
            status["etapa"] = etapa;
            Evento(status, "Etapa " + etapa);
            GravarStatus(controle, status);
            AcrescentarLog(controle, "[" + Agora() + "] etapa " + etapa);
            // Contrato da Tarefa 2 (cota): AGUARDANDO_COTA com o horário da retomada, só na primeira passagem; depois segue sozinho.
            var marcaCota = Path.Combine(controle, "aguardou-cota.txt");
            if (etapa == Texto(auto["aguardar_cota_na_etapa"], "") && !File.Exists(marcaCota))
            {
                File.WriteAllText(marcaCota, etapa, Utf8);
                var espera = Inteiro(auto["aguardar_s"], 2);
                status["situacao"] = "AGUARDANDO_COTA";
                status["retomar_em_utc"] = DateTime.UtcNow.AddSeconds(espera).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
                status["motivo"] = "cota_conta";
                GravarStatus(controle, status);
                AcrescentarLog(controle, "[" + Agora() + "] aguardando a cota");
                Dormir(espera * 1000);
                status["situacao"] = "EM_ANDAMENTO";
                status.Remove("retomar_em_utc");
                status.Remove("motivo");
                GravarStatus(controle, status);
            }
            if (etapa == parar) Dormir(Inteiro(auto["dormir_ms"], 60000));
            else Dormir(etapaMs);
        }

        // Contrato da Tarefa 2 (decisão): sem a resposta gravada, para em DECISAO com a pergunta; com ela, segue até o fim.
        if (auto["decisao"] is JsonObject decisao)
        {
            var arquivo = Path.Combine(controle, Texto(decisao["arquivo_resposta"], "decisao_resposta.json"));
            if (!File.Exists(arquivo))
            {
                status["situacao"] = "DECISAO";
                status["decisao"] = decisao.DeepClone();
                status["fim"] = Agora();
                GravarStatus(controle, status);
                AcrescentarLog(controle, "[" + Agora() + "] aguardando a decisão do analista");
                return 0;
            }
            File.AppendAllText(Path.Combine(caso, ".pmvni-ai", "agente-falso", "chamadas.txt"), "resposta\t" + File.ReadAllText(arquivo, Utf8).ReplaceLineEndings(" ") + "\n", Utf8);
            status.Remove("decisao");
        }
        var final = Texto(auto["final"], "CONCLUIDO");
        if (final == "CONCLUIDO")
        {
            Entregar(controle, pdf: true);
            var pdf = Path.Combine(controle, "relatorio.pdf");
            if (File.Exists(pdf)) status["pdf"] = pdf;
        }
        else
        {
            status["erro"] = Texto(auto["erro"], "parou");
        }
        status["situacao"] = final;
        status["fim"] = Agora();
        GravarStatus(controle, status);
        AcrescentarLog(controle, "[" + Agora() + "] fim: " + final);
        return 0;
    }
}
