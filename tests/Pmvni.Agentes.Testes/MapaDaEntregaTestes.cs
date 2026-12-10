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
    public void Mapa_nativo_usa_lote_confirmado_e_preserva_medida_informada_na_peca()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var tmp = Ambiente.PastaDeTeste("mapa-confirmado");
        var pastaQgis = BaseFicticia.Criar();
        try
        {
            var lote = Assert.Single(BaseQgis.Carregar(pastaQgis)[Camada.Lotes]!.Feicoes, l => l.Atributo("InscImob") == BaseFicticia.Lote4);
            var consulta = new { situacao = "CONSULTADA", resultado = "CONFIRMADO", feicao = lote.Indice, inscricao = BaseFicticia.Lote4,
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
        }
        finally { Directory.Delete(pastaQgis, true); }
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
