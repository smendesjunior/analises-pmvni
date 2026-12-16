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
internal sealed record PassoDoPlanoChatGpt(int Secao, string Estado);
internal sealed record RodadaDoMonitorChatGpt(PerfilRodadaChatGpt Perfil, IReadOnlyList<GrupoDoMonitorChatGpt> Grupos, bool Confirmada)
{
    public int Verificacoes => Grupos.Sum(g => g.Secoes.Length);
    public bool PerfilConfirmado { get; init; }
    public IReadOnlyList<PassoDoPlanoChatGpt> Plano { get; init; } = [];
    public int Realizadas => Confirmada ? Verificacoes : Plano.Count(p => p.Estado == "concluida");
    public double Percentual => 100d * Realizadas / Verificacoes;
}

internal sealed record MonitorAnaliseChatGpt(IReadOnlyList<RodadaDoMonitorChatGpt> Rodadas, string? Qgis, int? Candidatos)
{
    public static MonitorAnaliseChatGpt Aguardando { get; } = new([], null, null);
    public PerfilRodadaChatGpt? PerfilAtivo { get; init; }
    public ProgressoAuditoria Auditoria { get; init; } = new(0, 0, false);
    public bool Reauditoria { get; init; }
    public int TotalVerificacoes => Rodadas.Sum(r => r.Verificacoes);
    public int RodadasConcluidas => Rodadas.Count(r => r.Confirmada);
    public int GruposConcluidos => Rodadas.Where(r => r.Confirmada).Sum(r => r.Grupos.Count);
    public int VerificacoesConcluidas => Rodadas.Where(r => r.Confirmada).Sum(r => r.Verificacoes);
    public int VerificacoesInformadas => Rodadas.Sum(r => r.Realizadas);
    public double? Percentual => Rodadas.Count > 0 ? 100d * VerificacoesInformadas / Rodadas.Sum(r => r.Verificacoes) : null;

    // Preparação, seções do plano, auditoria final e entrega. A conclusão do grupo 15 por si só
    // não certifica a auditoria final. A última unidade só é liberada após a entrega.
    public double? PercentualDoFluxo(bool preparou, bool entregou)
    {
        if (entregou) return 100;
        if (!Reauditoria && TotalVerificacoes == 0) return null;
        var plano = Reauditoria ? 0 : TotalVerificacoes;
        var feitos = (preparou ? 1 : 0) + (Reauditoria ? 0 : VerificacoesInformadas) + Auditoria.Fracao;
        return 100d * feitos / (plano + 3);
    }

    public string? EtapaAtual(string? anunciada) =>
        anunciada == "analisar_grupos" && Rodadas.Count == 15 && Rodadas.All(r => r.Confirmada)
            ? "auditar_relatorio" : anunciada;
}

internal sealed record ProgressoAuditoria(int Feitos, int Total, bool Concluida)
{
    // Os itens e o fechamento da auditoria são eventos diferentes.
    internal double Fracao => Concluida ? 1 : Total > 0 ? (double)Feitos / (Total + 1) : 0;
    internal string Texto => Concluida ? $"Auditoria concluída · {Feitos} itens conferidos"
        : Total > 0 ? $"{Feitos} de {Total} itens conferidos" + (Feitos == Total ? " · aguardando fechamento" : "")
        : "Aguardando a relação de itens do relatório.";
}

public sealed partial class OrquestradorAnalise
{
    static bool RegistroDaExecucao(JsonObject? item, string? idAtual) => item is not null &&
        (idAtual is null || item["id_execucao"]?.ToString() == idAtual) &&
        !(item["auditoria"]?.ToString().Contains("sujeita a reconferência", StringComparison.OrdinalIgnoreCase) ?? false);

    // O monitor e a retomada usam o mesmo registro. Uma cópia antiga não confirma um grupo parcial
    // e duas versões do mesmo grupo nesta execução não permitem decidir qual está valendo.
    static Dictionary<string, JsonObject> GruposUnicosDaExecucao(JsonArray? grupos, string? idAtual) =>
        (grupos ?? []).OfType<JsonObject>().Where(g => RegistroDaExecucao(g, idAtual))
            .GroupBy(g => g["id"]?.ToString()).Where(g => g.Key is not null && g.Count() == 1)
            .ToDictionary(g => g.Key!, g => g.Single());

    internal static MonitorAnaliseChatGpt LerMonitorChatGpt(string pasta, IReadOnlyList<string>? reauditar = null, DateTime? desdeUtc = null)
    {
        try
        {
            var plano = Path.Combine(pasta, "grupos.json");
            if (!File.Exists(plano) || JsonSerializer.Deserialize<GrupoChatGpt[]>(LerJsonChatGpt(plano), JsonChatGpt) is not { } grupos ||
                !GruposChatGptValidos(grupos)) return MonitorAnaliseChatGpt.Aguardando;

            var consulta = Path.Combine(pasta, "consulta-qgis.json");
            var qgis = LerRegistroParcial(consulta);
            var rodadas = new List<RodadaDoMonitorChatGpt>();
            var caminho = Path.Combine(pasta, "matriz-evidencias.json");
            var matriz = LerRegistroParcial(caminho);
            var marca = Path.Combine(pasta, "id-execucao.txt");
            var idAtual = File.Exists(marca) ? LerJsonChatGpt(marca).Trim() : null;
            if (idAtual is not null && matriz?["id_execucao"] is { } origem && origem.ToString() != idAtual) matriz = null;
            var registros = GruposUnicosDaExecucao(matriz?["grupos"] as JsonArray, idAtual);
            foreach (var grupo in grupos.OrderBy(g => g.Id))
            {
                var registro = registros.GetValueOrDefault(grupo.Id.ToString());
                var confirmado = registro is not null && MatrizConfirmaGrupo(registro, grupo);
                var resultado = registro?["resultado"] as JsonObject;
                var realizadas = SecoesComEvidencia(registro).Concat(SecoesComEvidencia(resultado)).ToHashSet();
                if (!confirmado && realizadas.Count < grupo.Secoes.Length)
                {
                    var individual = LerRegistroParcial(Path.Combine(pasta, $"grupo-{grupo.Id:00}.json"));
                    if (RegistroDaExecucao(individual, idAtual) && (individual?["id"] ?? individual?["grupo"])?.ToString() == grupo.Id.ToString())
                    {
                        resultado = individual;
                        realizadas.UnionWith(SecoesComEvidencia(resultado));
                    }
                }
                // Alguns grupos salvam as seções como números e as evidências uma vez para o grupo.
                if (resultado?["evidencias"] is JsonArray { Count: > 0 } && resultado["secoes"] is JsonArray numeros)
                    foreach (var valor in numeros.OfType<JsonValue>())
                        if (valor.TryGetValue<int>(out var numero)) realizadas.Add(numero);
                var efetivo = registro?["perfil_efetivo"] as JsonObject;
                var verificado = efetivo?["situacao"]?.ToString() == "confirmado" && !string.IsNullOrWhiteSpace(efetivo["modelo"]?.ToString());
                rodadas.Add(new(new(grupo.Id, verificado ? efetivo!["modelo"]!.ToString() : grupo.Modelo,
                    verificado ? efetivo!["esforco"]?.ToString() ?? "" : grupo.Esforco),
                    [new GrupoDoMonitorChatGpt(grupo.Id, grupo.Nome ?? $"Grupo {grupo.Id}", grupo.Secoes)], confirmado)
                {
                    PerfilConfirmado = verificado,
                    Plano = grupo.Secoes.Select(s => new PassoDoPlanoChatGpt(s, confirmado || realizadas.Contains(s) ? "concluida" : "pendente")).ToArray()
                });
            }
            if (qgis?["id_execucao"] is not null && !RegistroDaExecucao(qgis, idAtual)) qgis = null;
            return new(rodadas, qgis?["modalidade"]?.ToString() == "RELATORIO_PDF" && qgis["situacao"]?.ToString() == "CONSULTADA" ? "RELATORIO_PDF" : qgis?["situacao"]?.ToString(), (qgis?["candidatos"] as JsonArray)?.Count)
            {
                Reauditoria = reauditar is not null,
                Auditoria = LerProgressoAuditoria(pasta, idAtual, reauditar, desdeUtc)
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return MonitorAnaliseChatGpt.Aguardando;
        }
    }

    static ProgressoAuditoria LerProgressoAuditoria(string pasta, string? id, IReadOnlyList<string>? reauditar, DateTime? desdeUtc)
    {
        var dados = LerRegistroParcial(Path.Combine(pasta, "dados.json"));
        if (dados?["id_execucao"] is { } origem && id is not null && origem.ToString() != id) return new(0, 0, false);
        // A lista define o total. Um ID repetido ou ausente não permite associar a evidência a um item.
        var itens = dados?["itens"] as JsonArray;
        var solicitados = reauditar is { Count: > 0 } ? reauditar.ToHashSet(StringComparer.Ordinal) : null;
        var total = solicitados?.Count ?? itens?.Count ?? 0;
        var ids = (itens ?? []).OfType<JsonObject>().Select(i => i["id"]?.ToString())
            .OfType<string>().Where(s => !string.IsNullOrWhiteSpace(s) && (solicitados is null || solicitados.Contains(s)))
            .GroupBy(s => s, StringComparer.Ordinal).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        var arquivo = Path.Combine(pasta, "auditoria-final.json");
        if (reauditar is not null && desdeUtc is { } inicio && File.GetLastWriteTimeUtc(arquivo) < inicio)
            return new(0, total, false);
        var auditoria = LerRegistroParcial(arquivo);
        if (auditoria is null || id is not null && auditoria["id_execucao"]?.ToString() != id)
            return new(0, total, false);
        var reabertos = auditoria["situacao"]?.ToString() == "reaberta" &&
            (auditoria["reabrir"] as JsonObject)?["itens"] is JsonArray pendentes
            ? pendentes.Select(i => i?.ToString()).ToHashSet() : null;
        var confirmados = (auditoria["itens"] as JsonArray ?? []).OfType<JsonObject>()
            .GroupBy(i => i["id"]?.ToString()).Count(g => g.Key is { } chave && ids.Contains(chave)
                && reabertos?.Contains(chave) != true && g.Count() == 1 && g.First()["auditado"] is JsonValue v &&
                v.TryGetValue<bool>(out var ok) && ok && !string.IsNullOrWhiteSpace(g.First()["evidencia"]?.ToString()));
        var fechou = auditoria["situacao"]?.ToString() == "concluida" && total == confirmados && itens is not null;
        return new(confirmados, total, fechou);
    }

    static IEnumerable<int> SecoesComEvidencia(JsonObject? grupo)
    {
        if (grupo?["secoes"] is not JsonArray secoes) yield break;
        foreach (var secao in secoes.OfType<JsonObject>())
        {
            var estado = (secao["estado"] ?? secao["situacao"])?.ToString();
            if (estado is "ANALISADO" or "NÃO APLICÁVEL" or "NÃO VERIFICÁVEL" &&
                secao["numero"] is JsonValue valor && valor.TryGetValue<int>(out var numero) &&
                (!string.IsNullOrWhiteSpace(secao["evidencia"]?.ToString()) || secao["evidencias"] is JsonArray { Count: > 0 }))
                yield return numero;
        }
    }

    static JsonObject? LerRegistroParcial(string arquivo)
    {
        if (!File.Exists(arquivo)) return null;
        try { return JsonNode.Parse(LerJsonChatGpt(arquivo)) as JsonObject; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    static string LerJsonChatGpt(string arquivo)
    {
        using var entrada = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var leitor = new StreamReader(entrada);
        return leitor.ReadToEnd();
    }

}
