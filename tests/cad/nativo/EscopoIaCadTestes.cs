using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.App.Cad;

public sealed class EscopoIaCadTestes
{
    [Fact]
    public void ResumoDoAssistenteCalculaComprimentoEPerimetroNoModeloESemConverterFolha()
    {
        var doc = DocumentoCad.Novo();
        var folha = JsonSerializer.SerializeToElement(doc.Modelo()).GetProperty("layouts")
            .EnumerateArray().Select(l => l.GetString()!).First(l => l != "Model");
        var a = doc.Criar("poligono", "Model", [[0,0],[4,0],[4,3],[0,3]]);
        var b = doc.Criar("linha", "Model", [[0,0],[3,4]]);
        var c = doc.Criar("linha", folha, [[0,0],[3,4]]);
        doc.Modelo();
        var selecao = JsonSerializer.SerializeToElement(doc.ResumoSelecao([a,b,c])).GetProperty("entidades");
        Assert.True(selecao[0].TryGetProperty("comprimentoM", out var perimetro));
        Assert.Equal(14, perimetro.GetDouble());
        Assert.Equal(12, selecao[0].GetProperty("areaM2").GetDouble());
        Assert.Equal(5, selecao[1].GetProperty("comprimentoM").GetDouble());
        Assert.Equal(5, selecao[2].GetProperty("comprimento").GetDouble());
        Assert.Equal(JsonValueKind.Null, selecao[2].GetProperty("comprimentoM").ValueKind);
    }

    [Theory]
    [InlineData("area")]
    [InlineData("comprimento")]
    [InlineData("entidades")]
    [InlineData("distancia")]
    public void NaoMedePorIdForaDaSelecao(string ferramenta)
    {
        var doc = DocumentoCad.Novo();
        var a = doc.Criar("poligono", "Model", [[0,0],[4,0],[4,3],[0,3]]);
        var b = doc.Criar("poligono", "Model", [[8,0],[10,0],[10,3],[8,3]]);
        doc.Modelo();
        var args = ferramenta == "distancia" ? new JsonObject { ["a"] = a, ["b"] = b } : new JsonObject { ["ids"] = new JsonArray(a,b) };
        Assert.Throws<ArgumentException>(() => doc.MedirParaIa(ferramenta, args, "Model", [a]));
        Assert.Contains(b, doc.MedirParaIa(ferramenta, args, "Model", [a,b]).Ids);
        Assert.Contains(b, doc.MedirParaIa(ferramenta, args, "Model", []).Ids);
    }

    [Fact]
    public void RejeitaSelecaoParcialmenteDesatualizada()
    {
        var doc = DocumentoCad.Novo();
        var a = doc.Criar("linha", "Model", [[0,0],[4,0]]);
        doc.Modelo();
        Assert.Throws<InvalidOperationException>(() => doc.ResumoParaIa("Model", [a, "removida"]));
        Assert.Throws<InvalidOperationException>(() => doc.ContextoDoPlano("Model", [a, "removida"]));
    }

    [Fact]
    public void NaoUsaSelecaoParcialNaConferenciaRapidaNemEmMedicao()
    {
        var doc = DocumentoCad.Novo();
        var a = doc.Criar("linha", "Model", [[0,0],[4,0]]);
        doc.Modelo();
        Assert.Throws<InvalidOperationException>(() => doc.ResumoSelecao([a, "removida"]));
        var args = new JsonObject { ["ids"] = new JsonArray(a, 12) };
        Assert.Throws<ArgumentException>(() => doc.MedirParaIa("comprimento", args, "Model", [a]));
    }

    [Fact]
    public void RepetirAMesmaMedicaoNaoCriaUmNovoPassoDaPergunta()
    {
        var chamadas = new MedicoesSolicitadasCad();
        var args = new JsonObject { ["a"] = "A", ["b"] = "B" };
        Assert.True(chamadas.Registrar("distancia", args));
        Assert.False(chamadas.Registrar("distancia", new JsonObject { ["b"] = "B", ["a"] = "A" }));
        Assert.True(chamadas.Registrar("distancia", new JsonObject { ["a"] = "A", ["b"] = "C" }));
        Assert.True(new MedicoesSolicitadasCad().Registrar("distancia", args));
    }

    [Theory]
    [InlineData(".dwg")]
    [InlineData(".dxf")]
    public void ReabreArquivoComDoisContornosEMedeSoARegiaoPedida(string extensao)
    {
        var pasta = Directory.CreateTempSubdirectory("pmvni-ia-regiao-");
        try
        {
            var doc = DocumentoCad.Novo();
            doc.Criar("poligono", "Model", [[0,0],[20,0],[20,30],[0,30]]);
            doc.Criar("poligono", "Model", [[3,5],[13,5],[13,17],[3,17]]);
            var caminho = Path.Combine(pasta.FullName, "ensaio" + extensao);
            doc.SalvarCopia(caminho);
            var arquivo = DocumentoCad.Abrir(caminho);
            arquivo.Modelo();
            var total = JsonSerializer.SerializeToElement(arquivo.ResumoParaIa("Model", []));
            var contornos = total.GetProperty("contornosFechados").EnumerateArray().ToArray();
            Assert.Equal(2, contornos.Length);
            var casa = contornos.Single(c => c.GetProperty("area").GetDouble() == 120).GetProperty("id").GetString()!;
            var parcial = JsonSerializer.SerializeToElement(arquivo.ResumoParaIa("Model", [casa]));
            Assert.Equal(1, parcial.GetProperty("entidades").GetInt32());
            var args = new JsonObject { ["ids"] = new JsonArray(casa) };
            var medida = arquivo.MedirParaIa("area", args, "Model", [casa]);
            Assert.Equal(120, JsonSerializer.SerializeToElement(medida.Dados).GetProperty("soma").GetDouble());
        }
        finally { pasta.Delete(true); }
    }

    [Fact]
    public void SomaMedidasAntesDeArredondar()
    {
        var doc = DocumentoCad.Novo();
        var a = doc.Criar("poligono", "Model", [[0,0],[1.00004,0],[1.00004,1],[0,1]]);
        var b = doc.Criar("poligono", "Model", [[2,0],[3.00004,0],[3.00004,1],[2,1]]);
        var c = doc.Criar("linha", "Model", [[0,0],[1.00004,0]]);
        var d = doc.Criar("linha", "Model", [[0,1],[1.00004,1]]);
        doc.Modelo();
        double Soma(string ferramenta, string x, string y)
        {
            var args = new JsonObject { ["ids"] = new JsonArray(x, y) };
            return JsonSerializer.SerializeToElement(doc.MedirParaIa(ferramenta, args, "Model", []).Dados).GetProperty("soma").GetDouble();
        }
        Assert.Equal(2.0001, Soma("area", a, b));
        Assert.Equal(2.0001, Soma("comprimento", c, d));
    }

    [Fact]
    public void MedeCamadaEContaSomenteEntidadesSelecionadas()
    {
        var doc = DocumentoCad.Novo();
        var a = doc.Criar("poligono", "Model", [[0,0],[4,0],[4,3],[0,3]]);
        doc.Criar("poligono", "Model", [[8,0],[10,0],[10,3],[8,3]]);
        doc.Modelo();
        var camada = JsonSerializer.SerializeToElement(doc.MedirParaIa("camada", new JsonObject { ["nome"] = "0" }, "Model", [a]).Dados);
        Assert.Equal(12, camada.GetProperty("areaDosContornosFechados").GetDouble());
        Assert.Equal(14, camada.GetProperty("comprimentoTotal").GetDouble());
        var conta = JsonSerializer.SerializeToElement(doc.MedirParaIa("contar", new JsonObject { ["tipo"] = "polilinha" }, "Model", [a]).Dados);
        Assert.Equal(1, conta.GetProperty("quantidade").GetInt32());
    }
}
