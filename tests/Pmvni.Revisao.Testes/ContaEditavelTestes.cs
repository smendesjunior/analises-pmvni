using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Conta editável do índice (janela do grupo, fases 2 e 3): ida e volta do texto "Cálculo / descrição" e do limite.</summary>
public class ContaEditavelTestes
{
    const string Conta = "44.474,88 m² ÷ 44.998,00 m² × 100 = 98,8%";

    [Fact]
    public void IdaEVoltaSemMudarNadaDevolveOMesmoTexto()
    {
        var c = ContaEditavel.De(Conta);
        Assert.NotNull(c);
        Assert.Equal(Conta, c!.Texto(Conta));
    }

    [Fact]
    public void TrocarOANumeradorMantemMilharEUnidadesERefazOResultado()
    {
        var c = ContaEditavel.De(Conta)!;
        Assert.Equal(44474.88m, c.A);
        Assert.Equal("m²", c.UnidadeA);
        Assert.Equal(OperadorConta.Divisao, c.Operador);
        Assert.True(c.VezesCem);
        var novo = (c with { A = 40000m }).Texto(Conta);
        Assert.Equal("40.000,00 m² ÷ 44.998,00 m² × 100 = 88,9%", novo);
    }

    [Fact]
    public void Multiplicacao()
    {
        var c = ContaEditavel.De("12,50 m² × 3,00 m² = 37,50");
        Assert.NotNull(c);
        Assert.Equal(OperadorConta.Multiplicacao, c!.Operador);
        Assert.False(c.VezesCem);
        Assert.Equal(37.5m, c.Resultado);
        Assert.Equal("10,00 m² × 3,00 m² = 30,00", (c with { A = 10m }).Texto("12,50 m² × 3,00 m² = 37,50"));
    }

    [Fact]
    public void DivisaoVezesCemNaoViraMultiplicacao()
    {
        var c = ContaIndice.Ler("126,40 ÷ 360,00 × 100 = 35,1%");
        Assert.Equal(OperadorConta.Divisao, c!.Operador);
        Assert.True(c.Percentual);
        Assert.Null(ContaIndice.Ler("126,40 ÷ 360,00 × 2 = 0,70"));
    }

    [Fact]
    public void ContaSemUnidadeContinuaSemUnidade()
    {
        var original = "126,40 ÷ 360,00 × 100 = 35,1%";
        var c = ContaEditavel.De(original)!;
        Assert.Equal("", c.UnidadeA);
        Assert.Equal("", c.UnidadeB);
        Assert.Equal("126,40 ÷ 360,00 × 100 = 35,1%", c.Texto(original));
        Assert.Equal("180,00 ÷ 360,00 × 100 = 50,0%", (c with { A = 180m }).Texto(original));
    }

    [Fact]
    public void CoeficienteSemPorcento()
    {
        var original = "162,00 ÷ 360,00 = 0,45";
        var c = ContaEditavel.De(original)!;
        Assert.False(c.VezesCem);
        Assert.Equal(0.45m, c.Resultado);
        Assert.Equal("180,00 ÷ 360,00 = 0,50", (c with { A = 180m }).Texto(original));
    }

    [Fact]
    public void PreservaPrefixoESufixo()
    {
        var original = "Área permeável: 126,40 ÷ 360,00 × 100 = 35,1% (conforme o projeto).";
        var c = ContaEditavel.De(original)!;
        Assert.Equal("Área permeável: 180,00 ÷ 360,00 × 100 = 50,0% (conforme o projeto).", (c with { A = 180m }).Texto(original));
    }

    [Fact]
    public void SemContaDevolveNull()
    {
        Assert.Null(ContaEditavel.De(null));
        Assert.Null(ContaEditavel.De(""));
        Assert.Null(ContaEditavel.De("conforme o projeto"));
        Assert.Null(ContaEditavel.De("10% informado no projeto"));
    }

    [Theory]
    [InlineData("mínimo de 10%", SentidoDoLimite.NoMinimo, 10, "%", "≥ 10%")]
    [InlineData("≤ 60 %", SentidoDoLimite.NoMaximo, 60, "%", "≤ 60%")]
    [InlineData("até 2 pavimentos", SentidoDoLimite.NoMaximo, 2, "pav", "≤ 2 pav")]
    [InlineData("≥ 3,00 m", SentidoDoLimite.NoMinimo, 3, "m", "≥ 3,00 m")]
    public void LimiteLeEEscreve(string texto, SentidoDoLimite sentido, int valor, string unidade, string escrito)
    {
        var l = LimiteEditavel.De(texto);
        Assert.NotNull(l);
        Assert.Equal(sentido, l!.Comparacao);
        Assert.Equal((decimal)valor, l.Valor);
        Assert.Equal(unidade, l.Unidade);
        Assert.Equal(escrito, l.Texto());
    }

    [Fact]
    public void LimiteSemNumeroOuFaixaDevolveNull()
    {
        Assert.Null(LimiteEditavel.De("conforme a zona"));
        Assert.Null(LimiteEditavel.De("entre 1,50 e 3,00 m"));
        Assert.Null(LimiteEditavel.De(null));
    }

    [Fact]
    public void MilharSemUnidadeEComUnidadeContinuamIguaisAoEditar()
    {
        var sem = "44.474,88 ÷ 44.998,00 × 100 = 98,8%";
        var c = ContaEditavel.De(sem)!;
        Assert.Equal("", c.UnidadeA);
        Assert.Equal(sem, c.Texto(sem));
        Assert.Equal("40.000,00 ÷ 44.998,00 × 100 = 88,9%", (c with { A = 40000m }).Texto(sem));
        var com = "44.474,88 m² ÷ 44.998,00 m² × 100 = 98,8%";
        var d = ContaEditavel.De(com)!;
        Assert.Equal("44.474,88 m² ÷ 50.000,00 m² × 100 = 88,9%", (d with { B = 50000m }).Texto(com));
    }

    [Theory]
    [InlineData("126,40 m2 ÷ 360,00 m2 × 100 = 35,1%", "180,00 m2 ÷ 360,00 m2 × 100 = 50,0%")]
    [InlineData("126,40÷360,00×100=35,1%", "180,00÷360,00×100=50,0%")]
    [InlineData("126,40 ÷ 360,00 = 35,1%", "180,00 ÷ 360,00 = 50,0%")]
    [InlineData("126,40 ÷ 360,00 x 100 = 35,1 %", "180,00 ÷ 360,00 x 100 = 50,0 %")]
    [InlineData("Taxa: 126,40m² / 360,00m² * 100 = 35,1% (projeto)", "Taxa: 180,00m² / 360,00m² * 100 = 50,0% (projeto)")]
    public void TrocarUmNumeroMantemORestoDoTextoComoEstava(string original, string esperado)
    {
        var c = ContaEditavel.De(original)!;
        Assert.Equal(esperado, (c with { A = 180m }).Texto(original));
    }

    [Fact]
    public void TrocarODivisorMantemONumeradorComoEstava()
    {
        var original = "126,4 m2 ÷ 360 m2 = 35,1%";
        var c = ContaEditavel.De(original)!;
        Assert.Equal("126,4 m2 ÷ 400,00 m2 = 31,6%", (c with { B = 400m }).Texto(original));
    }

    [Fact]
    public void TrocarOOperadorReescreveAConta()
    {
        var original = "12,50 m2 ÷ 3,00 m2 = 4,17";
        var c = ContaEditavel.De(original)!;
        Assert.Equal("12,50 m² × 3,00 m² = 37,50", (c with { Operador = OperadorConta.Multiplicacao }).Texto(original));
    }
}
