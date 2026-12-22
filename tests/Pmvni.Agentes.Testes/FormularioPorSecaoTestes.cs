using System.Text.Json.Nodes;
using Xunit;
using Formulario = Pmvni.Agentes.OrquestradorAnalise.FormularioPorSecao;
using ProvasDoGrupo = Pmvni.Agentes.OrquestradorAnalise.ProvasPorSecao;

namespace Pmvni.Agentes.Testes;

public sealed class FormularioPorSecaoTestes
{
    const string Altura = "OF-ALTURA";
    const string Cota = "OF-COTA";
    const string Luz = "OF-LUZ";
    const string Sessao = "8a9c6832-1008-41f1-98e8-01ce2a1a4eeb";
    static int[] Oito => [12,13,14];
    static JsonArray Catalogo() => JsonNode.Parse("""
        [{"id":"OF-ALTURA","grupo_dono":8,"secoes":[12],"titulo":"Altura livre","roteiro":"Identifique piso e forro."},
         {"id":"OF-COTA","grupo_dono":8,"secoes":[12],"titulo":"Cota geral","roteiro":"Some os segmentos."},
         {"id":"OF-LUZ","grupo_dono":8,"secoes":[13,14],"titulo":"Iluminação","roteiro":"Examine os vãos."},
         {"id":"OF-FORA","grupo_dono":2,"secoes":[3],"titulo":"Outro grupo","roteiro":"Outra pergunta."}]
        """)!.AsArray();

    static JsonObject Prova(string tema,int pagina,string recorte="",string arquivo="projeto.pdf") => new()
    {
        [tema.StartsWith("OF-",StringComparison.Ordinal) ? "ocorrencia" : "tema_secao"]=tema,
        ["tipo"]="documental",["valor"]=$"Cota registrada na folha {pagina}",
        ["fonte"]=new JsonObject { ["arquivo"]=arquivo,["pagina"]=pagina,["local"]=$"Corte {pagina}",["recorte"]=recorte },
        ["origem_ia"]=new JsonObject
        {
            ["pagina"]=$"P1_{pagina}",["versao"]="proposta",["classe"]="corte",["natureza"]="busca",
            ["paginas_examinadas"]=new JsonArray($"P1_{pagina}"),["sessao"]=Sessao,["sessao_pagina"]=Sessao,
            ["sha256_pdf"]=new string('a',64)
        }
    };

    static JsonObject Provas() => new()
    {
        ["d_luz"]=Prova(Luz,4),
        ["c_cota"]=Prova(Cota,3),
        ["b_altura"]=Prova(Altura,2,"recorte-B.png","cortes.pdf"),
        ["a_altura"]=Prova(Altura,1,"recorte-A.png"),
        ["f_fora"]=Prova("OF-FORA",6),
        ["s22"]=Prova("S22",7),
        ["s26"]=Prova("S26",8),
        ["s27"]=Prova("S27",9),
        ["s28"]=Prova("S28",10)
    };

    static Formulario Form(int grupo=8,int n=12,JsonObject? provas=null,
        Dictionary<int,JsonObject>? respondidas=null,JsonArray? anteriores=null) =>
        new(grupo,n,grupo switch { 8 => Oito, 15 => [26,27,28], _ => [n] },Catalogo(),provas ?? Provas(),
            respondidas ?? new Dictionary<int,JsonObject>(),anteriores);

    static JsonObject Item(string id,int numero,string fonte="E1",string situacao="ATENDE") => new()
    {
        ["id"]=id,["secao"]=numero,["titulo"]="Vão indicado na planta",["situacao"]=situacao,
        ["criterio"]="Critério da seção conferido",["fato"]="Vão cotado no desenho",
        ["evidencia"]="Vão de 1,20 m na parede de fundo.",["providencia"]="",
        ["verificacao"]="O vão da planta coincide com a cota do corte.",["conferir"]="",
        ["base_legal"]="",["referencia"]="Planta da folha 2",["fonte"]=fonte
    };

    static JsonObject Obrigatoria(string id,int numero,string fonte)
    {
        var item=Item(id,numero,fonte);
        item["provas"]=new JsonArray(fonte);
        return item;
    }

    [Theory]
    [InlineData("Verificar [[E1]].")]
    [InlineData("Conforme [[norma_artigo]] e [[quadro]].")]
    [InlineData("Conforme [[itens:OF-COTA,E3]].")]
    [InlineData("Conforme [[item:desconhecido]]")]
    [InlineData("Conforme [[OF-COTA")]
    [InlineData("Conforme [[OF-ALTURA]].")]
    public void Referencia_para_prova_nao_vira_item_ficticio(string texto)
    {
        var r=Resposta();
        var item=r["por_ocorrencia"]![Altura]!;
        item["verificacao"]=texto;
        Assert.Throws<InvalidDataException>(()=>Form().Decodificar(r));
        item["verificacao"]="Comparar com [[item:OF-COTA]] e a indicação do corte.";
        var d=Form().Decodificar(r);
        Assert.Equal(item["verificacao"]!.ToString(),d["por_ocorrencia"]![Altura]!["verificacao"]!.ToString());
    }

    static JsonObject Resposta(int n=12)
    {
        var r=new JsonObject
        {
            ["por_secao"]=new JsonObject
            {
                [n.ToString()]=new JsonObject
                {
                    ["numero"]=n,["exame"]="concluido",["estado"]="ANALISADO",
                    ["evidencia"]="Cota no corte comparada ao vão na planta.",
                    ["lacunas"]=new JsonArray(),["provas"]=new JsonArray("E1")
                }
            },
            ["conclusoes"]=new JsonArray()
        };
        if (n==12)
            r["por_ocorrencia"]=new JsonObject
            {
                [Altura]=Obrigatoria(Altura,n,"E1"), [Cota]=Obrigatoria(Cota,n,"E3")
            };
        if (n==13) r["por_ocorrencia"]=new JsonObject { [Luz]=Obrigatoria(Luz,n,"E1") };
        return r;
    }

    static JsonObject Principal()
    {
        var item=Item(Altura,12);
        item["fonte"]=Prova(Altura,8,"origem.png","cortes.pdf")["fonte"]!.DeepClone();
        return item;
    }

    [Fact]
    public void perguntas_restringem_provas_por_secao_e_tema_ordenando_as_chaves_da_matriz()
    {
        var f=Form();
        var campos=f.Esquema["properties"]!;
        Assert.Null(campos["evidencias_usadas"]);
        Assert.Null(campos["pecas_usadas"]);
        Assert.False(f.Esquema["additionalProperties"]!.GetValue<bool>());
        Assert.Contains("E1 · OF-ALTURA · P1_1",f.Fontes);
        Assert.Contains("E2 · OF-ALTURA · P1_2",f.Fontes);
        Assert.Contains("E3 · OF-COTA · P1_3",f.Fontes);
        Assert.DoesNotContain("OF-LUZ",f.Fontes);
        Assert.DoesNotContain("OF-FORA",f.Fontes);
        Assert.DoesNotContain("recorte-A.png",f.Fontes);
        var temas=campos["por_ocorrencia"]!["properties"]!;
        Assert.True(JsonNode.DeepEquals(new JsonArray("E1","E2"),temas[Altura]!["properties"]!["fonte"]!["enum"]));
        Assert.True(JsonNode.DeepEquals(new JsonArray("E3"),temas[Cota]!["properties"]!["provas"]!["items"]!["enum"]));
        Assert.True(JsonNode.DeepEquals(new JsonArray("E1","E2","E3"),campos["conclusoes"]!["items"]!["properties"]!["fonte"]!["enum"]));
        var pedido=f.Pedido("Texto da seção","Critério da lei","Contexto do projeto","Reveja a cota");
        Assert.Contains("Identifique piso e forro.",pedido);
        Assert.Contains("Some os segmentos.",pedido);
        Assert.DoesNotContain("Outra pergunta.",pedido);
        Assert.Contains("Reveja a cota",pedido);
    }

    [Fact]
    public void indica_o_suporte_da_prova_sem_expor_o_caminho_nem_confundir_texto_com_recorte()
    {
        var p=Provas();
        var sha=new string('c',64);
        p["b_altura"]!["origem_ia"]!["sha256_png"]=sha;
        p["c_cota"]!["origem_ia"]!["sha256_png"]=sha;
        var f=Form(provas:p);
        Assert.Contains("P1_1 proposta corte · texto · Corte 1",f.Fontes);
        Assert.Contains("P1_2 proposta corte · recorte · Corte 2",f.Fontes);
        Assert.Contains("P1_3 proposta corte · texto · Corte 3",f.Fontes);
        Assert.DoesNotContain(sha,f.Fontes);
        Assert.DoesNotContain(".png",f.Fontes);
        var pedido=f.Pedido("lista","normas","contexto","");
        Assert.Contains("verificacao",pedido);
        Assert.Contains("valores, unidades e pontos medidos",pedido);
        Assert.Contains("recorte da versão certa",pedido);
    }

    [Fact]
    public void preserva_as_fontes_literais_e_unifica_apenas_provas_e_arquivos_usados()
    {
        var r=Resposta();
        var altura=r["por_ocorrencia"]![Altura]!;
        altura["fonte"]="E2";
        altura["provas"]=new JsonArray("E2","E1");
        var original=r.ToJsonString();
        var d=Form().Decodificar(r);
        Assert.Equal(original,r.ToJsonString());
        var item=d["por_ocorrencia"]![Altura]!;
        Assert.True(JsonNode.DeepEquals(Provas()["b_altura"]!["fonte"],item["fonte"]));
        Assert.Equal("recorte-B.png",item["fonte"]!["recorte"]!.ToString());
        Assert.Equal(2,item["fonte"]!["pagina"]!.GetValue<int>());
        Assert.True(JsonNode.DeepEquals(new JsonArray("b_altura","a_altura"),item["provas"]));
        Assert.Equal(new[] {"a_altura","b_altura","c_cota"},d["evidencias_usadas"]!.AsArray().Select(v=>v!.ToString()).Order());
        Assert.True(JsonNode.DeepEquals(d["evidencias_usadas"],d["por_secao"]!["12"]!["provas"]));
        Assert.Equal(new[] {"cortes.pdf","projeto.pdf"},d["pecas_usadas"]!.AsArray().Select(v=>v!.ToString()).Order());
    }

    [Fact]
    public void as_origens_da_pergunta_nao_podem_ser_substituidas_depois_que_as_chaves_foram_apresentadas()
    {
        var provas=Provas();
        var form=Form(provas:provas);
        provas["a_altura"]!["fonte"]!["recorte"]="recorte-B.png";
        var resposta=form.Decodificar(Resposta());
        Assert.Equal("recorte-A.png",resposta["por_ocorrencia"]![Altura]!["fonte"]!["recorte"]!.ToString());
        var principal=Principal();
        var g15=Form(15,28,anteriores:new JsonArray(principal));
        principal["fonte"]!["recorte"]="recorte-B.png";
        var consolidacao=Resposta(28);
        consolidacao["conclusoes"]!.AsArray().Add(Item(Altura,12,"ORIGINAL"));
        var d=g15.Decodificar(consolidacao);
        Assert.Equal("origem.png",d["conclusoes"]![0]!["fonte"]!["recorte"]!.ToString());
    }

    [Fact]
    public void extra_preservado_usa_a_chave_escolhida_mesmo_com_outro_fato_na_mesma_fonte()
    {
        var p=Provas();
        p["b_altura"]!["fonte"]=p["a_altura"]!["fonte"]!.DeepClone();
        var f=Form(provas:p);
        var a=Resposta();
        a["conclusoes"]!.AsArray().Add(Item("G08-S12-01",12,"E2"));
        var mapa=new JsonObject();
        var anterior=f.Decodificar(a,mapa);
        Assert.Equal("b_altura",(string?)mapa["G08-S12-01"]);
        var b=Resposta();
        b["por_secao"]!["12"]!["provas"]=new JsonArray("E2");
        b["por_ocorrencia"]![Altura]=Obrigatoria(Altura,12,"E2");
        b["conclusoes"]!.AsArray().Add(Item("G08-S12-01",12,"E3"));
        var novas=new JsonObject();
        var atual=f.Decodificar(b,novas);
        JsonObject Unir()=>OrquestradorAnalise.AtendimentoPorSecao.PreservarVizinhos(anterior,atual,
            new HashSet<string>{Altura},p,mapa,novas);
        var r=Unir();
        Assert.Equal("b_altura",(string?)novas["G08-S12-01"]);
        Assert.DoesNotContain(r["evidencias_usadas"]!.AsArray(),k=>k?.ToString()=="a_altura");
        Assert.True(JsonNode.DeepEquals(anterior["conclusoes"],r["conclusoes"]));
        atual["conclusoes"]!.AsArray().Add(atual["conclusoes"]![0]!.DeepClone());
        Assert.Throws<InvalidDataException>(()=>Unir());
        atual["conclusoes"]!.AsArray().RemoveAt(1);
        mapa["G08-S12-01"]="fora";
        Assert.Throws<InvalidDataException>(()=>Unir());
    }

    [Fact]
    public void falta_de_prova_do_tema_nao_pode_ser_suprida_por_outro_assunto_ou_por_historico()
    {
        var provas=Provas();
        provas.Remove("c_cota");
        Assert.Throws<InvalidDataException>(()=>Form(provas:provas));
        Assert.Throws<InvalidDataException>(()=>Form(15,28,new JsonObject(),anteriores:new JsonArray(Principal())));
        provas["c_cota"]=new JsonObject {["fonte"]=new JsonObject()};
        Assert.Throws<InvalidDataException>(()=>Form(provas:provas));
    }

    [Theory]
    [InlineData("principal_fora")]
    [InlineData("outro_tema")]
    [InlineData("outro_grupo")]
    [InlineData("repetida")]
    [InlineData("extra_repetido")]
    [InlineData("extra_id_reservado")]
    [InlineData("extra_sem_fonte")]
    [InlineData("id_com_espacos")]
    [InlineData("arquivo_manual")]
    [InlineData("id_manual")]
    [InlineData("fonte_manual")]
    [InlineData("sem_tema")]
    [InlineData("secao_trocada")]
    public void chaves_adulteradas_ou_fora_da_pergunta_nao_sao_decodificadas(string erro)
    {
        var r=Resposta();
        var altura=r["por_ocorrencia"]![Altura]!;
        var extras=r["conclusoes"]!.AsArray();
        switch (erro)
        {
            case "principal_fora": altura["fonte"]="E2"; break;
            case "outro_tema": altura["fonte"]="E3"; altura["provas"]=new JsonArray("E3"); break;
            case "outro_grupo": altura["fonte"]="E4"; break;
            case "repetida": altura["provas"]=new JsonArray("E1","E1"); break;
            case "extra_repetido": extras.Add(Item("G08-S12-01",12)); extras.Add(Item("g08-s12-01",12)); break;
            case "extra_id_reservado": extras.Add(Item(Luz,12)); break;
            case "extra_sem_fonte": extras.Add(Item("G08-S12-01",12,"")); break;
            case "id_com_espacos": extras.Add(Item(" G08-S12-01 ",12)); break;
            case "arquivo_manual": r["pecas_usadas"]=new JsonArray("externo.pdf"); break;
            case "id_manual": r["evidencias_usadas"]=new JsonArray("prova_manual"); break;
            case "fonte_manual": altura["fonte"]=Principal()["fonte"]!.DeepClone(); break;
            case "sem_tema": r["por_ocorrencia"]!.AsObject().Remove(Cota); break;
            case "secao_trocada": altura["secao"]=14; break;
        }
        Assert.Throws<InvalidDataException>(()=>Form().Decodificar(r));
    }

    [Theory]
    [InlineData("titulo","")]
    [InlineData("titulo","...")]
    [InlineData("verificacao","  ")]
    [InlineData("verificacao","none")]
    [InlineData("evidencia","…")]
    [InlineData("criterio","—")]
    [InlineData("fato","-")]
    public void extras_e_obrigatorias_exigem_titulo_verificacao_e_conteudo_real(string campo,string valor)
    {
        var r=Resposta();
        r["por_ocorrencia"]![Altura]![campo]=valor;
        Assert.Throws<InvalidDataException>(()=>Form().Decodificar(r));
        var extra=Item("G13-S22-01",22);
        extra[campo]=valor;
        var avulsa=Resposta(22);
        avulsa["conclusoes"]!.AsArray().Add(extra);
        Assert.Throws<InvalidDataException>(()=>Form(13,22).Decodificar(avulsa));
    }

    [Theory]
    [InlineData("sem_vista","NÃO VERIFICÁVEL")]
    [InlineData("impedimento_tecnico","NÃO VERIFICÁVEL")]
    [InlineData("inaplicavel","NÃO APLICÁVEL")]
    public void nenhum_exame_sem_merito_pode_emitir_resultado_de_merito_em_extra_ou_obrigatoria(string exame,string estado)
    {
        foreach (var situacao in new[] {"ATENDE","NAO_ATENDE","DIVERGENCIA_INTERNA"})
        {
            foreach (var n in new[] {13,22})
            {
                var r=Resposta(n);
                var s=r["por_secao"]![n.ToString()]!;
                s["exame"]=exame;
                s["estado"]=estado;
                s["lacunas"]=new JsonArray("Busca localizada na folha 2.");
                if (n==13) r["por_ocorrencia"]![Luz]!["situacao"]=situacao;
                else r["conclusoes"]!.AsArray().Add(Item("G13-S22-01",22,"E1",situacao));
                var f=Form(n==13?8:13,n);
                Assert.Throws<InvalidDataException>(()=>f.Decodificar(r));
            }
        }
    }

    [Theory]
    [InlineData("sem_vista","ANALISADO",true)]
    [InlineData("concluido","ANALISADO",true)]
    [InlineData("inaplicavel","ANALISADO",false)]
    [InlineData("sem_vista","NÃO VERIFICÁVEL",false)]
    [InlineData("com_lacunas","ANALISADO",false)]
    [InlineData("concluido","NÃO APLICÁVEL",false)]
    public void estado_e_lacunas_devem_corresponder_ao_exame_da_secao(string exame,string estado,bool lacuna)
    {
        var r=Resposta(22);
        var s=r["por_secao"]!["22"]!;
        s["exame"]=exame;
        s["estado"]=estado;
        if (lacuna) s["lacunas"]=new JsonArray("Ausência efetivamente observada.");
        Assert.Throws<InvalidDataException>(()=>Form(13,22).Decodificar(r));
    }

    [Fact]
    public void exame_sem_prova_nao_conclui_secao_e_impedimento_tecnico_permanece_pendente()
    {
        var f=Form(13,22);
        var r=Resposta(22);
        var s=r["por_secao"]!["22"]!;
        s["provas"]=new JsonArray();
        Assert.Throws<InvalidDataException>(()=>f.Decodificar(r));
        s["estado"]="NÃO APLICÁVEL";
        s["exame"]="inaplicavel";
        Assert.Throws<InvalidDataException>(()=>f.Decodificar(r));
        s["estado"]="NÃO VERIFICÁVEL";
        s["exame"]="impedimento_tecnico";
        var pendente=f.Decodificar(r);
        Assert.Empty(pendente["pecas_usadas"]!.AsArray());
        Assert.Empty(pendente["evidencias_usadas"]!.AsArray());
        Assert.Equal("impedimento_tecnico",pendente["por_secao"]!["22"]!["exame"]!.ToString());
    }

    [Fact]
    public void nao_reserva_id_de_resposta_recusada_nem_muda_o_formulario_na_correcao()
    {
        var f=Form();
        var r=Resposta();
        r["por_ocorrencia"]![Cota]!["titulo"]="";
        Assert.Throws<InvalidDataException>(()=>f.Decodificar(r));
        r["por_ocorrencia"]![Cota]!["titulo"]="Cota geral";
        var d=f.Decodificar(r);
        Assert.True(JsonNode.DeepEquals(d,f.Decodificar(r)));
        Assert.Equal("Cota geral",d["por_ocorrencia"]![Cota]!["titulo"]!.ToString());
    }

    [Fact]
    public void bloqueia_colisao_de_extras_entre_secoes_e_permite_revisar_a_propria()
    {
        var anterior=Resposta(14);
        anterior["conclusoes"]!.AsArray().Add(Item("G08-S14-01",14));
        var atual=Resposta();
        atual["conclusoes"]!.AsArray().Add(Item("g08-s14-01",12));
        var anteriores=new Dictionary<int,JsonObject> { [14]=anterior };
        Assert.Throws<InvalidDataException>(()=>Form(respondidas:anteriores).Decodificar(atual));
        Assert.Single(Form(n:14,respondidas:anteriores).Decodificar(anterior)["conclusoes"]!.AsArray());
    }

    [Fact]
    public void secao_compartilhada_preserva_a_leitura_da_outra_secao_e_decide_uma_vez()
    {
        Assert.Equal(new[] {12,14,13},RespostaDeSecao.Ordem(8,Catalogo(),Oito));
        var previa=Form(n:14);
        Assert.Null(previa.Esquema["properties"]!["por_ocorrencia"]);
        Assert.Contains("OF-LUZ",previa.Fontes);
        var s14=previa.Decodificar(Resposta(14));
        var decisao=Form(n:13,respondidas:new Dictionary<int,JsonObject> { [14]=s14 });
        var s13=decisao.Decodificar(Resposta(13));
        var obrigatorias=s13["por_ocorrencia"]!.AsObject();
        Assert.Equal(Luz,Assert.Single(obrigatorias).Key);
        Assert.True(JsonNode.DeepEquals(s14["evidencias_usadas"],obrigatorias[Luz]!["provas"]));
        Assert.Equal(4,obrigatorias[Luz]!["fonte"]!["pagina"]!.GetValue<int>());
        Assert.DoesNotContain("OF-COTA",decisao.Fontes);
    }

    [Fact]
    public void sem_vista_requer_busca_efetivamente_vinculada_e_com_lacunas_admite_constatacao_limitada()
    {
        var provas=Provas();
        provas["s22"]!["origem_ia"]!["natureza"]="constatacao";
        provas["s22"]!["origem_ia"]!["paginas_examinadas"]=new JsonArray();
        var busca=Prova("S22",9);
        provas["s22_busca"]=busca;
        var f=Form(13,22,provas);
        var r=Resposta(22);
        var s=r["por_secao"]!["22"]!;
        s["estado"]="NÃO VERIFICÁVEL";
        s["exame"]="sem_vista";
        s["lacunas"]=new JsonArray("Não localizada a vista na busca nas páginas 7 e 9.");
        // Existe busca no mapa, mas somente a constatação foi realmente citada.
        Assert.Throws<InvalidDataException>(()=>f.Decodificar(r));
        s["provas"]=new JsonArray("E1","E2");
        var completa=f.Decodificar(r);
        Assert.Contains("s22_busca",completa["evidencias_usadas"]!.AsArray().Select(id=>id!.ToString()));
        s["exame"]="com_lacunas";
        s["estado"]="ANALISADO";
        s["lacunas"]=new JsonArray("Vista mostra o vão, mas a cota está interrompida.");
        s["provas"]=new JsonArray("E1");
        var parcial=f.Decodificar(r);
        Assert.Equal("s22",Assert.Single(parcial["evidencias_usadas"]!.AsArray())!.ToString());
    }

    [Fact]
    public void g15_nao_reaproveita_o_id_do_principal_em_outra_secao_com_prova_da_28()
    {
        foreach (var id in new[] { Altura,"G08-S12-02" })
        {
            var principal=Principal();
            principal["id"]=id;
            var f=Form(15,28,anteriores:new JsonArray(principal));
            var r=Resposta(28);
            r["conclusoes"]!.AsArray().Add(Item(id,28,"E1"));
            Assert.Throws<InvalidDataException>(()=>f.Decodificar(r));
        }
    }

    [Fact]
    public void consolidacao_preserva_fonte_anterior_sem_transferir_recorte_para_a_prova_da_secao_28()
    {
        var principal=Principal();
        var f=Form(15,28,anteriores:new JsonArray(principal));
        var r=Resposta(28);
        r["conclusoes"]!.AsArray().Add(Item(Altura,12,"ORIGINAL"));
        r["conclusoes"]!.AsArray().Add(Item("OF-LACUNAS",28,"E1","NAO_COMPROVADO"));
        var d=f.Decodificar(r);
        Assert.True(JsonNode.DeepEquals(principal["fonte"],d["conclusoes"]![0]!["fonte"]));
        Assert.Equal("ORIGINAL",r["conclusoes"]![0]!["fonte"]!.ToString());
        Assert.Equal("s28",Assert.Single(d["evidencias_usadas"]!.AsArray())!.ToString());
        Assert.Equal("projeto.pdf",Assert.Single(d["pecas_usadas"]!.AsArray())!.ToString());
        Assert.Equal(10,d["conclusoes"]![1]!["fonte"]!["pagina"]!.GetValue<int>());
        Assert.Contains("ORIGINAL",f.Pedido("","","",""));
    }

    [Theory]
    [InlineData("sem_original")]
    [InlineData("duplicado")]
    [InlineData("sem_fonte")]
    [InlineData("pagina_ausente")]
    [InlineData("id_diferente")]
    [InlineData("secao_diferente")]
    [InlineData("fonte_da_28")]
    [InlineData("original_na_28")]
    public void g15_nao_inventa_nem_troca_a_origem_do_principal(string falha)
    {
        var anterior=Principal();
        var anteriores=new JsonArray(anterior);
        var item=Item(Altura,12,"ORIGINAL");
        switch (falha)
        {
            case "sem_original": anteriores.Clear(); break;
            case "duplicado": anteriores.Add(anterior.DeepClone()); break;
            case "sem_fonte": anterior.Remove("fonte"); break;
            case "pagina_ausente": anterior["fonte"]!["pagina"]=null; break;
            case "id_diferente": item["id"]="OF-NOVO"; break;
            case "secao_diferente": item["secao"]=11; break;
            case "fonte_da_28": item["fonte"]="E1"; break;
            case "original_na_28": item["secao"]=28; break;
        }
        var r=Resposta(28);
        r["conclusoes"]!.AsArray().Add(item);
        Assert.Throws<InvalidDataException>(()=>Form(15,28,anteriores:anteriores).Decodificar(r));
    }

    [Theory]
    [InlineData(13,22,"NAO_COMPROVADO")]
    [InlineData(15,26,"NAO_COMPROVADO")]
    [InlineData(15,27,"NAO_COMPROVADO")]
    [InlineData(15,28,"ATENDE")]
    [InlineData(15,28,"NAO_ATENDE")]
    [InlineData(15,28,"DECISAO_DO_ANALISTA")]
    public void of_lacunas_so_e_valido_na_consolidacao_com_ausencia_comprovada(int grupo,int secao,string situacao)
    {
        var f=Form(grupo,secao);
        var r=Resposta(secao);
        r["conclusoes"]!.AsArray().Add(Item("OF-LACUNAS",secao,"E1",situacao));
        Assert.Throws<InvalidDataException>(()=>f.Decodificar(r));
    }

    [Fact]
    public void vincula_e_decodifica_os_quinze_grupos_com_as_vinte_e_oito_secoes_e_ocorrencias_sinteticas()
    {
        int[][] plano = [[1,2],[3],[4,19],[5,23],[6,7,25],[8,9],[10,11],[12,13,14],
            [15,16],[17],[18],[20,21],[22],[24],[26,27,28]];
        var catalogo = new JsonArray();
        for (int i=0;i<plano.Length;i++)
            foreach (int s in plano[i])
                if (s is not (1 or 14 or 22 or 23 or 26 or 27 or 28))
                    catalogo.Add(new JsonObject
                    {
                        ["id"]=$"OF-TEMA-{s}", ["grupo_dono"]=i+1,
                        ["secoes"]=s==13 ? new JsonArray(13,14) : new JsonArray(s)
                    });
        var folha = new JsonObject
        {
            ["peca"]=1, ["pagina"]=1, ["sha256"]=new string('b',64), ["id_sessao"]=Sessao,
            ["leitura"]="ia", ["legibilidade"]="legivel", ["leitura_documental"]="Folha cotada.",
            ["tipo"]="prancha", ["versao"]="proposta", ["evidencia"]="Legenda da folha"
        };
        var inventario = new JsonObject { ["paginas"]=new JsonArray(folha), ["paginacao_incerta"]=new JsonArray() };
        var entrada = new JsonObject
        {
            ["pecas"]=new JsonArray(new JsonObject { ["sha256"]=new string('b',64), ["relativo"]="folha.pdf" })
        };
        var conferidas = new HashSet<int>();
        var decididas = new HashSet<string>();
        for (int grupo=1; grupo<=15; grupo++)
        {
            var secoes = plano[grupo-1];
            var temas = ProvasDoGrupo.Temas(grupo,secoes,catalogo);
            var leituras = new JsonObject();
            foreach (var t in temas)
                leituras[t]=new JsonArray(new JsonObject
                {
                    ["origem"]="P1_1",["leitura"]="A cota do vão mede 1,20 m.",["local"]="Corte A",
                    ["natureza"]="constatacao",["limite"]="",["paginas_examinadas"]=new JsonArray()
                });
            var lote=ProvasDoGrupo.Vincular(grupo,entrada,inventario,temas,[],
                new JsonObject { ["leituras"]=leituras },Sessao,false,default);
            var anteriores=new Dictionary<int,JsonObject>();
            foreach (int secao in RespostaDeSecao.Ordem(grupo,catalogo,secoes))
            {
                var f=new Formulario(grupo,secao,secoes,catalogo,lote.Provas,anteriores);
                var r=Resposta(secao);
                r.Remove("por_ocorrencia");
                if (f.Esquema["properties"]!["por_ocorrencia"]?["properties"] is JsonObject obrigatorias)
                {
                    string id=Assert.Single(obrigatorias).Key;
                    Assert.True(decididas.Add(id));
                    r["por_ocorrencia"]=new JsonObject { [id]=Obrigatoria(id,secao,"E1") };
                }
                var d=f.Decodificar(r);
                anteriores[secao]=d;
                Assert.True(conferidas.Add(secao));
                Assert.Equal("folha.pdf",Assert.Single(d["pecas_usadas"]!.AsArray())!.ToString());
                Assert.StartsWith($"g{grupo:00}_",Assert.Single(d["evidencias_usadas"]!.AsArray())!.ToString());
            }
        }
        Assert.Equal(Enumerable.Range(1,28),conferidas.Order());
        Assert.Equal(catalogo.Count,decididas.Count);
    }

    [Theory]
    [InlineData("por_secao_texto")]
    [InlineData("ocorrencia_nula")]
    [InlineData("ocorrencia_texto")]
    [InlineData("extra_nulo")]
    [InlineData("extra_lista")]
    public void respostas_malformadas_devolvem_erro_de_dados_para_correcao_dirigida_da_secao(string falha)
    {
        var f=Form();
        var r=Resposta();
        switch (falha)
        {
            case "por_secao_texto": r["por_secao"]="inválido"; break;
            case "ocorrencia_nula": r["por_ocorrencia"]![Altura]=null; break;
            case "ocorrencia_texto": r["por_ocorrencia"]![Altura]="texto"; break;
            case "extra_nulo": r["conclusoes"]!.AsArray().Add((JsonNode?)null); break;
            case "extra_lista": r["conclusoes"]!.AsArray().Add(new JsonArray()); break;
        }
        Assert.Throws<InvalidDataException>(()=>f.Decodificar(r));
        Assert.NotNull(f.Decodificar(Resposta())["por_ocorrencia"]);
    }

    [Fact]
    public void checklist_isola_secao_1_sem_absorver_a_10_ou_capitulos_vizinhos()
    {
        using var p=Ambiente.PastaDeTeste("checklist-secao");
        var arquivo=Path.Combine(p,"checklist.md");
        File.WriteAllText(arquivo,"Prefácio\r\n## 1. Documentação\r\nVerifique.\r\n### Nota\r\nDetalhe\r\n## 10. Área\r\nOutro texto\r\n");
        var parte=Formulario.Checklist(arquivo,1);
        Assert.Contains("### Nota",parte);
        Assert.DoesNotContain("Outro texto",parte);
        Assert.DoesNotContain("Prefácio",parte);
        Assert.Throws<InvalidDataException>(()=>Formulario.Checklist(arquivo,3));
    }
}
