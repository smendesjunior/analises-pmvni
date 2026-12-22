using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class RespostaDoGrupoTestes
{
    [Theory]
    [InlineData("""{"arquivo":"Projeto","pendencias":[{"id":"atual","situacao":"nova"}]}""",false)]
    [InlineData("""{"arquivo":"Projeto","pendencias":[],"sem_pendencias":"  "}""",false)]
    [InlineData("""{"arquivo":"Peças","pendencias":[],"sem_pendencias":"Planta e corte examinados, sem despacho para confronto."}""",true)]
    [InlineData("""{"arquivo":"Despacho","pendencias":[{"origem":"p. 2","situacao":"mantida","pendencia":"Cota","confronto":"Sem cota","evidencia":"Corte A"}],"sem_pendencias":""}""",true)]
    [InlineData("""{"arquivo":"Despacho","pendencias":[{"origem":"p. 2","situacao":"mantida","pendencia":"Cota","confronto":"Sem cota","evidencia":null}],"sem_pendencias":""}""",false)]
    public void Revisao_do_historico_exige_origem_confronto_e_prova_ou_limitacao(string json,bool esperado)
    {
        var valor = JsonNode.Parse(json)!.AsObject();
        Assert.Equal(esperado,RespostaDoGrupo.HistoricoCompleto(valor));
        Assert.Equal(esperado,RespostaDoGrupo.HistoricoCompleto(valor,true));
        valor["imprevisto"] = true;
        Assert.False(RespostaDoGrupo.HistoricoCompleto(valor,true));
        Assert.Contains("despacho anterior",RespostaDoGrupo.OrientacaoDeSessao(1));
        Assert.DoesNotContain("historico_reanalise",RespostaDoGrupo.OrientacaoDeSessao(2));
    }

    static JsonObject Sessao(int grupo, int secao = 2)
    {
        var r = Exemplo(grupo, secao);
        r.Remove("blocos_especiais_json");
        r.Remove("complementar_json");
        var props = RespostaDoGrupo.EsquemaDeSessao(grupo)["properties"]!.AsObject();
        foreach (var nome in new[] { "blocos_especiais_json", "complementar_json" })
            if (props[nome]?["properties"] is JsonObject filhos)
            {
                var objeto = new JsonObject();
                foreach (var (chave, _) in filhos) objeto[chave] = "";
                r[nome] = objeto;
            }
        return r;
    }

    [Fact]
    public void Sessao_nativa_so_solicita_os_atributos_do_grupo_em_objetos_fechados()
    {
        static void ExigirFechado(JsonObject esquema)
        {
            Assert.Equal("object", (string?)esquema["type"]);
            Assert.False((bool)esquema["additionalProperties"]!);
            Assert.Equal(esquema["properties"]!.AsObject().Select(p => p.Key),
                esquema["required"]!.AsArray().Select(n => (string?)n));
        }
        for (int grupo = 1; grupo <= 15; grupo++)
        {
            var esquema = RespostaDoGrupo.EsquemaDeSessao(grupo);
            var props = esquema["properties"]!.AsObject();
            var legado = RespostaDoGrupo.Esquema(grupo)["properties"]!.AsObject();
            var guia = RespostaDoGrupo.OrientacaoDeSessao(grupo);
            ExigirFechado(esquema);
            Assert.Equal(grupo is 1 or 2 or 5, props.ContainsKey("apoio_json"));
            Assert.Equal(grupo is 1 or 2 or 5, guia.Contains("apoio_json", StringComparison.Ordinal));
            Assert.DoesNotContain("registro_matriz", esquema.ToJsonString());
            Assert.DoesNotContain("limitacao", esquema.ToJsonString());
            Assert.Contains("evidencias_usadas", guia);
            Assert.Contains("secoes", guia);
            Assert.Contains("conclusoes", guia);
            foreach (var (chave, valor) in legado)
                if (chave is not ("blocos_especiais_json" or "complementar_json"))
                    Assert.True(JsonNode.DeepEquals(valor, props[chave]), chave);
            void Conferir(string nome, params string[] chaves)
            {
                Assert.Equal("string", (string?)legado[nome]!["type"]);
                Assert.Equal(chaves.Length > 0, props.ContainsKey(nome));
                Assert.Equal(chaves.Length > 0, guia.Contains(nome, StringComparison.Ordinal));
                if (chaves.Length == 0) return;
                var campo = props[nome]!.AsObject();
                ExigirFechado(campo);
                Assert.Equal(chaves, campo["properties"]!.AsObject().Select(p => p.Key));
                foreach (var chave in chaves)
                {
                    Assert.Equal("string", (string?)campo["properties"]![chave]!["type"]);
                    Assert.Contains(chave, guia);
                }
            }
            Conferir("blocos_especiais_json", grupo switch
            {
                1 => ["historico_reanalise"], 2 => ["localizacao"], 6 => ["indices", "diagrama"], 8 => ["iluminacao"], _ => []
            });
            Conferir("complementar_json", grupo switch
            {
                5 => ["dimension_chains"], 8 => ["opening_rule_version", "opening_calculations", "opening_totals", "door_review"],
                15 => ["checks", "consolidacao", "consolidar"], _ => []
            });
            var antigo = RespostaDoGrupo.Decodificar(grupo, "teste", Exemplo(grupo));
            var novo = RespostaDoGrupo.DecodificarSessao(grupo, "teste", Sessao(grupo));
            Assert.Equal(antigo.Keys.Order(), novo.Keys.Order());
            foreach (var (nome, dados) in antigo) Assert.True(JsonNode.DeepEquals(dados, novo[nome]), nome);
        }
    }

    [Fact]
    public void Sessao_nativa_preserva_campos_reais_sem_fabricar_ausentes_nem_alterar_a_resposta()
    {
        var r = Sessao(8, 12);
        r["blocos_especiais_json"]!["iluminacao"] = """{"fonte":"Prancha 1","ambientes":[]}""";
        var c = r["complementar_json"]!;
        c["opening_rule_version"] = "2";
        c["opening_calculations"] = """[{"environment":"Sala","counted":false}]""";
        c["opening_totals"] = "";
        c["door_review"] = """{"doors":[],"evidence":["Planta"]}""";
        var original = r.DeepClone();
        var d = RespostaDoGrupo.DecodificarSessao(8, "teste", r);
        var f = d["grupo-08.json"];
        Assert.True(JsonNode.DeepEquals(original, r));
        Assert.Equal("pendente", (string?)f["auditoria"]);
        Assert.Equal(2, (int)f["opening_rule_version"]!);
        Assert.False((bool)f["opening_calculations"]![0]!["counted"]!);
        Assert.False(f.AsObject().ContainsKey("opening_totals"));
        Assert.Equal("Planta", (string?)f["door_review"]!["evidence"]![0]);
        Assert.Equal("Prancha 1", (string?)d["itens-grupo-08.json"]["blocos"]!["iluminacao"]!["fonte"]);

        var cinco = Sessao(5, 6);
        cinco["apoio_json"] = """{"pranchas":[{"peca":"prancha.pdf"}]}""";
        cinco["complementar_json"]!["dimension_chains"] = """[{"location":"frente"}]""";
        var a = RespostaDoGrupo.DecodificarSessao(5,"teste",cinco);
        Assert.Equal("teste",(string?)a["transcricao-pranchas.json"]["id_execucao"]);
        Assert.Equal("frente",(string?)a["grupo-05.json"]["dimension_chains"]![0]!["location"]);

        var quinze = Sessao(15,28);
        quinze["complementar_json"]!["checks"] = """{"cotas":{"result":"Ausente"}}""";
        quinze["complementar_json"]!["consolidacao"] = """[{"numero":1,"evidencia":"Planta"}]""";
        var b = RespostaDoGrupo.DecodificarSessao(15,"teste",quinze);
        Assert.Equal("Ausente",(string?)b["grupo-15.json"]["secoes"]![0]!["checks"]!["cotas"]!["result"]);
        Assert.Equal("Planta",(string?)b["itens-grupo-15.json"]["consolidacao"]![0]!["evidencia"]);
    }

    [Theory]
    [InlineData(1,2,"historico_reanalise","""{"arquivo":"Fictício","pendencias":[]}""","""[{"peca":"planta.pdf","pagina":2}]""")]
    [InlineData(2,3,"localizacao","""{"texto":"A conferir","dados":[]}""","""{"fonte":"Teste","resultado":"SEM_ACESSO"}""")]
    [InlineData(6,9,"indices","""{"linhas":[{"icone":"ca","situacao":"PENDENTE"}]}""","")]
    public void Bloco_de_sessao_vira_o_mesmo_registro_que_o_legado(int grupo, int secao, string chave, string valor, string apoio)
    {
        var anterior = Exemplo(grupo,secao);
        var atual = Sessao(grupo,secao);
        anterior["blocos_especiais_json"] = new JsonObject { [chave] = JsonNode.Parse(valor) }.ToJsonString();
        atual["blocos_especiais_json"]![chave] = valor;
        if (apoio.Length > 0)
        {
            anterior["apoio_json"] = apoio;
            atual["apoio_json"] = apoio;
        }
        var esperado = RespostaDoGrupo.Decodificar(grupo, "teste", anterior);
        var saida = RespostaDoGrupo.DecodificarSessao(grupo, "teste", JsonNode.Parse(atual.ToJsonString())!.AsObject());
        Assert.Equal(esperado.Keys.Order(), saida.Keys.Order());
        foreach (var (nome, dados) in esperado) Assert.True(JsonNode.DeepEquals(dados, saida[nome]), nome);
    }

    [Fact]
    public void Sessao_nativa_recusa_campos_divergentes_antes_de_converter_e_valida_o_json_de_cada_atributo()
    {
        static void Recusar(int grupo, JsonObject resposta) =>
            Assert.Throws<InvalidDataException>(() => RespostaDoGrupo.DecodificarSessao(grupo,"teste",resposta));
        var primeiro = Sessao(1);
        primeiro["complementar_json"] = """{"registro_matriz":"extra"}""";
        Recusar(1, primeiro);
        var quinto = Sessao(5, 6);
        quinto["complementar_json"]!["dimension_chains"] = "[]";
        quinto["complementar_json"]!["limitacao"] = "extra";
        Recusar(5, quinto);
        var sexto = Sessao(6, 8);
        sexto["blocos_especiais_json"]!.AsObject().Remove("indices");
        Recusar(6, sexto);
        foreach (var invalido in new[] { "não JSON", "null", "[]", """{"a":1,"a":2}""" })
        {
            var segundo = Sessao(2,3);
            segundo["blocos_especiais_json"]!["localizacao"] = invalido;
            Recusar(2, segundo);
        }
        var oito = Sessao(8, 12);
        oito["complementar_json"]!["opening_rule_version"] = "3";
        Recusar(8,oito);
        var treze = Sessao(13,22);
        treze["perfil_efetivo"] = "forjado";
        Recusar(13,treze);
    }

    static JsonObject Exemplo(int grupo = 1, int secao = 2)
    {
        var r = new JsonObject
        {
            ["auditoria"] = "pendente",
            ["secoes"] = new JsonArray(new JsonObject
            {
                ["numero"] = secao, ["estado"] = "NÃO VERIFICÁVEL", ["evidencia"] = "Quadro ilegível na página 2.",
                ["lacunas"] = new JsonArray()
            }),
            ["evidencias_usadas"] = new JsonArray("cota_1"),
            ["pecas_usadas"] = new JsonArray("prancha.pdf"),
            ["conclusoes"] = new JsonArray(new JsonObject
            {
                ["id"] = "OF-CARIMBO", ["secao"] = secao, ["situacao"] = "NAO_COMPROVADO",
                ["fato"] = "Fato da análise.", ["criterio"] = "Critério interno.", ["titulo"] = "Identificação",
                ["verificacao"] = "Texto do relatório.", ["providencia"] = "Apresentar quadro legível.",
                ["base_legal"] = "Dispositivo citado.", ["referencia"] = "Prancha 1, quadro.",
                ["conferir"] = "Checar a leitura.", ["evidencia"] = "Página 2.",
                ["fonte"] = new JsonObject { ["arquivo"] = "prancha.pdf", ["pagina"] = 2, ["local"] = "quadro", ["recorte"] = "" }
            }),
            ["blocos_especiais_json"] = "", ["complementar_json"] = ""
        };
        if (grupo is 1 or 2 or 5) r["apoio_json"] = "";
        return r;
    }

    [Fact]
    public void Esquemas_fechados_sem_campos_opcionais_e_com_orientacao_em_todos_os_grupos()
    {
        static void Conferir(JsonObject no)
        {
            if (no["type"] is JsonArray tipos)
            {
                Assert.Equal(new[] { "integer", "null" }, tipos.Select(n => n!.ToString()));
                return;
            }
            switch (no["type"]?.ToString())
            {
                case "object":
                    Assert.False(no["additionalProperties"]!.GetValue<bool>());
                    var props = no["properties"]!.AsObject();
                    Assert.Equal(props.Select(p => p.Key).Order(), no["required"]!.AsArray().Select(n => n!.ToString()).Order());
                    foreach (var (_, filho) in props) Conferir(filho!.AsObject());
                    break;
                case "array": Conferir(no["items"]!.AsObject()); break;
                case "string": case "integer": break;
                default: Assert.Fail("Tipo de campo não previsto."); break;
            }
        }
        for (var grupo = 1; grupo <= 15; grupo++)
        {
            var esquema = RespostaDoGrupo.Esquema(grupo);
            Conferir(esquema);
            var p = esquema["properties"]!.AsObject();
            Assert.Equal(Exemplo(grupo).Select(c => c.Key).Order(), p.Select(c => c.Key).Order());
            Assert.DoesNotContain("id_execucao", esquema.ToJsonString());
            Assert.DoesNotContain("perfil_efetivo", esquema.ToJsonString());
            var guia = RespostaDoGrupo.Orientacao(grupo);
            Assert.Contains("conclusoes", guia);
            Assert.Contains("Editor", guia);
            Assert.Contains("evidencias_usadas", guia);
            Assert.Contains("Não grave", guia);
            Assert.Contains("substitui", guia);
            Assert.Contains("matriz", guia);
        }
    }

    [Fact]
    public void Preserva_as_secoes_e_ocorrencias_do_plano_real_na_serializacao_dos_quinze_grupos()
    {
        var raiz = Path.Combine(Ambiente.RaizKit, "01 - PLUGINS", "plugins", "analise-chatgpt", "skills", "analise-chatgpt", "references");
        var plano = JsonNode.Parse(File.ReadAllText(Path.Combine(raiz, "grupos.json")))!.AsArray();
        var catalogo = JsonNode.Parse(File.ReadAllText(Path.Combine(raiz, "ocorrencias-frequentes.json")))!["ocorrencias"]!.AsArray();
        Assert.Equal(15, plano.Count);
        foreach (var grupo in plano)
        {
            var n = (int)grupo!["id"]!;
            var r = Exemplo(n);
            var secoes = new JsonArray();
            foreach (var numero in grupo["secoes"]!.AsArray())
            {
                var secao = r["secoes"]![0]!.DeepClone();
                secao["numero"] = numero!.DeepClone();
                secoes.Add(secao);
            }
            r["secoes"] = secoes;
            var conclusoes = new JsonArray();
            foreach (var o in catalogo.Where(c => (int)c!["grupo_dono"]! == n))
            {
                var item = r["conclusoes"]![0]!.DeepClone();
                item["id"] = o!["id"]!.DeepClone();
                item["secao"] = o["secoes"]![0]!.DeepClone();
                conclusoes.Add(item);
            }
            r["conclusoes"] = conclusoes;
            var arquivos = RespostaDoGrupo.Decodificar(n, "teste", JsonNode.Parse(r.ToJsonString())!.AsObject());
            var ficha = arquivos[$"grupo-{n:00}.json"];
            var itens = arquivos[$"itens-grupo-{n:00}.json"]["itens"]!.AsArray();
            Assert.True(JsonNode.DeepEquals(secoes, ficha["secoes"]));
            Assert.Equal(conclusoes.Select(c => (string?)c!["id"]), itens.Select(i => (string?)i!["id"]));
            Assert.Equal(conclusoes.Select(c => (string?)c!["id"]), ficha["achados"]!.AsArray().Select(i => (string?)i!["id"]));
            Assert.Equal("pendente", (string?)ficha["auditoria"]);
        }
    }

    [Fact]
    public void Desdobra_as_conclusoes_sem_mudar_o_original_a_prova_ou_o_merito()
    {
        var r = Exemplo();
        r["blocos_especiais_json"] = """{"historico_reanalise":{"arquivo":"anterior.pdf","pendencias":[]}}""";
        r["apoio_json"] = """[{"peca":"prancha.pdf","pagina":2}]""";
        var copia = r.DeepClone();
        var dados = RespostaDoGrupo.Decodificar(1, "teste", r);
        Assert.Equal(new[] { "grupo-01.json", "inventario-pecas.json", "itens-grupo-01.json" }, dados.Keys.Order());
        var g = dados["grupo-01.json"];
        var i = dados["itens-grupo-01.json"];
        Assert.Equal("teste", g["id_execucao"]!.ToString());
        Assert.Equal("teste", i["id_execucao"]!.ToString());
        Assert.Equal(1, g["id"]!.GetValue<int>());
        Assert.Equal(1, i["grupo"]!.GetValue<int>());
        Assert.Equal("pendente", g["auditoria"]!.ToString());
        Assert.True(JsonNode.DeepEquals(r["secoes"], g["secoes"]));
        Assert.True(JsonNode.DeepEquals(r["evidencias_usadas"], g["evidencias_usadas"]));
        Assert.True(JsonNode.DeepEquals(r["pecas_usadas"], g["pecas_usadas"]));
        var a = g["achados"]![0]!.AsObject();
        var b = i["itens"]![0]!.AsObject();
        foreach (var k in new[] { "id", "secao", "situacao", "providencia", "evidencia", "fonte" })
            Assert.True(JsonNode.DeepEquals(a[k], b[k]) && JsonNode.DeepEquals(a[k], r["conclusoes"]![0]![k]), k);
        Assert.Equal("Fato da análise.", a["fato"]!.ToString());
        Assert.Equal("Texto do relatório.", b["verificacao"]!.ToString());
        Assert.Equal("anterior.pdf", i["blocos"]!["historico_reanalise"]!["arquivo"]!.ToString());
        Assert.Null(a["conferir"]);
        Assert.Null(a["titulo"]);
        Assert.Null(b["criterio"]);
        Assert.Null(b["fato"]);
        a["fonte"]!["pagina"] = 7;
        Assert.Equal(2, b["fonte"]!["pagina"]!.GetValue<int>());
        Assert.True(JsonNode.DeepEquals(copia, r));
    }

    [Fact]
    public void Sem_prova_nao_cria_vinculos_conclusoes_ou_apoio_para_substituir_o_que_ja_existe()
    {
        var r = Exemplo(2,3);
        foreach (var k in new[] { "conclusoes", "evidencias_usadas", "pecas_usadas" }) r[k] = new JsonArray();
        r["blocos_especiais_json"] = """{"localizacao":{"texto":"Busca inconclusiva."}}""";
        var dados = RespostaDoGrupo.Decodificar(2,"teste",r);
        Assert.Equal(2,dados.Count);
        var g = dados["grupo-02.json"];
        Assert.Empty(g["achados"]!.AsArray());
        Assert.Empty(g["evidencias_usadas"]!.AsArray());
        Assert.Empty(g["pecas_usadas"]!.AsArray());
        Assert.Equal("pendente",g["auditoria"]!.ToString());
        Assert.Empty(dados["itens-grupo-02.json"]["itens"]!.AsArray());
        r["apoio_json"] = """{"fonte":"base","resultado":"SEM_ACESSO"}""";
        var consulta = RespostaDoGrupo.Decodificar(2,"teste",r)["consulta-qgis.json"];
        Assert.Equal("teste", consulta["id_execucao"]!.ToString());
        Assert.Equal("SEM_ACESSO", consulta["resultado"]!.ToString());
    }

    [Fact]
    public void Distribui_so_os_blocos_de_cada_responsavel_e_os_controles_na_secao_28()
    {
        var r5 = Exemplo(5,6);
        r5["apoio_json"] = """{"pranchas":[{"peca":"prancha.pdf","pagina":1}]}""";
        r5["complementar_json"] = """{"dimension_chains":[{"location":"planta"}]}""";
        var d5 = RespostaDoGrupo.Decodificar(5,"teste",r5);
        Assert.Equal("teste",d5["transcricao-pranchas.json"]["id_execucao"]!.ToString());
        Assert.Equal("planta",d5["grupo-05.json"]["dimension_chains"]![0]!["location"]!.ToString());
        var r6 = Exemplo(6,8);
        r6["blocos_especiais_json"] = """{"indices":{"zona":"em revisão"},"diagrama":{"nota":"nota"}}""";
        Assert.NotNull(RespostaDoGrupo.Decodificar(6,"teste",r6)["itens-grupo-06.json"]["blocos"]!["indices"]);
        var r8 = Exemplo(8,12);
        r8["blocos_especiais_json"] = """{"iluminacao":{"ambientes":[]}}""";
        r8["complementar_json"] = """{"opening_rule_version":2,"opening_calculations":[],"opening_totals":[],"door_review":{"doors":[]}}""";
        var d8 = RespostaDoGrupo.Decodificar(8,"teste",r8);
        Assert.NotNull(d8["grupo-08.json"]["door_review"]);
        Assert.NotNull(d8["itens-grupo-08.json"]["blocos"]!["iluminacao"]);
        var r15 = Exemplo(15,28);
        r15["complementar_json"] = """{"checks":{"cotas":{"result":"medida pendente"}},"consolidacao":[{"numero":1,"evidencia":"planta"}],"consolidar":[]}""";
        var d15 = RespostaDoGrupo.Decodificar(15,"teste",r15);
        var g15 = d15["grupo-15.json"];
        Assert.Equal("medida pendente",g15["secoes"]![0]!["checks"]!["cotas"]!["result"]!.ToString());
        Assert.Null(g15["checks"]);
        Assert.Single(d15["itens-grupo-15.json"]["consolidacao"]!.AsArray());
    }

    [Theory]
    [InlineData("complementar_json", """{"id_execucao":"estranha"}""")]
    [InlineData("blocos_especiais_json", """{"itens":[]}""")]
    [InlineData("blocos_especiais_json", """{"historico_reanalise":{},"historico_reanalise":{}}""")]
    [InlineData("blocos_especiais_json", """{"indices":{}}""")]
    [InlineData("blocos_especiais_json", """{"../conferencia.json":{}}""")]
    [InlineData("apoio_json", """{"nome":"outra.json"}""")]
    [InlineData("apoio_json", """[null]""")]
    [InlineData("apoio_json", "texto inválido")]
    [InlineData("modelo", "forjado")]
    [InlineData("auditoria", "aprovada")]
    public void Rejeita_campos_fora_do_contrato_sem_ecoar_o_conteudo(string campo, string valor)
    {
        var r = Exemplo();
        r[campo] = valor;
        var e = Assert.Throws<InvalidDataException>(() => RespostaDoGrupo.Decodificar(1,"teste",r));
        Assert.DoesNotContain(valor,e.Message);
    }

    [Fact]
    public void Resguarda_sessao_ids_e_provas_de_substituicao_ou_duplicidade()
    {
        static void Recusar(JsonObject r) => Assert.Throws<InvalidDataException>(() => RespostaDoGrupo.Decodificar(2,"teste",r));
        var a=Exemplo(2,3);
        a["apoio_json"]="""{"id_execucao":"outra","fonte":"consulta"}""";
        Recusar(a);
        var b=Exemplo(2,3);
        b["conclusoes"]![0]!["perfil_efetivo"]="forjado";
        Recusar(b);
        var c=Exemplo(2,3);
        c["conclusoes"]!.AsArray().Add(c["conclusoes"]![0]!.DeepClone());
        Recusar(c);
        var d=Exemplo(2,3);
        d["secoes"]!.AsArray().Add(d["secoes"]![0]!.DeepClone());
        Recusar(d);
        var e=Exemplo(2,3);
        e["evidencias_usadas"]=new JsonArray("nao confirmada");
        Recusar(e);
        var f=Exemplo(2,3);
        f["conclusoes"]![0]!["fonte"]!["pagina"]=null;
        Assert.Null(RespostaDoGrupo.Decodificar(2,"teste",f)["grupo-02.json"]["achados"]![0]!["fonte"]!["pagina"]);
        Assert.Throws<ArgumentOutOfRangeException>(() => RespostaDoGrupo.Esquema(16));
        Assert.Throws<ArgumentOutOfRangeException>(() => RespostaDoGrupo.Decodificar(0,"teste",f));
    }
}
