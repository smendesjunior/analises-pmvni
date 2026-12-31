using ACadSharp.Entities;
using ACadSharp.Objects;
using CSMath;
using CSMath.Extensions;

namespace Pmvni.App.Cad;

// Os nomes fazem parte do contrato JSON com o visor e as regras de conferência.
internal sealed class FeicaoCad
{
    public required string id { get; init; }
    public required string layout { get; init; }
    public required string camada { get; init; }
    public string cor { get; init; } = "#ffffff";
    public string tipo { get; set; } = "";
    public double[][] pontos { get; set; } = [];
    public bool fechada { get; set; }
    public double[][][]? aneis { get; set; }
    public string[]? camadasCongeladas { get; set; }
    public bool editavel { get; set; }
    public bool movel { get; set; }
    // Edição (EdicaoCad.cs, MarcarEdicao): girar e excluir; "movel" vale também para copiar.
    public bool giravel { get; set; }
    public bool excluivel { get; set; }
    // Handle da inserção de bloco a que a peça ou o atributo pertence (um bloco é editado inteiro).
    public string? bloco { get; set; }
    public string? texto { get; set; }
    public string? textoOriginal { get; set; }
    public double? alturaTexto { get; set; }
    public double? rotacao { get; set; }
    public double? area { get; set; }
    public double? medida { get; set; }
    public bool unidadeCotaLocal { get; set; }
    public double[][]? pontosCota { get; set; }
    public double[]? posicaoTexto { get; set; }
    public string? tipoCota { get; set; }
    public string? formatoCota { get; set; }
    public double? fatorCota { get; set; }
    public double? anguloCota { get; set; }
    public double? arredondamento { get; set; }
    public int? precisao { get; set; }
    public string? medidaFormatada { get; set; }
    public double? escalaViewport { get; set; }
    public double? fatorViewport { get; set; }
    public double[]? centroModelo { get; set; }
}

internal static class GeometriaCad
{
    static double? Finito(double v) => double.IsFinite(v) ? v : null;
    static double[] XY2(XYZ p) => [p.X, p.Y];

    public static bool Extrair(Entity e, FeicaoCad f, Func<XYZ, XYZ> mundo, Layout? layout, double? metros)
    {
        IEnumerable<XYZ> pontos;
        var origem = mundo(XYZ.Zero);
        var x = mundo(XYZ.AxisX) - origem;
        var y = mundo(XYZ.AxisY) - origem;
        // Projeta uma única vez, depois de orientar o plano local e aplicar todas as inserções.
        double FatorArea(XYZ normal)
        {
            var plano = new Transform(Matrix4.GetArbitraryAxis(normal));
            var u = mundo(plano.ApplyTransform(XYZ.AxisX)) - origem;
            var v = mundo(plano.ApplyTransform(XYZ.AxisY)) - origem;
            return Math.Abs(u.X * v.Y - u.Y * v.X);
        }
        double? area = null;
        switch (e)
        {
            case Line l:
                f.tipo = "linha"; pontos = [l.StartPoint, l.EndPoint]; break;
            case Point p:
                f.tipo = "ponto"; pontos = [p.Location]; break;
            case Leader leader:
                f.tipo = "guia"; pontos = leader.Vertices; break;
            case Face3D face:
                f.tipo = "face"; f.fechada = true;
                pontos = [face.FirstCorner, face.SecondCorner, face.ThirdCorner, face.FourthCorner]; break;
            case Solid solido:
                f.tipo = "solido"; f.fechada = true;
                pontos = [solido.FirstCorner, solido.SecondCorner, solido.FourthCorner, solido.ThirdCorner]; break;
            case Arc a:
                f.tipo = "arco"; pontos = a.PolygonalVertexes(64); break;
            case Circle c:
                f.tipo = "circulo"; f.fechada = true; pontos = c.PolygonalVertexes(128);
                area = FatorArea(c.Normal) * Math.PI * c.Radius * c.Radius;
                break;
            case Ellipse el:
                f.tipo = "elipse"; f.fechada = el.IsFullEllipse; pontos = el.PolygonalVertexes(128);
                if (f.fechada) area = Math.PI * el.MajorAxis * el.MinorAxis * FatorArea(el.Normal) / 4;
                break;
            case IPolyline pol:
                f.tipo = "polilinha"; f.fechada = pol.IsClosed;
                pontos = Polilinha(pol, out var areaPol);
                if (pol.IsClosed && pol is not Polyline3D) area = areaPol * FatorArea(pol.Normal);
                break;
            case Hatch hachura:
                var plano = new Transform(Matrix4.GetArbitraryAxis(hachura.Normal));
                var aneis = new List<double[][]>();
                foreach (var contorno in hachura.Paths)
                {
                    IEnumerable<XYZ> verticesAnel = contorno.Edges.Count == 1 && contorno.Edges[0] is Hatch.BoundaryPath.Polyline polilinha
                        ? Polilinha((IPolyline)polilinha.ToEntity(), out _) : contorno.GetPoints(64);
                    var anel = verticesAnel.Select(p => XY2(mundo(plano.ApplyTransform(new XYZ(p.X,p.Y,hachura.Elevation))))).ToArray();
                    if (anel.Length >= 3 && anel.All(p => p.All(double.IsFinite))) aneis.Add(anel);
                }
                if (aneis.Count == 0) return false;
                f.tipo = "hachura";
                f.aneis = aneis.ToArray();
                f.pontos = f.aneis[0];
                // Uma hachura pode ter ilhas e furos; os contornos são somente a representação visual.
                return true;
            case Spline s when s.TryPolygonalVertexes(96, out var vertices):
                f.tipo = "spline"; f.fechada = s.IsClosed; pontos = vertices;
                break;
            case TextEntity t:
                f.tipo = "texto"; f.texto = t.Value; f.textoOriginal = t.Value;
                f.alturaTexto = Finito(t.Height * y.GetLength());
                f.rotacao = Finito(Rotacao(t.Rotation, x, y)); pontos = [t.InsertPoint];
                break;
            case MText t:
                f.tipo = "texto"; f.texto = t.PlainText; f.textoOriginal = t.Value;
                f.alturaTexto = Finito(t.Height * y.GetLength());
                f.rotacao = Finito(Rotacao(t.Rotation, x, y)); pontos = [t.InsertPoint];
                break;
            case Dimension d:
                pontos = Cota(d, f, mundo);
                if (Math.Abs(x.GetLength()-1) > 1e-8 || Math.Abs(y.GetLength()-1) > 1e-8 || Math.Abs(x.Dot(y)) > 1e-8)
                {
                    f.unidadeCotaLocal = true;
                    f.medida = null;
                }
                break;
            case Viewport v:
                f.tipo = "viewport"; f.fechada = true;
                var h = v.Height / 2; var w = v.Width / 2;
                pontos = [v.Center + new XYZ(-w,-h,0), v.Center + new XYZ(w,-h,0),
                    v.Center + new XYZ(w,h,0), v.Center + new XYZ(-w,h,0)];
                f.escalaViewport = Escala(v, layout, metros);
                if (Math.Abs(v.ViewDirection.X) < 1e-9 && Math.Abs(v.ViewDirection.Y) < 1e-9 &&
                    v.ViewDirection.Z > 0 && (v.Status & (ViewportStatusFlags.PerspectiveMode |
                    ViewportStatusFlags.ViewportOff | ViewportStatusFlags.NonRectangularClipping)) == 0)
                {
                    f.camadasCongeladas = v.FrozenLayers.Select(l => l.Name).ToArray();
                    double cos = Math.Cos(v.TwistAngle), sin = Math.Sin(v.TwistAngle);
                    f.centroModelo = [v.ViewTarget.X + cos*v.ViewCenter.X - sin*v.ViewCenter.Y,
                                      v.ViewTarget.Y + sin*v.ViewCenter.X + cos*v.ViewCenter.Y];
                    f.fatorViewport = Finito(v.ScaleFactor);
                    f.rotacao = Finito(v.TwistAngle);
                }
                break;
            default: return false;
        }
        f.pontos = pontos.Select(p => XY2(mundo(p))).ToArray();
        if (e is Polyline3D && f.fechada && f.pontos.Length >= 3)
        {
            // Cada vértice pode ter um Z diferente, que participa da transformação do bloco.
            var p = f.pontos[0];
            double soma = 0;
            for (int i = 2; i < f.pontos.Length; i++)
            {
                var a = f.pontos[i - 1];
                var b = f.pontos[i];
                soma += (a[0] - p[0]) * (b[1] - p[1]) - (a[1] - p[1]) * (b[0] - p[0]);
            }
            area = Math.Abs(soma) / 2;
        }
        if (area is not null) f.area = Finito(area.Value);
        return f.pontos.Length != 0 && f.pontos.All(p => p.All(double.IsFinite));
    }

    static double Rotacao(double angulo, XYZ x, XYZ y)
    {
        var dir = x * Math.Cos(angulo) + y * Math.Sin(angulo);
        return Math.Atan2(dir.Y, dir.X);
    }

    static IEnumerable<XYZ> Cota(Dimension d, FeicaoCad f, Func<XYZ, XYZ> mundo)
    {
        var estilo = d.GetActiveDimensionStyle();
        f.tipo = "cota";
        f.texto = d.Text;
        f.medida = Finito(d.Measurement);
        f.fatorCota = Finito(estilo.LinearScaleFactor);
        f.arredondamento = Finito(estilo.Rounding);
        f.formatoCota = d.IsAngular ? estilo.AngularUnit.ToString() : estilo.LinearUnitFormat.ToString();
        f.precisao = d.IsAngular && estilo.AngularDecimalPlaces >= 0 ? estilo.AngularDecimalPlaces : estilo.DecimalPlaces;
        f.alturaTexto = Finito(estilo.TextHeight * (estilo.ScaleFactor > 0 ? estilo.ScaleFactor : 1));
        f.posicaoTexto = XY2(mundo(d.TextMiddlePoint));
        f.rotacao = Finito(d.TextRotation);
        // A própria biblioteca intercala o texto escrito pelo autor com o marcador automático <>.
        f.medidaFormatada = d.GetMeasurementText(estilo);
        XYZ[] definicao;
        XYZ[] desenho;
        if (d is DimensionAligned a)
        {
            bool linear = d is DimensionLinear;
            f.tipoCota = linear ? "linear" : "alinhada";
            double ang = d is DimensionLinear l ? l.Rotation : Math.Atan2(a.SecondPoint.Y-a.FirstPoint.Y, a.SecondPoint.X-a.FirstPoint.X);
            f.anguloCota = Finito(ang);
            var eixo = new XYZ(Math.Cos(ang), Math.Sin(ang), 0);
            XYZ NaLinha(XYZ p)
            {
                var v = p - d.DefinitionPoint;
                return d.DefinitionPoint + eixo * (v.X*eixo.X + v.Y*eixo.Y);
            }
            definicao = [a.FirstPoint, a.SecondPoint];
            desenho = [a.FirstPoint, NaLinha(a.FirstPoint), NaLinha(a.SecondPoint), a.SecondPoint];
        }
        else
        {
            (f.tipoCota, definicao) = d switch
            {
                DimensionRadius r => ("radial", new XYZ[] {r.DefinitionPoint, r.AngleVertex}),
                DimensionDiameter diam => ("diametro", new XYZ[] {diam.DefinitionPoint, diam.AngleVertex}),
                DimensionAngular3Pt ang => ("angular", new XYZ[] {ang.FirstPoint, ang.AngleVertex, ang.SecondPoint}),
                DimensionAngular2Line ang => ("angular", new XYZ[] {ang.FirstPoint, ang.SecondPoint, ang.Center, ang.AngleVertex, ang.DefinitionPoint}),
                DimensionOrdinate o => ("ordenada", new XYZ[] {o.FeatureLocation, o.LeaderEndpoint}),
                DimensionArc arc => ("comprimentoArco", new XYZ[] {arc.FirstPoint, arc.Center, arc.SecondPoint}),
                _ => ("outra", new XYZ[] {d.DefinitionPoint, d.TextMiddlePoint})
            };
            desenho = definicao;
        }
        f.pontosCota = definicao.Select(p => XY2(mundo(p))).ToArray();
        return desenho;
    }

    static double? Escala(Viewport v, Layout? papel, double? metros)
    {
        if (papel == null || metros is null || !papel.IsPaperSpace || v.ScaleFactor <= 0 ||
            v.Status.HasFlag(ViewportStatusFlags.PerspectiveMode)) return null;
        var unidadePapel = papel.PaperUnits switch { PlotPaperUnits.Millimeters => .001, PlotPaperUnits.Inches => .0254, _ => 0d };
        if (unidadePapel <= 0) return null;
        var padrao = papel.Flags.HasFlag(PlotFlags.UseStandardScale);
        if (padrao && papel.ScaledFit == ScaledType.ScaledToFit) return null;
        var impressao = padrao ? papel.StandardScale : papel.PrintScale;
        return impressao > 0 ? Finito(metros.Value / (unidadePapel * impressao * v.ScaleFactor)) : null;
    }

    static List<XYZ> Polilinha(IPolyline pol, out double area)
    {
        var vs = pol.Vertices.Select(v =>
        {
            var ponto = v.Location is XYZ z ? z : new XYZ(((XY)v.Location).X, ((XY)v.Location).Y, 0);
            if (pol is not Polyline3D) ponto.Z = pol.Elevation;
            return (p: ponto, bulge: v.Bulge);
        }).ToArray();
        var saida = new List<XYZ>(vs.Length);
        area = 0;
        if (vs.Length == 0) return saida;
        var ocs = pol is Polyline3D ? null : new Transform(Matrix4.GetArbitraryAxis(pol.Normal));
        XYZ Projetar(XYZ p) => ocs is null ? p : ocs.ApplyTransform(p);
        saida.Add(Projetar(vs[0].p));
        int trechos = pol.IsClosed ? vs.Length : vs.Length - 1;
        // Soma de triângulos relativos ao primeiro vértice para evitar cancelamento em coordenadas UTM.
        for (int i = 0; i < trechos; i++)
        {
            var (p, b) = vs[i]; var q = vs[(i + 1) % vs.Length].p;
            var a = p - vs[0].p; var v = q - vs[0].p;
            area += (a.X*v.Y - a.Y*v.X)/2;
            double dx = q.X-p.X, dy = q.Y-p.Y;
            if (Math.Abs(b) > 1e-10 && (dx != 0 || dy != 0))
            {
                double sweep = 4*Math.Atan(b), k = (1 / b - b) / 4;
                double cx = (p.X + q.X)/2 - dy*k, cy = (p.Y+q.Y)/2 + dx*k;
                double raio = Math.Sqrt(Math.Pow(p.X-cx,2) + Math.Pow(p.Y-cy,2));
                double inicio = Math.Atan2(p.Y-cy, p.X-cx);
                int n = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep)*32/Math.PI));
                for (int j=1; j<n; j++)
                {
                    double ang = inicio + sweep*j/n;
                    saida.Add(Projetar(new XYZ(cx + raio*Math.Cos(ang), cy+raio*Math.Sin(ang), p.Z)));
                }
                area += raio*raio*(sweep-Math.Sin(sweep))/2;
            }
            if (!pol.IsClosed || i+1 < trechos) saida.Add(Projetar(q));
        }
        area = Math.Abs(area);
        return saida;
    }
}
