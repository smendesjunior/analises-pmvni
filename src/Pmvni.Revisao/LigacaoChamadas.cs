using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Composicao.Kit;

namespace Pmvni.Revisao;

/// <summary>A chamada do diagrama dos índices é ligada a uma linha da tabela de índices, sem campo novo no arquivo: o título da chamada
/// casa com o nome do índice (sem acento, caixa nem sigla entre parênteses) ou, se não casa, a âncora conhecida aponta para ele
/// (lote → área do terreno, permeável → permeabilidade, edificação → ocupação, altura → gabarito, lateral → recuo lateral).
/// Mudou a situação do índice (cálculo, menu ou veredito): a chamada ligada acompanha, no mesmo lote, enquanto a situação dela for a que
/// o índice dava antes. Mudada à mão, ela fica.</summary>
public static partial class LigacaoChamadas
{
    static readonly (string Ancora, string[] Palavras)[] PorAncora =
    [
        ("lote", ["area do terreno", "area do lote", "terreno"]),
        ("permeavel", ["permeabilidade"]),
        ("edificacao", ["ocupacao"]),
        ("altura", ["gabarito", "altura"]),
        ("lateral", ["recuo lateral", "afastamento lateral"]),
    ];

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Parenteses();

    /// <summary>O texto sem acento, em minúsculas, sem o que está entre parênteses e sem pontuação nas pontas.</summary>
    static string Normalizar(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sem = Parenteses().Replace(s, " ");
        var b = new StringBuilder();
        foreach (var ch in sem.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) b.Append(char.ToLowerInvariant(ch));
        return string.Join(' ', b.ToString().Split([' ', '\t', '\r', '\n', '.', ':', ';', ','], StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>O índice (<c>indices/NN</c>) a que a chamada está ligada; null se a linha não é chamada ou não casa com nenhum índice.</summary>
    public static string? IndiceDaChamada(Projeto p, string linhaChamada)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (!TabelasRevisao.TentarLer(linhaChamada, out var bloco, out _) || bloco != TabelasRevisao.Chamadas || TabelasRevisao.Original(p, linhaChamada) is not { } chamada)
            return null;
        var indices = TabelasRevisao.Ids(p).Where(id => TabelasRevisao.TentarLer(id, out var b, out _) && b == TabelasRevisao.Indices).ToList();
        var titulo = Normalizar(TabelasRevisao.TextoEfetivo(p, linhaChamada, "titulo"));
        if (titulo.Length > 0)
            foreach (var id in indices)
                if (Normalizar(TabelasRevisao.TextoEfetivo(p, id, "nome")) == titulo || Normalizar(TabelasRevisao.TextoOriginal(p, id, "nome")) == titulo) return id;
        if (chamada["ancora"] is JsonValue v && v.TryGetValue<string>(out var ancora))
            foreach (var (a, palavras) in PorAncora)
                if (a == ancora)
                    foreach (var id in indices)
                    {
                        var nome = Normalizar(TabelasRevisao.TextoEfetivo(p, id, "nome"));
                        if (palavras.Any(w => nome.Contains(w, StringComparison.Ordinal))) return id;
                    }
        return null;
    }

    /// <summary>O cabeçalho da janela de uma chamada (5.2.1, docs/esbocos-janela/4-chamada.png): "CHAMADA 5 · DIAGRAMA DOS ÍNDICES" em
    /// cima e, como título, o nome do índice ligado (sem ligação, o título da chamada).</summary>
    public static (string Tipo, string Titulo) CabecalhoDaJanela(Projeto p, string linhaChamada)
    {
        ArgumentNullException.ThrowIfNull(p);
        var tipo = TabelasRevisao.TentarLer(linhaChamada, out _, out var n)
            ? "CHAMADA " + n.ToString(CultureInfo.InvariantCulture) + " · DIAGRAMA DOS ÍNDICES" : TabelasRevisao.Rotulo(linhaChamada);
        var titulo = IndiceDaChamada(p, linhaChamada) is { } indice && TabelasRevisao.TextoEfetivo(p, indice, "nome") is { Length: > 0 } nome ? nome
            : TabelasRevisao.TextoEfetivo(p, linhaChamada, "titulo") is { Length: > 0 } t ? t : TabelasRevisao.Rotulo(linhaChamada);
        return (tipo, titulo.Trim());
    }

    /// <summary>A situação da chamada para uma situação do índice: as duas usam o mesmo vocabulário (<see cref="Situacoes.SitIndice"/>);
    /// o que não é dele vira "falta comprovar".</summary>
    public static string SituacaoDaChamada(string? situacaoIndice) =>
        situacaoIndice is not null && Situacoes.SitIndice.Contains(situacaoIndice) ? situacaoIndice : "PENDENTE";

    /// <summary>As chamadas ligadas a este índice.</summary>
    public static IReadOnlyList<string> ChamadasDoIndice(Projeto p, string indice) =>
        TabelasRevisao.Ids(p).Where(id => TabelasRevisao.TentarLer(id, out var b, out _) && b == TabelasRevisao.Chamadas && IndiceDaChamada(p, id) == indice).ToList();

    /// <summary>Os comandos que levam as chamadas ligadas ao índice à nova situação dele: só as que seguiam a situação de antes.
    /// <paramref name="depois"/> é o projeto já com a mudança do índice.</summary>
    internal static List<Comando> Acompanhar(Projeto depois, string indice, string? situacaoAntes)
    {
        var r = new List<Comando>();
        var nova = TabelasRevisao.SituacaoEfetiva(depois, indice);
        if (situacaoAntes is null || nova is null || situacaoAntes == nova) return r;
        var deAntes = SituacaoDaChamada(situacaoAntes);
        var deAgora = SituacaoDaChamada(nova);
        foreach (var ch in ChamadasDoIndice(depois, indice))
            if (TabelasRevisao.SituacaoEfetiva(depois, ch) == deAntes && deAntes != deAgora) r.Add(new DefinirSituacao(ch, deAgora));
        return r;
    }

    /// <summary>O índice a que o comando se refere, se ele é linha de índice; senão null.</summary>
    internal static string? IndiceDoComando(Comando c) =>
        TabelasRevisao.TentarLer(c.Item, out var b, out _) && b == TabelasRevisao.Indices ? c.Item : null;
}
