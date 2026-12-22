namespace Pmvni.Agentes;

/// <summary>Curva para o fluxo completo do ChatGPT. O cronômetro não libera trabalho.
/// A confirmação da entrega sempre cabe ao Editor, fora da interpolação.</summary>
internal static class CalibracaoProgresso
{
    public static bool Aplica(MonitorAnaliseChatGpt monitor, Provedor? provedor)
    {
        if (provedor != Provedor.ChatGpt || monitor.Reauditoria || monitor.Rodadas.Count != 15) return false;
        // Uma troca de seções entre grupos já altera os marcos, mesmo mantendo os totais.
        ReadOnlySpan<byte> dono = [1, 1, 2, 3, 4, 5, 5, 6, 6, 7, 7, 8, 8, 8, 9, 9, 10, 11, 3, 12, 12, 13, 4, 14, 5, 15, 15, 15];
        int vistos = 0, secoes = 0;
        foreach (var rodada in monitor.Rodadas)
        {
            if (rodada.Grupos.Count != 1) return false;
            var grupo = rodada.Grupos[0];
            if (grupo.Id is < 1 or > 15) return false;
            vistos |= 1 << (grupo.Id - 1);
            foreach (int n in grupo.Secoes)
            {
                if (n is < 1 or > 28 || dono[n - 1] != grupo.Id || (secoes & (1 << (n - 1))) != 0) return false;
                secoes |= 1 << (n - 1);
            }
        }
        return vistos == (1 << 15) - 1 && secoes == (1 << 28) - 1;
    }

    internal static double Marco(MonitorAnaliseChatGpt monitor, bool preparou)
    {
        double feitos = monitor.VerificacoesInformadas + monitor.RodadasConcluidas;
        // As respostas ainda sem ficha ocupam apenas o marco da respectiva seção.
        // O marco do grupo aguarda sua conferência, e o da auditoria continua exclusivo do auditor.
        var coleta=monitor.Coleta;
        if (coleta.Total>0 && coleta.Paginas>0 && coleta.Paginas<=coleta.Total &&
            !monitor.Reauditoria && !monitor.Rodadas.Any(r=>r.Ambigua || r.Reaberta))
        {
            int disponiveis=monitor.TotalVerificacoes-monitor.VerificacoesInformadas;
            if (coleta.Paginas==coleta.Total && coleta.RespostasNovas>=0 && coleta.RespostasNovas<=disponiveis)
            {
                feitos+=coleta.RespostasNovas;
                if (coleta.RegioesLidas>0 && coleta.AvancoVisual>0 &&
                    coleta.AvancoVisual<disponiveis-coleta.RespostasNovas)
                    feitos+=coleta.AvancoVisual;
            }
            // A evidência registrada tem marco próprio, após a última página.
            if (feitos==0 && monitor.Evidencias==0)
                return -1d+coleta.Paginas/(coleta.Total+1d);
        }
        if (feitos == 0) return monitor.Evidencias > 0 ? 0 : preparou ? -1 : -2;
        if (feitos < 43 || monitor.Auditoria.Total == 0) return feitos;
        if (monitor.Revisao.VersaoDivergente) return 44;
        // Na amostra os itens avançaram em lotes. Seções e controles eram frequentemente
        // gravados juntos já no primeiro lote. Cada um pesa 1 e cada item conferido, 4.
        var revisao = monitor.Revisao;
        return 44 + Math.Clamp((4d * monitor.Auditoria.Feitos + revisao.Secoes + revisao.Controles +
            (revisao.Integral ? 1 : 0)) / (4d * monitor.Auditoria.Total + 28 + 8 + 1), 0, 1);
    }

    // Lote de 22/12/2026. Dez processos, 705 observações, tempo ativo normalizado por processo.
    // O marco 44 representa a montagem entre a lista de itens e o primeiro lote auditado.
    // O 45 usa o centro entre a primeira e a última confirmação da versão. Ver docs/contratos-kit-2026-11-29.md.
    internal static double Percentual(MonitorAnaliseChatGpt monitor, bool preparou)
    {
        ReadOnlySpan<(int Marco, double Percentual)> pontos =
        [
            (-2, 0), (-1, .0932), (0, 6.3406), (2, 8.3821), (5, 12.6686), (9, 24.1099),
            (12, 30.2636), (18, 32.8917), (24, 38.8508), (30, 42.5772), (36, 47.5699),
            (39, 50.0681), (42, 54.8854), (43, 55.1628), (44, 62.05), (45, 96.2333)
        ];
        double marco = Marco(monitor, preparou);
        if (marco == 44 && monitor.Revisao.VersaoDivergente && monitor.RevalidandoVersao) return 94.344;
        return Interpolar(marco, pontos);
    }

    internal static double Interpolar(double marco, ReadOnlySpan<(int Marco, double Percentual)> pontos)
    {
        var anterior = pontos[0];
        if (marco <= anterior.Marco) return anterior.Percentual;
        foreach (var proximo in pontos[1..])
        {
            if (marco <= proximo.Marco)
                return anterior.Percentual + (proximo.Percentual - anterior.Percentual) *
                    (marco - anterior.Marco) / (proximo.Marco - anterior.Marco);
            anterior = proximo;
        }
        return anterior.Percentual;
    }
}
