using System.Security.Cryptography;
using System.Text;
using Pmvni.Composicao;
using Xunit;

namespace Pmvni.Composicao.Testes;

public class ModeloOficialTestes
{
    private static readonly string[] ArquivosEmbutidos =
    {
        "modelo_relatorio.html",
        "relatorio.css",
        "brasao.png",
        "dados_modelo.json",
        "exemplo_figura.png",
        "exemplo_mapa.png",
    };

    private static string Sha256(byte[] conteudo) =>
        Convert.ToHexString(SHA256.HashData(conteudo)).ToLowerInvariant();

    [Fact]
    public void cada_arquivo_embutido_confere_com_o_registro_rev18()
    {
        foreach (var nome in ArquivosEmbutidos)
        {
            Assert.True(
                ModeloOficial.HashesDoRegistro.ContainsKey(nome),
                $"Registro sem hash para {nome}.");

            var conteudo = ModeloOficial.LerArquivo(nome);

            Assert.Equal(ModeloOficial.HashesDoRegistro[nome], Sha256(conteudo));
        }
    }

    [Fact]
    public void registro_rev18_tem_os_seis_arquivos_do_kit()
    {
        // 2026-11-28: a revisão 18 do kit não tem mais o gerar_relatorio.py; o registro tem só os arquivos embutidos.
        var esperado = new[]
        {
            "modelo_relatorio.html",
            "relatorio.css",
            "brasao.png",
            "dados_modelo.json",
            "exemplo_figura.png",
            "exemplo_mapa.png",
        };

        Assert.Equal(esperado.OrderBy(x => x), ModeloOficial.HashesDoRegistro.Keys.OrderBy(x => x));
        Assert.Equal("ed331abff56c389755408a7dbc0f22bdb9f6f96d99d23c939c41342bbc995c4c", ModeloOficial.HashesDoRegistro["dados_modelo.json"]);
    }

    [Fact]
    public void carregar_devolve_revisao_17()
    {
        var modelo = ModeloOficial.Carregar();

        Assert.Equal("18", modelo.Revisao);
        Assert.False(string.IsNullOrWhiteSpace(modelo.Html));
        Assert.False(string.IsNullOrWhiteSpace(modelo.Css));
        Assert.NotEmpty(modelo.Brasao);
        Assert.Equal(ArquivosEmbutidos.Length, modelo.Sha256.Count);
        Assert.Equal(ModeloOficial.HashesDoRegistro["modelo_relatorio.html"], modelo.Sha256["modelo_relatorio.html"]);
    }

    [Fact]
    public void carregar_devolve_html_e_css_com_conteudo_do_kit()
    {
        var modelo = ModeloOficial.Carregar();

        Assert.Equal(Encoding.UTF8.GetString(ModeloOficial.LerArquivo("modelo_relatorio.html")), modelo.Html);
        Assert.Equal(Encoding.UTF8.GetString(ModeloOficial.LerArquivo("relatorio.css")), modelo.Css);
        Assert.Equal(ModeloOficial.LerArquivo("brasao.png"), modelo.Brasao);
    }

    [Fact]
    public void ler_arquivo_inexistente_lanca_excecao()
    {
        Assert.Throws<ArgumentException>(() => ModeloOficial.LerArquivo("nao_existe.txt"));
    }
}
