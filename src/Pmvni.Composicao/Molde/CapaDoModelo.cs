using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.Composicao;

/// <summary>Os textos da capa no modelo oficial, pela chave do texto do modelo (<see cref="TextoDoModelo"/>: o número do texto e, num
/// quadro, <c>/N</c> da ocorrência). Decisão de 28/11/2026: os textos que vêm dos dados da capa se editam pela linha <c>capa/01</c>
/// (janela da capa), e os rótulos fixos da capa ("RELATÓRIO TÉCNICO DE ANÁLISE", "PROTOCOLO", "PONTOS A CONFIRMAR"…) seguem o modelo,
/// como o cabeçalho e o rodapé. A capa abre o corpo do modelo, então a numeração dos textos dela não depende das trocas condicionais
/// que o renderizador faz mais adiante no modelo.</summary>
public static partial class CapaDoModelo
{
    sealed record Mapa(IReadOnlyDictionary<string, string> Variaveis, IReadOnlySet<string> Fixos);

    static readonly Lazy<Mapa> mapa = new(() => Montar(ModeloOficial.Carregar().Html));

    [GeneratedRegex("""\{% texto_(variavel|fixo) ([a-z0-9-]+) (.*?) %\}|<div\b[^>]*>|</div>""", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Marcas();

    static Mapa Montar(string html)
    {
        var fonte = TextosDoModelo.Instrumentar(RelatorioRenderer.NovasLinhas(html));
        var inicio = fonte.IndexOf("<div class=\"cover\">", StringComparison.Ordinal);
        var variaveis = new Dictionary<string, string>(StringComparer.Ordinal);
        var fixos = new HashSet<string>(StringComparer.Ordinal);
        if (inicio < 0) return new(variaveis, fixos);
        var nivel = 0;
        foreach (Match m in Marcas().Matches(fonte, inicio))
        {
            if (m.Value.StartsWith("<div", StringComparison.Ordinal)) { nivel++; continue; }
            if (m.Value == "</div>") { if (--nivel == 0) break; continue; }
            var slot = m.Groups[2].Value;
            if (m.Groups[1].Value == "fixo") { fixos.Add(slot); continue; }
            var expr = m.Groups[3].Value.Trim();
            if (expr.StartsWith("capa.", StringComparison.Ordinal) && !expr.Contains('|')) variaveis[slot] = expr[5..];
            else if (expr.StartsWith("q.", StringComparison.Ordinal) && !expr.Contains('|')) variaveis[slot] = "quadros/{0}/" + expr[2..];
            else fixos.Add(slot);   // outra expressão dentro da capa: segue o modelo
        }
        return new(variaveis, fixos);
    }

    /// <summary>O número do texto e a ocorrência ("57/2" → 57 e "2"); sem prefixo de grupo.</summary>
    static (string Slot, string? Ocorrencia) Partes(string chave)
    {
        var barra = chave.IndexOf('/');
        return barra < 0 ? (chave, null) : (chave[..barra], chave[(barra + 1)..]);
    }

    /// <summary>O campo da linha <c>capa/01</c> que o texto do modelo <paramref name="chave"/> imprime (<c>requerente</c>,
    /// <c>quadros/2/destaque</c>); null se a chave não é um texto da capa que vem dos dados.</summary>
    public static string? Campo(string chave)
    {
        var (slot, ocorrencia) = Partes(chave);
        if (!mapa.Value.Variaveis.TryGetValue(slot, out var campo)) return null;
        if (!campo.Contains("{0}", StringComparison.Ordinal)) return ocorrencia is null ? campo : null;
        return ocorrencia is not null && int.TryParse(ocorrencia, NumberStyles.None, CultureInfo.InvariantCulture, out var i)
            ? string.Format(CultureInfo.InvariantCulture, campo, i) : null;
    }

    /// <summary>O texto do modelo é um rótulo fixo da capa (segue o modelo; não se edita).</summary>
    public static bool Fixo(string chave) => mapa.Value.Fixos.Contains(Partes(chave).Slot);

    /// <summary>A chave é de um texto da capa (variável ou fixo) ou de um bloco da capa (<c>grupo-ic-57/0</c>).</summary>
    public static bool NaCapa(string chave)
    {
        var m = PrefixoDeGrupo().Match(chave);
        var resto = m.Success ? chave[m.Length..] : chave;
        var slot = Partes(resto).Slot;
        return mapa.Value.Fixos.Contains(slot) || mapa.Value.Variaveis.ContainsKey(slot);
    }

    [GeneratedRegex("^grupo-[a-z]+-", RegexOptions.CultureInvariant)]
    private static partial Regex PrefixoDeGrupo();
}
