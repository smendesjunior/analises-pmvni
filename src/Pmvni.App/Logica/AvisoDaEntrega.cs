using Pmvni.Agentes;
using Pmvni.Revisao;

namespace Pmvni.App;

internal enum TomDaEntrega { Informacao, Sucesso, Atencao }

/// <summary>A entrega, a cobertura da análise original e a aplicação de uma reauditoria têm confirmações independentes.</summary>
internal sealed record AvisoDaEntrega(TomDaEntrega Tom, string Titulo, string Mensagem)
{
    internal const string ConferenciaPendente = "Entrega com conferência pendente";
    internal const string ReauditoriaPendente = "Reauditoria com conferência pendente";

    internal static AvisoDaEntrega? Abertura(IEnumerable<AvisoDoManifesto> avisos, string? recuperacao)
    {
        var gerais = avisos.Where(a => a.Itens.Count == 0 && !string.IsNullOrWhiteSpace(a.Mensagem))
            .Select(a => a.ConferenciaIndice ? "Proposta da IA · " + a.Mensagem.Trim() : a.Mensagem.Trim()).Distinct().ToList();
        if (gerais.Count == 0)
            return string.IsNullOrWhiteSpace(recuperacao) ? null : new(TomDaEntrega.Informacao, "Recuperação", recuperacao);
        if (!string.IsNullOrWhiteSpace(recuperacao)) gerais.Add(recuperacao);
        return new(TomDaEntrega.Atencao, "Relatório para revisão", string.Join(Environment.NewLine, gerais));
    }

    internal static AvisoDaEntrega? Importacao(Provedor provedor, string pacote, string? pdf,
        bool abriu, bool paraRevisao, bool avisoJaExibido)
    {
        // A própria abertura leu o manifesto e já exibiu as ressalvas, inclusive na retomada.
        if (abriu && avisoJaExibido) return null;
        if (paraRevisao)
            return new(TomDaEntrega.Atencao, abriu ? "Versão para revisão importada" : "Versão para revisão disponível",
                "A análise tem etapas pendentes. Confira o relatório antes de prosseguir.");
        return abriu
            ? new(TomDaEntrega.Sucesso, "Relatório importado", FluxoNovoRelatorio.TextoImportado(provedor, pacote, pdf))
            : new(TomDaEntrega.Informacao, FluxoNovoRelatorio.RelatorioProntoTitulo,
                $"O relatório do {Provedores.Nome(provedor)} está nos Recentes. Abra o arquivo para conferir a análise.");
    }

    internal static string? CoberturaDaReauditoria(bool integral, bool confirmada, int feitos, int total,
        int secoes, int controles, bool versaoDivergente)
    {
        if (confirmada) return null;
        if (versaoDivergente) return "A versão atual difere da conferida na reauditoria.";
        if (total <= 0) return null;
        var partes = new List<string> { $"A reauditoria confirmou {feitos}/{total} {(total == 1 ? "item" : "itens")}." };
        if (integral && (secoes < 28 || controles < 8))
            partes.Add($"Revisão de {secoes}/28 seções e {controles}/8 controles.");
        else if (feitos == total) partes.Add("O fechamento da reauditoria ficou pendente.");
        return string.Join(" ", partes);
    }

    // Só a reauditoria com instrução pode propor a troca das linhas de tabela.
    // O aviso pertence à proposta, mesmo que a mescla preserve a edição do analista.
    internal static IReadOnlyList<string> IndicesDaProposta(IEnumerable<AvisoDoManifesto> avisos, bool comInstrucao) =>
        comInstrucao ? avisos.Where(a => a.ConferenciaIndice && a.Itens.Count == 0 && !string.IsNullOrWhiteSpace(a.Mensagem))
            .Select(a => a.Mensagem.Trim()).Distinct(StringComparer.Ordinal).ToArray() : [];

    internal static AvisoDaEntrega Aplicacao(string titulo, string resultado, bool incompatibilidades, string? cobertura,
        bool conferirIndices = false)
    {
        var pendente = !string.IsNullOrWhiteSpace(cobertura);
        if (pendente) resultado += Environment.NewLine + cobertura;
        if (conferirIndices) resultado += Environment.NewLine + "Confira os índices da proposta da IA antes de concluir.";
        return new(incompatibilidades || pendente || conferirIndices ? TomDaEntrega.Atencao : TomDaEntrega.Sucesso, titulo, resultado);
    }

    // A notificação pode aparecer na tela bloqueada. Os detalhes do manifesto ficam no Editor.
    internal static AvisoDaEntrega Notificacao(bool paraRevisao, bool reauditoria, string? avisoCobertura,
        string? coberturaReauditoria = null, bool incompatibilidades = false, bool conferirIndices = false)
    {
        if (paraRevisao) return new(TomDaEntrega.Atencao, "Relatório para revisão", "Confira as ressalvas antes de prosseguir.");
        if (!reauditoria)
            return !string.IsNullOrWhiteSpace(avisoCobertura)
                ? new(TomDaEntrega.Atencao, ConferenciaPendente, "Confira os pontos pendentes no Editor.")
                : new(TomDaEntrega.Sucesso, "Análise concluída", "Relatório pronto para revisão.");
        if (!string.IsNullOrWhiteSpace(coberturaReauditoria))
            return new(TomDaEntrega.Atencao, ReauditoriaPendente, incompatibilidades
                ? "Confira a cobertura e as alterações não aplicadas no Editor."
                : "Confira a cobertura da reauditoria no Editor.");
        if (incompatibilidades || conferirIndices)
            return new(TomDaEntrega.Atencao, "Reauditoria concluída com ressalvas", incompatibilidades
                ? "Confira as alterações não aplicadas no Editor." : "Confira a proposta no Editor.");
        return new(TomDaEntrega.Sucesso, "Reauditoria concluída", "Confira o resultado da revisão no relatório.");
    }
}
