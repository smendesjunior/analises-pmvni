using System.Text.Json.Nodes;
using Pmvni.Revisao;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class TrocaDeCaractereTestes
{
    [Fact]
    public void OrdinalEntreLetrasViraCedilhaSemMexerEmNumeroOuOrdinal()
    {
        // 2026-11-29: "Licenºas e atividade" no relatório do processo de Sebastião Lameira.
        var dados = new JsonObject
        {
            ["titulo"] = "Licenºas e atividade",
            ["lista"] = new JsonArray("Art. 1º e nº 12", "2ª via", new JsonObject { ["t"] = "comprovaºão" }),
        };
        Importador.CorrigirTroca(dados);
        Assert.Equal("Licenças e atividade", dados["titulo"]!.GetValue<string>());
        Assert.Equal("Art. 1º e nº 12", dados["lista"]![0]!.GetValue<string>());
        Assert.Equal("2ª via", dados["lista"]![1]!.GetValue<string>());
        Assert.Equal("comprovação", dados["lista"]![2]!["t"]!.GetValue<string>());
    }
}
