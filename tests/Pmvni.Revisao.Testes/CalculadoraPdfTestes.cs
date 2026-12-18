using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class CalculadoraPdfTestes
{
    [Theory]
    [InlineData("Rampa", "Projeção horizontal: 12,00 m\nI=7,5%\nDesnível 60 cm", .6, 12, "5,00%")]
    [InlineData("Escada", "ESPELHO = 170mm   Piso (cm) 29", 29, 17, "63,00 cm")]
    [InlineData("Ocupação", "Lote: 1.250,00 m²  Área construída: 900m²  Área de projeção = 375 m2", 375, 1250, "30,00%")]
    [InlineData("Aproveitamento", "Área do terreno (m²)\n300,00\nNão computável 100m²\nÁrea computável 450 m²", 450, 300, "1,50")]
    [InlineData("Permeabilidade", "Área do lote 500m² Área impermeável 400 m²\nPermeável 100 m²", 100, 500, "20,00%")]
    [InlineData("Iluminação", "Área de iluminação: 15.000,00 cm² Área do piso: 10m²", 1.5, 10, "15,00%")]
    [InlineData("Ventilação", "Área do ambiente = 10 m² Ventilação efetiva 0.75 m2", .75, 10, "7,50%")]
    [InlineData("Escala", "Escala 1 : 50. Medida no papel: 40 mm", 4, 50, "2,00 m")]
    [InlineData("Áreas", "Sala 2,50 × 4,00 m", 2.5, 4, "10,00 m²")]
    [InlineData("Desnível", "Nível final −0,50m  Nível inicial +0,20 m", .2, -.5, "-0,70 m")]
    [InlineData("Vagas", "Área considerada 101m²\n1 vaga a cada 25 m²", 101, 25, "para cima, 5.")]
    public void Calcula_com_os_valores_da_selecao_em_ordem_de_campo(string nome, string texto, double a, double b, string resultado)
    {
        var dados = CalculadoraPdf.Detectar(nome, texto, out var fontes);
        Assert.Equal(new double?[] { a, b }, dados);
        Assert.All(fontes, f => { Assert.NotEmpty(f); Assert.Contains(f, texto.Replace('\n', ' ')); });
        Assert.EndsWith(resultado, CalculadoraPdf.Calcular(nome, dados.Select(d => d!.Value).ToArray()));
    }

    [Fact]
    public void Converte_somente_a_cota_linear_da_selecao()
    {
        var dados = CalculadoraPdf.Detectar("Unidades", "P1   1250 mm  área 2 m²", out var fontes);
        Assert.Equal(1.25, Assert.Single(dados));
        Assert.Equal("1250 mm", Assert.Single(fontes));
        Assert.Equal("1,25 m = 125,00 cm = 1.250,00 mm", CalculadoraPdf.Calcular("Unidades", [dados[0]!.Value]));
    }

    [Theory]
    [InlineData("1 234,56 m", 1234.56)]
    [InlineData("1 000 mm", 1)]
    [InlineData("1\u00a0000\u202f000 mm", 1000)]
    public void Preserva_todos_os_grupos_de_milhar_da_cota(string texto, double esperado)
    {
        var dados = CalculadoraPdf.Detectar("Unidades", texto, out var fontes);
        Assert.Equal(esperado, Assert.Single(dados));
        Assert.Equal(texto.Replace('\u00a0', ' ').Replace('\u202f', ' '), Assert.Single(fontes));
    }

    [Theory]
    [InlineData("Ocupação", "Terreno 1 250,00 m² Projeção 375 m²", 375, 1250)]
    [InlineData("Áreas", "1 250 × 2 000 mm", 1.25, 2)]
    [InlineData("Vagas", "Área considerada 2 500m² e 1 000 m²/vaga", 2500, 1000)]
    [InlineData("Rampa", "Nível de partida +1,10 m\nNível de chegada +0,50 m\nComprimento em planta 10m", .6, 10)]
    [InlineData("Rampa", "Desnível: 0,60 m\nProjeção horizontal 12,00 m", .6, 12)]
    [InlineData("Rampa", "Δh=60 cm\nComprimento horizontal: 1.200,00 cm", .6, 12)]
    [InlineData("Rampa", "Desnível total 0,60m\nProjeção em planta 12m", .6, 12)]
    [InlineData("Escada", "P=28cm E=17cm", 28, 17)]
    [InlineData("Escala", "Distância no papel (cm) 5   Esc. 1/100", 5, 100)]
    [InlineData("Desnível", "Cota inicial: -30 cm\n\nCota final: +0,00m", -.3, 0)]
    [InlineData("Desnível", "Nível inicial ± 0,00 m\nNível final + 0,60 m", 0, .6)]
    [InlineData("Desnível", "Cota de partida − 0,30m Cota de chegada ±0,00m", -.3, 0)]
    [InlineData("Ocupação", "Área de projeção (m ²) 90 m2\nTerreno (m²) 300 m^2", 90, 300)]
    [InlineData("Vagas", "Área por vaga 25 m²/vaga\nÁrea considerada 100 m²", 100, 25)]
    [InlineData("Vagas", "Área considerada 100m² – parâmetro: 25 m²/vaga", 100, 25)]
    [InlineData("Vagas", "1 vaga/25 m² • Área considerada 130 m²", 130, 25)]
    [InlineData("Áreas", "Comprimento = 3.2m Largura: 1200 mm", 1.2, 3.2)]
    [InlineData("Áreas", "250 cm x 3 m", 2.5, 3)]
    [InlineData("Ocupação", "Área do lote 300m²\n\nÁrea do lote 300m²\nProjeção 90 m²", 90, 300)]
    public void Reconhece_variantes_sem_depender_da_ordem_de_selecao(string nome, string texto, double a, double b) =>
        Assert.Equal(new double?[] { a, b }, CalculadoraPdf.Detectar(nome, texto));

    [Theory]
    [InlineData("Ocupação", "Terreno (m²) 1 25,00", null, null)]
    [InlineData("Áreas", "1 25 × 2 000 mm", null, null)]
    [InlineData("Vagas", "1 00 m²/vaga", null, null)]
    [InlineData("Ocupação", "Área construída 500m² Taxa de ocupação 45% Terreno 300m²", null, 300d)]
    [InlineData("Ocupação", "Área do lote 1.500 m²  Área de projeção 120m²", 120d, null)]
    [InlineData("Ocupação", "Área do lote 200m²\nÁrea do lote 230m² Área de projeção 100m²", 100d, null)]
    [InlineData("Aproveitamento", "ÁREA NÃO COMPUTÁVEL 11 m²\nÁrea construída 202 m²\nTerreno 300 m²", null, 300d)]
    [InlineData("Aproveitamento", "Área não-computável 40m²\nÁrea do terreno 250m²", null, 250d)]
    [InlineData("Permeabilidade", "Área mínima permeável 15m²\nTerreno 300m²", null, 300d)]
    [InlineData("Ocupação", "Área máxima de projeção 120 m² Terreno 200 m²", null, 200d)]
    [InlineData("Ocupação", "Área de projeção 100 m² Área mínima do lote 250 m²", 100d, null)]
    [InlineData("Iluminação", "Área mínima de iluminação 1,5m² Área de piso 10m²", null, 10d)]
    [InlineData("Permeabilidade", "Área permeável exigida 20 m². Área permeável 25 m² Terreno 200 m²", 25d, 200d)]
    [InlineData("Permeabilidade", "Área não–permeável 80 m² Terreno 100 m²", null, 100d)]
    [InlineData("Aproveitamento", "Área não‑computável 50m² Terreno 300m²", null, 300d)]
    [InlineData("Ocupação", "Área de projeção (m²) 100 ft² Terreno 300 m²", null, 300d)]
    [InlineData("Ocupação", "Área do lote 0m² Área de projeção 10m²", 10d, null)]
    [InlineData("Iluminação", "Iluminação -2 m² Área de piso 12m²", null, 12d)]
    [InlineData("Rampa", "Desnível (m) 55 cm² Projeção horizontal 0m", null, null)]
    [InlineData("Áreas", "Dimensões: 3 × 4 × 6 m", null, null)]
    [InlineData("Escala", "Folha 1: 50 cm x 70 cm", null, null)]
    [InlineData("Escala", "Escala 1:100/200", null, null)]
    [InlineData("Permeabilidade", "Área impermeável = 180 m² Terreno 200m²", null, 200d)]
    [InlineData("Ventilação", "Janela: 2 m² Ventilação: 1,2 m² Área de piso 20 m²", null, 20d)]
    [InlineData("Rampa", "Desnível 0,60 m\nComprimento inclinado: 10m", .6, null)]
    [InlineData("Rampa", "Desnível 0,60 m\nNível inicial 0,00m Nível final 0,70m Projeção horizontal 12,00m", null, 12d)]
    [InlineData("Rampa", "Desnível 30cm Desnível 40 cm\nProjeção horizontal 5 m", null, 5d)]
    [InlineData("Rampa", "Desnível\n\n0,60 m  Projeção horizontal 7 m²", null, null)]
    [InlineData("Escada", "15 degraus, espelho: 17, piso: 28", null, null)]
    [InlineData("Escada", "Piso 28%  Espelho 17m²", null, null)]
    [InlineData("Escala", "Escala 1:50 e 1:100\n altura 30 cm", null, null)]
    [InlineData("Áreas", "Projeto 2026\nEscala 1:50\n203,50m² 5,00m 3,00m", null, null)]
    [InlineData("Vagas", "Área considerada = 100 m² e 4 vagas", 100d, null)]
    [InlineData("Desnível", "Cota 0,50 m\nCota 0,70 m", null, null)]
    [InlineData("Desnível", "Nível inicial ± 0,60 m Nível final 1 m", null, 1d)]
    public void Nao_atribui_campo_sem_base_ou_com_valores_conflitantes(string nome, string texto, double? a, double? b)
    {
        var dados = CalculadoraPdf.Detectar(nome, texto, out var fontes);
        Assert.Equal(new[] { a, b }, dados);
        for (int i = 0; i < dados.Length; i++) Assert.Equal(dados[i] == null, fontes[i] == "");
    }

    [Theory]
    [InlineData("1 25,00 m")]
    [InlineData("1 234 56 mm")]
    [InlineData("3 x 4 m")]
    [InlineData("Vento 3 m/s")]
    [InlineData("50m ²")]
    [InlineData("50m 2")]
    [InlineData("5m² 7m2 2m³ 50%")]
    [InlineData("2m 5m")]
    [InlineData("1,25.3m")]
    [InlineData("Folha 5 de 8   Escala 1:100")]
    public void Nao_converte_uma_cota_ambigua(string texto) =>
        Assert.Null(Assert.Single(CalculadoraPdf.Detectar("Unidades", texto)));

    [Theory]
    [InlineData("1.250,30", 1250.30)]
    [InlineData("  1250.30  ", 1250.30)]
    [InlineData("0,001", .001)]
    [InlineData("−0,15", -.15)]
    [InlineData("+,5", .5)]
    public void Entrada_manual_aceita_decimal_e_milhar_brasileiro(string texto, double esperado)
    {
        Assert.True(CalculadoraPdf.TentarNumero(texto, out var numero));
        Assert.Equal(esperado, numero);
    }

    [Theory]
    [InlineData("1.23,4")]
    [InlineData("1,")]
    [InlineData("12,34,5")]
    [InlineData("12 m")]
    [InlineData("NaN")]
    [InlineData("1e-999")]
    [InlineData("")]
    public void Entrada_manual_rejeita_numero_invalido(string texto) =>
        Assert.False(CalculadoraPdf.TentarNumero(texto, out _));

    [Fact]
    public void Nao_exibe_divisao_aparente_por_zero_com_valores_pequenos() =>
        Assert.Contains("0,00001 ÷ 0,00002", CalculadoraPdf.Calcular("Permeabilidade", [.00001, .00002]));

    [Theory]
    [InlineData(0, 1, "0,00°", "0,00%")]
    [InlineData(.6, 12, "2,8624°", "5,00%")]
    [InlineData(1, 1, "45,00°", "100,00%")]
    public void Rampa_distingue_angulo_e_percentual(double desnivel, double projecao, string angulo, string percentual)
    {
        var resultado = CalculadoraPdf.Calcular("Rampa", [desnivel, projecao]);
        Assert.Contains(angulo, resultado);
        Assert.EndsWith(percentual, resultado);
    }
}
