using System.Text;
using System.Text.Json;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using Xunit;

namespace Pmvni.App.Cad;

public sealed class CoresCadTestes
{
    [Theory]
    [InlineData(".dwg")]
    [InlineData(".dxf")]
    public void RespeitaCoresDoArquivoNoModeloENosBlocos(string extensao)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var desenho = new CadDocument();
        var paredes = new Layer("PAREDES") { Color = Color.Red };
        var eixos = new Layer("EIXOS") { Color = new Color(11, 44, 253) };
        var auxiliar = new Layer("AUXILIAR") { Color = new Color(250) };
        desenho.Layers.Add(paredes);
        desenho.Layers.Add(eixos);
        desenho.Layers.Add(auxiliar);
        var peca = new BlockRecord("PECA");
        var conjunto = new BlockRecord("CONJUNTO");
        desenho.BlockRecords.Add(peca);
        desenho.BlockRecords.Add(conjunto);
        Line Linha(int y, Color cor, Layer? camada = null)
        {
            var linha = new Line(new XYZ(0, y, 0), new XYZ(10, y, 0)) { Color = cor };
            if (camada is not null) linha.Layer = camada;
            return linha;
        }
        peca.Entities.Add(Linha(1, Color.ByLayer));
        peca.Entities.Add(Linha(2, Color.ByBlock));
        peca.Entities.Add(Linha(3, Color.Yellow));
        peca.Entities.Add(Linha(4, Color.ByLayer, eixos));
        conjunto.Entities.Add(new Insert(peca) { Color = Color.ByBlock });
        desenho.ModelSpace.Entities.Add(new Insert(conjunto) { Layer = paredes, Color = Color.Cyan });
        desenho.ModelSpace.Entities.Add(Linha(5, Color.ByBlock));
        desenho.ModelSpace.Entities.Add(Linha(6, new Color(7)));
        desenho.ModelSpace.Entities.Add(Linha(7, new Color(192)));
        desenho.ModelSpace.Entities.Add(Linha(8, new Color(12, 33, 254)));
        desenho.ModelSpace.Entities.Add(Linha(9, Color.ByLayer, auxiliar));
        desenho.ModelSpace.Entities.Add(Linha(10, new Color(0, 0, 0)));
        desenho.ModelSpace.Entities.Add(Linha(11, new Color(30)));
        desenho.ModelSpace.Entities.Add(Linha(12, new Color(249)));

        var diretorio = Directory.CreateTempSubdirectory("pmvni-cad-cores-");
        try
        {
            var caminho = Path.Combine(diretorio.FullName, "Cores" + extensao);
            if (extensao == ".dwg") DwgWriter.Write(caminho, desenho);
            else DxfWriter.Write(caminho, desenho);
            var doc = DocumentoCad.Abrir(caminho);
            var entidades = JsonSerializer.SerializeToElement(doc.Modelo()).GetProperty("entidades").EnumerateArray()
                .ToDictionary(e => e.GetProperty("pontos")[0][1].GetInt32());
            string Cor(int y) => entidades[y].GetProperty("cor").GetString()!;
            Assert.Equal("PAREDES", entidades[1].GetProperty("camada").GetString());
            Assert.Equal("#ff0000", Cor(1));
            Assert.Equal("#00ffff", Cor(2));
            Assert.Equal("#ffff00", Cor(3));
            Assert.Equal("#ffffff", Cor(5));
            Assert.Equal("#ffffff", Cor(6));
            Assert.Equal("#5200a5", Cor(7));
            Assert.Equal("#0c21fe", Cor(8));
            Assert.Equal("#000000", Cor(10));
            Assert.Equal("#ff7f00", Cor(11));
            Assert.Equal("#261317", Cor(12));
            var cores = JsonSerializer.SerializeToElement(doc.Camadas()).EnumerateArray().ToDictionary(
                c => c.GetProperty("nome").GetString()!, c => c.GetProperty("cor").GetString());
            Assert.Equal("#0b2cfd", cores["EIXOS"]);
            Assert.Equal("#333333", cores["AUXILIAR"]);
            Assert.Equal(cores["EIXOS"], Cor(4));
            Assert.Equal(cores["AUXILIAR"], Cor(9));
        }
        finally { diretorio.Delete(true); }
    }
}
