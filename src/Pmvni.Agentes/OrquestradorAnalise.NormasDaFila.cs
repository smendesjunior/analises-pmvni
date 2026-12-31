using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    sealed record DispositivoDaFila(int Grupo, string Id, string Norma, string Tipo, string Numero)
    {
        public string[] Consulta(int inicio) => Tipo switch
        {
            "artigo" => [Norma, "art. " + Numero, inicio.ToString(CultureInfo.InvariantCulture)],
            "item" => [Norma, "--item", Numero, inicio.ToString(CultureInfo.InvariantCulture)],
            _ => [Norma, "--pagina", inicio.ToString(CultureInfo.InvariantCulture)]
        };
    }

    static readonly Regex IdDaNormaDaFila = new(
        @"\Anorma_(?<norma>[a-z][a-z0-9-]{0,60})_(?:art-(?<artigo>[1-9][0-9]{0,5}(?:-[a-z])?)|anexo-(?<anexo>[ivxlcdm]{1,10})|(?<item>[0-9]{1,2}(?:\.[0-9]{1,3}){1,5}))\z",
        RegexOptions.CultureInvariant);

    /// <summary>Trechos do kit para o próprio agente conferir. Sem antecipar gatilhos,
    /// decidir aplicabilidade ou emitir achados. O vínculo da consulta fica separado das provas documentais.</summary>
    internal static async Task<JsonObject> NormasDaFilaAsync(JsonArray ocorrencias, int[] grupos, string[] ids,
        Func<string, string[], Task<JsonObject>> script,bool porSecao=false)
    {
        const int porPedido = 4;
        int porGrupo = porSecao && grupos.Length==1 && ids.Length>0 ? porPedido : 3;
        var usadas = new int[16];
        var chamadas = 0;
        var normas = new JsonObject();
        var lacunas = new JsonArray();
        var fontes = new List<(DispositivoDaFila Pedido, JsonArray Partes, int? Proximo)>();
        var pedidos = new List<DispositivoDaFila>();
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        var alteradas = new HashSet<string>(StringComparer.Ordinal);
        var omitidos = 0;
        static string Texto(JsonNode? v) => v is JsonValue n && n.TryGetValue<string>(out var s) ? s : "";
        static int Numero(JsonNode? v) => v is JsonValue n && n.TryGetValue<int>(out var i) ? i : 0;
        static string Cortar(string s, int n) => s.Length <= n ? s : s[..(char.IsHighSurrogate(s[n-1]) ? n-1 : n)];
        static JsonArray Argumentos(string[] args) => new(args.Select(a => (JsonNode)a).ToArray());
        void Falta(string id, string motivo, string[]? consultar = null)
        {
            if (lacunas.Count >= 24) { omitidos++; return; }
            var aviso = new JsonObject { ["id"] = Cortar(id, 100), ["motivo"] = Cortar(motivo, 180) };
            if (consultar is not null) aviso["complemento"] = Argumentos(consultar);
            lacunas.Add(aviso);
        }

        foreach (var o in ocorrencias.OfType<JsonObject>())
        {
            var grupo = Numero(o["grupo_dono"]);
            var id = Texto(o["id"]);
            if (grupo is < 1 or > 15 || !grupos.Contains(grupo) || !id.StartsWith("OF-", StringComparison.Ordinal) ||
                ids.Length > 0 && !ids.Contains(id, StringComparer.Ordinal) || o["normas"] is not JsonArray referencias) continue;
            foreach (var referencia in referencias)
            {
                var chave = Texto(referencia);
                if (!vistos.Add(chave)) continue;
                var m = IdDaNormaDaFila.Match(chave);
                if (!m.Success) { Falta(id, "Referência sem dispositivo exato do catálogo."); continue; }
                var tipo = m.Groups["artigo"].Success ? "artigo" : m.Groups["anexo"].Success ? "anexo" : "item";
                pedidos.Add(new(grupo, chave, m.Groups["norma"].Value, tipo, m.Groups[tipo].Value));
            }
        }

        async Task<JsonObject?> Ler(DispositivoDaFila[] lote, params string[] consulta)
        {
            var norma = lote[0].Norma;
            if (alteradas.Contains(norma)) return null;
            var donos = lote.Select(p => p.Grupo).Distinct().ToArray();
            if (chamadas >= porPedido || donos.Any(g => usadas[g] >= porGrupo))
            {
                foreach (var p in lote) Falta(p.Id, "Consulta fora do limite deste apoio.", [norma, .. consulta]);
                return null;
            }
            chamadas++;
            foreach (var g in donos) usadas[g]++;
            JsonObject? Falha(string motivo)
            {
                foreach (var p in lote) Falta(p.Id, motivo);
                return null;
            }
            JsonObject r;
            try { r = await script("consultar-norma.mjs", [norma, .. consulta, "--cache", "."]).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or TimeoutException)
            { return Falha("Falha de leitura da norma no kit."); }
            if (Texto(r["situacao"]) != "OK")
                return Falha(Texto(r["motivo"]) is { Length: > 0 } motivo ? motivo : "Norma indisponível no kit.");
            var hash = Texto(r["sha256"]);
            var arquivo = Texto(r["arquivo"]);
            if (Texto(r["id"]) != norma || Texto(r["integridade"]) is not ("conferida" or "cache") ||
                r["sha256_norma"] != null && !HashDoMonitorValido(Texto(r["sha256_norma"])) ||
                hash.Length != 64 || !hash.All(char.IsAsciiHexDigitLower) || string.IsNullOrWhiteSpace(arquivo) ||
                arquivo.Length > 255 || arquivo.Contains('/') || arquivo.Contains('\\'))
                return Falha("Identidade ou integridade da fonte não confirmada pelo kit.");
            if (normas[norma] is JsonObject anterior)
            {
                if (Texto(anterior["sha256"]) != hash || Texto(anterior["arquivo"]) != arquivo ||
                    !JsonNode.DeepEquals(anterior["sha256_norma"], r["sha256_norma"]) ||
                    !JsonNode.DeepEquals(anterior["vigencia"], r["vigencia"]) ||
                    Texto(anterior["licenca"]) != Texto(r["licenca"]))
                {
                    // Não misture trechos sob os metadados de outra versão.
                    alteradas.Add(norma);
                    normas.Remove(norma);
                    fontes.RemoveAll(f => f.Pedido.Norma == norma);
                    foreach (var p in pedidos.Where(p => p.Norma == norma))
                        Falta(p.Id, "Versão da norma mudou durante as consultas. Confira a fonte novamente.");
                    return null;
                }
            }
            else
            {
                var fonte = new JsonObject { ["arquivo"] = arquivo, ["sha256"] = hash,
                    ["integridade"] = Texto(r["integridade"]), ["vigencia"] = r["vigencia"]?.DeepClone() };
                if (r["sha256_norma"] is { } versao) fonte["sha256_norma"] = versao.DeepClone();
                if (Texto(r["licenca"]) is { Length: > 0 } licenca) fonte["licenca"] = licenca;
                normas[norma] = fonte;
                if (r["vigencia"] is not JsonObject v || Texto(v["situacao"]) is not ("vigente" or "substituida"))
                    Falta(norma, "Vigência a confirmar no kit para a data do protocolo.");
            }
            if (r["vigencia"] is JsonObject vig && Texto(vig["situacao"]) == "substituida")
                return Falha("Fonte substituída. Confira a norma indicada pelo catálogo.");
            return r;
        }

        void Guardar(DispositivoDaFila p, JsonObject? r)
        {
            if (r is null || Texto(r["situacao"]) != "OK" || r["trechos"] is not JsonArray { Count: > 0 } trechos ||
                trechos.Any(t => t is not JsonObject parte || Numero(parte["pagina"]) < 1 || string.IsNullOrWhiteSpace(Texto(parte["texto"]))))
            {
                Falta(p.Id, Texto(r?["motivo"]) is { Length: > 0 } motivo ? motivo : "Dispositivo sem trecho ou página verificável.");
                return;
            }
            var proximo = Numero(r["proximo"]);
            if (proximo > 0 && proximo != trechos.Count || Numero(r["total_trechos"]) > trechos.Count && proximo == 0)
            { Falta(p.Id, "Paginação inconsistente. Consulte o dispositivo no kit.", p.Consulta(0)); return; }
            fontes.Add((p, trechos, proximo > 0 ? proximo : null));
        }

        // Uma passagem pelas duas leis municipais antes de repetir a mesma norma.
        var lotes = pedidos.Where(p => p.Tipo == "artigo").GroupBy(p => p.Norma)
            .SelectMany(g => g.Chunk(4).Select((lote, ordem) => (lote, ordem)))
            .OrderBy(x => x.lote[0].Norma is "codigo-obras" or "pdm" ? 0 : 1)
            .ThenBy(x => x.ordem).ThenBy(x => x.lote[0].Norma == "codigo-obras" ? 0 : 1);
        foreach (var (lote, _) in lotes)
        {
            var r = await Ler(lote, "--artigos", string.Join(',', lote.Select(p => p.Numero)));
            if (r is null) continue;
            foreach (var p in lote)
            {
                var achados = (r["artigos"] as JsonArray)?.OfType<JsonObject>()
                    .Where(a => Texto(a["consulta"]) == "art. " + p.Numero).ToArray();
                Guardar(p, achados is { Length: 1 } ? achados[0] : null);
            }
        }
        foreach (var p in pedidos.Where(p => p.Tipo == "item"))
        {
            var r = await Ler([p], "--item", p.Numero);
            if (r is not null) Guardar(p, Texto(r["item"]) == p.Numero ? r : null);
        }
        // Uma menção ao anexo no corpo da lei pode ser apenas uma remissão.
        foreach (var grupo in pedidos.Where(p => p.Tipo == "anexo").GroupBy(p => p.Norma))
        {
            var indice = await Ler(grupo.ToArray(), "--sumario");
            if (indice is null) continue;
            foreach (var p in grupo)
            {
                var titulo = "ANEXO " + p.Numero.ToUpperInvariant();
                var prefixo = titulo + " · p.";
                var paginas = (indice["sumario"] as JsonArray ?? []).Select(Texto)
                    .Where(s => s.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase))
                    .Select(s => int.TryParse(s.AsSpan(prefixo.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0)
                    .Where(n => n > 0).Distinct().ToArray();
                if (paginas.Length != 1) { Falta(p.Id, "Anexo sem página inequívoca no sumário."); continue; }
                var pagina = paginas[0];
                var r = await Ler([p], "--pagina", pagina.ToString(CultureInfo.InvariantCulture));
                if (r is null) continue;
                var linhas = Texto(r["texto"]).Split('\n');
                var ini = Array.FindIndex(linhas, l => l.Trim().Equals(titulo, StringComparison.OrdinalIgnoreCase));
                var fim = Array.FindIndex(linhas, ini + 1, l => Regex.IsMatch(l.Trim(), @"^ANEXO [IVXLCDM]+$", RegexOptions.IgnoreCase));
                if (Numero(r["pagina"]) != pagina || ini < 0 || fim == ini + 1 ||
                    string.IsNullOrWhiteSpace(string.Join('\n', linhas[(ini+1)..(fim < 0 ? linhas.Length : fim)])))
                { Falta(p.Id, "Cabeçalho ou conteúdo do anexo não localizado na página.", p.Consulta(pagina)); continue; }
                var texto = string.Join('\n', linhas[ini..(fim < 0 ? linhas.Length : fim)]);
                fontes.Add((p, new JsonArray(new JsonObject { ["pagina"] = pagina, ["texto"] = texto }), fim < 0 ? pagina + 1 : null));
            }
        }

        var resultado = new JsonObject
        {
            ["orientacao"] = pedidos.Count == 0 ? "Confira a aplicabilidade de outras fontes do kit." :
                "Confira aplicabilidade, redação vigente na data do protocolo, exceções e fonte antes de concluir. " +
                "As lacunas abaixo são da consulta. Se truncado, use complemento como argumentos de consultar-norma.mjs antes de decidir. " +
                "Confira a continuação dos anexos e a legibilidade das tabelas. Preserve avisos de licença.",
            ["consultas"] = chamadas, ["normas"] = normas, ["lacunas"] = lacunas
        };
        // Se o limite cortar um trecho, a continuação começa nesse mesmo trecho,
        // sem saltar o final da página. Cada dispositivo mantém a sua referência.
        JsonArray dispositivos = [];
        foreach (var teto in new[] { 4200, 2600, 1600, 1000, 650, 420, 270, 170, 105, 65, 40 })
        {
            dispositivos = [];
            resultado["dispositivos"] = dispositivos;
            foreach (var (p, partes, proximo) in fontes)
            {
                var trechos = new JsonArray();
                var d = new JsonObject { ["id"] = p.Id, ["norma"] = p.Norma, [p.Tipo] = p.Numero, ["trechos"] = trechos };
                var restante = teto;
                var continuar = proximo;
                for (int i = 0; i < partes.Count; i++)
                {
                    var trecho = partes[i]!;
                    var texto = Texto(trecho["texto"]);
                    if (texto.Length > restante) continuar = p.Tipo == "anexo" ? Numero(trecho["pagina"]) : i;
                    if (restante <= 0) break;
                    var parte = new JsonObject { ["pagina"] = Numero(trecho["pagina"]), ["texto"] = Cortar(texto, restante) };
                    if (Texto(trecho["redacao"]) is { Length: > 0 } redacao) parte["redacao"] = redacao;
                    trechos.Add(parte);
                    restante -= texto.Length;
                    if (restante < 0) break;
                }
                if (continuar is int inicio) { d["truncado"] = true; d["complemento"] = Argumentos(p.Consulta(inicio)); }
                dispositivos.Add(d);
            }
            if (resultado.ToJsonString().Length <= 7900) break;
        }
        while (resultado.ToJsonString().Length > 7900)
        {
            if (lacunas.Count > 0) lacunas.RemoveAt(lacunas.Count-1);
            else if (dispositivos.Count > 0) dispositivos.RemoveAt(dispositivos.Count-1);
            else if (normas.Count > 0) normas.RemoveAt(normas.Count-1);
            else break;
            omitidos++;
        }
        if (omitidos > 0) resultado["omitidos_por_limite"] = omitidos;
        return resultado;
    }
}
