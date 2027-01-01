using System.Text.Json;

namespace Pmvni.App;

internal enum EstadoExtensaoSite { Atualizada, AnteriorMantida, Indisponivel }

internal static class ExtensaoSite
{
    internal static Version? Versao(string pasta)
    {
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(Path.Combine(pasta, "manifest.json")),
                new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var obj = d.RootElement;
            return obj.ValueKind == JsonValueKind.Object &&
                obj.TryGetProperty("manifest_version", out var mv) && mv.ValueKind == JsonValueKind.Number &&
                mv.TryGetInt32(out var formato) && formato is 2 or 3 &&
                !string.IsNullOrWhiteSpace(CopiaExtensaoWhatsApp.TextoDoManifesto(obj, "name")) &&
                Version.TryParse(CopiaExtensaoWhatsApp.TextoDoManifesto(obj, "version"), out var versao) ? versao : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    internal static async Task<EstadoExtensaoSite> AtualizarAsync(string origem, string destino, bool instalada,
        Func<Task> remover, Func<Task> instalar, Action<Exception> falha)
    {
        var anterior = Versao(destino);
        var removeu = false;
        try
        {
            var candidata = Versao(origem) ?? throw new InvalidDataException("O manifesto da extensão é inválido.");
            if (anterior >= candidata)
            {
                if (!instalada) await instalar();
                return EstadoExtensaoSite.Atualizada;
            }
            await CopiaExtensaoWhatsApp.InstalarAsync(origem, destino, async () =>
            {
                // Uma instalação legada sem cópia recuperável nunca é removida às cegas.
                if (!instalada || anterior is null) return;
                await remover();
                removeu = true;
            }, async () => { await instalar(); return true; }, pasta =>
            {
                if (Versao(pasta) != candidata) throw new InvalidDataException("A extensão mudou durante a cópia.");
            });
            return EstadoExtensaoSite.Atualizada;
        }
        catch (Exception e)
        {
            falha(e);
            if (removeu)
            {
                try { await instalar(); }
                catch (Exception erro) { falha(erro); return EstadoExtensaoSite.Indisponivel; }
            }
            return instalada ? EstadoExtensaoSite.AnteriorMantida : EstadoExtensaoSite.Indisponivel;
        }
    }
}
