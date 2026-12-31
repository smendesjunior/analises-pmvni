using NetTopologySuite.Geometries;

namespace Pmvni.Imoveis;

/// <summary>Estima a extensão da divisa exterior voltada para uma via. Usa os mesmos critérios
/// de direção e travessia da vinculação ao SQLink. Não soma prolongamentos ou trechos repetidos.</summary>
internal static class TestadaEstimada
{
    static IEnumerable<LineSegment> Segmentos(Geometry forma)
    {
        for (int i = 0; i < forma.NumGeometries; i++)
        {
            var parte = forma.GetGeometryN(i);
            var pontos = (parte is Polygon p ? p.ExteriorRing : parte).Coordinates;
            for (var j = 1; j < pontos.Length; j++)
                if (!pontos[j - 1].Equals2D(pontos[j])) yield return new(pontos[j - 1], pontos[j]);
        }
    }

    public static double Medir(Geometry lote, IEnumerable<Geometry> vias, Feicao[] vizinhos, double alcance)
    {
        var eixos = vias.SelectMany(Segmentos).ToArray();
        double total = 0;
        foreach (var lado in Segmentos(lote))
        {
            var intervalos = new List<(double Inicio, double Fim)>();
            foreach (var eixo in eixos)
            {
                var produto = (lado.P1.X - lado.P0.X) * (eixo.P1.X - eixo.P0.X) +
                    (lado.P1.Y - lado.P0.Y) * (eixo.P1.Y - eixo.P0.Y);
                if (eixo.Length < 0.01 || Math.Abs(produto) < 0.8660254 * lado.Length * eixo.Length) continue;
                // Fração da divisa cuja projeção ortogonal cai entre as duas extremidades do eixo.
                var t = eixo.ProjectionFactor(lado.P0);
                var delta = produto / (eixo.Length * eixo.Length);
                var a = -t / delta;
                var b = (1 - t) / delta;
                var inicio = Math.Max(0, Math.Min(a, b));
                var fim = Math.Min(1, Math.Max(a, b));
                if (fim <= inicio) continue;
                // Avalia obstruções ao longo da frente, inclusive em terrenos côncavos.
                var n = (int)Math.Ceiling((fim - inicio) * lado.Length / 2);
                for (int k = 0; k < n; k++)
                {
                    var p = lado.PointAlong(inicio + (fim - inicio) * (k + 0.5) / n);
                    var pe = eixo.ClosestPoint(p);
                    if (p.Distance(pe) > alcance) continue;
                    if (p.Distance(pe) > 0.5)
                    {
                        var linha = lote.Factory.CreateLineString([p, pe]);
                        if (MobilidadePmu.Atravessa(lote, linha) || vizinhos.Any(v => MobilidadePmu.Atravessa(v.Geometria!, linha))) continue;
                    }
                    intervalos.Add((inicio + (fim - inicio) * k / n, inicio + (fim - inicio) * (k + 1) / n));
                }
            }
            double anterior = 0;
            foreach (var (inicio, fim) in intervalos.OrderBy(i => i.Inicio))
            {
                total += Math.Max(0, fim - Math.Max(anterior, inicio)) * lado.Length;
                anterior = Math.Max(anterior, fim);
            }
        }
        return total;
    }
}
