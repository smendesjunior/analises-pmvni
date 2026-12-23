#if PMVNI_DEEPSEEK_DEV
using System.Security.Cryptography;
using System.Text.Json;

namespace Pmvni.App;

internal static class CofreDeepSeek
{
    static readonly byte[] Entropia = "PMVNI-Editor-DeepSeek-v1"u8.ToArray();
    static string Arquivo(string raiz) => Path.Combine(raiz, "login.dpapi");

    internal static CredencialSite? Ler(string raiz)
    {
        try
        {
            var arquivo = Arquivo(raiz);
            if (!File.Exists(arquivo)) return null;
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(arquivo), Entropia, DataProtectionScope.CurrentUser);
            try { return JsonSerializer.Deserialize<CredencialSite>(bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException or JsonException) { return null; }
    }

    internal static void Salvar(string raiz, string usuario, string senha)
    {
        usuario = usuario.Trim();
        if (usuario.Length == 0) throw new ArgumentException("Informe o e-mail da conta DeepSeek.");
        if (senha.Length == 0 && Ler(raiz) is { } anterior && anterior.Usuario.Equals(usuario, StringComparison.OrdinalIgnoreCase))
            senha = anterior.Senha;
        if (senha.Length == 0) throw new ArgumentException("Informe a senha da conta DeepSeek.");
        Directory.CreateDirectory(raiz);
        var arquivo = Arquivo(raiz);
        var temporario = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new CredencialSite(usuario, senha));
        try
        {
            File.WriteAllBytes(temporario, ProtectedData.Protect(bytes, Entropia, DataProtectionScope.CurrentUser));
            File.Move(temporario, arquivo, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            if (File.Exists(temporario)) File.Delete(temporario);
        }
    }

    internal static void Remover(string raiz)
    {
        var arquivo = Arquivo(raiz);
        if (File.Exists(arquivo)) File.Delete(arquivo);
    }
}
#endif
