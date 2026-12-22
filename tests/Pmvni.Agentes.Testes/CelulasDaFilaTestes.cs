using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Agentes.Testes;

public class CelulasDaFilaTestes
{
    const string Observacao = "A comprovação da altura depende da referência que consta no corte. Preservar a condição até esclarecer a cota.";
    static JsonArray Tabela() => new(new JsonObject { ["icone"]="pav",["texto"]=Observacao,
        ["calculo"]="1,20 m + 2,80 m = 4,00 m. " + new string('a',80),["projeto"]="4,00 m",["situacao"]="PENDENTE" });

    [Fact]
    public void Corrige_so_as_celulas_longas_sem_mudar_estado_ou_cenarios()
    {
        var tabela = Tabela();
        tabela.Add(new JsonObject {["icone"]="pav",["texto"]=string.Concat(Enumerable.Repeat("📋",100))});
        var campos = new JsonObject {["indices"]=new JsonObject {["zona"]="Exemplo"}};
        var resposta = new JsonObject {["linha_1_calculo"]="1,20 m + 2,80 m = 4,00 m",["linha_1_texto"]="Depende da cota no corte."};
        Assert.True(OrquestradorAnalise.AplicarCelulas(tabela,resposta,campos));
        var novas = campos["indices"]!["linhas"]!.AsArray();
        Assert.Empty(OrquestradorAnalise.CelulasExtensas(novas));
        Assert.Equal("PENDENTE",novas[0]!["situacao"]!.ToString());
        Assert.Equal("4,00 m",novas[0]!["projeto"]!.ToString());
        Assert.Equal("Exemplo",campos["indices"]!["zona"]!.ToString());
        Assert.Equal(Observacao,tabela[0]!["texto"]!.ToString());
        Assert.True(JsonNode.DeepEquals(tabela[1],novas[1]));
    }

    [Theory]
    [InlineData("1,20 m + 2,80 m = 4,10 m","")]
    [InlineData("1,20 m × 2,80 m = 4,00 m","")]
    [InlineData("4,00 m","")]
    [InlineData("","Conforme.")]
    [InlineData("","Depende da cota de 3 m.")]
    [InlineData("","Depende de…")]
    [InlineData("","Depende do trecho\nremanescente.")]
    [InlineData("","")]
    public void Mantem_tabela_se_houver_perda_de_prova_ou_truncamento(string calculo, string texto)
    {
        var campos = new JsonObject();
        var resposta = new JsonObject {["linha_1_calculo"]=calculo,["linha_1_texto"]=texto};
        Assert.False(OrquestradorAnalise.AplicarCelulas(Tabela(),resposta,campos));
        Assert.Empty(campos);
    }

    [Fact]
    public void Uma_celula_recusada_preserva_o_original_sem_cancelar_outra()
    {
        var campos = new JsonObject();
        var tabela = Tabela();
        var resposta = new JsonObject { ["linha_1_calculo"]="99", ["linha_1_texto"]="Depende do corte." };
        Assert.True(OrquestradorAnalise.AplicarCelulas(tabela,resposta,campos));
        var linha = campos["indices"]!["linhas"]![0]!;
        Assert.Equal(tabela[0]!["calculo"]!.ToString(),linha["calculo"]!.ToString());
        Assert.Equal("Depende do corte.",linha["texto"]!.ToString());
    }
}
