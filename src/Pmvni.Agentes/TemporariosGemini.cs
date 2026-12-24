namespace Pmvni.Agentes;

/// <summary>Uma pasta plana por análise. O perfil e as ferramentas ficam fora desta árvore.</summary>
internal sealed class TemporariosGemini : IDisposable
{
    const string Atividade = ".execucao";
    const string Diagnostico = ".diagnostico";
    const string Concluida = ".concluida";
    readonly FileStream trava;
    readonly bool preservar;
    internal string Pasta { get; }
    internal bool EntregaCompleta { get; set; }

    internal TemporariosGemini(string raiz, bool preservar)
    {
        this.preservar = preservar;
        var pai = Directory.CreateDirectory(Path.Combine(raiz, "execucoes"));
        if (!CaminhoLocal(pai)) throw new IOException("A pasta de execuções do Gemini contém um link ou redirecionamento.");
        Pasta = pai.CreateSubdirectory(Guid.NewGuid().ToString("N")).FullName;
        trava = new FileStream(Path.Combine(Pasta, preservar ? Diagnostico : Atividade),
            FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    public void Dispose()
    {
        trava.Dispose();
        if (preservar) return;
        // A retenção de uma falha começa ao sair, mesmo em caso de cancelamento.
        try
        {
            var marcador = Path.Combine(Pasta, Atividade);
            if (!EntregaCompleta) File.SetLastWriteTimeUtc(marcador, DateTime.UtcNow);
            else
            {
                File.Move(marcador, Path.Combine(Pasta, Concluida));
                LimparPasta(new DirectoryInfo(Pasta), DateTime.UtcNow);
            }
        }
        catch (IOException) { /* Tentar de novo na varredura periódica. */ }
        catch (UnauthorizedAccessException) { }
    }

    public static void LimparExpirados(string raiz, DateTime agoraUtc)
    {
        var pai = new DirectoryInfo(Path.Combine(raiz, "execucoes"));
        try
        {
            if (pai.Parent is not { Exists: true } baseGemini || !CaminhoLocal(baseGemini)) return;
            LimparDownloadsAntigos(baseGemini, agoraUtc.AddHours(-48));
            if (!pai.Exists || !CaminhoLocal(pai)) return;
            foreach (var pasta in pai.EnumerateDirectories())
            {
                try { LimparPasta(pasta, agoraUtc); }
                catch (IOException) { /* Execução ativa, removida ou em uso por outra instância. */ }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Até a versão 8.7.6, o WebView gravava estes JSONs fora da pasta da análise.
    static void LimparDownloadsAntigos(DirectoryInfo raiz, DateTime limite)
    {
        foreach (var arquivo in raiz.EnumerateFiles("*.json"))
        {
            var nome = arquivo.Name;
            if (nome != "diagnostico-dom.json" &&
                !(nome.StartsWith("download-", StringComparison.Ordinal) && nome.Length > 47 &&
                  nome[41] == '-' && Guid.TryParseExact(nome.AsSpan(9, 32), "N", out _))) continue;
            if (arquivo.LastWriteTimeUtc > limite || (arquivo.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            try
            {
                using var excluir = new FileStream(arquivo.FullName, FileMode.Open, FileAccess.Read,
                    FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static bool CaminhoLocal(DirectoryInfo pasta)
    {
        for (DirectoryInfo? p = pasta; p != null; p = p.Parent)
            if ((p.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }

    static void LimparPasta(DirectoryInfo pasta, DateTime agoraUtc)
    {
        if (!Guid.TryParseExact(pasta.Name, "N", out _) || !CaminhoLocal(pasta)) return;
        var entradas = pasta.GetFileSystemInfos();
        if (entradas.Any(f => (f.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
            f.Name.Equals(Diagnostico, StringComparison.OrdinalIgnoreCase) ||
            (f.Extension.Equals(".rpmvni", StringComparison.OrdinalIgnoreCase) &&
             f.Name != "rascunho-gemini.rpmvni"))) return;

        var concluida = entradas.Any(f => f.Name == Concluida);
        if (!concluida)
        {
            var limite = agoraUtc.AddHours(-48);
            if (pasta.LastWriteTimeUtc > limite || entradas.Any(f => f.LastWriteTimeUtc > limite)) return;
            // Reconhecer também as pastas das versões anteriores, sem marcador.
            if (entradas.Length > 0 && !entradas.Any(f => f.Name is Atividade or "busca-qgis.json"
                or "01-Roteiro-e-QGIS-PMVNI.json" or "Pacote-Analise-PMVNI.zip")) return;
        }

        // Verificar a trava antes de apagar qualquer peça. O marcador sai por último.
        var marcador = entradas.FirstOrDefault(f => f.Name is Atividade or Concluida);
        if (marcador != null)
        {
            using var teste = File.Open(marcador.FullName, FileMode.Open, FileAccess.Read, FileShare.None);
        }
        foreach (var arquivo in entradas)
            if (arquivo != marcador)
            {
                using var excluir = new FileStream(arquivo.FullName, FileMode.Open, FileAccess.Read,
                    FileShare.None, 1, FileOptions.DeleteOnClose);
            }
        marcador?.Delete();
        pasta.Delete();
    }
}
