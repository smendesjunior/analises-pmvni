using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class ConfiabilidadeMonitorTestes
{
    [Fact]
    public void Aviso_da_entrega_separa_auditoria_cobertura_e_falta_de_vinculos()
    {
        using var pasta = Ambiente.PastaDeTeste("aviso-cobertura");
        Preparar(pasta);
        var completo = OrquestradorAnalise.LerMonitorChatGpt(pasta) with { Evidencias = 1, Vinculadas = 1 };
        Assert.True(completo.CoberturaConfirmada);
        Assert.Null(OrquestradorAnalise.AvisoDeCobertura(completo));
        Assert.Null(OrquestradorAnalise.AvisoDeCobertura(null));
        Assert.Null(OrquestradorAnalise.AvisoDeCobertura(MonitorAnaliseChatGpt.Aguardando));
        Assert.Null(OrquestradorAnalise.AvisoDeCobertura(completo with { Reauditoria = true, Auditoria = new(0, 1, false) }));
        Assert.Contains("vinculada", OrquestradorAnalise.AvisoDeCobertura(completo with { Vinculadas = 0 }));
        var incompleto = completo with
        {
            Rodadas = completo.Rodadas.Select((r, i) => r with { Confirmada = i < 8 }).ToArray(),
            Auditoria = new(0, 21, false), Revisao = new(), Evidencias = 0, Vinculadas = 0
        };
        var aviso = OrquestradorAnalise.AvisoDeCobertura(incompleto);
        Assert.Contains("8/15", aviso);
        Assert.Contains("17/28", aviso);
        Assert.Contains("0/21", aviso);
        Assert.Contains("vinculada", aviso);
        Assert.DoesNotContain("0/0", OrquestradorAnalise.AvisoDeCobertura(incompleto with { Auditoria = new(0, 0, false) }));
        var parcial = OrquestradorAnalise.AvisoDeCobertura(completo with { Auditoria = new(26, 31, false), Revisao = new(20, 7) });
        Assert.Contains("26/31", parcial);
        Assert.Contains("20/28", parcial);
        Assert.Contains("7/8", parcial);
        Assert.DoesNotContain("Nenhuma", parcial);
        var versao = OrquestradorAnalise.AvisoDeCobertura(completo with { Revisao = new(28, 8, false, true) });
        Assert.Contains("versão", versao);
    }

    static void Gravar(string pasta, string arquivo, object dados) =>
        File.WriteAllText(Path.Combine(pasta, arquivo), JsonSerializer.Serialize(dados));

    static void Alterar(string pasta, string arquivo, Action<JsonNode> alterar)
    {
        var registro = JsonNode.Parse(File.ReadAllText(Path.Combine(pasta, arquivo)))!;
        alterar(registro);
        Gravar(pasta, arquivo, registro);
    }

    static void Preparar(string pasta, bool comBom = false)
    {
        int[][] plano = [[1, 2], [3], [4, 19], [5, 23], [6, 7, 25], [8, 9], [10, 11], [12, 13, 14],
            [15, 16], [17], [18], [20, 21], [22], [24], [26, 27, 28]];
        var grupos = plano.Select((secoes, i) => new
        {
            id = i + 1, modelo = "teste", esforco = "medium", nome = $"Grupo {i + 1}", secoes
        }).ToArray();
        static object Prova(int numero) => new { numero, estado = "ANALISADO", evidencia = "Folha de teste" };
        File.WriteAllText(Path.Combine(pasta, "id-execucao.txt"), "atual");
        Gravar(pasta, "grupos.json", grupos);
        Gravar(pasta, "matriz-evidencias.json", new
        {
            id_execucao = "atual",
            grupos = grupos.Select(g => new
            {
                g.id, g.modelo, g.esforco, auditoria = "conferida", id_execucao = "atual",
                secoes = g.secoes.Select(Prova)
            })
        });
        var dados = Path.Combine(pasta, "dados.json");
        File.WriteAllText(dados, """{"itens":[{"id":"a","situacao":"ATENDE"}]}""", new UTF8Encoding(comBom));
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(dados)));
        Gravar(pasta, "auditoria-final.json", new
        {
            id_execucao = "atual", situacao = "concluida",
            revisao_integral = new { id_execucao = "atual", situacao = "concluida", dados_sha256 = hash },
            itens = new[] { new { id = "a", auditado = true, evidencia = "Folha de teste" } },
            section_audit = Enumerable.Range(1, 28).Select(Prova),
            controles_28 = Enumerable.Range(1, 8).Select(Prova)
        });
    }

    [Fact]
    public void Secao_ambigua_na_matriz_nao_recupera_resultado_da_copia_avulsa()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-secao-duplicada");
        Preparar(pasta);
        Alterar(pasta, "matriz-evidencias.json", matriz =>
        {
            var grupo = matriz["grupos"]![0]!;
            Gravar(pasta, "grupo-01.json", grupo);
            var secoes = grupo["secoes"]!.AsArray();
            secoes.Add(new JsonObject { ["numero"] = 1, ["estado"] = "NÃO VERIFICÁVEL", ["evidencia"] = "Outra leitura" });
        });
        var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.Equal(14, m.GruposConcluidos);
        Assert.Equal("pendente", m.Rodadas[0].Plano.Single(p => p.Secao == 1).Estado);
        Assert.True(m.VerificacoesInformadas < 28);
    }

    [Fact]
    public void Grupo_da_execucao_atual_exige_estado_e_evidencia_por_secao()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-prova-secao");
        Preparar(pasta);
        Alterar(pasta, "matriz-evidencias.json", matriz => matriz["grupos"]!.AsArray().Clear());
        Gravar(pasta, "grupo-01.json", new { id = 1, id_execucao = "atual", secoes = new[] { 1, 2 }, evidencias = new[] { "Folha geral" } });
        Gravar(pasta, "grupo-02.json", new
        {
            id = 2, id_execucao = "atual",
            secoes = new[] { new { numero = 3, situacao = "ANALISADO", evidencias = new[] { "Folha geral" } } }
        });
        Gravar(pasta, "grupo-03.json", new
        {
            id = 3, id_execucao = "atual",
            secoes = new[] { new { numero = 19, estado = "ANALISADO", evidencia = "Folha de teste" } }
        });
        var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.Equal(1, m.VerificacoesInformadas);
        Assert.Equal(1, m.Rodadas[2].Realizadas);
        Assert.Equal(0, m.GruposConcluidos);
    }

    [Fact]
    public void Perfil_confirmado_exige_prova_da_sessao_e_correspondencia_ao_plano()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-perfil");
        Preparar(pasta);
        Alterar(pasta, "matriz-evidencias.json", matriz =>
        {
            var grupos = matriz["grupos"]!;
            var perfil = JsonNode.Parse("""{"situacao":"confirmado","modelo":"teste","esforco":"medium","sessao":"abc","fonte":"diario"}""")!;
            for (int i = 0; i < 4; i++) grupos[i]!["perfil_efetivo"] = perfil.DeepClone();
            grupos[1]!["perfil_efetivo"]!["esforco"] = "low";
            grupos[2]!["perfil_efetivo"]!["sessao"] = "";
            grupos[3]!["perfil_efetivo"]!["fonte"] = null;
        });
        var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.True(m.Rodadas[0].PerfilConfirmado);
        Assert.All(m.Rodadas.Skip(1), r => Assert.False(r.PerfilConfirmado));
    }

    [Fact]
    public void Entrega_com_grupo_ausente_nao_exibe_cobertura_integral_e_reauditoria_de_item_nao_exige_grupos()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-sem-grupo");
        Preparar(pasta);
        Alterar(pasta, "matriz-evidencias.json", m => m["grupos"]!.AsArray().RemoveAt(3));
        var monitor = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.False(monitor.CoberturaConfirmada);
        Assert.Equal(100, monitor.PercentualDoFluxo(true, true));
        Assert.True(OrquestradorAnalise.LerMonitorChatGpt(pasta, ["a"]).CoberturaConfirmada);
        Assert.False(OrquestradorAnalise.LerMonitorChatGpt(pasta, ["b"]).CoberturaConfirmada);
        Assert.True(OrquestradorAnalise.LerMonitorChatGpt(pasta, []).CoberturaConfirmada);
    }

    [Fact]
    public void Reabertura_na_matriz_invalida_auditoria_antiga_ainda_visivel()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-reabertura-parcial");
        Preparar(pasta);
        Assert.True(OrquestradorAnalise.LerMonitorChatGpt(pasta).Revisao.Integral);
        Assert.True(OrquestradorAnalise.LerMonitorChatGpt(pasta).CoberturaConfirmada);
        Alterar(pasta, "matriz-evidencias.json", matriz =>
        {
            matriz["grupos"]!.AsArray().RemoveAt(0);
            matriz["auditoria_reaberta"] = JsonNode.Parse("""{"grupos":[1],"secoes":[1,2],"itens":["a"]}""");
        });
        var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.True(m.Rodadas[0].Reaberta);
        Assert.False(m.CoberturaConfirmada);
        Assert.Equal("analisar_grupos", m.EtapaAtual("auditar_relatorio"));
        Assert.Equal("analisar_grupos", m.EtapaAtual("salvar_relatorio"));
        Assert.False(m.Revisao.Integral);
        Assert.False(m.Auditoria.Concluida);
        Assert.Equal(0, m.Auditoria.Feitos);
        Assert.Null(m.Resultados);
    }

    [Fact]
    public void Selo_de_outra_execucao_nao_confirma_auditoria_nem_resultados()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-selo-divergente");
        Preparar(pasta);
        Alterar(pasta, "auditoria-final.json", a => a["revisao_integral"]!["id_execucao"] = "anterior");
        var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.False(m.Revisao.Integral);
        Assert.False(m.Auditoria.Concluida);
        Assert.Null(m.Resultados);
    }

    [Fact]
    public void Secoes_e_controles_pendentes_nao_contam_so_por_trazerem_texto()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-controles-em-aberto");
        Preparar(pasta);
        foreach (var estado in new[] { "pendente", " PENDENTE ", "EM_ANDAMENTO", "NÃO VERIFICADO", "a confirmar", "??" })
        {
            Alterar(pasta, "auditoria-final.json", a =>
            {
                a["section_audit"]![1]!["estado"] = estado;
                a["controles_28"]![2]!["estado"] = estado;
            });
            var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
            Assert.Equal((27, 7), (m.Revisao.Secoes, m.Revisao.Controles));
            Assert.False(m.CoberturaConfirmada);
        }
        foreach (var estado in new[] { "verificado", "conferida", "CONFERIDA_NO_REGISTRO", "NÃO VERIFICÁVEL", "NÃO APLICÁVEL", "com_ressalva" })
        {
            Alterar(pasta, "auditoria-final.json", a =>
            {
                a["section_audit"]![1]!["estado"] = estado;
                a["controles_28"]![2]!["estado"] = estado;
            });
            var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
            Assert.Equal((28, 8), (m.Revisao.Secoes, m.Revisao.Controles));
            Assert.True(m.CoberturaConfirmada);
        }
    }

    [Fact]
    public void Previsao_distingue_itens_conferidos_de_revisao_integral()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-previsao-revisao");
        Preparar(pasta);
        LeituraDeTempo Ler() => new PrevisaoDoPlugin().Ler(OrquestradorAnalise.LerMonitorChatGpt(pasta),
            TimeSpan.FromMinutes(1), "auditar_relatorio", true, false, false, null);
        var completa = Ler();
        Alterar(pasta, "auditoria-final.json", a => a["controles_28"]!.AsArray().RemoveAt(0));
        var parcial = Ler();
        Assert.NotEqual(completa, parcial);
        Assert.DoesNotContain("A auditoria terminou", parcial.Detalhe);
    }

    [Fact]
    public void Reauditoria_integral_confere_a_versao_e_a_cobertura_do_relatorio_inteiro()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-reauditoria-integral");
        Preparar(pasta);
        var inicio = File.GetLastWriteTimeUtc(Path.Combine(pasta, "auditoria-final.json")).AddMinutes(-1);
        var atual = OrquestradorAnalise.LerMonitorChatGpt(pasta, [], inicio);
        Assert.True(atual.Reauditoria);
        Assert.True(atual.Revisao.Integral);
        Assert.Equal(28, atual.Revisao.Secoes);
        Assert.Equal(8, atual.Revisao.Controles);
        File.AppendAllText(Path.Combine(pasta, "dados.json"), " ");
        var antiga = OrquestradorAnalise.LerMonitorChatGpt(pasta, [], inicio);
        Assert.True(antiga.Revisao.VersaoDivergente);
        Assert.False(antiga.Auditoria.Concluida);
        Assert.Equal(0, antiga.Auditoria.Feitos);
    }

    [Fact]
    public void Reauditoria_de_lote_independe_do_plano_de_grupos_e_nao_exige_selo_integral()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-reauditoria-lote");
        Preparar(pasta);
        File.Delete(Path.Combine(pasta, "grupos.json"));
        Alterar(pasta, "auditoria-final.json", a => a.AsObject().Remove("revisao_integral"));
        Assert.Null(OrquestradorAnalise.MotivoSemReauditoria(pasta));
        var inicio = File.GetLastWriteTimeUtc(Path.Combine(pasta, "auditoria-final.json")).AddMinutes(-1);
        var lote = OrquestradorAnalise.LerMonitorChatGpt(pasta, ["a"], inicio);
        Assert.True(lote.Reauditoria);
        Assert.True(lote.Auditoria.Concluida);
        Assert.False(lote.Revisao.Integral);
        Assert.Equal(new ProgressoAuditoria(1, 1, true), lote.Auditoria);
    }

    [Fact]
    public void Reabertura_apos_todas_as_secoes_descarta_o_ritmo_antigo()
    {
        var previsao = new PrevisaoDoPlugin();
        string Ler(int feitas, int minutos)
        {
            var rodada = new RodadaDoMonitorChatGpt(new(1, "teste", "medium"), [new(1, "Teste", Enumerable.Range(1, 28).ToArray())], false)
            {
                Plano = Enumerable.Range(1, feitas).Select(i => new PassoDoPlanoChatGpt(i, "concluida")).ToArray()
            };
            return previsao.Ler(new([rodada], null, null), TimeSpan.FromMinutes(minutos),
                "analisar_grupos", true, false, false, null).Texto;
        }
        var semRitmo = Ler(0, 0);
        Ler(1, 1);
        Assert.NotEqual(semRitmo, Ler(3, 3));
        Ler(28, 10);
        Assert.Equal(semRitmo, Ler(6, 11));
    }

    [Fact]
    public void Dados_com_marca_utf8_preservam_o_hash_dos_bytes_originais()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-marca-utf8");
        Preparar(pasta, comBom: true);
        Assert.True(OrquestradorAnalise.LerMonitorChatGpt(pasta).Revisao.Integral);
        var arquivo = Path.Combine(pasta, "dados.json");
        File.WriteAllText(arquivo, File.ReadAllText(arquivo), new UTF8Encoding(false));
        Assert.True(OrquestradorAnalise.LerMonitorChatGpt(pasta).Revisao.VersaoDivergente);
    }

    [Fact]
    public void Dados_em_gravacao_nao_apagam_o_progresso_confirmado_da_matriz()
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-gravacao");
        Preparar(pasta);
        using (File.Open(Path.Combine(pasta, "dados.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
            Assert.Equal(15, m.GruposConcluidos);
            Assert.False(m.Revisao.Integral);
            Assert.Null(m.Resultados);
        }
        Assert.True(OrquestradorAnalise.LerMonitorChatGpt(pasta).Revisao.Integral);
    }

    [Theory]
    [InlineData("dados.json", """{"itens":[],"itens":[{"id":"a"}]}""")]
    [InlineData("auditoria-final.json", """{"id_execucao":"anterior","id_execucao":"atual"}""")]
    public void Propriedade_duplicada_na_auditoria_nao_interrompe_o_monitor(string arquivo, string conteudo)
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-chave-duplicada");
        Preparar(pasta);
        File.WriteAllText(Path.Combine(pasta, arquivo), conteudo);
        var m = OrquestradorAnalise.LerMonitorChatGpt(pasta);
        Assert.Equal(15, m.GruposConcluidos);
        Assert.False(m.Revisao.Integral);
        Assert.False(m.Auditoria.Concluida);
    }

    [Theory]
    [InlineData("""{"concluida":false}""")]
    [InlineData("""{"concluida":"true"}""")]
    [InlineData("{")]
    public void Recibo_inconclusivo_nao_entra_na_previsao_de_entrega(string recibo)
    {
        using var pasta = Ambiente.PastaDeTeste("monitor-recibos");
        var provedor = Provedor.ChatGpt;
        var raiz = Path.Combine(pasta, OrquestradorAnalise.NomeDoPlugin(provedor), "processo");
        var sufixo = "-" + Provedores.Sufixo(provedor);
        var atual = Directory.CreateDirectory(Path.Combine(raiz, "atual" + sufixo)).FullName;
        var inicio = DateTime.UtcNow.Date.AddDays(-2);
        void Entrega(int indice, string conteudo)
        {
            var dir = Directory.CreateDirectory(Path.Combine(raiz, indice + sufixo)).FullName;
            IndicadoresPorVersaoTestes.GravarCobertura(dir, indice);
            void Escrever(string arquivo, int minutos, string json)
            {
                var caminho = Path.Combine(dir, arquivo);
                File.WriteAllText(caminho, json);
                File.SetLastWriteTimeUtc(caminho, inicio.AddMinutes(minutos));
            }
            Escrever("grupos.json", 0, "[]");
            for (int i = 1; i <= 15; i++) Escrever($"grupo-{i:00}.json", i, "{}");
            Escrever("relatorio.rpmvni.publicacao.json", 17, conteudo);
        }
        var confirmado = JsonSerializer.Serialize(new { concluida = true, destino = "teste.rpmvni", sha256 = new string('a', 64) });
        Entrega(1, confirmado);
        Entrega(2, confirmado);
        Entrega(3, recibo);
        Assert.Null(HistoricoDoPlugin.Ler(atual, provedor));
        Entrega(3, confirmado);
        Assert.Equal(3, HistoricoDoPlugin.Ler(atual, provedor)?.Amostras);
    }
}
