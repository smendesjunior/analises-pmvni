using System.Text.Json.Nodes;

namespace Pmvni.Revisao;

/// <summary>O <see cref="TextoRico"/> em JSON, para o rascunho do despacho guardado em disco (2026-12-07): parágrafos com alinhamento, lista,
/// trechos (texto, negrito, itálico, sublinhado, tachado, tamanho, marca-texto) ou a tabela (linhas › células › trechos).</summary>
public static class TextoRicoJson
{
    public static JsonArray Escrever(TextoRico t)
    {
        ArgumentNullException.ThrowIfNull(t);
        var ps = new JsonArray();
        foreach (var p in t.Paragrafos)
        {
            var o = new JsonObject { ["alinhamento"] = p.Alinhamento.ToString(), ["lista"] = p.Lista.ToString() };
            if (p.Tabela is { } tabela)
                o["tabela"] = new JsonArray(tabela.Select(l => (JsonNode)new JsonArray(l.Select(c => (JsonNode)Trechos(c)).ToArray())).ToArray());
            else o["trechos"] = Trechos(p.Trechos);
            ps.Add(o);
        }
        return ps;
    }

    static JsonArray Trechos(IEnumerable<TrechoRico> trechos) => new(trechos.Select(x =>
    {
        var o = new JsonObject { ["texto"] = x.Texto };
        if (x.Fonte is not null) o["fonte"] = x.Fonte;
        if (x.Posicao is not null) o["posicao"] = x.Posicao;
        if (x.Cor is not null) o["cor"] = x.Cor;
        if (x.Negrito) o["negrito"] = true;
        if (x.Italico) o["italico"] = true;
        if (x.Sublinhado) o["sublinhado"] = true;
        if (x.Tachado) o["tachado"] = true;
        if (x.TamanhoPt is { } pt) o["tamanho_pt"] = pt;
        if (x.Marca != CorMarcaTexto.Nenhuma) o["marca"] = x.Marca.ToString();
        return (JsonNode)o;
    }).ToArray());

    /// <summary>null = não é um texto formatado gravado por <see cref="Escrever"/>.</summary>
    public static TextoRico? Ler(JsonNode? n)
    {
        if (n is not JsonArray ps) return null;
        var lista = new List<ParagrafoRico>();
        foreach (var p in ps.OfType<JsonObject>())
        {
            var alinhamento = Enum.TryParse<AlinhamentoRico>(Texto(p["alinhamento"]), out var a) ? a : AlinhamentoRico.Padrao;
            var tipoLista = Enum.TryParse<ListaRica>(Texto(p["lista"]), out var l) ? l : ListaRica.Nenhuma;
            if (p["tabela"] is JsonArray tabela)
                lista.Add(ParagrafoRico.DeTabela(tabela.OfType<JsonArray>().Select(linha => linha.OfType<JsonArray>().Select(LerTrechos))));
            else lista.Add(new ParagrafoRico(LerTrechos(p["trechos"] as JsonArray ?? []), alinhamento, tipoLista));
        }
        return new TextoRico(lista);
    }

    static List<TrechoRico> LerTrechos(JsonArray a) => a.OfType<JsonObject>().Select(o => new TrechoRico(Texto(o["texto"]) ?? "",
        Bool(o["negrito"]), Bool(o["italico"]), Bool(o["sublinhado"]), Bool(o["tachado"]),
        o["tamanho_pt"] is JsonValue v && v.TryGetValue<double>(out var pt) ? pt : null,
        Enum.TryParse<CorMarcaTexto>(Texto(o["marca"]), out var m) ? m : CorMarcaTexto.Nenhuma,
        Texto(o["cor"]) is { Length: 6 } cor && cor.All(Uri.IsHexDigit) ? cor.ToUpperInvariant() : null,
        Texto(o["fonte"]) is { Length: > 0 and <= 64 } fonte ? fonte : null,
        Texto(o["posicao"]) is "superscript" or "subscript" ? Texto(o["posicao"]) : null)).ToList();

    static string? Texto(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static bool Bool(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
}
