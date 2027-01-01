using System.Text.Json;

namespace Pmvni.Agentes;

// O cronômetro só conta tempo ativo. As publicações de outros provedores, as tentativas
// repetidas e as reauditorias não servem como referência de uma análise completa.
internal sealed record HistoricoDoPlugin(TimeSpan Plano, TimeSpan Fechamento, int Amostras)
{
    internal static bool PublicacaoConfirmada(FileInfo entrega)
    {
        try
        {
            if (!entrega.Exists || (entrega.Attributes & FileAttributes.ReparsePoint) != 0 || entrega.Length > 64 * 1024) return false;
            using var json = JsonDocument.Parse(File.ReadAllText(entrega.FullName), new JsonDocumentOptions { AllowDuplicateProperties = false });
            var o = json.RootElement;
            return o.ValueKind == JsonValueKind.Object &&
                o.TryGetProperty("concluida", out var concluida) && concluida.ValueKind == JsonValueKind.True &&
                o.TryGetProperty("destino", out var destino) && destino.ValueKind == JsonValueKind.String &&
                destino.GetString()?.EndsWith(".rpmvni", StringComparison.OrdinalIgnoreCase) == true &&
                o.TryGetProperty("sha256", out var sha) && sha.ValueKind == JsonValueKind.String &&
                sha.GetString() is { Length: 64 } hash && hash.All(char.IsAsciiHexDigit);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    internal static HistoricoDoPlugin? Ler(string pasta, Provedor provedor)
    {
        var raiz = Directory.GetParent(pasta)?.Parent;
        if (raiz is null || !raiz.Exists || raiz.Name != OrquestradorAnalise.NomeDoPlugin(provedor)) return null;
        var amostras = new List<(TimeSpan Plano, TimeSpan Fechamento)>();
        try
        {
            var opcoes = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var processo in raiz.EnumerateDirectories("*", opcoes))
            foreach (var outra in processo.EnumerateDirectories("*-" + Provedores.Sufixo(provedor), opcoes))
            {
                if (string.Equals(outra.FullName, pasta, StringComparison.OrdinalIgnoreCase)) continue;
                var diario = Path.Combine(outra.FullName, DiarioAnaliseChatGpt.Pasta);
                if (Directory.Exists(diario) && Directory.EnumerateFiles(diario, "*" + DiarioAnaliseChatGpt.Sufixo).Skip(1).Any()) continue;
                var inicio = new FileInfo(Path.Combine(outra.FullName, "grupos.json"));
                var entrega = new FileInfo(Path.Combine(outra.FullName, "relatorio.rpmvni.publicacao.json"));
                if (!inicio.Exists || !PublicacaoConfirmada(entrega)) continue;
                var grupos = Enumerable.Range(1, 15).Select(n => new FileInfo(Path.Combine(outra.FullName, $"grupo-{n:00}.json"))).ToArray();
                if (grupos.Any(g => !g.Exists || (g.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    g.LastWriteTimeUtc < inicio.LastWriteTimeUtc || g.LastWriteTimeUtc >= entrega.LastWriteTimeUtc)) continue;
                // A auditoria pode devolver qualquer grupo antes da publicação.
                var fimPlano = grupos.Max(g => g.LastWriteTimeUtc);
                if (fimPlano > inicio.LastWriteTimeUtc && IndicadoresPorVersao.CoberturaComparavel(outra.FullName))
                    amostras.Add((fimPlano - inicio.LastWriteTimeUtc, entrega.LastWriteTimeUtc - fimPlano));
            }
        }
        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException) { return null; }
        if (amostras.Count < PrevisaoTermino.MinimoDeExecucoes) return null;
        static TimeSpan Mediana(IEnumerable<TimeSpan> tempos)
        {
            var lista = tempos.Order().ToArray();
            var a = lista[(lista.Length - 1) / 2];
            return a + (lista[lista.Length / 2] - a) / 2;
        }
        return new(Mediana(amostras.Select(a => a.Plano)), Mediana(amostras.Select(a => a.Fechamento)), amostras.Count);
    }
}

internal sealed record LeituraDeTempo(string Texto, string Detalhe);

/// <summary>O ritmo é medido entre atualizações da mesma fase. Uma retomada começa no saldo
/// registrado, sem atribuir à sessão atual o trabalho de uma sessão anterior.</summary>
internal sealed class PrevisaoDoPlugin
{
    string? fase;
    int baseFeitos, ultimosFeitos, total, avancos;
    TimeSpan inicio, ultimaMedida;
    double? fimProjetado;

    internal static bool EmEspera(string? codigo) => codigo is "AGUARDANDO_CONTA" or "AGUARDANDO_COTA" or "PAUSADO_COTA" or "DECISAO";

    internal LeituraDeTempo Ler(MonitorAnaliseChatGpt monitor, TimeSpan ativo, string? etapa, bool emCurso, bool emEspera,
        bool entregue, HistoricoDoPlugin? historico)
    {
        if (entregue) return new("Concluída", "O Editor confirmou a entrega.");
        if (emEspera) return new("Em espera", "O tempo de espera não entra na estimativa.");
        if (!emCurso) return new("—", "Execução encerrada, sem previsão ativa.");
        if (etapa == "salvar_relatorio") return new("Finalizando", "O Editor está validando e salvando o pacote.");
        if (etapa is null or "preparar_fontes" || !monitor.Reauditoria && monitor.TotalVerificacoes == 0)
            return new("Preparando", "Aguardando a confirmação da conta e do plano desta execução.");

        var fechamento = monitor.Reauditoria || etapa == "auditar_relatorio";
        var novaFase = fechamento ? "auditoria" : "grupos";
        var feitos = fechamento ? monitor.Auditoria.Feitos : monitor.VerificacoesInformadas;
        var previstos = fechamento ? monitor.Auditoria.Total : monitor.TotalVerificacoes;
        if (fase != novaFase || total != previstos || feitos < ultimosFeitos || ativo < ultimaMedida)
        {
            fase = novaFase;
            inicio = ultimaMedida = ativo;
            total = previstos;
            baseFeitos = ultimosFeitos = feitos;
            avancos = 0;
            fimProjetado = null;
        }
        else if (feitos > ultimosFeitos)
        {
            avancos++;
            ultimosFeitos = feitos;
            ultimaMedida = ativo;
            var novas = feitos - baseFeitos;
            if (avancos >= 2 && novas >= 3 && ativo > inicio)
                fimProjetado = ativo.TotalSeconds + (ativo - inicio).TotalSeconds * (previstos - feitos) / novas;
        }

        if (!fechamento && feitos == previstos)
            return new("Conferindo grupos", "As seções têm resultado. Falta o registro da conferência dos grupos na matriz.");
        if (fechamento && monitor.Auditoria.Concluida)
        {
            if (!monitor.SomenteItens && !monitor.Revisao.Integral)
                return new("Conferindo cobertura", "Itens conferidos. Falta confirmar as 28 seções, os oito controles e a versão do relatório.");
            return new("Montando relatório", monitor.SomenteItens ? "Lote conferido. Falta validar e salvar o resultado." :
                "A auditoria terminou. Falta validar e salvar o pacote.");
        }
        if (fechamento && previstos > 0 && feitos == previstos)
            return new("Aguardando fechamento", "Todos os itens foram conferidos. Falta o registro de conclusão da auditoria.");

        if (monitor.Reauditoria) historico = null;
        var mediana = fechamento ? historico?.Fechamento : historico?.Plano;
        var estimativa = fimProjetado - ativo.TotalSeconds;
        var porRitmo = estimativa is > 0;
        if (!porRitmo && mediana is { } anterior)
            estimativa = anterior.TotalSeconds * (previstos == 0 ? 1 : 1d - (double)baseFeitos / previstos) - (ativo - inicio).TotalSeconds;
        if (estimativa is not > 0)
            return new(fechamento && previstos == 0 ? "Em auditoria" : fimProjetado.HasValue || mediana.HasValue ? "Recalculando" : "Medindo ritmo",
                "Aguardando novos resultados. O ritmo exige três unidades em pelo menos duas atualizações, sem incluir as pausas.");

        var parcial = historico is null;
        var segundos = estimativa.Value + (!fechamento && historico is not null ? historico.Fechamento.TotalSeconds : 0);
        var minutos = (long)Math.Ceiling(segundos / 60);
        var prazo = minutos < 60 ? $"{minutos} min" : $"{minutos / 60} h {minutos % 60:D2} min";
        var escopo = parcial ? fechamento ? " · auditoria" : " · grupos" : "";
        var fonte = porRitmo ? "Ritmo dos resultados desta sessão." : "Duração mediana da fase.";
        var cobertura = parcial ? "Previsão apenas da fase indicada. Ainda não há histórico suficiente para estimar a entrega."
            : $"Inclui o fechamento até salvar o relatório. Referência de {historico!.Amostras} entregas do mesmo provedor.";
        return new("≈ " + prazo + escopo, fonte + " " + cobertura);
    }
}
