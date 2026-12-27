namespace Pmvni.App;

/// <summary>Prepara uma cópia completa antes de liberar a extensão em uso pelo WebView.</summary>
internal static class CopiaExtensaoWhatsApp
{
    // O WebView pode trocar o ID. A pasta da cópia mantém o ID original do navegador.
    internal static bool Identificar(string id, string pasta, string idOriginal, string copias) =>
        string.Equals(id, idOriginal, StringComparison.OrdinalIgnoreCase) ||
        (DentroDasCopias(pasta, copias) && Path.GetFileName(pasta).StartsWith(idOriginal + "_", StringComparison.OrdinalIgnoreCase));

    internal static bool DentroDasCopias(string pasta, string raiz)
    {
        try
        {
            var copias = Path.GetFullPath(raiz).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(pasta).StartsWith(copias, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    internal static async Task<T> InstalarAsync<T>(string origem, string destino, Func<Task> liberar, Func<Task<T>> instalar)
    {
        var provisoria = destino + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var anterior = provisoria + ".anterior";
        try
        {
            await Task.Run(() => Copiar(origem, provisoria));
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
