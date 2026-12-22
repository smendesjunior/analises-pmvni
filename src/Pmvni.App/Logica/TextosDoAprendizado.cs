using System.Globalization;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Os textos do bloco «Aprendizado do analista» dos Ajustes (2026-12-21): os números em frases, para quem não é de programação.</summary>
public static class TextosDoAprendizado
{
    public const int Linhas = 5;
    const int MaximoDoTitulo = 90;

    public const string SemRegistro =
        "Ainda não há nada registrado. O registro começa no próximo despacho que você emitir a partir de um relatório.";

    static string N(int n, string um, string varios) => n == 1 ? "1 " + um : n.ToString(CultureInfo.GetCultureInfo("pt-BR")) + " " + varios;

    /// <summary>Relatórios considerados; itens gerados, mantidos, editados e retirados; e o aproveitamento.</summary>
    public static string Resumo(ResumoDoAprendizado r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.Relatorios == 0) return SemRegistro;
        return $"{N(r.Relatorios, "relatório considerado", "relatórios considerados")}. A IA gerou {N(r.Gerados, "item", "itens")}: " +
            $"{N(r.Mantidos, "mantido", "mantidos")}, {N(r.Editados, "editado", "editados")} e {N(r.Removidos, "retirado", "retirados")}. " +
            $"Aproveitamento: {RevisaoDoAprendizado.Percentual(r.Aproveitamento)} dos itens gerados ficaram no relatório.";
    }

    /// <summary>Os itens mais retirados (lista curta); null se nenhum foi retirado.</summary>
    public static string? Retirados(ResumoDoAprendizado r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return Lista("O que você mais retira:", RevisaoDoAprendizado.MaisRetirados(r, Linhas)
            .Select(i => $"{Titulo(i.Titulo.Length > 0 ? i.Titulo : i.Id)}: retirado em {i.Removidos} de {RevisaoDoAprendizado.Vezes(i.Relatorios)}"));
    }

    /// <summary>Os itens que o analista acrescenta (lista curta); null se não acrescentou nenhum.</summary>
    public static string? Acrescentados(ResumoDoAprendizado r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return Lista("O que você costuma acrescentar:",
            r.Acrescentados.Take(Linhas).Select(a => $"{Titulo(a.Titulo)}: em {RevisaoDoAprendizado.Vezes(a.Relatorios)}"));
    }

    /// <summary>A reanálise do processo aberto conferida com o veredito anterior.</summary>
    public static string Gabarito(ResultadoDoGabarito g)
    {
        ArgumentNullException.ThrowIfNull(g);
        return "Relatório aberto, nova análise de um processo já revisto. " + g.Texto;
    }

    static string Titulo(string texto)
    {
        var cortado = VereditoDoAnalista.Cortar(texto, MaximoDoTitulo);
        return cortado.Length < texto.Trim().Length ? cortado + "…" : cortado;
    }

    static string? Lista(string titulo, IEnumerable<string> linhas)
    {
        var lista = linhas.ToList();
        return lista.Count == 0 ? null : titulo + Environment.NewLine + string.Join(Environment.NewLine, lista.Select(l => "• " + l));
    }
}
