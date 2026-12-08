using Pmvni.Imoveis;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public class MobilidadeTestes
{
    [Theory]
    [InlineData("Gabriel Zandonade","R. Gabriel Zandonadi","RUA GABRIEL ZANDONADI")]
    [InlineData("Av. Domingos Perim","Domingos Perim","DOMINGOS PERIM")]
    [InlineData("Trav. Três Irmãos","Rua Tres Irmaos","RUA TRES IRMAOS")]
    [InlineData("Rod. ES-477","ES 477","ES 477")]
    [InlineData("Rua Antonio Sul","Antonio Sol",null)]
    [InlineData("Rodovia ES-477","ES 478",null)]
    [InlineData("Rua Dona Ana","Dona Ani",null)]
    [InlineData("Rua Zandonade","Zandonadi",null)]
    [InlineData("Rua Gabriel Nordeste","Gabriel Nordesti",null)]
    [InlineData("Rua Sem Nome","Sem nome",null)]
    public void compara_nomes_sem_tipo_e_preserva_tokens_significativos(string alvo,string candidato,string? esperado)
    {
        Assert.Equal(esperado,MobilidadePmu.ResolverNome(alvo,[candidato]));
    }

    [Fact]
    public void recusa_homonimos_e_duas_grafias_igualmente_proximas()
    {
        Assert.Null(MobilidadePmu.ResolverNome("Gabriel Zandonade",["Rua Gabriel Zandonadi","Rua Gabriel Zandonado"]));
        Assert.Null(MobilidadePmu.ResolverNome("Domingos Perim",["Rua Domingos Perim","Av. Domingos Perim"]));
        Assert.Equal("RUA GABRIEL ZANDONADE",MobilidadePmu.ResolverNome("Gabriel Zandonade",
            ["Rua Gabriel Zandonadi","Rua Gabriel Zandonade"]));
    }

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
        Assert.Equal(via, pmu.Registros("Domingos Perim"));
        Assert.Contains(via, x => x.StartsWith("Pontos de onibus · ID 18"));
        var calcada = Assert.Single(pmu.Detalhes("Av. Domingos Perim"), r => r.Tabela == "Calcadas" && r.Id == "81");
        Assert.Equal("1.2", calcada.Atributos["Largura das Calçadas (média)"]);
        Assert.Contains("Concreto", calcada.Atributos["Tipo de Pavimento"]);
        Assert.Contains("Não", calcada.Atributos["Sinalização Tátil?"]);
        Assert.All(via, x => Assert.DoesNotContain("Pesquisa", x));
    }

    [Fact]
    public void antonieta_com_lote_confirmado_exibe_a_via_e_a_calcada_da_geometria()
    {
        var kit = Environment.GetEnvironmentVariable("PMVNI_TESTE_SQLINK");
        if (kit is null) return;
        var b = BaseQgis.Carregar(kit);
        var a = b.Analisar(Assert.Single(b.Cadastro.PorInscricao("02010350369001")));
        var html = RelatorioHtml.Gerar(b, a, null, DateTimeOffset.Now);
        Assert.Contains("<b>330</b>", html);
        var frente = b.Mobilidade.FrenteNaTestada(b, a, "RUA ANTONIETA FURLANETO BRAGATO", aceitarInscricaoAnterior: true);
        Assert.Equal(VinculoMapa.Confirmado, a.Vinculo);
        Assert.Empty(Assert.Single(frente.Registros, r => r.Tabela == "Calçada").Id);
        Assert.Contains("<b>sem ID</b>", html);
        Assert.DoesNotContain("<b>329</b>", html); // O ID do CSV não vem na geometria da calçada.
        Assert.Contains("9,00 m", html);
        Assert.Contains("206,74 m", html);
        Assert.DoesNotContain("Referência por logradouro", html);
    }

    [Fact]
    public void nona_vitoria_sem_testada_mostra_so_o_trecho_mais_proximo_e_lista_os_demais()
    {
        var kit = Environment.GetEnvironmentVariable("PMVNI_TESTE_SQLINK");
        if (kit is null) return;
        var b = BaseQgis.Carregar(kit);
        var a = b.Analisar(Assert.Single(b.Cadastro.PorInscricao("02010220037001")));
        var referencia = b.Mobilidade.ReferenciaDoLogradouro(a.Lote, "Avenida NONA VITORIA");
        Assert.True(referencia.Proximos.Count(r => r.Tabela == "Via") <= 1);
        Assert.True(referencia.Proximos.Count(r => r.Tabela == "Calçada") <= 1);
        Assert.NotEmpty(referencia.Outros);
        var html = RelatorioHtml.Gerar(b, a, null, DateTimeOffset.Now);
        Assert.Contains("Outros trechos da via", html);
        Assert.True(System.Text.RegularExpressions.Regex.Count(html, "CARACTERÍSTICAS DA VIA") <= 2);
    }

    [Fact]
    public void garagem_gabriel_zandonadi_seleciona_o_segmento_da_testada()
    {
        var kit = Environment.GetEnvironmentVariable("PMVNI_TESTE_SQLINK");
        if (kit is null) return;
        var b = BaseQgis.Carregar(kit);
        var r = Assert.Single(b.Cadastro.PorInscricao("01020240324001"));
        var locais = b.Mobilidade.NaTestada(b, b.Analisar(r), "Rua Gabriel Zandonadi");
        var via = Assert.Single(locais, x => x.Tabela == "Via");
        Assert.Equal("575", via.Id);
        Assert.Contains("7,00 m", via.Atributos.Values);
        Assert.Contains("67,39 m", via.Atributos.Values);
    }

    [Fact]
    public void domingos_perim_mostra_maior_testada_e_lista_demais_trechos_sem_incluir_a_transversal()
    {
        var kit = Environment.GetEnvironmentVariable("PMVNI_TESTE_SQLINK");
        if (kit is null) return;
        var b = BaseQgis.Carregar(kit);
        var loja = b.Analisar(Assert.Single(b.Cadastro.PorInscricao("01010140065001")));
        var frente = b.Mobilidade.FrenteNaTestada(b, loja, "Avenida Domingos Perim");
        Assert.Equal("283", Assert.Single(frente.Registros, r => r.Tabela == "Via").Id);
        Assert.Equal("313", Assert.Single(frente.OutrosTrechos, r => r.Tabela == "Via").Id);
        Assert.Contains(frente.Registros, x => x.Tabela == "Calçada" && x.Atributos.Values.Contains("2,00 m"));
        Assert.Empty(b.Mobilidade.NaTestada(b, loja, "Endereço sem correspondência"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void vinculo_independe_do_nome_mas_exige_tracado_compativel_e_inequivoco(bool duplicarEixo)
    {
        var pasta=BaseFicticia.Criar();
        try
        {
            var sq=Directory.CreateDirectory(Path.Combine(pasta,"SQLink PMU")).FullName;
            object Linha(string id,double[][] coordenadas) => new {
                geometry=new {type="LineString",coordinates=coordenadas},
                properties=new {id2=id,nm_via="Outro nome"}
            };
            var feicoes=new List<object> {
                Linha("eixo",[[300070,7750091],[300160,7750091]]),
                Linha("transversal",[[300115,7750060],[300115,7750110]]),
                Linha("prolongamento",[[300065,7750090],[300100,7750090]])
            };
            if(duplicarEixo) feicoes.Add(Linha("paralelo",[[300070,7750091.2],[300160,7750091.2]]));
            File.WriteAllText(Path.Combine(sq,"dpgis_infr_viaria_vni.geojson"),
                System.Text.Json.JsonSerializer.Serialize(new {crs="EPSG:31984",features=feicoes}));
            var b=BaseQgis.Carregar(pasta);
            var a=b.Analisar(Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4)));
            var dados=b.Mobilidade.NaTestada(b,a,"Rua das Acácias");
            if(duplicarEixo) Assert.Empty(dados);
            else Assert.Equal("eixo",Assert.Single(dados).Id);
        }
        finally { Directory.Delete(pasta,true); }
    }
}
