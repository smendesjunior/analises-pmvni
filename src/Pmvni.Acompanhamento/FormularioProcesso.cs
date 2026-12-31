using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.Acompanhamento;

/// <summary>As seções do formulário "Editar processo" (2026-12-06).</summary>
public enum SecaoFormulario { Identificacao, Andamento, Observacao, Outras }

/// <summary>Um item do menu de uma coluna de lista: <see cref="Valor"/> é o que vai para a planilha (vazio = apagar a célula) e
/// <see cref="Rotulo"/> o que o menu mostra. <see cref="ForaDaLista"/>: o valor está na planilha, mas não na validação de dados.</summary>
public sealed record ItemMenu(string Valor, string Rotulo, bool ForaDaLista = false)
{
    public bool Vazio => Valor.Length == 0;
}

/// <summary>O que foi digitado num campo de data: <see cref="Valida"/> false = texto que não é data; <see cref="Data"/> null = campo vazio.</summary>
public readonly record struct DataDigitada(bool Valida, DateTime? Data);

/// <summary>A lógica do formulário "Editar processo" (sem interface, para os testes): campos por seção, menus das listas, datas digitadas,
/// o valor de cada campo e o que mudou em relação à planilha.</summary>
public static partial class FormularioProcesso
{
    public const string RotuloEmBranco = "(em branco)";
    const string SufixoForaDaLista = " (fora da lista)";
    static readonly CultureInfo Pt = new("pt-BR");

    // A ordem dos campos dentro de cada seção.
    static readonly ChaveColuna[] Ordem =
    [
        ChaveColuna.Processo, ChaveColuna.Numero, ChaveColuna.Requerente, ChaveColuna.Inscricao, ChaveColuna.Local, ChaveColuna.Profissional,
        ChaveColuna.Status, ChaveColuna.Prioridade, ChaveColuna.Aprovacao, ChaveColuna.DataInicial, ChaveColuna.Recebido, ChaveColuna.Atualizacao,
        ChaveColuna.Observacao,
    ];

    public static SecaoFormulario Secao(ChaveColuna k) => k switch
    {
        ChaveColuna.Processo or ChaveColuna.Numero or ChaveColuna.Requerente or ChaveColuna.Inscricao or ChaveColuna.Local or ChaveColuna.Profissional => SecaoFormulario.Identificacao,
        ChaveColuna.Status or ChaveColuna.Prioridade or ChaveColuna.Aprovacao or ChaveColuna.DataInicial or ChaveColuna.Recebido or ChaveColuna.Atualizacao => SecaoFormulario.Andamento,
        ChaveColuna.Observacao => SecaoFormulario.Observacao,
        _ => SecaoFormulario.Outras,
    };

    public static string Titulo(SecaoFormulario s) => s switch
    {
        SecaoFormulario.Identificacao => "Identificação",
        SecaoFormulario.Andamento => "Andamento",
        SecaoFormulario.Observacao => "Observação",
        _ => "Outras colunas",
    };

    /// <summary>O rótulo do campo: o nome do papel (com acento) para as colunas conhecidas, o título da planilha para as outras.</summary>
    public static string Rotulo(Coluna c) => c.Chave switch
    {
        ChaveColuna.Numero => "Nº",
        ChaveColuna.DataInicial => "Data inicial",
        ChaveColuna.Recebido => "Recebido",
        ChaveColuna.Prioridade => "Prioridade",
        ChaveColuna.Processo => "Processo",
        ChaveColuna.Requerente => "Requerente",
        ChaveColuna.Local => "Local",
        ChaveColuna.Atualizacao => "Atualização",
        ChaveColuna.Status => "Status",
        ChaveColuna.Aprovacao => "Aprovação",
        ChaveColuna.Profissional => "Profissional",
        ChaveColuna.Observacao => "Observação",
        ChaveColuna.Inscricao => "Inscrição imobiliária",
        _ => c.Titulo,
    };

    /// <summary>Os campos editáveis da seção, na ordem do formulário (as colunas calculadas ficam de fora; "Outras" na ordem da planilha,
    /// sem a coluna de título automático do Excel, como "Coluna1", que está vazia em todas as linhas).</summary>
    public static IReadOnlyList<Coluna> Campos(PlanilhaLida p, SecaoFormulario s, LinhaProcesso? linha = null)
    {
        var editaveis = p.Colunas.Where(c => Secao(c.Chave) == s).Select(c => p.CampoEditavel(c, linha)).OfType<Coluna>();
        if (s == SecaoFormulario.Outras) return editaveis.Where(c => !ColunaAutomaticaVazia(p, c)).ToList();
        if (s == SecaoFormulario.Identificacao && !p.Protegida && ColunaDeInscricaoNova(p) is { } nova) editaveis = editaveis.Append(nova);
        return editaveis.OrderBy(c => Array.IndexOf(Ordem, c.Chave)).ThenBy(c => c.Indice).ToList();
    }

    /// <summary>O título da coluna que o app cria quando a planilha ainda não tem a inscrição imobiliária.</summary>
    public const string TituloInscricao = "INSCRIÇÃO IMOBILIÁRIA";

    /// <summary>A coluna da inscrição que ainda não existe na planilha (null se já existe): o formulário mostra o campo e, quando um valor é
    /// gravado nele, a coluna é criada à direita da última (<see cref="GravadorPlanilha.Gravar"/> com <c>novaColuna</c>).</summary>
    public static Coluna? ColunaDeInscricaoNova(PlanilhaLida p) => p.Coluna(ChaveColuna.Inscricao) is not null ? null : new Coluna
    {
        Indice = GravadorPlanilha.IndiceDaNovaColuna(p), Titulo = TituloInscricao, Chave = ChaveColuna.Inscricao, Tipo = TipoColuna.Texto,
    };

    /// <summary>Se a gravação precisa criar a coluna da inscrição: o título dela quando há um valor para a coluna que ainda não existe.</summary>
    public static string? NovaColunaPara(PlanilhaLida p, IReadOnlyDictionary<int, ValorNovo> valores) =>
        ColunaDeInscricaoNova(p) is { } c && valores.TryGetValue(c.Indice, out var v) && !v.EhVazio ? c.Titulo : null;

    /// <summary>Coluna "Coluna1"/"Column1" (o título que o Excel põe numa tabela sem cabeçalho) sem nenhum valor.</summary>
    public static bool ColunaAutomaticaVazia(PlanilhaLida p, Coluna c) =>
        c.Chave == ChaveColuna.Outra && TituloAutomatico().IsMatch(c.Titulo.Trim()) && p.Linhas.All(l => l.Celula(c.Indice).EhVazia);

    [GeneratedRegex(@"^(coluna|column)\s*\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TituloAutomatico();

    // ---------- marcadores ----------

    static readonly string[] Marcas = ["x", "✓", "✔", "sim", "s", "ok", "•"];

    /// <summary>Coluna de marcar (flag): uma coluna sem papel conhecido, de texto, em que todo valor preenchido é uma marca como "x", "✓" ou
    /// "sim". Aparece como caixa de seleção, e não como caixa de texto.</summary>
    public static bool EhMarcador(PlanilhaLida p, Coluna c)
    {
        if (c.Chave != ChaveColuna.Outra || c.Tipo != TipoColuna.Texto) return false;
        var valores = p.Linhas.Select(l => Planilha.Normal(l.Celula(c.Indice).Texto)).Where(t => t.Length > 0).ToList();
        return valores.Count > 0 && valores.All(v => Marcas.Contains(v));
    }

    /// <summary>Preserva a marca da célula. Uma célula vazia recebe a marca mais comum da coluna ou "x".</summary>
    public static string MarcaDe(PlanilhaLida p, Coluna c, string? atual = null) =>
        !string.IsNullOrWhiteSpace(atual) ? atual :
        p.Linhas.Select(l => l.Celula(c.Indice).Texto.Trim()).Where(t => t.Length > 0).CountBy(t => t).OrderByDescending(x => x.Value).Select(x => x.Key).FirstOrDefault() ?? "x";

    public static bool Marcado(string? texto) => Planilha.Normal(texto).Length > 0;

    /// <summary>Marcado grava a marca da coluna; desmarcado apaga a célula.</summary>
    public static ValorNovo ValorDoMarcador(bool marcado, string marca) => marcado ? new ValorNovo(Texto: marca) : ValorNovo.Vazio;

    // ---------- menus ----------

    /// <summary>O menu de uma coluna de lista: "(em branco)" primeiro (apaga a célula), as opções da validação na ordem da planilha e, se o
    /// valor atual não estiver nelas, ele no fim, marcado "(fora da lista)", para não sumir nem ser trocado sem querer.</summary>
    public static IReadOnlyList<ItemMenu> Menu(IReadOnlyList<string> opcoes, string? atual)
    {
        var menu = new List<ItemMenu> { new("", RotuloEmBranco) };
        foreach (var o in opcoes)
            if (o.Trim().Length > 0 && !menu.Any(m => Planilha.Normal(m.Valor) == Planilha.Normal(o))) menu.Add(new ItemMenu(o, o));
        var a = (atual ?? "").Trim();
        if (a.Length > 0 && !menu.Any(m => Planilha.Normal(m.Valor) == Planilha.Normal(a))) menu.Add(new ItemMenu(a, a + SufixoForaDaLista, true));
        return menu;
    }

    /// <summary>A posição do valor no menu (sem acento e sem caixa: "Média" acha "MÉDIA"); vazio = "(em branco)"; não achado = −1.</summary>
    public static int IndiceNoMenu(IReadOnlyList<ItemMenu> menu, string? valor)
    {
        var n = Planilha.Normal(valor);
        for (var i = 0; i < menu.Count; i++)
            if (Planilha.Normal(menu[i].Valor) == n) return i;
        return -1;
    }

    /// <summary>O valor que o item escolhido grava: o texto da opção como está na lista (não em maiúsculas forçadas).</summary>
    public static ValorNovo ValorDoMenu(ItemMenu? item) => item is null || item.Vazio ? ValorNovo.Vazio : new ValorNovo(Texto: item.Valor);

    /// <summary>A opção inicial de um processo novo: Status "Aguardando análise" (senão a primeira) e Prioridade a primeira da lista.</summary>
    public static string ValorInicialNovo(Coluna c) => c.Chave switch
    {
        ChaveColuna.Status => c.Opcoes.FirstOrDefault(o => Planilha.Normal(o) == "aguardando analise") ?? c.Opcoes.FirstOrDefault() ?? "",
        ChaveColuna.Prioridade => c.Opcoes.FirstOrDefault() ?? "",
        _ => "",
    };

    // ---------- datas ----------

    static readonly string[] FormatosData = ["d/M/yyyy", "d/M/yy", "yyyy/M/d"];

    /// <summary>Lê a data digitada: "05/11/2026", "5/11/26", "5-11-2026", "5.11.2026", "05112026", "051126", "5/11" (ano atual) e "hoje".
    /// Vazio é válido (apaga a data); texto que não é data, ou ano fora de 1900–2099, não é.</summary>
    public static DataDigitada LerData(string? texto, DateTime hoje)
    {
        var t = (texto ?? "").Trim();
        if (t.Length == 0) return new(true, null);
        if (Planilha.Normal(t) == "hoje") return new(true, hoje.Date);
        t = Regex.Replace(t, @"\s*[./\-\s]\s*", "/");
        if (t.All(char.IsAsciiDigit) && t.Length is 6 or 8) t = $"{t[..2]}/{t[2..4]}/{t[4..]}";
        else if (Regex.IsMatch(t, @"^\d{1,2}/\d{1,2}$")) t += "/" + hoje.Year.ToString(CultureInfo.InvariantCulture);
        if (!DateTime.TryParseExact(t, FormatosData, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return new(false, null);
        if (d.Year < 1900 || d.Year > 2099) return new(false, null);
        return new(true, d.Date);
    }

    public static string TextoData(DateTime? d) => d?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "";

    /// <summary>O valor gravado de uma data: a hora da original (a data inicial tem hora, como 15:02) fica se o dia não mudou.</summary>
    public static ValorNovo ValorDaData(DateTime? original, DateTime? nova)
    {
        if (nova is not { } d) return ValorNovo.Vazio;
        if (original is { } o && o.Date == d.Date) return new ValorNovo(Data: o);
        return new ValorNovo(Data: d.Date);
    }

    // ---------- textos e números ----------

    /// <summary>Colunas que o formulário grava em maiúsculas (como a planilha usa).</summary>
    public static bool EmMaiusculas(Coluna c) => c.Chave is ChaveColuna.Requerente or ChaveColuna.Local or ChaveColuna.Profissional or ChaveColuna.Observacao;

    /// <summary>Somente opções de lista são equivalentes sem acentos e com espaços normalizados.
    /// No texto livre as correções de grafia e as quebras de linha precisam ser gravadas.</summary>
    public static bool ComparaSemCaixa(Coluna c) => c.Tipo == TipoColuna.Lista;

    /// <summary>O texto de um campo: quebras de linha do Windows ("\r\n", "\r") viram "\n" (como o Excel grava), sem espaços nas pontas.</summary>
    public static string LimparTexto(string? t, bool maiusculas = false)
    {
        var s = (t ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        return maiusculas ? s.ToUpper(Pt) : s;
    }

    /// <summary>O texto como o campo mostra: "\n" vira "\r", a quebra que a caixa de texto do WinUI usa.</summary>
    public static string TextoParaCaixa(string? t) => (t ?? "").Replace("\r\n", "\n").Replace('\n', '\r');

    public static ValorNovo ValorDeTexto(string? t, bool maiusculas)
    {
        var s = LimparTexto(t, maiusculas);
        return s.Length == 0 ? ValorNovo.Vazio : new ValorNovo(Texto: s);
    }

    /// <summary>Número ("12", "12,5" ou "12.5") vira número; outro texto fica texto (a planilha pode ter "18-A").</summary>
    public static ValorNovo ValorDeNumero(string? t)
    {
        var s = (t ?? "").Trim();
        if (s.Length == 0) return ValorNovo.Vazio;
        return double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)
            ? new ValorNovo(Numero: v) : new ValorNovo(Texto: s);
    }

    /// <summary>Converte apenas o texto editado. Preserva, por exemplo, um Nº guardado como texto com zeros à esquerda.</summary>
    public static ValorNovo ValorDaCaixa(Coluna c, ValorNovo antes, string inicial, string texto)
    {
        if (texto == inicial) return antes;
        if (c.Chave == ChaveColuna.Inscricao) return ValorDeTexto(DadosDoProcesso.InscricaoParaPlanilha(texto), false);
        if (c.Tipo == TipoColuna.Numero && c.Chave != ChaveColuna.Processo) return ValorDeNumero(texto);
        return ValorDeTexto(texto, EmMaiusculas(c));
    }

    /// <summary>O identificador pode vir de uma lista, de uma caixa ou de uma célula numérica.</summary>
    public static string NumeroDoProcesso(ValorNovo valor) =>
        Planilha.ProcessoNormal(valor.Texto ?? valor.Numero?.ToString(CultureInfo.InvariantCulture) ?? "");

    /// <summary>O valor de uma célula como o formulário o lê (para comparar com o que sai do campo).</summary>
    public static ValorNovo ValorAtual(PlanilhaLida p, LinhaProcesso? l, Coluna c)
    {
        if (l is null) return ValorNovo.Vazio;
        var cel = l.Celula(c.Indice);
        if (c.Tipo == TipoColuna.Data && Planilha.ComoData(cel) is { } d) return new ValorNovo(Data: d);
        if (c.Tipo == TipoColuna.Numero && cel.Numero is { } n) return new ValorNovo(Numero: n);
        var texto = p.TextoDe(l, c);
        return texto.Length == 0 ? ValorNovo.Vazio : new ValorNovo(Texto: texto);
    }

    public static bool NumeroEmUso(PlanilhaLida p, LinhaProcesso? l, string numero)
    {
        var chave = Planilha.ChaveProcesso(numero);
        return !string.Equals(l?.ChaveProcesso, chave, StringComparison.OrdinalIgnoreCase) &&
            p.Linhas.Any(x => string.Equals(x.ChaveProcesso, chave, StringComparison.OrdinalIgnoreCase));
    }

    public static IReadOnlyList<Alteracao> AlteracoesParaGravar(LinhaProcesso? l,
        IReadOnlyDictionary<int, ValorNovo> mudancas, IReadOnlyCollection<int> automaticas)
    {
        if (l is null || automaticas.Count == 0) return [new Alteracao(l?.Linha, l?.Processo, mudancas)];
        // Mesmo lote e mesma linha. Só as sugestões devem ceder a valores digitados no Excel durante a espera.
        return mudancas.GroupBy(kv => automaticas.Contains(kv.Key))
            .Select(g => new Alteracao(l.Linha, l.Processo, g.ToDictionary(), SomenteSeVazias: g.Key))
            .ToList();
    }

    // ---------- o que mudou ----------

    /// <summary>Iguais? Com <paramref name="semCaixa"/>, textos que só diferem na caixa, no acento ou no tipo de quebra de linha também.</summary>
    public static bool MesmoValor(ValorNovo a, ValorNovo b, bool semCaixa)
    {
        if (a.EhVazio && b.EhVazio) return true;
        if (a.Data is not null || b.Data is not null) return a.Data == b.Data;
        if (a.Numero is not null || b.Numero is not null) return a.Numero == b.Numero;
        var ta = LimparTexto(a.Texto);
        var tb = LimparTexto(b.Texto);
        return semCaixa ? Planilha.Normal(ta) == Planilha.Normal(tb) : string.Equals(ta, tb, StringComparison.Ordinal);
    }

    /// <summary>As células a gravar: no processo novo, todo campo preenchido; na edição, só os que mudaram. Com <paramref name="atualizacaoHoje"/>,
    /// havendo alguma mudança, a Atualização passa a ser <paramref name="hoje"/> (se ela própria não foi mudada no formulário).</summary>
    public static Dictionary<int, ValorNovo> Mudancas(IEnumerable<(Coluna Coluna, ValorNovo Antes, ValorNovo Agora)> campos, bool novo,
        Coluna? atualizacao = null, bool atualizacaoHoje = false, DateTime? hoje = null)
    {
        var r = new Dictionary<int, ValorNovo>();
        foreach (var (c, antes, agora) in campos)
            if (novo ? !agora.EhVazio : !MesmoValor(agora, antes, ComparaSemCaixa(c))) r[c.Indice] = agora;
        if (!novo && atualizacaoHoje && r.Count > 0 && atualizacao is not null && !r.ContainsKey(atualizacao.Indice))
            r[atualizacao.Indice] = new ValorNovo(Data: (hoje ?? DateTime.Today).Date);
        return r;
    }
}
