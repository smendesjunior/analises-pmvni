using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class ParecerDeAuditoriaTestes
{
    const string Execucao = "prova-ficticia";
    const string Auditoria = "auditoria-final.json";
    const string Conferencia = "conferencia.json";
    const string Matriz = "matriz-evidencias.json";
    static readonly string[] Ids = ["I1", "I2"];
    static string Hash(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
    static JsonObject Json(object o) => JsonSerializer.SerializeToNode(o)!.AsObject();
    static JsonObject Ler(string pasta, string nome) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, nome)))!.AsObject();
    static void Gravar(string pasta, string nome, object obj) =>
        File.WriteAllText(Path.Combine(pasta, nome), JsonSerializer.Serialize(obj));
    static MonitorAnaliseChatGpt Monitor(string pasta) => OrquestradorAnalise.LerMonitorChatGpt(pasta, []);

    static string Preparar(string pasta)
    {
        File.WriteAllText(Path.Combine(pasta, "id-execucao.txt"), Execucao);
        Gravar(pasta, "dados.json", new { itens = Ids.Select(id => new { id, situacao = "ATENDE" }) });
        var hash = Hash(File.ReadAllText(Path.Combine(pasta, "dados.json")));
        Gravar(pasta, Matriz, new { id_execucao = Execucao, grupos = Array.Empty<object>() });
        var itens = Ids.Select(id => new
        {
            id,
            auditado = true,
            evidencia = "Medição " + id,
            original_reaberto = false,
            recorte = "Planta nº 2 — " + id
        }).ToArray();
        Gravar(pasta, Conferencia, new { id_execucao = Execucao, itens });
        Gravar(pasta, Auditoria, new
        {
            id_execucao = Execucao,
            situacao = "concluida",
            itens,
            revisao_integral = new { id_execucao = Execucao, situacao = "concluida", dados_sha256 = hash },
            section_audit = Enumerable.Range(1, 28).Select(numero => new { numero, estado = "VERIFICADA", evidencia = "Vista " + numero }),
            controles_28 = Enumerable.Range(1, 8).Select(numero => new { id = "C" + numero, numero, estado = "VERIFICADO", evidencia = "Cota " + numero })
        });
        Assert.True(Monitor(pasta).Revisao.Integral);
        return hash;
    }

    static JsonObject BuscarLote(string hash, string referencia, params string[] ids)
    {
        var lote = Json(new { ids, dados_sha256 = hash, referencia_sha256 = referencia });
        var resposta = Json(new
        {
            id_execucao = Execucao,
            dados_sha256 = hash,
            referencia_sha256 = referencia,
            itens = ids.Select(id => new
            {
                id,
                registro_lido = true,
                auditado = true,
                evidencia = "Medição " + id,
                original_reaberto = false,
                recorte = "Planta nº 2 — " + id,
                correcao = "",
                objecao = ""
            })
        });
        return RespostaDoLote.Aplicar(Execucao, null, lote, resposta);
    }

    static JsonObject Marco(string hash,bool comBase=true)
    {
        var itens=Ids.ToDictionary(i=>i,Hash);
        return Json(new{
            id_execucao=Execucao,
            marcos=new{id_execucao=Execucao,dados_sha256=hash,itens,blocos=new{},itens_forma=itens,provas=itens},
            versao=new{dados_sha256=hash,comparada=comBase,alterados=Array.Empty<string>()}
        });
    }

    [Fact]
    public void Prioridade_de_um_item_nao_invalida_os_demais_e_nao_herda_a_referencia_antiga()
    {
        using var p=Ambiente.PastaDeTeste("prioridades-monitor");
        var hash=Preparar(p);
        var resultado=Marco(hash);
        Gravar(p,"marcos.json",resultado["marcos"]!);
        Gravar(p,"prioridades.json",new{I1=3,I2=2});
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(p,Execucao,resultado);
        Assert.Equal(2,Monitor(p).Auditoria.Feitos);
        Gravar(p,"prioridades.json",new{I2=2,I1=3});
        Assert.Equal(2,Monitor(p).Auditoria.Feitos);
        Gravar(p,"prioridades.json",new{I2=2,I1=2});
        Assert.Equal(1,Monitor(p).Auditoria.Feitos);
        Gravar(p,"prioridades.json",new{I2=2});
        Assert.Equal(1,Monitor(p).Auditoria.Feitos);
        Gravar(p,"prioridades.json",new{I1=3,I2=2});
        Assert.Equal(2,Monitor(p).Auditoria.Feitos);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reabertura_so_de_secao_exige_o_hash_exato_da_prova_vigente(bool comBase)
    {
        using var p=Ambiente.PastaDeTeste("reabertura-secao-monitor");
        var hash=Preparar(p);
        var m=Ler(p,Matriz);
        m["auditoria_reaberta"]=Json(new{em="agora",secoes=new[]{2},itens=Array.Empty<string>()});
        Gravar(p,Matriz,m);
        var resultado=Marco(hash,comBase);
        if(comBase)Gravar(p,"marcos.json",resultado["marcos"]!);
        var esperado=Hash("prova correta");
        resultado["marcos"]!["secoes_reabertura"]=new JsonObject{["2"]=esperado};
        var a=Ler(p,Auditoria);
        a["secoes_reconferidas"]=new JsonObject{["2"]=Hash("outra referência")};
        Gravar(p,Auditoria,a);
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(p,Execucao,resultado);
        Assert.False(Monitor(p).Revisao.Integral);
        Assert.Equal(27,Monitor(p).Revisao.Secoes);
        a["secoes_reconferidas"]!["2"]=esperado;
        Gravar(p,Auditoria,a);
        Assert.True(Monitor(p).Revisao.Integral);
        Assert.Equal(28,Monitor(p).Revisao.Secoes);
        a["section_audit"]![1]!["evidencia"]="Outra leitura";
        Gravar(p,Auditoria,a);
        Assert.False(Monitor(p).Revisao.Integral);
        Assert.Equal(2,Monitor(p).Auditoria.Feitos);
    }

    [Fact]
    public void Troca_de_prova_em_uma_das_duas_secoes_reconferidas_mantem_a_outra()
    {
        using var p=Ambiente.PastaDeTeste("provas-secoes-distintas");
        var hash=Preparar(p);
        var m=Ler(p,Matriz);
        m["auditoria_reaberta"]=Json(new{em="agora",secoes=new[]{2,28},itens=Array.Empty<string>()});
        Gravar(p,Matriz,m);
        var resultado=Marco(hash,false);
        var referencias=new JsonObject{["2"]=Hash("a"),["28"]=Hash("b")};
        resultado["marcos"]!["secoes_reabertura"]=referencias;
        var a=Ler(p,Auditoria);
        a["secoes_reconferidas"]=referencias.DeepClone();
        Gravar(p,Auditoria,a);
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(p,Execucao,resultado);
        Assert.True(Monitor(p).Revisao.Integral);
        a["controles_28"]![0]!["evidencia"]="Outra cota.";
        Gravar(p,Auditoria,a);
        Assert.False(Monitor(p).Revisao.Integral);
        Assert.Equal(27,Monitor(p).Revisao.Secoes);
        a["secoes_reconferidas"]!["2"]=Hash("outra");
        Gravar(p,Auditoria,a);
        Assert.Equal(26,Monitor(p).Revisao.Secoes);
    }

    [Fact]
    public void Recibo_assinado_atual_tem_precedencia_sobre_parcial_de_versao_anterior()
    {
        using var p=Ambiente.PastaDeTeste("parcial-residual-monitor");
        var hash=Preparar(p);
        var a=Ler(p,Auditoria);
        var resultado=Marco(hash);
        Gravar(p,"marcos.json",resultado["marcos"]!);
        var antigo=BuscarLote(Hash("versao anterior"),Hash("referencia anterior"),"I1")["lotes"]![0]!.AsObject();
        antigo["prova_sha256"]=Hash("prova da versão anterior");
        antigo.Remove("provas_sha256");
        a["itens"]![0]!["lote_parcial"]=antigo.DeepClone();
        var referencia=Hash(JsonSerializer.Serialize(new object[]{Execucao,hash,new[]{new[]{"I1",Hash("I1")}}}));
        a["lotes"]=BuscarLote(hash,referencia,"I1")["lotes"]!.DeepClone();
        Gravar(p,Auditoria,a);
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(p,Execucao,resultado);
        Assert.Equal(2,Monitor(p).Auditoria.Feitos);
        a["lotes"]![0]!["provas_sha256"]!["I1"]=Hash("trocada");
        Gravar(p,Auditoria,a);
        Assert.Equal(1,Monitor(p).Auditoria.Feitos);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Recibo_anterior_a_mudanca_de_prioridade_ou_reabertura_com_os_mesmos_bytes(bool prioridade)
    {
        using var p=Ambiente.PastaDeTeste("parcial-rodada-antiga");
        var hash=Preparar(p);
        var a=Ler(p,Auditoria);
        var resultado=Marco(hash,prioridade);
        string Referencia(params string[] partes)=>Hash(JsonSerializer.Serialize(new object[]{Execucao,hash,new[]{partes}}));
        var parcial=BuscarLote(hash,Referencia("I1",Hash("I1")),"I1")["lotes"]![0]!.DeepClone().AsObject();
        parcial["prova_sha256"]=Hash("leitura da rodada anterior");
        parcial.Remove("provas_sha256");
        a["itens"]![0]!["lote_parcial"]=parcial;
        string nova;
        if(prioridade)
        {
            Gravar(p,"marcos.json",resultado["marcos"]!);
            resultado["marcos"]!["itens"]!["I1"]=Hash("nova");
            resultado["versao"]!["alterados"]=new JsonArray("I1");
            nova=Referencia("I1",Hash("nova"));
        }
        else
        {
            var m=Ler(p,Matriz);
            m["auditoria_reaberta"]=Json(new{em="depois",itens=new[]{"I1"}});
            Gravar(p,Matriz,m);
            resultado["marcos"]!["reabertura"]=Json(new{I1=Hash("rodada")});
            nova=Referencia("I1", Hash("I1"), Hash("rodada"));
        }
        a["lotes"]=BuscarLote(hash,nova,"I1")["lotes"]!.DeepClone();
        Gravar(p,Auditoria,a);
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(p,Execucao,resultado);
        Assert.Equal(2,Monitor(p).Auditoria.Feitos);
        parcial["referencia_sha256"]=Hash("sem origem");
        Gravar(p,Auditoria,a);
        Assert.Equal(1,Monitor(p).Auditoria.Feitos);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Parcial_sem_origem_comprovada_diante_de_lote_atual_mantem_a_divergencia(bool comBaseAtualizada)
    {
        using var p=Ambiente.PastaDeTeste("parcial-sem-origem");
        var hash=Preparar(p);
        var a=Ler(p,Auditoria);
        var resultado=Marco(hash,comBaseAtualizada);
        string Referencia(string item)=>Hash(JsonSerializer.Serialize(new object[]{Execucao,hash,new[]{new[]{"I1",item}}}));
        var parcial=BuscarLote(hash,Referencia(Hash("prioridade anterior")),"I1")["lotes"]![0]!.DeepClone().AsObject();
        parcial["prova_sha256"]=parcial["provas_sha256"]!["I1"]!.DeepClone();
        parcial.Remove("provas_sha256");
        a["itens"]![0]!["lote_parcial"]=parcial;
        a["lotes"]=BuscarLote(hash,Referencia(Hash("I1")),"I1")["lotes"]!.DeepClone();
        if(comBaseAtualizada)Gravar(p,"marcos.json",resultado["marcos"]!);
        Gravar(p,Auditoria,a);
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(p,Execucao,resultado);
        Assert.Equal(1,Monitor(p).Auditoria.Feitos);
        Assert.False(Monitor(p).Revisao.Integral);
        a["itens"]![0]!.AsObject().Remove("lote_parcial");
        Gravar(p,Auditoria,a);
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(p,Execucao,resultado);
        Assert.Equal(2,Monitor(p).Auditoria.Feitos);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void Ordem_das_chaves_da_prova_respeita_o_modo_do_conferidor_e_nao_dispensa_mudanca_de_fonte(bool? ordenar)
    {
        using var p=Ambiente.PastaDeTeste("ordem-da-prova");
        var hash=Preparar(p);
        var resultado=Marco(hash);
        if(ordenar.HasValue)resultado["marcos"]!["provas_ordenadas"]=ordenar.Value;
        Gravar(p,"marcos.json",resultado["marcos"]!);
        var a=Ler(p,Auditoria);
        var prova=a["itens"]![0]!.AsObject();
        prova["fonte"]=Json(new{arquivo="A",pagina=3});
        Gravar(p,Auditoria,a);
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(p,Execucao,resultado);
        var registro=Ler(p,Path.Combine("monitor-editor","referencias-do-lote.json"));
        Assert.Equal(ordenar==true,registro["provas_ordenadas"]!.GetValue<bool>());
        Assert.Equal(2,Monitor(p).Auditoria.Feitos);
        prova["fonte"]=Json(new{pagina=3,arquivo="A"});
        Gravar(p,Auditoria,a);
        Assert.Equal(ordenar==true?2:1,Monitor(p).Auditoria.Feitos);
        prova["fonte"]!["pagina"]=4;
        Gravar(p,Auditoria,a);
        Assert.Equal(1,Monitor(p).Auditoria.Feitos);
    }

    [Fact]
    public void Oito_ids_nao_escondem_numeracao_invalida()
    {
        using var pasta = Ambiente.PastaDeTeste("auditoria-controles");
        Preparar(pasta);
        var a = Ler(pasta, Auditoria);
        var controles = a["controles_28"]!.AsArray();
        foreach (var invalido in new[] { 2, 0, 9 })
        {
            controles[0]!["numero"] = invalido;
            Gravar(pasta, Auditoria, a);
            Assert.False(Monitor(pasta).Revisao.Integral);
        }
        foreach (var controle in controles) controle!.AsObject().Remove("numero");
        Gravar(pasta, Auditoria, a);
        Assert.True(Monitor(pasta).Revisao.Integral);
    }

    [Theory]
    [InlineData("evidencia")]
    [InlineData("recorte")]
    [InlineData("original_reaberto")]
    public void Prova_de_lote_posteriormente_editada_perde_apenas_um_visto(string campo)
    {
        using var pasta = Ambiente.PastaDeTeste("auditoria-lote");
        var hash = Preparar(pasta);
        var a = BuscarLote(hash, new string('a', 64), Ids);
        Assert.Equal("0c598ddfbbfa7616118c6fd413e326a6e2e1a3dea237c5353c48b68211280497",
            a["lotes"]![0]!["provas_sha256"]!["I1"]!.ToString());
        Gravar(pasta, Auditoria, a);
        Assert.Equal(2, Monitor(pasta).Auditoria.Feitos);
        var c = Ler(pasta, Conferencia);
        foreach (var documento in new[] { a, c })
            documento["itens"]![0]![campo] = campo == "original_reaberto" ? JsonValue.Create(true) : JsonValue.Create("Outra vista");
        Gravar(pasta, Auditoria, a);
        Gravar(pasta, Conferencia, c);
        Assert.Equal(1, Monitor(pasta).Auditoria.Feitos);
    }

    [Fact]
    public void Fila_por_secao_exige_prova_de_resposta_e_aceita_o_vizinho_de_um_lote_parcial()
    {
        using var pasta = Ambiente.PastaDeTeste("auditoria-parcial");
        var hash = Preparar(pasta);
        Gravar(pasta, "entrada-editor.json", new { leitura_por_secao_ia = true, leitura_dirigida_ia = true });
        Assert.Equal(0, Monitor(pasta).Auditoria.Feitos);
        var a = Ler(pasta, Auditoria);
        var parcial = BuscarLote(hash, Hash("A"), Ids)["lotes"]![0]!.DeepClone().AsObject();
        parcial["prova_sha256"] = parcial["provas_sha256"]!["I1"]!.DeepClone();
        parcial.Remove("provas_sha256");
        a["itens"]![0]!["lote_parcial"] = parcial;
        Gravar(pasta, Auditoria, a);
        Assert.Equal(1, Monitor(pasta).Auditoria.Feitos);
        a["lotes"] = BuscarLote(hash, Hash("B"), "I2")["lotes"]!.DeepClone();
        Gravar(pasta, Auditoria, a);
        Assert.True(Monitor(pasta).Revisao.Integral);
        parcial["prova_sha256"] = Hash("modificada");
        Gravar(pasta, Auditoria, a);
        Assert.Equal(1, Monitor(pasta).Auditoria.Feitos);
        a["itens"]![0]!["lote_parcial"] = "incompleto";
        Gravar(pasta, Auditoria, a);
        Assert.Equal(1, Monitor(pasta).Auditoria.Feitos);
    }

    [Fact]
    public void Reabertura_legada_usa_a_conferencia_ate_arquivamento_e_recusa_secao_invalida()
    {
        using var pasta = Ambiente.PastaDeTeste("auditoria-legada");
        Preparar(pasta);
        var c = Ler(pasta, Conferencia);
        var m = Ler(pasta, Matriz);
        var rodada = Json(new { itens = new[] { "I1" }, secoes = new[] { 2 } });
        c["auditoria"] = Json(new { situacao = "reaberta", reabrir = rodada });
        Gravar(pasta, Conferencia, c);
        Assert.Equal(1, Monitor(pasta).Auditoria.Feitos);
        m["ultima_reabertura_concluida"] = rodada;
        Gravar(pasta, Matriz, m);
        Assert.True(Monitor(pasta).Revisao.Integral);
        m["auditoria_reaberta"] = Json(new { itens = Array.Empty<string>(), secoes = new object?[] { 2, null, 29 } });
        Gravar(pasta, Matriz, m);
        Assert.False(Monitor(pasta).Revisao.Integral);
    }

    [Fact]
    public void Reabertura_ativa_sobrevive_a_troca_para_pendente_e_exige_referencia_da_rodada()
    {
        using var pasta = Ambiente.PastaDeTeste("auditoria-rodada");
        var hash = Preparar(pasta);
        var a = Ler(pasta, Auditoria);
        a["situacao"] = "pendente";
        Gravar(pasta, Auditoria, a);
        var matriz = Ler(pasta, Matriz);
        matriz["auditoria_reaberta"] = Json(new { em = "ontem", itens = new[] { "I1" }, secoes = new[] { 2 } });
        Gravar(pasta, Matriz, matriz);
        Assert.Equal(1, Monitor(pasta).Auditoria.Feitos);
        var chave = Hash("rodada");
        var marcos = new
        {
            id_execucao = Execucao,
            dados_sha256 = hash,
            itens = Ids.ToDictionary(i => i, Hash),
            blocos = new { },
            reabertura = new { I1 = chave }
        };
        var resultado = Json(new
        {
            id_execucao = Execucao,
            marcos,
            versao = new { dados_sha256 = hash, comparada = false, alterados = Array.Empty<string>() }
        });
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(pasta, Execucao, resultado);
        var lotes = new JsonArray();
        foreach (var atual in new[] { false, true, false, true })
        {
            string[] par = atual ? ["I1", Hash("I1"), chave] : ["I1", Hash("I1")];
            var referencia = Hash(JsonSerializer.Serialize(new object[] { Execucao, hash, new[] { par } }));
            var recebido = BuscarLote(hash, referencia, "I1");
            lotes.Add(recebido["lotes"]![0]!.DeepClone());
            a["lotes"] = lotes.DeepClone();
            Gravar(pasta, Auditoria, a);
            Assert.Equal(atual ? 2 : 1, Monitor(pasta).Auditoria.Feitos);
        }
        matriz["auditoria_reaberta"]!["em"] = "hoje";
        Gravar(pasta, Matriz, matriz);
        Assert.Equal(1, Monitor(pasta).Auditoria.Feitos);
    }

    [Fact]
    public void Mesmo_texto_com_outra_prova_exige_renovacao_e_mantem_demais_itens()
    {
        using var pasta = Ambiente.PastaDeTeste("auditoria-mesmo-texto");
        var hash = Preparar(pasta);
        var itens = Ids.ToDictionary(i => i, Hash);
        var marcos = Json(new
        {
            id_execucao = Execucao,
            dados_sha256 = hash,
            blocos = new { },
            itens,
            itens_forma = itens,
            provas = new { I1 = Hash("antes"), I2 = Hash("conservada") }
        });
        Gravar(pasta, "marcos.json", marcos);
        marcos["provas"]!["I1"] = Hash("depois");
        var resultado = Json(new
        {
            id_execucao = Execucao,
            marcos,
            versao = new
            {
                dados_sha256 = hash,
                comparada = true,
                alterados = new[] { "I1" },
                provas_alteradas = new[] { "I1" }
            }
        });
        OrquestradorAnalise.RegistrarReferenciasDoMonitor(pasta, Execucao, resultado);
        Assert.Equal(1, Monitor(pasta).Auditoria.Feitos);
        var a = Ler(pasta, Auditoria);
        a["itens"]![1]!["evidencia"] = "Alterada após a leitura";
        Gravar(pasta, Auditoria, a);
        Assert.Equal(0, Monitor(pasta).Auditoria.Feitos);
    }

    [Fact]
    public void Apresentacao_legada_nao_dispensa_prova_de_fonte_ou_reabertura_diferente()
    {
        using var pasta = Ambiente.PastaDeTeste("auditoria-legada-forma");
        var hash = Preparar(pasta);
        var itens = Ids.ToDictionary(i => i, Hash);
        Gravar(pasta, "marcos.json", new { id_execucao = Execucao, dados_sha256 = Hash("antes"), blocos = new { }, itens });
        var marcos = new
        {
            id_execucao = Execucao, dados_sha256 = hash, blocos = new { },
            itens = new { I1 = Hash("mais um espaço"), I2 = Hash("I2") }, itens_forma = itens, provas = itens
        };
        var resultado = Json(new
        {
            id_execucao = Execucao, marcos,
            versao = new { dados_sha256 = hash, comparada = true, alterados = Array.Empty<string>(), somente_forma = new[] { "I1" } }
        });
        var c = Ler(pasta, Conferencia);
        var a = Ler(pasta, Auditoria);
        c["itens"]![0]!["recorte"] = Json(new { x = 1, y = 2 });
        a["itens"]![0]!["recorte"] = Json(new { y = 2, x = 1 });
        Gravar(pasta, Conferencia, c);
        foreach (var campo in new[] { "recorte", "fonte", "original_reaberto" })
        {
            if (campo == "fonte") a["itens"]![0]!["fonte"] = "Outra fonte";
            if (campo == "original_reaberto")
            {
                a["itens"]![0]!.AsObject().Remove("fonte");
                a["itens"]![0]!["original_reaberto"] = true;
            }
            Gravar(pasta, Auditoria, a);
            OrquestradorAnalise.RegistrarReferenciasDoMonitor(pasta, Execucao, resultado);
            Assert.Equal(campo == "recorte" ? 2 : 1, Monitor(pasta).Auditoria.Feitos);
        }
    }

    [Fact]
    public void Exclusao_sem_destino_bloqueia_fechamento_e_consolidacao_justificada_preserva_vistos()
    {
        using var pasta = Ambiente.PastaDeTeste("auditoria-menos");
        Preparar(pasta);
        var c = Ler(pasta, Conferencia);
        c["itens"]!.AsArray().Add(Json(new { id = "I3" }));
        Gravar(pasta, Conferencia, c);
        Assert.False(Monitor(pasta).Revisao.Integral);
        c["correspondencia_ids"] = Json(new { I3 = new { principal = "I2", motivo = "Mesma ocorrência" } });
        Gravar(pasta, Conferencia, c);
        Assert.True(Monitor(pasta).Revisao.Integral);
    }

    [Theory]
    [InlineData("correcoes")]
    [InlineData("correcoes_necessarias")]
    public void Correcao_ativa_nao_e_superada_pelo_visto_anterior(string campo)
    {
        using var pasta = Ambiente.PastaDeTeste("auditoria-ativa");
        Preparar(pasta);
        var a = Ler(pasta, Auditoria);
        a[campo] = new JsonArray(Json(new { id = "I1", texto = "Rever medição" }));
        Gravar(pasta, Auditoria, a);
        Assert.Equal(1, Monitor(pasta).Auditoria.Feitos);
        a[campo]![0]!["id"] = "I3";
        Gravar(pasta, Auditoria, a);
        Assert.False(Monitor(pasta).Revisao.Integral);
        a[campo]![0]!["situacao"] = "resolvida";
        Gravar(pasta, Auditoria, a);
        Assert.True(Monitor(pasta).Revisao.Integral);
    }
}
