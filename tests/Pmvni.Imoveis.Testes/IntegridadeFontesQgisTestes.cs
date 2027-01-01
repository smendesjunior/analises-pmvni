using System.IO.Compression;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public sealed class IntegridadeFontesQgisTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    string Shapes(string arquivo) => Path.Combine(pasta, "shapes", arquivo);
    static (double, double)[] Ret(double x, double y, double x2, double y2) =>
        [(x, y), (x, y2), (x2, y2), (x2, y), (x, y)];
    static AnaliseImovel Analisar(BaseQgis b) => b.Analisar(b.Cadastro.RegistroUnico(BaseFicticia.Lote4)!);
    public void Dispose() => Directory.Delete(pasta, true);

    [Fact]
    public void cadastro_explicito_prevalece_e_duas_alternativas_sem_indicacao_nao_autorizam_consulta()
    {
        var padrao = Path.Combine(pasta, "BASE_CADASTRAL_AUXILIAR", "Base_Cadastral_Auxiliar.sqlite");
        File.Copy(padrao, Path.Combine(pasta, "outra.sqlite"));
        Assert.Equal(padrao, FontesQgis.Verificar(pasta).BaseCadastral?.Caminho);
        File.Move(padrao, Path.Combine(pasta, "antiga.sqlite"));
        var inv = FontesQgis.Verificar(pasta);
        Assert.Null(inv.BaseCadastral);
        Assert.True(inv.LeituraParcial);
        Assert.Contains("conflito", FontesQgis.Resumo(inv));
        Assert.False(FontesQgis.TemFonteParaAnalise(pasta));
        File.WriteAllText(Path.Combine(pasta, "Mapa PDM.qgs"), "<qgis><datasource>./outra.sqlite|layername=imoveis</datasource></qgis>");
        Assert.Equal("outra.sqlite", FontesQgis.Verificar(pasta).BaseCadastral?.Relativo);
    }

    [Fact]
    public void projeto_ilegivel_nao_confirma_a_unica_camada_restante()
    {
        File.WriteAllText(Path.Combine(pasta, "Mapa PDM.qgz"), "cópia interrompida");
        var inv = FontesQgis.Verificar(pasta);
        Assert.True(inv.LeituraParcial);
        Assert.Null(inv.Camadas[Camada.Lotes]);
        Assert.False(FontesQgis.TemFonteParaAnalise(pasta));
    }

    [Fact]
    public void cadastro_baixado_nao_substitui_endereco_vigente_e_fica_como_pista()
    {
        var cadastro = BaseQgis.Carregar(pasta).Cadastro;
        Assert.Null(cadastro.EnderecoDaInscricao(BaseFicticia.Baixada));
        Assert.Null(cadastro.EnderecoDaInscricao(BaseFicticia.Baixada[..11]));
        Assert.Equal("Baixado", cadastro.SituacaoHistorica(BaseFicticia.Baixada));
        Assert.Null(cadastro.SituacaoHistorica(BaseFicticia.Lote4));
        Assert.Equal("RUA DAS ACACIAS, 120, CENTRO", cadastro.EnderecoDaInscricao(BaseFicticia.Lote4));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("\"Meter\",1", "\"Foot\",0.3048")]
    [InlineData("-39", "-45")]
    [InlineData("0.9996", "1")]
    [InlineData("10000000", "0")]
    public void projecao_sem_comprovacao_nao_autoriza_cruzamento(string? original, string? alterada)
    {
        if (original is null) File.Delete(Shapes("Hidro_app.prj"));
        else File.WriteAllText(Shapes("Hidro_app.prj"), BaseFicticia.Utm24.Replace(original, alterada));
        var b = BaseQgis.Carregar(pasta);
        Assert.Null(b[Camada.HidroApp]);
        Assert.NotNull(b[Camada.Lotes]);
        Assert.Throws<InvalidDataException>(() => MapaParaAnalise.Gerar(pasta, 0, true));
    }

    [Fact]
    public void prj_wkt2_confere_unidades_dos_eixos_e_dos_parametros()
    {
        const string wkt = """
            PROJCRS["SIRGAS 2000 / UTM zone 24S",BASEGEOGCRS["SIRGAS 2000",
            DATUM["Sistema de Referencia Geocéntrico para las Américas 2000",ELLIPSOID["GRS 1980",6378137,298.257222101,LENGTHUNIT["metre",1]]],
            PRIMEM["Greenwich",0,ANGLEUNIT["degree",0.0174532925199433]]],
            CONVERSION["UTM zone 24S",METHOD["Transverse Mercator"],
            PARAMETER["Latitude of natural origin",0,ANGLEUNIT["degree",0.0174532925199433]],
            PARAMETER["Longitude of natural origin",-39,ANGLEUNIT["degree",0.0174532925199433]],
            PARAMETER["Scale factor at natural origin",0.9996,SCALEUNIT["unity",1]],
            PARAMETER["False easting",500000,LENGTHUNIT["metre",1]],PARAMETER["False northing",10000000,LENGTHUNIT["metre",1]]],
            CS[Cartesian,2],AXIS["Easting",east,ORDER[1],LENGTHUNIT["metre",1]],AXIS["Northing",north,ORDER[2],LENGTHUNIT["metre",1]],ID["EPSG",31984]]
            """;
        File.WriteAllText(Shapes("Lotes.prj"), wkt);
        Assert.False(Shapefile.EhGeografico(Shapes("Lotes.shp")));
        File.WriteAllText(Shapes("Lotes.prj"), wkt.Replace("east,ORDER", "west,ORDER"));
        Assert.Throws<InvalidDataException>(() => Shapefile.EhGeografico(Shapes("Lotes.shp")));
    }

    [Fact]
    public void versao_oficial_do_projeto_prevalece_e_conflito_sem_projeto_fica_visivel()
    {
        var novo = Path.Combine(Directory.CreateDirectory(Path.Combine(pasta, "2026_01")).FullName, "Zoneamento_2026_01.shp");
        BaseFicticia.Gravar(novo, 5, ["ZONA"], (Ret(300000,7750000,300500,7750500), ["ZAT"]));
        File.SetLastWriteTimeUtc(novo, DateTime.UtcNow.AddYears(-3));
        var cache = new CacheBaseQgis();
        var conflito = cache.Obter(pasta);
        Assert.Null(conflito[Camada.Zoneamento]);
        Assert.Contains("conflito", FontesQgis.Resumo(conflito.Inventario));
        using (var projeto = ZipFile.Open(Path.Combine(pasta, "Mapa PDM.qgz"), ZipArchiveMode.Create))
        using (var escritor = new StreamWriter(projeto.CreateEntry("Mapa PDM.qgs").Open()))
            escritor.Write("<qgis><projectlayers><maplayer><datasource>./2026_01/Zoneamento_2026_01.shp|layerid=0</datasource></maplayer></projectlayers></qgis>");
        var vigente = cache.Obter(pasta);
        Assert.Equal(novo, vigente[Camada.Zoneamento]!.Fonte.Caminho);
        var mapa = MapaLocalizacao.PorInscricao(vigente, BaseFicticia.Lote4);
        Assert.Contains(mapa.Dados, d => d.Rotulo == "Zona (2026)" && d.Valor == "ZAT");
        File.Delete(novo);
        Assert.Null(cache.Obter(pasta)[Camada.Zoneamento]);
    }

    [Fact]
    public void troca_no_conteudo_do_dbf_mesmo_tamanho_e_data_invalida_a_consulta()
    {
        var cache = new CacheBaseQgis();
        var antes = cache.Obter(pasta);
        var dbf = Path.ChangeExtension(antes[Camada.Zoneamento]!.Fonte.Caminho, ".dbf");
        var data = File.GetLastWriteTimeUtc(dbf);
        var bytes = File.ReadAllBytes(dbf);
        "ABCD"u8.CopyTo(bytes.AsSpan(bytes.AsSpan().IndexOf("ZCN2"u8)));
        File.WriteAllBytes(dbf, bytes);
        File.SetLastWriteTimeUtc(dbf, data);
        var depois = cache.Obter(pasta);
        Assert.NotEqual(antes.Identidade, depois.Identidade);
        Assert.Equal("ZCN2", Analisar(antes).Zoneamento!.Zona);
        Assert.Equal("ABCD", Analisar(depois).Zoneamento!.Zona);
        Assert.Same(depois, cache.Obter(pasta));
    }

    [Fact]
    public void cobertura_incompleta_nao_permite_concluir_ausencia()
    {
        var longe = Ret(301000,7751000,301100,7751100);
        (double, double)[] colinear = [(300100,7750100),(300110,7750100),(300120,7750100),(300100,7750100)];
        foreach (var nome in new[] { "AUC.shp", "Per_urb_2022.shp", "Edificacao.shp" })
            BaseFicticia.Gravar(Shapes(nome), 5, ["NOME"], (longe, ["Fora"]), (colinear, ["Descartada"]));
        BaseFicticia.Gravar(Shapes("Hidro_app.shp"), 3, ["TIPO"], (longe, ["Rio"]), ([(1,1),(1,1)], ["Rio"]));
        var b = BaseQgis.Carregar(pasta);
        Assert.True(b[Camada.Auc]!.CoberturaIncompleta);
        Assert.Throws<InvalidDataException>(() => MapaParaAnalise.Gerar(pasta, 0, true));
        var mapa = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4);
        foreach (var rotulo in new[] { "AUC", "Perímetro", "Edificação", "APP / rio" })
            Assert.Contains(mapa.Dados, d => d.Rotulo == rotulo && d.Valor.StartsWith("Cobertura incompleta"));
        Assert.True(mapa.AppAConferir);
        Assert.DoesNotContain(FichaVisor.Montar(b, 0)!.Linhas, l => l.Valor.StartsWith("Fora d"));
    }

    [Fact]
    public void sem_cadastro_na_base_configurada_usa_copia_autorizada_ou_informa_indisponibilidade()
    {
        var entrada = Path.Combine(pasta, "busca.json");
        File.WriteAllText(entrada, """{"inscricoes":["01020030004001"]}""");
        File.Delete(Path.Combine(pasta, "BASE_CADASTRAL_AUXILIAR", "Base_Cadastral_Auxiliar.sqlite"));
        Assert.True(FontesQgis.TemFonteQgis(pasta));
        Assert.False(FontesQgis.TemFonteParaAnalise(pasta));
        var semCadastro = ConsultaParaAnalise.ConsultarArquivo(pasta, null, entrada, default);
        Assert.Equal("INDISPONIVEL", semCadastro["situacao"]!.ToString());
        Assert.Contains("Cadastro", semCadastro["tentativas"]![0]!["motivo"]!.ToString());
        var kit = BaseFicticia.Criar();
        try
        {
            Assert.True(FontesQgis.TemFonteParaAnalise(kit));
            var consulta = ConsultaParaAnalise.ConsultarArquivo(pasta, kit, entrada, default);
            Assert.Equal("CONSULTADA", consulta["situacao"]!.ToString());
            Assert.Equal("kit", consulta["origemBase"]!.ToString());
            Assert.Equal(BaseQgis.Carregar(kit).Identidade, consulta["identidadeBase"]!.ToString());
            Assert.Equal(BaseFicticia.Lote4, consulta["candidatos"]![0]!["unidades"]![0]!["inscricao"]!.ToString());
        }
        finally { Directory.Delete(kit, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void testada_de_trinta_metros_nao_inclui_laterais_nem_duplica_trechos(bool dividir)
    {
        if (dividir)
            BaseFicticia.Gravar(Shapes("Logradouro.shp"), 3, ["NomeLogra"],
                ([(300080,7750090),(300115,7750090)], ["Rua A"]),
                ([(300110,7750090),(300150,7750090)], ["Rua A"]));
        var b = BaseQgis.Carregar(pasta);
        Assert.Equal(30, Assert.Single(Analisar(b).Frentes).Testada, 5);
        Assert.Contains(FichaVisor.Montar(b, 0)!.Linhas, l => l.Rotulo == "Testada" && l.Valor.Contains("estimativa"));
    }

    [Fact]
    public void sobreposicao_e_cobertura_parcial_de_loteamento_nao_comprovam_aprovacao()
    {
        var shp = Path.Combine(pasta, "SHAPE_LOTEAMENTOS", "NOME DO LOTEAMENTO.shp");
        BaseFicticia.Gravar(shp, 5, ["nome"], (Ret(300080,7750080,300120,7750150), ["Fictício A"]));
        var parcial = BaseQgis.Carregar(pasta);
        Assert.Contains("Cobertura parcial", Analisar(parcial).Loteamento);
        BaseFicticia.Gravar(shp, 5, ["nome"], (Ret(300080,7750080,300120,7750150), ["Fictício A"]),
            (Ret(300100,7750080,300160,7750150), ["Fictício B"]));
        var b = BaseQgis.Carregar(pasta);
        var dado = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4).Dados.Single(d => d.Rotulo == "Parcelamento");
        Assert.Contains("sobrepostos", dado.Valor);
        Assert.Contains("Fictício A / Fictício B", dado.Valor);
        Assert.DoesNotContain("aprovado", dado.Valor);
        Assert.Equal(Analisar(b).Loteamento, dado.Valor);
    }
}
