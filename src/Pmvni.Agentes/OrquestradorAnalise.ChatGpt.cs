using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Imoveis;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    internal const string NomeAnaliseChatGpt = "analise-chatgpt";
    internal const string NomeAnaliseClaude = "analise-claude";
    /// <summary>2026-12-11: o plugin de análise do Antigravity (agy com login Google, modelos Gemini).</summary>
    internal const string NomeAnaliseAntigravity = "analise-antigravity";
    internal static string NomeDoPlugin(Provedor p) => p switch
    {
        Provedor.ChatGpt => NomeAnaliseChatGpt,
        Provedor.Claude => NomeAnaliseClaude,
        Provedor.Antigravity => NomeAnaliseAntigravity,
        _ => throw new ArgumentOutOfRangeException(nameof(p))
    };

    public static string? MotivoDoPlugin(Provedor p, Pecas pecas)
    {
        if (p == Provedor.ChatGpt) return MotivoAnaliseChatGpt(pecas);
        if (p == Provedor.Antigravity) return MotivoAnaliseAntigravity(pecas);
        if (p != Provedor.Claude) return "Plugin indisponível.";
        if (pecas.Claude is null) return "Instale o Claude Code e entre com a conta Claude.";
        if (pecas.AnaliseClaude is null) return pecas.FalhaAnaliseClaude ?? SemPluginAtual(NomeAnaliseClaude, VersaoMinimaAnaliseClaude);
        if (!Version.TryParse(pecas.VersaoAnaliseClaude, out var versao) || versao < new Version(VersaoMinimaAnaliseClaude))
            return $"Atualize o plugin analise-claude para a versão {VersaoMinimaAnaliseClaude} ou posterior pelo instalador do kit.";
        if (pecas.Node is null) return "Instale o Node.js para gerar o relatório.";
        return null;
    }

    // 2026-11-29 (contrato C6): os mínimos acompanham os plugins da revisão do kit (entrega sempre final com "Obs.", mapa pelo Editor,
    // vistas opcionais e references/perfil-grafica.json nos dois plugins).
    public const string VersaoMinimaAnaliseChatGpt = "1.1.8";
    public const string VersaoMinimaAnaliseClaude = "1.0.5";
    public const string VersaoMinimaAnaliseAntigravity = "1.0.0";
    /// <summary>2026-12-11: o coordenador da rota Antigravity, no tier do Sonnet do Claude: Gemini 4 Carbon, esforço médio (o agy recebe a
    /// família e o esforço num id só). Os grupos, o gráfico e a auditoria seguem os perfis do plugin, pelo scripts/delegar.mjs.</summary>
    internal const string ModeloCoordenadorAntigravity = "gemini-4-carbon";

    public static string? MotivoAnaliseAntigravity(Pecas pecas)
    {
        if (pecas.Antigravity is null) return "Instale o Antigravity CLI (agy) e entre com a conta Google pelo navegador.";
        if (pecas.AnaliseAntigravity is null) return SemPluginAtual(NomeAnaliseAntigravity, VersaoMinimaAnaliseAntigravity);
        if (!Version.TryParse(pecas.VersaoAnaliseAntigravity, out var versao) || versao < new Version(VersaoMinimaAnaliseAntigravity))
            return $"Atualize o plugin analise-antigravity para a versão {VersaoMinimaAnaliseAntigravity} ou posterior pelo instalador do kit.";
        if (pecas.Node is null) return "Instale o Node.js para gerar o relatório.";
        return null;
    }

    /// <summary>O id de modelo que o agy recebe: a família com o esforço como sufixo ("gemini-4-carbon" + "medium" → "gemini-4-carbon-medium").</summary>
    internal static string ModeloAgy(string modelo, string esforco)
    {
        var nivel = esforco is "none" or "minimal" ? "low" : esforco is "max" or "ultra" ? "xhigh" : esforco;
        return System.Text.RegularExpressions.Regex.IsMatch(modelo, "-(low|medium|high|xhigh)$") ? modelo : modelo + "-" + nivel;
    }
    /// <summary>O modelo do coordenador da rota Claude (contrato C7); os grupos, o gráfico e a auditoria seguem os perfis do plugin.</summary>
    internal const string ModeloCoordenadorClaude = "claude-sonnet-5-5";
    /// <summary>2026-11-29: o coordenador tem modelo fixo nas duas rotas (antes o Codex herdava o config.toml do usuário).
    /// ChatGPT: GPT-6.1 Terra, esforço médio; Claude: Sonnet 5.5, esforço médio.</summary>
    internal const string ModeloCoordenadorChatGpt = "gpt-6.1-terra";
    internal const string EsforcoCoordenador = "medium";
    /// <summary>O Terra mais novo que a conta oferece pela rota da análise (<see cref="ModelosInstalados.DaRota"/>); sem lista,
    /// <see cref="ModeloCoordenadorChatGpt"/>.</summary>
    internal static PerfilDoPlugin PerfilDoCoordenador(Pecas pecas, string rota, string? modelo = null)
    {
        var catalogo = ModelosInstalados.CatalogoDaRota(pecas.Codex, pecas.CodexHome, rota);
        modelo ??= ModelosInstalados.MaisNovo(catalogo.Select(m => m.Id), "terra") ?? ModeloCoordenadorChatGpt;
        return ModelosInstalados.Ajustar(new(modelo, EsforcoCoordenador), catalogo);
    }
    /// <summary>Contexto (tokens) acima do qual uma nova tentativa não retoma a sessão do coordenador: abre outra com o pedido de retomada.</summary>
    internal const long LimiteContextoParaRetomar = 60_000;
    internal const string LinhaNovaAnalise = "Nova análise: comece do zero, a partir das peças originais.";
    internal const string LinhaRetomada = "Retomada: aproveite exclusivamente os registros produzidos nesta execução e faça só o que falta.";

    /// <summary>2026-12-02: o "Pedido para a IA" de Novo relatório. Antes ia só em entrada-editor.json (pedido_para_ia), que o plugin lia como
    /// complemento, e os agentes dos grupos nunca o viam (recebem só o contexto-grupo.mjs). Agora vai no próprio pedido do coordenador, como
    /// diretriz que prevalece sobre o roteiro padrão do plugin, e o coordenador o repassa, na íntegra, a cada agente. Vazio: nada.</summary>
    internal static string BlocoDoPedidoDoAnalista(string? texto) => string.IsNullOrWhiteSpace(texto) ? "" : $"""

        PEDIDO DO ANALISTA (prevalece sobre o roteiro padrão do plugin):
        "{texto.Trim()}"
        Este pedido define o foco e o objetivo desta análise. Onde ele conflitar com o fluxo, a ênfase ou as regras de conteúdo do plugin, siga o pedido; o plugin continua valendo no resto e serve para direcionar a análise ao que o pedido quer (por exemplo, comparar versões de um mesmo projeto ou comparar a arquitetura com o projeto de incêndio).
        Repasse este pedido, com o texto exato acima, no pedido de cada agente: grupos, auditoria final e vistas. Cada agente aplica o pedido às suas seções e registra no achado o resultado do que foi pedido, com a evidência (prancha, página, versão).
        Na auditoria, confira também se o pedido foi cumprido. O que não puder ser cumprido (peça ausente, versão não anexada, contradição com a lei) vai para o campo conferir do item afetado, dizendo o que faltou; não invente.
        """;
    const string NomePacoteChatGpt = "relatorio.rpmvni";
    const string NomeEntradaChatGpt = "entrada-editor.json";
    internal static IReadOnlyList<string> EtapasAnaliseChatGpt { get; } = ["preparar_fontes", "analisar_grupos", "auditar_relatorio", "salvar_relatorio"];
    static readonly JsonSerializerOptions JsonChatGpt = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <summary>O plugin atual não foi achado (também num kit que só tem o antigo plugin "analise", que o Editor não usa mais): pede para atualizar o kit.</summary>
    internal static string SemPluginAtual(string plugin, string minima) =>
        $"O plugin {plugin} ({minima} ou posterior) não foi encontrado. Atualize o kit PMVNI pelo INSTALAR_KIT_PMVNI.exe (fora do editor); "
        + "o antigo plugin \"analise\" não é mais usado.";

    public static string? MotivoAnaliseChatGpt(Pecas pecas)
    {
        if (pecas.Codex is null) return "Instale o Codex e entre com a conta ChatGPT.";
        if (pecas.AnaliseChatGpt is null) return SemPluginAtual(NomeAnaliseChatGpt, VersaoMinimaAnaliseChatGpt);
        if (!Version.TryParse(pecas.VersaoAnaliseChatGpt, out var versao) || versao < new Version(VersaoMinimaAnaliseChatGpt))
            return $"Atualize o plugin analise-chatgpt para a versão {VersaoMinimaAnaliseChatGpt} ou posterior pelo instalador do kit.";
        if (pecas.Node is null) return "O plugin precisa do Node.js para gerar o relatório dentro da sessão Codex.";
        return null;
    }

    internal static bool RegistroAnaliseChatGpt(string pastaRegistro) => ProvedorDoRegistro(pastaRegistro) is not null;

    internal static Provedor? ProvedorDoRegistro(string pastaRegistro)
    {
        try
        {
            return JsonNode.Parse(RegistroExecucao.LerTextoDaExecucao(pastaRegistro))?["plugin"]?.ToString() switch
            {
                NomeAnaliseChatGpt => Provedor.ChatGpt,
                NomeAnaliseClaude => Provedor.Claude,
                NomeAnaliseAntigravity => Provedor.Antigravity,
                _ => null
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // CreateProcessW reserva espaço para a barra final e o terminador do diretório de trabalho.
    // O .NET consegue gravar os arquivos mesmo quando o Windows já recusaria iniciar o filho.
    const int LimitePastaDeTrabalho = 258;

    internal static string PastaAnaliseChatGpt(string raizDados, string pastaProcesso, string pastaRegistro, Provedor? provedor = null)
    {
        static string Chave(string texto) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(texto)))[..24];

        var p = provedor ?? ProvedorDoRegistro(pastaRegistro) ?? Provedor.ChatGpt;
        var raiz = Path.GetFullPath(Path.Combine(raizDados, NomeDoPlugin(p)));
        var processo = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pastaProcesso)).ToUpperInvariant();
        var registro = Path.GetFileName(Path.TrimEndingDirectorySeparator(pastaRegistro));
        var original = Path.Combine(raiz, Chave(processo), registro);
        if (Path.Exists(original)) return original;

        // Uma só chave para o processo e o registro completo (inclusive _2, _3...). Mantém os dois
        // níveis e o sufixo lidos pelo histórico. Uma raiz encurtada também reencontra a pasta anterior.
        var chave = Chave(processo + "\0" + registro.ToUpperInvariant());
        var curta = Path.Combine(raiz, chave[..12], chave[12..] + "-" + Provedores.Sufixo(p));
        return original.Length > LimitePastaDeTrabalho || Path.Exists(curta) ? curta : original;
    }

    async Task<FimAnalise> ExecutarAnaliseChatGptAsync(PedidoExecucao pe, DateTimeOffset inicio,
        IProgress<ProgressoAnalise> progresso, CancellationToken ct)
    {
        var pasta = pe.Reauditoria?.Pasta ?? PastaAnaliseChatGpt(pe.RaizDados, pe.Processo.Pasta, pe.Registro.Pasta, pe.Provedor);
        if (Path.GetFullPath(pasta).Length > LimitePastaDeTrabalho)
        {
            ct.ThrowIfCancellationRequested();
            return Falha($"A pasta de trabalho da análise excede o limite de {LimitePastaDeTrabalho} caracteres do Windows. " +
                "Use um caminho mais curto para a pasta de dados do Editor, preservando o conteúdo da execução.");
        }
        using var diario = new DiarioAnaliseChatGpt(pasta, pe.Processo.NomePasta, linha => Anunciar(progresso, new(linha, null)), pe.Provedor);
        try
        {
            ct.ThrowIfCancellationRequested();
            var fim = pe.Reauditoria is not null
                ? await ExecutarReauditoriaAsync(pe, progresso, ct, pasta, diario).ConfigureAwait(false)
                : await ExecutarComDiarioAsync(pe, inicio, progresso, ct, pasta, diario).ConfigureAwait(false);
            var entrega = diario.Encerrar(fim.Situacao, fim.Mensagem ?? fim.Documento, fim.Documento,
                fim.ShaEntrega ?? pe.Reauditoria?.ShaResultado);
            return fim with { Entrega = entrega, AvisoDiario = diario.FalhaDeGravacao ? DiarioAnaliseChatGpt.AvisoIndisponivel : fim.AvisoDiario };
        }
        catch (Exception erro) when (!ct.IsCancellationRequested &&
            erro is not (OutOfMemoryException or AccessViolationException or StackOverflowException))
        {
            diario.Encerrar("Falhou", erro.Message);
            return Falha(erro.Message);
        }
        catch (Exception e)
        {
            diario.Encerrar(ct.IsCancellationRequested ? "Cancelada" : "Falhou", e.Message);
            // Ao cancelar, o Windows também pode informar o fechamento do processo ou dos canais como erro de E/S.
            if (ct.IsCancellationRequested && e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
                throw new OperationCanceledException("A análise foi cancelada.", e, ct);
            throw;
        }
    }

    async Task<FimAnalise> ExecutarComDiarioAsync(PedidoExecucao pe, DateTimeOffset inicio,
        IProgress<ProgressoAnalise> progresso, CancellationToken ct, string pasta, DiarioAnaliseChatGpt diario)
    {
        var registro = pe.Registro;
        var escolha = pe.Retomar ? registro.AcessoDaExecucao().RotaCodex ?? pe.RotaCodex : pe.RotaCodex;
        var claude = pe.Provedor == Provedor.Claude;
        var agy = pe.Provedor == Provedor.Antigravity;
        var codex = pe.Provedor == Provedor.ChatGpt;
        var servico = ServicoDo(pe.Provedor);
        var conexao = codex ? RotaCodex.Resolver(ModoAcesso.Conta, escolha, pe.Pecas.CodexHome) : new RotaResolvida(Provedores.Sufixo(pe.Provedor), servico, null);
        if (conexao.Rota is not { } rota) throw new InvalidOperationException(conexao.Recusa);
        var plugin = pe.Pecas.SkillDoPlugin(pe.Provedor)!;
        var executavel = pe.Pecas.Executavel(pe.Provedor)!;
        var pacote = Path.Combine(pasta, NomePacoteChatGpt);
        var manifesto = Path.Combine(pasta, NomeEntradaChatGpt);
        void Informar(string etapa, string texto, PerfilRodadaChatGpt? rodada = null)
        {
            diario.Registrar("etapa", texto, etapa);
            Anunciar(progresso, new(null, SituacaoDoControlador("EM_ANDAMENTO", texto, etapa) with { RodadaChatGpt = rodada }));
        }

        void AmbienteCodex(IDictionary<string, string?> env)
        {
            if (AmbienteExtra is not null)
                foreach (var (chave, valor) in AmbienteExtra) env[chave] = valor;
            if (claude) LimparAmbienteClaude(env);
            else if (agy) LimparAmbienteAntigravity(env, executavel);
            else LimparAmbienteChatGpt(env, pe.Pecas.CodexHome);
            // C5: a sessão lê o kit dos Ajustes (não o que o resolver acharia sozinho).
            AmbienteFilho.AplicarKit(env, pe.PastaKitSessao ?? pe.PastaKit);
        }

        var arquivoId = Path.Combine(pasta, "id-execucao.txt");
        if (pe.Retomar && ProvedorDoRegistro(pe.Registro.Pasta) is { } original && original != pe.Provedor)
            return Falha("A retomada precisa usar o plugin original.");
        if (!pe.Retomar && (File.Exists(manifesto) || File.Exists(arquivoId)))
            return Falha("Uma nova análise precisa de uma pasta de execução inédita.");
        var execucaoExistente = File.Exists(arquivoId);
        var anteriorEntrada = LerRegistroParcial(manifesto);
        if (execucaoExistente && anteriorEntrada is null)
            return Falha("O manifesto original da execução está ausente ou ilegível. Restaure o arquivo entrada-editor.json da mesma execução ou inicie uma nova análise.");
        var pacoteDaCopia = PerfisDoPlugin.PastaDoPacote(Path.Combine(pasta, PerfisDoPlugin.PastaDaCopia), pe.Provedor);
        var tinhaCopia = Directory.Exists(pacoteDaCopia);
        string? avisoDaCopia = null;
        try
        {
            plugin = PerfisDoPlugin.PrepararExecucao(plugin, pasta, pe.RaizDados, pe.Retomar && execucaoExistente, pe.Provedor, aviso =>
            {
                avisoDaCopia = aviso;
                diario.Registrar("recuperacao", "Cópia do plugin desta execução recriada", aviso);
            }, codex ? ModelosInstalados.CatalogoDaRota(pe.Pecas.Codex, pe.Pecas.CodexHome, rota) : null,
                aoAjustar: aviso => diario.Registrar("etapa", aviso));
        }
        catch (Exception e) when (e is InvalidDataException or JsonException)
        { return Falha("Não foi possível preparar os perfis desta análise. " + e.Message); }
        var idExecucao = execucaoExistente ? File.ReadAllText(arquivoId) : Guid.NewGuid().ToString("D");
        var fontes = Path.Combine(pasta, "fontes-kit.json");
        // O relatório do Editor já não contém o diagrama de índices. Conserve o
        // protocolo antigo ao retomar uma cópia anterior, sem invalidar sua entrada.
        var semDiagrama = codex && File.Exists(Path.Combine(plugin, "scripts", "leitura-dirigida.mjs")) &&
            (!execucaoExistente || RelatorioSemDiagrama(anteriorEntrada));
        var leituraAntiga = anteriorEntrada?["leitura_dirigida_ia"] is JsonValue opcaoIa && opcaoIa.TryGetValue<bool>(out var guiada) && guiada;
        if (execucaoExistente && codex && !leituraAntiga && (anteriorEntrada?.ContainsKey("assinatura_plano_ia")==true ||
                File.Exists(Path.Combine(pe.Registro.Pasta,"inventariadores-ia.json"))))
            return Falha("O manifesto original da execução está ausente, ilegível ou incompatível com os recibos de leitura.");
        var leituraGuiada = semDiagrama && (!execucaoExistente || leituraAntiga) && PlanoDeUmModelo(plugin);
        if (execucaoExistente && leituraAntiga && !leituraGuiada)
            return Falha("A cópia atual não preserva o fluxo de conferência ou o modelo da execução original.");
        var porSecao = leituraGuiada && (!execucaoExistente ? SuportaLeituraPorSecao(plugin) :
            anteriorEntrada?["leitura_por_secao_ia"] is JsonValue chaveSecao && chaveSecao.TryGetValue<bool>(out var porSecaoAnterior) && porSecaoAnterior);
        if (execucaoExistente && anteriorEntrada?.ContainsKey("leitura_por_secao_ia")==true &&
            (!porSecao || !SuportaLeituraPorSecao(plugin)))
            return Falha("A leitura por seção requer a versão do plugin e o manifesto preservados no início.");
        var assinaturaPlanoIa = leituraGuiada ? AssinaturaDoPlanoIa(plugin,porSecao) : null;
        if (leituraAntiga && leituraGuiada &&
            (anteriorEntrada?["assinatura_plano_ia"]?.ToString()!=assinaturaPlanoIa ||
             File.Exists(Path.Combine(pasta,"grupos.json")) && !PlanoCompativel(File.ReadAllText(Path.Combine(pasta,"grupos.json")),
                    File.ReadAllText(Path.Combine(plugin,"references","grupos.json")))))
            return Falha("A cópia atual diverge do modelo, do esforço ou dos grupos registrados no início da análise.");
        var avisosDescoberta = new List<AvisoDescoberta>();
        var caminhos = EntradasDoProcesso(pe, ct, avisosDescoberta);
        var entrada = EntradaChatGpt(pe, caminhos, fontes, ct, semDiagrama, assinaturaPlanoIa, porSecao, avisosDescoberta);
        var atualEntrada = JsonNode.Parse(entrada)!;
        if (avisosDescoberta.Count > 0)
        {
            // Preserve a entrada que deu origem às fichas já conferidas enquanto o acesso não volta.
            var pendente = execucaoExistente ? anteriorEntrada! : atualEntrada.AsObject();
            pendente["avisos_descoberta"] = JsonSerializer.SerializeToNode(avisosDescoberta, JsonChatGpt);
            GravarJsonChatGpt(manifesto, pendente.ToJsonString(JsonChatGpt));
            foreach (var aviso in avisosDescoberta) diario.Registrar("aviso", aviso.Caminho, aviso.Motivo);
            var primeiro = avisosDescoberta[0];
            var motivo = primeiro.Tipo == "ausente" ? "não foi encontrado" : "está inacessível";
            return new("interrompida", null, null, $"O caminho {primeiro.Caminho} {motivo}. Confira o acesso e retome a análise.", null);
        }
        anteriorEntrada?.Remove("avisos_descoberta");
        if (atualEntrada["limitacoes_de_formato"] is JsonArray limitacoes)
        {
            foreach (var aviso in limitacoes) diario.Registrar("aviso", aviso!.ToString());
            if (limitacoes.Count == caminhos.Count)
                return Falha("A leitura dirigida requer pelo menos uma peça em PDF. " + string.Join(" ", limitacoes.Select(a => a!.ToString())));
        }
        if (anteriorEntrada?["pecas_indisponiveis"] is null && anteriorEntrada is JsonObject legada) legada.Remove("pecas_indisponiveis");
        if (atualEntrada["pecas_indisponiveis"] is null) atualEntrada.AsObject().Remove("pecas_indisponiveis");
        var mesmaEntrada = anteriorEntrada is not null && JsonNode.DeepEquals(anteriorEntrada, atualEntrada);
        var dadosLocais = Path.Combine(pasta, "dados.json");
        var entrega = Path.Combine(pasta, "entrega-plugin.rpmvni");
        var pendenciaEntrada = Path.Combine(pasta, "dados-entrada-anterior.sha256");
        var entradaAlterada = execucaoExistente && !mesmaEntrada;
        var arquivoPedido = Path.Combine(registro.Pasta, "pedido-em-conferencia.json");
        var versaoPedido = leituraGuiada && execucaoExistente
            ? ManterRevisaoDoPedido(arquivoPedido, idExecucao, anteriorEntrada!, atualEntrada.AsObject(),
                File.Exists(pendenciaEntrada) ? LerRegistroParcial(Path.Combine(pasta, "entrada-anterior.json")) : null)
            : null;
        var conferencia = Path.Combine(pasta, "conferencia.json");
        if (entradaAlterada)
        {
            // Se o serviço cair antes da primeira resposta, a próxima retomada também precisa
            // distinguir os dados e a entrega antigos dos produzidos para a entrada nova.
            GravarJsonChatGpt(pendenciaEntrada, File.Exists(dadosLocais) ? EstadoDisco.Ler(dadosLocais).Sha256 : "");
            if (File.Exists(entrega)) File.Move(entrega, entrega + ".entrada-anterior", overwrite: true);
            // A matriz ainda precisa da conferência para localizar os IDs dos itens a reauditar.
            if (File.Exists(conferencia)) File.Copy(conferencia, conferencia + ".entrada-anterior", true);
            File.Delete(Path.Combine(registro.Pasta, "entrega-codex.sha256"));
            File.Delete(Path.Combine(registro.Pasta, "pacote-plugin.sha256"));
            GravarJsonChatGpt(Path.Combine(pasta,"entrada-anterior.json"), anteriorEntrada?.ToJsonString() ?? "{}");
            diario.Registrar("recuperacao","Entrada alterada. Reavaliando as verificações afetadas.");
        }
        GravarJsonChatGpt(manifesto, entrada);
        if (!execucaoExistente)
        {
            // O ID só fica visível depois de gravar o protocolo e os perfis da execução.
            GravarJsonChatGpt(Path.Combine(pasta, "data-analise.json"), JsonSerializer.Serialize(new
            {
                id_execucao = idExecucao,
                data_inicio = inicio.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            }, JsonChatGpt));
            GravarJsonChatGpt(arquivoId, idExecucao);
        }
        var dadosDaEntradaAnterior = File.Exists(pendenciaEntrada) ? File.ReadAllText(pendenciaEntrada) : null;
        var recibo = Path.Combine(registro.Pasta, "pacote-plugin.sha256");
        var falhaHost = Path.Combine(registro.Pasta, "codex-host-ausente.txt");
        var retomandoAposFalhaHost = codex && File.Exists(falhaHost);
        var matrizRetomada = Path.Combine(pasta, "matriz-evidencias.json");
        var verificarRetomada = Path.Combine(plugin, "scripts", "matriz.mjs");
        var matrizPendente = versaoPedido is not null;
        var resumoRetomada = "";
        if (pe.Retomar && File.Exists(matrizRetomada) && File.Exists(verificarRetomada))
        {
            var verificacao = await ExecucaoProcesso.RodarAsync(pe.Pecas.Node!, [verificarRetomada, "--verificar-retomada"],
                pasta, AmbienteCodex, TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
            var matriz = LerRegistroParcial(matrizRetomada);
            matrizPendente |= InvalidarEntregaSeMatrizPendente(pasta, registro.Pasta, verificacao.Codigo, matriz);
            if (verificacao.Codigo == 0)
                resumoRetomada = ResumoDaRetomada(matriz, idExecucao);
            if (matrizPendente || !File.Exists(conferencia))
            {
                diario.Registrar("aviso", "Conferência da matriz pendente para revisão.");
                if (verificacao.Codigo != 0)
                {
                    if (File.Exists(conferencia)) File.Move(conferencia, conferencia + ".matriz-anterior", true);
                    diario.Registrar("recuperacao", "Conferir a matriz antes de reutilizar o pacote.", verificacao.Saida);
                }
            }
        }
        // O script já retirou da conferência os grupos reabertos e suas provas. Apagar o
        // restante também descartava os vínculos e as verificações não atingidos.
        if (entradaAlterada && (resumoRetomada.Length == 0 || !matrizPendente ||
            (LerRegistroParcial(conferencia)?["auditoria"] as JsonObject)?["situacao"]?.ToString() != "reaberta"))
            File.Delete(conferencia);
        // A retomada precisa executar o coordenador, sem reabrir nem remontar a entrega parcial.
        if (retomandoAposFalhaHost) matrizPendente = true;
        bool revalidarFila = false;
        if (codex && pe.Retomar && execucaoExistente)
        {
            var hashDados = File.Exists(dadosLocais) ? EstadoDisco.Ler(dadosLocais, ct).Sha256 : "";
            var visto = LerConferenciaEditor(pasta, idExecucao, hashDados);
            revalidarFila = visto.Exigida;
            var planoAnterior = Path.Combine(plugin, "references", "grupos.json");
            var dirigida = visto.Exigida || File.Exists(planoAnterior) && ConducaoDoPlano(plugin, File.ReadAllText(planoAnterior)).Length > 0;
            if (visto.Pendencia is not null || dirigida && (entradaAlterada ||
                !CoberturaDaFilaComparavel(pasta, idExecucao) || !semDiagrama && !GraficaAtual(pasta, idExecucao)))
            {
                matrizPendente = true;
                diario.Registrar("recuperacao", "Retomando as verificações pendentes sem reutilizar a entrega parcial.");
            }
        }
        if (!matrizPendente && pe.Retomar && execucaoExistente && mesmaEntrada && !File.Exists(pacote) && File.Exists(entrega) &&
            new FileInfo(entrega).LinkTarget is null && File.Exists(recibo) && EstadoDisco.Ler(entrega).Sha256 == File.ReadAllText(recibo))
            File.Move(entrega, pacote);
        if (matrizPendente || !File.Exists(pacote) || !File.Exists(recibo) || File.ReadAllText(recibo) != EstadoDisco.Ler(pacote).Sha256)
        {
            var resposta = Path.Combine(pasta, "ultima-mensagem.md");
            var copiaClaude = claude ? PerfisDoPlugin.NomeDaCopiaClaude(plugin) : null;
            var skillMd = Path.Combine(plugin, "SKILL.md");
            // 2026-11-29 (B2): o pedido diz só a entrada, o ID, a retomada e os comandos do Editor; as regras de conteúdo e de método estão no
            // plugin (SKILL.md e references/relatorio-editavel.md). A delegação fica aqui porque cita a cópia desta execução.
            var delegacao = claude
                ? $"Delegue com a ferramenta Agent: cada grupo pendente usa exatamente o subagent_type indicado em subagente do references/grupos.json desta cópia; a auditoria final usa {copiaClaude}:auditor e as vistas, {copiaClaude}:grafico. Registre o agentId real em sessao_agente."
                : agy ? DelegacaoAntigravity(plugin)
                : "Delegue com spawn_agent (fork_turns=none) e o modelo e o esforço de references/grupos.json e references/perfil-auditoria.json desta cópia, que prevalecem sobre os exemplos do kit. Registre em sessao_agente o identificador devolvido pelo spawn.";
            var prompt = $"""
                Execute o plugin {NomeDoPlugin(pe.Provedor)} seguindo integralmente "{skillMd}".
                A entrada é entrada-editor.json nesta pasta. Esta execução independente tem ID {idExecucao}: cada agente inclui id_execucao="{idExecucao}" no seu retorno, e o campo fica em cada grupo da matriz, na conferencia.json e na auditoria final.
                {(pe.Retomar ? LinhaRetomada : LinhaNovaAnalise)}
                {delegacao}
                Gere entrega-plugin.rpmvni no diretório de trabalho com o gerador do plugin. Conclua as verificações e a auditoria antes da entrega. Uma lacuna documental deve ser examinada e indicada em conferir no item afetado, sem interromper a análise.
                Comandos do Editor (use exatamente estes caminhos):
                - converter um desenho SVG em PNG no PowerShell: {ComandoLocalEditor()} --rasterizar-vista 'vista.svg' 'vista.png'
                Consulte diretamente a base QGIS mesmo com relatório territorial anexado. Cite o PDF como fonte documental. O Editor gera o mapa nativo ao importar: registre a feição ou a inscrição e localizacao.origem_grafica = "mapa_nativo", sem imagem. Se o imóvel não for identificado, registre a ausência do mapa.
                """;
            if (pe.Retomar && dadosDaEntradaAnterior is not null)
                prompt += "\nA entrada mudou. Compare entrada-editor.json com entrada-anterior.json e reavalie os grupos, a auditoria e o relatório afetados pelo pedido ou pelas peças.";
            prompt += resumoRetomada + BlocoDoPedidoDoAnalista(pe.Texto);
            if (avisoDaCopia is not null) prompt += "\n" + avisoDaCopia;
            string PedidoDeRetomada(string? pendencia) =>
                $"Continue a execução {idExecucao} do plugin {NomeDoPlugin(pe.Provedor)} (\"{skillMd}\") nesta pasta, a partir dos arquivos já gravados, sem refazer o que já está registrado e conferido. "
                + "A entrada é entrada-editor.json" + (dadosDaEntradaAnterior is not null ? "; ela mudou (veja entrada-anterior.json): refaça só o que a mudança afeta" : "") + ". "
                + "Gere entrega-plugin.rpmvni no diretório de trabalho com o gerador do plugin."
                + $" Para rasterizar pelo Editor no PowerShell use {ComandoLocalEditor()} --rasterizar-vista 'vista.svg' 'vista.png'."
                + resumoRetomada + BlocoDoPedidoDoAnalista(pe.Texto)
                + (avisoDaCopia is null ? "" : " " + avisoDaCopia)
                + (pendencia is null ? "" : " Corrija: " + pendencia);
            // A entrega é validada mesmo se o coordenador terminar com uma pendência.

            var perfilDaFila = leituraGuiada ? PerfilDoCoordenador(pe.Pecas, rota,
                PerfilDoPlugin.Ler(JsonNode.Parse(File.ReadAllBytes(Path.Combine(plugin,"references","perfil-auditoria.json")))! ).Modelo) : null;
            var args = ArgumentosDoCoordenador(pe.Provedor, plugin, rota, pe.Pecas, resposta, auditorDireto:perfilDaFila);
            string[] ArgsDeRetomada(string sessao) => ArgumentosDoCoordenador(pe.Provedor, plugin, rota, pe.Pecas, resposta, sessao);

            // C1: a validação da entrega está em ValidarEntregaChatGpt (a reauditoria usa a mesma).
            string? avisoEntrada = null;
            void ValidarEntrega() => ValidarEntregaChatGpt(pe, pasta, plugin, claude, idExecucao, diario, ct, avisoEntrada: avisoEntrada, entregaOriginal: true);

            string? pendenciaGerador = null;
            async Task<bool> RemontarAuditadoAsync()
            {
                if (matrizPendente) return false;
                if (dadosDaEntradaAnterior is not null && File.Exists(dadosLocais) &&
                    EstadoDisco.Ler(dadosLocais).Sha256 == dadosDaEntradaAnterior) return false;
                var (ok, saida) = await RemontarAuditadoChatGptAsync(pe, pasta, plugin, idExecucao, AmbienteCodex, diario, ct).ConfigureAwait(false);
                if (saida is not null) pendenciaGerador = saida;
                return ok;
            }

            var comprovante = Path.Combine(registro.Pasta, "entrega-codex.sha256");
            string? IdentidadeEntrega()
            {
                if (!File.Exists(entrega) || new FileInfo(entrega).LinkTarget is not null) return null;
                return string.Join("\n", idExecucao, EstadoDisco.Ler(entrega).Sha256);
            }

            bool pronto = false;
            string? pendencia = matrizPendente ? "Complete só o que ainda estiver pendente. Nos grupos reabertos já conferidos, finalize a auditoria sem repetir a análise." : null;
            var identidade = IdentidadeEntrega();
            var reciboAnterior = File.Exists(comprovante) ? File.ReadAllText(comprovante).Split('\n') : [];
            var mesmaEntrega = identidade is not null && (reciboAnterior.Length == 0 ||
                string.Join("\n", reciboAnterior.Take(2)) == identidade);
            if (pe.Retomar && execucaoExistente && mesmaEntrada && !matrizPendente && (mesmaEntrega || await RemontarAuditadoAsync()))
            {
                try { ValidarEntrega(); pronto = true; }
                catch (Exception erro) when (erro is InvalidDataException or PacoteInvalidoException)
                {
                    diario.Registrar("aviso", "Pendência na montagem local", erro.Message);
                    pendencia = erro.Message;
                }
            }
            if (!pronto)
            {
                await AguardarContaAsync(pe.Provedor, executavel, pe.Pecas, pasta, AmbienteCodex, rota, diario, ct, Informar, conexao, progresso).ConfigureAwait(false);
                var plano = File.ReadAllText(Path.Combine(plugin, "references", "grupos.json"));
                var filaDireta = false;
                if (codex)
                {
                    var conducao = ConducaoDoPlano(plugin, plano);
                    filaDireta = conducao.Length > 0 && (dadosDaEntradaAnterior is null || leituraGuiada) &&
                        File.ReadAllText(Path.Combine(plugin, "scripts", "etapas.mjs")).Contains("fluxo_editor:1", StringComparison.Ordinal);
                    prompt += conducao;
                    resumoRetomada += conducao;
                }
                if (leituraGuiada && !filaDireta)
                    return Falha("A cópia do plano não suporta a fila de conferência desta execução.");
                if (revalidarFila && !filaDireta)
                    GravarConferenciaEditor(pasta, idExecucao, false, "", "A revisão da entrada e da versão atual está em andamento.");
                var planoSalvo = Path.Combine(pasta, "grupos.json");
                if (File.Exists(planoSalvo) && !PlanoCompativel(File.ReadAllText(planoSalvo), plano))
                {
                    const string avisoPlano = "\nO plano mudou. Reconfira as seções afetadas antes da auditoria.";
                    prompt += avisoPlano;
                    resumoRetomada += avisoPlano;
                }
                GravarJsonChatGpt(planoSalvo, plano);
                Iniciou(pe, inicio, executavel, [executavel, .. args], plugin, tinhaCopia);
                registro.Atualizar(o => { o["pasta_de_trabalho"] = pasta; if (codex) o["rota_codex_tecnica"] = rota; });
                Informar("analisar_grupos", $"O plugin está executando a análise e a auditoria no {servico}.");
                if (codex) await diario.MedirAsync(executavel, pasta, AmbienteCodex, "inicial", ct, rota).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                using var acompanhamento = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var leitorSessoes = Path.Combine(plugin, "scripts", "sessoes.mjs");
                Task MedirSessoes(CancellationToken token) => diario.MedirSessoesAsync(pe.Pecas.Node!, leitorSessoes, pasta, AmbienteCodex, token);
                var observar = diario.AcompanharAsync(executavel, pasta, AmbienteCodex, acompanhamento.Token, rota, MedirSessoes, medirCotaCodex: codex);
                var arquivoSessao = Path.Combine(pasta, ArquivoSessaoCoordenador);
                var sessaoCoordenador = pe.Retomar ? LerSessaoCoordenador(arquivoSessao) : null;
                int codigo;
                try
                {
                    do
                    {
                        ct.ThrowIfCancellationRequested();
                        File.Delete(resposta);
                        if (File.Exists(entrega))
                            File.Move(entrega, entrega + ".anterior", overwrite: true);
                        var pendenciaAtual = pendencia is null ? null : "retome exclusivamente os grupos pendentes desta execução e corrija a pendência de entrega: " + pendencia;
                        if (pendenciaGerador is not null) pendenciaAtual = (pendenciaAtual is null ? "" : pendenciaAtual + " ") + "Corrija a montagem: " + pendenciaGerador;
                        var retomando = sessaoCoordenador is not null;
                        // Uma nova tentativa numa sessão nova nunca diz "comece do zero": o estado está na pasta (matriz, grupos, conferência).
                        var pedidoBase = pe.Retomar ? prompt.Replace(LinhaNovaAnalise, LinhaRetomada, StringComparison.Ordinal) : prompt;
                        var pedidoAtual = retomando ? PedidoDeRetomada(pendenciaAtual) : pedidoBase + (pendenciaAtual is null ? "" : "\n" + char.ToUpperInvariant(pendenciaAtual[0]) + pendenciaAtual[1..]);
                        var argsAtuais = retomando ? ArgsDeRetomada(sessaoCoordenador!) : args;
                        diario.RegistrarPoliticaCodex(rota, argsAtuais);
                        diario.IniciarTentativa();
                        if (filaDireta)
                        {
                            diario.IniciarFilaDireta();
                            diario.Registrar("etapa", "Verificação direta por grupo com os perfis do plano.");
                            codigo = await ExecutarFilaAsync(pe, rota, plugin, pasta, idExecucao, resposta, plano,
                                JsonNode.Parse(entrada)!.AsObject(), versaoPedido, AmbienteCodex, diario, ct);
                        }
                        else
                        {
                            diario.Registrar("pedido", retomando ? $"Retomada da sessão {sessaoCoordenador} do {servico}" : $"Instruções enviadas ao {servico}", pedidoAtual);
                            using (var sessao = ExecucaoProcesso.Iniciar(executavel, argsAtuais, pasta, EntradaDoCoordenador(pe.Provedor, codex ? pedidoAtual + "\n" + PlanoCodex.Orientacao : pedidoAtual), AmbienteCodex,
                                linha => diario.Linha(linha, false), linha => diario.Linha(linha, true), TarefaCodex, limiteLinha: ExecucaoProcesso.LimiteLinhaSessao,
                                aoInterromperLeitura: () => diario.Registrar("aviso", $"Registro parcial de saída do {servico}",
                                    "Uma linha excedeu o limite, a leitura de um canal não terminou ou houve uma falha ao registrar a saída.")))
                            using (ct.Register(sessao.Cancelar))
                                codigo = await sessao.Fim.ConfigureAwait(false);
                            diario.Registrar(servico, $"{servico} encerrou com código {codigo}.");
                            ct.ThrowIfCancellationRequested();
                            // Economia de cota: --resume recarrega o contexto inteiro da sessão. Só vale para uma queda com contexto pequeno; com
                            // contexto grande, a próxima tentativa abre sessão nova (o estado está no disco).
                            var contextoGrande = diario.ContextoDaTentativa >= LimiteContextoParaRetomar;
                            if (contextoGrande && diario.SessaoDaTentativa is not null)
                                diario.Registrar("recuperacao", "Contexto grande na sessão do coordenador; a próxima tentativa abre sessão nova.", diario.ContextoDaTentativa.ToString(CultureInfo.InvariantCulture));
                            if (diario.SessaoDaTentativa is { } aberta && SessaoValida(aberta) && !(retomando && codigo != 0) && !contextoGrande)
                            {
                                sessaoCoordenador = aberta;
                                GravarJsonChatGpt(arquivoSessao, aberta);
                            }
                            else if (retomando && codigo != 0 || contextoGrande && sessaoCoordenador is not null)
                            {
                                diario.Registrar("recuperacao", "A próxima tentativa abre uma sessão nova com o pedido completo (retomada recusada ou contexto grande).", sessaoCoordenador!);
                                sessaoCoordenador = null;
                                File.Delete(arquivoSessao);
                            }
                        }
                        // Uma atualização do Codex pode remover o host de sessões filhas mesmo com saída 0 do coordenador.
                        if (codex && (diario.HostCodexAusente || retomandoAposFalhaHost))
                        {
                            var atual = LerRegistroParcial(conferencia);
                            if (!ConferenciaCobreTodosOsGrupos(atual, idExecucao) ||
                                (atual?["auditoria"] as JsonObject)?["situacao"]?.ToString() != "concluida")
                            {
                                GravarJsonChatGpt(falhaHost, idExecucao);
                                File.Delete(arquivoSessao);
                                var motivo = diario.HostCodexAusente
                                    ? "O Codex perdeu o acesso ao componente que executa as verificações. Isso pode ocorrer durante uma atualização."
                                    : "Ainda faltam verificações ou a revisão final após a interrupção do Codex.";
                                return new("interrompida", null, null, motivo + " O progresso foi salvo. Use Retomar análise para continuar.", codigo);
                            }
                            File.Delete(falhaHost);
                        }
                        // A conferência final é informativa. Preserve a entrada entregue ao agente e valide o pacote normalmente.
                        string detalheEntrada = "";
                        try
                        {
                            var finais = EntradasDoProcesso(pe, ct, avisosDescoberta);
                            if (avisosDescoberta.Count > 0)
                            {
                                atualEntrada["avisos_descoberta"] = JsonSerializer.SerializeToNode(avisosDescoberta, JsonChatGpt);
                                GravarJsonChatGpt(manifesto, atualEntrada.ToJsonString(JsonChatGpt));
                                return new("interrompida", null, null, $"Falha ao conferir {avisosDescoberta[0].Caminho}. Restaure o acesso e retome a análise.", codigo);
                            }
                            if (EntradaChatGpt(pe, finais, fontes, ct, semDiagrama,
                                leituraGuiada ? AssinaturaDoPlanoIa(plugin,porSecao) : null,porSecao) != entrada)
                                avisoEntrada = "A entrada mudou durante a análise. Confira se o relatório reflete a versão atual dos documentos.";
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                        {
                            ct.ThrowIfCancellationRequested();
                            avisoEntrada = "Não foi possível conferir a entrada ao final da análise. Confira se o relatório reflete a versão atual dos documentos.";
                            detalheEntrada = e.Message;
                        }
                        if (avisoEntrada is not null) diario.Registrar("aviso", avisoEntrada, detalheEntrada);
                        if (filaDireta && codigo != 0)
                        {
                            if (diario.CotaConfirmada)
                                return new("cota_esgotada", null, null, "O serviço confirmou o esgotamento da cota. As verificações anteriores foram preservadas.", codigo);
                            var motivoFila = File.Exists(resposta) ? File.ReadAllText(resposta).Trim() : "";
                            return new("interrompida", null, null, motivoFila[..Math.Min(1600, motivoFila.Length)] +
                                " A entrega anterior não foi reutilizada. Use Retomar análise para continuar.", codigo);
                        }
                        var remontadaLocal = !File.Exists(entrega) && await RemontarAuditadoAsync();
                        if (File.Exists(entrega))
                        {
                            if (revalidarFila && !filaDireta && codigo == 0 && !diario.CotaConfirmada && avisoEntrada is null)
                            {
                                var prova = await RevalidarConferenciaEditorAsync(pasta, idExecucao, inicio.UtcDateTime,
                                    (nome, parametros) => RodarDiagnosticoEditorAsync(pe.Pecas.Node!, plugin, pasta, AmbienteCodex, nome, parametros, ct),
                                    ct).ConfigureAwait(false);
                                GravarConferenciaEditor(pasta, idExecucao, prova.Ok, prova.Hash, prova.Motivo);
                                if (!prova.Ok) diario.Registrar("aviso", "Pendência na retomada da fila", prova.Motivo);
                            }
                            if (IdentidadeEntrega() is { } assinatura) GravarJsonChatGpt(comprovante, assinatura);
                            try { ValidarEntrega(); pronto = true; break; }
                            catch (Exception erro) when (erro is InvalidDataException or PacoteInvalidoException)
                            {
                                if (!remontadaLocal && await RemontarAuditadoAsync())
                                {
                                    try { ValidarEntrega(); pronto = true; break; }
                                    catch (Exception segunda) when (segunda is InvalidDataException or PacoteInvalidoException)
                                    { erro = segunda; }
                                }
                                pendencia = erro.Message;
                                diario.Registrar("aviso", "Corrigindo pendência da entrega", erro.Message);
                            }
                        }
                        // Uma sessão por pedido. A retomada é explícita e aproveita o progresso em disco.
                        if (diario.CotaConfirmada)
                            return new("cota_esgotada", null, null, "O serviço confirmou o esgotamento da cota. O progresso está salvo para retomada.", codigo);
                        pendencia ??= "Prosseguir pela matriz de evidências e pelos resultados já registrados.";
                        if (File.Exists(resposta) && new FileInfo(resposta).Length > 0)
                        {
                            var mensagem = File.ReadAllText(resposta).Trim();
                            diario.Registrar("diagnostico", "Retorno da execução parcial", mensagem);
                            if (!File.Exists(entrega)) pendencia = mensagem[..Math.Min(mensagem.Length, 1600)];
                        }
                        return new("interrompida", null, null, pendencia + " Use Retomar análise para continuar.", codigo);
                    } while (false);
                }
                finally
                {
                    acompanhamento.Cancel();
                    await observar.ConfigureAwait(false);
                    diario.Arquivos(pasta);
                    await MedirSessoes(CancellationToken.None).ConfigureAwait(false);
                    if (codex) await diario.MedirAsync(executavel, pasta, AmbienteCodex, "final", CancellationToken.None, rota).ConfigureAwait(false);
                }
                ct.ThrowIfCancellationRequested();

            }
        }

        ct.ThrowIfCancellationRequested();
        if (versaoPedido is not null) File.Delete(arquivoPedido);
        File.Delete(pendenciaEntrada);
        Informar("salvar_relatorio", "Conferindo o pacote e salvando na etapa de despacho.");
        var destino = PublicarPacoteChatGpt(pe.Processo, pacote, DateOnly.FromDateTime(DateTime.Now), true, out var avisoDaEntrega, out var sha);
        var fim = new FimAnalise("aguardando_abertura", destino, null, null, 0) { AvisoCobertura = avisoDaEntrega, ShaEntrega = sha };
        try { registro.Atualizar(o => o["pmvrel"] = destino); }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException)
        {
            Registrar(erro);
            fim = fim with { AvisoDiario = DiarioAnaliseChatGpt.AvisoIndisponivel };
        }
        return fim;
    }

    // --verificar-retomada pode sair com código 0 mesmo após invalidar uma norma externa à entrada.
    // Leia o resultado persistido pelo script, pois a saída do processo também contém o stderr do Node.
    internal static bool InvalidarEntregaSeMatrizPendente(string pasta, string registro, int codigo) =>
        InvalidarEntregaSeMatrizPendente(pasta, registro, codigo, LerRegistroParcial(Path.Combine(pasta, "matriz-evidencias.json")));

    static bool InvalidarEntregaSeMatrizPendente(string pasta, string registro, int codigo, JsonObject? matriz)
    {
        if (codigo == 0 && matriz?["grupos"] is JsonArray grupos)
        {
            if (matriz["auditoria_reaberta"] is null) return false;
            // A matriz atual com id só encerra a reabertura após conferir os itens e suas
            // evidências. A compatibilidade abaixo é para matrizes antigas sem id de execução.
            var conferidos = grupos.OfType<JsonObject>().Where(g => g["auditoria"]?.ToString() == "conferida")
                .Select(g => g["id"]?.ToString()).ToHashSet();
            if (matriz["id_execucao"] is null && matriz["auditoria_reaberta"] is JsonObject reaberta && reaberta["grupos"] is JsonArray afetados &&
                afetados.All(id => id is not null && conferidos.Contains(id.ToString())) &&
                LerRegistroParcial(Path.Combine(pasta, "auditoria-final.json"))?["situacao"]?.ToString() == "concluida")
                return false;
        }
        File.Delete(Path.Combine(registro, "entrega-codex.sha256"));
        File.Delete(Path.Combine(registro, "pacote-plugin.sha256"));
        return true;
    }

    // Dados estruturados e limitados: o coordenador não precisa carregar as provas de
    // todos os agentes nem liberar as reservas pela segunda vez. Não repassar texto da IA.
    internal static string ResumoDaRetomada(JsonObject? matriz, string idExecucao)
    {
        if (matriz?["id_execucao"]?.ToString() != idExecucao || matriz["grupos"] is not JsonArray grupos) return "";
        var registrados = GruposUnicosDaExecucao(grupos, idExecucao).Values
            .Where(g => g["auditoria"]?.ToString() == "conferida").Select(g => g["id"]);
        var reabertos = (matriz["auditoria_reaberta"] as JsonObject)?["grupos"] as JsonArray;
        static string Numeros(IEnumerable<JsonNode?> ids) => string.Join(", ", ids.OfType<JsonValue>()
            .Select(id => id.TryGetValue<int>(out var n) ? n : 0).Where(n => n is >= 1 and <= 15).Distinct().Order());
        var texto = "\nO Editor já executou matriz.mjs --verificar-retomada nesta rodada. Não repita esse comando nem a ação retomar.";
        if (Numeros(registrados) is { Length: > 0 } feitos) texto += $" Grupos registrados como conferidos: {feitos}.";
        if (reabertos is not null && Numeros(reabertos) is { Length: > 0 } ids)
            texto += $" Reabertura da auditoria nos grupos {ids}: confira só o que ainda falta.";
        return texto + " Reutilize inventario-pecas.json e transcricao-pranchas.json válidos desta execução. Só reconsulte originais para lacuna, divergência ou contraprova necessária.";
    }

    /// <summary>A conta da rota (Codex ou Claude Code) confirmada antes da sessão; fora do ar ou sem login, espera e confere de novo até o
    /// cancelamento (nunca encerra).</summary>
    static async Task AguardarContaAsync(Provedor provedor, string executavel, Pecas pecas, string pasta, Action<IDictionary<string, string?>> ambiente,
        string rota, DiarioAnaliseChatGpt diario, CancellationToken ct, Action<string, string, PerfilRodadaChatGpt?> informar, RotaResolvida conexao,
        IProgress<ProgressoAnalise> progresso)
    {
        informar("preparar_fontes", provedor switch
        {
            Provedor.Claude => "Conferindo a conta Claude Code.",
            Provedor.Antigravity => "Conferindo a conta Google do Antigravity.",
            _ => "Conferindo a conta ChatGPT. " + RotaCodex.Descrever(conexao),
        }, null);
        int tentativasConta = 0;
        while (provedor switch
        {
            Provedor.Claude => !await ContaClaudeConfirmadaAsync(executavel, pasta, ambiente, ct).ConfigureAwait(false),
            Provedor.Antigravity => !await ContaAntigravityConfirmadaAsync(executavel, pasta, ambiente, ct).ConfigureAwait(false),
            _ => !await ContaChatGptConfirmadaAsync(pecas, pasta, ct, ambiente, rota).ConfigureAwait(false),
        })
        {
            if (tentativasConta == 0)
                Anunciar(progresso, new(null, SituacaoDoControlador("AGUARDANDO_CONTA",
                    $"Aguardando a conta do {ServicoDo(provedor)}. O Editor tentará novamente.", "preparar_fontes")));
            diario.Registrar("recuperacao", "Aguardando a conta " + provedor switch { Provedor.Claude => "Claude", Provedor.Antigravity => "Google do Antigravity", _ => "ChatGPT" },
                provedor switch { Provedor.Claude => SemContaClaude, Provedor.Antigravity => SemContaAntigravity, _ => SemContaChatGpt });
            await Task.Delay(TimeSpan.FromSeconds(Math.Min(300, 2 << Math.Min(++tentativasConta, 8))), ct).ConfigureAwait(false);
        }
        if (tentativasConta > 0) informar("preparar_fontes", "Conta confirmada. Preparando a sessão.", null);
    }

    /// <summary>Os argumentos da sessão do coordenador (Codex <c>exec</c> ou Claude Code <c>--print</c>); com <paramref name="sessao"/>, a retomada dela.</summary>
    /// <param name="auditorDireto">2026-11-30: a reauditoria de itens roda o próprio auditor nesta sessão (sem coordenador nem subagente),
    /// no modelo e no nível escolhidos: um item custava ~590 mil tokens de entrada com o coordenador lendo o plugin e a matriz.</param>
    /// <summary>2026-11-30: o --effort do Claude Code aceita low/medium/high/xhigh/max; outro nível ("ultra", "none", "minimal") vira o mais
    /// próximo, em vez de a CLI recusar e a sessão repetir sem fim.</summary>
    internal static string EsforcoClaude(string nivel) => nivel switch
    {
        "low" or "medium" or "high" or "xhigh" or "max" => nivel,
        "ultra" => "max",
        _ => "low",
    };

    internal static string[] ArgumentosDoCoordenador(Provedor provedor, string plugin, string rota, Pecas pecas, string resposta, string? sessao = null,
        PerfilDoPlugin? auditorDireto = null)
    {
        // 2026-12-11: o agy em modo de impressão, com o pedido pela entrada padrão em stream-json (EntradaDoCoordenador) e a saída em stream-json
        // (o diário lê a sessão, o uso e as recusas de cota). Sem perguntas: as ferramentas são aprovadas sozinhas; o kit e o Editor limitam o
        // que a sessão faz pelo próprio plugin. A retomada continua a mesma conversa (--conversation).
        if (provedor == Provedor.Antigravity)
        {
            var agy = ArgumentosAgy(auditorDireto?.Modelo ?? ModeloCoordenadorAntigravity, auditorDireto?.Esforco ?? EsforcoCoordenador);
            return sessao is null ? [.. agy, "-p="] : [.. agy, "--conversation", sessao, "-p="];
        }
        var claude = provedor == Provedor.Claude;
        // 2026-11-30: na rota Claude nada do Codex é consultado (antes cada montagem rodava "codex debug models" com o provedor "claude").
        // Mesma janela na partida, na retomada e na auditoria. A compactação acompanha a janela efetiva.
        var efetivo = claude ? null : auditorDireto ?? PerfilDoCoordenador(pecas, rota);
        string[] perfilCodex = efetivo == null ? [] : [
            "-c", $"model=\"{efetivo.Modelo}\"",
            "-c", $"model_reasoning_effort=\"{efetivo.Esforco}\"",
            "-c", RotaCodex.JanelaEditor];
        var ferramentasClaude = auditorDireto is null ? "Agent,Read,Glob,Grep,Write,Edit,Bash" : "Read,Glob,Grep,Write,Edit,Bash";
        string[] args = claude
            ? ["--print", "--verbose", "--output-format", "stream-json", "--model", auditorDireto?.Modelo ?? ModeloCoordenadorClaude, "--effort", EsforcoClaude(auditorDireto?.Esforco ?? EsforcoCoordenador), "--setting-sources", "project,local", "--plugin-dir", Directory.GetParent(plugin)!.Parent!.FullName,
                "--strict-mcp-config", "--permission-mode", "acceptEdits",
                "--tools", ferramentasClaude, "--allowedTools", ferramentasClaude]
            : ["exec", "--json", "--color", "never", .. (rota == "openai" ? new[] { "--ignore-user-config" } : Array.Empty<string>()), "-c", "tools.update_plan.enabled=true", "--enable", "multi_agent_v2",
            "--disable", "apps", "--disable", "tool_call_mcp_elicitation", .. DesativarApoio(rota, pecas.CodexHome),
            "--sandbox", "danger-full-access", "--skip-git-repo-check", .. perfilCodex,
            .. RotaCodex.ArgumentosConta(rota),
            "--output-last-message", resposta, "-"];
        if (sessao is null) return args;
        // B2: a retomada da mesma sessão do coordenador (o contexto dela já tem o que foi lido e decidido). Claude: --resume <session_id>;
        // Codex: "exec resume <thread_id>" (sem --sandbox nem --color nesse subcomando: a permissão vai por sandbox_mode).
        return claude
            ? [.. args, "--resume", sessao]
            : ["exec", "resume", "--json", .. (rota == "openai" ? new[] { "--ignore-user-config" } : Array.Empty<string>()), "-c", "tools.update_plan.enabled=true", "--enable", "multi_agent_v2",
                "--disable", "apps", "--disable", "tool_call_mcp_elicitation", .. DesativarApoio(rota, pecas.CodexHome),
                "-c", "sandbox_mode=\"danger-full-access\"", "--skip-git-repo-check", .. perfilCodex,
                .. RotaCodex.ArgumentosConta(rota),
                "--output-last-message", resposta, sessao, "-"];
    }

    /// <summary>2026-12-21: os argumentos de uma sessão do agy em modo de impressão, sem o <c>-p=</c> do fim (a análise acrescenta a conversa
    /// na retomada). Comuns à análise e ao comparativo de projetos (<see cref="OrquestradorComparativo"/>).</summary>
    internal static string[] ArgumentosAgy(string modelo, string esforco) =>
        ["--model", ModeloAgy(modelo, esforco), "--output-format", "stream-json", "--input-format", "stream-json",
         "--dangerously-skip-permissions", "--disable-slash-commands"];

    /// <summary>Remonta a entrega localmente a partir dos dados disponíveis desta execução. (true, null) = remontou; (false, saída) = o gerador apontou uma pendência; (false, null) = não cabia remontar.</summary>
    async Task<(bool Ok, string? Pendencia)> RemontarAuditadoChatGptAsync(PedidoExecucao pe, string pasta, string plugin, string idExecucao,
        Action<IDictionary<string, string?>> ambiente, DiarioAnaliseChatGpt diario, CancellationToken ct)
    {
        var entrega = Path.Combine(pasta, "entrega-plugin.rpmvni");
        var dados = Path.Combine(pasta, "dados.json");
        var conferencia = Path.Combine(pasta, "conferencia.json");
        if (!File.Exists(dados)) return (false, null);
        if (new FileInfo(dados).LinkTarget is not null || new FileInfo(conferencia).LinkTarget is not null)
            throw new InvalidDataException("Os dados da remontagem devem pertencer à pasta da execução.");
        var temporario = Path.Combine(pasta, $"remontagem-{Guid.NewGuid():N}.rpmvni");
        try
        {
            var gerador = Path.Combine(plugin, "scripts", "gerar-rpmvni.mjs");
            var resultado = await ExecucaoProcesso.RodarAsync(pe.Pecas.Node!, [gerador, dados, conferencia, temporario],
                pasta, ambiente, TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
            if (resultado.Codigo != 0 || !File.Exists(temporario))
            {
                diario.Registrar("aviso", "O gerador local identificou uma pendência", resultado.Saida);
                return (false, resultado.Saida[..Math.Min(resultado.Saida.Length, 1600)]);
            }
            File.Move(temporario, entrega, overwrite: true);
            diario.Registrar("entrega", "Relatório remontado localmente com os dados da revisão final.");
            return (true, null);
        }
        finally { File.Delete(temporario); }
    }

    internal static bool ConferenciaCobreTodosOsGrupos(JsonObject? conferencia, string idExecucao)
    {
        if (string.IsNullOrWhiteSpace(idExecucao) || conferencia?["grupos"] is not JsonArray { Count: 15 } grupos ||
            (conferencia["auditoria"] as JsonObject)?["id_execucao"]?.ToString() != idExecucao)
            return false;

        var vistos = new HashSet<int>();
        foreach (var grupo in grupos)
            if (grupo is not JsonObject g || g["id_execucao"]?.ToString() != idExecucao ||
                g["id"] is not JsonValue id || !id.TryGetValue<int>(out var numero) ||
                numero is < 1 or > 15 || !vistos.Add(numero))
                return false;
        return true;
    }

    // C1 (29/11/2026): só bloqueia (e pede nova tentativa) o que impede de abrir o relatório: pacote ilegível, modelo incompatível,
    // processo claramente errado na capa, ou um relatório que não renderiza no modelo. O resto o Editor aceita e registra no campo
    // conferir do item afetado para a janela de revisão, com o aviso também no manifesto (rastreio).
    // 2026-11-29: saiu de dentro de ExecutarComDiarioAsync para a reauditoria usar a mesma validação.
    void ValidarEntregaChatGpt(PedidoExecucao pe, string pasta, string plugin, bool claude, string idExecucao, DiarioAnaliseChatGpt diario,
        CancellationToken ct, string? avisoEtapa = null, string? avisoEntrada = null, bool entregaOriginal = false,
        string? hashReauditoriaConferida = null)
    {
        var entrega = Path.Combine(pasta, "entrega-plugin.rpmvni");
        var pacote = pe.Reauditoria?.CaminhoResultado ?? Path.Combine(pasta, NomePacoteChatGpt);
        var recibo = Path.Combine(pe.Registro.Pasta, "pacote-plugin.sha256");
        if (new FileInfo(entrega).LinkTarget is not null) throw new InvalidDataException("A entrega precisa ser um arquivo da sessão.");
        var (aberto, _, obsCapa) = ValidarPacoteChatGpt(pe.Processo, entrega, paraRevisao: true);
        var conteudo = aberto.Conteudo;
        var (hashRecebido, fechamento) = VerificarVersaoDaEntrega(pasta, idExecucao, conteudo.Recebido, ct);
        var projeto = conteudo.Projeto;
        var conferenciaAtual = LerRegistroParcial(Path.Combine(pasta, "conferencia.json"));
        var matrizAtual = LerRegistroParcial(Path.Combine(pasta, "matriz-evidencias.json"));
        var revisao = conferenciaAtual?["revisao_integral"] as JsonObject;
        var todosOsGrupos = ConferenciaCobreTodosOsGrupos(conferenciaAtual, idExecucao);
        var confirmaReauditoria = !entregaOriginal && pe.Reauditoria?.Itens.Count == 0 && avisoEtapa is null &&
            fechamento.Exigida && hashReauditoriaConferida == hashRecebido &&
            VersaoDaConferenciaIntegral(conferenciaAtual, idExecucao) == hashRecebido;
        var avisos = new List<AvisoDoManifesto>();
        ItemRevisao? DoGrupo15(Projeto p) => ItemDoGrupo(p, 15, conferenciaAtual, matrizAtual);
        void Obs(string motivo, Func<Projeto, ItemRevisao?>? reserva = null, IEnumerable<string>? ids = null)
        {
            avisos.Add(new(motivo, ObsAConferir.Acrescentar(projeto, ids, motivo, reserva ?? DoGrupo15)));
            diario.Registrar("aviso", "Obs. a conferir registrada pelo Editor", motivo);
        }
        // Sem itens associados, o aviso geral aparece ao abrir o relatório, inclusive em outra sessão.
        if (avisoEntrada is not null) avisos.Add(new(avisoEntrada, []));
        if (entregaOriginal)
        {
            var leitura = LerMonitorChatGpt(pasta);
            var aviso = leitura.IdDaExecucao == idExecucao && leitura.Rodadas.Count > 0
                ? AvisoDeCobertura(leitura) : InicioAvisoCobertura + " Revise as evidências e a auditoria.";
            if (aviso is null && fechamento.Pendencia is { } motivo) aviso = InicioAvisoCobertura + " " + motivo;
            if (LerRegistroParcial(Path.Combine(pasta, NomeEntradaChatGpt))?["limitacoes_de_formato"] is JsonArray {Count: > 0} limites)
                aviso = (aviso ?? InicioAvisoCobertura) + " " + string.Join(" ", limites.Select(l => l?.ToString()));
            if (aviso is not null) avisos.Add(new(aviso, []));
        }
        else if (!confirmaReauditoria && fechamento.Pendencia is { } pendente)
            avisos.Add(new("Conferência integral pendente após a reauditoria. " + pendente, []));
        if (avisoEtapa is not null) Obs(avisoEtapa);
        if (obsCapa is not null) Obs(obsCapa, p => p.Incluidos.FirstOrDefault());
        if (!todosOsGrupos)
            Obs("a auditoria integral desta análise não ficou confirmada para todos os grupos");
        if (!RelatorioSemDiagrama(LerRegistroParcial(Path.Combine(pasta, "entrada-editor.json"))))
        {
            var perfilGrafico = LerPerfilGrafico(plugin);
            foreach (var motivo in ConferirVistasGraficas(conteudo, conferenciaAtual ?? new JsonObject(), pasta, perfilGrafico, claude))
                Obs(motivo, p => ItemPorAssunto(p, "diagrama", "implanta", "volumetr", "afastamento", "taxa de ocupa", "índice") ?? DoGrupo15(p));
        }
        if (revisao?["situacao"]?.ToString() != "concluida" || revisao["id_execucao"]?.ToString() != idExecucao ||
            string.IsNullOrWhiteSpace(revisao["dados_sha256"]?.ToString()))
            Obs("a revisão integral ou o hash de referência desta execução não ficou confirmado");
        if (revisao?["situacao"]?.ToString() == "concluida" && revisao["dados_sha256"]?.ToString() is { Length: > 0 } hashAuditado &&
            !string.Equals(hashAuditado, hashRecebido, StringComparison.OrdinalIgnoreCase))
            Obs("o texto final do relatório difere da versão conferida na revisão integral");
        var lacunas = new List<string>();
        try { conteudo = CompletarMapaDaEntrega(conteudo, pasta, pe.PastaQgis, ct, lacunas, Path.Combine(plugin, "assets", "aviso-mapa-indisponivel.png")); }
        // 2026-12-05: também um registro preso ou sem permissão (consulta-qgis.json, fontes-kit.json): vira Obs., nunca recusa.
        catch (Exception e) when (e is InvalidOperationException or JsonException or FormatException or IOException or UnauthorizedAccessException)
        {
            if (conteudo.Projeto.Documento["localizacao"] is JsonObject local)
            {
                local.Remove("imagem");
                local.Remove("legenda_na_imagem");
                local["origem_grafica"] = "mapa_nativo";
            }
            lacunas.Add("a estrutura da conferência cartográfica precisa ser revisada");
        }
        foreach (var lacuna in lacunas)
            Obs(lacuna, p => ItemPorAssunto(p, "localiza", "zoneamento", "territ", "lote", "app ") ?? DoGrupo15(p));
        // Último anteparo (29/11/2026): uma localização que ainda ficou sem imagem válida (mapa
        // antigo sem a imagem no pacote) recebe o aviso embutido e a Obs., como na abertura; o relatório sempre renderiza.
        var assetsFinais = new Dictionary<string, byte[]>(conteudo.Assets, StringComparer.Ordinal);
        if (MapaAusente.Completar(conteudo.Projeto, assetsFinais, null) is { } ajusteMapa)
        {
            conteudo = conteudo with { Assets = assetsFinais };
            foreach (var obsMapa in ajusteMapa.Obs)
            {
                avisos.Add(new(obsMapa, ObsAConferir.Acrescentar(projeto, null, obsMapa, MapaAusente.ItemDaLocalizacao)));
                diario.Registrar("aviso", "Obs. a conferir registrada pelo Editor", obsMapa);
            }
        }
        foreach (var erro in ConferirLeituraDoRelatorio(conteudo, pasta).Concat(Importador.IdsDeOrigemRepetidos(projeto)).Distinct())
            Obs(erro);
        if (avisos.Count > 0) conteudo = conteudo with { Manifesto = conteudo.Manifesto with
            { Avisos = conteudo.Manifesto.Avisos.Concat(avisos).DistinctBy(a => (a.Mensagem, string.Join("|", a.Itens))).ToArray() } };
        if (pe.Reauditoria is { } tentativa)
        {
            // Só os bytes já lidos e conferidos. A cópia da publicação e o recibo original ficam intactos.
            tentativa.ShaResultado = Pacote.Gravar(pacote, conteudo, esperado: null).Sha256;
        }
        else if (ReferenceEquals(conteudo, aberto.Conteudo))
            File.Move(entrega, pacote, overwrite: true);
        else
            Pacote.Gravar(pacote, conteudo, File.Exists(pacote) ? EstadoDisco.Ler(pacote) : null);
        if (pe.Reauditoria is null) GravarJsonChatGpt(recibo, EstadoDisco.Ler(pacote).Sha256);
        if (confirmaReauditoria)
            GravarConferenciaEditor(pasta, idExecucao, true, hashRecebido, "");
    }

    internal static IEnumerable<string> DesativarApoio(string rota, string? pastaCodex)
    {
        foreach (var plugin in new[] { "spreadsheets@openai-primary-runtime", "brilliant@openai-curated-remote" })
        {
            yield return "-c";
            yield return $"plugins.\"{plugin}\".enabled=false";
        }
        if (rota == "openai" || pastaCodex is null) yield break;
        var toml = Path.Combine(pastaCodex, "config.toml");
        if (!File.Exists(toml)) yield break;
        var servidores = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var linha in File.ReadLines(toml))
        {
            var m = System.Text.RegularExpressions.Regex.Match(linha, """^\s*\[\s*mcp_servers\s*\.\s*["']?([\w-]+)["']?\s*\]""");
            if (!m.Success) continue;
            var nome = m.Groups[1].Value;
            if (nome is not ("brilliant" or "data" or "sheets" or "spreadsheets" or "google_sheets") || !servidores.Add(nome)) continue;
            yield return "-c";
            yield return $"mcp_servers.{nome}.enabled=false";
        }
    }

    static void LimparAmbienteClaude(IDictionary<string, string?> env)
    {
        AmbienteFilho.Aplicar(env, Provedor.Claude, ModoAcesso.Conta, null);
        foreach (var chave in new[] { "ANTHROPIC_AUTH_TOKEN", "ANTHROPIC_BASE_URL", "CLAUDE_CODE_USE_BEDROCK", "CLAUDE_CODE_USE_VERTEX", "CLAUDE_CODE_USE_FOUNDRY", "CLAUDE_CODE_SUBAGENT_MODEL" })
            env.Remove(chave);
    }

    /// <summary>2026-11-28: o "Testar" de Ajustes confere a conta Claude como a análise confere, no mesmo ambiente limpo.</summary>
    internal static Task<bool> ContaClaudeConfirmadaAsync(Pecas pecas, string pasta, CancellationToken ct) =>
        pecas.Claude is null ? Task.FromResult(false) : ContaClaudeConfirmadaAsync(pecas.Claude, pasta, LimparAmbienteClaude, ct);

    internal const string SemContaClaude = "Entre no Claude Code com sua conta Claude e tente novamente. Esta análise usa a cota da conta Claude.";

    internal static async Task<bool> ContaClaudeConfirmadaAsync(string executavel, string pasta, Action<IDictionary<string, string?>> ambiente, CancellationToken ct)
    {
        var r = await ExecucaoProcesso.RodarSeparadoAsync(executavel, ["auth", "status", "--json"], pasta, ambiente, TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        if (r.Codigo != 0) return false;
        try
        {
            var conta = JsonNode.Parse(r.Saida);
            return conta?["loggedIn"]?.GetValue<bool>() == true && conta["authMethod"]?.ToString() is "claude.ai" or "oauth" or "oauth_token";
        }
        // Resposta fora do formato (lista na raiz, "loggedIn" não booleano): conta não confirmada, a espera continua (antes a análise falhava).
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return false; }
    }

    internal const string SemContaChatGpt = "Entre no Codex com sua conta ChatGPT e tente novamente. Esta análise usa a cota da conta ChatGPT.";

    internal const string SemContaAntigravity = "Entre no Antigravity (agy) com sua conta Google pelo navegador e tente novamente. Esta análise usa a cota da conta Google do Antigravity.";

    /// <summary>O nome do serviço que roda a sessão, nas mensagens e no diário.</summary>
    internal static string ServicoDo(Provedor p) => p switch { Provedor.Claude => "Claude Code", Provedor.Antigravity => "Antigravity", _ => "Codex" };

    /// <summary>2026-12-11: a variável com que o Editor diz ao scripts/delegar.mjs do plugin qual agy abrir para os agentes.</summary>
    internal const string VariavelAgy = "PMVNI_AGY";

    internal static void LimparAmbienteAntigravity(IDictionary<string, string?> env, string? executavel)
    {
        AmbienteFilho.Aplicar(env, Provedor.Antigravity, ModoAcesso.Conta, null);
        // Só a conta Google do login: nada de chave, projeto ou credencial de serviço herdados do Windows.
        foreach (var chave in env.Keys.Where(k => k.StartsWith("GEMINI_", StringComparison.OrdinalIgnoreCase) || k.StartsWith("GOOGLE_", StringComparison.OrdinalIgnoreCase)
            || k.StartsWith("VERTEX", StringComparison.OrdinalIgnoreCase) || k.StartsWith("CLOUDSDK_", StringComparison.OrdinalIgnoreCase)).ToArray())
            env.Remove(chave);
        if (executavel is not null) env[VariavelAgy] = executavel;
        else env.Remove(VariavelAgy);
    }

    /// <summary>"Testar" de Ajustes e a espera da análise: a conta do agy confere como a análise confere, no mesmo ambiente limpo.</summary>
    internal static Task<bool> ContaAntigravityConfirmadaAsync(Pecas pecas, string pasta, CancellationToken ct) =>
        pecas.Antigravity is null ? Task.FromResult(false) : ContaAntigravityConfirmadaAsync(pecas.Antigravity, pasta, env => LimparAmbienteAntigravity(env, pecas.Antigravity), ct);

    /// <summary>A conta do agy está ativa quando "agy usage" lê a cota da conta (sem login, o comando recusa).</summary>
    internal static async Task<bool> ContaAntigravityConfirmadaAsync(string executavel, string pasta, Action<IDictionary<string, string?>> ambiente, CancellationToken ct)
    {
        var r = await ExecucaoProcesso.RodarAsync(executavel, ["usage"], pasta, ambiente, TimeSpan.FromSeconds(45), ct).ConfigureAwait(false);
        return r.Codigo == 0 && r.Saida.Contains("Remaining", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>O que vai pela entrada padrão do coordenador: o texto do pedido (Codex e Claude Code) ou, no agy, uma mensagem stream-json.</summary>
    internal static string EntradaDoCoordenador(Provedor provedor, string pedido) => provedor == Provedor.Antigravity
        ? JsonSerializer.Serialize(new JsonObject { ["event"] = "user", ["message"] = new JsonObject { ["content"] = pedido } }) + "\n"
        : pedido;

    /// <summary>A delegação da rota Antigravity: cada agente numa sessão própria do agy pelo delegar.mjs desta cópia, no modelo do plano.</summary>
    internal static string DelegacaoAntigravity(string plugin) =>
        $"Delegue cada grupo, a auditoria final e as vistas com node \"{Path.Combine(plugin, "scripts", "delegar.mjs")}\" (grupo N[,N...] | auditor lote-N --pedido arquivo | grafico vistas), nesta pasta; ele abre cada agente numa sessão do Antigravity com o modelo e o esforço de references/grupos.json, references/perfil-auditoria.json e references/perfil-grafica.json desta cópia, que prevalecem sobre os exemplos do kit. Não use invoke_subagent, define_subagent nem swarm. Registre em sessao_agente a sessao que o delegar.mjs devolver.";

    internal static async Task<bool> ContaChatGptConfirmadaAsync(Pecas pecas, string pasta, CancellationToken ct,
        Action<IDictionary<string, string?>>? ambiente = null, string rota = "openai")
    {
        if (pecas.Codex is null) return false;
        var acesso = await ExecucaoProcesso.RodarAsync(pecas.Codex,
            [.. RotaCodex.ArgumentosConta(rota), "login", "status"],
            pasta, ambiente ?? (env => LimparAmbienteChatGpt(env, pecas.CodexHome)),
            TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);
        return acesso.Codigo == 0 && acesso.Saida.Split('\n')
            .Any(l => l.Trim().Equals("Logged in using ChatGPT", StringComparison.OrdinalIgnoreCase));
    }

    static void LimparAmbienteChatGpt(IDictionary<string, string?> env, string? home)
    {
        AmbienteFilho.Aplicar(env, Provedor.ChatGpt, ModoAcesso.Conta, null);
        foreach (var chave in env.Keys.Where(k =>
            k.StartsWith("OPENAI_", StringComparison.OrdinalIgnoreCase) ||
            k.StartsWith("CODEX_", StringComparison.OrdinalIgnoreCase) ||
            k.Equals("CHATGPT_BASE_URL", StringComparison.OrdinalIgnoreCase)).ToArray())
            env.Remove(chave);
        if (home is not null) env["CODEX_HOME"] = home;
    }

    // 2026-11-28: usa o resolver-kit.mjs do plugin escolhido (analise-chatgpt ou analise-claude), não sempre o do ChatGPT.
    internal static async Task<JsonObject> ResolverFontesChatGptAsync(Pecas pecas, string? pastaKit, CancellationToken ct,
        Action<IDictionary<string, string?>>? ambiente = null, Provedor provedor = Provedor.ChatGpt)
    {
        var script = Path.Combine(pecas.SkillDoPlugin(provedor)!, "scripts", "resolver-kit.mjs");
        IReadOnlyList<string> args = string.IsNullOrWhiteSpace(pastaKit) ? [script] : [script, "--kit", pastaKit];
        var resolucao = await ExecucaoProcesso.RodarSeparadoAsync(pecas.Node!, args, Path.GetDirectoryName(script)!,
            env => { ambiente?.Invoke(env); env.Remove("PMVNI_KIT_ROOT"); }, TimeSpan.FromSeconds(35), ct).ConfigureAwait(false);
        if (resolucao.Codigo is not (0 or 1) || string.IsNullOrWhiteSpace(resolucao.Saida))
            throw new InvalidDataException("O kit PMVNI não pôde ser consultado. Confira a pasta do kit em Configurações.");
        return JsonNode.Parse(resolucao.Saida) as JsonObject
            ?? throw new InvalidDataException("O resolvedor devolveu uma resposta inválida.");
    }

    internal static bool FeicaoDaConsultaConfere(JsonNode consulta, JsonNode? territorial)
    {
        if (territorial?["resultado"]?.ToString() is not ("CANDIDATO" or "CONFIRMADO")) return true;
        return consulta["situacao"]?.ToString() == "CONSULTADA" &&
            consulta["candidatos"] is JsonArray candidatos &&
            territorial["feicao"] is JsonValue feicao && feicao.TryGetValue<int>(out var numero) &&
            candidatos.OfType<JsonObject>().Any(c => c["feicao"] is JsonValue indice && indice.TryGetValue<int>(out var id) && id == numero);
    }

    static void GravarJsonChatGpt(string arquivo, string json)
    {
        var temporario = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var disco = new FileStream(temporario, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            using (var texto = new StreamWriter(disco, leaveOpen: true))
                texto.Write(json);
            disco.Flush(flushToDisk: true);
        }
        try
        {
            static (long Tamanho, DateTime Alterado, DateTime Criado)? Marca(string caminho)
            {
                var info = new FileInfo(caminho);
                return info.Exists ? (info.Length, info.LastWriteTimeUtc, info.CreationTimeUtc) : null;
            }
            ReadOnlySpan<int> esperas = [25, 50, 100, 200, 400];
            var origem = Marca(temporario);
            var destino = Marca(arquivo);
            for (var tentativa = 0; ; tentativa++)
            {
                try
                {
                    if (File.Exists(arquivo)) File.Replace(temporario, arquivo, null);
                    else File.Move(temporario, arquivo);
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException && tentativa < esperas.Length)
                {
                    Thread.Sleep(esperas[tentativa]);
                    if (Marca(temporario) != origem || Marca(arquivo) != destino) throw;
                }
            }
        }
        finally { File.Delete(temporario); }
    }

    static bool MatrizConfirmaGrupo(JsonObject grupo, GrupoChatGpt esperado) =>
            grupo["id"] is JsonValue id && id.TryGetValue<int>(out var numero) && numero == esperado.Id &&
            grupo["modelo"]?.ToString() == esperado.Modelo && grupo["esforco"]?.ToString() == esperado.Esforco &&
            grupo["auditoria"]?.ToString() == "conferida" && grupo["secoes"] is JsonArray secoes &&
            secoes.Count == esperado.Secoes.Length &&
            esperado.Secoes.All(codigo => secoes.OfType<JsonObject>().Count(secao =>
                secao["numero"] is JsonValue n && n.TryGetValue<int>(out var valor) && valor == codigo &&
                secao["estado"]?.ToString() is "ANALISADO" or "NÃO APLICÁVEL" or "NÃO VERIFICÁVEL" &&
                ExameInformado(secao) && TextoProva(secao["evidencia"]) is not null) == 1);

    static string RaizDosAnexos(PedidoExecucao pe)
    {
        var local = Path.Combine(pe.Registro.Pasta, "pecas-anexadas");
        if (Directory.Exists(local)) return local;
        if (pe.Registro.HashDaListaLocal is not null)
            throw new IOException("A pasta das cópias dos anexos desta execução está indisponível. Restaure a pasta ou selecione os documentos em uma nova análise.");
        return pe.Processo.Pasta; // versões antigas arquivavam diretamente no processo
    }

    internal static bool RelatorioSemDiagrama(JsonNode? entrada) =>
        entrada is JsonObject e && e["diagrama_no_relatorio"] is JsonValue valor && valor.TryGetValue<bool>(out var mostrar) && !mostrar;

    internal static string? LimitacaoDeFormato(JsonObject peca)
    {
        var caminho = (peca["caminho"] ?? peca["relativo"])?.ToString();
        return caminho is null || caminho.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? null :
            $"{Path.GetFileName(caminho)} ficou sem leitura dirigida. Forneça uma versão em PDF ou confira manualmente os itens afetados.";
    }

    internal static string EntradaChatGpt(PedidoExecucao pe, IReadOnlyList<string> caminhos, string fontes, CancellationToken ct,
        bool semDiagrama = false, string? assinaturaPlanoIa = null,bool porSecao = false, List<AvisoDescoberta>? avisos = null)
    {
        ct.ThrowIfCancellationRequested();
        var raizAnexos = RaizDosAnexos(pe);
        var anexos = pe.Anexos.GroupBy(a => Path.GetFullPath(Path.Combine(raizAnexos, a.Relativo)), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var relativos = caminhos.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ausentes = anexos.Where(a => !relativos.Contains(a.Key)).Select(a => a.Value.Relativo).ToArray();
        if (avisos is not null)
            foreach (var nome in ausentes)
            {
                var ausente = Path.Combine(raizAnexos, nome);
                if (!avisos.Any(a => a.Caminho.Equals(ausente, StringComparison.OrdinalIgnoreCase)))
                    avisos.Add(new(ausente, "ausente", "Anexo selecionado indisponível para análise."));
            }
        if (avisos is null && ausentes.Length > 0 && !string.Equals(raizAnexos, pe.Processo.Pasta, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"O anexo {Path.GetFileName(ausentes[0])} não está disponível na cópia da execução. Confira a seleção antes de continuar.");
        var pecas = caminhos.OrderBy(caminho => caminho, StringComparer.OrdinalIgnoreCase).Select(caminho =>
        {
            ct.ThrowIfCancellationRequested();
            anexos.TryGetValue(Path.GetFullPath(caminho), out var anexo);
            var relativo = anexo?.Relativo ?? Path.GetRelativePath(pe.Processo.Pasta, caminho);
            EstadoDisco disco;
            try { disco = EstadoDisco.Ler(caminho, ct); }
            catch (Exception e) when (avisos is not null && e is IOException or UnauthorizedAccessException)
            {
                avisos.Add(AvisoDescoberta.DaFalha(caminho, e));
                return null;
            }
            if (anexo is not null && (disco.Tamanho != anexo.Tamanho || !string.Equals(disco.Sha256, anexo.Sha256, StringComparison.OrdinalIgnoreCase)))
                throw new IOException($"O anexo {Path.GetFileName(caminho)} mudou desde a seleção. Confira o arquivo e inicie uma nova análise com a versão desejada.");

            return new { caminho, relativo, categoria = anexo?.Categoria ?? Processos.CategoriaDoArquivo(relativo),
                anexado_nesta_analise = anexo is not null, sha256 = disco.Sha256, tamanho = disco.Tamanho };
        }).Where(p => p is not null).ToArray();
        string? ultimo = null, hashUltimo = null;
        try
        {
            ultimo = Processos.UltimoEmitido(pe.Processo.Pasta, ct);
            if (ultimo is not null) hashUltimo = EstadoDisco.Ler(ultimo, ct).Sha256;
        }
        catch (Exception e) when (avisos is not null && e is IOException or UnauthorizedAccessException)
        { avisos.Add(AvisoDescoberta.DaFalha(ultimo ?? pe.Processo.Pasta, e)); }
        var entrada = new
        {
            versao = 1,
            processo = new
            {
                numero = pe.Processo.Numero, ano = pe.Processo.Ano,
                identificacao = pe.Processo.Protocolo,
                requerente = pe.Processo.Requerente, pasta = pe.Processo.Pasta, nome_pasta = pe.Processo.NomePasta,
            },
            pedido_para_ia = string.IsNullOrWhiteSpace(pe.Texto) ? null : pe.Texto,
            tratamento_dos_dados = PedidoAgente.TratamentoDosDados(pe.Provedor),
            pecas,
            pecas_indisponiveis = ausentes.Length > 0 ? ausentes : null,
            ultimo_emitido = ultimo,
            ultimo_emitido_sha256 = hashUltimo,
            fontes_kit = fontes,
            pasta_qgis_configurada = pe.PastaQgis,
            pasta_kit_configurada = pe.PastaKit,
            entrega_plugin = "entrega-plugin.rpmvni",
        };
        if (!semDiagrama) return JsonSerializer.Serialize(entrada, JsonChatGpt);
        var manifesto = JsonSerializer.SerializeToNode(entrada, JsonChatGpt)!.AsObject();
        manifesto["diagrama_no_relatorio"] = false;
        if (assinaturaPlanoIa is not null)
        {
            manifesto["leitura_dirigida_ia"] = true;
            if (porSecao) manifesto["leitura_por_secao_ia"] = true;
            manifesto["assinatura_plano_ia"] = assinaturaPlanoIa;
            var limites = manifesto["pecas"]!.AsArray().OfType<JsonObject>().Select(LimitacaoDeFormato)
                .OfType<string>().Select(c => (JsonNode)c).ToArray();
            if (limites.Length > 0) manifesto["limitacoes_de_formato"] = new JsonArray(limites);
        }
        return manifesto.ToJsonString(JsonChatGpt);
    }

    sealed class ModeloDoPluginIncompativel() : IOException("O modelo do plugin é incompatível com esta versão do Editor. Confira as atualizações do kit e do Editor.");

    /// <summary>O que impede de aceitar o pacote (exceção): ilegível, só leitura, modelo incompatível ou capa claramente de outro processo (número e
    /// ano legíveis e diferentes dos do processo escolhido). Capa sem número legível, ou com outro texto de protocolo, não recusa: vira a
    /// <c>Obs</c> devolvida (contrato C1).</summary>
    internal static (PacoteAberto Aberto, string? Capa, string? Obs) ValidarPacoteChatGpt(Processo processo, string origem, bool paraRevisao = false)
    {
        // O mapa da localização fica como veio: CompletarMapaDaEntrega o completa com a pasta da análise (29/11/2026).
        var aberto = Pacote.Ler(origem, completarMapa: false);
        if (aberto.SomenteLeitura) throw new InvalidDataException("O relatório precisa estar em um formato editável nesta versão do Editor.");
        var capa = ((aberto.Conteudo.Projeto.Documento["capa"] as JsonObject)?["processo"] as JsonValue) is { } valor && valor.TryGetValue<string>(out var texto) ? texto : null;
        var numeroNaCapa = NomesArquivo.DoProcessoDaCapa(capa);
        var numeroConhecido = processo.Numero is not null && processo.Ano is not null;
        string? obs = null;
        var capaLegivel = numeroNaCapa.Numero is not null && numeroNaCapa.Ano is not null;
        if (numeroConhecido && capaLegivel && numeroNaCapa != (processo.Numero, processo.Ano))
        {
            obs = $"A capa identifica {capa}; o processo escolhido no Editor é {processo.Numero}/{processo.Ano}. Confira a associação antes de usar este relatório.";
            if (!paraRevisao) throw new InvalidDataException(obs);
        }
        if (numeroConhecido && !capaLegivel)
            obs = "a identificação do processo na capa não pôde ser confirmada";
        else if (!numeroConhecido && processo.Protocolo is { } protocolo && !string.Equals(protocolo, capa?.Trim(), StringComparison.OrdinalIgnoreCase))
            obs = "a identificação do processo na capa difere do protocolo cadastrado no Editor";

        var metadados = aberto.Conteudo.Manifesto;
        // O kit distribuído também gera pacotes com o CSS oficial da revisão 18 anterior à 5.4.3.
        const string cssAnteriorRev18 = "7993bda5266ebfe5eac4f4274a5818f5df24ba2c55263a5308d166d0e9e9b21c";
        const string cssAtualDoKit = "602068b76684b960f45fac8cfcfa07fde82ab68839a4d7a8bed785438f59ac22";
        var cssDoKitRev18 = metadados.TemplateRevisao == 18 &&
            (string.Equals(metadados.Sha256Css, cssAnteriorRev18, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(metadados.Sha256Css, cssAtualDoKit, StringComparison.OrdinalIgnoreCase));
        if (metadados.TemplateRevisao.ToString(CultureInfo.InvariantCulture) != ModeloOficial.Revisao ||
            !cssDoKitRev18 && !string.Equals(metadados.Sha256Css, ModeloOficial.HashesDoRegistro["relatorio.css"], StringComparison.OrdinalIgnoreCase))
            throw new ModeloDoPluginIncompativel();
        return (aberto, capa, obs);
    }

    /// <summary>As vistas desenhadas pela IA (contrato C3, 29/11/2026): só se confere o PNG de um painel que traz <c>imagem</c> (implantação e
    /// volumetria). O perfil esperado é o de <c>references/perfil-grafica.json</c> do plugin
    /// (<paramref name="esperado"/>; null = o plugin não o tem). Nunca recusa: devolve, por vista, o motivo para a Obs. do item (vazio = tudo
    /// conferido). Sem imagem, o Editor desenha o esquema nativo e a nota do diagrama diz o motivo.</summary>
    internal static IReadOnlyList<string> ConferirVistasGraficas(ConteudoPacote pacote, JsonNode conferencia, string pasta, PerfilDoPlugin? esperado, bool claude)
    {
        bool SessaoValida(string? id) => claude ? id is not null && System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-zA-Z0-9]{6,64}$") : Guid.TryParse(id, out _);
        var documento = pacote.Projeto.Documento;
        var registro = (conferencia as JsonObject)?["grafica"] as JsonObject;
        var diagrama = documento["diagrama"] as JsonObject;
        var motivos = new List<string>();
        foreach (var (nome, descricao) in new[] { ("planta", "a vista de implantação"), ("volumetria", "a vista de volumetria") })
        {
            var painel = diagrama?[nome] as JsonObject;
            var imagem = painel?["imagem"]?.ToString();
            if (string.IsNullOrWhiteSpace(imagem)) continue;
            var vista = registro?[nome] as JsonObject;
            var hash = vista?["sha256_png"]?.ToString();
            var perfil = registro?["perfil_efetivo"] as JsonObject;
            var visual = vista?["conferencia_visual"] as JsonObject;
            bool ok;
            try
            {
                ok = esperado is not null &&
                    registro?["modelo"]?.ToString() == esperado.Modelo && registro["esforco"]?.ToString() == esperado.Esforco &&
                    perfil?["modelo"]?.ToString() == esperado.Modelo && perfil["esforco"]?.ToString() == esperado.Esforco &&
                    SessaoValida(perfil["sessao"]?.ToString()) && !string.IsNullOrWhiteSpace(perfil["fonte"]?.ToString()) &&
                    vista?["origem"]?.ToString() == "terra_vetorial" && vista["situacao"]?.ToString() == "conferida" &&
                    !string.IsNullOrWhiteSpace(visual?["comparacao_fontes"]?.ToString()) && !string.IsNullOrWhiteSpace(visual?["legibilidade"]?.ToString()) &&
                    visual?["largura_mm"] is JsonValue medida && medida.TryGetValue<double>(out var largura) && double.IsFinite(largura) && largura > 0 &&
                    hash?.Length == 64 && imagem == $"assets/{hash}.png" && pacote.Assets.TryGetValue(imagem, out var bytes) &&
                    Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)) == hash &&
                    vista["fontes"] is JsonArray { Count: > 0 } fontes;
                if (ok)
                {
                    ConferirArquivoDaVista(pasta, vista!["arquivo_png"], hash);
                    foreach (var fonte in ((JsonArray)vista["fontes"]!).Prepend(vista["geometria"]))
                    {
                        var hashFonte = fonte?["sha256"]?.ToString();
                        if (hashFonte == hash) { ok = false; break; }
                        ConferirArquivoDaVista(pasta, fonte?["arquivo"], hashFonte);
                    }
                }
            }
            catch (Exception erro) when (erro is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException) { ok = false; }
            if (!ok) motivos.Add($"{descricao} não teve a conferência visual com as pranchas confirmada; confira o desenho com o projeto");
        }
        return motivos;
    }

    static void ConferirArquivoDaVista(string pasta, JsonNode? nome, string? hash)
    {
        var relativo = nome?.ToString();
        if (string.IsNullOrWhiteSpace(relativo) || Path.IsPathRooted(relativo) ||
            relativo.Split('/', (char)92).Any(parte => parte is "" or "." or "..") || hash?.Length != 64)
            throw new InvalidDataException("A prova gráfica precisa identificar um arquivo relativo da execução e seu SHA-256.");
        var arquivo = new FileInfo(Path.Combine(pasta, relativo));
        for (FileSystemInfo? item = arquivo; item is not null && !string.Equals(item.FullName, Path.GetFullPath(pasta), StringComparison.OrdinalIgnoreCase);
             item = item is FileInfo f ? f.Directory : ((DirectoryInfo)item).Parent)
            if (item.LinkTarget is not null) throw new InvalidDataException("A prova gráfica deve estar na pasta da execução.");
        if (!arquivo.Exists) throw new InvalidDataException($"Arquivo da prova gráfica ausente: {relativo}.");
        using var leitura = arquivo.OpenRead();
        if (Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(leitura)) != hash)
            throw new InvalidDataException($"Arquivo da prova gráfica divergente: {relativo}.");
    }

    internal static bool ConsultasQgisEquivalentes(JsonNode pacote, JsonNode conferencia)
    {
        if (JsonNode.DeepEquals(pacote, conferencia)) return true;
        // A serialização do pacote pode abreviar a representação decimal do mesmo double.
        if (pacote["geometria"] is not JsonObject geometria ||
            geometria["feicao_area_m2"] is not JsonValue areaPacote ||
            conferencia["geometria"]?["feicao_area_m2"] is not JsonValue areaConferida ||
            !areaPacote.TryGetValue<double>(out var area) || !double.IsFinite(area) ||
            !areaConferida.TryGetValue<double>(out var conferida) || area != conferida)
            return false;
        var copia = pacote.DeepClone();
        copia["geometria"]!["feicao_area_m2"] = areaConferida.DeepClone();
        return JsonNode.DeepEquals(copia, conferencia);
    }

    internal static ConteudoPacote CompletarMapaDaEntrega(ConteudoPacote pacote, string pasta, string? pastaQgis, CancellationToken ct,
        ICollection<string>? lacunas = null, string? avisoPng = null, GeracaoDoMapa? geracao = null)
    {
        var loc = pacote.Projeto.Documento["localizacao"] as JsonObject;
        void Lacuna(string motivo) => lacunas?.Add(motivo);
        ConteudoPacote SemMapa(string motivo, string evidencia, bool registrarSemMapa)
        {
            Lacuna(motivo);
            if (loc is null) return pacote;
            var assets = new Dictionary<string, byte[]>(pacote.Assets);
            byte[]? aviso = null;
            try { if (avisoPng is not null && File.Exists(avisoPng)) aviso = File.ReadAllBytes(avisoPng); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Registrar(e); }
            // Sem o PNG do plugin (instalação incompleta, plugin antigo), o aviso embutido no Editor (29/11/2026): nunca "sem_mapa" sem
            // imagem, que a conferência do modelo rev18 recusa ("Localização: mapa não encontrado") e impediria abrir o relatório.
            if (!MapaAusente.EhPng(aviso)) aviso = MapaAusente.AvisoPng;
            var chave = MapaAusente.Chave(aviso!);
            assets[chave] = aviso!;
            MapaDoRelatorio.RetirarFonteDoMapa(loc);
            loc["imagem"] = chave;
            loc["legenda"] = new JsonArray();
            loc.Remove("origem_grafica");
            // Com a feição conhecida e só a base faltando, a lacuna fica na Obs.: o analista pode refazer o mapa depois pela janela do mapa.
            loc.Remove("legenda_na_imagem");
            if (registrarSemMapa && loc["sem_mapa"] is not JsonObject) loc["sem_mapa"] = new JsonObject { ["motivo"] = char.ToUpperInvariant(motivo[0]) + motivo[1..] + ".", ["evidencia"] = evidencia };
            return pacote with { Assets = assets };
        }

        var conferencia = Path.Combine(pasta, "conferencia.json");
        JsonNode? registroAuditado = null;
        try { registroAuditado = File.Exists(conferencia) ? JsonNode.Parse(LerJsonChatGpt(conferencia)) : null; }
        catch (Exception erro) when (erro is JsonException or IOException or UnauthorizedAccessException) { Lacuna("a conferência da análise não pôde ser lida para confirmar o mapa"); }
        var consulta = (registroAuditado as JsonObject)?["consulta_qgis"] as JsonObject;
        var embutida = (pacote.Projeto.Documento["_conferencia_chatgpt"] as JsonObject)?["consulta_qgis"] as JsonObject;
        if (embutida is not null && consulta is not null && !ConsultasQgisEquivalentes(embutida, consulta))
        {
            if (loc is not null) loc["situacao"] = "A_CONFIRMAR";
            return SemMapa("a consulta à base municipal registrada na conferência difere da incluída no relatório",
                "Confira o vínculo do lote e a versão da base no grupo 2.", true);
        }
        consulta ??= embutida;
        if (loc is null) return pacote;

        var resultado = consulta?["resultado"]?.ToString();

        if (consulta is null)
        {
            return SemMapa("o lote não foi identificado na base municipal durante a análise", "A entrega não registra a consulta à base municipal.", true);
        }
        if (resultado is "SEM_ACESSO" or "SEM_CANDIDATO")
        {
            return SemMapa(resultado == "SEM_ACESSO" ? "a base municipal não pôde ser consultada durante a análise" : "o lote não foi localizado na base municipal",
                "Consulta à base municipal registrada na análise.", true);
        }

        // Uma consulta antiga só ao PDF não comprova a feição nem a confirmação territorial.
        // Use a inscrição como chave de busca direta, sem copiar o recorte do anexo.
        var soPdf = MapaParaAnalise.ApenasPdf(consulta, loc);
        var indice = !soPdf && consulta["feicao"] is JsonValue valor && valor.TryGetValue<int>(out var n) && n >= 0 ? n : (int?)null;
        var registroLocal = Path.Combine(pasta, "consulta-qgis.json");
        JsonNode? evidencia = null;
        try { evidencia = File.Exists(registroLocal) ? JsonNode.Parse(LerJsonChatGpt(registroLocal)) : null; }
        catch (JsonException) { }
        var identidade = soPdf ? null : consulta["identidade_base"]?.ToString();
        if (!soPdf && evidencia?["identidade_base"]?.ToString() is { Length: > 0 } versao)
        {
            if (!string.IsNullOrEmpty(identidade) && identidade != versao)
            {
                loc["situacao"] = "A_CONFIRMAR";
                return SemMapa("a versão da base QGIS difere da consulta do grupo 2", "Refaça a consulta territorial.", true);
            }
            identidade = versao;
        }
        var inscricaoConsultada = soPdf ? MapaParaAnalise.InscricaoDoDocumento(consulta, loc["dados"] as JsonArray)
            : evidencia?["feicao_cartografica"]?["inscricao"]?.ToString() ?? consulta["feicao_cartografica"]?["inscricao"]?.ToString()
                ?? consulta["inscricao"]?.ToString();
        if (soPdf)
        {
            loc["situacao"] = "A_CONFIRMAR";
            if (inscricaoConsultada is null)
                return SemMapa("o lote não foi identificado na base municipal durante a análise", "O PDF não registra uma inscrição inequívoca para consulta.", true);
            Lacuna("a análise consultou somente o PDF do imóvel; conferir o vínculo do lote com a base municipal");
            resultado = "CANDIDATO";
        }
        if (consulta["situacao"]?.ToString() != "CONSULTADA" || resultado is not ("CANDIDATO" or "CONFIRMADO") || indice is null && string.IsNullOrWhiteSpace(inscricaoConsultada))
            return SemMapa("a feição do lote na base municipal não foi identificada", "Consulta à base municipal registrada na análise.", true);
        if (loc["situacao"]?.ToString() != (resultado == "CONFIRMADO" ? "CONFIRMADO" : "A_CONFIRMAR"))
            Lacuna("a situação da localização difere do resultado da consulta à base municipal");
        if (indice is not null && evidencia?["feicao"] is JsonValue registrada && registrada.ToString() != indice.Value.ToString(CultureInfo.InvariantCulture))
        {
            loc["situacao"] = "A_CONFIRMAR";
            return SemMapa("a feição consultada na análise difere da registrada na conferência", "Refaça a consulta territorial.", true);
        }

        // Mapa nativo: o Editor gera com a base municipal.
        if (string.IsNullOrWhiteSpace(pastaQgis))
        {
            try
            {
                var fontes = Path.Combine(pasta, "fontes-kit.json");
                if (File.Exists(fontes)) pastaQgis = JsonNode.Parse(LerJsonChatGpt(fontes))?["fonte"]?["geoprocessamento"]?["pasta"]?.ToString();
            }
            catch (JsonException) { }
        }
        // Gerar o mapa nunca derruba a importação (pedido do usuário, 29/11/2026): ver TentarMapaNativo, a mesma geração da abertura
        // de um pacote (MapaNativoAoAbrir). Sem mapa: aviso de mapa indisponível e Obs. no item de localização; o analista pode gerar o
        // mapa depois pela janela do mapa.
        if (TentarMapaNativo(pastaQgis, indice, inscricaoConsultada, resultado == "CONFIRMADO", geracao ?? GeracaoDoMapa.Com(ObservacoesDaAnalise(loc)), ct,
                out var motivoMapa, identidade) is not { } gerado)
        {
            loc["situacao"] = "A_CONFIRMAR";
            return SemMapa("mapa de localização não gerado automaticamente (" + motivoMapa + "); conferir no Editor",
                "Geração do mapa pelo Editor ao importar o relatório.", false);
        }
        if (!soPdf && string.IsNullOrEmpty(identidade))
        {
            loc["situacao"] = "A_CONFIRMAR";
            Lacuna("mapa provisório. A consulta antiga não registra a versão da base QGIS. Reconfira a localização no grupo 2");
        }
        var (mapa, png) = gerado;
        var chaveMapa = MapaAusente.Chave(png);
        AplicarMapaNativo(loc, mapa, chaveMapa);
        return pacote with { Assets = new Dictionary<string, byte[]>(pacote.Assets) { [chaveMapa] = png } };
    }

    /// <summary>Gera o mapa nativo pela base QGIS em <paramref name="pastaQgis"/> (feição <paramref name="indice"/> ou, sem ela, a
    /// <paramref name="inscricao"/>), com o prazo de <see cref="GeracaoDoMapa"/>. Comum à importação da entrega
    /// (<see cref="CompletarMapaDaEntrega"/>) e à abertura de um pacote (<see cref="MapaNativoAoAbrir(string?)"/>), 29/11/2026. Nunca
    /// lança por causa do mapa: pasta vazia ou fora do alcance, base incompleta, feição ausente, falha de rasterização ou de DLL, falta de
    /// memória, tempo esgotado ou inscrição diferente → null e o <paramref name="motivo"/> curto; o erro técnico fica só no registro. Só o
    /// cancelamento de <paramref name="ct"/> (a análise cancelada) sai como <see cref="OperationCanceledException"/>.</summary>
    internal static (MapaGerado Mapa, byte[] Png)? TentarMapaNativo(string? pastaQgis, int? indice, string? inscricao, bool confirmado,
        GeracaoDoMapa? geracao, CancellationToken ct, out string motivo, string? identidade = null)
    {
        motivo = "";
        if (string.IsNullOrWhiteSpace(pastaQgis)) { motivo = "pasta da base QGIS não configurada"; return null; }
        if (indice is null && string.IsNullOrWhiteSpace(inscricao)) { motivo = "o relatório não diz qual é o lote na base (feição ou inscrição)"; return null; }
        geracao ??= GeracaoDoMapa.Padrao;
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        prazo.CancelAfter(geracao.Prazo);
        var base_ = pastaQgis;
        var tarefa = Task.Run(() =>
        {
            if (!Directory.Exists(base_)) throw new DirectoryNotFoundException("A pasta da base QGIS não está acessível: " + base_);
            return geracao.Gerar(base_, indice, inscricao, confirmado && !string.IsNullOrEmpty(identidade), prazo.Token);
        }, prazo.Token);
        MapaGerado mapa;
        byte[] png;
        try
        {
            if (!tarefa.Wait(geracao.Prazo + TimeSpan.FromSeconds(2)))
            {
                prazo.Cancel();
                Registrar(new TimeoutException("A geração do mapa passou de " + geracao.Prazo.TotalSeconds + " s e foi abandonada."));
                motivo = "tempo esgotado";
                return null;
            }
            (mapa, png) = tarefa.Result;
        }
        catch (Exception e)
        {
            if (ct.IsCancellationRequested) throw new OperationCanceledException("A análise foi cancelada.", e, ct);
            var erro = e is AggregateException ag ? ag.GetBaseException() : e;
            Registrar(erro);
            motivo = erro switch
            {
                OperationCanceledException => "tempo esgotado",
                DirectoryNotFoundException => "pasta da base QGIS fora do alcance",
                OutOfMemoryException => "memória insuficiente",
                _ when erro.Message.Contains("feição", StringComparison.OrdinalIgnoreCase) || erro.Message.Contains("inscri", StringComparison.OrdinalIgnoreCase)
                    => "lote não encontrado na base",
                _ => "falha ao gerar o desenho",
            };
            return null;
        }
        if (!string.IsNullOrEmpty(identidade) && identidade != mapa.IdentidadeBase)
        {
            motivo = "a versão da base QGIS mudou. Refaça a consulta do grupo 2 e confira as conclusões dependentes";
            return null;
        }
        if (string.IsNullOrEmpty(identidade) && Inscricoes.Normalizar(inscricao) is null)
        {
            motivo = "feição sem versão da base QGIS nem inscrição inequívoca. Refaça a consulta do grupo 2";
            return null;
        }
        if (inscricao is { Length: > 0 } && indice is not null && Inscricoes.Normalizar(inscricao) != Inscricoes.Normalizar(mapa.Inscricao))
        {
            motivo = "a inscrição do lote na base atual difere da consultada na análise";
            return null;
        }
        return (mapa, png);
    }

    /// <summary>Põe o mapa nativo gerado na localização: a imagem (<paramref name="chave"/>, que quem chama põe entre os assets), a
    /// legenda, a ficha da base com as linhas das peças que ela não repete e a fonte com as camadas; tira o <c>sem_mapa</c>.</summary>
    internal static void AplicarMapaNativo(JsonObject loc, MapaGerado mapa, string chave)
    {
        MapaDoRelatorio.RetirarFonteDoMapa(loc);
        loc["imagem"] = chave;
        if (!string.IsNullOrEmpty(mapa.IdentidadeBase)) loc["identidade_base_mapa"] = mapa.IdentidadeBase;
        loc["origem_grafica"] = "mapa_nativo";
        loc.Remove("grafica_brilliant");
        loc.Remove("legenda_na_imagem");
        loc.Remove("sem_mapa");
        // 2026-11-29: o mapa nativo traz as observações calculadas da base no quadro do lote; o quadro posicionado da IA não vale para ele.
        MapaDoRelatorio.GuardarObservacoes(loc);
        loc.Remove("obs_mapa");
        loc["legenda"] = JsonSerializer.SerializeToNode(mapa.Legenda, JsonChatGpt);
        var dados = JsonSerializer.SerializeToNode(mapa.Dados, JsonChatGpt)!.AsArray();
        loc["dados"] = MapaDoRelatorio.Mesclar(dados, loc["dados"] as JsonArray, importacao: true);
        MapaDoRelatorio.AplicarEdificacoes(loc, QuadroDoMapa(mapa.QuadroEdificacoes));
        var fontesMapa = $"Base municipal: {string.Join(", ", mapa.Camadas)}. {MapaLocalizacao.Crs}.";
        loc["fonte"] = MapaDoRelatorio.FonteCom(loc["fonte"]?.ToString(), fontesMapa);
    }

    /// <summary>Linhas e totais da base no formato usado tanto na importação como na atualização pela janela do mapa.</summary>
    public static JsonObject? QuadroDoMapa(QuadroEdificacoes? quadro)
    {
        if (quadro is null) return null;
        var linhas = new JsonArray();
        foreach (var l in quadro.Linhas)
            linhas.Add(new JsonObject { ["numero"] = l.Numero, ["inscricao"] = l.Inscricao, ["cadastro"] = l.Cadastro,
                ["area_unidade"] = l.AreaUnidade, ["projecao"] = l.Projecao, ["esta"] = l.Consultada });
        return new JsonObject { ["linhas"] = linhas, ["total"] = quadro.Total,
            ["total_area_unidades"] = quadro.TotalAreaUnidades, ["total_projecao"] = quadro.TotalProjecao };
    }

    /// <summary>O gerador do mapa nativo para a abertura de um pacote (<see cref="Pacote.Ler"/>, 29/11/2026): a base QGIS dos Ajustes
    /// (<paramref name="pastaQgis"/>), o lote pela feição registrada na conferência embutida (<c>_conferencia_chatgpt.consulta_qgis</c>)
    /// ou pela inscrição, a mesma geração da importação (<see cref="TentarMapaNativo"/>: prazo, try/catch, motivo). Sem mapa, a leitura
    /// usa o aviso de mapa indisponível embutido e registra a Obs. a conferir (<see cref="MapaAusente"/>).</summary>
    public static GerarMapaNativo MapaNativoAoAbrir(string? pastaQgis) => MapaNativoAoAbrir(pastaQgis, null);

    internal static GerarMapaNativo MapaNativoAoAbrir(string? pastaQgis, GeracaoDoMapa? geracao) =>
        (JsonObject documento, JsonObject loc, out string motivo) =>
        {
            var consulta = documento["_conferencia_chatgpt"]?["consulta_qgis"] as JsonObject;
            var soPdf = MapaParaAnalise.ApenasPdf(consulta, loc);
            var indice = !soPdf && consulta?["feicao"] is JsonValue valor && valor.TryGetValue<int>(out var n) && n >= 0 ? n : (int?)null;
            var inscricao = soPdf ? null : consulta?["feicao_cartografica"]?["inscricao"]?.ToString() ?? consulta?["inscricao"]?.ToString();
            inscricao ??= MapaParaAnalise.InscricaoDoDocumento(consulta, loc["dados"] as JsonArray);
            if (string.IsNullOrWhiteSpace(inscricao) || !inscricao.Any(char.IsAsciiDigit)) inscricao = null;
            var identidade = soPdf ? null : consulta?["identidade_base"]?.ToString();
            if (string.IsNullOrEmpty(identidade)) loc["situacao"] = "A_CONFIRMAR";
            if (TentarMapaNativo(pastaQgis, indice, inscricao, loc["situacao"]?.ToString() == "CONFIRMADO", geracao ?? GeracaoDoMapa.Com(ObservacoesDaAnalise(loc)),
                    CancellationToken.None, out motivo, identidade) is not { } gerado)
            {
                loc["situacao"] = "A_CONFIRMAR";
                return null;
            }
            AplicarMapaNativo(loc, gerado.Mapa, MapaAusente.Chave(gerado.Png));
            return gerado.Png;
        };

    /// <summary>Como o mapa nativo é gerado na importação e o prazo da geração (60 s). Os testes trocam o gerador para simular falhas e demora.</summary>
    internal sealed record GeracaoDoMapa(Func<string, int?, string?, bool, CancellationToken, (MapaGerado Mapa, byte[] Png)> Gerar, TimeSpan Prazo)
    {
        internal static GeracaoDoMapa Padrao { get; } = Com([]);

        /// <summary>A geração padrão com as incidências escritas pela análise no quadro do lote (2026-11-29, <see cref="ObservacoesDaAnalise"/>).</summary>
        internal static GeracaoDoMapa Com(IReadOnlyList<string> observacoes) => new((pasta, indice, inscricao, confirmado, ct) =>
        {
            // exigirCompleto: false — uma camada opcional faltando na base não impede o mapa.
            var opcoes = MapaParaAnalise.OpcoesPadrao with { ObservacoesExtras = observacoes };
            var mapa = indice is { } feicao ? MapaParaAnalise.Gerar(pasta, feicao, confirmado, ct, exigirCompleto: false, opcoes: opcoes)
                : MapaParaAnalise.PorInscricao(pasta, inscricao ?? "", confirmado, opcoes, ct: ct, exigirCompleto: false);
            ct.ThrowIfCancellationRequested();
            return (mapa, MapaParaAnalise.ImagemPng(mapa));
        }, TimeSpan.FromSeconds(60));
    }

    /// <summary>As incidências no lote que a análise escreveu em <c>localizacao.obs_mapa.linhas</c> ("texto (fonte)"), para o quadro do mapa
    /// nativo (2026-11-29): a IA escreve as linhas, o Editor as desenha em vermelho no quadro do lote.</summary>
    internal static IReadOnlyList<string> ObservacoesDaAnalise(JsonObject loc) => MapaDoRelatorio.ObservacoesDaAnalise(loc);

    internal static IReadOnlyList<string> ConferirLeituraDoRelatorio(ConteudoPacote pacote, string pasta)
    {
        var extracao = Path.Combine(pasta, "conferir-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(extracao);
        try
        {
            pacote.ExtrairAssets(extracao);
            var dados = DadosEfetivos.Gerar(pacote.Projeto, apresentarContaNominal: true);
            var render = RelatorioRenderer.Renderizar(dados.Json, Path.Combine(extracao, "dados.json"),
                new(false, false, ImagensSoNaPasta: true, UsarProfissionalLocal: false), ModeloOficial.Carregar());
            return render.Erros;
        }
        catch (MoldeErro ex)
        {
            return ["Confira a estrutura dos campos para a apresentação no modelo: " + ex.Message];
        }
        finally
        {
            try { Directory.Delete(extracao, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Registrar(ex); }
        }
    }

    internal static bool CapaDeOutroProcesso(Processo processo, string? capa)
    {
        var numero = NomesArquivo.DoProcessoDaCapa(capa);
        return processo.Numero.HasValue && processo.Ano.HasValue && numero.Numero.HasValue && numero.Ano.HasValue &&
            numero != (processo.Numero, processo.Ano);
    }

    internal sealed class PublicacaoEditada(string caminho) : IOException(
        $"O relatório já publicado foi alterado. A versão editada foi preservada. Abra o arquivo para conferir antes de continuar. {caminho}");

    internal static string PublicarPacoteChatGpt(Processo processo, string origem, DateOnly hoje, bool entregaDaExecucao = false) =>
        PublicarPacoteChatGpt(processo, origem, hoje, entregaDaExecucao, out _, out _);

    static string PublicarPacoteChatGpt(Processo processo, string origem, DateOnly hoje, bool entregaDaExecucao, out string? avisoCobertura, out string sha)
    {
        var (aberto, capa, _) = ValidarPacoteChatGpt(processo, origem, paraRevisao: entregaDaExecucao);
        sha = aberto.Disco.Sha256;
        // Ler do pacote validado também na retomada da entrega. A página de origem pode estar
        // acompanhando outro processo quando o relatório abre em uma segunda janela.
        avisoCobertura = aberto.Conteudo.Manifesto.Avisos.LastOrDefault(a => a.Itens.Count == 0 &&
            a.Mensagem.StartsWith(InicioAvisoCobertura, StringComparison.Ordinal))?.Mensagem;
        if (CapaDeOutroProcesso(processo, capa)) return origem; // Revisão na sessão, fora das etapas do processo.
        var recibo = origem + ".publicacao.json";
        if (File.Exists(recibo) && JsonNode.Parse(File.ReadAllText(recibo)) is JsonObject anterior &&
            anterior["sha256"]?.ToString() == aberto.Disco.Sha256 && anterior["destino"]?.GetValue<string>() is { } publicado)
        {
            var etapa = Path.GetDirectoryName(publicado);
            if (etapa is not null && string.Equals(Path.GetDirectoryName(etapa), processo.Pasta, StringComparison.OrdinalIgnoreCase) &&
                (Etapas.PastaDeRelatorio(etapa) || Etapas.Existentes(processo.Pasta).Any(e => string.Equals(e.Pasta, etapa, StringComparison.OrdinalIgnoreCase))) &&
                new DirectoryInfo(etapa).LinkTarget is null && File.Exists(publicado) && new FileInfo(publicado).LinkTarget is null)
            {
                if (EstadoDisco.Ler(publicado).MesmoConteudo(aberto.Disco)) return publicado;
                if (JsonNode.DeepEquals(anterior["concluida"], JsonValue.Create(true)))
                    throw new PublicacaoEditada(publicado);
            }
        }
        var destino = Processos.NomeImportacao(processo, capa, hoje);
        var (numero, ano) = processo.Numero is not null && processo.Ano is not null
            ? (processo.Numero, processo.Ano) : NomesArquivo.DoProcessoDaCapa(capa);
        var pasta = Path.GetDirectoryName(destino)!;
        if (new DirectoryInfo(pasta).LinkTarget is not null)
            throw new IOException("A pasta de despacho aponta para outro local. Confira a pasta do processo.");
        var temporario = Path.Combine(pasta, $".pmvni-{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(origem, temporario);
            if (!EstadoDisco.Ler(temporario).MesmoConteudo(aberto.Disco))
                throw new IOException("O conteúdo do relatório mudou durante a transferência.");
            while (true)
            {
                void RegistrarPublicacao(bool concluida) => GravarJsonChatGpt(recibo, JsonSerializer.Serialize(new
                {
                    destino, sha256 = aberto.Disco.Sha256, original_sha256 = ExecucaoDoRelatorio.Identidade(aberto.Conteudo), concluida,
                }, JsonChatGpt));
                RegistrarPublicacao(false);
                try
                {
                    File.Move(temporario, destino);
                }
                catch (IOException) when (File.Exists(destino) || Directory.Exists(destino))
                {
                    destino = NomesArquivo.Livre(pasta, NomesArquivo.Importacao(numero, ano));
                    continue;
                }
                RegistrarPublicacao(true);
                return destino;
            }
        }
        finally
        {
            try { File.Delete(temporario); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Registrar(e); }
        }
    }

    /// <summary>O plano salvo nesta execução é o mesmo do plugin (2026-11-29: saiu a migração de perfis "Sol", que não se aplica aos plugins atuais).</summary>
    internal static bool PlanoCompativel(string salvo, string atual)
    {
        try { return JsonNode.Parse(salvo) is JsonArray anterior && JsonNode.Parse(atual) is JsonArray novo && JsonNode.DeepEquals(anterior, novo); }
        catch (JsonException) { return false; }
    }

    // ------------------------------------------------------------------ retomada da sessão do coordenador (B2)

    // A retomada usa a cópia preservada pelo Editor. Cópias anteriores não têm os três comandos.
    internal static bool SuportaLeituraPorSecao(string plugin) =>
        new[]{"etapas.mjs","conferir-grupo.mjs","montar-dados.mjs"}.All(nome =>
            File.Exists(Path.Combine(plugin,"scripts",nome)) &&
            File.ReadAllText(Path.Combine(plugin,"scripts",nome)).Contains("leitura_por_secao_ia",StringComparison.Ordinal));

    internal static string AssinaturaDoPlanoIa(string plugin,bool porSecao=false)
    {
        var refs = Path.Combine(plugin,"references");
        var blocos = new JsonArray();
        foreach (var nome in new[]{"grupos.json","perfil-auditoria.json","ocorrencias-frequentes.json"})
            blocos.Add(JsonNode.Parse(File.ReadAllBytes(Path.Combine(refs,nome)), documentOptions:LeituraSemRepeticao));
        if (porSecao)
        {
            blocos.Add("leitura_por_secao_ia.v3");
            foreach (var nome in new[]{"etapas.mjs","conferir-grupo.mjs","leitura-dirigida.mjs","conferir-lote.mjs","montar-dados.mjs"})
                blocos.Add(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
                    File.ReadAllBytes(Path.Combine(plugin,"scripts",nome)))));
            blocos.Add(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
                File.ReadAllBytes(Path.Combine(refs,"checklist-mestre.md")))));
        }
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(blocos)));
    }

    internal static bool PlanoDeUmModelo(string plugin)
    {
        var refDir = Path.Combine(plugin,"references");
        var caminho = Path.Combine(refDir,"grupos.json");
        if (!File.Exists(caminho)) return false;
        var plano = File.ReadAllText(caminho);
        if (ConducaoDoPlano(plugin,plano).Length == 0 || JsonNode.Parse(plano) is not JsonArray grupos) return false;
        var modelo = LerRegistroParcial(Path.Combine(refDir,"perfil-auditoria.json"))?["modelo"]?.ToString();
        return !string.IsNullOrWhiteSpace(modelo) && grupos.All(g=>g?["modelo"]?.ToString()==modelo);
    }

    internal static string ConducaoDoPlano(string plugin, string plano)
    {
        if (!File.Exists(Path.Combine(plugin, "scripts", "etapas.mjs")) ||
            !File.Exists(Path.Combine(plugin, "scripts", "conferir-grupo.mjs")) ||
            !File.Exists(Path.Combine(plugin, "scripts", "conferir-lote.mjs"))) return "";
        try
        {
            if (JsonNode.Parse(plano) is not JsonArray { Count: 15 } grupos) return "";
            var vistos = new HashSet<int>();
            foreach (var linha in grupos)
                if (linha is not JsonObject g || g["id"] is not JsonValue valor || !valor.TryGetValue<int>(out var n) ||
                    n is < 1 or > 15 || !vistos.Add(n) || g["modelo"]?.ToString() is not ("gpt-6.1-terra" or "gpt-6.2-sol" or "gpt-6.3-astra"))
                    return "";
            // Perfis mistos com Astra mantêm a coordenação anterior. Os três
            // perfis puros agora passam pelo mesmo código da fila do Editor.
            if (grupos.Any(g => g!["modelo"]!.ToString() == "gpt-6.3-astra") &&
                grupos.Any(g => g!["modelo"]!.ToString() != "gpt-6.3-astra")) return "";
        }
        catch (JsonException) { return ""; }
        return """

            Complete o fluxo nesta sessão. Uma conclusão técnica pode ter dúvida. Isso não dispensa conferir a prova, a seção ou o controle.
            Com S = pasta scripts desta cópia, use node S/etapas.mjs depois de iniciar a matriz e entre as frentes. Ao delegar, peça explicitamente ao agente que leia as peças, registre provas na matriz e rode node S/conferir-grupo.mjs N antes de retornar. Envie a ele a pendência exata para corrigir. Confira G2 e a consulta QGIS. Não peça entrega rápida, mínima ou parcial.
            Aguarde o registro de G15 e o encerramento da gráfica antes da montagem final. Nunca monte enquanto o auditor trabalha. Após montar, use node S/conferir-lote.mjs. Delegue TODOS os lotes de até 15 IDs em sequência. Faça o auditor conferir as 28 seções e os oito controles, inclusive os pontos com ressalva. Resolva objeções com o grupo responsável e, se remonta, devolva ao auditor os IDs afetados e o fechamento da versão atual.
            Rode conferir-lote.mjs outra vez antes e depois de gerar. O arquivo existir não basta. Respeite o limite de correções do plugin. Preserve qualquer impedimento real e apresente o resultado disponível, sem inventar ou promover uma prova pendente.
            """;
    }

    internal const string ArquivoSessaoCoordenador = "sessao-coordenador.txt";

    /// <summary>Identificador de sessão aceito para <c>--resume</c> / <c>exec resume</c>: UUID ou nome simples, sem espaço nem aspas.</summary>
    internal static bool SessaoValida(string? id) => id is { Length: >= 8 and <= 80 } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    static string? LerSessaoCoordenador(string arquivo)
    {
        try { return File.Exists(arquivo) && File.ReadAllText(arquivo).Trim() is var id && SessaoValida(id) ? id : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ------------------------------------------------------------------ itens que recebem a Obs. do Editor

    /// <summary>O primeiro item do grupo <paramref name="numero"/>: pelos ids internos que a conferência ou a matriz ligam ao grupo
    /// (<c>report_item_ids</c>, <c>itens</c>, <c>item_ids</c>); sem ligação, o último item incluído (o mais perto das conclusões).</summary>
    internal static ItemRevisao? ItemDoGrupo(Projeto p, int numero, params JsonNode?[] registros)
    {
        var ids = new List<string>();
        void Coletar(JsonNode? no)
        {
            if (no is JsonObject o)
                foreach (var (chave, valor) in o)
                {
                    if (chave is "report_item_ids" or "itens" or "item_ids" && valor is JsonArray lista)
                        ids.AddRange(lista.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).OfType<string>());
                    else Coletar(valor);
                }
            else if (no is JsonArray a) foreach (var x in a) Coletar(x);
        }
        foreach (var registro in registros)
        {
            // O fechamento do plugin liga cada item ao grupo: conferencia.itens[] = {id, grupo, secao}.
            if ((registro as JsonObject)?["itens"] is JsonArray itensDoFechamento)
                ids.AddRange(itensDoFechamento.OfType<JsonObject>()
                    .Where(i => i["grupo"] is JsonValue v && v.TryGetValue<int>(out var n) && n == numero)
                    .Select(i => i["id"]?.ToString()).OfType<string>());
            if ((registro as JsonObject)?["grupos"] is JsonArray grupos)
                foreach (var g in grupos.OfType<JsonObject>().Where(g => g["id"] is JsonValue v && v.TryGetValue<int>(out var n) && n == numero))
                    Coletar(g);
        }
        return ids.Select(id => p.Incluidos.FirstOrDefault(i => i.Outros["id"]?.ToString() == id)).FirstOrDefault(i => i is not null)
            ?? p.Incluidos.LastOrDefault();
    }

    /// <summary>O primeiro item incluído cujo título fala do assunto (sem acentos e sem diferença de caixa); null se nenhum.</summary>
    internal static ItemRevisao? ItemPorAssunto(Projeto p, params string[] termos) => ObsAConferir.ItemPorAssunto(p, termos);

    /// <summary>O perfil do agente gráfico no plugin (<c>references/perfil-grafica.json</c>, contrato C7); null se faltar ou estiver ilegível.</summary>
    internal static PerfilDoPlugin? LerPerfilGrafico(string skill)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllBytes(Path.Combine(skill, "references", "perfil-grafica.json"))) is JsonObject perfil ? PerfilDoPlugin.Ler(perfil) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or InvalidOperationException)
        { return null; }
    }

    static bool GruposChatGptValidos(GrupoChatGpt[] grupos) =>
        grupos.All(g => g is not null && g.Secoes is { Length: > 0 }) &&
        grupos.Select(g => g.Id).Order().SequenceEqual(Enumerable.Range(1, 15)) &&
        grupos.SelectMany(g => g.Secoes).Order().SequenceEqual(Enumerable.Range(1, 28)) &&
        grupos.All(g => !string.IsNullOrWhiteSpace(g.Modelo) && !string.IsNullOrWhiteSpace(g.Esforco));

    sealed record GrupoChatGpt(int Id, int[] Secoes, string Modelo, string Esforco, string? Nome);
}
