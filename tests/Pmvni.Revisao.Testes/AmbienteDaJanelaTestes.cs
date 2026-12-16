using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Os textos da janela do ambiente (docs/esbocos-janela/3-ambiente.png): ambientes iguais e piso, o tipo da esquadria em menu
/// mais descrição, as medidas das caixas, o chip do resultado (sobra/falta, veredito manual) e a frase "pelo cálculo".</summary>
public class AmbienteDaJanelaTestes
{
    [Fact]
    public void le_ambientes_iguais_e_piso()
    {
        Assert.Equal(new IguaisEPiso(8, 8.00m), AmbienteDaJanela.LerIguais("8 ambientes · piso 8,00 m²"));
        Assert.Equal(new IguaisEPiso(1, 3.5m), AmbienteDaJanela.LerIguais("1 ambiente · piso 3,50 m²"));
        Assert.Equal(new IguaisEPiso(null, 12.00m), AmbienteDaJanela.LerIguais("piso 12,00 m²"));
        Assert.Equal(new IguaisEPiso(2, 8m), AmbienteDaJanela.LerIguais("2 ambientes · piso 8 m²"));
        Assert.Null(AmbienteDaJanela.LerIguais("Pavimento tipo"));
        Assert.Null(AmbienteDaJanela.LerIguais(null));
    }

    [Fact]
    public void reescreve_ambientes_iguais_e_piso_mantendo_o_resto()
    {
        Assert.Equal("3 ambientes · piso 12,00 m²", AmbienteDaJanela.TextoDosIguais("8 ambientes · piso 8,00 m²", 3, 12m));
        Assert.Equal("1 ambiente · piso 8,00 m²", AmbienteDaJanela.TextoDosIguais("8 ambientes · piso 8,00 m²", 1, 8m));
        Assert.Equal("2 ambientes · piso 3,50 m²", AmbienteDaJanela.TextoDosIguais("1 ambiente · piso 3,50 m²", 2, 3.5m));
        Assert.Equal("piso 1.234,50 m² (térreo)", AmbienteDaJanela.TextoDosIguais("piso 12,00 m² (térreo)", null, 1234.5m));
        // Sem mudança: o texto gravado volta igual (nada fica pendente).
        Assert.Equal("8 ambientes · piso 8,00 m²", AmbienteDaJanela.TextoDosIguais("8 ambientes · piso 8,00 m²", 8, 8m));
    }

    [Fact]
    public void piso_novo_entra_na_conta_do_minimo()
    {
        Assert.Equal("12,00 ÷ 5 = 2,40 m²", AmbienteDaJanela.MinimoComPiso("8,00 ÷ 5 = 1,60 m²", 12m));
        Assert.Null(AmbienteDaJanela.MinimoComPiso("mínimo 0,25 m²", 12m));
        Assert.Equal("12,00 ÷ 5 = 2,40 m²", AmbienteDaJanela.MinimoQueAcompanha("8,00 ÷ 5 = 1,60 m²", 8m, 12m));
        Assert.Null(AmbienteDaJanela.MinimoQueAcompanha("8,00 ÷ 5 = 1,60 m²", 8m, 8m));     // o piso não mudou
        Assert.Null(AmbienteDaJanela.MinimoQueAcompanha("17,00 ÷ 5 = 3,40 m²", 8m, 12m));  // a conta usa outro piso
        Assert.Null(AmbienteDaJanela.MinimoQueAcompanha("mínimo 0,25 m²", 8m, 12m));
    }

    [Theory]
    [InlineData("J1", "Janela de correr", CategoriaEsquadria.Janela, "de correr")]
    [InlineData("P1", "Porta", CategoriaEsquadria.Porta, "")]
    [InlineData("J4", "Basculante", CategoriaEsquadria.Janela, "Basculante")]
    [InlineData("V1", "Vão livre", CategoriaEsquadria.Outro, "Vão livre")]
    [InlineData("P2", "porta de armário (fora da soma)", CategoriaEsquadria.Porta, "de armário (fora da soma)")]
    public void tipo_vira_menu_e_descricao(string codigo, string tipo, CategoriaEsquadria categoria, string descricao)
    {
        Assert.Equal((categoria, descricao), AmbienteDaJanela.PartesDoTipo(codigo, tipo));
    }

    [Fact]
    public void tipo_composto_do_menu_e_da_descricao()
    {
        Assert.Equal("Janela de correr", AmbienteDaJanela.ComporTipo("Janela de correr", "J1", CategoriaEsquadria.Janela, "de correr"));
        Assert.Equal("Porta de correr", AmbienteDaJanela.ComporTipo("Janela de correr", "J1", CategoriaEsquadria.Porta, "de correr"));
        Assert.Equal("Porta", AmbienteDaJanela.ComporTipo("Janela", "J1", CategoriaEsquadria.Porta, ""));
        Assert.Equal("Vão livre", AmbienteDaJanela.ComporTipo("Janela", "J1", CategoriaEsquadria.Outro, "Vão livre"));
        // As mesmas partes do gravado: o gravado volta igual (mesmo quando não começa pela palavra do menu).
        Assert.Equal("Basculante", AmbienteDaJanela.ComporTipo("Basculante", "J4", CategoriaEsquadria.Janela, "Basculante"));
        Assert.Equal("Vão", AmbienteDaJanela.ComporTipo("Janela", "J1", CategoriaEsquadria.Outro, ""));
    }

    [Fact]
    public void medidas_das_caixas_mantem_o_gravado_quando_nao_mudam()
    {
        Assert.Equal("1.96 × 1.26 m", AmbienteDaJanela.TextoDasMedidas("1.96 × 1.26 m", 1.96m, 1.26m));
        Assert.Equal("80x210cm", AmbienteDaJanela.TextoDasMedidas("80x210cm", 0.8m, 2.1m));
        Assert.Equal("2,00 × 1,70 m", AmbienteDaJanela.TextoDasMedidas("1.96 × 1.26 m", 2m, 1.7m));
    }

    static ContaAmbiente Conta(decimal? total, decimal? minimo) => new([], total, minimo is null ? null : 12m, minimo is null ? null : 5m, minimo);

    [Fact]
    public void chip_do_resultado_diz_a_sobra_ou_a_falta()
    {
        Assert.Equal(new ChipDeVeredito("2,40 m² · sobra 2,68", TomDoChip.Atende, false), AmbienteDaJanela.ChipDoResultado(Conta(5.08m, 2.4m), null));
        Assert.Equal(new ChipDeVeredito("2,40 m² · no limite", TomDoChip.Atende, false), AmbienteDaJanela.ChipDoResultado(Conta(2.4m, 2.4m), null));
        Assert.Equal(new ChipDeVeredito("2,40 m² · falta 0,20", TomDoChip.NaoAtende, false), AmbienteDaJanela.ChipDoResultado(Conta(2.2m, 2.4m), null));
        Assert.Equal(TomDoChip.Difere, AmbienteDaJanela.ChipDoResultado(Conta(2.2m, null), null)!.Tom);
        Assert.Null(AmbienteDaJanela.ChipDoResultado(null, null));
        Assert.Equal("vão total 5,08 m²", AmbienteDaJanela.TextoDoTotal(Conta(5.08m, 2.4m)));
        Assert.Equal("vão total —", AmbienteDaJanela.TextoDoTotal(Conta(null, 2.4m)));
    }

    [Fact]
    public void chip_do_resultado_com_veredito_manual()
    {
        var chip = AmbienteDaJanela.ChipDoResultado(Conta(2.2m, 2.4m), Pmvni.Revisao.Veredito.Aceitar);
        Assert.Equal(new ChipDeVeredito("aceito: 2,40 m² · falta 0,20", TomDoChip.Atende, true), chip);
        Assert.False(AmbienteDaJanela.ChipDoResultado(Conta(2.2m, 2.4m), Pmvni.Revisao.Veredito.Automatico)!.Manual);
    }

    [Fact]
    public void frase_pelo_calculo()
    {
        Assert.Equal("pelo cálculo: atende (sobra 2,68 m²)", AmbienteDaJanela.PeloCalculo(Conta(5.08m, 2.4m)));
        Assert.Equal("pelo cálculo: não atende (falta 0,20 m²)", AmbienteDaJanela.PeloCalculo(Conta(2.2m, 2.4m)));
        Assert.Equal("pelo cálculo: falta comprovar", AmbienteDaJanela.PeloCalculo(Conta(2.2m, null)));
        Assert.Null(AmbienteDaJanela.PeloCalculo(null));
    }

    [Fact]
    public void orientacoes_do_ambiente()
    {
        Assert.StartsWith("Indicar o nome usado no projeto", OrientacaoDosCampos.Para("nome", "ambientes/01"));
        Assert.StartsWith("Informar quantos ambientes são iguais e a área de piso de um deles, em m²", OrientacaoDosCampos.Para("detalhes/0", "ambientes/01"));
        Assert.StartsWith("Indicar a lei e o artigo que definem a fração usada no cálculo", OrientacaoDosCampos.Para("minimo/1/texto", "ambientes/01"));
        Assert.StartsWith("Explicar por que o vão está sem área", OrientacaoDosCampos.Para("vaos/0/sem_area", "ambientes/01"));
        Assert.StartsWith("Informar a largura e a altura em metros, escolher janela ou porta e descrever a abertura", OrientacaoDosCampos.DoAmbiente("vao"));
        Assert.StartsWith("Dividir a área do piso pelo valor indicado na tabela (5 para quartos e salas, 8 para banheiros)", OrientacaoDosCampos.DoAmbiente("minimo"));
        Assert.StartsWith("Conferir a soma das áreas das esquadrias marcadas", OrientacaoDosCampos.DoAmbiente("resultado"));
        // Num índice e num item, nada muda.
        Assert.Equal("Indicar o nome do índice como deve aparecer na tabela.", OrientacaoDosCampos.Para("nome", "indices/01"));
    }
}
