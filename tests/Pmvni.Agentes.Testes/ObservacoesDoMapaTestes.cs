using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>2026-11-29: as incidências escritas pela análise em <c>localizacao.obs_mapa.linhas</c> vão para o quadro do lote do mapa
/// nativo ("texto (fonte).", sem repetição).</summary>
public sealed class ObservacoesDoMapaTestes
{
    [Fact]
    public void linhas_da_analise_viram_observacoes_do_quadro()
    {
        var loc = JsonNode.Parse("""
            {"obs_mapa":{"linhas":[
              {"texto":"APP em parte do lote","fonte":"camada APP"},
              {"texto":"APP em parte do lote.","fonte":"camada APP."},
              {"texto":"  ","fonte":"x"},
              {"texto":"Faixa do DER sobre a frente"}
            ]}}
            """)!.AsObject();
        var obs = OrquestradorAnalise.ObservacoesDaAnalise(loc);
        Assert.Equal(["APP em parte do lote (camada APP).", "Faixa do DER sobre a frente."], obs);
    }

    [Fact]
    public void salvar_as_observacoes_preserva_fonte_e_as_linhas_alem_da_sexta()
    {
        var loc = new JsonObject { ["obs_mapa"] = new JsonObject { ["linhas"] = new JsonArray(
            Enumerable.Range(1, 8).Select(i => (JsonNode)new JsonObject { ["texto"] = "Nota " + i, ["fonte"] = "Prancha" }).ToArray()) } };
        Pmvni.Revisao.MapaDoRelatorio.GuardarObservacoes(loc);
        loc.Remove("obs_mapa");
        var notas = OrquestradorAnalise.ObservacoesDaAnalise(JsonNode.Parse(loc.ToJsonString())!.AsObject());
        Assert.Equal(8, notas.Count);
        Assert.Equal("Nota 8 (Prancha).", notas[^1]);
    }

    [Fact]
    public void sem_obs_mapa_nada()
    {
        Assert.Empty(OrquestradorAnalise.ObservacoesDaAnalise(new JsonObject()));
        Assert.Empty(OrquestradorAnalise.ObservacoesDaAnalise(JsonNode.Parse("""{"obs_mapa":{}}""")!.AsObject()));
    }
}
