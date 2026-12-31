using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Tarefa 16 (conferência depois da edição): as referências entre as partes do relatório que a edição pode quebrar.
/// <see cref="Quebradas"/> e <see cref="Contraditorias"/> entram nos <see cref="ConferenciaRevisao.Erros"/> (bloqueiam a exportação);
/// <see cref="FigurasRenumeradas"/> só avisa. Cada mensagem começa pela seção do relatório e pelo item, figura ou linha que cita
/// (<c>"ANÁLISE · ITEM 01 (campo verificacao): …"</c>).
/// <para>Como cada citação se resolve (o mesmo que o relatório imprime):</para>
/// <list type="bullet">
/// <item>nos textos dos itens e na conclusão, "item NN" virou token na importação ou na edição (<see cref="Citacoes"/>): o token aponta o id;</item>
/// <item>nas indicações das figuras, o campo de itens também guarda tokens (<see cref="CamadaFiguras.ItensCitados"/>);</item>
/// <item>"item NN" nas linhas de tabela e "Figura N" nos textos ficam literais (o editor não os renumera). Um número que já estava no texto
/// recebido do kit vale pela numeração original (o kit numerou assim); um número que a revisão trouxe vale pela numeração de agora (a que o
/// usuário vê ao digitar).</item>
/// </list>
/// Citações de norma não são do relatório e ficam de fora: o campo <c>base_legal</c> não é lido para figuras, e "Figura N"/"item NN" com
/// NBR, ABNT, Lei, Anexo, Decreto, NT… na mesma frase são ignorados ("ABNT NBR 9050:2020, 6.6.4, Figura 75"; "item 12 do Anexo VI").</summary>
public static partial class ReferenciasCruzadas
{
    public const string SecaoItens = "ANÁLISE";
    public const string SecaoFiguras = "IMAGENS DO PROJETO";
    public const string SecaoConclusao = "CONCLUSÃO";

    /// <summary>Campos do item em que "Figura N" é sempre de norma (não da seção IMAGENS DO PROJETO).</summary>
    static readonly HashSet<string> SemFiguras = new(StringComparer.Ordinal) { "base_legal" };

    // "Figura 2", "figuras 2 e 3", "Fig. 4" (o número é da seção IMAGENS DO PROJETO).
    [GeneratedRegex(@"(?<![\p{L}\p{N}])fig(?:uras?|s?\.)\s*([0-9]{1,3}(?:\s*(?:,|e)\s*[0-9]{1,3})*)(?![\p{L}\p{N}])(?![.,][0-9])",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CitacaoFigura();

    [GeneratedRegex("[0-9]{1,3}", RegexOptions.CultureInvariant)]
    private static partial Regex Numero();

    const string Marcas = @"(?<![\p{L}])(?:NBR|ABNT|ISO|Lei|LC|Anexo|Decreto|Resolu[çc][ãa]o|Portaria|NT|IT|Instru[çc][ãa]o\s+T[ée]cnica|Norma)(?![\p{L}])";

    // Marca de norma na frase: a citação é da norma, não do relatório.
    [GeneratedRegex(Marcas, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex MarcaDeNorma();

    // Marca de norma colada antes de um parêntese, só com a designação no meio ("NBR 9050 (", "ABNT NBR 9050:2020 ("): o parêntese é da norma.
    [GeneratedRegex(Marcas + @"[\s\p{N}.:/\-–]*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NormaColadaAoFim();

    // Parêntese aberto logo depois da citação que começa com a marca de norma ("Figura 75 (NBR 9050)").
    [GeneratedRegex(@"^\s*\(\s*" + Marcas, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ParenteseDeNorma();

    // Fim de frase: ponto/ponto e vírgula seguido de espaço, quebra de linha ou parêntese (o "." de "6.6.4" não conta).
    [GeneratedRegex(@"[.;!?](?=\s)|[\r\n()]", RegexOptions.CultureInvariant)]
    private static partial Regex FimDeFrase();

    const int AlcanceNorma = 60;

    /// <summary>A citação em [<paramref name="indice"/>, +<paramref name="comprimento"/>) está na mesma frase que uma marca de norma (até
    /// <see cref="AlcanceNorma"/> caracteres antes ou depois)? O parêntese aberto logo depois da norma ("conforme NBR 9050 (Figura 75)",
    /// "NBR 9050:2020 (item 6.6.4, Figura 75)") ou logo depois da citação com a norma dentro ("Figura 75 (NBR 9050)") não separa a frase.</summary>
    internal static bool DeNorma(string texto, int indice, int comprimento)
    {
        var inicio = Math.Max(0, indice - AlcanceNorma);
        var antes = texto[inicio..indice];
        var cortes = FimDeFrase().Matches(antes);
        var k = cortes.Count - 1;
        while (k >= 0 && cortes[k].Value == "(" && NormaColadaAoFim().IsMatch(antes[..cortes[k].Index])) k--;
        if (k >= 0) antes = antes[(cortes[k].Index + cortes[k].Length)..];
        var fim = Math.Min(texto.Length, indice + comprimento + AlcanceNorma);
        var depois = texto[(indice + comprimento)..fim];
        if (ParenteseDeNorma().IsMatch(depois)) return true;
        if (FimDeFrase().Match(depois) is { Success: true } c) depois = depois[..c.Index];
        return MarcaDeNorma().IsMatch(antes) || MarcaDeNorma().IsMatch(depois);
    }

    /// <summary>Citações a item ou figura que não estão no relatório: excluídos na revisão ou números que não existem.</summary>
    public static IReadOnlyList<string> Quebradas(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var erros = new List<string>();
        var figuras = p.Figuras ?? CamadaFiguras.Inicial(p);
        var incluidas = figuras.Count(f => f.Incluida);

        // Itens: tokens de item e "Figura N" literal.
        foreach (var it in p.Incluidos)
        {
            var onde = SecaoItens + " · " + ConferenciaRevisao.Rotulo(p, it);
            foreach (var (campo, texto) in ConferenciaRevisao.TextosVisiveisDoItem(p, it))
            {
                var prefixo = onde + " (campo " + campo + "): ";
                foreach (var alvo in Citacoes.Alvos(texto).Distinct(StringComparer.Ordinal))
                    if (ItemExcluido(p, alvo) is { } n) erros.Add(prefixo + "cita o item excluído que era o item " + n);
                if (SemFiguras.Contains(campo)) continue;
                foreach (var m in FigurasQuebradas(figuras, incluidas, texto, OriginalDoCampo(it, campo)))
                    erros.Add(prefixo + m);
            }
        }

        if (TextosRevisados.Conclusao(p) is { } conclusao)
        {
            var original = TextosRevisados.OriginalConclusao(p);
            foreach (var alvo in Citacoes.Alvos(conclusao).Distinct(StringComparer.Ordinal))
                if (ItemExcluido(p, alvo) is { } n) erros.Add(SecaoConclusao + ": cita o item excluído que era o item " + n);
                else if (p.Item(alvo) is null) erros.Add(SecaoConclusao + ": cita um item que não existe no relatório");
            foreach (var numeroCitado in NumerosDeItem(conclusao).Except(NumerosDeItem(original ?? "")))
                if (numeroCitado < 1 || numeroCitado > p.Incluidos.Count)
                    erros.Add(SecaoConclusao + ": cita o item " + numeroCitado.ToString("D2", CultureInfo.InvariantCulture) + ", que não existe no relatório");
            foreach (var m in FigurasQuebradas(figuras, incluidas, conclusao, original))
                erros.Add(SecaoConclusao + ": " + m);
        }

        // Figuras incluídas: as indicações que citam item excluído.
        var numero = 0;
        foreach (var f in figuras.Where(x => x.Incluida))
        {
            numero++;
            var k = 0;
            foreach (var mk in f.Marcacoes)
            {
                k++;
                var caminho = "marcacao/" + mk.Id;
                if (!TextosRevisados.CampoVisivel(p, f.Id, caminho) || !TextosRevisados.CampoVisivel(p, f.Id, caminho + "/itens")) continue;
                var indicacao = CamadaFiguras.Numero(f, mk.Id) ?? k;
                foreach (var alvo in CamadaFiguras.ItensCitados(mk.Itens).Distinct(StringComparer.Ordinal))
                    if (ItemExcluido(p, alvo) is { } n)
                        erros.Add(SecaoFiguras + " · Figura " + numero.ToString(CultureInfo.InvariantCulture) + " (indicação "
                                  + indicacao.ToString(CultureInfo.InvariantCulture) + "): cita o item excluído que era o item " + n);
            }
        }

        // Linhas de tabela: "item NN" literal.
        foreach (var id in TabelasRevisao.Ids(p))
            foreach (var (caminho, cita) in ItensDaLinha(p, id))
            {
                var prefixo = OndeLinha(id) + " (campo " + TabelasRevisao.NomeDoCampo(caminho) + "): ";
                if (cita.Excluido is { } excluido)
                    erros.Add(prefixo + "cita o item excluído que era o item " + excluido.NumeroOriginal.ToString("D2", CultureInfo.InvariantCulture));
                else if (cita.Item is null)
                    erros.Add(prefixo + "cita o item " + cita.Numero.ToString("D2", CultureInfo.InvariantCulture) + ", que não existe no relatório");
            }
        return erros.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>2026-11-30: o campo Referência só aponta onde está a informação ("ARQ 02/03, corte BB. Figura 4"). Quando a revisão exclui
    /// a figura ou o item citado ali, a citação morta sai do campo (e não bloqueia o relatório nem o despacho): devolve um
    /// <see cref="DefinirCampo"/> por item incluído cuja referência muda. Os outros campos (texto técnico) continuam com o analista.</summary>
    public static IReadOnlyList<Comando> LimparReferencias(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var figuras = p.Figuras ?? CamadaFiguras.Inicial(p);
        var comandos = new List<Comando>();
        foreach (var it in p.Incluidos)
        {
            var texto = ConferenciaRevisao.TextosDoItem(it).FirstOrDefault(t => t.Campo == CampoReferencia).Texto;
            if (texto is null) continue;
            var novo = ReferenciaSemExcluidos(p, figuras, texto, OriginalDoCampo(it, CampoReferencia));
            if (novo != texto) comandos.Add(new DefinirCampo(it.Id, CampoReferencia, novo));
        }
        return comandos;
    }

    public const string CampoReferencia = "referencia";

    [GeneratedRegex(@"(?:(?<![\p{L}])(?:item|itens)\s+)?\{\{ref:([^:{}]+):[0-9]+\}\}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex CitacaoDeItem();

    /// <summary>O texto sem as citações a figuras excluídas (número que já estava no original) e a itens excluídos (tokens), com a pontuação
    /// arrumada. "Figuras 3 e 5" com a 3 excluída vira "Figura 5".</summary>
    internal static string ReferenciaSemExcluidos(Projeto p, IReadOnlyList<FiguraRevisao> figuras, string texto, string? original)
    {
        var doOriginal = original is null ? new HashSet<int>() : NumerosDeFigura(original).ToHashSet();
        bool Morta(int n) => doOriginal.Contains(n) && figuras.FirstOrDefault(f => f.Origem == n - 1) is { Incluida: false };
        var mudou = false;
        var saida = CitacaoFigura().Replace(texto, m =>
        {
            if (DeNorma(texto, m.Index, m.Length)) return m.Value;
            var numeros = Numero().Matches(m.Groups[1].Value).Select(x => int.Parse(x.Value, CultureInfo.InvariantCulture)).ToList();
            var vivos = numeros.Where(n => !Morta(n)).ToList();
            if (vivos.Count == numeros.Count) return m.Value;
            mudou = true;
            if (vivos.Count == 0) return "";
            var palavra = char.IsUpper(m.Value[0]) ? "Figura" : "figura";
            if (vivos.Count == 1) return palavra + " " + vivos[0].ToString(CultureInfo.InvariantCulture);
            return palavra + "s " + string.Join(", ", vivos.Take(vivos.Count - 1).Select(n => n.ToString(CultureInfo.InvariantCulture)))
                   + " e " + vivos[^1].ToString(CultureInfo.InvariantCulture);
        });
        saida = CitacaoDeItem().Replace(saida, m =>
        {
            if (ItemExcluido(p, m.Groups[1].Value) is null) return m.Value;
            mudou = true;
            return "";
        });
        return mudou ? Arrumar(saida) : texto;
    }

    /// <summary>A pontuação que sobra depois de tirar uma citação: espaços duplos, separadores seguidos, parênteses vazios e sobras nas pontas.</summary>
    internal static string Arrumar(string s)
    {
        s = Regex.Replace(s, @"\(\s*[,;.]?\s*\)", "");
        s = Regex.Replace(s, @"[ \t]{2,}", " ");
        s = Regex.Replace(s, @"\s+([,;.])", "$1");
        s = Regex.Replace(s, @"([,;])(?:\s*[,;])+", "$1");
        s = Regex.Replace(s, @"[,;]\s*\.", ".");
        s = Regex.Replace(s, @"\.(?:\s*\.)+", ".");
        s = Regex.Replace(s, @"^[\s,;.]+", "");
        s = Regex.Replace(s, @"[\s,;]+$", "");
        return s.Trim() is "." ? "" : s.Trim();
    }

    /// <summary>Linha de tabela e item que ela cita com situações opostas (ATENDE × NÃO ATENDE), quando a revisão tocou o par: a situação da
    /// linha ou a do item foi revisada, ou a citação "item NN" foi trazida pela revisão. Uma contradição que já veio do kit não bloqueia
    /// por causa de uma edição que não mexe nela (outro texto da linha, por exemplo).</summary>
    public static IReadOnlyList<string> Contraditorias(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var erros = new List<string>();
        foreach (var id in TabelasRevisao.Ids(p))
        {
            var daLinha = TabelasRevisao.SituacaoDeItem(TabelasRevisao.SituacaoEfetiva(p, id));
            if (daLinha is null) continue;
            var situacaoLinhaRevisada = p.Linhas.TryGetValue(id, out var r) && r.Situacao is not null;
            var citados = ItensDaLinha(p, id).Select(x => x.Cita).Where(c => c.Item is not null).ToList();
            foreach (var it in citados.Select(c => c.Item!).Distinct())
            {
                var doItem = it.Situacao.Revisada ?? ConferenciaRevisao.SituacaoOriginal(it);
                if (!Opostas(daLinha, doItem)) continue;
                var tocou = situacaoLinhaRevisada || it.Situacao.Revisada is not null || citados.Any(c => c.Item == it && c.Nova);
                if (!tocou) continue;
                erros.Add(OndeLinha(id) + " está " + ConferenciaRevisao.TextoSituacao(daLinha) + " e cita " + SecaoItens + " · "
                          + ConferenciaRevisao.Rotulo(p, it) + ", que está " + ConferenciaRevisao.TextoSituacao(doItem) + ": as situações se contradizem");
            }
        }
        return erros.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Avisos (não bloqueiam): "Figura N" literal que veio do kit e que, depois de exclusões ou inclusões de figura, aponta para
    /// outro número no relatório (o editor não renumera o literal). Como o aviso de "item NN" literal (<see cref="ConferenciaRevisao.Avisos"/>).</summary>
    public static IReadOnlyList<string> FigurasRenumeradas(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var avisos = new List<string>();
        if (p.Figuras is not { } figuras) return avisos;   // sem camada de figuras, nada mudou de número
        var atual = new Dictionary<int, int>();             // número original → número de agora (só as incluídas)
        var n = 0;
        foreach (var f in figuras)
        {
            if (!f.Incluida) continue;
            n++;
            if (f.Origem is { } o) atual[o + 1] = n;
        }

        IEnumerable<string> Mudadas(string texto, string? original)
        {
            if (original is null) yield break;
            var doOriginal = NumerosDeFigura(original).ToHashSet();
            foreach (var k in NumerosDeFigura(texto).Distinct())
                if (doOriginal.Contains(k) && atual.TryGetValue(k, out var agora) && agora != k)
                    yield return "cita \"Figura " + k.ToString(CultureInfo.InvariantCulture) + "\", que agora é a Figura "
                                 + agora.ToString(CultureInfo.InvariantCulture) + ": confira o número";
        }

        foreach (var it in p.Incluidos)
            foreach (var (campo, texto) in ConferenciaRevisao.TextosVisiveisDoItem(p, it))
            {
                if (SemFiguras.Contains(campo)) continue;
                foreach (var m in Mudadas(texto, OriginalDoCampo(it, campo)))
                    avisos.Add(SecaoItens + " · " + ConferenciaRevisao.Rotulo(p, it) + " (campo " + campo + ") " + m);
            }
        if (TextosRevisados.Conclusao(p) is { } conclusao)
            foreach (var m in Mudadas(conclusao, TextosRevisados.OriginalConclusao(p))) avisos.Add(SecaoConclusao + " " + m);
        return avisos.Distinct(StringComparer.Ordinal).ToList();
    }

    static bool Opostas(string? a, string? b) =>
        (a, b) is ("ATENDE", "NAO_ATENDE") or ("NAO_ATENDE", "ATENDE");

    /// <summary>O número original (dois dígitos) do item citado, se ele foi excluído; null se está incluído ou não existe.</summary>
    static string? ItemExcluido(Projeto p, string id) =>
        p.Item(id) is { Incluido: false } alvo ? alvo.NumeroOriginal.ToString("D2", CultureInfo.InvariantCulture) : null;

    static string? OriginalDoCampo(ItemRevisao it, string campo) =>
        it.Campos.TryGetValue(campo, out var c) && c.Original is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static string OndeLinha(string id)
    {
        TabelasRevisao.TentarLer(id, out var bloco, out _);
        var secao = bloco switch
        {
            TabelasRevisao.Indices => "ÍNDICES URBANÍSTICOS · ",
            TabelasRevisao.Ambientes => "ILUMINAÇÃO E VENTILAÇÃO · ",
            _ => "",
        };
        return secao + TabelasRevisao.Rotulo(id);
    }

    /// <summary>Os números de "Figura N" do texto que não são de norma.</summary>
    static IEnumerable<int> NumerosDeFigura(string texto)
    {
        foreach (Match m in CitacaoFigura().Matches(texto))
        {
            if (DeNorma(texto, m.Index, m.Length)) continue;
            foreach (Match n in Numero().Matches(m.Groups[1].Value))
                yield return int.Parse(n.Value, CultureInfo.InvariantCulture);
        }
    }

    /// <summary>"Figura N" do texto que não está no relatório. Número que já estava no texto original: a figura de origem N, quebrada se a
    /// revisão a excluiu. Número novo: a N-ésima figura incluída de agora, quebrada se não existe.</summary>
    static IEnumerable<string> FigurasQuebradas(IReadOnlyList<FiguraRevisao> figuras, int incluidas, string texto, string? original)
    {
        var doOriginal = original is null ? new HashSet<int>() : NumerosDeFigura(original).ToHashSet();
        foreach (var n in NumerosDeFigura(texto).Distinct())
        {
            if (doOriginal.Contains(n))
            {
                if (figuras.FirstOrDefault(f => f.Origem == n - 1) is { Incluida: false })
                    yield return "cita a figura excluída que era a Figura " + n.ToString(CultureInfo.InvariantCulture);
            }
            else if (n < 1 || n > incluidas)
                yield return "cita a Figura " + n.ToString(CultureInfo.InvariantCulture) + ", que não existe no relatório";
        }
    }

    /// <summary>Um "item NN" literal de linha de tabela resolvido: <see cref="Item"/> incluído citado, ou <see cref="Excluido"/>, ou os dois
    /// null (o número não existe). <see cref="Nova"/>: a citação não estava no texto recebido (a revisão a trouxe).</summary>
    readonly record struct ItemCitado(int Numero, ItemRevisao? Item, ItemRevisao? Excluido, bool Nova);

    /// <summary>Os "item NN" literais dos textos da linha (o texto efetivo de cada caminho), resolvidos pela regra da classe.</summary>
    static IEnumerable<(string Caminho, ItemCitado Cita)> ItensDaLinha(Projeto p, string id)
    {
        if (!TextosRevisados.CampoVisivel(p, id, "")) yield break;
        if (TabelasRevisao.Original(p, id) is not { } original) yield break;
        var textoNoLugarDoQuadro = id == EdificacoesDoRelatorio.Linha && !string.IsNullOrWhiteSpace(TabelasRevisao.TextoEfetivo(p, id, "texto"));
        if (id == EdificacoesDoRelatorio.Linha && !TextosRevisados.CampoVisivel(p, MapaDoRelatorio.Linha, "")) yield break;
        // A maioria das linhas não cita itens. Só ordene a lista se houver citação nova.
        IReadOnlyList<ItemRevisao>? incluidos = null;
        foreach (var caminho in TabelasRevisao.Caminhos(original))
        {
            if (textoNoLugarDoQuadro && caminho != "texto") continue;
            var texto = TabelasRevisao.TextoEfetivo(p, id, caminho);
            if (string.IsNullOrEmpty(texto)) continue;
            var numeros = NumerosDeItem(texto);
            if (numeros.Count == 0 || !CampoDaLinhaVisivel(p, id, caminho)) continue;
            var doOriginal = TabelasRevisao.TextoOriginal(p, id, caminho) is { } o ? NumerosDeItem(o) : new HashSet<int>();
            foreach (var n in numeros)
            {
                ItemCitado cita;
                if (doOriginal.Contains(n))
                {
                    // O kit só pode citar itens recebidos. Se o número se repetir, vale o primeiro.
                    var alvo = p.Itens.FirstOrDefault(i => !i.Criado && i.NumeroOriginal == n);
                    if (alvo is null) continue;   // o kit citou um número que não tem: não é da edição
                    cita = alvo.Incluido ? new ItemCitado(n, alvo, null, false) : new ItemCitado(n, null, alvo, false);
                }
                else
                {
                    incluidos ??= p.Incluidos;
                    cita = n >= 1 && n <= incluidos.Count ? new ItemCitado(n, incluidos[n - 1], null, true) : new ItemCitado(n, null, null, true);
                }
                yield return (caminho, cita);
            }
        }
    }

    // Ocultar uma esquadria (vaos/0) também oculta as citações de seus campos (vaos/0/tipo etc.).
    static bool CampoDaLinhaVisivel(Projeto p, string id, string caminho)
    {
        while (TextosRevisados.CampoVisivel(p, id, caminho))
        {
            var barra = caminho.LastIndexOf('/');
            if (barra < 0) return true;
            caminho = caminho[..barra];
        }
        return false;
    }

    /// <summary>Os números das citações "item NN" que a regra comum reconhece (<see cref="Citacoes.Ocorrencias"/>), menos as de norma.</summary>
    static HashSet<int> NumerosDeItem(string texto) =>
        Citacoes.Ocorrencias(texto).Where(o => !DeNorma(texto, o.Indice, o.Comprimento)).Select(o => o.Numero).ToHashSet();
}
