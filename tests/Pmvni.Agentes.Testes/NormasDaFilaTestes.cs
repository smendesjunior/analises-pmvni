using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class NormasDaFilaTestes
{
    static JsonObject Ocorrencia(int grupo, string id, params string[] normas) => new()
    {
        ["id"] = id, ["grupo_dono"] = grupo, ["normas"] = new JsonArray(normas.Select(n => (JsonNode)n).ToArray())
    };

    static JsonObject Trecho(string texto, int pagina = 12) => new() { ["pagina"] = pagina, ["texto"] = texto };

    static JsonObject Base(string norma) => new()
    {
        ["id"] = norma, ["situacao"] = "OK", ["integridade"] = "conferida",
        ["arquivo"] = "ficticia.pdf", ["caminho_pdf"] = "PastaPrivada/ficticia.pdf", ["sha256"] = new string('a', 64),
        ["vigencia"] = new JsonObject { ["situacao"] = "vigente", ["conferido_em"] = "2026-01-01" }
    };

    static JsonObject Artigos(string[] args)
    {
        var normas = Base(args[0]);
        var itens = new JsonArray();
        foreach (var n in args[2].Split(','))
            itens.Add(new JsonObject
            {
                ["consulta"] = $"art. {n}", ["situacao"] = "OK", ["proximo"] = null,
                ["total_trechos"] = 1, ["trechos"] = new JsonArray(Trecho($"Texto de teste {n}."))
            });
        normas["artigos"] = itens;
        return normas;
    }

    [Fact]
    public async Task somente_dono_e_ids_exatos_sem_duplicar_ou_antecipar_gatilho()
    {
        var consultas = new List<string[]>();
        var oc = new JsonArray(Ocorrencia(3,"OF-A","norma_codigo-obras_art-10","norma_pdm_art-4"),
            Ocorrencia(3,"OF-AB","norma_codigo-obras_art-101"), Ocorrencia(3,"OF-B","norma_codigo-obras_art-10"),
            Ocorrencia(2,"OF-C","norma_codigo-civil_art-1301"), Ocorrencia(3,"GT-D","norma_pdm_art-60"));
        var antes = oc.DeepClone();
        var r = await OrquestradorAnalise.NormasDaFilaAsync(oc,[3],["OF-A","OF-B","OF-C"],(nome,args) =>
        {
            Assert.Equal("consultar-norma.mjs",nome);
            consultas.Add(args);
            return Task.FromResult(Artigos(args));
        });
        Assert.True(JsonNode.DeepEquals(antes,oc));
        Assert.Equal(2,consultas.Count);
        Assert.Equal(["codigo-obras","--artigos","10","--cache","."],consultas[0]);
        Assert.Equal(["pdm","--artigos","4","--cache","."],consultas[1]);
        Assert.Empty(r["lacunas"]!.AsArray());
        Assert.Equal("conferida",r["normas"]!["pdm"]!["integridade"]!.ToString());
        Assert.Equal("vigente",r["normas"]!["pdm"]!["vigencia"]!["situacao"]!.ToString());
        var d = r["dispositivos"]![0]!;
        Assert.Equal("10",d["artigo"]!.ToString());
        Assert.Equal("Texto de teste 10.",d["trechos"]![0]!["texto"]!.ToString());
        Assert.Equal(12,d["trechos"]![0]!["pagina"]!.GetValue<int>());
        Assert.DoesNotContain("PastaPrivada",r.ToJsonString());
        Assert.Contains("aplicabilidade",r["orientacao"]!.ToString());
        var semId = await OrquestradorAnalise.NormasDaFilaAsync(oc,[3],["OF-X"],(_,_)=>throw new InvalidOperationException());
        Assert.Equal(0,semId["consultas"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(false,3)]
    [InlineData(true,4)]
    public async Task limita_lotes_por_grupo_e_total_priorizando_municipais(bool varios,int teto)
    {
        var oc = new JsonArray(Ocorrencia(3,"OF-A","norma_outra_art-5","norma_pdm_art-73"),
            Ocorrencia(varios ? 7 : 3,"OF-B",Enumerable.Range(1,16).Select(i=>$"norma_codigo-obras_art-{i}").ToArray()));
        var chamadas = new List<string[]>();
        var r = await OrquestradorAnalise.NormasDaFilaAsync(oc,[3,7],[],(_,args)=>
        {
            Assert.InRange(args[2].Split(',').Length,1,4);
            Assert.Equal("--artigos",args[1]);
            chamadas.Add(args);
            return Task.FromResult(Artigos(args));
        });
        Assert.Equal(teto,chamadas.Count);
        Assert.Equal("codigo-obras",chamadas[0][0]);
        Assert.Equal("pdm",chamadas[1][0]);
        Assert.NotEmpty(r["lacunas"]!.AsArray());
        Assert.True(r.ToJsonString().Length <= 8000);
    }

    [Fact]
    public async Task separa_a_lacuna_de_um_artigo_da_redacao_anterior_e_da_continuacao_de_outro()
    {
        var oc = new JsonArray(Ocorrencia(8,"OF-A","norma_codigo-obras_art-90","norma_codigo-obras_art-91"));
        var r = await OrquestradorAnalise.NormasDaFilaAsync(oc,[8],[],(_,args)=>
        {
            var dado=Artigos(args);
            dado["integridade"]="cache";
            var disponivel=dado["artigos"]![0]!;
            disponivel["trechos"]![0]!["redacao"]="possivel_anterior";
            disponivel["proximo"]=1;disponivel["total_trechos"]=3;
            dado["artigos"]![1]=new JsonObject { ["consulta"]="art. 91",["situacao"]="LACUNA",["motivo"]="Falta o artigo 91." };
            return Task.FromResult(dado);
        });
        var d=Assert.Single(r["dispositivos"]!.AsArray())!;
        Assert.Equal("possivel_anterior",d["trechos"]![0]!["redacao"]!.ToString());
        Assert.True(d["truncado"]!.GetValue<bool>());
        Assert.Equal(["codigo-obras","art. 90","1"],d["complemento"]!.AsArray().Select(n=>n!.ToString()));
        Assert.Contains("Falta o artigo 91",r["lacunas"]!.ToJsonString());
    }

    [Fact]
    public async Task corte_local_retoma_o_trecho_parcial_em_vez_de_saltar_para_a_pagina_seguinte()
    {
        var oc = new JsonArray(Ocorrencia(8,"OF-A",Enumerable.Range(1,8).Select(i=>$"norma_codigo-obras_art-{i}").ToArray()));
        var r = await OrquestradorAnalise.NormasDaFilaAsync(oc,[8],[],(_,args)=>
        {
            var dado=Artigos(args);
            foreach(var a in dado["artigos"]!.AsArray())
            {
                a!["trechos"]=new JsonArray(Trecho(new string('á',1400)),Trecho("Segundo trecho",13));
                a["total_trechos"]=4;a["proximo"]=2;
            }
            return Task.FromResult(dado);
        });
        Assert.True(r.ToJsonString().Length<=8000);
        Assert.Equal(8,r["dispositivos"]!.AsArray().Count);
        foreach(var d in r["dispositivos"]!.AsArray())
        {
            Assert.True(d!["truncado"]!.GetValue<bool>());
            Assert.Equal("0",d["complemento"]![2]!.ToString());
            Assert.NotEmpty(d["trechos"]![0]!["texto"]!.ToString());
        }
    }

    [Fact]
    public async Task anexo_exato_da_pagina_identificada_sem_confundir_vi_e_viii()
    {
        var oc = new JsonArray(Ocorrencia(4,"OF-A","norma_pdm_anexo-vi"));
        var r = await OrquestradorAnalise.NormasDaFilaAsync(oc,[4],[],(_,args)=>
        {
            var fonte=Base("pdm");
            if(args[1]=="--sumario") fonte["sumario"]=new JsonArray("ANEXO VIII · p.74","ANEXO VI · p.72");
            else
            {
                Assert.Equal("--pagina",args[1]);Assert.Equal("72",args[2]);
                fonte["pagina"]=72;fonte["texto"]="ANEXO V\nNão usar\nANEXO VI\nQuadro fictício\nANEXO VII\nNão usar";
            }
            return Task.FromResult(fonte);
        });
        var d=Assert.Single(r["dispositivos"]!.AsArray())!;
        Assert.Contains("Quadro fictício",d["trechos"]![0]!["texto"]!.ToString());
        Assert.DoesNotContain("Não usar",d["trechos"]![0]!["texto"]!.ToString());
        Assert.Equal(2,r["consultas"]!.GetValue<int>());
    }

    [Fact]
    public async Task rejeita_norma_divergente_e_cache_integro_sem_fonte_legitima()
    {
        var oc = new JsonArray(Ocorrencia(3,"OF-A","norma_pdm_art-12","norma_../arquivo_art-5","norma_--todas_art-1"));
        foreach (var erro in new Action<JsonObject>[]
        {
            o=>o["id"]="outra", o=>o["integridade"]="catalogo", o=>o["sha256"]="invalido",
            o=>o["artigos"]![0]!["consulta"]="art. 120",o=>o["artigos"]![0]!["trechos"]![0]!["pagina"]=0,
            o=>o["vigencia"]!["situacao"]="substituida"
        })
        {
            var r=await OrquestradorAnalise.NormasDaFilaAsync(oc,[3],[],(_,args)=>
            {
                Assert.Equal("pdm",args[0]);var dado=Artigos(args);erro(dado);return Task.FromResult(dado);
            });
            Assert.Empty(r["dispositivos"]!.AsArray());Assert.NotEmpty(r["lacunas"]!.AsArray());
            Assert.DoesNotContain("Texto de teste",r.ToJsonString());
        }
    }

    [Fact]
    public async Task falha_de_leitura_e_lacuna_nao_impedem_a_proxima_consulta_e_cancelamento_propaga()
    {
        var oc = new JsonArray(Ocorrencia(7,"OF-A","norma_codigo-obras_art-10","norma_pdm_art-6","norma_codigo-civil_art-1301"));
        var r = await OrquestradorAnalise.NormasDaFilaAsync(oc,[7],[],(_,args)=>args[0] switch
        {
            "codigo-obras"=>throw new IOException("PastaPrivada"),
            "pdm"=>Task.FromResult(new JsonObject {["situacao"]="LACUNA",["motivo"]="Fonte indisponível"}),
            _=>Task.FromResult(Artigos(args))
        });
        Assert.Equal(2,r["lacunas"]!.AsArray().Count);Assert.Single(r["dispositivos"]!.AsArray());
        Assert.DoesNotContain("PastaPrivada",r.ToJsonString());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>
            OrquestradorAnalise.NormasDaFilaAsync(oc,[7],[],(_,_)=>throw new OperationCanceledException()));
    }

    [Fact]
    public async Task recibo_da_secao_conserva_referencia_e_versao_sem_levar_caminho_ao_modelo()
    {
        var origens = new OrquestradorAnalise.OrigensNormativas();
        var oc = new JsonArray(Ocorrencia(6, "OF-A", "norma_codigo-obras_art-10"));
        var caminho = Path.Combine(Path.GetTempPath(), "PastaPrivada", "ficticia.pdf");
        var pacote = await OrquestradorAnalise.NormasDaFilaAsync(oc, [6], ["OF-A"], (_, args) =>
        {
            var dado = Artigos(args);
            dado["caminho_pdf"] = caminho;
            dado["sha256_norma"] = new string('b', 64);
            origens.Anotar(dado);
            return Task.FromResult(dado);
        }, porSecao: true);
        Assert.DoesNotContain("PastaPrivada", pacote.ToJsonString());
        var recibo = Assert.Single(origens.Recibos(9, pacote))!;
        Assert.Equal(9, (int)recibo["secao"]!);
        Assert.Equal("codigo-obras", (string?)recibo["id"]);
        Assert.Equal(caminho, (string?)recibo["caminho_pdf"]);
        Assert.Equal(new string('b', 64), (string?)recibo["sha256_norma"]);
        Assert.Equal("vigente", (string?)recibo["vigencia"]!["situacao"]);
        Assert.DoesNotContain("Texto de teste", recibo.ToJsonString());
        var dispositivo = Assert.Single(recibo["dispositivos"]!.AsArray())!;
        Assert.Equal("artigo", (string?)dispositivo["tipo"]);
        Assert.Equal("10", (string?)dispositivo["consulta"]);
        Assert.Equal(12, (int)dispositivo["paginas"]![0]!);
    }

    [Fact]
    public void consulta_de_referencia_licenciada_sem_texto_registra_a_lacuna_sem_atribuir_dispositivo()
    {
        var origens = new OrquestradorAnalise.OrigensNormativas();
        var referencia = Base("nbr-9999");
        referencia["situacao"] = "LACUNA";
        referencia["modo"] = "licenciada";
        referencia["caminho_indice"] = Path.Combine(Path.GetTempPath(), "ficticia.json");
        referencia["sha256_norma"] = new string('e',64);
        origens.Anotar(referencia);
        var recibo = Assert.Single(origens.Recibos(21, new JsonObject()))!;
        Assert.Equal("licenciada", (string?)recibo["modo"]);
        Assert.Null(recibo["caminho_pdf"]);
        Assert.Empty(recibo["dispositivos"]!.AsArray());
    }

    [Fact]
    public void recusa_grupos_com_versoes_distintas_do_mesmo_pdf()
    {
        JsonObject Grupo(int n) => new() { ["id"] = n, ["normas_consultadas"] = new JsonArray(
            new JsonObject { ["id"] = "pdm", ["sha256"] = new string('a',64), ["sha256_norma"] = new string('b',64) }) };
        var outro = Grupo(7);
        var matriz = new JsonObject { ["grupos"] = new JsonArray(Grupo(3), outro) };
        OrquestradorAnalise.ConferirVersoesNormativas(matriz);
        outro["normas_consultadas"]![0]!["sha256_norma"] = new string('c',64);
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.ConferirVersoesNormativas(matriz));
    }

    [Fact]
    public async Task versao_alterada_entre_lotes_invalida_tambem_trechos_sob_a_referencia_antiga()
    {
        var oc = new JsonArray(Ocorrencia(8, "OF-A",
            Enumerable.Range(1, 9).Select(n => $"norma_codigo-obras_art-{n}").ToArray()));
        var vezes = 0;
        var r = await OrquestradorAnalise.NormasDaFilaAsync(oc,[8],[],(_, args) =>
        {
            var dado = Artigos(args);
            dado["sha256"] = new string(++vezes == 1 ? 'a' : 'b', 64);
            return Task.FromResult(dado);
        });
        Assert.Equal(2,vezes);
        Assert.Empty(r["dispositivos"]!.AsArray());
        Assert.False(r["normas"]!.AsObject().ContainsKey("codigo-obras"));
        Assert.Equal(9,r["lacunas"]!.AsArray().Count);
    }

    [Fact]
    public async Task item_numerado_preserva_licenca_vigencia_inconclusiva_e_indicacao_de_continuacao()
    {
        var oc = new JsonArray(Ocorrencia(10, "OF-A", "norma_nbr-9050_6.6"),
            Ocorrencia(10, "GT-X", "norma_pdm_art-1"));
        var r = await OrquestradorAnalise.NormasDaFilaAsync(oc, [10], [], (_, args) =>
        {
            Assert.Equal(["nbr-9050", "--item", "6.6", "--cache", "."], args);
            var dado = Base("nbr-9050");
            dado["licenca"] = "Não redistribuir.";
            dado["vigencia"]!["situacao"] = "a_confirmar";
            dado["item"] = "6.6";
            dado["trechos"] = new JsonArray(Trecho("Trecho fictício 6.6."));
            dado["proximo"] = 1;
            dado["total_trechos"] = 2;
            return Task.FromResult(dado);
        });
        Assert.Equal(1,r["consultas"]!.GetValue<int>());
        Assert.Single(r["lacunas"]!.AsArray());
        Assert.Equal("Não redistribuir.",r["normas"]!["nbr-9050"]!["licenca"]!.ToString());
        Assert.Equal("a_confirmar",r["normas"]!["nbr-9050"]!["vigencia"]!["situacao"]!.ToString());
        var d = Assert.Single(r["dispositivos"]!.AsArray())!;
        Assert.Equal(["nbr-9050","--item","6.6","1"],d["complemento"]!.AsArray().Select(x=>x!.ToString()));
    }
}
