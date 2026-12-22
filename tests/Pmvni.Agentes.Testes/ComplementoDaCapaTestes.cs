using System.Text.Json.Nodes;
using Xunit;
using O=Pmvni.Agentes.OrquestradorAnalise;
namespace Pmvni.Agentes.Testes;

public class ComplementoDaCapaTestes
{
    static JsonObject Quadro()=>new() { ["titulo"]="Dados",["destaque"]="Área",["apoio"]="Planta",["cor"]="g" };
    static JsonObject Capa()=>new() { ["processo"]="Teste",["requerente"]="Interessado",["data"]="Hoje",
        ["rotulo_data"]="Data da avaliação",["protocolo"]="A confirmar",["quadros"]=new JsonArray(Quadro(),Quadro(),Quadro(),Quadro()) };
    [Fact]
    public void SolicitaApenasOTextoAusentePreservaCamposERecusaSobrescrita()
    {
        var capa=Capa();
        var dados=new JsonObject { ["capa"]=capa, ["fontes"]=new JsonArray("Memorial"),["assinatura"]=new JsonObject() };
        var antes=dados.ToJsonString();
        var esquema=O.PendenciasDaCapa(capa)!;
        Assert.Equal("pontos_confirmar",Assert.Single(esquema["required"]!.AsArray())!.ToString());
        var solicitado=new JsonObject { ["pontos_confirmar"]="Uso • largura do acesso" };
        var resultado=O.ComplementarCapa(dados,solicitado);
        Assert.Null(O.PendenciasDaCapa(resultado["capa"]!.AsObject()));
        Assert.True(JsonNode.DeepEquals(dados["fontes"],resultado["fontes"]));
        Assert.Equal(antes,dados.ToJsonString());
        solicitado["protocolo"]="Outro";
        Assert.Throws<InvalidDataException>(()=>O.ComplementarCapa(dados,solicitado));
    }
    [Fact] public void RejeitaComplementoVazioOuComQuadroIncompleto()
    {
        var capa=Capa();
        var dados=new JsonObject { ["capa"]=capa };
        Assert.Throws<InvalidDataException>(()=>O.ComplementarCapa(dados,new JsonObject {["pontos_confirmar"]="—"}));
        capa["pontos_confirmar"]="Prova";
        capa["quadros"]![2]!["cor"]="?";
        Assert.Throws<InvalidDataException>(()=>O.ComplementarCapa(dados,new JsonObject {["quadros"]=new JsonArray(Quadro())}));
        var resultado=O.ComplementarCapa(dados,new JsonObject {["quadros"]=new JsonArray(Quadro(),Quadro(),Quadro(),Quadro())});
        Assert.Null(O.PendenciasDaCapa(resultado["capa"]!.AsObject()));
    }
    [Fact] public void AVerificacaoAutomaticaDeVersaoNaoDispensaAProvaDoAuditor()
    {
        var texto=O.PedidoDoLote("plugin","ensaio",["OF-TESTE"],false,"",true,true,true);
        Assert.Contains("--referencia-revisao",texto);
        Assert.Contains("repetirá ambos",texto);
        Assert.Contains("original_reaberto",texto);
        Assert.Contains("registro_lido",texto);
        Assert.Contains("auditado falso",texto);
        Assert.DoesNotContain("rode os dois comandos",texto);
        Assert.Contains("rode os dois comandos",O.PedidoDoLote("plugin","ensaio",["OF-TESTE"],false,"",true,true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CapaNaoRedigeQuadroQuePertenceAoGrupoDeIluminacao(bool semDiagrama)
    {
        var pedido=O.PedidoDaCapaDireta("plugin","ensaio","",semDiagrama,true);
        Assert.Contains("Não grave iluminacao em dados-base.json",pedido);
        Assert.Contains("abrangencia",pedido);
        Assert.Contains("opening_totals",pedido);
        Assert.Contains("pontos_confirmar",pedido);
        Assert.DoesNotContain("inclua localização da fonte",pedido);
        Assert.Contains("inclua localização da fonte",O.PedidoDaCapaDireta("plugin","ensaio","",semDiagrama));
    }
}
