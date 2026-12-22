using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class RespostaDoLoteTestes
{
    const string Execucao = "ensaio";
    static JsonObject Referencia() => new()
    {
        ["ids"] = new JsonArray("I1", "I2"), ["dados_sha256"] = new string('a', 64),
        ["referencia_sha256"] = new string('b', 64)
    };
    static JsonObject Item(string id) => new()
    {
        ["id"] = id, ["registro_lido"] = true, ["auditado"] = true, ["evidencia"] = "Peça de teste, folha 2.",
        ["original_reaberto"] = true, ["recorte"] = "ficticio.png", ["correcao"] = "", ["objecao"] = ""
    };
    static JsonObject Resposta() => new()
    {
        ["id_execucao"] = Execucao, ["dados_sha256"] = new string('a', 64), ["referencia_sha256"] = new string('b', 64),
        ["itens"] = new JsonArray(Item("I1"), Item("I2"))
    };

    [Theory]
    [InlineData(true, false, "")]
    [InlineData(true, true, "—")]
    [InlineData(false, true, "Aguardando a imagem.")]
    public void Leitura_incompleta_preserva_a_prova_e_o_comprovante_anterior(bool parcial, bool lido, string texto)
    {
        static void Pendente(JsonNode item, bool lido, string texto)
        {
            item["auditado"]=false;
            item["registro_lido"]=lido;
            item["original_reaberto"]=false;
            item["recorte"]="";
            item["evidencia"]=texto;
        }
        var inicial=Resposta();
        if(parcial)Pendente(inicial["itens"]![1]!,false,"");
        var antes=RespostaDoLote.Aplicar(Execucao,null,Referencia(),inicial);
        var nova=Resposta();
        Pendente(nova["itens"]![0]!,lido,texto);
        nova["itens"]![1]!["evidencia"]="Novo recorte conferido na folha 3.";
        var atual=RespostaDoLote.Aplicar(Execucao,antes,Referencia(),nova);
        Assert.Equal("pendente",atual["situacao"]?.ToString());
        Assert.True(JsonNode.DeepEquals(antes["itens"]![0],atual["itens"]![0]));
        Assert.True(JsonNode.DeepEquals(antes["lotes"],atual["lotes"]));
        Assert.NotNull(atual["itens"]![1]!["lote_parcial"]);
        Assert.Equal(nova["itens"]![1]!["evidencia"]?.ToString(),atual["itens"]![1]!["evidencia"]?.ToString());
    }

    [Fact]
    public void Exame_com_objecao_nao_reaproveita_visto_nem_duplica_a_mesma_ressalva()
    {
        var anterior=RespostaDoLote.Aplicar(Execucao,null,Referencia(),Resposta());
        anterior["correcoes"]=JsonNode.Parse("""[{"id":"I1","texto":"Corrigir altura.","classe":"tecnica"},{"id":"I1","texto":"Rever área."}]""");
        var nova=Resposta();
        nova["itens"]![0]!["auditado"]=false;
        nova["itens"]![0]!["objecao"]="Corrigir altura.";
        var atual=RespostaDoLote.Aplicar(Execucao,anterior,Referencia(),nova);
        Assert.False(atual["itens"]![0]!["auditado"]!.GetValue<bool>());
        Assert.Equal("Rever área.",Assert.Single(atual["correcoes"]!.AsArray())!["texto"]!.ToString());
        Assert.Equal("tecnica",Assert.Single(atual["objecoes_registradas"]!.AsArray())!["classe"]!.ToString());
    }

    [Fact]
    public void Formulario_recusa_ids_repetidos_e_referencia_ambigua_antes_da_chamada()
    {
        var r=Referencia();
        r["ids"]![1]="I1";
        Assert.Throws<InvalidDataException>(()=>RespostaDoLote.Esquema(Execucao,r));
        r=Referencia();r["inesperado"]=true;
        Assert.Throws<InvalidDataException>(()=>RespostaDoLote.Esquema(Execucao,r));
    }

    [Fact]
    public void exige_todas_as_chaves_e_nao_aceita_visto_ou_sessao_do_modelo()
    {
        var e = RespostaDoLote.Esquema();
        var i = e["properties"]!["itens"]!["items"]!;
        foreach (var (esquema, valor) in new (JsonNode, JsonObject)[] { (e, Resposta()), (i, Item("I1")) })
        {
            Assert.False(esquema["additionalProperties"]!.GetValue<bool>());
            Assert.Equal(valor.Select(x => x.Key).Order(), esquema["properties"]!.AsObject().Select(x => x.Key).Order());
            Assert.Equal(valor.Select(x => x.Key).Order(), esquema["required"]!.AsArray().Select(x => x!.GetValue<string>()).Order());
        }
        foreach (var termo in new[] { "registro_lido", "original_reaberto", "dados_sha256", "referencia_sha256", "objecao" })
            Assert.Contains(termo, RespostaDoLote.Orientacao());
    }

    [Fact]
    public void preserva_outros_itens_e_secoes_retira_o_visto_e_aplica_apenas_a_resposta()
    {
        var existente = JsonNode.Parse("""
            {"id_execucao":"ensaio","situacao":"concluida","sessao_agente":"antiga","revisao_integral":{"situacao":"concluida"},
             "itens":[{"id":"I3","auditado":true,"evidencia":"Prova preservada"},{"id":"I1","auditado":false,"grupo":7}],
             "section_audit":[{"numero":1}],"controles_28":[{"id":"A"}],"lotes":[{"numero":1}],
             "correcoes":[{"id":"I3","texto":"Outra","classe":"tecnica"},{"id":"I1","texto":"Sanada"}],
             "objecoes_registradas":[{"item":"I1","motivo":"Sanada"}],"limitacoes":["Preservar"]}
            """)!.AsObject();
        var antes = existente.DeepClone();
        var resp = Resposta();
        var segundo = resp["itens"]![1]!;
        segundo["auditado"] = false;
        segundo["correcao"] = "Rever a conta na peça 2.";
        segundo["objecao"] = "Ressalva pendente.";
        var referencia = Referencia();
        var r = RespostaDoLote.Aplicar(Execucao, existente, referencia, resp);
        Assert.True(JsonNode.DeepEquals(antes, existente));
        Assert.Equal("pendente", r["situacao"]!.GetValue<string>());
        Assert.False(r.ContainsKey("revisao_integral"));
        Assert.False(r.ContainsKey("sessao_agente"));
        foreach (var k in new[] { "section_audit", "controles_28", "limitacoes" })
            Assert.True(JsonNode.DeepEquals(existente[k], r[k]));
        Assert.True(JsonNode.DeepEquals(existente["itens"]![0], r["itens"]![0]));
        Assert.Equal(7, r["itens"]![1]!["grupo"]!.GetValue<int>());
        Assert.True(r["itens"]![1]!["auditado"]!.GetValue<bool>());
        Assert.False(r["itens"]![2]!["auditado"]!.GetValue<bool>());
        Assert.Equal("I2", r["correcoes"]![1]!["id"]!.GetValue<string>());
        Assert.Equal("Rever a conta na peça 2.", r["correcoes"]![1]!["texto"]!.GetValue<string>());
        Assert.Equal("Ressalva pendente.", r["objecoes_registradas"]![0]!["texto"]!.GetValue<string>());
        var recebido = r["lotes"]![1]!.DeepClone().AsObject();
        Assert.Equal(2, recebido["provas_sha256"]!.AsObject().Count);
        foreach (var id in new[] { "I1", "I2" })
        {
            var registro = r["itens"]!.AsArray().Single(i => i!["id"]!.GetValue<string>() == id);
            Assert.Equal(RespostaDoLote.AssinaturaDaProva(registro, referencia["referencia_sha256"]!.GetValue<string>()),
                recebido["provas_sha256"]![id]!.GetValue<string>());
        }
        recebido.Remove("provas_sha256");
        Assert.True(JsonNode.DeepEquals(referencia, recebido));
        referencia["ids"]![0] = "outra";
        segundo["evidencia"] = "trocada";
        Assert.Equal("I1", r["lotes"]![1]!["ids"]![0]!.GetValue<string>());
        Assert.NotEqual("trocada", r["itens"]![2]!["evidencia"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Não consegui localizar a prova nesta sessão.")]
    public void sem_leitura_mantem_a_pendencia_e_nao_grava_referencia_de_lote_completo(string justificativa)
    {
        var resp = Resposta();
        var primeiro = resp["itens"]![0]!;
        primeiro["registro_lido"] = false;
        primeiro["auditado"] = false;
        primeiro["original_reaberto"] = false;
        primeiro["recorte"] = "";
        primeiro["evidencia"] = justificativa;
        var r = RespostaDoLote.Aplicar(Execucao, null, Referencia(), resp);
        Assert.False(r["itens"]![0]!["auditado"]!.GetValue<bool>());
        Assert.True(r["itens"]![1]!["auditado"]!.GetValue<bool>());
        Assert.Empty(r["lotes"] as JsonArray ?? []);
        Assert.Null(r["itens"]![0]!["lote_parcial"]);
        Assert.Equal(RespostaDoLote.AssinaturaDaProva(r["itens"]![1], new string('b', 64)),
            r["itens"]![1]!["lote_parcial"]!["prova_sha256"]!.GetValue<string>());
        Assert.Equal("pendente", r["situacao"]!.GetValue<string>());
    }

    [Fact]
    public void reabertura_preserva_pendencias_anteriores_sem_fingir_que_a_leitura_bastou()
    {
        var existente = JsonNode.Parse("""
            {"id_execucao":"ensaio","situacao":"reaberta","reabrir":{"itens":["I1","I3"],"secoes":[4,8]},
              "itens":[{"id":"I3","auditado":false}],"perfil_efetivo":{"situacao":"confirmado"},
              "correcoes_necessarias":[{"item":"I1","motivo":"Rever dimensões."}],
              "objecoes_registradas":[{"id":"I1","texto":"Confrontar a planta."}]}
            """)!.AsObject();
        var resp = Resposta();
        var primeiro = resp["itens"]![0]!;
        primeiro["auditado"] = false;
        primeiro["original_reaberto"] = false;
        primeiro["recorte"] = "";
        primeiro["evidencia"] = "Ainda falta abrir a imagem.";
        var r = RespostaDoLote.Aplicar(Execucao, existente, Referencia(), resp);
        Assert.False(r.ContainsKey("perfil_efetivo"));
        Assert.Equal("pendente", r["situacao"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(existente["itens"]![0], r["itens"]![0]));
        foreach (var k in new[] { "reabrir", "correcoes_necessarias", "objecoes_registradas" })
            Assert.True(JsonNode.DeepEquals(existente[k], r[k]));
        Assert.Empty(r["lotes"] as JsonArray ?? []);
    }

    [Fact]
    public void nao_exige_recorte_em_leitura_do_registro_quando_o_auditor_dispensa_original()
    {
        var resp = Resposta();
        var primeiro = resp["itens"]![0]!;
        primeiro["original_reaberto"] = false;
        primeiro["recorte"] = "";
        var r = RespostaDoLote.Aplicar(Execucao, null, Referencia(), resp);
        Assert.False(r["itens"]![0]!["original_reaberto"]!.GetValue<bool>());
        Assert.True(r["itens"]![0]!["auditado"]!.GetValue<bool>());
        Assert.Equal("", r["itens"]![0]!["recorte"]!.GetValue<string>());
        Assert.Single(r["lotes"]!.AsArray());
        Assert.Equal(Execucao, r["id_execucao"]!.GetValue<string>());
        Assert.False(r.ContainsKey("section_audit") || r.ContainsKey("controles_28") || r.ContainsKey("revisao_integral"));
    }

    [Fact]
    public void nao_duplica_ressalva_ou_perde_metadados_de_uma_correcao_reiterada()
    {
        var antigo = JsonNode.Parse("""
            {"id_execucao":"ensaio","correcoes":[{"item":"I1","motivo":"Rever conta.","classe":"teste"}],
             "objecoes_registradas":[{"id":"I1","texto":"Confrontar a planta.","origem":"teste"}]}
            """)!.AsObject();
        var resp = Resposta();
        var primeiro = resp["itens"]![0]!;
        primeiro["auditado"] = false;
        primeiro["correcao"] = "Rever conta.";
        primeiro["objecao"] = "Confrontar a planta.";
        var r = RespostaDoLote.Aplicar(Execucao, antigo, Referencia(), resp);
        foreach (var k in new[] { "correcoes", "objecoes_registradas" })
            Assert.True(JsonNode.DeepEquals(antigo[k], r[k]));
    }

    [Fact]
    public void recusa_referencia_ilegivel_extra_ou_lote_fora_do_limite()
    {
        foreach (var hash in new[] { "", "invalido", new string('z', 64) })
        {
            var (referencia, resp) = (Referencia(), Resposta());
            referencia["dados_sha256"] = hash;
            resp["dados_sha256"] = hash;
            Assert.Throws<InvalidDataException>(() => RespostaDoLote.Aplicar(Execucao, null, referencia, resp));
        }
        var extra = Referencia();
        extra["situacao"] = "concluida";
        Assert.Throws<InvalidDataException>(() => RespostaDoLote.Aplicar(Execucao, null, extra, Resposta()));
        foreach (var n in new[] { 0, 16 })
        {
            var (referencia, resp) = (Referencia(), Resposta());
            referencia["ids"] = new JsonArray(Enumerable.Range(1, n).Select(i => (JsonNode)$"I{i}").ToArray());
            resp["itens"] = new JsonArray(Enumerable.Range(1, n).Select(i => (JsonNode)Item($"I{i}")).ToArray());
            Assert.Throws<InvalidDataException>(() => RespostaDoLote.Aplicar(Execucao, null, referencia, resp));
        }
    }

    [Fact]
    public void recusa_identidade_versao_ou_prova_incoerente_sem_mutar_a_origem()
    {
        var antigo = new JsonObject { ["id_execucao"] = Execucao };
        var desvios = new Action<JsonObject>[]
        {
            r => r["id_execucao"] = "outra", r => r["dados_sha256"] = new string('c',64),
            r => r["referencia_sha256"] = new string('a',64), r => r["situacao"] = "concluida",
            r => r["itens"]![0]!["id"] = "I2", r => r["itens"]![0]!["id"] = "I9",
            r => r["itens"] = new JsonArray(Item("I2"), Item("I1")),
            r => r["itens"]!.AsArray().RemoveAt(0), r => r["itens"]![0]!["auditado"] = "true",
            r => r["itens"]![0]!["registro_lido"] = false, r => r["itens"]![0]!["evidencia"] = "—",
            r => r["itens"]![0]!["recorte"] = "", r => r["itens"]![0]!["correcao"] = "Ainda incorreto",
            r => r["itens"]![0]!["objecao"] = "Dúvida", r => r["itens"]![1]!["revisao_integral"] = true
        };
        foreach (var desvio in desvios)
        {
            var resp = Resposta();
            desvio(resp);
            Assert.Throws<InvalidDataException>(() => RespostaDoLote.Aplicar(Execucao, antigo, Referencia(), resp));
            Assert.Single(antigo);
        }
        antigo["id_execucao"] = "anterior";
        Assert.Throws<InvalidDataException>(() => RespostaDoLote.Aplicar(Execucao, antigo, Referencia(), Resposta()));
    }
}
