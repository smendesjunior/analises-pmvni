using System.Buffers.Binary;
using System.Text;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public sealed class IntegridadeCamadasTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    string Shape(string nome) => Path.Combine(pasta, "shapes", nome);
    public void Dispose() => Directory.Delete(pasta, true);

    void AlterarCadastro(string sql)
    {
        var arquivo = Path.Combine(pasta, "BASE_CADASTRAL_AUXILIAR", "Base_Cadastral_Auxiliar.sqlite");
        using var banco = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = arquivo, Pooling = false }.ToString());
        banco.Open();
        using var comando = banco.CreateCommand();
        comando.CommandText = sql;
        comando.ExecuteNonQuery();
    }

    [Fact]
    public void cadastro_mapa_e_busca_usam_a_mesma_inscricao_normalizada_sem_escolher_entre_ativos()
    {
        AlterarCadastro("""
            UPDATE cadastro_imobiliario SET inscricao_municipal = '0102003006001' WHERE linha_fonte = 4;
            INSERT INTO cadastro_imobiliario(linha_fonte, inscricao_municipal, situacao, nome_do_contribuinte) VALUES
                (8,'01.02.003.0004.001','Ativo','OUTRO ATIVO'),
                (9,'01.02.003.0006.001','Baixado','NOME ANTIGO'),
                (10,'01.02.003.0006.002','Inativo','NOME INATIVO');
            """);
        var b = BaseQgis.Carregar(pasta);
        Assert.Equal(2, b.Cadastro.PorInscricao(BaseFicticia.Lote4).Count);
        Assert.Null(b.Cadastro.RegistroUnico(BaseFicticia.Lote4));
        Assert.Null(b.Cadastro.RegistroUnico(BaseFicticia.Baixada));
        Assert.Equal(4, b.Cadastro.RegistroUnico(BaseFicticia.Lote6)!.LinhaFonte);
        Assert.Equal(3, b.Cadastro.DoMesmoTerreno(BaseFicticia.Lote6Desenho).Count());
        Assert.Equal(["PROPRIETARIO NAO IDENTIFICADO"], b.Cadastro.NomesDoTerreno(BaseFicticia.Lote6Desenho));
        Assert.Equal(4, Assert.Single(b.BuscarLotesNoCadastro(BaseFicticia.Lote6)).Posicao);
    }

    [Fact]
    public void quadro_nao_soma_area_nem_mostra_endereco_de_inscricao_ambigua_e_preserva_a_projecao()
    {
        AlterarCadastro("""
            INSERT INTO cadastro_imobiliario(linha_fonte, inscricao_municipal, situacao, logradouro, area_unidade_m2) VALUES
                (8,'01.02.003.0004.001','Ativo','RUA DUPLICADA','400.00'),
                (9,'01.02.003.0003.001','Inativo','RUA ANTIGA','700.00');
            """);
        var b = BaseQgis.Carregar(pasta);
        var quadro = QuadroEdificacoes.Montar(b,
            [(BaseFicticia.Lote4, 45), (Inscricoes.Formatar(BaseFicticia.Lote4), 20), (BaseFicticia.Lote3, 33)], BaseFicticia.Lote3)!;
        var duplicada = Assert.Single(quadro.Linhas, l => !l.Consultada);
        Assert.Contains("Sem registro ativo único", duplicada.Cadastro);
        Assert.DoesNotContain("RUA", duplicada.Cadastro);
        Assert.Equal("—", duplicada.AreaUnidade);
        Assert.Equal("65,00 m²", duplicada.Projecao);
        Assert.Equal("90,00 m²", quadro.TotalAreaUnidades);
        Assert.Equal("98,00 m²", quadro.TotalProjecao);
    }

    [Fact]
    public void cadastro_sem_coluna_de_situacao_admite_inscricao_unica()
    {
        AlterarCadastro("ALTER TABLE cadastro_imobiliario DROP COLUMN situacao");
        Assert.Equal(1, BaseQgis.Carregar(pasta).Cadastro.RegistroUnico(BaseFicticia.Lote4)!.LinhaFonte);
    }

    [Fact]
    public void registro_nulo_nao_desloca_ficha_e_fid_nao_vira_posicao()
    {
        var shp = File.ReadAllBytes(Shape("Lotes.shp"));
        BinaryPrimitives.WriteInt32LittleEndian(shp.AsSpan(108), 0);
        File.WriteAllBytes(Shape("Lotes.shp"), shp);
        var b = BaseQgis.Carregar(pasta);
        Assert.Null(b.PosicaoDaFeicaoLote(0));
        Assert.Null(b.PosicaoDaFeicaoLote(999));
        Assert.Equal(0, b.PosicaoDaFeicaoLote(1));
        var terceiro = Assert.Single(b.Vincular(BaseFicticia.Lote3).Lotes);
        Assert.Equal(0, b.PosicaoDoLote(terceiro));
        Assert.Equal(BaseFicticia.Lote3, FichaVisor.Montar(b, 0)!.Inscricao);
    }

    [Fact]
    public void texto_que_nao_forma_inscricao_nao_confirma_vinculo()
    {
        var dados = File.ReadAllBytes(Shape("Lotes.dbf"));
        var inicio = BinaryPrimitives.ReadUInt16LittleEndian(dados.AsSpan(8)) + 1;
        Encoding.ASCII.GetBytes("NAO INFORMADO ").CopyTo(dados, inicio);
        File.WriteAllBytes(Shape("Lotes.dbf"), dados);
        Assert.Equal(VinculoMapa.SemLote, BaseQgis.Carregar(pasta).VinculoRapido("NAO INFORMADO"));
    }

    [Theory]
    [InlineData("PROJCS[\"SIRGAS_2000_UTM_Zone_23S\"]")]
    [InlineData("PROJCS[\"WGS 84 / Pseudo-Mercator\",GEOGCS[\"WGS 84\"]]")]
    [InlineData("GEOGCS[\"SAD69\"]")]
    [InlineData("PROJCS[\"SIRGAS_2000_UTM_Zone_24S\"]")]
    public void src_divergente_impede_cruzamento_sem_afetar_as_demais_camadas(string prj)
    {
        File.WriteAllText(Shape("Hidro_app.prj"), prj);
        var b = BaseQgis.Carregar(pasta);
        Assert.Null(b[Camada.HidroApp]);
        Assert.NotNull(b[Camada.Lotes]);
        Assert.Contains(b.Avisos, s => s.Contains("Hidrografia") && s.Contains(".prj"));
    }

    [Theory]
    [InlineData(BaseFicticia.Utm24, false)]
    [InlineData("""PROJCRS["WGS 84 / UTM zone 24S",BASEGEOGCRS["WGS 84",DATUM["World Geodetic System 1984",ELLIPSOID["WGS 84",6378137,298.257223563]],PRIMEM["Greenwich",0]],CONVERSION["UTM zone 24S",METHOD["Transverse Mercator"],PARAMETER["Latitude of natural origin",0],PARAMETER["Longitude of natural origin",-39],PARAMETER["Scale factor at natural origin",0.9996],PARAMETER["False easting",500000],PARAMETER["False northing",10000000]],CS[Cartesian,2],AXIS["E",east,LENGTHUNIT["metre",1]],AXIS["N",north,LENGTHUNIT["metre",1]],ID["EPSG",32724]]""", false)]
    [InlineData("""GEOGCS["GCS_WGS_1984",DATUM["D_WGS_1984",SPHEROID["WGS_1984",6378137,298.257223563]],PRIMEM["Greenwich",0],UNIT["Degree",0.0174532925199433]]""", true)]
    [InlineData("""GEOGCRS["SIRGAS 2000",DATUM["SIRGAS 2000",ELLIPSOID["GRS 1980",6378137,298.257222101]],PRIMEM["Greenwich",0],ANGLEUNIT["degree",0.0174532925199433]]""", true)]
    public void src_da_base_e_convertido_uma_unica_vez(string prj, bool graus)
    {
        File.WriteAllText(Shape("Lotes.prj"), prj);
        Assert.Equal(graus, Shapefile.EhGeografico(Shape("Lotes.shp")));
    }

    [Theory]
    [InlineData("contagem")]
    [InlineData("ordem")]
    [InlineData("largura")]
    [InlineData("truncado")]
    [InlineData("parte")]
    [InlineData("coordenada")]
    public void nao_cruza_rotulo_ou_forma_de_registro_danificado(string defeito)
    {
        var shp = File.ReadAllBytes(Shape("Logradouro.shp"));
        var dbf = File.ReadAllBytes(Shape("Logradouro.dbf"));
        switch (defeito)
        {
            case "contagem": BinaryPrimitives.WriteInt32LittleEndian(dbf.AsSpan(4), 2); break;
            case "ordem": BinaryPrimitives.WriteInt32BigEndian(shp.AsSpan(100), 2); break;
            case "largura": dbf[48] = 200; break;
            case "truncado": dbf = dbf[..^2]; break;
            case "parte": BinaryPrimitives.WriteInt32LittleEndian(shp.AsSpan(108 + 44), -1); break;
            case "coordenada": BinaryPrimitives.WriteDoubleLittleEndian(shp.AsSpan(108 + 48), double.NaN); break;
        }
        File.WriteAllBytes(Shape("Logradouro.shp"), shp);
        File.WriteAllBytes(Shape("Logradouro.dbf"), dbf);
        var b = BaseQgis.Carregar(pasta);
        Assert.Null(b[Camada.Logradouros]);
        Assert.NotNull(b[Camada.Lotes]);
        Assert.Contains(b.Avisos, s => s.Contains("Logradouros não abriu"));
    }

    [Fact]
    public void rotulo_da_auc_respeita_o_nome_de_campo_acentuado_em_utf8_e_latin1()
    {
        Assert.Equal("Sede", Assert.Single(Shapefile.Ler(Shape("AUC.shp"))).Atributo("Perímetro"));
        var dbf = File.ReadAllBytes(Shape("AUC.dbf"));
        Encoding.UTF8.GetBytes("Perímetro").CopyTo(dbf, 64);
        File.WriteAllBytes(Shape("AUC.dbf"), dbf);
        Assert.Equal("Sede", Assert.Single(Shapefile.Ler(Shape("AUC.shp"))).Atributo("Perímetro"));
        Assert.Equal(1252, Shapefile.DetectarCodificacao([Encoding.Latin1.GetBytes("CAFÉ")], null).CodePage);
    }
}
