using System.Text.Json.Nodes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class PrecisaoIndicesTestes
{
    [Theory]
    [InlineData("3,75 metros quadrados", "m²")]
    [InlineData("3,75 METROS CÚBICOS", "m³")]
    [InlineData("3,75 m3", "m³")]
    [InlineData("3,75 metro", "m")]
    [InlineData("pé-direito 3,75 m", "m")]
    public void Unidade_por_extenso_ou_com_algarismo_sem_sobrescrito_preserva_a_dimensao(string texto, string unidade)
    {
        Assert.Equal(new Medida(3.75m, unidade, 2), RecalculoLinha.LerMedida(texto));
    }

    [Fact]
    public void Nao_compara_area_ou_volume_com_comprimento_nem_muda_a_dimensao_ao_editar()
    {
        Assert.Null(VereditoDaLinha.DoLimite(null, "3,00 metros quadrados", "≥ 2 metros", null));
        Assert.Null(VereditoDaLinha.DoLimite(null, "3,00 metros cúbicos", "≥ 2 metros quadrados", null));
        Assert.Equal("≥ 4 metros cúbicos", VereditoDaLinha.TextoDoLimite("≥ 3 metros cúbicos",
            new LimiteEditavel(SentidoDoLimite.NoMinimo, 4m, "m³")));
        Assert.Equal("2,75 m", VereditoDaLinha.TrocarValor("−1,25 m", 2.75m, 2));
    }

    [Fact]
    public void Numero_menor_que_a_precisao_ou_com_digitos_descartados_nao_vira_zero_nem_valor_aproximado()
    {
        Assert.Null(RecalculoLinha.LerNumero("0," + new string('0', 28) + "1"));
        Assert.Null(RecalculoLinha.LerNumero("79228162514264337593543950335,1"));
        Assert.Equal((decimal.MaxValue, 0), RecalculoLinha.LerNumero("79228162514264337593543950335"));
    }

    [Theory]
    [InlineData("299 cm", "≥ 3 m", "2,99 ≥ 3 · não atende")]
    [InlineData("2.999 mm", "≥ 3,00 m", "2,999 ≥ 3,00 · não atende")]
    [InlineData("1,25 m", "≤ 120 cm", "125 ≤ 120 · não atende")]
    [InlineData("300 cm", "entre 2 m e 4 m", "3 entre 2 e 4 · atende")]
    public void Janela_mostra_os_dois_numeros_na_mesma_unidade(string projeto, string limite, string esperado)
    {
        Assert.Equal(esperado, VereditoDaLinha.DoLimite(null, projeto, limite, null)?.Texto);
    }

    [Theory]
    [InlineData("60,04 ÷ 100 × 100 = 60,0%", "≤ 60%", "60,04 ≤ 60 · não atende")]
    [InlineData("14,99 ÷ 100 × 100 = 15,0%", "≥ 15%", "14,99 ≥ 15 · não atende")]
    [InlineData("3,001 ÷ 1 = 3,00", "> 3", "3,001 > 3 · atende")]
    [InlineData("2,999 ÷ 1 = 3,00", "< 3", "2,999 < 3 · atende")]
    public void Janela_nao_arredonda_para_o_outro_lado_do_limite(string conta, string limite, string esperado)
    {
        Assert.Equal(esperado, VereditoDaLinha.DoLimite(conta, null, limite, null)?.Texto);
    }

    [Theory]
    [InlineData("-12 ÷ 24 × 100 = 50%")]
    [InlineData("−12 × 3 = 36")]
    [InlineData("300 + 100 ÷ 50 = 8")]
    [InlineData("300 ÷ 100 ÷ 3 = 1")]
    [InlineData("20 × 2 ÷ 40 × 100 = 100%")]
    [InlineData("20 ÷ 40 = 0,50; 5 × 2 = 10")]
    [InlineData("1,,5 ÷ 5 = 0,30")]
    [InlineData("20 ÷ 40 = 0,,5")]
    [InlineData("20 ÷ 40 = 0,50 × 2")]
    public void Nao_transforma_um_pedaco_da_expressao_em_conta_positiva(string conta)
    {
        Assert.Null(ContaIndice.Ler(conta));
        Assert.Null(VereditoDaLinha.DoLimite(conta, null, "≤ 100%", null));
    }

    [Theory]
    [InlineData(",5 m")]
    [InlineData(".5 m")]
    [InlineData("> 2 m")]
    [InlineData("≥ 3,00 m")]
    [InlineData("±2 m")]
    [InlineData("− 1 m")]
    public void Nao_confunde_valor_incompleto_ou_desigualdade_com_medida_exata(string texto)
    {
        Assert.Null(RecalculoLinha.LerMedida(texto));
    }

    [Fact]
    public void Menos_tipografico_e_negativo_como_o_menos_do_teclado()
    {
        Assert.Equal(new Medida(-1.25m, "m", 2), RecalculoLinha.LerMedida("−1,25 m"));
        Assert.Equal(RecalculoLinha.LerCriterio("≥ -1,25 m"), RecalculoLinha.LerCriterio("≥ −1,25 m"));
    }

    [Fact]
    public void Diferenca_positiva_muito_pequena_nao_aparece_como_zero()
    {
        var limite = RecalculoLinha.LerCriterio("≤ 1%")!;
        var comparacao = RecalculoLinha.Comparar(new Medida(1.000000000001m, "%", 2), limite);
        Assert.Equal((false, "Excede em 0,000000000001%."), comparacao);
    }

    [Fact]
    public void Conversao_fora_de_decimal_nao_derruba_a_janela()
    {
        Assert.Null(VereditoDaLinha.DoLimite(null, "79228162514264337593543950335 m", "≥ 3 mm", null));
        Assert.Null(VereditoDaLinha.DoLimite(null, "-79228162514264337593543950335 m", "≥ 3 m", null));
    }

    static JsonObject Anexo() => JsonNode.Parse("""
        {"zonas":{"ZT-1":{"to_max":{"valor":60.005},"tp_min":{"valor":15.004},"ca_max":{"valor":1.125}}}}
        """)!.AsObject();

    [Fact]
    public void Limite_e_comparacao_levam_todas_as_casas_informadas()
    {
        var dados = JsonNode.Parse("""{"area_terreno":100,"area_projecao":60.007,"area_permeavel":15.002,"area_computavel":112.6}""")!.AsObject();
        var indices = RecalculoIndices.Calcular(Anexo(), "ZT1", dados);
        Assert.Equal(["≤ 60,005%", "≤ 1,125", "≥ 15,004%"], indices.Select(i => i.Limite));
        Assert.All(indices, i => Assert.Equal("NAO_ATENDE", i.Situacao));
    }

    [Fact]
    public void Numeros_montados_no_editor_dao_a_mesma_resposta_que_json_lido_do_disco()
    {
        var dados = new JsonObject { ["area_terreno"] = 100, ["area_projecao"] = 60L, ["area_permeavel"] = 20d,
            ["area_computavel"] = 112.5m };
        var doDisco = RecalculoIndices.Calcular(Anexo(), "ZT1", JsonNode.Parse(dados.ToJsonString())!.AsObject());
        Assert.Equal(doDisco, RecalculoIndices.Calcular(Anexo(), "ZT1", dados));
        dados["area_terreno"] = "100";
        Assert.Throws<ArgumentException>(() => RecalculoIndices.Calcular(Anexo(), "ZT1", dados));
    }
}
