using Pmvni.Acompanhamento;
using Xunit;

namespace Pmvni.Acompanhamento.Testes;

public class ExibicaoAlvaraTestes
{
    [Theory]
    [InlineData("ALVARÁ NÃO CANCELADO")]
    [InlineData("OBRA NÃO INDEFERIDA")]
    [InlineData("OBRA NUNCA FOI ANULADA")]
    [InlineData("REVISÃO DE ALVARÁ ANTERIOR CANCELADO")]
    [InlineData("RECURSO CONTRA PROJETO INDEFERIDO")]
    public void Negacao_e_ato_anterior_nao_indicam_situacao_atual(string texto)
    {
        var linha = ExibicaoAlvara.De(new Alvara(2099, "", "", texto, "", "", ""));
        Assert.Equal(texto, linha.Assunto);
        Assert.Empty(linha.Situacao);
        var livre = ExibicaoAlvara.De(new Alvara(2099, "", "", "OBRA", texto, "", ""));
        Assert.Empty(livre.Situacao);
        Assert.Equal(texto, livre.Observacao);
    }

    [Fact]
    public void Cancelamento_afirmativo_continua_visivel()
    {
        var linha = ExibicaoAlvara.De(new Alvara(2099, "", "", "OBRA CANCELADA", "", "", ""));
        Assert.Equal(("OBRA", "CANCELADA"), (linha.Assunto, linha.Situacao));
    }

    [Theory]
    [InlineData("OBRA RESIDENCIAL NA RUA JOÃO PAULO II, 450, VILA BETANEA INDEFERIDO", "", "OBRA RESIDENCIAL", "RUA JOÃO PAULO II, 450, VILA BETANEA", "INDEFERIDO")]
    [InlineData("HABITE-SE NA AV. ANGELO ALTOE, S/N", "", "HABITE-SE", "AV. ANGELO ALTOE, S/N", "")]
    [InlineData("DESMEMBRAMENTO EM 6 SALAS", "", "DESMEMBRAMENTO EM 6 SALAS", "", "")]
    [InlineData("OBRA", "Rua Central", "OBRA", "Rua Central", "")]
    [InlineData("CONSTRUÇÃO RESIDENCIAL (RUA DAS QUARESMEIRAS, SANTO ANTONIO DA SERRA)", "", "CONSTRUÇÃO RESIDENCIAL", "RUA DAS QUARESMEIRAS, SANTO ANTONIO DA SERRA", "")]
    [InlineData("OBRA (AV. CENTRAL, 155) INDEFERIDO", "—", "OBRA", "AV. CENTRAL, 155", "INDEFERIDO")]
    [InlineData("OBRA (COM PENDÊNCIA)", "", "OBRA (COM PENDÊNCIA)", "", "")]
    [InlineData("OBRA (RUA DO ASSUNTO)", "Rua da planilha", "OBRA (RUA DO ASSUNTO)", "Rua da planilha", "")]
    public void Separa_endereco_e_preserva_situacao(string tipo, string endereco, string assunto, string esperado, string situacao)
    {
        var linha = ExibicaoAlvara.De(new Alvara(2026, "", "", tipo, "", endereco, ""));
        Assert.Equal((assunto, esperado, situacao), (linha.Assunto, linha.Endereco, linha.Situacao));
    }

    [Theory]
    [InlineData("OBRA ANULADO", "", "", "OBRA", "", "ANULADO", "")]
    [InlineData("OBRA ALVARÁ NÃO CONCEDIDO", "", "Conferido", "OBRA", "", "ALVARÁ NÃO CONCEDIDO", "Conferido")]
    [InlineData("OBRA", "CANCELADO – 195,93 m²", "", "OBRA", "195,93", "CANCELADO", "")]
    [InlineData("OBRA", "120 m² - CANCELADO", "", "OBRA", "120,00", "CANCELADO", "")]
    [InlineData("OBRA", "INDEFERIDO EM 2023", "", "OBRA", "", "INDEFERIDO EM 2023", "")]
    [InlineData("OBRA", "52", "ALVARÁ NÃO CONCEDIDO", "OBRA", "52,00", "ALVARÁ NÃO CONCEDIDO", "")]
    [InlineData("OBRA", "52", "Projeto anterior cancelado", "OBRA", "52,00", "", "Projeto anterior cancelado")]
    [InlineData("OBRA ANULADA EM 31/12/2024", "52", "", "OBRA", "52,00", "ANULADA EM 31/12/2024", "")]
    [InlineData("OBRA", "APENSADO AO PROCESSO 1000/2021", "", "OBRA", "", "", "APENSADO AO PROCESSO 1000/2021")]
    [InlineData("OBRA", "21,5 E 18,0 m²", "", "OBRA", "21,50 E 18,00", "", "")]
    [InlineData("OBRA", "246,00 m²; 58,00 M2; 274,12 m ²", "", "OBRA", "246,00; 58,00; 274,12", "", "")]
    [InlineData("OBRA", "0", "", "OBRA", "0,00", "", "")]
    [InlineData("OBRA", "1250 / 2.345,675 + 85.5", "", "OBRA", "1.250,00 / 2.345,68 + 85,50", "", "")]
    [InlineData("OBRA", "Bloco 2: 120 m²", "", "OBRA", "Bloco 2: 120,00", "", "")]
    public void Preserva_os_dados_da_planilha_na_coluna_correta(string tipo, string area, string obs,
        string assuntoExibido, string areaExibida, string situacaoExibida, string obsExibida)
    {
        var linha = new Alvara(2012, "Exemplo", "123/2012", tipo, area, "", obs);
        Assert.Equal(new ExibicaoAlvara(assuntoExibido, areaExibida, situacaoExibida, obsExibida), ExibicaoAlvara.De(linha));
    }
}
