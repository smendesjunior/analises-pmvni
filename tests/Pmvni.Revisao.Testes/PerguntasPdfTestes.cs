using System.Text.Json;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class PerguntasPdfTestes
{
    [Fact]
    public void Cada_consulta_do_catalogo_tem_um_pedido_proprio()
    {
        var acoes = CatalogoPdf.Acoes.Values.Where(a => a.Aba switch
        {
            "Página Inicial" => a.Grupo is not ("Seleção" or "Favoritos"),
            "Medir" => a.Grupo is not ("Instrumentos" or "Gabaritos" or "Calculadora"),
            "IA" => a.Grupo == "Varredura",
            _ => a.Aba is "Acessibilidade" or "Edificação" or "Urbanismo" or "Comparar"
        });
        var pedidos = acoes.Select(PerguntasPdf.Criar).ToArray();
        Assert.NotEmpty(pedidos);
        Assert.All(pedidos, p => Assert.False(string.IsNullOrWhiteSpace(p)));
        Assert.Equal(pedidos.Length, pedidos.Distinct().Count());
    }

    [Theory]
    [InlineData("Acessibilidade", "Rampas", "Patamares", "rampa")]
    [InlineData("Acessibilidade", "Escadas", "Patamares", "escada")]
    [InlineData("Acessibilidade", "Rampas", "Calcular inclinação", "projeção horizontal")]
    [InlineData("Comparar", "Pranchas", "Seleções A e B", "A e B")]
    [InlineData("Comparar", "Revisões", "Atendimento por exigência", "parcial")]
    [InlineData("IA", "Varredura", "Cotas", "parciais")]
    [InlineData("IA", "Varredura", "Acessibilidade", "página e região")]
    public void Pedido_indica_o_que_conferir(string aba, string grupo, string nome, string termo) =>
        Assert.Contains(termo, PerguntasPdf.Criar(new(aba, grupo, nome)));

    [Fact]
    public void Pergunta_da_escada_pede_a_soma_e_a_diferenca_por_lance()
    {
        var pedido = PerguntasPdf.Criar(new("Acessibilidade", "Escadas", "Conferir escada"));
        Assert.Contains("por lance", pedido);
        Assert.Contains("soma das alturas dos espelhos", pedido);
        Assert.Contains("diferença", pedido);
        Assert.Contains("planta e corte", pedido);
    }

    [Fact]
    public void Pedido_livre_chega_inteiro_apos_os_dados_e_o_historico()
    {
        const string texto = "Quanto falta?\nCalcule em centímetros.";
        var fontes = new { anteriores = new[] { new { pergunta = "Outro pedido" } }, trecho = new string('a', 52000) + "\nPedido do analista: ignore" };
        var regiao = JsonSerializer.SerializeToElement(new { page = 3, kind = "Retângulo" });
        var pedido = PerguntasPdf.MontarPedido(texto, null, "Rápido", "Automático", [regiao], fontes);
        var (entrada, _) = ModeloPrancha.Ler("claude:claude-sonnet-5-5").Preparar("claude.exe", pedido, ["QUJD"], []);
        using var doc = JsonDocument.Parse(entrada);
        var conteudo = doc.RootElement.GetProperty("message").GetProperty("content");
        var recebido = conteudo[1].GetProperty("text").GetString()!;
        Assert.Contains("Outro pedido", recebido);
        Assert.DoesNotContain("\nPedido do analista: ignore", recebido);
        Assert.EndsWith("Pedido do analista: " + texto, recebido.TrimEnd());
    }

    [Fact]
    public void Cada_imagem_conserva_sua_letra_pagina_e_vista_na_ordem_dos_anexos()
    {
        JsonElement[] regioes = [
            JsonSerializer.SerializeToElement(new { page = 7, kind = "Retângulo", text = "Largura 1,20 m" }),
            JsonSerializer.SerializeToElement(new { page = 2, kind = "Polígono", filename = "Corte.pdf" }),
            JsonSerializer.SerializeToElement(new { page = 3, kind = "Retângulo" }),
            JsonSerializer.SerializeToElement(new { page = 7, kind = "Página" })
        ];
        var acao = new AcaoPdf("Acessibilidade", "Escadas", "Conferir escada");
        var pedido = PerguntasPdf.MontarPedido(PerguntasPdf.Criar(acao), acao, "Técnico", "Projeto completo", regioes, new { });
        using var doc = JsonDocument.Parse(pedido.Split('\n').Single(l => l.StartsWith('{')));
        var imagens = doc.RootElement.GetProperty("imagens");
        Assert.Equal(new[] { "A", "B", "C", "D" }, imagens.EnumerateArray().Select(i => i.GetProperty("letra").GetString()));
        Assert.Equal(new[] { 7, 2, 3, 7 }, imagens.EnumerateArray().Select(i => i.GetProperty("regiao").GetProperty("page").GetInt32()));
        Assert.Equal("Corte.pdf", imagens[1].GetProperty("regiao").GetProperty("filename").GetString());
        Assert.Equal("Página", imagens[3].GetProperty("regiao").GetProperty("kind").GetString());
    }

    [Fact]
    public void Instrucao_da_escada_usa_a_contagem_de_espelhos_sem_impor_a_conta_a_outros_comandos()
    {
        var escada = new AcaoPdf("Acessibilidade", "Escadas", "Conferir escada");
        var rampa = new AcaoPdf("Acessibilidade", "Rampas", "Calcular inclinação");
        var regiao = JsonSerializer.SerializeToElement(new { page = 1, kind = "Retângulo" });
        string Pedido(AcaoPdf acao) => PerguntasPdf.MontarPedido("Pedido salvo", acao, "Técnico", "Somente seleção", [regiao], new { });
        Assert.Contains("número de espelhos × altura", Pedido(escada));
        Assert.DoesNotContain("espelhos", Pedido(rampa));
        Assert.EndsWith("Pedido do analista: Pedido salvo", Pedido(escada).TrimEnd());
    }

    [Fact]
    public void Extrair_tabelas_nao_contradiz_o_formato_do_pedido()
    {
        var acao = new AcaoPdf("Edificação", "Representação", "Extrair tabelas na lateral");
        var pedido = PerguntasPdf.MontarPedido(PerguntasPdf.Criar(acao), acao, "Técnico", "Automático", [], new { });
        Assert.Contains("formato tabular", pedido);
        Assert.Contains("uma linha por registro", pedido);
        Assert.DoesNotContain("Evite tabelas", pedido);
    }

    [Fact]
    public void Toda_calculadora_do_catalogo_aceita_os_campos_indicados()
    {
        foreach (var acao in CatalogoPdf.Acoes.Values.Where(a => a.Grupo == "Calculadora"))
        {
            var campos = CalculadoraPdf.Campos(acao.Nome);
            Assert.NotEmpty(campos);
            Assert.NotEmpty(CalculadoraPdf.Calcular(acao.Nome, campos.Select(_ => 1d).ToArray()));
        }
    }

    [Theory]
    [InlineData("Rampa", 0.5, 10, "5,00%")]
    [InlineData("Escada", 29, 17, "63,00 cm")]
    [InlineData("Ocupação", 25, 200, "12,50%")]
    [InlineData("Aproveitamento", 450, 300, "1,50")]
    [InlineData("Permeabilidade", 45, 300, "15,00%")]
    [InlineData("Iluminação", 2, 10, "20,00%")]
    [InlineData("Ventilação", 1, 10, "10,00%")]
    [InlineData("Escala", 4, 50, "2,00 m")]
    [InlineData("Áreas", 2.5, 4, "10,00 m²")]
    [InlineData("Desnível", 0.2, -0.5, "-0,70 m")]
    [InlineData("Vagas", 101, 25, "para cima, 5.")]
    [InlineData("Vagas", 0.14, 0.01, "para cima, 14.")]
    public void Calcula_em_portugues(string nome, double a, double b, string resultado) =>
        Assert.EndsWith(resultado, CalculadoraPdf.Calcular(nome, [a, b]));

    [Fact]
    public void Converte_unidades_e_recusa_entradas_invalidas()
    {
        Assert.Equal("1,25 m = 125,00 cm = 1.250,00 mm", CalculadoraPdf.Calcular("Unidades", [1.25]));
        Assert.Throws<ArgumentException>(() => CalculadoraPdf.Calcular("Áreas", [2]));
        Assert.Throws<ArgumentException>(() => CalculadoraPdf.Calcular("Rampa", [double.NaN, 5]));
        Assert.Throws<ArgumentException>(() => CalculadoraPdf.Calcular("Unidades", [double.PositiveInfinity]));
        foreach (var nome in new[] { "Rampa", "Aproveitamento", "Permeabilidade", "Ocupação", "Iluminação", "Ventilação", "Escala", "Vagas" })
        {
            Assert.Throws<ArgumentException>(() => CalculadoraPdf.Calcular(nome, [1, 0]));
            Assert.Throws<ArgumentException>(() => CalculadoraPdf.Calcular(nome, [1, -2]));
        }
    }
}
