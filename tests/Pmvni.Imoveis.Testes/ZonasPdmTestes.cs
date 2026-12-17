using Pmvni.Imoveis;
using Xunit;

namespace Pmvni.Imoveis.Testes;

/// <summary>O relatório da zona aberto pela tag do mapa (2026-12-17): o que o PDM diz de cada zona, pela sigla como a base QGIS escreve.</summary>
public class ZonasPdmTestes
{
    /// <summary>As siglas do campo ZONA da camada Zoneamento_2025_10 da base QGIS: todas precisam abrir um relatório.</summary>
    [Theory]
    [InlineData("ZCC1", "ZCC-1")]
    [InlineData("ZCC2", "ZCC-2")]
    [InlineData("ZCN1", "ZCN-1")]
    [InlineData("ZCN2", "ZCN-2")]
    [InlineData("ZRC1", "ZRC-1")]
    [InlineData("ZRC2", "ZRC-2")]
    [InlineData("ZRN1", "ZRN-1")]
    [InlineData("ZRN2", "ZRN-2")]
    [InlineData("ZN1", "ZN-1")]
    [InlineData("ZN2", "ZN-2")]
    [InlineData("ZRE", "ZRE")]
    [InlineData("ZDI", "ZDI")]
    [InlineData("ZIE", "ZIE")]
    [InlineData("ZEIS", "ZEIS")]
    [InlineData("ZRUR", "ZRUR")]
    public void cada_sigla_da_base_qgis_abre_a_zona_do_pdm(string noMapa, string sigla)
    {
        var zona = ZonasPdm.Consultar(noMapa);
        Assert.NotNull(zona);
        Assert.Equal(sigla, zona.Sigla);
        Assert.NotEmpty(zona.Nome);
        Assert.NotEmpty(zona.Referencia);
        Assert.Equal(10, zona.Usos.Count);
        Assert.NotEmpty(zona.Observacoes);
    }

    [Fact]
    public void a_sigla_vale_com_ou_sem_hifen_espacos_e_caixa()
    {
        Assert.Equal("ZCC-1", ZonasPdm.Consultar(" zcc-1 ")?.Sigla);
        Assert.Equal("ZCC-1", ZonasPdm.Consultar("Zcc 1")?.Sigla);
        Assert.Null(ZonasPdm.Consultar("ZZZ"));
        Assert.Null(ZonasPdm.Consultar(""));
        Assert.Null(ZonasPdm.Consultar(null));
    }

    [Fact]
    public void indices_e_usos_saem_como_a_lei_escreve_e_o_uso_ganha_o_tom()
    {
        var zona = ZonasPdm.Consultar("ZCC1")!;
        Assert.Equal(10, zona.Indices.Count);
        Assert.Contains(zona.Indices, l => l is { Rotulo: "Taxa de ocupação máxima", Valor: "80%", Tom: null });
        Assert.Contains(zona.Usos, l => l is { Rotulo: "RU · Residência unifamiliar", Valor: "Permitido", Tom: "ok" });
        Assert.Contains(zona.Usos, l => l is { Rotulo: "CS2 · Comércio e serviços 2", Valor: "Proibido", Tom: "erro" });
        // Uso condicionado não é permitido nem proibido: fica em alerta, com o texto da lei.
        Assert.Contains(ZonasPdm.Consultar("ZN1")!.Usos, l => l is { Valor: "Ver art. 34, § 7º", Tom: "alerta" });
        // As zonas naturais não têm índices no Anexo VI.
        Assert.Empty(ZonasPdm.Consultar("ZN1")!.Indices);
    }

    [Fact]
    public void a_fonte_traz_a_versao_as_regras_gerais_e_o_endereco_da_camara()
    {
        var fonte = ZonasPdm.Fonte;
        Assert.Contains("1.382/2020", fonte.Fonte);
        Assert.Matches(@"^\d{2}/\d{2}/\d{4}$", fonte.Versao);
        Assert.NotEmpty(fonte.RegrasGerais);
        Assert.NotNull(fonte.Url);
        Assert.Equal("camaravni.camarasempapel.com.br", fonte.Url.Host);
        Assert.Equal(Uri.UriSchemeHttps, fonte.Url.Scheme);
    }
}
