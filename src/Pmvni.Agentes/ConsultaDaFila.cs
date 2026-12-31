using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Imoveis;

namespace Pmvni.Agentes;

/// <summary>Reconcilia a decisão do próprio G2 com o retorno de ConsultaParaAnalise.
/// O número da escolha é a posição nesta lista, nunca o índice da feição no mapa.</summary>
internal static class ConsultaDaFila
{
    static readonly string[] Buscas = ["nome_e_identificadores", "bci", "endereco", "inscricao", "geometria"];
    static readonly string[] Chaves = ["inscricao", "bci", "nome", "documento", "endereco", "bairro", "geometria", "unidade"];
    static readonly Regex Documento = new(@"(?<!\d)(?:\d{3}\.?\d{3}\.?\d{3}-?\d{2}|\d{2}\.?\d{3}\.?\d{3}/?\d{4}-?\d{2})(?!\d)");

    static string Ler(JsonNode? no) => no is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
    static bool Preenchido(string s) => s.ToLowerInvariant() is not ("" or "-" or "—" or "…" or "none" or "null");
    static bool Prova(string s) => Preenchido(s) && !Regex.IsMatch(s,
        @"^(?:ok|sim|n[aã]o|n/?a|indispon[ií]vel|pendente|ausente|a confirmar|sem prova|n[aã]o (?:foi )?(?:verificad[ao]|confirmad[ao]|comprovad[ao]|conferid[ao]))[.!]?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static string Chave(string valor) => Inscricoes.Normalizar(valor) ?? valor;
    static int Indice(JsonNode? no) => no is JsonValue v && v.TryGetValue<int>(out int n) ? n : -1;
    static bool Sim(JsonNode? no) => no is JsonValue v && v.TryGetValue<bool>(out bool b) && b;
    static JsonArray ListaDe(IEnumerable<string> valores) => new(valores.Select(s => (JsonNode)s).ToArray());
    static JsonObject Texto() => new() { ["type"] = "string" };
    static JsonObject Lista(JsonObject itens) => new() { ["type"] = "array", ["items"] = itens };
    static JsonObject Objeto(params string[] nomes) => Fechado(new JsonObject(nomes.Select(n =>
        new KeyValuePair<string, JsonNode?>(n, Texto()))));
    static JsonObject Fechado(JsonObject campos) => new()
    {
        ["type"] = "object", ["properties"] = campos, ["required"] = ListaDe(campos.Select(p => p.Key)),
        ["additionalProperties"] = false
    };

    // Liste só chaves e medidas que a consulta devolve. Pastas, tentativas de
    // abertura e qualquer dado alheio à seleção ficam fora do pedido e da ficha.
    static JsonObject Resumo(JsonObject resultado)
    {
        var situacao = Ler(resultado["situacao"]);
        var lista = new JsonArray();
        var resumo = new JsonObject { ["situacao"] = situacao, ["candidatos"] = lista };
        if (situacao == "INDISPONIVEL" && Preenchido(Ler(resultado["motivo"])) &&
            resultado["candidatos"] is null or JsonArray { Count: 0 })
        {
            resumo["motivo"] = Ler(resultado["motivo"]);
            return resumo;
        }
        if (situacao != "CONSULTADA" || resultado["candidatos"] is not JsonArray { Count: <= 25 } opcoes ||
            !Preenchido(Ler(resultado["fonte"])))
            throw new InvalidDataException("Retorno da consulta territorial ausente ou incompatível.");

        resumo["fonte"] = Ler(resultado["fonte"]);
        if (resultado["origemBase"]?.ToString() == "kit") resumo["fonte"] = Ler(resultado["fonte"]) + " (cópia do kit)";
        if (resultado["incompletas"] is JsonArray { Count: > 0 } parciais)
            resumo["cobertura_incompleta"] = ListaDe(parciais.Select(Ler).Where(s => Enum.GetValues<Camada>().Any(c => FontesQgis.Rotulo(c) == s)));
        var contagens = new JsonObject();
        if (resultado["buscas"] is JsonObject buscas)
            foreach (var nome in new[] { "nomes", "identificadores", "nomeEDocumento", "enderecos", "inscricoes", "bcisPorCodigoReduzido", "trechosDaVia" })
                if (Indice(buscas[nome]) >= 0) contagens[nome] = Indice(buscas[nome]);
        resumo["buscas"] = contagens;
        if (resultado["camadas"] is JsonObject camadas)
            resumo["camadas"] = ListaDe(new[] { "lotes", "logradouros", "zoneamento" }.Where(n => Sim(camadas[n])));

        var indices = new HashSet<int>();
        foreach (var opcao in opcoes)
        {
            if (opcao is not JsonObject lote || lote["chaves"] is not JsonObject chaves ||
                Indice(lote["feicao"]) < 0 || !indices.Add(Indice(lote["feicao"])))
                throw new InvalidDataException("Faltam chaves ou a feição não identifica uma única opção da consulta.");
            var positivas = ListaDe(Chaves.Where(k => Sim(chaves[k])));
            var item = new JsonObject
            {
                ["numero"] = lista.Count + 1, ["feicao"] = Indice(lote["feicao"]), ["chaves"] = positivas
            };
            if (Preenchido(Ler(lote["inscricao"]))) item["inscricao"] = Ler(lote["inscricao"]);
            if (lote["unidades"] is JsonArray { Count: > 0 } unidades)
                item["unidades"] = new JsonArray(unidades.OfType<JsonObject>()
                    .Where(u => Inscricoes.Normalizar(Ler(u["inscricao"])) is not null && Enum.TryParse<VinculoMapa>(Ler(u["vinculo"]), out _))
                    .Select(u => (JsonNode)new JsonObject { ["inscricao"] = Inscricoes.Formatar(Ler(u["inscricao"])), ["vinculo"] = Ler(u["vinculo"]) }).ToArray());
            foreach (var campo in new[] { "area", "distanciaDaVia" })
                if (lote[campo] is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number)
                    item[campo] = v.DeepClone();
            lista.Add(item);
        }
        return resumo;
    }

    internal static JsonObject Esquema(JsonObject resultado) => Formulario(Resumo(resultado));

    static JsonObject Formulario(JsonObject resumo)
    {
        int n = resumo["candidatos"]!.AsArray().Count;
        JsonArray decisoes = Ler(resumo["situacao"]) == "INDISPONIVEL" ? new("SEM_ACESSO")
            : n == 0 ? new("SEM_CANDIDATO") : new("CANDIDATO", "CONFIRMADO", "SEM_CANDIDATO");
        return Fechado(new JsonObject
        {
            ["resultado"] = new JsonObject { ["type"] = "string", ["enum"] = decisoes },
            ["numero"] = new JsonObject { ["type"] = "integer", ["enum"] = new JsonArray(Enumerable.Range(0,n+1).Select(i => (JsonNode)i).ToArray()) },
            ["chaves"] = Lista(new JsonObject { ["type"] = "string", ["enum"] = ListaDe(Chaves) }),
            ["motivo"] = Texto(), ["evidencia"] = Texto(), ["vinculo_documental"] = Texto(), ["poligonal"] = Texto(),
            ["limitacao"] = Texto(), ["buscas"] = Objeto(Buscas), ["subtitulo"] = Texto(),
            ["dados"] = Lista(Objeto("rotulo", "valor")), ["obs_mapa"] = Lista(Objeto("texto", "fonte"))
        });
    }

    internal static string Pedido(JsonObject resultado) => $"""
        G2, complete só a localização no formulário. Não grave arquivos. Confronte busca-g02.json com as peças, a matriz e o retorno abaixo. Reaproveite fontes, dados úteis e limitações da ficha anterior. Sem CPF/CNPJ, nomes de terceiros ou caminhos.
        Para cada busca informe resultado ou lacuna. Zero acertos não prova que a chave constava nas peças. Em motivo justifique o vínculo ou a ausência de seleção. Em evidencia localize peça e página ou fonte da lacuna.
        Escolha pelo numero da lista (1 em diante) e cite em chaves só coincidências verificadas da opção. CANDIDATO exige limitacao com o que falta confirmar. CONFIRMADO exige provas distintas em vinculo_documental e poligonal. Nome, inscrição isolada, área ou proximidade da via não bastam. geometria é só um filtro aproximado. Deixe vazia cada prova ausente.
        Sem opção distinguível use SEM_CANDIDATO, ou SEM_ACESSO só se INDISPONIVEL. Nos dois casos use numero 0, chaves e obs_mapa vazias e explique a limitacao sem repetir o motivo. Preencha dados com pelo menos três campos documentados, inclusive lacunas. Em obs_mapa só incidências demonstradas com fonte, senão []. O Editor obtém a feição e inscrição do retorno. Se citar a inscrição numérica, use o rótulo Inscrição em dados.
        {Resumo(resultado).ToJsonString()}
        """;

    static bool Conforme(JsonNode? no, JsonNode formulario)
    {
        if (formulario["enum"] is JsonArray opcoes && !opcoes.Any(o => JsonNode.DeepEquals(o,no))) return false;
        return Ler(formulario["type"]) switch
        {
            "object" => no is JsonObject obj && formulario["properties"] is JsonObject campos &&
                obj.Count == campos.Count && campos.All(p => Conforme(obj[p.Key],p.Value!)),
            "array" => no is JsonArray a && a.All(v => Conforme(v,formulario["items"]!)),
            "integer" => Indice(no) >= 0,
            "string" => no is JsonValue v && v.TryGetValue<string>(out var s) && !Documento.IsMatch(s),
            _ => false
        };
    }

    static void ProtegerEscolha(JsonObject? anterior, JsonObject? opcao, string decisao)
    {
        if (anterior is null || Ler(anterior["situacao"]) != "CONSULTADA" || Ler(anterior["modalidade"]) == "RELATORIO_PDF" ||
            Ler(anterior["resultado"]) is not ("CANDIDATO" or "CONFIRMADO")) return;
        var indice = Indice(anterior["feicao"]);
        var inscricoes = new[] { Ler(anterior["inscricao"]), Ler((anterior["feicao_cartografica"] as JsonObject)?["inscricao"]) }
            .Where(Preenchido).ToArray();
        if (indice < 0 && inscricoes.Length == 0) return;

        if (opcao is null || Ler(anterior["resultado"]) != decisao || indice >= 0 && indice != Indice(opcao["feicao"]) ||
            inscricoes.Any(i => Chave(i) != Chave(Ler(opcao["inscricao"]))))
            throw new InvalidDataException("A decisão conflita com uma escolha já registrada. Reexaminar o vínculo no grupo 2.");
    }

    // A inscrição municipal também pode ter 14 dígitos sem máscara. Só neste
    // campo e com a chave exata da feição selecionada use o formato municipal.
    static string? ValorDaFicha(JsonObject campo, JsonObject? lote)
    {
        var rotulo = Ler(campo["rotulo"]).ToLowerInvariant();
        var valor = Ler(campo["valor"]);
        if (rotulo is "feição" or "feicao" or "feição cartográfica")
            return valor == lote?["feicao"]?.ToString() ? valor : null;
        if (rotulo is not ("inscrição" or "inscricao" or "inscrição imobiliária" or "inscrição municipal")) return valor;
        var inscricao = Ler(lote?["inscricao"]);
        if (!Preenchido(inscricao)) return valor;
        if (valor != inscricao && (!Regex.IsMatch(valor, @"^[0-9. -]+$") || Chave(valor) != Chave(inscricao))) return null;
        return Inscricoes.Formatar(inscricao);
    }

    // Uma ficha anterior pode incluir matrícula, observações e um relatório
    // territorial anexado mesmo quando a tentativa de acesso havia falhado.
    static JsonArray Ficha(JsonArray dados, JsonObject? anterior, JsonObject? lote)
    {
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ficha = new JsonArray();
        void Adicionar(JsonNode? item, bool novo)
        {
            if (item is JsonObject campo)
            {
                var rotulo = Ler(campo["rotulo"]);
                if (!novo && rotulo.ToLowerInvariant() is "mapa" or "situação" or "situação da consulta" or "consulta" or "qgis") return;
                var valor = novo ? Ler(campo["valor"]) : ValorDaFicha(campo,lote) ?? "";
                if (Preenchido(rotulo) && Preenchido(valor) && !Documento.IsMatch(rotulo) && !Documento.IsMatch(valor) && usados.Add(rotulo))
                {
                    ficha.Add(new JsonObject { ["rotulo"] = rotulo, ["valor"] = valor });
                    return;
                }
            }
            if (novo) throw new InvalidDataException("Confira os rótulos e valores da ficha de localização.");
        }
        foreach (var item in dados) Adicionar(item,true);
        if (anterior?["dados"] is JsonArray preservados)
            foreach (var item in preservados) Adicionar(item,false);
        if (ficha.Count < 3) throw new InvalidDataException("Faltam campos documentados na ficha de localização.");
        return ficha;
    }

    static void Preservar(JsonObject? anterior, JsonObject atual)
    {
        if (anterior is null) return;
        foreach (var campo in new[] { "limitacoes", "lacunas", "observacoes", "evidencias" })
            if (anterior[campo] is JsonNode valor && !Documento.IsMatch(valor.ToJsonString()) &&
                (Preenchido(Ler(valor)) || valor is JsonArray lista && lista.All(v => Preenchido(Ler(v)))))
                atual[campo] = valor.DeepClone();
        if (Ler(anterior["situacao"]) == "CONSULTADA" && atual["buscas"] is JsonObject novas)
        {
            var origem = new JsonObject();
            foreach (var chave in Buscas)
                foreach (var campo in new[] { "buscas_anteriores", "buscas" })
                {
                    var s = Ler((anterior[campo] as JsonObject)?[chave]);
                    if (Preenchido(s) && !Documento.IsMatch(s) && s != Ler(novas[chave])) origem[chave] = s;
                }
            if (origem.Count > 0) atual["buscas_anteriores"] = origem;
        }
    }

    static JsonObject? Relatorio(JsonObject? anterior)
    {
        if (anterior?["relatorio"] is not JsonObject r) return null;
        var arquivo = Ler(r["arquivo"]);
        var hash = Ler(r["sha256"]);
        if (Path.IsPathRooted(arquivo) || arquivo.Contains(':') || arquivo.Split('/','\\').Contains("..") ||
            !arquivo.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase) || !Regex.IsMatch(hash,"^[0-9a-f]{64}$") ||
            r["paginas"] is not JsonArray { Count: > 0 } paginas || paginas.Any(p => Indice(p) < 1))
            throw new InvalidDataException("A referência ao relatório territorial anexado precisa de conferência.");
        return new JsonObject { ["arquivo"] = arquivo, ["sha256"] = hash, ["paginas"] = paginas.DeepClone() };
    }

    internal static (JsonObject Consulta, JsonObject Localizacao) Aplicar(JsonObject resultado, JsonObject resposta,
        string idExecucao, JsonObject? anterior, JsonObject? localizacao)
    {
        if (string.IsNullOrWhiteSpace(idExecucao) || new[] { anterior, localizacao }.Any(o =>
            o?.ContainsKey("id_execucao") == true && Ler(o["id_execucao"]) != idExecucao))
            throw new InvalidDataException("A localização pertence a outra execução.");

        var resumo = Resumo(resultado);
        int n = Indice(resposta["numero"]);
        var opcoes = resumo["candidatos"]!.AsArray();
        var escolhido = n > 0 && n <= opcoes.Count ? opcoes[n-1]!.AsObject() : null;
        if (escolhido is not null && resposta["dados"] is JsonArray)
        {
            resposta = resposta.DeepClone().AsObject();
            foreach (var campo in resposta["dados"]!.AsArray().OfType<JsonObject>())
                campo["valor"] = ValorDaFicha(campo,escolhido)
                    ?? throw new InvalidDataException("A identificação da ficha diverge da opção indicada. Distinga a inscrição documental pelo rótulo da peça.");
        }
        if (!Conforme(resposta,Formulario(resumo)))
            throw new InvalidDataException("Confira os campos do formulário territorial e omita documentos pessoais.");
        string Campo(string nome) => Ler(resposta[nome]);
        var decisao = Campo("resultado");
        bool mapa = escolhido is not null;
        bool confirmado = decisao == "CONFIRMADO";
        var chaves = resposta["chaves"]!.AsArray();
        var obs = resposta["obs_mapa"]!.AsArray();
        var buscas = resposta["buscas"]!.AsObject();
        if (mapa != (decisao is "CONFIRMADO" or "CANDIDATO") || mapa != (chaves.Count > 0) ||
            chaves.Any(chave => !escolhido!["chaves"]!.AsArray().Any(k => JsonNode.DeepEquals(k,chave))) ||
            !mapa && obs.Count != 0 || obs.Any(o => !Preenchido(Ler(o!["texto"])) || !Preenchido(Ler(o["fonte"]))))
            throw new InvalidDataException("A seleção, as chaves ou as observações não correspondem ao retorno territorial.");

        ProtegerEscolha(anterior,escolhido,decisao);
        if (!Preenchido(Campo("motivo")) || !Preenchido(Campo("evidencia")) || !Preenchido(Campo("subtitulo")) ||
            !confirmado && !Preenchido(Campo("limitacao")) || Buscas.Any(k => !Preenchido(Ler(buscas[k]))))
            throw new InvalidDataException("Fundamente a seleção ou lacuna, cite as peças e registre cada busca.");
        if (confirmado && !VinculoComprovado(escolhido!, resposta))
            throw new InvalidDataException("A confirmação exige vínculo documental e conferência da poligonal do lote.");

        string fonte = Ler(resumo["situacao"]) == "CONSULTADA" ? Ler(resumo["fonte"]) : "Consulta à base territorial municipal";
        var consulta = new JsonObject
        {
            ["id_execucao"] = idExecucao, ["situacao"] = Ler(resumo["situacao"]), ["resultado"] = decisao, ["fonte"] = fonte,
            ["buscas"] = buscas.DeepClone(), ["chaves"] = chaves.DeepClone(),
            ["candidatos"] = new JsonArray(opcoes.Select(o => (JsonNode)new JsonObject
                { ["feicao"] = o!["feicao"]!.DeepClone(), ["chaves"] = o["chaves"]!.DeepClone() }).ToArray())
        };
        Preservar(anterior,consulta);
        if (resultado["identidadeBase"] is { } identidade && Regex.IsMatch(identidade.ToString(), "^[0-9A-Fa-f]{64}$"))
            consulta["identidade_base"] = identidade.DeepClone();
        if (resumo["cobertura_incompleta"] is { } parciais) consulta["cobertura_incompleta"] = parciais.DeepClone();
        if (Relatorio(anterior) is { } relatorio) consulta["relatorio"] = relatorio;
        foreach (var chave in new[] { "motivo","evidencia","vinculo_documental","poligonal","limitacao" })
            if (Preenchido(Campo(chave))) consulta[chave] = Campo(chave);
        if (resumo["motivo"] is { } falha) consulta["motivo_indisponibilidade"] = falha.DeepClone();
        // Sem mapa, o gerador acrescenta o motivo e a evidência ao texto.
        string texto = mapa ? string.Join(" ",new[] { Campo("motivo"), Campo("limitacao") }.Where(Preenchido).Distinct())
            : Campo("limitacao");
        var loc = new JsonObject
        {
            ["situacao"] = confirmado ? "CONFIRMADO" : "A_CONFIRMAR",
            ["subtitulo"] = Campo("subtitulo"), ["texto"] = texto, ["fonte"] = fonte + ". " + Campo("evidencia"),
            ["dados"] = Ficha(resposta["dados"]!.AsArray(),localizacao,escolhido)
        };
        Preservar(localizacao,loc);
        if (escolhido is not null)
        {
            consulta["feicao"] = escolhido["feicao"]!.DeepClone();
            if (escolhido["unidades"] is { } unidades) consulta["unidades"] = unidades.DeepClone();
            if (escolhido["inscricao"] is { } inscricao) consulta["inscricao"] = inscricao.DeepClone();
            loc["origem_grafica"] = "mapa_nativo";
            var linhas = obs.DeepClone().AsArray();
            if ((localizacao?["obs_mapa"] as JsonObject)?["linhas"] is JsonArray anteriores)
                foreach (var linha in anteriores.OfType<JsonObject>())
                    if (Preenchido(Ler(linha["texto"])) && Preenchido(Ler(linha["fonte"])) &&
                        Conforme(linha,Objeto("texto","fonte")) && !linhas.Any(l => JsonNode.DeepEquals(l,linha)))
                        linhas.Add(linha.DeepClone());
            if (linhas.Count > 0) loc["obs_mapa"] = new JsonObject { ["linhas"] = linhas };
        }
        else loc["sem_mapa"] = new JsonObject { ["motivo"] = Campo("motivo"), ["evidencia"] = Campo("evidencia") };
        return (consulta,loc);
    }

    // Coincidências da busca, mesmo únicas, não conferem o vínculo documental nem as divisas.
    internal static bool VinculoComprovado(JsonObject lote, JsonObject? decisao)
    {
        var documento = Ler(decisao?["vinculo_documental"]);
        var poligonal = Ler(decisao?["poligonal"]);
        return Prova(documento) && Prova(poligonal) && !documento.Equals(poligonal, StringComparison.OrdinalIgnoreCase)
            && decisao?["chaves"] is JsonArray chaves && chaves.Any(k => Ler(k) is "inscricao" or "bci" or "endereco" or "unidade")
            && double.TryParse(lote["area"]?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out double area)
            && double.IsFinite(area) && area > 0;
    }
}
