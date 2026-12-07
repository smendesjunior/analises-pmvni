using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Um rascunho de despacho guardado: o estado das edições e quando foi gravado.</summary>
public sealed record RascunhoGuardado(RascunhoDespacho.Estado Estado, DateTimeOffset GravadoEm, string? Relatorio);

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
        var chave = Path.GetFullPath(pastaProcesso).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant() + "|" + tipo;
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(chave)))[..20];
        return Path.Combine(raiz, tipo.ToString().ToLowerInvariant() + "-" + hash + ".json");
    }

    /// <summary>Grava (sem deixar arquivo pela metade: escreve ao lado e troca). Falha de disco não interrompe a edição: devolve false.</summary>
    public static bool Gravar(string raiz, string pastaProcesso, TipoDespacho tipo, RascunhoDespacho r, string? relatorio, DateTimeOffset agora)
    {
        ArgumentNullException.ThrowIfNull(r);
        var arquivo = Caminho(raiz, pastaProcesso, tipo);
        var o = new JsonObject
        {
            ["versao"] = Versao, ["processo"] = pastaProcesso, ["tipo"] = tipo.ToString(), ["relatorio"] = relatorio,
            ["gravado_em"] = agora.ToString("o", CultureInfo.InvariantCulture), ["estado"] = r.Salvar().ParaJson(),
        };
        try
        {
            Directory.CreateDirectory(raiz);
            var tmp = arquivo + ".tmp";
            File.WriteAllText(tmp, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            File.Move(tmp, arquivo, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>O rascunho guardado; null se não há, é de outra versão ou não abre.</summary>
    public static RascunhoGuardado? Ler(string raiz, string pastaProcesso, TipoDespacho tipo)
    {
        var arquivo = Caminho(raiz, pastaProcesso, tipo);
        try
        {
            if (!File.Exists(arquivo)) return null;
            if (JsonNode.Parse(File.ReadAllText(arquivo)) is not JsonObject o || o["versao"]?.GetValue<int>() != Versao
                || o["estado"] is not JsonObject estado) return null;
            var quando = DateTimeOffset.TryParse(o["gravado_em"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : File.GetLastWriteTimeUtc(arquivo);
            return new RascunhoGuardado(RascunhoDespacho.Estado.DeJson(estado), quando, o["relatorio"]?.GetValue<string>());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException) { return null; }
    }

    public static void Apagar(string raiz, string pastaProcesso, TipoDespacho tipo)
    {
        try { File.Delete(Caminho(raiz, pastaProcesso, tipo)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>"Rascunho recuperado" com a data e a hora da última revisão gravada.</summary>
    public static string Recuperado(DateTimeOffset quando) =>
        "As edições deste despacho gravadas em " + quando.ToLocalTime().ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.GetCultureInfo("pt-BR"))
        + " voltaram. Os itens que saíram do relatório (excluídos ou ocultos) ficaram de fora.";
}
