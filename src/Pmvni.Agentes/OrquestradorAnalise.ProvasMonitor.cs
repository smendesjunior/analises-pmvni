using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    const string ReferenciasMonitor = "referencias-do-lote.json";

    static string HashDoMonitor(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    static bool HashDoMonitorValido(string? s) => s is { Length: 64 } && s.All(char.IsAsciiHexDigitLower);

    static JsonObject? ArquivoDeProvaDoMonitor(string pasta, string nome)
    {
        var f = new FileInfo(Path.Combine(pasta, nome));
        return f.Exists && f.LinkTarget is null && f.Length is > 0 and <= 50 * 1024 * 1024
            ? LerRegistroParcial(f.FullName) : null;
    }

    // A base pode ser o objeto marcos sozinho ou a saída completa de --marcos.
    static JsonObject? BaseDoMonitor(string pasta, string id)
    {
        var registro = ArquivoDeProvaDoMonitor(pasta, "marcos.json");
        var anterior = registro?["marcos"] ?? registro;
        return anterior is JsonObject o && TextoProva(o["id_execucao"]) == id &&
            HashDoMonitorValido(TextoProva(o["dados_sha256"])) &&
            o["itens"] is JsonObject itens && o["blocos"] is JsonObject blocos &&
            itens.All(i => HashDoMonitorValido(TextoProva(i.Value))) && blocos.All(b => HashDoMonitorValido(TextoProva(b.Value)))
                ? o : null;
    }

    // O conferidor calcula a referência de cada item. Esta impressão local só
    // detecta se os insumos dessa leitura mudaram desde então, sem executar Node
    // no monitor e sem invalidar provas quando o gerador sincroniza o visto.
    static string? InsumosDoMonitor(string pasta, string id, JsonObject? matriz, JsonObject? prioridades)
    {
        var c = ArquivoDeProvaDoMonitor(pasta, "conferencia.json");
        matriz ??= ArquivoDeProvaDoMonitor(pasta, "matriz-evidencias.json");
        if (c?["itens"] is not JsonArray vinculos || TextoProva(c["id_execucao"]) != id ||
            matriz?["grupos"] is not JsonArray grupos || TextoProva(matriz["id_execucao"]) != id ||
            prioridades is null && File.Exists(Path.Combine(pasta, "prioridades.json"))) return null;
        static IEnumerable<object> Achados(JsonArray origem) => origem.OfType<JsonObject>()
            .SelectMany(g => (g["achados"] as JsonArray ?? []).OfType<JsonObject>().Select(a => (object)new
            {
                grupo = g["id"], id = a["id"], secao = a["secao"], secoes = a["secoes"], fonte = a["fonte"],
                fato = a["fato"], criterio = a["criterio"], evidencia = a["evidencia"]
            }));
        return HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(new
        {
            vinculos = vinculos.OfType<JsonObject>().Select(i => new
            {
                id = i["id"], grupo = i["grupo"], secao = i["secao"], secoes = i["secoes"], recorte = i["recorte"]
            }),
            achados = Achados(grupos), anteriores = Achados(c["grupos"] as JsonArray ?? []), prioridades
        }));
    }

    internal static void RegistrarReferenciasDoMonitor(string pasta, string idExecucao, JsonObject resultado)
    {
        if (!File.Exists(Path.Combine(pasta, "marcos.json"))) return;
        var atual = resultado["marcos"] as JsonObject;
        var versao = resultado["versao"] as JsonObject;
        var hash = TextoProva(atual?["dados_sha256"]);
        var baseAnterior = BaseDoMonitor(pasta, idExecucao);
        var registro = "{}";
        if (baseAnterior?["itens"] is JsonObject baseItens && TextoProva(resultado["id_execucao"]) == idExecucao &&
            TextoProva(atual?["id_execucao"]) == idExecucao && HashDoMonitorValido(hash) &&
            versao?["comparada"] is JsonValue v && v.TryGetValue<bool>(out var comparada) && comparada &&
            TextoProva(versao["dados_sha256"]) == hash && versao["alterados"] is JsonArray alterados &&
            atual?["itens"] is JsonObject { Count: > 0 } itens &&
            itens.All(i => HashDoMonitorValido(TextoProva(i.Value))) &&
            itens.Where(i => TextoProva(baseItens[i.Key]) != TextoProva(i.Value)).Select(i => i.Key)
                .ToHashSet(StringComparer.Ordinal).SetEquals(alterados.Select(i => TextoProva(i) ?? "")) &&
            InsumosDoMonitor(pasta, idExecucao, null, ArquivoDeProvaDoMonitor(pasta, "prioridades.json")) is { } insumos)
        {
            registro = JsonSerializer.Serialize(new
            {
                id_execucao = idExecucao, dados_sha256 = hash, insumos, itens,
                base_sha256 = HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(baseAnterior))
            });
        }
        var destino = Directory.CreateDirectory(Path.Combine(pasta, "monitor-editor"));
        if (destino.LinkTarget is null) GravarJsonChatGpt(Path.Combine(destino.FullName, ReferenciasMonitor), registro);
    }

    static HashSet<string> PendenciasDaRemontagem(string pasta, string id, byte[] dados, HashSet<string> ids,
        JsonObject auditoria, JsonObject? matriz, JsonObject? prioridades)
    {
        if (!File.Exists(Path.Combine(pasta, "marcos.json"))) return [];
        var diretorio = Path.Combine(pasta, "monitor-editor");
        if (!File.Exists(Path.Combine(diretorio, ReferenciasMonitor)) && !LerConferenciaEditor(pasta, id, null).Exigida)
            return []; // Execuções anteriores ao acompanhamento por referência.
        var baseAnterior = BaseDoMonitor(pasta, id);
        var marco = ArquivoDeProvaDoMonitor(diretorio, ReferenciasMonitor);
        var hash = HashDoMonitor(dados);
        if (baseAnterior?["itens"] is not JsonObject baseItens || marco?["itens"] is not JsonObject itens ||
            TextoProva(marco["id_execucao"]) != id || TextoProva(marco["dados_sha256"]) != hash ||
            itens.Count != ids.Count || !itens.All(i => ids.Contains(i.Key) && HashDoMonitorValido(TextoProva(i.Value))) ||
            TextoProva(marco["base_sha256"]) != HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(baseAnterior)) ||
            TextoProva(marco["insumos"]) is not { } insumos || InsumosDoMonitor(pasta, id, matriz, prioridades) != insumos)
            return ids; // A versão ainda não tem referência atual. Não some provas de outra montagem.
        var pendentes = ids.Where(i => TextoProva(itens[i]) != TextoProva(baseItens[i])).ToHashSet(StringComparer.Ordinal);
        if (pendentes.Count == 0) return pendentes;
        var lotes = (auditoria["lotes"] as JsonArray ?? []).OfType<JsonObject>().ToArray();
        var legado = lotes.Length == 0;
        if (legado) lotes = auditoria.Where(p => p.Key.StartsWith("lote_", StringComparison.Ordinal) &&
            p.Key.Length > 5 && p.Key[5..].All(char.IsAsciiDigit)).Select(p => p.Value).OfType<JsonObject>().ToArray();
        foreach (var lote in lotes)
        {
            if (TextoProva(lote["dados_sha256"] ?? (legado ? lote["versao_conferida"] : null)) != hash ||
                lote["ids"] is not JsonArray { Count: > 0 and <= ItensPorLote } lista) continue;
            var chaves = lista.Select(TextoProva).OfType<string>().ToArray();
            if (chaves.Length != lista.Count || chaves.Distinct(StringComparer.Ordinal).Count() != chaves.Length ||
                !chaves.All(i => ids.Contains(i) && IdentificadorDoLote(i))) continue;
            // Mesmo array de strings de referenciaLote em conferir-lote.mjs.
            // IDs não admitem controles. Conserve a ordem original e o UTF-8.
            static string Citar(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
            var pares = string.Join(",", chaves.Select(i => $"[{Citar(i)},\"{itens[i]}\"]"));
            var referencia = $"[{Citar(id)},\"{hash}\",[{pares}]]";
            if (TextoProva(lote["referencia_sha256"]) == HashDoMonitor(Encoding.UTF8.GetBytes(referencia)))
                pendentes.ExceptWith(chaves);
        }
        return pendentes;
    }
}
