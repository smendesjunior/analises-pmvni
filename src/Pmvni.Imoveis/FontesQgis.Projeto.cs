using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace Pmvni.Imoveis;

public static partial class FontesQgis
{
    static ArquivoFonte[] Projetos(string raiz, Dictionary<string, ArquivoFonte> arquivos) =>
        new[] { "Mapa PDM", "AUC_APP" }
            .Select(nome => arquivos.GetValueOrDefault(Path.Combine(raiz, nome + ".qgz"))
                ?? arquivos.GetValueOrDefault(Path.Combine(raiz, nome + ".qgs")))
            .OfType<ArquivoFonte>().ToArray();

    // Lê apenas as referências locais. Uma referência só poderá selecionar um arquivo já inventariado.
    static HashSet<string> Referencias(ArquivoFonte[] projetos, List<string> avisos, CancellationToken ct, out bool ilegivel)
    {
        ilegivel = false;
        var fontes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var projeto in projetos)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var arquivo = File.OpenRead(projeto.Caminho);
                using var zip = projeto.Caminho.EndsWith(".qgz", StringComparison.OrdinalIgnoreCase)
                    ? new ZipArchive(arquivo, ZipArchiveMode.Read) : null;
                var entradas = zip?.Entries.Where(e => e.Name.EndsWith(".qgs", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (entradas is not null && entradas.Length != 1)
                    throw new InvalidDataException("Era esperado um projeto .qgs no arquivo.");
                using var qgs = entradas?[0].Open() ?? arquivo;
                using var leitor = XmlReader.Create(qgs, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 64 * 1024 * 1024
                });
                var caminhos = new List<string>();
                while (leitor.IsStartElement("datasource") || leitor.ReadToFollowing("datasource"))
                {
                    ct.ThrowIfCancellationRequested();
                    var fonte = leitor.ReadElementContentAsString().Split('|', 2)[0].Trim();
                    if (!fonte.EndsWith(".shp", StringComparison.OrdinalIgnoreCase) &&
                        !fonte.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase)) continue;
                    if (Uri.TryCreate(fonte, UriKind.Absolute, out var uri) && uri.IsFile) fonte = uri.LocalPath;
                    caminhos.Add(Path.GetFullPath(fonte, Path.GetDirectoryName(projeto.Caminho)!));
                }
                fontes.UnionWith(caminhos);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or XmlException or ArgumentException)
            {
                ilegivel = true;
                avisos.Add($"Não foi possível conferir o projeto QGIS {projeto.Relativo}. Confira as fontes das camadas.");
            }
        }
        return fontes;
    }

    // Confere os bytes das fontes usadas, inclusive quando uma sincronização preserva tamanho e data.
    // Não lê rasters, cópias antigas ou outras bases. O cache reaproveita as geometrias e os índices.
    static string Identificar(string raiz, List<ArquivoFonte> arquivos, Dictionary<Camada, ArquivoFonte?> camadas,
        ArquivoFonte? cadastro, ArquivoFonte[] projetos, List<string> avisos, ref bool parcial, CancellationToken ct)
    {
        var usados = projetos.Select(p => p.Caminho).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var fonte in camadas.Values.OfType<ArquivoFonte>())
            foreach (var ext in new[] { ".shp", ".dbf", ".prj", ".cpg" })
                usados.Add(Path.ChangeExtension(fonte.Caminho, ext));
        if (cadastro is not null)
        {
            usados.Add(cadastro.Caminho);
            usados.Add(cadastro.Caminho + "-wal");
            usados.Add(cadastro.Caminho + "-journal");
        }
        var sqlink = Path.Combine(raiz, "SQLink PMU");
        bool Usado(ArquivoFonte f) => usados.Contains(f.Caminho) ||
            (string.Equals(Path.GetDirectoryName(f.Caminho), sqlink, StringComparison.OrdinalIgnoreCase)
                && Path.GetExtension(f.Caminho).ToLowerInvariant() is ".csv" or ".geojson");

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var conteudo = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var bloco = new byte[64 * 1024];
        void Caminho(string nome) => hash.AppendData(Encoding.UTF8.GetBytes(nome.ToUpperInvariant() + "\0"));
        Caminho(raiz);
        foreach (var f in arquivos.Where(Usado).OrderBy(a => a.Relativo, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            Caminho(f.Relativo);
            try
            {
                using var arquivo = new FileStream(f.Caminho, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 1, FileOptions.SequentialScan);
                int n;
                while ((n = arquivo.Read(bloco)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    conteudo.AppendData(bloco.AsSpan(0, n));
                }
                hash.AppendData(conteudo.GetHashAndReset());
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                conteudo.GetHashAndReset();
                parcial = true;
                avisos.Add($"Não foi possível conferir o conteúdo de {f.Relativo}.");
                hash.AppendData(new byte[32]);
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
