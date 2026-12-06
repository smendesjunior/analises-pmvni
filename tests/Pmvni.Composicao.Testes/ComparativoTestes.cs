using System.Text;
using System.Text.Json.Nodes;
using Pmvni.Composicao;
using Pmvni.Composicao.Kit;
using Xunit;

namespace Pmvni.Composicao.Testes;

/// <summary>2026-12-06: a variante comparativa do modelo oficial (Relatórios › Comparar projetos).</summary>
public class ComparativoTestes : IDisposable
{
    private readonly string _pasta = Path.Combine(Path.GetTempPath(), "pmvni-comparativo-" + Guid.NewGuid().ToString("N"));
    private readonly ModeloCarregado _modelo = ModeloOficial.Carregar();

    public ComparativoTestes() => Directory.CreateDirectory(_pasta);

    public void Dispose()
    {
        try { Directory.Delete(_pasta, true); } catch (IOException) { }
    }

    [Fact]
    public void todas_as_trocas_existem_uma_vez_no_modelo_oficial()
    {
        var fonte = _modelo.Html.Replace("\r\n", "\n", StringComparison.Ordinal);
        foreach (var (de, _) in Comparativo.Trocas)
            Assert.True(fonte.Split(de).Length == 2, "trecho ausente ou repetido no modelo: " + de);
        Assert.Contains("{% if comparativo %}", Comparativo.AplicarAoMolde(fonte));
    }

    private string Gravar(Action<JsonObject> ajuste)
    {
        var dados = JsonNode.Parse(File.ReadAllText(Path.Combine(Referencias.Pasta, "..", "corpus", "sem_opcionais.json"), Encoding.UTF8))!.AsObject();
        ajuste(dados);
        var caminho = Path.Combine(_pasta, "dados.json");
        File.WriteAllText(caminho, dados.ToJsonString(), new UTF8Encoding(false));
        return caminho;
    }

    [Fact]
    public void relatorio_de_analise_nao_muda()
    {
        var r = RelatorioRenderer.Renderizar(Gravar(_ => { }), new OpcoesRender(false, false), _modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        Assert.Contains("RELATÓRIO TÉCNICO<br>DE ANÁLISE", r.Html);
        Assert.DoesNotContain("OBJETO DA COMPARAÇÃO", r.Html);
        Assert.Contains("INFORMAÇÕES DIVERGENTES", r.Html);
    }

    [Fact]
    public void comparativo_troca_titulo_rotulos_e_etiquetas()
    {
        var r = RelatorioRenderer.Renderizar(Gravar(d =>
        {
            d["config"] = new JsonObject { ["tipo"] = Comparativo.Tipo };
            d["comparativo"] = new JsonObject
            {
                ["objetivo"] = "Conferir se a revisão 02 é igual à revisão 01.",
                ["resultado"] = "PROJETOS DIFERENTES",
                ["projeto_a"] = new JsonObject { ["rotulo"] = "Revisão 01", ["pecas"] = new JsonArray("rev01.pdf") },
                ["projeto_b"] = new JsonObject { ["rotulo"] = "Revisão 02", ["pecas"] = new JsonArray("rev02.pdf") },
                ["pares"] = new JsonArray(new JsonObject
                {
                    ["id"] = "P01", ["a"] = "rev01.pdf, p. 1", ["b"] = "rev02.pdf, p. 1", ["visual"] = "Diferente", ["texto"] = "Igual",
                    ["cotas"] = "Igual", ["situacao"] = "DIVERGENCIA_INTERNA",
                }),
                ["resumo_pares"] = "1 par • 0 iguais • 1 diferente",
            };
        }), new OpcoesRender(false, false), _modelo);
        Assert.True(r.Ok, string.Join("; ", r.Erros));
        foreach (var t in new[] { "RELATÓRIO<br>COMPARATIVO", "OBJETO DA COMPARAÇÃO", "PROJETO A — Revisão 01", "PARES COMPARADOS", "rev02.pdf, p. 1",
                     "DIFERENÇAS ENCONTRADAS", ">DIFERENTE</span>", "DIFERENTE 1", "RELATÓRIO COMPARATIVO  •  PÁGINA " })
            Assert.Contains(t, r.Html);
        Assert.DoesNotContain("INFORMAÇÕES DIVERGENTES", r.Html);
    }
}
