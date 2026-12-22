using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Revisao;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    const string ArquivoConferenciaEditor = "conferencia-editor.json";
    const string ConferenciaInvalida = "O Editor não pôde validar o registro de fechamento desta execução.";
    const string ConferenciaPendente = "O Editor ainda não confirmou os grupos, os perfis e o fechamento da versão atual.";
    const string ConferenciaDeOutraVersao = "A conferência do Editor pertence a outra versão do relatório.";

    // Os scripts do plugin devolvem JSON em stdout. Advertências no stderr
    // nunca entram nesse JSON e o erro entregue ao diário tem tamanho limitado.
    internal static async Task<JsonObject> RodarDiagnosticoEditorAsync(string node, string plugin, string pasta,
        Action<IDictionary<string, string?>> ambiente, string nome, string[] args, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var (codigo, saida, erro) = await ExecucaoProcesso.RodarSeparadoAsync(node,
            [Path.Combine(plugin, "scripts", nome), ..args], pasta, ambiente, TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (codigo != 0)
        {
            var texto = (erro + "\n" + saida).Trim();
            throw new InvalidDataException($"{nome} · " + texto[..Math.Min(1800, texto.Length)]);
        }
        if (saida.Length >= ExecucaoProcesso.LimiteLinha)
            throw new InvalidDataException($"{nome} atingiu o limite de leitura. O Editor não pode confirmar uma resposta possivelmente incompleta.");
        try
        {
            return JsonNode.Parse(saida, documentOptions: LeituraSemRepeticao) as JsonObject
                ?? throw new InvalidDataException($"Resposta ausente de {nome}.");
        }
        catch (JsonException e) { throw new InvalidDataException($"{nome} devolveu uma resposta inválida.", e); }
    }

    // O fluxo anterior não tinha nem o visto nem o registro de sessões do Editor.
    // Não confundir um visto apagado ou ilegível com uma execução antiga.
    internal readonly record struct ConferenciaDoEditor(bool Exigida, string? Pendencia);
    internal static ConferenciaDoEditor LerConferenciaEditor(string pasta, string? idExecucao, string? hashAtual)
    {
        var caminho = Path.Combine(pasta, ArquivoConferenciaEditor);
        try
        {
            FileAttributes atributos;
            try { atributos = File.GetAttributes(caminho); }
            catch (FileNotFoundException)
            {
                try { _ = File.GetAttributes(Path.Combine(pasta, "sessoes-editor.json")); }
                catch (FileNotFoundException) { return default; }
                return new(true, ConferenciaInvalida);
            }
            if ((atributos & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                return new(true, ConferenciaInvalida);
            using var f = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (f.Length is <= 0 or > 64 * 1024) return new(true, ConferenciaInvalida);
            var bytes = new byte[f.Length];
            f.ReadExactly(bytes);
            var inicio = bytes.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? 3 : 0;
            if (f.Length != bytes.Length || string.IsNullOrWhiteSpace(idExecucao) ||
                JsonNode.Parse(bytes.AsSpan(inicio), documentOptions: LeituraSemRepeticao) is not JsonObject c ||
                TextoProva(c["id_execucao"]) != idExecucao || c["ok"] is not JsonValue v || !v.TryGetValue<bool>(out var ok) ||
                c["motivo"] is not JsonValue motivo || !motivo.TryGetValue<string>(out _) ||
                c["dados_sha256"] is not JsonValue versao || !versao.TryGetValue<string>(out var hash))
                return new(true, ConferenciaInvalida);
            if (!ok) return new(true, ConferenciaPendente);
            if (hash is not { Length: 64 } || !hash.All(char.IsAsciiHexDigitLower)) return new(true, ConferenciaInvalida);
            return new(true, hash == hashAtual ? null : ConferenciaDeOutraVersao);
        }
        catch (Exception e) when (FalhaNaLeituraDoMonitor(e)) { return new(true, ConferenciaInvalida); }
    }

    internal static void GravarConferenciaEditor(string pasta, string idExecucao, bool ok, string hash, string motivo)
    {
        if (string.IsNullOrWhiteSpace(idExecucao) || ok && (hash.Length != 64 || !hash.All(char.IsAsciiHexDigitLower)))
            throw new InvalidDataException("Identificação ou versão inválida para o fechamento da execução.");
        GravarJsonChatGpt(Path.Combine(pasta, ArquivoConferenciaEditor),
            JsonSerializer.Serialize(new { id_execucao = idExecucao, dados_sha256 = hash, ok, motivo }));
    }

    // Mesma prova no aceite, no monitor da fila e na comparação histórica.
    internal static string? VersaoDaConferenciaIntegral(JsonObject? conferencia, string idExecucao) =>
        conferencia is not null && TextoProva(conferencia["id_execucao"]) == idExecucao &&
        ConferenciaCobreTodosOsGrupos(conferencia, idExecucao) &&
        TextoProva((conferencia["auditoria"] as JsonObject)?["situacao"]) == "concluida" &&
        conferencia["revisao_integral"] is JsonObject revisao && TextoProva(revisao["id_execucao"]) == idExecucao &&
        TextoProva(revisao["situacao"]) == "concluida" && TextoProva(revisao["dados_sha256"]) is { Length: 64 } hash
            ? hash : null;

    // Uma versão parcial atual é aproveitável. Um pacote de outra versão,
    // inclusive de uma tentativa anterior, não pode levar o visto da atual.
    internal static (string Hash, ConferenciaDoEditor Fechamento) VerificarVersaoDaEntrega(
        string pasta, string idExecucao, byte[] recebido, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(recebido));
        var fechamento = LerConferenciaEditor(pasta, idExecucao, hash);
        if (fechamento.Exigida)
        {
            var dados = Path.Combine(pasta, "dados.json");
            if (!File.Exists(dados) || new FileInfo(dados).LinkTarget is not null || EstadoDisco.Ler(dados, ct).Sha256 != hash)
                throw new InvalidDataException("O pacote recebido não corresponde aos dados atuais da execução. Remonte o relatório.");
        }
        return (hash, fechamento);
    }

    // Reutilizada pela fila e pela reauditoria integral. A autorização de montagem
    // anterior ao gerador, sozinha, ainda não confirma a entrega resultante.
    internal static (bool Ok, string Hash, string Motivo) AvaliarConferenciaEditor(JsonObject fim, JsonObject etapas,
        string idExecucao, string hashAtual)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(idExecucao) || TextoProva(fim["id_execucao"]) != idExecucao ||
                etapas["fluxo_editor"] is not JsonValue f || !f.TryGetValue<int>(out var fluxo) || fluxo != 1 ||
                TextoProva(etapas["id_execucao"]) != idExecucao || fim["versao"] is not JsonObject versao ||
                TextoProva(versao["dados_sha256"]) is not { Length: 64 } hash || !hash.All(char.IsAsciiHexDigitLower))
                return (false, "", ConferenciaInvalida);
            if (hashAtual != hash) return (false, hash, ConferenciaDeOutraVersao);
            var grupos = GruposPendentes(etapas, idExecucao);
            if (grupos.Length != 0)
                return (false, hash, "Faltam verificações nos grupos " + string.Join(", ", grupos) + ".");
            if (etapas["perfis_a_conferir"] is not JsonArray { Count: 0 } ||
                etapas["pronto_para_montar"]?.GetValue<bool>() != true || fim["ok"]?.GetValue<bool>() != true ||
                TextoProva(fim["proxima_acao"]) != "concluida" || fim["gerador"] is not JsonArray { Count: 0 } ||
                fim["original_nao_reaberto"] is not JsonArray { Count: 0 } || !ProximoLote(fim).Pronto)
                return (false, hash, ConferenciaPendente);
            return (true, hash, "");
        }
        catch (Exception e) when (e is InvalidDataException || FalhaNaLeituraDoMonitor(e))
        { return (false, "", ConferenciaInvalida); }
    }

    // Esta verificação não grava o visto. Só o aceite do pacote da mesma versão
    // pode confirmar a nova auditoria. Nenhum destes scripts abre uma sessão de IA.
    internal static async Task<(bool Ok, string Hash, string Motivo)> RevalidarConferenciaEditorAsync(
        string pasta, string idExecucao, DateTime inicio, Func<string, string[], Task<JsonObject>> script, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            var auditoria = Path.Combine(pasta, ArquivoAuditoriaFinal);
            if (!File.Exists(auditoria) || File.GetLastWriteTimeUtc(auditoria) < inicio)
                return (false, "", "A auditoria desta etapa ainda não foi gravada.");
            var dados = Path.Combine(pasta, "dados.json");
            var hash = EstadoDisco.Ler(dados, ct).Sha256;
            var comBase = File.Exists(Path.Combine(pasta, "marcos.json"));
            var fim = await script("conferir-lote.mjs", comBase
                ? ["--base", "marcos.json", "--marcos"] : []).ConfigureAwait(false);
            if (comBase)
            {
                RegistrarReferenciasDoMonitor(pasta,idExecucao,fim);
                fim.Remove("marcos");
            }
            // --todas inclui a conferência individual de cada grupo. Reutilize a
            // mesma leitura da matriz, sem mais quinze inicializações do Node.
            var etapas = await script("etapas.mjs", ["--todas"]).ConfigureAwait(false);
            var conferencia = AvaliarConferenciaEditor(fim, etapas, idExecucao, hash);
            if (!conferencia.Ok) return conferencia;
            return EstadoDisco.Ler(dados, ct).Sha256 == hash ? conferencia : (false, hash, ConferenciaDeOutraVersao);
        }
        catch (Exception e) when (e is InvalidDataException or System.ComponentModel.Win32Exception or TimeoutException ||
                                  FalhaNaLeituraDoMonitor(e))
        {
            ct.ThrowIfCancellationRequested();
            return (false, "", "O Editor não pôde repetir as conferências da reauditoria.");
        }
    }
}
