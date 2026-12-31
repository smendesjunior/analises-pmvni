using System.Globalization;
using System.Text.RegularExpressions;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Distance;
using NetTopologySuite.Operation.Union;

namespace Pmvni.Imoveis;

/// <summary>Leitura cartográfica comum à ficha, à demarcação e ao relatório. As larguras vêm da base.
/// O traçado do eixo não informa a borda da calha nem a orientação jurídica das margens.</summary>
internal static partial class CondicionantesTerritoriais
{
    internal const int MaiorFaixa = 500, RaioConsulta = 250;
    internal const string Indisponivel = "Camada indisponível na base consultada";
    internal const string Incompleta = "Cobertura incompleta · conferir na fonte";
    internal const string Ressalva = "Triagem cartográfica. Confira o PDM vigente, as margens, o diagnóstico socioambiental e os limites oficiais das faixas viárias. A base não avalia todas as restrições, como nascentes, risco de inundação e declividade.";

    // 1530 e 3015 são as classes efetivamente documentadas nos dois projetos QGIS municipais.
    // Nunca dividir "100", concatenar dígitos de texto livre ou aceitar 0 como ausência de restrição.
    [GeneratedRegex(@"^([0-9]{1,3})(?:[.,]0+)?\s*m?(?:\s*[/;]\s*([0-9]{1,3})(?:[.,]0+)?\s*m?)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Medida();

    public static List<int> Larguras(string? texto)
    {
        var valor = texto?.Trim();
        if (valor is null or "" || valor.Length > 32) return [];
        if (valor.StartsWith("1530", StringComparison.Ordinal) || valor.StartsWith("3015", StringComparison.Ordinal))
            return valor.Length == 4 || (valor.Length >= 6 && valor[4] is '.' or ',' && valor.AsSpan(5).IndexOfAnyExcept('0') < 0)
                ? [15, 30] : [];
        var m = Medida().Match(valor);
        if (!m.Success) return [];
        int Numero(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
        int a = Numero(1), b = m.Groups[2].Success ? Numero(2) : a;
        if (a is < 1 or > MaiorFaixa || b is < 1 or > MaiorFaixa) return [];
        return a == b ? [a] : [Math.Min(a, b), Math.Max(a, b)];
    }

    public static (double Dist, (Coordinate Lote, Coordinate Linha)? Par) Distancia(Geometry linha, Geometry lote)
    {
        var operacao = new DistanceOp(lote, linha);
        var d = operacao.Distance();
        if (d == 0) return (0, null);
        var pts = operacao.NearestPoints();
        return (d, (pts[0], pts[1]));
    }

    public static List<CursoDagua> Cursos(BaseQgis b, Geometry lote)
    {
        var rios = new List<CursoDagua>();
        if (b[Camada.HidroApp] is not { } camada) return rios;
        var janela = lote.EnvelopeInternal.Copy();
        janela.ExpandBy(MaiorFaixa);
        foreach (var h in camada.Perto(janela))
        {
            if (h.Geometria is not (LineString or MultiLineString)) continue;
            var faixas = Larguras(h.Atributo("APP"));
            var raio = Math.Max(RaioConsulta, faixas.LastOrDefault());
            if (h.Geometria.EnvelopeInternal.Distance(lote.EnvelopeInternal) > raio) continue;
            var (dist, par) = Distancia(h.Geometria, lote);
            if (dist > raio) continue;
            var tipo = h.Atributo("TIPO")?.Trim();
            // A comparação usa a distância sem arredondamento. Contato e margem desconhecida requerem conferência.
            var sobrepoe = faixas.Count > 0 && dist < faixas[0];
            rios.Add(new CursoDagua(string.IsNullOrEmpty(tipo) ? "Curso d'água" : tipo, Math.Round(dist, 1),
                faixas, sobrepoe, h.Indice, par?.Lote, par?.Linha)
            {
                ConferirFaixa = !sobrepoe && (faixas.Count == 0 || dist <= faixas[^1]),
                PontoReferencia = par?.Linha ?? new DistanceOp(lote, h.Geometria).NearestPoints()[1]
            });
        }
        // Um quarto curso pode ser o único a alcançar o lote. O texto, a largura, a cota e o nome
        // precisam corresponder à mesma feição, mesmo quando há outro eixo mais perto.
        return rios.OrderByDescending(r => r.AtingeLote).ThenByDescending(r => r.ConferirFaixa)
            .ThenBy(r => r.Distancia).ThenBy(r => r.Feicao).ToList();
    }

    public static string? FaltaEixoBr262(BaseQgis b) => b[Camada.Logradouros]?.CoberturaIncompleta == true ? Incompleta : b.TemEixoBr262 ? null :
        b[Camada.Logradouros] is not { Feicoes.Count: > 0 } ? Indisponivel : "Eixo não identificado na camada de logradouros";

    public static FaixaBr262? Rodovia(BaseQgis b, Geometry lote, double dominio)
    {
        if (!b.TemEixoBr262 || b[Camada.Logradouros] is not { } vias || !double.IsFinite(dominio) || dominio <= 0) return null;
        var raio = Math.Max(dominio, RaioConsulta);
        var janela = lote.EnvelopeInternal.Copy();
        janela.ExpandBy(raio);
        var melhor = double.PositiveInfinity;
        FaixaBr262? faixa = null;
        foreach (var via in vias.Perto(janela))
        {
            if (via.Geometria is not (LineString or MultiLineString) || !MapaLocalizacao.EhBr262(via.Atributo("NomeLogra") ?? "")) continue;
            var (dist, par) = Distancia(via.Geometria, lote);
            if (dist > raio || dist >= melhor) continue;
            melhor = dist;
            faixa = new(Math.Round(dist, 1), dominio, par?.Linha, dist < dominio, par?.Lote);
        }
        return faixa;
    }

    public static string? Cobertura(BaseQgis b, Geometry lote, Camada chave, params string[] campos)
    {
        if (b[chave] is not { Feicoes.Count: > 0 } camada) return null;
        try
        {
            var partes = new List<Geometry>();
            var nomes = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            bool integral = false;
            foreach (var f in camada.Perto(lote.EnvelopeInternal))
            {
                if (f.Geometria is not (Polygon or MultiPolygon) || !f.Geometria.Relate(lote, "T********")) continue;
                if (campos.Select(f.Atributo).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) is { } nome) nomes.Add(nome.Trim());
                partes.Add(f.Geometria);
                integral |= f.Geometria.Covers(lote);
            }
            if (partes.Count == 0) return camada.CoberturaIncompleta ? Incompleta : "";
            if (!integral && partes.Count > 1) integral = UnaryUnionOp.Union(partes).Covers(lote);
            var descricao = nomes.Count > 0 ? string.Join(" / ", nomes) : "sem identificação na camada";
            if (chave == Camada.Loteamentos && partes.Count > 1)
            {
                var sobrepostas = partes.Sum(p => p.Intersection(lote).Area) - UnaryUnionOp.Union(partes).Intersection(lote).Area > 0.0001;
                descricao = (sobrepostas ? "Loteamentos sobrepostos" : "Mais de um loteamento") + " · " + descricao;
            }
            if (!integral) descricao = "Cobertura parcial · " + descricao;
            return camada.CoberturaIncompleta ? Incompleta + " · " + descricao : descricao;
        }
        catch (TopologyException) { return "Geometria a conferir"; }
    }

    [GeneratedRegex(@"\bAPP\b|PRESERVA|(?:A|\uFFFD)REA\s*VERDE", RegexOptions.CultureInvariant)]
    private static partial Regex Preservacao();

    public static string? AreaVerde(BaseQgis b, Geometry lote)
    {
        var marcas = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (camada, campo) in new[] { (Camada.Quadras, "QUADRA"), (Camada.NumerosLote, "LOTE") })
        {
            if (b[camada] is not { } c) continue;
            foreach (var f in c.Perto(lote.EnvelopeInternal))
                if (f.Atributo(campo) is { } nome && Preservacao().IsMatch(DeteccaoPesquisa.Chave(nome)))
                {
                    try
                    {
                        if (f.Geometria!.Relate(lote, "T********"))
                            marcas.Add(nome.Trim());
                    }
                    catch (TopologyException) { }
                }
        }
        return marcas.Count == 0 ? null : string.Join(" / ", marcas);
    }

    public static DadoLocalizacao Hidrografia(BaseQgis b, IReadOnlyList<CursoDagua> cursos, string nome = "", bool nomeAgerh = false)
    {
        const string grupo = MapaLocalizacao.GrupoZona, rotulo = "APP / rio";
        if (b[Camada.HidroApp] is not { Feicoes.Count: > 0 }) return new(grupo, rotulo, Indisponivel);
        var incompleta = b[Camada.HidroApp]!.CoberturaIncompleta;
        if (incompleta && cursos.Count == 0) return new(grupo, rotulo, Incompleta, "A CONFERIR", "a");
        if (cursos.Count == 0)
            return new(grupo, rotulo, $"Sem eixo municipal a até {RaioConsulta} m. Conferir em campo.");
        var rio = cursos[0];
        var largura = rio.App.Count > 0 ? string.Join(" / ", rio.App.Select(x => $"{x} m")) : "não informada";
        var identificacao = nome.Length > 0 && !rio.Canalizado ? nome : rio.Tipo;
        var valor = $"{identificacao} · eixo a {MapaLocalizacao.Num(rio.Distancia, 1)} m · faixa na base {largura}";
        var nota = rio.Canalizado ? "Conferir canalização e diagnóstico socioambiental." : "Conferir a borda da calha e a margem aplicável.";
        if (nomeAgerh && !rio.Canalizado) nota += " Nome aproximado pela AGERH/GEOBASES-ES.";
        if (cursos.Any(c => c.App.Count == 2 && (c.AtingeLote || c.ConferirFaixa))) nota += " O desenho usa a maior faixa nos dois lados.";
        var outros = cursos.Skip(1).Where(c => c.AtingeLote || c.ConferirFaixa).ToArray();
        if (outros.Any(c => c.Canalizado != rio.Canalizado))
            nota += rio.Canalizado ? " Há também curso aberto. Conferir a borda da calha e a margem aplicável."
                : " Conferir também a canalização e o diagnóstico socioambiental.";
        else if (outros.Length > 0) nota += " Há outros trechos a verificar.";
        if (outros.Any(c => c.App.Count == 0)) nota += " Há trecho sem largura informada.";
        if (incompleta) nota = Incompleta + ". " + nota;
        if (!incompleta && !rio.AtingeLote && !rio.ConferirFaixa)
            return new(grupo, rotulo, "Sem sobreposição na base · " + valor, Nota: nota);
        return new(grupo, rotulo, valor, rio.AtingeLote ? "SOBREPOSIÇÃO NA BASE" : "FAIXA A CONFERIR",
            rio.AtingeLote ? "r" : "a", nota);
    }
}

internal sealed record ZoneamentoLote(string Zona, string Motivo, IReadOnlyList<ParteZona> Partes)
{
    public string Descricao => Zona.Length > 0 ? Zona : Motivo;

    public static ZoneamentoLote Consultar(BaseQgis b, Geometry lote)
    {
        if (b[Camada.Zoneamento] is not { Feicoes.Count: > 0 } camada)
            return new("", CondicionantesTerritoriais.Indisponivel, []);
        var resultado = Cruzar(lote, camada.Perto(lote.EnvelopeInternal));
        return camada.CoberturaIncompleta
            ? resultado with { Zona = "", Motivo = CondicionantesTerritoriais.Incompleta }
            : resultado;
    }

    public static ZoneamentoLote Cruzar(Geometry lote, IEnumerable<Feicao> zonas)
    {
        try
        {
            var partes = new Dictionary<string, Geometry>(StringComparer.OrdinalIgnoreCase);
            if (!lote.IsValid || lote.Area <= 0) return Invalida();
            foreach (var f in zonas)
            {
                if (f.Geometria is not (Polygon or MultiPolygon)) continue;
                if (!f.Geometria.IsValid) return Invalida();
                var recorte = f.Geometria.Covers(lote) ? lote : lote.Intersection(f.Geometria);
                if (recorte.Area <= 0) continue;
                var nome = f.Atributo("ZONA")?.Trim() ?? "";
                partes[nome] = partes.TryGetValue(nome, out var anterior) ? anterior.Union(recorte) : recorte;
            }
            var areas = partes.Select(p => new ParteZona(p.Key.Length > 0 ? p.Key : "sem sigla na base", p.Value.Area, p.Value.Area / lote.Area * 100))
                .OrderByDescending(p => p.Area).ThenBy(p => p.Zona, StringComparer.Ordinal).ToList();
            if (partes.Count > 1)
            {
                var uniao = UnaryUnionOp.Union(partes.Values);
                var motivo = "Mais de uma zona (" + string.Join(", ", areas.Select(p => p.Zona).Order(StringComparer.Ordinal)) + ")";
                if (!uniao.Covers(lote)) motivo += " · cobertura parcial";
                if (areas.Sum(a => a.Area) - uniao.Area > 0.0001) motivo += " · sobreposição entre zonas";
                return new("", motivo, areas);
            }
            if (partes.Count == 1 && partes.First() is var par && par.Key.Length > 0 && par.Value.Covers(lote))
                return new(par.Key, "Cobertura integral", areas);
            return new("", "Cobertura cartográfica parcial ou sem zona identificada", areas);
        }
        catch (TopologyException) { return Invalida(); }
        static ZoneamentoLote Invalida() => new("", "Geometria inválida na base cartográfica", []);
    }
}
