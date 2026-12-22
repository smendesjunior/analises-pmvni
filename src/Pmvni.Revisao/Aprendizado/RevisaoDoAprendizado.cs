using System.Globalization;
using System.Text;

namespace Pmvni.Revisao;

/// <summary>«Exportar para revisão»: um texto para ler (Markdown) com os candidatos à revisão periódica do kit — os itens que o analista
/// mais retira, os que ele acrescenta com frequência e as redações dele. Só números e textos de itens; nenhum dado de processo.</summary>
public static class RevisaoDoAprendizado
{
    static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>Entram como "muito retirados" os itens vistos em pelo menos dois relatórios e retirados em metade deles ou mais.</summary>
    public static IReadOnlyList<LicaoDoItem> MaisRetirados(ResumoDoAprendizado r, int maximo = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Itens.Where(i => i.Removidos > 0)
            .OrderByDescending(i => i.Removidos).ThenByDescending(i => i.Removidos / (double)i.Relatorios).ThenBy(i => i.Id, StringComparer.Ordinal)
            .Take(maximo).ToList();
    }

    public static string Percentual(double? parte) => parte is { } p ? (p * 100).ToString("0", PtBr) + "%" : "—";

    public static string Markdown(ResumoDoAprendizado r, DateTimeOffset agora)
    {
        ArgumentNullException.ThrowIfNull(r);
        var sb = new StringBuilder();
        void L(string linha = "") => sb.Append(linha).Append('\n');
        L("# Aprendizado do analista: revisão");
        L();
        L($"Gerado em {agora.ToLocalTime().ToString("dd/MM/yyyy 'às' HH:mm", PtBr)} pelo Editor de Relatórios PMVNI.");
        L();
        L("Este arquivo resume o que o analista fez com os itens que a IA gerou. Serve para a revisão periódica do kit de análise: " +
          "o que retirar, o que acrescentar e como redigir. Não traz número de processo, nome de requerente nem endereço; confira os " +
          "textos antes de compartilhar, porque as redações vêm dos relatórios.");
        L();
        L("## Resumo");
        L();
        L($"- Relatórios considerados: {r.Relatorios}");
        L($"- Itens gerados pela IA: {r.Gerados}");
        L($"- Mantidos sem mudança: {r.Mantidos}");
        L($"- Editados (texto ou situação): {r.Editados}");
        L($"- Retirados: {r.Removidos}");
        L($"- Aproveitamento (mantidos + editados): {Percentual(r.Aproveitamento)}");
        if (r.SemIdentificacao > 0)
            L($"- Itens sem identificação fixa (entram nos totais, mas não nas listas por item): {r.SemIdentificacao}");
        L();

        L("## Itens mais retirados");
        L();
        var retirados = MaisRetirados(r).Where(i => i.Relatorios >= 2 && i.Removidos * 2 >= i.Relatorios).ToList();
        if (retirados.Count == 0) L("Nenhum item foi retirado em metade ou mais dos relatórios em que apareceu (com pelo menos dois relatórios).");
        else
        {
            L("| Item | Grupo | Seção | Relatórios | Retirado | Mantido | Editado | No despacho |");
            L("|---|---|---|---|---|---|---|---|");
            foreach (var i in retirados)
                L($"| {Celula(Nome(i))} | {Numero(i.Grupo)} | {Numero(i.Secao)} | {i.Relatorios} | {i.Removidos} | {i.Mantidos} | {i.Editados} | {i.NoDespacho} |");
        }
        L();

        L("## Itens editados com frequência");
        L();
        var editados = r.Itens.Where(i => i.Relatorios >= 2 && i.Editados * 2 >= i.Relatorios)
            .OrderByDescending(i => i.Editados).ThenBy(i => i.Id, StringComparer.Ordinal).ToList();
        if (editados.Count == 0) L("Nenhum item foi editado em metade ou mais dos relatórios em que apareceu (com pelo menos dois relatórios).");
        else
        {
            L("| Item | Grupo | Seção | Relatórios | Editado | Situação trocada |");
            L("|---|---|---|---|---|---|");
            foreach (var i in editados)
                L($"| {Celula(Nome(i))} | {Numero(i.Grupo)} | {Numero(i.Secao)} | {i.Relatorios} | {i.Editados} | {i.Reclassificados} |");
        }
        L();

        L("## Itens acrescentados pelo analista");
        L();
        if (r.Acrescentados.Count == 0) L("O analista não acrescentou itens.");
        else
            foreach (var a in r.Acrescentados)
            {
                L($"- **{a.Titulo}** ({Vezes(a.Relatorios)}{(a.Grupo is { } g ? $"; grupo {g}" : "")}{(a.Secao is { } s ? $", seção {s}" : "")})");
                if (a.Providencia.Length > 0) L($"  - Providência: {a.Providencia}");
            }
        L();

        L("## Redações do analista");
        L();
        var redacoes = r.Itens.Where(i => !string.IsNullOrWhiteSpace(i.RedacaoDoAnalista)).ToList();
        if (redacoes.Count == 0) L("Nenhuma providência foi reescrita à mão.");
        else
            foreach (var i in redacoes)
            {
                L($"- **{Nome(i)}**");
                L($"  - {i.RedacaoDoAnalista}");
            }
        L();
        return sb.ToString();
    }

    /// <summary>Como o item aparece para quem lê: o título e, entre parênteses, o código que a IA usa.</summary>
    public static string Nome(LicaoDoItem i)
    {
        ArgumentNullException.ThrowIfNull(i);
        return i.Titulo.Length > 0 ? $"{i.Titulo} ({i.Id})" : i.Id;
    }

    public static string Vezes(int relatorios) => relatorios == 1 ? "1 relatório" : $"{relatorios} relatórios";

    static string Numero(int? n) => n is { } v ? v.ToString(CultureInfo.InvariantCulture) : "—";
    static string Celula(string texto) => texto.Replace("|", "\\|", StringComparison.Ordinal);
}
