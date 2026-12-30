using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

internal sealed record PassoCodex(string Texto, string Estado, int Fase);
internal sealed record PlanoCodex(PassoCodex[] Passos)
{
    // Em cada fase, subdividir o trabalho não aumenta seu peso no roteiro.
    static readonly int[] Pesos = [1, 3, 7, 15, 5, 10, 30, 10, 10, 8];
    public const string Orientacao = """
        Use update_plan no início e a cada mudança de etapa, inclusive na retomada. Planeje apenas o trabalho desta sessão.
        Em cada passo use um título curto, sem dados pessoais, com o código da fase entre colchetes.
        [01] Instruções, [02] inventário, [03] leitura, [04] histórico, [05] extração, [06] análise técnica,
        [07] pendências, [08] relatório, [09] revisão. Omita as fases inaplicáveis e subdivida tarefas longas.
        Mantenha um único passo in_progress. Marque completed apenas o que foi verificado. Preserve os concluídos
        ao ajustar o plano e informe impedimentos separadamente. A validação da entrega cabe ao Editor.
        Use a ferramenta para o roteiro e preserve integralmente o formato solicitado para a resposta final.
        """;

    // Uma sessão de continuação pode enviar um plano novo para a mesma tarefa.
    // O diário guarda o maior avanço anterior só para a exibição desta execução.
    // Os passos, a cobertura, a reabertura e o recibo continuam vindo dos registros atuais.
    public double AvancoAnterior { get; init; }
    internal double FracaoExibida => Math.Max(Fracao, Math.Clamp(AvancoAnterior, 0, 1));

    internal double Fracao
    {
        get
        {
            if (Passos.Length == 0) return 0;
            if (Passos.Any(p => p.Fase is < 1 or > 9))
                return (double)Passos.Count(p => p.Estado == "completed") / Passos.Length;
            var fases = Passos.GroupBy(p => p.Fase).ToArray();
            return fases.Sum(f => (double)Pesos[f.Key] * f.Count(p => p.Estado == "completed") / f.Count()) /
                fases.Sum(f => Pesos[f.Key]);
        }
    }

    // O CLI emite todo_list com booleanos. As sessões e o protocolo do aplicativo
    // também podem trazer os três estados do update_plan explicitamente.
    internal static PlanoCodex? Ler(JsonObject evento, bool reservado = false)
    {
        static string? Texto(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        try
        {
            var tipo = Texto(evento["type"]);
            JsonArray? lista = null;
            if (tipo is "item.started" or "item.updated" or "item.completed" && evento["item"] is JsonObject item
                && Texto(item["type"]) == "todo_list") lista = item["items"] as JsonArray;
            else if (Texto(evento["method"]) == "turn/plan/updated" && evento["params"] is JsonObject parametros)
                lista = parametros["plan"] as JsonArray;
            else
            {
                var chamada = tipo == "response_item" ? evento["payload"] as JsonObject : evento;
                if (chamada is null || Texto(chamada["type"]) != "function_call" ||
                    Texto(chamada["name"]) is not ("update_plan" or "functions.update_plan")) return null;
                var args = chamada["arguments"] as JsonObject;
                if (args is null && Texto(chamada["arguments"]) is { Length: < 65536 } json)
                    args = JsonNode.Parse(json) as JsonObject;
                lista = args?["plan"] as JsonArray;
            }
            if (lista is not { Count: > 0 and <= 128 }) return null;
            var passos = new List<PassoCodex>(lista.Count);
            bool ativo = false;
            foreach (var no in lista)
            {
                if (no is not JsonObject passo) return null;
                var nome = Texto(passo["step"] ?? passo["text"])?.Trim();
                if (string.IsNullOrWhiteSpace(nome)) return null;
                var estado = Texto(passo["status"]);
                if (estado is null && passo["completed"] is JsonValue v && v.TryGetValue<bool>(out var feito))
                    estado = feito ? "completed" : ativo ? "pending" : "in_progress";
                if (estado == "inProgress") estado = "in_progress";
                if (estado is not ("completed" or "pending" or "in_progress") || ativo && estado == "in_progress")
                    return null;
                ativo |= estado == "in_progress";
                int fase = 0;
                if (nome.Length >= 4 && nome[0] == '[' && nome[1] == '0' && nome[2] is >= '1' and <= '9' && nome[3] == ']')
                {
                    fase = nome[2] - '0';
                    nome = nome[4..].Trim();
                }
                if (nome.Length == 0) return null;
                var titulo = reservado ? $"Passo {passos.Count + 1}" : nome[..Math.Min(nome.Length, 180)].ReplaceLineEndings(" ");
                passos.Add(new(titulo, estado, fase));
            }
            return new(passos.ToArray());
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException) { return null; }
    }
}

internal sealed record RoteiroCodex(Dictionary<string, PlanoCodex> Planos)
{
    internal const string Coordenador = "coordenador";
    internal const string Auditoria = "auditoria-final";
    internal string Chave => string.Join("|", Planos.SelectMany(t => t.Value.Passos.Select(p => $"{t.Key}:{p.Estado}:{p.Fase}:{p.Texto}")));
    internal string? Ativo => Planos.Values.SelectMany(p => p.Passos).FirstOrDefault(p => p.Estado == "in_progress")?.Texto;

    internal bool Atualizar(string trabalho, PlanoCodex plano)
    {
        if (Planos.TryGetValue(trabalho, out var anterior) && anterior.Passos.SequenceEqual(plano.Passos)) return false;
        Planos[trabalho] = plano with { AvancoAnterior = anterior?.FracaoExibida ?? 0 };
        return true;
    }

    // A fila executa sessões simultâneas. O plano de um grupo só pode avançar
    // a parcela daquele grupo. A conferência dos demais continua independente.
    internal double? Percentual(MonitorAnaliseChatGpt monitor, bool preparou)
    {
        if (monitor.RevalidandoVersao || monitor.Rodadas.Any(r => r.Reaberta || r.Ambigua)) return null;
        if (Planos.TryGetValue(Coordenador, out var principal)) return 98 * principal.FracaoExibida;
        if (Planos.Count == 0 || monitor.TotalVerificacoes == 0) return null;
        var inventario = Planos.GetValueOrDefault("inventario");
        var preparo = 10 * (inventario?.FracaoExibida ?? (preparou ? 1 : 0));
        var analise = 70 * FracaoGrupos(monitor);
        var fechouGrupos = monitor.RodadasConcluidas == monitor.Rodadas.Count;
        // A primeira atualização da parte gráfica não deve dividir ao meio o avanço já mostrado da capa.
        var emAuditoria = fechouGrupos && (monitor.Auditoria.Total > 0 || Planos.ContainsKey(Auditoria));
        var capa = Planos.GetValueOrDefault("capa")?.FracaoExibida;
        var grafica = Planos.GetValueOrDefault("grafica")?.FracaoExibida;
        var relatorio = emAuditoria ? 1 : ((capa ?? 0) + (grafica ?? 0)) / 2;
        var revisao = FracaoRevisao(monitor);
        return Math.Clamp(preparo + analise + 10 * relatorio + 8 * revisao, 0, 98);
    }

    internal double FracaoRevisao(MonitorAnaliseChatGpt monitor)
    {
        // A auditoria final pode ser dividida em muitas sessões. O plano local só antecipa
        // uma unidade de trabalho. As demais dependem dos itens e controles examinados.
        var comprovada = monitor.FracaoDaAuditoria;
        if (monitor.Auditoria.Total == 0 || !Planos.TryGetValue(Auditoria, out var plano) ||
            monitor.CoberturaConfirmada) return comprovada;
        var unidades = monitor.Auditoria.Total + (monitor.SomenteItens ? 1 : monitor.SecoesDaAuditoria + 8 + 1);
        return Math.Min(1 - 1d / unidades, comprovada + plano.FracaoExibida / unidades);
    }

    internal double FracaoGrupos(MonitorAnaliseChatGpt monitor)
    {
        double verificadas = 0;
        foreach (var rodada in monitor.Rodadas)
        {
            foreach (var grupo in rodada.Grupos)
            {
                var plano = Planos.GetValueOrDefault($"grupo-{grupo.Id:00}");
                var parte = rodada.Confirmada ? 1 : plano?.FracaoExibida ?? rodada.Percentual / 100;
                verificadas += grupo.Secoes.Length * parte;
            }
        }
        return monitor.TotalVerificacoes > 0 ? verificadas / monitor.TotalVerificacoes : 0;
    }
}
