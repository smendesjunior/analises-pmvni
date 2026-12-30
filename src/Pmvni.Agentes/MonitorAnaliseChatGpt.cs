using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

internal sealed record PerfilRodadaChatGpt(int Numero, string Modelo, string Esforco)
{
    /// <summary>"Coordenador" ou "Grupos" quando lido ao vivo do Codex; null no plano.</summary>
    public string? Papel { get; init; }
    public string Texto => (Papel is null ? "" : Papel + " · ") + Modelo +
        (DetalhesDasEtapas.NomeDoEsforco(Esforco) is { } nivel ? " · esforço " + nivel : "");
}

internal sealed record GrupoDoMonitorChatGpt(int Id, string Nome, int[] Secoes);
internal sealed record PassoDoPlanoChatGpt(int Secao, string Estado, string? Resultado = null);
internal sealed record RodadaDoMonitorChatGpt(PerfilRodadaChatGpt Perfil, IReadOnlyList<GrupoDoMonitorChatGpt> Grupos, bool Confirmada)
{
    public int Verificacoes => Grupos.Sum(g => g.Secoes.Length);
    public bool PerfilConfirmado { get; init; }
    public IReadOnlyList<PassoDoPlanoChatGpt> Plano { get; init; } = [];
    public int Realizadas => Confirmada ? Verificacoes : Plano.Count(p => p.Estado == "concluida");
    public int NaoVerificaveis => Plano.Count(p => p.Resultado == "NÃO VERIFICÁVEL");
    public int NaoAplicaveis => Plano.Count(p => p.Resultado == "NÃO APLICÁVEL");
    public bool Reaberta { get; init; }
    public bool Ambigua { get; init; }
    public int Vinculadas { get; init; }
    public int Registradas { get; init; }
    public double Percentual => 100d * Realizadas / Verificacoes;
}

internal sealed record MonitorAnaliseChatGpt(IReadOnlyList<RodadaDoMonitorChatGpt> Rodadas, string? Qgis, int? Candidatos)
{
    public static MonitorAnaliseChatGpt Aguardando { get; } = new([], null, null);
    internal RoteiroCodex? Roteiro { get; init; }
    public PerfilRodadaChatGpt? PerfilAtivo { get; init; }
    public ProgressoAuditoria Auditoria { get; init; } = new(0, 0, false);
    public CoberturaDaRevisao Revisao { get; init; } = new();
    internal string? IdDaExecucao { get; init; }
    internal string? PendenciaDoEditor { get; init; }
    internal bool RevalidandoVersao { get; private init; }

    // Só a fase do trabalho é preservada. A versão alterada continua sem visto, sem
    // itens confirmados e sem cobertura até a nova prova do próprio auditor.
    internal MonitorAnaliseChatGpt ComLeituraAnterior(MonitorAnaliseChatGpt? anterior)
    {
        bool revalidando = Revisao.VersaoDivergente && !Reauditoria && GruposConcluidos == 15 &&
            anterior is { Reauditoria: false } && !string.IsNullOrWhiteSpace(IdDaExecucao) &&
            anterior.IdDaExecucao == IdDaExecucao && Auditoria.Total > 0 && anterior.Auditoria.Total == Auditoria.Total &&
            (anterior.RevalidandoVersao || anterior.CoberturaConfirmada && anterior.Auditoria.Concluida);
        // Em uma disputa de leitura, mantenha apenas uma amostra para exibição.
        // Um segundo erro, uma alteração da matriz ou uma invalidação perde o reaproveitamento.
        var coleta=Coleta;
        if (Coleta.EmAtualizacao && anterior is { Reauditoria: false, Coleta.EmAtualizacao: false, Coleta.Total: >0 } &&
            !Reauditoria && !string.IsNullOrWhiteSpace(IdDaExecucao) && IdDaExecucao==anterior.IdDaExecucao &&
            Rodadas.Count==15 && Rodadas.Count==anterior.Rodadas.Count &&
            Rodadas.Zip(anterior.Rodadas).All(p=>!p.First.Reaberta && !p.First.Ambigua &&
                p.First.Perfil==p.Second.Perfil && p.First.Confirmada==p.Second.Confirmada &&
                p.First.Plano.SequenceEqual(p.Second.Plano)))
            coleta=anterior.Coleta with {EmAtualizacao=true};
        return revalidando == RevalidandoVersao && Coleta==coleta ? this :
            this with { RevalidandoVersao = revalidando, Coleta=coleta };
    }
    public SituacoesDosItens? Resultados { get; init; }
    public int Evidencias { get; init; }
    public int Vinculadas { get; init; }
    public int NaoVerificaveis => Rodadas.Sum(r => r.NaoVerificaveis);
    internal ColetaDoMonitor Coleta { get; init; }
    public int NaoAplicaveis => Rodadas.Sum(r => r.NaoAplicaveis);
    public bool Reauditoria { get; init; }
    public bool ReauditoriaIntegral { get; init; }
    public bool SomenteItens => Reauditoria && !ReauditoriaIntegral;
    public bool CoberturaConfirmada => SomenteItens ? Auditoria.Concluida :
        PendenciaDoEditor is null && Revisao.Integral && (ReauditoriaIntegral || GruposConcluidos == 15 && VerificacoesConcluidas == 28);
    public int SecoesDaAuditoria => ReauditoriaIntegral ? 28 : TotalVerificacoes;
    public int TotalVerificacoes => Rodadas.Sum(r => r.Verificacoes);
    public int RodadasConcluidas => Rodadas.Count(r => r.Confirmada);
    public int GruposConcluidos => Rodadas.Where(r => r.Confirmada).Sum(r => r.Grupos.Count);
    public int VerificacoesConcluidas => Rodadas.Where(r => r.Confirmada).Sum(r => r.Verificacoes);
    public int VerificacoesInformadas => Rodadas.Sum(r => r.Realizadas);
    public double? Percentual => Rodadas.Count > 0
        ? 100d * (VerificacoesInformadas + RodadasConcluidas) / (TotalVerificacoes + Rodadas.Count) : null;
    public double FracaoDaAuditoria => SomenteItens ? Auditoria.Fracao :
        (Auditoria.Feitos + Revisao.Secoes + Revisao.Controles + (Revisao.Integral ? 1 : 0)) /
        (Auditoria.Total + SecoesDaAuditoria + 8d + 1);

    // A entrega requer o recibo do Editor. Outros planos mantêm os pesos por etapa.
    public double? PercentualDoFluxo(bool preparou, bool entregou, Provedor? provedor = null)
    {
        if (entregou) return 100;
        if (provedor == Provedor.ChatGpt && Roteiro?.Percentual(this, preparou) is { } plano) return plano;
        if (!Reauditoria && TotalVerificacoes == 0) return null;
        if (Reauditoria) return 100d * ((preparou ? 1 : 0) + FracaoDaAuditoria) / 3;
        if (CalibracaoProgresso.Aplica(this, provedor)) return CalibracaoProgresso.Percentual(this, preparou);
        var feitos = (preparou ? 1 : 0) + VerificacoesInformadas + RodadasConcluidas;
        var revisao = RodadasConcluidas == Rodadas.Count ? Rodadas.Count * FracaoDaAuditoria : 0;
        return 100d * (feitos + revisao) / (TotalVerificacoes + 2 * Rodadas.Count + 2);
    }

    public string? EtapaAtual(string? anunciada) =>
        anunciada is "auditar_relatorio" or "salvar_relatorio" && Rodadas.Any(r => r.Reaberta) ? "analisar_grupos" :
        anunciada == "analisar_grupos" && Rodadas.Count == 15 && Rodadas.All(r => r.Confirmada)
            ? "auditar_relatorio" : anunciada;
}

internal sealed record CoberturaDaRevisao(int Secoes = 0, int Controles = 0, bool Integral = false, bool VersaoDivergente = false);

internal sealed record SituacoesDosItens(int Atende, int NaoAtende, int Comprovar, int Divergencias, int Decisao, int Total)
{
    public int Outros => Total - Atende - NaoAtende - Comprovar - Divergencias - Decisao;
}

internal sealed record ProgressoAuditoria(int Feitos, int Total, bool Concluida)
{
    // A devolução registra trabalho da IA, sem alterar a cobertura nem o aceite.
    internal int Devolvidos { get; init; }
    internal int Examinados => Math.Min(Total,Feitos+Devolvidos);
    internal string Atividade => Devolvidos>0 && Total>0 ?
        $"{Examinados}/{Total} examinados ({100d*Examinados/Total:0.##}%) · {Devolvidos} com ressalva" :
        Total>0 ? "Com prova da conferência" : "Aguardando a lista de itens";

    // Os itens e o fechamento da auditoria são eventos diferentes.
    internal double Fracao => Concluida ? 1 : Total > 0 ? (double)Feitos / (Total + 1) : 0;
    internal string Texto => Concluida ? $"Conferência dos itens concluída · {Feitos} de {Total}"
        : Total > 0 ? $"{Feitos} de {Total} itens conferidos" + (Feitos == Total ? " · aguardando fechamento" : "")
        : "Aguardando a relação de itens do relatório.";
}

public sealed partial class OrquestradorAnalise
{
    const string InicioAvisoCobertura = "Conferência pendente na entrega original.";
    const string SemVinculosNaMatriz = "Nenhuma evidência da matriz foi vinculada aos grupos.";
    // O recebimento do arquivo não comprova a cobertura. O aviso acompanha o pacote também em uma
    // abertura futura, depois que a pasta de execução e os marcadores de progresso já não estiverem disponíveis.
    internal static string? AvisoDeCobertura(MonitorAnaliseChatGpt? monitor)
    {
        if (monitor is null || monitor.Reauditoria || monitor.Rodadas.Count == 0) return null;
        bool semVinculo = monitor.Vinculadas == 0;
        if (monitor.CoberturaConfirmada && monitor.Auditoria.Concluida && !semVinculo) return null;
        var partes = new List<string>();
        if (monitor.GruposConcluidos != 15 || monitor.VerificacoesConcluidas != 28)
            partes.Add($"{monitor.GruposConcluidos}/15 grupos e {monitor.VerificacoesConcluidas}/28 seções confirmados.");
        if (semVinculo && monitor.PendenciaDoEditor != SemVinculosNaMatriz) partes.Add(SemVinculosNaMatriz);
        if (monitor.PendenciaDoEditor is { } pendencia) partes.Add(pendencia);
        var a = monitor.Auditoria;
        var r = monitor.Revisao;
        if (!r.Integral || !a.Concluida)
        {
            partes.Add(a.Total > 0 ? $"{a.Feitos}/{a.Total} itens auditados." : "A relação de itens auditados está pendente.");
            if (r.Secoes < 28 || r.Controles < 8)
                partes.Add($"Revisão de {r.Secoes}/28 seções e {r.Controles}/8 controles.");
            if (r.VersaoDivergente) partes.Add("A versão atual difere da auditada.");
            else if (monitor.PendenciaDoEditor is null && r.Secoes == 28 && r.Controles == 8 && a.Feitos == a.Total)
                partes.Add("O fechamento da auditoria ficou pendente.");
        }
        return InicioAvisoCobertura + " " + string.Join(" ", partes);
    }

    static bool RegistroDaExecucao(JsonObject? item, string? idAtual) => item is not null &&
        (idAtual is null || item["id_execucao"]?.ToString() == idAtual) &&
        !(item["auditoria"]?.ToString().Contains("sujeita a reconferência", StringComparison.OrdinalIgnoreCase) ?? false);

    // O monitor e a retomada usam o mesmo registro. Uma cópia antiga não confirma um grupo parcial
    // e duas versões do mesmo grupo nesta execução não permitem decidir qual está valendo.
    static Dictionary<string, JsonObject> GruposUnicosDaExecucao(JsonArray? grupos, string? idAtual) =>
        (grupos ?? []).OfType<JsonObject>().Where(g => RegistroDaExecucao(g, idAtual))
            .GroupBy(g => g["id"]?.ToString()).Where(g => g.Key is not null && g.Count() == 1)
            .ToDictionary(g => g.Key!, g => g.Single());

    internal static MonitorAnaliseChatGpt LerMonitorChatGpt(string pasta, IReadOnlyList<string>? reauditar = null,
        DateTime? desdeUtc = null, string? pastaRegistro = null) =>
        LerMonitorDaPasta(pasta, reauditar, desdeUtc, apenasCobertura: false, pastaRegistro);

    internal static bool CoberturaDaFilaComparavel(string pasta, string id)
    {
        var monitor = LerMonitorDaPasta(pasta, null, null, apenasCobertura: true);
        return monitor.IdDaExecucao == id && monitor.CoberturaConfirmada && monitor.Vinculadas > 0;
    }

    static MonitorAnaliseChatGpt LerMonitorDaPasta(string pasta, IReadOnlyList<string>? reauditar, DateTime? desdeUtc, bool apenasCobertura,
        string? pastaRegistro = null)
    {
        try
        {
            var marca = Path.Combine(pasta, "id-execucao.txt");
            var idAtual = File.Exists(marca) ? LerJsonChatGpt(marca).Trim() : null;
            if (reauditar is not null)
            {
                // A reauditoria pode ocorrer sem os arquivos da fase de análise dos grupos.
                var progresso = LerProgressoAuditoria(pasta, idAtual, reauditar, desdeUtc, out var cobertura, out var situacoes, out var visto);
                return MonitorAnaliseChatGpt.Aguardando with { Reauditoria = true, ReauditoriaIntegral = reauditar.Count == 0,
                    Auditoria = progresso, Revisao = cobertura, Resultados = situacoes, PendenciaDoEditor = visto.Pendencia };
            }
            var plano = Path.Combine(pasta, "grupos.json");
            if (!File.Exists(plano) || JsonSerializer.Deserialize<GrupoChatGpt[]>(LerJsonChatGpt(plano), JsonChatGpt) is not { } grupos ||
                !GruposChatGptValidos(grupos)) return MonitorAnaliseChatGpt.Aguardando;

            var consulta = Path.Combine(pasta, "consulta-qgis.json");
            var qgis = apenasCobertura ? null : LerRegistroParcial(consulta);
            var rodadas = new List<RodadaDoMonitorChatGpt>();
            var caminho = Path.Combine(pasta, "matriz-evidencias.json");
            var matriz = LerRegistroParcial(caminho);
            if (idAtual is not null && matriz?["id_execucao"] is { } origem && origem.ToString() != idAtual) matriz = null;
            var registros = GruposUnicosDaExecucao(matriz?["grupos"] as JsonArray, idAtual);
            var marcados = (matriz?["grupos"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(g => idAtual is null || g["id_execucao"]?.ToString() == idAtual)
                .Select(g => g["id"]?.ToString()).ToHashSet();
            var reabertos = ((matriz?["auditoria_reaberta"] as JsonObject)?["grupos"] as JsonArray ?? [])
                .Select(i => i?.ToString()).ToHashSet();
            var evidencias = new HashSet<string>(StringComparer.Ordinal);
            var vinculadas = new HashSet<string>(StringComparer.Ordinal);
            var porGrupo = new Dictionary<int, int>();
            if (matriz?["evidencias"] is JsonObject itens &&
                (idAtual is null || TextoProva(matriz["id_execucao"]) == idAtual))
                foreach (var (chave, no) in itens)
                    if (!string.IsNullOrWhiteSpace(chave) && no is JsonObject item && TextoProva(item["tipo"]) is not null &&
                        item["valor"] is not null && evidencias.Add(chave) &&
                        item["grupo"] is JsonValue g && g.TryGetValue<int>(out var n))
                        porGrupo[n] = porGrupo.GetValueOrDefault(n) + 1;
            foreach (var grupo in grupos.OrderBy(g => g.Id))
            {
                var registro = registros.GetValueOrDefault(grupo.Id.ToString());
                var confirmado = registro is not null && MatrizConfirmaGrupo(registro, grupo);
                var reaberta = !confirmado && reabertos.Contains(grupo.Id.ToString());
                var ambigua = registro is null && marcados.Contains(grupo.Id.ToString());
                var realizadas = SecoesComEvidencia(registro);
                if (registro?["secoes"] is null && registro?["resultado"] is JsonObject resultado && !confirmado)
                    foreach (var par in SecoesComEvidencia(resultado)) realizadas.TryAdd(par.Key, par.Value);
                if (!apenasCobertura && registro is null && !ambigua && !reaberta)
                {
                    var individual = LerRegistroParcial(Path.Combine(pasta, $"grupo-{grupo.Id:00}.json"));
                    if (RegistroDaExecucao(individual, idAtual) && (individual?["id"] ?? individual?["grupo"])?.ToString() == grupo.Id.ToString())
                    {
                        foreach (var par in SecoesComEvidencia(individual)) realizadas.TryAdd(par.Key, par.Value);
                    }
                }
                var efetivo = registro?["perfil_efetivo"] as JsonObject;
                var usadas = (registro?["evidencias_usadas"] as JsonArray ?? []).Select(TextoProva)
                    .OfType<string>().Where(evidencias.Contains).Distinct(StringComparer.Ordinal).ToList();
                vinculadas.UnionWith(usadas);
                var verificado = TextoProva(efetivo?["situacao"]) == "confirmado" && TextoProva(efetivo?["modelo"]) == grupo.Modelo &&
                    TextoProva(efetivo?["esforco"]) == grupo.Esforco && TextoProva(efetivo?["sessao"]) is not null &&
                    TextoProva(efetivo?["fonte"]) is not null;
                rodadas.Add(new(new(grupo.Id, verificado ? efetivo!["modelo"]!.ToString() : grupo.Modelo,
                    verificado ? efetivo!["esforco"]?.ToString() ?? "" : grupo.Esforco),
                    [new GrupoDoMonitorChatGpt(grupo.Id, grupo.Nome ?? $"Grupo {grupo.Id}", grupo.Secoes)], confirmado)
                {
                    PerfilConfirmado = verificado,
                    Reaberta = reaberta, Ambigua = ambigua,
                    Registradas = porGrupo.GetValueOrDefault(grupo.Id), Vinculadas = usadas.Count,
                    Plano = grupo.Secoes.Select(s => new PassoDoPlanoChatGpt(s, confirmado || realizadas.ContainsKey(s) ? "concluida" : "pendente",
                        realizadas.GetValueOrDefault(s))).ToArray()
                });
            }
            if (qgis?["id_execucao"] is not null && !RegistroDaExecucao(qgis, idAtual)) qgis = null;
            var auditoria = LerProgressoAuditoria(pasta, idAtual, null, desdeUtc, out var revisao, out var resultados, out var fechamento, matriz);
            if (reabertos.Count > 0 && rodadas.Any(r => r.Reaberta))
            {
                auditoria = new(0, auditoria.Total, false);
                revisao = new();
                resultados = null;
            }
            // Um visto da fila não substitui as provas da matriz caso ela mude
            // depois do fechamento. Mantenha os contadores e o critério legado.
            if (fechamento.Exigida && revisao.Integral)
            {
                if (rodadas.Any(r => r.Confirmada && !r.PerfilConfirmado))
                    fechamento = new(true, "O Editor não confirmou os perfis de todos os grupos na matriz atual.");
                else if (vinculadas.Count == 0) fechamento = new(true, SemVinculosNaMatriz);
                if (fechamento.Pendencia is not null) revisao = revisao with { Integral = false };
            }
            return new(rodadas, qgis?["modalidade"]?.ToString() == "RELATORIO_PDF" && qgis["situacao"]?.ToString() == "CONSULTADA" ? "RELATORIO_PDF" : qgis?["situacao"]?.ToString(), (qgis?["candidatos"] as JsonArray)?.Count)
            {
                Auditoria = auditoria, Revisao = revisao, Resultados = resultados, PendenciaDoEditor = fechamento.Pendencia,
                Evidencias = evidencias.Count, Vinculadas = vinculadas.Count, IdDaExecucao = idAtual,
                Coleta = apenasCobertura ? default : LerColetaDoMonitor(pasta,pastaRegistro,idAtual,rodadas)
            };
        }
        catch (Exception e) when (FalhaNaLeituraDoMonitor(e))
        {
            return MonitorAnaliseChatGpt.Aguardando;
        }
    }

    static ProgressoAuditoria LerProgressoAuditoria(string pasta, string? id, IReadOnlyList<string>? reauditar, DateTime? desdeUtc,
        out CoberturaDaRevisao revisao, out SituacoesDosItens? resultados, out ConferenciaDoEditor fechamento, JsonObject? matriz = null)
    {
        try { return ConferirAuditoriaDoMonitor(pasta, id, reauditar, desdeUtc, out revisao, out resultados, out fechamento, matriz); }
        catch (Exception e) when (FalhaNaLeituraDoMonitor(e))
        {
            // A IA pode estar substituindo os arquivos da revisão. Preserve a leitura independente da matriz.
            fechamento = default;
            revisao = new();
            resultados = null;
            return new(0, reauditar?.Distinct(StringComparer.Ordinal).Count() ?? 0, false);
        }
    }

    static bool FalhaNaLeituraDoMonitor(Exception e) =>
        e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException;

    static readonly JsonDocumentOptions LeituraSemRepeticao = new() { AllowDuplicateProperties = false };

    static ProgressoAuditoria ConferirAuditoriaDoMonitor(string pasta, string? id, IReadOnlyList<string>? reauditar, DateTime? desdeUtc,
        out CoberturaDaRevisao revisao, out SituacoesDosItens? resultados, out ConferenciaDoEditor fechamento, JsonObject? matriz)
    {
        fechamento = default;
        revisao = new();
        resultados = null;
        var arquivoDados = Path.Combine(pasta, "dados.json");
        if (string.IsNullOrWhiteSpace(id) || !File.Exists(arquivoDados)) return new(0, reauditar?.Count ?? 0, false);
        byte[] bytes;
        using (var f = new FileStream(arquivoDados, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (f.Length > 64 * 1024 * 1024) return new(0, 0, false);
            bytes = new byte[f.Length];
            f.ReadExactly(bytes);
            if (f.Length != bytes.Length) return new(0, 0, false);
        }
        // O gerador lê UTF-8 com ou sem BOM e assina os bytes exatos do arquivo.
        var inicioJson = bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? 3 : 0;
        var dados = JsonNode.Parse(bytes.AsSpan(inicioJson), documentOptions: LeituraSemRepeticao) as JsonObject;
        if (dados?["id_execucao"] is { } origem && id is not null && origem.ToString() != id) return new(0, 0, false);
        // A lista define o total. Um ID repetido ou ausente não permite associar a evidência a um item.
        var itens = dados?["itens"] as JsonArray;
        var solicitados = reauditar is { Count: > 0 } ? reauditar.ToHashSet(StringComparer.Ordinal) : null;
        var total = solicitados?.Count ?? itens?.Count ?? 0;
        var ids = (itens ?? []).OfType<JsonObject>().Select(i => TextoProva(i["id"]))
            .OfType<string>().Where(s => !string.IsNullOrWhiteSpace(s) && (solicitados is null || solicitados.Contains(s)))
            .GroupBy(s => s, StringComparer.Ordinal).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var arquivo = Path.Combine(pasta, "auditoria-final.json");
        if (reauditar is not null && desdeUtc is { } inicio && File.GetLastWriteTimeUtc(arquivo) < inicio)
            return new(0, total, false);
        var auditoria = LerRegistroParcial(arquivo);
        if (auditoria is null || id is not null && auditoria["id_execucao"]?.ToString() != id)
            return new(0, total, false);
        var selo = auditoria["revisao_integral"] as JsonObject;
        var versao = TextoProva(selo?["dados_sha256"]);
        var reaberta = auditoria["situacao"]?.ToString() == "reaberta";
        if (solicitados is null && !reaberta && selo is not null && TextoProva(selo["id_execucao"]) != id)
            return new(0, total, false);
        var hashAtual = solicitados is null && !reaberta && versao is not null ? HashDoMonitor(bytes) : null;
        var divergente = hashAtual is not null && versao != hashAtual;
        var reabertos = reaberta &&
            (auditoria["reabrir"] as JsonObject)?["itens"] is JsonArray pendentes
            ? pendentes.Select(i => i?.ToString()).ToHashSet() : null;
        var prioridades = ArquivoDeProvaDoMonitor(pasta, "prioridades.json");
        string? anterior = null;
        var fechamentoBloqueado = false;
        var secoesPendentes = new HashSet<string>(StringComparer.Ordinal);
        var semAtividadeAtual = new HashSet<string>(StringComparer.Ordinal);
        var renovacao = solicitados is null
            ? PendenciasDaRemontagem(pasta, id!, bytes, hashAtual, ids, auditoria, matriz, prioridades, secoesPendentes, semAtividadeAtual, out anterior, out fechamentoBloqueado) : [];
        if (divergente)
        {
            revisao = new(VersaoDivergente: true);
            // Só o confronto com os bytes atuais e a base exata permite preservar
            // provas individuais. A versão anterior nunca confirma o fechamento.
            if (anterior != versao || TextoProva(selo?["situacao"]) != "concluida") return new(0, total, false);
        }
        var originais = (itens ?? []).OfType<JsonObject>()
            .Where(i => TextoProva(i["id"]) is { } chave && (TextoProva(i["situacao"]) is "NAO_ATENDE" or "DIVERGENCIA_INTERNA" ||
                prioridades?[chave] is JsonValue prioridade && prioridade.TryGetValue<int>(out var n) && n == 1))
            .Select(i => TextoProva(i["id"])).ToHashSet(StringComparer.Ordinal);
        var confirmados = (auditoria["itens"] as JsonArray ?? []).OfType<JsonObject>()
            .GroupBy(i => TextoProva(i["id"])).Count(g => g.Key is { } chave && ids.Contains(chave)
                && reabertos?.Contains(chave) != true && !renovacao.Contains(chave) && g.Count() == 1 &&
                g.First()["auditado"] is JsonValue v && v.TryGetValue<bool>(out var ok) && ok &&
                TextoProva(g.First()["evidencia"])?.Trim().ToLowerInvariant() is not (null or "-" or "—" or "…" or "none" or "null") &&
                !(originais.Contains(chave) && g.First()["original_reaberto"] is JsonValue o && o.TryGetValue<bool>(out var abriu) && !abriu));
        if (divergente) return new(confirmados, total, false);
        // renovacao também contém as próprias objeções em aberto. Elas
        // impedem um visto, mas são trabalho do auditor nesta versão.
        if(reabertos!=null) semAtividadeAtual.UnionWith(ids.Where(reabertos.Contains));
        int devolvidos=solicitados==null && (!reaberta || reabertos!=null) && ids.Count==total && confirmados<total ?
            DevolvidosNoMonitor(auditoria,ids,hashAtual??HashDoMonitor(bytes),semAtividadeAtual) : 0;
        var fechou = !fechamentoBloqueado && auditoria["situacao"]?.ToString() == "concluida" && total > 0 && total == confirmados && itens is not null;
        if (solicitados is null && !reaberta && itens is { Count: > 0 })
        {
            if (id is { Length: > 0 } && ids.Count == total && confirmados+devolvidos > 0)
            {
                var situacoes = itens.OfType<JsonObject>().Select(i => TextoProva(i["situacao"])).ToList();
                int N(string codigo) => situacoes.Count(s => s == codigo);
                resultados = new(N("ATENDE"), N("NAO_ATENDE"), N("NAO_COMPROVADO"), N("DIVERGENCIA_INTERNA"), N("DECISAO_DO_ANALISTA"), total);
            }
            var secoes = ContarProvas(auditoria["section_audit"] as JsonArray, 28, false, secoesPendentes);
            var controles = ContarProvas(auditoria["controles_28"] as JsonArray, 8, true);
            // A versão do selo já foi comparada com os bytes lidos. Não releia dados.json a cada atualização.
            fechamento = LerConferenciaEditor(pasta, id, versao);
            if (fechamento is { Exigida: true, Pendencia: null } && id is not null &&
                VersaoDaConferenciaIntegral(LerRegistroParcial(Path.Combine(pasta, "conferencia.json")), id) != versao)
                fechamento = new(true, "O Editor não confirmou a conferência integral desta versão.");
            revisao = new(secoes, controles, fechou && fechamento.Pendencia is null && secoes == 28 && controles == 8 &&
                id is { Length: > 0 } && TextoProva(selo?["id_execucao"]) == id &&
                TextoProva(selo?["situacao"]) == "concluida" && versao is not null);
        }
        return new(confirmados, total, fechou) { Devolvidos=devolvidos };
    }

    internal static int DevolvidosNoMonitor(JsonObject auditoria,IReadOnlySet<string> ids,string hash,
        IReadOnlySet<string>? invalidados=null)
    {
        if (ids.Count==0 || !HashDoMonitorValido(hash) || auditoria["itens"] is not JsonArray itens) return 0;
        var abertas=new HashSet<string>(StringComparer.Ordinal);
        foreach (var chave in new[]{"correcoes","correcoes_necessarias","objecoes_registradas"})
            if(auditoria[chave] is JsonArray lista)
                foreach(var o in lista.OfType<JsonObject>())
                    if(TextoProva(o["id"]??o["item"]) is string id && ids.Contains(id) &&
                        TextoProva(o["texto"]??o["motivo"])?.Trim().ToLowerInvariant() is not (null or "-" or "—" or "…" or "..." or "none" or "null") &&
                        !RespostaDoLote.Resolvida(o)) abertas.Add(id);
        if(abertas.Count==0) return 0;
        var assinados=(auditoria["lotes"] as JsonArray??[]).OfType<JsonObject>()
            .Where(l=>TextoProva(l["dados_sha256"])==hash && l["ids"] is JsonArray {Count:>0 and <=ItensPorLote})
            .SelectMany(l=>l["ids"]!.AsArray().Select(TextoProva).OfType<string>().Where(abertas.Contains)
                .Select(id=>(id,l))).ToLookup(par=>par.id,par=>par.l,StringComparer.Ordinal);
        var devolvidos=0;
        foreach(var grupo in itens.OfType<JsonObject>().GroupBy(o=>TextoProva(o["id"])))
        {
            if(grupo.Key is not string id || !abertas.Contains(id) || invalidados?.Contains(id)==true || grupo.Count()!=1) continue;
            var item=grupo.Single();
            if(item["auditado"] is not JsonValue v || !v.TryGetValue<bool>(out var sim) || sim ||
                TextoProva(item["evidencia"])?.Trim().ToLowerInvariant() is null or "-" or "—" or "…" or "..." or "none" or "null") continue;
            var parcial=item["lote_parcial"]!=null;
            bool Confere(JsonObject? selo)
            {
                if(TextoProva(selo?["dados_sha256"])!=hash || selo!["ids"] is not JsonArray {Count:>0 and <=ItensPorLote} ordem ||
                    ordem.Any(n=>TextoProva(n) is not string i || !ids.Contains(i)) ||
                    ordem.Select(TextoProva).Distinct(StringComparer.Ordinal).Count()!=ordem.Count ||
                    !ordem.Any(n=>TextoProva(n)==id)) return false;
                var prova=TextoProva(parcial ? selo["prova_sha256"] : (selo["provas_sha256"] as JsonObject)?[id]);
                return HashDoMonitorValido(prova) && prova==RespostaDoLote.AssinaturaDaProva(item,TextoProva(selo["referencia_sha256"]));
            }
            if(parcial ? Confere(item["lote_parcial"] as JsonObject) : assinados[id].Any(Confere)) devolvidos++;
        }
        return devolvidos;
    }

    static string? TextoProva(JsonNode? no) =>
        no is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    static int ContarProvas(JsonArray? lista, int limite, bool porId, IReadOnlySet<string>? pendentes = null)
    {
        if (lista is null || lista.Count > limite) return 0;
        // Mesmos estados aceitos pelo gerador do kit. Um campo preenchido com
        // "pendente" não comprova revisão, ainda que venha com uma descrição.
        static bool Revisada(string? estado) => estado?.Trim().ToUpperInvariant().Replace('_', ' ') is
            "ANALISADO" or "ANALISADA" or "VERIFICADO" or "VERIFICADA" or "CONFERIDO" or "CONFERIDA" or
            "CONFERIDA NO REGISTRO" or "CONFERIDO NO REGISTRO" or "CONCLUÍDO" or "CONCLUÍDA" or "CONCLUIDO" or "CONCLUIDA" or
            "NÃO APLICÁVEL" or "NAO APLICAVEL" or "NÃO VERIFICÁVEL" or "NAO VERIFICAVEL" or "COM RESSALVA";
        string? Chave(JsonObject item) => porId && TextoProva(item["id"]) is { } codigo ? codigo.Trim()
            : item["numero"] is JsonValue numero && numero.TryGetValue<int>(out var n) && n > 0 && n <= limite ? n.ToString() : null;
        // Um ID descritivo pode substituir o número. Não pode ocultar número inválido ou repetido.
        var numeros = lista.OfType<JsonObject>().Where(o => o["numero"] is JsonValue n && n.TryGetValue<int>(out _))
            .GroupBy(o => o["numero"]!.GetValue<int>()).ToDictionary(g => g.Key, g => g.Count());
        bool NumeroValido(JsonObject o) => !porId || o["numero"] is null || o["numero"] is JsonValue n &&
            n.TryGetValue<int>(out var v) && v > 0 && v <= limite && numeros.GetValueOrDefault(v) == 1;
        return lista.OfType<JsonObject>().GroupBy(Chave).Count(g => g.Key is not null && pendentes?.Contains(g.Key) != true &&
            g.Count() == 1 && NumeroValido(g.First()) &&
            Revisada(TextoProva(g.First()["estado"])) && TextoProva(g.First()["evidencia"]) is not null);
    }

    // Matrizes antigas informavam apenas estado e evidência. Na leitura por seção, um
    // impedimento técnico não é uma verificação, ainda que haja uma justificativa.
    static bool ExameInformado(JsonObject secao) =>
        !secao.ContainsKey("exame") || (TextoProva(secao["exame"]),TextoProva(secao["estado"])) is
            ("concluido" or "com_lacunas","ANALISADO") or ("sem_vista","NÃO VERIFICÁVEL") or
            ("inaplicavel","NÃO APLICÁVEL");

    static Dictionary<int, string?> SecoesComEvidencia(JsonObject? grupo)
    {
        var aceitas = new Dictionary<int, string?>();
        if (grupo?["secoes"] is not JsonArray secoes) return aceitas;
        var vistas = new HashSet<int>();
        foreach (var item in secoes)
        {
            if (item is not JsonObject secao || secao["numero"] is not JsonValue valor || !valor.TryGetValue<int>(out var numero)) continue;
            if (!vistas.Add(numero)) { aceitas.Remove(numero); continue; }
            var estado = TextoProva(secao["estado"]);
            if (estado is "ANALISADO" or "NÃO APLICÁVEL" or "NÃO VERIFICÁVEL" &&
                ExameInformado(secao) && TextoProva(secao["evidencia"]) is not null) aceitas[numero] = estado;
        }
        return aceitas;
    }

    static JsonObject? LerRegistroParcial(string arquivo)
    {
        if (!File.Exists(arquivo)) return null;
        try { return JsonNode.Parse(LerJsonChatGpt(arquivo), documentOptions: LeituraSemRepeticao) as JsonObject; }
        catch (Exception e) when (FalhaNaLeituraDoMonitor(e)) { return null; }
    }

    static string LerJsonChatGpt(string arquivo)
    {
        using var entrada = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var leitor = new StreamReader(entrada);
        return leitor.ReadToEnd();
    }

}
