using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>A operação entre os dois números da conta do índice.</summary>
public enum OperadorConta { Divisao, Multiplicacao }

/// <summary>Se o limite é um piso (≥) ou um teto (≤). Não se chama "Comparacao" porque esse nome já é a classe estática de
/// Comparacao.cs, no mesmo namespace.</summary>
public enum SentidoDoLimite { NoMinimo, NoMaximo }

/// <summary>A conta do "Cálculo / descrição" de um índice como valores editáveis na janela do grupo: <c>A ÷ B [× 100] = resultado</c>
/// ou <c>A × B = resultado</c>. O resultado é sempre calculado (só leitura). <see cref="Texto"/> devolve o texto do campo com a conta
/// reescrita (milhar e vírgula em pt-BR, unidades mantidas) e o que vinha antes e depois dela intacto.</summary>
public sealed partial record ContaEditavel(decimal A, string UnidadeA, OperadorConta Operador, decimal B, string UnidadeB, bool VezesCem)
{
    /// <summary>O resultado arredondado como o editor escreve (1 casa com × 100, 2 sem). Zero se a divisão é por zero.</summary>
    public decimal Resultado
    {
        get
        {
            if (Operador == OperadorConta.Multiplicacao) return Math.Round(A * B, Casas, MidpointRounding.AwayFromZero);
            if (B == 0) return 0m;
            return Math.Round(A / B * (VezesCem ? 100m : 1m), Casas, MidpointRounding.AwayFromZero);
        }
    }

    /// <summary>Casas do resultado: 1 numa taxa (× 100), 2 nos demais.</summary>
    public bool Percentual => Operador == OperadorConta.Divisao && VezesCem;
    public int Casas => Percentual ? 1 : 2;

    [GeneratedRegex(@"^\s*(?:m²|m2)", RegexOptions.CultureInvariant)]
    private static partial Regex DepoisComM2();

    [GeneratedRegex(@"^\s*%", RegexOptions.CultureInvariant)]
    private static partial Regex DepoisComPorcento();

    /// <summary>A conta do texto do campo; null se não há uma conta legível (veja <see cref="ContaIndice.Ler"/>).</summary>
    public static ContaEditavel? De(string? calculo)
    {
        if (ContaIndice.Ler(calculo) is not { } c) return null;
        var texto = calculo!;
        string Unidade(Range pos) => DepoisComM2().IsMatch(texto[pos.End.Value..]) ? "m²" : "";
        var mult = c.Operador == OperadorConta.Multiplicacao;
        return new ContaEditavel(c.Dividendo.Valor, Unidade(c.PosDividendo), c.Operador, c.Divisor.Valor, Unidade(c.PosDivisor),
            !mult && c.Percentual);
    }

    /// <summary>O texto do campo com a conta reescrita. Se <paramref name="original"/> tem uma conta, só o trecho dela (do primeiro
    /// número ao resultado e ao "%") muda; o prefixo e o sufixo ficam. Sem conta no original, a conta vai depois do texto que houver.</summary>
    public string Texto(string? original)
    {
        if (SoNumerosMudaram(original) is { } trocado) return trocado;
        var o = ContaIndice.Ler(original);
        var sb = new System.Text.StringBuilder();
        sb.Append(Numero(A, UnidadeA, o?.Dividendo.Casas ?? 0)).Append(' ').Append(Operador == OperadorConta.Divisao ? '÷' : '×').Append(' ')
          .Append(Numero(B, UnidadeB, o?.Divisor.Casas ?? 0));
        if (Percentual) sb.Append(" × 100");
        sb.Append(" = ").Append(RecalculoLinha.Formatar(Resultado, Casas, Percentual ? "%" : ""));
        var conta = sb.ToString();
        if (o is null || original is null) return string.IsNullOrWhiteSpace(original) ? conta : original.TrimEnd() + " " + conta;
        var inicio = o.PosDividendo.Start.Value;
        var fim = o.PosResultado.End.Value;
        if (DepoisComPorcento().Match(original[fim..]) is { Success: true } p) fim += p.Length;
        return original[..inicio] + conta + original[fim..];
    }

    /// <summary>Quando a conta tem a mesma forma da do original (operação, "× 100" e unidades), o original com só os números trocados:
    /// o operando que mudou e o resultado. Unidades como "m2", espaços, um "× 100" escrito ou a falta dele ficam como estavam. Null se a
    /// forma mudou (aí a conta inteira é reescrita).</summary>
    string? SoNumerosMudaram(string? original)
    {
        if (original is null || ContaIndice.Ler(original) is not { } o || De(original) is not { } antes) return null;
        if (antes.Operador != Operador || antes.VezesCem != VezesCem || antes.UnidadeA != UnidadeA || antes.UnidadeB != UnidadeB) return null;
        var t = original;
        t = Trocar(t, o.PosResultado, RecalculoLinha.Formatar(Resultado, Casas, ""));
        if (B != antes.B) t = Trocar(t, o.PosDivisor, Numero(B, UnidadeB, o.Divisor.Casas, comUnidade: false));
        if (A != antes.A) t = Trocar(t, o.PosDividendo, Numero(A, UnidadeA, o.Dividendo.Casas, comUnidade: false));
        return t;
    }

    static string Trocar(string texto, Range pos, string novo)
    {
        var (inicio, tamanho) = pos.GetOffsetAndLength(texto.Length);
        return texto[..inicio] + novo + texto[(inicio + tamanho)..];
    }

    /// <summary>Um operando escrito com o mesmo número de casas do original (no mínimo as do valor; uma área tem sempre 2).</summary>
    static string Numero(decimal valor, string unidade, int casasDoOriginal, bool comUnidade = true)
    {
        var casas = Math.Max(Math.Max(valor.Scale, casasDoOriginal), unidade == "m²" ? ContaIndice.CasasDeArea : 0);
        return RecalculoLinha.Formatar(valor, casas, comUnidade ? unidade : "");
    }
}

/// <summary>O limite de um índice como piso ou teto editável: "≥ 10%", "≤ 60%", "≥ 3,00 m". Faixas ("entre 1,50 e 3,00 m") e
/// textos que não são número ("conforme a zona") não são editáveis aqui (<see cref="De"/> devolve null).</summary>
public sealed record LimiteEditavel(SentidoDoLimite Comparacao, decimal Valor, string Unidade)
{
    /// <summary>O limite escrito: "≥ 10%", "≤ 60%", "≥ 3,00 m".</summary>
    public string Texto() => (Comparacao == SentidoDoLimite.NoMinimo ? "≥ " : "≤ ") + RecalculoLinha.Formatar(Valor, Valor.Scale, Unidade);

    /// <summary>O limite do texto; null se não é um mínimo ou um máximo legível.</summary>
    public static LimiteEditavel? De(string? limite)
    {
        // Os dois botões do editor são inclusivos. Preserve os limites estritos no campo de texto livre.
        if (RecalculoLinha.LerCriterio(limite) is not { Estrito: false } c || (c.Minimo is null) == (c.Maximo is null)) return null;
        return c.Minimo is { } min ? new LimiteEditavel(SentidoDoLimite.NoMinimo, min.Valor, min.Unidade)
            : new LimiteEditavel(SentidoDoLimite.NoMaximo, c.Maximo!.Valor, c.Maximo!.Unidade);
    }

}
