using System.Text.Json;
using NetTopologySuite.Geometries;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public sealed class TestadaEAlinhamentoTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    public void Dispose() => Directory.Delete(pasta, true);

    [Fact]
    public void SubdividirEmTrechosDeMeioMetroPreservaMaiorTestada()
    {
        BaseFicticia.IncluirViaEmDoisTrechos(pasta);
        var b = BaseQgis.Carregar(pasta);
        var a = b.Analisar(Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4)));
        var anel = new List<Coordinate> { new(300100,7750100), new(300100,7750140), new(300130,7750140), new(300130,7750100) };
        for (var i = 0; i <= 40; i++) anel.Add(new(300120 - .5 * i,7750100));
        var densa = new AnaliseImovel { Registro = a.Registro, Vinculo = a.Vinculo, Lotes = a.Lotes, Lote = new Polygon(new LinearRing(anel.ToArray())) };
        foreach (var lote in new[] { a, densa })
            Assert.Equal("A", Assert.Single(b.Mobilidade.NaTestada(b, lote, "Rua das Acácias"), x => x.Tabela == "Via").Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MesmoIdETracadoSoConfirmamComAtributosCoerentes(bool conflito)
    {
        var sq = Directory.CreateDirectory(Path.Combine(pasta, "SQLink PMU"));
        object Linha(int largura) => new
        {
            geometry = new {type = "LineString", coordinates = new[] {new[]{300070,7750091}, new[]{300160,7750091}}},
            properties = new {id2 = "A", nm_via = "Rua das Acacias", larg_via = largura }
        };
        File.WriteAllText(Path.Combine(sq.FullName,"dpgis_infr_viaria_vni.geojson"),
            JsonSerializer.Serialize(new {crs="EPSG:31984",features=new[]{Linha(7), Linha(conflito ? 9 : 7)}}));
        var b = BaseQgis.Carregar(pasta);
        var a = b.Analisar(Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4)));
        var frente = b.Mobilidade.FrenteNaTestada(b, a, "Rua das Acácias");
        if (conflito)
        {
            Assert.Empty(frente.Registros);
            Assert.Contains("Via · ID A", frente.Conflitos);
            Assert.Contains("Atributos divergentes", RelatorioHtml.Gerar(b,a,null,DateTimeOffset.UnixEpoch));
        }
        else Assert.Equal("A", Assert.Single(frente.Registros).Id);
    }

    [Fact]
    public void EixoDentroDoLoteOpostoExigeConferenciaNaFichaDoMapa()
    {
        BaseFicticia.Gravar(Path.Combine(pasta, "shapes", "Lotes.shp"), 5, ["InscImob"],
            ([(300100,7750100),(300100,7750140),(300130,7750140),(300130,7750100),(300100,7750100)], [BaseFicticia.Lote4]),
            ([(300075,7750080),(300075,7750096),(300160,7750096),(300160,7750080),(300075,7750080)], [BaseFicticia.Lote3]));
        var mapa = MapaLocalizacao.PorInscricao(BaseQgis.Carregar(pasta), BaseFicticia.Lote4);
        Assert.Contains(mapa.ObservacoesMapa, x => x.Contains("Largura da rua indeterminada"));
        Assert.Contains(mapa.Dados, x => x.Valor.Contains("Largura da rua indeterminada"));
        Assert.DoesNotContain("Rua 20,00 m", mapa.Svg);
    }

    [Fact]
    public void EixoDentroDoLoteOpostoNaoUsaOFundoComoAlinhamento()
    {
        var oposto = new Polygon(new LinearRing([new(-1,4),new(-1,20),new(1,20),new(1,4),new(-1,4)]));
        Assert.Null(Cotas.LarguraDaRua(new(0,0), new(0,6), [oposto], out var conflito));
        Assert.True(conflito);
        Assert.Null(Cotas.LarguraDaRua(new(0,0), new(0,4), [oposto]));
        Assert.Equal(4, Cotas.LarguraDaRua(new(0,0), new(0,2), [oposto])!.Metros);
    }
}
