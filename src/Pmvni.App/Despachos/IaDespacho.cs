using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>A IA no Novo despacho (correções 2026-11-15), só sob comando (Tarefa 15): aplica as instruções de modificação escritas na caixa
/// acima da prévia. As exigências vindas do relatório (só o que não atende) são montadas pelo editor, sem IA (<see cref="ResumoExigencias"/>). Usa o Claude Code (<c>claude -p</c>) ou, sem ele, o Codex (<c>codex exec</c>), com a
/// conta já logada no programa; nada é gravado: a resposta só troca as exigências do rascunho.</summary>
internal static class IaDespacho
{
    /// <summary>As regras de redação das exigências, do próprio editor (Tarefa 22: o despacho deixou de ser plugin do kit). Valem só quando o
    /// usuário pede ("Ajustar com IA", a instrução acima da prévia); nada depende de plugin instalado.</summary>
    internal const string Regras =
        "Você redige exigências de despacho de correção da Secretaria Municipal de Obras de Venda Nova do Imigrante/ES. " +
        "Texto curto, técnico e neutro, em português do Brasil. Só entram itens NÃO ATENDE, FALTA COMPROVAR e INFORMAÇÕES DIVERGENTES; " +
        "itens que atendem nunca aparecem. Cada exigência diz o problema, o local, a correção e o fundamento confirmado, nessa ordem " +
        "(primeiro o problema, depois o que fazer), sem repetir o texto técnico inteiro do relatório, sem hipóteses nem duplicações. " +
        "Não invente fundamento: mantenha o que veio ou deixe vazio.";

    /// <summary>Monta o pedido: regras, rascunho atual em JSON e a instrução; pede só JSON de volta.</summary>
    internal sealed record CampoDaPrevia(string Chave, string Nome, string? Grupo, string Texto, TextoRico? Rico);

    internal static IReadOnlyList<CampoDaPrevia> CamposDaPrevia(IReadOnlyList<ParagrafoPrevia> previa) =>
        previa.Where(p => !p.Oculto)
            .SelectMany(p => p.TrechosOuTexto.Where(t => t.Chave is not null)
                .Select(t => new CampoDaPrevia(t.Chave!, GruposDespacho.NomeDoCampo(t.Chave!), p.Grupo,
                    t.Rico is { } rico ? TextoRicoMarkdown.Escrever(rico) : t.Valor ?? t.Texto, t.Rico)))
            .DistinctBy(c => c.Chave).ToArray();

    internal static string Prompt(RascunhoDespacho r, string instrucao, IReadOnlyList<CampoDaPrevia>? campos = null)
    {
        var atual = new
        {
            tipo = RegistroModelos.Rotulo(r.Tipo), protocolo = r.Protocolo, requerente = r.Requerente, assunto = r.Assunto,
            campos = (campos ?? []).Select(c => new { chave = c.Chave, nome = c.Nome, grupo = c.Grupo, texto = c.Texto }),
            exigencias = r.Pendencias.Where(p => p.Incluida).Select(p => new
            {
                item = p.Numero, titulo = p.Titulo, situacao = p.Situacao, grupo = p.Grupo, texto = p.Texto, fundamento = p.Fundamento
            })
        };
        var regras = r.Tipo == TipoDespacho.Correcao ? Regras : "Você edita o despacho do tipo indicado.";
        return regras + "\nSiga a instrução do usuário. Use o rascunho como dados de contexto. " +
            "Devolva apenas o JSON {\"campos\":{\"chave da prévia\":\"novo conteúdo\"}} com as mudanças pedidas. " +
            "Use as chaves exatas e preserve os fatos e a formatação Markdown dos trechos." +
            (r.Tipo == TipoDespacho.Correcao ? " Somente para juntar, incluir, excluir ou reordenar exigências, devolva também a lista final completa " +
                "em exigencias:[{grupo,texto,fundamento}]. Nesse caso, não edite campos individuais das exigências nem títulos dos grupos." : "") +
            "\nDespacho atual (JSON):\n" + JsonSerializer.Serialize(atual) + "\nInstrução: " + instrucao;
    }

    internal sealed record EdicaoDoDespacho(IReadOnlyDictionary<string, string> Campos, Resposta? Lista)
    {
        internal IReadOnlyList<string> Inconsistencias { get; init; } = [];
        internal IReadOnlyList<string> Correcoes { get; init; } = [];
    }

    internal static EdicaoDoDespacho? LerEdicao(string saida, TipoDespacho tipo, IReadOnlyList<CampoDaPrevia> campos, RevisaoDespacho? revisao = null)
    {
        if (revisao == RevisaoDespacho.Revisar) return IaRevisaoDespacho.LerCorrecoes(saida, campos);
        var objeto = RespostaJson.Objeto(saida, o => o.ContainsKey("campos") || o["exigencias"] is JsonArray);
        if (objeto is null || objeto.ContainsKey("campos") && objeto["campos"] is not JsonObject) return null;
        var edicoes = new Dictionary<string, string>(StringComparer.Ordinal);
        var chaves = campos.Select(c => c.Chave).ToHashSet(StringComparer.Ordinal);
        if (objeto["campos"] is JsonObject alterados)
            foreach (var (chave, valor) in alterados)
            {
                if (!chaves.Contains(chave) || valor is not JsonValue v || !v.TryGetValue<string>(out var texto)) return null;
                edicoes.Add(chave, texto);
            }
        if (revisao == RevisaoDespacho.Reescrever) return IaRevisaoDespacho.Conferir(objeto, edicoes, campos);
        if (!objeto.ContainsKey("exigencias")) return new(edicoes, null);
        if (tipo != TipoDespacho.Correcao || edicoes.Keys.Any(c => c.StartsWith("grupo:") || c.StartsWith("exigencia:"))) return null;
        return Ler(objeto.ToJsonString()) is { } lista ? new(edicoes, lista) : null;
    }

    internal static void AplicarEdicao(RascunhoDespacho r, EdicaoDoDespacho edicao, IReadOnlyList<CampoDaPrevia> campos)
    {
        foreach (var (chave, texto) in edicao.Campos)
        {
            var campo = campos.First(c => c.Chave == chave);
            if (campo.Texto == texto) continue;
            if (ConteudoDespacho.AceitaFormatacao(chave))
                ConteudoDespacho.AplicarEdicaoRica(r, chave, TextoRicoMarkdown.Ler(texto, campo.Rico));
            else ConteudoDespacho.AplicarEdicao(r, chave, texto);
        }
        if (edicao.Lista is not { } lista) return;
        if (lista.Protocolo is { Length: > 0 } pr) r.DefinirCabecalho("protocolo", pr);
        if (lista.Requerente is { Length: > 0 } rq) r.DefinirCabecalho("requerente", rq);
        if (lista.Assunto is { Length: > 0 } a) r.DefinirCabecalho("assunto", a);
        if (!r.Pendencias.Where(p => p.Incluida).Select(p => (p.Grupo, p.Texto, p.Fundamento)).SequenceEqual(lista.Exigencias))
            r.SubstituirExigencias(lista.Exigencias);
    }

    // ---------- resumo do despacho gerado a partir do relatório (2026-12-07) ----------

    /// <summary>As regras do resumo: a IA reescreve o despacho montado pelo editor (as pendências incluídas do relatório, já sem os itens
    /// excluídos e ocultos) de forma resumida e institucional, agrupando por assunto. Só o que veio entra; nada é inventado.</summary>
    internal const string RegrasResumo =
        "Você redige o despacho de correção de projeto da Secretaria Municipal de Obras de Venda Nova do Imigrante/ES a partir das pendências " +
        "de um relatório de análise. O despacho é APENAS um resumo do relatório: texto curto e objetivo, sem explicações. Reescreva as exigências de forma RESUMIDA, em texto institucional curto, em português do Brasil formal, " +
        "no imperativo institucional (\"Apresentar…\", \"Corrigir…\", \"Compatibilizar…\", \"Indicar…\"). Regras:\n" +
        "1. Agrupe as exigências por assunto, nesta ordem quando houver: titularidade e documentação; implantação e afastamentos; índices " +
        "urbanísticos; iluminação e ventilação; acessibilidade; instalações; representação gráfica e cotas; outros. O campo \"grupo\" é o " +
        "título do assunto, em MAIÚSCULAS (ex.: \"TITULARIDADE E DOCUMENTAÇÃO\").\n" +
        "2. Uma exigência por assunto quando possível: junte as pendências do mesmo assunto numa só, sem perder nenhuma providência pedida.\n" +
        "3. Cada exigência é curta e objetiva: o problema e a correção a fazer, em uma frase (no máximo duas), sem justificativas.\n" +
        "4. Não repita o texto técnico do relatório (medidas, contas e descrições longas): resuma o que o requerente precisa fazer.\n" +
        "5. Nada de hipóteses, suposições, recomendações nem itens que atendem: só o que está nas pendências recebidas.\n" +
        "6. O campo \"fundamento\" leva SOMENTE os fundamentos que vieram nas pendências do assunto (junte-os com \"; \" se forem vários, sem " +
        "repetir), de forma objetiva: só a norma e o dispositivo (ex.: \"Lei Municipal nº 1.234/2011, art. 45\"), sem transcrever nem explicar " +
        "o texto da lei. Nunca invente lei, artigo ou norma; sem fundamento recebido, deixe o campo vazio.\n" +
        "7. Não mude protocolo, requerente nem assunto; não acrescente saudação, fechamento nem assinatura.";

    /// <summary>Monta o pedido de resumo: as regras e as pendências incluídas do rascunho (item, situação, texto e fundamento), em JSON;
    /// pede só o JSON das exigências de volta (<see cref="Ler"/> lê a resposta).</summary>
    internal static string PromptResumo(RascunhoDespacho r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var pendencias = new JsonArray(r.Pendencias.Where(p => p.Incluida).Select(p => (JsonNode)new JsonObject
        {
            ["item"] = p.Numero, ["situacao"] = EtiquetasSituacao.Texto(p.Situacao), ["titulo"] = p.Titulo, ["grupo"] = p.Grupo,
            ["texto"] = p.Texto, ["fundamento"] = p.Fundamento,
        }).ToArray());
        var atual = new JsonObject { ["protocolo"] = r.Protocolo, ["requerente"] = r.Requerente, ["assunto"] = r.Assunto, ["pendencias"] = pendencias };
        // Acentos como estão (sem escape \u): a IA lê o texto do relatório tal qual.
        var opcoes = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        return RegrasResumo + "\n\nPendências do relatório (JSON):\n" + atual.ToJsonString(opcoes) +
               "\n\nResponda SOMENTE com um JSON no formato {\"exigencias\": [{\"grupo\": \"ASSUNTO\", \"texto\": \"…\", \"fundamento\": \"…\"}]}, " +
               "na ordem em que as exigências devem sair no despacho, sem comentários.";
    }

    /// <summary>Lê a resposta do resumo e a confere contra o rascunho: resposta fora do formato ou sem nenhuma exigência é null (o despacho
    /// determinístico fica). Os títulos de assunto saem em maiúsculas (como os grupos do modelo do kit) e um fundamento que a IA escreveu
    /// sem nenhum item incluído ter fundamento é descartado (inventado).</summary>
    internal static IReadOnlyList<(string Grupo, string Texto, string Fundamento)>? LerResumo(string saida, RascunhoDespacho r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (Ler(saida ?? "") is not { Exigencias.Count: > 0 } resp) return null;
        var temFundamento = r.Pendencias.Any(p => p.Incluida && p.Fundamento.Trim().Length > 0);
        var cultura = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");
        return resp.Exigencias.Select(e => (
            TextoEditado.Normalizar(e.Grupo.Length > 0 ? e.Grupo : r.GrupoPadrao).ToUpper(cultura),
            TextoEditado.Normalizar(e.Texto),
            temFundamento ? TextoEditado.Normalizar(e.Fundamento) : "")).ToList();
    }

    internal sealed record Resposta(string? Protocolo, string? Requerente, string? Assunto, IReadOnlyList<(string Grupo, string Texto, string Fundamento)> Exigencias);

    /// <summary>Lê a resposta do despacho. Sem a lista "exigencias" (ou com outro formato) é resposta inválida: null, e nada muda —
    /// nunca uma lista vazia que apagaria as exigências (auditoria 2026-11-16).</summary>
    internal static Resposta? Ler(string saida)
    {
        if (RespostaJson.Objeto(saida, o => o["exigencias"] is JsonArray) is not { } o) return null;
        static string? T(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        var lista = new List<(string Grupo, string Texto, string Fundamento)>();
        foreach (var entrada in (JsonArray)o["exigencias"]!)
        {
            if (entrada is not JsonObject e || T(e["texto"]) is not { } texto || string.IsNullOrWhiteSpace(texto))
                return null;
            if ((e["grupo"] is not null && T(e["grupo"]) is null) || (e["fundamento"] is not null && T(e["fundamento"]) is null))
                return null;
            lista.Add((T(e["grupo"]) ?? "", texto, T(e["fundamento"]) ?? ""));
        }
        return new Resposta(T(o["protocolo"]), T(o["requerente"]), T(o["assunto"]), lista);
    }

    /// <summary>Tempo máximo de uma pergunta à IA; passado isso, o programa é encerrado e o usuário recebe a mensagem.</summary>
    internal static readonly TimeSpan Limite = TimeSpan.FromMinutes(10);

    /// <summary>Tempo máximo do resumo do despacho (2026-12-07): a correção automática espera por ele antes de gerar, então é mais curto;
    /// vencido, fica o despacho determinístico com o motivo e o botão para tentar de novo.</summary>
    internal static readonly TimeSpan LimiteResumo = TimeSpan.FromMinutes(5);

    /// <summary>Opções de uma pergunta à IA (revisão do relatório, 2026-11-16). <see cref="PreferirCodex"/>: usa o Codex quando ele existe
    /// (o padrão é o Claude Code primeiro); <see cref="ArgumentosCodex"/>: modelo e esforço (<see cref="ModeloIaAjuste.ArgumentosCodex"/>);
    /// <see cref="SemArquivos"/>: a IA responde só com o que está no pedido, numa pasta vazia, sem ferramentas de leitura e sem guardar a
    /// conversa no Codex (<c>--ephemeral</c>); <see cref="Limite"/>: tempo máximo (null = <see cref="IaDespacho.Limite"/>).
    /// Modelos de IA (2026-11-17): <see cref="ArgumentosClaude"/>: modelo e nível no Claude Code (<c>--model</c>/<c>--effort</c>,
    /// <see cref="EscolhaIa.Argumentos"/>); <see cref="Ambiente"/>: ajusta as variáveis do processo filho (tira as chaves herdadas e, nas
    /// APIs, põe só a chave da fonte escolhida — <c>AmbienteFilho.Aplicar</c>).</summary>
    internal sealed record OpcoesIa(bool PreferirCodex = false, IReadOnlyList<string>? ArgumentosCodex = null, bool SemArquivos = false, TimeSpan? Limite = null,
        IReadOnlyList<string>? ArgumentosClaude = null, Action<IDictionary<string, string?>>? Ambiente = null, ComandoIa? ComandoPontual = null,
        bool ClaudeStreamJson = false)
    {
        // Só a consulta visual do PDF pede os eventos para ler o consumo da chamada.
        internal Action<string>? EventosCodex { get; init; }
    }

    /// <summary>A linha de comando de uma pergunta: o programa, os argumentos (sempre separados) e, no Codex, o arquivo da resposta final.</summary>
    internal sealed record ComandoIa(string Programa, IReadOnlyList<string> Argumentos, string? UltimaMensagem, bool Codex);

    /// <summary>Monta a linha de comando. Sem <paramref name="opcoes"/>: o Claude Code se existir, senão o Codex, como sempre (Novo despacho).
    /// Sem programa nenhum: <see cref="InvalidOperationException"/>.</summary>
    internal static ComandoIa Montar(string? claude, string? codex, string dir, bool comPasta, IReadOnlyList<string> extras, OpcoesIa? opcoes = null)
    {
        var temClaude = !string.IsNullOrEmpty(claude);
        var temCodex = !string.IsNullOrEmpty(codex);
        var usarCodex = temCodex && (!temClaude || opcoes?.PreferirCodex == true);
        var semArquivos = opcoes?.SemArquivos == true;
        var args = new List<string>();
        if (usarCodex)
        {
            var ultima = Path.Combine(Path.GetTempPath(), "pmvni-ia-" + Guid.NewGuid().ToString("N") + ".txt");
            args.AddRange(["-a", "never", "exec", "--skip-git-repo-check", "--sandbox", "read-only"]);
            args.AddRange(["--disable", "plugins", "--disable", "apps", "--disable", "hooks", "-c", "web_search=\"disabled\""]);
            if (semArquivos || !comPasta) args.AddRange(["--disable", "shell_tool"]);
            if (semArquivos) args.Add("--ephemeral");
            if (opcoes?.EventosCodex is not null) args.Add("--json");
            args.AddRange(["-c", Pmvni.Agentes.RotaCodex.JanelaEditor]);
            if (opcoes?.ArgumentosCodex is { } modelo) args.AddRange(modelo);
            args.AddRange(["--cd", dir, "--output-last-message", ultima, "-"]);
            return new ComandoIa(codex!, args, ultima, true);
        }
        if (!temClaude)
            throw new InvalidOperationException("Nenhum programa de IA encontrado. Instale e entre no Claude Code ou no Codex em Ajustes › Inteligência artificial.");
        var stream = opcoes?.ClaudeStreamJson == true;
        args.AddRange(["-p", "--output-format", stream ? "stream-json" : "text", "--permission-mode", "dontAsk", "--strict-mcp-config", "--disable-slash-commands",
            "--settings", """{"disableAllHooks":true}""", "--tools", comPasta && !semArquivos ? "Read,Grep,Glob" : ""]);
        if (stream) args.AddRange(["--input-format", "stream-json", "--verbose"]);
        if (opcoes?.ArgumentosClaude is { } escolha) args.AddRange(escolha);
        if (comPasta && !semArquivos)
        {
            args.Add("--allowedTools");
            args.Add("Read Grep Glob");
            foreach (var d in extras) { args.Add("--add-dir"); args.Add(d); }
        }
        return new ComandoIa(claude!, args, null, false);
    }

    /// <summary>A pasta vazia onde rodam as perguntas sem arquivos (a IA não tem o que explorar).</summary>
    internal static string PastaVazia()
    {
        var d = Path.Combine(Path.GetTempPath(), "pmvni-ia-sem-arquivos");
        Directory.CreateDirectory(d);
        return d;
    }

    // Plugins e apps desligados ainda deixam os servidores MCP declarados pelo usuário.
    // Consulta o catálogo local com os mesmos ajustes e desativa só esses servidores na chamada.
    internal static IReadOnlyList<string> DesativarServidores(string catalogo)
    {
        using var lista = JsonDocument.Parse(catalogo);
        var argumentos = new List<string>();
        foreach (var servidor in lista.RootElement.EnumerateArray())
        {
            if (servidor.GetProperty("enabled").ValueKind == JsonValueKind.False) continue;
            var nome = servidor.GetProperty("name").GetString();
            if (string.IsNullOrEmpty(nome) || nome.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
                throw new InvalidDataException("O Codex informou um nome de servidor MCP inválido.");
            argumentos.Add("-c");
            argumentos.Add($"mcp_servers.{nome}.enabled=false");
        }
        return argumentos;
    }

    /// <summary>Roda o programa da IA com o pedido no stdin e devolve a resposta. Sem programa: <see cref="InvalidOperationException"/>.
    /// Auditoria 2026-11-16: tempo-limite (<see cref="Limite"/>), o processo entra no job do editor (morre se o editor fechar) e é encerrado
    /// em qualquer saída antecipada (inclusive o Cancelar: <paramref name="ct"/>); o Claude roda sem ferramentas de escrita nem de rede; o
    /// Codex com sandbox de leitura e a resposta final lida de --output-last-message (sem o cabeçalho que ele imprime).</summary>
    internal static async Task<string> PerguntarAsync(string? claude, string? codex, string prompt, CancellationToken ct,
        string? pasta = null, IReadOnlyList<string>? pastasExtras = null, OpcoesIa? opcoes = null)
    {
        var semArquivos = opcoes?.SemArquivos == true;
        var dir = semArquivos ? PastaVazia() : pasta is not null && Directory.Exists(pasta) ? pasta : Path.GetTempPath();
        var extras = semArquivos ? [] : (pastasExtras ?? []).Where(Directory.Exists).ToList();
        if (extras.Count > 0)
            prompt += "\n\nPastas que você pode ler (só leitura), além da pasta de trabalho:\n" + string.Join("\n", extras.Select(e => "- " + e));
        var comando = opcoes?.ComandoPontual ?? Montar(claude, codex, dir, pasta is not null, extras, opcoes);
        var ultima = comando.UltimaMensagem;
        if (ultima is not null) ApagarRespostasAntigas(Path.GetDirectoryName(ultima)!, DateTime.UtcNow);
        var tempo = opcoes?.Limite ?? Limite;
        var si = new ProcessStartInfo(comando.Programa);
        foreach (var a in comando.Argumentos) si.ArgumentList.Add(a);
        if (comando.Codex)
        {
            var (codigo, catalogo, _) = await Pmvni.Agentes.ExecucaoProcesso.RodarSeparadoAsync(comando.Programa,
                ["--disable", "plugins", "--disable", "apps", "mcp", "list", "--json"], dir,
                env => opcoes?.Ambiente?.Invoke(env), TimeSpan.FromSeconds(20), ct);
            if (codigo != 0) throw new InvalidOperationException("O Codex não conseguiu listar os servidores MCP para esta consulta.");
            var posicao = si.ArgumentList.Count - 1;
            foreach (var a in DesativarServidores(catalogo)) si.ArgumentList.Insert(posicao++, a);
        }
        si.RedirectStandardInput = si.RedirectStandardOutput = si.RedirectStandardError = true;
        si.UseShellExecute = false;
        si.CreateNoWindow = true;
        si.StandardInputEncoding = si.StandardOutputEncoding = si.StandardErrorEncoding = new UTF8Encoding(false);
        si.WorkingDirectory = dir;
        opcoes?.Ambiente?.Invoke(si.Environment);

        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(tempo);
        using var p = ProcessoInterno.Iniciar(si);
        var saida = p.StandardOutput.ReadToEndAsync(limite.Token);
        var erro = p.StandardError.ReadToEndAsync(limite.Token);
        try
        {
            // O programa pode fechar a entrada antes de ler tudo (sem login, executável quebrado): segue para ler o motivo.
            try
            {
                await p.StandardInput.WriteAsync(prompt.AsMemory(), limite.Token);
                p.StandardInput.Close();
            }
            catch (IOException) { }
            await p.Processo.WaitForExitAsync(limite.Token);
            string Ler(Task<string> t) => t.IsCompletedSuccessfully ? t.Result : "";
            await Task.WhenAny(Task.WhenAll(saida, erro), Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None));
            if (p.Processo.ExitCode != 0)
            {
                // O Claude Code em -p costuma escrever o motivo na saída comum, não na de erro: mostra o que vier, senão o código.
                var motivo = Ler(erro).Trim();
                if (motivo.Length == 0) motivo = Ler(saida).Trim();
                if (motivo.Length > 600) motivo = "…" + motivo[^600..];
                if (motivo.Length == 0) motivo = $"o programa terminou com o código {p.Processo.ExitCode} sem explicar o motivo ({Path.GetFileName(si.FileName)}). Confira se você entrou na conta em Ajustes › Inteligência artificial.";
                // Login vencido (2026-11-17, visto no Claude Code: "Failed to authenticate: OAuth session expired"): diz o que fazer.
                if (opcoes?.ComandoPontual is not null && LoginVencido(motivo))
                    throw new InvalidOperationException("Entre novamente no Antigravity com a conta Google e repita a consulta.");
                if (LoginVencido(motivo))
                    throw new InvalidOperationException($"O login do {(si.FileName.Contains("codex", StringComparison.OrdinalIgnoreCase) ? "Codex" : "Claude Code")} venceu. "
                        + "Entre de novo em Ajustes › Inteligência artificial (botão Entrar no cartão dele) ou escolha outra IA em Modelos de IA.");
                throw new InvalidOperationException("A IA respondeu com erro: " + motivo);
            }
            if (ultima is not null && File.Exists(ultima))
            {
                var final = await File.ReadAllTextAsync(ultima, Encoding.UTF8, CancellationToken.None);
                if (final.Trim().Length > 0)
                {
                    opcoes?.EventosCodex?.Invoke(Ler(saida));
                    return final;
                }
            }
            // A saída estruturada pode conter diagnósticos. Ela nunca é o texto da resposta.
            if (opcoes?.EventosCodex is not null) throw new InvalidOperationException("O Codex não forneceu a resposta final.");
            return Ler(saida);
        }
        // O tempo-limite pode vencer ainda na escrita do pedido (programa que não lê a entrada): é erro com mensagem, nunca um cancelamento calado.
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"A IA não respondeu em {tempo.TotalMinutes:0} minutos e foi interrompida. Tente de novo; se repetir, confira a conta em Ajustes › Inteligência artificial.");
        }
        finally
        {
            // Auditoria 2026-11-28: espera o programa encerrado soltar o arquivo da resposta antes de apagá-lo (antes, o Delete logo depois do
            // Kill falhava calado e o arquivo ficava no %TEMP%).
            try
            {
                if (!p.Processo.HasExited)
                {
                    p.Processo.Kill(true);
                    p.Processo.WaitForExit(2000);
                }
            }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            if (ultima is not null) try { File.Delete(ultima); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Apaga do %TEMP% as respostas do Codex (<c>pmvni-ia-*.txt</c>) com mais de um dia, que uma pergunta interrompida
    /// (editor fechado à força, arquivo preso) deixou para trás. As recentes podem ser de uma pergunta em curso: ficam.</summary>
    internal static void ApagarRespostasAntigas(string pasta, DateTime agoraUtc)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(pasta, "pmvni-ia-*.txt"))
                try { if (agoraUtc - File.GetLastWriteTimeUtc(f) > TimeSpan.FromDays(1)) File.Delete(f); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>A saída do programa diz que o login venceu ou não existe (Claude Code: "Failed to authenticate", "OAuth session expired",
    /// "Not logged in"; Codex: "401 Unauthorized", "Please login").</summary>
    internal static bool LoginVencido(string motivo) =>
        new[] { "Failed to authenticate", "OAuth session expired", "Not logged in", "401 Unauthorized", "Please login", "please log in" }
            .Any(t => motivo.Contains(t, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Acha o objeto JSON da resposta da IA (auditoria 2026-11-16): primeiro os blocos cercados por ```json, depois cada objeto
/// completo do texto; fica com o ÚLTIMO que o critério aceita (a IA às vezes mostra um rascunho antes do final). Chave repetida, JSON
/// quebrado ou texto com chaves soltas não derrubam nada: o candidato é só ignorado.</summary>
internal static class RespostaJson
{
    internal static JsonObject? Objeto(string saida, Func<JsonObject, bool> aceita)
    {
        JsonObject? achado = null;
        foreach (var candidato in Candidatos(saida))
        {
            try
            {
                if (JsonNode.Parse(candidato) is JsonObject o && aceita(o)) achado = o;
            }
            catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException or FormatException) { }
        }
        return achado;
    }

    static IEnumerable<string> Candidatos(string s)
    {
        // Cada objeto de nível mais alto, achado pelo equilíbrio das chaves fora de strings.
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] != '{') continue;
            var nivel = 0;
            var emTexto = false;
            for (var j = i; j < s.Length; j++)
            {
                var c = s[j];
                if (emTexto)
                {
                    if (c == '\\') j++;
                    else if (c == '"') emTexto = false;
                    continue;
                }
                if (c == '"') emTexto = true;
                else if (c == '{') nivel++;
                else if (c == '}' && --nivel == 0)
                {
                    yield return s[i..(j + 1)];
                    i = j;
                    break;
                }
            }
        }
    }
}
