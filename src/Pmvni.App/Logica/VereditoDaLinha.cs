using System.Globalization;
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
        if (ContaIndice.Concorda(v.Valor, v.Casas, c.Resultado, c.Casas)) return 0m;
        try { return Math.Abs(v.Valor - c.Resultado); }
        catch (OverflowException) { return null; }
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
        if (ContaIndice.Ler(calculo) is { } conta)
        {
            var unidade = conta.Resultado.Unidade;
            if (unidade == criterio.Unidade || unidade.Length == 0 || criterio.Unidade.Length == 0)
                exato = new Medida(conta.Calcular(), unidade, conta.Operador == OperadorConta.Multiplicacao ? 2 : conta.CasasDoResultado);
        }
        exato ??= RecalculoLinha.LerMedida(projeto);
        if (exato is null || RecalculoLinha.Comparar(exato, criterio) is not var (atende, _) ||
            RecalculoLinha.NaUnidade(exato, criterio.Unidade) is not { } numero) return null;
        // A comparação não exibe unidades. Converter também o número visível e aumentar a precisão se o arredondamento mudar a conclusão.
        bool convertido = exato.Unidade.Length > 0 && criterio.Unidade.Length > 0 && exato.Unidade != criterio.Unidade;
        int casas = convertido ? 0 : exato.Casas;
        while (casas < numero.Scale)
        {
            var arredondado = Math.Round(numero, casas, MidpointRounding.AwayFromZero);
            if (convertido ? numero == arredondado : RecalculoLinha.Atende(arredondado, criterio.Unidade, criterio) == atende) break;
            casas++;
        }
        var escrito = RecalculoLinha.Formatar(Math.Round(numero, casas, MidpointRounding.AwayFromZero), casas, "");
        string N(Medida m) => RecalculoLinha.Formatar(m.Valor, m.Casas, "");
        var simbolo = criterio switch
        {
            { Minimo: { } min, Maximo: { } max } => "entre " + N(min) + " e " + N(max),
            { Minimo: { } min } => (criterio.Estrito ? "> " : "≥ ") + N(min),
            _ => (criterio.Estrito ? "< " : "≤ ") + N(criterio.Maximo!),
        };
        return (escrito, simbolo, atende);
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

    [GeneratedRegex(@"(?<![\p{L}0-9.,])[-+−]?[0-9][0-9.,]*", RegexOptions.CultureInvariant)]
    private static partial Regex Numero();

    /// <summary>A unidade logo depois do número: só unidades de verdade (%, m, m², cm, mm, km, ha, pavimentos, vagas…), não qualquer
    /// palavra ("Art. 5 da Lei": "da" não é unidade; revisão 5.2.1, N4).</summary>
    [GeneratedRegex(@"^\s*(%|[mM][²³23](?![0-9])|metros?(?:\s+(?:quadrados?|c[úu]bicos?))?|[ck]?m|mm|ha|hectares?|pav(?:imentos?|\.)?|andares?|vagas?|unidades?|un\.?|graus|°)(?![\p{L}0-9])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex UnidadeDepois();

    /// <summary>A palavra logo depois do número (o leitor do critério a toma como unidade, mesmo fora da lista de <see cref="UnidadeDepois"/>).</summary>
    [GeneratedRegex(@"^\s*([\p{L}²³]+\.?)", RegexOptions.CultureInvariant)]
    private static partial Regex PalavraDepois();

    /// <summary>A unidade como o critério a compara (m2 → m², metros → m, pavimentos → pav).</summary>
    static string UnidadeNormal(string u)
    {
        u = u.Trim().TrimEnd('.').ToLower(PtBr).Replace("m2", "m²", StringComparison.Ordinal).Replace("m3", "m³", StringComparison.Ordinal);
        if (u.StartsWith("metro", StringComparison.Ordinal) && u.Contains("quadrado", StringComparison.Ordinal)) return "m²";
        if (u.StartsWith("metro", StringComparison.Ordinal) && u.Contains("bico", StringComparison.Ordinal)) return "m³";
        if (u.StartsWith("metro", StringComparison.Ordinal)) return "m";
        if (u.StartsWith("pav", StringComparison.Ordinal)) return "pav";
        if (u.StartsWith("vaga", StringComparison.Ordinal)) return "vaga";
        return u;
    }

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

    /// <summary>Comparações escritas que não têm par seguro no outro sentido ("não inferior a", "igual ou superior a", "acima de"): a
    /// comparação inteira é reescrita com o símbolo.</summary>
    [GeneratedRegex(@"(?<![\p{L}])(?:(?:igual\s+ou\s+)?(?:n[ãa]o\s+)?(?:superior|inferior|maior|menor)(?:\s+ou\s+igual)?\s+(?:a|que|do\s+que)|acima\s+de|abaixo\s+de|mais\s+de|menos\s+de)\s*:?\s*$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex OutraComparacaoAntes();

    [GeneratedRegex(@"^\s*(?:≥|>=|=>|≤|<=|=<|>|<)\s*:?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex SoSimbolo();

    /// <summary>As palavras de sentido: mínimo/máximo (e flexões, "mín", "mín." e as formas sem acento, como o leitor do critério aceita)
    /// e, só na comparação junto da medida, "pelo menos", "a partir de" (piso) e "até" (teto).</summary>
    [GeneratedRegex(@"(?<![\p{L}])(?:(?<min>m[íi]nim[oa]s?|m[íi]n\.?)|(?<max>m[áa]xim[oa]s?|m[áa]x\.?)|(?<piso>pelo\s+menos|a\s+partir\s+de)|(?<teto>at[ée]))(?![\p{L}])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PalavraDeSentido();

    /// <summary>O mínimo/máximo do texto antes da medida que diz o sentido do limite: junto dela, só com "exigido", "permitido" e afins e
    /// os dois pontos no meio ("Mínimo exigido: ", "Área mínima: "). Um mínimo mais longe ("Requisitos mínimos (Art. 5): ") não é o
    /// sentido e não troca (revisão 5.2.1, M2).</summary>
    [GeneratedRegex(@"(?<![\p{L}])(?:m[íi]nim[oa]s?|m[áa]xim[oa]s?|m[íi]n\.?|m[áa]x\.?)(?![\p{L}])(?:\s+(?:exigid|permitid|admitid|aceit|obrigat[óo]ri)[oa]s?)?(?:\s+(?:pel[oa]s?|n[oa]s?|segundo|conforme)\s+[\p{L}\p{N}./º°-]+(?:\s+[\p{L}\p{N}./º°-]+){0,2})?(?:\s+de)?\s*:?\s*$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex SentidoJuntoDaMedida();

    /// <summary>Um ano (1800 a 2099) escrito sozinho: depois de "até" ou "a partir de" é uma data, não a medida (revisão 5.2.1, M3).</summary>
    [GeneratedRegex(@"^(?:18|19|20)\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex Ano();

    static readonly Dictionary<string, string> MinimoParaMaximo = new(StringComparer.Ordinal)
    {
        ["mínimo"] = "máximo", ["mínima"] = "máxima", ["mínimos"] = "máximos", ["mínimas"] = "máximas",
        ["minimo"] = "maximo", ["minima"] = "maxima", ["minimos"] = "maximos", ["minimas"] = "maximas",
        ["mín."] = "máx.", ["min."] = "max.", ["mín"] = "máx", ["min"] = "max",
    };
    static readonly Dictionary<string, string> MaximoParaMinimo = MinimoParaMaximo.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.Ordinal);
    static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>A palavra nova com a caixa da antiga (MÍNIMO → MÁXIMO, Mínimo → Máximo).</summary>
    static string NaCaixaDe(string antiga, string nova)
    {
        var letras = antiga.Where(char.IsLetter).ToList();
        if (letras.Count > 1 && letras.All(char.IsUpper)) return nova.ToUpper(PtBr);
        return char.IsUpper(antiga[0]) ? char.ToUpper(nova[0], PtBr) + nova[1..] : nova;
    }

    /// <summary>As famílias de palavras de sentido no texto (mínimo, máximo).</summary>
    static (bool Minimo, bool Maximo) Familias(string texto)
    {
        bool min = false, max = false;
        foreach (Match p in PalavraDeSentido().Matches(texto))
        {
            min |= p.Groups["min"].Success;
            max |= p.Groups["max"].Success;
        }
        return (min, max);
    }

    /// <summary>O texto com as palavras do outro sentido trocadas pelas de <paramref name="alvo"/>; as que já são dele ficam. Com
    /// <paramref name="comparacao"/>, também "pelo menos"/"a partir de" ↔ "até".</summary>
    static string NoSentido(string texto, SentidoDoLimite alvo, bool comparacao) =>
        PalavraDeSentido().Replace(texto, p =>
        {
            var v = p.Value;
            var chave = v.ToLower(PtBr);
            if (alvo == SentidoDoLimite.NoMaximo && p.Groups["min"].Success && MinimoParaMaximo.TryGetValue(chave, out var max)) return NaCaixaDe(v, max);
            if (alvo == SentidoDoLimite.NoMinimo && p.Groups["max"].Success && MaximoParaMinimo.TryGetValue(chave, out var min)) return NaCaixaDe(v, min);
            if (comparacao && alvo == SentidoDoLimite.NoMaximo && p.Groups["piso"].Success) return NaCaixaDe(v, "até");
            if (comparacao && alvo == SentidoDoLimite.NoMinimo && p.Groups["teto"].Success) return NaCaixaDe(v, "pelo menos");
            return v;
        });

    /// <summary>O limite reescrito: a comparação, o número e a unidade mudam; o que vinha antes ("Art. 5: ") e depois (" (PDM, Anexo VI)")
    /// da medida no texto gravado fica. A medida é o número logo depois de uma comparação ("mínimo de 10%", "≥ 10%"); sem comparação junto,
    /// o único número do texto. 5.2.1: a comparação escrita em palavras segue o sentido novo nas mesmas palavras ("mínimo de" ↔ "máximo
    /// de", "no mínimo" ↔ "no máximo", "pelo menos"/"a partir de" ↔ "até"), e o mínimo/máximo do texto antes da medida também ("Mínimo
    /// exigido: 10%" → "Máximo exigido: 20%"); o símbolo continua símbolo. Comparação sem par seguro ("não inferior a") ou texto antes com
    /// mínimo e máximo juntos: a comparação inteira vira o símbolo ("≤ 20%") e o resto fica. Sem como achar a medida (vários números,
    /// nenhum junto de uma comparação), só o limite novo.</summary>
    public static string TextoDoLimite(string? gravado, LimiteEditavel novo)
    {
        ArgumentNullException.ThrowIfNull(novo);
        var texto = novo.Texto();
        if (gravado is null) return texto;
        var ms = Numero().Matches(gravado);
        Match? m = null;
        var inicio = 0;
        var emPalavras = false;
        foreach (Match n in ms)
        {
            if (!PareceMedida(gravado, n)) continue;
            var antes = gravado[..n.Index];
            if (ComparacaoAntes().Match(antes) is { Success: true } c) { m = n; inicio = c.Index; emPalavras = true; break; }
            if (OutraComparacaoAntes().Match(antes) is { Success: true } o) { m = n; inicio = o.Index; break; }
        }
        if (m is null)
        {
            // Sem comparação junto: o único número do texto ou, com vários, o único na unidade do limite ("Art. 5: 10%" → o 10%; num
            // "Lote de 360 m², taxa: 10" para um limite em %, nenhum: só o limite novo).
            var naUnidade = novo.Unidade.Length == 0 ? new List<Match>() : ms.Where(n =>
                UnidadeDepois().Match(gravado[(n.Index + n.Value.TrimEnd('.', ',').Length)..]) is { Success: true } un
                && UnidadeNormal(un.Groups[1].Value) == UnidadeNormal(novo.Unidade)).ToList();
            if (ms.Count == 1) m = ms[0];
            else if (naUnidade.Count == 1) m = naUnidade[0];
            else return texto;
            inicio = m.Index;
        }
        var numero = m.Value.TrimEnd('.', ',');
        var resto = gravado[(m.Index + numero.Length)..];
        var u = UnidadeDepois().Match(resto);
        var sufixo = u.Success ? resto[u.Length..] : resto;
        var prefixo = gravado[..inicio];
        var comparacao = gravado[inicio..m.Index];
        var medida = RecalculoLinha.Formatar(novo.Valor, novo.Valor.Scale, novo.Unidade);
        if (u.Success && u.Groups[1].Value.StartsWith("metro", StringComparison.OrdinalIgnoreCase) &&
            UnidadeNormal(u.Groups[1].Value) == UnidadeNormal(novo.Unidade))
        {
            medida = RecalculoLinha.Formatar(novo.Valor, novo.Valor.Scale, "") + " " + u.Groups[1].Value;
            texto = (novo.Comparacao == SentidoDoLimite.NoMinimo ? "≥ " : "≤ ") + medida;
        }
        // Revisão 5.2.1 (P1): uma unidade fora da lista ("pisos", "pavtos", "ml") que é a mesma do limite novo sai uma vez só, na grafia
        // do texto ("máximo de 2 pisos" → "mínimo de 3 pisos").
        if (!u.Success && novo.Unidade.Length > 0 && PalavraDepois().Match(resto) is { Success: true } palavra
            && UnidadeNormal(palavra.Groups[1].Value) == UnidadeNormal(novo.Unidade))
        {
            medida = RecalculoLinha.Formatar(novo.Valor, novo.Valor.Scale, "") + " " + palavra.Groups[1].Value;
            texto = (novo.Comparacao == SentidoDoLimite.NoMinimo ? "≥ " : "≤ ") + medida;
            sufixo = resto[palavra.Length..];
        }
        var (minAntes, maxAntes) = Familias(prefixo);
        var (minNaComparacao, maxNaComparacao) = Familias(comparacao);
        var seguro = !((minAntes || minNaComparacao) && (maxAntes || maxNaComparacao));
        // Só o mínimo/máximo junto da medida diz o sentido e troca; o resto do texto antes fica.
        var junto = seguro ? SentidoJuntoDaMedida().Match(prefixo) : Match.Empty;
        if (junto.Success) prefixo = prefixo[..junto.Index] + NoSentido(prefixo[junto.Index..], novo.Comparacao, comparacao: false);
        string meio;
        if (comparacao.Length == 0)
            // Sem comparação junto da medida: o mínimo/máximo junto dela já diz o sentido; senão, o símbolo entra.
            meio = junto.Success ? medida : texto;
        else if (!emPalavras || SoSimbolo().IsMatch(comparacao))
            meio = texto;
        else if (!seguro)
            // Mínimo e máximo juntos: as palavras ficam como estão e o símbolo diz o sentido.
            meio = comparacao + (char.IsWhiteSpace(comparacao[^1]) ? "" : " ") + texto;
        else
        {
            var palavras = NoSentido(comparacao, novo.Comparacao, comparacao: true);
            meio = palavras + (char.IsWhiteSpace(palavras[^1]) ? "" : " ") + medida;
            // Rede de segurança (revisão 5.2.1, I1): se as palavras não passaram a dizer o sentido novo, vale o símbolo.
            if (LimiteEditavel.De(meio) is { } lido && lido.Comparacao != novo.Comparacao) meio = texto;
        }
        return prefixo + meio + sufixo.TrimEnd();
    }

    /// <summary>O número pode ser a medida do limite: com unidade, sempre; sem unidade, não quando é um ano ("até 2030:", "a partir de
    /// 2027,"). A pontuação depois não conta: "máximo de 1,5; ver Anexo VI" é uma medida sem unidade (revisão 5.2.1, N2).</summary>
    static bool PareceMedida(string gravado, Match n)
    {
        var numero = n.Value.TrimEnd('.', ',');
        var resto = gravado[(n.Index + numero.Length)..];
        return UnidadeDepois().IsMatch(resto) || !Ano().IsMatch(numero);
    }
}
