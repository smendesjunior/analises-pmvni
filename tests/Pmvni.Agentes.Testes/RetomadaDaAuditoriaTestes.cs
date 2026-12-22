using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Pmvni.Agentes.OrquestradorAnalise;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class RetomadaDaAuditoriaTestes
{
    const string Execucao="ensaio";
    static readonly PerfilDoPlugin Perfil=new("gpt-6.1-terra","high");
    static readonly string[] Ids=["a","b","c","d","e"];
    static readonly string Sha=new('a',64);
    static JsonObject Json(object objeto)=>JsonSerializer.SerializeToNode(objeto)!.AsObject();
    static string Hash(string texto)=>Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texto)));
    static JsonObject Marco()=>Json(new {id_execucao=Execucao,dados_sha256=Sha,itens=Ids.ToDictionary(id=>id,Hash)});
    static JsonObject Referencia(params string[] ids)
    {
        var bytes=JsonSerializer.Serialize(new object[]{Execucao,Sha,ids.Select(id=>new[]{id,Hash(id)})});
        return Json(new {ids,dados_sha256=Sha,referencia_sha256=Hash(bytes)});
    }
    static JsonObject Estado()=>Json(new {id_execucao=Execucao,versao=new {dados_sha256=Sha},
        trabalho=new[]{"b","c","d","e","f"},reavaliar=Array.Empty<string>()});
    static Dictionary<string,int> Vezes()=>Ids.ToDictionary(id=>id,_=>1);

    static RetomadaDaAuditoria Sessao(string pasta)
    {
        var uuid=Guid.NewGuid().ToString("D");
        File.WriteAllText(Path.Combine(pasta,"auditoria-final.json"),"{\"id_execucao\":\"ensaio\"}");
        File.WriteAllText(Path.Combine(pasta,"matriz-evidencias.json"),"{}");
        RegistrarSessaoDaFila(pasta,Execucao,"auditoria-final",uuid,Perfil,false);
        var material=MaterialDaAuditoria(pasta,[],default);
        return new(uuid,Execucao,Perfil,0,true,Referencia(Ids),material!,[],
            VersaoDaFicha(Path.Combine(pasta,"auditoria-final.json")).Sha);
    }
    static string[] Escolher(RetomadaDaAuditoria anterior,string pasta,JsonObject? estado=null,
        Dictionary<string,int>? vezes=null, HashSet<string>? suspensos=null,PerfilDoPlugin? perfil=null,
        int rodada=0,bool parcial=true,string primeiro="b")=>
        anterior.Selecionar(estado??Estado(),primeiro,vezes??Vezes(),suspensos??[],perfil??Perfil,
            rodada,parcial,Execucao,pasta,pasta,default);

    [Fact]
    public void So_os_quatro_pendentes_do_lote_de_cinco_voltam_na_mesma_sessao()
    {
        using var pasta=Ambiente.PastaDeTeste("retomada-auditoria");
        var anterior=Sessao(pasta);
        Assert.Equal(["b","c","d","e"],Escolher(anterior,pasta));
        Assert.True(anterior.ReferenciaAtual(Marco()));
        var novo=Referencia("b","c","d","e");
        Assert.NotEqual(anterior.Referencia["referencia_sha256"]!.ToString(),novo["referencia_sha256"]!.ToString());
        Assert.NotNull(RespostaDoLote.Esquema(Execucao,novo));
        Assert.Equal(["b","d","e"],Escolher(anterior,pasta,suspensos:["c"]));
        var vezes=Vezes();
        vezes["b"]=2;
        Assert.Empty(Escolher(anterior,pasta,vezes:vezes));
        vezes["b"]=1;vezes["d"]=2;
        Assert.Equal(["b","c","e"],Escolher(anterior,pasta,vezes:vezes));
        var estado=Estado();
        estado["trabalho"]=new JsonArray("b","f","c");
        estado["reavaliar"]=new JsonArray("d","e");
        Assert.Equal(["b"],Escolher(anterior,pasta,estado));
        estado["trabalho"]=new JsonArray("b","e","c");
        Assert.Empty(Escolher(anterior,pasta,estado));
    }

    [Fact]
    public void Nem_mesma_ordem_nem_mesmos_bytes_autorizam_outro_perfil_rodada_ou_referencia()
    {
        using var pasta=Ambiente.PastaDeTeste("retomada-vinculo");
        var anterior=Sessao(pasta);
        Assert.Empty(Escolher(anterior,pasta,rodada:1));
        Assert.Empty(Escolher(anterior,pasta,perfil:Perfil with {Modelo="outro"}));
        Assert.Empty(Escolher(anterior,pasta,perfil:Perfil with {Esforco="low"}));
        Assert.Empty(Escolher(anterior,pasta,parcial:false));
        Assert.Empty(Escolher(anterior with {Sessao=Guid.NewGuid().ToString("D")},pasta));
        Assert.Empty(Escolher(anterior with {Execucao="outra"},pasta));
        var estado=Estado();
        estado["versao"]!["dados_sha256"]=Hash("mudou");
        Assert.Empty(Escolher(anterior,pasta,estado));
        var marco=Marco();
        marco["itens"]!["a"]=Hash("nova prioridade do item anterior");
        Assert.False(anterior.ReferenciaAtual(marco));
        marco=Marco();marco["reabertura"]=Json(new {d=Hash("nova rodada")});
        Assert.False(anterior.ReferenciaAtual(marco));
        marco=Marco();marco["id_execucao"]="outra";
        Assert.False(anterior.ReferenciaAtual(marco));
        var invertido=anterior.Referencia.DeepClone().AsObject();
        invertido["ids"]=new JsonArray("a","c","b","d","e");
        Assert.False((anterior with {Referencia=invertido}).ReferenciaAtual(Marco()));
    }

    [Theory]
    [InlineData("matriz-evidencias.json")]
    [InlineData("inventario-vistas-ia.json")]
    [InlineData("conferencia.json")]
    [InlineData("prioridades.json")]
    [InlineData("entrada-editor.json")]
    [InlineData("marcos.json")]
    [InlineData("auditoria-final.json")]
    [InlineData("sessoes-editor.json")]
    public void Material_ou_recibo_modificado_invalida_a_continuacao(string nome)
    {
        using var pasta=Ambiente.PastaDeTeste("retomada-material");
        var anterior=Sessao(pasta);
        Assert.NotEmpty(Escolher(anterior,pasta));
        File.WriteAllText(Path.Combine(pasta,nome),"{\"origem\":\"alterada\"}");
        Assert.Empty(Escolher(anterior,pasta));
    }

    [Fact]
    public void Alteracao_entre_selecao_e_envio_invalida_o_material()
    {
        using var pasta=Ambiente.PastaDeTeste("recibo-entre-consultas");
        var anterior=Sessao(pasta);
        Assert.NotEmpty(Escolher(anterior,pasta));
        Assert.True(anterior.MaterialAtual(pasta,default));
        File.WriteAllText(Path.Combine(pasta,"matriz-evidencias.json"),"{\"alterado\":true}");
        Assert.False(anterior.MaterialAtual(pasta,default));
        File.WriteAllText(Path.Combine(pasta,"matriz-evidencias.json"),"{}");
        File.WriteAllText(Path.Combine(pasta,"auditoria-final.json"),"{}");
        Assert.False(anterior.MaterialAtual(pasta,default));
    }

    [Fact]
    public void Retorno_nao_herda_confirma_ou_apaga_os_outros_ids()
    {
        JsonObject Resposta(JsonObject referencia,string[] ids,bool concluir) =>
            Json(new {id_execucao=Execucao,dados_sha256=Sha,referencia_sha256=referencia["referencia_sha256"]!.ToString(),
                itens=ids.Select(id=>new {id,registro_lido=true,auditado=concluir,original_reaberto=true,
                    evidencia="Vista da peça "+id,recorte="Página do desenho "+id,
                    correcao=id=="a"?"Retificar a divergência.":"",objecao=""})});
        var inicial=Referencia(Ids);
        var antes=RespostaDoLote.Aplicar(Execucao,null,inicial,Resposta(inicial,Ids,false));
        var guardado=antes["itens"]![0]!.DeepClone();
        var depois=Referencia("b","c","d","e");
        Assert.Throws<InvalidDataException>(()=>RespostaDoLote.Aplicar(Execucao,antes,depois,Resposta(inicial,Ids,false)));
        var parcial=RespostaDoLote.Aplicar(Execucao,antes,depois,Resposta(depois,Ids[1..],true));
        Assert.True(JsonNode.DeepEquals(guardado,parcial["itens"]![0]));
        Assert.Equal("a",parcial["correcoes"]![0]!["id"]!.ToString());
        Assert.Equal("pendente",parcial["situacao"]!.ToString());
        Assert.Equal(4,parcial["lotes"]![0]!["provas_sha256"]!.AsObject().Count);
        Assert.Null(parcial["revisao_integral"]);
    }

    [Fact]
    public void Recalculo_sem_envio_preserva_as_tentativas_e_usa_so_a_ordem_atual_em_sessao_nova()
    {
        using var pasta=Ambiente.PastaDeTeste("auditoria-recalculo");
        var antigo=Sessao(pasta);
        var limites=new LimitesDaAuditoria();
        limites.Enviado("0.inicial",Ids);
        var estado=Estado();
        File.WriteAllText(Path.Combine(pasta,"prioridades.json"),"{\"a\":1}");
        Assert.Empty(Escolher(antigo,pasta,estado,limites.PorId));
        Assert.True(limites.Recalcular());
        var fila=PendentesDoLoteOriginal(estado,"b",limites.PorId,new HashSet<string>(),Ids);
        Assert.Equal(["b","c","d","e"],fila);
        estado["trabalho"]=new JsonArray("b","c","e","f");
        var final=PendentesDoLoteOriginal(estado,"b",limites.PorId,new HashSet<string>(),fila);
        Assert.Equal(["b","c","e"],final);
        Assert.Equal(1,limites.ProximaVez("0.subconjunto"));
        Assert.All(Ids,id=>Assert.Equal(1,limites.PorId[id]));
        limites.Enviado("0.subconjunto",final);
        Assert.All(final,id=>Assert.Equal(2,limites.PorId[id]));
        Assert.Empty(PendentesDoLoteOriginal(estado,"b",limites.PorId,new HashSet<string>(),final));
        Assert.Equal(["f"],SelecionarLoteDisponivel(estado,limites.PorId,Perfil.Modelo,dirigida:true));
        Assert.False(limites.PodeEnviar("0.outra",final));
        Assert.Equal(1,limites.PorId["a"]);
        Assert.Equal(1,limites.PorId["d"]);
    }

    [Fact]
    public void Concorrencia_recorrente_tem_limite_proprio_sem_descontar_tentativa()
    {
        var limites=new LimitesDaAuditoria();
        Assert.True(limites.Recalcular());
        Assert.True(limites.Recalcular());
        Assert.False(limites.Recalcular());
        Assert.Empty(limites.PorId);
        Assert.Equal(1,limites.ProximaVez("0.inicial"));
        limites.Enviado("0.inicial",Ids);
        Assert.True(limites.Recalcular());
        Assert.Equal(2,limites.ProximaVez("0.inicial"));
        limites.Enviado("0.inicial",Ids);
        Assert.False(limites.PodeEnviar("0.inicial",Ids));
        Assert.False(limites.PodeEnviar("0.subconjunto",["a"]));
    }

    [Fact]
    public void Resposta_invalida_rejeitada_na_segunda_vez_conserva_as_provas_e_a_fila_dos_demais()
    {
        var inicial=Referencia(Ids);
        JsonObject Linha(string id,bool confirmar)=>Json(new{id,registro_lido=true,auditado=confirmar,
            original_reaberto=true,evidencia="Leitura do ID "+id,recorte="Recorte da planta",
            correcao=id=="a"?"Rever o registro.":"",objecao=""});
        var resposta=Json(new{id_execucao=Execucao,dados_sha256=Sha,
            referencia_sha256=inicial["referencia_sha256"]!.ToString(),itens=Ids.Select(id=>Linha(id,false))});
        var anterior=RespostaDoLote.Aplicar(Execucao,null,inicial,resposta);
        var guardado=anterior.DeepClone();
        var seg=Referencia(Ids[1..]);
        resposta["itens"]=new JsonArray(Ids[1..].Select(id=>Linha(id,true)).ToArray());
        resposta["referencia_sha256"]=seg["referencia_sha256"]!.ToString();
        resposta["itens"]![2]!["recorte"]="";
        Assert.Throws<InvalidDataException>(()=>RespostaDoLote.Aplicar(Execucao,anterior,seg,resposta));
        Assert.True(JsonNode.DeepEquals(guardado,anterior));
        var vezes=Vezes();
        foreach(var id in Ids[1..]) vezes[id]=2;
        var estado=Estado();
        Assert.Equal(["f"],SelecionarLoteDisponivel(estado,vezes,Perfil.Modelo,dirigida:true));
        estado["trabalho"]=new JsonArray("b","c","d","e");
        estado["reavaliar"]=new JsonArray("g","h");
        Assert.Equal(["g","h"],SelecionarLoteDisponivel(estado,vezes,Perfil.Modelo,dirigida:true));
        estado["reavaliar"]=new JsonArray();
        estado["correcoes_pendentes"]=new JsonArray("a");
        Assert.Equal(["a"],DevolucoesNaoBloqueadas(estado));
        Assert.Empty(SelecionarLoteDisponivel(estado,vezes,Perfil.Modelo,dirigida:true));
    }

    [Fact]
    public void Parecer_de_cada_item_independe_do_visto_global()
    {
        var texto=PedidoDoLote("Kit",Execucao,["a"],false,"",true,true,true);
        Assert.Contains("por item",texto);
        Assert.Contains("releitura",texto);
        Assert.Contains("sem resposta conclusiva",texto);
        Assert.Contains("correcao",texto);
        Assert.Contains("Não escreva arquivos",texto);
    }
}
