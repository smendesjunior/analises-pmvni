using System.Security.Cryptography;


namespace Pmvni.App;

internal static class AtualizadorDoKit
{
    internal static string BaseLocal => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PMVNI", "AtualizadorKit");

    /// <summary>Uma extração por vez neste processo: a atualização automática e o botão dos Ajustes podem chamar juntas.</summary>
    static readonly SemaphoreSlim extraindo = new(1, 1);

    internal static async Task<string> ExtrairAsync(string? pastaBase = null)
    {
        await extraindo.WaitAsync();
        try { return await ExtrairUmaVezAsync(pastaBase); }
        finally { extraindo.Release(); }
    }

    static async Task<string> ExtrairUmaVezAsync(string? pastaBase)
    {
        var assembly = typeof(AtualizadorDoKit).Assembly;
        var pasta = Path.Combine(pastaBase ?? BaseLocal, "bootstrap", assembly.ManifestModule.ModuleVersionId.ToString());
        Directory.CreateDirectory(pasta);
        foreach (var nome in assembly.GetManifestResourceNames().Where(n => n.StartsWith("kit.", StringComparison.Ordinal)).Select(n => n[4..]))
        {
            var destino = Path.Combine(pasta, nome);
            using var origem = assembly.GetManifestResourceStream("kit." + nome)!;
            var esperado = await SHA256.HashDataAsync(origem);
            origem.Position = 0;
            if (await MesmoConteudoAsync(destino, esperado)) continue;
            var temp = destino + "." + Guid.NewGuid();
            try
            {
                using (var gravacao = File.Create(temp)) await origem.CopyToAsync(gravacao);
                try { File.Move(temp, destino, overwrite: true); }
                // Em uso por outra instância (um script do kit rodando): se já é o mesmo conteúdo, serve como está.
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    if (!await MesmoConteudoAsync(destino, esperado)) throw;
                }
            }
            finally { File.Delete(temp); }
        }
        return pasta;
    }

    static async Task<bool> MesmoConteudoAsync(string arquivo, byte[] esperado)
    {
        if (!File.Exists(arquivo)) return false;
        try
        {
            using var existente = File.Open(arquivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return (await SHA256.HashDataAsync(existente)).SequenceEqual(esperado);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

}
