using System.Text;
using Xunit;

namespace Pmvni.Acompanhamento.Testes;

public sealed class DeteccaoProcessoTestes
{
    [Theory]
    [InlineData("01011180077002", true)]
    [InlineData("01.01.118.0077.001", false)]
    [InlineData("01011180077", false)]
    public void Relatorio_compara_a_localizacao_a_raiz_e_o_apoio_da_capa(string segunda, bool conflito)
    {
        var json = $$$"""
            {"localizacao":{"dados":[{"rotulo":"Inscrição imobiliária","valor":"01011180077001"},
            {"rotulo":"Inscrição anterior","valor":"01011180088002"}]},"inscricao":"{{{segunda}}}",
            "campos":{"inscricao":"01011180077001"},"capa":{"quadros":[{"apoio":"Inscrição 01.01.118.0077.001"}]}}
            """;
        var d = DadosDoProcesso.DaCapa(Encoding.UTF8.GetBytes(json), "relatório");
        Assert.Equal(conflito, d.Conflito is not null);
        Assert.Equal(conflito ? null : "01011180077001", d.Inscricao);
    }

    [Fact]
    public void Fontes_incompativeis_nao_combinam_autor_endereco_e_unidade()
    {
        var cadastro = new Descoberta(null, null, "Profissional Exemplo", "projeto", "01011180077001", "BCI");
        var capa = new Descoberta("Rua Exemplo", "capa", null, null, "01011180077002", "relatório");
        var d = cadastro.CombinarFontes(capa);
        Assert.NotNull(d.Conflito);
        Assert.True(d.Vazia);
        Assert.True(d.CombinarFontes(capa).Vazia);
        var lote = new Descoberta(null, null, null, null, "01011180077", "consulta");
        var especifica = lote.CombinarFontes(cadastro);
        Assert.Equal(cadastro.Inscricao, especifica.Inscricao);
        Assert.Equal(cadastro.FonteInscricao, especifica.FonteInscricao);
        Assert.NotNull(especifica.CombinarFontes(capa).Conflito);
        var outraConsulta = DadosDoProcesso.DaConsulta("""{"processo":"2/2099","inscricao":"01011180077002"}"""u8, new("1", 2099));
        Assert.True(outraConsulta.Vazia);
        Assert.NotNull(outraConsulta.Conflito);
    }

    [Fact]
    public void Capa_com_mais_de_uma_unidade_no_mesmo_apoio_exige_conferencia()
    {
        var d = DadosDoProcesso.DaCapa("""
            {"inscricao":"01011180077001","capa":{"quadros":[{"apoio":"Inscrição 01011180077001 ou 01011180077002"}]}}
            """u8, "relatório");
        Assert.True(d.Vazia);
        Assert.NotNull(d.Conflito);
    }

    [Theory]
    [InlineData("01.01.118.0077.001", "01011180077002", false)]
    [InlineData("01011180077", "01011180077002", true)]
    [InlineData("01.01.118.0077.001", "01011180077001", true)]
    [InlineData("a confirmar", "01011180077002", false)]
    [InlineData("", "01011180077002", true)]
    public void Endereco_de_outra_unidade_nao_completa_inscricao_digitada(string original, string encontrada, bool esperado) =>
        Assert.Equal(esperado, DadosDoProcesso.EnderecoCompativel(original, encontrada));

    [Theory]
    [InlineData("""{"inscricao":"01011180077001","lote_candidato":"01011180088002"}""", null)]
    [InlineData("""{"inscricao":"01011180077001","candidate":{"InscImob":"01011180077002"}}""", null)]
    [InlineData("""{"inscricao":"01011180077","candidate":{"InscImob":"01011180077002"}}""", "01011180077002")]
    [InlineData("""{"lote_candidato":"01011180077","inscricao":"01.01.118.0077.002"}""", "01011180077002")]
    public void Consulta_distingue_terreno_da_unidade_e_nao_mistura_imoveis(string json, string? esperado) =>
        Assert.Equal(esperado, DadosDoProcesso.InscricaoDaConsulta(Encoding.UTF8.GetBytes(json)));

    [Theory]
    [InlineData("INSCRIÇÃO: 01011180077001 ou 01011180077002", null)]
    [InlineData("INSCRIÇÃO ANTERIOR: 01011180077001\nINSCRIÇÃO IMOBILIÁRIA: 01011180077002", "01011180077002")]
    [InlineData("INSCRIÇÃO IMOBILIÁRIA: 01011180077001\nINSC. 01011180077002", null)]
    [InlineData("INSCRIÇÃO ESTADUAL: 01011180077001", null)]
    [InlineData("INSCRIÇÃO: A CONFIRMAR 01011180077001", null)]
    [InlineData("INSCRIÇÃO: 01011180077001\nINSC. 01.01.118.0077.001", "01011180077001")]
    public void Inscricao_imobiliaria_exige_identificacao_atual_e_inequivoca(string texto, string? esperado) =>
        Assert.Equal(esperado, DadosDoProcesso.InscricaoNoTexto(texto));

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
