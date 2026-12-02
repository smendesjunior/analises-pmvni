using Pmvni.Imoveis;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public class DadosBciTestes
{
    static Dictionary<string, Dictionary<string, string>> Ficha() => new()
    {
        [DadosBci.AbaCadastro] = new()
        {
            ["GPI - TrbContribuinteCadastro.inscricaoMunicipal"] = "01010560391001",
            ["GPI - TrbContribuinteCadastro.nome"] = "JUCIENE BERLEZE SCHIAVO CASSINE",
            ["GPI - TrbContribuinteCadastro.logradouro"] = "- Rua - PIERINA ALTOE PERIM",
            ["GPI - TrbContribuinteCadastro.codigoBairro"] = "17",
            ["GPI - TrbContribuinteCadastro.bairro"] = "PROVIDENCIA 1",
            ["GPI - TrbContribuinteCadastro.numero"] = "111",
            ["GPI - TrbContribuinteCadastro.estadoCadastro"] = "Ativo",
            ["GPI - TrbContribuinteCadastro.quadra"] = "056",
            ["GPI - TrbContribuinteCadastro.lote"] = "0391",
            ["GPI - Pessoa.logradouro"] = "Rua - ELIZA PAGOTTO FILETE",
        },
        ["9 - INFORMACOES GERAIS DO TERRENO"] = new() { ["9.25 - OCUPACAO"] = "NAO CONSTRUIDO" },
        ["13 - DIMENSOES DA UNIDADE"] = new() { ["13.65 - AREA DO TERRENO"] = "300,000000", ["13.68 - TESTADA DO IMOVEL"] = "12,000000" },
    };

    [Fact]
    public void Linhas_do_bci_usam_o_cadastro_do_imovel_e_nao_o_endereco_do_proprietario()
    {
        var l = DadosBci.Linhas(Ficha()).ToDictionary(x => x.Rotulo, x => x.Valor);
        Assert.Equal("(BCI) JUCIENE BERLEZE SCHIAVO CASSINE", l["Contribuinte"]);
        Assert.Equal("(BCI) Rua - PIERINA ALTOE PERIM, 111", l["Endereço"]);
        Assert.Equal("(BCI) PROVIDENCIA 1", l["Bairro"]);
        Assert.Equal("(BCI) Ativo", l["Situação"]);
        Assert.Equal("(BCI) Quadra 056 · Lote 0391", l["Quadra e lote"]);
        Assert.Equal("(BCI) NAO CONSTRUIDO", l["Ocupação"]);
        Assert.Equal("(BCI) 300,00 m²", l["Área do terreno"]);
        Assert.Equal("(BCI) 12,00 m", l["Testada"]);
    }

    [Fact]
    public void Bci_substitui_a_linha_da_base_no_mesmo_lugar()
    {
        var baseQgis = new List<LinhaFicha> { new("Contribuinte", "(QGis) NOME ANTIGO"), new("Zona", "(QGis) ZCN2"), new("Área do terreno", "(QGis) 280,00 m² (base)") };
        var r = DadosBci.Sobrepor(baseQgis, DadosBci.Linhas(Ficha()));
        Assert.Equal("Contribuinte", r[0].Rotulo);
        Assert.StartsWith("(BCI) ", r[0].Valor);
        Assert.Equal("(QGis) ZCN2", r[1].Valor);
        Assert.Equal("(BCI) 300,00 m²", r[2].Valor);
        Assert.Contains(r, x => x.Rotulo == "Bairro");
    }
}
