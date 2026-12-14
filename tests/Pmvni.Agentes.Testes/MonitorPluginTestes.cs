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
                perfil_efetivo = new { situacao = "confirmado", modelo, esforco = "low" },
                secoes = g.secoes.Select(numero => new { numero, estado = "ANALISADO", evidencia = "Planta de teste" })
            })
        }));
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
        Assert.Equal("low", monitor.Rodadas[0].Perfil.Esforco);
        Assert.False(monitor.Rodadas[14].PerfilConfirmado);
        Plano(pasta, modelo, 15);
        monitor = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.Equal(28, monitor.VerificacoesInformadas);
        Assert.Equal("auditar_relatorio", monitor.EtapaAtual("analisar_grupos"));
        Assert.Equal(2900d / 31, monitor.PercentualDoFluxo(true, false));
        monitor = monitor with { Auditoria = new(2, 2, true) };
        Assert.Equal(3000d / 31, monitor.PercentualDoFluxo(true, false));
        Assert.Equal(100d, monitor.PercentualDoFluxo(true, true));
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
            var inicio = DateTime.UtcNow.Date.AddDays(-2);
            foreach (var (nome, duracao) in new[] { ("grupos.json", 0), ("grupo-15.json", minutos), ("relatorio.rpmvni.publicacao.json", minutos + 4) })
            {
                var caminho = Path.Combine(diretorio, nome);
                File.WriteAllText(caminho, "{}");
                File.SetLastWriteTimeUtc(caminho, inicio.AddMinutes(duracao));
            }
        }
        Entrega(10, Provedores.Sufixo(provedor));
        Entrega(20, Provedores.Sufixo(provedor));
        Entrega(12, "outro");
        Assert.Null(HistoricoDoPlugin.Ler(atual, provedor));
        Entrega(500, Provedores.Sufixo(provedor));
        var historico = HistoricoDoPlugin.Ler(atual, provedor);
        Assert.Equal(new HistoricoDoPlugin(TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(4), 3), historico);
        Plano(atual, "teste", 0);
        var leitura = new PrevisaoDoPlugin().Ler(OrquestradorAnalise.LerMonitorChatGpt(atual), TimeSpan.Zero,
            "analisar_grupos", true, false, false, historico);
        Assert.Equal("≈ 24 min", leitura.Texto);
    }
}
