using System.Text.Json.Nodes;
using Xunit;
using O=Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public sealed class AtividadeDoAuditorTestes
{
    const string Alvo="OF-TESTE";
    static readonly HashSet<string> IDs=new(StringComparer.Ordinal) { Alvo,"OF-OUTRO" };
    static readonly string Dados=new('b',64);
    static readonly string Referencia=new('c',64);
    static JsonObject Auditoria(bool parcial=false)
    {
        var prova=new JsonObject { ["id"]=Alvo,["auditado"]=false,["original_reaberto"]=true,["recorte"]="Folha A",
            ["evidencia"]="Valor não confirmado no corte." };
        var assinatura=RespostaDoLote.AssinaturaDaProva(prova,Referencia);
        var lote=new JsonObject {["ids"]=new JsonArray(Alvo,"OF-OUTRO"),["dados_sha256"]=Dados,["referencia_sha256"]=Referencia};
        var resposta=new JsonObject {["id_execucao"]="ensaio",["itens"]=new JsonArray(prova),
            ["correcoes"]=new JsonArray(new JsonObject {["id"]=Alvo,["texto"]="Reexaminar o extremo."}) };
        if(parcial)
        {
            lote["prova_sha256"]=assinatura;
            prova["lote_parcial"]=lote;
        }
        else
        {
            lote["provas_sha256"]=new JsonObject { [Alvo]=assinatura };
            resposta["lotes"]=new JsonArray(lote);
        }
        return resposta;
    }
    [Theory][InlineData(true)][InlineData(false)]
    public void MostraTrabalhoAssinadoSemConcederVisto(bool parcial)
    {
        var a=Auditoria(parcial);
        var contador=O.DevolvidosNoMonitor(a,IDs,Dados);
        Assert.Equal(1,contador);
        var antes=new ProgressoAuditoria(0,2,false);
        var depois=antes with {Devolvidos=contador};
        Assert.Equal(antes.Fracao,depois.Fracao);
        Assert.Equal(0,depois.Feitos);Assert.False(depois.Concluida);
        Assert.Equal(1,depois.Examinados);
        Assert.Contains("1/2 examinados",depois.Atividade);
        Assert.Contains("50%",depois.Atividade);
        a["objecoes_registradas"]=a["correcoes"]!.DeepClone();
        Assert.Equal(1,O.DevolvidosNoMonitor(a,IDs,Dados));
        Assert.Equal(0,O.DevolvidosNoMonitor(a,IDs,new string('d',64)));
    }

    [Theory]
    [InlineData("resolvida")] [InlineData("baixa")] [InlineData("hash")] [InlineData("prova")] [InlineData("duplicado")] [InlineData("id")]
    [InlineData("outro")] [InlineData("vazio")] [InlineData("parcial")] [InlineData("ordem")]
    public void NaoAtribuiTrabalhoSemReciboAtualOuRessalva(string tipo)
    {
        var a=Auditoria();var lote=a["lotes"]![0]!;
        switch(tipo)
        {
            case "resolvida":a["correcoes"]![0]!["resolvida"]=true;break;
            case "baixa":a["correcoes"]![0]!["situacao"]=" ATENDIDA ";break;
            case "hash":lote["referencia_sha256"]=new string('d',64);break;
            case "prova":a["itens"]![0]!["evidencia"]="outro";break;
            case "duplicado":a["itens"]!.AsArray().Add(a["itens"]![0]!.DeepClone());break;
            case "id":a["correcoes"]![0]!["id"]="OF-OUTRO";break;
            case "outro":lote["ids"]![0]="OF-ANTIGO";break;
            case "vazio":a["correcoes"]![0]!["texto"]="...";break;
            case "parcial":a["itens"]![0]!["lote_parcial"]=new JsonObject();break;
            case "ordem":lote["ids"]![1]=Alvo;break;
        }
        Assert.Equal(0,O.DevolvidosNoMonitor(a,IDs,Dados));
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void OrdemDosLotesNaoMudaProvaAtualEReabrirOutroIdMantemADevolucao(bool parcial)
    {
        var a=Auditoria(parcial);
        if(!parcial)
        {
            var registros=a["lotes"]!.AsArray();
            var vencido=registros[0]!.DeepClone();
            vencido["dados_sha256"]=Referencia;
            var alheio=registros[0]!.DeepClone();
            alheio["provas_sha256"]![Alvo]=Referencia;
            registros.Add(vencido);
            registros.Add(alheio);
            Assert.Equal(1,O.DevolvidosNoMonitor(a,IDs,Dados));
            a["lotes"]=new JsonArray(registros.Reverse().Select(l=>l!.DeepClone()).ToArray());
            Assert.Equal(1,O.DevolvidosNoMonitor(a,IDs,Dados));
        }
        Assert.Equal(1,O.DevolvidosNoMonitor(a,IDs,Dados,new HashSet<string>{"OF-OUTRO"}));
        Assert.Equal(0,O.DevolvidosNoMonitor(a,IDs,Dados,new HashSet<string>{Alvo}));
    }
}
