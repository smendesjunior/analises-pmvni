using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Resultado de uma leitura de pastas: os itens achados e os avisos (pasta ou arquivo ilegível não derruba a leitura).</summary>
public sealed record Leitura<T>(IReadOnlyList<T> Itens, IReadOnlyList<string> Avisos);

public sealed record Processo(string Pasta, string NomePasta, int? Numero, int? Ano, string? Requerente)
{
    public string? Identificador { get; init; }
    public string? Protocolo => Ano is { } ano && (Identificador ?? Numero?.ToString("D4", CultureInfo.InvariantCulture)) is { } id
        ? $"{id}/{ano}" : null;
}

public sealed record ArquivoEncontrado(string Caminho, string Relativo, long Tamanho, DateTime AlteradoUtc);

public sealed record AvisoDescoberta(string Caminho, string Tipo, string Motivo)
{
    public static AvisoDescoberta DaFalha(string caminho, Exception erro) =>
        new(caminho, erro is FileNotFoundException or DirectoryNotFoundException ? "ausente" : "inacessivel", erro.Message);
}

public enum TipoRelatorio { Pacote, AnaliseIa }

public sealed record RelatorioEncontrado(string Caminho, TipoRelatorio Tipo, DateTime AlteradoUtc);

public enum TipoDespacho { Correcao, Aprovacao, NaoIdentificado, Entrega, Devolucao, Generico }

public sealed record Despacho(string Pasta, int Numero, DateOnly Data, TipoDespacho Tipo, IReadOnlyList<string> Arquivos, Processo? Processo);

public sealed record DetalheProcesso(
    Processo Processo,
    IReadOnlyList<RelatorioEncontrado> Relatorios,
    IReadOnlyList<Despacho> Despachos,
    IReadOnlyList<ArquivoEncontrado> Projeto,
    IReadOnlyList<ArquivoEncontrado> Documentos,
    IReadOnlyList<string> Avisos);

/// <summary>Leitura das pastas de processos (<c>&lt;raiz&gt;\&lt;ano&gt;\&lt;nº&gt; - &lt;ano&gt; - &lt;requerente&gt;</c>). Só lê: nunca move, renomeia nem apaga.
/// Tudo síncrono, para rodar em <c>Task.Run</c>; o cancelamento lança <see cref="OperationCanceledException"/>.</summary>
public static class Processos
{
    const int NiveisMaximos = 3;

    // 2026-11-28 (auditoria LIB-15): só algarismos ASCII (o \d do .NET aceita "٢٠٢٦", e o int.Parse lançava e parava a lista inteira).
    static readonly Regex PastaAno = new(@"^[0-9]{4}$", RegexOptions.CultureInvariant);
    static readonly Regex NomeProcesso = new(@"^\s*(?:FINALIZADO\s*-\s*)?(?:PROCC?(?:\s*\.\s*|\s+|(?=\d)))?(?<num>[\p{L}\p{Nd}][\p{L}\p{Nd}._-]*)\s*[-_/]\s*(?<ano>[0-9]{4})\s*-\s*(?<req>\S.*)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    // Só algarismos ASCII: o \d aceitava "٠١" e o int.Parse do número lançava FormatException (fora do catch) e parava o detalhe.
    static readonly Regex NomeDespacho = Etapas.ComData;
    static readonly string[] ExtensoesDespacho = { ".docx", ".doc", ".pdf" };

    static bool Ilegivel(Exception e) => e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    /// <summary>Link de verdade: link simbólico ou junção (<see cref="FileSystemInfo.LinkTarget"/> preenchido). Um ponto de reparse qualquer
    /// NÃO basta: os marcadores de arquivo só-na-nuvem do OneDrive (Files On-Demand) também têm o atributo ReparsePoint, mas são arquivos e
    /// pastas comuns e precisam ser lidos. Se não der para saber, trata como link (o app só lê, então recusar é o lado seguro).</summary>
    internal static bool EhLink(string caminho)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(caminho) ? new DirectoryInfo(caminho) : new FileInfo(caminho);
            return info.LinkTarget is not null;
        }
        catch (Exception e) when (Ilegivel(e)) { return true; }
    }

    // Os atributos de uma entrada enumerada já vieram do diretório. Só um ponto
    // de reanálise exige consultar o destino do link ou distinguir o OneDrive.
    static bool EhLink(FileSystemInfo entrada) =>
        (entrada.Attributes & FileAttributes.ReparsePoint) != 0 && entrada.LinkTarget is not null;

    public static Leitura<Processo> Listar(string raiz, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var avisos = new List<string>();
        if (!Directory.Exists(raiz))
            return new Leitura<Processo>(Array.Empty<Processo>(), new[] { $"A pasta de processos não foi encontrada: {raiz}" });

        var achados = new List<(int AnoPasta, Processo P)>();
        try
        {
            foreach (var ano in new DirectoryInfo(raiz).EnumerateDirectories())
            {
                ct.ThrowIfCancellationRequested();
                var nomeAno = ano.Name;
                if (!PastaAno.IsMatch(nomeAno)
                    || !int.TryParse(nomeAno, NumberStyles.None, CultureInfo.InvariantCulture, out var anoPasta)) continue;
                var pastaAno = Path.Combine(raiz, nomeAno);
                try
                {
                    if (EhLink(ano)) continue;
                    foreach (var dir in ano.EnumerateDirectories())
                    {
                        ct.ThrowIfCancellationRequested();
                        var pasta = Path.Combine(pastaAno, dir.Name);
                        // 2026-11-28 (auditoria LIB-16): uma pasta que não dá para ler (o PMVNI-ID preso, um link quebrado) só sai ela da
                        // lista, com aviso; antes derrubava o resto do ano.
                        try
                        {
                            if (EhLink(dir)) continue;
                            achados.Add((anoPasta, InterpretarNome(pasta, dir.Name, nomeAno)));
                        }
                        catch (Exception e) when (Ilegivel(e))
                        {
                            avisos.Add($"A pasta {pasta} não pôde ser lida: {e.Message}");
                        }
                    }
                }
                catch (Exception e) when (Ilegivel(e))
                {
                    avisos.Add($"A pasta {pastaAno} não pôde ser lida: {e.Message}");
                }
            }
        }
        catch (Exception e) when (Ilegivel(e))
        {
            avisos.Add($"A pasta {raiz} não pôde ser lida: {e.Message}");
        }

        var itens = achados
            .OrderByDescending(a => a.AnoPasta)
            .ThenBy(a => a.P.Numero is null ? 1 : 0)
            .ThenByDescending(a => a.P.Numero ?? 0)
            .ThenBy(a => a.P.NomePasta, StringComparer.OrdinalIgnoreCase)
            .Select(a => a.P)
            .ToList();
        return new Leitura<Processo>(itens, avisos);
    }

    /// <summary>2026-11-29: o processo de uma pasta já conhecida (a avó de um relatório aberto), interpretado pelo nome como na lista.</summary>
    public static Processo DaPasta(string pasta) => Interpretar(Path.TrimEndingDirectorySeparator(Path.GetFullPath(pasta)));

    public static Processo Interpretar(string pasta)
    {
        return InterpretarNome(pasta, Path.GetFileName(pasta), Path.GetFileName(Path.GetDirectoryName(pasta)));
    }

    // Para diretórios remotos, só a forma estruturada identifica o processo sem ambiguidade.
    // Não consulte marcadores locais nem tente adivinhar o número a partir do requerente.
    public static (string Identificador, int Ano, string Requerente)? IdentificarNomeEstruturado(string nome)
    {
        var m = NomeProcesso.Match(nome);
        return m.Success ? (m.Groups["num"].Value, int.Parse(m.Groups["ano"].Value, CultureInfo.InvariantCulture),
            m.Groups["req"].Value.Trim()) : null;
    }

    internal static Processo InterpretarNome(string pasta, string nome, string? anoPasta)
    {
        var m = NomeProcesso.Match(nome);
        if (!m.Success)
        {
            var livre = Regex.Replace(nome, @"^\s*FINALIZADO\s*-\s*", "", RegexOptions.IgnoreCase);
            const string numeroEmTexto = @"(?<num>[0-9]{1,3}(?:\.[0-9]{3})+|[0-9]+)";
            var par = Regex.Match(livre, @"(?<![\w.])(?:(?<ano>(?:19|20)\d{2})\s*[-_/]\s*" + numeroEmTexto + "|" + numeroEmTexto +
                @"\s*(?:[-_/]|\s)\s*(?<ano>(?:19|20)\d{2}|\d{2}))(?![\w.])");
            if (!par.Success)
                par = Regex.Match(livre, @"(?:^|(?<=-))\s*" + numeroEmTexto + @"\s*$|^\s*" + numeroEmTexto + @"\s*-");
            // Um número longo e isolado também pode aparecer entre palavras. Um ano ou um algarismo do nome comercial não basta.
            if (!par.Success)
            {
                var candidatos = Regex.Matches(livre, @"(?<![\w.])" + numeroEmTexto + @"(?![\w.])")
                    .Where(c => c.Value.Length >= 4 && ProtocoloProcesso.NumeroDe(c.Value) is < 1900 or > 2099).ToList();
                if (candidatos.Count == 1) par = candidatos[0];
            }
            var idLivre = par.Groups["num"].Success ? par.Groups["num"].Value : par.Value;
            var anoLivre = par.Groups["ano"].Value;
            if (ProtocoloProcesso.NumeroDe(idLivre) is not { } numeroLivre || anoLivre.Length == 0 && numeroLivre is >= 1900 and <= 2099)
                return new Processo(pasta, nome, null, null, null);
            if (anoLivre.Length == 0) anoLivre = anoPasta ?? "";
            else if (anoLivre.Length == 2) anoLivre = (anoPasta?.Length == 4 ? anoPasta[..2] : "20") + anoLivre;
            var antes = Regex.Replace(livre[..par.Index], @"\b(?:processo|proc\.?)\s*(?:n[º°o]\.?\s*)?$", "", RegexOptions.IgnoreCase);
            var requerente = string.Join(" ", new[] { antes, livre[(par.Index + par.Length)..] }
                .Select(p => p.Trim(' ', '-', '_', '(', ')')).Where(p => p.Length > 0));
            return new Processo(pasta, nome, numeroLivre, int.TryParse(anoLivre, out var ano) ? ano : null,
                requerente.Length == 0 ? null : requerente) { Identificador = idLivre };
        }
        var id = m.Groups["num"].Value;
        if (id.StartsWith("PMVNI-ID-", StringComparison.Ordinal))
        {
            var arquivo = Path.Combine(pasta, CriacaoProcesso.ArquivoIdentificador);
            // 2026-11-28 (auditoria LIB-16): o arquivo preso ou ilegível não tira o processo da lista; fica o identificador do nome da pasta.
            try
            {
                if (!File.Exists(arquivo)) arquivo = Path.Combine(pasta, CriacaoProcesso.ArquivoIdentificador.ToLowerInvariant());
                if (File.Exists(arquivo) && !EhLink(arquivo))
                {
                    var original = File.ReadAllText(arquivo);
                    if (CriacaoProcesso.ComponenteDaPasta(original) == id) id = original;
                }
            }
            catch (Exception e) when (Ilegivel(e)) { }
        }
        int? numero = ProtocoloProcesso.NumeroDe(id);
        return new Processo(pasta, nome, numero, int.Parse(m.Groups["ano"].Value, CultureInfo.InvariantCulture), m.Groups["req"].Value.Trim())
        { Identificador = id };
    }

    /// <summary>Minúsculas e sem acentos, para comparar o que o usuário digita.</summary>
    internal static string Normalizar(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        foreach (var c in texto.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
    }

    static readonly Regex PontoDeMilhar = new(@"(?<=\d)\.(?=\d{3}(\D|$))", RegexOptions.CultureInvariant);

    /// <summary>Termo vazio mostra tudo. 1.0.0 (correção do filtro "Filtrar por número ou requerente"): o termo é partido em palavras e
    /// TODAS precisam casar. Palavra só de dígitos casa com o número (parcial, sem zeros à esquerda: "0007" acha o 7), com o ano ("2026",
    /// "26") ou com dígitos do requerente; palavra com letras casa com o requerente ou o nome da pasta, sem acento e sem caixa. Assim
    /// "15004/2026", "15004-2026", "15.004/2026", "15004 2026", "2026", "fulano 2026" e "jose" (para JOSÉ) funcionam. O termo inteiro
    /// também vale contra o nome da pasta, para quem cola o nome dela.</summary>
    public static bool Filtrar(Processo p, string termo) => CriarFiltro(termo)(p);

    /// <summary>Prepara a pesquisa uma vez a cada edição do termo, mesmo quando há milhares de processos na lista.</summary>
    public static Func<Processo, bool> CriarFiltro(string? termo)
    {
        var t = TextoDeBusca(termo ?? "").Trim();
        if (t.Length == 0) return static _ => true;
        var palavras = Regex.Split(t, @"[^\p{L}\p{Nd}]+").Where(x => x.Length > 0).ToArray();
        return p => Filtrar(p, t, palavras);
    }

    static string TextoDeBusca(string texto) =>
        Normalizar(texto.Contains('.') ? PontoDeMilhar.Replace(texto, "") : texto);

    static bool Filtrar(Processo p, string t, string[] palavras)
    {
        var pasta = TextoDeBusca(p.NomePasta);
        if (pasta.Contains(t, StringComparison.Ordinal)) return true;
        var protocolo = TextoDeBusca(p.Protocolo ?? p.Identificador ?? p.Ano?.ToString(CultureInfo.InvariantCulture) ?? "");
        if (protocolo.Contains(t, StringComparison.Ordinal)) return true;
        if (palavras.Length == 0) return false;
        var requerente = Normalizar(p.Requerente ?? (p.Numero is null ? p.NomePasta : ""));
        var numero = p.Numero?.ToString(CultureInfo.InvariantCulture);
        foreach (var w in palavras)
        {
            if (protocolo.Contains(w, StringComparison.Ordinal) || requerente.Contains(w, StringComparison.Ordinal)) continue;
            if (w.All(char.IsAsciiDigit))
            {
                var semZeros = w.TrimStart('0');
                if (semZeros.Length == 0) semZeros = "0";
                if (numero is not null && numero.Contains(semZeros, StringComparison.Ordinal)) continue;
                if (p.Numero is not null) return false;
            }
            if (!pasta.Contains(w, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    public static DetalheProcesso Detalhar(Processo p, CancellationToken ct, string? controlesIa = null)
    {
        ct.ThrowIfCancellationRequested();
        var avisos = new List<string>();
        var relatorios = new List<RelatorioEncontrado>();

        try
        {
            // Além de RELATÓRIO NN, manter os pacotes antigos da raiz e das pastas de despacho.
            var pastasDeRelatorio = new List<string> { p.Pasta };
            foreach (var d in Directory.EnumerateDirectories(p.Pasta))
            {
                ct.ThrowIfCancellationRequested();
                if ((NomeDespacho.IsMatch(Path.GetFileName(d)) || Etapas.PastaDeRelatorio(d)) && !EhLink(d)) pastasDeRelatorio.Add(d);
            }
            foreach (var pasta in pastasDeRelatorio)
                LerRelatorios(pasta, TipoRelatorio.Pacote, "*.rpmvni", "*.pmvrel");
            var ia = controlesIa ?? Path.Combine(p.Pasta, ".pmvni-ai");
            if (Directory.Exists(ia) && !EhLink(ia))
                foreach (var revisao in Directory.EnumerateDirectories(ia))
                {
                    ct.ThrowIfCancellationRequested();
                    if (EhLink(revisao)) continue;
                    LerRelatorios(revisao, TipoRelatorio.AnaliseIa, "dados*.json", "relatorio_dados*.json");
                }
        }
        catch (Exception e) when (Ilegivel(e))
        {
            avisos.Add($"Os relatórios de {p.NomePasta} não puderam ser lidos: {e.Message}");
        }

        return new DetalheProcesso(
            p,
            relatorios.OrderByDescending(r => r.AlteradoUtc).ThenBy(r => r.Caminho, StringComparer.OrdinalIgnoreCase).ToList(),
            LerDespachos(p, avisos, ct),
            ArquivosAte3Niveis(p, "PROJETO", avisos, ct),
            ArquivosAte3Niveis(p, "DOCUMENTOS", avisos, ct),
            avisos);

        // Uma etapa que saiu da rede durante a leitura não impede mostrar as outras.
        void LerRelatorios(string pasta, TipoRelatorio tipo, string padrao, string alternativo)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var f in Directory.EnumerateFiles(pasta, padrao).Concat(Directory.EnumerateFiles(pasta, alternativo)))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!EhLink(f)) relatorios.Add(new RelatorioEncontrado(f, tipo, File.GetLastWriteTimeUtc(f)));
                }
            }
            catch (Exception e) when (Ilegivel(e))
            {
                avisos.Add($"Os relatórios de {Path.GetFileName(pasta)} não puderam ser lidos. {MensagensDeErro.Traduzir(e)}.");
            }
        }
    }

    static bool TemRelatorio(string pasta)
    {
        try { return Directory.EnumerateFiles(pasta, "*.rpmvni").Any() || Directory.EnumerateFiles(pasta, "*.pmvrel").Any(); }
        catch (Exception e) when (Ilegivel(e)) { return false; }
    }

    internal static List<Despacho> LerDespachos(Processo p, List<string> avisos, CancellationToken ct)
    {
        var lista = new List<Despacho>();
        try
        {
            foreach (var pasta in Directory.EnumerateDirectories(p.Pasta))
            {
                ct.ThrowIfCancellationRequested();
                var m = NomeDespacho.Match(Path.GetFileName(pasta));
                if (!m.Success || EhLink(pasta)) continue;
                if (!DateOnly.TryParseExact(m.Groups["data"].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
                {
                    avisos.Add($"A data da pasta {Path.GetFileName(pasta)} não é válida.");
                    continue;
                }
                var arquivos = new List<string>();
                try
                {
                    foreach (var f in Directory.EnumerateFiles(pasta))
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal)
                            && ExtensoesDespacho.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase) && !EhLink(f))
                            arquivos.Add(f);
                    }
                }
                catch (Exception e) when (Ilegivel(e))
                {
                    avisos.Add($"A pasta {Path.GetFileName(pasta)} não pôde ser lida: {e.Message}");
                }
                arquivos.Sort(StringComparer.OrdinalIgnoreCase);
                // A pasta da etapa que até agora só tem o relatório (o .rpmvni importado, 2026-11-16) ainda não é um despacho.
                if (arquivos.Count == 0 && TemRelatorio(pasta)) continue;
                lista.Add(new Despacho(pasta, int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture), data, TipoPeloNome(arquivos), arquivos, p));
            }
        }
        catch (Exception e) when (Ilegivel(e))
        {
            avisos.Add($"Os despachos de {p.NomePasta} não puderam ser lidos: {e.Message}");
        }
        return lista.OrderByDescending(d => d.Data).ThenByDescending(d => d.Numero).ToList();
    }

    static TipoDespacho TipoPeloNome(IEnumerable<string> arquivos)
    {
        var nomes = arquivos.Select(a => Normalizar(Path.GetFileName(a)).Replace('_', ' ')).ToList();
        if (nomes.Any(n => n.Contains("correcao", StringComparison.Ordinal))) return TipoDespacho.Correcao;
        if (nomes.Any(n => n.Contains("aprovacao", StringComparison.Ordinal))) return TipoDespacho.Aprovacao;
        if (nomes.Any(n => n.StartsWith("despacho retirada", StringComparison.Ordinal))) return TipoDespacho.Entrega;
        if (nomes.Any(n => n.StartsWith("despacho devolucao", StringComparison.Ordinal))) return TipoDespacho.Devolucao;
        if (nomes.Any(n => n.StartsWith("despacho uso geral", StringComparison.Ordinal))) return TipoDespacho.Generico;
        return TipoDespacho.NaoIdentificado;
    }

    // Os documentos de trabalho (sondagem, laudo ambiental etc.) podem trazer "relatório"
    // no nome. Só reserve para o histórico os padrões de saída do Editor.
    static bool DocumentoEmitido(string nome) =>
        Regex.IsMatch(nome, @"^(?:despacho|parecer[ -]+tecnico)\b|^relatorio(?:$|[ -]+(?:de[ -]+analise|pmvni|[0-9]+)\b)");

    static bool PastaDeTrabalho(string caminho)
    {
        var nome = Normalizar(Path.GetFileName(caminho)).Replace('_', ' ').Trim();
        return !nome.StartsWith('.') && !DocumentoEmitido(nome) &&
            nome is not ("historico" or "backup" or "temp" or "temporarios" or "pycache" or "saida ia" or
                "local-cache" or "relatorios" or "despachos" or "relatorios de analise");
    }

    static bool ArquivoDeTrabalho(string caminho)
    {
        var nome = Path.GetFileName(caminho);
        return !nome.StartsWith('.') && Path.GetExtension(nome).ToLowerInvariant() is not (".rpmvni" or ".pmvrel") &&
            !DocumentoEmitido(Normalizar(Path.GetFileNameWithoutExtension(nome)).Replace('_', ' ').Trim());
    }

    /// <summary>O painel lista também arquivos antigos. Para preencher campos, usar só as peças de trabalho.</summary>
    public static bool PecaAtual(ArquivoEncontrado arquivo) =>
        ArquivoDeTrabalho(arquivo.Caminho) && (Path.GetDirectoryName(arquivo.Relativo) ?? "")
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries).All(PastaDeTrabalho);

    /// <summary>Evidências no processo e em até três subpastas. Inclui as rodadas de IA da raiz e ignora cópias e atalhos.</summary>
    public static IReadOnlyList<ArquivoEncontrado> ConsultasDoProcesso(string pasta, IReadOnlySet<string> nomes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var p = DaPasta(pasta);
        var ia = Path.Combine(p.Pasta, ".pmvni-ai");
        return ArquivosAte3Niveis(p, "", [], ct, dir => PastaDeTrabalho(dir) || string.Equals(ia, dir, StringComparison.OrdinalIgnoreCase),
            arquivo => nomes.Contains(Path.GetFileName(arquivo)), profundidade: 4);
    }

    // Mesmas cinco categorias do registro ANEXOS.JSON e da seleção do kit.
    public static IReadOnlyList<ArquivoEncontrado> PecasParaAnalise(Processo processo, IReadOnlySet<string> atendidas, CancellationToken ct,
        Action<AvisoDescoberta>? aoFalhar = null)
    {
        var avisos = new List<string>();
        if (atendidas.Count == 0)
            return ArquivosAte3Niveis(processo, "PROJETO", avisos, ct, PastaDeTrabalho, ArquivoDeTrabalho, aoFalhar: aoFalhar)
                .Concat(ArquivosAte3Niveis(processo, "DOCUMENTOS", avisos, ct, PastaDeTrabalho, ArquivoDeTrabalho, aoFalhar: aoFalhar)).ToList();
        if (atendidas.IsSupersetOf(["projetos", "bci", "art_rrt", "escritura_certidao", "outros_documentos"]))
            return [];

        return ArquivosAte3Niveis(processo, "", avisos, ct,
            sub =>
            {
                if (!PastaDeTrabalho(sub)) return false;
                var categoria = CategoriaDaPasta(Path.GetRelativePath(processo.Pasta, sub));
                return categoria is null || !atendidas.Contains(categoria);
            },
            arquivo =>
            {
                var relativo = Path.GetRelativePath(processo.Pasta, arquivo);
                return ArquivoDeTrabalho(arquivo) && !atendidas.Contains(CategoriaDoArquivo(relativo));
            }, int.MaxValue, aoFalhar);
    }

    /// <summary>Despacho ou relatório anterior que a reanálise precisa consultar como referência.
    /// Segue os critérios de ultimo_emitido do kit e só examina a raiz e as pastas de documentos emitidos.</summary>
    public static string? UltimoEmitido(string raiz, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var candidatos = new List<(DateOnly Data, bool Despacho, bool Pdf, DateTime Alterado, string Caminho)>();
        var pastas = Directory.EnumerateDirectories(raiz, "DESPACH*").Concat(Directory.EnumerateDirectories(raiz, "RELAT*"))
            .Where(p => Regex.IsMatch(Normalizar(Path.GetFileName(p)), @"^(despachos?|relatorios?)(\b|_)") && !EhLink(p));
        foreach (var pasta in pastas.Prepend(raiz))
        {
            ct.ThrowIfCancellationRequested();
            var dataPasta = Regex.Match(Path.GetFileName(pasta).Replace('_', ' '), @"\b20[0-9]{2}-[0-9]{2}-[0-9]{2}\b").Value;
            var arquivos = pasta == raiz
                ? new[] { "DESPACH*", "RELAT*", "PARECER*" }.SelectMany(prefixo => Directory.EnumerateFiles(pasta, prefixo))
                : Directory.EnumerateFiles(pasta);
            foreach (var p in arquivos)
            {
                ct.ThrowIfCancellationRequested();
                var ext = Path.GetExtension(p).ToLowerInvariant();
                if (ext is not (".pdf" or ".docx")) continue;
                var stem = Normalizar(Path.GetFileNameWithoutExtension(p));
                var nome = stem.Replace('_', ' ');
                if (nome.StartsWith('.') || nome.StartsWith('~') || Regex.IsMatch(nome, @"\b(minuta|rascunho|modelo)\b")) continue;
                if (!DocumentoEmitido(nome) && (pasta == raiz ||
                    !Regex.IsMatch(nome, @"^relatorio\b") && stem != Normalizar(Path.GetFileName(raiz)))) continue;
                if (EhLink(p)) continue;
                var alterado = File.GetLastWriteTimeUtc(p);
                if (!DateOnly.TryParseExact(dataPasta, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var data))
                    data = DateOnly.FromDateTime(alterado.ToLocalTime());
                candidatos.Add((data, nome.StartsWith("despacho", StringComparison.Ordinal), ext == ".pdf", alterado, p));
            }
        }
        return candidatos.OrderByDescending(c => c.Data).ThenByDescending(c => c.Despacho)
            .ThenByDescending(c => c.Pdf).ThenByDescending(c => c.Alterado)
            .ThenByDescending(c => Path.GetFileName(c.Caminho), StringComparer.OrdinalIgnoreCase)
            .Select(c => c.Caminho).FirstOrDefault();
    }

    static string? CategoriaDaPasta(string relativo)
    {
        string anterior = "";
        foreach (var parte in relativo.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            var nome = Regex.Replace(Normalizar(parte), "[^a-z0-9]+", " ").Trim();
            if (nome is "projeto" or "projetos") return "projetos";
            if (nome == "documentos de protocolo") return "outros_documentos";
            if (anterior == "documentos")
            {
                var categoria = nome switch {
                    "bci" => "bci", "art rrt" => "art_rrt",
                    "escritura ou certidao de inteiro teor" => "escritura_certidao",
                    "outros documentos" => "outros_documentos", _ => null
                };
                if (categoria is not null) return categoria;
            }
            anterior = nome;
        }
        return null;
    }

    public static HashSet<string> CategoriasAtendidas(IReadOnlyList<ArquivoArquivado> anexos)
    {
        // Registros inteiramente anteriores às categorias conservam a busca original.
        if (!anexos.Any(a => a.Categoria is not null)) return [];
        return anexos.Select(a => a.Categoria ?? CategoriaDoArquivo(a.Relativo)).ToHashSet(StringComparer.Ordinal);
    }

    public static string CategoriaDoArquivo(string relativo)
    {
        var pasta = Path.GetDirectoryName(relativo) ?? "";
        if (CategoriaDaPasta(pasta) is { } categoria) return categoria;
        var termos = Regex.Replace(Normalizar(relativo), "[^a-z0-9]+", " ");
        if (Regex.IsMatch(termos, @"\b(bci|boletim (de (cadastro|informacoes)|cadastral)|espelho cadastral)\b")) return "bci";
        if (Regex.IsMatch(termos, @"\b(art|rrt|(anotacao|registro) de responsabilidade tecnica)\b")) return "art_rrt";
        if (Regex.IsMatch(termos, @"\b(escritura|matricula|inteiro teor)\b")) return "escritura_certidao";
        if (!pasta.Split(Path.DirectorySeparatorChar).Contains("DOCUMENTOS", StringComparer.OrdinalIgnoreCase)
            && Regex.IsMatch(termos, @"\b(prancha|projeto|planta)\b")) return "projetos";
        return "outros_documentos";
    }

    /// <summary>Arquivos de <c>PROJETO</c> ou <c>DOCUMENTOS</c>: até 3 níveis (a própria pasta e duas de subpastas), por nome; links ignorados.</summary>
    static List<ArquivoEncontrado> ArquivosAte3Niveis(Processo p, string nome, List<string> avisos, CancellationToken ct,
        Func<string, bool>? entrar = null, Func<string, bool>? incluir = null, int profundidade = NiveisMaximos,
        Action<AvisoDescoberta>? aoFalhar = null)
    {
        var lista = new List<ArquivoEncontrado>();
        var pasta = Path.Combine(p.Pasta, nome);
        if (aoFalhar is null)
        {
            if (!Directory.Exists(pasta) || EhLink(pasta)) return lista;
        }
        else
        {
            try
            {
                // Directory.Exists também retorna false para falta de permissão e falhas de rede.
                var atributos = File.GetAttributes(pasta);
                if ((atributos & FileAttributes.Directory) == 0) throw new IOException("O caminho da pasta contém um arquivo.");
                if ((atributos & FileAttributes.ReparsePoint) != 0 && new DirectoryInfo(pasta).LinkTarget is not null) return lista;
            }
            catch (Exception e) when (nome.Length > 0 && e is FileNotFoundException or DirectoryNotFoundException)
            {
                // PROJETO e DOCUMENTOS são opcionais quando a raiz permanece acessível.
                try { _ = File.GetAttributes(p.Pasta); }
                catch (Exception falha) when (Ilegivel(falha)) { aoFalhar(AvisoDescoberta.DaFalha(p.Pasta, falha)); }
                return lista;
            }
            catch (Exception e) when (Ilegivel(e))
            {
                aoFalhar(AvisoDescoberta.DaFalha(pasta, e));
                return lista;
            }
        }
        // A enumeração já entrega atributos, data e tamanho. Evite consultar a rede
        // outra vez para cada arquivo e não mantenha as subpastas abertas ao descer.
        var fila = new Stack<(string Dir, int Nivel)>();
        fila.Push((pasta, 1));
        while (fila.TryPop(out var atual))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                foreach (var entrada in new DirectoryInfo(atual.Dir).EnumerateFileSystemInfos())
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (EhLink(entrada)) continue;
                        var caminho = entrada.FullName;
                        if (entrada is DirectoryInfo)
                        {
                            if (atual.Nivel < profundidade && entrar?.Invoke(caminho) != false)
                                fila.Push((caminho, atual.Nivel + 1));
                        }
                        else if (entrada is FileInfo f && incluir?.Invoke(caminho) != false)
                            lista.Add(new ArquivoEncontrado(caminho, Path.GetRelativePath(p.Pasta, caminho), f.Length, f.LastWriteTimeUtc));
                    }
                    catch (Exception e) when (Ilegivel(e))
                    {
                        avisos.Add($"Não foi possível ler {entrada.FullName}: {e.Message}");
                        aoFalhar?.Invoke(AvisoDescoberta.DaFalha(entrada.FullName, e));
                    }
                }
            }
            catch (Exception e) when (Ilegivel(e))
            {
                avisos.Add($"A pasta {atual.Dir} não pôde ser lida: {e.Message}");
                aoFalhar?.Invoke(AvisoDescoberta.DaFalha(atual.Dir, e));
            }
        }
        return lista.OrderBy(a => a.Relativo, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Calcula o caminho sem ocupar a etapa enquanto a análise ainda não foi validada.</summary>
    public static string DestinoImportacao(Processo p, string? processoDaCapa, DateOnly hoje)
    {
        var (numero, ano) = p.Numero is not null && p.Ano is not null ? (p.Numero, p.Ano) : NomesArquivo.DoProcessoDaCapa(processoDaCapa);
        var etapa = Etapas.SugerirPastaRelatorio(p.Pasta, hoje);
        return NomesArquivo.Livre(etapa, NomesArquivo.Importacao(numero, ano));
    }

    public static void PrepararPastaImportacao(string destino) =>
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destino))!);

    /// <summary>Calcula o nome livre e cria a pasta RELATÓRIO da data para uma entrega já validada.</summary>
    public static string NomeImportacao(Processo p, string? processoDaCapa, DateOnly hoje)
    {
        var destino = DestinoImportacao(p, processoDaCapa, hoje);
        PrepararPastaImportacao(destino);
        return destino;
    }
}
