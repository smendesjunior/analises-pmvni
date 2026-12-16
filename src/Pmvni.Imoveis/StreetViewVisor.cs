using System.Globalization;
using System.Text.Json;
using NetTopologySuite.Geometries;

namespace Pmvni.Imoveis;

/// <summary>Referência local da fachada. As imagens e a escolha final do panorama ficam no Google Maps.</summary>
public sealed record VistaDaRua(Uri Url, string Via, bool Referencia3d);

public sealed class StreetViewVisor
{
    const string Prefixo = "https://www.google.com/maps/@?api=1&map_action=pano&viewpoint=";
    sealed record Referencia(Coordinate Interior, Coordinate Camera, double Rumo);
    readonly Dictionary<string, List<Referencia>> porTerreno = [];

    // O índice fica na memória da aba. Não carregamos a geometria 3D para desenhar o mapa 2D.
    public static StreetViewVisor Ler(ReadOnlyMemory<byte> dados)
    {
        var resultado = new StreetViewVisor();
        using var doc = JsonDocument.Parse(dados);
        var raiz = doc.RootElement;
        var ox = raiz.GetProperty("ox").GetDouble();
        var oy = raiz.GetProperty("oy").GetDouble();
        if (!raiz.TryGetProperty("lotBuildings", out var itens)) return resultado;
        foreach (var r in itens.EnumerateArray())
        {
            if (r.ValueKind != JsonValueKind.Array || r.GetArrayLength() < 5 ||
                r[0].ValueKind != JsonValueKind.String || Inscricoes.Terreno(r[0].GetString()) is not { } chave ||
                r[4] is not { ValueKind: JsonValueKind.Array } p || p.GetArrayLength() < 3) continue;
            static bool Numero(JsonElement e, out double v)
            {
                v = 0;
                return e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out v) && double.IsFinite(v);
            }
            if (!Numero(r[1], out var x) || !Numero(r[2], out var z) || !Numero(p[0], out var lat) ||
                !Numero(p[1], out var lon) || !Numero(p[2], out var rumo) || !Valido(lat, lon, rumo)) continue;
            if (!resultado.porTerreno.TryGetValue(chave, out var lista)) resultado.porTerreno[chave] = lista = [];
            lista.Add(new(new(ox + x, oy - z), Utm.DeGraus(lat, lon), rumo));
        }
        return resultado;
    }

    public VistaDaRua? ParaSelecao(BaseQgis b, FichaLote ficha)
    {
        var lote = ficha.LoteSelecionado;
        var alvo = new Coordinate(ficha.X, ficha.Y);
        var terreno = lote?.Geometria;
        if (terreno is null && ficha.Edificacao && b[Camada.Edificacoes] is { } camada &&
            (uint)ficha.Indice < (uint)camada.Feicoes.Count)
            terreno = camada.Feicoes[ficha.Indice].Geometria;
        if (terreno is not { IsEmpty: false } || !terreno.IsValid) return null;

        var inscricao = lote?.Atributo("InscImob") ?? ficha.Inscricao;
        var cadastro = b.Cadastro.RegistroUnico(inscricao);
        if (!ficha.Edificacao && lote is not null && b[Camada.Edificacoes] is { } predios)
        {
            // Em lotes profundos, apontar para a projeção principal em vez do miolo do quintal.
            var principal = predios.Perto(terreno.EnvelopeInternal)
                .Where(e => ReferenceEquals(b.LoteDaEdificacao(e), lote)).MaxBy(e => e.Geometria!.Area);
            if (principal?.Geometria is { IsEmpty: false } bloco) alvo = bloco.InteriorPoint.Coordinate;
        }
        var endereco = string.Join(" ", cadastro?.Campo("tipo_do_logradouro"), cadastro?.Campo("logradouro"));
        var frente = MobilidadePmu.FrenteDaVista(b, terreno, lote, alvo, endereco);
        // Inscrições podem estar repetidas ou ter mudado de posição. O ponto cadastral do
        // cenário deve pertencer a este terreno e a câmera deve ficar do lado da testada.
        if (Inscricoes.Terreno(inscricao) is { } chave && porTerreno.TryGetValue(chave, out var vistas))
        {
            foreach (var vista in vistas.OrderBy(v => v.Camera.Distance(frente?.Camera ?? alvo)))
            {
                var local = new Point(vista.Camera);
                if (!terreno.Covers(new Point(vista.Interior)) || terreno.Covers(local) ||
                    terreno.Distance(local) > 40 || (frente is { } f && (f.Eixo.Distance(local) > 7 ||
                    vista.Camera.Distance(f.Camera) > 18 || !MesmoLado(f.Camera, vista.Camera, f.Testada)))) continue;
                // Uma câmera antiga pode estar dentro de um lote vizinho na base atual, mesmo com o rumo correto.
                if (b[Camada.Lotes]?.Perto(local.EnvelopeInternal).Any(vizinho => vizinho.Geometria!.Covers(local)) == true) continue;
                var rumo = Rumo(vista.Camera, alvo);
                if (frente is null && Math.Abs(Math.IEEERemainder(rumo - vista.Rumo, 360)) > 40) continue;
                // A câmera registrada pode servir a vários prédios no mesmo lote.
                if (!ficha.Edificacao && Math.Abs(Math.IEEERemainder(rumo - vista.Rumo, 360)) <= 15) rumo = vista.Rumo;
                return new(Endereco(vista.Camera, rumo), frente?.Nome ?? "", true);
            }
        }
        return frente is null ? null : new(Endereco(frente.Camera, Rumo(frente.Camera, alvo)), frente.Nome, false);
    }

    static bool MesmoLado(Coordinate a, Coordinate b, Coordinate testada) =>
        (a.X - testada.X) * (b.X - testada.X) + (a.Y - testada.Y) * (b.Y - testada.Y) > 0;

    // O Maps usa o norte verdadeiro, não o norte da quadrícula UTM.
    static double Rumo(Coordinate camera, Coordinate alvo)
    {
        var (lat, lon) = Utm.ParaGraus(camera.X, camera.Y);
        var (lat2, lon2) = Utm.ParaGraus(alvo.X, alvo.Y);
        var graus = Math.Atan2((lon2 - lon) * Math.Cos(lat * Math.PI / 180), lat2 - lat) * 180 / Math.PI;
        return (graus + 360) % 360;
    }

    static Uri Endereco(Coordinate camera, double rumo)
    {
        var (lat, lon) = Utm.ParaGraus(camera.X, camera.Y);
        return new Uri(Prefixo + FormattableString.Invariant($"{lat:F7}%2C{lon:F7}&heading={rumo:F1}"));
    }

    static bool Valido(double lat, double lon, double rumo) =>
        lat is >= -90 and <= 90 && lon is >= -180 and <= 180 && rumo is >= -180 and <= 360;

    // Os links do 3D e das fichas de lugares chegam por NewWindowRequested.
    // Reconstituir o endereço somente com os números admitidos, sem repassar outros parâmetros.
    public static Uri? ValidarLink(string? texto)
    {
        if (texto is null || texto.Length > 200 || !texto.StartsWith(Prefixo, StringComparison.Ordinal)) return null;
        var partes = texto[Prefixo.Length..].Replace("%2C", ",", StringComparison.OrdinalIgnoreCase).Split("&heading=");
        var ponto = partes[0].Split(',');
        static bool LerNumero(string s, out double v) => double.TryParse(s,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v);
        double rumo = 0;
        if (partes.Length > 2 || ponto.Length != 2 || !LerNumero(ponto[0], out var lat) ||
            !LerNumero(ponto[1], out var lon) || (partes.Length == 2 && !LerNumero(partes[1], out rumo)) ||
            !Valido(lat, lon, rumo)) return null;
        var url = Prefixo + FormattableString.Invariant($"{lat:F7}%2C{lon:F7}");
        if (partes.Length == 2) url += FormattableString.Invariant($"&heading={rumo:F1}");
        return new Uri(url);
    }
}

public sealed partial class MobilidadePmu
{
    internal sealed record FrenteVista(string Nome, Geometry Eixo, Coordinate Testada, Coordinate Camera, double Nota);

    // Mesmos critérios de direção, projeção no segmento e bloqueio por vizinhos da análise SQLink.
    internal static FrenteVista? FrenteDaVista(BaseQgis b, Geometry terreno, Feicao? lote, Coordinate alvo, string endereco)
    {
        if (b[Camada.Logradouros] is not { } ruas) return null;
        var area = terreno.EnvelopeInternal.Copy();
        area.ExpandBy(AlcanceReferencia);
        var candidatas = ruas.Perto(area).Where(f => f.Geometria!.IsWithinDistance(terreno, AlcanceReferencia)).ToList();
        var nomeCadastro = ResolverNome(endereco, candidatas.Select(f => f.Atributo("NomeLogra") ?? ""));
        var borda = terreno.Boundary;
        var opcoes = new List<FrenteVista>();
        foreach (var rua in candidatas)
        {
            var eixo = rua.Geometria!;
            var nome = rua.Atributo("NomeLogra") ?? "";
            var limite = Math.Min(AlcanceReferencia, eixo.Distance(terreno) + 5);
            for (int i = 0; i < borda.NumGeometries; i++)
            {
                var pontos = borda.GetGeometryN(i).Coordinates;
                for (int j = 1; j < pontos.Length; j++)
                {
                    var lado = new LineSegment(pontos[j - 1], pontos[j]);
                    if (lado.Length < 1) continue;
                    // Uma testada oblíqua pode afastar-se do eixo perto de um dos extremos.
                    foreach (var fator in new[] { Math.Clamp(lado.ProjectionFactor(alvo), .1, .9), .5, .25, .75 })
                    {
                        var testada = lado.PointAlong(fator);
                        if (Projetar(eixo, testada, lado, limite) is not { } p || p.Distancia < 1) continue;
                        var trecho = new LineString([testada, p.Ponto]);
                        if (Atravessa(terreno, trecho) || b[Camada.Lotes]?.Perto(trecho.EnvelopeInternal)
                            .Any(f => !ReferenceEquals(f, lote) && Atravessa(f.Geometria!, trecho)) == true) continue;
                        // Uma pista paralela além da marginal (por exemplo, a BR-262) não é a rua da fachada.
                        if (candidatas.Any(f => f != rua && f.Geometria!.Crosses(trecho))) continue;
                        var nota = alvo.Distance(p.Ponto) + p.Distancia - Math.Min(10, lado.Length) * .4;
                        opcoes.Add(new(nome, eixo, testada, p.Ponto, nota));
                        break;
                    }
                }
            }
        }
        return opcoes.OrderByDescending(f => nomeCadastro is not null && Chave(f.Nome) == nomeCadastro)
            .ThenBy(f => f.Nota).FirstOrDefault();
    }
}
