using System.Text.Json;

namespace Pmvni.Revisao;

/// <summary>Indicadores destinados ao analista. Nenhuma dessas estatísticas do acervo retroativo vai ao provedor.</summary>
public sealed record PainelDoConhecimento(AcervoDeRevisoes Acervo, ResumoDasRevisoes Revisoes,
    IReadOnlyList<OrientacaoDoAnalista> Orientacoes, bool FalhaNasOrientacoes)
{
    public static PainelDoConhecimento Ler(string raiz, IReadOnlyList<VereditoDoRelatorio> atuais)
    {
        var acervo = HistoricoDasRevisoes.Ler(raiz);
        var revisoes = HistoricoDasRevisoes.Resumir(acervo, atuais);
        try { return new(acervo, revisoes, CentralDeConhecimento.Ler(raiz), false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
        {
            return new(acervo, revisoes, [], true);
        }
    }

    public bool PodeExportar => Revisoes.Relatorios > 0;
    public bool TemDados => PodeExportar || Orientacoes.Count > 0 || FalhaNasOrientacoes || Acervo.Falhas > 0 || Acervo.ImportadoEm is not null;

    static string N(int valor, string um, string muitos) => valor == 1 ? "1 " + um : $"{valor} {muitos}";

    public string Estado => FalhaNasOrientacoes
        ? "Não foi possível ler as orientações. O envio de lições está suspenso até que o arquivo seja recuperado ou o aprendizado seja apagado."
        : Orientacoes.Count == 0 ? "Crie uma proposta aqui ou em “Ensinar à IA” no item do relatório. Só as aprovadas seguem para o grupo responsável."
        : $"{N(Orientacoes.Count(o => o.Pendente), "pendente", "pendentes")} · {N(Orientacoes.Count(o => o.Ativa), "aprovada", "aprovadas")}" +
            $" · {N(Orientacoes.Count(o => !o.Pendente && !o.Ativa), "arquivada", "arquivadas")}";

    public string Historico
    {
        get
        {
            var r = Revisoes;
            if (Acervo.ImportadoEm is not { } data)
                return Acervo.Falhas > 0 ? "Não foi possível ler o histórico guardado. Importe novamente para recuperá-lo."
                    : "Importe o histórico para conferir os despachos de correção e seus relatórios de origem.";
            return $"{N(r.Historicos, "relatório vinculado", "relatórios vinculados")} · {N(r.Rascunhos, "rascunho", "rascunhos")} · {data.ToLocalTime():dd/MM/yyyy HH:mm}\n" +
                $"Exigências nos despachos — {N(r.ExigenciasVinculadas, "vinculada", "vinculadas")} aos itens e {N(r.ExigenciasManuais, "manual", "manuais")}.\n" +
                $"Verificações — {N(r.VerificacoesReescritasHistoricas, "reescrita", "reescritas")} e {N(r.VerificacoesOcultadasHistoricas, "ocultada", "ocultadas")}. " +
                $"Providências — {N(r.ProvidenciasReescritasHistoricas, "reescrita", "reescritas")} e {N(r.ProvidenciasOcultadasHistoricas, "ocultada", "ocultadas")}.";
        }
    }

    public string Destinos => $"{N(Revisoes.Relatorios, "relatório distinto", "relatórios distintos")} · {N(Revisoes.Gerados, "item original", "itens originais")}\n" +
        $"{Revisoes.Mantidos} sem edição · {N(Revisoes.Editados, "editado", "editados")} · {N(Revisoes.Retirados, "retirado", "retirados")} · {N(Revisoes.Acrescentados, "acrescentado", "acrescentados")}";

    public string Edicoes => $"{N(Revisoes.RedacoesAlteradas, "item", "itens")} com mudança textual · " +
        $"{N(Revisoes.VerificacoesAlteradas, "verificação", "verificações")} e {N(Revisoes.ProvidenciasAlteradas, "providência", "providências")}. " +
        "Cada item pode ter vários campos alterados. Esses totais incluem os campos ocultados.";

    public string Leitura => $"{N(Acervo.Pacotes, "pacote", "pacotes")} · {N(Acervo.Recibos, "recibo de correção", "recibos de correção")} · " +
        $"{N(Acervo.Ignorados, "ignorado ou substituído", "ignorados ou substituídos")} · {N(Acervo.Falhas, "falha", "falhas")}";

    public string Mudancas
    {
        get
        {
            var r = Revisoes;
            var retidos = r.Mantidos + r.Editados;
            if (retidos == 0) return "Sem itens originais mantidos para comparar as situações.";
            if (r.Reclassificados == 0) return $"Nenhuma mudança de situação em {N(retidos, "item mantido", "itens mantidos")}.";
            var proporcao = (100m * r.Reclassificados / retidos).ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
            return $"Mudanças de situação em {r.Reclassificados} de {N(retidos, "item mantido", "itens mantidos")} ({proporcao}%)." +
                (r.ReclassificadosSemVerificacao == 0 ? "" : $" {r.ReclassificadosSemVerificacao} sem alteração no texto da verificação.");
        }
    }

    public IEnumerable<string> Transicoes => Revisoes.Transicoes.Select(t =>
        $"{ConferenciaRevisao.TextoSituacao(t.Original)} → {ConferenciaRevisao.TextoSituacao(t.Final)} · {t.Quantidade}");

    public IEnumerable<string> Temas => Revisoes.Reincidencias.Select(r =>
        $"{TemasDaAnalise.Todos.Single(t => t.Id == r.Id).Nome} · reclassificação em {r.Reclassificados} de {r.Relatorios} relatórios");

    public string Markdown()
    {
        var linhas = new List<string> { "## Indicadores de revisão", "",
            "Os indicadores combinam as revisões locais com o histórico importado. Cada original conta uma vez, pela revisão mais recente. " +
            "Só entram na contagem de mudanças as situações de origem e destino identificadas.", "",
            Destinos, "", Mudancas, "", "A retirada ou mudança de situação, por si só, não comprova erro da IA.", "" };
        linhas.AddRange(Transicoes.Select(t => "- " + t));
        if (Revisoes.Reincidencias.Count > 0)
        {
            linhas.AddRange(["", "### Temas reclassificados em mais de um relatório", ""]);
            linhas.AddRange(Temas.Select(t => "- " + t));
        }
        linhas.AddRange(["", "### Edição dos itens mantidos", "", Edicoes, "", "### Despachos de correção conferidos", "", Historico, ""]);
        if (Acervo.ImportadoEm.HasValue) linhas.AddRange([Leitura, ""]);
        linhas.AddRange(["### Orientações do analista", "", Estado, ""]);
        return string.Join('\n', linhas);
    }
}
