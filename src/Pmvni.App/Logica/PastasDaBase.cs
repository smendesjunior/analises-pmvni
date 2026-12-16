namespace Pmvni.App;

/// <summary>Duas origens da mesma base. Um novo acesso volta a tentar a rede, inclusive depois de usar a alternativa.</summary>
public sealed record PastasDaBase(string Rede, string Alternativa)
{
    public Task<string?> ResolverAsync(Func<string, bool>? conferir = null) => ResolverAsync(null, conferir ?? PodeListar);

    public Task<string?> ResolverArquivoAsync(string relativo)
    {
        if (string.IsNullOrWhiteSpace(relativo) || Path.IsPathRooted(relativo) || relativo.Contains(':') ||
            relativo.Split('/', '\\').Any(parte => parte is "" or "." or "..")) return Task.FromResult<string?>(null);
        return ResolverAsync(relativo, File.Exists);
    }

    async Task<string?> ResolverAsync(string? relativo, Func<string, bool> conferir)
    {
        foreach (var raiz in new[] { Rede, Alternativa }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(raiz)) continue;
            var caminho = relativo is null ? raiz : Path.Combine(raiz, relativo);
            try
            {
                // A chamada SMB do Windows pode levar muito tempo quando a rede cai.
                var acessivel = await Task.Run(() => conferir(caminho))
                    .WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                if (acessivel) return caminho;
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        }
        return null;
    }

    static bool PodeListar(string pasta)
    {
        using var entradas = Directory.EnumerateFileSystemEntries(pasta).GetEnumerator();
        entradas.MoveNext(); // Uma pasta vazia também é acessível.
        return true;
    }
}
