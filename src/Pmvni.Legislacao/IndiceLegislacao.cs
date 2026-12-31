using System.Text.RegularExpressions;

namespace Pmvni.Legislacao;

/// <summary>Um resultado da pesquisa em todas as leis: uma página com ocorrência.</summary>
public sealed record ResultadoPesquisa(string AnexoId, int Pagina, string Trecho, int OcorrenciasNaPagina)
{
    public bool Ocr { get; init; }
    internal string? AlternativaDoOrdinal { get; init; }
}

/// <summary>Os primeiros trechos de uma lei com o termo e em quantas páginas dela ele aparece.</summary>
public sealed record TrechosDaLei(IReadOnlyList<ResultadoPesquisa> Trechos, int Paginas);

public sealed record Pesquisa(IReadOnlyList<ResultadoPesquisa> Resultados, int Total, int Leis);

public enum EstadoOcrPagina { Pendente, Reconhecida, Vazia, Falha }

/// <summary>Índice em memória do texto de todos os anexos (desenho §11.6): carregado uma vez e atualizado a cada anexo,
/// substituição ou exclusão (só o que mudou, por sha). A pesquisa não diferencia caixa nem acento (<see cref="TextoPesquisa"/>).
/// Seguro para pesquisar enquanto outra thread chama <see cref="Atualizar"/>.</summary>
public sealed class IndiceLegislacao
{
    const int TamanhoTrecho = 160;
    const int MinimoDoTermo = 2;
    const string Reticencias = "…";

    // Página reconhecida por OCR -> variante de busca do ordinal, se houver.
    sealed record Texto((long Tamanho, long Ticks) Marca, string[] Originais, string[] Normalizados, Dictionary<int, string?> Ocr,
        Dictionary<int, EstadoOcrPagina> Cobertura);
    sealed record Item(Anexo Anexo, Texto Texto);

    readonly Dictionary<string, Texto> porSha = new(StringComparer.Ordinal);
    volatile IReadOnlyList<Item> itens = [];

    IndiceLegislacao() { }

    public static IndiceLegislacao Carregar(AcervoLegislacao a, CancellationToken ct)
    {
        var indice = new IndiceLegislacao();
        indice.Montar(a, ct);
        return indice;
    }

    /// <summary>Relê só o que mudou: anexos novos ou com outro sha, e os que ganharam índice. O que saiu do catálogo sai da pesquisa.</summary>
    public void Atualizar(AcervoLegislacao a) => Montar(a, CancellationToken.None);

    void Montar(AcervoLegislacao a, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(a);
        lock (porSha)
        {
            var novos = new List<Item>();
            var vivos = new HashSet<string>(StringComparer.Ordinal);
            foreach (var anexo in a.Listar())
            {
                ct.ThrowIfCancellationRequested();
                if (a.MarcaIndice(anexo.Sha256) is not { } marca) continue;
                if (!porSha.TryGetValue(anexo.Sha256, out var texto) || texto.Marca != marca)
                {
                    // Pelo sha da lista já lida: TextoPorPagina relia o catálogo inteiro a cada anexo e, com outra janela trocando o arquivo no
                    // meio, guardava o texto do sha novo sob o sha antigo.
                    if (a.TextoPorSha(anexo.Sha256) is not { } paginas) continue; // sem índice (ainda): fora da pesquisa
                    texto = new Texto(marca, [.. paginas], [.. paginas.Select(TextoPesquisa.ChaveBusca)], [], []);
                    porSha[anexo.Sha256] = texto;
                }
                vivos.Add(anexo.Sha256);
                novos.Add(new Item(anexo, texto));
            }
            foreach (var sha in porSha.Keys.Where(s => !vivos.Contains(s)).ToList()) porSha.Remove(sha);
            itens = novos;
        }
    }

    /// <summary>Somente as páginas que ainda precisam de leitura. Uma página vazia já foi processada.</summary>
    public IReadOnlyList<Anexo> PendentesOcr => itens.Where(i => i.Anexo.PaginasSemTexto.Count > 0)
        .Select(i => i.Anexo with { PaginasSemTexto = i.Anexo.PaginasSemTexto
            .Where(p => i.Texto.Cobertura.GetValueOrDefault(p) is EstadoOcrPagina.Pendente or EstadoOcrPagina.Falha).ToArray() })
        .Where(a => a.PaginasSemTexto.Count > 0).ToList();

    public IReadOnlyDictionary<int, EstadoOcrPagina> CoberturaOcr(Anexo anexo)
    {
        var item = itens.FirstOrDefault(i => i.Anexo.Id == anexo.Id && i.Anexo.Sha256 == anexo.Sha256);
        return item is null ? new Dictionary<int, EstadoOcrPagina>() :
            item.Anexo.PaginasSemTexto.Distinct().ToDictionary(p => p, p => item.Texto.Cobertura.GetValueOrDefault(p));
    }

    public bool TemOcr(Anexo anexo) => itens.Any(i => i.Anexo.Id == anexo.Id && i.Anexo.Sha256 == anexo.Sha256 && i.Texto.Ocr.Count > 0);

    /// <summary>Acrescenta à busca local apenas páginas (a partir de 1) sem camada de texto.
    /// Um resultado vazio confirma a leitura. Uma tentativa sem resultado continua pendente.
    /// Devolve se houve acréscimo de texto pesquisável. Nenhuma escrita no PDF, índice ou catálogo.</summary>
    public bool IncluirOcr(string anexoId, string sha256, IReadOnlyDictionary<int, string> paginas,
        IReadOnlyList<int>? tentadas = null)
    {
        ArgumentNullException.ThrowIfNull(paginas);
        lock (porSha)
        {
            var item = itens.FirstOrDefault(i => i.Anexo.Id == anexoId && string.Equals(i.Anexo.Sha256, sha256, StringComparison.OrdinalIgnoreCase));
            if (item is null) return false;
            var anterior = item.Texto;
            var cobertura = new Dictionary<int, EstadoOcrPagina>(anterior.Cobertura);
            Texto? novo = null;
            foreach (var pagina in (tentadas ?? paginas.Keys.ToArray()).Intersect(item.Anexo.PaginasSemTexto))
            {
                if (pagina < 1 || pagina > anterior.Originais.Length || cobertura.GetValueOrDefault(pagina) == EstadoOcrPagina.Vazia ||
                    ResultadoExtracao.TemLetraOuDigito(anterior.Originais[pagina - 1])) continue;
                if (!paginas.TryGetValue(pagina, out var texto) || texto is null)
                {
                    cobertura[pagina] = EstadoOcrPagina.Falha;
                    continue;
                }
                if (!ResultadoExtracao.TemLetraOuDigito(texto))
                {
                    cobertura[pagina] = EstadoOcrPagina.Vazia;
                    continue;
                }
                cobertura[pagina] = EstadoOcrPagina.Reconhecida;
                // Não modificar os vetores que uma pesquisa concorrente está percorrendo.
                novo ??= new Texto(anterior.Marca, [.. anterior.Originais], [.. anterior.Normalizados],
                    anterior.Ocr.Keys.ToDictionary(p => p, _ => (string?)null), cobertura);
                novo.Originais[pagina - 1] = texto;
                novo.Normalizados[pagina - 1] = TextoPesquisa.ChaveBusca(texto);
                novo.Ocr.Add(pagina, null);
            }
            bool acrescentou = novo is not null;
            if (novo is null) novo = anterior with { Cobertura = cobertura };
            else ReconhecerOrdinais(novo);
            porSha[item.Anexo.Sha256] = novo;
            itens = itens.Select(i => ReferenceEquals(i.Texto, anterior) ? new Item(i.Anexo, novo) : i).ToArray();
            return acrescentou;
        }
    }

    // No material digitalizado, o OCR pode ler os primeiros artigos como 10, 20, 30…
    // Exigir a sequência desde o início, no começo das linhas. Preservar a busca literal e o texto exibido.
    static void ReconhecerOrdinais(Texto texto)
    {
        var rotulos = texto.Ocr.Keys.Order().SelectMany(pagina =>
            Regex.Matches(texto.Originais[pagina - 1], @"^[ \t]*art(?:igo)?\.? *([0-9]+)\b", RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                .Select(m => (Pagina: pagina, Numero: m.Groups[1])))
            .TakeWhile((r, i) => i < 9 && r.Numero.Length == 2 && r.Numero.Value[0] == '1' + i && r.Numero.Value[1] == '0').ToList();
        if (rotulos.Count < 3) return;
        foreach (var grupo in rotulos.GroupBy(r => r.Pagina))
        {
            var pagina = texto.Originais[grupo.Key - 1].ToCharArray();
            foreach (var r in grupo) pagina[r.Numero.Index + 1] = 'º';
            texto.Ocr[grupo.Key] = new string(pagina);
        }
    }

    static int Contar(Texto texto, int p, string chave, out string? alternativa)
    {
        alternativa = null;
        var n = TextoPesquisa.Localizar(texto.Normalizados[p], chave).Count();
        if (n != 0 || !chave.StartsWith("art", StringComparison.Ordinal) || texto.Ocr.GetValueOrDefault(p + 1) is not { } ordinal)
            return n;
        alternativa = ordinal;
        return TextoPesquisa.Localizar(TextoPesquisa.ChaveBusca(ordinal), chave).Count();
    }

    public IReadOnlySet<string> LeisComTexto(string filtro)
    {
        var termo = TextoPesquisa.ChaveBusca(filtro);
        return itens.Where(i => termo.Length > 0 && Enumerable.Range(0, i.Texto.Normalizados.Length).Any(p => Contar(i.Texto, p, termo, out _) > 0))
            .Select(i => i.Anexo.Id).ToHashSet(StringComparer.Ordinal);
    }
    /// <summary>Para a lista de leis filtrada pelo conteúdo: por lei, os trechos das primeiras <paramref name="porLei"/> páginas com o termo
    /// e o total de páginas com ocorrência. Termo normalizado com menos de 2 caracteres ⇒ vazio.</summary>
    public IReadOnlyDictionary<string, TrechosDaLei> TrechosPorLei(string filtro, int porLei = 3)
    {
        var t = TextoPesquisa.ChaveBusca(filtro ?? "");
        var saida = new Dictionary<string, TrechosDaLei>(StringComparer.Ordinal);
        if (t.Length < MinimoDoTermo) return saida;
        foreach (var item in itens)
        {
            var trechos = new List<ResultadoPesquisa>();
            var paginas = 0;
            for (var p = 0; p < item.Texto.Normalizados.Length; p++)
            {
                var n = Contar(item.Texto, p, t, out var alternativa);
                if (n == 0) continue;
                paginas++;
                if (trechos.Count < porLei) trechos.Add(Resultado(item, p, t, n, alternativa));
            }
            if (paginas > 0) saida[item.Anexo.Id] = new TrechosDaLei(trechos, paginas);
        }
        return saida;
    }

    /// <summary>Onde o termo aparece dentro de um trecho (início e tamanho, no texto original), para destacá-lo; null se não aparece.</summary>
    public static (int Inicio, int Tamanho)? TermoNoTrecho(ResultadoPesquisa resultado, string termo) =>
        TermoNoTrecho(resultado.AlternativaDoOrdinal ?? resultado.Trecho, termo);

    /// <inheritdoc cref="TermoNoTrecho(ResultadoPesquisa, string)"/>
    public static (int Inicio, int Tamanho)? TermoNoTrecho(string trecho, string termo)
    {
        var t = TextoPesquisa.ChaveBusca(termo ?? "");
        if (t.Length == 0 || string.IsNullOrEmpty(trecho)) return null;
        var alvo = TextoPesquisa.Ocorrencias(trecho, t).FirstOrDefault();
        return alvo.Tamanho > 0 ? alvo : null;
    }

    /// <summary>Termo normalizado com menos de 2 caracteres ⇒ vazio. Um resultado por página com ocorrência, na ordem esfera,
    /// título, página; no máximo <paramref name="max"/> resultados, com o total real em <see cref="Pesquisa.Total"/>.</summary>
    public Pesquisa Pesquisar(string termo, int max = 200, string? somenteAnexo = null)
    {
        var t = TextoPesquisa.ChaveBusca(termo ?? "");
        if (t.Length < MinimoDoTermo) return new Pesquisa([], 0, 0);
        var resultados = new List<ResultadoPesquisa>();
        var total = 0;
        var leis = 0;
        foreach (var item in itens)
        {
            if (somenteAnexo is not null && item.Anexo.Id != somenteAnexo) continue;
            var achou = false;
            for (var p = 0; p < item.Texto.Normalizados.Length; p++)
            {
                var n = Contar(item.Texto, p, t, out var alternativa);
                if (n == 0) continue;
                achou = true;
                total++;
                if (resultados.Count < max) resultados.Add(Resultado(item, p, t, n, alternativa));
            }
            if (achou) leis++;
        }
        return new Pesquisa(resultados, total, leis);
    }

    /// <summary>Até 160 caracteres do texto original (espaços colapsados) em volta da primeira ocorrência, com "…" onde cortou.</summary>
    static ResultadoPesquisa Resultado(Item item, int p, string termoNormalizado, int n, string? alternativa)
    {
        var texto = TextoPesquisa.ColapsarEspacos(item.Texto.Originais[p]);
        var ordinal = alternativa is null ? null : TextoPesquisa.ColapsarEspacos(alternativa);
        var (inicioAcerto, tamanho) = TextoPesquisa.Ocorrencias(ordinal ?? texto, termoNormalizado).FirstOrDefault();
        var fimAcerto = inicioAcerto + tamanho;
        int inicio, fim;
        if (fimAcerto - inicioAcerto >= TamanhoTrecho) { inicio = inicioAcerto; fim = inicio + TamanhoTrecho; }
        else
        {
            inicio = Math.Max(0, inicioAcerto - (TamanhoTrecho - (fimAcerto - inicioAcerto)) / 2);
            fim = Math.Min(texto.Length, inicio + TamanhoTrecho);
            inicio = Math.Max(0, fim - TamanhoTrecho);
        }
        // A janela não corta um par de surrogates ao meio (emoji): encolhe um caractere.
        if (inicio > 0 && inicio < texto.Length && char.IsLowSurrogate(texto[inicio])) inicio++;
        if (fim < texto.Length && char.IsLowSurrogate(texto[fim])) fim--;
        string Corte(string s) => (inicio > 0 ? Reticencias : "") + s[inicio..fim].Trim() + (fim < s.Length ? Reticencias : "");
        return new ResultadoPesquisa(item.Anexo.Id, p + 1, Corte(texto), n)
        {
            Ocr = item.Texto.Ocr.ContainsKey(p + 1),
            AlternativaDoOrdinal = ordinal is null ? null : Corte(ordinal)
        };
    }
}
