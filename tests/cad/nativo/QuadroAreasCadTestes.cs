using Xunit;

namespace Pmvni.App.Cad;

public sealed class QuadroAreasCadTestes
{
    [Fact]
    public void normalizacao_preserva_indices_acentos_compostos_e_pares_substitutos()
    {
        const string texto = "Projeção 1.236,04 m² — PAÇO ☑ 🏠, ação Á À ê Ó ú Ç Ö ß";
        var normal = ConferenciaAutomaticaCad.Normal(texto);
        Assert.Equal(texto.Length, normal.Length);
        Assert.Equal("PROJECAO 1.236,04 M² — PAÇO ☑ 🏠, ACAO A A E O U C O ß", normal);
        Assert.Equal("\ud83dÁ".Length, ConferenciaAutomaticaCad.Normal("\ud83dÁ").Length);
    }

    [Theory]
    [InlineData("Área impermeável 15,50 m²", "outra", 15.5)]
    [InlineData("ÁREA NÃO PERMEÁVEL 18,00 m²", "outra", 18)]
    [InlineData("Área não computável do pavimento 50,25 m²", "outra", 50.25)]
    [InlineData("Área permeável 10 m²", "permeavel", 10)]
    [InlineData("Área permeável do terreno 36,50 m²", "permeavel", 36.5)]
    [InlineData("Área de projeção no lote 125 m²", "projecao", 125)]
    [InlineData("Área computável do lote 530 m²", "computavel", 530)]
    [InlineData("Área total construída no terreno 350 m²", "construida", 350)]
    [InlineData("Área total do lote 300 m²", "terreno", 300)]
    [InlineData("Área permeável prevista 25 m²", "permeavel", 25)]
    [InlineData("Área computável 1.080,30 m²", "computavel", 1080.30)]
    [InlineData("Área do 2º pavimento 20m2", "pavimento", 20)]
    [InlineData("Área do terreno 1.000 m²", "terreno", 1000)]
    [InlineData("Área do terreno (m2) 1.000", "terreno", 1000)]
    [InlineData("Área do terreno: 1 234,56 m²", "terreno", 1234.56)]
    [InlineData("ÁREA TOTAL 2 120,00 m2", "construida", 2120)]
    [InlineData("Área do pavimento 2 120,00 m²", "pavimento", 120)]
    [InlineData("C.A. = 1,8", "ca", 1.8)]
    [InlineData("T.O. = 20%", "to", 20)]
    [InlineData("Taxa de permeabilidade = 5,75 %", "tp", 5.75)]
    public void InterpretaARotulagemDaArea(string texto, string chave, double esperado)
    {
        var normal = ConferenciaAutomaticaCad.Normal(texto);
        var tipo = ConferenciaAutomaticaCad.RotuloDeArea(normal);
        Assert.NotNull(tipo);
        Assert.Equal(chave, tipo.Chave);
        Assert.Equal(esperado, ConferenciaAutomaticaCad.NumeroDaArea(normal, tipo.Indice));
    }

    [Theory]
    [InlineData("Taxa de ocupação 45 m²")]
    [InlineData("Área do 2º pavimento")]
    [InlineData("Área do terreno 20%")]
    [InlineData("Área do terreno 80 m² ou 120 m²")]
    [InlineData("Área do terreno 45 m")]
    [InlineData("Área do terreno 900 cm²")]
    [InlineData("Área do terreno 40 dm²")]
    [InlineData("Área do terreno 4.250,00 hectares")]
    [InlineData("Área do terreno (cm²) 900")]
    [InlineData("Área de projeção mínima exigida 90 m²")]
    [InlineData("Área permeável mínima de 15 m²")]
    [InlineData("T.O. máx. permitida 75%")]
    [InlineData("Taxa de permeabilidade ≥ 20%")]
    [InlineData("C.A. limite 1,80")]
    [InlineData("Área do terreno 450 / 2 m²")]
    [InlineData("Área de projeção 350 m² x 2")]
    [InlineData("Área do terreno − 110 m²")]
    [InlineData("Área de projeção: - 36 m²")]
    [InlineData("Área do terreno 120 m² a 125")]
    [InlineData("Área do terreno -12,50 m²")]
    [InlineData("Área total 3 × 150,00 m²")]
    [InlineData("Área total 1,5 x 80m2")]
    [InlineData("Área do terreno 50 + 120 m²")]
    [InlineData("Área do terreno 50-120 m²")]
    [InlineData("Área do terreno 1.45.50 m²")]
    [InlineData("Área do terreno 100,5.0 m²")]
    public void NaoAssumeUnidadeErradaOuAmbigua(string texto)
    {
        var normal = ConferenciaAutomaticaCad.Normal(texto);
        var tipo = ConferenciaAutomaticaCad.RotuloDeArea(normal);
        Assert.NotNull(tipo);
        Assert.Null(ConferenciaAutomaticaCad.NumeroDaArea(normal, tipo.Indice));
    }

    [Theory]
    [InlineData("Área do terreno (m2)", true)]
    [InlineData("Área do 2º pavimento", true)]
    [InlineData("Área de projeção 2 × 100 m²", false)]
    [InlineData("Área do terreno 80 m² ou 120 m²", false)]
    [InlineData("Área do terreno 15 m", false)]
    [InlineData("Área permeável mínima", false)]
    [InlineData("Taxa de ocupação permitida", false)]
    [InlineData("Área de projeção (dm²)", false)]
    [InlineData("Área computável (m²)", true)]
    public void BuscaValorNaCelulaVizinhaApenasParaRotuloSemMedida(string texto, bool esperado) =>
        Assert.Equal(esperado, ConferenciaAutomaticaCad.RotuloSemMedida(ConferenciaAutomaticaCad.Normal(texto)));

    [Fact]
    public void TaxaSemPorcentagemNaoEntraComoValorDeclarado()
    {
        static double? Ler(string texto)
        {
            var normal = ConferenciaAutomaticaCad.Normal(texto);
            var tipo = ConferenciaAutomaticaCad.RotuloDeArea(normal)!;
            return ConferenciaAutomaticaCad.SemTaxaAmbigua(tipo, ConferenciaAutomaticaCad.NumeroDaArea(normal, tipo.Indice), texto);
        }
        Assert.Null(Ler("T.O. = 0,20"));
        Assert.Null(Ler("Taxa de permeabilidade 0,15"));
        Assert.Equal(15, Ler("T.P. = 15%"));
        Assert.Equal(0.5, Ler("T.O. = 0,5 %"));
        Assert.Equal(45, Ler("T.O. = 45"));
        Assert.Equal(0.8, Ler("C.A. = 0,8"));
        Assert.Null(Ler("C.A. = 80%"));
    }
}
