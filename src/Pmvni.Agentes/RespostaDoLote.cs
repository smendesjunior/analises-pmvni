using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

/// <summary>Recupera a resposta do auditor de itens quando a sessão não gravou seu lote.
/// O chamador confere a estabilidade da referência e vincula a sessão efetiva.</summary>
internal static class RespostaDoLote
{
    internal static JsonObject Esquema()
    {
        static JsonObject Campo(string tipo) => new() { ["type"] = tipo };
        static JsonObject Objeto(JsonObject campos) => new()
        {
            ["type"] = "object", ["properties"] = campos, ["additionalProperties"] = false,
            ["required"] = new JsonArray(campos.Select(p => (JsonNode)p.Key).ToArray())
        };
        var item = Objeto(new JsonObject
        {
            ["id"] = Campo("string"), ["registro_lido"] = Campo("boolean"), ["auditado"] = Campo("boolean"),
            ["evidencia"] = Campo("string"), ["original_reaberto"] = Campo("boolean"), ["recorte"] = Campo("string"),
            ["correcao"] = Campo("string"), ["objecao"] = Campo("string")
        });
        return Objeto(new JsonObject
        {
            ["id_execucao"] = Campo("string"), ["dados_sha256"] = Campo("string"), ["referencia_sha256"] = Campo("string"),
            ["itens"] = new JsonObject { ["type"] = "array", ["items"] = item }
        });
    }

    internal static string Orientacao() => """
        Nesta recuperação, substitua a gravação do arquivo e o resumo final por uma única resposta JSON no esquema solicitado. Não escreva arquivos. O Editor salvará a resposta e rodará o conferidor. Mantenha o exame das fontes e as duas leituras da referência antes e depois.
        Copie id_execucao da execução e dados_sha256 e referencia_sha256 de referencia_lote do conferidor. Nunca estime hashes. Devolva em itens exatamente os IDs pedidos, na mesma ordem, com um registro por ID. Não emita visto ou sessão.
        Marque registro_lido apenas após examinar o registro e original_reaberto somente se reabriu o original, indicando o recorte utilizado. Informe evidencia específica com fonte e resultado. Sem leitura, sem prova, sem reabertura obrigatória ou com divergência ainda aberta, use auditado falso. Só use auditado verdadeiro se também verificou e superou as ressalvas anteriores do ID.
        Em correcao indique o erro concreto, fonte e ajuste pedido ao grupo. Em objecao registre a divergência persistente após dois ciclos. Use texto vazio nos campos sem conteúdo. Não invente confirmações.
        """;

    static bool Conforme(JsonNode? valor, JsonNode esquema) => esquema["type"]!.GetValue<string>() switch
    {
        "object" => valor is JsonObject o && esquema["properties"] is JsonObject campos &&
            o.Count == campos.Count && campos.All(p => Conforme(o[p.Key], p.Value!)),
        "array" => valor is JsonArray a && a.All(v => Conforme(v, esquema["items"]!)),
        "boolean" => valor is JsonValue b && b.TryGetValue<bool>(out _),
        "string" => valor is JsonValue s && s.TryGetValue<string>(out _),
        _ => false
    };

    static string? Texto(JsonNode? valor) => valor is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static bool Identificador(string? s) => !string.IsNullOrWhiteSpace(s) && s == s.Trim() &&
        !s.Any(char.IsControl) && !s.Contains('\u2028') && !s.Contains('\u2029');
    static bool TemProva(string s) => s.Trim().ToLowerInvariant() is not ("" or "-" or "—" or "…" or "..." or "null" or "none");

    static JsonArray Lista(JsonObject destino, string chave)
    {
        if (!destino.ContainsKey(chave)) destino[chave] = new JsonArray();
        return destino[chave] as JsonArray ?? throw new InvalidDataException($"Lista inválida na auditoria anterior ({chave}).");
    }

    static void Registrar(JsonObject destino, string chave, string id, string texto, bool superada)
    {
        if (texto.Length == 0 && !destino.ContainsKey(chave)) return;
        var lista = Lista(destino, chave);
        var anteriores = lista.OfType<JsonObject>().Where(o => Texto(o["id"] ?? o["item"]) == id).ToArray();
        if (superada)
            foreach (var anterior in anteriores) lista.Remove(anterior);
        else if (texto.Length != 0 && !anteriores.Any(o => Texto(o["texto"] ?? o["motivo"]) == texto))
            lista.Add(new JsonObject { ["id"] = id, ["texto"] = texto });
    }

    internal static JsonObject Aplicar(string idExecucao, JsonObject? auditoriaExistente, JsonObject referenciaLote, JsonObject resposta)
    {
        if (!Identificador(idExecucao) || !Conforme(resposta, Esquema()) ||
            Texto(resposta["id_execucao"]) != idExecucao ||
            auditoriaExistente is not null && Texto(auditoriaExistente["id_execucao"]) != idExecucao)
            throw new InvalidDataException("Formato ou execução da auditoria incompatível com a resposta do lote.");

        foreach (var campo in new[] { "dados_sha256", "referencia_sha256" })
            if (Texto(referenciaLote[campo]) is not { Length: 64 } hash ||
                !hash.All(char.IsAsciiHexDigitLower) || Texto(resposta[campo]) != hash)
                throw new InvalidDataException("Versão ou referência do lote incompatível com a resposta do auditor.");
        var itens = resposta["itens"]!.AsArray();
        if (referenciaLote.Count != 3 || referenciaLote["ids"] is not JsonArray ids ||
            ids.Count is < 1 or > OrquestradorAnalise.ItensPorLote ||
            itens.Count != ids.Count)
            throw new InvalidDataException("Quantidade de itens diferente da referência ou fora do limite do lote.");

        var destino = auditoriaExistente?.DeepClone().AsObject() ?? new JsonObject { ["id_execucao"] = idExecucao };
        destino["situacao"] = "pendente";
        destino.Remove("revisao_integral");
        destino.Remove("sessao_agente");
        destino.Remove("perfil_efetivo");
        var registros = Lista(destino, "itens");
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        var completo = true;
        for (int i = 0; i < itens.Count; i++)
        {
            var item = itens[i]!.AsObject();
            var id = item["id"]!.GetValue<string>();
            if (!Identificador(id) || !vistos.Add(id) || id != Texto(ids[i]))
                throw new InvalidDataException("IDs repetidos, inválidos ou fora da ordem da referência do lote.");
            var lido = item["registro_lido"]!.GetValue<bool>();
            var auditado = item["auditado"]!.GetValue<bool>();
            var reaberto = item["original_reaberto"]!.GetValue<bool>();
            var recorte = item["recorte"]!.GetValue<string>();
            var evidencia = item["evidencia"]!.GetValue<string>();
            var correcao = item["correcao"]!.GetValue<string>().Trim();
            var objecao = item["objecao"]!.GetValue<string>().Trim();
            var divergencia = correcao.Length != 0 || objecao.Length != 0;
            var examinado = lido && TemProva(evidencia);
            if (auditado && (!examinado || divergencia) || reaberto && (!lido || !TemProva(recorte)) ||
                divergencia && !examinado)
                throw new InvalidDataException("Confirmação do auditor incompatível com a leitura, prova ou ressalva do item.");
            // A leitura preliminar com uma justificativa de pendência não encerra o lote.
            completo &= examinado && (auditado || divergencia);

            var anteriores = registros.OfType<JsonObject>().Where(o => Texto(o["id"]) == id).ToArray();
            if (anteriores.Length > 1) throw new InvalidDataException("ID do lote duplicado na auditoria anterior.");
            var registro = anteriores.FirstOrDefault() ?? new JsonObject { ["id"] = id };
            if (anteriores.Length == 0) registros.Add(registro);
            foreach (var campo in new[] { "auditado", "evidencia", "original_reaberto", "recorte" })
                registro[campo] = item[campo]!.DeepClone();
            Registrar(destino, "correcoes", id, correcao, auditado);
            Registrar(destino, "correcoes_necessarias", id, "", auditado);
            Registrar(destino, "objecoes_registradas", id, objecao, auditado);
        }
        if (completo) Lista(destino, "lotes").Add(referenciaLote.DeepClone());
        return destino;
    }
}
