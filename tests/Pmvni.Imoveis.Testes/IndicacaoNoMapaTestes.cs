using Xunit;

namespace Pmvni.Imoveis.Testes;

/// <summary>O seletor do terreno no mapa (2026-11-29): quando a consulta automática não identifica o lote, o analista clica num lote da
/// base ou desenha a região; a escolha vira o lote do projeto do mapa nativo, como no "Atualizar do QGIS".</summary>
public class IndicacaoNoMapaTestes : IDisposable
{
    const double X0 = 300_000, Y0 = 7_750_000;
    readonly string pasta = BaseFicticia.Criar();
    readonly BaseQgis b;

    public IndicacaoNoMapaTestes() => b = BaseQgis.Carregar(pasta);

    public void Dispose()
    {
        try { Directory.Delete(pasta, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    static (double X, double Y)[] Ret(double x0, double y0, double x1, double y1) =>
        [(X0 + x0, Y0 + y0), (X0 + x1, Y0 + y0), (X0 + x1, Y0 + y1), (X0 + x0, Y0 + y1)];

    int Feicao(string inscricao) => b[Camada.Lotes]!.Feicoes.Single(f => f.Atributo("InscImob") == inscricao).Indice;

    const string CpfFicticioFormatado = "000." + "000." + "000-" + "01";

    [Theory]
    [InlineData("fúlano de tal exemplo")]
    [InlineData(CpfFicticioFormatado)]
    [InlineData("00000000001")]
    [InlineData("01.02.003.0004.001")]
    [InlineData("4321")]
    [InlineData("Rua das Acácias, 120")]
    public void busca_do_seletor_encontra_o_lote_por_dados_cadastrais(string valor)
    {
        var achado = Assert.Single(b.BuscarLotesNoCadastro(valor));
        Assert.Equal(Feicao(BaseFicticia.Lote4), achado.Posicao);
        Assert.DoesNotContain(CpfFicticioFormatado, achado.Rotulo);
    }

    [Fact]
    public void busca_do_seletor_destaca_o_lote_correto_depois_de_registro_excluido()
    {
        var caminho = Path.Combine(pasta, "shapes", "Lotes.dbf");
        var dbf = File.ReadAllBytes(caminho);
        var primeiroRegistro = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(dbf.AsSpan(8));
        dbf[primeiroRegistro] = (byte)'*';
        File.WriteAllBytes(caminho, dbf);
        var comExclusao = BaseQgis.Carregar(pasta);

        var resultado = Assert.Single(comExclusao.BuscarLotesNoCadastro("Beltrana de Souza"));
        Assert.Equal(0, resultado.Posicao);
        var lote = Assert.IsType<Feicao>(IndicacaoNoMapa.Lote(comExclusao, resultado.Posicao));
        Assert.Equal(1, lote.Indice);
        Assert.Equal(BaseFicticia.Lote3, lote.Atributo("InscImob"));
    }

    static readonly OpcoesMapa Opcoes = MapaParaAnalise.OpcoesPadrao with { Cotas = false };

    [Fact]
    public void lote_clicado_gera_o_mesmo_mapa_que_a_consulta_pela_inscricao()
    {
        var i = IndicacaoTerreno.DoLote(Feicao(BaseFicticia.Lote4));
        Assert.Null(IndicacaoNoMapa.Recusa(b, i));
        var pelaIndicacao = IndicacaoNoMapa.Gerar(b, i, Opcoes, null);
        var pelaInscricao = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, Opcoes);
        Assert.Equal(BaseFicticia.Lote4, pelaIndicacao.Inscricao);
        Assert.Equal(pelaInscricao.Svg, pelaIndicacao.Svg);
        Assert.Equal(pelaInscricao.Dados, pelaIndicacao.Dados);
        Assert.Equal("lote 01.02.003.0004.001", IndicacaoNoMapa.Rotulo(b, i));
    }

    [Fact]
    public void lote_inexistente_ou_sem_poligono_e_recusado()
    {
        Assert.NotNull(IndicacaoNoMapa.Recusa(b, IndicacaoTerreno.DoLote(999)));
        Assert.NotNull(IndicacaoNoMapa.Recusa(b, IndicacaoTerreno.DoLote(-1)));
        Assert.Throws<InvalidDataException>(() => IndicacaoNoMapa.Gerar(b, IndicacaoTerreno.DoLote(999), Opcoes, null));
    }

    [Fact]
    public void regiao_desenhada_vira_o_lote_do_projeto_com_a_area_calculada()
    {
        // metade do lote 4 (15 × 40 m = 600 m²), com a inscrição do relatório
        var i = IndicacaoTerreno.DaRegiao(Ret(100, 100, 115, 140));
        Assert.Null(IndicacaoNoMapa.Recusa(b, i));
        var m = IndicacaoNoMapa.Gerar(b, i, Opcoes, "01.02.003.0004.001");
        Assert.Equal(BaseFicticia.Lote4, m.Inscricao);
        Assert.Null(m.AreaBase);   // a região não tem área da base: vale a calculada do desenho
        Assert.Equal(600, m.AreaGeometria, 2);
        Assert.Contains(m.Dados, d => d.Rotulo == "Zona (2025)" && d.Valor == "ZCN2");
        Assert.Equal("região de 600,00 m²", IndicacaoNoMapa.Rotulo(b, i));
        // a região cobre mais da metade do lote 4 e de nenhum outro
        var lotes = IndicacaoNoMapa.LotesNaRegiao(b, IndicacaoNoMapa.Poligono(i.Vertices, out _)!);
        Assert.Equal([BaseFicticia.Lote4], lotes.Select(f => f.Atributo("InscImob")));
    }

    [Fact]
    public void regiao_sem_inscricao_no_relatorio_fica_sem_inscricao()
    {
        var m = IndicacaoNoMapa.Gerar(b, IndicacaoTerreno.DaRegiao(Ret(100, 100, 130, 140)), Opcoes, null);
        Assert.Equal("", m.Inscricao);
        Assert.Equal(1200, m.AreaGeometria, 2);
    }

    [Fact]
    public void relatorio_do_terreno_sem_lote_mostra_o_mapa_e_a_area_desenhada()
    {
        var terreno = IndicacaoTerreno.DaRegiao(Ret(500, 500, 530, 540));
        Assert.Empty(IndicacaoNoMapa.LotesNaRegiao(b, IndicacaoNoMapa.Poligono(terreno.Vertices, out _)!));
        var html = RelatorioHtml.GerarTerreno(b, terreno, []);
        Assert.Contains("1.200,00 m²", System.Net.WebUtility.HtmlDecode(html));
        Assert.Contains("140,00 m", html);
        Assert.Contains("data:image/svg+xml;base64,", html);
    }

    [Fact]
    public void demarcacao_em_base_parcial_gera_medidas_e_mapa_sem_exigir_cadastro_ou_camada_de_lotes()
    {
        var parcialRaiz = Directory.CreateDirectory(Path.Combine(pasta, "qgis-parcial")).FullName;
        File.WriteAllText(Path.Combine(parcialRaiz, "Mapa PDM.qgz"), "");
        Assert.True(FontesQgis.TemFonteQgis(parcialRaiz));
        var parcial = BaseQgis.Carregar(parcialRaiz);
        var terreno = IndicacaoTerreno.DaRegiao(Ret(100, 100, 130, 140));
        Assert.Null(IndicacaoNoMapa.Recusa(parcial, terreno));
        var html = System.Net.WebUtility.HtmlDecode(RelatorioHtml.GerarTerreno(parcial, terreno, []));
        Assert.Contains("1.200,00 m²", html);
        Assert.Contains("140,00 m", html);
        Assert.Contains("Ponto interior", html);
        Assert.Contains("data:image/svg+xml;base64,", html);
        Assert.DoesNotContain("REFERÊNCIAS TERRITORIAIS", html);
        using var json = System.Text.Json.JsonDocument.Parse(DadosVisor.Gerar(parcial));
        Assert.Equal(4, json.RootElement.GetProperty("extensao").GetArrayLength());
    }

    [Fact]
    public void demarcacao_com_camadas_apresenta_zona_e_quadra_da_base()
    {
        var html = System.Net.WebUtility.HtmlDecode(RelatorioHtml.GerarTerreno(b, IndicacaoTerreno.DaRegiao(Ret(105, 105, 120, 120)), []));
        Assert.Contains("REFERÊNCIAS TERRITORIAIS", html);
        Assert.Contains("ZCN2", html);
        Assert.Contains("Q7", html);
        Assert.Contains("225,00 m²", html);
        Assert.Contains("60,00 m", html);
    }

    [Fact]
    public void poligono_confere_pontos_area_e_forma()
    {
        Assert.Null(IndicacaoNoMapa.Poligono([(X0, Y0), (X0 + 10, Y0)], out var poucos));
        Assert.Contains("três pontos", poucos);
        Assert.Null(IndicacaoNoMapa.Poligono(Ret(0, 0, 2, 2), out var pequena));
        Assert.Contains("pequena", pequena);
        Assert.Null(IndicacaoNoMapa.Poligono(Ret(0, 0, 1000, 1000), out var grande));
        Assert.Contains("grande", grande);
        Assert.Null(IndicacaoNoMapa.Poligono([(10, 10), (20, 10), (20, 20)], out var foraUtm));
        Assert.Contains("UTM", foraUtm);
        Assert.Null(IndicacaoNoMapa.Poligono([(X0, Y0), (double.NaN, Y0), (X0, Y0 + 5)], out _));
        // o primeiro ponto repetido no fim e pontos repetidos seguidos não contam
        var fechado = Ret(0, 0, 20, 20).Append((X0, Y0)).Prepend((X0, Y0)).ToArray();
        Assert.Equal(400, IndicacaoNoMapa.Poligono(fechado, out var nada)!.Area, 3);
        Assert.Null(nada);
        // em laço (gravata): consertado, fica o maior pedaço
        var laco = IndicacaoNoMapa.Poligono([(X0, Y0), (X0 + 40, Y0 + 40), (X0 + 40, Y0), (X0, Y0 + 40)], out var motivoLaco);
        Assert.NotNull(laco);
        Assert.Null(motivoLaco);
        Assert.True(laco!.IsValid);
        Assert.Equal(400, laco.Area, 1);
    }
}
