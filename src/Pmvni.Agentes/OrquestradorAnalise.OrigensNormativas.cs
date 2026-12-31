using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    // O caminho local só vai ao recibo da matriz, nunca ao contexto da IA.
    // A consulta vincula a versão da fonte à seção, sem afirmar aplicabilidade.
    internal sealed class OrigensNormativas
    {
        readonly Dictionary<string, (string Versao, string Caminho)> caminhos = new(StringComparer.Ordinal);
        readonly Dictionary<string, JsonObject> referencias = new(StringComparer.Ordinal);
        string? divergente;

        internal void Anotar(JsonObject retorno)
        {
            var referencia = TextoProva(retorno["modo"]) == "licenciada" && TextoProva(retorno["situacao"]) == "LACUNA";
            if (TextoProva(retorno["id"]) is not { } id || TextoProva(retorno["sha256_norma"]) is not { } versao ||
                !HashDoMonitorValido(versao) || !HashDoMonitorValido(TextoProva(retorno["sha256"])) ||
                TextoProva(retorno[referencia ? "caminho_indice" : "caminho_pdf"]) is not { } arquivo ||
                !Path.IsPathFullyQualified(arquivo) ||
                !string.Equals(Path.ChangeExtension(Path.GetFileName(arquivo), ".pdf"), TextoProva(retorno["arquivo"]),
                    StringComparison.OrdinalIgnoreCase)) return;
            if (caminhos.TryGetValue(id, out var outra) && outra.Versao != versao) divergente = id;
            caminhos[id] = (versao, arquivo);
            if (referencia) referencias[id] = retorno;
        }

        internal JsonArray Recibos(int secao, JsonObject pacote)
        {
            if (divergente != null)
                throw new InvalidDataException($"A versão de {divergente} mudou durante a consulta da seção {secao}.");
            var recibos = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            void Incluir(string id, JsonObject fonte, IEnumerable<JsonObject> consultas)
            {
                // Execuções antigas usam uma cópia do plugin anterior, sem o hash da extração.
                if (TextoProva(fonte["sha256_norma"]) is not { } versao) return;
                if (!caminhos.TryGetValue(id, out var origem) || origem.Versao != versao)
                    throw new InvalidDataException($"Falta a origem da versão consultada de {id}.");
                if (!recibos.TryGetValue(id, out var recibo))
                    recibos[id] = recibo = new JsonObject {
                        ["secao"] = secao, ["id"] = id, ["arquivo"] = fonte["arquivo"]!.DeepClone(),
                        ["caminho_pdf"] = origem.Caminho, ["sha256"] = fonte["sha256"]!.DeepClone(),
                        ["sha256_norma"] = versao, ["vigencia"] = fonte["vigencia"]?.DeepClone(),
                        ["dispositivos"] = new JsonArray()
                    };
                foreach (var consulta in consultas)
                {
                    var tipo = new[] { "artigo", "anexo", "item", "termo" }.FirstOrDefault(consulta.ContainsKey);
                    if (tipo is null || consulta["trechos"] is not JsonArray trechos) continue;
                    var paginas = trechos.OfType<JsonObject>().Select(t => InventarioVisual.Inteiro(t["pagina"]))
                        .Where(p => p > 0).Distinct().Order().Select(p => (JsonNode)p).ToArray();
                    if (paginas.Length == 0) continue;
                    recibo["dispositivos"]!.AsArray().Add(new JsonObject {
                        ["tipo"] = tipo, ["consulta"] = consulta[tipo]!.DeepClone(), ["paginas"] = new JsonArray(paginas)
                    });
                }
            }
            foreach (var (id, dados) in pacote["normas"] as JsonObject ?? [])
                if (dados is JsonObject fonte) Incluir(id, fonte, (pacote["dispositivos"] as JsonArray ?? [])
                    .OfType<JsonObject>().Where(d => TextoProva(d["norma"]) == id));
            foreach (var (id, dados) in pacote["pesquisa_da_ia"]?["fontes"] as JsonObject ?? [])
                if (dados is JsonObject fonte) Incluir(id, fonte, (fonte["consultas"] as JsonArray ?? []).OfType<JsonObject>());
            foreach (var (id, referencia) in referencias)
            {
                // A passagem de referência sem texto a cópia disponível também reabre a seção.
                Incluir(id, referencia, []);
                recibos[id].Remove("caminho_pdf");
                recibos[id]["modo"] = "licenciada";
                recibos[id]["caminho_indice"] = caminhos[id].Caminho;
            }
            return new JsonArray(recibos.Values.ToArray());
        }
    }

    internal static void ConferirVersoesNormativas(JsonObject matriz)
    {
        var versoes = new Dictionary<string, (string Versao, int Grupo)>(StringComparer.Ordinal);
        foreach (var grupo in (matriz["grupos"] as JsonArray ?? []).OfType<JsonObject>())
        foreach (var fonte in (grupo["normas_consultadas"] as JsonArray ?? []).OfType<JsonObject>())
        {
            int n = InventarioVisual.Inteiro(grupo["id"]);
            if (TextoProva(fonte["id"]) is not { } id || TextoProva(fonte["sha256_norma"]) is not { } versao ||
                !HashDoMonitorValido(versao)) throw new InvalidDataException($"Recibo normativo incompleto em G{n}.");
            if (versoes.TryGetValue(id, out var outra) && outra.Versao != versao)
                throw new InvalidDataException($"G{outra.Grupo} e G{n} consultaram versões distintas de {id}. Retome para rever os grupos afetados.");
            versoes[id] = (versao, n);
        }
    }
}
