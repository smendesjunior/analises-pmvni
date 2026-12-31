using System.Security.Cryptography;
using System.Text;

namespace Pmvni.Acompanhamento;

/// <summary>A pasta distingue acervos. O hash do PDF detecta substituições que preservam tamanho e data.</summary>
public static class IdentidadePdfAlfresco
{
    public static string Pasta(string raiz) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(raiz)).Replace('\\', '/').ToUpperInvariant())));

    public static string Conteudo(string arquivo, CancellationToken ct = default)
    {
        using var fluxo = File.OpenRead(arquivo);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var bloco = new byte[64 * 1024];
        int n;
        while ((n = fluxo.Read(bloco)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            hash.AppendData(bloco.AsSpan(0, n));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public static bool Confere(string? esperado, string arquivo, CancellationToken ct) =>
        esperado is { Length: 64 } && esperado.Equals(Conteudo(arquivo, ct), StringComparison.OrdinalIgnoreCase);
}
