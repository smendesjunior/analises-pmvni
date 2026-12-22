using System.Text.Json.Nodes;
using Xunit;
using Parte = Pmvni.Agentes.RespostaDeSecao;

namespace Pmvni.Agentes.Testes;

public class RespostaDeSecaoTestes
{
    static JsonArray Catalogo() => JsonNode.Parse("""
        [{"id":"OF-OUTRA","grupo_dono":1,"secoes":[2]},
         {"id":"OF-ALTURA","grupo_dono":8,"secoes":[12]},
         {"id":"OF-LUZ","grupo_dono":8,"secoes":[13,14]}]
        """)!.AsArray();
    static readonly int[] Oito = [12,13,14];

    static JsonObject Item(string id,int secao) => new()
    {
        ["id"]=id, ["secao"]=secao, ["titulo"]="Título específico", ["situacao"]="NAO_COMPROVADO",
        ["criterio"]="Critério examinado", ["fato"]="Cota ausente", ["evidencia"]="Planta, página 2.",
        ["providencia"]="Indicar a cota.", ["verificacao"]="Cota não indicada no vão.", ["conferir"]="",
        ["base_legal"]="", ["referencia"]="Prancha 1",
        ["fonte"]=new JsonObject { ["arquivo"]="planta.pdf", ["pagina"]=2, ["local"]="Vão", ["recorte"]="" }
    };
    static JsonObject Secao(int grupo,int n,JsonArray catalogo,int[] secoes)
    {
        var registro = new JsonObject
        {
            ["numero"]=n, ["exame"]="concluido", ["estado"]="ANALISADO", ["evidencia"]=$"Vista da seção {n}.",
            ["lacunas"]=new JsonArray(), ["provas"]=new JsonArray($"prova_{n}")
        };
        var r = new JsonObject
        {
            ["por_secao"]=new JsonObject { [n.ToString()]=registro },
            ["evidencias_usadas"]=new JsonArray($"prova_{n}","comum"),
            ["pecas_usadas"]=new JsonArray("planta.pdf",$"vista-{n}.pdf"),
            ["conclusoes"]=new JsonArray()
        };
        var obrigatorias = new JsonObject();
        foreach (var entrada in catalogo.Where(c=>(int)c!["grupo_dono"]! == grupo &&
            c["secoes"]!.AsArray().Min(s=>(int)s!) == n))
        {
            var id=(string)entrada!["id"]!;
            var item=Item(id,n);
            var prova="leitura_"+id.ToLowerInvariant();
            item["provas"]=new JsonArray(prova);
            registro["provas"]!.AsArray().Add(prova);
            r["evidencias_usadas"]!.AsArray().Add(prova);
            obrigatorias[id]=item;
        }
        if (obrigatorias.Count>0) r["por_ocorrencia"]=obrigatorias;
        return r;
    }

    static Dictionary<int,JsonObject> Respostas() => Oito.Reverse().ToDictionary(n=>n,n=>Secao(8,n,Catalogo(),Oito));

    static JsonObject? Sintese(int grupo)
    {
        if (Parte.EsquemaDeSintese(grupo)?["properties"] is not JsonObject campos) return null;
        var r = new JsonObject();
        foreach (var (nome,campo) in campos)
        {
            if (nome=="apoio_json") { r[nome]=""; continue; }
            var obj=new JsonObject();
            foreach (var k in campo!["properties"]!.AsObject()) obj[k.Key]="";
            r[nome]=obj;
        }
        return r;
    }

    [Fact]
    public void responde_uma_vez_em_13_apos_14_e_preserva_as_fontes_de_cada_leitura()
    {
        var catalogo=Catalogo();
        Assert.Equal([12,14,13],Parte.Ordem(8,catalogo,Oito));
        Assert.Equal([14],Parte.Dependencias(8,13,catalogo,Oito));
        Assert.Empty(Parte.Dependencias(8,14,catalogo,Oito));
        Assert.Contains("14",Parte.Orientacao(8,13,catalogo,Oito));
        Assert.Contains("13",Parte.Orientacao(8,14,catalogo,Oito));
        var partes=Respostas();
        partes[13]["evidencias_usadas"]!.AsArray().Add("prova_14");
        partes[13]["por_secao"]!["13"]!["provas"]!.AsArray().Add("prova_14");
        partes[13]["por_ocorrencia"]!["OF-LUZ"]!["provas"]!.AsArray().Add("prova_14");
        partes[14]["conclusoes"]!.AsArray().Add(Item("G8-VISTA",14));
        var antes=partes[13].ToJsonString();
        var sintese=Sintese(8)!;
        sintese["blocos_especiais_json"]!["iluminacao"]="""{"fonte":"Prancha 1"}""";
        sintese["complementar_json"]!["opening_rule_version"]="2";
        var r=Parte.Reunir(8,catalogo,Oito,partes,sintese);
        Assert.Equal(antes,partes[13].ToJsonString());
        Assert.False(r.ContainsKey("auditoria"));
        Assert.Equal(["OF-ALTURA","OF-LUZ"],r["por_ocorrencia"]!.AsObject().Select(c=>c.Key));
        var d=RespostaDoGrupo.DecodificarSessao(8,"teste",r,catalogo,Oito,porSecao:true);
        var ficha=d["grupo-08.json"];
        var lista=d["itens-grupo-08.json"];
        Assert.Equal("conferida",(string?)ficha["auditoria"]);
        Assert.Equal([12,13,14],ficha["secoes"]!.AsArray().Select(s=>(int)s!["numero"]!));
        Assert.Equal(3,ficha["achados"]!.AsArray().Count);
        Assert.Equal(["leitura_of-luz","prova_14"],ficha["achados"]![1]!["provas"]!.AsArray().Select(x=>(string)x!));
        Assert.Equal(["OF-ALTURA","OF-LUZ","G8-VISTA"],lista["itens"]!.AsArray().Select(i=>(string)i!["id"]!));
        Assert.All(lista["itens"]!.AsArray(),i=>Assert.False(i!.AsObject().ContainsKey("provas")));
        Assert.Equal("Título específico",(string?)lista["itens"]![1]!["titulo"]);
        Assert.Equal("Prancha 1",(string?)lista["blocos"]!["iluminacao"]!["fonte"]);
        Assert.Equal(2,(int)ficha["opening_rule_version"]!);
        Assert.Equal(1,ficha["evidencias_usadas"]!.AsArray().Count(s=>s!.ToString()=="comum"));
        Assert.Equal(1,ficha["pecas_usadas"]!.AsArray().Count(s=>s!.ToString()=="planta.pdf"));
        partes[13]["por_ocorrencia"]!["OF-LUZ"]!["titulo"]="Mudança posterior";
        Assert.Equal("Título específico",(string?)r["por_ocorrencia"]!["OF-LUZ"]!["titulo"]);
    }

    [Fact]
    public void recusa_secao_alheia_atestado_fabricado_e_prova_somente_de_outra_secao_antes_da_uniao()
    {
        foreach (var mudar in new Action<JsonObject>[]
        {
            r=>r.Remove("por_ocorrencia"), r=>r["por_ocorrencia"]!["OF-LUZ"]!["secao"]=14,
            r=>r["por_ocorrencia"]!["OF-LUZ"]!["id"]="OF-OUTRA",
            r=>r["por_ocorrencia"]!["OF-LUZ"]!["provas"]=new JsonArray("comum"),
            r=>r["por_ocorrencia"]!["OF-LUZ"]!["provas"]=new JsonArray("prova_14"),
            r=>r["por_ocorrencia"]!["OF-LUZ"]!["provas"]=new JsonArray(),
            r=>r["por_ocorrencia"]!["OF-LUZ"]!["provas"]=new JsonArray("prova_13","prova_13"),
            r=>r["por_secao"]!["13"]!["numero"]=12,
            r=>r["por_secao"]!["13"]!["provas"]!.AsArray().Add("prova_14"),
            r=>r["conclusoes"]!.AsArray().Add(Item("G8-DUP",14)),
            r=>r["conclusoes"]!.AsArray().Add(Item("OF-LUZ",13)),
            r=>r["auditoria"]="conferida",r=>r["apoio_json"]="",
            r=>r["evidencias_usadas"]!.AsArray().Add("id inválido"),
            r=>r["pecas_usadas"]!.AsArray().Add("  ")
        })
        {
            var partes=Respostas();
            mudar(partes[13]);
            Assert.Throws<InvalidDataException>(()=>Parte.Validar(8,13,Catalogo(),Oito,partes[13]));
            Assert.Throws<InvalidDataException>(()=>Parte.Reunir(8,Catalogo(),Oito,partes,Sintese(8)));
        }
    }

    [Fact]
    public void impede_duplicar_itens_ou_pular_secao_sem_descartar_as_demais_respostas()
    {
        var d=Respostas();
        d[12]["conclusoes"]!.AsArray().Add(Item("G8-EXTRA",12));
        d[14]["conclusoes"]!.AsArray().Add(Item("G8-EXTRA",14));
        Assert.Throws<InvalidDataException>(()=>Parte.Reunir(8,Catalogo(),Oito,d,Sintese(8)));
        var anterior=d[12].ToJsonString();
        d[14]=Secao(8,14,Catalogo(),Oito);
        Parte.Validar(8,12,Catalogo(),Oito,d[12]);
        Assert.NotNull(Parte.Reunir(8,Catalogo(),Oito,d,Sintese(8)));
        Assert.Equal(anterior,d[12].ToJsonString());
        Assert.Throws<InvalidDataException>(()=>Parte.Reunir(8,Catalogo(),Oito,d));
        var outra=Sintese(8)!;
        outra["conclusoes"]=new JsonArray();
        Assert.Throws<InvalidDataException>(()=>Parte.Reunir(8,Catalogo(),Oito,d,outra));
        d.Remove(14);
        Assert.Throws<InvalidDataException>(()=>Parte.Reunir(8,Catalogo(),Oito,d,Sintese(8)));
        d.Add(15,Secao(8,14,Catalogo(),Oito));
        Assert.Throws<InvalidDataException>(()=>Parte.Reunir(8,Catalogo(),Oito,d,Sintese(8)));
        Assert.Throws<InvalidDataException>(()=>Parte.Esquema(8,15,Catalogo(),Oito));
    }

    [Fact]
    public void nao_reclassifica_impedimento_tecnico_e_o_vinculo_permanece_obrigatorio_na_conversao()
    {
        var partes=Respostas();
        var s=partes[14]["por_secao"]!["14"]!;
        s["exame"]="impedimento_tecnico"; s["estado"]="NÃO VERIFICÁVEL";
        s["provas"]=new JsonArray(); s["evidencia"]="Leitura interrompida na página 4.";
        var r=Parte.Reunir(8,Catalogo(),Oito,partes,Sintese(8));
        var d=RespostaDoGrupo.DecodificarSessao(8,"teste",r,Catalogo(),Oito,porSecao:true);
        Assert.Equal("pendente",(string?)d["grupo-08.json"]["auditoria"]);
        r["por_ocorrencia"]!["OF-LUZ"]!["provas"]=new JsonArray("comum");
        Assert.Throws<InvalidDataException>(()=>RespostaDoGrupo.DecodificarSessao(8,"teste",r,Catalogo(),Oito,porSecao:true));
        Assert.Throws<InvalidDataException>(()=>RespostaDoGrupo.DecodificarSessao(8,"teste",r,Catalogo(),Oito));
    }

    [Fact]
    public void prova_da_ocorrencia_nao_se_confunde_com_prova_de_outra_chave()
    {
        var partes=Respostas();
        partes[13]["evidencias_usadas"]!.AsArray().Add("leitura_of-altura");
        partes[13]["por_secao"]!["13"]!["provas"]!.AsArray().Add("leitura_of-altura");
        partes[13]["por_ocorrencia"]!["OF-LUZ"]!["provas"]=new JsonArray("leitura_of-altura");
        Assert.Throws<InvalidDataException>(()=>Parte.Reunir(8,Catalogo(),Oito,partes,Sintese(8)));
        var guia=Parte.Orientacao(8,13,Catalogo(),Oito);
        Assert.Contains("mesma ocorrência",guia);
        Assert.Contains("recorte",guia);
    }

    [Fact]
    public void falta_de_vista_requer_prova_da_busca_e_distingue_interrupcao()
    {
        var p=Respostas()[14];
        var s=p["por_secao"]!["14"]!;
        s["estado"]="NÃO VERIFICÁVEL";
        s["exame"]="sem_vista";
        s["lacunas"]=new JsonArray("Vista ausente na peça consultada.");
        s["provas"]=new JsonArray();
        Assert.Throws<InvalidDataException>(()=>Parte.Validar(8,14,Catalogo(),Oito,p));
        s["provas"]=new JsonArray("prova_14");
        Parte.Validar(8,14,Catalogo(),Oito,p);
    }

    [Fact]
    public void sintese_de_g1_pede_a_fonte_da_busca_sem_preencher_o_titulo_por_conta_propria()
    {
        var campo=Parte.EsquemaDeSintese(1)!["properties"]!["blocos_especiais_json"]!["properties"]!["historico_reanalise"]!;
        Assert.Equal("string",(string?)campo["type"]);
        Assert.Contains("Busca nos anexos selecionados",(string)campo["description"]!);
        var status=JsonNode.Parse("""{"arquivo":"","pendencias":[],"sem_pendencias":"Busca no anexo 1 sem despacho anterior."}""")!;
        Assert.False(RespostaDoGrupo.HistoricoCompleto(status));
        status["arquivo"]="Busca nos anexos selecionados";
        Assert.True(RespostaDoGrupo.HistoricoCompleto(status));
    }

    [Fact]
    public void plano_real_dos_15_grupos_e_28_secoes_preserva_as_ocorrencias_e_sintese_em_separado()
    {
        var raiz=Path.Combine(Ambiente.RaizKit,"01 - PLUGINS","plugins","analise-chatgpt","skills","analise-chatgpt","references");
        var plano=JsonNode.Parse(File.ReadAllText(Path.Combine(raiz,"grupos.json")))!.AsArray();
        var cat=JsonNode.Parse(File.ReadAllText(Path.Combine(raiz,"ocorrencias-frequentes.json")))!["ocorrencias"]!.AsArray();
        var total=0;
        foreach (var g in plano)
        {
            var grupo=(int)g!["id"]!;
            var secoes=g["secoes"]!.AsArray().Select(s=>(int)s!).ToArray();
            var respostas=new Dictionary<int,JsonObject>();
            var sintese=Sintese(grupo);
            Assert.Equal(grupo is 1 or 2 or 5 or 6 or 8 or 15,sintese is not null);
            foreach (var n in Parte.Ordem(grupo,cat,secoes))
            {
                var campos=Parte.Esquema(grupo,n,cat,secoes)["properties"]!.AsObject();
                Assert.False(campos.ContainsKey("auditoria"));
                Assert.False(campos.ContainsKey("apoio_json"));
                Assert.False(campos.ContainsKey("blocos_especiais_json"));
                Assert.False(campos.ContainsKey("complementar_json"));
                Assert.Equal([n.ToString()],campos["por_secao"]!["properties"]!.AsObject().Select(c=>c.Key));
                var r=Secao(grupo,n,cat,secoes);
                Assert.Equal(r.ContainsKey("por_ocorrencia"),campos.ContainsKey("por_ocorrencia"));
                Parte.Validar(grupo,n,cat,secoes,r);
                respostas.Add(n,r);
                total++;
            }
            if (grupo==15)
            {
                respostas[28]["conclusoes"]!.AsArray().Add(Item("OF-LACUNAS",28));
                sintese!["complementar_json"]!["checks"]="""{"cotas":{"result":"Conferência sintética."}}""";
                sintese["complementar_json"]!["consolidacao"]="""[{"numero":1,"evidencia":"Folha 1"}]""";
            }
            var unidas=Parte.Reunir(grupo,cat,secoes,respostas,sintese);
            var arquivos=RespostaDoGrupo.DecodificarSessao(grupo,"teste",unidas,cat,secoes,porSecao:true);
            var registro=arquivos[$"grupo-{grupo:00}.json"];
            Assert.Equal(secoes,registro["secoes"]!.AsArray().Select(s=>(int)s!["numero"]!));
            var of=cat.Where(c=>(int)c!["grupo_dono"]! == grupo).Select(c=>(string)c!["id"]!);
            Assert.Equal(of,registro["achados"]!.AsArray().Where(a=>a!["provas"] is JsonArray).Select(a=>(string)a!["id"]!));
            if (grupo==15)
            {
                Assert.Equal("Conferência sintética.",(string?)registro["secoes"]![2]!["checks"]!["cotas"]!["result"]);
                Assert.Equal("Folha 1",(string?)arquivos["itens-grupo-15.json"]["consolidacao"]![0]!["evidencia"]);
            }
        }
        Assert.Equal(15,plano.Count);
        Assert.Equal(28,total);
    }
}
