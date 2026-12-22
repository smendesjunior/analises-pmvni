using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Revisao;

/// <summary>A nova análise de um processo conferida com o veredito anterior do mesmo processo. Dos itens que o analista aproveitou
/// (manteve ou editou), quantos a nova análise trouxe; dos que ele retirou, quantos voltaram; e os ids que não existiam antes. Só entram os
/// itens com id fixo (os demais não se reconhecem de uma análise para a outra).</summary>
public sealed record ResultadoDoGabarito(
    int Aproveitados, IReadOnlyList<string> AproveitadosQueVieram, IReadOnlyList<string> AproveitadosAusentes,
    int Retirados, IReadOnlyList<string> RetiradosQueVoltaram, IReadOnlyList<string> Novos)
{
    /// <summary>Uma frase para a tela.</summary>
    public string Texto =>
        $"Dos {Itens(Aproveitados)} que você aproveitou na análise anterior, a nova trouxe {AproveitadosQueVieram.Count}; " +
        $"dos {Itens(Retirados)} que você retirou, {(RetiradosQueVoltaram.Count == 1 ? "1 voltou" : RetiradosQueVoltaram.Count + " voltaram")}; " +
        $"{(Novos.Count == 1 ? "1 item é novo" : Novos.Count + " itens são novos")}.";

    static string Itens(int n) => n == 1 ? "1 item" : n + " itens";
}

public static class GabaritoDoAnalista
{
    /// <summary>Confere os ids da nova análise (como vieram no <c>dados.json</c>, com ou sem o sufixo <c>-GNN</c>) com o veredito anterior.</summary>
    public static ResultadoDoGabarito Comparar(VereditoDoRelatorio anterior, IEnumerable<string?> idsDaNovaAnalise)
    {
        ArgumentNullException.ThrowIfNull(anterior);
        ArgumentNullException.ThrowIfNull(idsDaNovaAnalise);
        var novos = idsDaNovaAnalise.Select(VereditoDoAnalista.IdNormalizado).OfType<string>().ToHashSet(StringComparer.Ordinal);
        // O mesmo id duas vezes no relatório anterior: aproveitado se algum ficou.
        var aproveitados = anterior.Itens.Where(i => i.Id is not null && i.Destino != ItemDoVeredito.Removido).Select(i => i.Id!)
            .ToHashSet(StringComparer.Ordinal);
        var retirados = anterior.Itens.Where(i => i.Id is not null && i.Destino == ItemDoVeredito.Removido).Select(i => i.Id!)
            .Where(id => !aproveitados.Contains(id)).ToHashSet(StringComparer.Ordinal);
        static List<string> Ordem(IEnumerable<string> ids) => ids.Order(StringComparer.Ordinal).ToList();
        return new ResultadoDoGabarito(
            aproveitados.Count, Ordem(aproveitados.Where(novos.Contains)), Ordem(aproveitados.Where(id => !novos.Contains(id))),
            retirados.Count, Ordem(retirados.Where(novos.Contains)),
            Ordem(novos.Where(id => !aproveitados.Contains(id) && !retirados.Contains(id))));
    }

    /// <summary>Os ids dos itens de um <c>dados.json</c> (null para o item sem id); vazio se o arquivo não se lê.</summary>
    public static IReadOnlyList<string?> IdsDosDados(byte[] dadosJson)
    {
        ArgumentNullException.ThrowIfNull(dadosJson);
        try
        {
            if (JsonFiel.Ler(dadosJson)["itens"] is not JsonArray itens) return [];
            return itens.Select(i => i is JsonObject o && o["id"] is JsonValue v ? v.TryGetValue<string>(out var s) ? s : v.ToString() : null).ToList();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return []; }
    }

    /// <summary>O veredito mais recente de outro relatório do mesmo processo (pela chave do processo); null se não há.</summary>
    public static VereditoDoRelatorio? AnteriorDoProcesso(IEnumerable<VereditoDoRelatorio> vereditos, string? processo, string relatorioAtual)
    {
        ArgumentNullException.ThrowIfNull(vereditos);
        if (string.IsNullOrEmpty(processo)) return null;
        return vereditos.Where(v => v.Processo == processo && v.Relatorio != relatorioAtual).OrderBy(v => v.Em).LastOrDefault();
    }
}
