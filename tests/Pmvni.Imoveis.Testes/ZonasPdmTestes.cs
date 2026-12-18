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
        var invertida = zona with { Usos = zona.Usos.Reverse().ToArray() };
        Assert.Equal(10, UsosPdm.Grupos.Select(g => g.Sigla).Distinct().Count());
        foreach (var grupo in UsosPdm.Grupos)
        {
            var linha = Assert.Single(zona.Usos, l => l.Rotulo.Split(' ')[0] == grupo.Sigla);
            Assert.Equal(linha, UsosPdm.Situacao(invertida, grupo.Sigla));
        }
        Assert.Null(UsosPdm.Situacao(zona, "*"));
        Assert.NotEmpty(zona.Observacoes);
        var ficha = zona.IndicesDaFicha().ToList();
        Assert.Equal(10, ficha.Count);
        Assert.Equal(10, ficha.Select(x => x.Campo).Distinct().Count());
        if (sigla is "ZN-1" or "ZN-2")
        {
            Assert.Empty(zona.Indices);
            Assert.All(ficha, x => Assert.Equal("Não consta", x.Linha.Valor));
            Assert.Contains(sigla == "ZN-1" ? "preservada" : "art. 46", zona.Observacoes[0]);
        }
        else
        {
            Assert.Equal(10, zona.Indices.Count);
            foreach (var (campo, linha) in ficha)
                Assert.Equal(zona.Indices.Single(i => i.Rotulo == campo).Valor, linha.Valor);
        }
    }

    [Fact]
    public void o_anexo_iii_separa_as_atividades_das_duas_ressalvas_de_telecomunicacoes()
    {
        var todas = UsosPdm.Consultar("");
        Assert.Equal(729, todas.Count);
        Assert.Equal(todas.Count, todas.Select(a => a.Cnae).Distinct().Count());
        Assert.All(todas, a =>
        {
            Assert.False(string.IsNullOrWhiteSpace(a.Atividade));
            Assert.False(string.IsNullOrWhiteSpace(a.Cnae));
            if (a.Grupo != "*") Assert.Contains(UsosPdm.Grupos, g => g.Sigla == a.Grupo);
        });
        Assert.Equal(["4221-9/04", "4221-9/05"], UsosPdm.Consultar("", "*").Select(a => a.Cnae));
        Assert.Equal("Sem grupo", Assert.Single(UsosPdm.Consultar("4221904")).GrupoExibido);
        Assert.Equal(4, UsosPdm.Grupos.Select(g => g.Categoria).Distinct().Count());
        Assert.Equal(231, UsosPdm.Consultar("", "CS1").Count);
        Assert.Equal(125, UsosPdm.Consultar("", "CS2").Count);
        Assert.Equal(63, UsosPdm.Consultar("", "CS3").Count);
    }

    [Theory]
    [InlineData("minimercados", "4712-1/00", "CS1")]
    [InlineData("supermercados", "4711-3/02", "CS2")]
    [InlineData("hipermercados", "4711-3/01", "CS3")]
    [InlineData("4711302", "4711-3/02", "CS2")]
    [InlineData("47.11-3/01", "4711-3/01", "CS3")]
    [InlineData("cafe  cultivo", "01.34-2", "AP")]
    [InlineData("TORREFACAO cafe i2", "10.81-3", "I2")]
    public void busca_por_atividade_codigo_e_grupo(string termo, string cnae, string grupo)
    {
        var item = Assert.Single(UsosPdm.Consultar(termo));
        Assert.Equal(cnae, item.Cnae);
        Assert.Equal(grupo, item.Grupo);
        Assert.Equal(item, Assert.Single(UsosPdm.Consultar(termo, grupo)));
        Assert.Empty(UsosPdm.Consultar(termo, "*"));
    }

    [Fact]
    public void a_sigla_completa_filtra_o_grupo_e_nao_um_trecho_da_descricao()
    {
        Assert.Equal(23, UsosPdm.Consultar(" ap ").Count);
        Assert.Equal(UsosPdm.Consultar("", "AP"), UsosPdm.Consultar("AP"));
        Assert.Empty(UsosPdm.Consultar("AP", "PP"));
        Assert.Equal("PP", Assert.Single(UsosPdm.Consultar("caprinos")).Grupo);
    }

    [Fact]
    public void a_subclasse_ausente_pode_sugerir_a_classe_mais_proxima_sem_inventar_enquadramento()
    {
        Assert.Empty(UsosPdm.Consultar("55.10-8/01"));
        Assert.Equal("55.10-8", UsosPdm.SugerirCodigoMaisAmplo("55.10-8/01"));
        Assert.Equal("11.21-6", UsosPdm.SugerirCodigoMaisAmplo("1121600"));
        Assert.Null(UsosPdm.SugerirCodigoMaisAmplo("4711-3/02"));
        Assert.Null(UsosPdm.SugerirCodigoMaisAmplo("55.10-8"));
        Assert.Null(UsosPdm.SugerirCodigoMaisAmplo("55.10-8/01 mercado"));
        Assert.Null(UsosPdm.SugerirCodigoMaisAmplo("0000000"));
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
    public void a_ficha_prioriza_altura_gabarito_e_taxas_e_preserva_as_ressalvas_do_quadro()
    {
        var ficha = ZonasPdm.Consultar("ZCC1")!.IndicesDaFicha().Select(x => x.Linha).ToList();
        Assert.Equal(["23,50 m", "7 pavimentos *3", "80%", "4,20", "10%"], ficha.Take(5).Select(x => x.Valor));
        Assert.StartsWith("TO/CO", ficha[2].Rotulo);
        Assert.StartsWith("CA", ficha[3].Rotulo);
        Assert.StartsWith("TP", ficha[4].Rotulo);
        Assert.Contains(ficha, x => x.Valor == "O existente *2");
        Assert.Contains(ZonasPdm.Consultar("ZRC1")!.IndicesDaFicha(), x =>
            x.Campo == "Gabarito máximo" && x.Linha.Valor == "4 no art. 4º e 5 no Anexo VI (*4)");
    }

    [Fact]
    public void uma_lacuna_na_transcricao_nao_vira_ausencia_de_limite_nem_desloca_os_outros_valores()
    {
        var zona = ZonasPdm.Consultar("ZCC1")!;
        var parcial = zona with { Indices = zona.Indices.Where(i => i.Rotulo != "Altura máxima").Reverse().ToList() };
        var ficha = parcial.IndicesDaFicha().ToDictionary(x => x.Campo, x => x.Linha.Valor);
        Assert.Equal("A conferir", ficha["Altura máxima"]);
        Assert.Equal("7 pavimentos *3", ficha["Gabarito máximo"]);
        Assert.Equal("12,00 m", ficha["Testada mínima"]);
        var semDados = zona with { Indices = [] };
        Assert.False(semDados.SemQuadroNoAnexoVI);
        Assert.All(semDados.IndicesDaFicha(), x => Assert.Equal("A conferir", x.Linha.Valor));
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
