using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Dados para a lista local. A confirmação só vale para os mesmos bytes que o usuário viu na lista.</summary>
public sealed record FichaRascunho(string PastaProcesso, TipoDespacho Tipo, DateTimeOffset GravadoEm, string? Relatorio,
    string Protocolo, string Requerente, string Sha256);

public sealed record RascunhoGuardado(RascunhoDespacho.Estado Estado, FichaRascunho Ficha)
{
    public DateTimeOffset GravadoEm => Ficha.GravadoEm;
    public string? Relatorio => Ficha.Relatorio;
}

/// <summary>Uma sessão só altera a própria revisão. Redesenhar a folha e fechar sem editar preservam a data original.</summary>
internal sealed class SalvamentoRascunho(string pasta, TipoDespacho tipo, RascunhoGuardado? recuperado)
{
    string? relatorio;
    RascunhoDespacho.Estado? anterior;
    public string? Sha256 { get; private set; } = recuperado?.Ficha.Sha256;

    // A remontagem pode deixar de fora itens removidos do relatório. Só uma edição deve substituir o arquivo.
    public void Reconhecer(RascunhoDespacho r, string? pacote)
    {
        anterior = r.Salvar();
        relatorio = pacote;
    }

    public bool Salvar(string raiz, RascunhoDespacho r, string? pacote, DateTimeOffset agora)
    {
        var estado = r.Salvar();
        if (anterior is not null && estado.Igual(anterior) && string.Equals(pacote, relatorio, StringComparison.OrdinalIgnoreCase))
            return Sha256 is null ? !r.TemAlteracoes : RascunhosGuardados.Conferir(raiz, pasta, tipo, Sha256);
        if (!r.TemAlteracoes)
        {
            if (!Apagar(raiz)) return false;
        }
        else
        {
            if (!RascunhosGuardados.Atualizar(raiz, pasta, tipo, estado, pacote, agora, Sha256, out var sha)) return false;
            Sha256 = sha;
        }
        anterior = estado;
        relatorio = pacote;
        return true;
    }

    // Só após decisão explícita. A criação falha se outra janela tiver gravado uma nova revisão.
    public bool RecuperarAusente(string raiz, RascunhoDespacho r, string? pacote, DateTimeOffset agora)
    {
        var estado = r.Salvar();
        if (Sha256 is null || !RascunhosGuardados.Atualizar(raiz, pasta, tipo, estado, pacote, agora, null, out var sha))
            return false;
        Sha256 = sha;
        anterior = estado;
        relatorio = pacote;
        return true;
    }

    public bool Apagar(string raiz)
    {
        if (Sha256 is not null && !RascunhosGuardados.Remover(raiz, pasta, tipo, Sha256)) return false;
        Sha256 = null;
        anterior = null;
        return true;
    }
}

/// <summary>O despacho em edição gravado sozinho a cada revisão (2026-12-07, pedido do usuário: "gravar cada revisão do despacho
/// automaticamente, para que possamos sair da tela e voltar com as edições sempre gravadas"). Um arquivo por processo e tipo de despacho em
/// <c>&lt;dados&gt;\rascunhos-despacho</c> (fora da pasta do processo: nada vai para lá antes de "Gravar na pasta do processo"). Ao abrir de
/// novo o despacho do mesmo processo e tipo, as edições voltam por cima do relatório atual (o que saiu do relatório fica de fora; ver
/// <see cref="FluxoNovoDespacho.TransferirEdicoes"/>). O arquivo sai quando o despacho é gravado na pasta do processo ou o usuário troca as
/// edições pelo relatório.</summary>
public static class RascunhosGuardados
{
    const int Versao = 1;

    /// <summary>O arquivo do rascunho do processo (a pasta, sem diferença de maiúsculas) e do tipo.</summary>
    public static string Caminho(string raiz, string pastaProcesso, TipoDespacho tipo)
    {
        ArgumentNullException.ThrowIfNull(raiz);
        ArgumentNullException.ThrowIfNull(pastaProcesso);
        var chave = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pastaProcesso)).ToUpperInvariant() + "|" + tipo;
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(chave)))[..20];
        return Path.Combine(raiz, tipo.ToString().ToLowerInvariant() + "-" + hash + ".json");
    }

    static bool Falha(Exception e) => e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
        or FormatException or ArgumentException or NotSupportedException or OverflowException;

    // A trava só existe durante a conferência e substituição de uma revisão, inclusive entre instâncias do Editor.
    static FileStream Travar(string arquivo) => new(arquivo + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
        FileShare.None, 1, FileOptions.DeleteOnClose);

    static bool Confere(string arquivo, string? esperado)
    {
        if (!File.Exists(arquivo)) return esperado is null;
        if (esperado is null || new FileInfo(arquivo).LinkTarget is not null) return false;
        using var leitura = File.OpenRead(arquivo);
        return Convert.ToHexString(SHA256.HashData(leitura)) == esperado;
    }

    internal static bool Conferir(string raiz, string pasta, TipoDespacho tipo, string esperado)
    {
        var arquivo = Caminho(raiz, pasta, tipo);
        try
        {
            using var trava = Travar(arquivo);
            return Confere(arquivo, esperado);
        }
        catch (Exception e) when (Falha(e)) { return false; }
    }

    public static bool Gravar(string raiz, string pastaProcesso, TipoDespacho tipo, RascunhoDespacho r, string? relatorio, DateTimeOffset agora)
    {
        ArgumentNullException.ThrowIfNull(r);
        return Atualizar(raiz, pastaProcesso, tipo, r.Salvar(), relatorio, agora,
            Ler(raiz, pastaProcesso, tipo)?.Ficha.Sha256, out _);
    }

    internal static bool Atualizar(string raiz, string pastaProcesso, TipoDespacho tipo, RascunhoDespacho.Estado estado,
        string? relatorio, DateTimeOffset agora, string? esperado, out string? sha)
    {
        sha = null;
        var arquivo = Caminho(raiz, pastaProcesso, tipo);
        var tmp = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var o = new JsonObject
            {
                ["versao"] = Versao, ["processo"] = pastaProcesso, ["tipo"] = tipo.ToString(), ["relatorio"] = relatorio,
                ["gravado_em"] = agora.ToString("o", CultureInfo.InvariantCulture), ["estado"] = estado.ParaJson(),
            };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(o);
            Directory.CreateDirectory(raiz);
            using var trava = Travar(arquivo);
            if (!Confere(arquivo, esperado)) return false;
            using (var saida = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                saida.Write(bytes);
                saida.Flush(true);
            }
            File.Move(tmp, arquivo, overwrite: esperado is not null);
            sha = Convert.ToHexString(SHA256.HashData(bytes));
            return Confere(arquivo, sha);
        }
        catch (Exception e) when (Falha(e))
        {
            try { File.Delete(tmp); } catch (Exception erro) when (Falha(erro)) { }
            return false;
        }
    }

    /// <summary>O rascunho guardado; null se não há, é de outra versão ou não abre.</summary>
    public static RascunhoGuardado? Ler(string raiz, string pastaProcesso, TipoDespacho tipo) =>
        LerArquivo(raiz, Caminho(raiz, pastaProcesso, tipo));

    static RascunhoGuardado? LerArquivo(string raiz, string arquivo)
    {
        try
        {
            if (!File.Exists(arquivo) || new FileInfo(arquivo).LinkTarget is not null) return null;
            var bytes = File.ReadAllBytes(arquivo);
            // O leitor anterior aceitava a marca UTF-8. O comprovante continua cobrindo todos os bytes.
            var json = bytes.AsSpan();
            if (json.StartsWith(Encoding.UTF8.Preamble)) json = json[Encoding.UTF8.Preamble.Length..];
            if (JsonNode.Parse(json) is not JsonObject o || o["versao"]?.GetValue<int>() != Versao
                || o["processo"]?.GetValue<string>() is not { } pasta || !Path.IsPathFullyQualified(pasta)
                || !Enum.TryParse<TipoDespacho>(o["tipo"]?.GetValue<string>(), out var tipo) || !RegistroModelos.TiposEmitidos.Contains(tipo)
                || !string.Equals(Caminho(raiz, pasta, tipo), arquivo, StringComparison.OrdinalIgnoreCase)
                || o["estado"] is not JsonObject estado) return null;
            var quando = DateTimeOffset.TryParse(o["gravado_em"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : File.GetLastWriteTimeUtc(arquivo);
            var relatorio = o["relatorio"]?.GetValue<string>();
            if (string.IsNullOrEmpty(relatorio)) relatorio = null;
            if (relatorio is not null && (!Path.IsPathFullyQualified(relatorio) || FluxoNovoDespacho.TipoDoArquivoBase(relatorio) != ArquivoBase.Pacote)) return null;
            var ficha = new FichaRascunho(pasta, tipo, quando, relatorio,
                estado["protocolo"]?.GetValue<string>() ?? "", estado["requerente"]?.GetValue<string>() ?? "",
                Convert.ToHexString(SHA256.HashData(bytes)));
            return new RascunhoGuardado(RascunhoDespacho.Estado.DeJson(estado), ficha);
        }
        catch (Exception e) when (Falha(e)) { return null; }
    }

    /// <summary>Consulta apenas a pasta local, mesmo quando a rede ou a pasta do processo não está disponível.</summary>
    public static Leitura<FichaRascunho> Listar(string raiz)
    {
        var itens = new List<FichaRascunho>();
        var avisos = new List<string>();
        try
        {
            foreach (var arquivo in Directory.EnumerateFiles(raiz, "*.json", SearchOption.TopDirectoryOnly))
            {
                if (LerArquivo(raiz, arquivo) is { } lido) itens.Add(lido.Ficha);
                else avisos.Add(Path.GetFileName(arquivo));
            }
        }
        catch (DirectoryNotFoundException) { }
        catch (Exception e) when (Falha(e)) { avisos.Add(e.Message); }
        return new(itens.OrderByDescending(x => x.GravadoEm).ThenBy(x => x.PastaProcesso, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Tipo).ToList(), avisos);
    }

    public static bool Descartar(string raiz, FichaRascunho item) => Remover(raiz, item.PastaProcesso, item.Tipo, item.Sha256);

    internal static bool Remover(string raiz, string pasta, TipoDespacho tipo, string esperado)
    {
        var arquivo = Caminho(raiz, pasta, tipo);
        try
        {
            using var trava = Travar(arquivo);
            if (!Confere(arquivo, esperado)) return false;
            File.Delete(arquivo);
            return true;
        }
        catch (Exception e) when (Falha(e)) { return false; }
    }

    /// <summary>"Rascunho recuperado" com a data e a hora da última revisão gravada.</summary>
    public static string Recuperado(DateTimeOffset quando) =>
        "Edições de " + quando.ToLocalTime().ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.GetCultureInfo("pt-BR"))
        + ". Itens excluídos ou ocultos no relatório ficaram de fora.";
}
