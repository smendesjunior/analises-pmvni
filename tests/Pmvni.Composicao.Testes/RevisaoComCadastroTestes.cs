using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace Pmvni.Composicao.Testes;

public sealed class RevisaoComCadastroTestes : IDisposable
{
    readonly string pasta = Directory.CreateTempSubdirectory("pmvni-previa-").FullName;
    readonly ModeloCarregado modelo = ModeloOficial.Carregar();

    public void Dispose() => Directory.Delete(pasta, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void secao_do_bci_nao_desloca_a_navegacao_das_secoes_seguintes(bool editar)
    {
        foreach (var nome in new[] { "exemplo_mapa.png", "exemplo_figura.png" })
            File.WriteAllBytes(Path.Combine(pasta, nome), ModeloOficial.LerArquivo(nome));
        var dados = JsonNode.Parse(ModeloOficial.LerArquivo("dados_modelo.json"))!;
        dados["localizacao"]!["grupos_bci"] = JsonNode.Parse("""
            [{"titulo":"Terreno","dados":[{"rotulo":"Testada","valor":"22,00 m"}]}]
            """);
        var resultado = RelatorioRenderer.Renderizar(Encoding.UTF8.GetBytes(dados.ToJsonString()), Path.Combine(pasta, "dados.json"),
            new(false, true, EditarTextos: editar), modelo);
        Assert.True(resultado.Ok, string.Join(", ", resultado.Erros));
        var secoes = resultado.Refs.Where(r => r.Seletor == ".sec").ToArray();
        Assert.Equal("CADASTRO IMOBILIÁRIO - BCI", secoes[1].Rotulo);
        Assert.Equal("ANÁLISE", secoes[2].Rotulo);
        Assert.Equal(2, secoes[2].Indice);
        Assert.Equal("CONCLUSÃO", secoes[^1].Rotulo);
    }

    [Fact]
    public void a_previa_de_entrega_com_avisos_abre_sem_a_imagem_e_escapa_texto_mesmo_com_bom()
    {
        var dados = JsonNode.Parse(ModeloOficial.LerArquivo("dados_modelo.json"))!;
        dados["conclusao"] = "Exemplo <campo>";
        dados["_conferencia_chatgpt"] = "INTERNO";
        dados["outro"] = "INTERNO";
        dados["capa"]!["_segredo"] = "INTERNO";
        dados["capa"]!["requerente"] = "OCULTO";
        dados["_campos_ocultos"] = new JsonArray("capa/requerente");
        byte[] bytes = [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(dados.ToJsonString())];
        var caminho = Path.Combine(pasta, "dados.json");
        var previa = RelatorioRenderer.PreviaParaRevisao(bytes, caminho, new(false, true), modelo);
        Assert.True(previa.SomenteDiagnostico);
        Assert.False(previa.Ok);
        Assert.DoesNotContain("INTERNO", previa.Html);
        Assert.DoesNotContain("OCULTO", previa.Html);
        Assert.Contains("Exemplo &lt;campo&gt;", previa.Html);
        Assert.DoesNotContain("<campo>", previa.Html);
        Assert.False(RelatorioRenderer.Renderizar(bytes, caminho, new(false, false), modelo).Ok);
    }
}
