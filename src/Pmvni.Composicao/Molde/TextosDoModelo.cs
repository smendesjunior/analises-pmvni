using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Pmvni.Composicao.Kit;

namespace Pmvni.Composicao;

/// <summary>Um texto impresso do modelo. <paramref name="Variavel"/>: vem dos dados (<c>{{ … }}</c>), não é texto fixo do modelo.</summary>
public sealed record TextoDoModelo(string Original, string Atual, bool Visivel, string? Grupo = null, bool Variavel = false)
{
    public string? Expressao { get; init; }
}

/// <summary>Endereça os textos pela expressão ou pelo literal no seu contexto e pela identidade da ocorrência nas listas.</summary>
internal sealed class TextosDoModelo(IReadOnlyDictionary<string, object?> revisoes)
{
    static readonly Regex Blocos = new(
        """(<!--.*?-->|\{#.*?#\}|\{%.*?%\}|\{\{.*?\}\}|<[A-Za-z!/](?:"[^"]*"|'[^']*'|[^'">])*>)""",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    public Dictionary<string, TextoDoModelo> Campos { get; } = new(StringComparer.Ordinal);

    // Reserve os ids explícitos antes dos índices, inclusive nas linhas ocultas.
    // Assim, uma revisão nunca vaza para outra linha ao ocultar ou reexibir a primeira.
    internal static string[] Identidades(IReadOnlyList<object?> lista)
    {
        var chaves = new string[lista.Count];
        var usadas = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < lista.Count; i++)
        {
            if (lista[i] is not IReadOnlyDictionary<string, object?> dado ||
                Dados.Obter(dado, "id") is not string { Length: > 0 } id) continue;
            var chave = Uri.EscapeDataString(id);
            if (usadas.Add(chave)) chaves[i] = chave;
        }
        for (var i = 0; i < lista.Count; i++)
        {
            if (chaves[i] is not null) continue;
            var indice = i.ToString(CultureInfo.InvariantCulture);
            var chave = indice;
            for (var n = 2; !usadas.Add(chave); n++)
                chave = indice + "-" + n.ToString(CultureInfo.InvariantCulture);
            chaves[i] = chave;
        }
        return chaves;
    }

    static string Identificador(string valor) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(valor)).AsSpan(0, 16));

    internal static string Instrumentar(string modelo, Dictionary<int, string>? posicoesAntigas = null)
    {
        var inicio = modelo.IndexOf("<body>", StringComparison.Ordinal);
        var fim = modelo.LastIndexOf("</body>", StringComparison.Ordinal);
        if (inicio < 0 || fim < inicio) return modelo;
        inicio += "<body>".Length;
        var resultado = new StringBuilder(modelo[..inicio]);
        // A posição só serve para importar as chaves anteriores. O contexto distingue, por exemplo, os dois
        // {{ s }} dos déficits, antes da análise e na conclusão. Os blocos sem-slot não geram campos.
        var partes = Blocos.Split(modelo[inicio..fim]);
        var chaves = new Dictionary<int, string>();
        var contexto = new List<string>();
        var semSlot = false;
        for (var i = 0; i < partes.Length; i++)
        {
            var token = partes[i];
            if (token == "<!--sem-slot-->") semSlot = true;
            else if (token == "<!--/sem-slot-->") semSlot = false;
            if (semSlot || string.IsNullOrWhiteSpace(token) || token.StartsWith('<') || token.StartsWith("{#")) continue;
            if (token.StartsWith("{%"))
            {
                var tag = token[2..^2].Trim();
                if (tag.StartsWith("for ") || tag.StartsWith("if ")) contexto.Add(tag);
                else if (tag == "else" && contexto.Count > 0) contexto[^1] += " else";
                else if (tag is "endfor" or "endif" && contexto.Count > 0) contexto.RemoveAt(contexto.Count - 1);
                continue;
            }
            var variavel = token.StartsWith("{{");
            var valor = variavel ? token[2..^2].Trim() : token.Trim();
            chaves[i] = (variavel, valor) switch
            {
                (true, "conclusao") => CamposDoModelo.Conclusao,
                (false, "CONCLUSÃO") => CamposDoModelo.TituloConclusao,
                _ => (variavel ? "v" : "f") + Identificador(string.Join('\n', contexto.Where(c => c != "if iluminacao.ambientes")) + "\n" + valor)
            };
        }
        // Use os vizinhos únicos como âncoras de um trecho repetido. A conta nominal e blocos
        // opcionais em outras seções não devem mudar as chaves da capa ou da conclusão.
        var repetidas = chaves.Values.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var posicoes = chaves.Keys.ToArray();
        for (var a = 0; a < posicoes.Length; a++)
        {
            if (!repetidas.Contains(chaves[posicoes[a]])) continue;
            var b = a + 1;
            while (b < posicoes.Length && repetidas.Contains(chaves[posicoes[b]])) b++;
            var trecho = posicoes[Math.Max(0, a - 1)..Math.Min(posicoes.Length, b + 1)];
            var sequencia = Identificador(string.Join('\n', trecho.Select(i => chaves[i])));
            for (var i = a; i < b; i++) chaves[posicoes[i]] = "d" + sequencia + "-" + (i - a + 1).ToString(CultureInfo.InvariantCulture);
            a = b - 1;
        }
        var numero = 0;
        for (var i = 0; i < partes.Length; i++)
        {
            var token = partes[i];
            if (!chaves.TryGetValue(i, out var slot))
            {
                resultado.Append(token);
                continue;
            }
            numero++;
            posicoesAntigas?.Add(numero, slot);
            if (token.StartsWith("{{"))
            {
                var expr = token[2..^2].Trim();
                if (expr.StartsWith("loop.") || expr.Split('|').Skip(1).Any(f => f.Trim() is "safe" or "pill" or "pill_vao" or "icone"))
                    resultado.Append(token);
                else
                    resultado.Append("{% texto_variavel ").Append(slot).Append(' ').Append(expr).Append(" %}");
            }
            else
            {
                // O texto já é HTML do modelo. O valor revisado será escapado ao renderizar.
                var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(token));
                resultado.Append("{% texto_fixo ").Append(slot).Append(' ').Append(payload).Append(" %}");
            }
        }
        return resultado.Append(modelo.AsSpan(fim)).ToString();
    }

    internal void Anexar(StringBuilder html, string slot, string ocorrencia, string originalHtml, string? expressao)
    {
        var original = WebUtility.HtmlDecode(originalHtml).Trim();
        if (original.Length == 0 && expressao is not ("conclusao" or "r.rotulo" or "r.texto"))
        {
            html.Append(originalHtml);
            return;
        }
        var chave = slot + ocorrencia;
        var revisao = Dados.Obter(revisoes, chave) as IReadOnlyDictionary<string, object?>;
        var revisado = revisao is null ? null : Dados.Obter(revisao, "texto") as string;
        var visivel = revisao is null || !Equals(Dados.Obter(revisao, "visivel"), false);
        Campos[chave] = new(original, revisado ?? original, visivel, Variavel: expressao is not null) { Expressao = expressao };
        html.Append("<pmvni-texto data-texto-modelo=\"").Append(PythonTexto.Escape(chave)).Append('"');
        if (!visivel) html.Append(" style=\"display:none\"");
        html.Append('>');
        if (revisado is null) html.Append(originalHtml);
        else
        {
            html.Append(originalHtml.AsSpan(0, originalHtml.Length - originalHtml.TrimStart().Length));
            html.Append(PythonTexto.Escape(revisado));
            html.Append(originalHtml.AsSpan(originalHtml.TrimEnd().Length));
        }
        html.Append("</pmvni-texto>");
    }
}
