using System.Net;
using System.Text.Json;
using NetTopologySuite.Geometries;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public sealed class CondicionantesVisorTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    public void Dispose() => Directory.Delete(pasta, true);
    const double X = 300000, Y = 7750000;
    static (double, double)[] Linha(double distancia) => [(X + 75, Y + 140 + distancia), (X + 180, Y + 140 + distancia)];
    static (double, double)[] Caixa(double inicio, double fim) =>
        [(X + inicio, Y + 70), (X + inicio, Y + 200), (X + fim, Y + 200), (X + fim, Y + 70), (X + inicio, Y + 70)];
    string Shape(string nome) => Path.Combine(pasta, "shapes", nome + ".shp");
    void Hidro(params (double Distancia, string Faixa, string Tipo)[] rios) =>
        BaseFicticia.Gravar(Shape("Hidro_app"), 3, ["TIPO", "APP"],
            rios.Select(r => (Linha(r.Distancia), new[] { r.Tipo, r.Faixa })).ToArray());

    [Fact]
    public void blocos_isolados_sem_lote_nao_perdem_o_rotulo_quando_repetem_inscricao()
    {
        BaseFicticia.Gravar(Shape("Edificacao"), 5, ["InscImob"], (Caixa(400, 420), [BaseFicticia.Lote4]),
            (Caixa(500, 520), [BaseFicticia.Lote4]));
        using var doc = JsonDocument.Parse(DadosVisor.Gerar(BaseQgis.Carregar(pasta)));
        var blocos = doc.RootElement.GetProperty("camadas").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == "edificacoes").GetProperty("f");
        Assert.Equal(2, blocos.GetArrayLength());
        Assert.All(blocos.EnumerateArray(), f => Assert.True(f.TryGetProperty("i", out _)));
    }

    [Fact]
    public void numero_de_lote_na_divisa_nao_e_atribuido_a_dois_terrenos()
    {
        BaseFicticia.Gravar(Path.Combine(pasta, "SHAPE_LOTEAMENTOS", "NUMERO DO LOTE.shp"), 1, ["LOTE"],
            ([(X + 100, Y + 115)], ["9"]), ([(X + 104, Y + 120)], ["4"]));
        var b = BaseQgis.Carregar(pasta);
        Assert.Equal("4", b.Analisar(b.Cadastro.RegistroUnico(BaseFicticia.Lote4)!).NumeroLoteDesenho);
        Assert.Equal("4", MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4).Lote);
        Assert.Empty(MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote3).Lote);
    }

    [Fact]
    public void numero_sobre_a_borda_externa_nao_confirma_lote_sem_vizinho()
    {
        BaseFicticia.Gravar(Path.Combine(pasta, "SHAPE_LOTEAMENTOS", "NUMERO DO LOTE.shp"), 1, ["LOTE"],
            ([(X + 115, Y + 100)], ["9"]));
        var b = BaseQgis.Carregar(pasta);
        Assert.Null(b.Analisar(b.Cadastro.RegistroUnico(BaseFicticia.Lote4)!).NumeroLoteDesenho);
        Assert.Empty(MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4).Lote);
        using var doc = JsonDocument.Parse(DadosVisor.Gerar(b));
        var numeros = doc.RootElement.GetProperty("camadas").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == "numeros").GetProperty("f");
        Assert.Equal(JsonValueKind.Null, numeros[0].GetProperty("loteConfirmado").ValueKind);
        Assert.False(numeros[0].TryGetProperty("inscricao", out _));
    }

    [Fact]
    public void contato_so_no_canto_nao_cria_confrontante()
    {
        var b = BaseQgis.Carregar(pasta);
        // O lote 3 divide o lado leste com o 4, mas só toca o 12 no vértice nordeste.
        var a = b.Analisar(b.Cadastro.RegistroUnico(BaseFicticia.Lote3)!);
        Assert.Equal(BaseFicticia.Lote4, Assert.Single(a.Confrontantes).Inscricao);
        Assert.Equal(BaseFicticia.Lote4, Assert.Single(MapaLocalizacao.DaAnalise(b, a)!.Confrontantes).Inscricao);
    }

    [Fact]
    public void mantem_divisa_imprecisa_com_um_contato_exato_e_outros_vertices_proximos()
    {
        BaseFicticia.Gravar(Shape("Lotes"), 5, ["InscImob"],
            (Caixa(100, 130), [BaseFicticia.Lote4]),
            ([(X + 70, Y + 70), (X + 70, Y + 200), (X + 99.7, Y + 200),
              (X + 99.8, Y + 150), (X + 100, Y + 70), (X + 70, Y + 70)], [BaseFicticia.Lote3]));
        var b = BaseQgis.Carregar(pasta);
        var a = b.Analisar(b.Cadastro.RegistroUnico(BaseFicticia.Lote4)!);
        Assert.Equal(BaseFicticia.Lote3, Assert.Single(a.Confrontantes).Inscricao);
        Assert.Equal(BaseFicticia.Lote3, Assert.Single(MapaLocalizacao.DaAnalise(b, a)!.Confrontantes).Inscricao);
    }

    [Fact]
    public void rio_e_canalizacao_simultaneos_exigem_ambas_as_conferencias()
    {
        Hidro((2, "5", "Canalizado"), (4, "30", "Rio"));
        BaseFicticia.Gravar(Shape("Logradouro"), 3, ["id","NomeLogra"], (Linha(12), ["1","Rua A"]));
        var b = BaseQgis.Carregar(pasta);
        var mapa = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4);
        var nota = mapa.Dados.Single(d => d.Rotulo == "APP / rio").Nota;
        Assert.Contains("canalização", nota);
        Assert.Contains("calha", nota);
        Assert.Contains("Canal → terreno", mapa.Svg);
        Assert.Contains(mapa.Dados, d => d.Rotulo == "BR-262" && d.Valor.Contains("Eixo não identificado"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-30")]
    [InlineData("3,50")]
    [InlineData("501")]
    [InlineData("15000")]
    [InlineData("9999999999999999999999999")]
    [InlineData("a conferir 30")]
    public void largura_invalida_nao_vira_faixa(string valor) => Assert.Empty(MapaLocalizacao.FaixaApp(valor));

    [Fact]
    public void le_medidas_sem_concatenar_digitos()
    {
        Assert.Equal([100], MapaLocalizacao.FaixaApp("100"));
        Assert.Equal([500], MapaLocalizacao.FaixaApp("500 m"));
        Assert.Equal([30], MapaLocalizacao.FaixaApp("30.00"));
        Assert.Equal([15, 30], MapaLocalizacao.FaixaApp("30 m / 15 m"));
        Assert.Equal([15, 30], MapaLocalizacao.FaixaApp("3015"));
        Assert.Equal([15, 30], MapaLocalizacao.FaixaApp("1530.00"));
        Assert.False(MapaLocalizacao.EhBr262("Rua Brasil, 262"));
        Assert.False(MapaLocalizacao.EhBr262("BR-2620"));
        Assert.True(MapaLocalizacao.EhBr262("Rodovia BR‑262, km 99"));
    }

    [Theory]
    [InlineData(29.99, "30", true, false)]
    [InlineData(30.00, "30", false, true)]
    [InlineData(30.01, "30", false, false)]
    [InlineData(14.99, "3015", true, false)]
    [InlineData(15, "1530", false, true)]
    [InlineData(18, "3015", false, true)]
    [InlineData(3, "", false, true)]
    [InlineData(125, "200", true, false)]
    [InlineData(300, "500", true, false)]
    [InlineData(251, "30", false, false)]
    public void usa_distancia_real_e_preserva_incerteza_entre_margens(double d, string largura, bool atinge, bool revisar)
    {
        Hidro((d, largura, "Rio"));
        var b = BaseQgis.Carregar(pasta);
        var mapa = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4, new OpcoesMapa { Aproximacao = 3 });
        Assert.Equal(atinge, mapa.AppAtingeLote);
        Assert.Equal(revisar, mapa.AppAConferir);
        if (d == 251) Assert.Empty(mapa.CursosDagua);
        if (atinge) Assert.Contains(mapa.Legenda, item => item.Tipo == "app");
        var linha = FichaVisor.Montar(b, 0)!.Linhas.Single(l => l.Rotulo == "APP");
        Assert.Equal(atinge ? "erro" : revisar ? "alerta" : null, linha.Tom);
        Assert.DoesNotContain("Fora", linha.Valor);
    }

    [Fact]
    public void quarto_curso_com_faixa_maior_define_alerta_e_cota()
    {
        Hidro((6, "5", "Rio"), (7, "5", "Rio"), (8, "5", "Rio"), (17, "30", "Rio"));
        var b = BaseQgis.Carregar(pasta);
        var mapa = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4);
        Assert.Equal(4, mapa.CursosDagua.Count);
        Assert.Equal(3, mapa.CursosDagua[0].Feicao);
        Assert.True(mapa.AppAtingeLote);
        Assert.Contains("17,0 m", mapa.Dados.Single(d => d.Rotulo == "APP / rio").Valor);
        Assert.Contains("17,0 m", FichaVisor.Montar(b, 0)!.Linhas.Single(d => d.Rotulo == "APP").Valor);
        Assert.Contains("Rio → terreno 17,0 m", mapa.Svg);
    }

    [Fact]
    public void canalizacao_e_dominio_estadual_chegam_a_demarcacao()
    {
        Hidro((3, "5", "Canalizado"));
        BaseFicticia.IncluirFaixaDer(pasta);
        var b = BaseQgis.Carregar(pasta);
        var mapa = MapaLocalizacao.PorInscricao(b, BaseFicticia.Lote4);
        Assert.False(mapa.AppAtingeLote);
        Assert.Contains(mapa.Legenda, i => i.Texto.Contains("DER"));
        var terreno = IndicacaoTerreno.DaRegiao([(X + 100,Y + 100),(X + 130,Y + 100),(X + 130,Y + 140),(X + 100,Y + 140)]);
        var html = WebUtility.HtmlDecode(RelatorioHtml.GerarTerreno(b, terreno, []));
        Assert.Contains("Canalizado", html);
        Assert.Contains("Faixa do DER", html);
        Assert.Contains("DNIT", html);
        Assert.Contains("Triagem cartográfica", html);
        Assert.DoesNotContain("APP ATINGE", html);
    }

    [Fact]
    public void cobertura_parcial_e_sobreposicao_da_mesma_zona_nao_viram_zona_unica_integral()
    {
        BaseFicticia.Gravar(Path.Combine(pasta, "2025_10", "Zoneamento_2025_10.shp"), 5, ["ZONA"],
            (Caixa(100, 110), ["ZRE"]), (Caixa(100, 110), ["ZRE"]));
        BaseFicticia.Gravar(Shape("AUC"), 5, ["Perimetro"], (Caixa(128, 140), ["Sede"]));
        BaseFicticia.Gravar(Shape("Per_urb_2022"), 5, ["NOME"], (Caixa(100, 125), ["Sede"]));
        var b = BaseQgis.Carregar(pasta);
        var a = b.Analisar(b.Cadastro.RegistroUnico(BaseFicticia.Lote4)!);
        Assert.Equal(400, Assert.Single(a.Zonas).Area);
        var mapa = MapaLocalizacao.DaAnalise(b, a)!;
        Assert.Empty(mapa.Zona);
        Assert.Contains("parcial", mapa.PerimetroUrbano);
        Assert.Contains("parcial", mapa.Auc);
        var linhas = FichaVisor.Montar(b, 0)!.Linhas.ToDictionary(l => l.Rotulo);
        foreach (var chave in new[] { "Zona", "AUC", "Perímetro urbano" }) Assert.Equal("alerta", linhas[chave].Tom);
        Assert.Contains("33,33%", linhas["Zona"].Valor);
        Assert.Contains("Cobertura cartográfica parcial", WebUtility.HtmlDecode(RelatorioHtml.Gerar(b, a, null, DateTimeOffset.Now)));
    }

    [Fact]
    public void nao_une_inscricao_da_edificacao_ao_lote_errado()
    {
        BaseFicticia.Gravar(Shape("Edificacao"), 5, ["InscImob"],
            ([(X+105,Y+110),(X+105,Y+130),(X+120,Y+130),(X+120,Y+110),(X+105,Y+110)], [BaseFicticia.Lote3]));
        var b = BaseQgis.Carregar(pasta);
        var ficha = FichaVisor.MontarEdificacao(b, 0)!;
        Assert.True(ficha.ConflitoCadastral);
        Assert.False(ficha.PodeGerarRelatorio);
        Assert.Contains(ficha.Linhas, l => l.Tom == "erro" && l.Valor.Contains("outro lote"));
    }

    [Fact]
    public void numero_na_divisa_nao_confirma_lote_e_marca_de_area_verde_e_informativa()
    {
        BaseFicticia.Gravar(Path.Combine(pasta, "SHAPE_LOTEAMENTOS", "NUMERO DO LOTE.shp"), 1, ["LOTE"],
            ([(X + 100,Y + 120)], ["9"]), ([(X + 104,Y + 120)], ["ÁREA VERDE"]));
        var b = BaseQgis.Carregar(pasta);
        using var doc = JsonDocument.Parse(DadosVisor.Gerar(b));
        var numeros = doc.RootElement.GetProperty("camadas").EnumerateArray().Single(c => c.GetProperty("id").GetString() == "numeros").GetProperty("f");
        Assert.Equal(JsonValueKind.Null, numeros[0].GetProperty("loteConfirmado").ValueKind);
        Assert.False(numeros[0].TryGetProperty("inscricao", out _));
        Assert.Equal(0, numeros[1].GetProperty("loteConfirmado").GetInt32());
        Assert.Contains(FichaVisor.Montar(b, 0)!.Linhas, l => l.Rotulo == "Área verde / APP");
    }

    [Fact]
    public void linha_no_furo_do_lote_nao_e_cruzamento()
    {
        var f = new GeometryFactory();
        LinearRing Anel(double a, double b) => f.CreateLinearRing([new(a,a),new(a,b),new(b,b),new(b,a),new(a,a)]);
        var lote = f.CreatePolygon(Anel(0, 20), [Anel(2, 18)]);
        var linha = f.CreateLineString([new(8,8), new(12,12)]);
        Assert.Equal(6, CondicionantesTerritoriais.Distancia(linha, lote).Dist);
        Assert.Equal(0, CondicionantesTerritoriais.Distancia(f.CreateLineString([new(-2,4), new(25,4)]), lote).Dist);
    }
}
