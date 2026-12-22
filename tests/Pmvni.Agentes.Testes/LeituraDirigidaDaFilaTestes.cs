using System.Text.Json.Nodes;
using Xunit;
using static Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class LeituraDirigidaDaFilaTestes
{
    static JsonObject Pagina()=>new()
    {
        ["peca"]=1,["pagina"]=1,["width55"]=1750,["height55"]=1200,["leitura"]="ia",["sha256"]=new string('a',64)
    };
    static JsonObject Vista(int g=8,int x=210,int y=103,int w=520,int h=550)=>new()
    {
        ["nome"]="Corte XX",["tipo"]="corte",["grupos"]=new JsonArray(g),["x"]=x,["y"]=y,["largura"]=w,["altura"]=h
    };

    [Theory]
    [InlineData(-1,10,250,10)]
    [InlineData(0,-10,250,10)]
    [InlineData(900,10,120,10)]
    [InlineData(1,10,10,0)]
    [InlineData(0,10,1,int.MaxValue)]
    public void RecorteNuncaSaiDaFolha(int x,int y,int w,int h)
    {
        Assert.Null(DefinirAlvoDaLeitura(Pagina(),Vista(8,x,y,w,h)));
    }

    [Fact]
    public void SoHaVistasParaOsGruposAtribuidosPeloModelo()
    {
        var p=Pagina();
        p["vistas"]=new JsonArray(Vista(),Vista(),Vista(9));
        var inv=new JsonObject { ["paginas"]=new JsonArray(p) };
        var vista=Assert.Single(VistasDoInventario(inv,8,4));
        Assert.Empty(VistasDoInventario(inv,7,4));
        Assert.Equal(1,vista.Pagina.Pagina);
        Assert.True(vista.Pixels[2]*vista.Pixels[3]<5000000);
        Assert.Equal(new[]{210,103,520,550},vista.Caixa);
        p["leitura"]="pendente";
        Assert.Empty(VistasDoInventario(inv,8,4));
    }

    [Fact]
    public void SemNovaRegiaoNaoRepeteImagem()
    {
        var inv=new JsonObject { ["paginas"]=new JsonArray(Pagina()) };
        var img=new JsonArray(new JsonObject { ["imagem"]=1, ["pagina"]=1, ["peca"]=1, ["caixa"]=new JsonArray(210,103,520,550) });
        var r=new JsonObject { ["resultado"]="outra_regiao",["imagem"]=1,["nova_regiao"]=Vista() };
        var conjunto=new JsonObject { ["OF-A"]=r };
        Assert.Empty(ReenquadrarLeituras(inv,img,conjunto,["OF-A"],1));
        r["nova_regiao"]=Vista(x:220);
        Assert.Single(ReenquadrarLeituras(inv,img,conjunto,["OF-A"],1));
        r["resultado"]="parcial";
        Assert.Empty(ReenquadrarLeituras(inv,img,conjunto,["OF-A"],1));
    }

    [Fact]
    public void ProvaNaoPodeTrocarAImagemPedida()
    {
        using var dir=Ambiente.PastaDeTeste("troca-folha");
        var arq=Path.Combine(dir.Caminho,"exemplo.png");
        File.WriteAllBytes(arq,[1,2,3,4]);
        string hash=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(arq)));
        var pecas=new JsonArray(new JsonObject {["relativo"]="folha.pdf"});
        var imgs=new JsonArray(new JsonObject {["peca"]=1,["pagina"]=2,["imagem"]=1,["arquivo"]=arq,["hash_png"]=hash});
        var leitura=new JsonObject {["resultado"]="lido",["imagem"]=1,["leitura"]="0,51 m",["local"]="corte A"};
        var r=new JsonObject { ["OF-A"]=leitura };
        var alvos=new Dictionary<string,int> {["OF-A"]=2};
        Assert.Empty(ProvasDasLeituras(6,r,["OF-A"],imgs,pecas,alvos));
        Assert.Equal("[0,2]",EsquemaLeituras(["OF-A"],alvos)["properties"]!["OF-A"]!["properties"]!["imagem"]!["enum"]!.ToJsonString());
        alvos["OF-A"]=1;
        Assert.Single(ProvasDasLeituras(6,r,["OF-A"],imgs,pecas,alvos));
        leitura["resultado"]="parcial";
        Assert.Empty(ProvasDasLeituras(6,r,["OF-A"],imgs,pecas,alvos));
        leitura["limite"]="Topo oculto";
        Assert.Single(ProvasDasLeituras(6,r,["OF-A"],imgs,pecas,alvos));
        File.AppendAllText(arq,"x");
        Assert.Empty(ProvasDasLeituras(6,r,["OF-A"],imgs,pecas,alvos));
    }

    [Fact]
    public void TravaDaRetomadaSegueSoOTextoEProvaDoIdNaEntrada()
    {
        var a=new string('a',64);var b=new string('b',64);
        var m=new JsonObject { ["itens_forma"]=new JsonObject { ["k"]=a }, ["provas"]=new JsonObject { ["k"]=b } };
        var antes=ChaveDeRetorno(m,"k",a);
        m["dados_sha256"]=b; m["itens_forma"]!["outro"]=b;
        Assert.Equal(antes,ChaveDeRetorno(m,"k",a));
        Assert.NotEqual(antes,ChaveDeRetorno(m,"k",b));
        m["provas"]!["k"]=a;
        Assert.NotEqual(antes,ChaveDeRetorno(m,"k",a));
        Assert.Throws<InvalidDataException>(()=>ChaveDeRetorno(m,"desconhecido",a));
    }

    [Fact]
    public void LoteUsaMesmosLimitesEmTodosOsModelos()
    {
        var estado=new JsonObject { ["trabalho"]=new JsonArray("a","b","c","d","e","f"),["reavaliar"]=new JsonArray() };
        foreach(var modelo in new[]{"gpt-6.1-terra","gpt-6.2-sol","gpt-6.3-astra"})
        {
            var vistos=new Dictionary<string,int>();
            Assert.Equal(5,SelecionarLoteDisponivel(estado,vistos,modelo,dirigida:true).Length);
            vistos["a"]=1;
            Assert.Equal("a",Assert.Single(SelecionarLoteDisponivel(estado,vistos,modelo,dirigida:true)));
        }
        var refLote=new JsonObject { ["ids"]=new JsonArray("a","b"), ["dados_sha256"]=new string('a',64), ["referencia_sha256"]=new string('b',64) };
        var forma=RespostaDoLote.Esquema("execucao",refLote);
        Assert.True(JsonNode.DeepEquals(refLote["ids"],forma["properties"]!["itens"]!["items"]!["properties"]!["id"]!["enum"]));
        var pedido=PedidoDoLote("C:/exemplo","execucao",["a","b"],false,"",true,true);
        Assert.DoesNotContain("Só grave",pedido); Assert.Contains("Não escreva arquivos",pedido);
        Assert.Contains("dispensa a ilustração",pedido);
    }

    [Fact]
    public void FalhaPosteriorAAberturaNaoAutorizaNovaCobranca()
    {
        var id=Guid.NewGuid().ToString("D");
        Assert.Null(Assert.Throws<InvalidDataException>(()=>ConferirRetomada(id,id,1,"grupo-04")).InnerException);
    }
}
