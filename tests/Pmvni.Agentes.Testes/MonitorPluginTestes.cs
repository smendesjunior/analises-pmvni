using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Agentes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class MonitorPluginTestes
{
    static void Plano(string pasta, string modelo, int quantidade)
    {
        var grupos = Enumerable.Range(1, 15).Select(id => new
        {
            id, modelo, esforco = "medium", nome = $"Grupo {id}",
            secoes = id <= 13 ? new[] { id * 2 - 1, id * 2 } : [id + 13]
        }).ToArray();
        File.WriteAllText(Path.Combine(pasta, "id-execucao.txt"), "atual");
        File.WriteAllText(Path.Combine(pasta, "grupos.json"), JsonSerializer.Serialize(grupos));
        File.WriteAllText(Path.Combine(pasta, "matriz-evidencias.json"), JsonSerializer.Serialize(new
        {
            grupos = grupos.Take(quantidade).Select(g => new
            {
                g.id, g.modelo, g.esforco, auditoria = "conferida", id_execucao = "atual",
                perfil_efetivo = new { situacao = "confirmado", modelo, g.esforco, sessao = "s", fonte = "diario" },
                secoes = g.secoes.Select(numero => new { numero, estado = "ANALISADO", evidencia = "Planta de teste" })
            })
        }));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Objecao_com_assinatura_atual_aparece_no_monitor_sem_liberar_visto(bool reaberta)
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-objecao");
        Plano(pasta, "teste", 15);
        var dados = Path.Combine(pasta,"dados.json");
        File.WriteAllText(dados,"""{"itens":[{"id":"x","situacao":"NAO_COMPROVADO"},{"id":"y","situacao":"ATENDE"}]}""");
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(dados)));
        var prova = new JsonObject {["id"]="x",["auditado"]=false,["original_reaberto"]=true,["recorte"]="Corte",["evidencia"]="Conferir medida na peça."};
        var referencia = new string('f',64);
        var assinatura = RespostaDoLote.AssinaturaDaProva(prova,referencia);
        Assert.NotNull(assinatura);
        var auditoria = new JsonObject {["id_execucao"]="atual",["situacao"]=reaberta?"reaberta":"pendente",
            ["itens"]=new JsonArray(prova),["correcoes"]=new JsonArray(new JsonObject {["id"]="x",["texto"]="Reexaminar."}),
            ["lotes"]=new JsonArray(new JsonObject {["ids"]=new JsonArray("x","y"),["dados_sha256"]=hash,
                ["referencia_sha256"]=referencia,["provas_sha256"]=new JsonObject {["x"]=assinatura}})};
        if(reaberta) auditoria["reabrir"]=new JsonObject {["itens"]=new JsonArray("y")};
        var arquivo = Path.Combine(pasta,"auditoria-final.json");
        File.WriteAllText(arquivo,auditoria.ToJsonString());
        var m=OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.Equal(1,m.Auditoria.Examinados);
        Assert.Equal(1,m.Auditoria.Devolvidos);
        Assert.Equal(0,m.Auditoria.Feitos);
        Assert.False(m.CoberturaConfirmada);
        if(reaberta)
        {
            auditoria["reabrir"]!["itens"]=new JsonArray("x");
            File.WriteAllText(arquivo,auditoria.ToJsonString());
        }
        else File.AppendAllText(dados," ");
        Assert.Equal(0,OrquestradorAnalise.LerMonitorChatGpt(pasta).Auditoria.Examinados);
    }

    [Theory]
    [InlineData("gpt-teste")]
    [InlineData("claude-teste")]
    [InlineData("gemini-teste")]
    public void Progresso_exige_plano_todos_os_grupos_auditoria_e_entrega(string modelo)
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-plano");
        var monitor = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.Null(monitor.PercentualDoFluxo(true, false));
        Assert.Equal("analisar_grupos", monitor.EtapaAtual("analisar_grupos"));
        Plano(pasta, modelo, 14);
        monitor = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.Equal(27, monitor.VerificacoesInformadas);
        Assert.Equal("analisar_grupos", monitor.EtapaAtual("analisar_grupos"));
        Assert.True(monitor.Rodadas[0].PerfilConfirmado);
        Assert.Equal("medium", monitor.Rodadas[0].Perfil.Esforco);
        Assert.False(monitor.Rodadas[14].PerfilConfirmado);
        Plano(pasta, modelo, 15);
        monitor = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.Equal(28, monitor.VerificacoesInformadas);
        Assert.Equal("auditar_relatorio", monitor.EtapaAtual("analisar_grupos"));
        // Preparo + 28 seções + 15 grupos. A revisão dos grupos e a entrega ainda estão em aberto.
        Assert.Equal(4400d / 60, monitor.PercentualDoFluxo(true, false));
        monitor = monitor with { Auditoria = new(2, 2, true) };
        Assert.InRange(monitor.PercentualDoFluxo(true, false)!.Value, 74d, 98d);
        Assert.Equal(100d, monitor.PercentualDoFluxo(true, true));
    }

    [Fact]
    public void Reabertura_e_duplicata_na_matriz_invalidam_a_copia_avulsa_e_as_secoes_sem_prova()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-reaberto");
        Plano(pasta, "teste", 2);
        var caminho = Path.Combine(pasta, "matriz-evidencias.json");
        var matriz = JsonNode.Parse(File.ReadAllText(caminho))!;
        var grupos = matriz["grupos"]!.AsArray();
        File.WriteAllText(Path.Combine(pasta, "grupo-01.json"), grupos[0]!.ToJsonString());
        File.WriteAllText(Path.Combine(pasta, "grupo-02.json"), grupos[1]!.ToJsonString());
        grupos.Add(grupos[1]!.DeepClone());
        grupos.RemoveAt(0);
        matriz["auditoria_reaberta"] = new JsonObject { ["grupos"] = new JsonArray(1) };
        File.WriteAllText(caminho, matriz.ToJsonString());
        File.WriteAllText(Path.Combine(pasta, "grupo-03.json"),
            """{"id":3,"id_execucao":"atual","secoes":[5,6],"evidencias":[""]}""");
        File.WriteAllText(Path.Combine(pasta, "grupo-04.json"),
            """{"id":4,"id_execucao":"atual","secoes":[{"numero":7,"estado":"ANALISADO","evidencia":false},{"numero":8,"estado":"ANALISADO","evidencias":[null]}]}""");
        Assert.Equal(0, OrquestradorAnalise.LerMonitorChatGpt(pasta).VerificacoesInformadas);
    }

    [Fact]
    public void Auditoria_vazia_ou_sem_prova_textual_nao_fecha()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-sem-prova");
        Plano(pasta, "teste", 15);
        foreach (var (dados, provas) in new[] { ("[]", "[]"), ("""[{"id":"a"}]""", """[{"id":"a","auditado":true,"evidencia":false}]""") })
        {
            File.WriteAllText(Path.Combine(pasta, "dados.json"), "{\"itens\":" + dados + "}");
            File.WriteAllText(Path.Combine(pasta, "auditoria-final.json"),
                "{\"id_execucao\":\"atual\",\"situacao\":\"concluida\",\"itens\":" + provas + "}");
            Assert.False(OrquestradorAnalise.LerMonitorChatGpt(pasta).Auditoria.Concluida);
        }
    }

    [Fact]
    public void Revisao_integral_separa_cobertura_do_fechamento_e_reage_a_troca_de_versao()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-versao");
        Plano(pasta, "teste", 15);
        var dados = Path.Combine(pasta, "dados.json");
        var auditoria = Path.Combine(pasta, "auditoria-final.json");
        File.WriteAllText(dados, """{"itens":[{"id":"x","situacao":"NAO_COMPROVADO"}]}""");
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(dados)));
        static object Prova(int n) => new { numero = n, estado = "ANALISADO", evidencia = "registro" };
        void Auditar(bool duplicar) => File.WriteAllText(auditoria, JsonSerializer.Serialize(new
        {
            id_execucao = "atual", situacao = "concluida",
            revisao_integral = new { id_execucao = "atual", situacao = "concluida", dados_sha256 = hash },
            itens = new[] { new { id = "x", auditado = true, evidencia = "página" } },
            section_audit = Enumerable.Range(1, 28).Select(Prova),
            controles_28 = Enumerable.Range(1, 8).Select(n => Prova(duplicar && n == 8 ? 7 : n))
        }));
        Auditar(true);
        var parcial = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.False(parcial.Revisao.Integral);
        Assert.Equal(6, parcial.Revisao.Controles);
        Assert.Equal(28, parcial.Revisao.Secoes);
        Auditar(false);
        var completo = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.True(completo.Revisao.Integral);
        Assert.Equal(1, completo.Resultados?.Comprovar);
        Assert.Equal(1, completo.Resultados?.Total);
        Assert.Equal(5900d / 60, completo.PercentualDoFluxo(true, false));
        File.AppendAllText(dados, " ");
        var desatualizado = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.False(desatualizado.Revisao.Integral);
        Assert.Null(desatualizado.Resultados);
        Assert.True(desatualizado.Revisao.VersaoDivergente);
        Assert.False(desatualizado.Auditoria.Concluida);
        Assert.Equal(0, desatualizado.Auditoria.Feitos);
    }

    [Fact]
    public void Evidencias_da_matriz_nao_infla_contagem_por_reutilizacao_ou_reserva()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-fontes");
        Plano(pasta, "teste", 2);
        var caminho = Path.Combine(pasta, "matriz-evidencias.json");
        var matriz = JsonNode.Parse(File.ReadAllText(caminho))!;
        matriz["id_execucao"] = "atual";
        matriz["evidencias"] = JsonNode.Parse("""{"a":{"grupo":1,"tipo":"declarado","valor":0},"b":null,"c":{"grupo":4,"tipo":"normativo","valor":"A"}}""");
        matriz["grupos"]![0]!["evidencias_usadas"] = new JsonArray("a", "a", "b", "d");
        matriz["grupos"]![1]!["evidencias_usadas"] = new JsonArray("a");
        File.WriteAllText(caminho, matriz.ToJsonString());
        var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.Equal(2, m.Evidencias);
        Assert.Equal(1, m.Vinculadas);
        Assert.Equal(1, m.Rodadas[0].Vinculadas);
        Assert.Equal(1, m.Rodadas[1].Vinculadas);
        Assert.Equal(1, m.Rodadas[3].Registradas);
        matriz["id_execucao"] = "antiga";
        File.WriteAllText(caminho, matriz.ToJsonString());
        Assert.Equal(0, OrquestradorAnalise.LerMonitorChatGpt(pasta).Evidencias);
    }

    [Fact]
    public void Distingue_resultado_com_lacuna_de_nao_aplicavel_e_grupo_pendente()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-estados");
        Plano(pasta, "teste", 1);
        var caminho = Path.Combine(pasta, "matriz-evidencias.json");
        var matriz = JsonNode.Parse(File.ReadAllText(caminho))!;
        var secoes = matriz["grupos"]![0]!["secoes"]!;
        secoes[0]!["estado"] = "NÃO APLICÁVEL";
        secoes[1]!["estado"] = "NÃO VERIFICÁVEL";
        File.WriteAllText(caminho, matriz.ToJsonString());
        var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.Equal(1, m.NaoAplicaveis);
        Assert.Equal(1, m.NaoVerificaveis);
        Assert.Equal(2, m.VerificacoesConcluidas);
        Assert.Equal(26, m.TotalVerificacoes - m.VerificacoesInformadas);
        Assert.Equal(1, m.Rodadas[0].NaoVerificaveis);
    }

    [Fact]
    public void Matriz_ignora_grupos_antigos_e_nao_confirma_duplicatas_da_execucao_atual()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-matriz");
        Plano(pasta, "teste", 15);
        var arquivo = Path.Combine(pasta, "matriz-evidencias.json");
        var matriz = JsonNode.Parse(File.ReadAllText(arquivo))!.AsObject();
        matriz["id_execucao"] = "atual";
        var grupos = matriz["grupos"]!.AsArray();
        var atual = grupos[14]!.AsObject();
        var antigo = atual.DeepClone().AsObject();
        antigo["id_execucao"] = "anterior";
        void Conferir(bool completo)
        {
            File.WriteAllText(arquivo, matriz.ToJsonString());
            var monitor = OrquestradorAnalise.LerMonitorChatGpt(pasta);
            Assert.Equal(completo ? 15 : 14, monitor.GruposConcluidos);
            Assert.Equal(completo ? 28 : 27, monitor.VerificacoesInformadas);
            Assert.Equal(completo ? "auditar_relatorio" : "analisar_grupos", monitor.EtapaAtual("analisar_grupos"));
        }

        grupos.Insert(0, antigo);
        Conferir(true);
        grupos.RemoveAt(0);
        grupos.Add(antigo);
        Conferir(true);
        atual["secoes"] = new JsonArray();
        atual["auditoria"] = "pendente";
        Conferir(false);
        antigo["id_execucao"] = "atual";
        Conferir(false);
        var resumo = OrquestradorAnalise.ResumoDaRetomada(matriz, "atual");
        Assert.Contains("13, 14.", resumo);
        Assert.DoesNotContain("14, 15.", resumo);
        matriz["id_execucao"] = "anterior";
        File.WriteAllText(arquivo, matriz.ToJsonString());
        Assert.Equal(0, OrquestradorAnalise.LerMonitorChatGpt(pasta).VerificacoesInformadas);
    }

    [Fact]
    public void Auditoria_descarta_duplicatas_reabertos_e_outras_execucoes()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-auditoria");
        Plano(pasta, "modelo", 15);
        File.WriteAllText(Path.Combine(pasta, "dados.json"), """{"itens":[{"id":"a"},{"id":"b"},{"id":"c"}]}""");
        var arquivo = Path.Combine(pasta, "auditoria-final.json");
        void Gravar(string execucao, string situacao, params string[] itens) =>
            File.WriteAllText(arquivo, JsonSerializer.Serialize(new
            {
                id_execucao = execucao, situacao, reabrir = new { itens = new[] { "b" } },
                itens = itens.Select(id => new { id, auditado = true, evidencia = "Folha de teste" })
            }));
        Gravar("anterior", "concluida", "a", "b", "c");
        Assert.Equal(new ProgressoAuditoria(0, 3, false), OrquestradorAnalise.LerMonitorChatGpt(pasta).Auditoria);
        Gravar("atual", "reaberta", "a", "a", "b", "c", "estranho");
        Assert.Equal(new ProgressoAuditoria(1, 3, false), OrquestradorAnalise.LerMonitorChatGpt(pasta).Auditoria);
        Gravar("atual", "concluida", "a", "b", "c");
        var inicio = File.GetLastWriteTimeUtc(arquivo);
        var aguardando = OrquestradorAnalise.LerMonitorChatGpt(pasta, ["b"], inicio.AddMinutes(1));
        Assert.True(aguardando.Reauditoria);
        Assert.Equal(new ProgressoAuditoria(0, 1, false), aguardando.Auditoria);
        Assert.Equal(100d / 3, aguardando.PercentualDoFluxo(true, false));
        var atual = OrquestradorAnalise.LerMonitorChatGpt(pasta, ["b"], inicio.AddMinutes(-1));
        Assert.Equal(new ProgressoAuditoria(1, 1, true), atual.Auditoria);
        Assert.Equal(200d / 3, atual.PercentualDoFluxo(true, false));
    }

    [Fact]
    public void Auditoria_nao_certifica_itens_ausentes_ou_ambiguos_no_relatorio()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-auditoria-ids");
        Plano(pasta, "modelo", 15);
        File.WriteAllText(Path.Combine(pasta, "dados.json"), """{"itens":[{"id":"a"},{"id":"b"},{"id":"b"},{}]}""");
        File.WriteAllText(Path.Combine(pasta, "auditoria-final.json"), """
            {"id_execucao":"atual","situacao":"concluida","itens":[
              {"id":"a","auditado":true,"evidencia":"Folha A"},
              {"id":"b","auditado":true,"evidencia":"Folha B"},
              {"id":"c","auditado":true,"evidencia":"Folha C"}
            ]}
            """);
        Assert.Equal(new ProgressoAuditoria(1, 4, false), OrquestradorAnalise.LerMonitorChatGpt(pasta).Auditoria);
        Assert.Equal(new ProgressoAuditoria(0, 2, false), OrquestradorAnalise.LerMonitorChatGpt(pasta, ["b", "c"]).Auditoria);
        Assert.Equal(new ProgressoAuditoria(1, 1, true), OrquestradorAnalise.LerMonitorChatGpt(pasta, ["a"]).Auditoria);
    }

    [Fact]
    public void Previsao_usa_so_avancos_da_sessao_suspende_na_espera_e_recalcula()
    {
        var previsao = new PrevisaoDoPlugin();
        string Ler(int feitas, int minutos, bool espera = false, bool ativa = true, bool entregue = false)
        {
            var rodada = new RodadaDoMonitorChatGpt(new(1, "teste", "low"), [new(1, "Grupo", Enumerable.Range(1, 15).ToArray())], false)
            {
                Plano = Enumerable.Range(1, feitas).Select(i => new PassoDoPlanoChatGpt(i, "concluida")).ToArray()
            };
            return previsao.Ler(new([rodada], null, null), TimeSpan.FromMinutes(minutos), "analisar_grupos", ativa, espera, entregue, null).Texto;
        }
        Assert.Equal("Medindo ritmo", Ler(5, 0));
        Assert.Equal("Medindo ritmo", Ler(6, 1));
        Assert.Equal("≈ 7 min · grupos", Ler(8, 3));
        Assert.Equal("Em espera", Ler(8, 3, espera: true));
        Assert.Equal("≈ 6 min · grupos", Ler(8, 4));
        Assert.Equal("Recalculando", Ler(8, 12));
        Assert.Equal("Medindo ritmo", Ler(6, 13));
        Assert.Equal("—", Ler(6, 14, ativa: false));
        Assert.Equal("Concluída", Ler(15, 20, ativa: false, entregue: true));
        Assert.True(PrevisaoDoPlugin.EmEspera("AGUARDANDO_CONTA"));
        Assert.True(PrevisaoDoPlugin.EmEspera("PAUSADO_COTA"));
        Assert.False(PrevisaoDoPlugin.EmEspera("EM_ANDAMENTO"));
    }

    [Theory]
    [InlineData(Provedor.ChatGpt)]
    [InlineData(Provedor.Claude)]
    [InlineData(Provedor.Antigravity)]
    public void Historico_exige_tres_entregas_do_mesmo_plugin_e_inclui_fechamento(Provedor provedor)
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-historico");
        var raiz = Path.Combine(pasta, OrquestradorAnalise.NomeDoPlugin(provedor), "processo");
        var atual = Path.Combine(raiz, "atual-" + Provedores.Sufixo(provedor));
        Directory.CreateDirectory(atual);
        void Entrega(int minutos, string sufixo)
        {
            var diretorio = Directory.CreateDirectory(Path.Combine(raiz, minutos + "-" + sufixo)).FullName;
            IndicadoresPorVersaoTestes.GravarCobertura(diretorio, minutos);
            var inicio = DateTime.UtcNow.Date.AddDays(-2);
            var arquivos = Enumerable.Range(1, 15).Select(n => ($"grupo-{n:00}.json", minutos * n / 15d))
                .Prepend(("grupos.json", 0d)).Append(("relatorio.rpmvni.publicacao.json", minutos + 4d));
            foreach (var (nome, duracao) in arquivos)
            {
                var caminho = Path.Combine(diretorio, nome);
                File.WriteAllText(caminho, nome.Contains("publicacao") ?
                    JsonSerializer.Serialize(new { concluida = true, destino = "teste.rpmvni", sha256 = new string('a', 64) }) : "{}");
                File.SetLastWriteTimeUtc(caminho, inicio.AddMinutes(duracao));
            }
        }
        Entrega(10, Provedores.Sufixo(provedor));
        Entrega(20, Provedores.Sufixo(provedor));
        Entrega(12, "outro");
        Entrega(4, Provedores.Sufixo(provedor));
        var foraDeOrdem = Path.Combine(raiz, "4-" + Provedores.Sufixo(provedor), "grupo-05.json");
        File.WriteAllText(foraDeOrdem, "{}");
        File.SetLastWriteTimeUtc(foraDeOrdem, DateTime.UtcNow.Date.AddDays(-3));
        Assert.Null(HistoricoDoPlugin.Ler(atual, provedor));
        Entrega(18, Provedores.Sufixo(provedor));
        File.Delete(Path.Combine(raiz, "18-" + Provedores.Sufixo(provedor), "grupo-02.json"));
        Assert.Null(HistoricoDoPlugin.Ler(atual, provedor));
        Entrega(6, Provedores.Sufixo(provedor));
        File.WriteAllText(Path.Combine(raiz, "6-" + Provedores.Sufixo(provedor), "conferencia.json"), "{}");
        Assert.Null(HistoricoDoPlugin.Ler(atual, provedor));
        Entrega(500, Provedores.Sufixo(provedor));
        var historico = HistoricoDoPlugin.Ler(atual, provedor);
        Assert.Equal(new HistoricoDoPlugin(TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(4), 3), historico);
        Plano(atual, "teste", 0);
        var leitura = new PrevisaoDoPlugin().Ler(OrquestradorAnalise.LerMonitorChatGpt(atual), TimeSpan.Zero,
            "analisar_grupos", true, false, false, historico);
        Assert.Equal("≈ 24 min", leitura.Texto);
        // Duas devoluções após o grupo 15 fazem parte da mesma entrega íntegra.
        foreach (var minutos in new[] { 10, 20 })
        {
            var dir = Path.Combine(raiz, minutos + "-" + Provedores.Sufixo(provedor));
            var fim = File.GetLastWriteTimeUtc(Path.Combine(dir, "grupo-15.json"));
            File.SetLastWriteTimeUtc(Path.Combine(dir, "grupo-03.json"), fim.AddMinutes(2));
        }
        Assert.Equal(new HistoricoDoPlugin(TimeSpan.FromMinutes(22), TimeSpan.FromMinutes(2), 3),
            HistoricoDoPlugin.Ler(atual, provedor));
    }
}
