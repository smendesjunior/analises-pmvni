using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>2026-11-30: a segunda reauditoria do mesmo item reconhece o que a anterior gravou (não é edição do analista).</summary>
public class ValoresDaIaTestes
{
    static RegistroHistorico Lote(int n, string descricao, params (string Tipo, string Item, string? Campo, JsonNode Valor)[] passos) =>
        new(n, DateTimeOffset.UtcNow, "u", nameof(Lote), passos[0].Item, null, null,
            new JsonObject
            {
                ["descricao"] = descricao,
                ["passos"] = new JsonArray(passos.Select(p => (JsonNode?)new JsonObject
                    { ["tipo"] = p.Tipo, ["item"] = p.Item, ["campo"] = p.Campo, ["valor"] = p.Valor.DeepClone() }).ToArray()),
            }, null);

    [Fact]
    public void ValoresDaReauditoriaValemAteOAnalistaMexer()
    {
        var ia = Lote(1, ResultadoDaIa.DescricaoDoLote,
            (nameof(DefinirCampo), "it_1", "verificacao", new JsonObject { ["texto"] = "da IA" }),
            (nameof(DefinirSituacao), "it_1", null, JsonValue.Create("ATENDE")!),
            (nameof(DefinirCampo), "it_2", "providencia", new JsonObject { ["texto"] = "outro" }));
        var analista = new RegistroHistorico(2, DateTimeOffset.UtcNow, "u", nameof(DefinirCampo), "it_2", "providencia", null,
            new JsonObject { ["texto"] = "do analista" }, null);
        var valores = ResultadoDaIa.ValoresDaIa([ia, analista]);
        Assert.Equal("da IA", valores[("it_1", "verificacao")]);
        Assert.Equal("ATENDE", valores[("it_1", "situacao")]);
        Assert.False(valores.ContainsKey(("it_2", "providencia")));   // o analista editou depois

        var desfeito = new RegistroHistorico(3, DateTimeOffset.UtcNow, "u", "desfeito", null, null, null, null, 1);
        Assert.Empty(ResultadoDaIa.ValoresDaIa([ia, desfeito]));       // a reauditoria desfeita não vale
        Assert.Empty(ResultadoDaIa.ValoresDaIa([Lote(1, "Outro lote", (nameof(DefinirCampo), "it_1", "verificacao", new JsonObject { ["texto"] = "x" }))]));
    }
}
