using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.Legislacao;

/// <summary>Os tipos de bloco da leitura padronizada de uma lei (correções 2026-11-15).</summary>
public enum TipoBlocoLei { Epigrafe, Ementa, Titulo, Capitulo, Secao, Subsecao, Artigo, Paragrafo, Inciso, Alinea, Texto, Figura }

/// <summary>Um bloco da leitura padronizada: o <see cref="Rotulo"/> ("Art. 1º", "§ 2º", "TÍTULO I"…) e o texto que segue. Num
/// <see cref="TipoBlocoLei.Figura"/>, <see cref="Figura"/> é a imagem recortada do PDF, no ponto do texto em que ela aparece.</summary>
public sealed record BlocoLei(TipoBlocoLei Tipo, string Rotulo, string Texto, int Pagina, FiguraPdf? Figura = null)
{
    /// <summary>Artigo: a chave do resumo escrito pelo usuário (o rótulo; "Art. 1º (2)" na segunda vez que o mesmo rótulo aparece).</summary>
    public string Chave { get; init; } = "";

    /// <summary>Artigo: o resumo automático (<see cref="LeituraPadronizada.Resumir"/>), tirado do próprio texto do artigo.</summary>
    public string Resumo { get; init; } = "";

    /// <summary>A última página do PDF que o bloco ocupa (2026-11-28): o texto que continua na página seguinte (um anexo depois do último
    /// artigo, por exemplo) fica no mesmo bloco. 0 = só a <see cref="Pagina"/>.</summary>
    public int UltimaPagina { get; init; }

    // Só há uma entrada por página de continuação com texto. Os registros imutáveis preservam
    // a igualdade por valor do artigo quando a leitura é remontada com as figuras do PDF.
    internal sealed record Continuacao(int Inicio, int Pagina, Continuacao? Anterior);
    internal Continuacao? UltimaContinuacao { get; init; }

    /// <summary>Página de origem do caractere de <see cref="Texto"/> (índice a partir de zero).
    /// Índices negativos identificam o rótulo que precede o corpo do dispositivo.</summary>
    public int PaginaDoCaractere(int indice)
    {
        for (var parte = UltimaContinuacao; parte != null; parte = parte.Anterior)
            if (indice >= parte.Inicio) return parte.Pagina;
        return Pagina;
    }

    /// <summary>O bloco ocupa <paramref name="pagina"/>?</summary>
    public bool Ocupa(int pagina) => pagina >= Pagina && pagina <= Math.Max(Pagina, UltimaPagina);
}

/// <summary>Processador interno da legislação importada (correções 2026-11-15): do texto extraído do PDF, página a página, monta a leitura
/// padronizada (epígrafe, ementa, títulos, capítulos, seções, artigos, parágrafos, incisos e alíneas), juntando as linhas quebradas pelo PDF
/// e tirando cabeçalhos e rodapés que se repetem nas páginas. Não muda o PDF: é só outra forma de ler o mesmo texto.</summary>
public static partial class LeituraPadronizada
{
    [GeneratedRegex(@"^(LEI(\s+COMPLEMENTAR|\s+ORDIN[ÁA]RIA)?|DECRETO(-LEI)?|RESOLU[ÇC][ÃA]O|PORTARIA|INSTRU[ÇC][ÃA]O\s+NORMATIVA|EMENDA)\b.*\b(N[º°O.]|N\.º)\s*[\d.]+.*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Epigrafe();

    [GeneratedRegex(@"^(T[ÍI]TULO|CAP[ÍI]TULO|SE[ÇC][ÃA]O|SUBSE[ÇC][ÃA]O)\s+([IVXLCDM]+|[ÚU]NIC[OA])\b\s*[-–—.:]?\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Divisao();

    // Distingue um cabeçalho explícito de uma referência como "conforme o / Anexo I da lei".
    [GeneratedRegex(@"^(ANEXO\s+(?:[IVXLCDM]+|[ÚU]NICO|\d+))\s*[-–—:]\s*(\S.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TituloDeAnexo();

    // O "o" usado como ordinal vem junto do número. Em "§ 10 Os lotes" e "Art. 10-Os lotes", o O já é do texto.
    // Leis alteradoras também trazem artigos transcritos entre aspas, por vezes com espaço depois da abertura.
    [GeneratedRegex(@"^((?:[“""]\s*)?(?:Art(?:igo)?|ART(?:IGO)?)\.?\s*\d+(?:\.\d{3}(?!\d))*(?:\s*[º°]|o\b|\.)?(?:-[A-Z](?!\p{L}))?)\s*[-–—.]?\s*(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Artigo();

    [GeneratedRegex(@"^((?:§\s*\d+(?:\s*[º°]|o\b)?(?:-[A-Z](?!\p{L}))?)|Par[áa]grafo\s+[úu]nico)\s*[-–—.:]?\s*(.*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Paragrafo();

    [GeneratedRegex(@"^([IVXLCDM]+)\s*[-–—)]\s*(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Inciso();

    [GeneratedRegex(@"^([a-z])\)\s*(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex Alinea();

    [GeneratedRegex(@"^(?:p[áa]g(?:ina)?\.?\s*\d+(?:\s*(?:de|/)\s*\d+)?|\d+\s*(?:de|/)\s*\d+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumeroDePagina();

    [GeneratedRegex(@"\b\p{L}+-\p{L}+\b", RegexOptions.CultureInvariant)]
    private static partial Regex Composto();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacos();

    /// <summary>Monta os blocos a partir do texto de cada página (a 1ª página é a 1). Com <paramref name="figuras"/>, cada figura entra
    /// logo depois do bloco em que está a linha dela (<see cref="FiguraPdf.Linha"/>): entre dois artigos, fica entre eles; no meio de um
    /// parágrafo, logo depois dele. Figuras idênticas repetidas nas margens em mais da metade das páginas (como um brasão) saem.</summary>
    public static IReadOnlyList<BlocoLei> Estruturar(IReadOnlyList<string> paginas, IReadOnlyList<FiguraPdf>? figuras = null)
    {
        ArgumentNullException.ThrowIfNull(paginas);
        var linhas = paginas.Select(p => (p ?? "").Split('\n').Select(l => Espacos().Replace(l, " ").Trim()).ToArray()).ToArray();
        var repetidas = LinhasRepetidas(linhas);
        var compostos = paginas.SelectMany(p => Composto().Matches(p ?? "")).Select(m => m.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var porPagina = FigurasPorPagina(figuras ?? [], paginas.Count);
        var pendentes = new List<FiguraPdf>();
        var blocos = new List<BlocoLei>();
        var vezes = new Dictionary<string, int>(StringComparer.Ordinal);
        TipoBlocoLei? atual = null;
        string rotulo = "";
        var texto = new StringBuilder();
        var paginaDoBloco = 1;
        var ultimaDoBloco = 1;
        BlocoLei.Continuacao? continuacao = null;
        var viuArtigo = false;
        var viuEpigrafe = false;

        void Fechar()
        {
            if (atual is { } t && (rotulo.Length > 0 || texto.Length > 0))
            {
                var corpo = Espacos().Replace(texto.ToString(), " ").Trim();
                var bloco = new BlocoLei(t, rotulo, corpo, paginaDoBloco)
                {
                    UltimaPagina = Math.Max(paginaDoBloco, ultimaDoBloco), UltimaContinuacao = continuacao
                };
                if (t == TipoBlocoLei.Artigo)
                {
                    var n = vezes[rotulo] = vezes.GetValueOrDefault(rotulo) + 1;
                    bloco = bloco with { Chave = n == 1 ? rotulo : $"{rotulo} ({n})", Resumo = Resumir(corpo) };
                }
                blocos.Add(bloco);
            }
            atual = null;
            rotulo = "";
            texto.Clear();
            continuacao = null;
            foreach (var f in pendentes) blocos.Add(BlocoDaFigura(f));
            pendentes.Clear();
        }

        void Enfileirar(int pagina, int ateLinha)
        {
            if (!porPagina.TryGetValue(pagina, out var fila)) return;
            while (fila.Count > 0 && fila.Peek().Linha <= ateLinha) pendentes.Add(fila.Dequeue());
        }

        void Abrir(TipoBlocoLei t, string r, string resto, int pagina)
        {
            Fechar();
            atual = t;
            rotulo = Espacos().Replace(r, " ").Trim();
            texto.Append(resto);
            paginaDoBloco = ultimaDoBloco = pagina;
        }

        for (var p = 0; p < paginas.Count; p++)
        {
            var brutas = linhas[p];
            var (inicio, fim) = CorpoDaPagina(brutas, p + 1, repetidas);
            for (var i = 0; i < brutas.Length; i++)
            {
                Enfileirar(p + 1, i);
                var linha = brutas[i];
                if (i < inicio || i > fim || linha.Length == 0) continue;
                Match m;
                if (!viuEpigrafe && !viuArtigo && (m = Epigrafe().Match(linha)).Success)
                {
                    Abrir(TipoBlocoLei.Epigrafe, "", linha, p + 1);
                    viuEpigrafe = true;
                    Fechar();
                    atual = TipoBlocoLei.Ementa;
                    paginaDoBloco = ultimaDoBloco = p + 1;
                    continue;
                }
                if ((m = TituloDeAnexo().Match(linha)).Success)
                {
                    Abrir(TipoBlocoLei.Titulo, m.Groups[1].Value.ToUpperInvariant(), m.Groups[2].Value, p + 1);
                    Fechar();
                    continue;
                }
                if ((m = Divisao().Match(linha)).Success)
                {
                    var tipo = m.Groups[1].Value.ToUpperInvariant() switch
                    {
                        var s when s.StartsWith("T", StringComparison.Ordinal) => TipoBlocoLei.Titulo,
                        var s when s.StartsWith("C", StringComparison.Ordinal) => TipoBlocoLei.Capitulo,
                        var s when s.StartsWith("SUB", StringComparison.Ordinal) => TipoBlocoLei.Subsecao,
                        _ => TipoBlocoLei.Secao,
                    };
                    Abrir(tipo, m.Groups[1].Value.ToUpperInvariant() + " " + m.Groups[2].Value.ToUpperInvariant(), m.Groups[3].Value, p + 1);
                    continue;
                }
                if ((m = Artigo().Match(linha)).Success)
                {
                    viuArtigo = true;
                    Abrir(TipoBlocoLei.Artigo, NormalizarArtigo(m.Groups[1].Value), m.Groups[2].Value, p + 1);
                    continue;
                }
                if (viuArtigo && (m = Paragrafo().Match(linha)).Success)
                {
                    Abrir(TipoBlocoLei.Paragrafo, m.Groups[1].Value, m.Groups[2].Value, p + 1);
                    continue;
                }
                if (viuArtigo && (m = Inciso().Match(linha)).Success)
                {
                    Abrir(TipoBlocoLei.Inciso, m.Groups[1].Value + " –", m.Groups[2].Value, p + 1);
                    continue;
                }
                if (viuArtigo && (m = Alinea().Match(linha)).Success)
                {
                    Abrir(TipoBlocoLei.Alinea, m.Groups[1].Value + ")", m.Groups[2].Value, p + 1);
                    continue;
                }
                // Linha de continuação: nome da divisão em linha própria (só maiúsculas) ou o texto que o PDF quebrou.
                if (atual is null) { Abrir(TipoBlocoLei.Texto, "", linha, p + 1); continue; }
                if (texto.Length > 1 && texto[^1] == '-' && char.IsLetter(texto[^2]) && char.IsLower(linha[0]))
                {
                    if (!ManterHifen(texto, linha, compostos)) texto.Length--; // hifenização do PDF
                }
                else if (texto.Length > 0) texto.Append(' ');
                // A posição é a da primeira letra depois de juntar a palavra ou inserir o espaço.
                if (p + 1 != ultimaDoBloco) continuacao = new(texto.Length, p + 1, continuacao);
                texto.Append(linha);
                ultimaDoBloco = p + 1;
            }
            Enfileirar(p + 1, int.MaxValue); // figuras abaixo da última linha (ou numa página sem texto)
        }
        foreach (var (_, fila) in porPagina.Where(x => x.Key > paginas.Count).OrderBy(x => x.Key)) pendentes.AddRange(fila);
        Fechar();
        return blocos;
    }

    static BlocoLei BlocoDaFigura(FiguraPdf f) => new(TipoBlocoLei.Figura,
        f.Origem is OrigemFigura.Pagina or OrigemFigura.Falhou ? $"Conteúdo gráfico da página {f.Pagina}" : $"Figura da página {f.Pagina}",
        "", f.Pagina, f);

    /// <summary>Mantém a ordem da linha e da altura. Descarta apenas cabeçalhos e rodapés repetidos.
    /// Páginas inteiras digitalizadas costumam ter as mesmas coordenadas, assim como quadros e mapas de anexos.</summary>
    static Dictionary<int, Queue<FiguraPdf>> FigurasPorPagina(IReadOnlyList<FiguraPdf> figuras, int totalPaginas)
    {
        static (int, int, int, int) Lugar(FiguraPdf f) =>
            ((int)Math.Round(f.X * 50), (int)Math.Round(f.Y * 50), (int)Math.Round(f.W * 50), (int)Math.Round(f.H * 50));
        static bool NaMargem(FiguraPdf f) => (f.Origem is OrigemFigura.Imagem or OrigemFigura.Desenho)
            && (f.Y + f.H <= 0.2 || f.Y >= 0.8);
        var repetidas = new HashSet<FiguraPdf>();
        if (totalPaginas >= 3)
            foreach (var g in figuras.Where(NaMargem).GroupBy(f => (Lugar(f), Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(f.Dados)))))
                if (g.Select(f => f.Pagina).Distinct().Count() * 2 > totalPaginas) repetidas.UnionWith(g);
        return figuras
            .Where(f => !repetidas.Contains(f))
            .GroupBy(f => f.Pagina)
            .ToDictionary(g => g.Key, g => new Queue<FiguraPdf>(g.OrderBy(f => f.Linha).ThenBy(f => f.Y)));
    }

    // ---- Resumo automático do artigo (correções 2026-11-15) ----

    public const int MaximoPalavrasResumo = 12;

    [GeneratedRegex(@"^\(?\s*(vetad[oa]|revogad[oa]|suprimid[oa])\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Vetado();

    // Fórmulas de abertura que não dizem do que o artigo trata ("Para os efeitos desta Lei", "Nos termos do art. 5º,", "Sem prejuízo de…,").
    [GeneratedRegex(@"^(?:(?:para|a)\s+(?:os\s+)?(?:fins|efeitos)\s+(?:desta|deste|da\s+presente|do\s+presente|do\s+disposto\s+n[oa])\s+(?:lei(?:\s+complementar)?|c[óo]digo|decreto|resolu[çc][ãa]o|norma|regulamento|cap[íi]tulo|se[çc][ãa]o|artigo|t[íi]tulo)\b\s*,?\s*"
        + @"|(?:nos\s+termos|na\s+forma|de\s+acordo\s+com|em\s+conformidade\s+com|conforme|observad[oa]s?|respeitad[oa]s?|sem\s+preju[íi]zo)\b[^,;:]{0,90},\s*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FormulaDeAbertura();

    // Aposto curto entre vírgulas que só qualifica ("Qualquer construção, de iniciativa pública ou privada, somente…").
    [GeneratedRegex(@",\s(?:de|da|do|das|dos|em|no|na|nos|nas|inclusive|exceto|salvo|ainda|quando|se|sendo|para|por|com|sem|sob|bem\s+como)\s[^,;:()]{1,60},\s",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Aposto();

    [GeneratedRegex(@"\s*\([^()]*\)")]
    private static partial Regex Parenteses();

    // Fim da primeira ideia: ";", ":", ponto final de frase (não o de "art. 5º" ou "nº.") ou uma ressalva depois de vírgula.
    [GeneratedRegex(@"[;:]|(?<!\b(?:[Aa]rts?|[Nn]|[Nn]º|[Ii]nc|[Aa]l|[Pp]ar|[Cc]ap|[Ss]r|[Ss]ra|[Dd]r|[Dd]ra|[Aa]v|[Ee]x|[Oo]bs|[Ff]ls))\.(?=\s+\p{Lu}|\s*$)"
        + @"|,\s(?:ficando|desde\s+que|salvo|exceto|sob\s+pena|sendo\s+que|observad[oa]s?|nos\s+termos|conforme|de\s+acordo\s+com|mediante|ressalvad[oa]s?)\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex FimDaIdeia();

    static readonly HashSet<string> PalavrasDeLigacao = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "o", "as", "os", "e", "ou", "de", "da", "do", "das", "dos", "em", "no", "na", "nos", "nas", "com", "por", "para", "pela", "pelo",
        "pelas", "pelos", "que", "ao", "aos", "à", "às", "se", "um", "uma", "uns", "umas", "sem", "sob", "entre", "cujo", "cuja", "seu", "sua",
    };

    /// <summary>Resumo bem pequeno do artigo (até <see cref="MaximoPalavrasResumo"/> palavras), tirado do próprio texto, de forma
    /// determinística — nada é inventado: tira as fórmulas de abertura ("Para os efeitos desta Lei"), os parênteses e os apostos curtos,
    /// fica com a primeira ideia (até o primeiro ";", ":", ponto ou ", desde que"/", ficando"…), corta em 12 palavras sem terminar em
    /// palavra de ligação e põe reticências quando cortou. "(VETADO)" vira "Vetado". Texto vazio: "".</summary>
    public static string Resumir(string? textoDoArtigo)
    {
        var t = Espacos().Replace(textoDoArtigo ?? "", " ").Trim().TrimStart('-', '–', '—', '.', ' ');
        if (t.Length == 0) return "";
        var v = Vetado().Match(t);
        if (v.Success) return char.ToUpperInvariant(v.Groups[1].Value[0]) + v.Groups[1].Value[1..].ToLowerInvariant();
        string anterior;
        do { anterior = t; t = FormulaDeAbertura().Replace(t, "", 1).TrimStart(); } while (t != anterior && t.Length > 0);
        if (t.Length == 0) t = anterior;
        var fim = FimDaIdeia().Match(t);
        if (fim.Success && fim.Index > 0) t = t[..fim.Index]; // a primeira ideia já é o resumo: sem reticências quando só ela ficou
        t = Parenteses().Replace(t, "");
        t = Aposto().Replace(t, " ", 1);
        t = Espacos().Replace(t, " ").Trim().TrimEnd(',', ';', ':', '.', '-', '–', '—', ' ');
        var palavras = t.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var cortou = palavras.Count > MaximoPalavrasResumo;
        if (cortou) palavras = palavras.Take(MaximoPalavrasResumo).ToList();
        while (cortou && palavras.Count > 3 && PalavrasDeLigacao.Contains(palavras[^1].TrimEnd(',', ';', ':'))) palavras.RemoveAt(palavras.Count - 1);
        if (palavras.Count == 0) return "";
        var r = string.Join(' ', palavras).TrimEnd(',', ';', ':', '.', '-', '–', '—', ' ');
        r = char.ToUpper(r[0], System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + r[1..];
        return cortou ? r + "…" : r;
    }

    static string NormalizarArtigo(string s)
    {
        var numero = new string(s.Where(char.IsDigit).ToArray());
        var sufixo = s.Contains('-', StringComparison.Ordinal) ? s[s.LastIndexOf('-')..] : "";
        // A transcrição tem chave própria e não desloca os resumos escritos para os artigos da lei alteradora.
        var aspas = s[0] is '“' or '"' ? s[..1] : "";
        return aspas + (int.TryParse(numero, out var n) && n <= 9 ? $"Art. {n}º{sufixo}" : $"Art. {numero}{sufixo}");
    }

    // O PDF também quebra palavras já hifenizadas, como "bem-estar". Use a grafia por extenso
    // presente na própria norma e preserve os pronomes ligados por hífen.
    static bool ManterHifen(StringBuilder texto, string linha, HashSet<string> compostos)
    {
        var inicio = texto.Length - 1;
        while (inicio > 0 && char.IsLetter(texto[inicio - 1])) inicio--;
        var fim = 0;
        while (fim < linha.Length && char.IsLetter(linha[fim])) fim++;
        var esquerda = texto.ToString(inicio, texto.Length - inicio - 1);
        var direita = linha[..fim];
        if (compostos.Contains(esquerda + "-" + direita)) return true;
        // "aplicando-\nse" e "exercê-\nlos" conservam o sinal, mas "análi-\nse" forma uma palavra só.
        return direita switch
        {
            "se" or "lhe" or "lhes" => esquerda.EndsWith("ndo", StringComparison.Ordinal) || esquerda.EndsWith('r'),
            "lo" or "la" or "los" or "las" => esquerda[^1] is 'á' or 'ê' or 'í' or 'ô',
            _ => false,
        };
    }

    const int LinhasDaMargem = 4;

    // Uma legenda de mapa ou um número de tabela no meio do texto pertence ao documento,
    // mesmo que se repita em todas as folhas. Mantenha os índices originais para posicionar as figuras.
    static (int Inicio, int Fim) CorpoDaPagina(string[] linhas, int pagina, HashSet<string> repetidas)
    {
        var numero = pagina.ToString(System.Globalization.CultureInfo.InvariantCulture);
        bool Margem(string linha) => linha == numero || NumeroDePagina().IsMatch(linha) || repetidas.Contains(linha);
        int inicio = 0, fim = linhas.Length - 1;
        while (inicio <= fim && (linhas[inicio].Length == 0 || inicio < LinhasDaMargem && Margem(linhas[inicio]))) inicio++;
        while (fim >= inicio && (linhas[fim].Length == 0 || fim >= linhas.Length - LinhasDaMargem && Margem(linhas[fim]))) fim--;
        return (inicio, fim);
    }

    /// <summary>Linhas curtas que aparecem nas margens de mais da metade das páginas (com 3 ou mais).</summary>
    static HashSet<string> LinhasRepetidas(IReadOnlyList<string[]> paginas)
    {
        var r = new HashSet<string>(StringComparer.Ordinal);
        if (paginas.Count < 3) return r;
        var contagem = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var pag in paginas)
            foreach (var l in pag.Take(LinhasDaMargem).Concat(pag.TakeLast(LinhasDaMargem)).Where(x => x.Length is > 0 and <= 120).Distinct())
                contagem[l] = contagem.GetValueOrDefault(l) + 1;
        foreach (var (l, n) in contagem)
            if (n * 2 > paginas.Count && !Artigo().IsMatch(l) && !Divisao().IsMatch(l) &&
                !Paragrafo().IsMatch(l) && !Inciso().IsMatch(l) && !Alinea().IsMatch(l)) r.Add(l);
        return r;
    }
}
