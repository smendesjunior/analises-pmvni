using System.Text.Json.Nodes;
using NetTopologySuite.Geometries;
using Pmvni.Imoveis;
using Xunit;

namespace Pmvni.Agentes.Testes;

/// <summary>2026-12-07 (usuário): o mapa nativo leva as edificações existentes do lote (blocos da base, cadastro e totais) para
/// <c>localizacao.edificacoes</c> do relatório de análise; a edificação do BCI registrada pela análise fica.</summary>
public sealed class EdificacoesDoMapaTestes
{
    static MapaGerado Gerado(QuadroEdificacoes? quadro) => new()
    {
        Svg = "<svg/>", Modo = "VERIFIED_LOT", Extensao = new Envelope(0, 1, 0, 1), Ruas = [], Ficha = [],
        Legenda = [new ItemLegenda("lote", "Lote do projeto")], Dados = [], Camadas = ["Lotes"],
        QuadroEdificacoes = quadro,
    };

    static readonly QuadroEdificacoes Quadro = new(
        [new LinhaEdificacao(1, "02010220033001", "Residencial", "150,00 m²", "120,00 m²", true),
         new LinhaEdificacao(2, "02010220033002", "Comercial", "—", "60,00 m²", false)],
        "Total (2 blocos; 1 unidade com área no cadastro)", "150,00 m²", "180,00 m²");

    [Fact]
    public void quadro_da_base_vai_para_a_localizacao_e_mantem_o_bci_da_analise()
    {
        var loc = JsonNode.Parse("""{"edificacoes":{"bci":[{"rotulo":"Nº de pavimentos","valor":"2"}]}}""")!.AsObject();
        OrquestradorAnalise.AplicarMapaNativo(loc, Gerado(Quadro), "assets/x.png");
        var e = loc["edificacoes"]!;
        Assert.Equal(2, e["linhas"]!.AsArray().Count);
        Assert.Equal("02010220033001", e["linhas"]![0]!["inscricao"]!.ToString());
        Assert.True(e["linhas"]![0]!["esta"]!.GetValue<bool>());
        Assert.False(e["linhas"]![1]!["esta"]!.GetValue<bool>());
        Assert.Equal("Total (2 blocos; 1 unidade com área no cadastro)", e["total"]!.ToString());
        Assert.Equal("150,00 m²", e["total_area_unidades"]!.ToString());
        Assert.Equal("180,00 m²", e["total_projecao"]!.ToString());
        Assert.Equal("2", e["bci"]![0]!["valor"]!.ToString());
    }

    [Fact]
    public void sem_blocos_na_base_fica_so_o_bci_ou_nada()
    {
        var comBci = JsonNode.Parse("""{"edificacoes":{"linhas":[],"bci":[{"rotulo":"Área","valor":"1"}]}}""")!.AsObject();
        OrquestradorAnalise.AplicarMapaNativo(comBci, Gerado(null), "assets/x.png");
        Assert.Null(comBci["edificacoes"]!["linhas"]);
        Assert.NotNull(comBci["edificacoes"]!["bci"]);

        var vazio = new JsonObject();
        OrquestradorAnalise.AplicarMapaNativo(vazio, Gerado(null), "assets/x.png");
        Assert.False(vazio.ContainsKey("edificacoes"));
    }
}
