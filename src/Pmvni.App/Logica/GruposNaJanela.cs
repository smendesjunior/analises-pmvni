using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Uma edição que a janela do grupo do despacho manda aplicar: a chave do trecho (<see cref="ConteudoDespacho.AplicarEdicao"/>),
/// o texto puro e, no texto do despacho, a formatação (<see cref="ConteudoDespacho.AplicarEdicaoRica"/>).</summary>
public sealed record EdicaoDeCampo(string Chave, string Texto, TextoRico? Rico);

/// <summary>As contas da janela flutuante do grupo do despacho (2026-12-06), fora da interface para os testes: o que conta como edição
/// pendente e o texto do tipo de obra montado pelas caixas.</summary>
public static class GruposNaJanela
{
    /// <summary>Uma caixa de uma linha mudou em relação ao gravado (espaços e quebras normalizados, como no relatório).</summary>
    public static bool LinhaMudou(string texto, string gravado) =>
        TextoEditado.Normalizar(texto ?? "") != TextoEditado.Normalizar(gravado ?? "");

    /// <summary>O texto do editor completo mudou em relação ao que ele abriu (o texto ou qualquer formatação).</summary>
    public static bool RicoMudou(TextoRico novo, TextoRico carregado) =>
        novo.TextoPlano != carregado.TextoPlano || novo.ToString() != carregado.ToString();

    /// <summary>O editor completo tem edição pendente: só depois de carregado (auditoria 2026-12-07: a caixa do RichEditBox só recebe o
    /// texto depois de aparecer na tela; lida antes disso ela está vazia, e o vazio parecia uma edição que, aplicada no "Concluir" ou
    /// mantida ao remontar a janela, apagava o texto da exigência).</summary>
    public static bool RicoPendente(bool carregado, TextoRico lido, TextoRico aberto) => carregado && RicoMudou(lido, aberto);

    /// <summary>A janela aberta pode ser atualizada no lugar (os mesmos campos, na mesma ordem e do mesmo tipo) em vez de remontada
    /// (auditoria 2026-12-07: remontar a cada edição aplicada perdia o foco e o cursor e cancelava a IA pedida em outro campo).</summary>
    public static bool MesmaEstrutura(GrupoDespacho atual, GrupoDespacho novo)
    {
        ArgumentNullException.ThrowIfNull(atual);
        ArgumentNullException.ThrowIfNull(novo);
        return atual.Id == novo.Id && atual.Campos.Select(c => (c.Chave, c.Tipo)).SequenceEqual(novo.Campos.Select(c => (c.Chave, c.Tipo)));
    }

    /// <summary>O tipo de obra gravado ("obra nova, ampliação de obra e regularização"): as opções marcadas e o que não é opção (o "Outro").</summary>
    public static (IReadOnlyList<string> Marcadas, string Outro) LerIntervencao(string valor)
    {
        var partes = (valor ?? "").Replace(" e ", ",", StringComparison.Ordinal)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var marcadas = ConteudoDespacho.NomesDasIntervencoes.Where(n => partes.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        var outro = string.Join(", ", partes.Where(n => !ConteudoDespacho.NomesDasIntervencoes.Contains(n, StringComparer.OrdinalIgnoreCase)));
        return (marcadas, outro);
    }

    /// <summary>O texto a aplicar em <see cref="ConteudoDespacho.ChaveIntervencao"/>: as opções marcadas e o "Outro" digitado.</summary>
    public static string Intervencao(IEnumerable<string> marcadas, string outro) =>
        string.Join(", ", marcadas.Concat(string.IsNullOrWhiteSpace(outro) ? [] : [outro.Trim().Replace(" e ", ", ", StringComparison.Ordinal)]));

    /// <summary>O rodapé da janela: quantas edições ainda não foram aplicadas ao despacho.</summary>
    public static string Rodape(int pendentes) => pendentes switch
    {
        <= 0 => "Sem edições pendentes",
        1 => "1 edição não aplicada",
        _ => pendentes + " edições não aplicadas",
    };
}
