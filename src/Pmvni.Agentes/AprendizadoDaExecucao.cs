using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

/// <summary>2026-12-21 (ciclo de aprendizado do analista): a ponte entre os vereditos guardados na raiz dos dados e as execuções da análise.
/// Na ida, entrega as lições à cópia do plugin de cada execução; na volta, diz o que a execução sabe do relatório revisto (o grupo e a
/// seção de cada item, o provedor e a versão do plugin).</summary>
public static class AprendizadoDaExecucao
{
    /// <summary>Grava o <c>licoes-do-analista.json</c> em <paramref name="pastaReferences"/> (a pasta <c>references</c> da skill na cópia do
    /// plugin). Sem vereditos e orientações aprovadas, ou com «Usar as lições» desligado, não grava. Sem o arquivo, a análise
    /// roda sem lições (é o que o contrato manda quando ele falta).</summary>
    internal static bool EntregarLicoes(string raizDados, string pastaReferences)
    {
        try { return LicoesDoAnalista.Entregar(raizDados, pastaReferences, DateTimeOffset.UtcNow); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or JsonException)
        {
            try { File.Delete(Path.Combine(pastaReferences, LicoesDoAnalista.NomeDoArquivo)); }
            catch (Exception f) when (f is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
            return false;
        }
    }

    /// <summary>O que a execução local sabe do relatório <paramref name="relatorio"/> (o <c>.rpmvni</c> publicado no processo): o grupo e a
    /// seção de cada item pelo fechamento (<c>conferencia.itens[] = {id, grupo, secao}</c>), o provedor, o plugin e a versão. Relatório sem
    /// execução neste computador (veio de outro lugar, ou a pasta já foi limpa): <see cref="ContextoDaAnalise.Vazio"/>.</summary>
    public static ContextoDaAnalise Contexto(string? relatorio, string? original = null)
    {
        if (string.IsNullOrWhiteSpace(relatorio)) return ContextoDaAnalise.Vazio;
        try
        {
            if (ExecucaoDoRelatorio.Localizar(relatorio, original) is not { } execucao) return ContextoDaAnalise.Vazio;
            string? plugin = null, versao = null, inicio = null;
            try
            {
                if (JsonNode.Parse(RegistroExecucao.LerTextoDaExecucao(execucao.Registro)) is JsonObject registro)
                    (plugin, versao, inicio) = (Texto(registro["plugin"]), Texto(registro["versao_do_plugin"]), Texto(registro["inicio"]));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            return new ContextoDaAnalise(Locais(execucao.Pasta), Provedores.Sufixo(execucao.Provedor),
                plugin ?? OrquestradorAnalise.NomeDoPlugin(execucao.Provedor), versao, inicio);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException
            or ArgumentException or NotSupportedException) { return ContextoDaAnalise.Vazio; }
    }

    /// <summary>O grupo e a seção de cada item pelo <c>conferencia.json</c> da pasta da execução; vazio se o arquivo falta ou não se lê.</summary>
    internal static IReadOnlyDictionary<string, (int? Grupo, int? Secao)> Locais(string pastaDaExecucao)
    {
        var mapa = new Dictionary<string, (int?, int?)>(StringComparer.Ordinal);
        try
        {
            var arquivo = Path.Combine(pastaDaExecucao, "conferencia.json");
            if (!File.Exists(arquivo) || JsonNode.Parse(File.ReadAllBytes(arquivo))?["itens"] is not JsonArray itens) return mapa;
            foreach (var item in itens.OfType<JsonObject>())
                if (Texto(item["id"]) is { } id && Inteiro(item["grupo"]) is { } grupo)
                    mapa[id] = (grupo, Inteiro(item["secao"]));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        return mapa;
    }

    static string? Texto(JsonNode? no) => no is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    // O kit grava números, mas um registro escrito pela IA pode trazer "07": aceita os dois.
    static int? Inteiro(JsonNode? no) =>
        no is not JsonValue v ? null
        : v.TryGetValue<int>(out var n) ? n
        : v.TryGetValue<string>(out var s) && int.TryParse(s, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var t) ? t
        : null;
}
