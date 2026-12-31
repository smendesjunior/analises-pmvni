using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Pmvni.Acompanhamento;

/// <summary>Lê a planilha padrão de acompanhamento: acha o cabeçalho (a linha com "Processo"), as colunas, as listas da validação de dados,
/// as cores da formatação condicional e as linhas de processo. Só lê: o arquivo é aberto compartilhado (pode estar aberto no Excel).</summary>
public static class LeitorPlanilha
{
    static readonly XNamespace S = PacoteXlsx.S;

    /// <summary>Lê a aba <paramref name="aba"/> pelo nome (null = a primeira de processos). Se a aba pedida deixou de seguir o modelo
    /// ou não existe mais, lê a primeira compatível e marca
    /// <see cref="PlanilhaLida.AbaPedidaAusente"/> (quem chama avisa; a gravação recusa).</summary>
    public static PlanilhaLida Ler(string caminho, string? aba = null)
        => Ler(caminho, aba, null);

    internal static PlanilhaLida Ler(string caminho, string? aba, GravacaoPlanilha? gravada)
    {
        using var fs = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        // Entre a troca do arquivo e o retorno à janela, o Excel ou o OneDrive podem ter gravado de novo.
        // Compare o pacote inteiro antes de dispensar a segunda descompactação e a interpretação das células.
        if (gravada is { Conferida: { AbaPedidaAusente: false } lida } &&
            (aba ?? lida.Abas.FirstOrDefault()) == lida.Aba &&
            gravada.Conteudo.Span.SequenceEqual(ms.GetBuffer().AsSpan(0, checked((int)ms.Length))))
            return lida;
        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        return PacoteXlsx.Processar(zip, p => Ler(p, caminho, aba, listarAbas: true));
    }

    /// <summary>Lê todas as abas que seguem o modelo (as que o seletor de abas do módulo consegue mostrar); as que não têm o cabeçalho
    /// de processos (resumos, listas de apoio) ficam de fora. O arquivo é aberto uma vez só.</summary>
    public static IReadOnlyList<PlanilhaLida> LerTodas(string caminho)
    {
        using var fs = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var ms = new MemoryStream();
        fs.CopyTo(ms);
        ms.Position = 0;
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        return PacoteXlsx.Processar(zip, p => LerTodas(p, caminho));
    }

    static IReadOnlyList<PlanilhaLida> LerTodas(PacoteXlsx p, string caminho)
    {
        var lidas = new List<PlanilhaLida>();
        var nomes = new List<string>();
        foreach (var folha in AbasDeProcessos(p))
        {
            nomes.Add(folha.Nome);
            lidas.Add(LerAba(p, caminho, folha, nomes, ausente: false));
        }
        return lidas;
    }

    sealed record Folha(string Nome, string Parte, XElement Dados, int Cabecalho, int ColIni, int ColFim, int InicioProximaTabela,
        int FimTabela, int InicioTotais);

    // As listas de apoio permanecem no pacote para resolver as validações, mas não são destinos de edição.
    // Só a falta de cabeçalho exclui a aba. Erros de leitura do arquivo continuam chegando ao usuário.
    static IEnumerable<Folha> AbasDeProcessos(PacoteXlsx p)
    {
        foreach (var (nome, parte) in p.Abas)
        {
            var doc = p.Ler(parte) ?? throw new InvalidDataException($"A aba \"{nome}\" não pôde ser lida.");
            if (doc.Root!.Element(S + "sheetData") is not { } dados) continue;
            // A primeira linha (nas 60 primeiras) com "Processo" e mais dois títulos.
            foreach (var row in dados.Elements(S + "row"))
            {
                var r = (int)row.Attribute("r")!;
                if (r > 60) break;
                var titulos = row.Elements(S + "c").Select(c => (Coluna: Planilha.Referencia((string)c.Attribute("r")!).Coluna, Valor: p.Valor(c)))
                    .Where(x => !string.IsNullOrWhiteSpace(x.Valor.Texto)).ToList();
                if (titulos.Count < 3) continue;
                var processo = titulos.FirstOrDefault(x => x.Valor.Formula is null && Planilha.ChaveDe(x.Valor.Texto) == ChaveColuna.Processo);
                if (processo.Valor is null) continue;
                // Tabelas lado a lado podem começar na mesma linha. Só a que contém Processo pertence à grade.
                var colunaProcesso = processo.Coluna;
                var tabelas = Tabelas(p, parte).ToList();
                var (inicio, fim, fimTabela) = TabelaDeProcessos(tabelas, r, colunaProcesso);
                var totais = tabelas.FirstOrDefault(t => t.Linha == r && t.ColIni == inicio && t.ColFim == fim).Totais;
                if (inicio < 0)
                {
                    // Sem tabela de processos, não incorpore títulos das tabelas de apoio vizinhas.
                    var vizinhas = tabelas.Where(t => t.Linha <= r && t.Fim >= r);
                    var esquerda = vizinhas.Where(t => t.ColFim < colunaProcesso).Select(t => t.ColFim).DefaultIfEmpty(-1).Max();
                    var direita = vizinhas.Where(t => t.ColIni > colunaProcesso).Select(t => t.ColIni).DefaultIfEmpty(int.MaxValue).Min();
                    var livres = titulos.Select(x => x.Coluna).Where(c => c > esquerda && c < direita).ToList();
                    (inicio, fim) = (livres.Min(), livres.Max());
                }
                if (titulos.Count(x => x.Valor.Formula is null && x.Coluna >= inicio && x.Coluna <= fim) < 3) continue;
                var proxima = tabelas.Where(t => t.Linha > r && t.ColIni <= fim && t.ColFim >= inicio)
                    .Select(t => t.Linha).DefaultIfEmpty(int.MaxValue).Min();
                yield return new Folha(nome, parte, dados, r, inicio, fim, proxima, fimTabela,
                    totais > 0 ? fimTabela - totais + 1 : int.MaxValue);
                break;
            }
        }
    }

    internal static PlanilhaLida Ler(PacoteXlsx p, string caminho, string? abaPedida = null, bool listarAbas = false)
    {
        var nomes = new List<string>();
        Folha? escolhida = null;
        foreach (var folha in AbasDeProcessos(p))
        {
            nomes.Add(folha.Nome);
            if (escolhida is null || folha.Nome == abaPedida) escolhida = folha;
            // O gravador não precisa montar o seletor de abas a cada releitura.
            if (!listarAbas && (abaPedida is null || folha.Nome == abaPedida)) break;
        }
        if (escolhida is null) throw new InvalidDataException("Não achei o cabeçalho da planilha (a linha com a coluna \"Processo\"). Ela segue o modelo padrão?");
        return LerAba(p, caminho, escolhida, nomes, abaPedida is not null && escolhida.Nome != abaPedida);
    }

    static PlanilhaLida LerAba(PacoteXlsx p, string caminho, Folha folha, IReadOnlyList<string> nomes, bool ausente)
    {
        var (aba, parte, dados, cab, colIni, colFim, proximaTabela, fimTabela, inicioTotais) = folha;
        var doc = dados.Document!;
        var protegida = (bool?)doc.Root!.Element(S + "sheetProtection")?.Attribute("sheet") == true;
        var desbloqueadas = new HashSet<(int, int)>();

        // Todas as células, por linha e coluna (com as fórmulas compartilhadas resolvidas pelo texto da mestra).
        var celulas = new Dictionary<int, Dictionary<int, (Celula Valor, int Estilo)>>();
        var mestras = new Dictionary<string, (string Formula, int Coluna, int Linha)>(StringComparer.Ordinal);
        foreach (var c in dados.Descendants(S + "c"))
            if (c.Element(S + "f") is { } f && (string?)f.Attribute("t") == "shared" && f.Value.Length > 0
                && (string?)c.Attribute("r") is { } referencia && (string?)f.Attribute("si") is { } grupo)
            {
                var (coluna, linha) = Planilha.Referencia(referencia);
                mestras[grupo] = (f.Value, coluna, linha);
            }
        foreach (var row in dados.Elements(S + "row"))
        {
            var r = (int)row.Attribute("r")!;
            var linha = celulas[r] = [];
            foreach (var c in row.Elements(S + "c"))
            {
                var refc = (string?)c.Attribute("r");
                if (refc is null) continue;
                var (col, _) = Planilha.Referencia(refc);
                var v = p.Valor(c);
                if (c.Element(S + "f") is { } f && f.Value.Length == 0 && (string?)f.Attribute("t") == "shared"
                    && (string?)f.Attribute("si") is { } grupo && mestras.TryGetValue(grupo, out var m))
                    v = v with { Formula = GravadorPlanilha.Deslocar(m.Formula, m.Linha, r, col - m.Coluna) };
                var estilo = (int?)c.Attribute("s") ?? 0;
                if (protegida && p.EstiloDesbloqueado(estilo)) desbloqueadas.Add((r, col));
                linha[col] = (v, estilo);
            }
        }
        Celula Em(int r, int c) => celulas.TryGetValue(r, out var l) && l.TryGetValue(c, out var x) ? x.Valor : Celula.Vazia;

        var listas = Listas(p, doc, celulas, parte, cab, colIni, colFim);
        var regras = Regras(p, doc);
        var linhasDeDados = celulas.Keys.Where(r => r > cab && r < proximaTabela && r < inicioTotais).Order().ToArray();

        var colunas = new List<Coluna>();
        for (var c = colIni; c <= colFim; c++)
        {
            var titulo = Em(cab, c).Texto.Trim();
            if (titulo.Length == 0) titulo = "Coluna " + Planilha.Letra(c);
            var chave = Planilha.ChaveDe(titulo);
            if (chave != ChaveColuna.Outra && colunas.Any(x => x.Chave == chave)) chave = ChaveColuna.Outra; // título repetido: só o primeiro tem o papel
            // Uma célula formatada no fim da aba não deve criar até um milhão de amostras vazias por coluna.
            int comValor = 0, formulas = 0, numeros = 0;
            bool temData = false, temHora = false;
            foreach (var r in linhasDeDados)
            {
                if (!celulas[r].TryGetValue(c, out var amostra) || amostra.Valor.EhVazia) continue;
                comValor++;
                if (amostra.Valor.Formula is not null) formulas++;
                if (amostra.Valor.Numero is null) continue;
                numeros++;
                temHora |= amostra.Valor.Horario;
                temData = temData || p.EstiloDeData(amostra.Estilo);
            }
            var validacoes = listas.GetValueOrDefault(c) ?? [];
            var opcoes = Planilha.OpcoesUnicas(validacoes.SelectMany(v => v.Opcoes));
            TipoColuna baseCampo;
            if (chave == ChaveColuna.DiasSemAtualizacao || comValor > 0 && formulas == comValor) baseCampo = TipoColuna.Calculada;
            else if (temData || !temHora && chave is ChaveColuna.DataInicial or ChaveColuna.Recebido or ChaveColuna.Atualizacao)
                baseCampo = TipoColuna.Data;
            else if (chave == ChaveColuna.Numero || (comValor > 0 && numeros == comValor)) baseCampo = TipoColuna.Numero;
            else baseCampo = TipoColuna.Texto;
            var tipo = opcoes.Count > 0 ? TipoColuna.Lista : validacoes.Any(v => v.Data) ? TipoColuna.Data : baseCampo;
            colunas.Add(new Coluna
            {
                Indice = c, Titulo = titulo, Chave = chave, Tipo = tipo,
                Opcoes = opcoes, TipoSemValidacao = baseCampo, Validacoes = validacoes,
                Regras = regras.Where(x => x.Colunas.Contains(c)).Select(x => x.Regra).OrderBy(x => x.Prioridade).ToList(),
            });
        }

        // Linhas de processo: abaixo do cabeçalho, com algum valor digitado (fórmula sozinha não conta).
        var linhas = new List<LinhaProcesso>();
        foreach (var r in linhasDeDados)
        {
            var vals = new Dictionary<int, Celula>();
            for (var c = colIni; c <= colFim; c++)
            {
                var v = Em(r, c);
                if (!v.EhVazia) vals[c] = v;
            }
            if (!vals.Values.Any(v => v.Formula is null && (v.Texto.Trim().Length > 0 || v.Numero is not null))) continue;
            linhas.Add(new LinhaProcesso { Linha = r, Celulas = vals });
        }

        // Títulos acima do cabeçalho (fora o brasão): o primeiro é o título, o segundo o subtítulo.
        var textos = celulas.Where(kv => kv.Key < cab).OrderBy(kv => kv.Key)
            .SelectMany(kv => kv.Value.Where(x => x.Key >= colIni && x.Key <= colFim).OrderBy(x => x.Key).Select(x => x.Value.Valor))
            .Where(v => v.Formula is null && v.Texto.Trim().Length > 0)
            .Select(v => v.Texto.Trim())
            .Where(t => !t.StartsWith("Prefeitura", StringComparison.OrdinalIgnoreCase) && !t.StartsWith("Estado d", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var livre = cab + 1;
        foreach (var linha in linhas)
        {
            if (linha.Linha != livre) break;
            livre++;
        }
        var lida = new PlanilhaLida
        {
            Caminho = caminho, Aba = aba, AbaPedidaAusente = ausente, Abas = nomes,
            Colunas = colunas, Linhas = linhas, LinhaCabecalho = cab, InicioProximaTabela = proximaTabela,
            InicioTotais = inicioTotais, FimTabela = fimTabela, PrimeiraLivre = livre,
            FormulasDaLinhaLivre = colunas.Where(c => Em(livre, c.Indice).Formula is not null).Select(c => c.Indice).ToHashSet(),
            Protegida = protegida, Desbloqueadas = desbloqueadas,
            Titulo = textos.ElementAtOrDefault(0) ?? "", Subtitulo = textos.ElementAtOrDefault(1) ?? "",
        };
        foreach (var l in linhas) l.Dono = lida;
        return lida;
    }

    /// <summary>A tabela do Excel que contém o cabeçalho: colunas e a última linha; (−1, −1, 0) sem tabela.</summary>
    internal static (int ColIni, int ColFim, int Fim) IntervaloDaTabela(PacoteXlsx p, string parte, int cab, int? colunaProcesso = null) =>
        TabelaDeProcessos(Tabelas(p, parte), cab, colunaProcesso);

    readonly record struct Tabela(int Linha, int ColIni, int ColFim, int Fim, int Totais);

    static (int ColIni, int ColFim, int Fim) TabelaDeProcessos(IEnumerable<Tabela> tabelas, int cab, int? coluna)
    {
        foreach (var t in tabelas)
            if (t.Linha == cab && (coluna is null || t.ColIni <= coluna && coluna <= t.ColFim))
                return (t.ColIni, t.ColFim, t.Fim);
        return (-1, -1, 0);
    }

    static IEnumerable<Tabela> Tabelas(PacoteXlsx p, string parte)
    {
        foreach (var (tipo, caminho) in p.Relacoes(parte).Values)
        {
            if (!tipo.EndsWith("/table", StringComparison.Ordinal)) continue;
            var t = p.Ler(caminho)?.Root;
            var refT = (string?)t?.Attribute("ref");
            if (refT is null || !refT.Contains(':')) continue;
            var (a, b) = (Planilha.Referencia(refT.Split(':')[0]), Planilha.Referencia(refT.Split(':')[1]));
            var totais = (int?)t!.Attribute("totalsRowCount") ?? 0;
            if (totais < 0 || totais > b.Linha - a.Linha)
                throw new InvalidDataException("A quantidade de linhas de totais da tabela é inválida.");
            yield return new Tabela(a.Linha, a.Coluna, b.Coluna, b.Linha, totais);
        }
    }

    /// <summary>Conserva cada intervalo de validação, sem expandir uma coluna inteira em milhões de células.</summary>
    static Dictionary<int, List<Validacao>> Listas(PacoteXlsx p, XDocument doc, Dictionary<int, Dictionary<int, (Celula Valor, int Estilo)>> celulas,
        string parteAtual, int cab, int colIni, int colFim)
    {
        var r = new Dictionary<int, List<Validacao>>();
        void Registrar(string? tipo, string? formula, string? sqref)
        {
            if (sqref is null || tipo is not ("list" or "date")) return;
            var opcoes = tipo == "list" && formula is not null ? Opcoes(p, formula, celulas, parteAtual) : [];
            foreach (var trecho in sqref.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var extremos = trecho.Split(':');
                var (c1, l1) = Planilha.Referencia(extremos[0]);
                var (c2, l2) = Planilha.Referencia(extremos[^1]);
                var fim = l1 == 0 && l2 == 0 ? 1048576 : Math.Max(l1, l2);
                if (fim <= cab) continue;
                var regra = new Validacao(Math.Min(l1, l2), fim, tipo == "date", opcoes,
                    l1 >= cab && l2 == fim && c1 >= colIni && c2 <= colFim);
                for (int c = Math.Max(colIni, Math.Min(c1, c2)); c <= Math.Min(colFim, Math.Max(c1, c2)); c++)
                {
                    if (!r.TryGetValue(c, out var regras)) r[c] = regras = [];
                    regras.Add(regra);
                }
            }
        }
        foreach (var dv in doc.Root!.Element(S + "dataValidations")?.Elements(S + "dataValidation") ?? [])
            Registrar((string?)dv.Attribute("type"), dv.Element(S + "formula1")?.Value, (string?)dv.Attribute("sqref"));
        foreach (var dv in doc.Root!.Descendants(PacoteXlsx.X14 + "dataValidation"))
            Registrar((string?)dv.Attribute("type"), dv.Element(PacoteXlsx.X14 + "formula1")?.Element(PacoteXlsx.XM + "f")?.Value, dv.Element(PacoteXlsx.XM + "sqref")?.Value);
        return r;
    }

    static IReadOnlyList<string> Opcoes(PacoteXlsx p, string formula, Dictionary<int, Dictionary<int, (Celula Valor, int Estilo)>> celulas, string parteAtual)
    {
        var f = formula.Trim();
        if (f.StartsWith('"')) return f.Trim('"').Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        // Intervalo: "$AB$6:$AB$12" ou "Listas!$A$1:$A$9" (outra aba).
        var m = Regex.Match(f, @"^(?:'?(?<aba>[^'!]+)'?!)?\$?(?<c1>[A-Z]+)\$?(?<l1>\d+)(?::\$?(?<c2>[A-Z]+)\$?(?<l2>\d+))?$");
        if (!m.Success) return [];
        var dados = celulas;
        var parte = m.Groups["aba"].Success
            ? p.Abas.FirstOrDefault(a => string.Equals(a.Nome, m.Groups["aba"].Value, StringComparison.OrdinalIgnoreCase)).Caminho
            : parteAtual;
        if (string.IsNullOrEmpty(parte)) return [];
        if (parte != parteAtual)
        {
            dados = [];
            foreach (var c in p.Ler(parte)?.Root!.Element(S + "sheetData")?.Elements(S + "row").Elements(S + "c") ?? [])
            {
                if ((string?)c.Attribute("r") is not { } referencia) continue;
                var (coluna, linha) = Planilha.Referencia(referencia);
                if (!dados.TryGetValue(linha, out var valores)) dados[linha] = valores = [];
                valores[coluna] = (p.Valor(c), 0);
            }
        }
        int c1 = Planilha.Indice(m.Groups["c1"].Value), l1 = int.Parse(m.Groups["l1"].Value, CultureInfo.InvariantCulture);
        int c2 = m.Groups["c2"].Success ? Planilha.Indice(m.Groups["c2"].Value) : c1, l2 = m.Groups["l2"].Success ? int.Parse(m.Groups["l2"].Value, CultureInfo.InvariantCulture) : l1;
        var r = new List<string>();
        foreach (var l in dados.Keys.Where(l => l >= l1 && l <= l2).Order())
        {
            var linha = dados[l];
            foreach (var c in linha.Keys.Where(c => c >= c1 && c <= c2).Order())
                if (linha[c].Valor.Texto.Trim() is { Length: > 0 } texto) r.Add(texto);
        }
        return r;
    }

    internal static IEnumerable<int> ColunasDe(string sqref)
    {
        foreach (var parte in sqref.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var ab = parte.Split(':');
            var a = Planilha.Referencia(ab[0]).Coluna;
            var b = ab.Length > 1 ? Planilha.Referencia(ab[1]).Coluna : a;
            for (var c = Math.Min(a, b); c <= Math.Max(a, b); c++) yield return c;
        }
    }

    /// <summary>A formatação condicional: igual a um texto (<c>$I9="EM ANÁLISE"</c>), contém texto e faixas numéricas.</summary>
    static List<(HashSet<int> Colunas, RegraCor Regra)> Regras(PacoteXlsx p, XDocument doc)
    {
        var r = new List<(HashSet<int>, RegraCor)>();
        var igual = new Regex(@"^\$?[A-Z]+\$?\d+\s*=\s*""(?<v>.*)""$");
        foreach (var cf in doc.Root!.Elements(S + "conditionalFormatting"))
        {
            var cols = ColunasDe((string?)cf.Attribute("sqref") ?? "").ToHashSet();
            foreach (var rule in cf.Elements(S + "cfRule"))
            {
                if ((int?)rule.Attribute("dxfId") is not { } dxf || p.CorDxf(dxf) is not { } cor) continue;
                var prio = (int?)rule.Attribute("priority") ?? 1000;
                var formulas = rule.Elements(S + "formula").Select(f => f.Value.Trim()).ToList();
                RegraCor? regra = (string?)rule.Attribute("type") switch
                {
                    "expression" when formulas.Count > 0 && igual.Match(formulas[0]) is { Success: true } m => new RegraCor(TipoRegra.Igual, m.Groups["v"].Value, 0, 0, cor, prio),
                    "containsText" => new RegraCor(TipoRegra.Contem, (string?)rule.Attribute("text") ?? "", 0, 0, cor, prio),
                    "cellIs" => CelulaE((string?)rule.Attribute("operator"), formulas, cor, prio),
                    _ => null,
                };
                if (regra is not null) r.Add((cols, regra));
            }
        }
        return r;
    }

    static RegraCor? CelulaE(string? op, List<string> f, Cor cor, int prio)
    {
        static double? N(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;
        var a = N(f.ElementAtOrDefault(0));
        if (op == "equal" && a is null && f.Count > 0) return new RegraCor(TipoRegra.Igual, f[0].Trim('"'), 0, 0, cor, prio);
        if (a is null) return null;
        return op switch
        {
            "between" when N(f.ElementAtOrDefault(1)) is { } b => new RegraCor(TipoRegra.Entre, "", a.Value, b, cor, prio),
            "greaterThanOrEqual" => new RegraCor(TipoRegra.MaiorOuIgual, "", a.Value, 0, cor, prio),
            "lessThanOrEqual" => new RegraCor(TipoRegra.MenorOuIgual, "", a.Value, 0, cor, prio),
            "greaterThan" => new RegraCor(TipoRegra.Maior, "", a.Value, 0, cor, prio),
            "lessThan" => new RegraCor(TipoRegra.Menor, "", a.Value, 0, cor, prio),
            "equal" => new RegraCor(TipoRegra.Entre, "", a.Value, a.Value, cor, prio),
            _ => null,
        };
    }
}
