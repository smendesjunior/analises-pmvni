using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;
using Provas = Pmvni.Agentes.OrquestradorAnalise.ProvasPorSecao;

namespace Pmvni.Agentes.Testes;

public sealed class ProvasPorSecaoTestes : IDisposable
{
    readonly PastaTeste raiz = Ambiente.PastaDeTeste("origens-secao");
    readonly string pasta;
    const string Sessao = "11111111-bb49-4dcb-9c39-e1b375e17e5d";
    const string SessaoMapa = "22222222-bb49-4dcb-9c39-e1b375e17e5d";
    const string Tema = "OF-ALTURA";
    static string Sha(int n) => new(n == 1 ? 'a' : 'b',64);
    readonly JsonObject entrada = new()
    {
        ["ultimo_emitido"] = "arquivo-anterior.pdf",
        ["pecas"] = new JsonArray(
            new JsonObject { ["relativo"]="projeto.pdf",["sha256"]=Sha(1) },
            new JsonObject { ["relativo"]="atos.pdf",["sha256"]=Sha(2) })
    };
    readonly JsonObject inventario = new()
    {
        ["id_execucao"]="sintetica", ["versao_leitura"]=2, ["paginacao_incerta"]=new JsonArray(),
        ["paginas"]=new JsonArray(Pagina(1,1),Pagina(1,2),Pagina(1,3),Pagina(2,1))
    };

    public ProvasPorSecaoTestes() => pasta = Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
    public void Dispose() => raiz.Dispose();

    static JsonObject Pagina(int n,int pagina) => new()
    {
        ["peca"]=n, ["pagina"]=pagina, ["sha256"]=Sha(n), ["leitura"]="ia", ["id_sessao"]=SessaoMapa,
        ["legibilidade"]="legivel", ["versao"]=pagina==2 ? "anterior" : "proposta", ["tipo"]="prancha",
        ["identificacao"]=$"Folha {n}.{pagina}", ["leitura_documental"]=$"Dado {n}.{pagina}",
        ["evidencia"]="Margem direita", ["limitacao"]="", ["width55"]=550, ["height55"]=550
    };

    JsonObject Folha(int numero) => inventario["paginas"]![numero-1]!.AsObject();

    static JsonObject Leitura(string origem, string natureza="constatacao", params string[] escopo) => new()
    {
        ["origem"]=origem, ["local"]="Corte B, piso ao forro", ["natureza"]=natureza,
        ["leitura"]="Altura indicada de 2,80 m", ["limite"]="", ["paginas_examinadas"]=JsonSerializer.SerializeToNode(escopo)
    };
    static JsonObject Resposta(params JsonObject[] leituras) => new()
    {
        ["leituras"]=new JsonObject { [Tema]=new JsonArray(leituras) },
        ["reenquadrar"]=new JsonArray()
    };
    static JsonObject Indicacao(string estado="lida",string limite="",string evidencia="Cota vertical") =>
        new() { ["estado"]=estado, ["evidencia"]=evidencia, ["limite"]=limite };

    JsonObject Imagem(int id=1,int pagina=1)
    {
        var versao = "pmvni.recorte.v1";
        string extrator = new('e',64);
        int[] regiao = [0,0,1,1];
        var chave = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(new object[] { versao,Sha(1),pagina,55,regiao,extrator })));
        var dir = Directory.CreateDirectory(Path.Combine(raiz,"cache-pecas",chave)).FullName;
        string png = Path.Combine(dir,"pagina.png");
        File.WriteAllBytes(png,Convert.FromBase64String(pagina!=1 ?
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=" :
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aVnUAAAAASUVORK5CYII="));
        string hash = EstadoDisco.Ler(png).Sha256.ToLowerInvariant();
        File.WriteAllText(Path.Combine(dir,"sha256"),hash);
        File.WriteAllText(Path.Combine(dir,"origem.json"), JsonSerializer.Serialize(new
        {
            versao,sha256_pdf=Sha(1),pagina,dpi=55,regiao,extrator_sha256=extrator,sha256_png=hash
        }));
        return new JsonObject
        {
            ["imagem"]=id, ["peca"]=1, ["pagina"]=pagina, ["alvo"]="corte", ["local"]="Corte B", ["dpi"]=55,
            ["caixa"]=new JsonArray(0,0,1,1), ["arquivo"]=png, ["hash_png"]=hash
        };
    }

    Provas.Lote Vincular(JsonObject resposta,JsonArray? imagens=null,bool ampliar=true,string sessao=Sessao,
        CancellationToken ct=default) =>
        Provas.Vincular(8,entrada,inventario,[Tema],imagens ?? [],resposta,sessao,ampliar,ct,pasta);

    [Fact]
    public void cada_tema_e_perguntado_uma_vez_e_as_secoes_sem_ocorrencia_nao_somem()
    {
        var catalogo = JsonNode.Parse("""
            [{"id":"OF-FORA","grupo_dono":2,"secoes":[3]},{"id":"OF-LUZ","grupo_dono":8,"secoes":[13,14]}]
            """)!.AsArray();
        Assert.Equal(new[] { "OF-LUZ","S12" }, Provas.Temas(8,[12,13,14],catalogo));
        Assert.Equal(new[] { "S26","S27","S28" }, Provas.Temas(15,[26,27,28],catalogo));
        Assert.Equal(new[] { "S22" }, Provas.Temas(13,[22],catalogo));
        var esquema = Provas.Formulario([Tema],["P1_1"],["I1"],["P1_1","P1_2"]);
        var campos = esquema["properties"]!;
        var leitura = campos["leituras"]!["properties"]![Tema]!["items"]!["properties"]!;
        Assert.True(JsonNode.DeepEquals(new JsonArray("I1","P1_1"),leitura["origem"]!["enum"]));
        Assert.True(JsonNode.DeepEquals(new JsonArray("P1_1","P1_2"),leitura["paginas_examinadas"]!["items"]!["enum"]));
        Assert.NotNull(campos["reenquadrar"]);
        Assert.False(esquema["additionalProperties"]!.GetValue<bool>());
        Assert.Throws<InvalidDataException>(()=>Provas.Formulario([],["P1_1"],[],[]));
        Assert.Throws<InvalidDataException>(()=>Provas.Formulario([Tema],[],[],["P1_1"]));
    }

    [Fact]
    public void mapa_mantem_paginas_para_reenquadrar_mas_nao_expoe_trecho_inapto_como_prova()
    {
        Folha(2)["legibilidade"]="ilegivel";
        Folha(2)["limitacao"]="Borda dobrada";
        Folha(3)["id_sessao"]="sem origem";
        inventario["paginacao_incerta"]=new JsonArray(2);
        var paginas = Provas.Paginas(inventario);
        Assert.Equal(new[] { "P1_1","P1_2","P2_1" },paginas.Keys);
        var mapa = Provas.MapaDeLeitura(paginas,inventario);
        Assert.Contains("Dado 1.1",mapa);
        Assert.Contains("Borda dobrada",mapa);
        Assert.DoesNotContain("Dado 1.2",mapa);
        Assert.DoesNotContain("Dado 2.1",mapa);
        Assert.DoesNotContain("P1_3",mapa);
        var lote = Vincular(Resposta(Leitura("P1_2"),Leitura("P1_3"),Leitura("P2_1"),Leitura("P1_4"),Leitura("P1_1")));
        Assert.Single(lote.Provas);
        Assert.Equal("P1_1",lote.Provas.First().Value!["origem_ia"]!["pagina"]!.ToString());
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("-")]
    [InlineData("…")]
    [InlineData("...")]
    [InlineData("NoNe")]
    [InlineData("null")]
    public void marcador_vazio_da_ia_nao_e_prova_documental(string valor)
    {
        Folha(1)["leitura_documental"] = valor;
        Folha(2)["evidencia"] = valor;
        Assert.Empty(Vincular(Resposta(Leitura("P1_1"),Leitura("P1_2"))).Provas);
    }

    [Fact]
    public void leitura_da_proposta_e_contraprova_historica_preservam_vinculos_distintos_e_limites()
    {
        Folha(2)["legibilidade"]="parcial";
        Folha(2)["limitacao"]="Prancha anterior cortada";
        var resposta = Resposta(Leitura("P1_1"), Leitura("P1_2","contraprova"));
        string antes = resposta.ToJsonString();
        var lote = Vincular(resposta);
        Assert.Equal(2,lote.Provas.Count);
        Assert.Equal(antes,resposta.ToJsonString());
        Assert.True(JsonNode.DeepEquals(lote.Provas,Vincular(resposta).Provas));
        foreach (var (id,p) in lote.Provas)
        {
            Assert.Matches("^g08_[a-f0-9]{16}$",id);
            Assert.Equal(Tema,p!["ocorrencia"]!.ToString());
            Assert.Equal("projeto.pdf",p["fonte"]!["arquivo"]!.ToString());
            Assert.Equal("",p["fonte"]!["recorte"]!.ToString());
            var origem=p["origem_ia"]!;
            Assert.Equal(Sessao,origem["sessao"]!.ToString());
            Assert.Equal(SessaoMapa,origem["sessao_pagina"]!.ToString());
            Assert.Equal(Sha(1),origem["sha256_pdf"]!.ToString());
            bool antiga = p["fonte"]!["pagina"]!.GetValue<int>()==2;
            Assert.Equal(antiga ? "anterior" : "proposta",origem["versao"]!.ToString());
            Assert.Equal(antiga,p["valor"]!.ToString().Contains("Prancha anterior cortada"));
        }
    }

    [Fact]
    public void mesma_regiao_pode_servir_a_dois_temas_com_ids_de_prova_distintos_sem_confundir_pecas()
    {
        var temas = new[] { "OF-ALTURA","OF-COTAS","S14" };
        var leituras = new JsonObject();
        foreach (string tema in temas) leituras[tema] = new JsonArray(Leitura("P1_1"));
        var resposta = new JsonObject { ["leituras"]=leituras };
        var lote = Provas.Vincular(8,entrada,inventario,temas,[],resposta,Sessao,false,default);
        Assert.Equal(3,lote.Provas.Count);
        Assert.Equal(2,lote.Provas.Count(v=>v.Value!["ocorrencia"]!=null));
        Assert.Equal("S14",lote.Provas.Single(v=>v.Value!["tema_secao"]!=null).Value!["tema_secao"]!.ToString());
    }

    [Fact]
    public void busca_com_escopo_explicito_inclui_pagina_de_origem_e_as_demais_realmente_examinadas()
    {
        var leitura = Leitura("P1_2","busca","P1_1","P1_2","P1_3","P2_1");
        var lote = Vincular(Resposta(leitura));
        var prova = Assert.Single(lote.Provas).Value!;
        Assert.True(JsonNode.DeepEquals(leitura["paginas_examinadas"],prova["origem_ia"]!["paginas_examinadas"]));
        Assert.Equal(2,prova["fonte"]!["pagina"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("origem_omitida")]
    [InlineData("sem_leitura")]
    [InlineData("paginacao_incerta")]
    [InlineData("inexistente")]
    [InlineData("duplicada")]
    [InlineData("sha_incorreto")]
    [InlineData("somente_recorte")]
    [InlineData("só_historico")]
    public void busca_sem_escopo_de_paginas_conferidas_nao_gera_prova(string erro)
    {
        string[] codigos = ["P1_1","P1_2","P1_3"];
        switch (erro)
        {
            case "origem_omitida": codigos=["P1_2"]; break;
            case "sem_leitura": Folha(2)["leitura"]="pendente"; break;
            case "paginacao_incerta": inventario["paginacao_incerta"]=new JsonArray(1); break;
            case "duplicada": codigos=["P1_1","P1_1"]; break;
            case "sha_incorreto": Folha(2)["sha256"]=Sha(2); break;
            case "inexistente": codigos=["P1_1","P9_7"]; break;
            case "somente_recorte": codigos=["I1"]; break;
            case "só_historico": codigos=["P1_1","arquivo-anterior.pdf"]; break;
        }
        Assert.Empty(Vincular(Resposta(Leitura("P1_1","busca",codigos))).Provas);
    }

    [Theory]
    [InlineData("constatacao")]
    [InlineData("contraprova")]
    public void apenas_busca_recebe_escopo_de_outras_paginas(string natureza)
    {
        Assert.Empty(Vincular(Resposta(Leitura("P1_1",natureza,"P1_1","P1_2"))).Provas);
    }

    [Fact]
    public void sessao_peca_tema_e_cancelamento_sao_verificados_antes_de_aceitar_prova()
    {
        var resposta=Resposta(Leitura("P1_1"));
        Assert.Throws<InvalidDataException>(()=>Vincular(resposta,sessao:Guid.Empty.ToString("D")));
        Assert.Throws<InvalidDataException>(()=>Vincular(resposta,sessao:"sessao-sem-id"));
        Assert.ThrowsAny<OperationCanceledException>(()=>Vincular(resposta,ct:new CancellationToken(true)));
        Folha(1)["sha256"]=Sha(2);
        Assert.Throws<InvalidDataException>(()=>Vincular(resposta));
        resposta["leituras"]=new JsonObject { ["S12"]=new JsonArray() };
        Assert.Throws<InvalidDataException>(()=>Vincular(resposta));
    }

    [Theory]
    [InlineData("regiao_errada")]
    [InlineData("ilegivel")]
    public void imagem_sem_leitura_nao_serve_de_prova_e_a_vizinha_nao_e_trocada(string estado)
    {
        var imagens=new JsonArray(Imagem(1,1),Imagem(2,2));
        var resposta=Resposta(Leitura("I1"),Leitura("I2"));
        resposta["imagens"]=new JsonObject
        {
            ["I1"]=Indicacao(estado,"O corte não aparece.",""),
            ["I2"]=Indicacao("parcial","Falta a extremidade superior.")
        };
        var lote=Vincular(resposta,imagens);
        Assert.Equal(2,lote.Regioes.Count);
        Assert.Equal(estado,lote.Regioes[0]!["estado"]!.ToString());
        Assert.Null(imagens[0]!["estado"]);
        var prova=Assert.Single(lote.Provas).Value!;
        var origem=prova["origem_ia"]!;
        Assert.Equal("P1_2",origem["pagina"]!.ToString());
        Assert.Equal(2,prova["fonte"]!["pagina"]!.GetValue<int>());
        Assert.Equal(imagens[1]!["arquivo"]!.ToString(),prova["fonte"]!["recorte"]!.ToString());
        Assert.Equal(imagens[1]!["hash_png"]!.ToString(),origem["sha256_png"]!.ToString());
        Assert.True(JsonNode.DeepEquals(imagens[1]!["caixa"],origem["caixa"]));
        Assert.Contains("Falta a extremidade superior",prova["valor"]!.ToString());
    }

    [Theory]
    [InlineData("lida","","")]
    [InlineData("parcial","","trecho medido")]
    [InlineData("parcial","limite","")]
    [InlineData("regiao_errada","","")]
    [InlineData("ilegivel","","")]
    [InlineData("vista","limite","texto")]
    public void cada_imagem_requer_indicio_ou_limite_compativel_com_o_estado(string estado,string limite,string evidencia)
    {
        var r=Resposta(Leitura("I1"));
        r["imagens"]=new JsonObject { ["I1"]=Indicacao(estado,limite,evidencia) };
        Assert.Throws<InvalidDataException>(()=>Vincular(r,new JsonArray(Imagem())));
    }

    [Theory]
    [InlineData("troca")]
    [InlineData("relativa")]
    [InlineData("conteudo")]
    [InlineData("nao_png")]
    [InlineData("comprovante")]
    [InlineData("outra_pasta")]
    [InlineData("sem_caixa")]
    [InlineData("caixa_negativa")]
    [InlineData("estouro")]
    [InlineData("altura_zero")]
    public void recorte_trocado_invalido_ou_sem_caixa_integra_nao_pode_ser_vinculado(string falha)
    {
        var img=Imagem();
        string png=img["arquivo"]!.ToString();
        string hash=Path.Combine(Path.GetDirectoryName(png)!,"sha256");
        switch (falha)
        {
            case "troca": img["arquivo"]=Imagem(2,2)["arquivo"]!.ToString(); break;
            case "relativa": img["arquivo"]="pagina.png"; break;
            case "conteudo": File.AppendAllText(png,"alterado"); break;
            case "nao_png":
                File.WriteAllText(png,new string('x',128));
                img["hash_png"]=EstadoDisco.Ler(png).Sha256;
                File.WriteAllText(hash,img["hash_png"]!.ToString());
                break;
            case "comprovante": File.WriteAllText(hash,new string('0',64)); break;
            case "outra_pasta":
                string outro=Path.Combine(pasta,"pagina.png");
                File.Copy(png,outro);
                img["arquivo"]=outro;
                break;
            case "sem_caixa": img.Remove("caixa"); break;
            case "caixa_negativa": img["caixa"]![1]=-1; break;
            case "estouro": img["caixa"]![0]=int.MaxValue; break;
            case "altura_zero": img["caixa"]![3]=0; break;
        }
        var r=Resposta(Leitura("I1"));
        r["imagens"]=new JsonObject { ["I1"]=Indicacao() };
        Assert.Throws<InvalidDataException>(()=>Vincular(r,new JsonArray(img)));
    }

    [Fact]
    public void recorte_sem_leitura_da_folha_sustenta_constatacao_mas_nao_busca_da_pagina_inteira()
    {
        Folha(1)["legibilidade"]="ilegivel";
        var e=Provas.Formulario([Tema],[],["I1"],["P1_1","P1_2"],[]);
        var colunas=e["properties"]!["leituras"]!["properties"]![Tema]!["items"]!["properties"]!;
        Assert.True(JsonNode.DeepEquals(new JsonArray("constatacao","contraprova"),colunas["natureza"]!["enum"]));
        Assert.Equal(2,e["properties"]!["reenquadrar"]!["items"]!["properties"]!["pagina"]!["enum"]!.AsArray().Count);
        var r=Resposta(Leitura("I1","busca","P1_1"));
        r["imagens"]=new JsonObject { ["I1"]=Indicacao() };
        Assert.Empty(Vincular(r,new JsonArray(Imagem())).Provas);
        r["leituras"]![Tema]=new JsonArray(Leitura("I1"));
        Assert.Single(Vincular(r,new JsonArray(Imagem())).Provas);
        e=Provas.Formulario([Tema],["P1_2"],["I1"],["P1_1","P1_2"],["P1_2"]);
        var examinadas=e["properties"]!["leituras"]!["properties"]![Tema]!["items"]!["properties"]!["paginas_examinadas"]!;
        Assert.True(JsonNode.DeepEquals(new JsonArray("P1_2"),examinadas["items"]!["enum"]));
    }

    [Fact]
    public void escopo_de_busca_nao_pode_abranger_folha_pendente_mesmo_com_um_recorte_lido()
    {
        Folha(2)["leitura"]="pendente";
        var r=Resposta(Leitura("I1","busca","P1_1","P1_2","P1_3"));
        r["imagens"]=new JsonObject { ["I1"]=Indicacao() };
        Assert.Empty(Vincular(r,new JsonArray(Imagem())).Provas);
    }

    [Fact]
    public void reenquadramento_requer_pagina_e_tema_validos_e_e_unico_na_etapa_inicial()
    {
        static JsonObject Caixa(string tema,string pagina,int x=80) => new()
        {
            ["tema"]=tema,["pagina"]=pagina,["motivo"]="Amplie a laje",["x"]=x,["y"]=80,["largura"]=300,["altura"]=100
        };
        var r=Resposta();
        r["reenquadrar"]=new JsonArray(Caixa("OUTRO","P1_1"),Caixa(Tema,"I1"),Caixa(Tema,"P1_1",990),
            Caixa(Tema,"P1_2"),Caixa(Tema,"P1_3"));
        var (tema,alvo)=Assert.Single(Vincular(r).Ampliacoes);
        Assert.Equal(Tema,tema);
        Assert.Equal(2,alvo.Pagina.Pagina);
        Assert.Equal(new[] {80,80,300,100},alvo.Caixa);
        var salvo=Provas.GuardarDetalhes(new(){[tema]=alvo});
        Assert.Null(salvo[0]!["arquivo"]);
        var paginas=Provas.Paginas(inventario);
        var retomado=Assert.Single(Provas.Reenquadramentos(salvo,paginas,[tema]));
        Assert.Equal(tema,retomado.Tema);
        Assert.Equal(alvo.Chave,retomado.Alvo.Chave);
        Assert.Empty(Provas.Reenquadramentos(salvo,paginas,["OUTRO"]));
        salvo[0]!["largura"]=1200;
        Assert.Empty(Provas.Reenquadramentos(salvo,paginas,[tema]));
        Assert.Empty(Vincular(r,ampliar:false).Ampliacoes);
    }
}
