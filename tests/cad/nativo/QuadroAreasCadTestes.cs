using Xunit;

namespace Pmvni.App.Cad;

public sealed class QuadroAreasCadTestes
{
    [Theory]
    [InlineData("Área impermeável 15,50 m²", "outra", 15.5)]
    [InlineData("ÁREA NÃO PERMEÁVEL 18,00 m²", "outra", 18)]
    [InlineData("Área não computável do pavimento 50,25 m²", "outra", 50.25)]
    [InlineData("Área permeável 10 m²", "permeavel", 10)]
    [InlineData("Área computável 1.080,30 m²", "computavel", 1080.30)]
    [InlineData("Área do 2º pavimento 20m2", "pavimento", 20)]
    [InlineData("Área do terreno 1.000 m²", "terreno", 1000)]
    [InlineData("Área do terreno (m2) 1.000", "terreno", 1000)]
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
    [InlineData("Área do terreno -12,50 m²")]
    public void NaoAssumeUnidadeErradaOuAmbigua(string texto)
    {
        var normal = ConferenciaAutomaticaCad.Normal(texto);
        var tipo = ConferenciaAutomaticaCad.RotuloDeArea(normal);
        Assert.NotNull(tipo);
        Assert.Null(ConferenciaAutomaticaCad.NumeroDaArea(normal, tipo.Indice));
    }
}
