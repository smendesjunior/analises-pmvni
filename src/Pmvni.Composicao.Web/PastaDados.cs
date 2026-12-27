namespace Pmvni.Composicao.Web;

/// <summary>Pasta de dados do app. Padrão: %LOCALAPPDATA%\EditorRelatoriosPMVNI; a variável
/// PMVNI_DADOS_DIR troca a raiz (testes e execuções a partir do shell do Claude). A cópia de desenvolvimento (o .exe em Aplicativo\ do
/// projeto) usa uma pasta própria, limpa: <c>%LOCALAPPDATA%\EditorRelatoriosPMVNI-Desenvolvimento</c> (2026-11-16).</summary>
public static class PastaDados
{
    public const string VariavelAmbiente = "PMVNI_DADOS_DIR";
    public const string NomePastaDesenvolvimento = "EditorRelatoriosPMVNI-Desenvolvimento";

    /// <summary>O .exe em uso é a cópia de desenvolvimento: está numa pasta cuja pasta-mãe tem a solução do projeto
    /// (<c>EditorRelatoriosPMVNI.sln</c>). A cópia de uso (instalada em %LOCALAPPDATA%\Programs) nunca é.</summary>
    public static bool CopiaDeDesenvolvimento { get; } = EhDesenvolvimento(Environment.ProcessPath);

    public static bool EhDesenvolvimento(string? exe)
    {
        try
        {
            if (string.IsNullOrEmpty(exe) || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            var mae = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(exe)));
            return mae is not null && File.Exists(Path.Combine(mae, "EditorRelatoriosPMVNI.sln"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return false; }
    }

    public static string Raiz
    {
        get
        {
            var configurada = Environment.GetEnvironmentVariable(VariavelAmbiente);
            if (!string.IsNullOrWhiteSpace(configurada)) return Path.GetFullPath(configurada);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (CopiaDeDesenvolvimento) return Path.Combine(local, NomePastaDesenvolvimento);
            return Path.Combine(local, "EditorRelatoriosPMVNI");
        }
    }

    internal sealed record Perfil(string Ajustes, string Legislacao, bool AjustesLocais = false, bool LeisLocais = false);

    // A primeira leitura pode vir de mais de uma janela. Só divulgar os caminhos depois que as cópias estiverem prontas.
    static readonly Lazy<Perfil> PerfilDoUsuario = new(() => Migrar(Raiz,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EditorRelatoriosPMVNI")));

    static Perfil PerfilAtual
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(VariavelAmbiente)) && !CopiaDeDesenvolvimento)
                return PerfilDoUsuario.Value;
            var raiz = Raiz;
            return new Perfil(raiz, Path.Combine(raiz, "legislacao"));
        }
    }

    /// <summary>Ajustes portáteis do usuário. Um perfil explicitamente escolhido continua isolado.</summary>
    public static string Itinerante => PerfilAtual.Ajustes;
    public static string PastaLegislacao => PerfilAtual.Legislacao;
    public static bool AjustesNaOrigem => PerfilAtual.AjustesLocais;
    public static bool LegislacaoNaOrigem => PerfilAtual.LeisLocais;

    /// <summary>Ajustes e leis migram separadamente. Enquanto houver um bloqueio continua valendo a origem correspondente.
    /// A abertura seguinte pode repetir a cópia. Nunca mesclar duas bibliotecas nem sobrescrever o perfil existente.</summary>
    internal static Perfil Migrar(string local, string itinerante)
    {
        var ajustes = Path.Combine(local, "ajustes.json");
        var novo = ArquivoGerado.Caminho(Path.Combine(itinerante, "ajustes.json"));
        var leis = Path.Combine(local, "legislacao");
        var leisNovas = Path.Combine(itinerante, "legislacao");
        bool usarAjustesLocais = false, usarLeisLocais = false;
        if (!File.Exists(novo) && File.Exists(ajustes))
        {
            var tmp = Path.Combine(itinerante, ".ajustes-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                Directory.CreateDirectory(itinerante);
                File.Copy(ajustes, tmp);
                File.Move(tmp, novo);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Outra instância pode ter publicado primeiro. Nesse caso, ambas usam os mesmos ajustes.
                usarAjustesLocais = !File.Exists(novo);
                try { File.Delete(tmp); } catch (Exception erro) when (erro is IOException or UnauthorizedAccessException) { }
            }
        }
        if (!Directory.Exists(leisNovas) && Directory.Exists(leis))
        {
            var temporaria = Path.Combine(itinerante, ".migracao-leis-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(temporaria);
                CopiarAcervo(leis, temporaria);
                Directory.Move(temporaria, leisNovas);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                usarLeisLocais = !Directory.Exists(leisNovas);
                try { Directory.Delete(temporaria, recursive: true); }
                catch (Exception erro) when (erro is IOException or UnauthorizedAccessException) { }
            }
        }
        return new Perfil(usarAjustesLocais ? local : itinerante, usarLeisLocais ? leis : leisNovas,
            usarAjustesLocais, usarLeisLocais);
    }

    static void CopiarAcervo(string origem, string destino)
    {
        var fila = new Stack<(DirectoryInfo Origem, string Destino)>();
        fila.Push((new DirectoryInfo(origem), destino));
        while (fila.TryPop(out var par))
        {
            if (EhLink(par.Origem)) throw new IOException("A biblioteca contém um atalho de pasta.");
            foreach (var item in par.Origem.EnumerateFileSystemInfos())
            {
                if (item.Name.Equals(".entrada", StringComparison.OrdinalIgnoreCase) ||
                    item.Extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase) || EhLink(item)) continue;
                var caminho = Path.Combine(par.Destino, item.Name);
                if (item is DirectoryInfo sub)
                {
                    Directory.CreateDirectory(caminho);
                    fila.Push((sub, caminho));
                }
                else File.Copy(item.FullName, ArquivoGerado.Caminho(caminho));
            }
        }

        static bool EhLink(FileSystemInfo item) =>
            (item.Attributes & FileAttributes.ReparsePoint) != 0 && item.LinkTarget is not null;
    }

    static readonly Lazy<PerfisWebView2> perfisWeb = new(() => new(Raiz));
    public static PerfisWebView2 PerfisWeb => perfisWeb.Value;

    /// <summary>Pasta do navegador sem extensões, criada se faltar.</summary>
    public static string WebView2()
    {
        var pasta = PerfisWeb.Documentos;
        Directory.CreateDirectory(pasta);
        return pasta;
    }
}
