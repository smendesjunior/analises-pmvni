using System.Globalization;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

/// <summary>2026-11-29: o perfil escolhido para uma reauditoria (vale só para ela; os Ajustes não mudam): o provedor do coordenador e do auditor
/// (ChatGPT pelo Codex ou Claude pelo Claude Code), o modelo e o nível de inteligência do auditor.</summary>
public sealed record PerfilReauditoria(Provedor Provedor, string Modelo, string Esforco);

/// <summary>2026-11-30: o que a execução refaz: a auditoria final (Reauditar) ou as vistas de implantação e volumetria (Refazer as vistas).</summary>
public enum EtapaRefeita { Auditoria, Vistas }

/// <summary>2026-11-29: refazer só uma etapa (<paramref name="Etapa"/>) de uma execução já gravada. <paramref name="Pasta"/>: a pasta da execução
/// (<c>pasta_de_trabalho</c> do <c>execucao.json</c>). <paramref name="Itens"/> vazio = o relatório inteiro; senão, só esses ids internos
/// (com o grupo de cada um; só na auditoria). <paramref name="RelatorioOriginal"/>: o <c>.rpmvni</c> aberto quando foi pedida. 2026-11-30: o
/// resultado não é publicado como um arquivo novo; o Editor aplica ao relatório aberto (sem desfazer as edições do analista).</summary>
public sealed record PedidoReauditoria(string Pasta, PerfilReauditoria Perfil, IReadOnlyList<string> Itens, string? RelatorioOriginal,
    EtapaRefeita Etapa = EtapaRefeita.Auditoria, string? Vista = null, string? InstrucaoGrafica = null, string? Instrucao = null)
{
    /// <summary>2026-12-03: o <c>inicio</c> da entrada que esta execução criou em <c>reauditorias[]</c> do <c>execucao.json</c>; null enquanto
    /// não criou. O fim da execução só altera essa entrada (nunca a de uma reauditoria anterior).</summary>
    internal string? EntradaNoRegistro { get; set; }
}

public sealed partial class OrquestradorAnalise
{
    internal const string ArquivoAuditoriaFinal = "auditoria-final.json";
    internal const string ArquivoGrafica = "grafica.json";
    /// <summary>A situação com que a reauditoria (ou as vistas refeitas) termina: o pacote está na pasta da execução, para o Editor aplicar.</summary>
    public const string AguardandoAplicacao = "aguardando_aplicacao";
    /// <summary>Lote da auditoria do relatório inteiro (references/auditoria-final.md, "Auditoria em lotes").</summary>
    internal const int ItensPorLote = 15;

    /// <summary>O pedido curto ao coordenador: só a auditoria final (references/auditoria-final.md) pelo auditor, sem refazer os grupos, e a nova
    /// entrega pelo gerador do plugin. Com <paramref name="itens"/>, só esses itens (e o grupo deles), mantendo o registro dos demais.</summary>
    internal static string PedidoDeReauditoria(Provedor provedor, string skillMd, string idExecucao, string? copiaClaude,
        IReadOnlyList<string> itens, IReadOnlyDictionary<string, int> gruposDosItens, string? pendencia = null)
    {
        var claude = provedor == Provedor.Claude;
        var auditor = claude
            ? $"delegando ao auditor com a ferramenta Agent (subagent_type {copiaClaude ?? PerfisDoPlugin.NomeCopiaClaude}:auditor)"
            : "delegando ao auditor com spawn_agent (fork_turns=none), com o modelo e o esforço de references/perfil-auditoria.json desta cópia";
        string Item(string id) => gruposDosItens.TryGetValue(id, out var g) ? $"{id} (grupo {g:00})" : id;
        // 2026-11-30: a regra do lote está no kit (auditoria-final.md, "Auditoria em lotes"); o pedido só diz o lote.
        var alcance = itens.Count == 0
            ? $"Audite todos os itens de dados.json em lotes de até {ItensPorLote} itens, um lote por vez, até todos terem auditado true, com as 28 seções e os oito controles da seção 28."
            : $"O lote desta reauditoria são os itens {string.Join(", ", itens.Select(Item))} (e o que deles depende no grupo de cada um).";
        var texto = $"""
            Reauditoria da execução {idExecucao} do plugin {NomeDoPlugin(provedor)} ("{skillMd}") nesta pasta. Não refaça a análise dos grupos: os registros já gravados (matriz-evidencias.json, grupo-NN.json, itens-grupo-NN.json, dados.json) continuam valendo.
            Rode apenas a auditoria final conforme references/auditoria-final.md (seção "Auditoria em lotes"), {auditor}.
            {alcance}
            Use id_execucao="{idExecucao}". Atualize {ArquivoAuditoriaFinal} e conferencia.json e gere entrega-plugin.rpmvni no diretório de trabalho com o gerador do plugin.
            A entrega é sempre o relatório final: o que não puder ser confirmado vai para o campo conferir do item afetado, sem interromper a reauditoria.
            """;
        return pendencia is null ? texto : texto + "\nCorrija: " + pendencia;
    }

    /// <summary>2026-11-30: o pedido da reauditoria de itens quando a própria sessão é o auditor (prática e econômica): lê só o registro de cada
    /// item e, se ele for decisivo, o recorte já registrado; grava o lote em auditoria-final.json e gera a entrega.</summary>
    internal static string PedidoDoAuditorDireto(Provedor provedor, string skillMd, string plugin, string idExecucao,
        IReadOnlyList<string> itens, IReadOnlyDictionary<string, int> gruposDosItens, string? pendencia = null)
    {
        string Item(string id) => gruposDosItens.TryGetValue(id, out var g) ? $"{id} (grupo {g:00})" : id;
        var scripts = Path.Combine(plugin, "scripts");
        var texto = $"""
            Reauditoria da execução {idExecucao} do plugin {NomeDoPlugin(provedor)} ("{skillMd}") nesta pasta. Você é o próprio auditor final (não delegue). Reaudite só: {string.Join(", ", itens.Select(Item))}.
            Siga references/auditoria-final.md, seção "Auditoria em lotes": confira cada item pelo próprio registro (node "{Path.Combine(scripts, "matriz.mjs")}" --resumo --id <ID> e o item em itens-grupo-NN.json); reabra o original pelo recorte registrado no achado só se o item for decisivo; recalcule com conferir-calculos.mjs quando houver conta.
            Não leia outros grupos, a matriz inteira, o SKILL.md nem outras referências, e não imprima arquivos inteiros. Não refaça a análise.
            Grave os itens do lote em {ArquivoAuditoriaFinal} (id, auditado, evidencia; id_execucao="{idExecucao}") sem apagar os demais; o que não puder ser confirmado vai para o campo conferir do item.
            Depois rode node "{Path.Combine(scripts, "gerar-rpmvni.mjs")}" dados.json conferencia.json entrega-plugin.rpmvni e corrija na mesma sessão o que ele apontar. Termine com uma linha de resumo.
            """;
        return pendencia is null ? texto : texto + "\nCorrija: " + pendencia;
    }

    /// <summary>2026-11-30 (Refazer as vistas): só o agente gráfico (references/composicao-grafica.md, perfil de references/perfil-grafica.json desta
    /// cópia) e a nova entrega pelo gerador do plugin; nem os grupos nem a auditoria são refeitos.</summary>
    internal static string PedidoDasVistas(Provedor provedor, string skillMd, string idExecucao, string? copiaClaude, string? pendencia = null)
    {
        var grafico = provedor == Provedor.Claude
            ? $"delegando ao agente gráfico com a ferramenta Agent (subagent_type {copiaClaude ?? PerfisDoPlugin.NomeCopiaClaude}:grafico)"
            : "delegando ao agente gráfico com spawn_agent (fork_turns=none), com o modelo e o esforço de references/perfil-grafica.json desta cópia";
        // 2026-12-03: o gerador pelo caminho completo (a sessão roda na pasta da execução, onde não há a pasta scripts).
        var gerador = Path.Combine(Path.GetDirectoryName(skillMd) ?? "", "scripts", "gerar-rpmvni.mjs");
        var texto = $"""
            Vistas refeitas na execução {idExecucao} do plugin {NomeDoPlugin(provedor)} ("{skillMd}") nesta pasta. Não refaça a análise dos grupos nem a auditoria final: os registros já gravados continuam valendo.
            Refaça apenas as vistas de implantação e volumetria do Diagrama dos índices conforme references/composicao-grafica.md, {grafico}.
            O agente gráfico grava {ArquivoGrafica}; registre a sessão dele com node "{gerador}" --anotar-sessao {ArquivoGrafica} <sessão>.
            Use id_execucao="{idExecucao}" e gere entrega-plugin.rpmvni no diretório de trabalho com o gerador do plugin; corrija na mesma sessão o que a conferência de publicação do gerador apontar.
            A entrega é sempre o relatório final: a vista que não passar na conferência sai com o motivo no campo conferir do item dos índices, sem interromper.
            """;
        return pendencia is null ? texto : texto + "\nCorrija: " + pendencia;
    }

    /// <summary>2026-12-02 (Reauditar com instrução): o pedido livre do analista, acrescentado ao pedido da reauditoria do relatório inteiro. Ele
    /// prevalece sobre o "não refaça a análise" só no que pedir; o que mudar por causa dele fica dito no conferir de cada item.</summary>
    internal static string PedidoDaInstrucao(string instrucao) => $"""

        Pedido do analista para esta reauditoria (siga-o; ele prevalece sobre a regra de não refazer a análise, só no que pedir):
        "{instrucao.Trim()}"
        Interprete o pedido e aplique-o ao relatório inteiro: refaça o que ele exigir (contas, valores, enquadramento, limites, situação e textos) nos itens de dados.json e nas tabelas do relatório (índices urbanísticos, iluminação e ventilação e as chamadas do diagrama), com base nos documentos do processo e na legislação do kit.
        Mantenha os ids dos itens e a ordem e a quantidade das linhas das tabelas. No campo conferir de cada item mudado por causa do pedido, diga em uma frase que a mudança veio do pedido do analista.
        Se o pedido não puder ser cumprido (falta de dado, contradição com a lei ou com os documentos), não invente: explique no conferir do item afetado.
        Depois audite o relatório inteiro e gere a entrega.
        """;

    /// <summary>Os grupos dos itens pelo fechamento (<c>conferencia.itens[] = {id, grupo}</c>); item sem grupo registrado fica de fora.</summary>
    internal static IReadOnlyDictionary<string, int> GruposDosItens(string pasta, IEnumerable<string> ids)
    {
        var mapa = new Dictionary<string, int>(StringComparer.Ordinal);
        if (LerRegistroParcial(Path.Combine(pasta, "conferencia.json"))?["itens"] is not JsonArray itens) return mapa;
        var procurados = ids.ToHashSet(StringComparer.Ordinal);
        foreach (var item in itens.OfType<JsonObject>())
            if (item["id"]?.ToString() is { } id && procurados.Contains(id) && item["grupo"] is JsonValue v && v.TryGetValue<int>(out var grupo))
                mapa[id] = grupo;
        return mapa;
    }

    /// <summary>Por que a pasta não serve para reauditar (null = serve): precisa do ID da execução e dos dados dos itens.</summary>
    public static string? MotivoSemReauditoria(string? pasta)
    {
        if (string.IsNullOrWhiteSpace(pasta) || !Directory.Exists(pasta)) return "A pasta desta análise não existe mais neste computador.";
        if (!File.Exists(Path.Combine(pasta, "id-execucao.txt")) || !File.Exists(Path.Combine(pasta, "dados.json")))
            return "A pasta desta análise não tem os registros necessários para refazer a auditoria.";
        return null;
    }

    /// <summary>A cópia do plugin que a reauditoria usa: a da execução, quando o provedor é o original; senão uma cópia própria do plugin
    /// instalado do outro provedor (a da análise fica intacta). O perfil escolhido vai só para essa cópia.</summary>
    static string PrepararPluginDaReauditoria(PedidoExecucao pe, string pasta, Action<string> aviso)
    {
        var r = pe.Reauditoria!;
        var instalado = pe.Pecas.SkillDoPlugin(pe.Provedor) ?? throw new InvalidOperationException(SemPluginAtual(NomeDoPlugin(pe.Provedor), "atual"));
        var original = ProvedorDoRegistro(pe.Registro.Pasta);
        // 2026-11-30: a cópia da análise só serve se tem as regras e o gerador do plugin instalado (a "Auditoria em lotes" e a conferência de
        // publicação do kit 1.1.12/1.0.9); desatualizada, fica intacta e a reauditoria usa uma cópia nova, refeita quando o kit muda.
        var daAnalise = Path.Combine(pasta, PerfisDoPlugin.PastaDaCopia);
        var nome = original == pe.Provedor && (!Directory.Exists(daAnalise) || CopiaAtual(SkillDaCopia(daAnalise, pe.Provedor), instalado))
            ? PerfisDoPlugin.PastaDaCopia : PerfisDoPlugin.PastaDaCopiaDaReauditoria(pe.Provedor);
        var propria = Path.Combine(pasta, PerfisDoPlugin.PastaDaCopiaDaReauditoria(pe.Provedor));
        if (nome != PerfisDoPlugin.PastaDaCopia && Directory.Exists(propria) && !CopiaAtual(SkillDaCopia(propria, pe.Provedor), instalado))
            Directory.Delete(propria, recursive: true);
        var skill = PerfisDoPlugin.PrepararExecucao(instalado, pasta, pe.RaizDados, retomadaAntiga: false, pe.Provedor, aviso,
            pe.Provedor == Provedor.ChatGpt ? ModelosInstalados.DaRota(pe.Pecas.Codex, pe.Pecas.CodexHome, RotaCodex.Resolver(ModoAcesso.Conta, pe.RotaCodex, pe.Pecas.CodexHome).Rota) : null, nome);
        var perfil = new PerfilDoPlugin(r.Perfil.Modelo, r.Perfil.Esforco);
        if (r.Etapa == EtapaRefeita.Vistas) PerfisDoPlugin.DefinirGrafica(skill, pe.Provedor, perfil);
        else PerfisDoPlugin.DefinirAuditoria(skill, pe.Provedor, perfil);
        return skill;
    }

    static string SkillDaCopia(string copia, Provedor provedor) =>
        provedor == Provedor.Claude ? Path.Combine(copia, "skills", NomeAnaliseClaude) : copia;

    /// <summary>A cópia tem as mesmas regras de auditoria e de vistas e o mesmo gerador do plugin instalado (na cópia Claude, os nomes dos
    /// subagentes trocados pela cópia não contam como diferença).</summary>
    internal static bool CopiaAtual(string skillDaCopia, string skillInstalado)
    {
        foreach (var relativo in new[] { Path.Combine("references", "auditoria-final.md"), Path.Combine("references", "composicao-grafica.md"),
                     Path.Combine("scripts", "gerar-rpmvni.mjs") })
        {
            var instalado = Path.Combine(skillInstalado, relativo);
            var copia = Path.Combine(skillDaCopia, relativo);
            if (!File.Exists(instalado)) continue;
            if (!File.Exists(copia)) return false;
            string Normal(string arquivo) => File.ReadAllText(arquivo).Replace(PerfisDoPlugin.NomeCopiaClaude + ":", NomeAnaliseClaude + ":", StringComparison.Ordinal);
            if (Normal(copia) != Normal(instalado)) return false;
        }
        return true;
    }

    async Task<FimAnalise> ExecutarReauditoriaAsync(PedidoExecucao pe, IProgress<ProgressoAnalise> progresso, CancellationToken ct,
        string pasta, DiarioAnaliseChatGpt diario)
    {
        var r = pe.Reauditoria!;
        if (MotivoSemReauditoria(pasta) is { } motivo) return Falha(motivo);
        var claude = pe.Provedor == Provedor.Claude;
        var servico = claude ? "Claude Code" : "Codex";
        var conexao = claude ? new RotaResolvida("claude", servico, null) : RotaCodex.Resolver(ModoAcesso.Conta, pe.RotaCodex, pe.Pecas.CodexHome);
        if (conexao.Rota is not { } rota) throw new InvalidOperationException(conexao.Recusa);
        var executavel = (claude ? pe.Pecas.Claude : pe.Pecas.Codex)!;
        void Informar(string etapa, string texto, PerfilRodadaChatGpt? rodada = null)
        {
            diario.Registrar("etapa", texto, etapa);
            Anunciar(progresso, new(null, SituacaoDoControlador("EM_ANDAMENTO", texto, etapa) with { RodadaChatGpt = rodada }));
        }
        void Ambiente(IDictionary<string, string?> env)
        {
            if (AmbienteExtra is not null)
                foreach (var (chave, valor) in AmbienteExtra) env[chave] = valor;
            if (claude) LimparAmbienteClaude(env);
            else LimparAmbienteChatGpt(env, pe.Pecas.CodexHome);
            AmbienteFilho.AplicarKit(env, pe.PastaKitSessao ?? pe.PastaKit);
        }

        string plugin;
        try { plugin = PrepararPluginDaReauditoria(pe, pasta, aviso => diario.Registrar("recuperacao", "Cópia do plugin preparada para a reauditoria", aviso)); }
        catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException)
        { return Falha("Não foi possível preparar o perfil da reauditoria. " + e.Message); }
        var idExecucao = File.ReadAllText(Path.Combine(pasta, "id-execucao.txt")).Trim().Trim('"');
        var skillMd = Path.Combine(plugin, "SKILL.md");
        var gruposDosItens = GruposDosItens(pasta, r.Itens);
        var entrega = Path.Combine(pasta, "entrega-plugin.rpmvni");
        var pacote = Path.Combine(pasta, NomePacoteChatGpt);
        var resposta = Path.Combine(pasta, "ultima-mensagem.md");
        var vistas = r.Etapa == EtapaRefeita.Vistas;
        // O registro que a etapa refeita precisa regravar: auditoria-final.json (auditor) ou grafica.json (agente gráfico).
        var registroDaEtapa = vistas ? ArquivoGrafica : ArquivoAuditoriaFinal;
        var auditoria = Path.Combine(pasta, registroDaEtapa);
        var inicio = DateTime.UtcNow;
        bool AuditoriaRefeita() => File.Exists(auditoria) && File.GetLastWriteTimeUtc(auditoria) >= inicio;
        var nomeEtapa = vistas ? "As vistas" : "A reauditoria";

        // 2026-11-30: itens pedidos = a sessão é o próprio auditor (sem coordenador nem subagente), no perfil escolhido.
        // 2026-12-02: com instrução do analista, o coordenador conduz (o pedido pode exigir refazer contas e tabelas, não só conferir).
        var direto = !vistas && r.Itens.Count > 0 && string.IsNullOrWhiteSpace(r.Instrucao);
        var args = ArgumentosDoCoordenador(claude, plugin, rota, pe.Pecas, resposta,
            auditorDireto: direto ? new PerfilDoPlugin(r.Perfil.Modelo, r.Perfil.Esforco) : null);
        var comInstrucao = !vistas && !string.IsNullOrWhiteSpace(r.Instrucao);
        var alcance = vistas ? "Vistas de implantação e volumetria refeitas"
            : (comInstrucao ? "Reauditoria com instrução " : "Reauditoria ") + (r.Itens.Count == 0 ? "do relatório inteiro" : r.Itens.Count == 1 ? "de 1 item" : $"de {r.Itens.Count} itens");
        var marca = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        pe.Registro.Atualizar(o =>
        {
            if (o["reauditorias"] is not JsonArray lista) o["reauditorias"] = lista = new JsonArray();
            lista.Add(new JsonObject
            {
                ["inicio"] = marca,
                ["etapa"] = vistas ? "vistas" : "auditoria",
                ["provedor"] = Provedores.Sufixo(pe.Provedor),
                ["modelo"] = r.Perfil.Modelo,
                ["esforco"] = r.Perfil.Esforco,
                ["itens"] = new JsonArray(r.Itens.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()),
                ["relatorio_original"] = r.RelatorioOriginal,
                ["instrucao"] = comInstrucao ? r.Instrucao!.Trim() : null,
                ["situacao"] = "em_andamento",
                ["linha_de_comando"] = new JsonArray(new[] { executavel }.Concat(args).Select(a => (JsonNode?)JsonValue.Create(a)).ToArray()),
            });
        });
        r.EntradaNoRegistro = marca;

        await AguardarContaAsync(claude, executavel, pe.Pecas, pasta, Ambiente, rota, diario, ct, Informar, conexao).ConfigureAwait(false);
        Informar("auditar_relatorio", $"{alcance} no {servico} ({r.Perfil.Modelo}, {r.Perfil.Esforco}).");
        using var acompanhamento = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var leitorSessoes = Path.Combine(plugin, "scripts", "sessoes.mjs");
        Task MedirSessoes(CancellationToken token) => diario.MedirSessoesAsync(pe.Pecas.Node!, leitorSessoes, pasta, Ambiente, token);
        var observar = diario.AcompanharAsync(executavel, pasta, Ambiente, acompanhamento.Token, rota, MedirSessoes, medirCotaCodex: !claude);
        string? pendencia = null;
        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                File.Delete(resposta);
                if (File.Exists(entrega)) File.Move(entrega, entrega + ".anterior", overwrite: true);
                var copiaClaude = claude ? PerfisDoPlugin.NomeDaCopiaClaude(plugin) : null;
                var pedido = vistas ? PedidoDasVistas(pe.Provedor, skillMd, idExecucao, copiaClaude, pendencia)
                    : direto ? PedidoDoAuditorDireto(pe.Provedor, skillMd, plugin, idExecucao, r.Itens, gruposDosItens, pendencia)
                    : PedidoDeReauditoria(pe.Provedor, skillMd, idExecucao, copiaClaude, r.Itens, gruposDosItens, pendencia);
                if (comInstrucao) pedido += PedidoDaInstrucao(r.Instrucao!);
                if (vistas && r.Vista == VistasDoDiagrama.Volumetria)
                    pedido += "\nRemodele somente a volumetria. Abra a planta baixa, a cobertura, os cortes e as fachadas nas pranchas originais do projeto. Reconstrua livremente o contorno, os níveis, a cobertura e os volumes técnicos com base nessas vistas. Registre a prancha e as evidências usadas. Se faltarem fontes, informe a limitação; não entregue uma casa genérica. Pedido do analista: " + r.InstrucaoGrafica;
                // 2026-11-30: cada tentativa começa sem pendência; a que vale é a desta volta (antes a velha voltava no pedido seguinte).
                pendencia = null;
                string? sessaoDaIa = null;
                diario.Registrar("pedido", $"{nomeEtapa}: pedido enviado ao {servico}", pedido);
                diario.IniciarTentativa();
                int codigo;
                using (var sessao = ExecucaoProcesso.Iniciar(executavel, args, pasta, pedido, Ambiente,
                    linha => { sessaoDaIa ??= SessaoDaLinha(linha); diario.Linha(linha, false); }, linha => diario.Linha(linha, true), TarefaCodex, limiteLinha: int.MaxValue,
                    aoInterromperLeitura: () => diario.Registrar("aviso", $"Registro parcial de saída do {servico}",
                        "A leitura de um canal não terminou ou houve uma falha ao registrar sua saída.")))
                using (ct.Register(sessao.Cancelar))
                    codigo = await sessao.Fim.ConfigureAwait(false);
                diario.Registrar(servico, $"{servico} encerrou com código {codigo}.");
                ct.ThrowIfCancellationRequested();
                // Modo direto: a sessão do auditor é esta; o Editor a registra (o gerador confere o perfil efetivo) e remonta a entrega.
                if (!File.Exists(entrega) && direto && sessaoDaIa is not null && AuditoriaRefeita())
                {
                    var gerador = Path.Combine(plugin, "scripts", "gerar-rpmvni.mjs");
                    var anotada = await ExecucaoProcesso.RodarAsync(pe.Pecas.Node!, [gerador, "--anotar-sessao", ArquivoAuditoriaFinal, sessaoDaIa],
                        pasta, Ambiente, TimeSpan.FromMinutes(1), ct).ConfigureAwait(false);
                    if (anotada.Codigo != 0) diario.Registrar("aviso", "Sessão do auditor não registrada", anotada.Saida);
                    else
                    {
                        var montada = await ExecucaoProcesso.RodarAsync(pe.Pecas.Node!, [gerador, "dados.json", "conferencia.json", "entrega-plugin.rpmvni"],
                            pasta, Ambiente, TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
                        if (montada.Codigo != 0) pendencia = "Corrija a montagem: " + montada.Saida[..Math.Min(montada.Saida.Length, 1600)];
                    }
                }
                // Sem entrega, mas com a auditoria refeita e a revisão integral fechada: o gerador do plugin remonta aqui.
                if (!File.Exists(entrega) && (AuditoriaRefeita() || File.GetLastWriteTimeUtc(Path.Combine(pasta, "dados.json")) >= inicio))
                {
                    var (_, saida) = await RemontarAuditadoChatGptAsync(pe, pasta, plugin, idExecucao, Ambiente, diario, ct).ConfigureAwait(false);
                    if (saida is not null) pendencia = "Corrija a montagem: " + saida;
                }
                if (File.Exists(entrega))
                {
                    var aviso = AuditoriaRefeita() ? null : $"O registro {registroDaEtapa} não foi atualizado nesta etapa. Confira o resultado.";
                        try
                        {
                            Informar("salvar_relatorio", "Conferindo o relatório refeito.");
                            ValidarEntregaChatGpt(pe, pasta, plugin, claude, idExecucao, diario, ct, aviso);
                            break;
                        }
                        catch (Exception erro) when (erro is InvalidDataException or PacoteInvalidoException)
                        {
                            pendencia = erro.Message;
                            diario.Registrar("aviso", "Corrigindo pendência da entrega", erro.Message);
                        }
                }
                if (diario.CotaConfirmada)
                    return new("cota_esgotada", null, null, "O serviço confirmou o esgotamento da cota. A reauditoria pode ser pedida de novo depois.", codigo);
                if (File.Exists(resposta) && new FileInfo(resposta).Length > 0 && !File.Exists(entrega))
                {
                    var mensagem = File.ReadAllText(resposta).Trim();
                    diario.Registrar("diagnostico", "Retorno da reauditoria", mensagem);
                    pendencia ??= mensagem[..Math.Min(mensagem.Length, 1600)];
                }
                pendencia ??= vistas ? "Conclua as vistas e gere entrega-plugin.rpmvni." : "Conclua a auditoria final e gere entrega-plugin.rpmvni.";
                if (direto)
                {
                    diario.Registrar("diagnostico", "Reauditoria pontual encerrada após uma sessão", pendencia);
                    return Falha(pendencia);
                }
                return new("interrompida", null, null, pendencia, codigo);
            }
        }
        finally
        {
            acompanhamento.Cancel();
            await observar.ConfigureAwait(false);
            diario.Arquivos(pasta);
            await MedirSessoes(CancellationToken.None).ConfigureAwait(false);
        }

        ct.ThrowIfCancellationRequested();
        // 2026-11-30: nada é publicado na etapa: o Editor aplica o resultado ao relatório aberto, sem desfazer as edições do analista.
        Informar("salvar_relatorio", "Aplicando o resultado ao relatório aberto.");
        pe.Registro.Atualizar(o =>
        {
            if (EntradaDaReauditoria(o, r) is { } ultima)
            {
                ultima["fim"] = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                ultima["pacote"] = pacote;
            }
        });
        var (_, capa, avisoCapa) = ValidarPacoteChatGpt(pe.Processo, pacote, paraRevisao: true);
        if (CapaDeOutroProcesso(pe.Processo, capa)) return new("aguardando_abertura", pacote, null, avisoCapa, 0);
        return new(AguardandoAplicacao, pacote, null, null, 0);
    }

    static readonly System.Text.RegularExpressions.Regex IdDaSessao =
        new(@"""(?:thread_id|session_id)""\s*:\s*""(?<id>[0-9a-fA-F-]{20,})""", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>O id da sessão na saída do Codex (<c>thread.started</c>) ou do Claude Code (<c>system/init</c>); null nas outras linhas.</summary>
    internal static string? SessaoDaLinha(string linha) =>
        linha.Contains("thread_id", StringComparison.Ordinal) || linha.Contains("session_id", StringComparison.Ordinal)
            ? IdDaSessao.Match(linha) is { Success: true } m ? m.Groups["id"].Value : null : null;
}
