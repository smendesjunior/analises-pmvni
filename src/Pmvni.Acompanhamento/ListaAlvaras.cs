using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Pmvni.Acompanhamento;

/// <summary>Um alvará da lista do cadastro: o ano (a aba), o nome do requerente, o protocolo, o tipo de projeto (o pedido), a área ou a
/// situação anotada (m², TAMANHO: às vezes "INDEFERIDO", "CANCELADO"), o endereço (só em alguns anos) e as observações.</summary>
public sealed record Alvara(int Ano, string Nome, string Protocolo, string Tipo, string Area, string Endereco, string Obs)
{
    /// <summary>O texto em que a pesquisa procura (sem acentos, minúsculo).</summary>
    internal string Chave { get; init; } = "";
    /// <summary>O protocolo exibido pode ter ano diferente da aba de origem.</summary>
    internal (int Numero, int Ano)? Identificacao { get; } = IndiceAlfresco.IdentificarProtocolo(Protocolo, Ano);
    internal int AnoProcesso => Identificacao?.Ano ?? Ano;
}

/// <summary>Consulta de alvarás (2026-12-02): lê a planilha "LISTA DE ALVARÁ" do cadastro (uma aba por ano, 1978 em diante, cabeçalho NOME |
/// PROTOCOLO | TIPO DE PROJETO | m² ou TAMANHO | ENDEREÇO | OBS em posições que mudam de ano para ano). Só lê: o arquivo é aberto
/// compartilhado (pode estar aberto no Excel). Sem tipos WinUI.</summary>
public static class ListaAlvaras
{
    static readonly XNamespace S = PacoteXlsx.S;
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>A pasta da lista no kit e o padrão do nome (a mais recente vale: "LISTA DE ALVARÁ - ATUALIZADO DEZEMBRO 2026.xlsx").</summary>
    public const string PastaNoKit = @"04 - BASES DO MUNICIPIO\CADASTRO (USO INTERNO RESTRITO)";
    public const string PadraoDoArquivo = "LISTA DE ALVAR*.xlsx";

    /// <summary>A lista mais recente (pela data de gravação) na pasta do cadastro do kit; null se não há.</summary>
    public static string? Localizar(string? raizDoKit)
    {
        if (string.IsNullOrWhiteSpace(raizDoKit)) return null;
        var pasta = Path.Combine(raizDoKit, PastaNoKit);
        if (!Directory.Exists(pasta)) return null;
        return new DirectoryInfo(pasta).EnumerateFiles(PadraoDoArquivo)
            .Where(f => !f.Name.StartsWith("~$", StringComparison.Ordinal))
            .OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).FirstOrDefault();
    }

    public static IReadOnlyList<Alvara> Ler(string caminho)
    {
        using var fs = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var ms = new MemoryStream();
        fs.CopyTo(ms);
        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        var p = new PacoteXlsx(zip);
        var lista = new List<Alvara>();
        foreach (var (nome, parte) in p.Abas)
        {
            if (!int.TryParse(nome.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var ano) || ano < 1900 || ano > 2200) continue;
            if (p.Ler(parte)?.Root?.Element(S + "sheetData") is not { } dados) continue;
            lista.AddRange(LerAba(p, dados, ano));
        }
        return lista.OrderByDescending(a => a.AnoProcesso).ThenByDescending(a => a.Identificacao?.Numero ?? 0).ToList();
    }

    /// <summary>As linhas de uma aba: acha o cabeçalho (a linha com NOME e PROTOCOLO nas 15 primeiras) e as colunas pelo título; sem
    /// cabeçalho, vale a ordem de sempre (NOME, PROTOCOLO, TIPO, área) a partir da linha 7.</summary>
    static IEnumerable<Alvara> LerAba(PacoteXlsx p, XElement dados, int ano)
    {
        var linhas = new SortedDictionary<int, Dictionary<int, string>>();
        var anterior = 0;
        foreach (var row in dados.Elements(S + "row"))
        {
            var r = (int?)row.Attribute("r") ?? anterior + 1;
            anterior = r;
            var celulas = new Dictionary<int, string>();
            foreach (var c in row.Elements(S + "c"))
            {
                if ((string?)c.Attribute("r") is not { } refc) continue;
                var (col, _) = Planilha.Referencia(refc);
                var v = p.Valor(c);
                var texto = v.Numero is { } n ? Numero(n) : v.Texto;
                texto = Limpar(texto);
                if (texto.Length > 0) celulas[col] = texto;
            }
            if (celulas.Count > 0) linhas[r] = celulas;
        }
        int? cNome = null, cProt = null, cTipo = null, cArea = null, cEnd = null;
        var cObs = new List<int>();
        var inicio = 7;
        foreach (var (r, cel) in linhas.Where(l => l.Key <= 15))
        {
            var titulos = cel.ToDictionary(x => x.Key, x => Normalizar(x.Value));
            if (!titulos.Values.Any(t => t == "nome") || !titulos.Values.Any(t => t.StartsWith("protocolo", StringComparison.Ordinal))) continue;
            foreach (var (col, t) in titulos)
            {
                if (t == "nome") cNome = col;
                else if (t.StartsWith("protocolo", StringComparison.Ordinal)) cProt = col;
                else if (t.StartsWith("tipo", StringComparison.Ordinal)) cTipo = col;
                else if (t.StartsWith("endereco", StringComparison.Ordinal)) cEnd = col;
                else if (t is "m²" or "m2" or "area" || t.StartsWith("tamanho", StringComparison.Ordinal)) cArea = col;
                else if (t.StartsWith("obs", StringComparison.Ordinal)) cObs.Add(col);
            }
            inicio = r + 1;
            break;
        }
        // Colunas a partir de 0 (A = 0), como em Planilha.Referencia.
        cNome ??= 0; cProt ??= 1;
        // Nas abas antigas a posição supre um título ausente, mas nunca pode repetir outra coluna identificada.
        bool Livre(int col) => col != cNome && col != cProt && col != cTipo && col != cArea && col != cEnd && !cObs.Contains(col);
        if (cTipo is null && Livre(2)) cTipo = 2;
        if (cArea is null && cEnd is null && Livre(3)) cArea = 3;
        string Em(Dictionary<int, string> l, int? c) => c is { } k && l.TryGetValue(k, out var t) ? t : "";
        foreach (var (r, l) in linhas.Where(x => x.Key >= inicio))
        {
            var nome = Em(l, cNome);
            var prot = Em(l, cProt);
            if (nome.Length == 0 && prot.Length == 0) continue;
            var n = Normalizar(nome);
            if (n == "nome" || n.StartsWith("alvaras expedidos", StringComparison.Ordinal) || n.StartsWith("prefeitura municipal", StringComparison.Ordinal)) continue;
            var a = new Alvara(ano, nome, prot, Em(l, cTipo), Em(l, cArea), Em(l, cEnd), string.Join(" · ", cObs.Select(c => Em(l, c)).Where(t => t.Length > 0)));
            var exibido = a.Identificacao is { } id ? $"{id.Numero}/{id.Ano}" : "";
            yield return a with { Chave = Normalizar(string.Join(" ", a.AnoProcesso, a.Nome, a.Protocolo, exibido, a.Tipo, a.Area, a.Endereco, a.Obs)) };
        }
    }

    /// <summary>Os alvarás com todos os termos da pesquisa (sem acentos, em qualquer coluna) e do ano escolhido (null = todos).</summary>
    public static IReadOnlyList<Alvara> Filtrar(IReadOnlyList<Alvara> todos, string? pesquisa, int? ano = null) =>
        Filtrar(todos, pesquisa, ano, null);

    /// <summary>Consulta o complemento exibido na tabela apenas se algum termo faltar nos dados da planilha.</summary>
    public static IReadOnlyList<Alvara> Filtrar(IReadOnlyList<Alvara> todos, string? pesquisa, int? ano,
        Func<Alvara, string?>? complemento)
    {
        ArgumentNullException.ThrowIfNull(todos);
        var termos = Normalizar(pesquisa ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return todos.Where(a =>
        {
            if (ano is not null && a.AnoProcesso != ano) return false;
            string? extra = null;
            foreach (var termo in termos)
            {
                if (a.Chave.Contains(termo, StringComparison.Ordinal)) continue;
                if (complemento is null) return false;
                extra ??= Normalizar(complemento(a) ?? "");
                if (!extra.Contains(termo, StringComparison.Ordinal)) return false;
            }
            return true;
        }).ToList();
    }

    /// <summary>Os anos da lista, do mais recente ao mais antigo.</summary>
    public static IReadOnlyList<int> Anos(IReadOnlyList<Alvara> todos) => todos.Select(a => a.AnoProcesso).Distinct().OrderByDescending(a => a).ToList();

    static string Numero(double n) =>
        Math.Abs(n - Math.Round(n)) < 1e-9 ? ((long)Math.Round(n)).ToString(CultureInfo.InvariantCulture) : n.ToString("0.##", Br);

    static string Limpar(string texto) => string.Join(" ", (texto ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Sem acentos, minúsculo e com os espaços normalizados.</summary>
    public static string Normalizar(string texto)
    {
        var d = Limpar(texto).Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(ch));
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
