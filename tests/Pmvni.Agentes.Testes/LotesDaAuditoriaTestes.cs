using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class LotesDaAuditoriaTestes
{
    static JsonObject Estado(string[]? trabalho = null, string[]? objecoes = null, string[]? reavaliar = null,
        string[]? correcoes = null)
    {
        trabalho ??= [];
        objecoes ??= [];
        reavaliar ??= [];
        correcoes ??= [];
        string[] pendencias = [.. objecoes, .. correcoes, .. trabalho];
        return JsonSerializer.SerializeToNode(new
        {
            id_execucao = "ensaio", ok = false, pronto_para_gerar = false,
            total = Math.Max(31, pendencias.Length), com_prova = Math.Max(31, pendencias.Length) - pendencias.Length,
            pendencias, trabalho, objecoes, reavaliar, correcoes_pendentes = correcoes,
            grupos = Array.Empty<int>(), controles = Array.Empty<int>(), secoes = Array.Empty<int>(),
            reservas = Array.Empty<string>(), consolidacao = Array.Empty<int>(), sem_vinculo = Array.Empty<string>(),
            versao = new { dados_sha256 = new string('a', 64) },
            revisao = new { situacao = "pendente", vinculada = true, selo_atual = false },
            impedimentos = new[] { "auditoria_pendente", "revisao_ausente" },
            proxima_acao = pendencias.Length > 0 ? "conferir_lote" : "fechar_versao"
        })!.AsObject();
    }

    [Fact]
    public void Troca_de_marcos_exige_conferencia_integral_da_mesma_versao_mesmo_quando_falta_gerar()
    {
        var estado = Estado();
        var hash = new string('a',64);
        estado["marcos"] = new JsonObject { ["id_execucao"] = "ensaio", ["dados_sha256"] = hash };
        estado["original_nao_reaberto"] = new JsonArray();
        bool Atualizar() => OrquestradorAnalise.PodeAtualizarMarcos(estado,"ensaio",hash);
        Assert.False(Atualizar());
        estado["impedimentos"] = new JsonArray();
        estado["revisao"]!["situacao"] = "concluida";
        estado["revisao"]!["selo_atual"] = true;
        estado["pronto_para_gerar"] = true;
        estado["proxima_acao"] = "sincronizar_gerador";
        Assert.True(Atualizar());
        Assert.False(OrquestradorAnalise.PodeAtualizarMarcos(estado,"outra",hash));
        Assert.False(OrquestradorAnalise.PodeAtualizarMarcos(estado,"ensaio",new string('b',64)));
        estado["pendencias"] = new JsonArray("uma");
        Assert.False(Atualizar());
        estado["pendencias"] = new JsonArray();
        estado["original_nao_reaberto"] = new JsonArray("um");
        Assert.False(Atualizar());
    }

    [Fact]
    public void Nao_deslocar_a_base_quando_a_ressalva_e_de_outra_versao()
    {
        var estado = Estado(correcoes:["a"],reavaliar:["a"]);
        estado["duplicados"] = new JsonArray();
        Assert.False(OrquestradorAnalise.ApenasDevolucoesAtuais(estado));
        estado["reavaliar"] = new JsonArray();
        Assert.True(OrquestradorAnalise.ApenasDevolucoesAtuais(estado));
        estado["trabalho"] = new JsonArray("b");
        Assert.False(OrquestradorAnalise.ApenasDevolucoesAtuais(estado));
        estado["trabalho"] = new JsonArray();
        estado["pendencias"] = new JsonArray("b");
        Assert.False(OrquestradorAnalise.ApenasDevolucoesAtuais(estado));
    }

    [Fact]
    public void So_aguarda_exame_ja_devolvido_ao_grupo_ainda_pendente_e_revisitado()
    {
        var e = Estado(["a","b","c","d"]);
        e["proxima_acao"] = "conferir_grupos";
        e["total"] = 4;
        e["grupos"] = new JsonArray(1,2,4);
        var lista = JsonNode.Parse("""[{"id":"a","grupo":1},{"id":"b","grupo":2},{"id":"c","grupo":3},{"id":"d","grupo":4}]""")!.AsArray();
        var revisados = new HashSet<int> {1,3,4};
        var provas = new JsonArray(lista.Select(x => (JsonNode)new JsonObject {["id"]=x!["id"]!.ToString(),
            ["auditado"]=x["id"]!.ToString()=="d", ["evidencia"]="prova"}).ToArray());
        var aguardar = OrquestradorAnalise.AguardarResponsaveis(e,lista,provas,revisados);
        Assert.Equal(["a"],aguardar.ToArray());
        Assert.Equal(["b","c","d"], OrquestradorAnalise.SelecionarLoteDisponivel(e,new Dictionary<string,int>(),"gpt-6.1-terra",aguardar));
        provas.RemoveAt(3);
        Assert.Empty(OrquestradorAnalise.AguardarResponsaveis(e,lista,provas,revisados));
    }

    [Fact]
    public void Fechamento_conserva_o_exame_anterior_e_nao_transfere_visto()
    {
        var sha = new string('a',64);
        var baseAnterior = JsonNode.Parse("""
            {"id_execucao":"e","situacao":"pendente","sessao_agente":"s",
             "itens":[{"id":"A","auditado":true,"evidencia":"achado","recorte":{"p":1}}],
             "lotes":[{"ids":["A"],"provas_sha256":{"A":"assinatura"}}],
             "correcoes":[{"id":"A","texto":"antes"}]}
            """)!.AsObject();
        var atual = baseAnterior.DeepClone().AsObject();
        bool Aceita() => OrquestradorAnalise.FechamentoPreservado(baseAnterior,atual,"e",sha);
        atual["section_audit"] = new JsonArray();
        atual["correcoes"]!.AsArray().Add(new JsonObject { ["id"]="A",["texto"]="novidade" });
        Assert.True(Aceita());
        atual["revisao_integral"] = new JsonObject { ["id_execucao"]="e", ["situacao"]="concluida", ["dados_sha256"]=sha };
        Assert.False(Aceita());
        atual["situacao"]="concluida";
        Assert.True(Aceita());
        Assert.False(OrquestradorAnalise.FechamentoPreservado(baseAnterior,atual,"outra",sha));
        Assert.False(OrquestradorAnalise.FechamentoPreservado(baseAnterior,atual,"e",new string('b',64)));
        Assert.False(OrquestradorAnalise.FechamentoPreservado(null,atual,"e",sha));
        Assert.False(OrquestradorAnalise.FechamentoPreservado(baseAnterior,null,"e",sha));
        foreach (var campo in new[] {"itens","lotes","correcoes","sessao_agente","id_execucao","revisao_integral"})
        {
            var invalida = atual.DeepClone().AsObject();
            invalida.Remove(campo);
            Assert.False(OrquestradorAnalise.FechamentoPreservado(baseAnterior,invalida,"e",sha));
        }
        atual["lotes"]![0]!["provas_sha256"]!["A"]="trocada";
        Assert.False(Aceita());
        atual["lotes"]=baseAnterior["lotes"]!.DeepClone();
        atual["itens"]![0]!["recorte"]!["p"]=2;
        Assert.False(Aceita());
    }

    [Fact]
    public void Todos_os_itens_com_recibos_individuais_tambem_podem_ser_preservados()
    {
        var sha=new string('e',64);
        var baseAnterior = JsonNode.Parse("""{"id_execucao":"e","itens":[{"id":"A","auditado":true,"evidencia":"peça"}]}""")!.AsObject();
        var anterior=baseAnterior["itens"]![0]!;
        bool Aceita()
        {
            var atual=baseAnterior.DeepClone().AsObject();
            atual["situacao"]="pendente";
            return OrquestradorAnalise.FechamentoPreservado(baseAnterior,atual,"e",sha);
        }
        Assert.False(Aceita());
        anterior["original_reaberto"]=true;
        anterior["recorte"]="prancha 1";
        anterior["lote_parcial"]=new JsonObject { ["ids"]=new JsonArray("A"), ["dados_sha256"]=sha,
            ["referencia_sha256"]=sha, ["prova_sha256"]=RespostaDoLote.AssinaturaDaProva(anterior,sha) };
        Assert.True(Aceita());
        anterior["lote_parcial"]!["ids"]=new JsonArray("B");
        Assert.False(Aceita());
        anterior["lote_parcial"]!["ids"]=new JsonArray("A");
        var outra=new string('d',64);
        var baseComparada=new JsonObject { ["id_execucao"]="e",["dados_sha256"]=sha, ["itens"]=new JsonObject {["A"]=sha} };
        var versao=new JsonObject { ["comparada"]=true,["dados_sha256"]=outra,["somente_forma"]=new JsonArray("A"),
            ["alterados"]=new JsonArray(),["provas_alteradas"]=new JsonArray(),["removidos"]=new JsonArray() };
        var reformatada=baseAnterior.DeepClone().AsObject();
        reformatada["situacao"]="concluida";
        reformatada["revisao_integral"]=new JsonObject {["id_execucao"]="e",["situacao"]="concluida",["dados_sha256"]=outra};
        bool Mantem()=>OrquestradorAnalise.FechamentoPreservado(baseAnterior,reformatada,"e",outra,versao,baseComparada);
        Assert.False(OrquestradorAnalise.FechamentoPreservado(baseAnterior,reformatada,"e",outra));
        Assert.True(Mantem());
        foreach (var k in new[]{"alterados","provas_alteradas","removidos"})
        {
            versao[k]=new JsonArray("A");
            Assert.False(Mantem());
            versao[k]=new JsonArray();
        }
        baseComparada["id_execucao"]="estranha";
        Assert.False(Mantem());
        anterior["lote_parcial"]!["prova_sha256"]="!";
        Assert.False(Aceita());
    }

    [Fact]
    public void Revisao_parcial_exige_ocorrencias_das_secoes_e_dos_responsaveis_corretos()
    {
        var lote=Estado(["A"]);
        lote["total"]=1;
        lote["com_prova"]=0;
        lote["grupos"]=new JsonArray(1);
        lote["proxima_acao"]="conferir_grupos";
        lote["duplicados"]=new JsonArray();
        var etapas=JsonNode.Parse("""{"id_execucao":"ensaio","fluxo_editor":1,"confirmados":14,"perfis_a_conferir":[],"pendencias":{"1":["ficha não conferida"]}}""")!.AsObject();
        var catalogo=JsonNode.Parse("""[{"id":"A","grupo_dono":1,"secoes":[1,2]}]""")!.AsArray();
        var conferencia=JsonNode.Parse("""{"id_execucao":"ensaio","itens":[{"id":"A","grupo":1,"secao":2,"evidencia":"Fonte"}]}""")!.AsObject();
        bool Aceita()=>OrquestradorAnalise.PodeAuditarParcialPorSecao(lote,etapas,conferencia,catalogo,"ensaio");
        var item=conferencia["itens"]![0]!;
        Assert.True(Aceita());
        item["secao"]=3;
        Assert.False(Aceita());
        item["secao"]=2;
        item["grupo"]=5;
        Assert.False(Aceita());
        item["grupo"]=1;
        item["id"]="B";
        Assert.False(Aceita());
        item["id"]="A";
        item["evidencia"]="...";
        Assert.False(Aceita());
        item["evidencia"]="fonte";
        Assert.True(Aceita());
        catalogo.Add(catalogo[0]!.DeepClone());
        Assert.False(Aceita());
    }

    [Fact]
    public void Conferencia_parcial_nao_autoriza_mudar_itens_ou_visto()
    {
        var anterior = JsonNode.Parse("""{"id_execucao":"id","situacao":"pendente","itens":[{"id":"a","auditado":false}],"correcoes":[{"id":"a","texto":"fonte"}]}""")!.AsObject();
        var atual = anterior.DeepClone().AsObject();
        bool Aceita() => OrquestradorAnalise.RegistroParcialPreservado(anterior,atual,"id");
        atual["section_audit"] = new JsonArray();
        Assert.True(Aceita());
        atual["revisao_integral"] = new JsonObject();
        Assert.False(Aceita());
        atual.Remove("revisao_integral");
        atual["itens"]![0]!["auditado"] = true;
        Assert.False(Aceita());
        atual["itens"]![0]!["auditado"] = false;
        atual.Remove("correcoes");
        Assert.False(Aceita());
    }

    [Fact]
    public void Nova_tabela_sem_mudanca_do_item_reabre_somente_a_objecao_relacionada_uma_vez()
    {
        var e = Estado(objecoes:["q","h","l"]);
        var feitos = new HashSet<string>();
        var itens = JsonNode.Parse("""[{"id":"q","grupo":2},{"id":"h","grupo":7},{"id":"l","grupo":8}]""")!.AsArray();
        string[] Rever() => OrquestradorAnalise.ReexaminarBlocos(e,itens,["q","h","l"],feitos);
        Assert.Empty(Rever());
        e["versao"]!["blocos"] = new JsonArray("diagrama","indices");
        Assert.Equal(["h"],Rever());
        Assert.Empty(Rever());
        e["versao"]!["blocos"] = new JsonArray("iluminacao");
        Assert.Equal(["l"],Rever());
        e["versao"]!["dados_sha256"] = new string('b',64);
        Assert.Equal(["l"],Rever());
    }

    [Fact]
    public void Devolucao_apos_lote_comum_nao_repete_exame_do_mesmo_bloco()
    {
        var estado = Estado(objecoes:["cota","indice"]);
        estado["versao"]!["blocos"] = new JsonArray("indices","diagrama");
        var feitos = new HashSet<string>();
        var itens = JsonNode.Parse("""[{"id":"cota","grupo":7},{"id":"indice","grupo":6}]""")!.AsArray();
        string[] Rever() => OrquestradorAnalise.ReexaminarBlocos(estado,itens,["cota","indice"],feitos);
        OrquestradorAnalise.AnotarReexameDaVersao(estado,["cota"],feitos);
        Assert.Equal(["indice"],Rever());
        Assert.Empty(Rever());
        estado["versao"]!["dados_sha256"] = new string('c',64);
        Assert.Equal(["cota","indice"],Rever().Order());
    }

    [Fact]
    public void Recuperacao_limitada_nao_impede_exame_dos_itens_restantes()
    {
        var ids = Enumerable.Range(1,29).Select(n=>$"I{n}").ToArray();
        var estado = Estado(ids);
        var vezes = ids.Take(15).ToDictionary(id => id,id => 2);
        vezes[ids[15]] = 1;
        Assert.Equal([ids[15]],OrquestradorAnalise.SelecionarLoteDisponivel(estado,vezes,"gpt-6.1-terra"));
        vezes[ids[15]] = 2;
        Assert.Equal(ids.Skip(16).Take(3),OrquestradorAnalise.SelecionarLoteDisponivel(estado,vezes,"gpt-6.1-terra"));
        Assert.Equal(ids.Skip(16),OrquestradorAnalise.SelecionarLoteDisponivel(estado,vezes,"gpt-6.2-sol"));
        Assert.Equal(ids.Take(15),OrquestradorAnalise.SelecionarLoteDisponivel(estado,new Dictionary<string,int>(),"gpt-6.2-sol"));
    }

    [Fact]
    public void Retomar_complementa_os_itens_devolvidos_sem_repetir_os_aceitos()
    {
        var lote = JsonNode.Parse("""{"proxima_acao":"conferir_grupos","total":2,"pendencias":["a"]}""")!.AsObject();
        var itens = JsonNode.Parse("""[{"id":"a","grupo":1},{"id":"b","grupo":7}]""")!.AsArray();
        var examinados = JsonNode.Parse("""[{"id":"a","auditado":false,"evidencia":"pendente de conferência"}]""")!.AsArray();
        Assert.Empty(OrquestradorAnalise.GruposParaComplemento(lote,itens,examinados));
        examinados.Add(JsonNode.Parse("""{"id":"b","auditado":true,"evidencia":"quadro"}"""));
        Assert.Equal([1],OrquestradorAnalise.GruposParaComplemento(lote,itens,examinados));
        examinados[1]!["id"] = "outro";
        Assert.Empty(OrquestradorAnalise.GruposParaComplemento(lote,itens,examinados));
    }

    [Fact]
    public void Devolve_correcoes_pendentes_mesmo_quando_outro_item_esgotou_a_repeticao()
    {
        var e = Estado(["sem-prova"],["objecao"],["a-rever"],["a-rever","inconsistente"]);
        Assert.Equal(["objecao","inconsistente"], OrquestradorAnalise.DevolucoesNaoBloqueadas(e));
        Assert.Empty(OrquestradorAnalise.DevolucoesNaoBloqueadas(Estado(["inicial"])));
    }

    [Fact]
    public void Auditor_pode_rever_itens_montados_sem_declarar_grupos_concluidos()
    {
        var lote = Estado(["item-a"]);
        lote["grupos"] = new JsonArray(1,5);
        lote["proxima_acao"] = "conferir_grupos";
        lote["duplicados"] = new JsonArray();
        var etapas = JsonNode.Parse("""{"fluxo_editor":1,"confirmados":13,"perfis_a_conferir":[],"pendencias":{"1":["ficha não conferida"],"5":["ficha não conferida"]}}""")!.AsObject();
        var execucao = lote["id_execucao"]!.ToString();
        etapas["id_execucao"] = execucao;
        Assert.True(OrquestradorAnalise.PodeRevisarItens(lote,etapas,execucao));
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.ProximoLote(lote));
        var primeira = OrquestradorAnalise.ProximoLote(lote,true);
        Assert.Equal(["item-a"], primeira.Itens);
        Assert.False(primeira.Fechar || primeira.Pronto);
        lote["com_prova"] = lote["total"]!.DeepClone();
        lote["trabalho"] = new JsonArray();
        lote["pendencias"] = new JsonArray();
        var volta = OrquestradorAnalise.ProximoLote(lote,true);
        Assert.False(volta.Fechar || volta.Pronto);
        Assert.Empty(volta.Itens);
        lote["reservas"] = new JsonArray("reserva");
        Assert.False(OrquestradorAnalise.PodeRevisarItens(lote,etapas,execucao));
        lote["reservas"] = new JsonArray();
        etapas["pendencias"]!["1"] = new JsonArray("sem prova");
        Assert.False(OrquestradorAnalise.PodeRevisarItens(lote,etapas,execucao));
    }

    [Fact]
    public void antecipa_os_nao_examinados_sem_gastar_o_lote_com_objecoes()
    {
        var trabalho = Enumerable.Range(1, 17).Select(n => "I" + n).ToArray();
        var estado = Estado(trabalho, ["P1", "P2"], ["P2"], ["C1"]);
        var antes = estado.ToJsonString();
        var proximo = OrquestradorAnalise.ProximoLote(estado);
        Assert.Equal(trabalho[..15], proximo.Itens);
        Assert.Empty(proximo.Objecoes);
        Assert.False(proximo.Pronto);
        Assert.False(proximo.Fechar);
        Assert.Equal(antes, estado.ToJsonString());
        Assert.Equal(trabalho[15..], OrquestradorAnalise.ProximoLote(Estado(trabalho[15..], ["P1"])).Itens);
    }

    [Fact]
    public void cinco_alterados_voltam_ao_auditor_e_divergencias_reais_voltam_ao_responsavel()
    {
        string[] ids = ["I03", "I22", "I25", "I28", "I31"];
        var estado = Estado([], ids, ids);
        estado["secoes"] = new JsonArray(3, 6, 18, 20, 25, 26, 27, 28);
        estado["controles"] = new JsonArray(8);
        var retorno = OrquestradorAnalise.ProximoLote(estado);
        Assert.Equal(ids, retorno.Itens);
        Assert.Empty(retorno.Objecoes);
        Assert.False(retorno.Fechar);
        var saldo = OrquestradorAnalise.ProximoLote(Estado([], ["I22"], [], ["I31"]));
        Assert.Equal(new[] { "I22", "I31" }, saldo.Objecoes);
        Assert.Empty(saldo.Itens);
        Assert.False(saldo.Fechar);
        Assert.False(saldo.Pronto);
    }

    [Theory]
    [InlineData("conferir_secoes_e_controles")]
    [InlineData("rever_diferencas")]
    [InlineData("fechar_versao")]
    public void pede_so_fechamento_quando_acabaram_os_ids(string acao)
    {
        var estado = Estado();
        estado["proxima_acao"] = acao;
        if (acao == "conferir_secoes_e_controles") estado["secoes"] = new JsonArray(11);
        var proximo = OrquestradorAnalise.ProximoLote(estado);
        Assert.True(proximo.Fechar);
        Assert.False(proximo.Pronto);
        Assert.Empty(proximo.Objecoes);
        Assert.Empty(proximo.Itens);
    }

    [Fact]
    public void separa_autorizacao_para_gerar_da_confirmacao_do_gerador()
    {
        var estado = Estado();
        estado["pronto_para_gerar"] = true;
        estado["revisao"] = new JsonObject { ["situacao"] = "concluida", ["selo_atual"] = true, ["vinculada"] = true };
        estado["proxima_acao"] = "sincronizar_gerador";
        estado["impedimentos"] = new JsonArray();
        var pronto = OrquestradorAnalise.ProximoLote(estado);
        Assert.True(pronto.Pronto);
        Assert.False(pronto.Fechar);
        estado["ok"] = true;
        estado["proxima_acao"] = "concluida";
        Assert.True(OrquestradorAnalise.ProximoLote(estado).Pronto);
        estado["controles"] = new JsonArray(4);
        Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.ProximoLote(estado));
    }

    [Fact]
    public void saldo_incompleto_ou_incoerente_nao_pode_fechar()
    {
        foreach (var estado in new[] { new JsonObject(), Estado(["A", "A"]), Estado([" "]), Estado(["X\nY"]),
            Estado([], [], ["ausente"]), Estado(), Estado(), Estado(), Estado() }.Select((s, i) =>
        {
            if (i == 5) s["sem_vinculo"] = new JsonArray("I01");
            if (i == 6) s["grupos"] = new JsonArray(2);
            if (i == 7) s["erro"] = "arquivo inválido";
            if (i == 8) s["com_prova"] = 0;
            return s;
        })) Assert.Throws<InvalidDataException>(() => OrquestradorAnalise.ProximoLote(estado));
    }

    [Fact]
    public void o_pedido_do_auditor_le_os_ids_exatos_e_conserva_o_historico()
    {
        var pedido = OrquestradorAnalise.PedidoDoLote("Kit de teste", "ensaio", ["I-1", "I'2"], false, "Reveja a cota.");
        foreach (var termo in new[] { "Kit de teste", "ensaio", "--id 'I-1' --id 'I''2'", "conferir-lote.mjs",
            "auditoria-final.md", "--referencia-revisao", "prioridades.json", "original_reaberto",
            "referencia_lote", "auditoria-final.json", "evidencia", "correcoes", "Reveja a cota." })
            Assert.Contains(termo, pedido);
        Assert.DoesNotContain("spawn_agent", pedido);
        Assert.DoesNotContain("--anotar-sessao", pedido);
        Assert.DoesNotContain("montar-dados.mjs", pedido);
    }

    [Fact]
    public void o_pedido_final_exige_a_versao_estavel_e_os_controles()
    {
        var pedido = OrquestradorAnalise.PedidoDoLote("Kit", "ensaio", [], true, "");
        foreach (var termo in new[] { "28", "oito", "section_audit", "controles_28", "revisao_integral",
            "dados_sha256", "pronto_para_gerar", "id_execucao", "objecoes_registradas", "PENDENTE" })
            Assert.Contains(termo, pedido);
        Assert.DoesNotContain("--id ", pedido);
    }

    [Fact]
    public void bloqueia_pedido_vazio_excedente_duplicado_ou_com_injecao_de_linha()
    {
        void Recusar(string[] ids, bool fechar = false) => Assert.ThrowsAny<ArgumentException>(
            () => OrquestradorAnalise.PedidoDoLote("Kit", "ensaio", ids, fechar, ""));
        Recusar([]);
        Recusar(["I1"], true);
        Recusar(["A", "A"]);
        Recusar(["X\nY"]);
        Recusar(Enumerable.Range(1, 16).Select(n => "I" + n).ToArray());
    }
}
