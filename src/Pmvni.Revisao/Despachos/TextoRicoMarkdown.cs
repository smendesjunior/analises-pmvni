using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>O <see cref="TextoRico"/> num Markdown simples, para a IA ler e devolver o texto já formatado ("Ajustar com IA" do editor,
/// 2026-12-02): <c>**negrito**</c>, <c>*itálico*</c>, <c>&lt;u&gt;sublinhado&lt;/u&gt;</c>, <c>~~tachado~~</c>, <c>==marca-texto==</c>,
/// listas (<c>- item</c>, <c>1. item</c>) e tabelas (<c>| a | b |</c>). Os atributos que o Markdown não representa são recuperados do
/// texto original quando os parágrafos e as células correspondem (<see cref="Ler(string, TextoRico?)"/>).</summary>
public static partial class TextoRicoMarkdown
{
    public static string Escrever(TextoRico texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var sb = new StringBuilder();
        var marcadores = texto.Marcadores();
        for (var i = 0; i < texto.Paragrafos.Count; i++)
        {
            var p = texto.Paragrafos[i];
            if (i > 0) sb.Append('\n');
            if (p.Tabela is { } tabela)
            {
                if (i > 0 && texto.Paragrafos[i - 1].Tabela is not null) sb.Append('\n');
                for (var l = 0; l < tabela.Count; l++)
                {
                    if (l > 0) sb.Append('\n');
                    sb.Append("| ").Append(string.Join(" | ", tabela[l].Select(c => Inline(c).Replace("|", "\\|", StringComparison.Ordinal)))).Append(" |");
                    if (l == 0) sb.Append('\n').Append('|').Append(string.Concat(tabela[0].Select(_ => " --- |")));
                }
                continue;
            }
            if (p.Lista == ListaRica.Marcadores) sb.Append("- ");
            else if (p.Lista == ListaRica.Numerada) sb.Append(marcadores[i]).Append(' ');
            sb.Append(Inline(p.Trechos));
        }
        return sb.ToString();
    }

    static string Inline(IEnumerable<TrechoRico> trechos)
    {
        var sb = new StringBuilder();
        foreach (var t in trechos)
        {
            var texto = t.Texto;
            // O espaço fica de fora das marcas ("**a** b", nunca "**a **b").
            var antes = texto[..(texto.Length - texto.TrimStart().Length)];
            var depois = texto[texto.TrimEnd().Length..];
            var miolo = texto.Trim();
            if (miolo.Length == 0) { sb.Append(texto); continue; }
            if (t.Marca != CorMarcaTexto.Nenhuma) miolo = "==" + miolo + "==";
            if (t.Tachado) miolo = "~~" + miolo + "~~";
            if (t.Sublinhado) miolo = "<u>" + miolo + "</u>";
            if (t.Italico) miolo = "*" + miolo + "*";
            if (t.Negrito) miolo = "**" + miolo + "**";
            sb.Append(antes).Append(miolo).Append(depois);
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"^\s*\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*\|?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Separador();

    [GeneratedRegex(@"^\s*(?:[-*•]\s+)", RegexOptions.CultureInvariant)]
    private static partial Regex Marcador();

    [GeneratedRegex(@"^\s*\d{1,3}[.)]\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Numero();

    [GeneratedRegex(@"(?<!\\)\|", RegexOptions.CultureInvariant)]
    private static partial Regex Barra();

    /// <summary>O texto em Markdown como <see cref="TextoRico"/>. Se os parágrafos correspondem, recupera do original o
    /// alinhamento, as linhas em branco e a formatação que a IA não vê.</summary>
    public static TextoRico Ler(string markdown, TextoRico? original = null)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        markdown = markdown.ReplaceLineEndings("\n");
        // Uma devolução idêntica não deve converter texto literal em marcação, lista ou tabela.
        if (original is not null && markdown.Trim() == Escrever(original).Trim()) return original;
        var linhas = markdown.Split('\n');
        var paragrafos = new List<ParagrafoRico>();
        for (var i = 0; i < linhas.Length; i++)
        {
            var linha = linhas[i];
            if (linha.Trim().Length == 0) continue;
            if (linha.TrimStart().StartsWith('|'))
            {
                var tabela = new List<List<IEnumerable<TrechoRico>>>();
                for (; i < linhas.Length && linhas[i].TrimStart().StartsWith('|'); i++)
                {
                    if (Separador().IsMatch(linhas[i])) continue;
                    var conteudo = linhas[i].Trim();
                    conteudo = conteudo[1..];
                    if (conteudo.EndsWith('|') && !conteudo.EndsWith("\\|", StringComparison.Ordinal)) conteudo = conteudo[..^1];
                    tabela.Add(Barra().Split(conteudo).Select(c => (IEnumerable<TrechoRico>)Trechos(c.Trim().Replace("\\|", "|", StringComparison.Ordinal))).ToList());
                }
                i--;
                var colunas = tabela.Count == 0 ? 0 : tabela.Max(l => l.Count);
                foreach (var l in tabela) while (l.Count < colunas) l.Add([]);
                if (tabela.Count > 0) paragrafos.Add(ParagrafoRico.DeTabela(tabela));
                continue;
            }
            var lista = ListaRica.Nenhuma;
            if (Marcador().Match(linha) is { Success: true } m) { lista = ListaRica.Marcadores; linha = linha[m.Length..]; }
            else if (Numero().Match(linha) is { Success: true } n) { lista = ListaRica.Numerada; linha = linha[n.Length..]; }
            paragrafos.Add(new ParagrafoRico(Trechos(linha.Trim()), Lista: lista));
        }
        if (original is null || original.Paragrafos.Count(p => !p.Vazio) != paragrafos.Count)
            return new TextoRico(paragrafos);

        var proximo = 0;
        return new TextoRico(original.Paragrafos.Select(p => p.Vazio ? p : Restaurar(p, paragrafos[proximo++])));
    }

    static ParagrafoRico Restaurar(ParagrafoRico antes, ParagrafoRico depois)
    {
        if (antes.Tabela is null && depois.Tabela is null)
            return depois with { Alinhamento = antes.Alinhamento, Trechos = RestaurarTrechos(antes.Trechos, depois.Trechos) };
        if (antes.Tabela is not { } a || depois.Tabela is not { } b || a.Count != b.Count) return depois;
        return ParagrafoRico.DeTabela(b.Select((linha, i) => linha.Count != a[i].Count ? linha :
            linha.Select((celula, j) => RestaurarTrechos(a[i][j], celula))));
    }

    // Conserva fonte, cor, tamanho, posição e cor do realce nas partes iguais das duas pontas. A parte
    // reescrita só herda o formato se substituiu um único trecho. As marcas da IA prevalecem no restante.
    static IReadOnlyList<TrechoRico> RestaurarTrechos(IReadOnlyList<TrechoRico> antes, IReadOnlyList<TrechoRico> depois)
    {
        if (antes.Count == 0 || depois.Count == 0) return depois;
        var antigo = string.Concat(antes.Select(t => t.Texto));
        if (string.IsNullOrWhiteSpace(antigo)) return depois;
        // A IA e a leitura do Markdown aparam as pontas. Numa seleção isso colaria palavras vizinhas.
        var trechos = depois.ToList();
        var esquerda = antigo.Length - antigo.TrimStart().Length;
        var direita = antigo.TrimEnd().Length;
        if (esquerda > 0) trechos.Insert(0, new(antigo[..esquerda]));
        if (direita < antigo.Length) trechos.Add(new(antigo[direita..]));
        var novo = string.Concat(trechos.Select(t => t.Texto));
        var inicio = antigo.AsSpan().CommonPrefixLength(novo.AsSpan());
        if (inicio > 0 && char.IsHighSurrogate(antigo[inicio - 1])) inicio--;
        var fimA = antigo.Length;
        var fimN = novo.Length;
        while (fimA > inicio && fimN > inicio && antigo[fimA - 1] == novo[fimN - 1]) { fimA--; fimN--; }
        if (fimA < antigo.Length && char.IsLowSurrogate(antigo[fimA])) { fimA++; fimN++; }

        // Posições no texto novo de cada mudança de estilo do original.
        var faixas = new Queue<(int Fim, TrechoRico? Estilo)>();
        var pos = 0;
        foreach (var t in antes)
        {
            var fim = pos + t.Texto.Length;
            if (pos < inicio) faixas.Enqueue((Math.Min(fim, inicio), t));
            if (fimN > inicio && pos <= inicio && inicio < fim) faixas.Enqueue((fimN, fimA <= fim ? t : null));
            if (fim > fimA) faixas.Enqueue((fim + fimN - fimA, t));
            pos = fim;
        }
        if (inicio == antigo.Length && novo.Length > inicio) faixas.Enqueue((novo.Length, antes[^1]));

        var resultado = new List<TrechoRico>();
        pos = 0;
        foreach (var t in trechos)
        {
            var de = pos;
            while (pos < de + t.Texto.Length)
            {
                var (fim, estilo) = faixas.Peek();
                var ate = Math.Min(de + t.Texto.Length, fim);
                var trecho = t with { Texto = t.Texto[(pos - de)..(ate - de)] };
                resultado.Add(estilo is null ? trecho : trecho with
                {
                    Fonte = estilo.Fonte, Cor = estilo.Cor, TamanhoPt = estilo.TamanhoPt, Posicao = estilo.Posicao,
                    Marca = t.Marca != CorMarcaTexto.Nenhuma && estilo.Marca != CorMarcaTexto.Nenhuma ? estilo.Marca : t.Marca
                });
                if (ate == fim) faixas.Dequeue();
                pos = ate;
            }
        }
        return resultado;
    }

    /// <summary>Os trechos de uma linha: cada marca liga ou desliga a formatação dela; marca sem par fica como texto.</summary>
    static List<TrechoRico> Trechos(string linha)
    {
        string[] marcas = ["**", "~~", "==", "<u>", "</u>", "*", "_"];
        // Marca sem par (um "*" solto, um "==" único) é texto: conta antes quantas há de cada uma.
        int Conta(string m) => m switch
        {
            "<u>" => Regex.Matches(linha, "<u>").Count, "</u>" => Regex.Matches(linha, "</u>").Count,
            "*" => Regex.Matches(linha.Replace("**", "", StringComparison.Ordinal), @"\*").Count,
            "_" => Regex.Matches(linha, @"(?<![\p{L}\d])_|_(?![\p{L}\d])").Count,
            _ => Regex.Matches(linha, Regex.Escape(m)).Count,
        };
        var validas = marcas.Where(m => m is "<u>" or "</u>" ? Conta("<u>") > 0 && Conta("<u>") == Conta("</u>") : Conta(m) % 2 == 0 && Conta(m) > 0).ToHashSet();
        var lista = new List<TrechoRico>();
        var atual = new StringBuilder();
        bool b = false, it = false, u = false, s = false, h = false;
        void Fechar()
        {
            if (atual.Length == 0) return;
            lista.Add(new TrechoRico(atual.ToString(), b, it, u, s, null, h ? CorMarcaTexto.Amarelo : CorMarcaTexto.Nenhuma));
            atual.Clear();
        }
        for (var i = 0; i < linha.Length;)
        {
            var achou = false;
            foreach (var m in marcas)
            {
                if (!validas.Contains(m) || string.CompareOrdinal(linha, i, m, 0, m.Length) != 0) continue;
                // "_" só como marca na borda de palavra (não em "nome_do_arquivo").
                if (m == "_" && i > 0 && i < linha.Length - 1 && char.IsLetterOrDigit(linha[i - 1]) && char.IsLetterOrDigit(linha[i + 1])) continue;
                Fechar();
                switch (m)
                {
                    case "**": b = !b; break;
                    case "~~": s = !s; break;
                    case "==": h = !h; break;
                    case "<u>": u = true; break;
                    case "</u>": u = false; break;
                    default: it = !it; break;
                }
                i += m.Length;
                achou = true;
                break;
            }
            if (achou) continue;
            atual.Append(linha[i]);
            i++;
        }
        Fechar();
        return lista;
    }
}
