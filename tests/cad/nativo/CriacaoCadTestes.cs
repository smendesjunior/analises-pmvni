using System.Security.Cryptography;
using System.Text.Json;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Types.Units;
using CSMath;
using Xunit;

namespace Pmvni.App.Cad;

public sealed class CriacaoCadTestes
{
    [Fact]
    public void ExportacaoUsaONomeDaRevisaoSomenteQuandoElaEstaEmExibicao()
    {
        var desenho = DocumentoCad.Novo();
        Assert.Equal("Desenho novo - Model - layout", desenho.NomeDaVista("Model", true, null));
        Assert.Equal("Obra A_1 - revisão - Folha 1 - vista", desenho.NomeDaVista("Folha 1", false, "Obra A.1.dxf"));
        Assert.Equal("Desenho novo - revisão - Model - layout", desenho.NomeDaVista("Model", true, "Desenho novo.dwg"));
        Assert.Equal("Desenho novo - Model - vista", desenho.NomeDaVista("Model", false, null));
    }

    [Fact]
    public void VisorOmiteCamposNulosSemPerderDadosDaEdicao()
    {
        var doc = DocumentoCad.Novo();
        doc.Criar("linha", "Model", [[0,0],[4,0]]);
        var texto = doc.Criar("texto", "Model", [[0,1]], "Área", .2);
        doc.Criar("cotaLinear", "Model", [[0,0],[4,0],[2,1]], altura: .2);
        var modelo = JsonSerializer.SerializeToElement(doc.Modelo()).GetProperty("entidades");
        using var mensagem = JsonDocument.Parse(doc.MensagemParaVisor(false, true, texto));
        var raiz = mensagem.RootElement;
        Assert.Equal("documento", raiz.GetProperty("tipo").GetString());
        Assert.True(raiz.GetProperty("atualizacao").GetBoolean());
        Assert.Equal(texto, raiz.GetProperty("selecionado").GetString());
        var enviados = raiz.GetProperty("dados").GetProperty("entidades");
        Assert.Equal(modelo.GetArrayLength(), enviados.GetArrayLength());
        for (int i = 0; i < modelo.GetArrayLength(); i++)
        {
            foreach (var campo in modelo[i].EnumerateObject())
            {
                if (campo.Value.ValueKind == JsonValueKind.Null) Assert.False(enviados[i].TryGetProperty(campo.Name, out _));
                else Assert.True(JsonElement.DeepEquals(campo.Value, enviados[i].GetProperty(campo.Name)), campo.Name);
            }
        }
        doc.EditarTexto(texto, "Área revisada");
        using var revisao = JsonDocument.Parse(doc.MensagemParaVisor(true, false, null));
        Assert.Equal("revisao", revisao.RootElement.GetProperty("tipo").GetString());
        Assert.False(revisao.RootElement.GetProperty("atualizacao").GetBoolean());
        Assert.Equal("Área revisada", revisao.RootElement.GetProperty("dados").GetProperty("entidades")
            .EnumerateArray().Single(e => e.GetProperty("id").GetString() == texto).GetProperty("texto").GetString());
    }

    [Theory]
    [InlineData(".dwg")]
    [InlineData(".dxf")]
    public void CriaEditaESalvaEntidadesNativasNoModeloENaFolha(string ext)
    {
        var diretorio = Directory.CreateTempSubdirectory("pmvni-cad-teste-");
        try
        {
            var doc = DocumentoCad.Novo();
            var cena = JsonSerializer.SerializeToElement(doc.Modelo());
            string folha = cena.GetProperty("layouts").EnumerateArray().Select(e => e.GetString()!).First(n => n != "Model");
            var linha = doc.Criar("linha", "Model", [[0,0],[4,0]]);
            var terreno = doc.Criar("poligono","Model",[[0,0],[6,0],[6,3],[0,3]]);
            var guia = doc.Criar("polilinha",folha,[[1,2],[3,4],[5,4]]);
            var titulo = doc.Criar("texto",folha,[[2,5]],"Revisão",.5);
            var alinhada = doc.Criar("cotaAlinhada","Model",
                [[277100.31,7758020.55],[277103.31,7758024.55],[277105.31,7758022.55]], altura:.2);
            var horizontal = doc.Criar("cotaLinear","Model",[[10,10],[13,14],[11,18]],altura:.18);
            var vertical = doc.Criar("cotaLinear",folha,[[10,10],[13,14],[18,13]],altura:.3);

            string origem = Path.Combine(diretorio.FullName,"Original"+ext);
            doc.SalvarCopia(origem);
            byte[] sha = SHA256.HashData(File.ReadAllBytes(origem));
            var editado = DocumentoCad.Abrir(origem);
            editado.Modelo();
            editado.Mover(linha,2,-3);
            editado.EditarTexto(titulo,"Revisão 2");
            Assert.Throws<IOException>(() => editado.SalvarCopia(origem));
            string destino = Path.Combine(diretorio.FullName, "Revisado"+ext);
            editado.SalvarCopia(destino);
            Assert.Equal(sha,SHA256.HashData(File.ReadAllBytes(origem)));

            var real = ext == ".dwg" ? DwgReader.Read(destino) : DxfReader.Read(destino);
            Assert.Equal(UnitsType.Meters,real.Header.InsUnits);
            T Objeto<T>(string id) where T : CadObject => real.GetCadObject<T>(Convert.ToUInt64(id,16));
            Assert.Equal(new XYZ(2,-3,0),Objeto<Line>(linha).StartPoint);
            Assert.True(Objeto<LwPolyline>(terreno).IsClosed);
            Assert.False(Objeto<LwPolyline>(guia).IsClosed);
            Assert.Equal("Revisão 2",Objeto<TextEntity>(titulo).Value);
            Assert.Contains(Objeto<TextEntity>(titulo),real.Layouts.First(l=>l.Name==folha).AssociatedBlock.Entities);
            foreach (var (id, medida, altura) in new[]{(alinhada,5,.2),(horizontal,3,.18),(vertical,4,.3)})
            {
                var cota = Objeto<DimensionAligned>(id);
                Assert.Equal(medida,cota.Measurement,8);
                Assert.Equal(altura,cota.Style.TextHeight,8);
                Assert.Equal(3,cota.Block.Entities.OfType<Line>().Count());
                Assert.Equal(2,cota.Block.Entities.OfType<Solid>().Count());
                Assert.Equal(cota.TextMiddlePoint,Assert.Single(cota.Block.Entities.OfType<MText>()).InsertPoint);
            }
            Assert.Equal(0,Objeto<DimensionLinear>(horizontal).Rotation,8);
            Assert.Equal(Math.PI/2,Objeto<DimensionLinear>(vertical).Rotation,8);
        }
        finally { diretorio.Delete(true); }
    }

    [Fact]
    public void RejeitaPontosCoincidentesELayoutInexistenteSemCriarEntidades()
    {
        var doc = DocumentoCad.Novo();
        Assert.Throws<ArgumentException>(() => doc.Criar("linha","Model",[[1,1],[1,1]]));
        Assert.Throws<InvalidOperationException>(() => doc.Criar("linha","Folha ausente",[[1,1],[2,1]]));
        Assert.Throws<ArgumentException>(() => doc.Criar("cotaHorizontal","Model",[[5,1],[5,4],[7,6]]));
        Assert.Empty(JsonSerializer.SerializeToElement(doc.Modelo()).GetProperty("entidades").EnumerateArray());
    }
}
