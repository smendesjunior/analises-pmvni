using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.Acompanhamento;

/// <summary>O papel de uma coluna da planilha, reconhecido pelo título do cabeçalho (sem acento, sem caixa). Coluna desconhecida: <see cref="Outra"/>
/// (aparece e é editada como texto, com o título da planilha).</summary>
public enum ChaveColuna { Outra, Numero, DataInicial, Recebido, Prioridade, Processo, Requerente, Local, Atualizacao, Status, Aprovacao, Profissional, DiasSemAtualizacao, Observacao, Inscricao }

/// <summary>Como a coluna é lida e editada: pela validação de dados (lista, data), pelo formato das células e pelas fórmulas.</summary>
public enum TipoColuna { Texto, Data, Numero, Lista, Calculada }

internal sealed record Validacao(int Inicio, int Fim, bool Data, IReadOnlyList<string> Opcoes, bool Expansivel);

/// <summary>Uma cor da formatação condicional: fundo e texto em "#RRGGBB" (null = a regra não muda aquele lado).</summary>
public sealed record Cor(string? Fundo, string? Texto);

/// <summary>A coluna calculada da planilha tem prioridade. Antes da primeira
/// leitura, o Correio usa as faixas da planilha padrão sem abrir o arquivo.</summary>
public static class CoresDeEspera
{
    static readonly Cor recente = new("#C6EFCE", "#375623");
    static readonly Cor atencao = new("#FFEB9C", "#7F6000");
    static readonly Cor atrasada = new("#F4CCCC", "#9C0006");

    public static Cor? Para(int dias, Coluna? configurada = null) =>
        configurada is { Chave: ChaveColuna.DiasSemAtualizacao, Regras.Count: > 0 }
            ? configurada.CorDe(dias.ToString(CultureInfo.InvariantCulture), dias)
            : dias switch { <= 0 => null, <= 10 => recente, <= 20 => atencao, _ => atrasada };
}

public enum TipoRegra { Igual, Contem, Entre, MaiorOuIgual, MenorOuIgual, Maior, Menor }

/// <summary>Uma regra de formatação condicional portada da planilha (igual a um texto, contém um texto, faixa numérica). <see cref="Prioridade"/>
/// menor vale primeiro, como no Excel.</summary>
public sealed record RegraCor(TipoRegra Tipo, string Valor, double A, double B, Cor Cor, int Prioridade)
{
    public bool Vale(string texto, double? numero) => Tipo switch
    {
        TipoRegra.Igual => string.Equals(Planilha.Normal(texto), Planilha.Normal(Valor), StringComparison.Ordinal),
        TipoRegra.Contem => Valor.Length > 0 && Planilha.Normal(texto).Contains(Planilha.Normal(Valor), StringComparison.Ordinal),
        TipoRegra.Entre => numero is { } n && n >= Math.Min(A, B) && n <= Math.Max(A, B),
        TipoRegra.MaiorOuIgual => numero >= A,
        TipoRegra.MenorOuIgual => numero <= A,
        TipoRegra.Maior => numero > A,
        TipoRegra.Menor => numero < A,
        _ => false,
    };
}

/// <summary>Uma coluna da planilha: posição (0 = A), letra, título do cabeçalho, papel, tipo, opções da lista e regras de cor.</summary>
public sealed class Coluna
{
    public required int Indice { get; init; }
    public string Letra => Planilha.Letra(Indice);
    public required string Titulo { get; init; }
    public required ChaveColuna Chave { get; init; }
    public required TipoColuna Tipo { get; init; }
    public IReadOnlyList<string> Opcoes { get; init; } = [];
    public IReadOnlyList<RegraCor> Regras { get; init; } = [];
    internal TipoColuna? TipoSemValidacao { get; init; }
    internal IReadOnlyList<Validacao> Validacoes { get; init; } = [];

    internal Validacao? ValidacaoEm(int linha, int estenderDe = 0) =>
        Validacoes.FirstOrDefault(v => linha >= v.Inicio && linha <= v.Fim)
        ?? (estenderDe > 0 && linha > estenderDe ? Validacoes.FirstOrDefault(v => v.Expansivel && v.Fim == estenderDe) : null);

    /// <summary>A cor da formatação condicional para o valor (a primeira regra que vale, pela prioridade); null = sem cor.</summary>
    public Cor? CorDe(string texto, double? numero) => Regras.FirstOrDefault(r => r.Vale(texto, numero))?.Cor;

    public override string ToString() => $"{Letra} {Titulo} ({Chave}, {Tipo})";
}

/// <summary>Uma célula: o texto como aparece, o número (datas são números seriais do Excel) e a fórmula, se houver.</summary>
public sealed record Celula(string Texto, double? Numero, string? Formula)
{
    public static readonly Celula Vazia = new("", null, null);
    // O número permanece como está no arquivo, inclusive para as regras de cor.
    internal int DeslocamentoData { get; init; }
    internal bool Horario { get; init; }
    public bool EhVazia => Texto.Length == 0 && Numero is null && Formula is null;
}

/// <summary>Uma linha de processo da planilha (<see cref="Linha"/> é o número da linha no Excel).</summary>
public sealed class LinhaProcesso
{
    public required int Linha { get; init; }
    public required IReadOnlyDictionary<int, Celula> Celulas { get; init; }
    internal PlanilhaLida? Dono { get; set; }

    public Celula Celula(int coluna) => Celulas.TryGetValue(coluna, out var c) ? c : global::Pmvni.Acompanhamento.Celula.Vazia;
    Coluna? ColunaDe(ChaveColuna k) => Dono?.Coluna(k);

    /// <summary>O texto da coluna (datas em dd/MM/yyyy; dias calculados pelo app).</summary>
    public string Texto(ChaveColuna k) => ColunaDe(k) is { } c ? Dono!.TextoDe(this, c) : "";
    public DateTime? Data(ChaveColuna k) => ColunaDe(k) is { } c ? Planilha.ComoData(Celula(c.Indice)) : null;

    public string Processo => Texto(ChaveColuna.Processo);
    public string Status => Texto(ChaveColuna.Status);
    public string Aprovacao => Texto(ChaveColuna.Aprovacao);
    public DateTime? Atualizacao => Data(ChaveColuna.Atualizacao);

    // Só o padrão do modelo e a subtração simples são calculáveis aqui. Uma condição sobre o
    // status, outra coluna ou outra linha pode mudar completamente o resultado de TODAY().
    static readonly Regex diasDoModelo = new("""
        ^\s*=?\s*(?:IF\s*\(\s*(?<teste>\$?[A-Z]{1,3}\$?[0-9]+)\s*=\s*""\s*,\s*""\s*,\s*)?
        TODAY\s*\(\s*\)\s*-\s*(?<inteiro>INT\s*\(\s*)?(?<data>\$?[A-Z]{1,3}\$?[0-9]+)\s*(?(inteiro)\)\s*)(?(teste)\)\s*)\z
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    bool? calcularDias;
    bool descartarHora;
    bool CalculaDias(string formula)
    {
        if (calcularDias is { } calculavel) return calculavel;
        var m = diasDoModelo.Match(formula);
        var referencia = ColunaDe(ChaveColuna.Atualizacao)?.Letra + Linha.ToString(CultureInfo.InvariantCulture);
        bool Atual(string grupo) => string.Equals(m.Groups[grupo].Value.Replace("$", ""), referencia, StringComparison.OrdinalIgnoreCase);
        var resultado = m.Success && Atual("data") && (!m.Groups["teste"].Success || Atual("teste"));
        descartarHora = m.Groups["inteiro"].Success;
        calcularDias = resultado;
        return resultado;
    }

    public bool DiasCalculadosNoExcel => ColunaDe(ChaveColuna.DiasSemAtualizacao) is { } c
        && Celula(c.Indice).Formula is { } f && !CalculaDias(f);

    /// <summary>Para outras fórmulas, usa o resultado guardado no Excel. Sem resultado, os dias ficam indeterminados.</summary>
    public int? Dias(DateTime hoje)
    {
        if (ColunaDe(ChaveColuna.DiasSemAtualizacao) is not { } c) return null;
        var cel = Celula(c.Indice);
        if (cel.Formula is { } f && CalculaDias(f))
            return Atualizacao is { } a ? (int)(hoje.Date - (descartarHora ? a.Date : a)).TotalDays : null;
        return cel.Numero is { } n && n is >= int.MinValue and <= int.MaxValue ? (int)n : null;
    }

    /// <summary>O número do processo sem espaços (a planilha tem "19490/ 2026" com espaço duro).</summary>
    public string ProcessoNormalizado => Planilha.ProcessoNormal(Processo);
    internal string ChaveProcesso => Planilha.ChaveProcesso(Processo);
}

/// <summary>A planilha lida: aba, títulos, colunas (com listas e cores) e linhas de processo.</summary>
public sealed class PlanilhaLida
{
    public required string Caminho { get; init; }
    public required string Aba { get; init; }
    /// <summary>As abas de processos da pasta de trabalho, na ordem do arquivo.</summary>
    public IReadOnlyList<string> Abas { get; init; } = [];
    /// <summary>A aba pedida foi renomeada, apagada ou deixou de seguir o modelo. A primeira aba compatível serve apenas para consulta.</summary>
    public bool AbaPedidaAusente { get; init; }
    public string Titulo { get; init; } = "";
    public string Subtitulo { get; init; } = "";
    public required IReadOnlyList<Coluna> Colunas { get; init; }
    public required IReadOnlyList<LinhaProcesso> Linhas { get; init; }
    public required int LinhaCabecalho { get; init; }
    internal int InicioProximaTabela { get; init; } = int.MaxValue;
    internal int InicioTotais { get; init; } = int.MaxValue;
    internal int FimTabela { get; init; }
    internal int PrimeiraLivre { get; init; }
    internal IReadOnlySet<int> FormulasDaLinhaLivre { get; init; } = new HashSet<int>();
    internal IReadOnlySet<(int Linha, int Coluna)> Desbloqueadas { get; init; } = new HashSet<(int, int)>();
    public bool Protegida { get; init; }
    public DateTime LidoEm { get; init; } = DateTime.Now;

    public Coluna? Coluna(ChaveColuna k) => k == ChaveColuna.Outra ? null : Colunas.FirstOrDefault(c => c.Chave == k);

    public string? ImpedimentoParaIncluir => Protegida ? "A aba está protegida. Inclua o processo pelo Excel."
        : PrimeiraLivre >= InicioTotais ? "A tabela tem uma linha de totais. Insira uma linha em branco acima dos totais no Excel e recarregue a planilha."
        : null;

    /// <summary>O formulário e o menu rápido usam a mesma célula e a mesma lista que o gravador.
    /// Para inclusão, a primeira linha disponível pode já conter fórmulas.</summary>
    public Coluna? CampoEditavel(Coluna c, LinhaProcesso? linha)
    {
        var r = linha?.Linha ?? PrimeiraLivre;
        if (linha is null ? ImpedimentoParaIncluir is not null || FormulasDaLinhaLivre.Contains(c.Indice)
            : linha.Celula(c.Indice).Formula is not null || Protegida && !Desbloqueadas.Contains((r, c.Indice))) return null;
        var regra = c.ValidacaoEm(r, linha is null ? FimTabela : 0);
        if (regra is { Data: false, Opcoes.Count: 0 }) return null;
        var tipo = regra is { Data: false } ? TipoColuna.Lista : regra is { Data: true } ? TipoColuna.Data
            : linha?.Celula(c.Indice).Horario == true ? TipoColuna.Numero : c.TipoSemValidacao ?? c.Tipo;
        if (tipo == TipoColuna.Calculada) return null;
        var opcoes = regra?.Opcoes ?? (c.Validacoes.Count == 0 ? c.Opcoes : []);
        return tipo == c.Tipo && opcoes == c.Opcoes ? c : new Coluna
        {
            Indice = c.Indice, Titulo = c.Titulo, Chave = c.Chave, Tipo = tipo, Opcoes = opcoes, Regras = c.Regras,
        };
    }

    /// <summary>Ao filtrar ou ordenar, preserva a linha, mesmo com processos repetidos. Depois de uma
    /// releitura, só restaura a seleção se o número ainda identificar uma única linha na mesma aba.</summary>
    public LinhaProcesso? Reencontrar(LinhaProcesso? anterior)
    {
        if (anterior is null) return null;
        if (ReferenceEquals(anterior.Dono, this)) return anterior;
        if (anterior.Dono is not { } origem || !string.Equals(origem.Caminho, Caminho, StringComparison.OrdinalIgnoreCase)
            || origem.Aba != Aba || anterior.ProcessoNormalizado.Length == 0) return null;
        var numero = anterior.ChaveProcesso;
        bool MesmoProcesso(LinhaProcesso l) => string.Equals(l.ChaveProcesso, numero, StringComparison.OrdinalIgnoreCase);
        if (origem.Linhas.Count(MesmoProcesso) != 1) return null;
        return Linhas.Where(MesmoProcesso).Take(2).ToList() is [var unica] ? unica : null;
    }

    public string TextoDe(LinhaProcesso l, Coluna c)
    {
        var cel = l.Celula(c.Indice);
        if (c.Chave == ChaveColuna.DiasSemAtualizacao) return l.Dias(DateTime.Today) is { } d ? d.ToString(CultureInfo.InvariantCulture) : "";
        if (c.Tipo == TipoColuna.Data) return Planilha.ComoData(cel) is { } dt ? dt.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : cel.Texto;
        if (cel.Numero is { } n && cel.Texto.Length == 0) return n.ToString(CultureInfo.InvariantCulture);
        return cel.Texto;
    }

    /// <summary>As opções de Status (a lista da planilha; sem lista, os valores encontrados, na ordem em que aparecem).</summary>
    public IReadOnlyList<string> Opcoes(ChaveColuna k)
    {
        var c = Coluna(k);
        if (c is null) return [];
        if (c.Opcoes.Count > 0) return c.Opcoes;
        return Planilha.OpcoesUnicas(Linhas.Select(l => TextoDe(l, c)));
    }

    /// <summary>O filtro inclui os valores antigos ainda presentes, mesmo se tiverem saído da lista de edição.</summary>
    public IReadOnlyList<string> OpcoesDeFiltro(ChaveColuna k)
    {
        var c = Coluna(k);
        if (c is null) return [];
        return Planilha.OpcoesUnicas(c.Opcoes.Concat(Linhas.Select(l => TextoDe(l, c))));
    }

    /// <summary>Quantos processos em cada opção da coluna (todas as opções da lista aparecem, mesmo com zero).</summary>
    public IReadOnlyList<(string Valor, int Quantidade)> Contagem(ChaveColuna k)
    {
        var c = Coluna(k);
        if (c is null) return [];
        var totais = Linhas.CountBy(l => Planilha.Normal(TextoDe(l, c)), StringComparer.Ordinal).ToDictionary();
        return OpcoesDeFiltro(k).Select(o => (o, totais.GetValueOrDefault(Planilha.Normal(o)))).ToList();
    }
}

/// <summary>Utilidades comuns da planilha (nomes de coluna, normalização, datas).</summary>
public static class Planilha
{
    public static string Letra(int indice)
    {
        var s = "";
        for (var n = indice + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }

    public static int Indice(string letras)
    {
        var n = 0;
        foreach (var ch in letras.ToUpperInvariant()) n = n * 26 + (ch - 'A' + 1);
        return n - 1;
    }

    /// <summary>"B12" → (1, 12).</summary>
    public static (int Coluna, int Linha) Referencia(string r)
    {
        var inicio = r.StartsWith('$') ? 1 : 0;
        var i = inicio;
        while (i < r.Length && char.IsAsciiLetter(r[i])) i++;
        var linha = i < r.Length && r[i] == '$' ? i + 1 : i;
        // Coluna inteira ("H:H", comum no sqref da formatação condicional) não tem linha: 0, em vez de FormatException.
        return (Indice(r[inicio..i]), linha < r.Length ? int.Parse(r.AsSpan(linha), CultureInfo.InvariantCulture) : 0);
    }

    /// <summary>Sem acento, minúsculas, espaços simples (inclusive o espaço duro).</summary>
    public static string Normal(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var d = s.Replace(' ', ' ').Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        var espaco = false;
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsWhiteSpace(ch)) { if (!espaco) sb.Append(' '); espaco = true; continue; }
            espaco = false;
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString().Trim();
    }

    public static string ProcessoNormal(string s)
    {
        s = s.Trim();
        var barra = s.LastIndexOf('/');
        return barra > 0 ? s[..barra].TrimEnd() + "/" + s[(barra + 1)..].TrimStart() : s;
    }

    internal static string ChaveProcesso(string s) => ProtocoloProcesso.Ler(s)?.ToString() ?? ProcessoNormal(s);

    /// <summary>As primeiras colunas da tabela ficam visíveis mesmo sem dados, a menos que sejam ocultadas pelo usuário.</summary>
    public static System.Collections.ObjectModel.ReadOnlyCollection<ChaveColuna> ColunasIniciais { get; } = Array.AsReadOnly<ChaveColuna>(
    [
        ChaveColuna.Numero, ChaveColuna.Processo, ChaveColuna.Requerente, ChaveColuna.DiasSemAtualizacao,
        ChaveColuna.Status, ChaveColuna.DataInicial, ChaveColuna.Profissional, ChaveColuna.Recebido,
    ]);

    /// <summary>A ordem da tabela não altera os índices da planilha. A ordem salva em perfis antigos
    /// vale só para as demais colunas. Ao mover uma coluna novamente, a escolha passa a valer para todas.</summary>
    public static IReadOnlyList<Coluna> ColunasDaTabela(IEnumerable<Coluna> visiveis, IList<string> salvas, bool personalizada)
    {
        static int Padrao(Coluna c) => ColunasIniciais.IndexOf(c.Chave) is var i && i >= 0 ? i : int.MaxValue;
        int PosicaoSalva(Coluna c) => salvas.IndexOf(Normal(c.Titulo)) is var i && i >= 0 ? i : int.MaxValue;
        var ordenadas = personalizada
            ? visiveis.OrderBy(PosicaoSalva).ThenBy(Padrao)
            : visiveis.OrderBy(Padrao).ThenBy(PosicaoSalva);
        return ordenadas.ThenBy(c => c.Indice).ToList();
    }

    /// <summary>O CSV preserva quebras dentro de aspas. Na cópia tabulada cada processo cabe em uma linha.</summary>
    public static string CampoExportado(string valor, char separador)
    {
        if (separador == '\t') return valor.Replace('\t', ' ').ReplaceLineEndings(" ");
        return valor.Contains(separador) || valor.IndexOfAny(['"', '\r', '\n']) >= 0
            ? "\"" + valor.Replace("\"", "\"\"") + "\""
            : valor;
    }

    /// <summary>Uma opção por chave do filtro, na ordem e grafia da primeira ocorrência.</summary>
    public static IReadOnlyList<string> OpcoesUnicas(IEnumerable<string> valores) =>
        valores.Where(v => !string.IsNullOrWhiteSpace(v)).DistinctBy(Normal, StringComparer.Ordinal).ToList();

    /// <summary>Ordena primeiro pelo ano e depois pelo número, sem impor um limite de seis dígitos por ano.
    /// Números inválidos ficam no fim da ordem crescente.</summary>
    public static (int Ano, long Numero) OrdemProcesso(string processoNormalizado)
    {
        var barra = processoNormalizado.IndexOf('/');
        if (barra > 0 && processoNormalizado.Length - barra >= 5
            && int.TryParse(processoNormalizado.AsSpan(barra + 1, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var ano)
            && long.TryParse(processoNormalizado.AsSpan(0, barra), NumberStyles.None, CultureInfo.InvariantCulture, out var numero))
            return (ano, numero);
        return (int.MaxValue, long.MaxValue);
    }

    // Na base de 1900 o Excel reserva o serial 60 para 29/02/1900. Até 28/02, o serial é um dia menor que o OLE.
    internal static double SerialDaData(DateTime data, int deslocamento)
    {
        var serial = data.ToOADate() - deslocamento;
        return deslocamento == 0 && serial is >= 2 and < 61 ? serial - 1 : serial;
    }

    public static DateTime? ComoData(Celula c)
    {
        if (c.Horario) return null;
        if (c.Numero is { } n)
        {
            var serial = n + c.DeslocamentoData;
            if (c.DeslocamentoData == 0 && serial is >= 1 and < 60) serial++;
            if (serial > 1 && serial < 2958465) return DateTime.FromOADate(serial);
        }
        if (c.Texto.Length > 0 && DateTime.TryParseExact(c.Texto.Trim(), ["dd/MM/yyyy", "d/M/yyyy", "dd/MM/yy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        return null;
    }

    static readonly string[] InicioDeInscricao =
        ["inscricao imob", "insc. imob", "insc imob", "inscricao munic", "insc. munic", "insc munic", "inscricao cadastral", "insc. cadastral"];

    /// <summary>O mesmo título de coluna? Pelo papel, quando o título tem um papel conhecido ("Insc. Imobiliária" = "INSCRIÇÃO IMOBILIÁRIA");
    /// senão, pelo texto sem acento, caixa, quebras de linha nem espaços a mais.</summary>
    public static bool MesmoTitulo(string a, string b) =>
        ChaveDe(a) is var k && k != ChaveColuna.Outra ? ChaveDe(b) == k : ChaveDe(b) == ChaveColuna.Outra && Normal(a) == Normal(b);

    /// <summary>O papel da coluna pelo título do cabeçalho.</summary>
    public static ChaveColuna ChaveDe(string titulo)
    {
        var t = Normal(titulo);
        return t switch
        {
            "nº" or "n°" or "no" or "n" or "numero" or "n." or "nº." or "item" => ChaveColuna.Numero,
            "data inicial" or "data de entrada" or "entrada" or "data" => ChaveColuna.DataInicial,
            "recebido" or "recebimento" or "data de recebimento" => ChaveColuna.Recebido,
            "prioridade" => ChaveColuna.Prioridade,
            "processo" or "protocolo" or "n do processo" or "nº do processo" => ChaveColuna.Processo,
            "requerente" or "interessado" => ChaveColuna.Requerente,
            "local" or "endereco" or "localizacao" => ChaveColuna.Local,
            "atualizacao" or "ultima atualizacao" => ChaveColuna.Atualizacao,
            "status" or "situacao" => ChaveColuna.Status,
            "status da aprovacao" or "aprovacao" => ChaveColuna.Aprovacao,
            "profissional" or "autor" or "autor do projeto" or "responsavel tecnico" or "responsavel" => ChaveColuna.Profissional,
            "observacao" or "observacoes" or "obs" or "obs." => ChaveColuna.Observacao,
            "inscricao" or "inscricao imobiliaria" or "inscricao municipal" or "insc. imobiliaria" or "insc imobiliaria" or "inscricao do imovel"
                or "inscricao cadastral" => ChaveColuna.Inscricao,
            // Variações do título da inscrição ("Insc. Imob.", "Inscrição imobiliária (BCI)", "Insc. municipal"): sem isso o app não
            // reconhecia a coluna que já existe e tentava criar outra.
            _ when InicioDeInscricao.Any(i => t.StartsWith(i, StringComparison.Ordinal)) => ChaveColuna.Inscricao,
            _ when t.StartsWith("dias", StringComparison.Ordinal) => ChaveColuna.DiasSemAtualizacao,
            _ => ChaveColuna.Outra,
        };
    }
}
