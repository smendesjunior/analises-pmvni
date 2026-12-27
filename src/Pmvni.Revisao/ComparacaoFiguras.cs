using System.Globalization;
using System.Text.Json.Nodes;

namespace Pmvni.Revisao;

/// <summary>Comparar com o original, parte das figuras: o que a camada de edição mudou em relação às figuras recebidas (figuras incluídas,
/// excluídas, textos, marcações incluídas, removidas, movidas e legendas editadas). Vazio = nenhuma figura mudou.</summary>
public static class ComparacaoFiguras
{
    public static IReadOnlyList<string> Linhas(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var linhas = new List<string>();
        if (p.Figuras is null) return linhas;
        var iniciais = CamadaFiguras.Inicial(p).ToDictionary(f => f.Id, StringComparer.Ordinal);
        var ordemInicial = p.Figuras.Where(f => f.Incluida && f.Origem.HasValue).OrderBy(f => f.Origem).ToArray();
        var indiceOriginal = 0;
        var numero = 0;
        foreach (var f in p.Figuras)
        {
            if (f.Incluida) numero++;
            var rotulo = f.Incluida ? "Figura " + numero.ToString(CultureInfo.InvariantCulture) : "Figura excluída";
            var detalhes = new List<string>();
            iniciais.TryGetValue(f.Id, out var ini);
            if (ini is null)
                detalhes.Add(f.TextoBase("_copia_de").Length > 0
                    ? "Figura duplicada." : "Recorte de prancha incluído" + Origem(f.Recorte) + ".");
            if (f.Incluida && f.Origem.HasValue && ordemInicial[indiceOriginal++] != f)
                detalhes.Add("Ordem da figura alterada.");
            if (f.Aparencia != (ini?.Aparencia ?? Pmvni.Composicao.Figuras.AparenciaFigura.Padrao))
                detalhes.Add("Posição, tamanho ou moldura da figura alterados.");
            if (!f.Incluida) detalhes.Add("Excluída do relatório (não sai no PDF).");
            foreach (var campo in CamadaFiguras.CamposTexto)
            {
                var antes = ini?.TextoBase(campo) ?? "";
                var depois = f.TextoBase(campo);
                if (antes == depois) continue;
                if (ini is not null) detalhes.Add(Nome(campo) + ": «" + antes + "» → «" + depois + "»");
                else if (campo != "titulo") detalhes.Add(Nome(campo) + ": «" + depois + "»"); // O título já aparece no cabeçalho.
            }
            var numeros = CamadaFiguras.Numeradas(f).ToDictionary(x => x.Marcacao.Id, x => x.Numero, StringComparer.Ordinal);
            string Rot(Marcacao m, LegendaFigura l) => m.Numerada
                ? "Marcação " + (numeros.TryGetValue(m.Id, out var n) ? n.ToString(CultureInfo.InvariantCulture) : "?") + (l.Elemento.Length > 0 ? " (" + l.Elemento + ")" : "")
                : "Texto «" + m.Texto + "»";
            foreach (var m in f.Marcacoes)
            {
                var velha = ini?.Buscar(m.Id);
                var legenda = CamadaFiguras.Legenda(p, m);
                var rot = Rot(m, legenda);
                if (velha is null)
                {
                    var texto = m.Numerada && legenda.Texto.Length > 0 ? " " + legenda.Texto : "";
                    var itens = m.Numerada && m.Itens.Length > 0 ? " (" + legenda.Itens + ")" : "";
                    detalhes.Add(rot + " incluída." + texto + itens);
                    continue;
                }
                if (!Igual(velha.Alvo, m.Alvo) || !Igual(velha.Caixa, m.Caixa) || !Igual(velha.Posicao, m.Posicao) || velha.Lado != m.Lado
                    || Math.Round(velha.Altura, 5) != Math.Round(m.Altura, 5))
                    detalhes.Add(rot + " movida ou redimensionada.");
                if (velha.Elemento != legenda.Elemento || velha.Texto != legenda.Texto)
                    detalhes.Add(rot + ": legenda «" + Legenda(velha.Elemento, velha.Texto) + "» → «" + Legenda(legenda.Elemento, legenda.Texto) + "»");
                if (velha.Itens != m.Itens)
                    detalhes.Add(rot + ": itens «" + DadosEfetivos.Imprimir(p, velha.Itens) + "» → «" + legenda.Itens + "»");
            }
            if (ini is not null)
                foreach (var velha in ini.Marcacoes.Where(v => f.Buscar(v.Id) is null))
                    detalhes.Add((velha.Numerada ? "Marcação (" + velha.Elemento + ")" : "Texto «" + velha.Texto + "»") + " removida.");
            if (detalhes.Count == 0) continue;
            linhas.Add(rotulo + (f.TextoBase("titulo") is { Length: > 0 } t ? " — " + t : ""));
            linhas.AddRange(detalhes.Select(d => "  " + d));
        }
        return linhas;
    }

    /// <summary>O bloco de texto para a janela Comparar (vazio se nenhuma figura mudou).</summary>
    public static string Texto(Projeto p)
    {
        var l = Linhas(p);
        return l.Count == 0 ? "" : "Figuras alteradas:\n" + string.Join("\n", l);
    }

    static string Legenda(string elemento, string texto) => elemento.Length == 0 ? texto : elemento + (texto.Length > 0 ? ". " + texto : "");

    static bool Igual(double[]? a, double[]? b) =>
        a is null ? b is null : b is not null && a.Length == b.Length && a.Zip(b).All(x => Math.Round(x.First, 5) == Math.Round(x.Second, 5));

    static string Nome(string campo) => campo switch
    {
        "prancha" => "Prancha",
        "titulo" => "Título",
        "texto" => "Texto",
        "fonte" => "Fonte",
        _ => campo,
    };

    static string Origem(JsonObject? r)
    {
        if (r is null) return "";
        var pdf = r["pdf"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        var pag = r["pagina"] is JsonValue pv && pv.TryGetValue<int>(out var n) ? n : 0;
        return pdf is null ? "" : " (de «" + pdf + "», página " + pag.ToString(CultureInfo.InvariantCulture) + ")";
    }
}
