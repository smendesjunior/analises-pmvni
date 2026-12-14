using System.Text.Json;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using Xunit;

namespace Pmvni.App.Cad;

/// <summary>CAD › Editar (EdicaoCad.cs): mover, copiar, girar e excluir com desfazer e refazer, e a cópia gravada igual à tela.</summary>
public sealed class EdicaoCadTestes
{
    static JsonElement Entidade(DocumentoCad doc, string id) =>
        JsonSerializer.SerializeToElement(doc.Modelo()).GetProperty("entidades").EnumerateArray().Single(e => e.GetProperty("id").GetString() == id);

    static bool Existe(DocumentoCad doc, string id) =>
        JsonSerializer.SerializeToElement(doc.Modelo()).GetProperty("entidades").EnumerateArray().Any(e => e.GetProperty("id").GetString() == id);

    /// <summary>2026-12-11: desfazer até o ponto gravado apaga o aviso "Alterações não gravadas"; uma alteração nova depois de
    /// desfazer não volta a ele.</summary>
    [Fact]
    public void DesfazerAteOPontoGravadoDeixaODesenhoSemAlteracoes()
    {
        var doc = DocumentoCad.Novo();
        Assert.True(doc.NoPontoGravado);
        var linha = doc.Criar("linha", "Model", [[0, 0], [4, 0]]);
        Assert.False(doc.NoPontoGravado);
        doc.MarcarGravado();
        Assert.True(doc.NoPontoGravado);

        doc.Transladar([linha], 1, 0);
        doc.Transladar([linha], 0, 1);
        Assert.False(doc.NoPontoGravado);
        doc.Desfazer();
        Assert.False(doc.NoPontoGravado);
        doc.Desfazer();
        Assert.True(doc.NoPontoGravado);
        doc.Desfazer();   // antes do ponto gravado (a criação da linha): diferente do arquivo
        Assert.False(doc.NoPontoGravado);
        doc.Refazer();
        Assert.True(doc.NoPontoGravado);

        doc.Desfazer();
        doc.Criar("linha", "Model", [[5, 5], [6, 6]]);   // outro caminho: o refazer some e o ponto gravado não volta
        Assert.False(doc.NoPontoGravado);
        doc.Desfazer();
        Assert.False(doc.NoPontoGravado);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DesfazerAteOLimiteConsideraSeANovaBaseFoiGravada(bool gravouCriacao)
    {
        var doc = DocumentoCad.Novo();
        var linha = doc.Criar("linha", "Model", [[0, 0], [4, 0]]);
        if (gravouCriacao) doc.MarcarGravado();

        // A criação sai da pilha, mas a linha permanece no desenho ao desfazer os 100 movimentos.
        for (int i = 0; i < 100; i++) doc.Transladar([linha], 1, 0);
        for (int i = 0; i < 100; i++) doc.Desfazer();
        Assert.Equal((false, true), doc.Historico());
        Assert.Equal(new[] { 0d, 0 }, Entidade(doc, linha).GetProperty("pontos")[0].Deserialize<double[]>());
        Assert.Equal(gravouCriacao, doc.NoPontoGravado);

        doc.Refazer();
        Assert.False(doc.NoPontoGravado);
        doc.Desfazer();
        Assert.Equal(gravouCriacao, doc.NoPontoGravado);
        doc.MarcarGravado();
        Assert.True(doc.NoPontoGravado);
    }

    [Theory]
    [InlineData(".dwg")]
    [InlineData(".dxf")]
    public void MoveCopiaGiraExcluiDesfazRefazEGrava(string ext)
    {
        var diretorio = Directory.CreateTempSubdirectory("pmvni-cad-edicao-");
        try
        {
            var doc = DocumentoCad.Novo();
            var linha = doc.Criar("linha", "Model", [[0, 0], [4, 0]]);
            var terreno = doc.Criar("poligono", "Model", [[0, 0], [6, 0], [6, 3], [0, 3]]);
            var cota = doc.Criar("cotaAlinhada", "Model", [[10, 10], [13, 14], [15, 12]], altura: .2);
            var titulo = doc.Criar("texto", "Model", [[2, 5]], "Planta", .5);
            Assert.Equal((true, false), doc.Historico());

            // O que a página recebe: o que cada entidade aceita.
            var f = Entidade(doc, linha);
            Assert.True(f.GetProperty("movel").GetBoolean());
            Assert.True(f.GetProperty("giravel").GetBoolean());
            Assert.True(f.GetProperty("excluivel").GetBoolean());

            doc.Transladar([linha], 2, 3);
            doc.Girar([linha, cota, titulo], 0, 0, 90);
            var copia = Assert.Single(doc.Copiar([terreno], 10, 0).Ids);
            Assert.Contains("excluída", doc.Excluir([terreno]).Mensagem);
            Assert.False(Existe(doc, terreno));
            Assert.True(Existe(doc, copia));
            Assert.Equal(new[] { -3d, 2 }, Entidade(doc, linha).GetProperty("pontos")[0].Deserialize<double[]>());
            Assert.Equal(new[] { -3d, 6 }, Entidade(doc, linha).GetProperty("pontos")[1].Deserialize<double[]>());

            // Desfazer tudo (as quatro edições e as quatro criações) e refazer tudo.
            for (int i = 0; i < 8; i++) doc.Desfazer();
            Assert.Equal((false, true), doc.Historico());
            Assert.Throws<InvalidOperationException>(() => doc.Desfazer());
            Assert.Empty(JsonSerializer.SerializeToElement(doc.Modelo()).GetProperty("entidades").EnumerateArray());
            for (int i = 0; i < 8; i++) doc.Refazer();
            Assert.Equal((true, false), doc.Historico());

            // Volta um passo (a exclusão) e grava. Entidade que sai e volta (desfazer e refazer) ganha outro handle: os ids que
            // valem são os que a operação devolve.
            var desfeito = doc.Desfazer();
            Assert.StartsWith("Desfeito: Excluir", desfeito.Mensagem);
            var devolvido = Assert.Single(desfeito.Ids);
            Assert.True(Existe(doc, devolvido));
            Assert.Equal(4, Entidade(doc, devolvido).GetProperty("pontos").GetArrayLength());

            string destino = Path.Combine(diretorio.FullName, "Editado" + ext);
            doc.SalvarCopia(destino);
            var real = ext == ".dwg" ? DwgReader.Read(destino) : DxfReader.Read(destino);
            var modelo = real.ModelSpace.Entities;
            var linhaGravada = Assert.Single(modelo.OfType<Line>());
            Assert.Equal(-3, linhaGravada.StartPoint.X, 9);
            Assert.Equal(2, linhaGravada.StartPoint.Y, 9);
            Assert.Equal(-3, linhaGravada.EndPoint.X, 9);
            Assert.Equal(6, linhaGravada.EndPoint.Y, 9);
            var cotaGravada = Assert.Single(modelo.OfType<DimensionAligned>());
            Assert.Equal(-10, cotaGravada.FirstPoint.X, 9);
            Assert.Equal(10, cotaGravada.FirstPoint.Y, 9);
            Assert.Equal(5, cotaGravada.Measurement, 8);
            Assert.Equal(Math.PI / 2, Assert.Single(modelo.OfType<TextEntity>()).Rotation, 9);
            // O terreno devolvido no lugar de sempre e a cópia 10 unidades adiante.
            var poligonos = modelo.OfType<LwPolyline>().Select(p => p.Vertices.Min(v => v.Location.X)).Order().ToArray();
            Assert.Equal(new[] { 0d, 10 }, poligonos);
        }
        finally { diretorio.Delete(true); }
    }

    [Fact]
    public void RecusaSemSelecaoEDeslocamentoNulo()
    {
        var doc = DocumentoCad.Novo();
        var linha = doc.Criar("linha", "Model", [[0, 0], [4, 0]]);
        Assert.Throws<InvalidOperationException>(() => doc.Excluir([]));
        Assert.Throws<InvalidOperationException>(() => doc.Transladar(["FFFFFF"], 1, 0));
        Assert.Throws<ArgumentException>(() => doc.Transladar([linha], 0, 0));
        Assert.Throws<ArgumentException>(() => doc.Copiar([linha], 0, 0));
        Assert.Throws<ArgumentException>(() => doc.Girar([linha], 0, 0, 360));
        // Nada disso entrou no histórico: desfazer tira a linha.
        doc.Desfazer();
        Assert.Equal((false, true), doc.Historico());
    }
}
