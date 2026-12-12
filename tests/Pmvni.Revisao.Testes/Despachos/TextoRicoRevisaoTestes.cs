using System.Text.Json.Nodes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class TextoRicoRevisaoTestes
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Historico_detecta_mudanca_so_de_formato_mesmo_dentro_de_tabela(bool tabela)
    {
        TextoRico Conteudo(TrechoRico t) => new([tabela ? ParagrafoRico.DeTabela([[[t]]]) : new ParagrafoRico([t])]);
        static RascunhoDespacho.Estado Estado(TextoRico t) => RascunhoDespacho.Estado.DeJson(new JsonObject
        {
            ["ricos"] = new JsonObject { ["texto:1"] = TextoRicoJson.Escrever(t) }
        });
        var trecho = new TrechoRico("m²", Marca: CorMarcaTexto.Ciano);
        var original = Conteudo(trecho);
        var antes = Estado(original);
        Assert.True(antes.Igual(RascunhoDespacho.Estado.DeJson(antes.ParaJson())));
        Assert.False(GruposNaJanela.RicoMudou(original, Conteudo(trecho)));
        foreach (var alterado in new[]
        {
            trecho with { Marca = CorMarcaTexto.Azul }, trecho with { Fonte = "Cambria" }, trecho with { TamanhoPt = 14 },
            trecho with { Cor = "123ABC" }, trecho with { Posicao = "subscript" }
        })
        {
            var atual = Conteudo(alterado);
            Assert.Equal(original.TextoPlano, atual.TextoPlano);
            Assert.True(GruposNaJanela.RicoMudou(atual, original));
            Assert.False(antes.Igual(Estado(atual)));
        }
    }

    [Fact]
    public void Historico_nao_confunde_separador_digitado_com_um_segundo_campo()
    {
        var um = RascunhoDespacho.Estado.DeJson(new JsonObject { ["corpo"] = new JsonObject { ["texto:1"] = "a|texto:2=b" } });
        var dois = RascunhoDespacho.Estado.DeJson(new JsonObject { ["corpo"] = new JsonObject { ["texto:1"] = "a", ["texto:2"] = "b" } });
        Assert.False(um.Igual(dois));
    }

    [Fact]
    public void Exigencia_apara_espacos_e_ponto_distribuidos_em_formatos_diferentes()
    {
        var original = new TextoRico([
            new ParagrafoRico([new("  ")]),
            new ParagrafoRico([new(" ", Italico: true), new("  Planta  ", Negrito: true), new("."), new(" ", Sublinhado: true)]),
            new ParagrafoRico([new(" ")])
        ]);
        foreach (var fundamento in new[] { "", "Art. 1º" })
        {
            var final = ConteudoDespacho.Exigencia(original.TextoPlano, fundamento, original);
            var rico = Assert.IsType<TextoRico>(final.Rico);
            Assert.Equal(final.Texto, rico.TextoPlano);
            Assert.True(Assert.Single(rico.Paragrafos).Trechos[0].Negrito);
            Assert.Equal("01. " + final.Texto + final.Fundamento, Assert.Single(TextoRicoDocx.Textos(rico, "01. ", final.Fundamento)));
        }
    }

    [Fact]
    public void Ajuste_que_nao_muda_o_texto_conserva_linhas_em_branco_e_literais()
    {
        var original = TextoRico.DeTexto("1. Identificação\n\n3 * 4 * 5 e nome_do_arquivo\n| lateral");
        var resposta = TextoRicoMarkdown.Escrever(original);
        var lido = TextoRicoMarkdown.Ler(resposta, original);
        Assert.Equal(original.TextoPlano, lido.TextoPlano);
        Assert.All(lido.Paragrafos, p => Assert.Equal(ListaRica.Nenhuma, p.Lista));
        Assert.Null(lido.Paragrafos[^1].Tabela);
    }

    [Fact]
    public void Alterar_negrito_preserva_outros_estilos_e_o_espaco_da_selecao()
    {
        var primeiro = new TrechoRico("Área ", Fonte: "Cambria", TamanhoPt: 10.5, Cor: "174C9B");
        var unidade = new TrechoRico("m", TamanhoPt: 12, Marca: CorMarcaTexto.Verde);
        var expoente = new TrechoRico("2 ", Posicao: "superscript");
        var original = new TextoRico([new ParagrafoRico([primeiro, unidade, expoente], AlinhamentoRico.Centro)]);
        var lido = TextoRicoMarkdown.Ler("**Área** ==m==2", original);
        Assert.Equal(original.TextoPlano, lido.TextoPlano);
        var p = Assert.Single(lido.Paragrafos);
        Assert.Equal(AlinhamentoRico.Centro, p.Alinhamento);
        Assert.Equal(primeiro with { Texto = "Área", Negrito = true }, p.Trechos[0]);
        Assert.Contains(unidade, p.Trechos);
        Assert.Contains(expoente, p.Trechos);
    }

    [Fact]
    public void Troca_da_selecao_respeita_espacos_e_estilo_da_palavra_substituida()
    {
        var antes = new TrechoRico(" planta  ", Fonte: "Verdana", Cor: "123ABC", TamanhoPt: 14);
        var original = new TextoRico([new ParagrafoRico([antes])]);
        var lido = TextoRicoMarkdown.Ler("prancha", original);
        Assert.Equal(antes with { Texto = " prancha  " }, Assert.Single(Assert.Single(lido.Paragrafos).Trechos));
    }

    [Fact]
    public void Correcao_no_meio_preserva_trechos_das_pontas_e_caracteres_fora_do_plano_basico()
    {
        var inicio = new TrechoRico("Área ", Cor: "154A71");
        var fim = new TrechoRico(" m²", TamanhoPt: 14);
        var original = new TextoRico([new ParagrafoRico([inicio, new("🟨"), fim])]);
        var lido = TextoRicoMarkdown.Ler("Área 🟩 total em m²", original);
        Assert.Equal("Área 🟩 total em m²", lido.TextoPlano);
        Assert.Equal(inicio, lido.Paragrafos[0].Trechos[0]);
        Assert.Equal(fim, lido.Paragrafos[0].Trechos[^1]);
        Assert.Equal(lido.TextoPlano, TextoRicoJson.Ler(JsonNode.Parse(TextoRicoJson.Escrever(lido).ToJsonString()))!.TextoPlano);
    }

    [Fact]
    public void Alterar_celula_preserva_cor_e_nao_junta_tabelas_vizinhas()
    {
        var t = new TrechoRico("Sala", Cor: "174C9B", Fonte: "Arial", Marca: CorMarcaTexto.Ciano);
        var original = new TextoRico([
            ParagrafoRico.DeTabela([[[t], [new TrechoRico("10")]]]),
            ParagrafoRico.DeTabela([[[new TrechoRico("Segunda")]]])
        ]);
        var resposta = TextoRicoMarkdown.Escrever(original).Replace("10", "12", StringComparison.Ordinal);
        var lido = TextoRicoMarkdown.Ler(resposta, original);
        Assert.Equal(2, lido.Paragrafos.Count);
        var linha = Assert.Single(lido.Paragrafos[0].Tabela!);
        Assert.Equal(t, Assert.Single(linha[0]));
        Assert.Equal("12", Assert.Single(linha[1]).Texto);
    }

    [Fact]
    public void Ajustar_um_paragrafo_nao_apaga_a_linha_em_branco_nem_os_estilos_de_outro()
    {
        var primeiro = new ParagrafoRico([new("A", Fonte: "Cambria")], AlinhamentoRico.Direita);
        var original = new TextoRico([primeiro, new ParagrafoRico([]), new ParagrafoRico([new("B")])]);
        var lido = TextoRicoMarkdown.Ler("A\n\n**C**", original);
        Assert.Equal("A\n\nC", lido.TextoPlano);
        Assert.Equal(primeiro.Alinhamento, lido.Paragrafos[0].Alinhamento);
        Assert.Equal(primeiro.Trechos[0], lido.Paragrafos[0].Trechos[0]);
        Assert.True(lido.Paragrafos[2].Trechos[0].Negrito);
    }
}
