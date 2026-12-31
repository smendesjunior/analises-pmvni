namespace Pmvni.App;

/// <summary>Duas origens da mesma base. Um novo acesso volta a tentar a rede, inclusive depois de usar a alternativa.</summary>
public sealed record PastasDaBase(string Rede, string Alternativa)
{
    // O prazo do chamador não cancela uma operação de rede síncrona do Windows.
    // Mantenha a tarefa até a conclusão para que novas consultas não criem outra.
    static readonly Dictionary<(string Caminho, Func<string, bool> Verificar), Task<bool>> sondagens = [];
    static Task<bool> Sondar(string caminho, Func<string, bool> conferir)
    {
        var chave = (caminho.ToUpperInvariant(), conferir);
        lock (sondagens)
        {
            if (sondagens.TryGetValue(chave, out var atual)) return atual;
            if (sondagens.Count >= 8) return Task.FromResult(false);
            var nova = Task.Run(() =>
            {
                try { return conferir(caminho); }
                finally { lock (sondagens) sondagens.Remove(chave); }
            });
            sondagens.Add(chave, nova);
            return nova;
        }
    }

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
                var acessivel = await Sondar(caminho, conferir)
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
