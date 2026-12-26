using System.Security.Cryptography;
using System.Text;

namespace Pmvni.Correio.Migracao;

public sealed partial class MigradorCorreio
{
    readonly string raiz;
    readonly string perfil;
    const string Prefixo = "Migracao-";
    const int Bloco = 128 * 1024;
    const int Versao = 1;
    static readonly SemaphoreSlim Fila = new(1, 1);

    public MigradorCorreio(string raizPrivada)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raizPrivada);
        raiz = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raizPrivada));
        if (!Path.GetFileName(raiz).Equals("Correio", StringComparison.OrdinalIgnoreCase) ||
            raiz.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("Informe o diretório de correio privado do Editor.");
        for (var ancestral = new DirectoryInfo(raiz); ancestral != null; ancestral = ancestral.Parent)
            Verificar(ancestral.FullName);
        perfil = Resolver(raiz, "Perfil");
    }

    string PastaBackup(string nome)
    {
        if (!nome.StartsWith(Prefixo, StringComparison.Ordinal) || !Guid.TryParseExact(nome[Prefixo.Length..], "N", out _))
            throw new InvalidDataException("A referência à cópia de segurança não confere.");
        return Resolver(raiz, nome);
    }

    internal static string Resolver(string raiz, string relativo)
    {
        var caminho = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raiz));
        if (Path.IsPathRooted(relativo) || relativo.Contains(':') || relativo.Any(char.IsControl))
            throw new InvalidDataException("O perfil contém um caminho inesperado.");
        Verificar(caminho);
        foreach (var trecho in relativo.Split('/', '\\'))
        {
            if (trecho is "" or "." or ".." || trecho.EndsWith('.') || trecho.EndsWith(' '))
                throw new InvalidDataException("O perfil contém um componente de caminho inválido.");
            caminho = Path.Combine(caminho, trecho);
            Verificar(caminho);
        }
        return caminho;
    }

    static void Verificar(string caminho)
    {
        try
        {
            if ((File.GetAttributes(caminho) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("O perfil contém um link. Revise-o antes de migrar o correio.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    static EntradaPerfil[] Inventariar(string perfil, CancellationToken ct)
    {
        Verificar(perfil);
        foreach (var nome in new[] { "parent.lock", ".parentlock", "lock" })
        {
            string bloqueio = Resolver(perfil, nome);
            if (!File.Exists(bloqueio)) continue;
            try { using var teste = File.Open(bloqueio, FileMode.Open, FileAccess.Read, FileShare.None); }
            catch (IOException) { throw new IOException("Feche o correio anterior do Editor antes da migração."); }
        }
        var arquivos = new List<EntradaPerfil>();
        var pendentes = new Stack<DirectoryInfo>();
        pendentes.Push(new DirectoryInfo(perfil));
        while (pendentes.TryPop(out var pasta))
        {
            ct.ThrowIfCancellationRequested();
            Verificar(pasta.FullName);
            foreach (var item in pasta.EnumerateFileSystemInfos())
            {
                ct.ThrowIfCancellationRequested();
                Verificar(item.FullName);
                if (item is DirectoryInfo subpasta)
                {
                    arquivos.Add(new EntradaPerfil(Path.GetRelativePath(perfil, item.FullName), 0, 0, Pasta: true));
                    pendentes.Push(subpasta);
                }
                else if (item is FileInfo arquivo)
                    arquivos.Add(new EntradaPerfil(Path.GetRelativePath(perfil, arquivo.FullName), arquivo.Length,
                        arquivo.LastWriteTimeUtc.Ticks));
            }
        }
        return arquivos.OrderBy(a => a.Relativo, StringComparer.Ordinal).ToArray();
    }

    static string Geracao(EntradaPerfil[] arquivos)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var a in arquivos)
            hash.AppendData(Encoding.UTF8.GetBytes($"{a.Relativo}\0{a.Pasta}\0{a.Modificado}\0{a.Tamanho}\n"));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    async Task<EntradaPerfil[]> CopiarAsync(EntradaPerfil[] arquivos, string destino, IProgress<string>? progresso,
        CancellationToken ct)
    {
        Directory.CreateDirectory(destino);
        var conferidos = new EntradaPerfil[arquivos.Length];
        var bloco = new byte[Bloco];
        for (int i = 0; i < arquivos.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            if (i % 10 == 0 || i + 1 == arquivos.Length)
                progresso?.Report($"Cópia de segurança · {i + 1} de {arquivos.Length} itens");
            var item = arquivos[i];
            var origem = Resolver(perfil, item.Relativo);
            var copia = Resolver(destino, item.Relativo);
            if (item.Pasta)
            {
                Directory.CreateDirectory(copia);
                conferidos[i] = item;
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(copia)!);
            await using var aberto = new FileStream(origem, FileMode.Open, FileAccess.Read, FileShare.Read, Bloco,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (aberto.Length != item.Tamanho || File.GetLastWriteTimeUtc(origem).Ticks != item.Modificado)
                throw new IOException("O perfil mudou durante a leitura. Feche o correio anterior e tente novamente.");
            string esperado;
            if (File.Exists(copia))
                esperado = Convert.ToHexString(await SHA256.HashDataAsync(aberto, ct).ConfigureAwait(false));
            else
            {
                // Queda do processo não pode deixar arquivos incompletos dentro do perfil verificável.
                var parcial = Resolver(Path.GetDirectoryName(destino)!, "parcial-" + Guid.NewGuid().ToString("N"));
                try
                {
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    await using (var saida = new FileStream(parcial, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        Bloco, FileOptions.Asynchronous | FileOptions.SequentialScan))
                    {
                        int total;
                        while ((total = await aberto.ReadAsync(bloco, ct).ConfigureAwait(false)) > 0)
                        {
                            hash.AppendData(bloco, 0, total);
                            await saida.WriteAsync(bloco.AsMemory(0, total), ct).ConfigureAwait(false);
                        }
                        saida.Flush(true);
                    }
                    esperado = Convert.ToHexString(hash.GetHashAndReset());
                    File.SetLastWriteTimeUtc(parcial, new DateTime(item.Modificado, DateTimeKind.Utc));
                    File.Move(parcial, Resolver(destino, item.Relativo), overwrite: false);
                }
                finally { File.Delete(parcial); }
            }
            await using var verificar = File.OpenRead(Resolver(destino, item.Relativo));
            if (verificar.Length != item.Tamanho ||
                Convert.ToHexString(await SHA256.HashDataAsync(verificar, ct).ConfigureAwait(false)) != esperado)
                throw new InvalidDataException("A integridade do backup não foi confirmada. O perfil original está intacto.");
            conferidos[i] = item with { Sha256 = esperado };
        }
        CryptographicOperations.ZeroMemory(bloco);
        if (!arquivos.SequenceEqual(Inventariar(perfil, ct)))
            throw new IOException("O perfil mudou durante o backup. Reinicie a migração com o correio anterior fechado.");
        if (!arquivos.SequenceEqual(Inventariar(destino, ct)))
            throw new InvalidDataException("A cópia contém itens ausentes ou inesperados. O perfil original está intacto.");
        return conferidos;
    }
}
