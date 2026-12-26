using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.Correio;

/// <summary>Reescreve nós permitidos. Não existe loader, contexto de script ou resolução de base no parser.</summary>
public static partial class HtmlSeguro
{
    static readonly HashSet<string> Permitidos = new(
        "p div section article span b i u em s strong sub sup small h1 h2 h3 h4 h5 h6 blockquote pre code ul ol li del ins table thead tbody tfoot tr th td caption a br hr img".Split());
    static readonly HashSet<string> Ignorados = new(
        "script style base link meta template iframe object embed frame frameset applet form input textarea button select svg math canvas video audio source noscript".Split());
    static readonly HashSet<string> Blocos = new(
        "div section article p h1 h2 h3 h4 h5 h6 blockquote pre li ul ol table tr caption hr br".Split());

    public static string Limpar(string html, bool imagensExternas = false) => Escrever(html, false, imagensExternas);
    public static string Texto(string html) => Escrever(html, true, false).Trim();
    internal static string TextoDaPrevia(string html) => Escrever(html, true, false, previa: true);

    // Catálogo local compartilhado por HTML, RTF e editor. Não permite src, aspas,
    // escapes, funções CSS ou fontes que dependam de um endereço externo.
    internal static readonly IReadOnlyList<string> Familias = ["Segoe UI", "Arial", "Calibri", "Cambria",
        "Candara", "Consolas", "Courier New", "Georgia", "Tahoma", "Times New Roman", "Trebuchet MS", "Verdana"];
    internal static string? Familia(string? valor) => valor is { Length: > 0 and <= 24 }
        ? Familias.FirstOrDefault(f => f.Equals(valor, StringComparison.OrdinalIgnoreCase)) : null;

    static bool EstiloPermitido(string valor) => Estilo().IsMatch(valor) ||
        valor.StartsWith("font-family:", StringComparison.OrdinalIgnoreCase) && Familia(valor[12..].Trim()) != null;

    static string Escrever(string html, bool texto, bool externas, bool previa = false)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        if (html.Length > 16 * 1024 * 1024) throw new InvalidDataException("HTML muito grande para exibição. Salve o original em EML.");
        using var doc = new HtmlParser().ParseDocument(html);
        var s = new StringBuilder();
        int nos = 0;
        if (doc.Body != null) Visitar(doc.Body, 0);
        return s.ToString();

        void Linha()
        {
            if (s.Length > 0 && s[^1] != '\n') s.Append('\n');
        }

        void Visitar(INode no, int nivel)
        {
            if (nivel > 128 || ++nos > 200000) throw new InvalidDataException("Conteúdo muito complexo. Salve o original em EML.");
            if (no is IText t)
            {
                s.Append(texto ? t.Data : WebUtility.HtmlEncode(t.Data));
                return;
            }
            if (no is not IElement e || Ignorados.Contains(e.LocalName)) return;
            var tag = e.LocalName;
            if (previa && (tag is "head" or "title" || e.HasAttribute("hidden") ||
                string.Equals(e.GetAttribute("aria-hidden"), "true", StringComparison.OrdinalIgnoreCase))) return;
            bool exibir = Permitidos.Contains(tag);
            if (texto)
            {
                if (Blocos.Contains(tag)) Linha();
                if (tag == "li") s.Append("• ");
                if (tag == "img") s.Append(e.GetAttribute("alt"));
                if (tag == "blockquote") s.Append("> ");
            }
            else if (exibir)
            {
                if (tag == "img" && !EnderecoPermitido(e.GetAttribute("src"), true, externas))
                {
                    s.Append(WebUtility.HtmlEncode(e.GetAttribute("alt") ?? "[Imagem bloqueada]"));
                    return;
                }
                s.Append('<').Append(tag);
                void Atributo(string nome, string? valor)
                {
                    if (!string.IsNullOrWhiteSpace(valor))
                        s.Append(' ').Append(nome).Append("=\"").Append(WebUtility.HtmlEncode(valor)).Append('"');
                }
                if (tag == "img")
                {
                    Atributo("src", e.GetAttribute("src"));
                    Atributo("alt", e.GetAttribute("alt"));
                }
                if (tag == "a" && EnderecoPermitido(e.GetAttribute("href"), false, externas))
                    Atributo("href", e.GetAttribute("href"));
                if (tag is "td" or "th")
                    foreach (var nome in new[] { "rowspan", "colspan" })
                        if (int.TryParse(e.GetAttribute(nome), out var n) && n is > 0 and < 100)
                            Atributo(nome, n.ToString());
                if (e.GetAttribute("style") is { Length: <= 2048 } css)
                    Atributo("style", string.Join(';', css.Split(';').Select(p => p.Trim()).Where(EstiloPermitido)));
                s.Append('>');
            }

            foreach (var filho in no.ChildNodes) Visitar(filho, nivel + 1);
            if (texto)
            {
                if (Blocos.Contains(tag)) Linha();
                if (tag is "th" or "td") s.Append('\t');
                if (!previa && tag == "a" && e.GetAttribute("href") is string link && EnderecoPermitido(link, false, false) &&
                    !e.TextContent.Equals(link, StringComparison.Ordinal)) s.Append(" (").Append(link).Append(')');
            }
            else if (exibir && tag is not ("br" or "hr" or "img")) s.Append("</").Append(tag).Append('>');
        }
    }

    static bool EnderecoPermitido(string? valor, bool imagem, bool externas)
    {
        if (valor is not { Length: > 0 and <= 4096 } || valor.Any(char.IsControl) ||
            !Uri.TryCreate(valor, UriKind.Absolute, out var uri)) return false;
        if (imagem && uri.Scheme == "cid") return valor.StartsWith("cid:", StringComparison.OrdinalIgnoreCase);
        if (!imagem && uri.Scheme == "mailto") return true;
        return uri.IsDefaultPort && uri.UserInfo.Length == 0 && !string.IsNullOrEmpty(uri.Host) &&
            (imagem ? externas && uri.Scheme == "https" : uri.Scheme is "https" or "http");
    }

    [GeneratedRegex(@"^(?:(?:background-color|color):\s*#[a-f0-9]{3,8}|text-align:\s*(?:center|right|left|justify)|margin-left:\s*(?:[0-9]{1,2}|1[0-3][0-9]|14[0-4])pt|font-weight:\s*(?:bold|[1-9]00)|font-style:\s*italic|font-size:\s*(?:[8-9]|[1-4]\d)(?:px|pt)|text-decoration:\s*(?:underline|line-through)|white-space:\s*pre-wrap)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Estilo();
}

public sealed partial record PartesDoTexto(string Principal, string Assinatura, string Citacao)
{
    public static PartesDoTexto Separar(string original)
    {
        var texto = original.ReplaceLineEndings("\n");
        var c = InicioCitacao().Match(texto);
        string citacao = c.Success ? texto[c.Index..] : "";
        var atual = texto[..(texto.Length - citacao.Length)];
        var a = InicioAssinatura().Match(atual);
        return a.Success ? new(atual[..a.Index].TrimEnd(), atual[a.Index..], citacao) :
            new(atual.TrimEnd(), "", citacao);
    }

    [GeneratedRegex(@"^(?:>.*|Em .{1,500} escreveu:|On .{1,500} wrote:|-{2,} *(?:Mensagem original|Original Message|Forwarded message) *-{2,})", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InicioCitacao();
    [GeneratedRegex(@"^(?:-- ?$|Atenciosamente[,!.]? *$|Cordialmente[,!.]? *$|Enviado do meu )", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InicioAssinatura();
}
