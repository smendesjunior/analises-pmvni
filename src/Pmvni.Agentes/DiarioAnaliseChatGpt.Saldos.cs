using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

internal sealed record SaldoDeConsumo(int Sessoes, int Medidas, long? Entrada, long? Saida, long? Cache)
{
    internal long? Total => Entrada + Saida;
    internal long? ForaDoCache => Total - Cache;
}

internal readonly record struct TokensDaSessao(long Entrada, long Saida, long? Cache)
{
    // Os contadores também circulam nos scripts JavaScript do plugin.
    internal const long Maximo = 9_007_199_254_740_991;
    internal long Total => Entrada + Saida;
    internal bool Valido => Entrada is > 0 and <= Maximo && Saida > 0 && Saida <= Maximo - Entrada &&
        (Cache is null || Cache >= 0 && Cache <= Entrada);

    internal static TokensDaSessao? Ler(JsonObject? uso)
    {
        if (uso is null) return null;
        long? Numero(string nome) => uso[nome] is JsonValue v && v.TryGetValue<long>(out var n) ? n : null;
        if (Numero("input_tokens") is not { } entrada || Numero("output_tokens") is not { } saida) return null;
        var saldo = new TokensDaSessao(entrada, saida, Numero("cached_input_tokens"));
        if (!saldo.Valido || uso["cached_input_tokens"] is not null && saldo.Cache is null ||
            uso.ContainsKey("total_tokens") && Numero("total_tokens") != saldo.Total) return null;
        return saldo;
    }
}

internal sealed partial class DiarioAnaliseChatGpt
{
    // O saldo de um UUID retomado já contém o consumo das tentativas anteriores.
    // A pasta pertence a uma execução. Reconstrua cada ponto do histórico em ordem
    // cronológica, sem levar medições posteriores de volta aos diários antigos.
    static void ConciliarSaldos(List<(string Arquivo, ConsumoDoPlugin Consumo)> lista)
    {
        var porSessao = new Dictionary<Guid, TokensDaSessao?>();
        long? anterior = null;
        for (int i = lista.Count - 1; i >= 0; i--)
        {
            var (arquivo, d) = lista[i];
            if (!d.TemCotaCodex) continue;
            var atual = SaldosDoDiario(arquivo, d);
            if (atual.Count == 0 && d.FilaDireta is null && porSessao.Count == 0) continue;
            foreach (var (id, tokens) in atual) Incorporar(porSessao, id, tokens);
            d.SaldoAcumulado = Somar(porSessao);
            if (AcrescimoDaTentativa(d) is { } medido && (anterior.HasValue || medido != d.SaldoAcumulado.Total))
                d.AcrescimoMedido = medido;
            else if (anterior.HasValue && atual.Values.Any(x => x.HasValue))
                d.AcrescimoMedido = d.SaldoAcumulado.Total - anterior;
            anterior = d.SaldoAcumulado.Total;
        }
    }

    // Um diário anterior pode faltar ou ter terminado antes do último turno.
    // O delta do rollout usa o último saldo anterior ao início desta tentativa.
    static long? AcrescimoDaTentativa(ConsumoDoPlugin diario)
    {
        if (diario.ContagemParcial || diario.SessoesTecnicas is not { Count: > 0 } sessoes) return null;
        long soma = 0;
        var vistos = new HashSet<Guid>();
        foreach (var no in sessoes)
        {
            if (no is not JsonObject s || Identidade(s["id"]?.ToString()) is not { } id || !vistos.Add(id) ||
                TokensDaSessao.Ler(s["tokens"] as JsonObject) is not { } saldo ||
                s["tokens_tentativa"] is not JsonObject delta ||
                delta["input_tokens"] is not JsonValue e || !e.TryGetValue<long>(out var entrada) || entrada < 0 || entrada > saldo.Entrada ||
                delta["output_tokens"] is not JsonValue a || !a.TryGetValue<long>(out var saida) || saida < 0 || saida > saldo.Saida ||
                delta["total_tokens"] is not JsonValue t || !t.TryGetValue<long>(out var total) ||
                total != entrada + saida || total > TokensDaSessao.Maximo - soma) return null;
            soma += total;
        }
        return soma;
    }

    static void Incorporar(Dictionary<Guid, TokensDaSessao?> saldos, Guid id, TokensDaSessao? saldo)
    {
        if (!saldos.TryGetValue(id, out var anterior) || saldo is { } novo &&
            (anterior is null || novo.Total > anterior.Value.Total ||
             novo.Total == anterior.Value.Total && anterior.Value.Cache is null && novo.Cache.HasValue))
            saldos[id] = saldo;
    }

    static SaldoDeConsumo Somar(Dictionary<Guid, TokensDaSessao?> saldos)
    {
        int medidas = 0;
        long entrada = 0, saida = 0;
        long? cache = 0;
        foreach (var registro in saldos.Values)
        {
            if (registro is not { } saldo) continue;
            if (saldo.Total > TokensDaSessao.Maximo - entrada - saida)
                return new(saldos.Count, 0, null, null, null);
            medidas++;
            entrada += saldo.Entrada;
            saida += saldo.Saida;
            cache += saldo.Cache;
        }
        return medidas > 0 ? new(saldos.Count, medidas, entrada, saida, cache) : new(saldos.Count, 0, null, null, null);
    }

    static Guid? Identidade(string? texto) =>
        texto is { Length: 36 } && Guid.TryParseExact(texto, "D", out var id) && id != Guid.Empty ? id : null;

    static Dictionary<Guid, TokensDaSessao?> SaldosDoDiario(string arquivo, ConsumoDoPlugin d)
    {
        var saldos = new Dictionary<Guid, TokensDaSessao?>();
        if (d.SessoesTecnicas is { } tecnicas)
            foreach (var item in tecnicas.OfType<JsonObject>())
                if (Identidade(item["id"]?.ToString()) is { } id)
                    Incorporar(saldos, id, TokensDaSessao.Ler(item["tokens"] as JsonObject));

        var fila = d.FilaDireta?.Sessoes;
        // Na fila nova os saldos já vêm associados ao UUID, mesmo se o log de
        // eventos atingiu o limite. Nos diários antigos, nunca inferir por ordem.
        var legado = fila is null || fila.Values.Any(s => s is { Turnos: > 0, SaldoVinculado: false });
        var eventos = legado ? LerEventosDeConsumo(LogDe(arquivo)) : null;
        if (eventos is not null)
            foreach (var id in eventos.Iniciadas) saldos.TryAdd(id, null);
        if (fila is null) return saldos;
        var paresUnicos = eventos is null ? null : fila.Values.Where(s => s is { Turnos: > 0 })
            .GroupBy(s => (s.Entrada, s.Saida)).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
        foreach (var (chave, s) in fila)
        {
            if (Identidade(chave) is not { } id || s is not { Inicios: > 0 }) continue;
            saldos.TryAdd(id, null);
            if (s.Turnos < 1) continue;
            var par = (s.Entrada, s.Saida);
            if (s.SaldoVinculado)
            {
                var salvo = new TokensDaSessao(s.Entrada, s.Saida, s.Cache);
                if (salvo.Valido) Incorporar(saldos, id, salvo);
            }
            else if (eventos is not null && eventos.Iniciadas.Contains(id) && paresUnicos!.Contains(par) &&
                     eventos.Turnos.GetValueOrDefault(par) is { } turno && (turno.Id is null || turno.Id == id))
                Incorporar(saldos, id, turno.Saldo);
        }
        return saldos;
    }

    sealed class EventosDeConsumo
    {
        internal HashSet<Guid> Iniciadas { get; } = [];
        internal Dictionary<(long, long), (TokensDaSessao Saldo, Guid? Id)?> Turnos { get; } = [];

        internal void Ler(string linha)
        {
            if (!linha.Contains("thread.started") && !linha.Contains("turn.completed")) return;
            try
            {
                var opcoes = new JsonDocumentOptions { AllowDuplicateProperties = false };
                if (JsonNode.Parse(linha, documentOptions: opcoes) is not JsonObject item ||
                    item["Tipo"]?.ToString() is not ("thread.started" or "turn.completed") ||
                    item["Detalhe"] is not JsonValue v || !v.TryGetValue<string>(out var texto) ||
                    JsonNode.Parse(texto, documentOptions: opcoes) is not JsonObject detalhe ||
                    detalhe["type"]?.ToString() != item["Tipo"]?.ToString()) return;
                if (detalhe["type"]!.ToString() == "thread.started")
                {
                    if (Identidade(detalhe["thread_id"]?.ToString()) is { } id) Iniciadas.Add(id);
                    return;
                }
                if (TokensDaSessao.Ler(detalhe["usage"] as JsonObject) is not { } saldo) return;
                var par = (saldo.Entrada, saldo.Saida);
                var informado = Identidade(detalhe["thread_id"]?.ToString());
                if (detalhe.ContainsKey("thread_id") && informado is null) return;
                // Dois turnos com o mesmo par não identificam um único processo.
                if (!Turnos.TryAdd(par, (saldo, informado))) Turnos[par] = null;
            }
            catch (JsonException) { } // Linha interrompida ou truncada.
        }
    }

    // O monitor consulta o histórico várias vezes. Guarde apenas os números e
    // identidades dos eventos legados, nunca o texto dos logs ou dos processos.
    static readonly Dictionary<string, (DateTime Data, long Bytes, EventosDeConsumo Eventos)> eventosAntigos = new();

    static EventosDeConsumo? LerEventosDeConsumo(string arquivo)
    {
        try
        {
            var f = new FileInfo(arquivo);
            if (!f.Exists || (f.Attributes & FileAttributes.ReparsePoint) != 0 || f.Length > 54L * 1024 * 1024) return null;
            lock (eventosAntigos)
                if (eventosAntigos.TryGetValue(f.FullName, out var c) && c.Data == f.LastWriteTimeUtc && c.Bytes == f.Length)
                    return c.Eventos;
            var eventos = new EventosDeConsumo();
            using var fluxo = new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var leitor = new StreamReader(fluxo);
            while (leitor.ReadLine() is { } linha) eventos.Ler(linha);
            lock (eventosAntigos)
            {
                if (eventosAntigos.Count >= 32) eventosAntigos.Clear();
                eventosAntigos[f.FullName] = (f.LastWriteTimeUtc, f.Length, eventos);
            }
            return eventos;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
