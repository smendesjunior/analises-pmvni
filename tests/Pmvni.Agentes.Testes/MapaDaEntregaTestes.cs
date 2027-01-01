using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Imoveis;
using Pmvni.Imoveis.Testes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Agentes.Testes;

public sealed class MapaDaEntregaTestes
{
    static ConteudoPacote PacoteExemplo()
    {
        var exemplo = Ambiente.Corpus("curto.json");
        return Importador.Importar(File.ReadAllBytes(exemplo), exemplo, ModeloOficial.Carregar(), ContextoUsuario.Atual());
    }

    [Fact]
    public void importar_mapa_nativo_mantem_enderecos_de_origens_distintas_e_divergencias()
    {
        var loc = JsonNode.Parse("""
            {"dados":[{"grupo":"Peças","rotulo":"Endereço","valor":"Rua A"},
                      {"grupo":"Identificação","rotulo":"Endereço","valor":"Rua B"}]}
            """)!.AsObject();
        var mapa = new MapaGerado
        {
            Svg = "<svg/>", Modo = "VERIFIED_LOT", Extensao = new(0, 1, 0, 1), Ruas = [], Ficha = [], Legenda = [],
            Dados = [new DadoLocalizacao("Identificação", "Endereço", "Rua A")]
        };
        OrquestradorAnalise.AplicarMapaNativo(loc, mapa, "assets/x.png");
        OrquestradorAnalise.AplicarMapaNativo(loc, mapa, "assets/y.png");
        Assert.Equal(["Identificação/Rua A", "Peças/Rua A", "Identificação/Rua B"],
            loc["dados"]!.AsArray().Select(d => d!["grupo"] + "/" + d["valor"]));
    }

    [Fact]
    public void Mapa_nativo_usa_lote_confirmado_e_preserva_medida_informada_na_peca()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var tmp = Ambiente.PastaDeTeste("mapa-confirmado");
        var pastaQgis = BaseFicticia.Criar();
        try
        {
            var b = BaseQgis.Carregar(pastaQgis);
            var lote = Assert.Single(b[Camada.Lotes]!.Feicoes, l => l.Atributo("InscImob") == BaseFicticia.Lote4);
            var consulta = new { situacao = "CONSULTADA", resultado = "CONFIRMADO", identidade_base = b.Identidade, feicao = lote.Indice, inscricao = BaseFicticia.Lote4,
                relatorio = new { arquivo = "territorial.pdf", paginas = new[] { 2 } } };
            File.WriteAllText(Path.Combine(tmp, "conferencia.json"), JsonSerializer.Serialize(new { consulta_qgis = consulta }));
            var pacote = PacoteExemplo();
            var doc = pacote.Projeto.Documento;
            doc["_conferencia_chatgpt"] = JsonSerializer.SerializeToNode(new { consulta_qgis = consulta });
            doc["localizacao"] = JsonNode.Parse("""
                {"situacao":"CONFIRMADO","origem_grafica":"relatorio_pdf","imagem":"recorte.png","legenda_na_imagem":true,"dados":[{"rotulo":"Medida da peça","valor":"30 m"}]}
                """);
            var lacunas = new List<string>();
            var completo = OrquestradorAnalise.CompletarMapaDaEntrega(pacote, tmp, pastaQgis, default, lacunas);
            var local = doc["localizacao"]!.AsObject();
            var bytes = completo.Assets[local["imagem"]!.GetValue<string>()];
            Assert.True(MapaAusente.EhPng(bytes));
            Assert.NotEqual(MapaAusente.ChaveDoAviso, local["imagem"]!.GetValue<string>());
            Assert.Empty(lacunas);
            Assert.Equal("mapa_nativo", local["origem_grafica"]!.GetValue<string>());
            Assert.Null(local["legenda_na_imagem"]);
            Assert.Contains(local["dados"]!.AsArray(), d => d?["valor"]?.ToString() == "30 m");
            var abrir = OrquestradorAnalise.MapaNativoAoAbrir(pastaQgis);
            Assert.True(MapaAusente.EhPng(abrir(doc, local, out var motivo)));
            Assert.Equal("", motivo);
            doc["_conferencia_chatgpt"]!["consulta_qgis"]!["inscricao"] = BaseFicticia.Lote3;
            Assert.Null(abrir(doc, local, out motivo));
            Assert.Contains("inscrição", motivo);
            doc["_conferencia_chatgpt"]!["consulta_qgis"]!["inscricao"] = BaseFicticia.Lote4;
            BaseFicticia.IncluirFaixaDer(pastaQgis);
            Assert.Null(abrir(doc, local, out motivo));
            Assert.Contains("versão da base QGIS", motivo);
            Assert.Equal("A_CONFIRMAR", local["situacao"]!.ToString());
            local["situacao"] = "CONFIRMADO";
            lacunas.Clear();
            OrquestradorAnalise.CompletarMapaDaEntrega(pacote, tmp, pastaQgis, default, lacunas);
            Assert.Contains(lacunas, m => m.Contains("versão da base QGIS"));
            Assert.Equal("A_CONFIRMAR", local["situacao"]!.ToString());
            Assert.Equal(MapaAusente.ChaveDoAviso, local["imagem"]!.ToString());
        }
        finally { Directory.Delete(pastaQgis, true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Feicao_renumerada_sem_inscricao_nao_identifica_o_lote_de_outra_versao(bool comVersao)
    {
        var pasta = BaseFicticia.Criar();
        try
        {
            var b = BaseQgis.Carregar(pasta);
            BaseFicticia.Gravar(Path.Combine(pasta, "shapes", "Lotes.shp"), 5, ["InscImob"],
                ([(300000,7750000),(300000,7750020),(300040,7750020),(300040,7750000),(300000,7750000)], [""]));
            var geracao = new OrquestradorAnalise.GeracaoDoMapa((p, i, _, _, ct) =>
                (MapaParaAnalise.Gerar(p, i!.Value, true, ct), []), TimeSpan.FromSeconds(30));
            var mapa = OrquestradorAnalise.TentarMapaNativo(pasta, 0, null, true, geracao, default, out var motivo,
                comVersao ? b.Identidade : null);
            Assert.Null(mapa);
            Assert.Contains("grupo 2", motivo);
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Fact]
    public void Recorte_existente_do_anexo_nao_substitui_a_consulta_ao_abrir_ou_importar()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var tmp = Ambiente.PastaDeTeste("mapa-pdf");
        var pasta = BaseFicticia.Criar();
        try
        {
            var pacote = PacoteExemplo();
            var recorte = ModeloOficial.LerArquivo("exemplo_mapa.png");
            var chave = MapaAusente.Chave(recorte);
            var imagens = new Dictionary<string, byte[]>(pacote.Assets) { [chave] = recorte };
            pacote = pacote with { Assets = imagens };
            var doc = pacote.Projeto.Documento;
            var consulta = new { modalidade = "RELATORIO_PDF", situacao = "CONSULTADA", resultado = "CONFIRMADO",
                feicao = 9999, inscricao = BaseFicticia.Lote4, relatorio = new { arquivo = "territorial.pdf" } };
            doc["_conferencia_chatgpt"] = JsonSerializer.SerializeToNode(new { consulta_qgis = consulta });
            var original = JsonSerializer.SerializeToNode(new { situacao = "CONFIRMADO", origem_grafica = "relatorio_pdf", imagem = chave,
                legenda_na_imagem = true, dados = new[] { new { rotulo = "Medida da peça", valor = "30 m" } } })!;
            void Conferir(IDictionary<string, byte[]> assets)
            {
                var loc = doc["localizacao"]!;
                Assert.Equal("mapa_nativo", loc["origem_grafica"]?.ToString());
                Assert.Equal("A_CONFIRMAR", loc["situacao"]?.ToString());
                Assert.Null(loc["legenda_na_imagem"]);
                Assert.NotEqual(chave, loc["imagem"]!.ToString());
                Assert.NotEqual(MapaAusente.ChaveDoAviso, loc["imagem"]!.ToString());
                Assert.True(MapaAusente.EhPng(assets[loc["imagem"]!.ToString()]));
                Assert.Contains(loc["dados"]!.AsArray(), d => d?["valor"]?.ToString() == "30 m");
                Assert.Equal(recorte, assets[chave]);
            }
            doc["localizacao"] = original.DeepClone();
            var abrir = OrquestradorAnalise.MapaNativoAoAbrir(pasta);
            Assert.True(MapaAusente.Completar(pacote.Projeto, imagens, abrir)?.MapaGerado);
            Conferir(imagens);
            Assert.Null(MapaAusente.Completar(pacote.Projeto, imagens, abrir));

            doc["localizacao"] = original.DeepClone();
            var lacunas = new List<string>();
            var importado = OrquestradorAnalise.CompletarMapaDaEntrega(pacote, tmp, pasta, default, lacunas);
            Conferir(new Dictionary<string, byte[]>(importado.Assets));
            Assert.Contains(lacunas, m => m.Contains("PDF"));
            doc["localizacao"] = original.DeepClone();
            var falha = MapaAusente.Completar(pacote.Projeto, imagens, OrquestradorAnalise.MapaNativoAoAbrir(null));
            Assert.False(falha?.MapaGerado);
            Assert.Equal("A_CONFIRMAR", doc["localizacao"]!["situacao"]!.ToString());
            Assert.Equal(MapaAusente.ChaveDoAviso, doc["localizacao"]!["imagem"]!.ToString());
            Assert.Null(doc["localizacao"]!["legenda_na_imagem"]);
            Assert.True(MapaAusente.Completar(pacote.Projeto, imagens, abrir)?.MapaGerado);
            Conferir(imagens);
        }
        finally { Directory.Delete(pasta, true); }
    }

    [Theory]
    [InlineData("RELATORIO_PDF", false, "A_CONFIRMAR")]
    [InlineData("RELATORIO_PDF", true, "CONFIRMADO")]
    [InlineData("QGIS", false, "CONFIRMADO")]
    public void sem_gerador_so_rebaixa_consulta_exclusiva_ao_pdf_sem_mapa_revisado(string modalidade, bool revisado, string esperado)
    {
        var pacote = PacoteExemplo();
        var imagem = ModeloOficial.LerArquivo("exemplo_mapa.png");
        var chave = MapaAusente.Chave(imagem);
        var imagens = new Dictionary<string, byte[]> { [chave] = imagem };
        var projeto = pacote.Projeto;
        projeto.Documento["_conferencia_chatgpt"] = JsonSerializer.SerializeToNode(new
        {
            consulta_qgis = new { modalidade, situacao = "CONSULTADA", resultado = "CONFIRMADO", feicao = 4 }
        });
        projeto.Documento["localizacao"] = JsonSerializer.SerializeToNode(new
        {
            situacao = "CONFIRMADO", origem_grafica = "relatorio_pdf", imagem = chave,
            identidade_base_mapa = "anterior", fonte = $"Memorial. Base municipal: Lotes antigos. {MapaLocalizacao.Crs}."
        });
        if (revisado) projeto.Mapa = new JsonObject { ["imagem"] = chave };

        MapaAusente.Completar(projeto, imagens, null);

        Assert.Equal(esperado, projeto.Documento["localizacao"]!["situacao"]!.ToString());
        var loc = projeto.Documento["localizacao"]!;
        Assert.Equal(revisado ? "anterior" : null, loc["identidade_base_mapa"]?.ToString());
        if (!revisado) Assert.Equal("Memorial.", loc["fonte"]?.ToString());
        Assert.Equal(revisado ? chave : MapaAusente.ChaveDoAviso, projeto.Documento["localizacao"]!["imagem"]!.ToString());
    }

    [Theory]
    [InlineData("SEM_ACESSO", "consultada")]
    [InlineData("SEM_CANDIDATO", "localizado")]
    public void Entrega_sem_consulta_util_exibe_aviso_e_registra_motivo(string resultado, string esperado)
    {
        using var tmp = Ambiente.PastaDeTeste("mapa-sem-consulta");
        var pacote = PacoteExemplo();
        var doc = pacote.Projeto.Documento;
        doc["localizacao"] = new JsonObject { ["situacao"] = "A_CONFIRMAR" };
        doc["_conferencia_chatgpt"] = JsonSerializer.SerializeToNode(new { consulta_qgis = new { resultado } });
        File.WriteAllText(Path.Combine(tmp, "conferencia.json"), "{");
        var lacunas = new List<string>();
        var completo = OrquestradorAnalise.CompletarMapaDaEntrega(pacote, tmp, null, default, lacunas);
        Assert.Contains(lacunas, x => x.Contains("conferência da análise"));
        var local = completo.Projeto.Documento["localizacao"]!;
        Assert.Contains(esperado, local["sem_mapa"]!["motivo"]!.GetValue<string>());
        Assert.Equal(MapaAusente.AvisoPng, completo.Assets[local["imagem"]!.GetValue<string>()]);
    }
}
