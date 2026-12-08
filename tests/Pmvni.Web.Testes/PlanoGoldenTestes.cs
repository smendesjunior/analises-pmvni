using System.Text.Json;
using Pmvni.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Composicao.Web.Ponte;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class PlanoGoldenFixture : IAsyncLifetime
{
    public HostOculto Host = null!;
    public async Task InitializeAsync() => Host = await HostOculto.CriarAsync(1024, 1400);
    public async Task DisposeAsync() => await Host.DisposeAsync();
}

/// <summary>Tarefa 9: o plano de quebras dos casos <c>longo</c> e <c>extremos</c> (até 2026-11-28 com escala k &gt; 1, que vinha do selo
/// da tabela de índices passando da borda; com o modelo corrigido em 2026-11-29 cabem com k = 1) fica fixado
/// em <c>tests/Pmvni.Web.Testes/golden/plano-&lt;caso&gt;.json</c> (inícios das folhas, inclusive <c>forcada</c>, e escala).
/// Uma mudança em folha.css ou no paginador que mude a composição falha aqui; se for intencional (e conferida pela V3 contra
/// o gerador do kit), atualize o golden no mesmo commit e explique a mudança.
/// <para>2026-12-07 (6.1.0): golden regravado de novo: o DIAGRAMA DOS ÍNDICES saiu do relatório e o caso longo voltou a 24 folhas.</para>
/// <para>2026-12-04: golden regravado (PMVNI_ATUALIZAR_GOLDEN=1). O modelo rev. 18 da 5.4.6 (commit 2e1721e, 2026-12-01) pôs a ficha
/// da localização em uma coluna (um grupo por faixa, um campo por linha, <c>.lficha { break-inside:auto }</c>), criou a seção
/// CADASTRO IMOBILIÁRIO - BCI e aumentou os títulos e os textos das tabelas (17 pt / 9,5 pt): a ficha passou a quebrar entre
/// folhas e cada caso ganhou uma folha (longo 24 → 25, extremos 9 → 10), sempre com k = 1 e sem estouros. O golden não tinha
/// sido regravado naquele commit.</para></summary>
public sealed class PlanoGoldenTestes(PlanoGoldenFixture f) : IClassFixture<PlanoGoldenFixture>
{
    static readonly ModeloCarregado Modelo = ModeloOficial.Carregar();

    sealed record Golden(string Caso, int Folhas, double Escala, List<PosicaoFluxo> InicioDasFolhas);

    [Theory]
    [InlineData("longo")]
    [InlineData("extremos")]
    public async Task plano_igual_ao_golden(string caso)
    {
        var raiz = Ambiente.RaizRepositorio();
        var dados = Path.Combine(raiz, "tests", "corpus", caso + ".json");
        var golden = JsonSerializer.Deserialize<Golden>(
            File.ReadAllText(Path.Combine(raiz, "tests", "Pmvni.Web.Testes", "golden", "plano-" + caso + ".json")), Mensagens.Opcoes)!;

        var r = RelatorioRenderer.Renderizar(dados, new OpcoesRender(false, true), Modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        await f.Host.Documento.CarregarAsync(r, ConfigFolhas.PadraoDeDados(Modelo, dados));
        var c = await f.Host.Documento.ComporDetalhadoAsync();

        // PMVNI_ATUALIZAR_GOLDEN=1 regrava o golden com a composição atual (mudança intencional do modelo ou do paginador).
        if (Environment.GetEnvironmentVariable("PMVNI_ATUALIZAR_GOLDEN") == "1")
        {
            var novo = new Golden(caso, c.Folhas, c.Plano.Escala, c.Plano.InicioDasFolhas.ToList());
            File.WriteAllText(Path.Combine(raiz, "tests", "Pmvni.Web.Testes", "golden", "plano-" + caso + ".json"),
                JsonSerializer.Serialize(novo, new JsonSerializerOptions(Mensagens.Opcoes) { WriteIndented = true }));
            return;
        }

        Assert.Equal(golden.Folhas, c.Folhas);
        Assert.Equal(golden.Escala, c.Plano.Escala, 9);
        Assert.Equal(golden.InicioDasFolhas.Count, c.Plano.InicioDasFolhas.Count);
        for (var i = 0; i < golden.InicioDasFolhas.Count; i++)
            Assert.True(golden.InicioDasFolhas[i].Equals(c.Plano.InicioDasFolhas[i]),
                $"{caso}: início da folha {i + 1} mudou: golden {JsonSerializer.Serialize(golden.InicioDasFolhas[i], Mensagens.Opcoes)}"
                + $", atual {JsonSerializer.Serialize(c.Plano.InicioDasFolhas[i], Mensagens.Opcoes)}");
        Assert.Empty(c.Plano.Estouros);
    }
}
