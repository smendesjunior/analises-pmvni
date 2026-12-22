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
            itens.All(i => HashDoMonitorValido(TextoProva(i.Value))) && blocos.All(b => HashDoMonitorValido(TextoProva(b.Value))) &&
            MarcosDeFormaValidos(o, itens)
                ? o : null;
    }

    static bool MarcosDeFormaValidos(JsonObject marcos, JsonObject itens)
    {
        if (!marcos.ContainsKey("itens_forma") && !marcos.ContainsKey("provas")) return true;
        foreach (var chave in new[] { "itens_forma", "provas" })
            if (marcos[chave] is not JsonObject mapa || mapa.Count != itens.Count ||
                itens.Any(i => !HashDoMonitorValido(TextoProva(mapa[i.Key])))) return false;
        return true;
    }

    // A classificação vem do conferidor, sem repetir o processamento de texto no relógio.
    // Cada diferença bruta só pode estar em uma das duas listas. Uma prova alterada
    // continua em "alterados" e exige uma referência de lote para a versão atual.
    static bool ComparacaoDoMonitor(JsonObject anterior, JsonObject atual, JsonObject versao,
        JsonObject baseItens, JsonObject itens, out HashSet<string> forma)
    {
        static bool Lista(JsonObject v, string nome, HashSet<string> ids)
        {
            if (!v.ContainsKey(nome)) return true; // Conferidor anterior.
            if (v[nome] is not JsonArray lista) return false;
            foreach (var item in lista)
                if (TextoProva(item) is not { } id || !ids.Add(id)) return false;
            return true;
        }
        forma = new(StringComparer.Ordinal);
        var rever = new HashSet<string>(StringComparer.Ordinal);
        var provas = new HashSet<string>(StringComparer.Ordinal);
        if (!MarcosDeFormaValidos(atual, itens) || !Lista(versao, "alterados", rever) ||
            !Lista(versao, "somente_forma", forma) || !Lista(versao, "provas_alteradas", provas) ||
            rever.Overlaps(forma) || !provas.IsSubsetOf(rever)) return false;
        foreach (var id in forma)
        {
            if (TextoProva(atual["dados_sha256"]) == TextoProva(anterior["dados_sha256"]) ||
                atual["itens_forma"] is not JsonObject comparaveis || !itens.ContainsKey(id) || !baseItens.ContainsKey(id) ||
                TextoProva((anterior["itens_forma"] ?? baseItens)[id]) != TextoProva(comparaveis[id]) ||
                anterior["provas"] is JsonObject antigas && TextoProva(antigas[id]) != TextoProva(atual["provas"]?[id]))
                return false;
        }
        rever.UnionWith(forma);
        var diferencas = itens.Where(i => TextoProva(baseItens[i.Key]) != TextoProva(i.Value))
            .Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        if (anterior["provas"] is JsonObject antigasProvas && atual["provas"] is JsonObject novasProvas)
            foreach (var (chave, assinatura) in novasProvas)
                if (antigasProvas.ContainsKey(chave) && TextoProva(antigasProvas[chave]) != TextoProva(assinatura))
                {
                    if (!diferencas.Contains(chave) && !provas.Contains(chave)) return false;
                    diferencas.Add(chave);
                }
        return rever.SetEquals(diferencas);
    }

    // Preserve o conteúdo integral de cada prova, inclusive metadados e listas.
    // Ordene apenas as chaves dos objetos para ignorar a ordem da serialização.
    static JsonNode? OrdenarProva(JsonNode? no) => no switch
    {
        JsonObject o => new JsonObject(o.OrderBy(p=>p.Key,StringComparer.Ordinal)
            .Select(p=>KeyValuePair.Create(p.Key,OrdenarProva(p.Value)))),
        JsonArray a => new JsonArray(a.Select(OrdenarProva).ToArray()),
        _ => no?.DeepClone()
    };

    // Marcos antigos com provas usam a ordem de serialização original.
    static bool ProvasOrdenadas(JsonObject? marco) =>
        marco?["provas_ordenadas"] is JsonValue valor && valor.TryGetValue<bool>(out var ordenar) && ordenar;

    static string? ProvaDeForma(JsonArray? provas, JsonArray? vinculos, string id,
        JsonNode? item, string? hashAtual, string hashBase, bool ordenar, bool verificarLegado = false)
    {
        static JsonObject? Unico(JsonArray? linhas, string id)
        {
            var encontrados = linhas?.OfType<JsonObject>().Where(i => TextoProva(i["id"]) == id).Take(2).ToArray();
            return encontrados is { Length: 1 } ? encontrados[0] : null;
        }
        var prova = Unico(provas, id);
        var vinculo = Unico(vinculos, id);
        if (vinculo is null || prova?["auditado"] is not JsonValue a || !a.TryGetValue<bool>(out var ok) ||
            !ok || TextoProva(prova["evidencia"]) is null) return null;
        if (verificarLegado && (vinculo["auditado"] is not JsonValue aval || !aval.TryGetValue<bool>(out var confirmado) ||
            !confirmado || new[] { "evidencia", "fonte", "recorte", "original_reaberto" }
                .Any(k => !JsonNode.DeepEquals(prova[k], vinculo[k])))) return null;
        JsonNode? Valor(JsonNode? no) => ordenar ? OrdenarProva(no) : no;
        return HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(new
        {
            item,
            hashAtual,
            hashBase,
            prova = Valor(prova),
            evidencia = Valor(vinculo["evidencia"]),
            fonte = Valor(vinculo["fonte"]),
            recorte = Valor(vinculo["recorte"])
        }));
    }

    // O conferidor calcula a referência de cada item. Esta impressão local só
    // detecta se os insumos dessa leitura mudaram desde então, sem executar Node
    // no monitor e sem invalidar provas quando o gerador sincroniza o visto.
    static string? InsumosDoMonitor(string pasta, string id, JsonObject? matriz, JsonObject? c, JsonObject? prioridades,
        out JsonArray? conferidos, bool separarPrioridades = false)
    {
        conferidos = null;
        if (c?["itens"] is not JsonArray vinculos || TextoProva(c["id_execucao"]) != id ||
            matriz?["grupos"] is not JsonArray grupos || TextoProva(matriz["id_execucao"]) != id ||
            prioridades is null && File.Exists(Path.Combine(pasta, "prioridades.json"))) return null;
        conferidos = vinculos;
        static IEnumerable<object> Achados(JsonArray origem) => origem.OfType<JsonObject>()
            .SelectMany(g => (g["achados"] as JsonArray ?? []).OfType<JsonObject>().Select(a => (object)new
            {
                grupo = g["id"],
                id = a["id"],
                secao = a["secao"],
                secoes = a["secoes"],
                fonte = a["fonte"],
                fato = a["fato"],
                criterio = a["criterio"],
                evidencia = a["evidencia"]
            }));
        var original = HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(new
        {
            vinculos = vinculos.OfType<JsonObject>().Select(i => new
            {
                id = i["id"],
                grupo = i["grupo"],
                secao = i["secao"],
                secoes = i["secoes"],
                recorte = i["recorte"]
            }),
            achados = Achados(grupos),
            anteriores = Achados(c["grupos"] as JsonArray ?? []),
            prioridades = separarPrioridades ? null : prioridades
        }));
        // Preserve o formato anterior se nenhum desses campos existia.
        var fontes = vinculos.OfType<JsonObject>().Where(i => i["fonte"] != null).Select(i => new { id = i["id"], fonte = i["fonte"] }).ToArray();
        var provas = grupos.OfType<JsonObject>().SelectMany(g => (g["achados"] as JsonArray ?? []).OfType<JsonObject>())
            .Where(a => a["provas"] != null).Select(a => new { id = a["id"], provas = a["provas"] }).ToArray();
        return fontes.Length == 0 && provas.Length == 0 ? original :
            HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(new { original, fontes, provas }));
    }

    // A assinatura exata de cada seção vem de conferirReabertura no kit. Esta
    // impressão local só detecta mudança na prova desde o último diagnóstico.
    static JsonObject? InsumosDasSecoes(JsonNode? rodada, JsonObject? auditoria, JsonObject? matriz,
        JsonArray? vinculos, JsonObject? prioridades)
    {
        if (rodada is not JsonObject r || r["secoes"] is not JsonArray { Count: >0 } secoes ||
            auditoria?["section_audit"] is not JsonArray revisao || matriz?["grupos"] is not JsonArray grupos) return null;
        var resultado = new JsonObject();
        foreach (var alvo in secoes.Select(n => n?.ToString()).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            IEnumerable<JsonObject> Selecionar(JsonArray? a) =>
                (a ?? []).OfType<JsonObject>().Where(s => s["numero"]?.ToString() == alvo);
            var itens = (vinculos ?? []).OfType<JsonObject>().Where(v => v["secao"]?.ToString() == alvo ||
                v["secoes"] is JsonArray lista && lista.Any(s => s?.ToString() == alvo));
            resultado[alvo] = HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(new
            {
                rodada, secoes = Selecionar(revisao),
                controles = alvo == "28" ? auditoria["controles_28"] : null,
                grupos = grupos.OfType<JsonObject>().Select(g => new { id = g["id"], secoes = Selecionar(g["secoes"] as JsonArray) }),
                prioridades = itens.Select(i => TextoProva(i["id"]) is string id ? prioridades?[id] : null)
            }));
        }
        return resultado;
    }

    // Mesma precedência de rodadaVigente no conferidor. Uma reabertura já arquivada
    // não volta à fila por ainda constar na cópia antiga da auditoria.
    static JsonNode? RodadaAtivaDoMonitor(JsonObject? matriz, JsonObject? auditoria, JsonObject? conferencia)
    {
        if (matriz?["auditoria_reaberta"] is { } ativa) return ativa;
        if (matriz?["ultima_reabertura_concluida"] != null && TextoProva(auditoria?["situacao"]) != "reaberta") return null;
        return auditoria?["reabrir"] ?? (conferencia?["auditoria"] is JsonObject anterior &&
            TextoProva(anterior["situacao"]) == "reaberta" ? anterior["reabrir"] : null);
    }

    internal static void RegistrarReferenciasDoMonitor(string pasta, string idExecucao, JsonObject resultado)
    {
        var atual = resultado["marcos"] as JsonObject;
        var temBase = File.Exists(Path.Combine(pasta, "marcos.json"));
        var provas = ArquivoDeProvaDoMonitor(pasta, "auditoria-final.json");
        if (!temBase && atual?["reabertura"] is not JsonObject && atual?["secoes_reabertura"] is not JsonObject &&
            !(provas?["itens"] is JsonArray linhas && linhas.OfType<JsonObject>().Any(p=>p["lote_parcial"]!=null))) return;
        var versao = resultado["versao"] as JsonObject;
        var hash = TextoProva(atual?["dados_sha256"]);
        var baseAnterior = temBase ? BaseDoMonitor(pasta, idExecucao) : atual;
        var matriz = ArquivoDeProvaDoMonitor(pasta, "matriz-evidencias.json");
        var conf = ArquivoDeProvaDoMonitor(pasta, "conferencia.json");
        var prioridades = ArquivoDeProvaDoMonitor(pasta, "prioridades.json");
        var registro = "{}";
        if (baseAnterior?["itens"] is JsonObject baseItens && TextoProva(resultado["id_execucao"]) == idExecucao &&
            TextoProva(atual?["id_execucao"]) == idExecucao && HashDoMonitorValido(hash) &&
            versao?["comparada"] is JsonValue v && v.TryGetValue<bool>(out var comparada) && comparada == temBase &&
            TextoProva(versao["dados_sha256"]) == hash && versao["alterados"] is JsonArray &&
            atual?["itens"] is JsonObject { Count: > 0 } itens &&
            itens.All(i => HashDoMonitorValido(TextoProva(i.Value))) &&
            ComparacaoDoMonitor(baseAnterior, atual, versao, baseItens, itens, out var forma) &&
            InsumosDoMonitor(pasta, idExecucao, matriz, conf, prioridades, out var vinculos, separarPrioridades:true) is { } insumos)
        {
            var dispensas = new Dictionary<string, string>(StringComparer.Ordinal);
            var observadas = new Dictionary<string, string>(StringComparer.Ordinal);
            var ordenar = ProvasOrdenadas(atual);
            var hashBase = HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(baseAnterior));
            if (TextoProva(provas?["id_execucao"]) == idExecucao)
                foreach (var (id, item) in itens)
                    if (ProvaDeForma(provas?["itens"] as JsonArray, vinculos, id, item, hash, hashBase,
                        ordenar, verificarLegado: forma.Contains(id) && baseAnterior["provas"] == null) is { } prova)
                    {
                        if (forma.Contains(id)) dispensas.Add(id, prova);
                        if (atual["provas"] is JsonObject) observadas.Add(id, prova);
                    }
            var rodada = RodadaAtivaDoMonitor(matriz, provas, conf);
            registro = JsonSerializer.Serialize(new
            {
                id_execucao = idExecucao,
                dados_sha256 = hash,
                insumos,
                itens,
                prioridades_por_item = itens.ToDictionary(i=>i.Key, i=>prioridades?[i.Key], StringComparer.Ordinal),
                provas_ordenadas = ordenar,
                somente_forma = dispensas,
                base_sha256 = hashBase,
                observadas,
                provas_alteradas = versao["provas_alteradas"],
                reabertura = atual["reabertura"],
                secoes_reabertura = atual["secoes_reabertura"],
                insumos_secoes = InsumosDasSecoes(rodada, provas, matriz, vinculos, prioridades),
                sem_base = !temBase,
                rodada_sha256 = rodada == null ? null : HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(rodada))
            });
        }
        var destino = Directory.CreateDirectory(Path.Combine(pasta, "monitor-editor"));
        if (destino.LinkTarget is null) GravarJsonChatGpt(Path.Combine(destino.FullName, ReferenciasMonitor), registro);
    }

    static JsonObject[] LotesDoMonitor(JsonObject auditoria, out bool legado)
    {
        var lotes = (auditoria["lotes"] as JsonArray ?? []).OfType<JsonObject>().ToArray();
        legado = lotes.Length == 0;
        return legado ? auditoria.Where(p => p.Key.StartsWith("lote_", StringComparison.Ordinal) &&
            p.Key.Length > 5 && p.Key[5..].All(char.IsAsciiDigit))
            .OrderBy(p => int.TryParse(p.Key.AsSpan(5), out var n) ? n : int.MaxValue)
            .Select(p => p.Value).OfType<JsonObject>().ToArray() : lotes;
    }

    // Mesmo array de strings de referenciaLote em conferir-lote.mjs. Conserve a
    // ordem original dos IDs e o UTF-8. A referência é da versão bruta.
    static string[]? ChavesDoLoteAtual(JsonObject lote, JsonObject? marco, bool legado=false, bool semReabertura=false)
    {
        if (marco?["itens"] is not JsonObject itens || TextoProva(marco["id_execucao"]) is not { } id ||
            !IdentificadorDoLote(id) || TextoProva(marco["dados_sha256"]) is not { } hash ||
            TextoProva(lote["dados_sha256"] ?? (legado ? lote["versao_conferida"] : null)) != hash ||
            lote["ids"] is not JsonArray { Count: > 0 and <= ItensPorLote } lista) return null;
        var chaves=lista.Select(TextoProva).OfType<string>().ToArray();
        if(chaves.Length!=lista.Count || chaves.Distinct(StringComparer.Ordinal).Count()!=chaves.Length ||
            !chaves.All(i=>itens.ContainsKey(i)&&IdentificadorDoLote(i)))return null;
        static string Citar(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        var pares=string.Join(",",chaves.Select(i=>!semReabertura && TextoProva((marco["reabertura"] as JsonObject)?[i]) is { } r && HashDoMonitorValido(r)
            ? $"[{Citar(i)},\"{itens[i]}\",\"{r}\"]" : $"[{Citar(i)},\"{itens[i]}\"]"));
        var referencia=$"[{Citar(id)},\"{hash}\",[{pares}]]";
        return TextoProva(lote["referencia_sha256"])==HashDoMonitor(Encoding.UTF8.GetBytes(referencia)) ? chaves : null;
    }

    // O último comprovante assinado de cada ID prevalece. Um lote anterior não pode
    // resgatar uma resposta adulterada, nem retirar a prova dos outros IDs da mesma leitura.
    static HashSet<string> PendenciasIndividuais(HashSet<string> ids, JsonObject auditoria, JsonNode? rodadaAtiva,
        JsonObject? conf, JsonObject? baseAnterior, bool exigirComprovante, bool aceitarLegado,
        JsonObject? marcoAtual, JsonObject? insumosSecoes, HashSet<string> secoesPendentes,
        Dictionary<string, JsonObject> recibos, out HashSet<string> reabertos, out bool bloqueio)
    {
        var ativas = new HashSet<string>(StringComparer.Ordinal);
        var linhas = (auditoria["itens"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(i => TextoProva(i["id"]) is { } chave && ids.Contains(chave))
            .GroupBy(i => TextoProva(i["id"])!, StringComparer.Ordinal)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single(), StringComparer.Ordinal);
        var lotes = LotesDoMonitor(auditoria, out var legado);
        void Vincular(string chave, JsonObject lote, string? assinado)
        {
            recibos[chave] = lote;
            if (!HashDoMonitorValido(assinado) || assinado != RespostaDoLote.AssinaturaDaProva(
                linhas.GetValueOrDefault(chave), TextoProva(lote["referencia_sha256"]))) ativas.Add(chave);
            else ativas.Remove(chave);
        }
        foreach (var lote in lotes)
            if (lote.ContainsKey("provas_sha256") && lote["ids"] is JsonArray chaves)
                foreach (var chave in chaves.Select(TextoProva).OfType<string>().Where(ids.Contains))
                    Vincular(chave, lote, TextoProva((lote["provas_sha256"] as JsonObject)?[chave]));
        foreach (var (chave, item) in linhas)
            if (item["lote_parcial"] is JsonObject parcial)
            {
                if (marcoAtual!=null && recibos.TryGetValue(chave,out var completo) &&
                    ChavesDoLoteAtual(completo,marcoAtual,legado)!=null && ChavesDoLoteAtual(parcial,marcoAtual)==null)
                {
                    // Uma reabertura ou prioridade pode trocar só a referência do lote.
                    // Com os mesmos dados, exija vínculo comprovado à rodada anterior.
                    var anterior = HashDoMonitorValido(TextoProva(parcial["dados_sha256"])) &&
                        HashDoMonitorValido(TextoProva(parcial["referencia_sha256"])) &&
                        parcial["ids"] is JsonArray idsParciais && idsParciais.Any(n=>TextoProva(n)==chave) &&
                        (TextoProva(parcial["dados_sha256"])!=TextoProva(marcoAtual["dados_sha256"]) ||
                         ChavesDoLoteAtual(parcial,baseAnterior)!=null ||
                         marcoAtual["reabertura"] is JsonObject && ChavesDoLoteAtual(parcial,marcoAtual,semReabertura:true)!=null);
                    if (!anterior) ativas.Add(chave);
                    continue;
                }
                Vincular(chave, parcial, parcial["ids"] is JsonArray nomes && nomes.Any(n => TextoProva(n) == chave) ?
                    TextoProva(parcial["prova_sha256"]) : null);
            }
            else if (item["lote_parcial"] != null) ativas.Add(chave);
        if (exigirComprovante) ativas.UnionWith(ids.Except(recibos.Keys));

        var vinculos = (conf?["itens"] as JsonArray ?? []).OfType<JsonObject>().Select(v => TextoProva(v["id"])).OfType<string>().ToArray();
        string? Principal(string chave) => conf?["correspondencia_ids"] is JsonObject mapa && mapa[chave] is JsonObject entrada &&
            TextoProva(entrada["principal"]) is { } alvo && alvo != chave && ids.Contains(alvo) && vinculos.Count(x => x == alvo) == 1 ? alvo : null;
        var anteriores = (baseAnterior?["itens"] as JsonObject ?? new JsonObject()).Select(p => p.Key);
        bloqueio = anteriores.Concat(vinculos).Any(i => !ids.Contains(i) && Principal(i) == null);
        foreach (var campo in new[] { "correcoes", "correcoes_necessarias" })
        {
            if (auditoria[campo] == null) continue;
            if (auditoria[campo] is not JsonArray correcoes) { bloqueio = true; continue; }
            foreach (var linha in correcoes)
            {
                if (linha is not JsonObject o) { bloqueio = true; continue; }
                if (RespostaDoLote.Resolvida(o)) continue;
                if (TextoProva(o["id"] ?? o["item"]) is not { } chave || !ids.Contains(chave) ||
                    TextoProva(o["texto"] ?? o["motivo"])?.Trim().ToLowerInvariant() is null or "-" or "—" or "…" or "none" or "null")
                    bloqueio = true;
                else ativas.Add(chave);
            }
        }
        reabertos = new(StringComparer.Ordinal);
        if (rodadaAtiva == null) return ativas;
        if (rodadaAtiva is not JsonObject rodada) { bloqueio = true; return ativas; }
        if (rodada["secoes"] != null && (rodada["secoes"] is not JsonArray secoes ||
            secoes.Any(n => n is not JsonValue v || !v.TryGetValue<int>(out var numero) || numero is < 1 or > 28))) bloqueio = true;
        if (rodada["secoes"] is JsonArray alvos)
            foreach (var n in alvos.Select(v => v?.ToString()).OfType<string>())
            {
                var assinatura = TextoProva((auditoria["secoes_reconferidas"] as JsonObject)?[n]);
                if (!HashDoMonitorValido(assinatura) ||
                    assinatura != TextoProva((marcoAtual?["secoes_reabertura"] as JsonObject)?[n]) ||
                    TextoProva(insumosSecoes?[n]) is not { } insumos ||
                    insumos != TextoProva((marcoAtual?["insumos_secoes"] as JsonObject)?[n]))
                    secoesPendentes.Add(n);
            }
        var secoesFeitas = rodada["secoes"] is JsonArray { Count: >0 } && secoesPendentes.Count == 0 && !bloqueio;
        if (rodada["secoes"] is JsonArray { Count: > 0 } && !secoesFeitas) bloqueio = true;
        if (rodada["itens"] is JsonArray revistos)
            foreach (var item in revistos)
            {
                if (TextoProva(item) is not { } chave || !IdentificadorDoLote(chave)) { bloqueio = true; continue; }
                var alvo = Principal(chave) ?? chave;
                if (ids.Contains(alvo)) reabertos.Add(alvo);
            }
        else if (rodada["itens"] != null) bloqueio = true;
        if (aceitarLegado && lotes.Length == 0 && secoesFeitas && TextoProva(auditoria["situacao"]) == "concluida")
            reabertos.Clear();
        return ativas;
    }

    static HashSet<string> PendenciasDaRemontagem(string pasta, string id, byte[] dados, string? hashAtual, HashSet<string> ids,
        JsonObject auditoria, JsonObject? matriz, JsonObject? prioridades, HashSet<string> secoesPendentes,
        HashSet<string> semAtividadeAtual, out string? versaoAnterior, out bool fechamentoBloqueado)
    {
        versaoAnterior = null;
        var temBase = File.Exists(Path.Combine(pasta, "marcos.json"));
        var baseAnterior = temBase ? BaseDoMonitor(pasta, id) : null;
        matriz ??= ArquivoDeProvaDoMonitor(pasta, "matriz-evidencias.json");
        var conf = ArquivoDeProvaDoMonitor(pasta, "conferencia.json");
        var entrada = ArquivoDeProvaDoMonitor(pasta, "entrada-editor.json");
        bool Ativa(string campo) => entrada?[campo] is JsonValue valor && valor.TryGetValue<bool>(out var ativo) && ativo;
        var exige = Ativa("leitura_por_secao_ia");
        var legadoPermitido = !exige && !Ativa("leitura_dirigida_ia") && hashAtual != null &&
            auditoria["revisao_integral"] is JsonObject selo && TextoProva(selo["id_execucao"]) == id &&
            TextoProva(selo["situacao"]) == "concluida" && TextoProva(selo["dados_sha256"]) == hashAtual;
        var recibos = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var rodada = RodadaAtivaDoMonitor(matriz, auditoria, conf);
        var diretorio = Path.Combine(pasta, "monitor-editor");
        var conferirMarco = temBase || rodada!=null ||
            auditoria["itens"] is JsonArray linhas && linhas.OfType<JsonObject>().Any(p=>p["lote_parcial"]!=null);
        var marco = conferirMarco ? ArquivoDeProvaDoMonitor(diretorio, ReferenciasMonitor) : null;
        var hash = hashAtual ?? (marco==null ? null : HashDoMonitor(dados));
        var porItem=marco?["prioridades_por_item"] as JsonObject;
        var ordenar=ProvasOrdenadas(marco);
        JsonArray? vinculos=null;
        var confiavel = marco?["itens"] is JsonObject vistos && TextoProva(marco["id_execucao"])==id &&
            hash!=null && TextoProva(marco["dados_sha256"])==hash &&
            vistos.Count==ids.Count && vistos.All(i=>ids.Contains(i.Key)&&HashDoMonitorValido(TextoProva(i.Value))) &&
            (!marco.ContainsKey("prioridades_por_item") || porItem!=null&&porItem.Count==ids.Count&&ids.All(porItem.ContainsKey)) &&
            TextoProva(marco["insumos"]) is { } insumos &&
            InsumosDoMonitor(pasta,id,matriz,conf,prioridades,out vinculos,separarPrioridades:porItem!=null)==insumos;
        var prioridadesAlteradas = confiavel && porItem!=null
            ? ids.Where(i=>!JsonNode.DeepEquals(porItem[i],prioridades?[i])).ToArray() : [];
        var insumosSecoes = confiavel ? InsumosDasSecoes(rodada, auditoria, matriz, vinculos, prioridades) : null;
        var ativas = PendenciasIndividuais(ids, auditoria, rodada, conf, baseAnterior, exige, legadoPermitido,
            confiavel ? marco : null, insumosSecoes, secoesPendentes, recibos, out var reabertos, out fechamentoBloqueado);
        ativas.UnionWith(prioridadesAlteradas);
        semAtividadeAtual.UnionWith(prioridadesAlteradas);
        semAtividadeAtual.UnionWith(reabertos);
        if (!temBase && reabertos.Count == 0) return ativas;
        if (!File.Exists(Path.Combine(diretorio, ReferenciasMonitor)) && !LerConferenciaEditor(pasta, id, null).Exigida)
        {
            ativas.UnionWith(reabertos);
            return ativas; // Execuções anteriores ao acompanhamento por referência.
        }
        if (!temBase)
        {
            if (marco?["sem_base"] is not JsonValue sem || !sem.TryGetValue<bool>(out var sim) || !sim)
            {
                ativas.UnionWith(reabertos);
                return ativas;
            }
            baseAnterior = marco;
        }
        if (!confiavel || baseAnterior?["itens"] is not JsonObject baseItens || marco?["itens"] is not JsonObject itens ||
            TextoProva(marco["base_sha256"]) is not { } hashBase || temBase && hashBase != HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(baseAnterior)))
            return ids; // A versão ainda não tem referência atual. Não some provas de outra montagem.
        var pendentes = ids.Where(i => TextoProva(itens[i]) != TextoProva(baseItens[i])).ToHashSet(StringComparer.Ordinal);
        if (marco["provas_alteradas"] is JsonArray alteradas)
            pendentes.UnionWith(alteradas.Select(TextoProva).OfType<string>().Where(ids.Contains));
        if (marco["observadas"] is JsonObject observadas)
            foreach (var (chave, prova) in observadas)
                if (ids.Contains(chave) && ProvaDeForma(auditoria["itens"] as JsonArray, vinculos, chave, itens[chave], hash, hashBase, ordenar:ordenar)
                    != TextoProva(prova)) ativas.Add(chave);
        if (marco["somente_forma"] is JsonObject dispensas)
            foreach (var (chave, prova) in dispensas)
                if (pendentes.Contains(chave) && baseItens.ContainsKey(chave) && TextoProva(prova) is { } esperado &&
                    ProvaDeForma(auditoria["itens"] as JsonArray, vinculos, chave, itens[chave], hash, hashBase, ordenar:ordenar) == esperado)
                    pendentes.Remove(chave);
        versaoAnterior = temBase ? TextoProva(baseAnterior["dados_sha256"]) : null;
        if (reabertos.Count > 0 && (rodada == null || TextoProva(marco["rodada_sha256"]) != HashDoMonitor(JsonSerializer.SerializeToUtf8Bytes(rodada)) ||
            marco["reabertura"] is not JsonObject mapa || reabertos.Any(i => !HashDoMonitorValido(TextoProva(mapa[i])))))
            ativas.UnionWith(reabertos);
        pendentes.UnionWith(reabertos);
        if (pendentes.Count == 0) return ativas;
        var lotes = LotesDoMonitor(auditoria, out var legado);
        var parciais = (auditoria["itens"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(p => p["lote_parcial"] is JsonObject).Select(p => (Lote: p["lote_parcial"]!.AsObject(), Alvo: TextoProva(p["id"])));
        foreach (var (lote, alvo) in lotes.Select(l => (Lote: l, Alvo: (string?)null)).Concat(parciais))
        {
            if (ChavesDoLoteAtual(lote,marco,legado) is { } chaves)
            {
                foreach (var chave in chaves)
                    if ((alvo == null || chave == alvo) &&
                        (recibos.TryGetValue(chave, out var ultimo) ? ReferenceEquals(ultimo, lote) : !exige))
                        pendentes.Remove(chave);
            }
        }
        pendentes.UnionWith(ativas);
        return pendentes;
    }
}
