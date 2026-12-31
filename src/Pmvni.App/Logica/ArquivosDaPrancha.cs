namespace Pmvni.App;

/// <summary>PDFs da pasta escolhida, sem atravessar atalhos e sem excluir marcadores do OneDrive.</summary>
internal sealed record ArquivosDaPrancha(IReadOnlyList<string> Caminhos, int Omitidos)
{
    internal static bool Vinculo(FileAttributes atributos, string? alvo) =>
        (atributos & FileAttributes.ReparsePoint) != 0 && alvo is not null;

    static bool Vinculo(FileSystemInfo info) => (info.Attributes & FileAttributes.ReparsePoint) != 0 &&
        Vinculo(info.Attributes, info.LinkTarget);

    internal static bool ArquivoDaPasta(string pasta, string arquivo)
    {
        if (!Path.IsPathFullyQualified(arquivo)) return false;
        var relativo = Path.GetRelativePath(pasta, arquivo);
        if (Path.IsPathRooted(relativo) || relativo == ".." || relativo.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return false;
        var atual = new DirectoryInfo(pasta);
        if (Vinculo(atual)) return false;
        foreach (var parte in relativo.Split(Path.DirectorySeparatorChar).SkipLast(1))
        {
            atual = new DirectoryInfo(Path.Combine(atual.FullName, parte));
            if (Vinculo(atual)) return false;
        }
        return !Vinculo(new FileInfo(arquivo));
    }

    internal static ArquivosDaPrancha Listar(string pasta, string? excluir = null, int profundidade = int.MaxValue,
        Func<string, bool>? ignorar = null, FileAttributes ocultos = 0)
    {
        var caminhos = new List<string>();
        var omitidos = 0;
        var fila = new Stack<(DirectoryInfo Diretorio, int Nivel)>();
        fila.Push((new DirectoryInfo(pasta), 0));
        while (fila.TryPop(out var entrada))
        {
            try
            {
                if (Vinculo(entrada.Diretorio)) { omitidos++; continue; }
                foreach (var info in entrada.Diretorio.EnumerateFileSystemInfos())
                {
                    try
                    {
                        if ((info.Attributes & ocultos) != 0 || ignorar?.Invoke(info.Name) == true) continue;
                        if (info is DirectoryInfo sub)
                        {
                            if (entrada.Nivel < profundidade) fila.Push((sub, entrada.Nivel + 1));
                        }
                        else if (info.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) &&
                            !info.FullName.Equals(excluir, StringComparison.OrdinalIgnoreCase))
                        {
                            if (Vinculo(info)) omitidos++;
                            else caminhos.Add(info.FullName);
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { omitidos++; }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { omitidos++; }
        }
        caminhos.Sort(StringComparer.OrdinalIgnoreCase);
        return new(caminhos, omitidos);
    }

    internal string Aviso => Omitidos == 0 ? "" : $" Ficaram de fora {Omitidos} arquivos ou pastas por serem atalhos ou estarem inacessíveis.";
}
