using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class SintesePorSecaoTestes
{
    const string LeituraDaAusencia = "O Depósito não possui portas, janelas ou outros vãos no perímetro conferido.";
    static readonly string[] Controles = ["cotas","areas_indices","esquadrias_ambientes","qgis_identidade",
        "topografia_condicionantes","operacao_fisica","compatibilizacao","conclusoes_pendencias"];

    sealed class Caso
    {
        static readonly string Hash = new('a',64);
        internal int Grupo;
        internal JsonObject Roteiro,Inventario,Provas=new();
        internal JsonArray Pecas;
        internal Dictionary<int,JsonObject> Respostas=new();
        internal JsonObject Saida=new();
        internal string Pedido="";
        internal JsonObject? Esquema;
        internal int Chamadas;
        internal Caso(int grupo,bool diagrama=false)
        {
            Grupo=grupo;
            int[] numeros=grupo switch {1=>[1,2],5=>[6,7,25],6=>[8,9],8=>[12,13,14],15=>[26,27,28],_=>[]};
            var secoes=new JsonArray();
            foreach (var n in numeros)
            {
                var modelo=new JsonObject {["numero"]=n};
                if(n==28) modelo["checks"]=new JsonObject(Controles.Select(k=>new KeyValuePair<string,JsonNode?>(k,new JsonObject())));
                secoes.Add(modelo);
                var id=$"prova_{n}";
                Respostas.Add(n,new JsonObject
                {
                    ["por_secao"]=new JsonObject { [n.ToString()]=new JsonObject { ["numero"]=n,["estado"]="ANALISADO",
                        ["exame"]="concluido",["evidencia"]="Prancha 1",["provas"]=new JsonArray(id),["lacunas"]=new JsonArray() } },
                    ["evidencias_usadas"]=new JsonArray(id), ["pecas_usadas"]=new JsonArray("a.pdf"), ["conclusoes"]=new JsonArray()
                });
                Provas[id]=new JsonObject { ["valor"]="Leitura localizada.",["fonte"]=new JsonObject {
                    ["arquivo"]="a.pdf", ["pagina"]=1, ["local"]="Quadro" } };
            }
            var blocos=new JsonObject();
            if(grupo==8)
            {
                var p=Provas["prova_13"]!;
                p["valor"]=LeituraDaAusencia;
                p["ocorrencia"]="OF-ILUMINACAO-VENTILACAO";
                p["origem_ia"]=new JsonObject {["natureza"]="constatacao", ["sessao"]="sessao-13",
                    ["pagina"]="P1_1",["sha256_pdf"]=Hash};
                p["fonte"]!["local"]="Planta do depósito";
            }
            if(grupo==6)
            {
                blocos["indices"]=new JsonObject();
                if(diagrama) blocos["diagrama"]=new JsonObject();
            }
            Roteiro=new JsonObject
            {
                ["id_execucao"]="teste", ["arquivos"]=new JsonObject
                {
                    [$"grupo-{grupo:00}.json"]=new JsonObject { ["id_execucao"]="teste",["id"]=grupo,["secoes"]=secoes },
                    [$"itens-grupo-{grupo:00}.json"]=new JsonObject { ["id_execucao"]="teste",["grupo"]=grupo,["blocos"]=blocos }
                }
            };
            Inventario=new JsonObject { ["id_execucao"]="teste",["paginas"]=new JsonArray(new JsonObject
                {["peca"]=1,["pagina"]=1,["leitura"]="ia",["sha256"]=Hash,["categoria"]="projetos"}) };
            Pecas=new JsonArray(new JsonObject {["peca"]="a.pdf",["pagina"]=1,["sha256"]=Hash,
                ["vistas"]=new JsonArray(),["quadros"]=new JsonArray(),["prancha"]="Folha 1"});
        }
        internal Task<JsonObject?> Rodar(CancellationToken ct=default) =>
            OrquestradorAnalise.SintetizarSecoesAsync(Grupo,Roteiro,Inventario,Pecas,Provas,Respostas,
                "Diagnóstico da tentativa anterior.",(pedido,esquema)=>{
                    Chamadas++; Pedido=pedido; Esquema=esquema; return Task.FromResult(Saida);
                },ct);
    }

    static JsonNode Ler(JsonObject resposta,string chave,string? campo=null) =>
        JsonNode.Parse((string)(campo is null ? resposta[chave]! : resposta[chave]![campo]!)!)!;

    [Theory]
    [InlineData("C1", "requirement")]
    [InlineData("C1", "result")]
    [InlineData("C1", "evidence")]
    [InlineData("C1", "opening")]
    [InlineData("C1", "light_basis")]
    [InlineData("T1", "fraction_rule_version")]
    [InlineData("T1", "fraction_source")]
    [InlineData("T1", "counted_openings")]
    public async Task uma_linha_inconsistente_nao_recompra_o_quadro_inteiro(string id,string campo)
    {
        var c=new Caso(8);
        var correta=Aberturas();
        var bloco=id=="C1" ? "opening_calculations" : "opening_totals";
        var incompleta=correta.DeepClone().AsObject();
        var errada=incompleta[bloco]![0]!;
        if(campo=="fraction_rule_version") errada["result"]="CONTA_CONFERE";
        else if(campo is "evidence" or "counted_openings") errada[campo]=new JsonArray();
        else errada[campo]="";
        var antes=incompleta.ToJsonString();
        int chamadas=0;
        var r=await OrquestradorAnalise.SintetizarSecoesAsync(8,c.Roteiro,c.Inventario,c.Pecas,c.Provas,c.Respostas,
            "",(pedido,esquema)=>{
                if(++chamadas==1) return Task.FromResult(incompleta);
                Assert.Equal([id],esquema["properties"]!.AsObject().Select(p=>p.Key));
                Assert.DoesNotContain("Leituras de referência do grupo",pedido);
                Assert.DoesNotContain("a.pdf, página 1, quadro e planta",pedido);
                return Task.FromResult(new JsonObject { [id]=correta[bloco]![0]!.DeepClone() });
            },CancellationToken.None);
        Assert.Equal(2,chamadas);
        Assert.Equal(antes,incompleta.ToJsonString());
        foreach(var k in new[]{"opening_calculations","opening_totals","door_review"})
            Assert.True(JsonNode.DeepEquals(correta[k],Ler(r!,"complementar_json",k)));
    }

    [Theory]
    [InlineData("identidade")][InlineData("extra")][InlineData("fração")][InlineData("prova")]
    public async Task reparo_do_total_nao_troca_ambiente_nem_aceita_conclusao_sem_base(string caso)
    {
        var c=new Caso(8);
        var inicial=Aberturas();
        inicial["opening_totals"]![0]!["result"]="CONTA_CONFERE";
        int chamadas=0;
        await Assert.ThrowsAsync<InvalidDataException>(()=>OrquestradorAnalise.SintetizarSecoesAsync(8,c.Roteiro,
            c.Inventario,c.Pecas,c.Provas,c.Respostas,"",(pedido,esquema)=>{
                if(++chamadas==1) return Task.FromResult(inicial);
                var s=new JsonObject { ["T1"]=Aberturas()["opening_totals"]![0]!.DeepClone() };
                switch(caso)
                {
                    case "identidade": s["T1"]!["environment"]="Outra"; break;
                    case "extra": s["C1"]=new JsonObject(); break;
                    case "fração": s["T1"]!["result"]="NAO_ATENDE"; break;
                    case "prova": s["T1"]!["evidence"]=new JsonArray(); break;
                }
                return Task.FromResult(s);
            },CancellationToken.None));
        Assert.Equal(2,chamadas);
        Assert.Equal("CONTA_CONFERE",inicial["opening_totals"]![0]!["result"]!.ToString());
    }

    [Theory]
    [InlineData("counted")][InlineData("element_type")][InlineData("floor_area")]
    [InlineData("nominal_area")][InlineData("useful_light")][InlineData("movable_area")]
    public async Task corrigir_justificativa_nao_autoriza_trocar_medida_ou_uso_do_vao(string campo)
    {
        var c=new Caso(8);
        var primeira=Aberturas();
        primeira["opening_calculations"]![0]!["requirement"]="";
        int chamadas=0;
        await Assert.ThrowsAsync<InvalidDataException>(()=>OrquestradorAnalise.SintetizarSecoesAsync(8,c.Roteiro,
            c.Inventario,c.Pecas,c.Provas,c.Respostas,"",(pedido,esquema)=>{
                if(++chamadas==1) return Task.FromResult(primeira);
                var troca=Aberturas()["opening_calculations"]![0]!.DeepClone();
                if(campo=="counted") troca[campo]=false;
                else if(campo=="element_type") troca[campo]="JANELA";
                else if(campo=="floor_area") troca[campo]=null;
                else troca[campo]=77;
                return Task.FromResult(new JsonObject { ["C1"]=troca });
            },CancellationToken.None));
        Assert.Equal(2,chamadas);
    }

    [Theory]
    [InlineData("opening_totals","fraction")][InlineData("opening_totals","total_area")]
    [InlineData("opening_calculations","nominal_area")][InlineData("opening_calculations","floor_area")]
    public async Task areas_negativas_nao_sao_aceitas(string chave,string campo)
    {
        var c=new Caso(8){Saida=Aberturas()};
        c.Saida[chave]![0]![campo]=-1;
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        Assert.Equal(1,c.Chamadas);
    }

    [Fact]
    public async Task sintetiza_historico_apenas_apos_identificar_a_busca_sem_redigila_automaticamente()
    {
        var c=new Caso(1){ Saida=JsonNode.Parse("""
            {"arquivo":"","pendencias":[],"sem_pendencias":"Anexo a.pdf, p. 1, sem despacho para confronto."}
            """)!.AsObject() };
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        Assert.Equal("",(string?)c.Saida["arquivo"]);
        Assert.Contains("Busca nos anexos selecionados",c.Pedido);
        Assert.Contains("Diagnóstico da tentativa anterior.",c.Pedido);
        Assert.True(c.Esquema!["properties"]!.AsObject().ContainsKey("arquivo"));
        c.Saida["arquivo"]="Busca nos anexos selecionados";
        var r=await c.Rodar();
        var arquivos=Converter(c,r!);
        Assert.True(JsonNode.DeepEquals(c.Pecas,arquivos["inventario-pecas.json"]));
        Assert.True(JsonNode.DeepEquals(c.Pecas,Ler(r!,"apoio_json")));
        Assert.True(JsonNode.DeepEquals(c.Saida,Ler(r!,"blocos_especiais_json","historico_reanalise")));
        Assert.Equal(2,c.Chamadas);
        c.Saida["pendencias"]=new JsonArray(new JsonObject { ["origem"]="Folha 1" });
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
    }

    [Fact]
    public async Task origem_errada_secao_ausente_e_cancelamento_nao_fazem_pergunta()
    {
        var c=new Caso(1);
        c.Inventario["id_execucao"]="outra";
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        c.Inventario["id_execucao"]="teste";
        c.Pecas[0]!["sha256"]=new string('b',64);
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        Assert.Equal(0,c.Chamadas);
        c=new Caso(5);
        c.Respostas.Remove(6);
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        Assert.Equal(0,c.Chamadas);
        c=new Caso(8);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>c.Rodar(new CancellationToken(true)));
        Assert.Equal(0,c.Chamadas);
        foreach (var n in Enumerable.Range(1,15).Except([1,5,6,8,15]))
        {
            c=new Caso(n);
            Assert.Null(await c.Rodar());
            Assert.Equal(0,c.Chamadas);
        }
    }

    [Fact]
    public async Task preserva_transcricao_e_parciais_da_mesma_peca_exigindo_cadeia_real_ou_limitacao()
    {
        var c=new Caso(5){ Saida=JsonNode.Parse("""
            {"pranchas":[{"peca":"a.pdf","pagina":1,"vistas":[{"nome":"Planta","recorte":"",
              "cotas":["3,00"],"niveis":[],"areas":[],"rotulos":[]}],"quadros":{"areas":[],"esquadrias":[]},"lacunas":[]}],
             "dimension_chains":[{"location":"a.pdf, p. 1","alignment":"horizontal A-B","unit":"m","status":"VERIFICADO",
              "result":"Parciais iguais à cota geral.","evidence":["Planta p. 1, A-B"],"partials":[1,2],"overall":3,"difference":0}]}
            """)!.AsObject() };
        var r=(await c.Rodar())!;
        Assert.True(JsonNode.DeepEquals(c.Saida["pranchas"],Ler(r,"apoio_json")["pranchas"]));
        Assert.True(JsonNode.DeepEquals(c.Saida["dimension_chains"],Ler(r,"complementar_json","dimension_chains")));
        var arquivos=Converter(c,r);
        Assert.Equal("teste",(string?)arquivos["transcricao-pranchas.json"]["id_execucao"]);
        Assert.True(JsonNode.DeepEquals(c.Saida["dimension_chains"],arquivos["grupo-05.json"]["dimension_chains"]));
        var vista=c.Saida["pranchas"]![0]!["vistas"]![0]!;
        vista["recorte"]="externo.png";
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        vista["recorte"]="recorte.png";
        c.Provas["prova_6"]!["fonte"]!["recorte"]="recorte.png";
        Assert.NotNull(await c.Rodar());
        c.Provas["prova_6"]!["fonte"]!["pagina"]=2;
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        vista["recorte"]="";
        c.Saida["pranchas"]![0]!["pagina"]=2;
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        c.Saida["pranchas"]![0]!["pagina"]=1;
        var cadeia=c.Saida["dimension_chains"]![0]!.AsObject();
        Assert.Equal("m",(string?)arquivos["grupo-05.json"]["dimension_chains"]![0]!["unit"]);
        cadeia["unit"]="cm";
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        cadeia.Remove("unit");
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        cadeia["unit"]="m";
        c.Saida["dimension_chains"]![0]!["partials"]=new JsonArray();
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        c.Saida["dimension_chains"]=new JsonArray();
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
    }

    static JsonObject Indices()
    {
        var linhas=new JsonArray();
        foreach (var icone in new[]{"plot","to","ca","tp","pav","afa"})
            linhas.Add(new JsonObject { ["icone"]=icone,["nome"]="Índice",["descricao"]="Referência do teste",["calculo"]="Leitura do quadro",
                ["projeto"]="3 m",["limite"]="A confirmar",["situacao"]="PENDENTE",["texto"]="Verificar o quadro da folha 1." });
        return new JsonObject { ["zona"]="A confirmar",["observacao"]="Cenários revistos.",["linhas"]=linhas,["sem_calculo"]=null,
            ["declaracoes"]=new JsonArray(new JsonObject { ["rotulo"]="Área",["valor"]="12 m²",["fonte"]="Quadro p. 1" }) };
    }

    [Fact]
    public async Task seis_indices_do_roteiro_com_e_sem_diagrama()
    {
        var c=new Caso(6);
        c.Saida["indices"]=Indices();
        var r=(await c.Rodar())!;
        Assert.Equal("",(string?)r["blocos_especiais_json"]!["diagrama"]);
        Assert.False(Converter(c,r)["itens-grupo-06.json"]["blocos"]!.AsObject().ContainsKey("diagrama"));
        Assert.False(c.Esquema!["properties"]!.AsObject().ContainsKey("diagrama"));
        Assert.Equal(6,Ler(r,"blocos_especiais_json","indices")["linhas"]!.AsArray().Count);
        c.Saida["indices"]!["linhas"]![0]!["icone"]="ca";
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        c=new Caso(6,true);
        c.Saida["indices"]=Indices();
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        c.Saida["diagrama"]=JsonNode.Parse("""
          {"nota":"Desenho conforme a folha 1.","sem_calculo":null,
           "planta":{"testada":"3 m","profundidade":"4 m","limites_confirmados":false,
           "permeavel":{"titulo":"Permeável","linha1":"Declarado","linha2":"A conferir","linha2_destaque":true},
           "edificacao":["Térreo"],"beiral":"Sem cota","lateral":["Lateral A","Lateral B"],"frente":"1 m","fundos":"2 m"},
           "volumetria":{"altura_esquerda":["Corte A"],"altura_direita":["Corte B"]},"chamadas":[]}
          """);
        foreach (var a in new[]{"lote","permeavel","edificacao","lateral","telhado","altura"})
            c.Saida["diagrama"]!["chamadas"]!.AsArray().Add(new JsonObject {["ancora"]=a,["titulo"]="Chamada",["situacao"]="PENDENTE",["texto"]="Folha 1"});
        r=(await c.Rodar())!;
        Assert.Equal(6,Ler(r,"blocos_especiais_json","diagrama")["chamadas"]!.AsArray().Count);
        Assert.Equal(6,Converter(c,r)["itens-grupo-06.json"]["blocos"]!["diagrama"]!["chamadas"]!.AsArray().Count);
        c.Saida["diagrama"]!["chamadas"]!.AsArray().RemoveAt(1);
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
    }

    static JsonObject Aberturas() => JsonNode.Parse("""
        {"opening_rule_version":2,
         "iluminacao":{"fonte":"a.pdf, página 1, quadro e planta","sem_calculo":null,"abrangencia":[],"sem_vaos":[],
           "ambientes":[{"nome":"Sala","situacao":"PENDENTE","vaos":[{"codigo":"P1","tipo":"Porta","area":"1,50 m²","sem_area":""}],
           "minimo":[{"texto":"Piso conforme leitura"}],"textos":["Fração a conferir"]}]},
         "opening_calculations":[{"environment":"Sala","opening":"P1","element_type":"PORTA","floor_area":9,
             "requirement":"Critério a conferir","nominal_area":1.5,"useful_light":null,"movable_area":null,"result":"Faltou detalhe.",
             "light_basis":"Área envidraçada a confirmar","ventilation_basis":"Largura útil a confirmar",
             "counted":true,"pertence_ao_ambiente":true,"exclusion_reason":"","evidence":["a.pdf p. 1"]}],
         "opening_totals":[{"environment":"Sala","floor_area":9,"fraction":null,"fraction_source":"Aplicação em conferência",
             "fraction_rule_version":null,"required_area":null,"counted_openings":["P1"],"total_area":1.5,"result":"PENDENTE",
             "rule":"JANELA_MAIS_PORTA","no_door_reason":"","evidence":["Quadro de a.pdf p. 1"]}],
         "door_review":{"doors":[{"environment":"Sala","opening":"P1","evidence":["a.pdf p. 1"]}],
             "evidence":["Planta e quadro p. 1"],"no_relevant_doors_reason":""}}
        """)!.AsObject();

    [Fact]
    public async Task cruza_portas_calculos_totais_e_quadro_sem_preencher_medidas_ausentes()
    {
        var c=new Caso(8){ Saida=Aberturas() };
        var antes=c.Saida.ToJsonString();
        var r=(await c.Rodar())!;
        Assert.Equal(antes,c.Saida.ToJsonString());
        Assert.Equal("2",(string?)r["complementar_json"]!["opening_rule_version"]);
        var arquivos=Converter(c,r);
        Assert.Equal(2,(int)arquivos["grupo-08.json"]["opening_rule_version"]!);
        Assert.Equal("Sala",(string?)arquivos["itens-grupo-08.json"]["blocos"]!["iluminacao"]!["ambientes"]![0]!["nome"]);
        Assert.Null(Ler(r,"complementar_json","opening_calculations")[0]!["useful_light"]);
        Assert.False(Ler(r,"blocos_especiais_json","iluminacao").AsObject().ContainsKey("sem_calculo"));
        foreach(var mudar in new Action<JsonObject>[]
        {
            d=>d["opening_rule_version"]=1, d=>d["door_review"]!["doors"]=new JsonArray(),
            d=>d["opening_calculations"]![0]!["light_basis"]="",
            d=>d["opening_calculations"]![0]!["pertence_ao_ambiente"]=null,
            d=>d["opening_calculations"]![0]!["pertence_ao_ambiente"]=false,
            d=>d["opening_totals"]![0]!["counted_openings"]=new JsonArray("J1"),
            d=>d["opening_totals"]![0]!["environment"]="Quarto",
            d=>d["iluminacao"]!["ambientes"]![0]!["vaos"]![0]!["codigo"]="Outro",
            d=>d["iluminacao"]!["fonte"]=" ", d=>d["opening_totals"]=new JsonArray(),
            d=>d["opening_calculations"]![0]!["counted"]=false
        })
        {
            c.Saida=Aberturas(); mudar(c.Saida);
            await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        }
    }

    [Fact]
    public async Task lacuna_de_vista_exige_fonte_motivo_e_evidencia_sem_simular_ambientes()
    {
        var c=new Caso(8){Saida=JsonNode.Parse("""
            {"opening_rule_version":2,"opening_calculations":[],"opening_totals":[],
             "door_review":{"doors":[],"evidence":["a.pdf p. 1"],"no_relevant_doors_reason":"Somente cobertura."},
             "iluminacao":{"fonte":"a.pdf página 1","ambientes":[],"abrangencia":[],"sem_vaos":[],"sem_calculo":{"motivo":"Planta de cobertura sem ambientes.","evidencia":"Vista da cobertura p. 1"}}}
            """)!.AsObject()};
        var r=(await c.Rodar())!;
        Assert.NotNull(Ler(r,"blocos_especiais_json","iluminacao")["sem_calculo"]);
        c.Saida["iluminacao"]!["sem_calculo"]=null;
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
    }

    static JsonObject QuadroComLacuna(bool ausencia)
    {
        var dados = Aberturas();
        var luz = dados["iluminacao"]!;
        luz["abrangencia"]!.AsArray().Add("O pavimento superior repete o tipo examinado.");
        luz["sem_vaos"]!.AsArray().Add(new JsonObject
        {
            ["nome"] = "Depósito",
            ["condicao"] = ausencia ? "AUSENCIA_COMPROVADA" : "LEITURA_INCONCLUSIVA",
            ["comprovacao"] = ausencia ? new JsonObject { ["prova"]="E2", ["trecho"]=LeituraDaAusencia } : null,
            ["motivo"] = ausencia ? "A planta e os cortes mostram panos cegos." : "O perímetro está ilegível.",
            ["minimo"] = "Mínimo informado na leitura de teste de 1,20 m².",
            ["resultado"] = ausencia ? "Não atinge o mínimo." : "Confirmar na planta cotada."
        });
        var total = JsonNode.Parse("""
            {"environment":"Depósito","floor_area":6,"fraction":0.2,"fraction_source":"Critério do ensaio",
             "fraction_rule_version":1,"required_area":1.2,"counted_openings":[],"total_area":null,"result":"PENDENTE",
             "rule":"JANELA_MAIS_PORTA","no_door_reason":"Sem porta identificável no perímetro conferido.",
             "evidence":["Peça 1, p. 1, planta e cortes do depósito."]}
            """)!.AsObject();
        if (ausencia) { total["total_area"] = 0; total["result"] = "NAO_ATENDE"; }
        dados["opening_totals"]!.AsArray().Add(total);
        return dados;
    }

    [Theory]
    [InlineData("resumo")]
    [InlineData("alheia")]
    [InlineData("repetida")]
    public async Task ausencia_preserva_o_vinculo_com_a_leitura_original_mesmo_fora_do_resumo(string variante)
    {
        var c=new Caso(8){ Saida=QuadroComLacuna(true) };
        const string motivo="Leitura do perímetro • incluiu os cortes.";
        c.Saida["iluminacao"]!["sem_vaos"]![0]!["motivo"]=motivo;
        if (variante=="resumo") c.Provas["prova_13"]!["valor"]=new string('x',960)+" "+LeituraDaAusencia;
        if (variante=="alheia") c.Provas.Remove("prova_14");
        if (variante=="repetida")
        {
            c.Respostas[12]["por_secao"]!["12"]!["provas"]!.AsArray().Add("prova_13");
            c.Respostas[12]["evidencias_usadas"]!.AsArray().Add("prova_13");
        }
        var arquivos=Converter(c,(await c.Rodar())!);
        if (variante=="resumo") Assert.Contains("texto omitido por extens",c.Pedido);
        Assert.Contains("prova_localizada",c.Pedido);
        var luz=arquivos["itens-grupo-08.json"]["blocos"]!["iluminacao"]!;
        var registro=Assert.Single(luz["sem_vaos"]!.AsArray())!;
        Assert.Equal(motivo,(string?)registro["motivo"]);
        Assert.Equal(1,(int)registro["indice_abrangencia"]!);
        Assert.Equal("prova_13",(string?)registro["comprovacao"]!["prova"]);
        Assert.Equal("P1",(string?)registro["comprovacao"]!["peca"]);
        Assert.Equal(1,(int)registro["comprovacao"]!["pagina"]!);
        Assert.Contains(motivo,(string?)luz["abrangencia"]![1]);
        Assert.Equal(1,(int)arquivos["grupo-08.json"]["opening_totals"]![1]!["fraction_rule_version"]!);
    }

    [Fact]
    public async Task ausencia_nao_se_sustenta_com_busca_ou_prova_desvinculada()
    {
        foreach(var alterar in new Action<Caso>[]
        {
            c=>c.Provas.Remove("prova_13"),
            c=>c.Provas["prova_13"]!["origem_ia"]!["natureza"]="busca",
            c=>c.Provas["prova_13"]!["origem_ia"]!["pagina"]="P1_2",
            c=>c.Provas["prova_13"]!["origem_ia"]!["sha256_pdf"]=new string('b',64),
            c=>c.Provas["prova_13"]!["fonte"]!["local"]=null,
            c=>c.Provas["prova_13"]!["fonte"]!["pagina"]=2,
            c=>c.Provas["prova_13"]!["ocorrencia"]="OF-OUTRO",
            c=>c.Provas["prova_13"]!["valor"]="Texto vizinho · Limite da leitura — "+LeituraDaAusencia,
            c=>c.Respostas[13]["por_secao"]!["13"]!["exame"]="sem_vista",
            c=>c.Saida["iluminacao"]!["sem_vaos"]![0]!["comprovacao"]=null,
            c=>c.Saida["iluminacao"]!["sem_vaos"]![0]!["comprovacao"]!["prova"]="E1",
            c=>c.Saida["iluminacao"]!["sem_vaos"]![0]!["comprovacao"]!["trecho"]="Depósito sem porta.",
            c=>{ c.Saida["iluminacao"]!["sem_vaos"]![0]!["nome"]="Depósito 1";
                c.Saida["opening_totals"]![1]!["environment"]="Depósito 1"; },
            c=>c.Saida["opening_totals"]![1]!["fraction_rule_version"]=null,
            c=>c.Saida["opening_totals"]![1]!["fraction_rule_version"]=0,
            c=>c.Saida["opening_totals"]![1]!["fraction_rule_version"]=-1
        })
        {
            var c=new Caso(8){ Saida=QuadroComLacuna(true) };
            alterar(c);
            await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        }
        var lacuna=new Caso(8){Saida=QuadroComLacuna(false)};
        lacuna.Provas.Remove("prova_13");
        var iluminacao=Ler((await lacuna.Rodar())!,"blocos_especiais_json","iluminacao");
        Assert.Equal("LEITURA_INCONCLUSIVA",(string?)iluminacao["sem_vaos"]![0]!["condicao"]);
    }

    static string EmitirQuadro(JsonNode luz)
    {
        using var pasta = Ambiente.PastaDeTeste("g8-emissao");
        var caminho = Path.Combine(pasta, "dados.json");
        var dados = JsonFiel.Ler(File.ReadAllBytes(Ambiente.Corpus("curto.json")));
        dados["iluminacao"] = luz.DeepClone();
        var modelo = ModeloOficial.Carregar();
        var recebido = JsonFiel.Escrever(dados);
        var conteudo = Importador.Importar(recebido, caminho, modelo, ContextoUsuario.Atual());
        var pacote = Path.Combine(pasta, "luz.rpmvni");
        Pacote.Gravar(pacote, conteudo, null);
        var aberto = Pacote.Ler(pacote, completarMapa: false).Conteudo;
        var efetivo = DadosEfetivos.Gerar(aberto.Projeto, apresentarContaNominal: true);
        var render = RelatorioRenderer.Renderizar(efetivo.Json, caminho,
            new OpcoesRender(false, false, ImagensSoNaPasta: true, EditarTextos: true), modelo);
        Assert.Empty(ConferenciaRevisao.Erros(aberto.Projeto));
        Assert.True(render.Ok, string.Join(" ", render.Erros));
        return System.Net.WebUtility.HtmlDecode(render.Html);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task quadro_distingue_nota_geral_e_ambiente_sem_vao_ate_a_emissao(bool ausencia)
    {
        var caso = new Caso(8) { Saida = QuadroComLacuna(ausencia) };
        var antes = caso.Saida.DeepClone();
        var arquivos = Converter(caso, (await caso.Rodar())!);
        Assert.True(JsonNode.DeepEquals(antes, caso.Saida));
        Assert.Contains("abrangencia", caso.Pedido);
        var luz = arquivos["itens-grupo-08.json"]["blocos"]!["iluminacao"]!;
        var ficha = arquivos["grupo-08.json"];
        Assert.Single(luz["ambientes"]!.AsArray());
        Assert.Single(luz["ambientes"]![0]!["vaos"]!.AsArray());
        Assert.Equal(2, luz["abrangencia"]!.AsArray().Count);
        Assert.Single(ficha["opening_calculations"]!.AsArray());
        Assert.Single(ficha["door_review"]!["doors"]!.AsArray());
        Assert.True(JsonNode.DeepEquals(antes["opening_totals"], ficha["opening_totals"]));
        var html = EmitirQuadro(luz);
        Assert.Contains("O pavimento superior repete o tipo examinado.", html);
        Assert.Contains("Depósito", html);
        Assert.Contains("Peça 1, p. 1, planta e cortes do depósito.", html);
        Assert.Contains(ausencia ? "Não atinge o mínimo." : "Confirmar na planta cotada.", html);
        Assert.DoesNotContain(ausencia ? "O perímetro está ilegível." : "A planta e os cortes mostram panos cegos.", html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task quadro_sem_linhas_preserva_a_observacao_e_a_prova_da_ausencia_ou_da_limitacao(bool ausencia)
    {
        var caso = new Caso(8) { Saida = QuadroComLacuna(ausencia) };
        caso.Saida["iluminacao"]!["ambientes"] = new JsonArray();
        caso.Saida["opening_calculations"] = new JsonArray();
        caso.Saida["opening_totals"]!.AsArray().RemoveAt(0);
        caso.Saida["door_review"]!["doors"] = new JsonArray();
        caso.Saida["door_review"]!["no_relevant_doors_reason"] = "Não há porta identificável na vista conferida.";
        await Assert.ThrowsAsync<InvalidDataException>(() => caso.Rodar());
        caso.Saida["iluminacao"]!["sem_calculo"] = new JsonObject
        {
            ["motivo"] = "Nenhuma abertura identificada para compor a tabela.",
            ["evidencia"] = "Peça 1, p. 1, planta."
        };
        var arquivos = Converter(caso, (await caso.Rodar())!);
        var luz = arquivos["itens-grupo-08.json"]["blocos"]!["iluminacao"]!;
        Assert.Empty(luz["ambientes"]!.AsArray());
        Assert.Empty(arquivos["grupo-08.json"]["opening_calculations"]!.AsArray());
        Assert.Single(arquivos["grupo-08.json"]["opening_totals"]!.AsArray());
        Assert.True(JsonNode.DeepEquals(caso.Saida["iluminacao"]!["sem_calculo"], luz["sem_calculo"]));
        var html = EmitirQuadro(luz);
        Assert.Contains("O pavimento superior repete o tipo examinado.", html);
        Assert.Contains("Peça 1, p. 1, planta e cortes do depósito.", html);
        Assert.Contains(ausencia ? "Não atinge o mínimo." : "Confirmar na planta cotada.", html);
    }

    [Fact]
    public async Task lacuna_nao_substitui_uma_abertura_real_e_nao_vira_area_zero()
    {
        var caso = new Caso(8);
        foreach (var mudar in new Action<JsonObject>[]
        {
            d => d["iluminacao"]!["abrangencia"]![0] = " ",
            d => d["iluminacao"]!["sem_vaos"]![0]!["nome"] = "Sala",
            d => d["iluminacao"]!["sem_vaos"]![0]!["motivo"] = "",
            d => d["iluminacao"]!["sem_vaos"]![0]!["resultado"] = "—",
            d => d["iluminacao"]!["sem_vaos"]![0]!["minimo"] = "",
            d => d["iluminacao"]!["sem_vaos"]![0]!["condicao"] = "AUSENCIA_COMPROVADA",
            d => d["iluminacao"]!["ambientes"]![0]!["vaos"] = new JsonArray(),
            d => d["iluminacao"]!["fonte"] = new JsonObject { ["local"] = "Planta" },
            d => d["opening_totals"]!.AsArray().RemoveAt(1),
            d => d["opening_totals"]![1]!["result"] = "CONTA_CONFERE",
            d => d["opening_totals"]![1]!["result"] = "NAO_ATENDE",
            d => d["opening_totals"]![1]!["total_area"] = 0,
            d => d["opening_totals"]![1]!["counted_openings"] = new JsonArray("P1"),
            d => d["opening_totals"]![1]!["evidence"] = new JsonArray(),
            d => d["opening_totals"]![1]!["no_door_reason"] = "",
            d => d["opening_calculations"]![0]!["environment"] = "Depósito",
            d => d["door_review"]!["doors"]![0]!["environment"] = "Depósito"
        })
        {
            caso.Saida = QuadroComLacuna(false);
            mudar(caso.Saida);
            await Assert.ThrowsAsync<InvalidDataException>(() => caso.Rodar());
        }
        caso.Saida = QuadroComLacuna(true);
        caso.Saida["opening_totals"]![1]!["required_area"] = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => caso.Rodar());
        caso.Saida = QuadroComLacuna(true);
        caso.Saida["opening_totals"]![1]!["total_area"] = 1;
        await Assert.ThrowsAsync<InvalidDataException>(() => caso.Rodar());
    }

    [Fact]
    public async Task abertura_sem_medida_continua_na_tabela_sem_inventar_area_ou_total()
    {
        var caso = new Caso(8) { Saida = Aberturas() };
        var porta = caso.Saida["iluminacao"]!["ambientes"]![0]!["vaos"]![0]!;
        porta["area"] = "";
        porta["sem_area"] = "Altura da porta sem cota.";
        var total = caso.Saida["opening_totals"]![0]!;
        total["total_area"] = null;
        var conta = caso.Saida["opening_calculations"]![0]!;
        conta["nominal_area"] = null;
        var arquivos = Converter(caso, (await caso.Rodar())!);
        var luz = arquivos["itens-grupo-08.json"]["blocos"]!["iluminacao"]!;
        Assert.True(JsonNode.DeepEquals(porta, luz["ambientes"]![0]!["vaos"]![0]));
        Assert.Null(arquivos["grupo-08.json"]["opening_totals"]![0]!["total_area"]);
        Assert.Contains("Altura da porta sem cota.", EmitirQuadro(luz));
        total["total_area"] = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => caso.Rodar());
        total["total_area"] = null;
        conta["nominal_area"] = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => caso.Rodar());
        conta["nominal_area"] = null;
        porta["area"] = "1,50 m²";
        await Assert.ThrowsAsync<InvalidDataException>(() => caso.Rodar());
    }

    [Fact]
    public async Task exige_os_oito_controles_e_numeros_da_consolidacao_sem_aceitar_fusao_de_lacuna()
    {
        var c=new Caso(15);
        var checks=new JsonObject();
        var linhas=new JsonArray();
        foreach(var topico in Controles)
        {
            checks[topico]=new JsonObject {["status"]="NÃO VERIFICÁVEL",["result"]="Vista sem referência de leitura.",["evidence"]=new JsonArray("Folha 1")};
            linhas.Add(new JsonObject {["numero"]=linhas.Count+1,["evidencia"]="Folha 1, verificação de "+topico});
        }
        c.Saida=new JsonObject {["checks"]=checks,["consolidacao"]=linhas,["consolidar"]=new JsonArray()};
        var r=(await c.Rodar())!;
        Assert.True(JsonNode.DeepEquals(checks,Ler(r,"complementar_json","checks")));
        Assert.True(JsonNode.DeepEquals(checks,Converter(c,r)["grupo-15.json"]["secoes"]![2]!["checks"]));
        Assert.Equal(8,Ler(r,"complementar_json","consolidacao").AsArray().Count);
        linhas[7]!["numero"]=7;
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        linhas[7]!["numero"]=8;
        c.Saida["consolidar"]!.AsArray().Add(JsonNode.Parse("""{"manter":"A","incorporar":["OF-LACUNAS"],"motivo":"Mesmo tema"}"""));
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        c.Saida["consolidar"]=new JsonArray();
        checks.Remove("operacao_fisica");
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
    }


    [Fact]
    public async Task exclusao_justificada_nao_altera_a_pertenca_da_porta()
    {
        var c=new Caso(8){Saida=Aberturas()};
        var porta=c.Saida["opening_calculations"]![0]!;
        porta["counted"]=false;
        porta["exclusion_reason"]="Sem demonstração da contribuição na peça consultada.";
        c.Saida["opening_totals"]![0]!["counted_openings"]=new JsonArray();
        c.Saida["opening_totals"]![0]!["total_area"]=null;
        var r=(await c.Rodar())!;
        var original=Ler(r,"complementar_json","opening_calculations")[0]!;
        Assert.True((bool)original["pertence_ao_ambiente"]!);
        Assert.False((bool)original["counted"]!);
        Assert.True(JsonNode.DeepEquals(porta,original));
        porta["exclusion_reason"]="";
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
    }

    [Fact]
    public async Task falta_de_geometria_preserva_seis_indices_e_a_justificativa_da_ia()
    {
        var c=new Caso(6,true);
        c.Saida["indices"]=Indices();
        c.Saida["diagrama"]=JsonNode.Parse("""
            {"nota":"Não foi possível relacionar os cortes.","planta":null,"volumetria":null,"chamadas":[],
             "sem_calculo":{"motivo":"Referência de altura ilegível.","evidencia":"Prancha 1, corte A."}}
            """);
        var r=(await c.Rodar())!;
        Assert.Equal(6,Ler(r,"blocos_especiais_json","indices")["linhas"]!.AsArray().Count);
        Assert.True(JsonNode.DeepEquals(c.Saida["diagrama"]!["sem_calculo"],Ler(r,"blocos_especiais_json","diagrama")["sem_calculo"]));
    }

    [Fact]
    public async Task nomes_de_arquivos_e_caminhos_nao_seguem_na_sintese_e_a_pagina_25_continua_disponivel()
    {
        var c=new Caso(5);
        const string nome="anexo-reservado.pdf", caminho="C:\\privado\\alias-interno.png";
        c.Pecas[0]!["peca"]=nome;
        c.Pecas[0]!["numero_peca"]=1;
        for (int i=2;i<=25;i++)
        {
            var pg=c.Inventario["paginas"]![0]!.DeepClone();
            pg["pagina"]=i;
            c.Inventario["paginas"]!.AsArray().Add(pg);
            var item=c.Pecas[0]!.DeepClone();
            item["pagina"]=i;
            c.Pecas.Add(item);
        }
        c.Provas["prova_6"]!["valor"]=new string('x',8600)+" contato pessoa@example.invalid";
        c.Provas["prova_6"]!["fonte"]=new JsonObject { ["arquivo"]=nome, ["pagina"]=25, ["recorte"]=caminho };
        c.Saida=JsonNode.Parse("""
            {"pranchas":[{"peca":"P1","pagina":25,"vistas":[{"nome":"Planta","recorte":"R1",
              "cotas":["3,00"],"niveis":[],"areas":[],"rotulos":[]}],"quadros":{"areas":[],"esquadrias":[]},"lacunas":[]}],
             "dimension_chains":[{"location":"Peça 1, p. 25","alignment":"horizontal A-B","unit":"m","status":"VERIFICADO",
              "result":"Divergência lida.","evidence":["Planta p. 25, A-B"],"partials":[2,2],"overall":5,"difference":-1}]}
            """)!.AsObject();
        var r=(await c.Rodar())!;
        Assert.Contains("25",c.Pedido);
        Assert.Contains("omitid",c.Pedido,StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(nome,c.Pedido);
        Assert.DoesNotContain("alias-interno",c.Pedido);
        Assert.DoesNotContain("@example.invalid",c.Pedido);
        Assert.DoesNotContain(new string('x',8000),c.Pedido);
        var folha=Ler(r,"apoio_json")["pranchas"]![0]!;
        Assert.Equal(nome,(string?)folha["peca"]);
        Assert.Equal(caminho,(string?)folha["vistas"]![0]!["recorte"]);
        Assert.Equal("P1",(string?)c.Saida["pranchas"]![0]!["peca"]);
        c.Saida["dimension_chains"]![0]!["difference"]=0;
        await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
    }

    [Theory]
    [InlineData("exemplo@example.invalid")]
    [InlineData("CPF {cpf-teste}")]
    [InlineData("00000000000")]
    [InlineData("00.000.000/0000-00")]
    [InlineData("(11) 90000-0000")]
    [InlineData("Código de validação: XYZ-EXEMPLO")]
    [InlineData(@"C:\restrito\imagem.png")]
    [InlineData(@"anexos\restrito\imagem.png")]
    [InlineData("ref123")]
    [InlineData("P1_25")]
    public async Task protege_texto_de_entrada_e_recusa_saida_com_identificadores_sem_repetir_o_valor(string dado)
    {
        dado=DocumentoSintetico.Preencher(dado);
        var c=new Caso(6);
        c.Saida["indices"]=Indices();
        c.Provas["prova_8"]!["valor"]="Referência técnica 10,50 m. "+dado;
        c.Respostas[9]["por_secao"]!["9"]!["evidencia"]="Peça 1 p. 1. "+dado;
        c.Saida["indices"]!["observacao"]="Verificar "+dado;
        var erro=await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
        Assert.DoesNotContain(dado,erro.Message);
        Assert.DoesNotContain(dado,c.Pedido);
        Assert.Contains("10,50 m",c.Pedido);
        c.Saida["indices"]!["observacao"]="Altura de 10,50 m, peça 1 p. 1.";
        Assert.NotNull(await c.Rodar());
    }

    [Theory]
    [InlineData("OF-999","OF-888",false)]
    [InlineData("OF-AREA","OF-888",false)]
    [InlineData("OF-AREA","G06-1",true)]
    public async Task fusoes_aceitam_so_ids_de_itens_conhecidos(string manter,string incorporado,bool aceita)
    {
        var c=new Caso(15);
        c.Roteiro["ids_anteriores"]=new JsonArray("OF-AREA","G06-1");
        var checks=new JsonObject();
        var linhas=new JsonArray();
        foreach(var topico in Controles)
        {
            checks[topico]=new JsonObject {["status"]="VERIFICADO",["result"]="Fontes confrontadas.",["evidence"]=new JsonArray("Folha 1")};
            linhas.Add(new JsonObject {["numero"]=linhas.Count+1,["evidencia"]="Folha 1, verificação de "+topico});
        }
        c.Saida=new JsonObject {["checks"]=checks,["consolidacao"]=linhas,["consolidar"]=new JsonArray(
            new JsonObject { ["manter"]=manter,["incorporar"]=new JsonArray(incorporado),["motivo"]="Mesma ocorrência." })};
        if (aceita) Assert.NotNull(await c.Rodar());
        else await Assert.ThrowsAsync<InvalidDataException>(()=>c.Rodar());
    }

    static IReadOnlyDictionary<string,JsonNode> Converter(Caso c,JsonObject sintese)
    {
        var partes=c.Respostas.ToDictionary(p=>p.Key,p=>p.Value.DeepClone().AsObject());
        var secoes=partes.Keys.ToArray();
        var catalogo=new JsonArray();
        if (c.Grupo!=15)
        {
            var n=secoes.First();
            catalogo.Add(new JsonObject { ["id"]="OF-TESTE",["grupo_dono"]=c.Grupo,["secoes"]=new JsonArray(n) });
            partes[n]["por_ocorrencia"]=new JsonObject { ["OF-TESTE"]=new JsonObject
            {
                ["id"]="OF-TESTE",["secao"]=n,["titulo"]="Leitura do quadro",["situacao"]="NAO_COMPROVADO",
                ["criterio"]="Critério do teste",["fato"]="Cota ausente",["evidencia"]="a.pdf p. 1",
                ["verificacao"]="Falta cota no quadro.",["base_legal"]="",["referencia"]="p. 1",["conferir"]="",
                ["providencia"]="Indicar a cota.",["provas"]=new JsonArray($"prova_{n}"),
                ["fonte"]=new JsonObject { ["arquivo"]="a.pdf",["pagina"]=1,["local"]="Quadro",["recorte"]="" }
            }};
        }
        var reunidas=RespostaDeSecao.Reunir(c.Grupo,catalogo,secoes,partes,sintese);
        return RespostaDoGrupo.DecodificarSessao(c.Grupo,"teste",reunidas,catalogo,secoes,porSecao:true);
    }
}
