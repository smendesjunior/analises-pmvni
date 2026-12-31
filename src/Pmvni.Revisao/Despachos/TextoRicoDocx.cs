using System.Globalization;
using System.Xml.Linq;

namespace Pmvni.Revisao;

/// <summary>O <see cref="TextoRico"/> no DOCX (2026-12-02): runs com <c>w:b</c>, <c>w:i</c>, <c>w:u</c>, <c>w:strike</c>, <c>w:sz</c>/<c>w:szCs</c> e
/// <c>w:highlight</c>, parágrafos com <c>w:jc</c>; as listas levam o marcador no texto ("•" ou "1.") seguido de tabulação, com recuo
/// deslocado (<c>w:ind</c>), sem mexer no <c>numbering.xml</c> do modelo (que a validação exige intacto). Os elementos entram na ordem do
/// esquema do Word, para o Word abrir o arquivo sem reparo. O PDF sai do DOCX, então leva a mesma formatação.</summary>
public static class TextoRicoDocx
{
    static readonly XNamespace W = PreenchimentoDocx.W;

    /// <summary>Recuo das listas (twips): o texto começa a 0,25" e o marcador fica no recuo deslocado.</summary>
    public const int RecuoLista = 360;

    static readonly string[] OrdemRPr =
    [
        "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike", "outline", "shadow", "emboss", "imprint", "noProof",
        "snapToGrid", "vanish", "webHidden", "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight", "u", "effect", "bdr", "shd",
        "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout", "specVanish", "oMath",
    ];

    static readonly string[] OrdemPPr =
    [
        "pStyle", "keepNext", "keepLines", "pageBreakBefore", "framePr", "widowControl", "numPr", "suppressLineNumbers", "pBdr", "shd", "tabs",
        "suppressAutoHyphens", "kinsoku", "wordWrap", "overflowPunct", "topLinePunct", "autoSpaceDE", "autoSpaceDN", "bidi", "adjustRightInd",
        "snapToGrid", "spacing", "ind", "contextualSpacing", "mirrorIndents", "suppressOverlap", "jc", "textDirection", "textAlignment",
        "textboxTightWrap", "outlineLvl", "divId", "cnfStyle", "rPr", "sectPr", "pPrChange",
    ];

    /// <summary>Põe (ou troca) <paramref name="novo"/> em <paramref name="pai"/> na posição do esquema.</summary>
    static void Definir(XElement pai, XElement novo, string[] ordem)
    {
        pai.Element(novo.Name)?.Remove();
        var indice = Array.IndexOf(ordem, novo.Name.LocalName);
        var depois = pai.Elements().LastOrDefault(e => e.Name.Namespace == W && Array.IndexOf(ordem, e.Name.LocalName) is var i && i >= 0 && i < indice);
        if (depois is not null) depois.AddAfterSelf(novo);
        else pai.AddFirst(novo);
    }

    internal static XElement FonteDoEditor(string nome) => new(W + "rFonts", new XAttribute(W + "ascii", nome), new XAttribute(W + "hAnsi", nome));

    static XElement Val(string nome, string valor) => new(W + nome, new XAttribute(W + "val", valor));

    /// <summary>O valor de <c>w:highlight</c> de cada marca-texto.</summary>
    public static string Realce(CorMarcaTexto c) => c switch
    {
        CorMarcaTexto.Amarelo => "yellow", CorMarcaTexto.Verde => "green", CorMarcaTexto.Ciano => "cyan", CorMarcaTexto.Rosa => "magenta",
        CorMarcaTexto.Vermelho => "red", CorMarcaTexto.Azul => "blue", CorMarcaTexto.Cinza => "lightGray", _ => "none",
    };

    /// <summary>Meios-pontos de <c>w:sz</c> (12 pt = "24").</summary>
    public static string MeiosPontos(double pt) => ((int)Math.Round(pt * 2)).ToString(CultureInfo.InvariantCulture);

    /// <summary>Um run com o texto e a formatação do trecho, sobre o <c>rPr</c> do modelo (fonte do kit). <paramref name="negritoBase"/>: o
    /// trecho fica em negrito mesmo sem o negrito do editor (o número da exigência, um campo em negrito no modelo).</summary>
    public static XElement Run(XElement? rPrModelo, TrechoRico t, bool negritoBase = false)
    {
        var rPr = rPrModelo is null ? new XElement(W + "rPr") : new XElement(rPrModelo);
        if (t.Negrito || negritoBase) Definir(rPr, new XElement(W + "b"), OrdemRPr);
        else if (rPr.Element(W + "b") is not null) Definir(rPr, Val("b", "0"), OrdemRPr);
        if (t.Fonte is { } fonte) Definir(rPr, FonteDoEditor(fonte), OrdemRPr);
        if (t.Posicao is "superscript" or "subscript") Definir(rPr, Val("vertAlign", t.Posicao), OrdemRPr);
        if (t.Cor is { Length: 6 } cor && cor.All(Uri.IsHexDigit)) Definir(rPr, Val("color", cor), OrdemRPr);
        if (t.Italico) Definir(rPr, new XElement(W + "i"), OrdemRPr);
        if (t.Tachado) Definir(rPr, new XElement(W + "strike"), OrdemRPr);
        if (t.TamanhoPt is { } pt)
        {
            Definir(rPr, Val("sz", MeiosPontos(pt)), OrdemRPr);
            Definir(rPr, Val("szCs", MeiosPontos(pt)), OrdemRPr);
        }
        if (t.Marca != CorMarcaTexto.Nenhuma) Definir(rPr, Val("highlight", Realce(t.Marca)), OrdemRPr);
        if (t.Sublinhado) Definir(rPr, Val("u", "single"), OrdemRPr);
        var r = new XElement(W + "r");
        if (rPr.HasElements) r.Add(rPr);
        // O Word não interpreta quebras e tabulações dentro de w:t. Uma célula também pode conter
        // várias linhas no mesmo trecho, todas com o mesmo estilo.
        var texto = t.Texto.ReplaceLineEndings("\n");
        var inicio = 0;
        for (var i = 0; i < texto.Length; i++)
        {
            if (texto[i] is not ('\n' or '\t' or '\v')) continue;
            if (i > inicio) r.Add(T(texto[inicio..i]));
            r.Add(new XElement(W + (texto[i] == '\t' ? "tab" : "br")));
            inicio = i + 1;
        }
        if (inicio < texto.Length || texto.Length == 0) r.Add(T(texto[inicio..]));
        return r;
    }

    /// <summary>Um run com tabulação (depois do marcador da lista).</summary>
    static XElement Tab(XElement? rPrModelo)
    {
        var r = new XElement(W + "r");
        if (rPrModelo is not null) r.Add(new XElement(rPrModelo));
        r.Add(new XElement(W + "tab"));
        return r;
    }

    static XElement T(string texto)
    {
        // Outros controles colados do Word não são permitidos no XML 1.0.
        if (texto.AsSpan().IndexOfAnyExceptInRange(' ', '\uFFFD') >= 0)
            texto = string.Concat(texto.Where(c => !char.IsControl(c) && c is not ('\uFFFE' or '\uFFFF')));
        var t = new XElement(W + "t", texto);
        if (texto.Length > 0 && (char.IsWhiteSpace(texto[0]) || char.IsWhiteSpace(texto[^1])))
            t.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
        return t;
    }

    /// <summary>O alinhamento e o recuo da lista no <c>pPr</c> do parágrafo (criado se faltar). <see cref="AlinhamentoRico.Padrao"/> mantém o do modelo.</summary>
    public static void FormatarParagrafo(XElement p, AlinhamentoRico alinhamento, ListaRica lista, int recuo = RecuoLista)
    {
        if (alinhamento == AlinhamentoRico.Padrao && lista == ListaRica.Nenhuma) return;
        var pPr = p.Element(W + "pPr");
        if (pPr is null) { pPr = new XElement(W + "pPr"); p.AddFirst(pPr); }
        if (lista != ListaRica.Nenhuma)
        {
            var esquerdo = int.TryParse((string?)pPr.Element(W + "ind")?.Attribute(W + "left"), out var l) ? l : 0;
            Definir(pPr, new XElement(W + "ind", new XAttribute(W + "left", (esquerdo + recuo).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "hanging", recuo.ToString(CultureInfo.InvariantCulture))), OrdemPPr);
        }
        if (alinhamento != AlinhamentoRico.Padrao) Definir(pPr, Val("jc", Jc(alinhamento)), OrdemPPr);
    }

    public static string Jc(AlinhamentoRico a) => a switch
    {
        AlinhamentoRico.Centro => "center", AlinhamentoRico.Direita => "right", AlinhamentoRico.Justificado => "both", _ => "left",
    };

    /// <summary>Os runs de um parágrafo do texto: o marcador da lista (com tabulação) e os trechos.</summary>
    public static IEnumerable<XElement> Runs(XElement? rPrModelo, ParagrafoRico p, string marcador, bool negritoBase = false)
    {
        if (marcador.Length > 0)
        {
            yield return Run(rPrModelo, new TrechoRico(marcador), negritoBase);
            yield return Tab(rPrModelo);
        }
        foreach (var t in p.Trechos.Where(t => t.Texto.Length > 0)) yield return Run(rPrModelo, t, negritoBase);
    }

    /// <summary>Um bloco do texto no DOCX: um parágrafo (com o marcador da lista e, no primeiro e no último, o que vem antes e depois — o
    /// número e o fundamento da exigência) ou uma tabela.</summary>
    public sealed record Bloco(ParagrafoRico Paragrafo, string Marcador, TrechoRico? Antes, TrechoRico? Depois)
    {
        public bool EhTabela => Paragrafo.Tabela is not null;
        public int Recuo { get; init; } = RecuoLista;
    }

    /// <summary>Os blocos na ordem do DOCX. Tabela no começo (ou no fim) com <paramref name="antes"/> (ou <paramref name="depois"/>):
    /// um parágrafo só com ele antes (ou depois) da tabela, para o número e o fundamento nunca sumirem.</summary>
    public static IReadOnlyList<Bloco> Blocos(TextoRico rico, TrechoRico? antes = null, TrechoRico? depois = null)
    {
        var marcadores = rico.Marcadores();
        var lista = rico.Paragrafos.Select((p, i) => new Bloco(p, marcadores[i], null, null)).ToList();
        // Um único recuo por lista. Com dois dígitos o marcador ultrapassa os 18 pt e o Word pula
        // para a tabulação seguinte, sem alinhar as linhas de continuação.
        for (var i = 0; i < lista.Count;)
        {
            if (lista[i].Paragrafo.Lista != ListaRica.Numerada) { i++; continue; }
            var inicio = i++;
            while (i < lista.Count && lista[i].Paragrafo.Lista == ListaRica.Numerada) i++;
            var recuo = RecuoLista + 180 * Math.Max(0, marcadores[i - 1].Length - 2);
            for (var j = inicio; j < i; j++) lista[j] = lista[j] with { Recuo = recuo };
        }
        if (antes is { Texto.Length: > 0 })
        {
            if (lista[0].EhTabela) lista.Insert(0, new Bloco(new ParagrafoRico([]), "", antes, null));
            else lista[0] = lista[0] with { Antes = antes };
        }
        if (depois is { Texto.Length: > 0 })
        {
            // Depois da tabela, o fundamento abre o parágrafo: sem o espaço que o separava do texto.
            if (lista[^1].EhTabela)
            {
                // O ponto automático de uma exigência sem fundamento não deve ocupar uma linha sozinho.
                if (depois.Texto.Trim() != ".") lista.Add(new Bloco(new ParagrafoRico([]), "", null, depois with { Texto = depois.Texto.TrimStart() }));
            }
            else lista[^1] = lista[^1] with { Depois = depois };
        }
        return lista;
    }

    /// <summary>Uma entrada por bloco do corpo, na ordem em que aparece no DOCX. Para tabelas, compare
    /// também a divisão em linhas e células, inclusive as vazias que completam uma linha curta.</summary>
    public static IReadOnlyList<string> Textos(TextoRico rico, string antes = "", string depois = "") =>
        Blocos(rico, antes.Length > 0 ? new TrechoRico(antes) : null, depois.Length > 0 ? new TrechoRico(depois) : null)
            .Select(b =>
            {
                if (b.Paragrafo.Tabela is { } linhas)
                {
                    var colunas = Math.Max(1, linhas.Count == 0 ? 1 : linhas.Max(l => l.Count));
                    return TextoTabela(linhas.Select(l => Enumerable.Range(0, colunas)
                        .Select(i => i < l.Count ? string.Concat(l[i].Select(t => t.Texto.ReplaceLineEndings("\n").Replace('\v', '\n'))) : "")));
                }
                return (b.Antes?.Texto ?? "") + b.Marcador + (b.Marcador.Length > 0 ? "\t" : "")
                    + b.Paragrafo.Texto.ReplaceLineEndings("\n").Replace('\v', '\n') + (b.Depois?.Texto ?? "");
            }).ToList();

    // Os separadores não são caracteres permitidos no XML dos textos.
    static string TextoTabela(IEnumerable<IEnumerable<string>> linhas) =>
        "\u001D" + string.Join("\u001E", linhas.Select(l => string.Join("\u001F", l)));

    internal static string TextoBloco(XElement bloco)
    {
        // A tabulação definida nas propriedades do parágrafo não é texto.
        static string Texto(XElement p) => string.Concat(p.Descendants().Select(e => e.Name == W + "t" ? e.Value
            : e.Name == W + "tab" && e.Parent?.Name == W + "r" ? "\t" : e.Name == W + "br" ? "\n" : ""));
        return bloco.Name == W + "tbl"
            ? TextoTabela(bloco.Elements(W + "tr").Select(l => l.Elements(W + "tc").Select(Texto)))
            : Texto(bloco);
    }

    /// <summary>A tabela em <c>w:tbl</c>: largura toda (<paramref name="larguraTwips"/>) dividida em colunas iguais, bordas simples finas
    /// pretas, células com o texto formatado na fonte do modelo (<paramref name="rPrModelo"/>), sem espaço depois dos parágrafos.</summary>
    public static XElement Tabela(XElement? rPrModelo, IReadOnlyList<IReadOnlyList<IReadOnlyList<TrechoRico>>> linhas, int larguraTwips)
    {
        var colunas = Math.Max(1, linhas.Count == 0 ? 1 : linhas.Max(l => l.Count));
        var coluna = Math.Max(1, larguraTwips / colunas);
        string Tw(int v) => v.ToString(CultureInfo.InvariantCulture);
        XElement Borda(string lado) => new(W + lado, new XAttribute(W + "val", "single"), new XAttribute(W + "sz", "4"), new XAttribute(W + "space", "0"), new XAttribute(W + "color", "000000"));
        var tbl = new XElement(W + "tbl",
            new XElement(W + "tblPr",
                new XElement(W + "tblW", new XAttribute(W + "w", Tw(coluna * colunas)), new XAttribute(W + "type", "dxa")),
                // A posição automática do Word alinha o texto da primeira célula, deslocando as
                // bordas para fora da margem. Centralizar a grade inteira alinha ambas as bordas.
                Val("jc", "center"),
                new XElement(W + "tblBorders", Borda("top"), Borda("left"), Borda("bottom"), Borda("right"), Borda("insideH"), Borda("insideV")),
                new XElement(W + "tblLayout", new XAttribute(W + "type", "fixed")),
                new XElement(W + "tblCellMar",
                    new XElement(W + "left", new XAttribute(W + "w", "80"), new XAttribute(W + "type", "dxa")),
                    new XElement(W + "right", new XAttribute(W + "w", "80"), new XAttribute(W + "type", "dxa"))),
                new XElement(W + "tblLook", new XAttribute(W + "val", "0000"))),
            new XElement(W + "tblGrid", Enumerable.Range(0, colunas).Select(_ => new XElement(W + "gridCol", new XAttribute(W + "w", Tw(coluna))))));
        foreach (var l in linhas)
        {
            var tr = new XElement(W + "tr", new XElement(W + "trPr", new XElement(W + "cantSplit")));
            for (var c = 0; c < colunas; c++)
            {
                var trechos = c < l.Count ? l[c] : [];
                var p = new XElement(W + "p", new XElement(W + "pPr", new XElement(W + "spacing", new XAttribute(W + "before", "0"), new XAttribute(W + "after", "0"))));
                foreach (var t in trechos.Where(t => t.Texto.Length > 0)) p.Add(Run(rPrModelo, t));
                tr.Add(new XElement(W + "tc", new XElement(W + "tcPr", new XElement(W + "tcW", new XAttribute(W + "w", Tw(coluna)), new XAttribute(W + "type", "dxa"))), p));
            }
            tbl.Add(tr);
        }
        return tbl;
    }
}
