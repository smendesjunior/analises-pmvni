using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

/// <summary>Cada seção produz um recorte do formulário dirigido do grupo.
/// A síntese tem campos próprios e não pode mudar os exames ou as conclusões.</summary>
internal static class RespostaDeSecao
{
    static string Chave(int n) => n.ToString(CultureInfo.InvariantCulture);

    static Dictionary<int,int[]> Leituras(int grupo, JsonArray ocorrencias, int[] secoes)
    {
        // O plano já confere cada ID, o dono e a faixa de seções. A ocorrência
        // compartilhada fica com a seção de menor número. As demais vêm antes.
        _ = RespostaDoGrupo.EsquemaDeSessao(grupo,ocorrencias,secoes,porSecao:true);
        var dependencias = secoes.ToDictionary(n=>n,_=>new HashSet<int>());
        foreach (var o in ocorrencias.Where(o=>(int)o!["grupo_dono"]! == grupo))
        {
            var numeros = o!["secoes"]!.AsArray().Select(v=>(int)v!).Order().ToArray();
            dependencias[numeros[0]].UnionWith(numeros.Skip(1));
        }
        return dependencias.ToDictionary(p=>p.Key,p=>secoes.Where(p.Value.Contains).ToArray());
    }

    internal static int[] Dependencias(int grupo, int secao, JsonArray ocorrencias, int[] secoes) =>
        Leituras(grupo,ocorrencias,secoes).GetValueOrDefault(secao)
            ?? throw new InvalidDataException($"A seção {secao} não pertence ao grupo {grupo}.");

    internal static int[] Ordem(int grupo, JsonArray ocorrencias, int[] secoes)
    {
        var plano = Leituras(grupo,ocorrencias,secoes);
        var ordem = new List<int>();
        void Visitar(int n)
        {
            if (ordem.Contains(n)) return;
            foreach (var outra in plano[n]) Visitar(outra);
            ordem.Add(n);
        }
        foreach (var n in secoes) Visitar(n);
        return ordem.ToArray();
    }

    internal static JsonObject Esquema(int grupo, int secao, JsonArray ocorrencias, int[] secoes)
    {
        var campos = RespostaDoGrupo.EsquemaDeSessao(grupo,ocorrencias,secoes,porSecao:true)["properties"]!;
        var chave = Chave(secao);
        if (campos["por_secao"]!["properties"]![chave] is not JsonObject leitura)
            throw new InvalidDataException($"A seção {secao} não pertence ao grupo {grupo}.");
        var parte = new JsonObject
        {
            ["por_secao"] = RespostaDoGrupo.Objeto(new JsonObject { [chave]=leitura.DeepClone() }),
            ["evidencias_usadas"] = campos["evidencias_usadas"]!.DeepClone(),
            ["pecas_usadas"] = campos["pecas_usadas"]!.DeepClone()
        };
        var obrigatorias = new JsonObject();
        if (campos["por_ocorrencia"]?["properties"] is JsonObject todas)
            foreach (var (id,no) in todas)
                if ((int)no!["properties"]!["secao"]!["enum"]![0]! == secao)
                    obrigatorias[id] = no.DeepClone();
        if (obrigatorias.Count > 0) parte["por_ocorrencia"] = RespostaDoGrupo.Objeto(obrigatorias);
        parte["conclusoes"] = campos["conclusoes"]!.DeepClone();
        // Só a consolidação de G15 admite o ID e a seção do item de origem.
        if (grupo != 15 || secao != 28)
            parte["conclusoes"]!["items"]!["properties"]!["secao"] = leitura["properties"]!["numero"]!.DeepClone();
        return RespostaDoGrupo.Objeto(parte);
    }

    internal static JsonObject? EsquemaDeSintese(int grupo)
    {
        var campos = RespostaDoGrupo.EsquemaDeSessao(grupo)["properties"]!;
        var sintese = new JsonObject();
        foreach (var k in new[] { "blocos_especiais_json","complementar_json","apoio_json" })
            if (campos[k] is JsonNode campo) sintese[k] = campo.DeepClone();
        if (grupo == 1)
            sintese["blocos_especiais_json"]!["properties"]!["historico_reanalise"]!["description"] =
                "Objeto de histórico em texto JSON. Preencha arquivo com o título da fonte examinada. Se a busca não localizar despacho, " +
                "use em arquivo o título descritivo 'Busca nos anexos selecionados', pendencias vazia e sem_pendencias com as peças, páginas e limitações da busca. " +
                "Não deixe arquivo vazio. Uma prancha anterior por si só não é despacho.";
        return sintese.Count == 0 ? null : RespostaDoGrupo.Objeto(sintese);
    }

    internal static string Orientacao(int grupo, int secao, JsonArray ocorrencias, int[] secoes)
    {
        var plano = Leituras(grupo,ocorrencias,secoes);
        var formulario = Esquema(grupo,secao,ocorrencias,secoes);
        var pedido = $"Examine apenas a seção {secao} do grupo {grupo}. Não delegue nem grave fichas. " +
            $"Em por_secao use a chave {secao} e numero {secao}. Localize a leitura ou busca em evidencia. " +
            "Em provas vincule só IDs reais da matriz usados nesta seção. Repita-os em evidencias_usadas e indique os nomes exatos em pecas_usadas. " +
            "ANALISADO exige provas e exame concluido ou com_lacunas. Neste último caso explicite lacunas. " +
            "Use inaplicavel com NÃO APLICÁVEL justificado ou sem_vista com NÃO VERIFICÁVEL, prova da busca no anexo e lacuna documental. " +
            "Se a leitura ficou incompleta, use impedimento_tecnico. Não invente prova ou resultado. ";
        foreach (var outra in plano[secao])
            pedido += $"Antes de decidir confronte também a leitura da seção {outra} e suas fontes. ";
        foreach (var (dono,_) in plano.Where(p=>p.Value.Contains(secao)))
            pedido += $"Registre o que sustenta a decisão compartilhada da seção {dono}, sem duplicar a ocorrência. ";
        if (formulario["properties"]!["por_ocorrencia"]?["properties"] is JsonObject obrigatorias)
            pedido += $"Em por_ocorrencia decida uma vez cada ID obrigatório ({string.Join(", ",obrigatorias.Select(p=>p.Key))}). " +
                "Preserve ID, seção, fato, critério, evidência, anexo, página e local. Em provas use apenas IDs da seção cujo campo ocorrencia na matriz identifique essa mesma ocorrência. " +
                "Ao menos uma dessas provas deve coincidir com arquivo, página e recorte da fonte. ";
        pedido += "Use conclusoes só para achados extras com IDs próprios. Sem extras, envie a lista vazia.";
        if (grupo == 15 && secao == 28)
            pedido += " Preserve o ID e a seção do principal consolidado. Use OF-LACUNAS só para lacunas documentais reais na seção 28 com NAO_COMPROVADO.";
        return pedido;
    }

    internal static void Validar(int grupo, int secao, JsonArray ocorrencias, int[] secoes, JsonObject resposta)
    {
        var esquema = Esquema(grupo,secao,ocorrencias,secoes);
        RespostaDoGrupo.ConferirParte(grupo,esquema,resposta,ocorrencias,secao);
    }

    internal static JsonObject Reunir(int grupo, JsonArray ocorrencias, int[] secoes,
        IReadOnlyDictionary<int,JsonObject> respostas, JsonObject? sintese = null)
    {
        var esperado = RespostaDoGrupo.EsquemaDeSessao(grupo,ocorrencias,secoes,porSecao:true);
        if (respostas.Count != secoes.Length || secoes.Any(n=>!respostas.ContainsKey(n)))
            throw new InvalidDataException($"O grupo {grupo} requer exatamente uma resposta por seção do plano.");
        var extras = EsquemaDeSintese(grupo);
        if (extras is not null && sintese is not null)
            RespostaDoGrupo.ConferirParte(grupo,extras,sintese,null,null);
        else if (extras is not null || sintese is { Count: > 0 })
            throw new InvalidDataException($"Confira os campos da síntese do grupo {grupo}.");

        var porSecao = new JsonObject();
        var porOcorrencia = new JsonObject();
        var outras = new JsonArray();
        var unidas = sintese?.DeepClone().AsObject() ?? new JsonObject();
        var usadas = new JsonArray();
        var pecas = new JsonArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var arquivos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in secoes)
        {
            var r = respostas[n];
            // Antes de reunir as listas: uma prova declarada por outra seção
            // não pode completar o vínculo que falta nesta resposta.
            Validar(grupo,n,ocorrencias,secoes,r);
            var chave = Chave(n);
            porSecao[chave] = r["por_secao"]![chave]!.DeepClone();
            if (r["por_ocorrencia"] is JsonObject of)
                foreach (var (id,valor) in of) porOcorrencia.Add(id,valor!.DeepClone());
            foreach (var extra in r["conclusoes"]!.AsArray()) outras.Add(extra!.DeepClone());
            foreach (var id in r["evidencias_usadas"]!.AsArray())
                if (ids.Add((string)id!)) usadas.Add(id!.DeepClone());
            foreach (var nome in r["pecas_usadas"]!.AsArray())
                if (arquivos.Add((string)nome!)) pecas.Add(nome!.DeepClone());
        }
        unidas["por_secao"] = porSecao;
        if (porOcorrencia.Count > 0) unidas["por_ocorrencia"] = porOcorrencia;
        unidas["evidencias_usadas"] = usadas;
        unidas["pecas_usadas"] = pecas;
        unidas["conclusoes"] = outras;
        RespostaDoGrupo.ConferirParte(grupo,esperado,unidas,ocorrencias,null);
        return unidas;
    }
}

internal static partial class RespostaDoGrupo
{
    static void ValidarFontesDaResposta(JsonObject resposta)
    {
        if (resposta["evidencias_usadas"]!.AsArray().Any(id =>
                !Regex.IsMatch(id!.GetValue<string>(), @"\A[a-z][a-z0-9_.-]{0,99}\z", RegexOptions.CultureInvariant) ||
                id.GetValue<string>() == "constructor") ||
            resposta["pecas_usadas"]!.AsArray().Any(p => string.IsNullOrWhiteSpace(p!.GetValue<string>())))
            throw new InvalidDataException("Confira os IDs de evidência e as peças usadas.");
    }

    internal static void ConferirParte(int grupo, JsonObject esquema, JsonObject resposta, JsonArray? ocorrencias, int? secao)
    {
        try
        {
            if (!Conforme(resposta,esquema))
                throw new InvalidDataException(secao is int n ? $"Confira as chaves, números e IDs da seção {n}." :
                    $"Confira os campos do formulário do grupo {grupo}.");
            if (ocorrencias is null) return; // Conteúdo dos blocos será validado na decodificação, com o ID real da execução.
            ValidarFontesDaResposta(resposta);
            var copia = resposta.DeepClone().AsObject();
            ReunirRespostas(grupo,copia,esquema["properties"]!.AsObject(),ocorrencias,porSecao:true);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in copia["conclusoes"]!.AsArray())
                if (!ids.Add((string)c!["id"]!))
                    throw new InvalidDataException("Conclusão com ID repetido no grupo. Preserve um único registro por achado.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidDataException("Confira o formulário de leitura e as chaves do grupo.",e);
        }
    }
}
