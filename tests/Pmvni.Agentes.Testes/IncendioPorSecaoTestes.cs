using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using O = Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class IncendioPorSecaoTestes
{
    const string Execucao="ensaio-g13", Modelo="modelo-ficticio", TextoDoIndice="Texto documental do ensaio";
    const string Fonte="nt-ensaio", Termo="enquadramento", Trecho="Trecho exclusivo da consulta S22.";
    static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    static string Assinar(JsonNode dados)=>Hash(Encoding.UTF8.GetBytes(dados.ToJsonString()));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelecaoSemOcorrenciaDaSecao22VinculaVistasEReaproveitaRespostaCompleta(bool paginacaoIncerta)
    {
        using var raiz=Ambiente.PastaDeTeste("incendio");
        var pasta=Directory.CreateDirectory(Path.Combine(raiz,"execucao")).FullName;
        var registro=Directory.CreateDirectory(Path.Combine(raiz,"registro")).FullName;
        var referencias=Directory.CreateDirectory(Path.Combine(raiz,"references")).FullName;
        File.WriteAllText(Path.Combine(referencias,"checklist-mestre.md"),"## 22. Ensaio de enquadramento\nExamine planta e corte.");
        File.WriteAllText(Path.Combine(referencias,"grupos.json"),"""[{"id":13,"normas":["nt-ensaio"]}]""");
        File.WriteAllText(Path.Combine(pasta,"id-execucao.txt"),Execucao);
        var pdf=Path.Combine(raiz,"ensaio.pdf");
        File.WriteAllText(pdf,"%PDF simulado G13");
        var sha=Hash(File.ReadAllBytes(pdf));
        var entrada=new JsonObject { ["pecas"]=new JsonArray(new JsonObject {
            ["relativo"]="ensaio.pdf",["caminho"]=pdf,["sha256"]=sha }) };
        var sessao=Guid.NewGuid().ToString("D");
        var folhas=new JsonArray();
        void Folha(int pg,string versao,string tipo,int lado)
        {
            var vista=new JsonObject { ["id"]="vista"+pg,["nome"]="Vista da folha "+pg,["tipo"]=tipo,
                ["evidencia"]="Faixa superior",["grupos"]=new JsonArray(5,9),["ids"]=new JsonArray(),
                ["x"]=0,["y"]=0,["largura"]=lado,["altura"]=lado };
            folhas.Add(new JsonObject { ["peca"]=1,["pagina"]=pg,["sha256"]=sha,
                ["leitura"]="ia",["id_sessao"]=Guid.NewGuid().ToString("D"),
                ["width55"]=100,["height55"]=100,["vistas"]=new JsonArray(vista),
                ["legibilidade"]="parcial",["identificacao"]="Prancha "+pg,["papel"]="Projeto",
                ["tipo"]="prancha",["versao"]=versao,["prancha"]="Folha "+pg,
                ["leitura_documental"]=TextoDoIndice+" "+pg,["evidencia"]="Cabeçalho "+pg,["limitacao"]="Detalhes na imagem." });
        }
        Folha(1,"anterior","planta",66);
        Folha(2,"proposta","planta",66);
        Folha(3,"proposta","corte",146);
        Folha(4,"proposta","fachada",146); // elegível, mas o agente não a seleciona
        var inventario=new JsonObject { ["origem"]="pmvni-editor/inventario-vistas-ia/1",
            ["id_execucao"]=Execucao,["modelo"]=Modelo,["versao_leitura"]=2,
            ["paginacao_incerta"]=paginacaoIncerta ? new JsonArray(1) : new JsonArray(),
            ["entrada"]=Assinar(entrada["pecas"]!),["paginas"]=folhas };
        inventario["integridade"]=Assinar(inventario);
        File.WriteAllText(Path.Combine(pasta,"entrada-editor.json"),entrada.ToJsonString());
        File.WriteAllText(Path.Combine(pasta,"inventario-vistas-ia.json"),inventario.ToJsonString());
        Assert.Empty(O.VistasDoInventario(inventario,13,4));
        Assert.All(folhas,p=>Assert.Equal(!paginacaoIncerta,O.ProvasPorSecao.AdmiteTrecho(p!.AsObject(),inventario)));

        var etapas=new List<string>();
        var imagens=new Dictionary<int,string>();
        int consultas=0;
        string? ultima=null;
        JsonObject Ler(string nome)=>JsonNode.Parse(File.ReadAllText(Path.Combine(pasta,nome)))!.AsObject();
        JsonObject Preparar(string[] args)
        {
            Assert.Equal(8,args.Length);
            Assert.Equal(sha,args[0]);
            Assert.Equal("pagina",args[1]);
            var pg=int.Parse(args[2]);
            Assert.True(pg is 2 or 3);
            var lado=pg==2 ? "32" : "64";
            Assert.Equal([lado,lado],args[6..]);
            // PNGs sintéticos distintos com dimensões compatíveis com os dois recortes.
            var bytes=Convert.FromBase64String(pg==2 ?
                "iVBORw0KGgoAAAANSUhEUgAAACAAAAAgCAAAAABWESUoAAAAG0lEQVR42mP48OHDB7kPuAHDqIJRBaMKRqoCACMLpe4uGyL9AAAAAElFTkSuQmCC" :
                "iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAAAAACPAi4CAAAALklEQVR42u3MMREAMAgAMZTgX95LqIeOXCIgU7X9G4FAIBAIBAKBQCAQCATXgwfnqsxTvetuawAAAABJRU5ErkJggg==");
            var dir=Directory.CreateDirectory(Path.Combine(raiz,"cache-pecas",Hash(bytes))).FullName;
            var arquivo=Path.Combine(dir,"pagina.png");
            File.WriteAllBytes(arquivo,bytes);
            File.WriteAllText(Path.Combine(dir,"sha256"),Hash(bytes));
            imagens.Add(pg,arquivo);
            return new JsonObject { ["arquivo"]=arquivo };
        }
        Task<JsonObject> Kit(string script,string[] args)
        {
            if (script=="preparar-peca.mjs") return Task.FromResult(Preparar(args));
            if (script=="consultar-norma.mjs")
            {
                if (args is ["--catalogo"]) return Task.FromResult(JsonNode.Parse("""
                    {"situacao":"OK","normas":[{"id":"nt-ensaio","titulo":"Fonte do ensaio","esfera":"estadual",
                       "vigencia":{"situacao":"vigente"}}]}
                    """)!.AsObject());
                Assert.Equal([Fonte,Termo,"--cache","."],args);
                return Task.FromResult(new JsonObject { ["situacao"]="OK",["id"]=Fonte,["consulta"]=Termo,
                    ["integridade"]=consultas++==0 ? "conferida" : "cache", ["sha256"]=new string('b',64),
                    ["arquivo"]="referencia.pdf",["vigencia"]=new JsonObject { ["situacao"]="vigente" },
                    ["trechos"]=new JsonArray(new JsonObject { ["pagina"]=8,["texto"]=Trecho }) });
            }
            Assert.Equal("conferir-grupo.mjs",script);
            Assert.Equal("13",args[0]);
            var ok=new JsonObject { ["ok"]=true };
            if (args is [_, "--roteiro"]) ok["arquivos"]=new JsonObject();
            else if (args is [_, "--registrar"])
            {
                var provas=Ler("provas-13.json");
                Assert.True(JsonNode.DeepEquals(provas,Ler("leitura-ia-13.json")["provas"]));
                ok["confirmadas"]=new JsonArray(provas.Select(p=>(JsonNode)p.Key).ToArray());
            }
            else
            {
                Assert.Single(args);
                Assert.Equal("conferida",(string?)Ler("grupo-13.json")["auditoria"]);
            }
            return Task.FromResult(ok);
        }

        static JsonObject Prova(string origem,string leitura)=>new()
        {
            ["origem"]=origem,["local"]="Vista identificada",["natureza"]="constatacao",
            ["leitura"]=leitura,["limite"]="",["paginas_examinadas"]=new JsonArray()
        };
        Task<(string,JsonObject)> Agente(string pedido,string? id,JsonObject esquema,IReadOnlyList<string>? anexos)
        {
            Assert.Equal(ultima,id);
            ultima=sessao;
            var campos=esquema["properties"]!;
            var dados=new JsonObject();
            if (campos["consultar_kit"] is JsonObject plano)
            {
                etapas.Add("selecionar");
                Assert.True(anexos==null || anexos.Count==0);
                Assert.Contains(Fonte,pedido);
                Assert.Contains("V1 · P1_2 · proposta · planta",pedido);
                Assert.Contains("V2 · P1_3 · proposta · corte",pedido);
                Assert.Equal(["V1","V2","V3"],plano["properties"]!["vistas"]!["items"]!["enum"]!.AsArray().Select(s=>s!.ToString()));
                dados["consultar_kit"]=new JsonObject { ["vistas"]=new JsonArray("V2","V1"),
                    ["consultas"]=new JsonArray(new JsonObject { ["secao"]="22",["norma"]=Fonte,
                        ["tipo"]="termo",["busca"]=Termo,["alternativa"]="" }) };
                if (paginacaoIncerta)
                {
                    Assert.Null(campos["leituras"]);
                    Assert.DoesNotContain(TextoDoIndice,pedido);
                }
                else
                {
                    Assert.Contains(TextoDoIndice+" 2",pedido);
                    Assert.NotNull(campos["leituras"]!["properties"]!["S22"]);
                    dados["leituras"]=new JsonObject { ["S22"]=new JsonArray(Prova("P1_2","Inscrição da folha 2.")) };
                    dados["reenquadrar"]=new JsonArray();
                }
            }
            else if (campos["imagens"]!=null)
            {
                etapas.Add("ler");
                Assert.Equal([imagens[3],imagens[2]],anexos);
                Assert.Contains("I1 = P1_3, corte",pedido);
                Assert.Contains("I2 = P1_2, planta",pedido);
                var origens=campos["leituras"]!["properties"]!["S22"]!["items"]!["properties"]!["origem"]!["enum"]!;
                Assert.Equal(["I1","I2"],origens.AsArray().Select(s=>s!.ToString()));
                dados["imagens"]=new JsonObject {
                    ["I1"]=new JsonObject { ["estado"]="lida",["evidencia"]="Corte A",["limite"]="" },
                    ["I2"]=new JsonObject { ["estado"]="lida",["evidencia"]="Planta B",["limite"]="" } };
                dados["leituras"]=new JsonObject { ["S22"]=new JsonArray(
                    Prova("I1","Corte A confirmado."),Prova("I2","Planta B confirmada.")) };
                dados["reenquadrar"]=new JsonArray();
            }
            else
            {
                etapas.Add("S22");
                Assert.Contains(Trecho,pedido);
                Assert.Contains("Corte A confirmado.",pedido);
                Assert.Contains("Planta B confirmada.",pedido);
                Assert.Null(campos["por_ocorrencia"]);
                var chaves=campos["por_secao"]!["properties"]!["22"]!["properties"]!["provas"]!["items"]!["enum"]!;
                dados["por_secao"]=new JsonObject { ["22"]=new JsonObject {
                    ["numero"]=22,["evidencia"]="Planta e corte da proposta.",
                    ["exame"]="concluido",["estado"]="ANALISADO",["lacunas"]=new JsonArray(),["provas"]=chaves.DeepClone() } };
                dados["conclusoes"]=new JsonArray();
            }
            return Task.FromResult((sessao,dados));
        }
        O.AtendimentoPorSecao Fila()=>new(new O.FrenteDeSecoes(pasta,registro,raiz,Execucao,null,13,[22],
            new PerfilDoPlugin(Modelo,"medium"),entrada,inventario,new JsonArray(),4,new O.CacheDeVistas(pasta,Kit),
            (_,_)=>throw new InvalidOperationException(),Kit,Agente,_=>{},()=>ultima,CancellationToken.None),"",[]);

        var primeira=await Fila().Executar();
        Assert.Equal("",primeira.Falta);
        Assert.Equal(sessao,primeira.Id);
        Assert.Equal(["selecionar","ler","S22"],etapas);
        Assert.Equal(1,consultas);
        Assert.Equal(2,primeira.Vistas.Count);
        var provas=Ler("provas-13.json");
        var ficha=Ler("grupo-13.json");
        Assert.Equal(paginacaoIncerta ? 2 : 3,provas.Count);
        Assert.Equal(provas.Select(k=>k.Key).Order(),ficha["secoes"]![0]!["provas"]!.AsArray().Select(k=>k!.ToString()).Order());
        foreach(var (_,p) in provas)
        {
            Assert.Equal("S22",(string?)p!["tema_secao"]);
            var fonte=p["fonte"]!;
            int pg=(int)fonte["pagina"]!;
            Assert.True(pg is 2 or 3);
            var o=p["origem_ia"]!;
            Assert.Equal("proposta",(string?)o["versao"]);
            Assert.Equal(sessao,(string?)o["sessao"]);
            Assert.Equal((string?)folhas[pg-1]!["id_sessao"],(string?)o["sessao_pagina"]);
            Assert.Equal(sha,(string?)o["sha256_pdf"]);
            Assert.Equal("P1_"+pg,(string?)o["pagina"]);
            if (o["sha256_png"]==null)
            {
                Assert.False(paginacaoIncerta);
                Assert.Equal(2,pg);
                Assert.Equal("prancha",(string?)o["classe"]);
                continue;
            }
            Assert.Equal(imagens[pg],(string?)fonte["recorte"]);
            Assert.Equal(Hash(File.ReadAllBytes(imagens[pg])),(string?)o["sha256_png"]);
            Assert.Equal(pg==2 ? "planta" : "corte",(string?)o["classe"]);
        }
        etapas.Clear();
        var retomada=await Fila().Executar();
        Assert.Empty(etapas);
        Assert.Equal(sessao,retomada.Id);
        Assert.Equal("",retomada.Falta);
        Assert.True(JsonNode.DeepEquals(ficha,Ler("grupo-13.json")));
        Assert.True(JsonNode.DeepEquals(provas,Ler("provas-13.json")));
    }
}
