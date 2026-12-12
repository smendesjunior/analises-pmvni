using System.Globalization;

namespace Pmvni.Revisao;

/// <summary>Texto da indicação na prévia e no modelo oficial. O projeto guarda só os campos manuais e os vínculos.</summary>
public sealed record LegendaFigura(string Elemento, string Texto, string Itens);

public static partial class CamadaFiguras
{
    /// <summary>Também reconhece vínculos alterados em pacotes anteriores à marca vinculo_revisado.</summary>
    public static bool VinculoDoEditor(Projeto p, Marcacao m) =>
        m.NotaOriginal is null || m.VinculoRevisado ||
        Citacoes.Imprimir(m.Itens, id => p.Item(id)?.NumeroOriginal, _ => null) != TextoDe(m.NotaOriginal["itens"]);

    /// <summary>Somente o texto visível e já preenchido. Mantém a numeração das citações internas da providência.</summary>
    public static string CampoVinculado(Projeto p, ItemRevisao item, string campo)
    {
        if (!item.Incluido || !TextosRevisados.CampoVisivel(p, item.Id, campo)) return "";
        var texto = DadosEfetivos.TextoEfetivo(p, item, campo)?.Trim() ?? "";
        return item.Criado && ItemNovo.Textos.GetValueOrDefault(campo) == texto ? "" : texto;
    }

    public static LegendaFigura Legenda(Projeto p, Marcacao m)
    {
        var referencia = ItensImpressos(p, m);
        if (!m.Numerada || !VinculoDoEditor(p, m)) return new(m.Elemento, m.Texto, referencia);
        if (referencia.Length == 0) return new(m.Elemento, m.Texto, "Marcação manual");

        var ids = ItensCitados(m.Itens).Distinct(StringComparer.Ordinal).ToList();
        var elemento = m.Elemento;
        if (ids.Count == 1 && elemento is "Ponto indicado" or "Região marcada" && p.Item(ids[0]) is { } unico)
        {
            var titulo = CampoVinculado(p, unico, "titulo").TrimEnd('.').TrimEnd();
            if (titulo.Length > 0) elemento = titulo;
        }

        // Não escrever a providência em m.Texto. Ao desvincular, a observação do analista continua intacta.
        var partes = new List<string>();
        if (!string.IsNullOrWhiteSpace(m.Texto)) partes.Add(m.Texto);
        foreach (var id in ids)
        {
            if (p.Item(id) is not { Incluido: true } item) continue;
            var solucao = CampoVinculado(p, item, "providencia");
            if (solucao.Length == 0 || MesmoTexto(solucao, m.Texto) || MesmoTexto(solucao, elemento)) continue;
            if (ids.Count > 1 && p.NumeroAtual(id) is { } n)
                solucao = "Item " + n.ToString("D2", CultureInfo.InvariantCulture) + " — " + solucao;
            if (partes.Count > 0 && !char.IsPunctuation(partes[^1][^1])) partes[^1] += ".";
            partes.Add(solucao);
        }
        return new(elemento, string.Join(" ", partes), referencia);
    }

    static bool MesmoTexto(string a, string b) =>
        string.Equals(a.Trim().TrimEnd('.'), b.Trim().TrimEnd('.'), StringComparison.OrdinalIgnoreCase);
}
