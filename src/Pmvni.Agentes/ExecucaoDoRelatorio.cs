using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

/// <summary>2026-11-29 (Reauditar): a execução da análise com IA que gerou um relatório aberto. <paramref name="Registro"/>: a pasta do
/// <c>execucao.json</c> no processo; <paramref name="Pasta"/>: a pasta da execução (<c>pasta_de_trabalho</c>) com a cópia do plugin e os
/// registros dos grupos; <paramref name="Provedor"/>: o plugin que fez a análise.</summary>
public sealed record ExecucaoDoRelatorio(Processo Processo, string Registro, string Pasta, Provedor Provedor)
{
    public string OriginalSha256 { get; private init; } = "";

    // Pacote.Ler já conferiu os bytes de recebido.json contra esta parte imutável do manifesto.
    internal static string Identidade(ConteudoPacote conteudo) =>
        conteudo.Manifesto.Partes["original/recebido.json"].ToLowerInvariant();

    /// <summary>A execução do relatório <paramref name="relatorio"/> (um <c>.rpmvni</c> dentro de <c>&lt;processo&gt;\&lt;etapa&gt;\</c>): o
    /// manifesto não guarda a pasta da execução, então ela vem dos registros do processo, pelo relatório publicado (<c>pmvrel</c>/<c>document</c>,
    /// os de reauditorias anteriores) ou pelo recibo de publicação da pasta da execução. Só vale uma pasta que ainda existe e tem os registros
    /// da auditoria (<see cref="OrquestradorAnalise.MotivoSemReauditoria"/>); null se nenhuma.</summary>
    public static ExecucaoDoRelatorio? Localizar(string relatorio, string? esperado = null)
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
        PacoteAberto? aberto = null;
        ExecucaoDoRelatorio? encontrada = null;
        foreach (var registro in registros)
        {
            try
            {
                if (JsonNode.Parse(RegistroExecucao.LerTextoDaExecucao(registro)) is not JsonObject j) continue;
                if (OrquestradorAnalise.ProvedorDoRegistro(registro) is not { } provedor) continue;
                if (Texto(j["pasta_de_trabalho"]) is not { } pasta || OrquestradorAnalise.MotivoSemReauditoria(pasta) is not null) continue;
                var recibo = Path.Combine(pasta, "relatorio.rpmvni.publicacao.json");
                if (!File.Exists(recibo) || JsonNode.Parse(File.ReadAllText(recibo)) is not JsonObject publicacao ||
                    !JsonNode.DeepEquals(publicacao["concluida"], true) || Texto(publicacao["destino"]) is not { } destino ||
                    Texto(publicacao["sha256"]) is not { Length: 64 } sha || !sha.All(Uri.IsHexDigit)) continue;
                if (!Mesmo(destino, arquivo) && !Publicados(j).Any(p => Mesmo(p, arquivo))) continue;
                aberto ??= Pacote.Ler(arquivo, completarMapa: false);
                var original = Identidade(aberto.Conteudo);
                if (esperado is not null && original != esperado) return null;
                if (publicacao.ContainsKey("original_sha256"))
                {
                    if (!string.Equals(Texto(publicacao["original_sha256"]), original, StringComparison.OrdinalIgnoreCase)) continue;
                }
                else if (sha != aberto.Disco.Sha256)
                {
                    // Recibos antigos só provam uma edição se a cópia publicada ainda confere integralmente.
                    var copia = Pacote.Ler(Path.Combine(pasta, "relatorio.rpmvni"), completarMapa: false);
                    if (sha != copia.Disco.Sha256 || original != Identidade(copia.Conteudo)) continue;
                }
                if (encontrada is not null) return null;
                encontrada = new(Processos.DaPasta(pastaProcesso), registro, Path.GetFullPath(pasta), provedor) { OriginalSha256 = original };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
                or ArgumentException or NotSupportedException or PacoteInvalidoException) { }
        }
        return encontrada;
    }

    static IEnumerable<string> Publicados(JsonObject j)
    {
        foreach (var campo in new[] { "pmvrel", "document" })
            if (Texto(j[campo]) is { } p) yield return p;
        if (j["reauditorias"] is JsonArray reauditorias)
            foreach (var r in reauditorias.OfType<JsonObject>())
                foreach (var campo in new[] { "relatorio_original", "relatorio" })
                    if (Texto(r[campo]) is { } p) yield return p;
    }

    static string? Texto(JsonNode? no) => no is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    static bool Mesmo(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }
}
