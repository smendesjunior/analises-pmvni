using System.Diagnostics;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Pmvni.Composicao;

namespace Pmvni.Revisao;

/// <summary>Um arquivo tirado de um compactado: onde ficou (pasta temporária), o caminho dentro do compactado e o nome do compactado.</summary>
public sealed record ArquivoExtraido(string Caminho, string Interno, string Compactado)
{
    // Interno é o nome adaptado ao Windows, usado na interface. A seleção não depende dos sufixos físicos.
    public string InternoOriginal { get; init; } = Interno;
    public int Ordem { get; init; }
    public string Sha256 { get; init; } = "";
    public string Chave => $"{Ordem}\0{InternoOriginal}\0{Sha256}";
    public string VersaoCompactado { get; init; } = "";
}

/// <summary>O que saiu de um compactado e os avisos (o que ficou de fora e por quê).</summary>
public sealed record ResultadoExtracao(IReadOnlyList<ArquivoExtraido> Arquivos, IReadOnlyList<string> Avisos);

/// <summary>Anexos compactados no Novo relatório (pedido do usuário, 2026-11-16: "às vezes baixamos arquivos compactados para envio"). O kit não
/// descompacta (o inventário da análise só lê os arquivos soltos), então o editor abre o .zip, o .rar ou o .7z numa pasta temporária e cada
/// arquivo de dentro vira um anexo comum, arquivado pela regra do kit (<see cref="Arquivamento"/>). O .zip pelo próprio .NET (nomes em UTF-8 ou
/// na página 850 do Windows); o .rar e o .7z pelo <c>tar.exe</c> do Windows (libarchive), convertido em fluxo. Nada sai da pasta
/// temporária, compactados dentro de compactados são abertos (até 2 níveis) e o que é lixo de sistema (__MACOSX, Thumbs.db) fica de fora.</summary>
public static class Compactados
{
    public static IReadOnlySet<string> Extensoes { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".zip", ".rar", ".7z" };

    /// <summary>Limites de um compactado (contra bomba de compressão e engano): 4 GB descompactados e 3.000 arquivos.</summary>
    public const long LimiteBytes = 4L << 30;
    public const int LimiteArquivos = 3000;
    const int ProfundidadeMaxima = 2;

    static readonly string[] PastasLixo = ["__MACOSX"];
    static readonly string[] ArquivosLixo = ["Thumbs.db", "desktop.ini", ".DS_Store"];

    public static bool EhCompactado(string caminho) => Extensoes.Contains(Path.GetExtension(caminho));

    /// <summary>A pasta temporária dos compactados abertos (<c>%TEMP%\PmvniAnexos</c>).</summary>
    public static string PastaTemporaria() => Path.Combine(Path.GetTempPath(), "PmvniAnexos");

    const string MarcaSessao = ".pmvni-sessao";

    /// <summary>Uma reserva por janela. A última extração libera a pasta se o usuário fechar durante a abertura.</summary>
    public sealed class Sessao : IDisposable
    {
        readonly FileStream reserva;
        readonly CancellationTokenSource fim = new();
        readonly object controle = new();
        readonly HashSet<ArquivoExtraido> temporarios = new(ReferenceEqualityComparer.Instance);
        bool fechada;
        int referencias = 1;

        public string Caminho { get; }

        public Sessao() : this(PastaTemporaria()) { }

        internal Sessao(string raiz)
        {
            Caminho = Path.Combine(raiz, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Caminho);
            reserva = File.Open(Path.Combine(Caminho, MarcaSessao), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        }

        public ResultadoExtracao Extrair(string compactado, CancellationToken ct)
        {
            lock (controle)
            {
                if (fechada) throw new OperationCanceledException();
                referencias++;
            }
            try
            {
                using var cancelar = CancellationTokenSource.CreateLinkedTokenSource(ct, fim.Token);
                var resultado = Compactados.Extrair(compactado, Caminho, cancelar.Token);
                lock (controle) temporarios.UnionWith(resultado.Arquivos);
                return resultado;
            }
            finally { Liberar(); }
        }

        /// <summary>Só a instância devolvida por esta sessão identifica uma cópia que pode ser descartada.</summary>
        public void Descartar(ArquivoExtraido arquivo)
        {
            lock (controle)
            {
                if (fechada || !temporarios.Remove(arquivo)) return;
                referencias++;
            }
            try { File.Delete(arquivo.Caminho); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* A sessão tenta novamente ao fechar. */ }
            finally { Liberar(); }
        }

        public void Dispose()
        {
            lock (controle)
            {
                if (fechada) return;
                fechada = true;
            }
            try { fim.Cancel(); }
            finally { Liberar(); }
        }

        void Liberar()
        {
            lock (controle) { if (--referencias != 0) return; }
            fim.Dispose();
            reserva.Dispose();
            Recolher(new DirectoryInfo(Caminho));
        }
    }

    /// <summary>Uma pasta antiga pode continuar em uso em outra janela, inclusive de outro processo.</summary>
    public static void LimparAntigos(TimeSpan idade, string? exceto = null) =>
        LimparAntigosEm(PastaTemporaria(), idade, exceto);

    internal static void LimparAntigosEm(string raiz, TimeSpan idade, string? exceto = null)
    {
        var manter = exceto is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(exceto));
        try
        {
            var baseTemporaria = new DirectoryInfo(raiz);
            if (!baseTemporaria.Exists || (baseTemporaria.Attributes & FileAttributes.ReparsePoint) != 0) return;
            var agora = DateTime.UtcNow;
            foreach (var d in baseTemporaria.EnumerateDirectories())
                if (!string.Equals(d.FullName, manter, StringComparison.OrdinalIgnoreCase) && agora - d.LastWriteTimeUtc > idade)
                    Recolher(d);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Limpeza opcional. */ }
    }

    static void Recolher(DirectoryInfo pasta)
    {
        try
        {
            if (!Guid.TryParseExact(pasta.Name, "N", out _) || (pasta.Attributes & FileAttributes.ReparsePoint) != 0) return;
            var marca = Path.Combine(pasta.FullName, MarcaSessao);
            // Testar a reserva antes de tocar no primeiro anexo. Uma exclusão recursiva pode apagar arquivos
            // mesmo quando falha ao excluir a reserva de outra instância. Pastas legadas sem marca são preservadas.
            if ((File.GetAttributes(marca) & FileAttributes.ReparsePoint) != 0) return;
            using (var reserva = File.Open(marca, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                if (reserva.Length != 0) return;
                var itens = pasta.GetFileSystemInfos();
                if (itens.Any(i => i.Name != MarcaSessao && (i is not DirectoryInfo ||
                    !Guid.TryParseExact(i.Name, "N", out _) || (i.Attributes & FileAttributes.ReparsePoint) != 0))) return;
                foreach (var extracao in itens.OfType<DirectoryInfo>()) extracao.Delete(recursive: true);
            }
            File.Delete(marca);
            pasta.Delete();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Sessão aberta ou outra limpeza em curso. */ }
    }

    /// <summary>Abre o compactado numa subpasta nova de <paramref name="pastaBase"/>. Erro que impede abrir (senha, arquivo corrompido, formato
    /// não suportado): <see cref="InvalidDataException"/> com a mensagem em português.</summary>
    public static ResultadoExtracao Extrair(string compactado, string pastaBase, CancellationToken ct) =>
        Extrair(compactado, pastaBase, LimiteBytes, LimiteArquivos, ct);

    /// <summary>Com limites menores (só os testes usam).</summary>
    internal static ResultadoExtracao Extrair(string compactado, string pastaBase, long limiteBytes, int limiteArquivos, CancellationToken ct)
    {
        var resultado = Extrair(compactado, Path.GetFileName(compactado), "", pastaBase, 0, new Orcamento(limiteBytes, limiteArquivos), ct);
        // Identifica a seleção inteira. Reabrir o mesmo caminho com peças alteradas não mistura duas remessas.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var item in resultado.Arquivos) hash.AppendData(Encoding.UTF8.GetBytes(item.Chave + "\0"));
        var versao = Convert.ToHexStringLower(hash.GetHashAndReset());
        return resultado with { Arquivos = resultado.Arquivos.Select(a => a with { VersaoCompactado = versao }).ToArray() };
    }

    /// <summary>O orçamento de um compactado e de tudo o que sai dele (2026-11-28): os bytes escritos e os arquivos tirados contam juntos em
    /// todos os níveis. Antes cada compactado de dentro começava do zero, e um .zip com vários .zip dentro passava dos 4 GB e dos 3.000
    /// arquivos. O compactado de dentro conta duas vezes (ao sair do de fora e no que sai dele): a conta erra para o lado seguro.</summary>
    sealed class Orcamento(long limiteBytes, int limiteArquivos)
    {
        public long Bytes;
        public int Arquivos;
        /// <summary>Passou do limite: o erro não vira aviso ("vai como está") num compactado de dentro; para a abertura inteira.</summary>
        public bool Estourou;
        public bool Corrompido;

        public void Somar(long bytes, int arquivos, string nomeExibido)
        {
            Bytes += bytes;
            Arquivos += arquivos;
            Conferir(Bytes, Arquivos, nomeExibido);
        }

        public void Conferir(long bytes, int arquivos, string nomeExibido)
        {
            if (bytes >= 0 && bytes <= limiteBytes && arquivos <= limiteArquivos) return;
            Estourou = true;
            throw new InvalidDataException(bytes < 0 || bytes > limiteBytes
                ? $"{nomeExibido} passa de {Tamanho(limiteBytes)} descompactado; descompacte à mão e anexe os arquivos."
                : $"{nomeExibido} tem mais de {limiteArquivos} arquivos; descompacte à mão e anexe só os do processo.");
        }

        static string Tamanho(long b) => b >= 1L << 30 && b % (1L << 30) == 0 ? $"{b >> 30} GB" : $"{b} bytes";
    }

    static ResultadoExtracao Extrair(string compactado, string nomeExibido, string prefixo, string pastaBase, int nivel, Orcamento orcamento, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var destino = Path.Combine(Path.GetFullPath(pastaBase), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destino);
        try
        {
            var resultado = ExtrairNaPasta(compactado, nomeExibido, prefixo, destino, nivel, orcamento, ct);
            ct.ThrowIfCancellationRequested();
            return resultado;
        }
        catch
        {
            // Os compactados internos ficam sob a pasta exclusiva desta tentativa. Não toca nos anexos anteriores da sessão.
            try { Directory.Delete(destino, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* LimparAntigos tenta novamente. */ }
            throw;
        }
    }

    static ResultadoExtracao ExtrairNaPasta(string compactado, string nomeExibido, string prefixo, string destino, int nivel, Orcamento orcamento, CancellationToken ct)
    {
        var avisos = new List<string>();
        var gravador = new Gravador(destino, nomeExibido, prefixo, orcamento, avisos, ct);
        if (Path.GetExtension(compactado).Equals(".zip", StringComparison.OrdinalIgnoreCase)) ExtrairZip(compactado, nomeExibido, gravador, ct);
        else ExtrairComTar(compactado, nomeExibido, gravador, ct);

        var arquivos = new List<ArquivoExtraido>();
        foreach (var item in gravador.Itens.OrderBy(a => a.Caminho, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var interno = item.Interno;
            var nome = Path.GetFileName(interno);
            if (interno.Split('/').Any(p => PastasLixo.Contains(p, StringComparer.OrdinalIgnoreCase))
                || ArquivosLixo.Contains(nome, StringComparer.OrdinalIgnoreCase) || nome.StartsWith("._", StringComparison.Ordinal))
                continue;
            if (EhCompactado(item.Caminho) && nivel + 1 < ProfundidadeMaxima)
            {
                try
                {
                    var dentro = Extrair(item.Caminho, nomeExibido, interno + "/", destino, nivel + 1, orcamento, ct);
                    arquivos.AddRange(dentro.Arquivos.Select(a => a with { InternoOriginal = item.InternoOriginal + "/" + a.InternoOriginal }));
                    avisos.AddRange(dentro.Avisos);
                    continue;
                }
                catch (InvalidDataException e) when (!orcamento.Estourou && !orcamento.Corrompido) { avisos.Add($"{nomeExibido}: {interno} não pôde ser aberto ({e.Message}); vai como está."); }
                catch (IOException e) { avisos.Add($"{nomeExibido}: {interno} não pôde ser aberto ({MensagensDeErro.Traduzir(e).TrimEnd('.')}); vai como está."); }
            }
            arquivos.Add(item);
        }
        if (arquivos.Count == 0 && nivel == 0) avisos.Add($"{nomeExibido} não tem arquivos para anexar.");
        return new ResultadoExtracao(arquivos, avisos);
    }

    // Tanto o ZIP quanto o canal do tar passam por esta única gravação. O extrator não recebe acesso ao destino.
    sealed class Gravador(string destino, string nomeExibido, string prefixo, Orcamento orcamento, List<string> avisos, CancellationToken ct)
    {
        readonly string raiz = Path.GetFullPath(destino) + Path.DirectorySeparatorChar;
        readonly Dictionary<string, int> proximos = new(StringComparer.OrdinalIgnoreCase);
        readonly byte[] buffer = new byte[128 * 1024];
        readonly DriveInfo volume = new(Path.GetPathRoot(destino)!);
        public readonly List<ArquivoExtraido> Itens = [];

        public void Gravar(string nome, Stream origem, long tamanho, DateTimeOffset data, uint? crcEsperado = null)
        {
            ct.ThrowIfCancellationRequested();
            orcamento.Somar(0, 1, nomeExibido);
            orcamento.Conferir(orcamento.Bytes + tamanho, orcamento.Arquivos, nomeExibido);
            if (tamanho < 0 || tamanho > volume.AvailableFreeSpace)
                throw new InvalidDataException($"{nomeExibido} não pôde ser aberto. Confira o espaço disponível na pasta temporária.");
            var original = nome.Replace('\\', '/').TrimStart('/');
            var relativo = NomeSeguro(original);
            var alvo = Path.GetFullPath(Path.Combine(destino, relativo));
            if (!alvo.StartsWith(raiz, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{nomeExibido} tem um caminho que sai da pasta ({nome}) e não foi aberto.");
            Directory.CreateDirectory(Path.GetDirectoryName(alvo)!);
            // Retoma no próximo sufixo livre, mesmo em pasta que distingue maiúsculas.
            var primeiro = alvo;
            var nomeArquivo = Path.GetFileName(alvo);
            var k = proximos.GetValueOrDefault(primeiro, 2);
            while (proximos.ContainsKey(alvo) || File.Exists(alvo) || Directory.Exists(alvo))
            {
                ct.ThrowIfCancellationRequested();
                alvo = Path.Combine(Path.GetDirectoryName(alvo)!, Arquivamento.NomeComSufixo(nomeArquivo, k++));
            }
            proximos[primeiro] = k;
            proximos.TryAdd(alvo, 2);
            var interno = alvo[raiz.Length..].Replace('\\', '/');
            if (relativo != original)
                avisos.Add($"{nomeExibido}: {nome} excede o tamanho permitido ou tem caracteres que o Windows não aceita em nomes. Foi extraído como {interno}.");
            if (primeiro != alvo)
                avisos.Add($"{nomeExibido}: o nome de {nome} se repete. A entrada {orcamento.Arquivos} foi extraída como {interno}. Confira as duas versões.");
            var fisico = ArquivoGerado.Caminho(alvo);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            uint crc = 0;
            using (var saida = new FileStream(fisico, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                int lidos;
                while ((lidos = origem.Read(buffer)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    orcamento.Somar(lidos, 0, nomeExibido);
                    if (saida.Position + lidos > tamanho) Invalido();
                    var trecho = buffer.AsSpan(0, lidos);
                    if (crcEsperado.HasValue) crc = Crc32.Calcular(trecho, crc);
                    hash.AppendData(trecho);
                    saida.Write(trecho);
                }
                if (saida.Length != tamanho || (crcEsperado.HasValue && crc != crcEsperado)) Invalido();
            }
            try { File.SetLastWriteTimeUtc(fisico, data.UtcDateTime); } catch (ArgumentOutOfRangeException) { }
            Itens.Add(new ArquivoExtraido(fisico, prefixo + interno, nomeExibido)
            {
                InternoOriginal = nome, Ordem = orcamento.Arquivos, Sha256 = Convert.ToHexStringLower(hash.GetHashAndReset())
            });

            void Invalido()
            {
                orcamento.Corrompido = true;
                throw new InvalidDataException($"{nomeExibido} não pôde ser aberto porque {nome} está incompleto ou corrompido.");
            }
        }
    }

    static void ExtrairZip(string zip, string nomeExibido, Gravador gravador, CancellationToken ct)
    {
        // Sem a marca de UTF-8, o Explorador do Windows grava os nomes na página 850 (OEM do Brasil).
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            using var arquivo = ZipFile.Open(zip, ZipArchiveMode.Read, Encoding.GetEncoding(850));
            foreach (var e in arquivo.Entries)
            {
                ct.ThrowIfCancellationRequested();
                if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) continue;
                using var origem = e.Open();
                gravador.Gravar(e.FullName, origem, e.Length, e.LastWriteTime, e.Crc32);
            }
        }
        catch (InvalidDataException e) when (!e.Message.StartsWith(nomeExibido, StringComparison.Ordinal))
        {
            throw new InvalidDataException(MotivoZip(nomeExibido, e), e);
        }
        catch (NotSupportedException e) { throw new InvalidDataException(MotivoZip(nomeExibido, e), e); }
    }

    static readonly HashSet<char> ProibidosNoNome = [.. Path.GetInvalidFileNameChars(), ':', '*', '?', '"', '<', '>', '|'];

    static readonly Regex NomeReservado = new(@"^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>O caminho de uma entrada do .zip com cada trecho aceito pelo Windows (2026-11-28): os caracteres proibidos (":" virava um fluxo
    /// alternativo do NTFS e o arquivo saía vazio; "?*&lt;&gt;|\"" faziam o .zip inteiro ser recusado) viram "_", os nomes reservados (CON, NUL,
    /// COM1…) ganham "_" na frente e o ponto ou o espaço no fim (que o Windows corta) vira "_". "." e ".." ficam como estão, para a conferência
    /// do caminho que sai da pasta continuar valendo.</summary>
    internal static string NomeSeguro(string caminho) => string.Join('/', caminho.Split('/').Select(t =>
    {
        if (t is "" or "." or "..") return t;
        var limpo = new string([.. t.Select(c => ProibidosNoNome.Contains(c) ? '_' : c)]);
        if (NomeReservado.IsMatch(limpo)) limpo = "_" + limpo;
        if (limpo.EndsWith('.') || limpo.EndsWith(' ')) limpo = limpo[..^1] + "_";
        return Arquivamento.NomeComSufixo(limpo, 1);
    }));

    static string MotivoZip(string nome, Exception e) =>
        e.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("criptograf", StringComparison.OrdinalIgnoreCase)
            ? $"{nome} tem senha; descompacte à mão e anexe os arquivos."
            : $"{nome} não pôde ser aberto (arquivo corrompido ou num formato que o editor não abre).";

    /// <summary>O bsdtar converte o RAR/7z para um fluxo TAR. Só o Editor grava arquivos, com a mesma cota do ZIP.</summary>
    static void ExtrairComTar(string compactado, string nomeExibido, Gravador gravador, CancellationToken ct)
    {
        var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
        if (!File.Exists(tar)) throw new InvalidDataException($"{nomeExibido}: este Windows não tem o tar.exe para abrir {Path.GetExtension(compactado)}. Descompacte à mão e anexe os arquivos.");
        var si = new ProcessStartInfo(tar) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var a in new[] { "--format", "pax", "-b", "1", "-cf", "-", "@" + Path.GetFullPath(compactado) }) si.ArgumentList.Add(a);
        using var p = ProcessoInterno.Iniciar(si);
        void Interromper()
        {
            try { p.Processo.Kill(true); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromMinutes(10));
        using var parar = limite.Token.Register(Interromper); // Também libera a leitura síncrona de um canal parado.
        var erro = LerErroAsync(p.StandardError);
        try
        {
            var fluxo = p.StandardOutput.BaseStream;
            using var leitor = new TarReader(fluxo, leaveOpen: true);
            while (leitor.GetNextEntry(copyData: false) is { } item)
            {
                limite.Token.ThrowIfCancellationRequested();
                if (item.EntryType == TarEntryType.Directory) continue;
                if (item.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                    throw new InvalidDataException($"{nomeExibido} contém um atalho ou uma entrada não suportada e não pôde ser aberto.");
                gravador.Gravar(item.Name, item.DataStream ?? Stream.Null, item.Length, item.ModificationTime);
            }
            // Consuma o preenchimento final do tar sem guardar a saída na memória.
            Span<byte> resto = stackalloc byte[1024];
            for (int total = 0, n; (n = fluxo.Read(resto)) > 0;)
                if ((total += n) > 16384 || resto[..n].ContainsAnyExcept((byte)0))
                    throw new InvalidDataException($"{nomeExibido} não pôde ser aberto. Há conteúdo após o fim do arquivo.");
            p.Processo.WaitForExitAsync(limite.Token).GetAwaiter().GetResult();
            var texto = erro.GetAwaiter().GetResult();
            limite.Token.ThrowIfCancellationRequested();
            if (p.Processo.ExitCode == 0 && texto.Length <= 8192) return;
            if (Regex.IsMatch(texto, "passphrase|password|encrypt", RegexOptions.IgnoreCase))
                throw new InvalidDataException($"{nomeExibido} tem senha. Descompacte à mão e anexe os arquivos.");
            throw new InvalidDataException($"{nomeExibido} não pôde ser aberto (arquivo corrompido ou num formato que o editor não abre).");
        }
        catch (Exception e) when (limite.IsCancellationRequested && e is OperationCanceledException or IOException or InvalidDataException)
        {
            ct.ThrowIfCancellationRequested();
            throw new InvalidDataException($"{nomeExibido} demorou demais para abrir. Descompacte à mão e anexe os arquivos.", e);
        }
        catch (Exception e) when (e is EndOfStreamException || (e is InvalidDataException or FormatException && !e.Message.StartsWith(nomeExibido, StringComparison.Ordinal)))
        {
            throw new InvalidDataException(MotivoZip(nomeExibido, e), e);
        }
        finally
        {
            if (!p.Processo.HasExited) Interromper();
            p.Processo.WaitForExit(2000);
        }

        async Task<string> LerErroAsync(StreamReader leitor)
        {
            var texto = new char[8193];
            var lidos = await leitor.ReadBlockAsync(texto.AsMemory(), CancellationToken.None).ConfigureAwait(false);
            if (lidos == texto.Length) Interromper();
            return new string(texto, 0, lidos);
        }
    }

    // ---------- destino sugerido (regra de organização do kit) ----------

    static readonly Regex Documento = new(
        @"\b(requerimento|matricula|certidao|certidoes|escritura|art|rrt|trt|procuracao|memorial|bci|espelho|cadastr\w*|iptu|rg|cpf|cnh|cnpj|contrato|declaracao|comprovante|alvara|habite\w*|documentos?|identidade|taxa|boleto|guia|oficio|carta|anuencia|licenca)\b",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>O destino que a regra do kit dá ao arquivo de um compactado: peça administrativa (requerimento, matrícula, certidão, ART/RRT,
    /// procuração, memorial, BCI…) → <see cref="DestinoAnexo.Documento"/>; o resto é projeto (<paramref name="projeto"/>: INICIAL ou a revisão).
    /// O usuário confere na linha e pode trocar, como em qualquer anexo.</summary>
    public static DestinoAnexo SugerirDestino(string interno, DestinoAnexo projeto)
    {
        var semAcento = new string(interno.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        static string Palavras(string s) => Regex.Replace(s, @"[_\-\.\s/\\]+", " ");   // "ART_projeto" vira "ART projeto": cada termo é palavra
        // O nome do arquivo manda (uma "Matrícula.pdf" dentro de PROJETO é documento); depois a pasta do compactado (PROJETO/… é projeto).
        if (Documento.IsMatch(Palavras(Path.GetFileName(semAcento)))) return DestinoAnexo.Documento;
        var tudo = Palavras(semAcento);
        if (Regex.IsMatch(tudo, @"\b(projeto|pranchas?|plantas?|arquitetonico|dwg|dxf)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return projeto;
        return Documento.IsMatch(tudo) ? DestinoAnexo.Documento : projeto;
    }
}
