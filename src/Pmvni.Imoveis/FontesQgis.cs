namespace Pmvni.Imoveis;

/// <summary>As camadas que o módulo usa, pelo nome lógico.</summary>
public enum Camada { Lotes, Edificacoes, Zoneamento, Logradouros, HidroApp, PerimetroUrbano, Auc, Limite, Loteamentos, Quadras, NumerosLote, CursosAgerh, FaixaDominioDer, Bairros, Numeracao }

/// <summary>Um arquivo encontrado na pasta QGIS (somente metadados).</summary>
public sealed record ArquivoFonte(string Caminho, string Relativo, long Tamanho, DateTime ModificadoUtc);

/// <summary>O resultado de "Verificar acesso e arquivos": o que cada camada usa (ou que falta), a base cadastral e os avisos.</summary>
public sealed record Inventario(string Pasta, IReadOnlyDictionary<Camada, ArquivoFonte?> Camadas, ArquivoFonte? BaseCadastral,
    IReadOnlyList<ArquivoFonte> Arquivos, IReadOnlyList<string> Avisos)
{
    internal bool LeituraParcial { get; init; }
    public string Identidade { get; init; } = "";
    public bool Utilizavel => BaseCadastral is not null || Camadas.Values.Any(c => c is not null)
        || Arquivos.Any(a => Path.GetFileName(a.Caminho).Equals("Mapa PDM.qgz", StringComparison.OrdinalIgnoreCase));
    public IEnumerable<Camada> Faltando => Camadas.Where(p => p.Value is null).Select(p => p.Key);
}

/// <summary>Localiza as fontes da base municipal, respeita a seleção do projeto QGIS e confere o conteúdo
/// dos arquivos de consulta. Links e junções não são seguidos durante a busca.</summary>
public static partial class FontesQgis
{
    public static string Rotulo(Camada c) => c switch
    {
        Camada.Numeracao => "Numeração predial",
        Camada.Lotes => "Lotes",
        Camada.Edificacoes => "Edificações (projeção)",
        Camada.Zoneamento => "Zoneamento",
        Camada.Logradouros => "Logradouros",
        Camada.HidroApp => "Hidrografia e faixa de APP",
        Camada.PerimetroUrbano => "Perímetro urbano",
        Camada.Auc => "Áreas urbanas consolidadas (AUC)",
        Camada.Limite => "Limite municipal",
        Camada.Loteamentos => "Loteamentos",
        Camada.Quadras => "Quadras",
        Camada.NumerosLote => "Números de lote",
        Camada.CursosAgerh => "Nomes dos cursos d'água (AGERH)",
        Camada.FaixaDominioDer => "Faixa de domínio do DER",
        _ => c.ToString(),
    };

    /// <summary>Caminhos conhecidos (relativos à pasta QGIS) e, depois da barra, o padrão de nome para a busca nas subpastas.</summary>
    static readonly Dictionary<Camada, (string Relativo, string Padrao)> Conhecidos = new()
    {
        [Camada.Bairros] = (@"shapes\Bairros.shp", "Bairros.shp"),
        [Camada.Numeracao] = (@"shapes\numeracao.shp", "numeracao.shp"),
        [Camada.Lotes] = (@"shapes\Lotes.shp", "Lotes.shp"),
        [Camada.Edificacoes] = (@"shapes\Edificacao.shp", "Edificacao.shp"),
        [Camada.Zoneamento] = (@"Zoneamento.shp", "Zoneamento*.shp"),
        [Camada.Logradouros] = (@"shapes\Logradouro.shp", "Logradouro.shp"),
        [Camada.HidroApp] = (@"shapes\Hidro_app.shp", "Hidro_app.shp"),
        [Camada.PerimetroUrbano] = (@"shapes\Per_urb_2022.shp", "Per_urb*.shp"),
        [Camada.Auc] = (@"shapes\AUC.shp", "AUC.shp"),
        [Camada.Limite] = (@"shapes\Limite_VNI.shp", "Limite_VNI.shp"),
        [Camada.Loteamentos] = (@"SHAPE_LOTEAMENTOS\NOME DO LOTEAMENTO.shp", "NOME DO LOTEAMENTO.shp"),
        [Camada.Quadras] = (@"SHAPE_LOTEAMENTOS\Quadras.shp", "Quadras.shp"),
        [Camada.NumerosLote] = (@"SHAPE_LOTEAMENTOS\NUMERO DO LOTE.shp", "NUMERO DO LOTE.shp"),
        [Camada.CursosAgerh] = (@"HIDROGRAFIA COM NOMES (AGERH-GEOBASES)\Cursos_dagua_AGERH_VNI.shp", "Cursos_dagua*.shp"),
        [Camada.FaixaDominioDer] = (@"shapes\Faixa_Dominio_DER.shp", "Faixa_Dominio_DER.shp"),
    };

    const string BaseConhecida = @"BASE_CADASTRAL_AUXILIAR\Base_Cadastral_Auxiliar.sqlite";

    public static bool TemFonteQgis(string pasta) =>
        File.Exists(Path.Combine(pasta, BaseConhecida)) || File.Exists(Path.Combine(pasta, @"shapes\Lotes.shp"))
        || File.Exists(Path.Combine(pasta, "Mapa PDM.qgz")) || Verificar(pasta, default, identificar: false).Utilizavel;

    /// <summary>Na sondagem rápida da pasta da análise, não confunda uma base só de desenho com um cadastro.</summary>
    public static bool TemFonteParaAnalise(string pasta)
    {
        var inventario = Verificar(pasta, default, identificar: false);
        return inventario.BaseCadastral is { Tamanho: > 0 } && inventario.Camadas[Camada.Lotes] is { Tamanho: > 0 } lotes
            && File.Exists(Path.ChangeExtension(lotes.Caminho, ".prj")) && File.Exists(Path.ChangeExtension(lotes.Caminho, ".dbf"));
    }

    static readonly HashSet<string> Extensoes = new(StringComparer.OrdinalIgnoreCase)
        { ".shp", ".shx", ".dbf", ".prj", ".cpg", ".sqlite", ".sqlite-wal", ".sqlite-journal", ".gpkg", ".geojson", ".tif", ".tiff", ".qgz", ".qgs" };

    public static Inventario Verificar(string pasta, CancellationToken ct = default) => Verificar(pasta, ct, identificar: true);

    static Inventario Verificar(string pasta, CancellationToken ct, bool identificar)
    {
        if (string.IsNullOrWhiteSpace(pasta)) throw new ArgumentException("Escolha a pasta dos arquivos QGIS em Ajustes › Pastas e fontes de dados.");
        var raiz = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pasta));
        if (!Directory.Exists(raiz)) throw new DirectoryNotFoundException($"A pasta {raiz} não está acessível (rede desconectada, unidade removida ou pasta apagada).");
        var arquivos = new List<ArquivoFonte>();
        var parcial = false;
        var sqlink = Path.Combine(raiz, "SQLink PMU");
        var avisos = new List<string>();
        var pendentes = new Stack<(string Pasta, int Nivel)>();
        pendentes.Push((raiz, 0));
        while (pendentes.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (atual, nivel) = pendentes.Pop();
            try
            {
                foreach (var e in new DirectoryInfo(atual).EnumerateFileSystemInfos())
                {
                    // Os marcadores do OneDrive também são pontos de nova análise. LinkTarget só aponta para links de verdade.
                    if ((e.Attributes & FileAttributes.ReparsePoint) != 0 && e.LinkTarget is not null)
                    {
                        avisos.Add($"Atalho não percorrido: {Relativo(raiz, e.FullName)}");
                        continue;
                    }
                    if (e is DirectoryInfo && nivel < 6) pendentes.Push((e.FullName, nivel + 1));
                    else if (e is FileInfo f && (Extensoes.Contains(f.Extension) ||
                        (atual.Equals(sqlink, StringComparison.OrdinalIgnoreCase) && f.Extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))))
                        arquivos.Add(new ArquivoFonte(f.FullName, Relativo(raiz, f.FullName), f.Length, f.LastWriteTimeUtc));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                parcial = true;
                avisos.Add($"Leitura parcial de {Relativo(raiz, atual)}: {e.Message}");
            }
        }

        var porCaminho = arquivos.ToDictionary(a => a.Caminho, StringComparer.OrdinalIgnoreCase);
        var projetos = Projetos(raiz, porCaminho);
        var referencias = Referencias(projetos, avisos, ct, out var projetoIlegivel);
        parcial |= projetoIlegivel;
        var camadas = new Dictionary<Camada, ArquivoFonte?>();
        foreach (var (camada, (rel, padrao)) in Conhecidos)
        {
            if (projetoIlegivel) { camadas[camada] = null; continue; }
            var candidatos = arquivos.Where(a => Casa(Path.GetFileName(a.Caminho), padrao))
                .OrderBy(a => a.Relativo, StringComparer.OrdinalIgnoreCase).ToArray();
            var indicadas = referencias.Where(r => Casa(Path.GetFileName(r), padrao)).ToArray();
            ArquivoFonte? achado;
            if (indicadas.Length == 1 && porCaminho.TryGetValue(indicadas[0], out achado))
            {
                if (candidatos.Length > 1)
                    avisos.Add($"{Rotulo(camada)} com várias fontes. O projeto QGIS indica {achado.Relativo}.");
            }
            else if (indicadas.Length > 0 || candidatos.Length > 1)
            {
                camadas[camada] = null;
                var conflito = indicadas.Length == 1 ? "Arquivo indicado pelo projeto QGIS não encontrado na pasta" : "Fontes em conflito";
                avisos.Add($"{Rotulo(camada)} indisponível. {conflito}. Confira o projeto QGIS e as fontes: " +
                    string.Join(", ", candidatos.Select(a => a.Relativo).Concat(indicadas.Select(Path.GetFileName)).Distinct()) + ".");
                continue;
            }
            else achado = candidatos.SingleOrDefault();
            if (achado is null && camada is (Camada.FaixaDominioDer or Camada.Numeracao or Camada.Bairros)) continue; // complemento opcional da base municipal
            camadas[camada] = achado;
            if (achado is null) { avisos.Add($"Camada não encontrada: {Rotulo(camada)} ({Path.GetFileName(rel)})."); continue; }
            foreach (var ext in new[] { ".shx", ".dbf", ".prj" })
                if (!porCaminho.ContainsKey(Path.ChangeExtension(achado.Caminho, ext)))
                    avisos.Add($"{Rotulo(camada)}: falta o arquivo {ext} ao lado de {achado.Relativo}.");
        }
        var baseCad = porCaminho.GetValueOrDefault(Path.Combine(raiz, BaseConhecida));
        if (baseCad is null)
        {
            var indicadas = referencias.Where(r => r.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase)).ToArray();
            var alternativas = arquivos.Where(a => a.Caminho.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.Relativo, StringComparer.OrdinalIgnoreCase).ToArray();
            if (!projetoIlegivel && indicadas.Length == 1) baseCad = porCaminho.GetValueOrDefault(indicadas[0]);
            else if (!parcial && indicadas.Length == 0 && alternativas.Length == 1) baseCad = alternativas[0];
            if (baseCad is null && (indicadas.Length > 0 || alternativas.Length > 0))
            {
                parcial = true;
                avisos.Insert(0, "Base cadastral em conflito. Selecione a pasta com a base cadastral oficial ou confira a indicação no projeto QGIS. " +
                    string.Join(", ", alternativas.Select(a => a.Relativo)));
            }
            else if (baseCad is null) avisos.Insert(0, "Base cadastral (.sqlite) não encontrada: a pesquisa precisa dela. Confira se escolheu a pasta \"2 - QGIS\".");
        }
        if (arquivos.Count == 0) avisos.Insert(0, "Nenhum arquivo QGIS reconhecido nesta pasta.");
        var identidade = identificar ? Identificar(raiz, arquivos, camadas, baseCad, projetos, avisos, ref parcial, ct) : "";
        return new Inventario(raiz, camadas, baseCad, arquivos, avisos) { LeituraParcial = parcial, Identidade = identidade };
    }

    static bool Casa(string nome, string padrao)
    {
        if (!padrao.Contains('*')) return string.Equals(nome, padrao, StringComparison.OrdinalIgnoreCase);
        var partes = padrao.Split('*');
        return nome.StartsWith(partes[0], StringComparison.OrdinalIgnoreCase) && nome.EndsWith(partes[^1], StringComparison.OrdinalIgnoreCase);
    }

    static string Relativo(string raiz, string caminho) => Path.GetRelativePath(raiz, caminho);

    /// <summary>Texto curto do inventário para os Ajustes.</summary>
    public static string Resumo(Inventario i)
    {
        var ok = i.Camadas.Count(p => p.Value is not null);
        var linhas = new List<string>
        {
            i.BaseCadastral is { } b ? $"Base cadastral: {b.Relativo} ({b.ModificadoUtc.ToLocalTime():dd/MM/yyyy HH:mm})." : "Base cadastral: não encontrada.",
            $"Camadas: {ok} de {i.Camadas.Count} encontradas; {i.Arquivos.Count} arquivos reconhecidos.",
        };
        if (i.Faltando.Any()) linhas.Add("Faltam: " + string.Join(", ", i.Faltando.Select(Rotulo)) + ".");
        if (i.Camadas.GetValueOrDefault(Camada.Zoneamento) is { } zona) linhas.Add("Zoneamento: " + zona.Relativo + ".");
        linhas.AddRange(i.Avisos.Where(a => a.Contains("projeto QGIS", StringComparison.OrdinalIgnoreCase)));
        return string.Join("\n", linhas);
    }
}
