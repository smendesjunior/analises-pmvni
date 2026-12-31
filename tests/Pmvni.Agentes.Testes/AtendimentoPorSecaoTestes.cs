using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using O = Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class AtendimentoPorSecaoTestes : IDisposable
{
    readonly PastaTeste baseTeste=Ambiente.PastaDeTeste("secoes");
    readonly string pasta,registro;
    string sessao=Guid.NewGuid().ToString("D");
    string? recusaDaRetomada;
    readonly List<string> recusadas = [];
    string? ultima;
    readonly JsonObject entrada,inventario;
    readonly List<string> perguntas=[];
    bool recusar,negarSessao,inverter,adulterar;
    const string execucao="teste-grupo";
    static string Hash(JsonNode n)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(n.ToJsonString())));

    public AtendimentoPorSecaoTestes()
    {
        pasta=Directory.CreateDirectory(Path.Combine(baseTeste,"run")).FullName;
        registro=Directory.CreateDirectory(Path.Combine(baseTeste,"registro")).FullName;
        Directory.CreateDirectory(Path.Combine(pasta,"references"));
        File.WriteAllText(Path.Combine(pasta,"references","checklist-mestre.md"),"## 5. Uso\nConfira o uso.\n## 23. Uso especial\nLocalize o uso.");
        var sha=new string('d',64);
        entrada=new JsonObject { ["pecas"]=new JsonArray(new JsonObject { ["relativo"]="peça.pdf",["sha256"]=sha }) };
        inventario=new JsonObject { ["origem"]="pmvni-editor/inventario-vistas-ia/1",["id_execucao"]=execucao,["modelo"]="teste",
            ["versao_leitura"]=2, ["paginacao_incerta"]=new JsonArray(), ["entrada"]=Hash(entrada["pecas"]!),
            ["paginas"]=new JsonArray(new JsonObject{ ["peca"]=1,["pagina"]=1,["leitura"]="ia",["id_sessao"]=Guid.NewGuid().ToString("D"),
                ["sha256"]=sha,["vistas"]=new JsonArray(),["legibilidade"]="legivel",["identificacao"]="Descrição da atividade",
                ["leitura_documental"]="Uso comercial indicado.",["evidencia"]="Item 1",["prancha"]="",["papel"]="Memorial",
                ["tipo"]="documento",["versao"]="proposta",["limitacao"]="" }) };
        inventario["integridade"]=Hash(inventario);
        File.WriteAllText(Path.Combine(pasta,"id-execucao.txt"),execucao);
        Gravar("entrada-editor.json",entrada);Gravar("inventario-vistas-ia.json",inventario);
    }
    void Gravar(string nome,JsonObject dados) => File.WriteAllText(Path.Combine(pasta,nome),dados.ToJsonString());
    JsonObject Ler(string nome)=>JsonNode.Parse(File.ReadAllText(Path.Combine(pasta,nome)))!.AsObject();
    public void Dispose()=>baseTeste.Dispose();
    Task<JsonObject> Kit(string script,string[] args)
    {
        Assert.Equal("conferir-grupo.mjs",script);Assert.Equal("4",args[0]);
        var saida=new JsonObject { ["ok"]=true };
        if (args.Last()=="--roteiro") saida["arquivos"]=new JsonObject();
        else if (args.Last()=="--registrar")
        {
            var registro= Ler("leitura-ia-04.json");
            Assert.Equal(sessao,(string)registro["sessao"]!);
            var provas=Ler("provas-04.json");
            Assert.True(JsonNode.DeepEquals(registro["provas"],provas));
            saida["confirmadas"]=new JsonArray(provas.Where(p=>!recusar || p.Value!["ocorrencia"]==null).Select(p=>(JsonNode)p.Key).ToArray());
            saida["ok"]=!recusar;
        }
        else
        {
            Assert.Equal("conferida",(string)Ler("grupo-04.json")["auditoria"]!);
            var itens=Ler("itens-grupo-04.json")["itens"]!.AsArray();
            Assert.Single(itens);
            Assert.Equal("peça.pdf",(string)itens[0]!["fonte"]!["arquivo"]!);
        }
        return Task.FromResult(saida);
    }
    Task<(string,JsonObject)> Agente(string pedido,string? id,JsonObject esquema,IReadOnlyList<string>? imagens)
    {
        if (recusaDaRetomada is not null && id == recusaDaRetomada)
        {
            recusadas.Add(id);
            O.ConferirRetomada(id, null, 1, "grupo-04");
        }
        if (recusaDaRetomada is not null && id is null)
        {
            Assert.Contains("solicitação pendente", pedido);
            sessao = Guid.NewGuid().ToString("D");
            ultima = null;
        }
        Assert.Equal(ultima,id);
        ultima=sessao;
        Assert.True(imagens==null || imagens.Count==0);
        var campos=esquema["properties"]!;
        if (campos["leituras"]!=null)
        {
            perguntas.Add("leituras");
            JsonArray Leitura()=>new(new JsonObject { ["natureza"]="constatacao",["paginas_examinadas"]=new JsonArray(),["local"]="Item 1",
                ["origem"]="P1_1",["leitura"]="Uso comercial.",["limite"]="" });
            return Task.FromResult((sessao,new JsonObject { ["leituras"]=new JsonObject {
                ["OF-ZONA-QUADRO"]=Leitura(),["S23"]=Leitura() },["reenquadrar"]=new JsonArray() }));
        }
        var chave=campos["por_secao"]!["properties"]!.AsObject().Single().Key;
        perguntas.Add(chave);
        if (adulterar) Gravar("entrada-editor.json",new JsonObject());
        var s=new JsonObject { ["numero"]=int.Parse(chave),["evidencia"]="Memorial, item 1.",
            ["exame"]="concluido",["estado"]="ANALISADO",["lacunas"]=new JsonArray(),["provas"]=new JsonArray("E1") };
        var dados=new JsonObject { ["por_secao"]=new JsonObject { [chave]=s },["conclusoes"]=new JsonArray() };
        if (chave=="5")
        {
            var a=new JsonObject { ["id"]="OF-ZONA-QUADRO",["secao"]=5,["situacao"]="ATENDE",["providencia"]="",
                ["evidencia"]="Memorial, item 1.",["fonte"]="E1",["provas"]=new JsonArray("E1"),["fato"]="Uso comercial.",
                ["criterio"]="Uso admitido no teste",["titulo"]="Uso",["verificacao"]="Uso indicado",["referencia"]="Item 1",
                ["base_legal"]="Base sintética",["conferir"]="" };
            dados["por_ocorrencia"]=new JsonObject { ["OF-ZONA-QUADRO"]=a };
            if (inverter) { a["fonte"]="E99"; inverter=false; }
        }
        return Task.FromResult((sessao,dados));
    }
    O.AtendimentoPorSecao Fila(params string[] alvo)=>new(new O.FrenteDeSecoes(pasta,registro,pasta,execucao,null,4,[5,23],
        new PerfilDoPlugin("teste","medium"),entrada,inventario,new JsonArray(new JsonObject { ["id"]="OF-ZONA-QUADRO",
            ["grupo_dono"]=4,["secoes"]=new JsonArray(5),["titulo"]="Verificar zona" }),4,new O.CacheDeVistas(pasta,Kit),
        (_,_)=>throw new InvalidOperationException(),Kit,Agente,_=>{},()=>negarSessao?null:ultima,CancellationToken.None,
        ReciboDaSessao: id => id == recusaDaRetomada),"",alvo);

    [Fact]
    public async Task RetomadaDaAnalise_SessaoRecusadaReabreApenasPendenciaEConfirmaNovoVinculo()
    {
        await Fila().Executar();
        recusaDaRetomada = sessao;
        perguntas.Clear();
        var nova = await Fila("OF-ZONA-QUADRO").Executar();
        Assert.NotEqual(recusaDaRetomada, nova.Id);
        Assert.Equal(sessao, nova.Id);
        Assert.Equal(["5"], perguntas);
        perguntas.Clear();
        await Fila().Executar();
        Assert.Single(recusadas);
        Assert.Empty(perguntas);
    }

    [Fact] public async Task GravaFontesReusaSecoesESoReabreOItemDevolvido()
    {
        var primeiro=await Fila().Executar();
        Assert.Equal(sessao,primeiro.Id); Assert.Equal("",primeiro.Falta);
        Assert.Equal(["leituras","5","23"],perguntas);
        var ficha=File.ReadAllText(Path.Combine(pasta,"grupo-04.json"));
        perguntas.Clear();
        await Fila().Executar();Assert.Empty(perguntas);
        await Fila("OF-ZONA-QUADRO").Executar();Assert.Equal(["5"],perguntas);
        Assert.Equal(ficha,File.ReadAllText(Path.Combine(pasta,"grupo-04.json")));
    }
    [Fact] public async Task UmaFalhaDoCampoNaoRecompraASecaoVizinha()
    {
        inverter=true;
        await Fila().Executar();Assert.Equal(["leituras","5","5","23"],perguntas);
    }
    [Fact] public async Task RecusaDoKitNaoViraProvaNemRecebeSeloCompleto()
    {
        recusar=true;
        await Assert.ThrowsAsync<InvalidDataException>(()=>Fila().Executar());
        Assert.Single(Ler("leitura-ia-04.json")["provas"]!.AsObject());
        var r=JsonNode.Parse(File.ReadAllText(Path.Combine(registro,"secoes-ia-04.json")))!;
        Assert.False(r["coleta_completa"]!.GetValue<bool>());
        Assert.NotNull(r["secoes"]!["23"]);Assert.Null(r["secoes"]!["5"]);
        Assert.False(File.Exists(Path.Combine(pasta,"grupo-04.json")));
    }
    [Theory] [InlineData(true)] [InlineData(false)]
    public async Task NaoConfereSeSessaoOuManifestoPerdeVinculo(bool semSessao)
    {
        negarSessao=semSessao;adulterar=!semSessao;
        await Assert.ThrowsAsync<InvalidDataException>(()=>Fila().Executar());
        Assert.False(File.Exists(Path.Combine(pasta,"grupo-04.json")));
    }
}
