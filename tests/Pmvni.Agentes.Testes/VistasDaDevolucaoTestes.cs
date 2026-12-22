using System.Text.Json.Nodes;
using System.Text.Json;
using Xunit;
using A = Pmvni.Agentes.OrquestradorAnalise.AtendimentoPorSecao;
using O = Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class VistasDaDevolucaoTestes
{
    readonly JsonObject inventario=new() { ["id_execucao"]="exec", ["paginas"]=new JsonArray() };
    readonly JsonObject auditoria=new() { ["id_execucao"]="exec", ["itens"]=new JsonArray(),["correcoes"]=new JsonArray() };
    readonly JsonArray entregues=new();
    readonly Dictionary<string,O.AlvoDaLeitura> pedidos=new(StringComparer.Ordinal);
    static readonly string[] Temas=["OF-A","OF-B","OF-C","OF-D","OF-E","S22"];
    public VistasDaDevolucaoTestes()
    {
        for(int i=0;i<Temas.Length;i++)
        {
            auditoria["itens"]!.AsArray().Add(new JsonObject { ["id"]=Temas[i],["auditado"]=false });
            auditoria["correcoes"]!.AsArray().Add(new JsonObject { ["id"]=Temas[i],["texto"]="Reexaminar extremo." });
            var vista=new JsonObject { ["x"]=20,["y"]=20,["largura"]=500,["altura"]=480,
                ["nome"]="Corte transversal",["tipo"]="corte",["grupos"]=new JsonArray(4),
                ["ids"]=new JsonArray(Temas[i]) };
            inventario["paginas"]!.AsArray().Add(new JsonObject { ["leitura"]="ia",["peca"]=1,["pagina"]=i+1,
                ["sha256"]=new string('b',64),["width55"]=980,["height55"]=510,
                ["id_sessao"]=Guid.NewGuid().ToString("D"),["vistas"]=new JsonArray(vista) });
        }
    }
    JsonObject Folha(int i)=>inventario["paginas"]![i]!.AsObject();
    JsonObject Vista(int i)=>Folha(i)["vistas"]![0]!.AsObject();
    O.AlvoDaLeitura Alvo(int i)=>O.DefinirAlvoDaLeitura(Folha(i),Vista(i))!;
    static JsonObject Imagem(O.AlvoDaLeitura a,int ordem=1,string estado="lida")=>new()
    {
        ["peca"]=a.Pagina.Peca,["pagina"]=a.Pagina.Pagina,["caixa"]=JsonSerializer.SerializeToNode(a.Caixa),
        ["estado"]=estado,["dpi"]=a.Dpi,["imagem"]=ordem,
        ["sha256_pdf"]=a.Pagina.Sha,["pixels"]=JsonSerializer.SerializeToNode(a.Pixels)
    };

    A.VistaDaDevolucao[] Selecionar(int teto=4,string[]? ids=null)=>
        A.VistasDaDevolucao("exec",auditoria,inventario,4,teto,Temas,ids??["OF-A"],entregues,pedidos);
    [Fact]
    public void LoteDeQuatroPreservaDemaisVistasEDescontaSomenteCotaConsumida()
    {
        var todas=Selecionar(6,Temas);
        Assert.Equal(5,todas.Length);
        var primeiro=A.ProximoLoteDaDevolucao(todas,6,0);
        Assert.Equal(4,primeiro.Length);
        Assert.Equal("OF-E",Assert.Single(A.ProximoLoteDaDevolucao(todas.Except(primeiro).ToArray(),6,4)).Id);
        Assert.Empty(A.ProximoLoteDaDevolucao(todas,6,6));
        Assert.Equal(2,A.ProximoLoteDaDevolucao(todas,6,4).Length);
        var comOutraOcorrencia=todas.Append(todas[0] with { Id="OF-F" }).ToArray();
        var compartilhada=A.ProximoLoteDaDevolucao(comOutraOcorrencia,1,0);
        Assert.Equal(new[]{"OF-A","OF-F"},compartilhada.Select(d=>d.Id));
    }

    [Fact]
    public void CotaNovaNaoContaRegiaoAnteriorNemRepeteVistaErrada()
    {
        Assert.Equal("OF-A",Assert.Single(Selecionar()).Id);
        entregues.Add(Imagem(Alvo(0),1,"regiao_errada"));
        Assert.Empty(Selecionar());
        Assert.Equal("OF-B",Assert.Single(Selecionar(1,Temas)).Id);
        Assert.Empty(Selecionar(0,Temas));
        Assert.Equal(4,Selecionar(10,Temas).Length);
    }
    [Theory]
    [InlineData("sessao")] [InlineData("execucao")] [InlineData("auditor")] [InlineData("resolvida")] [InlineData("baixa")]
    [InlineData("aceita")] [InlineData("repetido")] [InlineData("retirada")] [InlineData("outroGrupo")]
    [InlineData("outroId")] [InlineData("ilegivel")] [InlineData("motivo")] [InlineData("semEstado")]
    public void RecusaDevolucaoSemVinculoAtual(string caso)
    {
        var itens=auditoria["itens"]!.AsArray();
        var devolucao=auditoria["correcoes"]![0]!;
        switch(caso)
        {
            case "sessao":Folha(0)["id_sessao"]="outro";break;
            case "execucao":inventario["id_execucao"]="outro";break;
            case "auditor":auditoria["id_execucao"]="outro";break;
            case "resolvida":devolucao["resolvida"]=true;break;
            case "baixa":devolucao["situacao"]=" Resolvida ";break;
            case "aceita":itens[0]!["auditado"]=true;break;
            case "repetido":itens.Add(itens[0]!.DeepClone());break;
            case "retirada":devolucao["situacao"]="superada";break;
            case "outroGrupo":Vista(0)["grupos"]=new JsonArray(5);break;
            case "outroId":Vista(0)["ids"]=new JsonArray("OF-B");break;
            case "ilegivel":Folha(0)["leitura"]="sem_leitura";break;
            case "motivo":devolucao["texto"]="";break;
            case "semEstado":itens[0]!["auditado"]="false";break;
        }
        Assert.Empty(Selecionar());
    }
    [Fact]
    public void ReenquadramentoDoResponsavelPrecedeOutraVistaDoMesmoID()
    {
        pedidos["OF-A"]=Alvo(3);
        Assert.Equal(4,Assert.Single(Selecionar()).Vista.Pagina.Pagina);
        entregues.Add(Imagem(Alvo(3)));
        Assert.Equal(1,Assert.Single(Selecionar()).Vista.Pagina.Pagina);
        entregues.Add(Imagem(Alvo(0)));
        Assert.Empty(Selecionar());
    }
    [Fact]
    public void OutraPecaOuGeometriaDiferenteNaoServeComoORecortePedido()
    {
        var foto=Imagem(Alvo(0));
        var escolhidas=Selecionar();
        foto["sha256_pdf"]=new string('a',64);
        Assert.Empty(A.NumerarVistasDaDevolucao(escolhidas,new JsonArray(foto.DeepClone())));
        foto["sha256_pdf"]=Alvo(0).Pagina.Sha;
        foto["pixels"]![0]=1+Alvo(0).Pixels[0];
        Assert.False(A.JaEnviada(Alvo(0),new JsonArray(foto)));
    }

    [Fact]
    public void VistaCompartilhadaOcupaUmaPosicaoEImagemAusenteNaoMudaOAlvo()
    {
        Vista(0)["ids"]=new JsonArray("OF-A","OF-B");
        var escolhidas=Selecionar(1,Temas);
        Assert.Equal(["OF-A","OF-B"],escolhidas.Select(p=>p.Id));
        Assert.Empty(A.NumerarVistasDaDevolucao(escolhidas,new JsonArray(Imagem(Alvo(1)))));
        var mapa=A.NumerarVistasDaDevolucao(escolhidas,new JsonArray(Imagem(Alvo(0),2)));
        Assert.Equal("I2",mapa["OF-A"]);
        Assert.Equal("I2",mapa["OF-B"]);
        Assert.Empty(Selecionar(4,["S22","OF-A.EXTERNO","OF-a","G04-S23-01"]));
    }
}
