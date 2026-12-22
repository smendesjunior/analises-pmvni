using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using static Pmvni.Agentes.OrquestradorAnalise;

namespace Pmvni.Agentes.Testes;

public class RecibosDaFilaTestes
{
    const string E = "execucao-ficticia";
    static readonly PerfilDoPlugin Perfil = new("modelo-teste", "medium");
    static JsonObject Ler(string pasta, string nome) => JsonNode.Parse(File.ReadAllText(Path.Combine(pasta,nome)))!.AsObject();

    [Fact]
    public void Auxiliares_de_G6_nao_substituem_a_ficha_nem_seus_arquivos()
    {
        using var pasta = Ambiente.PastaDeTeste("recibo-g6");
        var id = Guid.NewGuid().ToString("D");
        RegistrarSessaoDireta(pasta,E,"grupo-06",id,Perfil);
        foreach (var auxiliar in new[] { "grupo-06-arredondamentos", "grupo-06-celulas" })
        {
            var outra = Guid.NewGuid().ToString("D");
            Assert.Equal(auxiliar,RetornoDaFila("grupo-06",false,auxiliar));
            RegistrarSessaoDaFila(pasta,E,"grupo-06",outra,Perfil,false,auxiliar);
            RegistrarSessaoDaFila(pasta,E,"grupo-06",outra,Perfil,false,auxiliar);
            Assert.Throws<InvalidDataException>(()=>RegistrarSessaoDireta(pasta,E,"grupo-06",outra,Perfil));
            Assert.Throws<InvalidDataException>(()=>RegistrarSessaoDaFila(pasta,E,"grupo-06",id,Perfil,false,auxiliar));
            Assert.Throws<InvalidDataException>(()=>RegistrarSessaoDaFila(pasta,E,"grupo-05",outra,Perfil,false,auxiliar));
        }
        var recibo = RecibosParaRetomada(pasta,E);
        Assert.Equal(3,Ler(pasta,"sessoes-editor.json")["sessoes"]!.AsArray().Count);
        Assert.Single(recibo!["sessoes"]!.AsArray());
        var ficha = new JsonObject
        {
            ["id_execucao"]=E, ["id"]=6, ["auditoria"]="pendente", ["sessao_agente"]=id,
            ["secoes"]=new JsonArray(new JsonObject { ["numero"]=8 }), ["achados"]=new JsonArray()
        };
        var g = ficha.DeepClone().AsObject();
        g["modelo"]=Perfil.Modelo;
        g["esforco"]=Perfil.Esforco;
        g["perfil_efetivo"]=new JsonObject
        {
            ["modelo"]=Perfil.Modelo, ["esforco"]=Perfil.Esforco, ["situacao"]="confirmado",
            ["origem"]="editor_exec", ["funcao"]="grupo-06", ["sessao"]=id, ["fonte"]="simulacao"
        };
        var matriz = new JsonObject { ["id_execucao"]=E, ["grupos"]=new JsonArray(g) };
        Assert.Equal(id,SessaoParaConcluirGrupo(matriz,ficha,recibo,E,6,Perfil));
        Assert.Equal("grupo-06",RetornoDaFila("grupo-06",false,null));
        Assert.Throws<InvalidDataException>(()=>RetornoDaFila("grupo-06",true,null));
        Assert.Throws<InvalidDataException>(()=>RetornoDaFila("grupo-06",false,"../fora"));
    }

    [Fact]
    public void Inventario_antigo_e_novo_preservam_a_sessao_tecnica_de_G1()
    {
        using var pasta = Ambiente.PastaDeTeste("recibo-inventario");
        var ficha = Guid.NewGuid().ToString("D");
        var antigo = Guid.NewGuid().ToString("D");
        RegistrarSessaoDireta(pasta,E,"grupo-01",ficha,Perfil);
        RegistrarSessaoDireta(pasta,E,"grupo-01",antigo,Perfil);
        var arquivo=Path.Combine(pasta,"inventariadores-ia.json");
        File.WriteAllText(arquivo,JsonSerializer.Serialize(new { id_execucao=E, sessoes=new[] {antigo} }));
        var nome = RetornoDaFila("grupo-01",true,null);
        Assert.Equal("inventario-ia",nome);
        RegistrarSessaoDaFila(pasta,E,"grupo-01",Guid.NewGuid().ToString("D"),Perfil,false,nome);
        Assert.Equal(ficha,UltimaSessaoDoGrupo(RecibosParaRetomada(pasta,E),E,1,Perfil));
        File.WriteAllText(arquivo,"""{"id_execucao":"outra","sessoes":[]}""");
        Assert.Null(RecibosParaRetomada(pasta,E));
        Assert.Null(RecibosParaRetomada(pasta,"outra"));
    }

    [Theory]
    [InlineData(1,false,true)]
    [InlineData(0,true,true)]
    [InlineData(1,true,false)]
    [InlineData(1,false,false)]
    public void Erro_guarda_uuid_e_saldo_observado_sem_atestar_a_sessao(int codigo,bool divergente,bool medido)
    {
        using var pasta = Ambiente.PastaDeTeste("recibo-falha");
        var original = Guid.NewGuid().ToString("D");
        var recebido = Guid.NewGuid().ToString("D");
        RegistrarSessaoDireta(pasta,E,"grupo-06",original,Perfil);
        var anterior=File.ReadAllText(Path.Combine(pasta,"sessoes-editor.json"));
        var tentativa=new TentativaDaFila();
        tentativa.Observar(JsonSerializer.Serialize(new {type="thread.started",thread_id=recebido}));
        if (medido)
        {
            tentativa.Observar("""{"type":"turn.completed","usage":{"input_tokens":210,"output_tokens":31,"cached_input_tokens":12}}""");
            tentativa.Observar("""{"type":"turn.completed","usage":{"input_tokens":325,"output_tokens":46,"cached_input_tokens":50}}""");
        }
        tentativa.Observar("""{"type":"turn.completed","usage":{"input_tokens":"345","output_tokens":46}}""");
        var retomada=divergente?original:null;
        Assert.Throws<InvalidDataException>(()=>ConferirRetomada(retomada,tentativa.Id,codigo,"grupo-06"));
        tentativa.RegistrarFalha(pasta,E,"grupo-06",Perfil,retomada,codigo,null,false);
        var falha=Assert.Single(Ler(pasta,"sessoes-falhas-editor.json")["falhas"]!.AsArray())!;
        Assert.Equal(recebido,falha["id"]!.ToString());
        Assert.Equal(retomada,falha["retomada"]?.ToString());
        Assert.Equal(codigo,falha["codigo"]!.GetValue<int>());
        Assert.Equal(Perfil.Modelo,falha["modelo_solicitado"]!.ToString());
        if (medido)
            Assert.Equal(new TokensDaSessao(325,46,50),TokensDaSessao.Ler(falha["saldo_observado"]?.AsObject()));
        else Assert.Null(falha["saldo_observado"]);
        Assert.Equal(anterior,File.ReadAllText(Path.Combine(pasta,"sessoes-editor.json")));
        Assert.Equal(original,UltimaSessaoDoGrupo(RecibosParaRetomada(pasta,E),E,6,Perfil));
    }

    [Fact]
    public void Retomada_cancelada_nao_apaga_uma_assinatura_anterior_nem_duplica_saldo()
    {
        using var pasta=Ambiente.PastaDeTeste("cancelamento-fila");
        var id=Guid.NewGuid().ToString("D");
        RegistrarSessaoDireta(pasta,E,"grupo-06",id,Perfil);
        var tentativa=new TentativaDaFila();
        tentativa.Observar(JsonSerializer.Serialize(new {type="thread.started",thread_id=id}));
        tentativa.RegistrarFalha(pasta,E,"grupo-06",Perfil,id,null,null,true);
        Assert.Equal("cancelada",Assert.Single(Ler(pasta,"sessoes-falhas-editor.json")["falhas"]!.AsArray())!["situacao"]!.ToString());
        Assert.Single(Ler(pasta,"sessoes-editor.json")["sessoes"]!.AsArray());
        Assert.Equal(id,UltimaSessaoDoGrupo(RecibosParaRetomada(pasta,E),E,6,Perfil));
    }

    [Fact]
    public void Sessao_interrompida_conta_uma_vez_no_diario_sem_assinar_ficha()
    {
        using var pasta=Ambiente.PastaDeTeste("falha-diario");
        using var diario=new DiarioAnaliseChatGpt(pasta,"simulacao",_=>{});
        diario.IniciarFilaDireta();
        var id=Guid.NewGuid().ToString("D");
        var tentativa=new TentativaDaFila();
        void Linha(string s)
        {
            tentativa.Observar(s);
            diario.Linha(s,false,tentativa.Id);
        }
        Linha(JsonSerializer.Serialize(new {type="thread.started",thread_id=id}));
        Linha("""{"type":"turn.completed","usage":{"input_tokens":120,"output_tokens":7,"cached_input_tokens":50}}""");
        Linha("""{"type":"turn.completed","usage":{"input_tokens":220,"output_tokens":11,"cached_input_tokens":73}}""");
        tentativa.RegistrarFalha(pasta,E,"grupo-06",Perfil,null,1,"grupo-06-celulas",false);
        diario.Encerrar("interrompida",null);
        var consumo=Assert.Single(DiarioAnaliseChatGpt.Listar(Path.Combine(pasta,DiarioAnaliseChatGpt.Pasta))).Consumo;
        Assert.Single(consumo.FilaDireta!.Sessoes);
        var medido=consumo.UsoDaSessao();
        Assert.Equal(220,medido.Entrada);
        Assert.Equal(11,medido.Saida);
        Assert.Equal(73,medido.CacheLido);
        Assert.False(consumo.ContagemDaFilaConfirmada());
        Assert.False(File.Exists(Path.Combine(pasta,"sessoes-editor.json")));
        Assert.False(File.Exists(Path.Combine(pasta,"sessoes-capa-editor.json")));
        Assert.Null(RecibosParaRetomada(pasta,E));
        var falha=Assert.Single(Ler(pasta,"sessoes-falhas-editor.json")["falhas"]!.AsArray())!;
        Assert.Equal("grupo-06-celulas",falha["auxiliar"]!.ToString());
        Assert.Equal(new TokensDaSessao(220,11,73),TokensDaSessao.Ler(falha["saldo_observado"]?.AsObject()));
    }

    [Fact]
    public void A_falha_nao_herda_o_consumo_de_outro_uuid_nem_mescla_execucoes()
    {
        using var pasta=Ambiente.PastaDeTeste("falha-consumo");
        var tentativa=new TentativaDaFila();
        tentativa.Observar(JsonSerializer.Serialize(new {type="thread.started",thread_id=Guid.NewGuid().ToString("D")}));
        tentativa.Observar(JsonSerializer.Serialize(new {type="turn.completed",thread_id=Guid.NewGuid().ToString("D"),
            usage=new {input_tokens=42,output_tokens=10}}));
        tentativa.RegistrarFalha(pasta,E,"capa",Perfil,null,1,null,false);
        var arquivo=Path.Combine(pasta,"sessoes-falhas-editor.json");
        var antes=File.ReadAllText(arquivo);
        Assert.Null(Assert.Single(Ler(pasta,"sessoes-falhas-editor.json")["falhas"]!.AsArray())!["saldo_observado"]);
        Assert.Throws<InvalidDataException>(()=>tentativa.RegistrarFalha(pasta,"outra","capa",Perfil,null,1,null,false));
        Assert.Equal(antes,File.ReadAllText(arquivo));
    }

    [Theory]
    [InlineData("""{"grupo":6,"secoes":2,"conferido":true,"perfil_efetivo":"confirmado","faltam_secoes":[]}""",true)]
    [InlineData("""{"grupo":6,"registrado":true,"conferido":true,"perfil_efetivo":"confirmado"}""",true)]
    [InlineData("""{}""",false)]
    [InlineData("""{"grupo":6,"registrado":true,"perfil_efetivo":"confirmado"}""",false)]
    [InlineData("""{"grupo":6,"conferido":true,"perfil_efetivo":"nao_confirmado"}""",false)]
    [InlineData("""{"grupo":6,"conferido":true,"perfil_efetivo":"confirmado","registrado":false}""",false)]
    [InlineData("""{"grupo":6,"conferido":true,"perfil_efetivo":"confirmado","registrado":null}""",false)]
    [InlineData("""{"grupo":6,"conferido":"true","perfil_efetivo":"confirmado"}""",false)]
    [InlineData("""{"grupo":6,"conferido":false,"perfil_efetivo":"confirmado"}""",false)]
    [InlineData("""{"grupo":6,"conferido":true,"perfil_efetivo":"confirmado","faltam_secoes":[8]}""",false)]
    [InlineData("""{"grupo":1,"conferido":true,"perfil_efetivo":"confirmado"}""",false)]
    public void Reconhece_o_contrato_de_registro_do_gerador(string json,bool esperado) =>
        Assert.Equal(esperado,FichaConfirmadaNaFila(JsonNode.Parse(json)!.AsObject(),6));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Encerramento_de_erro_preserva_entrega_confirmada_e_substitui_em_andamento(bool concluida)
    {
        using var pasta=Ambiente.PastaDeTeste("pendencia-fila");
        var resposta=Path.Combine(pasta,"resposta.md");
        var hash=new string('a',64);
        GravarConferenciaEditor(pasta,E,concluida,concluida?hash:"",concluida?"":"Em andamento.");
        var anterior=File.ReadAllText(Path.Combine(pasta,"conferencia-editor.json"));
        var erro=new IOException(@"C:\pasta\anexo-particular.pdf");
        Assert.True(FalhaTratavelDaFila(erro));
        Assert.False(FalhaTratavelDaFila(new OperationCanceledException()));
        var motivo=MotivoDaInterrupcao(erro);
        GravarInterrupcaoDaFila(pasta,E,resposta,motivo);
        Assert.DoesNotContain("anexo-particular",File.ReadAllText(resposta));
        var c=Ler(pasta,"conferencia-editor.json");
        if (concluida) Assert.Equal(anterior,File.ReadAllText(Path.Combine(pasta,"conferencia-editor.json")));
        else
        {
            Assert.False(c["ok"]!.GetValue<bool>());
            Assert.Equal(motivo,c["motivo"]!.ToString());
            Assert.DoesNotContain("Em andamento",motivo);
        }
    }

    [Fact]
    public void A_falha_de_uma_saida_nao_bloqueia_a_outra_nem_apaga_a_versao_parcial()
    {
        using var pasta=Ambiente.PastaDeTeste("falha-escrita-fila");
        var resposta=Path.Combine(pasta,"resposta.md");
        var conferencia=Path.Combine(pasta,"conferencia-editor.json");
        Directory.CreateDirectory(resposta);
        GravarInterrupcaoDaFila(pasta,E,resposta,"Gravação interrompida.");
        Assert.Equal("Gravação interrompida.",Ler(pasta,"conferencia-editor.json")["motivo"]!.ToString());
        var outra=Path.Combine(pasta,"outra.md");
        GravarConferenciaEditor(pasta,E,false,new string('e',64),"Entrega parcial disponível.");
        var antes=File.ReadAllText(conferencia);
        GravarInterrupcaoDaFila(pasta,E,outra,"Aviso posterior.");
        Assert.Equal(antes,File.ReadAllText(conferencia));
        Assert.Equal("Aviso posterior.",File.ReadAllText(outra));
        GravarConferenciaEditor(pasta,"anterior",false,"","Em andamento.");
        antes=File.ReadAllText(conferencia);
        GravarInterrupcaoDaFila(pasta,E,outra,"Outro diagnóstico.");
        Assert.Equal(antes,File.ReadAllText(conferencia));
        Assert.Equal("Outro diagnóstico.",File.ReadAllText(outra));
        Assert.Empty(Directory.EnumerateFiles(pasta,"*.tmp"));
    }

    [Fact]
    public void Falhas_de_dados_e_permissoes_sao_tratadas_sem_engolir_cancelamento()
    {
        foreach (var erro in new Exception[] {new InvalidDataException("Dados divergentes."), new JsonException(),
            new UnauthorizedAccessException(), new IOException(), new InvalidOperationException(), new ArgumentException()})
        {
            Assert.True(FalhaTratavelDaFila(erro));
            Assert.False(string.IsNullOrWhiteSpace(MotivoDaInterrupcao(erro)));
        }
        Assert.False(FalhaTratavelDaFila(new OperationCanceledException()));
        Assert.False(FalhaTratavelDaFila(new OutOfMemoryException()));
    }
}
