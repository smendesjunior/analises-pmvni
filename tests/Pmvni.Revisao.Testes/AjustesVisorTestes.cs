using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Visualizador QGIS (28/11/2026): a cor e a ordem das camadas escolhidas pelo usuário ficam nos ajustes; cor inválida e camada
/// repetida não entram.</summary>
public class AjustesVisorTestes
{
    [Fact]
    public void cor_e_ordem_das_camadas_vao_e_voltam_pelo_arquivo()
    {
        using var pasta = Ambiente.PastaDeTeste("ajustes-visor");
        var a = new Ajustes();
        a.VisorCores["lotes"] = "#AA3300";
        a.VisorCores["hidro"] = "vermelho";          // inválida: não grava
        a.VisorOrdem.AddRange(["lotes", "quadras", "lotes", "zoneamento"]);
        a.Salvar(pasta);
        var b = Ajustes.Carregar(pasta);
        Assert.Equal(new Dictionary<string, string> { ["lotes"] = "#aa3300" }, b.VisorCores);
        Assert.Equal(new[] { "lotes", "quadras", "zoneamento" }, b.VisorOrdem);
    }
}
