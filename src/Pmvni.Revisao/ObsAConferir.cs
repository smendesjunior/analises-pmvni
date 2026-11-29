using System.Globalization;
using System.Text.Json.Nodes;

namespace Pmvni.Revisao;

/// <summary>O campo <c>conferir</c> de um item (contrato C1, 29/11/2026): o que a montagem automática (o gerador do plugin ou o próprio
/// Editor ao validar a entrega) deixou para o analista conferir. Fica nas chaves do item que o editor não modela
/// (<see cref="ItemRevisao.Outros"/>); enquanto visível, sai ao fim da verificação como o parágrafo
/// "Obs.: resultado a conferir pelo analista — …" (<see cref="DadosEfetivos"/>). "Marcar como conferido" o esconde
/// (<see cref="DefinirVisibilidadeDoCampo"/>, com histórico e Desfazer); escondido, some da tela e do PDF.</summary>
public static class ObsAConferir
{
    public const string Campo = "conferir";
    public const string Prefixo = "Obs.: resultado a conferir pelo analista — ";

    /// <summary>O texto do campo (vários motivos separados por "; "); null se o item não tem o campo ou ele está vazio.</summary>
    public static string? Texto(ItemRevisao it) =>
        it.Outros[Campo] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    /// <summary>O item tem Obs. a conferir que ainda aparece no relatório.</summary>
    public static bool Visivel(Projeto p, ItemRevisao it) => Texto(it) is not null && TextosRevisados.CampoVisivel(p, it.Id, Campo);

    /// <summary>O parágrafo impresso ("Obs.: resultado a conferir pelo analista — motivo."), ou null se não há o que imprimir.</summary>
    public static string? Paragrafo(Projeto p, ItemRevisao it) =>
        Visivel(p, it) ? Prefixo + Texto(it)!.TrimEnd('.', ' ') + "." : null;

    /// <summary>Os itens incluídos com Obs. visível (os que o aviso da abertura conta).</summary>
    public static int ItensVisiveis(Projeto p) => p.Incluidos.Count(i => Visivel(p, i));

    /// <summary>O texto do aviso da abertura ("2 itens com Obs. a conferir…"); null se não há nenhum visível.</summary>
    public static string? Aviso(Projeto p) => ItensVisiveis(p) switch
    {
        0 => null,
        1 => "1 item com Obs. a conferir. Abra o item, confira e use \"Marcar como conferido\"; a Obs. sai do relatório.",
        var n => $"{n} itens com Obs. a conferir. Abra cada item, confira e use \"Marcar como conferido\"; a Obs. sai do relatório.",
    };

    /// <summary>O primeiro item incluído cujo título efetivo tem um dos <paramref name="termos"/> (sem acento nem caixa); null se nenhum.
    /// Usado para escolher o item que recebe a Obs. (veio do orquestrador em 29/11/2026, para a abertura do pacote usar o mesmo critério).</summary>
    public static ItemRevisao? ItemPorAssunto(Projeto p, params string[] termos)
    {
        static string Simples(string s) => string.Concat(s.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
        var procurados = termos.Select(Simples).ToArray();
        return p.Incluidos.FirstOrDefault(i => DadosEfetivos.TextoEfetivo(p, i, "titulo") is { } t && Simples(t) is var titulo &&
            procurados.Any(termo => titulo.Contains(termo, StringComparison.Ordinal)));
    }

    /// <summary>Acrescenta <paramref name="motivo"/> ao campo dos itens com o <c>id</c> interno em <paramref name="idsInternos"/>; sem nenhum
    /// deles no relatório, ao item de <paramref name="reserva"/> (o último incluído, se não vier). O motivo já presente não se repete.
    /// Devolve os ids internos (ou os do editor, sem id interno) dos itens anotados. Uso na importação da entrega, antes do histórico.</summary>
    public static IReadOnlyList<string> Acrescentar(Projeto p, IEnumerable<string>? idsInternos, string motivo, Func<Projeto, ItemRevisao?>? reserva = null)
    {
        motivo = motivo.Trim().TrimEnd('.', ';', ' ');
        if (motivo.Length == 0) return [];
        var ids = (idsInternos ?? []).ToHashSet(StringComparer.Ordinal);
        var alvos = p.Itens.Where(i => i.Incluido && i.Outros["id"]?.ToString() is { } id && ids.Contains(id)).ToList();
        if (alvos.Count == 0 && (reserva?.Invoke(p) ?? p.Incluidos.LastOrDefault()) is { } unico) alvos.Add(unico);
        foreach (var it in alvos)
        {
            var atual = Texto(it);
            if (atual is not null && atual.Split("; ").Any(m => string.Equals(m.Trim().TrimEnd('.'), motivo, StringComparison.Ordinal))) continue;
            it.Outros[Campo] = atual is null ? motivo : atual.TrimEnd('.', ' ') + "; " + motivo;
            if (!it.Chaves.Contains(Campo)) it.Chaves.Add(Campo);
        }
        return alvos.Select(i => i.Outros["id"]?.ToString() ?? i.Id).ToList();
    }
}
