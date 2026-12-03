using System.Text.Json;
using NetTopologySuite.Geometries;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public class TrechosLogradouroTestes
{
    [Fact]
    public void confere_percurso_extremidades_e_sentido()
    {
        var eixo = new LineString([new(0, 0), new(100, 0)]);
        Assert.True(MobilidadePmu.MesmoTrecho(eixo, new([new(102, 3), new(1, 3)]), 6));
        Assert.False(MobilidadePmu.MesmoTrecho(eixo, new([new(100, 0), new(200, 0)]), 6));
        Assert.False(MobilidadePmu.MesmoTrecho(eixo, new([new(0, 8), new(100, 8)]), 6));
        Assert.False(MobilidadePmu.MesmoTrecho(eixo, new([new(0, 0), new(50, 12), new(100, 0)]), 6));
    }

    [Fact]
    public void sao_camilo_real_usa_um_tracado_e_um_relatorio_para_as_duas_fontes()
    {
        var kit = Environment.GetEnvironmentVariable("PMVNI_TESTE_SQLINK");
        if (kit is null) return;
        var b = BaseQgis.Carregar(kit);
        var eixo = Assert.Single(b[Camada.Logradouros]!.Feicoes, f => f.Atributo("NomeLogra") == "RUA SAO CAMILO");
        var trecho = Assert.IsType<TrechoLogradouro>(b.Mobilidade.TrechoDoEixo(eixo.Indice));
        Assert.Equal("450", trecho.IdSQLink);
        Assert.Contains(trecho.Registros, r => r.Tabela == "Calçada");
        using var mapa = JsonDocument.Parse(DadosVisor.Gerar(b));
        var selecoes = mapa.RootElement.GetProperty("camadas").EnumerateArray()
            .SelectMany(c => c.GetProperty("f").EnumerateArray())
            .Where(f => f.TryGetProperty("trechoQgis", out var indice) && indice.GetInt32() == eixo.Indice).ToArray();
        Assert.Equal(3, selecoes.Length);
        Assert.Single(selecoes.Select(f => f.GetProperty("g").GetRawText()).Distinct());
        foreach (var f in selecoes.Where(f => f.TryGetProperty("refPmu", out _)))
            Assert.Same(trecho, b.Mobilidade.TrechoDaFeicaoPmu(f.GetProperty("refPmu").GetInt32()));
        var html = RelatorioHtml.GerarVia(trecho.Nome, "", trecho.Registros, null, TrechoLogradouro.Fontes, trecho);
        Assert.Contains("169,71 m", html);
        Assert.Contains("177,53", html);
        Assert.Contains("450", html);
        Assert.Contains("FID", html);
    }
}
