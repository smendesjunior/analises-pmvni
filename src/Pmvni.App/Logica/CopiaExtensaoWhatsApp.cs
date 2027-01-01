using System.Security.Cryptography;
using System.Text.Json;

namespace Pmvni.App;

/// <summary>Prepara uma cópia completa antes de liberar a extensão em uso pelo WebView.</summary>
internal static class CopiaExtensaoWhatsApp
{
    // O WebView pode trocar o ID. A pasta da cópia mantém o ID original do navegador.
    internal static bool Identificar(string id, string pasta, string idOriginal, string copias) =>
        string.Equals(id, idOriginal, StringComparison.OrdinalIgnoreCase) ||
        (DentroDasCopias(pasta, copias) && Path.GetFileName(Path.TrimEndingDirectorySeparator(pasta)).StartsWith(idOriginal + "_", StringComparison.OrdinalIgnoreCase));

    // O Chromium usa os primeiros 16 bytes de SHA-256 da chave pública, com dígitos de a a p.
    // Assim a extensão descompactada é reconhecida antes de o WebView carregar seus scripts.
    internal static bool EhAtendimentoAntigo(JsonElement manifesto, Func<string, bool> reconhecerId)
    {
        if (TextoDoManifesto(manifesto, "key") is { Length: > 0 } chave)
        {
            try
            {
                var hash = SHA256.HashData(Convert.FromBase64String(chave));
                Span<char> id = stackalloc char[32];
                for (var i = 0; i < 16; i++)
                {
                    id[2 * i] = (char)('a' + (hash[i] >> 4));
                    id[2 * i + 1] = (char)('a' + (hash[i] & 15));
                }
                if (reconhecerId(new string(id))) return true;
            }
            catch (FormatException) { }
        }
        // Cópias locais podem perder a chave. Confira o conjunto do pacote, sem comparar nomes.
        return TextoDoManifesto(manifesto, "description") == "Assinatura, atendentes, atalhos e backup Google para o WhatsApp Web."
            && TextoDoManifesto(manifesto, "options_page") == "login.html"
            && TextoDoManifesto(manifesto, "action", "default_popup") == "popup.html"
            && TextoDoManifesto(manifesto, "background", "service_worker") == "background.js";
    }

    internal static string? TextoDoManifesto(JsonElement objeto, params string[] caminho)
    {
        foreach (var parte in caminho)
            if (objeto.ValueKind != JsonValueKind.Object || !objeto.TryGetProperty(parte, out objeto)) return null;
        return objeto.ValueKind == JsonValueKind.String ? objeto.GetString() : null;
    }

    internal static bool DentroDasCopias(string pasta, string raiz)
    {
        try
        {
            var copias = Path.GetFullPath(raiz).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(pasta).StartsWith(copias, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    internal static async Task<T> InstalarAsync<T>(string origem, string destino, Func<Task> liberar, Func<Task<T>> instalar,
        Action<string>? validar = null)
    {
        var provisoria = destino + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var anterior = provisoria + ".anterior";
        try
        {
            await Task.Run(() => { Copiar(origem, provisoria); validar?.Invoke(provisoria); });
            await liberar();
            if (Directory.Exists(destino)) Directory.Move(destino, anterior);
            T nova;
            try
            {
                Directory.Move(provisoria, destino);
                nova = await instalar();
            }
            catch
            {
                if (!Directory.Exists(provisoria)) Directory.Move(destino, provisoria);
                if (Directory.Exists(anterior)) Directory.Move(anterior, destino);
                throw;
            }
            Limpar(anterior);
            return nova;
        }
        finally { Limpar(provisoria); }
    }

    static void Limpar(string pasta)
    {
        try { if (Directory.Exists(pasta)) Directory.Delete(pasta, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void Copiar(string origem, string destino)
    {
        Directory.CreateDirectory(destino);
        foreach (var arquivo in Directory.EnumerateFiles(origem))
            File.Copy(arquivo, Path.Combine(destino, Path.GetFileName(arquivo)));
        foreach (var pasta in Directory.EnumerateDirectories(origem))
        {
            var nome = Path.GetFileName(pasta);
            // Os metadados da loja não fazem parte de uma extensão descompactada.
            if (string.Equals(nome, "_metadata", StringComparison.OrdinalIgnoreCase)) continue;
            Copiar(pasta, Path.Combine(destino, nome));
        }
    }
}
