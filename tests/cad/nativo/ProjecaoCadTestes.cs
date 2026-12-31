using System.Text;
using System.Text.Json;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using Xunit;

namespace Pmvni.App.Cad;

public sealed class ProjecaoCadTestes
{
    static FeicaoCad Projetar(Entity entidade, Func<XYZ, XYZ> mundo)
    {
        var f = new FeicaoCad { id = "A", layout = "Model", camada = "0" };
        Assert.True(GeometriaCad.Extrair(entidade, f, mundo, null, 1));
        return f;
    }

    [Theory]
    [InlineData(90)]
    [InlineData(45)]
    public void AreaUsaPlanoDoObjetoCompostoComInsercao(double graus)
    {
        var a = graus * Math.PI / 180;
        var n = new XYZ(0, Math.Sin(a), Math.Cos(a));
        XYZ Mundo(XYZ p) => new(p.X, p.Y * Math.Cos(a) - p.Z * Math.Sin(a), p.Y * Math.Sin(a) + p.Z * Math.Cos(a));
        var circulo = Projetar(new Circle(XYZ.Zero, 10) { Normal = n }, Mundo);
        Assert.Equal(100 * Math.PI, circulo.area!.Value, 8);
        var pol = new LwPolyline { Normal = n, IsClosed = true };
        pol.Vertices.Add(new LwPolyline.Vertex(new XY(0, 0)) { Bulge = 1 });
        pol.Vertices.Add(new LwPolyline.Vertex(new XY(4, 0)));
        pol.Vertices.Add(new LwPolyline.Vertex(new XY(0, 3)));
        Assert.Equal(6 + 2 * Math.PI, Projetar(pol, Mundo).area!.Value, 8);
        Assert.Equal(600 * Math.PI, Projetar(new Circle(XYZ.Zero, 10) { Normal = n }, p =>
        {
            var q = Mundo(p);
            return new XYZ(20 - 3 * q.X, 40 + 2 * q.Y, q.Z);
        }).area!.Value, 8);
    }

    [Fact]
    public void Polilinha3DUsaOsVerticesComElevacoesDistintas()
    {
        var pol = new Polyline3D { IsClosed = true };
        foreach (var p in new[] { XYZ.Zero, new XYZ(3, 0, 0), new XYZ(3, 0, 4), new XYZ(0, 0, 4) })
            pol.Vertices.Add(new Vertex3D(p));
        Assert.Equal(12, Projetar(pol, p => new XYZ(p.X, -p.Z, p.Y)).area!.Value, 8);
    }

    [Fact]
    public void VisitasIncluemMatrizesVaziasECamadasSemProjecao()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var desenho = new CadDocument();
        var oculta = new Layer("OCULTA") { Flags = LayerFlags.Frozen };
        desenho.Layers.Add(oculta);
        var vazio = new BlockRecord("VAZIO");
        var grupo = new BlockRecord("GRUPO");
        desenho.BlockRecords.Add(vazio);
        desenho.BlockRecords.Add(grupo);
        grupo.Entities.Add(new Insert(vazio) { RowCount = 2, RowSpacing = 1 });
        desenho.ModelSpace.Entities.Add(new Line(XYZ.Zero, XYZ.AxisX));
        desenho.ModelSpace.Entities.Add(new Line(XYZ.Zero, XYZ.AxisY) { Layer = oculta });
        desenho.ModelSpace.Entities.Add(new Insert(grupo) { ColumnCount = 3, ColumnSpacing = 1 });
        desenho.ModelSpace.Entities.Add(new Line(XYZ.Zero, XYZ.AxisY));
        var pasta = Directory.CreateTempSubdirectory("pmvni-cad-projecao-");
        try
        {
            var caminho = Path.Combine(pasta.FullName, "Matriz.dwg");
            DwgWriter.Write(caminho, desenho);
            var doc = DocumentoCad.Abrir(caminho);
            var parcial = JsonSerializer.SerializeToElement(doc.Modelo(limiteVisitas: 8));
            Assert.True(parcial.GetProperty("projecaoParcial").GetBoolean());
            Assert.Single(parcial.GetProperty("entidades").EnumerateArray());
            var avisos = parcial.GetProperty("avisos").EnumerateArray().Select(e => e.GetString()!).ToArray();
            Assert.Contains(avisos, a => a.Contains("OCULTA") && a.Contains("congelada"));
            Assert.Contains(avisos, a => a.Contains("limite global"));
            var completo = JsonSerializer.SerializeToElement(doc.Modelo());
            Assert.False(completo.GetProperty("projecaoParcial").GetBoolean());
            Assert.Equal(2, completo.GetProperty("entidades").GetArrayLength());
            Assert.DoesNotContain(completo.GetProperty("avisos").EnumerateArray(), a => a.GetString()!.Contains("limite global"));
            Assert.Throws<OperationCanceledException>(() => doc.Modelo(new CancellationToken(true)));
        }
        finally { pasta.Delete(true); }
    }
}
