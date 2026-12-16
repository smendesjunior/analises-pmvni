using System.Text.Json;
using System.Text.Json.Nodes;
using NetTopologySuite.Geometries;
using Pmvni.App;
using Pmvni.Composicao;
using Pmvni.Imoveis;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>O seletor do terreno no mapa (2026-11-29): só aparece quando a consulta automática não identificou o lote; a escolha (lote da
/// base ou região desenhada) vai gravada com o mapa refeito, sai no dados.json em <c>localizacao.terreno_indicado</c>, põe a linha da
/// indicação manual na ficha e entra no histórico como as demais alterações.</summary>
public class TerrenoNoMapaTestes
{
    private static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();
    const string Imagem = "assets/bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb.png";
    static readonly DateTimeOffset Data = new(2026, 11, 29, 10, 30, 0, TimeSpan.FromHours(-3));

    private static SessaoRevisao Sessao()
    {
        var c = Importador.Importar(File.ReadAllBytes(Ambiente.Corpus("longo.json")), Ambiente.Corpus("longo.json"), Modelo, Ambiente.Contexto());
        return new SessaoRevisao(c.Projeto, c.Historico, Ambiente.Contexto());
    }

    static MapaGerado Gerado(string inscricao = "01050280146001") => new()
    {
        Svg = "<svg/>", Modo = "VERIFIED_LOT", Extensao = new Envelope(0, 1, 0, 1), Ruas = [], Ficha = [],
        Legenda = [new ItemLegenda("lote", "Lote do projeto")],
        Dados =
        [
            new DadoLocalizacao("Identificação", "Inscrição", inscricao),
            new DadoLocalizacao("Identificação", "Lote / quadra", "18-A / 07"),
            new DadoLocalizacao("Zona e condicionantes", "Zona (2025)", "ZCN2"),
        ],
        Camadas = ["Lotes"],
    };

    static readonly (double X, double Y)[] Quadrado = [(300_100, 7_750_100), (300_120, 7_750_100), (300_120, 7_750_117.05), (300_100, 7_750_117.05)];

    [Fact]
    public void lote_gravado_resiste_a_posicao_deslocada_mas_recusa_alteracao_de_geometria_ou_inscricao()
    {
        if (Environment.GetEnvironmentVariable("PMVNI_QGIS_TESTE") is not { Length: > 0 } pasta) return;
        var b = BaseQgis.Carregar(pasta);
        var (lote, posicao) = b[Camada.Lotes]!.Feicoes.Select((f, i) => (f, i)).First(x =>
            x.f.Indice != x.i && x.f.Atributo("InscImob") is { Length: > 0 } chave &&
            b.Vincular(chave) is (VinculoMapa.Confirmado, [var unico]) && ReferenceEquals(unico, x.f));
        var inscricao = lote.Atributo("InscImob")!;
        var gravada = TerrenoNoMapa.Gravar(IndicacaoTerreno.DoLote(posicao), inscricao, lote.Geometria!.Area, [], Data);
        Assert.Equal(posicao, TerrenoNoMapa.PosicaoGravada(b, gravada));
        gravada["feicao"] = posicao + 1;
        Assert.Null(TerrenoNoMapa.PosicaoGravada(b, gravada));
        gravada["feicao_shp"] = lote.Indice;
        gravada["geometria_sha256"] = TerrenoNoMapa.Assinatura(lote);
        Assert.Equal(posicao, TerrenoNoMapa.PosicaoGravada(b, gravada));
        var mapa = TerrenoNoMapa.GerarIndicacao(b, gravada, new OpcoesMapa { ComDonos = false }, null);
        Assert.Equal(inscricao, mapa.Inscricao);
        gravada["inscricao"] = "outra";
        Assert.Null(TerrenoNoMapa.PosicaoGravada(b, gravada));
        gravada["inscricao"] = inscricao;
        gravada["geometria_sha256"] = "alterada";
        Assert.Throws<InvalidDataException>(() => TerrenoNoMapa.GerarIndicacao(b, gravada, new OpcoesMapa(), null));
    }

    [Fact]
    public void so_oferece_o_seletor_quando_o_lote_nao_foi_identificado()
    {
        var p = Sessao().Projeto;
        // o corpus não registra a feição: a consulta não identificou o lote
        Assert.True(TerrenoNoMapa.PrecisaIndicar(p));
        p.Documento["_conferencia_chatgpt"] = new JsonObject { ["consulta_qgis"] = new JsonObject { ["feicao"] = 3880, ["resultado"] = "CONFIRMADO" } };
        p.Documento["localizacao"]!["situacao"] = "CONFIRMADO";
        Assert.False(TerrenoNoMapa.PrecisaIndicar(p));   // lote identificado: nada muda
        p.Documento["_conferencia_chatgpt"]!["consulta_qgis"]!["resultado"] = "CANDIDATO";
        Assert.True(TerrenoNoMapa.PrecisaIndicar(p));
        p.Documento["_conferencia_chatgpt"]!["consulta_qgis"]!["resultado"] = "CONFIRMADO";
        p.Documento["localizacao"]!["situacao"] = "A_CONFIRMAR";
        Assert.True(TerrenoNoMapa.PrecisaIndicar(p));
        Assert.Equal(3880, TerrenoNoMapa.FeicaoInicial(p));
        p.Documento["localizacao"]!["origem_grafica"] = "relatorio_pdf";
        Assert.True(TerrenoNoMapa.PrecisaIndicar(p));
        Assert.Null(TerrenoNoMapa.SemSeletor(p, @"C:\base"));
    }

    [Fact]
    public void o_seletor_nao_precisa_de_feicao_nem_inscricao()
    {
        var p = Sessao().Projeto;
        Assert.Contains("Ajustes", TerrenoNoMapa.SemSeletor(p, null));
        Assert.Null(TerrenoNoMapa.SemSeletor(p, @"C:\base"));
        Assert.Contains("Marcar o terreno", MapaDaJanela.SemQgis(p, @"C:\base"));
    }

    [Fact]
    public void indicacao_gravada_volta_igual()
    {
        var lote = TerrenoNoMapa.Gravar(IndicacaoTerreno.DoLote(3880), "01050280146001", 398, [], Data);
        Assert.Equal(MapaDoRelatorio.OrigemIndicacao, lote["origem"]!.GetValue<string>());
        Assert.Equal("LOTE", lote["modo"]!.GetValue<string>());
        Assert.Equal("2026-11-29T10:30:00-03:00", lote["data"]!.GetValue<string>());
        Assert.Equal(MapaLocalizacao.Crs, lote["crs"]!.GetValue<string>());
        Assert.Equal(IndicacaoTerreno.DoLote(3880).Feicao, TerrenoNoMapa.Ler(lote)!.Feicao);
        Assert.Equal("lote 01.05.028.0146.001", TerrenoNoMapa.Rotulo(lote));

        var regiao = TerrenoNoMapa.Gravar(IndicacaoTerreno.DaRegiao(Quadrado), null, 341, [3880], Data);
        Assert.Equal("REGIAO", regiao["modo"]!.GetValue<string>());
        Assert.Equal(4, regiao["poligono_utm"]!.AsArray().Count);
        Assert.Equal(3880, regiao["lotes_cobertos"]![0]!.GetValue<int>());
        Assert.Null(regiao["inscricao"]);
        var lida = TerrenoNoMapa.Ler(regiao)!;
        Assert.Equal(ModoIndicacao.Regiao, lida.Modo);
        Assert.Equal(Quadrado, lida.Vertices);
        Assert.Equal("região de 341,00 m²", TerrenoNoMapa.Rotulo(regiao));
        Assert.Equal("terreno marcado no mapa: região de 341,00 m²", TerrenoNoMapa.RotuloDaVersao(regiao));

        Assert.Null(TerrenoNoMapa.Ler(null));
        Assert.Null(TerrenoNoMapa.Ler(new JsonObject { ["origem"] = "OUTRA", ["modo"] = "LOTE", ["feicao"] = 1 }));
        Assert.Null(TerrenoNoMapa.Ler(new JsonObject { ["origem"] = MapaDoRelatorio.OrigemIndicacao, ["modo"] = "REGIAO", ["poligono_utm"] = new JsonArray() }));
    }

    [Fact]
    public void vertices_da_pagina_viram_pontos_utm()
    {
        using var ok = JsonDocument.Parse("[[300100.5,7750100],[300120,7750100],[300120,7750117]]");
        Assert.Equal([(300100.5, 7750100), (300120, 7750100), (300120, 7750117)], TerrenoNoMapa.VerticesDaPagina(ok.RootElement));
        using var ruim = JsonDocument.Parse("[[1,2,3]]");
        Assert.Null(TerrenoNoMapa.VerticesDaPagina(ruim.RootElement));
        using var texto = JsonDocument.Parse("\"x\"");
        Assert.Null(TerrenoNoMapa.VerticesDaPagina(texto.RootElement));
    }

    [Fact]
    public void mapa_da_indicacao_vai_para_o_dados_json_a_ficha_e_o_historico()
    {
        var s = Sessao();
        var ind = TerrenoNoMapa.Gravar(IndicacaoTerreno.DaRegiao(Quadrado), null, 341, [3880], Data);
        var valor = MapaDaJanela.Valor(s.Projeto, Gerado(inscricao: ""), Imagem, MapaDaJanela.Opcoes(null), ind);
        var dados = valor["dados"]!.AsArray();
        Assert.Equal(TerrenoNoMapa.RotuloDaFicha, dados[0]!["rotulo"]!.GetValue<string>());
        Assert.Equal("INDICAÇÃO MANUAL", dados[0]!["chip"]!.GetValue<string>());
        Assert.Equal("a", dados[0]!["alerta"]!.GetValue<string>());
        Assert.StartsWith("Região desenhada pelo analista", dados[0]!["valor"]!.GetValue<string>());
        Assert.Equal("Não identificada na base (região indicada no mapa)", dados.Single(d => d!["rotulo"]!.GetValue<string>() == "Inscrição")!["valor"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(ind, valor["indicacao"]));

        // aplicado como a versão do mapa (um Lote, um Desfazer): entra no histórico e no dados.json efetivo
        var versoes = new VersoesDoMapa();
        versoes.Adicionar(TerrenoNoMapa.RotuloDaVersao(ind), valor, [1]);
        var antes = s.HistoricoCompleto.Count;
        Assert.NotNull(s.Aplicar(versoes.Lote(versoes.Escolhida.Rotulo)!));
        Assert.True(s.HistoricoCompleto.Count > antes);
        var registro = Assert.Single(s.HistoricoCompleto.Skip(antes), r => r.Tipo == nameof(Lote));
        Assert.Contains("terreno marcado no mapa", registro.Depois!.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.True(JsonNode.DeepEquals(ind, MapaDoRelatorio.Indicacao(s.Projeto)));
        var efetivo = JsonNode.Parse(DadosEfetivos.Gerar(s.Projeto).Json)!;
        Assert.True(JsonNode.DeepEquals(ind, efetivo["localizacao"]![MapaDoRelatorio.ChaveIndicacao]));
        Assert.Null(efetivo["localizacao"]!["sem_mapa"]);
        // com o terreno indicado, "Atualizar do QGIS" deixa de pedir a feição ou a inscrição
        Assert.Null(MapaDaJanela.SemQgis(s.Projeto, @"C:\base"));
        Assert.True(TerrenoNoMapa.PrecisaIndicar(s.Projeto));   // continua podendo mudar a indicação

        // um mapa refeito sem indicação tira a linha e a chave
        var semIndicacao = MapaDaJanela.Valor(s.Projeto, Gerado(), Imagem, MapaDaJanela.Opcoes(null));
        Assert.DoesNotContain(semIndicacao["dados"]!.AsArray(), d => d!["rotulo"]!.GetValue<string>() == TerrenoNoMapa.RotuloDaFicha);
        s.Aplicar(new TrocarMapa(MapaDoRelatorio.Linha, semIndicacao));
        Assert.Null(JsonNode.Parse(DadosEfetivos.Gerar(s.Projeto).Json)!["localizacao"]![MapaDoRelatorio.ChaveIndicacao]);
    }

    [Fact]
    public void indicacao_invalida_e_recusada_pelo_motor()
    {
        var s = Sessao();
        var valor = MapaDaJanela.Valor(s.Projeto, Gerado(), Imagem, MapaDaJanela.Opcoes(null));
        valor["indicacao"] = new JsonObject { ["origem"] = MapaDoRelatorio.OrigemIndicacao, ["modo"] = "OUTRO" };
        Assert.Throws<ComandoRecusadoException>(() => s.Aplicar(new TrocarMapa(MapaDoRelatorio.Linha, valor)));
    }
}
