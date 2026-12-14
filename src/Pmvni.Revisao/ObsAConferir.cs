using System.Globalization;
using System.Text.Json.Nodes;

namespace Pmvni.Revisao;

/// <summary>Observação interna exibida na janela do item e dispensada por “Marcar como conferido”.</summary>
public static class ObsAConferir
{
    public const string Campo = "conferir";

    /// <summary>O texto do campo (vários motivos separados por "; "); null se o item não tem o campo ou ele está vazio.</summary>
    public static string? Texto(ItemRevisao it) =>
        it.Outros[Campo] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    /// <summary>Motivo pendente para a janela do item. Pacotes antigos podem trazer apenas a situação interna.</summary>
    public static string? TextoNaJanela(Projeto p, ItemRevisao it)
    {
        if (!it.Incluido || !TextosRevisados.CampoVisivel(p, it.Id, Campo)) return null;
        if (Texto(it) is { } motivo) return motivo;
        if ((it.Situacao.Revisada ?? it.Situacao.Original?.ToString()) != "DECISAO_DO_ANALISTA") return null;
        return it.Outros["id"]?.ToString() is { } id
            && p.Documento["notas_pendencias_normativas"] is JsonObject notas
            && notas[id] is JsonValue v && v.TryGetValue<string>(out var nota) && !string.IsNullOrWhiteSpace(nota)
            ? nota.Trim()
            : "Conferir a verificação técnica e a base legal do item.";
    }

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
            // O próprio aviso do mapa pode conter "; ". Compare o aviso completo entre delimitadores.
            if (atual is not null && (motivo.Contains("; ", StringComparison.Ordinal)
                ? ("; " + atual.TrimEnd('.') + "; ").Contains("; " + motivo + "; ", StringComparison.Ordinal)
                : atual.Split("; ").Any(m => string.Equals(m.Trim().TrimEnd('.'), motivo, StringComparison.Ordinal)))) continue;
            it.Outros[Campo] = atual is null ? motivo : atual.TrimEnd('.', ' ') + "; " + motivo;
            if (!it.Chaves.Contains(Campo)) it.Chaves.Add(Campo);
        }
        return alvos.Select(i => i.Outros["id"]?.ToString() ?? i.Id).ToList();
    }
}
