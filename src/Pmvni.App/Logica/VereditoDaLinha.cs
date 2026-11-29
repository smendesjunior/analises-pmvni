using System.Text.RegularExpressions;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>A cor do chip de veredito na janela do índice: atende (verde), difere (laranja), não atende (vermelho).</summary>
public enum TomDoChip { Atende, Difere, NaoAtende }

/// <summary>O chip de veredito de uma linha da janela do índice (docs/esbocos-janela/2-indice.png): o texto ("98,8 ≥ 10 · atende",
/// "aceito: difere 0,06 pp"), a cor e se leva a etiqueta "Manual".</summary>
public sealed record ChipDeVeredito(string Texto, TomDoChip Tom, bool Manual);

/// <summary>Os textos da janela do índice que dependem do cálculo e do veredito (sem tipos WinUI: compilado também nos testes).
/// "No projeto" compara o valor declarado com o resultado da conta; "Limite da zona" compara o resultado (ou, sem conta, o valor
/// declarado) com o limite. O veredito manual aparece no chip que decide: no "No projeto" quando ele difere da conta, senão no limite.</summary>
public static partial class VereditoDaLinha
{
    /// <summary>A chave da escolha de veredito ainda não validada em <see cref="EdicoesPendentes"/> (não é um campo da linha).</summary>
    public const string Campo = "veredito";

    /// <summary>Os itens do menu do chip, na ordem do desenho.</summary>
    public static IReadOnlyList<Veredito> Opcoes { get; } = [Veredito.Automatico, Veredito.Aceitar, Veredito.Divergente, Veredito.NaoAtende];

    public static string RotuloDoMenu(Veredito v) => v switch
    {
        Veredito.Aceitar => "Aceitar mesmo assim",
        Veredito.Divergente => "Marcar como divergente",
        Veredito.NaoAtende => "Marcar como não atende",
        _ => "Automático (pelo cálculo)",
    };

    /// <summary>O resultado da conta, como o chip só leitura mostra ("35,1%", "0,45"); null sem conta legível.</summary>
    public static string? Resultado(string? calculo) =>
        ContaEditavel.De(calculo) is { } c ? RecalculoLinha.Formatar(c.Resultado, c.Casas, c.VezesCem || ContaIndice.Ler(calculo)!.Resultado.Unidade == "%" ? "%" : "") : null;

    /// <summary>O "No projeto" difere do resultado da conta (na precisão do menos preciso). False sem conta ou sem valor legível.</summary>
    public static bool Difere(string? calculo, string? projeto) => Diferenca(calculo, projeto) is { } d && d != 0m;

    /// <summary>|projeto − conta| quando os dois se comparam (mesma unidade): 0 se concordam; null se não se comparam.</summary>
    static decimal? Diferenca(string? calculo, string? projeto)
    {
        if (ContaEditavel.De(calculo) is not { } c || ContaIndice.Ler(calculo) is not { } lida || RecalculoLinha.LerMedida(projeto) is not { } v) return null;
        var unidade = c.VezesCem ? "%" : lida.Resultado.Unidade;
        if (v.Unidade != unidade) return null;
        return ContaIndice.Concorda(v.Valor, v.Casas, c.Resultado, c.Casas) ? 0m : Math.Abs(v.Valor - c.Resultado);
    }

    /// <summary>O chip do "No projeto": confere com o cálculo ou difere dele; null quando não há o que comparar.</summary>
    public static ChipDeVeredito? DoProjeto(string? calculo, string? projeto, Veredito? manual)
    {
        if (Diferenca(calculo, projeto) is not { } d) return null;
        var v = RecalculoLinha.LerMedida(projeto)!;
        var c = ContaEditavel.De(calculo)!;
        var unidade = v.Unidade == "%" ? "pp" : v.Unidade;
        var casas = Math.Max(v.Casas, c.Casas);
        var baseTexto = d == 0m ? "confere com o cálculo" : "difere " + RecalculoLinha.Formatar(d, casas, unidade);
        if (d != 0m && manual is { } m and not Veredito.Automatico) return Manual(baseTexto, m);
        return new ChipDeVeredito(baseTexto, d == 0m ? TomDoChip.Atende : TomDoChip.Difere, false);
    }

    /// <summary>O chip do limite: "98,8 ≥ 10 · atende"; null quando o limite não se lê ou não há valor comparável.</summary>
    public static ChipDeVeredito? DoLimite(string? calculo, string? projeto, string? limite, Veredito? manual)
    {
        if (Comparar(calculo, projeto, limite) is not var (valor, simbolo, atende)) return null;
        var baseTexto = valor + " " + simbolo + " · " + (atende ? "atende" : "não atende");
        if (!Difere(calculo, projeto) && manual is { } m and not Veredito.Automatico) return Manual(baseTexto, m);
        return new ChipDeVeredito(baseTexto, atende ? TomDoChip.Atende : TomDoChip.NaoAtende, false);
    }

    /// <summary>A frase da faixa do topo, ao lado da situação: "pelo cálculo: atende o limite"; null sem comparação.</summary>
    public static string? PeloCalculo(string? calculo, string? projeto, string? limite) =>
        Comparar(calculo, projeto, limite) is var (_, _, atende) ? "pelo cálculo: " + (atende ? "atende o limite" : "não atende o limite") : null;

    /// <summary>O aviso do rodapé quando o veredito foi mudado à mão; null no automático.</summary>
    public static string? Rodape(Veredito? manual) => manual switch
    {
        Veredito.Aceitar => "Divergência aceita manualmente",
        Veredito.Divergente => "Marcado como divergente manualmente",
        Veredito.NaoAtende => "Marcado como não atende manualmente",
        _ => null,
    };

    internal static ChipDeVeredito Manual(string baseTexto, Veredito m) => m switch
    {
        Veredito.Aceitar => new ChipDeVeredito("aceito: " + baseTexto, TomDoChip.Atende, true),
        Veredito.Divergente => new ChipDeVeredito("divergente: " + baseTexto, TomDoChip.Difere, true),
        _ => new ChipDeVeredito("não atende: " + baseTexto, TomDoChip.NaoAtende, true),
    };

    /// <summary>O valor comparado (o resultado da conta, se há conta na unidade do limite; senão o "No projeto"), escrito sem unidade, o
    /// símbolo com o limite ("≥ 10", "≤ 50", "entre 1,50 e 3,00") e se atende (a conta compara pelo valor exato, como o recálculo).</summary>
    static (string Valor, string Simbolo, bool Atende)? Comparar(string? calculo, string? projeto, string? limite)
    {
        if (RecalculoLinha.LerCriterio(limite) is not { } criterio) return null;
        Medida? exato = null;
        string? escrito = null;
        if (ContaEditavel.De(calculo) is { } c && ContaIndice.Ler(calculo) is { } lida)
        {
            var unidade = c.VezesCem ? "%" : lida.Resultado.Unidade;
            if (unidade == criterio.Unidade || unidade.Length == 0 || criterio.Unidade.Length == 0)
            {
                var valor = c.Operador == OperadorConta.Multiplicacao ? c.A * c.B : c.B == 0 ? 0m : c.A / c.B * (c.VezesCem ? 100m : 1m);
                exato = new Medida(valor, unidade, c.Casas);
                escrito = RecalculoLinha.Formatar(c.Resultado, c.Casas, "");
            }
        }
        if (exato is null && RecalculoLinha.LerMedida(projeto) is { } v)
        {
            exato = v;
            escrito = RecalculoLinha.Formatar(v.Valor, v.Casas, "");
        }
        if (exato is null || RecalculoLinha.Comparar(exato, criterio) is not var (atende, _)) return null;
        string N(Medida m) => RecalculoLinha.Formatar(m.Valor, m.Casas, "");
        var simbolo = criterio switch
        {
            { Minimo: { } min, Maximo: { } max } => "entre " + N(min) + " e " + N(max),
            { Minimo: { } min } => "≥ " + N(min),
            _ => "≤ " + N(criterio.Maximo!),
        };
        return (escrito!, simbolo, atende);
    }

    // ---------- a escolha de veredito ainda não validada ----------

    /// <summary>A escolha pendente como texto de <see cref="EdicoesPendentes"/>: "Aceitar|motivo".</summary>
    public static string Pendente(Veredito v, string? motivo) => v + "|" + (motivo ?? "");

    /// <summary>O inverso de <see cref="Pendente"/>; null se o texto não é uma escolha.</summary>
    public static (Veredito Veredito, string Motivo)? LerPendente(string? texto)
    {
        if (texto is null || texto.IndexOf('|') is not (var i and > 0) || !Enum.TryParse<Veredito>(texto[..i], out var v)) return null;
        return (v, texto[(i + 1)..]);
    }

    // ---------- os textos reescritos pelas caixas de número ----------

    [GeneratedRegex(@"(?<![\p{L}0-9.,])[-+]?[0-9][0-9.,]*", RegexOptions.CultureInvariant)]
    private static partial Regex Numero();

    [GeneratedRegex(@"^\s*(%|[mM]2(?![0-9])|[\p{L}²³]+\.?)", RegexOptions.CultureInvariant)]
    private static partial Regex UnidadeDepois();

    /// <summary>O "No projeto" com outro número: só o número muda ("98,74 %" → "98,8 %"; o resto do texto fica). Null se o texto não tem
    /// exatamente um número.</summary>
    public static string? TrocarValor(string? texto, decimal valor, int casas)
    {
        if (texto is null) return null;
        var ms = Numero().Matches(texto);
        if (ms.Count != 1) return null;
        var m = ms[0];
        var fim = m.Index + m.Length;
        var numero = m.Value.TrimEnd('.', ',');
        fim -= m.Value.Length - numero.Length;
        return texto[..m.Index] + RecalculoLinha.Formatar(valor, casas, "") + texto[fim..];
    }

    [GeneratedRegex(@"(?<![\p{L}])(?:≥|>=|=>|≤|<=|=<|>|<|no\s+m[íi]nimo(?:\s+de)?|no\s+m[áa]ximo(?:\s+de)?|m[íi]nimo(?:\s+de)?|m[áa]ximo(?:\s+de)?|m[íi]n\.?|m[áa]x\.?|at[ée]|a\s+partir\s+de|pelo\s+menos)\s*:?\s*$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ComparacaoAntes();

    /// <summary>O limite reescrito ("≥ 10%"): só a comparação, o número e a unidade mudam; o que vinha antes ("Art. 5: ") e depois
    /// (" (PDM, Anexo VI)") da medida no texto gravado fica. A medida é o número logo depois de uma comparação ("mínimo de 10%",
    /// "≥ 10%"); sem comparação junto, o único número do texto, e a comparação nova entra antes dele ("Mínimo exigido: ≥ 10% da área").
    /// Sem como achar a medida (vários números, nenhum junto de uma comparação), só o limite novo.</summary>
    public static string TextoDoLimite(string? gravado, LimiteEditavel novo)
    {
        ArgumentNullException.ThrowIfNull(novo);
        var texto = novo.Texto();
        if (gravado is null) return texto;
        var ms = Numero().Matches(gravado);
        Match? m = null;
        var inicio = 0;
        foreach (Match n in ms)
            if (ComparacaoAntes().Match(gravado[..n.Index]) is { Success: true } c) { m = n; inicio = c.Index; break; }
        if (m is null)
        {
            if (ms.Count != 1) return texto;
            m = ms[0];
            inicio = m.Index;
        }
        var numero = m.Value.TrimEnd('.', ',');
        var resto = gravado[(m.Index + numero.Length)..];
        var u = UnidadeDepois().Match(resto);
        var sufixo = u.Success ? resto[u.Length..] : resto;
        return gravado[..inicio] + texto + sufixo.TrimEnd();
    }
}
