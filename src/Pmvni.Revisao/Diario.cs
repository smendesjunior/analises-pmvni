using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Revisao;

/// <summary>O que o diário guardou: os registros, o instante do último e se o pacote ainda é o mesmo de quando o diário começou.</summary>
public sealed record Recuperacao(IReadOnlyList<RegistroHistorico> Registros, DateTimeOffset UltimoUtc, bool DaMesmaVersao)
{
    /// <summary>Os <c>N</c> que existem tanto no diário quanto no histórico do pacote mas com conteúdo diferente.
    /// <see cref="SessaoRevisao.Reaplicar"/> ignora registros com <c>N</c> já presente; quem recupera deve checar isto antes
    /// e não aplicar em silêncio um diário que diverge do pacote.</summary>
    public IReadOnlyList<int> Divergencias(IReadOnlyList<RegistroHistorico> historicoDoPacote)
    {
        ArgumentNullException.ThrowIfNull(historicoDoPacote);
        var porN = historicoDoPacote.ToLookup(r => r.N);
        var divergentes = new List<int>();
        foreach (var registro in Registros)
        {
            if (!porN.Contains(registro.N)) continue;
            var linha = HistoricoJsonl.Linha(registro);
            if (porN[registro.N].Any(r => HistoricoJsonl.Linha(r) != linha)) divergentes.Add(registro.N);
        }
        return divergentes;
    }
}

/// <summary>Diário de recuperação: um jsonl em <c>&lt;raiz&gt;\recuperacao</c>, com cabeçalho e uma linha por registro, gravado e
/// descarregado em disco a cada registro, para que uma queda não perca o trabalho não gravado no pacote.</summary>
public sealed class Diario : IDisposable
{
    private FileStream? _f;
    private readonly string _caminho;

    private Diario(string caminho, FileStream f)
    {
        _caminho = caminho;
        _f = f;
    }

    public static string CaminhoDe(string raizDados, string pacote) => Path.Combine(raizDados, "recuperacao", Hash(pacote) + ".jsonl");

    private static string Hash(string pacote) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(pacote).ToLowerInvariant()))).ToLowerInvariant();

    public static Diario Iniciar(string raizDados, string pacote, string sha256Base)
    {
        var caminho = CaminhoDe(raizDados, pacote);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        var modo = FileMode.CreateNew;
        if (File.Exists(caminho))
        {
            if (VazioOuSoCabecalho(caminho)) modo = FileMode.Truncate;
            else Arquivar(raizDados, pacote);
        }
        var f = new FileStream(ArquivoGerado.Caminho(caminho), modo, FileAccess.Write, FileShare.Read);
        var d = new Diario(caminho, f);
        try
        {
            d.Acrescentar(new JsonObject
            {
                ["tipo"] = "cabecalho",
                ["pacote"] = Path.GetFullPath(pacote),
                ["sha256_base"] = sha256Base,
                ["iniciado_utc"] = Manifesto.TextoUtc(DateTimeOffset.UtcNow),
            }.ToJsonString());
            return d;
        }
        catch { d.Dispose(); throw; }
    }

    // Ler devolve null também se houver falha de leitura ou o primeiro registro estiver
    // truncado. Só reutiliza o arquivo quando sabemos que não há trabalho a preservar.
    private static bool VazioOuSoCabecalho(string caminho)
    {
        using var f = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var leitor = new StreamReader(f, Encoding.UTF8);
        var cabecalho = false;
        while (leitor.ReadLine() is { } linha)
        {
            if (string.IsNullOrWhiteSpace(linha)) continue;
            if (cabecalho) return false;
            try
            {
                var cab = JsonFiel.Ler(Encoding.UTF8.GetBytes(linha));
                if (cab["tipo"]?.GetValue<string>() != "cabecalho" || string.IsNullOrWhiteSpace(cab["sha256_base"]?.GetValue<string>())) return false;
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException) { return false; }
            cabecalho = true;
        }
        return true;
    }

    public void Registrar(RegistroHistorico r)
    {
        ArgumentNullException.ThrowIfNull(r);
        Acrescentar(HistoricoJsonl.Linha(r));
    }

    private void Acrescentar(string linha)
    {
        if (_f is null) throw new ObjectDisposedException(nameof(Diario));
        var b = new UTF8Encoding(false).GetBytes(linha + "\n");
        _f.Write(b, 0, b.Length);
        _f.Flush(true);
    }

    /// <summary>Descarta o diário após gravar o pacote ou confirmar o descarte do rascunho.</summary>
    public void Descartar()
    {
        if (_f is not { } arquivo) return;
        // Um leitor pode impedir a exclusão no Windows. Retire os registros enquanto ainda
        // temos o arquivo aberto para escrita, antes de liberar a sessão para outra abertura.
        var vazio = false;
        try
        {
            arquivo.SetLength(0);
            arquivo.Flush(true);
            vazio = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* Ainda podemos excluir. */ }
        finally { Dispose(); }
        try { File.Delete(_caminho); }
        catch (Exception e) when (vazio && e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Fecha sem apagar (o diário fica para uma recuperação).</summary>
    public void Dispose()
    {
        _f?.Dispose();
        _f = null;
    }

    /// <summary>Lê o diário do pacote, ou null se não há ou não tem registros. Uma linha final truncada (queda no meio da escrita)
    /// é ignorada; uma linha inválida no meio encerra a leitura ali (o que vem depois não é confiável).</summary>
    public static Recuperacao? Ler(string raizDados, string pacote, string sha256Atual) =>
        Ler(raizDados, pacote, sha256Atual, out _);

    /// <summary>Informa separadamente a falha de leitura ou a primeira linha que impediu recuperar o restante.</summary>
    public static Recuperacao? Ler(string raizDados, string pacote, string sha256Atual, out string? aviso)
    {
        aviso = null;
        var caminho = CaminhoDe(raizDados, pacote);
        using var memoria = new MemoryStream();
        try
        {
            using var f = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            f.CopyTo(memoria);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            aviso = "Não foi possível ler o diário de recuperação (" + MensagensDeErro.ParaUsuario(e) + "). Confira a pasta de recuperação antes de editar.";
            return null;
        }

        // Valide os bytes de cada linha antes de decodificar. Um byte inválido não pode virar texto recuperado.
        ReadOnlySpan<byte> bytes = memoria.GetBuffer().AsSpan(0, (int)memoria.Length);
        var linhas = bytes.Split((byte)'\n');
        int numeroLinha = 0;
        do
        {
            if (!linhas.MoveNext()) return null;
            numeroLinha++;
        } while (string.IsNullOrWhiteSpace(Encoding.UTF8.GetString(bytes[linhas.Current])));
        string? sha;
        try
        {
            var cab = JsonFiel.Ler(bytes[linhas.Current].ToArray());
            sha = cab["sha256_base"]?.GetValue<string>();
            if (cab["tipo"]?.GetValue<string>() != "cabecalho" || string.IsNullOrWhiteSpace(sha)) throw new JsonException();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            aviso = "O cabeçalho do diário de recuperação está inválido. Nenhuma alteração foi aplicada.";
            return null;
        }

        var registros = new List<RegistroHistorico>();
        while (linhas.MoveNext())
        {
            numeroLinha++;
            try { registros.AddRange(HistoricoJsonl.Ler(bytes[linhas.Current].ToArray())); }
            catch (JsonException)
            {
                aviso = $"A leitura do diário parou na linha {numeroLinha}. " + (registros.Count == 0
                    ? "Nenhum registro pôde ser lido."
                    : $"O último registro legível é o de número {registros[^1].N}. Só as alterações até ele podem ser recuperadas.");
                break;
            }
        }
        if (registros.Count == 0) return null;
        return new Recuperacao(registros, registros.Max(r => r.DataUtc), string.Equals(sha, sha256Atual, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Renomeia o diário para <c>&lt;sha&gt;.orfao-aaaaMMddHHmmss.jsonl</c> (a recuperação foi recusada) e devolve o novo caminho.</summary>
    public static string Arquivar(string raizDados, string pacote)
    {
        var caminho = CaminhoDe(raizDados, pacote);
        var baseNome = Path.Combine(Path.GetDirectoryName(caminho)!,
            Path.GetFileNameWithoutExtension(caminho) + ".orfao-" + DateTime.Now.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
        // Nunca sobrescreve um órfão que já existe: acrescenta -2, -3...
        for (var n = 1; ; n++)
        {
            var novo = n == 1 ? baseNome + ".jsonl" : baseNome + "-" + n.ToString(CultureInfo.InvariantCulture) + ".jsonl";
            if (File.Exists(novo)) continue;
            try
            {
                File.Move(caminho, ArquivoGerado.Caminho(novo), false);
                // A idade do órfão (limpeza de 30 dias) conta do dia em que foi guardado, não da última gravação do diário:
                // o Move preserva a data antiga, e um diário velho guardado agora sairia na abertura seguinte.
                try { File.SetLastWriteTimeUtc(novo, DateTime.UtcNow); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                return novo;
            }
            catch (IOException) when (File.Exists(novo)) { }
        }
    }
}
