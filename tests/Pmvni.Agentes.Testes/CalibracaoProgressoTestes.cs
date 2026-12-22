using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class CalibracaoProgressoTestes
{
    static MonitorAnaliseChatGpt Plano(int feitos = 0)
    {
        int[][] secoes = [[1, 2], [3], [4, 19], [5, 23], [6, 7, 25], [8, 9], [10, 11], [12, 13, 14],
            [15, 16], [17], [18], [20, 21], [22], [24], [26, 27, 28]];
        var rodadas = secoes.Select((lista, i) => new RodadaDoMonitorChatGpt(new(i + 1, "teste", "medium"),
            [new(i + 1, "Teste", lista)], i < feitos)).ToArray();
        return new(rodadas, null, null);
    }

    [Fact]
    public void Seleciona_o_plano_medido_sem_inferir_o_provedor_pelo_nome_do_modelo()
    {
        var m = Plano();
        Assert.True(CalibracaoProgresso.Aplica(m, Provedor.ChatGpt));
        Assert.False(CalibracaoProgresso.Aplica(m, null));
        Assert.False(CalibracaoProgresso.Aplica(m, Provedor.Claude));
        Assert.False(CalibracaoProgresso.Aplica(m, Provedor.Antigravity));
        Assert.False(CalibracaoProgresso.Aplica(m with { Reauditoria = true }, Provedor.ChatGpt));
        Assert.False(CalibracaoProgresso.Aplica(MonitorAnaliseChatGpt.Aguardando, Provedor.ChatGpt));
        Assert.False(CalibracaoProgresso.Aplica(m with { Rodadas = [.. m.Rodadas.Skip(1), m.Rodadas[1]] }, Provedor.ChatGpt));
        var rodadas = m.Rodadas.ToArray();
        rodadas[0] = rodadas[0] with { Grupos = [new(1, "Teste", [1, 2, 3])] };
        rodadas[1] = rodadas[1] with { Grupos = [new(2, "Teste", [4])] };
        Assert.False(CalibracaoProgresso.Aplica(m with { Rodadas = rodadas }, Provedor.ChatGpt));
        rodadas[0] = rodadas[0] with { Grupos = [new(1, "Teste", [1, 3])] };
        rodadas[1] = rodadas[1] with { Grupos = [new(2, "Teste", [2])] };
        Assert.False(CalibracaoProgresso.Aplica(m with { Rodadas = rodadas }, Provedor.ChatGpt));
    }

    [Fact]
    public void Evidencia_inicial_so_conta_uma_vez_e_nao_substitui_secoes_ou_grupos()
    {
        var m = Plano();
        Assert.Equal(-2, CalibracaoProgresso.Marco(m, false));
        Assert.Equal(-1, CalibracaoProgresso.Marco(m, true));
        Assert.Equal(0, CalibracaoProgresso.Marco(m with { Evidencias = 1 }, true));
        Assert.Equal(0, CalibracaoProgresso.Marco(m with { Evidencias = 997 }, true));
        var rodadas = m.Rodadas.ToArray();
        rodadas[0] = rodadas[0] with { Plano = [new(1, "concluida"), new(2, "pendente")] };
        Assert.Equal(1, CalibracaoProgresso.Marco(m with { Rodadas = rodadas }, true));
        Assert.Equal(3, CalibracaoProgresso.Marco(Plano(1), true));
        Assert.Equal(5, CalibracaoProgresso.Marco(Plano(2), true));
        Assert.Equal(39, CalibracaoProgresso.Marco(Plano(14), true));
    }

    [Fact]
    public void Reserva_montagem_revisao_e_entrega_e_retira_avanco_de_versao_superada()
    {
        var m = Plano(15);
        Assert.Equal(43, CalibracaoProgresso.Marco(m, true));
        m = m with { Auditoria = new(0, 40, false) };
        Assert.Equal(44, CalibracaoProgresso.Marco(m, true));
        var parcial = m with { Auditoria = new(7, 40, false), Revisao = new(12, 3) };
        Assert.Equal(44 + 43d / 197, CalibracaoProgresso.Marco(parcial, true));
        var faltaSelo = m with { Auditoria = new(40, 40, true), Revisao = new(28, 8) };
        Assert.InRange(CalibracaoProgresso.Marco(faltaSelo, true), 44.98, 44.999);
        var integral = faltaSelo with { Revisao = new(28, 8, true) };
        Assert.Equal(45, CalibracaoProgresso.Marco(integral, true));
        Assert.Equal(44, CalibracaoProgresso.Marco(integral with { Revisao = new(VersaoDivergente: true) }, true));
        Assert.Equal(39, CalibracaoProgresso.Marco(integral with { Rodadas = Plano(14).Rodadas }, true));
    }

    static double Medido(MonitorAnaliseChatGpt m, bool preparou = true, bool entregou = false) =>
        m.PercentualDoFluxo(preparou, entregou, Provedor.ChatGpt)!.Value;

    [Fact]
    public void Curva_observada_reserva_100_para_entrega_e_preserva_os_demais_planos()
    {
        var m = Plano();
        Assert.Equal(0, Medido(m, false));
        Assert.Equal(.0932, Medido(m), 6);
        Assert.Equal(6.3406, Medido(m with { Evidencias = 1 }), 6);
        Assert.Equal(12.6686, Medido(Plano(2)), 6);
        Assert.Equal(50.0681, Medido(Plano(14)), 6);
        Assert.Equal(55.1628, Medido(Plano(15)), 6);
        m = Plano(15) with { Auditoria = new(0, 31, false), IdDaExecucao = "a" };
        Assert.Equal(62.05, Medido(m), 6);
        var anteriores = Medido(m);
        for (int i = 1; i <= 31; i++)
        {
            var atual = Medido(m with { Auditoria = new(i, 31, false) });
            Assert.True(atual > anteriores && atual < 96.2333);
            anteriores = atual;
        }
        var pronta = m with { Auditoria = new(31, 31, true), Revisao = new(28, 8, true) };
        Assert.Equal(96.2333, Medido(pronta), 6);
        Assert.Equal(100, Medido(pronta, entregou: true));
        Assert.Equal(pronta.PercentualDoFluxo(true, false), pronta.PercentualDoFluxo(true, false, Provedor.Claude));
        Assert.Equal(pronta.PercentualDoFluxo(true, false), pronta.PercentualDoFluxo(true, false, Provedor.Antigravity));
        var rev = pronta with { Reauditoria = true, ReauditoriaIntegral = true };
        Assert.Equal(rev.PercentualDoFluxo(true, false), Medido(rev));
        Assert.Null(MonitorAnaliseChatGpt.Aguardando.PercentualDoFluxo(true, false, Provedor.ChatGpt));
    }

    [Fact]
    public void Revalidacao_so_tem_peso_proprio_apos_ver_versao_integra_na_mesma_execucao()
    {
        var m = Plano(15) with { IdDaExecucao = "a", Auditoria = new(0, 31, false), Revisao = new(VersaoDivergente: true) };
        var anterior = m with { Auditoria = new(31, 31, true), Revisao = new(28, 8, true) };
        var reaberta = m.ComLeituraAnterior(anterior);
        Assert.Equal(94.344, Medido(reaberta), 6);
        Assert.Equal(94.344, Medido(m.ComLeituraAnterior(reaberta)), 6);
        Assert.False(reaberta.CoberturaConfirmada);
        Assert.False(reaberta.Auditoria.Concluida);
        Assert.Equal(0, reaberta.Auditoria.Feitos);
        Assert.False(anterior.ComLeituraAnterior(reaberta).RevalidandoVersao);
        foreach (var outro in new MonitorAnaliseChatGpt?[] { null, anterior with { IdDaExecucao = null },
            anterior with { IdDaExecucao = "b" }, anterior with { Reauditoria = true },
            anterior with { Auditoria = new(30, 30, true) }, anterior with { Revisao = new(28, 8) } })
            Assert.Equal(62.05, Medido(m.ComLeituraAnterior(outro)), 6);
        Assert.Equal(50.0681, Medido((m with { Rodadas = Plano(14).Rodadas }).ComLeituraAnterior(anterior)), 6);
    }

    [Fact]
    public void Interpola_marcos_simultaneos_sem_premiar_passagem_do_tempo()
    {
        (int, double)[] pesos = [(-2, 0), (-1, .1), (0, 5), (2, 8), (43, 62), (44, 70), (45, 99.6)];
        Assert.Equal(0, CalibracaoProgresso.Interpolar(-2, pesos));
        Assert.Equal(6.5, CalibracaoProgresso.Interpolar(1, pesos));
        Assert.Equal(62, CalibracaoProgresso.Interpolar(43, pesos));
        Assert.Equal(84.8, CalibracaoProgresso.Interpolar(44.5, pesos), 6);
        Assert.Equal(99.6, CalibracaoProgresso.Interpolar(45, pesos));
    }
}
