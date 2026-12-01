using Pmvni.Imoveis;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public class MobilidadeTestes
{
    [Fact]
    public void kit_local_conserva_trechos_e_divulga_apenas_totais_de_pesquisa()
    {
        var kit = Environment.GetEnvironmentVariable("PMVNI_TESTE_SQLINK");
        if (kit is null) return;
        var avisos = new List<string>();
        var pmu = MobilidadePmu.Carregar(kit, avisos, CancellationToken.None);
        Assert.Empty(avisos);
        Assert.Equal(888, pmu.Totais["Calcadas"]);
        Assert.Equal(891, pmu.Totais["Infraestrutura viaria"]);
        Assert.Equal(19, pmu.Totais["Pontos de onibus"]);
        Assert.Equal(16, pmu.Totais["Pesquisa ciclistas (pontos no GeoJSON)"]);
        Assert.Equal(7, pmu.Totais["Pesquisa logistica urbana (pontos no GeoJSON)"]);
        Assert.Empty(pmu.Registros("Rua Sem Nome"));
        var via = pmu.Registros("Avenida Domingos Perim");
        Assert.True(via.Count > 2);
        Assert.Equal(via, pmu.Registros("Av. Domingos Perim"));
        Assert.Contains(via, x => x.StartsWith("Pontos de onibus · ID 18"));
        var calcada = Assert.Single(pmu.Detalhes("Av. Domingos Perim"), r => r.Tabela == "Calcadas" && r.Id == "81");
        Assert.Equal("1.2", calcada.Atributos["Largura das Calçadas (média)"]);
        Assert.Contains("Concreto", calcada.Atributos["Tipo de Pavimento"]);
        Assert.Contains("Não", calcada.Atributos["Sinalização Tátil?"]);
        Assert.All(via, x => Assert.DoesNotContain("Pesquisa", x));
    }
}
