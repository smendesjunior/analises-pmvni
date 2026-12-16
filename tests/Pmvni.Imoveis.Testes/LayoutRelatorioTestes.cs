using System.Text.RegularExpressions;
using Xunit;

namespace Pmvni.Imoveis.Testes;

public sealed class LayoutRelatorioTestes : IDisposable
{
    readonly string pasta = BaseFicticia.Criar();
    public void Dispose() => Directory.Delete(pasta, true);

    [Fact]
    public void quatro_consultas_usam_a_mesma_folha_com_mapa_e_legenda_das_camadas_desenhadas()
    {
        var b = BaseQgis.Carregar(pasta);
        var registro = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var lote = Assert.Single(b.Vincular(BaseFicticia.Lote12).Lotes);
        var ficha = FichaVisor.Montar(b, b[Camada.Lotes]!.Feicoes.ToList().IndexOf(lote))!;
        var terreno = IndicacaoTerreno.DaRegiao([(300105, 7750105), (300120, 7750105), (300120, 7750120), (300105, 7750120)]);
        var cadastral = RelatorioHtml.Gerar(b, b.Analisar(registro), null, DateTimeOffset.Now);
        var territorial = RelatorioHtml.GerarLoteSemCadastro(b, ficha, [], true);
        var demarcado = RelatorioHtml.GerarTerreno(b, terreno, []);
        var via = RelatorioHtml.GerarVia("Rua A & B", "data:image/png;base64,AAAA", [], null);

        foreach (var html in new[] { cadastral, territorial, demarcado, via })
        {
            Assert.Contains("<meta name=\"viewport\"", html);
            Assert.Contains(RelatorioHtml.CssOficial, html);
            Assert.Contains("@media screen and", html);
            // O título e a descrição da seção precisam ir juntos para a próxima página.
            Assert.Matches(@"\.sec\b[^{}]*\{[^{}]*break-inside:\s*avoid", html);
            Assert.Contains(".lmapa { break-inside: avoid;", html);
            Assert.Equal(1, Regex.Count(html, "<div class=\"lmapa\"><div class=\"lmap\"><img "));
            Assert.DoesNotContain("<img style=", html);
        }
        Assert.Contains("<i class=\"lk lote\"></i>Lote selecionado", territorial);
        Assert.Contains("<i class=\"lk lote\"></i>Terreno demarcado", demarcado);
        Assert.Contains("<i class=\"lk rio\"></i>", demarcado);
        Assert.Contains("Rua A &amp; B", via);
        Assert.DoesNotContain("<div class=\"lleg\">", via);
    }

    [Fact]
    public void ficha_com_texto_extenso_repete_o_cabecalho_e_preserva_todos_os_campos()
    {
        var b = BaseQgis.Carregar(pasta);
        var registro = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Lote4));
        var nome = new string('X', 170);
        var dados = new Dictionary<string, Dictionary<string, string>>
        {
            [DadosBci.AbaCadastro] = new() { ["GPI - Rótulo - Nome"] = nome },
            ["11 - SERVICOS URBANOS NO LOGRADOURO"] = Enumerable.Range(1, 60)
                .ToDictionary(i => "11." + i + " - SERVIÇO " + i, i => "VALOR-" + i),
        };
        var html = RelatorioHtml.Gerar(b, b.Analisar(registro), null, DateTimeOffset.Now, bci: dados);
        Assert.Contains("<div class=\"name\">" + nome + "</div>", html);
        Assert.Equal(4, Regex.Count(html, "<thead><tr class=\"lfh\">"));
        Assert.Equal(60, Regex.Count(html, @"<b>VALOR-\d+</b>"));
        Assert.Equal(Regex.Count(html, "<table "), Regex.Count(html, "<thead>"));
        Assert.Contains("<div class=\"tabela\"><table class=\"tb edificacoes\">", html);
        Assert.DoesNotContain("<tbody></tbody>", html);
    }

    [Fact]
    public void sem_dados_adicionais_ou_imagem_nao_deixa_tabela_vazia_nem_imagem_quebrada()
    {
        var b = BaseQgis.Carregar(pasta);
        var registro = Assert.Single(b.Cadastro.PorInscricao(BaseFicticia.Baixada));
        var html = RelatorioHtml.Gerar(b, b.Analisar(registro), null, DateTimeOffset.Now,
            complemento: new Dictionary<string, string> { ["Vínculos"] = "Contribuinte  Vínculo" });
        Assert.Contains("SEM MAPA", html);
        Assert.Contains("Sem outros campos preenchidos para exibir.", html);
        Assert.DoesNotContain("<tbody></tbody>", html);
        Assert.DoesNotContain("<div class=\"bci-legenda\">", html);
        var via = RelatorioHtml.GerarVia("Rua sem imagem", "", [], null);
        Assert.Contains("Imagem do trecho indisponível.", via);
        Assert.DoesNotContain("Destaque em vermelho", via);
        Assert.DoesNotContain("<img ", via);
    }
}
