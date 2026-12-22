using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

/// <summary>Uma resposta por grupo. O Editor fornece a identidade e os nomes de destino.
/// A análise da prova e o visto da ficha continuam com o agente.</summary>
internal static class RespostaDoGrupo
{
    static readonly string[] Comuns = ["id", "secao", "situacao", "providencia", "evidencia", "fonte"];
    static readonly string[] DoAchado = ["fato", "criterio"];
    static readonly string[] DoItem = ["titulo", "verificacao", "base_legal", "referencia", "conferir"];
    static readonly JsonDocumentOptions Estrito = new() { AllowDuplicateProperties = false };

    static string? Apoio(int grupo) => grupo switch
    {
        1 => "inventario-pecas.json",
        2 => "consulta-qgis.json",
        5 => "transcricao-pranchas.json",
        >= 1 and <= 15 => null,
        _ => throw new ArgumentOutOfRangeException(nameof(grupo))
    };

    static string[] Blocos(int grupo) => grupo switch
    {
        1 => ["historico_reanalise"], 2 => ["localizacao"], 6 => ["indices", "diagrama"],
        8 => ["iluminacao"], _ => []
    };

    static string[] Complementos(int grupo) => grupo switch
    {
        5 => ["dimension_chains"],
        8 => ["opening_rule_version", "opening_calculations", "opening_totals", "door_review"],
        15 => ["checks", "consolidacao", "consolidar"],
        _ => []
    };

    static (string Campo, string[] Chaves)[] AtributosDaSessao(int grupo) =>
        [("blocos_especiais_json", Blocos(grupo)), ("complementar_json", Complementos(grupo))];

    // Na sessão nativa as extensões são objetos fechados. Só o conteúdo de cada
    // atributo varia com o projeto. Não solicite campos de outro responsável.
    internal static JsonObject EsquemaDeSessao(int grupo)
    {
        var esquema = Esquema(grupo);
        var campos = esquema["properties"]!.AsObject();
        foreach (var (nome, chaves) in AtributosDaSessao(grupo))
        {
            if (chaves.Length == 0) { campos.Remove(nome); continue; }
            var atributos = new JsonObject();
            foreach (var chave in chaves) atributos[chave] = Texto();
            campos[nome] = Objeto(atributos);
        }
        esquema["required"] = Textos(campos.Select(p => p.Key));
        return esquema;
    }

    internal static IReadOnlyDictionary<string, JsonNode> DecodificarSessao(int grupo, string execucao, JsonObject resposta)
    {
        var esquema = EsquemaDeSessao(grupo);
        try
        {
            // Valide antes de reconstruir os dois campos antigos. Um campo extra,
            // ausente ou trocado não pode sumir durante a conversão.
            if (!Conforme(resposta, esquema))
                throw new InvalidDataException("Confira as chaves do formulário e use texto JSON em cada atributo especial.");
            var legado = resposta.DeepClone().AsObject();
            foreach (var (nome, chaves) in AtributosDaSessao(grupo))
            {
                var conteudo = new JsonObject();
                foreach (var chave in chaves)
                {
                    try
                    {
                        if (Extra(resposta[nome]!.AsObject(), chave) is { } no) conteudo.Add(chave, no);
                    }
                    catch (JsonException)
                    {
                        throw new InvalidDataException($"Confira o JSON de {nome}.{chave}. Envie só o valor desse atributo.");
                    }
                }
                legado[nome] = conteudo.Count == 0 ? "" : conteudo.ToJsonString();
            }
            return Decodificar(grupo, execucao, legado);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidDataException("Confira o formulário da sessão e as chaves dos atributos especiais.");
        }
    }

    internal static string OrientacaoDeSessao(int grupo)
    {
        var apoio = Apoio(grupo);
        var guia = $"O formulário completo do grupo {grupo} substitui a gravação indicada no contexto. O Editor grava e confere as fichas e o auxiliar. Não grave esses arquivos. " +
            "Preserve dados válidos. Registre provas reais na matriz. Liste em evidencias_usadas só IDs confirmados e usados e em pecas_usadas os nomes exatos. " +
            "Justifique limitações em secoes[].evidencia e, se cabível, no conferir do item. Use auditoria conferida só após revisar todas as seções. " +
            "Preencha cada item uma vez em conclusoes, com ID do roteiro, seção numérica, fato, critério, texto para o relatório e fonte. Use pagina null se inaplicável.";
        foreach (var (nome, chaves) in AtributosDaSessao(grupo))
            if (chaves.Length > 0) guia += $" O objeto {nome} contém somente {string.Join(", ", chaves)}.";
        if (apoio is not null)
            guia += $" Em apoio_json envie o conteúdo de {apoio} ({(grupo == 1 ? "lista" : "objeto")}) ou string vazia se já gravado.";
        if (apoio is not null || Blocos(grupo).Length + Complementos(grupo).Length > 0)
            guia += " Cada atributo especial recebe uma string com o JSON apenas de seu valor, sem repetir a chave, ou string vazia se ausente.";
        if (grupo == 1) guia += " Em historico_reanalise informe o objeto de histórico. " + InstrucaoHistorico;
        return guia;
    }

    internal const string InstrucaoHistorico =
        "Identifique se existe despacho anterior entre as peças selecionadas, conferindo as páginas pertinentes. " +
        "Use arquivo para o título e pendencias para a lista das pendências efetivamente formuladas no despacho anterior. " +
        "Em cada entrada preencha origem, situacao, pendencia, confronto e evidencia localizada em texto. " +
        "Com a lista vazia, explique em sem_pendencias quais peças examinou e o que pôde ou não confrontar. " +
        "Uma prancha antiga por si só não constitui despacho. Reserve os achados atuais para os itens da análise.";

    internal static JsonObject EsquemaHistorico() => Objeto(new JsonObject
    {
        ["arquivo"] = Texto(), ["sem_pendencias"] = Texto(),
        ["pendencias"] = Lista(Objeto(new JsonObject
        {
            ["origem"] = Texto(), ["situacao"] = Texto(), ["pendencia"] = Texto(),
            ["confronto"] = Texto(), ["evidencia"] = Texto()
        }))
    });

    internal static bool HistoricoCompleto(JsonNode? historico, bool formulario = false)
    {
        static bool Preenchido(JsonNode? v) => v is JsonValue n && n.TryGetValue<string>(out var s) &&
            !string.IsNullOrWhiteSpace(s) && s.Trim() is not ("-" or "—" or "..." or "null");
        if (historico is not JsonObject obj || (formulario && !Conforme(obj, EsquemaHistorico())) ||
            !Preenchido(obj["arquivo"]) || obj["pendencias"] is not JsonArray pendencias) return false;
        if (pendencias.Count == 0) return Preenchido(obj["sem_pendencias"]);
        string[] nomes = ["origem", "situacao", "pendencia", "confronto", "evidencia"];
        return pendencias.All(p => p is JsonObject linha && nomes.All(c => Preenchido(linha[c])));
    }

    // Subconjunto fechado: sem mapas livres, campos opcionais ou referências externas.
    static JsonArray Textos(IEnumerable<string> nomes) => new(nomes.Select(n => (JsonNode)n).ToArray());
    static JsonObject Texto(params string[] opcoes)
    {
        var campo = new JsonObject { ["type"] = "string" };
        if (opcoes.Length != 0) campo["enum"] = Textos(opcoes);
        return campo;
    }

    static JsonObject Lista(JsonNode itens) => new() { ["type"] = "array", ["items"] = itens };
    static JsonObject Objeto(JsonObject campos) => new()
    {
        ["type"] = "object", ["properties"] = campos, ["required"] = Textos(campos.Select(p => p.Key)),
        ["additionalProperties"] = false
    };

    internal static JsonObject Esquema(int grupo)
    {
        var apoio = Apoio(grupo);
        var secao = Objeto(new JsonObject
        {
            ["numero"] = new JsonObject { ["type"] = "integer" },
            ["estado"] = Texto("ANALISADO", "NÃO APLICÁVEL", "NÃO VERIFICÁVEL"),
            ["evidencia"] = Texto(), ["lacunas"] = Lista(Texto())
        });
        var conclusao = new JsonObject
        {
            ["id"] = Texto(), ["secao"] = new JsonObject { ["type"] = "integer" },
            ["situacao"] = Texto("ATENDE", "NAO_ATENDE", "NAO_COMPROVADO", "DIVERGENCIA_INTERNA", "DECISAO_DO_ANALISTA"),
            ["providencia"] = Texto(), ["evidencia"] = Texto(),
            ["fonte"] = Objeto(new JsonObject
            {
                ["arquivo"] = Texto(), ["pagina"] = new JsonObject { ["type"] = new JsonArray("integer", "null") },
                ["local"] = Texto(), ["recorte"] = Texto()
            })
        };
        foreach (var campo in DoAchado.Concat(DoItem)) conclusao[campo] = Texto();
        var campos = new JsonObject
        {
            ["auditoria"] = Texto("pendente", "conferida"),
            ["secoes"] = Lista(secao), ["evidencias_usadas"] = Lista(Texto()), ["pecas_usadas"] = Lista(Texto()),
            ["conclusoes"] = Lista(Objeto(conclusao)),
            ["blocos_especiais_json"] = Texto(), ["complementar_json"] = Texto()
        };
        if (apoio is not null) campos["apoio_json"] = Texto();
        return Objeto(campos);
    }

    // O retorno do processo nativo ainda deve obedecer à forma solicitada, inclusive
    // quando veio de uma sessão retomada. Nada fornecido pode escolher nome de arquivo.
    static bool Conforme(JsonNode? valor, JsonNode esquema)
    {
        if (esquema["type"] is JsonArray) // página, quando a prova puder ser paginada
            return valor is null || valor is JsonValue pagina && pagina.TryGetValue<int>(out var n) && n > 0;
        return esquema["type"]!.GetValue<string>() switch
        {
            "object" => valor is JsonObject obj && esquema["properties"] is JsonObject campos &&
                obj.Count == campos.Count && campos.All(p => obj.TryGetPropertyValue(p.Key, out var item) && Conforme(item, p.Value!)),
            "array" => valor is JsonArray lista && lista.All(item => Conforme(item, esquema["items"]!)),
            "integer" => valor is JsonValue numero && numero.TryGetValue<int>(out var secao) && secao is >= 1 and <= 28,
            "string" => valor is JsonValue texto && texto.TryGetValue<string>(out var s) &&
                (esquema["enum"] is not JsonArray opcoes || opcoes.Any(o => o!.GetValue<string>() == s)),
            _ => false
        };
    }

    static JsonNode? Extra(JsonObject resposta, string campo)
    {
        var s = resposta[campo]!.GetValue<string>().Trim();
        if (s.Length == 0) return null;
        return JsonNode.Parse(s, documentOptions: Estrito) ?? throw new InvalidDataException("JSON vazio em " + campo + ".");
    }

    static JsonObject Extensao(JsonObject resposta, string campo, string[] permitidos)
    {
        var no = Extra(resposta, campo);
        if (no is null) return new JsonObject();
        if (no is not JsonObject obj || obj.Any(p => !permitidos.Contains(p.Key)))
            throw new InvalidDataException("Campos incompatíveis com o grupo em " + campo + ".");
        return obj;
    }

    static JsonObject Projetar(JsonNode conclusao, string[] especificos)
    {
        var registro = new JsonObject();
        foreach (var nome in Comuns.Concat(especificos))
            registro[nome] = conclusao[nome]?.DeepClone();
        return registro;
    }

    internal static IReadOnlyDictionary<string, JsonNode> Decodificar(int grupo, string execucao, JsonObject resposta)
    {
        var apoio = Apoio(grupo);
        if (string.IsNullOrWhiteSpace(execucao)) throw new InvalidDataException("Execução sem identificação.");
        try
        {
            if (!Conforme(resposta, Esquema(grupo))) throw new InvalidDataException("Resposta do grupo fora do esquema.");
            var secoes = resposta["secoes"]!.DeepClone().AsArray();
            if (secoes.Count == 0 || secoes.Select(s => s!["numero"]!.GetValue<int>()).Distinct().Count() != secoes.Count)
                throw new InvalidDataException("Seções ausentes ou repetidas.");
            if (resposta["evidencias_usadas"]!.AsArray().Any(id =>
                    !Regex.IsMatch(id!.GetValue<string>(), @"\A[a-z][a-z0-9_.-]{0,99}\z", RegexOptions.CultureInvariant) ||
                    id.GetValue<string>() == "constructor") ||
                resposta["pecas_usadas"]!.AsArray().Any(p => string.IsNullOrWhiteSpace(p!.GetValue<string>())))
                throw new InvalidDataException("Confira os IDs de evidência e as peças usadas.");
            var achados = new JsonArray();
            var itens = new JsonArray();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var conclusao in resposta["conclusoes"]!.AsArray())
            {
                var id = conclusao!["id"]!.GetValue<string>();
                if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
                    throw new InvalidDataException("Conclusão sem ID ou com ID repetido.");
                achados.Add(Projetar(conclusao, DoAchado));
                itens.Add(Projetar(conclusao, DoItem));
            }

            var ficha = new JsonObject
            {
                ["id"] = grupo, ["id_execucao"] = execucao, ["auditoria"] = resposta["auditoria"]!.DeepClone(),
                ["secoes"] = secoes, ["achados"] = achados,
                ["evidencias_usadas"] = resposta["evidencias_usadas"]!.DeepClone(),
                ["pecas_usadas"] = resposta["pecas_usadas"]!.DeepClone()
            };
            var lista = new JsonObject { ["grupo"] = grupo, ["id_execucao"] = execucao, ["itens"] = itens };
            var blocos = Extensao(resposta, "blocos_especiais_json", Blocos(grupo));
            if (blocos.Any(p => p.Value is not JsonObject)) throw new InvalidDataException("Bloco especial inválido.");
            if (blocos.Count > 0) lista["blocos"] = blocos;
            foreach (var (nome, valor) in Extensao(resposta, "complementar_json", Complementos(grupo)))
            {
                bool valido = nome switch
                {
                    "opening_rule_version" => valor is JsonValue v && v.TryGetValue<int>(out var versao) && versao == 2,
                    "door_review" => valor is JsonObject,
                    "checks" => valor is JsonObject or JsonArray,
                    _ => valor is JsonArray a && a.All(e => e is JsonObject)
                };
                if (!valido) throw new InvalidDataException("Formato inválido em complementar_json.");
                var destino = nome switch
                {
                    "checks" => secoes.SingleOrDefault(s => s!["numero"]!.GetValue<int>() == 28)?.AsObject()
                        ?? throw new InvalidDataException("Os controles requerem a seção 28."),
                    "consolidacao" or "consolidar" => lista,
                    _ => ficha
                };
                destino.Add(nome, valor!.DeepClone());
            }

            var arquivos = new Dictionary<string, JsonNode>(StringComparer.Ordinal)
            {
                [$"grupo-{grupo:00}.json"] = ficha, [$"itens-grupo-{grupo:00}.json"] = lista
            };
            if (apoio is not null && Extra(resposta, "apoio_json") is { } auxiliar)
            {
                if (grupo == 1)
                {
                    if (auxiliar is not JsonArray inventario || inventario.Any(e => e is not JsonObject))
                        throw new InvalidDataException("Inventário inválido.");
                    if (inventario.Count > 0) arquivos.Add(apoio, inventario);
                }
                else
                {
                    if (auxiliar is not JsonObject obj ||
                        obj.ContainsKey("id_execucao") && obj["id_execucao"]?.ToString() != execucao ||
                        obj.Any(p => p.Key is "modelo" or "esforco" or "sessao_agente" or "perfil_efetivo" or "auditoria"))
                        throw new InvalidDataException("Arquivo auxiliar incompatível com a execução.");
                    if (obj.Any(p => p.Key != "id_execucao"))
                    {
                        obj["id_execucao"] = execucao;
                        arquivos.Add(apoio, obj);
                    }
                }
            }
            return arquivos;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException("Confira o JSON e as chaves da resposta do grupo.");
        }
    }

    internal static string Orientacao(int grupo)
    {
        var apoio = Apoio(grupo);
        var blocos = Blocos(grupo);
        var extras = Complementos(grupo);
        var guia = $"A resposta estruturada completa do grupo {grupo} substitui a gravação dos arquivos indicada no contexto. O Editor grava e confere a entrega, identifica a execução, a sessão e o perfil. " +
            "Não grave a ficha, os itens ou o auxiliar. Preserve os dados válidos anteriores. Registre na matriz somente o que leu e liste em evidencias_usadas só IDs confirmados e usados. " +
            "Preencha cada conclusão uma vez em conclusoes, com ID do roteiro, seção numérica, fato, critério, texto do relatório e fonte. Use pagina null se não couber. " +
            "Justifique limitações. Use auditoria conferida só após verificar todas as seções. Nos campos _json use JSON em texto, sem Markdown, ou string vazia quando não houver conteúdo.";
        if (blocos.Length > 0) guia += " Em blocos_especiais_json envie um objeto com " + string.Join(", ", blocos) + ", sem envolver em blocos.";
        if (extras.Length > 0) guia += " Em complementar_json envie um objeto com " + string.Join(", ", extras) + ".";
        if (apoio is not null) guia += $" Em apoio_json envie o conteúdo de {apoio} ({(grupo == 1 ? "lista" : "objeto")}) ou string vazia se já o gravou.";
        return guia;
    }
}
