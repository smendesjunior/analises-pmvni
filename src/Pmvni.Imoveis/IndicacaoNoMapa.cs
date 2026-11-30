using System.Globalization;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Utilities;

namespace Pmvni.Imoveis;

/// <summary>Como o analista indicou o terreno no seletor do mapa (2026-11-29): clicando num lote da base ou desenhando a região.</summary>
public enum ModoIndicacao { Lote, Regiao }

/// <summary>O terreno indicado à mão no seletor do mapa (2026-11-29), quando a consulta automática não identificou o lote (consulta sem
/// feição, resultado CANDIDATO ou situação A_CONFIRMAR). <see cref="Feicao"/> é o índice na camada Lotes (o mesmo de
/// <c>consulta_qgis.feicao</c>); <see cref="Vertices"/>, no modo região, os vértices do polígono em UTM (SIRGAS 2000 / UTM 24S, metros),
/// sem repetir o primeiro no fim.</summary>
public sealed record IndicacaoTerreno(ModoIndicacao Modo, int? Feicao, IReadOnlyList<(double X, double Y)> Vertices)
{
    public static IndicacaoTerreno DoLote(int feicao) => new(ModoIndicacao.Lote, feicao, []);
    public static IndicacaoTerreno DaRegiao(IReadOnlyList<(double X, double Y)> vertices) => new(ModoIndicacao.Regiao, null, vertices);
}

/// <summary>A parte sem tela do seletor do terreno (2026-11-29): confere a escolha (lote existente ou polígono desenhado) e gera o mapa
/// nativo do mesmo jeito que "Atualizar do QGIS" (<see cref="MapaLocalizacao.Gerar"/>), tendo a escolha como o lote do projeto.</summary>
public static class IndicacaoNoMapa
{
    /// <summary>A menor e a maior área aceitas para a região desenhada (m²): menos que isto é um clique errado; mais, não é um terreno.</summary>
    public const double AreaMinima = 10, AreaMaxima = 500_000;
    /// <summary>Quantos vértices a região pode ter (a página fecha o polígono antes disto).</summary>
    public const int VerticesMaximos = 200;

    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>O polígono da região desenhada (válido, em UTM); null com o <paramref name="motivo"/> quando não serve: menos de três
    /// vértices, coordenadas fora de UTM, área fora dos limites ou uma forma que se cruza e não tem conserto.</summary>
    public static Polygon? Poligono(IReadOnlyList<(double X, double Y)> vertices, out string? motivo)
    {
        motivo = null;
        var pts = new List<Coordinate>();
        foreach (var (x, y) in vertices ?? [])
        {
            if (!double.IsFinite(x) || !double.IsFinite(y) || x is < 100_000 or > 900_000 || y is < 1_000_000 or > 10_000_000)
            {
                motivo = "A região tem pontos fora do sistema SIRGAS 2000 / UTM 24S.";
                return null;
            }
            var c = new Coordinate(Math.Round(x, 3), Math.Round(y, 3));
            if (pts.Count == 0 || !pts[^1].Equals2D(c)) pts.Add(c);
        }
        if (pts.Count > 1 && pts[0].Equals2D(pts[^1])) pts.RemoveAt(pts.Count - 1);
        if (pts.Count < 3) { motivo = "Marque pelo menos três pontos para fechar a região."; return null; }
        if (pts.Count > VerticesMaximos) { motivo = $"A região tem pontos demais (máximo {VerticesMaximos})."; return null; }
        pts.Add(pts[0].Copy());
        Geometry g = Shapefile.Fabrica.CreatePolygon(pts.ToArray());
        if (!g.IsValid)
        {
            // uma forma em "laço" (linhas que se cruzam): conserta; se virar mais de um pedaço, fica o maior
            g = GeometryFixer.Fix(g);
            if (g is MultiPolygon mp && mp.NumGeometries > 0)
                g = Enumerable.Range(0, mp.NumGeometries).Select(mp.GetGeometryN).MaxBy(x => x.Area)!;
        }
        if (g is not Polygon p || p.IsEmpty || !p.IsValid) { motivo = "A região desenhada não forma um polígono. Desenhe de novo sem cruzar as linhas."; return null; }
        if (p.Area < AreaMinima) { motivo = $"A região é pequena demais ({M2(p.Area)}). Aproxime o mapa e desenhe o terreno inteiro."; return null; }
        if (p.Area > AreaMaxima) { motivo = $"A região é grande demais ({M2(p.Area)}) para ser um terreno."; return null; }
        p.Normalize();
        return p;
    }

    /// <summary>O lote da camada Lotes na posição <paramref name="feicao"/>, com polígono; null se não há.</summary>
    public static Feicao? Lote(BaseQgis b, int feicao) =>
        b[Camada.Lotes] is { } lotes && feicao >= 0 && feicao < lotes.Feicoes.Count && lotes.Feicoes[feicao] is { Geometria: Polygon or MultiPolygon } f
            && !f.Geometria.IsEmpty ? f : null;

    /// <summary>Por que a indicação não serve nesta base (null = serve).</summary>
    public static string? Recusa(BaseQgis b, IndicacaoTerreno i)
    {
        if (b[Camada.Lotes] is null) return "A base QGIS não tem a camada de lotes.";
        switch (i.Modo)
        {
            case ModoIndicacao.Lote:
                return i.Feicao is { } f && Lote(b, f) is not null ? null : "O lote escolhido não tem polígono na camada de lotes da base atual.";
            default:
                if (Poligono(i.Vertices, out var motivo) is not { } p) return motivo;
                var limite = b[Camada.Limite];
                if (limite is not null && limite.Feicoes.Any(x => x.Geometria is { IsEmpty: false })
                    && !limite.Perto(p.EnvelopeInternal).Any(x => x.Geometria is { IsEmpty: false } g && g.Intersects(p)))
                    return "A região desenhada fica fora do limite do município.";
                return null;
        }
    }

    /// <summary>Os lotes da base que a região cobre em boa parte (mais de 50% da área do lote ou mais de 50% da região), maiores primeiro:
    /// para o seletor dizer "a região cobre o lote X" e para a ficha.</summary>
    public static IReadOnlyList<Feicao> LotesNaRegiao(BaseQgis b, Polygon regiao)
    {
        if (b[Camada.Lotes] is not { } lotes) return [];
        var r = new List<(Feicao F, double A)>();
        foreach (var f in lotes.Perto(regiao.EnvelopeInternal))
        {
            if (f.Geometria is not { IsEmpty: false } g || !g.Intersects(regiao)) continue;
            double inter;
            try { inter = g.Intersection(regiao).Area; }
            catch (TopologyException) { continue; }
            if (inter > 0.5 * g.Area || inter > 0.5 * regiao.Area) r.Add((f, inter));
        }
        return r.OrderByDescending(x => x.A).Select(x => x.F).ToList();
    }

    /// <summary>O mapa nativo da indicação, como "Atualizar do QGIS" faria com o lote certo. No modo lote, o lote da base. No modo região,
    /// o polígono desenhado é o lote do projeto: a inscrição do relatório (<paramref name="inscricaoDoRelatorio"/>, se houver) identifica o
    /// terreno no quadro e no cadastro, e a área é a calculada do desenho.</summary>
    public static MapaGerado Gerar(BaseQgis b, IndicacaoTerreno i, OpcoesMapa opcoes, string? inscricaoDoRelatorio)
    {
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(i);
        if (Recusa(b, i) is { } recusa) throw new InvalidDataException(recusa);
        if (i.Modo == ModoIndicacao.Lote)
        {
            var lote = Lote(b, i.Feicao!.Value)!;
            return MapaLocalizacao.Gerar(b, lote.Geometria!, [lote], opcoes);
        }
        var p = Poligono(i.Vertices, out _)!;
        // A feição da região: fora da camada (índice -1), sem área da base; os lotes que ela cobre continuam desenhados como vizinhos.
        var atributos = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["InscImob"] = Inscricoes.Normalizar(inscricaoDoRelatorio) ?? (inscricaoDoRelatorio ?? "").Trim(),
        };
        return MapaLocalizacao.Gerar(b, p, [new Feicao(-1, p, atributos)], opcoes);
    }

    /// <summary>A área do terreno indicado (m²): a do atributo AREA do lote (a da base), senão a calculada do desenho; a da região
    /// desenhada; null se a indicação não serve.</summary>
    public static double? Area(BaseQgis b, IndicacaoTerreno i)
    {
        if (i.Modo == ModoIndicacao.Regiao) return Poligono(i.Vertices, out _)?.Area;
        if (i.Feicao is not { } f || Lote(b, f) is not { } lote) return null;
        return AnaliseImovel.Numero(lote.Atributo("AREA")) is double a && a > 0 ? a : lote.Geometria!.Area;
    }

    /// <summary>"região de 340,98 m²" ou "lote 01.02.003.0004.001" (o rótulo da versão do mapa e do histórico).</summary>
    public static string Rotulo(BaseQgis? b, IndicacaoTerreno i)
    {
        if (i.Modo == ModoIndicacao.Regiao)
            return Poligono(i.Vertices, out _) is { } p ? "região de " + M2(p.Area) : "região desenhada";
        var insc = b is not null && i.Feicao is { } f && Lote(b, f) is { } lote ? lote.Atributo("InscImob")?.Trim() : null;
        return string.IsNullOrEmpty(insc) ? "lote da feição " + i.Feicao?.ToString(CultureInfo.InvariantCulture) : "lote " + Inscricoes.Formatar(insc);
    }

    static string M2(double v) => v.ToString("N2", Br) + " m²";
}
