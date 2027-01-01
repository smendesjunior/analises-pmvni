using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Os vereditos do analista neste computador: <c>&lt;raiz dos dados&gt;\aprendizado\vereditos\&lt;chave do relatório&gt;.json</c>, um
/// por relatório. Gravar de novo o mesmo relatório substitui o arquivo (vale o veredito mais recente); nada entra no <c>.rpmvni</c>.</summary>
public static partial class ArmazemDeVereditos
{
    public const string NomeDaPasta = "aprendizado";
    const string ArquivoDePreferencias = "preferencias.json";

    [GeneratedRegex(@"\A[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ChaveValida();

    static readonly JsonSerializerOptions Legivel = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Pasta(string raiz) => Path.Combine(raiz, NomeDaPasta, "vereditos");

    // A captura guarda a geração antes de entrar na fila. Apagar troca a geração sob a mesma
    // guarda das gravações, inclusive se ainda não havia nenhum veredito no disco.
    static string Marca(string raiz) => Path.Combine(raiz, NomeDaPasta, "geracao.txt");

    public static Guid Geracao(string raiz)
    {
        var arquivo = Marca(raiz);
        ConferirPasta(raiz, arquivo);
        try
        {
            if (Guid.TryParseExact(File.ReadAllText(arquivo), "N", out var marca) && marca != Guid.Empty) return marca;
            throw new IOException("Não foi possível conferir a geração do aprendizado.");
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return Guid.Empty; }
    }

    static T ComGuarda<T>(string raiz, Func<T> acao)
    {
        var caminho = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raiz)).ToUpperInvariant();
        var chave = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(caminho));
        using var mutex = new Mutex(false, "pmvni-aprendizado-" + Convert.ToHexString(chave));
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(10))) throw new IOException("O aprendizado está em uso em outra janela.");
        }
        catch (AbandonedMutexException) { }
        try { return acao(); }
        finally { mutex.ReleaseMutex(); }
    }

    public static bool GravarSeAtual(string raiz, VereditoDoRelatorio v, Guid geracao) => ComGuarda(raiz, () =>
    {
        if (Geracao(raiz) != geracao) return false;
        GravarAgora(raiz, v);
        return true;
    });

    internal static void ConferirPasta(string raiz, string destino)
    {
        ArgumentException.ThrowIfNullOrEmpty(raiz);
        if (Processos.EhLink(raiz) || Processos.EhLink(Path.Combine(raiz, NomeDaPasta)) || Processos.EhLink(destino))
            throw new IOException("A pasta ou o arquivo de aprendizado é um link.");
    }

    /// <summary>Grava o veredito no lugar do anterior do mesmo relatório, por arquivo temporário e troca (nunca fica um arquivo pela metade).
    /// O veredito da exportação do relatório não apaga o que a emissão do despacho registrou: o despacho e os itens que viraram exigência
    /// vêm do veredito anterior. Devolve o que ficou gravado.</summary>
    public static VereditoDoRelatorio Gravar(string raiz, VereditoDoRelatorio v) => ComGuarda(raiz, () => GravarAgora(raiz, v));

    static VereditoDoRelatorio GravarAgora(string raiz, VereditoDoRelatorio v)
    {
        ArgumentException.ThrowIfNullOrEmpty(raiz);
        ArgumentNullException.ThrowIfNull(v);
        ConferirPasta(raiz, Pasta(raiz));
        if (!ChaveValida().IsMatch(v.Relatorio)) throw new ArgumentException("Chave de relatório inválida.", nameof(v));
        using var mutex = new Mutex(false, "pmvni-veredito-" + v.Relatorio);
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(10))) throw new IOException("O veredito está sendo atualizado em outra janela.");
        }
        catch (AbandonedMutexException) { /* A troca do arquivo é atômica. Releia o estado confirmado. */ }
        try
        {
            var anterior = LerUm(raiz, v.Relatorio);
            if (anterior is not null) v = Mesclar(anterior, v);
            var pasta = Directory.CreateDirectory(Pasta(raiz)).FullName;
            EscreverTrocando(Path.Combine(pasta, v.Relatorio + ".json"), JsonSerializer.SerializeToUtf8Bytes(v.ParaJson(), Legivel));
            return v;
        }
        finally { mutex.ReleaseMutex(); }
    }

    // O instantâneo da revisão e a emissão do despacho podem chegar em ordens diferentes.
    static VereditoDoRelatorio Mesclar(VereditoDoRelatorio salvo, VereditoDoRelatorio recebido)
    {
        var atual = salvo.Em > recebido.Em ? salvo : recebido;
        var outro = ReferenceEquals(atual, salvo) ? recebido : salvo;
        if (outro.Despacho is { } despacho && (atual.Despacho is null || despacho.Em > atual.Despacho.Em))
        {
            var noDespacho = outro.Itens.Where(i => i.NoDespacho).Select(i => i.Item).ToHashSet(StringComparer.Ordinal);
            atual = atual with { Despacho = despacho, Itens = atual.Itens.Select(i => i with { NoDespacho = i.Destino != ItemDoVeredito.Removido && noDespacho.Contains(i.Item) }).ToList() };
        }
        return atual;
    }

    /// <summary>O veredito do relatório; null se não há, não se lê ou é de outro esquema.</summary>
    public static VereditoDoRelatorio? LerUm(string raiz, string relatorio)
    {
        ArgumentException.ThrowIfNullOrEmpty(raiz);
        if (relatorio is null || !ChaveValida().IsMatch(relatorio)) return null;
        try
        {
            ConferirPasta(raiz, Pasta(raiz));
            var v = LerArquivo(Path.Combine(Pasta(raiz), relatorio + ".json"));
            return v?.Relatorio == relatorio ? v : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Todos os vereditos legíveis, do mais antigo para o mais recente. Arquivo estragado ou de outro esquema fica de fora.</summary>
    public static IReadOnlyList<VereditoDoRelatorio> Ler(string raiz)
    {
        ArgumentException.ThrowIfNullOrEmpty(raiz);
        var lista = new List<VereditoDoRelatorio>();
        try
        {
            var pasta = Pasta(raiz);
            ConferirPasta(raiz, pasta);
            if (!Directory.Exists(pasta)) return lista;
            foreach (var arquivo in Directory.EnumerateFiles(pasta, "*.json").Order(StringComparer.OrdinalIgnoreCase))
                if (ChaveValida().IsMatch(Path.GetFileNameWithoutExtension(arquivo)) && LerArquivo(arquivo) is { } v
                    && v.Relatorio == Path.GetFileNameWithoutExtension(arquivo))
                    lista.Add(v);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return lista.OrderBy(v => v.Em).ThenBy(v => v.Relatorio, StringComparer.Ordinal).ToList();
    }

    /// <summary>Apaga o aprendizado deste computador. Preserva a preferência e devolve o número de vereditos apagados.</summary>
    public static int Apagar(string raiz) => ComGuarda(raiz, () =>
    {
        ArgumentException.ThrowIfNullOrEmpty(raiz);
        ConferirPasta(raiz, Pasta(raiz));
        ConferirPasta(raiz, Marca(raiz));
        Directory.CreateDirectory(Path.Combine(raiz, NomeDaPasta));
        EscreverTrocando(Marca(raiz), System.Text.Encoding.UTF8.GetBytes(Guid.NewGuid().ToString("N")));
        CentralDeConhecimento.Apagar(raiz);
        HistoricoDasRevisoes.Apagar(raiz);
        var pasta = Pasta(raiz);
        if (!Directory.Exists(pasta)) return 0;
        var apagados = 0;
        foreach (var arquivo in Directory.EnumerateFiles(pasta).ToList())
        {
            File.Delete(arquivo);
            if (arquivo.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) apagados++;
        }
        return apagados;
    });

    /// <summary>Ligado na primeira utilização. Uma preferência ilegível nunca autoriza o envio.</summary>
    public static bool UsarLicoes(string raiz)
    {
        ArgumentException.ThrowIfNullOrEmpty(raiz);
        try
        {
            var arquivo = Path.Combine(raiz, NomeDaPasta, ArquivoDePreferencias);
            ConferirPasta(raiz, arquivo);
            using var doc = JsonDocument.Parse(File.ReadAllBytes(arquivo), new JsonDocumentOptions { AllowDuplicateProperties = false });
            return doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("usar_licoes", out var v) && v.ValueKind == JsonValueKind.True;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return false; }
    }

    public static void DefinirUsarLicoes(string raiz, bool usar)
    {
        ArgumentException.ThrowIfNullOrEmpty(raiz);
        ConferirPasta(raiz, Path.Combine(raiz, NomeDaPasta, ArquivoDePreferencias));
        var pasta = Directory.CreateDirectory(Path.Combine(raiz, NomeDaPasta)).FullName;
        EscreverTrocando(Path.Combine(pasta, ArquivoDePreferencias), JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["usar_licoes"] = usar }, Legivel));
    }

    static VereditoDoRelatorio? LerArquivo(string arquivo)
    {
        try
        {
            return File.Exists(arquivo) && !Processos.EhLink(arquivo) && new FileInfo(arquivo).Length <= 8_000_000 &&
                JsonNode.Parse(File.ReadAllBytes(arquivo), documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })
                    is JsonObject o ? VereditoDoRelatorio.DeJson(o) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or ArgumentException) { return null; }
    }

    /// <summary>Escreve num arquivo temporário da mesma pasta e troca pelo destino; se a troca falhar, o temporário não fica para trás.</summary>
    internal static void EscreverTrocando(string destino, byte[] conteudo)
    {
        var temporario = destino + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporario, conteudo);
            File.Move(temporario, destino, true);
        }
        finally
        {
            try { if (File.Exists(temporario)) File.Delete(temporario); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
