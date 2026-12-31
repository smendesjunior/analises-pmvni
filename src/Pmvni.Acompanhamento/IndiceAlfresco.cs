using System.Globalization;
using System.Text.RegularExpressions;

namespace Pmvni.Acompanhamento;

/// <summary>Índice por número e ano do processo. Os caminhos relativos funcionam nas duas cópias do acervo.</summary>
public sealed partial class IndiceAlfresco
{
    private readonly Dictionary<(int Numero, int Ano), List<string>> documentos = [];

    private readonly Dictionary<string, (long Tamanho, long ModificadoUtc)> arquivos = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, (long Tamanho, long ModificadoUtc)> Arquivos => arquivos;
    readonly List<string> lacunas = [];
    public IReadOnlyList<string> Lacunas => lacunas;
    public bool CoberturaCompleta => lacunas.Count == 0;

    // O acervo usa, entre outros, "11.175_2005-combinado", "Requerimento 142 2015"
    // e nomes que citam dois processos distintos. Sufixos de cópia ou de parte não são protocolos.
    [GeneratedRegex(@"(?<![0-9.])(?<numero>[0-9]+(?:\.[0-9]{3})*)\s*(?:[-_]+\s*|\s+)(?<ano>(?:19|20)[0-9]{2})(?![0-9])")]
    private static partial Regex ParesNoArquivo();

    [GeneratedRegex(@"^(?:(?:protocolo|requerimento|processo)\s+)?(?<numero>[0-9]+(?:\.[0-9]{3})*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ArquivoSemAno();

    [GeneratedRegex(@"^[´'\s]*(?<numero>[0-9]+(?:\.[0-9]+)*)(?:\s*[/_-]\s*(?<ano>[0-9]{4}|[0-9]{2}))?\s*$")]
    private static partial Regex ProtocoloDaLista();

    private IndiceAlfresco() { }

    public static IndiceAlfresco Criar(string pasta, CancellationToken cancelamento = default) =>
        Criar(pasta, cancelamento, diretorio => diretorio.GetFileSystemInfos());

    internal static IndiceAlfresco Criar(string pasta, CancellationToken cancelamento, Func<DirectoryInfo, FileSystemInfo[]> enumerar)
    {
        var indice = new IndiceAlfresco();
        var raiz = Path.GetFullPath(pasta);
        var pendentes = new Stack<DirectoryInfo>();
        pendentes.Push(new DirectoryInfo(raiz));
        while (pendentes.TryPop(out var atual))
        {
            cancelamento.ThrowIfCancellationRequested();
            FileSystemInfo[] itens;
            // Uma subpasta sem permissão fica de fora, sem interromper a indexação do acervo (a raiz inacessível ainda falha).
            try { itens = enumerar(atual); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException &&
                !string.Equals(atual.FullName.TrimEnd('\\'), raiz.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                indice.lacunas.Add(Path.GetRelativePath(raiz, atual.FullName));
                continue;
            }
            foreach (var item in itens)
            {
                cancelamento.ThrowIfCancellationRequested();
                if ((item.Attributes & FileAttributes.ReparsePoint) != 0 && item.LinkTarget is not null) continue;
                if (item is DirectoryInfo diretorio)
                {
                    // Pastas do OneDrive também podem ter ReparsePoint, sem serem links simbólicos.
                    pendentes.Push(diretorio);
                }
                else if (item.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    var relativo = Path.GetRelativePath(raiz, item.FullName);
                    if (indice.Incluir(relativo) && item is FileInfo arquivo)
                        indice.arquivos[relativo] = (arquivo.Length, arquivo.LastWriteTimeUtc.Ticks);
                }
            }
        }
        foreach (var caminhos in indice.documentos.Values)
            caminhos.Sort(StringComparer.OrdinalIgnoreCase);
        return indice;
    }

    private bool Incluir(string relativo)
    {
        var nome = Path.GetFileNameWithoutExtension(relativo);
        var chaves = new HashSet<(int, int)>();
        foreach (Match par in ParesNoArquivo().Matches(nome))
            if (Numero(par) is int numero)
                chaves.Add((numero, int.Parse(par.Groups["ano"].Value, CultureInfo.InvariantCulture)));

        if (chaves.Count == 0 && Numero(ArquivoSemAno().Match(nome)) is int semAno)
        {
            foreach (var parte in relativo.Split(Path.DirectorySeparatorChar).SkipLast(1).Reverse())
                if (int.TryParse(parte, NumberStyles.None, CultureInfo.InvariantCulture, out var ano) && ano is >= 1900 and <= 2099)
                {
                    chaves.Add((semAno, ano));
                    break;
                }
        }
        foreach (var chave in chaves)
        {
            if (!documentos.TryGetValue(chave, out var arquivos)) documentos[chave] = arquivos = [];
            arquivos.Add(relativo);
        }
        return chaves.Count != 0;
    }

    /// <summary>Todos os PDFs correspondentes, inclusive partes, cópias e exemplares sem capa.
    /// A lista vazia só comprova ausência quando <see cref="CoberturaCompleta"/> é verdadeira.</summary>
    public IReadOnlyList<string> Localizar(Alvara alvara)
    {
        return IdentificarProtocolo(alvara) is { } chave && documentos.TryGetValue(chave, out var arquivos) ? arquivos : [];
    }

    public static (int Numero, int Ano)? IdentificarProtocolo(Alvara alvara) => alvara.Identificacao;

    internal static (int Numero, int Ano)? IdentificarProtocolo(string texto, int ano)
    {
        var protocolo = ProtocoloDaLista().Match(texto);
        if (Numero(protocolo) is not int numero) return null;
        var explicito = protocolo.Groups["ano"].Value;
        if (explicito.Length == 4) ano = int.Parse(explicito, CultureInfo.InvariantCulture);
        if (explicito.Length == 2 && int.Parse(explicito, CultureInfo.InvariantCulture) != ano % 100) return null;
        // As primeiras abas trazem apenas o ano neste campo. Isso não é o número de um protocolo.
        if (explicito.Length == 0 && numero == ano) return null;
        return (numero, ano);
    }

    private static int? Numero(Match m) =>
        m.Success && int.TryParse(m.Groups["numero"].Value.Replace(".", ""), NumberStyles.None,
            CultureInfo.InvariantCulture, out var numero) && numero > 0 ? numero : null;
}
