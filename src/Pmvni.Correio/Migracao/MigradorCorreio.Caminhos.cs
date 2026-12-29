namespace Pmvni.Correio.Migracao;

public sealed partial class MigradorCorreio
{
    readonly string raiz;
    const string Prefixo = "Migracao-";
    const int Bloco = 128 * 1024;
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
                throw new InvalidDataException("O perfil contém um link. Confira a cópia de segurança.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }
}
