using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

/// <summary>Uma resposta por grupo. O Editor fornece a identidade e os nomes de destino.
/// A análise da prova e o visto da ficha continuam com o agente.</summary>
internal static partial class RespostaDoGrupo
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
    internal static JsonObject EsquemaDeSessao(int grupo, JsonArray? ocorrencias = null, int[]? secoes = null, bool porSecao = false)
    {
        var esquema = Esquema(grupo);
        var campos = esquema["properties"]!.AsObject();
        if (porSecao && (ocorrencias is null || secoes is null))
            throw new InvalidDataException("A leitura por seção requer o catálogo e o plano do grupo.");
        if (ocorrencias is not null || secoes is not null)
            DirigirFormulario(grupo,campos,ocorrencias,secoes,porSecao);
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

    // A chave reserva espaço para cada resposta. O número e o ID continuam
    // explícitos no conteúdo, limitados à própria chave e ao plano desta sessão.
    static void DirigirFormulario(int grupo, JsonObject campos, JsonArray? ocorrencias, int[]? secoes, bool porSecaoAtiva)
    {
        if (secoes is not { Length: > 0 } || secoes.Any(n=>n is < 1 or > 28) ||
            secoes.Distinct().Count()!=secoes.Length || ocorrencias is null && grupo is not (13 or 15))
            throw new InvalidDataException("Informe o catálogo e as seções distintas do grupo.");
        static JsonObject Numero(params int[] numeros) => new()
        {
            ["type"]="integer", ["enum"]=new JsonArray(numeros.Select(n=>(JsonNode)n).ToArray())
        };
        var porSecao = new JsonObject();
        foreach (var n in secoes)
        {
            var s = campos["secoes"]!["items"]!["properties"]!.DeepClone().AsObject();
            s["numero"] = Numero(n);
            s["exame"] = Texto("concluido","com_lacunas","inaplicavel","sem_vista","impedimento_tecnico");
            s["provas"] = Lista(Texto());
            porSecao[n.ToString(System.Globalization.CultureInfo.InvariantCulture)] = Objeto(s);
        }
        campos.Remove("secoes");
        campos.Remove("auditoria");
        campos["por_secao"] = Objeto(porSecao);
        var item = campos["conclusoes"]!["items"]!.AsObject();
        // G15 pode consolidar o texto de um principal na seção do responsável.
        if (grupo != 15) item["properties"]!["secao"] = Numero(secoes);
        var porOcorrencia = new JsonObject();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var o in ocorrencias ?? [])
        {
            if (o is not JsonObject entrada || entrada["grupo_dono"] is not JsonValue d ||
                !d.TryGetValue<int>(out var dono) || dono is < 1 or > 15 ||
                entrada["id"] is not JsonValue chave || !chave.TryGetValue<string>(out var id) ||
                !Regex.IsMatch(id,@"\AOF-[A-Z0-9][A-Z0-9_-]*\z",RegexOptions.CultureInvariant) || !ids.Add(id))
                throw new InvalidDataException("Confira os IDs únicos e o grupo responsável por cada ocorrência no catálogo.");
            if (dono != grupo) continue;
            if (entrada["secoes"] is not JsonArray { Count: > 0 } permitidas ||
                permitidas.Any(v=>v is not JsonValue j || !j.TryGetValue<int>(out var n) || !secoes.Contains(n)))
                throw new InvalidDataException("Confira o ID e as seções de cada ocorrência obrigatória do grupo.");
            var numeros = permitidas.Select(v=>v!.GetValue<int>()).ToArray();
            if (numeros.Distinct().Count()!=numeros.Length)
                throw new InvalidDataException("Seção repetida em " + id + ".");
            var conclusao = item["properties"]!.DeepClone().AsObject();
            conclusao["id"] = Texto(id);
            conclusao["secao"] = porSecaoAtiva ? Numero(numeros.Min()) : Numero(numeros);
            if (porSecaoAtiva) conclusao["provas"] = Lista(Texto());
            porOcorrencia[id] = Objeto(conclusao);
        }
        if (porOcorrencia.Count > 0) campos["por_ocorrencia"] = Objeto(porOcorrencia);
        else if (grupo is not (13 or 15))
            throw new InvalidDataException($"O catálogo não identificou as ocorrências do grupo {grupo}.");
    }

    internal static IReadOnlyDictionary<string, JsonNode> DecodificarSessao(int grupo, string execucao,
        JsonObject resposta, JsonArray? ocorrencias = null, int[]? secoes = null, bool porSecao = false)
    {
        var esquema = EsquemaDeSessao(grupo,ocorrencias,secoes,porSecao);
        try
        {
            // Valide antes de reconstruir os dois campos antigos. Um campo extra,
            // ausente ou trocado não pode sumir durante a conversão.
            if (!Conforme(resposta, esquema))
                throw new InvalidDataException(secoes is null
                    ? "Confira as chaves do formulário e use texto JSON em cada atributo especial."
                    : "Confira as chaves do formulário, o número de cada seção, o ID e a seção de cada ocorrência e os atributos especiais.");
            var legado = resposta.DeepClone().AsObject();
            if (secoes is not null) ReunirRespostas(grupo,legado,esquema["properties"]!.AsObject(),ocorrencias,porSecao);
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
            return ConverterValidada(grupo, execucao, legado);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidDataException("Confira o formulário da sessão e as chaves dos atributos especiais.");
        }
    }

    // A forma já foi validada, inclusive chaves, enumerações e tipos. Reúna
    // pela ordem do roteiro, nunca pela ordem de propriedades da resposta.
    static void ReunirRespostas(int grupo, JsonObject r, JsonObject esquema, JsonArray? ocorrencias, bool porSecao)
    {
        static bool Preenchido(JsonNode? valor) => valor is JsonValue v && v.TryGetValue<string>(out var texto) &&
            texto.Trim().ToLowerInvariant() is not ("" or "-" or "—" or "…" or "..." or "null" or "none");
        var usadas = r["evidencias_usadas"]!.AsArray().Select(x=>x!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        var secoes = new JsonArray();
        var pendente = false;
        foreach (var (numero,_) in esquema["por_secao"]!["properties"]!.AsObject())
        {
            var s = r["por_secao"]![numero]!;
            var exame = s["exame"]!.GetValue<string>();
            var estado = s["estado"]!.GetValue<string>();
            var lacunas = s["lacunas"]!.AsArray();
            var coerente = exame switch
            {
                "concluido" => estado == "ANALISADO" && lacunas.Count == 0,
                "com_lacunas" => estado == "ANALISADO" && lacunas.Count > 0,
                "inaplicavel" => estado == "NÃO APLICÁVEL",
                "sem_vista" => estado == "NÃO VERIFICÁVEL" && lacunas.Count > 0,
                "impedimento_tecnico" => estado != "NÃO APLICÁVEL",
                _ => false
            };
            if (!coerente || !Preenchido(s["evidencia"]) || lacunas.Any(l=>!Preenchido(l)))
                throw new InvalidDataException($"Seção {numero}. Confira o exame, o estado e a prova ou busca localizada. Indique lacunas documentais em com_lacunas e sem_vista.");
            var provas = s["provas"]!.AsArray().Select(x=>x!.GetValue<string>()).ToArray();
            var exigeProva = estado == "ANALISADO" || porSecao && exame == "sem_vista";
            if (exigeProva && provas.Length == 0 || provas.Distinct(StringComparer.Ordinal).Count()!=provas.Length ||
                provas.Any(id=>!usadas.Contains(id)))
                throw new InvalidDataException($"Seção {numero}. Use somente IDs distintos de evidencias_usadas e indique as provas da análise.");
            pendente |= exame == "impedimento_tecnico";
            secoes.Add(s.DeepClone());
        }

        var conclusoes = new JsonArray();
        var provasDasOcorrencias = new HashSet<string>(StringComparer.Ordinal);
        if (esquema["por_ocorrencia"]?["properties"] is JsonObject obrigatorias)
            foreach (var (id,_) in obrigatorias)
            {
                var c = r["por_ocorrencia"]![id]!;
                var n = c["secao"]!.GetValue<int>().ToString(System.Globalization.CultureInfo.InvariantCulture);
                var exame = r["por_secao"]![n]!["exame"]!.GetValue<string>();
                if (c["provas"] is JsonArray vinculos)
                {
                    var locais = r["por_secao"]![n]!["provas"]!.AsArray().Select(p=>p!.GetValue<string>())
                        .ToHashSet(StringComparer.Ordinal);
                    var ids = vinculos.Select(p=>p!.GetValue<string>()).ToArray();
                    if (ids.Length == 0 && exame != "impedimento_tecnico" ||
                        ids.Distinct(StringComparer.Ordinal).Count() != ids.Length ||
                        ids.Any(p=>!locais.Contains(p) || !usadas.Contains(p)))
                        throw new InvalidDataException($"{id}. Vincule provas distintas da seção {n} também em evidencias_usadas.");
                    // A prova na matriz identifica uma única ocorrência, ainda
                    // que a mesma página ajude a examinar vários assuntos.
                    if (ids.Any(p=>!provasDasOcorrencias.Add(p)))
                        throw new InvalidDataException($"{id}. Confira na seção {n} a prova já vinculada a outra ocorrência.");
                }
                if (exame != "impedimento_tecnico" &&
                    (!Preenchido(c["fato"]) || !Preenchido(c["criterio"]) || !Preenchido(c["evidencia"]) ||
                     !Preenchido(c["fonte"]!["arquivo"]) || c["fonte"]!["pagina"] is null || !Preenchido(c["fonte"]!["local"])))
                    throw new InvalidDataException($"Confira fato, critério, evidência, arquivo, página e local da leitura ou busca de {id}.");
                if (exame == "sem_vista" && c["situacao"]!.GetValue<string>() is "ATENDE" or "NAO_ATENDE" or "DIVERGENCIA_INTERNA")
                    throw new InvalidDataException($"Confira a conclusão de {id} na seção indicada como sem_vista.");
                conclusoes.Add(c.DeepClone());
            }
        var reservados = (ocorrencias ?? []).Select(o=>o!["id"]!.GetValue<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var extra in r["conclusoes"]!.AsArray())
        {
            if (grupo != 15 && reservados.Contains(extra!["id"]!.GetValue<string>()))
                throw new InvalidDataException("Use um ID próprio no achado extra. As ocorrências pertencem ao formulário de cada responsável.");
            conclusoes.Add(extra!.DeepClone());
        }
        foreach (var c in conclusoes)
        {
            var id = c!["id"]!.GetValue<string>();
            if (!Preenchido(c["id"]) || id != id.Trim() || id.Any(char.IsControl) ||
                !Preenchido(c["titulo"]) || !Preenchido(c["verificacao"]))
                throw new InvalidDataException("Informe o identificador, título e verificação de cada conclusão.");
            if (id == "OF-LACUNAS" && (grupo != 15 || c["secao"]!.GetValue<int>() != 28 ||
                c["situacao"]!.GetValue<string>() != "NAO_COMPROVADO"))
                throw new InvalidDataException("OF-LACUNAS cabe ao grupo 15 na seção 28 com NAO_COMPROVADO.");
        }
        r.Remove("por_secao");
        r.Remove("por_ocorrencia");
        r["secoes"] = secoes;
        r["conclusoes"] = conclusoes;
        r["auditoria"] = pendente ? "pendente" : "conferida";
    }

    internal static string OrientacaoDeSessao(int grupo, bool dirigida = false)
    {
        var apoio = Apoio(grupo);
        var guia = $"O formulário completo do grupo {grupo} substitui a gravação indicada no contexto. O Editor grava e confere as fichas e o auxiliar. Não grave esses arquivos. " +
            "Preserve dados válidos. Registre provas reais na matriz. Liste em evidencias_usadas só IDs confirmados e usados e em pecas_usadas os nomes exatos. ";
        if (dirigida)
        {
            guia += "Em por_secao repita o numero da chave. Indique em evidencia o exame ou busca localizada e em provas os IDs distintos usados nessa seção. " +
                "ANALISADO exige prova e exame concluido ou com_lacunas. Neste último caso registre lacunas explícitas. " +
                "Use inaplicavel com NÃO APLICÁVEL justificado e sem_vista com NÃO VERIFICÁVEL, busca e lacuna específica. " +
                "Use impedimento_tecnico só se não terminou a leitura. Distingua trabalho incompleto de falta documental. ";
            if (grupo is not (13 or 15))
                guia += "Em por_ocorrencia responda cada chave uma vez, com o mesmo id, secao permitida, fato, critério, evidência, arquivo, página e local da consulta. ";
            guia += "Reserve conclusoes aos achados extras, sem duplicar IDs. Não invente provas.";
            if (grupo == 6) guia += " Se o modelo dispensar o diagrama, envie string vazia em diagrama.";
            if (grupo == 15) guia += " Preserve os IDs consolidados. Só use OF-LACUNAS na seção 28 com NAO_COMPROVADO quando houver lacunas documentais.";
        }
        else guia += "Justifique limitações em secoes[].evidencia e, se cabível, no conferir do item. Use auditoria conferida só após revisar todas as seções. " +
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
    internal static JsonObject Objeto(JsonObject campos) => new()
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
            "integer" => valor is JsonValue numero && numero.TryGetValue<int>(out var secao) && secao is >= 1 and <= 28 &&
                (esquema["enum"] is not JsonArray numeros || numeros.Any(o=>o!.GetValue<int>() == secao)),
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
        if (!Conforme(resposta, Esquema(grupo))) throw new InvalidDataException("Resposta do grupo fora do esquema.");
        return ConverterValidada(grupo,execucao,resposta);
    }

    static IReadOnlyDictionary<string, JsonNode> ConverterValidada(int grupo, string execucao, JsonObject resposta)
    {
        var apoio = Apoio(grupo);
        if (string.IsNullOrWhiteSpace(execucao)) throw new InvalidDataException("Execução sem identificação.");
        try
        {
            var secoes = resposta["secoes"]!.DeepClone().AsArray();
            if (secoes.Count == 0 || secoes.Select(s => s!["numero"]!.GetValue<int>()).Distinct().Count() != secoes.Count)
                throw new InvalidDataException("Seções ausentes ou repetidas.");
            ValidarFontesDaResposta(resposta);
            var achados = new JsonArray();
            var itens = new JsonArray();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var conclusao in resposta["conclusoes"]!.AsArray())
            {
                var id = conclusao!["id"]!.GetValue<string>();
                if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
                    throw new InvalidDataException("Conclusão sem ID ou com ID repetido.");
                var achado = Projetar(conclusao, DoAchado);
                if (conclusao["provas"] is JsonArray vinculos) achado["provas"] = vinculos.DeepClone();
                achados.Add(achado);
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
