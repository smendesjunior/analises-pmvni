using System.Text.Json;
using System.Text.Json.Nodes;
using static Pmvni.Agentes.OrquestradorAnalise;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class DevolucoesPorOrigemTestes
{
    const string Id="OF-TESTE", Extra="G03-S05-01", Execucao="ensaio";
    const string Sessao="a89a79ae-48f8-451b-b4e1-476dd428ab06";
    static readonly string Entrada=new('a',64), Pdf=new('b',64), Png=new('c',64), Outro=new('d',64);
    static JsonObject Json(object o)=>JsonSerializer.SerializeToNode(o)!.AsObject();
    static JsonObject Recibo()=>Json(new { id_execucao=Execucao,itens=new {} });
    static JsonObject Inventario()=>Json(new { id_execucao=Execucao,
        paginas=Enumerable.Range(1,10).Select(n=>new { peca=1,pagina=n,sha256=Pdf,id_sessao=Sessao,
            leitura="ia",legibilidade="legivel",leitura_documental="Trecho da peça",evidencia="Número da folha" }) });
    static JsonObject Matriz(string id=Id,string chave="g03_original",string? imagem="inicial",
        string local="Parede norte",int pagina=2,int x=1,string? hash=null,string[]? busca=null)
    {
        var fonte=new { arquivo="peca.pdf",pagina,local,recorte=imagem==null?"":imagem+".png" };
        var prova=Json(new { grupo=3,ocorrencia=Id,valor="primeira leitura",fonte,origem_ia=new {
            pagina="P1_"+pagina,sessao_pagina=Sessao,sha256_pdf=hash??Pdf,sha256_png=imagem==null?null:imagem=="inicial"?Png:Outro,
            caixa=imagem==null?null:new[]{x,30,400,260}, sessao="um",natureza=busca==null?"constatacao":"busca",
            paginas_examinadas=busca??[] } });
        prova["fonte"]!["sha256"]=hash??Pdf;
        var linha=Json(new { id,secao=5,fonte,fato="fato",providencia="ação" });
        if (id==Id) linha["provas"]=new JsonArray(chave);
        return Json(new { id_execucao=Execucao,grupos=new[]{ new {id=3,id_execucao=Execucao,achados=new[]{linha},
            secoes=new[]{new {numero=5,provas=new[]{chave}}},evidencias_usadas=new[]{chave}}},
            evidencias=new Dictionary<string,JsonObject>{{chave,prova}} });
    }
    static DevolucoesPorOrigem Abrir(JsonObject r)=>new(r,Execucao,Entrada,Inventario());
    static JsonObject Copia(JsonObject r)=>JsonNode.Parse(r.ToJsonString())!.AsObject();

    [Fact]
    public void CancelarAposRegistroPreservaSoOAtendimentoSeladoEPresenteNaMatriz()
    {
        var recibo=Recibo();
        var matriz=Matriz();
        matriz["grupos"]![0]!["achados"]!.AsArray().Add(Matriz(Extra)["grupos"]![0]!["achados"]![0]!.DeepClone());
        var c=Abrir(recibo);
        var pedidos=new[]{Id,Extra,"OF-AUSENTE"}.Select(id=>c.Planejar(matriz,3,id)!).ToArray();
        JsonObject? salvo=null;
        var novas=new HashSet<string>();
        using var cancelar=new CancellationTokenSource();
        cancelar.Cancel();
        c.ConfirmarGrupo(3,pedidos.Concat(pedidos),matriz,new HashSet<string>{Id,"OF-AUSENTE"},novas,()=>salvo=Copia(recibo));
        Assert.Throws<OperationCanceledException>(()=>cancelar.Token.ThrowIfCancellationRequested());
        Assert.NotNull(salvo);
        var retomada=Abrir(salvo);
        Assert.Null(retomada.Planejar(matriz,3,Id));
        Assert.Equal(1,retomada.Planejar(matriz,3,Extra)!.Vez);
        Assert.Equal(1,retomada.Planejar(matriz,3,"OF-AUSENTE")!.Vez);
        Assert.Empty(novas);
    }

    [Fact]
    public void PrimeiroDiagnosticoSemImagemAtendidoUmaVezMesmoSemProvaNova()
    {
        var r=Recibo();
        var m=Matriz(imagem:null);
        var controle=Abrir(r);
        var pedido=controle.Planejar(m,3,Id)!;
        Assert.Equal(1,pedido.Vez);
        Assert.False(controle.Registrar(pedido,m,atendido:false));
        Assert.Equal(1,Abrir(Copia(r)).Planejar(m,3,Id)!.Vez);
        Assert.False(controle.Registrar(pedido,m,atendido:true));
        Assert.Null(Abrir(Copia(r)).Planejar(m,3,Id));
        Assert.DoesNotContain("Parede",r.ToJsonString());
        Assert.DoesNotContain("aprovado",r.ToJsonString());
    }

    [Theory]
    [InlineData(Id)]
    [InlineData(Extra)]
    public void MesmoRecorteNaoRendeSegundaVoltaPorParafraseDaFonteOuTrocaDeChave(string id)
    {
        var r=Recibo();
        var m=Matriz(id);
        var controle=Abrir(r);
        var pedido=controle.Planejar(m,3,id)!;
        var mudada=Matriz(id,"g03_nova",local:"Mesmo detalhe com legenda inteiramente diferente");
        mudada["grupos"]![0]!["achados"]![0]!["fato"]="outra redação";
        var p=mudada["evidencias"]!["g03_nova"]!;
        p["valor"]="frase reescrita";
        p["origem_ia"]!["sessao"]="segunda";
        p["fonte"]!["recorte"]="outra-pasta/imagem.png";
        mudada["grupos"]![0]!["achados"]![0]!["fonte"]!["recorte"]="outra-pasta/imagem.png";
        Assert.False(controle.Registrar(pedido,mudada,true));
        Assert.Null(Abrir(Copia(r)).Planejar(mudada,3,id));
        Assert.Equal(2,Abrir(Copia(r)).Planejar(Matriz(id,imagem:"outra"),3,id)!.Vez);
    }

    [Fact]
    public void FonteNovaDaPrimeiraFichaHabilitaUmaUnicaSegundaRevisaoAteNaRetomada()
    {
        var r=Recibo();
        var controle=Abrir(r);
        var primeira=controle.Planejar(Matriz(),3,Id)!;
        var nova=Matriz(x:100);
        Assert.True(controle.Registrar(primeira,nova,true));
        var retomada=Copia(r);
        var c=Abrir(retomada);
        var segunda=c.Planejar(nova,3,Id)!;
        Assert.Equal(2,segunda.Vez);
        Assert.False(c.Registrar(segunda,Matriz(pagina:3),false));
        Assert.Equal(2,Abrir(Copia(retomada)).Planejar(nova,3,Id)!.Vez);
        Assert.True(c.Registrar(segunda,Matriz(pagina:3),true));
        Assert.Null(Abrir(Copia(retomada)).Planejar(Matriz(pagina:4),3,Id));
        Assert.Equal(1,new DevolucoesPorOrigem(retomada,Execucao,Outro,Inventario()).Planejar(nova,3,Id)!.Vez);
        Assert.Null(Abrir(Copia(retomada)).Planejar(nova,3,Id));
    }

    [Fact]
    public void EscopoEConjuntoEProvasSemRecorteDistinguemLocalDaLegendaGrafica()
    {
        var m=Matriz(imagem:null,busca:["P1_2","P1_3","P1_4"]);
        var r=Recibo();
        var c=Abrir(r);
        c.Registrar(c.Planejar(m,3,Id)!,m,true);
        Assert.Null(c.Planejar(Matriz(imagem:null,local:"  PAREDE    norte ",busca:["P1_4","P1_2","P1_3"]),3,Id));
        Assert.Null(c.Planejar(Matriz(imagem:null,busca:["P1_2"]),3,Id));
        Assert.Null(c.Planejar(Matriz(imagem:null,busca:["P1_2","P1_5"]),3,Id));
        Assert.NotNull(c.Planejar(Matriz(imagem:null,local:"Corte lateral"),3,Id));
        Assert.NotNull(c.Planejar(Matriz(imagem:null,pagina:9),3,Id));
        Assert.Null(c.Planejar(Matriz(imagem:null,hash:Outro),3,Id));
        Assert.Null(c.Planejar(Matriz(imagem:null,busca:["P1_2","P1_30"]),3,Id));
        Assert.Null(c.Planejar(Matriz(imagem:null,busca:["P1_2","outra frase"]),3,Id));
        var inventario=Inventario();
        inventario["paginas"]![1]!["sha256"]=Outro;
        Assert.NotNull(new DevolucoesPorOrigem(r,Execucao,Entrada,inventario).Planejar(Matriz(imagem:null,hash:Outro),3,Id));
        Assert.NotNull(c.Planejar(Matriz(),3,Id));
    }

    [Theory]
    [InlineData(Id)]
    [InlineData(Extra)]
    public void ProvaDoVizinhoOuSemVinculoNaoReabre(string id)
    {
        var m=Matriz(id);
        var r=Recibo();
        var c=Abrir(r);
        c.Registrar(c.Planejar(m,3,id)!,m,true);
        var vizinha=Matriz(id,imagem:"outra");
        var grupo=m["grupos"]![0]!;
        grupo["evidencias_usadas"]!.AsArray().Add("vizinha");
        m["evidencias"]!["vizinha"]=vizinha["evidencias"]!["g03_original"]!.DeepClone();
        Assert.Null(c.Planejar(m,3,id));
        if (id==Id) vizinha["evidencias"]!["g03_original"]!["ocorrencia"]="OF-OUTRA";
        else vizinha["grupos"]![0]!["achados"]![0]!["fonte"]!["arquivo"]="outro.pdf";
        Assert.Null(c.Planejar(vizinha,3,id));
        var invalida=Matriz(id,imagem:"outra");
        invalida["evidencias"]!["g03_original"]!["fonte"]!["sha256"]=Outro;
        Assert.Null(c.Planejar(invalida,3,id));
        Assert.Null(c.Planejar(Matriz(id,imagem:"outra"),2,id));
        invalida=Matriz(id,imagem:"outra");
        invalida["id_execucao"]="outra";
        Assert.Null(c.Planejar(invalida,3,id));
    }

    [Fact]
    public void TextoRelevanteRenovaAuditoriaMasNemParafraseDoGrupoNemDoAuditorRenovamOResponsavel()
    {
        var antes=Json(new { itens_forma=new Dictionary<string,string>{{Id,Pdf}},provas=new Dictionary<string,string>{{Id,Png}} });
        var atual=Copia(antes);
        var estado=Json(new { versao=new { alterados=new[]{Id} } });
        estado["marcos"]=atual;
        var r=Recibo();
        var c=Abrir(r);
        c.Registrar(c.Planejar(Matriz(),3,Id)!,Matriz(),true);
        var limites=new Dictionary<string,int>{{Id,2},{Extra,2}};
        var novas=new HashSet<string>();
        atual["provas"]![Id]=Outro;
        Assert.NotEqual(ChaveDeRetorno(antes,Id,Entrada),ChaveDeRetorno(atual,Id,Entrada));
        DevolucoesPorOrigem.AtualizarLimites(limites,novas,antes,estado);
        Assert.Equal(2,limites[Id]);
        Assert.Null(c.Planejar(Matriz(),3,Id));
        atual["itens_forma"]![Id]=Outro;
        DevolucoesPorOrigem.AtualizarLimites(limites,novas,antes,estado);
        Assert.False(limites.ContainsKey(Id));
        Assert.Equal(2,limites[Extra]);
        Assert.Null(c.Planejar(Matriz(),3,Id));
        limites[Id]=2;
        estado["versao"]!["alterados"]=new JsonArray();
        novas.Add(Extra);
        DevolucoesPorOrigem.AtualizarLimites(limites,novas,antes,estado);
        Assert.Equal(2,limites[Id]);
        Assert.False(limites.ContainsKey(Extra));
    }

    [Fact]
    public void LegadoDaMesmaEntradaNaoPremiaTrocaDeTextoSemOrigemConhecida()
    {
        var r=Recibo();
        r["itens"]![Id]=$"{Entrada.ToUpperInvariant()}.{Outro}.{Png}";
        var c=Abrir(r);
        Assert.Null(c.Planejar(Matriz(),3,Id));
        Assert.True(c.Migrado);
        Assert.Null(Abrir(Copia(r)).Planejar(Matriz(),3,Id));
        Assert.Equal(2,Abrir(Copia(r)).Planejar(Matriz(pagina:3),3,Id)!.Vez);
        Assert.Throws<InvalidDataException>(()=>new DevolucoesPorOrigem(r,"outra",Entrada,Inventario()));
    }

    [Fact]
    public void MesmoLocalDeDuasProvasDaSecaoNaoTransfereAoExtraBuscaExclusivaDoVizinho()
    {
        var m=Matriz(Extra);
        var c=Abrir(Recibo());
        c.Registrar(c.Planejar(m,3,Extra)!,m,true);
        var vizinha=Matriz(Extra,busca:["P1_2","P1_4"]);
        var grupo=m["grupos"]![0]!;
        grupo["evidencias_usadas"]!.AsArray().Add("vizinha");
        grupo["secoes"]![0]!["provas"]!.AsArray().Add("vizinha");
        m["evidencias"]!["vizinha"]=vizinha["evidencias"]!["g03_original"]!.DeepClone();
        Assert.Null(c.Planejar(m,3,Extra));
        // Mesmo inequívoca, a lista de busca não constitui uma referência nova.
        Assert.Null(c.Planejar(vizinha,3,Extra));
    }

    [Fact]
    public void BuscaMaisLongaNaoRenovaOrcamentoNemNaRetomada()
    {
        var antes=Matriz(imagem:null,busca:["P1_2"]);
        var depois=Matriz(imagem:null,busca:["P1_2","P1_3","P1_5"]);
        var recibo=Recibo();
        var c=Abrir(recibo);
        Assert.False(c.Registrar(c.Planejar(antes,3,Id)!,depois,true));
        Assert.Null(Abrir(Copia(recibo)).Planejar(depois,3,Id));
        Assert.NotNull(Abrir(Copia(recibo)).Planejar(Matriz(imagem:null,pagina:5),3,Id));
    }

    [Fact]
    public void SemProvaVinculadaPrimeiraFichaValeComoAtendimentoMesmoComAImagemAusente()
    {
        var m=Matriz();
        m["grupos"]![0]!["achados"]![0]!["provas"]=new JsonArray();
        var r=Recibo();
        var c=Abrir(r);
        var pedido=c.Planejar(m,3,Id)!;
        Assert.Empty(pedido.Antes);
        Assert.False(c.Registrar(pedido,m,true));
        Assert.Null(Abrir(Copia(r)).Planejar(m,3,Id));
        Assert.Equal(2,Abrir(Copia(r)).Planejar(Matriz(),3,Id)!.Vez);
    }

    [Fact]
    public void LacunaDoGrupoFinalEConclusaoExtraMesmoComPrefixoOf()
    {
        const string lacuna="OF-LACUNAS";
        static JsonObject Final(string imagem)
        {
            var m=Matriz(lacuna,imagem:imagem);
            var grupo=m["grupos"]![0]!;
            grupo["id"]=15;
            grupo["secoes"]![0]!["numero"]=28;
            grupo["achados"]![0]!["secao"]=28;
            var prova=m["evidencias"]!["g03_original"]!.AsObject();
            prova["grupo"]=15;
            prova.Remove("ocorrencia");
            prova["tema_secao"]="S28";
            return m;
        }
        var c=Abrir(Recibo());
        var antiga=Final("inicial");
        c.Registrar(c.Planejar(antiga,15,lacuna)!,antiga,true);
        Assert.Null(c.Planejar(antiga,15,lacuna));
        Assert.Equal(2,c.Planejar(Final("outra"),15,lacuna)!.Vez);
    }
}
