using System.Globalization;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Pmvni.Correio.Composicao;

/// <summary>Uma paleta por editor. O RichEdit não distingue uma cor explícita da
/// automática de mesmo RGB. Só nesse conflito use uma vizinha na tela, mantendo
/// a escolha original na serialização, na paleta e nas operações de desfazer.</summary>
internal sealed class PaletaDeEdicao(int automatica)
{
    internal int Automatica { get; } = automatica;
    readonly HashSet<int> usadas = [automatica];
    Dictionary<int, int>? exibidas, originais;

    // O RTF é preparado fora da thread de interface. A associação é imutável
    // durante a sessão, inclusive quando o autor desfaz uma colagem.
    internal int Exibir(int rgb)
    {
        lock (usadas)
        {
            if (exibidas != null && exibidas.TryGetValue(rgb, out int existente)) return existente;
            if (rgb != Automatica && originais?.ContainsKey(rgb) != true)
            {
                usadas.Add(rgb);
                return rgb;
            }
            int livre = Vizinha(rgb, usadas);
            usadas.Add(livre);
            (exibidas ??= [])[rgb] = livre;
            (originais ??= [])[livre] = rgb;
            return livre;
        }
    }

    internal int Original(int exibida)
    {
        lock (usadas) return originais?.GetValueOrDefault(exibida, exibida) ?? exibida;
    }

    internal static int Vizinha(int rgb, HashSet<int> ocupadas)
    {
        // Varie somente os três bits de menor peso dos canais RGB.
        for (int i = 0; i < 512; i++)
        {
            int cor = rgb ^ ((i % 8) << 16 | (i / 8 % 8) << 8 | i / 64);
            if (!ocupadas.Contains(cor)) return cor;
        }
        throw new AvisoComposicao("Muitas cores próximas neste documento. Escolha outro tom para a fonte.");
    }
}

/// <summary>Escreve somente um subconjunto conhecido do RTF. Nunca carrega RTF de uma mensagem externa.</summary>
internal sealed record RtfDeEdicao(string Rtf, IReadOnlyList<(string Marca, string Cid)> Imagens)
{
    static readonly string Inicio = @"{\rtf1\ansi\deff0{\fonttbl{\f0\fnil Segoe UI;}{\f1\fnil\fcharset2 Symbol;}" +
        string.Concat(HtmlSeguro.Familias.Skip(1).Select((nome, i) => @"{\f" + (i + 2) + @"\fnil " + nome + ";}")) + "}";
    const string Corpo = @"\uc1\pard\f0\fs21 ";
    const string Fim = "}";
    const int ColunasMaximas = 20;
    const string Borda = @"\clbrdrt\brdrs\brdrw10\brdrcf1\clbrdrl\brdrs\brdrw10\brdrcf1\clbrdrb\brdrs\brdrw10\brdrcf1\clbrdrr\brdrs\brdrw10\brdrcf1";

    internal static string Tabela(int linhas, int colunas, int largura = 252, int? tinta = null)
    {
        if (linhas is < 1 or > 50 || colunas is < 1 or > ColunasMaximas)
            throw new AvisoComposicao("Escolha entre 1 e 50 linhas e entre 1 e 20 colunas.");
        var rtf = new StringBuilder(Inicio + @"{\colortbl ;\red128\green134\blue132;");
        if (tinta is int rgb) rtf.Append($@"\red{rgb >> 16 & 255}\green{rgb >> 8 & 255}\blue{rgb & 255};");
        rtf.Append('}').Append(Corpo);
        if (tinta.HasValue) rtf.Append(@"\cf2 ");
        rtf.Append(@"\par ");
        for (int i = 0; i < linhas; i++)
        {
            IniciarLinha(rtf, colunas, largura);
            for (int j = 0; j < colunas; j++) rtf.Append(@"\cell ");
            rtf.Append(@"\row ");
        }
        return rtf.Append(@"\pard\par ").Append(Fim).ToString();
    }

    static void IniciarLinha(StringBuilder rtf, int colunas, int largura)
    {
        int twips = Math.Clamp(largura, 172, 600) * 15;
        rtf.Append(@"\trowd\trgaph80\trleft0\trrh360");
        for (int i = 1; i <= colunas; i++)
            rtf.Append(Borda).Append(@"\cellx").Append(twips * i / colunas);
        rtf.Append(@"\pard\intbl ");
    }

    // O RichEdit exibe a cor automática do RTF em preto até sob uma folha escura.
    // A tinta de leitura não pertence ao HTML e deve ser distinguível de todas as
    // cores explícitas ao abrir o rascunho no tema oposto.
    internal PaletaDeEdicao? Paleta { get; init; }

    internal static RtfDeEdicao Ler(string html, int largura = 252, bool destacarLinks = false,
        int? tinta = null, PaletaDeEdicao? paleta = null)
    {
        using var doc = new HtmlParser().ParseDocument(HtmlSeguro.Limpar(html));
        var rtf = new StringBuilder();
        List<(string Marca, string Cid)> imagens = [];
        List<string> cores = ["#808684"];
        bool inicio = true;
        bool tabela = false;
        int marcador = 0;
        string grupo = "";
        if (doc.Body != null) Percorrer(doc.Body);
        if (paleta == null && tinta is >= 0 and <= 0xFFFFFF)
        {
            // Ao abrir, escolha a tinta da folha fora das cores do autor.
            // Ao colar, a paleta ativa já respeita o texto ao redor da seleção.
            var usadas = cores.Select(cor => Convert.ToInt32(cor[1..], 16)).ToHashSet();
            paleta = new(PaletaDeEdicao.Vizinha(tinta.Value, usadas));
            foreach (int rgb in usadas) paleta.Exibir(rgb);
        }
        if (paleta != null) cores.Add($"#{paleta.Automatica:x6}");
        var cabecalho = new StringBuilder(Inicio);
        if (cores.Count > 0)
        {
            cabecalho.Append(@"{\colortbl ;");
            foreach (string cor in cores)
                cabecalho.Append(@"\red").Append(Convert.ToInt32(cor[1..3], 16))
                    .Append(@"\green").Append(Convert.ToInt32(cor[3..5], 16))
                    .Append(@"\blue").Append(Convert.ToInt32(cor[5..7], 16)).Append(';');
            cabecalho.Append('}');
        }
        cabecalho.Append(Corpo);
        if (paleta != null) cabecalho.Append(@"\cf").Append(cores.Count).Append(' ');
        return new(cabecalho.Append(rtf).Append(Fim).ToString(), imagens) { Paleta = paleta };

        void Quebra()
        {
            rtf.Append(tabela ? @"\line " : @"\par\pard ");
            inicio = true;
        }

        void Percorrer(INode no)
        {
            foreach (var filho in no.ChildNodes) Converter(filho);
        }

        void Converter(INode no)
        {
            if (no is IText texto)
            {
                if (texto.Data.Length == 0) return;
                if (inicio && string.IsNullOrWhiteSpace(texto.Data) && texto.Data.Contains('\n')) return;
                Escapar(rtf, texto.Data);
                inicio = false;
                return;
            }
            if (no is not IElement e) return;
            string tipo = e.LocalName;
            if (tipo is "br" or "hr")
            {
                Quebra();
                return;
            }
            if (tipo == "img")
            {
                if (e.GetAttribute("src") is { } src && src.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
                {
                    var marca = "PMVNI_" + Guid.NewGuid().ToString("N");
                    imagens.Add((marca, src[4..]));
                    rtf.Append(marca);
                }
                else Escapar(rtf, e.GetAttribute("alt") ?? "[imagem]");
                inicio = false;
                return;
            }
            if (tipo is "ul" or "ol")
            {
                var salvo = grupo;
                int indice = marcador;
                grupo = tipo;
                marcador = 0;
                Percorrer(e);
                grupo = salvo;
                marcador = indice;
                return;
            }
            if (tipo == "table")
            {
                if (tabela) { Escapar(rtf, HtmlSeguro.Texto(e.InnerHtml)); return; }
                if (!inicio) Quebra();
                tabela = true;
                foreach (var tr in e.QuerySelectorAll("tr").Where(t => t.Closest("table") == e))
                {
                    var celulas = tr.Children.Where(c => c.LocalName is "th" or "td").ToArray();
                    if (celulas.Length == 0) continue;
                    if (celulas.Length > ColunasMaximas)
                        throw new AvisoComposicao("Uma tabela contém mais de 20 colunas. O rascunho original foi preservado.");
                    IniciarLinha(rtf, celulas.Length, largura);
                    foreach (var celula in celulas)
                    {
                        inicio = true;
                        bool negrito = celula.LocalName == "th";
                        if (negrito) rtf.Append(@"{\b ");
                        Percorrer(celula);
                        if (negrito) rtf.Append('}');
                        rtf.Append(@"\cell ");
                    }
                    rtf.Append(@"\row ");
                }
                rtf.Append(@"\pard\par ");
                tabela = false;
                inicio = true;
                return;
            }

            bool bloco = tipo is "div" or "p" or "li" or "blockquote" or "section" or "article" or "pre" or
                "h1" or "h2" or "h3" or "h4" or "h5" or "h6";
            if (bloco && !inicio) Quebra();
            if (tipo == "li" && !tabela)
            {
                marcador++;
                rtf.Append(grupo == "ol" ?
                    @"{\pntext " + marcador + @".\tab}{\*\pn\pnlvlbody\pndec\pnstart1\pnindent360{\pntxta.}}\fi-360\li360 " :
                    @"{\pntext\f1\'B7\tab}{\*\pn\pnlvlblt\pnf1\pnindent360{\pntxtb\'B7}}\fi-360\li360 ");
            }
            string formato = tipo switch
            {
                "strong" or "b" => @"\b",
                "em" or "i" => @"\i",
                "u" or "ins" => @"\ul",
                "del" or "s" => @"\strike",
                "sup" => @"\super",
                "sub" => @"\sub",
                "h1" or "h2" or "h3" or "h4" or "h5" or "h6" => @"\b\fs28",
                "blockquote" => @"\li360",
                _ => ""
            };
            if (e.GetAttribute("style") is string estilo)
            {
                foreach (string parte in estilo.Split(';'))
                {
                    var valores = parte.Split(':', 2, StringSplitOptions.TrimEntries);
                    if (valores.Length != 2) continue;
                    var valor = valores[1].ToLowerInvariant();
                    formato += (valores[0].ToLowerInvariant(), valor) switch
                    {
                        ("text-align", "center") => @"\qc",
                        ("text-align", "right") => @"\qr",
                        ("text-align", "justify") => @"\qj",
                        ("margin-left", _) when valor.Length >= 3 && int.TryParse(valor[..^2], out int recuo)
                            => @"\li" + (Math.Clamp(recuo, 0, 144) * 20 + (tipo == "li" ? 360 : 0)),
                        ("font-family", _) when HtmlSeguro.Familia(valor) is { } nome
                            => @"\f" + (nome == "Segoe UI" ? 0 : HtmlSeguro.Familias.TakeWhile(f => f != nome).Count() + 1),
                        ("font-weight", "bold" or "600" or "700" or "800" or "900") => @"\b",
                        ("font-style", "italic") => @"\i",
                        ("text-decoration", "underline") => @"\ul",
                        ("text-decoration", "line-through") => @"\strike",
                        ("font-size", _) when valor.Length >= 3 && int.TryParse(valor[..^2], out int n)
                            => @"\fs" + Math.Clamp(valor.EndsWith("px", StringComparison.Ordinal) ? n * 3 / 2 : n * 2, 16, 98),
                        ("color", _) when valor.Length == 7 && valor[0] == '#' && valor.Skip(1).All(Uri.IsHexDigit) && cores.Count < 128
                            => @"\cf" + IndiceCor(paleta == null ? valor : $"#{paleta.Exibir(Convert.ToInt32(valor[1..], 16)):x6}"),
                        ("background-color", _) when valor.Length == 7 && valor[0] == '#' && valor.Skip(1).All(Uri.IsHexDigit) && cores.Count < 128
                            => @"\highlight" + IndiceCor(valor),
                        _ => ""
                    };
                }
            }
            var link = tipo == "a" ? DocumentoRico.LinkPermitido(e.GetAttribute("href")) : null;
            if (link != null)
            {
                rtf.Append("{\\field{\\*\\fldinst HYPERLINK \"");
                Escapar(rtf, link);
                rtf.Append("\"}{\\fldrslt{\\ul");
                if (destacarLinks) rtf.Append(@"\highlight").Append(IndiceCor("#C4DBCF"));
                rtf.Append(' ');
            }
            if (formato.Length != 0) rtf.Append('{').Append(formato).Append(' ');
            Percorrer(e);
            if (bloco && (!inicio || e.ChildNodes.Length == 0)) Quebra();
            if (formato.Length != 0) rtf.Append('}');
            if (link != null) rtf.Append("}}}");
        }

        int IndiceCor(string cor)
        {
            if (!cores.Contains(cor)) cores.Add(cor);
            return cores.IndexOf(cor) + 1;
        }
    }

    static void Escapar(StringBuilder rtf, string texto)
    {
        foreach (char c in texto)
            switch (c)
            {
                case '\\' or '{' or '}': rtf.Append('\\').Append(c); break;
                case '\r': break;
                case '\n': rtf.Append(@"\line "); break;
                case '\t': rtf.Append(@"\tab "); break;
                case '\uFFF9' or '\uFFFB' or '\uFFFC': rtf.Append('?'); break;
                case >= ' ' and <= '~': rtf.Append(c); break;
                case >= ' ': rtf.Append(@"\u").Append(((short)c).ToString(CultureInfo.InvariantCulture)).Append('?'); break;
            }
    }
}
