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
