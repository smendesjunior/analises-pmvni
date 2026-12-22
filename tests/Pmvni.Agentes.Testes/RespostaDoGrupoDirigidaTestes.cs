using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class RespostaDoGrupoDirigidaTestes
{
    static JsonArray Catalogo() => JsonNode.Parse("""
        [{"id":"OF-OUTRA","grupo_dono":3,"secoes":[4]},
         {"id":"OF-AREA","grupo_dono":6,"secoes":[8]},
         {"id":"OF-COEF","grupo_dono":6,"secoes":[8,9]}]
        """)!.AsArray();

    static JsonObject Item(string id, int numero) => new()
    {
        ["id"] = id, ["secao"] = numero, ["titulo"] = "Verificação fictícia",
        ["fato"] = "Fato A", ["criterio"] = "Critério B", ["evidencia"] = "Quadro na página 1.",
        ["verificacao"] = "Falta indicar a medida.", ["situacao"] = "NAO_COMPROVADO",
        ["providencia"] = "Indicar a medida.", ["base_legal"] = "", ["referencia"] = "Quadro", ["conferir"] = "",
        ["fonte"] = new JsonObject { ["arquivo"]="prancha.pdf", ["pagina"]=1, ["local"]="Quadro", ["recorte"]="" }
    };

    static JsonObject Resposta(int grupo = 6, int[]? secoes = null, JsonArray? catalogo = null)
    {
        secoes ??= [8,9];
        catalogo ??= Catalogo();
        var porSecao = new JsonObject();
        foreach (var n in secoes.Reverse())
            porSecao[n.ToString()] = new JsonObject
            {
                ["numero"]=n, ["estado"]="ANALISADO", ["evidencia"]="Página 1, vista A.",
                ["exame"]="concluido", ["provas"]=new JsonArray("prova_a"), ["lacunas"]=new JsonArray()
            };
        var porOcorrencia = new JsonObject();
        foreach (var o in catalogo.Where(o=>(int)o!["grupo_dono"]! == grupo).Reverse())
        {
            var id = (string)o!["id"]!;
            porOcorrencia[id] = Item(id,(int)o["secoes"]!.AsArray().Last()!);
        }
        var r = new JsonObject
        {
            ["por_secao"]=porSecao, ["conclusoes"]=new JsonArray(),
            ["evidencias_usadas"]=new JsonArray("prova_a","prova_b"), ["pecas_usadas"]=new JsonArray("prancha.pdf")
        };
        if (porOcorrencia.Count > 0) r["por_ocorrencia"]=porOcorrencia;
        var campos = RespostaDoGrupo.EsquemaDeSessao(grupo)["properties"]!.AsObject();
        foreach (var nome in new[] { "blocos_especiais_json","complementar_json" })
            if (campos[nome]?["properties"] is JsonObject chaves)
            {
                var valores = new JsonObject();
                foreach (var (chave,_) in chaves) valores[chave]="";
                r[nome] = valores;
            }
        if (campos.ContainsKey("apoio_json")) r["apoio_json"] = "";
        return r;
    }

    static IReadOnlyDictionary<string,JsonNode> Decodificar(JsonObject r) =>
        RespostaDoGrupo.DecodificarSessao(6,"ensaio",r,Catalogo(),[8,9]);

    [Fact]
    public void formulario_fechado_reserva_todas_as_chaves_e_ainda_aceita_achado_extra()
    {
        var r = Resposta();
        r["blocos_especiais_json"]!["indices"]="""{"linhas":[{"texto":"Linha de exemplo"}]}""";
        r["conclusoes"]!.AsArray().Add(Item("G06-EXTRA",9));
        var antes = r.DeepClone();
        var saida = Decodificar(r);
        Assert.True(JsonNode.DeepEquals(antes,r));
        var ficha = saida["grupo-06.json"];
        var lista = saida["itens-grupo-06.json"];
        Assert.Equal("conferida",(string?)ficha["auditoria"]);
        Assert.Equal([8,9],ficha["secoes"]!.AsArray().Select(s=>(int)s!["numero"]!));
        Assert.True(JsonNode.DeepEquals(r["por_secao"]!["8"],ficha["secoes"]![0]));
        Assert.Equal(["OF-AREA","OF-COEF","G06-EXTRA"],ficha["achados"]!.AsArray().Select(s=>(string)s!["id"]!));
        Assert.Equal(["OF-AREA","OF-COEF","G06-EXTRA"],lista["itens"]!.AsArray().Select(s=>(string)s!["id"]!));
        Assert.Equal("Fato A",(string?)ficha["achados"]![2]!["fato"]);
        Assert.Equal("NAO_COMPROVADO",(string?)lista["itens"]![2]!["situacao"]);
        Assert.Equal(9,(int)lista["itens"]![1]!["secao"]!);
        Assert.Equal("Linha de exemplo",(string?)lista["blocos"]!["indices"]!["linhas"]![0]!["texto"]);
        Assert.False(lista["blocos"]!.AsObject().ContainsKey("diagrama"));
        Assert.DoesNotContain("auditoria conferida",RespostaDoGrupo.OrientacaoDeSessao(6,dirigida:true));
        Assert.Contains("por_ocorrencia",RespostaDoGrupo.OrientacaoDeSessao(6,dirigida:true));
    }

    [Theory]
    [InlineData("concluido","ANALISADO",false,"conferida")]
    [InlineData("com_lacunas","ANALISADO",true,"conferida")]
    [InlineData("inaplicavel","NÃO APLICÁVEL",false,"conferida")]
    [InlineData("sem_vista","NÃO VERIFICÁVEL",true,"conferida")]
    [InlineData("impedimento_tecnico","NÃO VERIFICÁVEL",false,"pendente")]
    public void resultado_do_exame_preserva_o_estado_e_o_merito(string exame,string estado,bool lacuna,string auditoria)
    {
        var r = Resposta();
        var s = r["por_secao"]!["9"]!;
        s["exame"]=exame;
        s["estado"]=estado;
        if (lacuna) s["lacunas"]=new JsonArray("Documento ausente.");
        if (estado=="NÃO VERIFICÁVEL") s["provas"]=new JsonArray();
        var dados = Decodificar(r);
        var ficha = dados["grupo-06.json"];
        Assert.Equal(auditoria,(string?)ficha["auditoria"]);
        Assert.True(JsonNode.DeepEquals(s,ficha["secoes"]![1]));
        Assert.Equal("NAO_COMPROVADO",(string?)dados["itens-grupo-06.json"]["itens"]![0]!["situacao"]);
    }

    [Fact]
    public void recusa_pulo_troca_ambiguidade_prova_alheia_e_uso_de_controles_indevidos()
    {
        foreach (var mudar in new Action<JsonObject>[]
        {
            r=>r.Remove("por_ocorrencia"), r=>r.Remove("por_secao"),
            r=>r["por_ocorrencia"]!.AsObject().Remove("OF-AREA"),
            r=>r["por_ocorrencia"]!["OF-AREA"]!["id"]="OF-COEF",
            r=>r["por_ocorrencia"]!["OF-AREA"]!["secao"]=9,
            r=>r["por_ocorrencia"]!["OF-AREA"]!["titulo"]=" ",
            r=>r["por_ocorrencia"]!["OF-AREA"]!["verificacao"]=" ",
            r=>r["por_ocorrencia"]!["OF-AREA"]!["fato"]="...",
            r=>r["por_ocorrencia"]!["OF-AREA"]!["criterio"]="—",
            r=>r["por_ocorrencia"]!["OF-AREA"]!["evidencia"]=" ",
            r=>r["por_ocorrencia"]!["OF-AREA"]!["fonte"]!["local"]=" ",
            r=>r["por_ocorrencia"]!["OF-AREA"]!["fonte"]!["pagina"]=null,
            r=>r["por_ocorrencia"]!["OF-AREA"]!["fonte"]!["pagina"]=0,
            r=>r["por_ocorrencia"]!["OF-OUTRA"]=Item("OF-OUTRA",4),
            r=>r["por_secao"]!.AsObject().Remove("9"), r=>r["por_secao"]!["8"]!["numero"]=9,
            r=>r["por_secao"]!["8"]!["provas"]=new JsonArray("prova_fora"),
            r=>r["por_secao"]!["8"]!["provas"]=new JsonArray(),
            r=>r["por_secao"]!["8"]!["provas"]=new JsonArray("prova_a","prova_a"),
            r=>r["por_secao"]!["8"]!["exame"]="com_lacunas",
            r=>r["por_secao"]!["8"]!["exame"]="inaplicavel",
            r=>r["por_secao"]!["8"]!["exame"]="sem_vista",
            r=>r["por_secao"]!["8"]!["exame"]="desconhecido",
            r=>r["por_secao"]!["8"]!["estado"]="NÃO APLICÁVEL",
            r=>r["por_secao"]!["8"]!["evidencia"]=" ",
            r=>r["por_secao"]!["8"]!["lacunas"]=new JsonArray(" "),
            r=>r["conclusoes"]!.AsArray().Add(Item("OF-COEF",9)),
            r=>r["conclusoes"]!.AsArray().Add(Item("OF-OUTRA",9)),
            r=>r["conclusoes"]!.AsArray().Add(Item("of-area",8)),
            r=>r["conclusoes"]!.AsArray().Add(Item("G06-EXTRA",5)),
            r=>r["auditoria"]="conferida", r=>r["secoes"]=new JsonArray()
        })
        {
            var r = Resposta();
            mudar(r);
            Assert.Throws<InvalidDataException>(()=>Decodificar(r));
        }
    }

    [Fact]
    public void pagina_maior_que_28_e_impedimento_tecnico_sem_pagina_conservam_o_registro()
    {
        var r = Resposta();
        var f = r["por_ocorrencia"]!["OF-AREA"]!["fonte"]!;
        f["pagina"]=81;
        var s = Decodificar(r);
        Assert.Equal(81,(int)s["itens-grupo-06.json"]["itens"]![0]!["fonte"]!["pagina"]!);
        f["pagina"]=null;
        var secao = r["por_secao"]!["8"]!;
        secao["estado"]="NÃO VERIFICÁVEL";
        secao["exame"]="impedimento_tecnico";
        secao["evidencia"]="Falha de leitura da folha. Tentativa registrada.";
        secao["provas"]=new JsonArray();
        s = Decodificar(r);
        Assert.Equal("pendente",(string?)s["grupo-06.json"]["auditoria"]);
        Assert.Null(s["itens-grupo-06.json"]["itens"]![0]!["fonte"]!["pagina"]);
        Assert.Empty(s["grupo-06.json"]["secoes"]![0]!["provas"]!.AsArray());
    }

    [Fact]
    public void sem_vista_exige_busca_e_lacuna_sem_atribuir_conclusao_de_merito()
    {
        var r = Resposta();
        var s = r["por_secao"]!["8"]!;
        s["estado"]="NÃO VERIFICÁVEL";
        s["exame"]="sem_vista";
        Assert.Throws<InvalidDataException>(()=>Decodificar(r));
        s["lacunas"]=new JsonArray("Vista ausente na folha pesquisada.");
        r["por_ocorrencia"]!["OF-AREA"]!["situacao"]="ATENDE";
        Assert.Throws<InvalidDataException>(()=>Decodificar(r));
        Assert.Equal("ATENDE",(string?)r["por_ocorrencia"]!["OF-AREA"]!["situacao"]);
    }

    [Fact]
    public void sem_ocorrencia_obrigatoria_conserva_os_controles_e_a_consolidacao_de_g15()
    {
        var r = Resposta(15,[26,27,28]);
        r["complementar_json"]!["checks"]="""{"cotas":{"result":"Conferido"}}""";
        r["complementar_json"]!["consolidacao"]="""[{"numero":1,"evidencia":"Quadro de exemplo"}]""";
        r["conclusoes"]!.AsArray().Add(Item("OF-LACUNAS",28));
        r["conclusoes"]!.AsArray().Add(Item("OF-OUTRA",4));
        var s = RespostaDoGrupo.DecodificarSessao(15,"ensaio",r,Catalogo(),[26,27,28]);
        var secao = s["grupo-15.json"]["secoes"]![2]!;
        Assert.Equal("Conferido",(string?)secao["checks"]!["cotas"]!["result"]);
        Assert.Equal("prova_a",(string?)secao["provas"]![0]);
        Assert.Equal(2,s["itens-grupo-15.json"]["itens"]!.AsArray().Count);
        Assert.Equal("Quadro de exemplo",(string?)s["itens-grupo-15.json"]["consolidacao"]![0]!["evidencia"]);
        r["conclusoes"]![0]!["secao"]=26;
        Assert.Throws<InvalidDataException>(()=>RespostaDoGrupo.DecodificarSessao(15,"ensaio",r,Catalogo(),[26,27,28]));
        foreach (var g in new[] { 13,15 })
            Assert.DoesNotContain("por_ocorrencia",RespostaDoGrupo.OrientacaoDeSessao(g,dirigida:true));
    }

    [Fact]
    public void todos_os_grupos_do_plano_usam_apenas_objetos_fechados_chaves_exatas_e_tipos_basicos()
    {
        static void Fechado(JsonObject campo)
        {
            if (campo["type"] is JsonArray tipos)
            {
                Assert.Equal(["integer","null"],tipos.Select(x=>(string)x!));
                return;
            }
            switch ((string?)campo["type"])
            {
                case "object":
                    var props = campo["properties"]!.AsObject();
                    Assert.NotEmpty(props);
                    Assert.False((bool)campo["additionalProperties"]!);
                    Assert.Equal(props.Select(p=>p.Key),campo["required"]!.AsArray().Select(k=>(string)k!));
                    foreach (var (_,no) in props) Fechado(no!.AsObject());
                    break;
                case "array": Fechado(campo["items"]!.AsObject()); break;
                case "string": case "integer": break;
                default: Assert.Fail("Tipo fora do contrato."); break;
            }
        }
        var raiz = Path.Combine(Ambiente.RaizKit,"01 - PLUGINS","plugins","analise-chatgpt","skills","analise-chatgpt","references");
        var plano = JsonNode.Parse(File.ReadAllText(Path.Combine(raiz,"grupos.json")))!.AsArray();
        var catalogo = JsonNode.Parse(File.ReadAllText(Path.Combine(raiz,"ocorrencias-frequentes.json")))!["ocorrencias"]!.AsArray();
        foreach (var g in plano)
        {
            var n = (int)g!["id"]!;
            var secoes = g["secoes"]!.AsArray().Select(s=>(int)s!).ToArray();
            var of = catalogo.Where(o=>(int)o!["grupo_dono"]! == n).Select(o=>(string)o!["id"]!).ToArray();
            var esquema = RespostaDoGrupo.EsquemaDeSessao(n,catalogo,secoes);
            Fechado(esquema);
            var campos = esquema["properties"]!.AsObject();
            Assert.False(campos.ContainsKey("auditoria"));
            Assert.False(campos.ContainsKey("secoes"));
            Assert.Equal(secoes.Select(s=>s.ToString()),campos["por_secao"]!["properties"]!.AsObject().Select(k=>k.Key));
            if (of.Length == 0) Assert.False(campos.ContainsKey("por_ocorrencia"));
            else Assert.Equal(of,campos["por_ocorrencia"]!["properties"]!.AsObject().Select(k=>k.Key));
            var r = Resposta(n,secoes,catalogo);
            var antes = r.ToJsonString();
            var saida = RespostaDoGrupo.DecodificarSessao(n,"ensaio",r,catalogo,secoes);
            Assert.Equal(antes,r.ToJsonString());
            var ficha = saida[$"grupo-{n:00}.json"];
            Assert.Equal(secoes,ficha["secoes"]!.AsArray().Select(s=>(int)s!["numero"]!));
            Assert.Equal(of,ficha["achados"]!.AsArray().Select(a=>(string)a!["id"]!));
        }
    }

    [Fact]
    public void rejeita_plano_repetido_ou_ambiguo_sem_perder_ocorrencias()
    {
        foreach (var numeros in new int[][] { [],[0,9],[8,8],[8,29],[9] })
            Assert.Throws<InvalidDataException>(()=>RespostaDoGrupo.EsquemaDeSessao(6,Catalogo(),numeros));
        var catalogo = Catalogo();
        catalogo.Add(catalogo[1]!.DeepClone());
        Assert.Throws<InvalidDataException>(()=>RespostaDoGrupo.EsquemaDeSessao(6,catalogo,[8,9]));
        catalogo = Catalogo();
        catalogo[1]!["secoes"]=new JsonArray();
        Assert.Throws<InvalidDataException>(()=>RespostaDoGrupo.EsquemaDeSessao(6,catalogo,[8,9]));
        catalogo = Catalogo();
        catalogo[0]!["id"]="OF-AREA";
        Assert.Throws<InvalidDataException>(()=>RespostaDoGrupo.EsquemaDeSessao(6,catalogo,[8,9]));
        Assert.Throws<InvalidDataException>(()=>RespostaDoGrupo.EsquemaDeSessao(6,new JsonArray(),[8,9]));
    }
}
