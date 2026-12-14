using Xunit;

namespace Pmvni.Imoveis.Testes;

public sealed class IntegridadeRelatorioTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();

    [Fact]
    public void parcial_do_gpi_nao_invalida_o_clique_no_mesmo_lote()
    {
        var b = BaseQgis.Carregar(pasta);
        var registro = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var ficha = FichaVisor.Montar(b, Assert.Single(FichaVisor.IndicesDosLotes(b, registro)))!;
        var parcial = ficha with { Linhas = [new LinhaFicha("Área do terreno", "DADO PARCIAL DO GPI")] };
        Assert.NotSame(ficha, parcial);
        Assert.True(ficha.MesmaSelecaoParaRelatorio(parcial));
        Assert.False(ficha.MesmaSelecaoParaRelatorio(parcial with { Indice = ficha.Indice + 1 }));
        Assert.False(ficha.MesmaSelecaoParaRelatorio(parcial with { Edificacao = true }));
        Assert.False(ficha.MesmaSelecaoParaRelatorio(parcial with { Inscricao = BaseFicticia.Lote5 }));
        Assert.False(ficha.MesmaSelecaoParaRelatorio(parcial with { ConflitoCadastral = true }));
        Assert.False(ficha.MesmaSelecaoParaRelatorio(null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void territorial_sem_bci_exibe_ressalva_sem_usar_parciais_do_gpi(bool cotas)
    {
        var b = BaseQgis.Carregar(pasta);
        var registro = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var ficha = FichaVisor.Montar(b, Assert.Single(FichaVisor.IndicesDosLotes(b, registro)))!;
        var parcial = ficha with { Linhas = [new LinhaFicha("Área do terreno", "DADO PARCIAL DO GPI")] };
        var html = RelatorioHtml.GerarLoteSemBci(b, parcial, [], cotas);
        Assert.Contains("Somente dados territoriais da base QGIS", html);
        Assert.Contains("não substitui o relatório cadastral", html);
        Assert.DoesNotContain("Sem registro cadastral associado", html);
        Assert.DoesNotContain("DADO PARCIAL DO GPI", html);
        Assert.Throws<InvalidOperationException>(() => RelatorioHtml.GerarLoteSemBci(b, parcial with { ConflitoCadastral = true }, [], cotas));
    }

    public void Dispose() => Directory.Delete(pasta, true);

    static Dictionary<string, Dictionary<string, string>> Ficha(string inscricao = BaseFicticia.Lote4) => new()
    {
        [DadosBci.AbaCadastro] = new()
        {
            ["GPI - TrbContribuinteCadastro.inscricaoMunicipal"] = inscricao,
            ["GPI - Rótulo - Nome"] = "EXEMPLO DO CADASTRO",
        },
        ["9 - TERRENO"] = new() { ["9.25 - OCUPAÇÃO"] = "OCUPAÇÃO ATUAL", ["9.27 - UTILIZAÇÃO DO IMÓVEL"] = "USO ATUAL" },
        ["13 - DIMENSÕES"] = new() { ["13.66 - ÁREA DA UNIDADE"] = "172,00", ["13.67 - ÁREA TOTAL DA EDIFICAÇÃO"] = "344,00" }
    };

    string Relatorio(Dictionary<string, Dictionary<string, string>> ficha)
    {
        var b = BaseQgis.Carregar(pasta);
        var r = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        return RelatorioHtml.Gerar(b, b.Analisar(r), null, DateTimeOffset.Now, bci: ficha);
    }

    [Fact]
    public void cadastro_com_inscricao_divergente_nao_e_misturado_ao_lote()
    {
        Assert.Throws<BciIncompletoException>(() => Relatorio(Ficha(BaseFicticia.Lote5)));
        Assert.Contains("EXEMPLO DO CADASTRO", Relatorio(Ficha(Inscricoes.Formatar(BaseFicticia.Lote4))));
    }

    [Fact]
    public void campos_acentuados_do_bci_prevalecem_sobre_o_qgis()
    {
        var html = Relatorio(Ficha());
        Assert.Contains("OCUPAÇÃO ATUAL", html);
        Assert.Contains("USO ATUAL", html);
        Assert.DoesNotContain(">Residencial<", html);
    }

    [Fact]
    public void campos_numerados_sem_espacos_ou_com_acentos_parciais_entram_uma_vez_na_ficha()
    {
        var ficha = Ficha();
        ficha["9 - TERRENO"] = new() { ["9.27-UTILIZAÇÃO DO IMÓVEL"] = "USO ATUAL" };
        ficha["13 - DIMENSÕES"] = new()
        {
            ["13.66- ÁREA DA UNIDADE"] = "172,00",
            ["13.67 - ÁREA TOTAL DA EDIFICACAO"] = "344,00",
            ["13.68 -TESTADA DO IMÓVEL"] = "31,00"
        };
        Assert.Null(DadosBci.MotivoIncompleto(ficha));
        var html = Relatorio(ficha);
        Assert.DoesNotContain(">Residencial<", html);
        Assert.Contains("<i class=\"lchip fonte\">BCI</i><b>USO ATUAL</b>", html);
        Assert.Contains("<i class=\"lchip fonte\">BCI</i><b>172,00 m²</b>", html);
        Assert.Contains("<i class=\"lchip fonte\">BCI</i><b>344,00 m²</b>", html);
        Assert.Contains("<i class=\"lchip fonte\">BCI</i><b>31,00 m</b>", html);
        var inicio = html.IndexOf("CADASTRO IMOBILIÁRIO - BCI", StringComparison.Ordinal);
        Assert.True(inicio >= 0);
        Assert.Contains("Sem outros campos preenchidos para exibir.", html[inicio..html.IndexOf("</section>", inicio, StringComparison.Ordinal)]);
    }

    [Fact]
    public void cadastro_distingue_rotulos_com_valores_iguais_sem_repetir_campos_consolidados()
    {
        var ficha = Ficha();
        var cadastro = ficha[DadosBci.AbaCadastro];
        cadastro["GPI - Rótulo - Energia"] = "REDE LOCAL";
        cadastro["GPI - Rótulo - Água"] = "REDE LOCAL";
        cadastro["GPI - Rótulo - Loteamento"] = "JARDIM MODELO";
        cadastro["GPI - Rótulo - Observação"] = "MODELO";
        cadastro["GPI - Rótulo - Estado do Cadastro"] = "Ativo";
        var html = Relatorio(ficha);
        var inicio = html.IndexOf("Cadastro no GPI", StringComparison.Ordinal);
        Assert.True(inicio >= 0);
        var quadro = html[inicio..html.IndexOf("</table>", inicio, StringComparison.Ordinal)];
        Assert.Contains(">Energia<", quadro);
        Assert.Contains(">Água<", quadro);
        Assert.Contains(">Observação<", quadro);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(quadro, ">REDE LOCAL<"));
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(quadro, ">JARDIM MODELO<"));
        Assert.DoesNotContain(">Estado do Cadastro<", quadro);
    }

    [Fact]
    public void documento_anexado_ao_nome_nao_vaza_na_capa_mapa_ou_ficha()
    {
        var ficha = Ficha();
        ficha[DadosBci.AbaCadastro]["GPI - Rótulo - Nome"] = "EXEMPLO CPF: 00000000001";
        var html = Relatorio(ficha);
        Assert.Contains("EXEMPLO", html);
        Assert.DoesNotContain("00000000001", html);
    }

    [Fact]
    public void referencia_sqlink_acompanha_logradouro_do_bci()
    {
        var sq = Directory.CreateDirectory(Path.Combine(pasta, "SQLink PMU")).FullName;
        File.WriteAllText(Path.Combine(sq, "Calcadas.csv"), "ID;Nome da via;Largura\n77;Rua Nova;9.0");
        var ficha = Ficha();
        ficha[DadosBci.AbaCadastro]["GPI - Rótulo - Logradouro"] = "Rua Nova";
        ficha[DadosBci.AbaCadastro]["GPI - Rótulo - Número"] = "111";
        var html = Relatorio(ficha);
        Assert.Contains("Referência por logradouro", html);
        Assert.Contains("Rua Nova.", html);
    }

    [Fact]
    public void documentos_saem_do_cabecalho_e_das_abas_sem_descartar_outros_campos()
    {
        var ficha = Ficha();
        ficha[DadosBci.AbaCadastro]["GPI - Rótulo - RG"] = "RG-FICTICIO";
        ficha[DadosBci.AbaCadastro]["GPI - Rótulo - Energia"] = "REDE LOCAL";
        ficha["9 - TERRENO"]["9.01 - CPF DO RESPONSÁVEL"] = "00000000001";
        ficha["9 - TERRENO"]["9.02 - CNPJ"] = "00000000000002";
        ficha["9 - TERRENO"]["9.03 - OBSERVAÇÃO"] = "Contato CPF: 00000000003";
        var html = Relatorio(ficha);
        Assert.DoesNotContain("RG-FICTICIO", html);
        Assert.DoesNotContain("00000000001", html);
        Assert.DoesNotContain("00000000000002", html);
        Assert.DoesNotContain("00000000003", html);
        Assert.Contains("REDE LOCAL", html);
        Assert.Contains(BaseFicticia.Lote4, html);
    }

    [Fact]
    public void area_do_bci_aparece_mesmo_quando_so_ha_blocos_de_outras_inscricoes()
    {
        BaseFicticia.IncluirEdificacoesComInscricaoPropria(pasta);
        var html = Relatorio(Ficha());
        Assert.Contains("172,00 m²", html);
        Assert.Contains("344,00 m²", html);
        Assert.Contains("a base não tem bloco desenhado com esta inscrição", html);
    }

    [Fact]
    public void o_quadro_identifica_a_inscricao_formatada_ao_buscar_o_cadastro()
    {
        var b = BaseQgis.Carregar(pasta);
        var quadro = QuadroEdificacoes.Montar(b, [(Inscricoes.Formatar(BaseFicticia.Lote3), 33)], BaseFicticia.Lote4);
        Assert.Equal("90,00 m²", Assert.Single(quadro!.Linhas).AreaUnidade);
    }

    [Theory]
    [InlineData(BaseFicticia.Lote4, true)]
    [InlineData(BaseFicticia.Lote6, false)]
    public void sqlink_nao_atribui_id_do_csv_a_calcada_sem_id_no_mapa(string inscricao, bool proxima)
    {
        var sq = Directory.CreateDirectory(Path.Combine(pasta, "SQLink PMU")).FullName;
        File.WriteAllText(Path.Combine(sq, "Calcadas.csv"), "ID;Nome da via;Largura\n77;Rua das Acácias;9.0");
        File.WriteAllText(Path.Combine(sq, "dpgis_calcadas_vni.geojson"), """
            {"crs":"EPSG:31984","features":[{"geometry":{"type":"LineString","coordinates":[[300060,7750095],[300120,7750095]]},
              "properties":{"nm_via":"Rua das Acacias","larg_calca":2}}]}
            """);
        var b = BaseQgis.Carregar(pasta);
        var a = b.Analisar(Assert.Single(b.Cadastro.PorInscricao(inscricao)));
        var referencia = b.Mobilidade.ReferenciaDoLogradouro(a.Lote, "R. das Acácias");
        if (proxima) Assert.Empty(Assert.Single(referencia.Proximos).Id);
        else Assert.Empty(referencia.Proximos);
        Assert.Equal("77", Assert.Single(referencia.Outros).Id);
    }
}
