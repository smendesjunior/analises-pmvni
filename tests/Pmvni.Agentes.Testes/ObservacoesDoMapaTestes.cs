using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>2026-11-29: as incidências escritas pela análise em <c>localizacao.obs_mapa.linhas</c> vão para o quadro do lote do mapa
/// nativo ("texto (fonte).", sem repetição, no máximo 6).</summary>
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
    public void sem_obs_mapa_nada()
    {
        Assert.Empty(OrquestradorAnalise.ObservacoesDaAnalise(new JsonObject()));
        Assert.Empty(OrquestradorAnalise.ObservacoesDaAnalise(JsonNode.Parse("""{"obs_mapa":{}}""")!.AsObject()));
    }
}
