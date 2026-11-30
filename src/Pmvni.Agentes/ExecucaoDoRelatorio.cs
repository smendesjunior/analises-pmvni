using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

/// <summary>2026-11-29 (Reauditar): a execução da análise com IA que gerou um relatório aberto. <paramref name="Registro"/>: a pasta do
/// <c>execucao.json</c> no processo; <paramref name="Pasta"/>: a pasta da execução (<c>pasta_de_trabalho</c>) com a cópia do plugin e os
/// registros dos grupos; <paramref name="Provedor"/>: o plugin que fez a análise.</summary>
public sealed record ExecucaoDoRelatorio(Processo Processo, string Registro, string Pasta, Provedor Provedor)
{
    /// <summary>A execução do relatório <paramref name="relatorio"/> (um <c>.rpmvni</c> dentro de <c>&lt;processo&gt;\&lt;etapa&gt;\</c>): o
    /// manifesto não guarda a pasta da execução, então ela vem dos registros do processo, pelo relatório publicado (<c>pmvrel</c>/<c>document</c>,
    /// os de reauditorias anteriores) ou pelo recibo de publicação da pasta da execução. Só vale uma pasta que ainda existe e tem os registros
    /// da auditoria (<see cref="OrquestradorAnalise.MotivoSemReauditoria"/>); null se nenhuma.</summary>
    public static ExecucaoDoRelatorio? Localizar(string relatorio)
    {
        string arquivo, pastaProcesso;
        try
        {
            arquivo = Path.GetFullPath(relatorio);
            pastaProcesso = Path.GetDirectoryName(Path.GetDirectoryName(arquivo) ?? "") ?? "";
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        if (pastaProcesso.Length == 0 || !Directory.Exists(pastaProcesso)) return null;
        IReadOnlyList<string> registros;
        try { registros = ControlesDoProcesso.Registros(pastaProcesso).OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        foreach (var registro in registros)
        {
            try
            {
                if (JsonNode.Parse(RegistroExecucao.LerTextoDaExecucao(registro)) is not JsonObject j) continue;
                if (OrquestradorAnalise.ProvedorDoRegistro(registro) is not { } provedor) continue;
                if (Texto(j["pasta_de_trabalho"]) is not { } pasta || OrquestradorAnalise.MotivoSemReauditoria(pasta) is not null) continue;
                if (!Publicados(j, pasta).Any(p => Mesmo(p, arquivo))) continue;
                return new(Processos.DaPasta(pastaProcesso), registro, Path.GetFullPath(pasta), provedor);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                or ArgumentException or NotSupportedException) { }
        }
        return null;
    }

    static IEnumerable<string> Publicados(JsonObject j, string pasta)
    {
        foreach (var campo in new[] { "pmvrel", "document" })
            if (Texto(j[campo]) is { } p) yield return p;
        if (j["reauditorias"] is JsonArray reauditorias)
            foreach (var r in reauditorias.OfType<JsonObject>())
                foreach (var campo in new[] { "relatorio_original", "relatorio" })
                    if (Texto(r[campo]) is { } p) yield return p;
        var recibo = Path.Combine(pasta, "relatorio.rpmvni.publicacao.json");
        if (File.Exists(recibo) && JsonNode.Parse(File.ReadAllText(recibo)) is JsonObject publicacao && Texto(publicacao["destino"]) is { } destino)
            yield return destino;
    }

    static string? Texto(JsonNode? no) => no is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    static bool Mesmo(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
