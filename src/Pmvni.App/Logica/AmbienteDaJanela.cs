using System.Globalization;
using System.Text.RegularExpressions;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Quantos ambientes iguais a linha tem e a área do piso de um deles, lidos de "8 ambientes · piso 12,00 m²" (a quantidade
/// pode faltar: "piso 12,00 m²").</summary>
public sealed record IguaisEPiso(int? Quantidade, decimal? Piso);

/// <summary>Os textos da janela do ambiente (docs/esbocos-janela/3-ambiente.png), sem tipos WinUI (compilado também nos testes): a linha
/// "Ambientes iguais e piso", o tipo da esquadria como menu (Janela, Porta, Outro) mais a descrição, as medidas das caixas de número, o
/// chip do resultado (mínimo, sobra ou falta, veredito manual) e a frase "pelo cálculo" da faixa do topo. Cada texto reescrito devolve o
/// gravado sem mudança quando os valores não mudaram (nada fica pendente à toa).</summary>
public static partial class AmbienteDaJanela
{
    static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    [GeneratedRegex(@"(?<n>[0-9]+)\s+(?<w>ambientes?)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Quantidade();

    [GeneratedRegex(@"piso\s*(?:de\s*)?(?<p>[0-9][0-9.,]*[0-9])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Piso();

    /// <summary>A quantidade e o piso de "8 ambientes · piso 8,00 m²"; null se o texto não traz o piso.</summary>
    public static IguaisEPiso? LerIguais(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var p = Piso().Match(texto);
        if (!p.Success || RecalculoLinha.LerNumero(p.Groups["p"].Value) is not var (piso, _)) return null;
        var q = Quantidade().Match(texto);
        int? n = q.Success && int.TryParse(q.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
        return new IguaisEPiso(n, piso);
    }

    /// <summary>O texto com a quantidade e o piso trocados no lugar ("ambiente" no singular com 1); o resto fica. Sem mudança, o gravado.</summary>
    public static string TextoDosIguais(string gravado, int? quantidade, decimal piso)
    {
        ArgumentNullException.ThrowIfNull(gravado);
        if (LerIguais(gravado) is { } antes && antes.Piso == piso && (quantidade is null || antes.Quantidade == quantidade)) return gravado;
        var texto = gravado;
        var p = Piso().Match(texto);
        if (p.Success)
        {
            var g = p.Groups["p"];
            texto = texto[..g.Index] + Esquadrias.TextoDoNumero(piso) + texto[(g.Index + g.Length)..];
        }
        var q = Quantidade().Match(texto);
        if (quantidade is { } n && q.Success)
            texto = texto[..q.Index] + n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? "ambiente" : "ambientes") + texto[(q.Index + q.Length)..];
        return texto;
    }

    /// <summary>A conta do mínimo ("8,00 ÷ 5 = 1,60 m²") com outro piso; null se o texto não é uma divisão legível.</summary>
    public static string? MinimoComPiso(string? minimo, decimal piso) =>
        ContaEditavel.De(minimo) is { Operador: OperadorConta.Divisao } c ? (c with { A = piso }).Texto(minimo) : null;

    /// <summary>Validar "Ambientes iguais e piso" com outro piso: a conta do mínimo acompanha quando o piso dela era o de antes
    /// ("8,00 ÷ 5 = 1,60 m²" com 8 → 12: "12,00 ÷ 5 = 2,40 m²"); null quando o piso não mudou, a conta usa outro piso ou não se lê.</summary>
    public static string? MinimoQueAcompanha(string? minimo, decimal? pisoAntes, decimal pisoNovo) =>
        pisoAntes is { } antes && antes != pisoNovo && ContaEditavel.De(minimo) is { Operador: OperadorConta.Divisao } c && c.A == antes
            ? MinimoComPiso(minimo, pisoNovo) : null;

    // ---------- a esquadria ----------

    public static string NomeDaCategoria(CategoriaEsquadria c) => c switch
    {
        CategoriaEsquadria.Janela => "Janela",
        CategoriaEsquadria.Porta => "Porta",
        _ => "Outro",
    };

    static string? Palavra(CategoriaEsquadria c) => c switch { CategoriaEsquadria.Janela => "Janela", CategoriaEsquadria.Porta => "Porta", _ => null };

    /// <summary>O tipo gravado como menu e descrição: "Janela de correr" → (Janela, "de correr"); um tipo que não começa pela palavra
    /// do menu ("Basculante") fica inteiro na descrição.</summary>
    public static (CategoriaEsquadria Categoria, string Descricao) PartesDoTipo(string codigo, string tipo)
    {
        var t = (tipo ?? "").Trim();
        var c = Esquadrias.Categoria(codigo ?? "", t);
        if (Palavra(c) is { } w && t.StartsWith(w, StringComparison.OrdinalIgnoreCase) && (t.Length == w.Length || !char.IsLetter(t[w.Length])))
            return (c, t[w.Length..].Trim());
        return (c, t);
    }

    /// <summary>O tipo a gravar: a palavra do menu e a descrição ("Porta de correr"); "Outro" grava só a descrição (ou "Vão"). As mesmas
    /// partes do gravado devolvem o gravado.</summary>
    public static string ComporTipo(string gravado, string codigo, CategoriaEsquadria categoria, string descricao)
    {
        var d = (descricao ?? "").Trim();
        if (PartesDoTipo(codigo, gravado) == (categoria, d)) return gravado;
        if (Palavra(categoria) is not { } w) return d.Length == 0 ? "Vão" : d;
        return d.Length == 0 ? w : w + " " + d;
    }

    /// <summary>As medidas a gravar com a largura e a altura das caixas: o gravado se elas não mudaram ("80x210cm" fica), senão
    /// "2,00 × 1,70 m".</summary>
    public static string TextoDasMedidas(string? gravado, decimal largura, decimal altura) =>
        gravado is not null && Esquadrias.LerMedidas(gravado) == (largura, altura) ? gravado : Esquadrias.TextoMedidas(largura, altura);

    // ---------- o resultado ----------

    /// <summary>"vão total 5,08 m²" (o chip só leitura).</summary>
    public static string TextoDoTotal(ContaAmbiente? conta) => "vão total " + (conta?.TextoTotal ?? "—");

    static string SemUnidade(string m2) => m2.EndsWith(" m²", StringComparison.Ordinal) ? m2[..^3] : m2;

    /// <summary>O chip do resultado: "2,40 m² · sobra 2,68" (atende), "2,40 m² · falta 0,20" (não atende), "falta a medida de J1"
    /// (falta comprovar); com veredito manual, "aceito: …" e a etiqueta Manual. Null quando não há o que comparar.</summary>
    public static ChipDeVeredito? ChipDoResultado(ContaAmbiente? conta, Veredito? manual)
    {
        if (conta is null) return null;
        ChipDeVeredito? chip = conta.Situacao switch
        {
            "CONTA_CONFERE" => new ChipDeVeredito(conta.TextoDoMinimo + " · " + (conta.Total == conta.Minimo ? "no limite"
                : "sobra " + Esquadrias.TextoDoNumero((conta.Total ?? 0m) - (conta.Minimo ?? 0m))), TomDoChip.Atende, false),
            "NAO_ATENDE" => new ChipDeVeredito(conta.TextoDoMinimo + " · falta " + SemUnidade(conta.TextoFalta), TomDoChip.NaoAtende, false),
            "PENDENTE" => new ChipDeVeredito("falta " + conta.TextoPendencia, TomDoChip.Difere, false),
            _ => null,
        };
        if (chip is null) return null;
        return manual is { } m and not Veredito.Automatico ? VereditoDaLinha.Manual(chip.Texto, m) : chip;
    }

    /// <summary>A frase da faixa do topo: "pelo cálculo: atende (sobra 2,68 m²)"; null sem conta.</summary>
    public static string? PeloCalculo(ContaAmbiente? conta) => conta?.Situacao switch
    {
        "CONTA_CONFERE" => "pelo cálculo: atende" + (conta.Total == conta.Minimo ? " (no limite)"
            : " (sobra " + Esquadrias.TextoArea((conta.Total ?? 0m) - (conta.Minimo ?? 0m)) + ")"),
        "NAO_ATENDE" => "pelo cálculo: não atende (falta " + conta.TextoFalta + ")",
        "PENDENTE" => "pelo cálculo: falta comprovar",
        _ => null,
    };

    /// <summary>"1,50" para uma caixa de número (duas casas, vírgula).</summary>
    public static string Numero(decimal v) => v.ToString("N2", PtBr);
}
