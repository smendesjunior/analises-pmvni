using System.Globalization;
using System.Xml.Linq;

namespace Pmvni.Revisao;

/// <summary>O rodapé do despacho em uma linha por parágrafo (2026-12-06, pedido do usuário: "rodapé quebrado"). No modelo do kit, a área de
/// texto (425 pt) é mais estreita que o endereço em Verdana 10: o Word quebrava "Telefax: (28) 3546-" / "1188" e o site para a linha de
/// baixo. Na cópia gerada (o kit não muda), cada parágrafo de texto do rodapé passa a ocupar a largura da linha vermelha (recuo negativo
/// igual dos dois lados, centrado) e, se ainda não couber, a letra daquele parágrafo diminui até caber (mínimo de <see cref="MinimoPt"/>).
/// A largura é medida com as larguras da Verdana (normal e negrito), a fonte do modelo. A prévia usa a mesma conta.</summary>
public static class RodapeUmaLinha
{
    static readonly XNamespace W = PreenchimentoDocx.W;

    /// <summary>A menor letra que o ajuste usa.</summary>
    public const double MinimoPt = 7;

    /// <summary>Folga entre a linha vermelha e a borda da página (0,8 cm): o texto vai até onde a linha vai.</summary>
    const double FolgaDaBordaPt = 22.7;

    /// <summary>Uma sobra de 2% para o arredondamento do Word.</summary>
    const double Sobra = 0.98;

    /// <summary>O recuo (pt, positivo) que cada lado do parágrafo avança sobre a margem.</summary>
    public static double Recuo(double margemEsquerdaPt, double margemDireitaPt) =>
        Math.Max(0, Math.Min(margemEsquerdaPt, margemDireitaPt) - FolgaDaBordaPt);

    /// <summary>A largura do texto em pontos, trecho a trecho.</summary>
    public static double LarguraPt(IEnumerable<(string Texto, bool Negrito, double TamanhoPt)> trechos) =>
        trechos.Sum(t => t.Texto.Sum(c => Largura(c, t.Negrito)) / 1000.0 * t.TamanhoPt);

    /// <summary>O fator (≤ 1) que faz os trechos caberem em <paramref name="disponivelPt"/>; 1 = já cabem.</summary>
    public static double Fator(IEnumerable<(string Texto, bool Negrito, double TamanhoPt)> trechos, double disponivelPt)
    {
        var largura = LarguraPt(trechos);
        return largura <= 0 || largura <= disponivelPt * Sobra ? 1 : disponivelPt * Sobra / largura;
    }

    /// <summary>O tamanho novo (em meios-pontos, para baixo) de uma letra de <paramref name="tamanhoPt"/> com o <paramref name="fator"/>.</summary>
    public static double Reduzir(double tamanhoPt, double fator) =>
        fator >= 1 ? tamanhoPt : Math.Max(MinimoPt, Math.Floor(tamanhoPt * fator * 2) / 2);

    /// <summary>Ajusta um parágrafo do rodapé (no XML do DOCX gerado): recuo dos dois lados e, se preciso, a letra de cada run.
    /// <paramref name="tamanho"/>: o tamanho de um run, como a prévia o lê. Parágrafo sem texto (o da linha vermelha) fica como está.</summary>
    internal static void Ajustar(XElement p, double larguraUtilPt, double recuoPt, Func<XElement, double> tamanho)
    {
        var runs = p.Elements(W + "r").Where(r => r.Elements(W + "t").Any(t => t.Value.Length > 0)).ToList();
        if (runs.Count == 0) return;
        var ppr = p.Element(W + "pPr");
        if (ppr is null) { ppr = new XElement(W + "pPr"); p.AddFirst(ppr); }
        var ind = ppr.Element(W + "ind");
        if (ind is null)
        {
            ind = new XElement(W + "ind");
            // ordem do esquema: ind vem depois de spacing e antes de jc
            if (ppr.Element(W + "jc") is { } jc) jc.AddBeforeSelf(ind);
            else if (ppr.Element(W + "rPr") is { } rpr) rpr.AddBeforeSelf(ind);
            else ppr.Add(ind);
        }
        foreach (var a in new[] { "start", "end", "firstLine", "hanging" }) ind.Attribute(W + a)?.Remove();
        var recuo = Twips(-recuoPt);
        ind.SetAttributeValue(W + "left", recuo);
        ind.SetAttributeValue(W + "right", recuo);

        var trechos = runs.Select(r => (Texto: string.Concat(r.Elements(W + "t").Select(t => t.Value)), Negrito: Negrito(r), TamanhoPt: tamanho(r))).ToList();
        var fator = Fator(trechos, larguraUtilPt + 2 * recuoPt);
        if (fator >= 1) return;
        for (var i = 0; i < runs.Count; i++)
        {
            var meios = ((int)Math.Round(Reduzir(trechos[i].TamanhoPt, fator) * 2)).ToString(CultureInfo.InvariantCulture);
            var rpr = runs[i].Element(W + "rPr");
            if (rpr is null) { rpr = new XElement(W + "rPr"); runs[i].AddFirst(rpr); }
            Definir(rpr, "sz", meios);
            Definir(rpr, "szCs", meios);
        }
    }

    /// <summary>sz e szCs no lugar do esquema (depois de cor, espaçamento etc.; antes de realce, sublinhado e o resto).</summary>
    static void Definir(XElement rpr, string nome, string valor)
    {
        if (rpr.Element(W + nome) is { } e) { e.SetAttributeValue(W + "val", valor); return; }
        var novo = new XElement(W + nome, new XAttribute(W + "val", valor));
        string[] depois = nome == "sz" ? ["szCs", "highlight", "u", "effect", "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout", "specVanish", "oMath"]
            : ["highlight", "u", "effect", "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout", "specVanish", "oMath"];
        if (rpr.Elements().FirstOrDefault(x => x.Name.Namespace == W && depois.Contains(x.Name.LocalName)) is { } seguinte) seguinte.AddBeforeSelf(novo);
        else rpr.Add(novo);
    }

    static bool Negrito(XElement r)
    {
        var b = r.Element(W + "rPr")?.Element(W + "b");
        if (b is null) return false;
        var v = (string?)b.Attribute(W + "val");
        return v is null || (v != "0" && v != "false" && v != "off");
    }

    static string Twips(double pt) => ((int)Math.Round(pt * 20)).ToString(CultureInfo.InvariantCulture);

    /// <summary>A largura de um caractere em milésimos de em (Verdana; fora da tabela, a de um algarismo).</summary>
    static double Largura(char c, bool negrito)
    {
        var tabela = negrito ? VerdanaNegrito : Verdana;
        var i = c switch
        {
            >= ' ' and <= '~' => c - ' ',
            >= '\u00A0' and <= '\u00FF' => 95 + (c - '\u00A0'),
            _ => Extras.IndexOf(c) is var k and >= 0 ? 191 + k : -1,
        };
        return i >= 0 ? tabela[i] : tabela['0' - ' '];
    }

    const string Extras = "\u2013\u2014\u2018\u2019\u201C\u201D\u2022\u2026";

    // Larguras de avanço (milésimos de em) da Verdana e da Verdana Bold: ASCII 32–126, Latin-1 160–255 e – — ‘ ’ “ ” • …
    static readonly short[] Verdana =
    [
        352,394,459,818,636,1076,727,269,454,454,636,818,364,454,364,454,636,636,636,636,
        636,636,636,636,636,636,454,454,818,818,818,545,1000,684,686,698,771,632,575,775,
        751,421,455,693,557,843,748,787,603,787,695,684,616,732,684,989,685,615,685,454,
        454,454,818,636,636,601,623,521,623,596,352,623,633,274,344,592,274,973,633,607,
        623,623,427,521,394,633,592,818,592,592,525,635,454,635,818,352,394,636,636,636,
        636,454,636,636,1000,545,645,818,454,1000,636,542,818,542,542,636,642,636,364,636,
        542,545,645,1000,1000,1000,545,684,684,684,684,684,684,984,698,632,632,632,632,421,
        421,421,421,775,748,787,787,787,787,787,818,787,732,732,732,732,615,605,620,601,
        601,601,601,601,601,955,521,596,596,596,596,274,274,274,274,612,633,607,607,607,
        607,607,818,607,633,633,633,633,592,623,592,636,1000,269,269,459,459,545,818
    ];

    static readonly short[] VerdanaNegrito =
    [
        342,402,587,867,711,1272,862,332,543,543,711,867,361,480,361,689,711,711,711,711,
        711,711,711,711,711,711,402,402,867,867,867,617,964,776,762,724,830,683,650,811,
        837,546,555,771,637,948,847,850,733,850,782,710,682,812,764,1128,764,737,692,543,
        689,543,867,711,711,668,699,588,699,664,422,699,712,342,403,671,342,1058,712,687,
        699,699,497,593,456,712,650,979,669,651,597,711,543,711,867,342,402,711,711,711,
        711,543,711,711,964,598,850,867,480,964,711,587,867,598,598,711,721,711,361,711,
        598,598,850,1182,1182,1182,617,776,776,776,776,776,776,1094,724,683,683,683,683,546,
        546,546,546,830,847,850,850,850,850,850,867,850,812,812,812,812,737,735,713,668,
        668,668,668,668,668,1018,588,664,664,664,664,342,342,342,342,679,712,687,687,687,
        687,687,867,687,712,712,712,712,651,699,651,711,1000,332,332,587,587,711,1049
    ];
}
