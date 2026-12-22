using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using O = Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class DevolucaoPorSecaoTestes : IDisposable
{
    const string Execucao="ensaio-devolucao", Modelo="modelo-ficticio", Alvo="OF-ALVO", Vizinho="OF-VIZINHO";
    const string Motivo="Compare a leitura anterior com o corte inedito.";
    readonly PastaTeste raiz=Ambiente.PastaDeTeste("devolucao");
    readonly string pasta,registro,sessao=Guid.NewGuid().ToString("D");
    readonly JsonObject entrada,inventario;
    readonly JsonArray ocorrencias=new();
    readonly List<string> turnos=[];
    readonly Dictionary<int,string> imagens=[];
    readonly List<int> tamanhosDoMapa=[];
    string? ultima;
    Action? duranteDecisao;
    Action<int>? aoPreparar;
    bool textoPrincipal;

    static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    static string Assinar(JsonNode n)=>Hash(Encoding.UTF8.GetBytes(n.ToJsonString()));
    void Salvar(string nome,JsonNode dados)=>File.WriteAllText(Path.Combine(pasta,nome),dados.ToJsonString());
    JsonObject Ler(string nome)=>JsonNode.Parse(File.ReadAllText(Path.Combine(pasta,nome)))!.AsObject();
    static JsonNode Item(JsonNode lista,string id)=>lista.AsArray().Single(p=>p!["id"]!.ToString()==id)!;
    public void Dispose()=>raiz.Dispose();

    public DevolucaoPorSecaoTestes()
    {
        pasta=Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        registro=Directory.CreateDirectory(Path.Combine(raiz,"registro")).FullName;
        Directory.CreateDirectory(Path.Combine(raiz,"references"));
        File.WriteAllText(Path.Combine(raiz,"references","checklist-mestre.md"),"## 5. Ensaio\nExamine as duas ocorrências.");
        File.WriteAllText(Path.Combine(pasta,"id-execucao.txt"),Execucao);
        foreach(var id in new[]{Alvo,Vizinho})
            ocorrencias.Add(new JsonObject {["id"]=id,["titulo"]="Conferência de "+id,
                ["grupo_dono"]=4,["secoes"]=new JsonArray(5)});
        JsonObject Peca(string nome)
        {
            var arquivo=Path.Combine(raiz,nome);
            File.WriteAllText(arquivo,"%PDF simulado "+nome);
            return new JsonObject {["caminho"]=arquivo,["relativo"]=nome,["sha256"]=Hash(File.ReadAllBytes(arquivo))};
        }
        var pecas=new JsonArray(Peca("desenho.pdf"),Peca("memorial.pdf"),Peca("apoio-inicial.pdf"));
        entrada=new JsonObject {["pecas"]=pecas};
        JsonObject Folha(int peca,int pg,string? tipo,int lado,params string[] ids)
        {
            var vistas=new JsonArray();
            if(tipo!=null) vistas.Add(new JsonObject {
                ["id"]="vista"+pg,["nome"]="Vista "+pg,["tipo"]=tipo,["evidencia"]="Faixa superior",
                ["grupos"]=new JsonArray(4),["ids"]=new JsonArray(ids.Select(id=>(JsonNode)id).ToArray()),
                ["x"]=0,["y"]=0,["largura"]=lado,["altura"]=lado });
            return new JsonObject { ["peca"]=peca,["pagina"]=pg,["sha256"]=pecas[peca-1]!["sha256"]!.DeepClone(),
                ["tipo"]=tipo==null?"documento":"prancha",["versao"]="proposta",["leitura"]="ia",
                ["id_sessao"]=Guid.NewGuid().ToString("D"),["legibilidade"]="legivel",["limitacao"]="",
                ["width55"]=100,["height55"]=100,["identificacao"]="Folha "+pg,["prancha"]="Folha "+pg,
                ["leitura_documental"]="Trecho de apoio do indice",["evidencia"]="Registro de teste",
                ["papel"]="Teste",["vistas"]=vistas };
        }
        inventario=new JsonObject { ["origem"]="pmvni-editor/inventario-vistas-ia/1",["modelo"]=Modelo,
            ["id_execucao"]=Execucao,["versao_leitura"]=2,["entrada"]=Assinar(pecas),["paginacao_incerta"]=new JsonArray(),
            ["paginas"]=new JsonArray(Folha(1,1,"planta",66,Alvo,Vizinho),
                Folha(1,2,"corte",146,Alvo),Folha(2,1,null,0),Folha(3,1,null,0)) };
        inventario["integridade"]=Assinar(inventario);
        Salvar("entrada-editor.json",entrada);
        Salvar("inventario-vistas-ia.json",inventario);
    }

    JsonObject Preparar(string[] args)
    {
        Assert.Equal(8,args.Length);
        Assert.Equal(entrada["pecas"]![0]!["sha256"]!.ToString(),args[0]);
        var pg=int.Parse(args[2]);
        aoPreparar?.Invoke(pg);
        Assert.True(pg is 1 or 2);
        Assert.Equal(imagens.Count+1,pg);
        var lado=pg==1?"32":"64";
        Assert.Equal([lado,lado],args[6..]);
        var png=Convert.FromBase64String(pg==1 ?
            "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAAAAABWESUoAAAAG0lEQVR42mP48OHDB7kPuAHDqIJRBaMKRqoCACMLpe4uGyL9AAAAAElFTkSuQmCC" :
            "iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAAAAACPAi4CAAAALklEQVR42u3MMREAMAgAMZTgX95LqIeOXCIgU7X9G4FAIBAIBAKBQCAQCATXgwfnqsxTvetuawAAAABJRU5ErkJggg==");
        var dir=Directory.CreateDirectory(Path.Combine(raiz,"cache-pecas",Hash(png))).FullName;
        var arquivo=Path.Combine(dir,"pagina.png");
        File.WriteAllBytes(arquivo,png);
        File.WriteAllText(Path.Combine(dir,"sha256"),Hash(png));
        imagens.Add(pg,arquivo);
        return new JsonObject {["arquivo"]=arquivo};
    }

    Task<JsonObject> Kit(string script,string[] args)
    {
        if(script=="preparar-peca.mjs") return Task.FromResult(Preparar(args));
        Assert.Equal("conferir-grupo.mjs",script);
        Assert.Equal("4",args[0]);
        var resultado=new JsonObject {["ok"]=true};
        if(args is [_, "--roteiro"]) resultado["arquivos"]=new JsonObject();
        else if(args is [_, "--registrar"])
        {
            var provas=Ler("provas-04.json");
            Assert.True(JsonNode.DeepEquals(provas,Ler("leitura-ia-04.json")["provas"]));
            resultado["confirmadas"]=new JsonArray(provas.Select(p=>(JsonNode)p.Key).ToArray());
        }
        else
        {
            Assert.Single(args);
            Assert.Equal("conferida",(string?)Ler("grupo-04.json")["auditoria"]);
        }
        return Task.FromResult(resultado);
    }

    JsonObject LerImagem(string pedido,JsonNode campos,IReadOnlyList<string>? anexos)
    {
        var pg=imagens.Count;
        turnos.Add("vista-"+pg);
        Assert.Equal(imagens[pg],Assert.Single(anexos!));
        var leituras=campos["leituras"]!["properties"]!.AsObject();
        Assert.Equal("I1",Assert.Single(campos["imagens"]!["properties"]!.AsObject()).Key);
        static JsonObject Leitura(string origem,string texto)=>new() { ["origem"]=origem,["local"]=texto,
            ["natureza"]="constatacao",["paginas_examinadas"]=new JsonArray(),["leitura"]=texto,["limite"]="" };
        var nota=pg==1 ? "Leitura inicial da planta" : "Leitura nova do corte";
        var respostas=new JsonObject { [Alvo]=new JsonArray(Leitura("I1",nota)) };
        var dados=new JsonObject { ["leituras"]=respostas,["imagens"]=new JsonObject {
            ["I1"]=new JsonObject { ["estado"]="lida",["evidencia"]=nota,["limite"]="" } } };
        if(pg==1)
        {
            Assert.Equal([Alvo,Vizinho],leituras.Select(p=>p.Key));
            Assert.Contains("I1 = P1_1, planta",pedido);
            respostas[Alvo]!.AsArray().Add(Leitura("P3_1","Apoio inicial do alvo"));
            respostas[Vizinho]=new JsonArray(Leitura("I1","Prova visual do vizinho"),Leitura("P2_1","Prova textual do vizinho"));
            dados["reenquadrar"]=new JsonArray();
        }
        else
        {
            Assert.Equal(Alvo,Assert.Single(leituras).Key);
            Assert.Equal("I1",Assert.Single(leituras[Alvo]!["items"]!["properties"]!["origem"]!["enum"]!.AsArray())!.ToString());
            Assert.Null(campos["reenquadrar"]);
            Assert.Contains("I1 = P1_2, corte",pedido);
            Assert.Contains(Motivo,pedido);
            Assert.DoesNotContain(Vizinho,pedido);
            Assert.DoesNotContain("Trecho de apoio do indice",pedido);
        }
        return dados;
    }

    JsonObject Decidir(string pedido,JsonNode campos)
    {
        bool revisao=imagens.Count==2;
        turnos.Add("decisao-"+imagens.Count);
        var mapa=campos["por_secao"]!["properties"]!["5"]!["properties"]!["provas"]!["items"]!["enum"]!.AsArray();
        tamanhosDoMapa.Add(mapa.Count);
        string Chave(string id,string pg)
        {
            var linha=pedido.Split('\n').Single(l=>l.StartsWith('E') && l.Contains($" · {id} · {pg} proposta ",StringComparison.Ordinal));
            var chave=linha.Split(' ')[0];
            var permitidas=campos["por_ocorrencia"]!["properties"]![id]!["properties"]!["fonte"]!["enum"]!.AsArray();
            Assert.Contains(permitidas,v=>v!.ToString()==chave);
            return chave;
        }
        static JsonObject Conclusao(string id,string situacao,string fato,params string[] provas)=>new()
        {
            ["id"]=id,["secao"]=5,["titulo"]="Teste "+id,["situacao"]=situacao,
            ["fato"]=fato,["verificacao"]=fato,["criterio"]="Critério fictício",["evidencia"]="Local de "+fato,
            ["fonte"]=provas[0],["provas"]=new JsonArray(provas.Select(p=>(JsonNode)p).ToArray()),
            ["providencia"]="Conferir no ensaio.",["base_legal"]="Referência do ensaio",["referencia"]="Teste",["conferir"]=""
        };
        var alvo=Chave(Alvo,revisao ? "P1_2" : "P1_1");
        // O apoio inicial pertencia exclusivamente ao alvo e perde a função após a correção.
        var respostaAlvo=revisao ? Conclusao(Alvo,"ATENDE","Corte confirmado",alvo) :
            Conclusao(Alvo,"NAO_COMPROVADO","Falta o corte",alvo,Chave(Alvo,"P3_1"));
        var visual=Chave(Vizinho,"P1_1");
        var texto=Chave(Vizinho,"P2_1");
        if(revisao) Assert.Contains(Motivo,pedido);
        // A resposta da segunda passagem tenta trocar o mérito do vizinho e descartar o memorial.
        // As duas provas e a decisão originais precisam sobreviver à renumeração das chaves E.
        var vizinho=revisao ? Conclusao(Vizinho,"NAO_ATENDE","Troca indevida",visual) :
            Conclusao(Vizinho,"ATENDE","Decisão original",textoPrincipal ? [texto,visual] : [visual,texto]);
        return new JsonObject { ["por_secao"]=new JsonObject { ["5"]=new JsonObject {
                ["numero"]=5,["exame"]="concluido",["estado"]="ANALISADO",["evidencia"]="Exame sintético das vistas",
                ["lacunas"]=new JsonArray(),["provas"]=new JsonArray(alvo) } },
            ["por_ocorrencia"]=new JsonObject { [Alvo]=respostaAlvo,[Vizinho]=vizinho },["conclusoes"]=new JsonArray() };
    }

    Task<(string,JsonObject)> Agente(string pedido,string? id,JsonObject esquema,IReadOnlyList<string>? anexos)
    {
        Assert.Equal(ultima,id);
        ultima=sessao;
        var campos=esquema["properties"]!;
        if(campos["leituras"]!=null) return Task.FromResult((sessao,LerImagem(pedido,campos,anexos)));
        Assert.Null(anexos);
        var resposta=Decidir(pedido,campos);
        duranteDecisao?.Invoke();
        return Task.FromResult((sessao,resposta));
    }

    O.AtendimentoPorSecao Fila(params string[] ids)=>new(new O.FrenteDeSecoes(pasta,registro,raiz,Execucao,null,4,[5],
        new PerfilDoPlugin(Modelo,"medium"),entrada,inventario,ocorrencias,1,new O.CacheDeVistas(pasta,Kit),
        (_,_)=>throw new InvalidOperationException(),Kit,Agente,_=>{},()=>ultima,CancellationToken.None),"",ids);

    void DevolverAlvo()=>Salvar("auditoria-final.json",new JsonObject { ["id_execucao"]=Execucao,
        ["itens"]=new JsonArray(new JsonObject {["id"]=Alvo,["auditado"]=false},new JsonObject {["id"]=Vizinho,["auditado"]=true}),
        ["correcoes"]=new JsonArray(new JsonObject {["id"]=Alvo,["texto"]=Motivo,["resolvida"]=false}) });

    [Fact]
    public async Task TetoDeUmaVistaNaoSelaVizinhoAdiadoNaRetomada()
    {
        var terceira=inventario["paginas"]![1]!.DeepClone();
        terceira["pagina"]=3;
        terceira["vistas"]![0]!["id"]="vista3";
        terceira["vistas"]![0]!["ids"]=new JsonArray(Vizinho);
        inventario["paginas"]!.AsArray().Insert(2,terceira);
        inventario.Remove("integridade");
        inventario["integridade"]=Assinar(inventario);
        Salvar("inventario-vistas-ia.json",inventario);
        await Fila().Executar();
        var antes=Ler("grupo-04.json");
        DevolverAlvo();
        var a=Ler("auditoria-final.json");
        a["itens"]![1]!["auditado"]=false;
        a["correcoes"]!.AsArray().Add(new JsonObject {["id"]=Vizinho,["texto"]="Outra vista"});
        Salvar("auditoria-final.json",a);
        var f=Fila(Alvo,Vizinho);
        Assert.Empty((await f.Executar()).Falta);
        Assert.Equal(Alvo,Assert.Single(f.ItensRespondidos()));
        Assert.True(JsonNode.DeepEquals(Item(antes["achados"]!,Vizinho),Item(Ler("grupo-04.json")["achados"]!,Vizinho)));
        var salvo=JsonNode.Parse(File.ReadAllText(Path.Combine(registro,"secoes-ia-04.json")))!;
        Assert.NotNull(salvo["vistas_da_devolucao"]![Alvo]);
        Assert.Null(salvo["vistas_da_devolucao"]![Vizinho]);
        turnos.Clear();
        var pedidas=new List<int>();
        aoPreparar=pagina=>{ pedidas.Add(pagina); throw new OperationCanceledException(); };
        var retomada=Fila(Vizinho);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>retomada.Executar());
        Assert.Equal([3],pedidas);
        Assert.Empty(retomada.ItensRespondidos());
        Assert.Empty(turnos);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VizinhoJaAuditadoOuDuplicadoNaoReabreNemBloqueiaItemValido(bool duplicado)
    {
        await Fila().Executar();
        var antes=Ler("grupo-04.json");
        DevolverAlvo();
        if(duplicado)
        {
            var a=Ler("auditoria-final.json");
            a["itens"]!.AsArray().Add(new JsonObject {["id"]=Vizinho,["auditado"]=false});
            Salvar("auditoria-final.json",a);
        }
        var f=Fila(Alvo,Vizinho);
        var r=await f.Executar();
        Assert.Empty(r.Falta);
        Assert.Equal(Alvo,Assert.Single(f.ItensRespondidos()));
        Assert.True(JsonNode.DeepEquals(Item(antes["achados"]!,Vizinho),Item(Ler("grupo-04.json")["achados"]!,Vizinho)));
        turnos.Clear();
        var retomada=Fila(Alvo,Vizinho);
        Assert.Empty((await retomada.Executar()).Falta);
        Assert.Equal(Alvo,Assert.Single(retomada.ItensRespondidos()));
        Assert.Empty(turnos);
    }

    [Theory]
    [InlineData("auditoria-final.json")]
    [InlineData("consulta-qgis.json")]
    [InlineData("grupo-05.json")]
    public async Task TrocaDeApoioDuranteDecisaoNaoSubstituiFichaNemGravaSelo(string arquivo)
    {
        Salvar("consulta-qgis.json",new JsonObject { ["id_execucao"]=Execucao,["resultado"]="Apoio territorial inicial" });
        Salvar("grupo-05.json",new JsonObject { ["id_execucao"]=Execucao,["secoes"]=new JsonArray(
            new JsonObject { ["numero"]=6,["estado"]="ANALISADO",["evidencia"]="Apoio visual inicial" }) });
        var inicial=await Fila().Executar();
        Assert.Equal("",inicial.Falta);
        DevolverAlvo();
        var ficha=Ler("grupo-04.json");
        var itens=Ler("itens-grupo-04.json");
        JsonNode Secao()=>JsonNode.Parse(File.ReadAllText(Path.Combine(registro,"secoes-ia-04.json")))!["secoes"]!["5"]!;
        var secaoAnterior=Secao();
        var original=Ler(arquivo);
        var alterado=original.DeepClone().AsObject();
        if(arquivo=="auditoria-final.json") alterado["correcoes"]![0]!["texto"]="Outro pedido.";
        else if(arquivo=="grupo-05.json") alterado["secoes"]![0]!["evidencia"]="Outra leitura.";
        else alterado["resultado"]="Outro resultado.";
        turnos.Clear();
        duranteDecisao=()=>Salvar(arquivo,alterado);
        var erro=await Assert.ThrowsAsync<InvalidDataException>(()=>Fila(Alvo).Executar());
        Assert.Contains("mudou",erro.Message);
        Assert.Equal(["vista-2","decisao-2"],turnos);
        Assert.True(JsonNode.DeepEquals(ficha,Ler("grupo-04.json")));
        Assert.True(JsonNode.DeepEquals(itens,Ler("itens-grupo-04.json")));
        Assert.True(JsonNode.DeepEquals(secaoAnterior,Secao()));
        Assert.True(JsonNode.DeepEquals(alterado,Ler(arquivo)));

        // Com o contexto original restabelecido, basta conferir novamente a decisão.
        duranteDecisao=null;
        Salvar(arquivo,original);
        turnos.Clear();
        var recuperada=await Fila(Alvo).Executar();
        Assert.Equal("",recuperada.Falta);
        Assert.Equal(["decisao-2"],turnos);
        Assert.Equal(sessao,recuperada.Id);
        Assert.Equal("ATENDE",(string?)Item(Ler("grupo-04.json")["achados"]!,Alvo)["situacao"]);
        Assert.True(JsonNode.DeepEquals(Item(ficha["achados"]!,Vizinho),Item(Ler("grupo-04.json")["achados"]!,Vizinho)));
        Assert.False((bool)Item(Ler("auditoria-final.json")["itens"]!,Alvo)["auditado"]!);
    }

    [Theory]
    [InlineData(true,false)]
    [InlineData(false,false)]
    [InlineData(true,true)]
    [InlineData(false,true)]
    public async Task DevolucaoRepoeTetoEConservaDecisaoEProvasDoVizinho(bool memorialComoPrincipal,bool repetirDevolucao)
    {
        textoPrincipal=memorialComoPrincipal;
        var inicial=await Fila().Executar();
        Assert.Equal("",inicial.Falta);
        Assert.Equal(sessao,inicial.Id);
        Assert.Single(inicial.Vistas);
        Assert.Equal(["vista-1","decisao-1"],turnos);
        var antes=Ler("grupo-04.json");
        var itens=Ler("itens-grupo-04.json")["itens"]!;
        var originais=Ler("provas-04.json");
        Assert.Equal(4,originais.Count);
        Assert.Equal(["apoio-inicial.pdf","desenho.pdf","memorial.pdf"],
            antes["pecas_usadas"]!.AsArray().Select(k=>k!.ToString()).Order());
        var anterior=Item(antes["achados"]!,Alvo);
        Assert.Equal("NAO_COMPROVADO",(string?)anterior["situacao"]);
        Assert.Equal(imagens[1],(string?)anterior["fonte"]!["recorte"]);
        var vizinho=Item(antes["achados"]!,Vizinho);
        Assert.Equal(2,vizinho["provas"]!.AsArray().Count);
        DevolverAlvo();
        var auditoria=Ler("auditoria-final.json");
        turnos.Clear();
        var filaDevolvida=Fila(Alvo);
        var revisada=await filaDevolvida.Executar();
        Assert.Equal(Alvo,Assert.Single(filaDevolvida.ItensRespondidos()));
        Assert.Equal("",revisada.Falta);
        Assert.Equal(sessao,revisada.Id);
        Assert.Equal(["vista-2","decisao-2"],turnos);
        Assert.Equal([4,5],tamanhosDoMapa);
        Assert.Equal(2,revisada.Vistas.Count);
        var atual=Ler("grupo-04.json");
        var atuais=Ler("itens-grupo-04.json");
        var provas=Ler("provas-04.json");
        Assert.Equal(5,provas.Count);
        foreach(var (id,p) in originais) Assert.True(JsonNode.DeepEquals(p,provas[id]));
        var nova=Assert.Single(provas,p=>!originais.ContainsKey(p.Key));
        Assert.Equal(Alvo,(string?)nova.Value!["ocorrencia"]);
        Assert.Equal(sessao,(string?)nova.Value["origem_ia"]!["sessao"]);
        Assert.Equal("P1_2",(string?)nova.Value["origem_ia"]!["pagina"]);
        Assert.Equal(imagens[2],(string?)nova.Value["fonte"]!["recorte"]);
        Assert.DoesNotContain(Motivo,provas.ToJsonString());
        var alterado=Item(atual["achados"]!,Alvo);
        Assert.Equal("ATENDE",(string?)alterado["situacao"]);
        Assert.Equal(nova.Key,Assert.Single(alterado["provas"]!.AsArray())!.ToString());
        Assert.Equal(imagens[2],(string?)alterado["fonte"]!["recorte"]);
        Assert.True(JsonNode.DeepEquals(vizinho,Item(atual["achados"]!,Vizinho)));
        Assert.True(JsonNode.DeepEquals(Item(itens,Vizinho),Item(atuais["itens"]!,Vizinho)));
        var usadas=vizinho["provas"]!.AsArray().Select(k=>k!.ToString()).Append(nova.Key).Order().ToArray();
        Assert.Equal(usadas,atual["evidencias_usadas"]!.AsArray().Select(k=>k!.ToString()).Order());
        Assert.Equal(usadas,atual["secoes"]![0]!["provas"]!.AsArray().Select(k=>k!.ToString()).Order());
        Assert.Equal(["desenho.pdf","memorial.pdf"],atual["pecas_usadas"]!.AsArray().Select(k=>k!.ToString()).Order());
        Assert.True(JsonNode.DeepEquals(auditoria,Ler("auditoria-final.json")));

        turnos.Clear();
        var filaRetomada=repetirDevolucao ? Fila(Alvo) : Fila();
        var retomada=await filaRetomada.Executar();
        if(repetirDevolucao) Assert.Equal(Alvo,Assert.Single(filaRetomada.ItensRespondidos()));
        else Assert.Empty(filaRetomada.ItensRespondidos());
        Assert.Equal("",retomada.Falta);
        Assert.Equal(sessao,retomada.Id);
        Assert.Empty(turnos);
        Assert.Equal(2,imagens.Count);
        // Reaproveitar a decisão da seção não equivale a conceder o visto de revisão.
        Assert.True(JsonNode.DeepEquals(auditoria,Ler("auditoria-final.json")));
        Assert.True(JsonNode.DeepEquals(atual,Ler("grupo-04.json")));
        Assert.True(JsonNode.DeepEquals(atuais,Ler("itens-grupo-04.json")));
        Assert.True(JsonNode.DeepEquals(provas,Ler("provas-04.json")));
    }

    [Fact]
    public async Task InterrupcaoEntreGuardarLeituraERegistrarVistasReconciliaProvaNaRetomada()
    {
        await Fila().Executar();
        DevolverAlvo();
        var arqRegistro=Path.Combine(registro,"secoes-ia-04.json");
        var reg=JsonNode.Parse(File.ReadAllText(arqRegistro))!.AsObject();
        var leitura=reg["leitura"]!["resposta"]!.DeepClone().AsObject();
        var alvoVista=O.DefinirAlvoDaLeitura(inventario["paginas"]![1]!.AsObject(),inventario["paginas"]![1]!["vistas"]![0]!.AsObject())!;
        var provaAntigaIds=leitura["provas"]!.AsObject().Select(p=>p.Key).ToArray();
        // Simula o estado salvo exatamente após GuardarLeitura de uma releitura que já trouxe prova nova e região lida.
        var pastaPng=Directory.CreateDirectory(Path.Combine(raiz,"cache-pecas",new string('e',64))).FullName;
        var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAAAAACPAi4CAAAALklEQVR42u3MMREAMAgAMZTgX95LqIeOXCIgU7X9G4FAIBAIBAKBQCAQCATXgwfnqsxTvetuawAAAABJRU5ErkJggg==");
        var pngArq=Path.Combine(pastaPng,"pagina.png");
        File.WriteAllBytes(pngArq,png);
        var pngHash=Hash(png);
        File.WriteAllText(Path.Combine(pastaPng,"sha256"),pngHash);
        var regiaoNova=new JsonObject {
            ["peca"]=alvoVista.Pagina.Peca,["pagina"]=alvoVista.Pagina.Pagina,["dpi"]=alvoVista.Dpi,
            ["sha256_pdf"]=alvoVista.Pagina.Sha,["pixels"]=new JsonArray(alvoVista.Pixels.Select(v=>(JsonNode)v).ToArray()),
            ["caixa"]=new JsonArray(alvoVista.Caixa.Select(v=>(JsonNode)v).ToArray()),
            ["arquivo"]=pngArq,["hash_png"]=pngHash,["estado"]="lida",["sessao"]=sessao,["alvo"]="corte"
        };
        leitura["regioes"]!.AsArray().Add(regiaoNova);
        var idProvaNova="g04_reconciliada01";
        leitura["provas"]![idProvaNova]=new JsonObject {
            ["significado"]="Leitura da IA · "+Alvo+" · constatacao",["tipo"]="documental",["ocorrencia"]=Alvo,
            ["valor"]="Corte reconciliado após interrupção.",
            ["fonte"]=new JsonObject {["arquivo"]="desenho.pdf",["pagina"]=2,["local"]="Corte 2",["recorte"]=pngArq},
            ["origem_ia"]=new JsonObject {["pagina"]="P1_2",["versao"]="proposta",["classe"]="corte",["sessao"]=sessao,
                ["natureza"]="constatacao",["paginas_examinadas"]=new JsonArray(),
                ["caixa"]=regiaoNova["caixa"]!.DeepClone(),["sha256_png"]=pngHash,["sha256_pdf"]=alvoVista.Pagina.Sha,
                ["sessao_pagina"]=inventario["paginas"]![1]!["id_sessao"]!.DeepClone()}
        };
        // Calcula o selo do pedido atual usando o mesmo material de SeloDoPedido.
        var baseSecao=reg["base"]!.ToString();
        var seloMaterial=new JsonObject {
            ["base"]=baseSecao,["id"]=Alvo,
            ["correcoes"]=new JsonArray(new JsonObject {["id"]=Alvo,["texto"]=Motivo,["resolvida"]=false}),
            ["itens"]=new JsonArray(new JsonObject {["id"]=Alvo,["auditado"]=false})
        };
        var selo=Assinar(seloMaterial);
        reg["leitura"]=new JsonObject {["sessao"]=sessao,["entrada"]=baseSecao,["sha256"]=Assinar(leitura),["resposta"]=leitura};
        reg["vistas_em_curso"]=new JsonObject {
            [Alvo]=new JsonObject {["pedido"]=selo,["chave"]=alvoVista.Chave,["provas_antes"]=new JsonArray(provaAntigaIds.Select(k=>(JsonNode)k).ToArray())}
        };
        File.WriteAllText(arqRegistro,reg.ToJsonString());
        File.WriteAllText(Path.Combine(pasta,"leitura-ia-04.json"),leitura.ToJsonString());

        imagens[2]=pngArq; // informa o helper Decidir que há 2 imagens no mapa
        var fila=Fila(Alvo);
        var resultado=await fila.Executar();
        Assert.Equal("",resultado.Falta);
        var depois=JsonNode.Parse(File.ReadAllText(arqRegistro))!.AsObject();
        Assert.Null(depois["vistas_em_curso"]);
        var marca=depois["vistas_da_devolucao"]?[Alvo] as JsonObject;
        Assert.NotNull(marca);
        Assert.Equal("lida",marca["regiao"]?.ToString());
        Assert.Contains(marca["provas"]!.AsArray(),p=>p?.ToString()==idProvaNova);
        Assert.Equal(1,(int)marca["confirmadas"]!);
    }
}
