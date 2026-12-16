using System.Text;
using Xunit;

namespace Pmvni.Acompanhamento.Testes;

public sealed class DeteccaoProcessoTestes
{
    [Theory]
    [InlineData("""{"candidate":{"InscImob":"01.01.118.0077.001"}}""", "01011180077001")]
    [InlineData("""{"inscricao":"01.01.118.0077"}""", "01011180077")]
    [InlineData("""{"lote_candidato":"01011180077"}""", "01011180077")]
    [InlineData("""{"inscricao_municipal":" 01 01 118 0077 001 "}""", "01011180077001")]
    [InlineData("""{"inscricao":"0201041118001"}""", "02010410118001")]
    [InlineData("""{"inscricao":"010201400218001"}""", "01020140218001")]
    [InlineData("""{"inscricao":"01010520076001001"}""", "01010520076001")]
    [InlineData("""{"inscricao":"01020100139001(D.A)"}""", "01020100139001")]
    [InlineData("""{"inscricao":"03030090166001m"}""", "03030090166001")]
    [InlineData("""{"inscricao":"010450048002","candidate":{"inscricao_imobiliaria":"01.01.118.0077.001"}}""", "01011180077001")]
    [InlineData("""{"inscricao":"010450048002"}""", null)]
    [InlineData("""{"inscricao":"010111810770001"}""", null)]
    [InlineData("""{"inscricao":"01010520076001002"}""", null)]
    [InlineData("""{"inscricao":"0101118007700101011180077002"}""", null)]
    [InlineData("""{"inscricao":"A confirmar 01.01.118.0077.001"}""", null)]
    [InlineData("""{"inscricao":"01011180077001","inscricao":"01011180077002"}""", null)]
    public void Consulta_identifica_somente_chaves_inteiras_sem_ambiguidade(string json, string? esperado) =>
        Assert.Equal(esperado, DadosDoProcesso.InscricaoDaConsulta(Encoding.UTF8.GetBytes(json)));

    [Theory]
    [InlineData("01.01.118.0077.001 ou 01.01.118.0077.002")]
    [InlineData("A confirmar 01011180077001")]
    [InlineData("Inscrição anterior 01.01.118.0077.001")]
    public void Campo_digitado_nao_e_reduzido_a_um_numero_parcial(string texto)
    {
        Assert.Null(DadosDoProcesso.SoInscricao(texto));
        Assert.Equal(texto, DadosDoProcesso.InscricaoParaPlanilha(texto));
    }

    [Fact]
    public void Autorizacao_nao_indica_o_autor_do_projeto()
    {
        var json = """
            {"capa":{"quadros":[{"titulo":"Autorização","destaque":"Deferida"},
                               {"titulo":"Autor do projeto","destaque":"Pessoa Exemplo"}]}}
            """u8;
        Assert.Equal("Pessoa Exemplo", DadosDoProcesso.DaCapa(json, "relatório").Autor);
    }

    [Fact]
    public void Relatorio_com_chaves_duplicadas_nao_interrompe_a_deteccao()
    {
        Assert.True(DadosDoProcesso.DaCapa("""{"capa":{},"capa":{}}"""u8, "relatório").Vazia);
    }

    [Theory]
    [InlineData("Não informado")]
    [InlineData("A confirmar")]
    [InlineData("Profissional não identificado")]
    public void Marcadores_de_pendencia_nao_sao_valores_para_a_planilha(string texto) =>
        Assert.False(DadosDoProcesso.ValorIdentificado(texto));
}
