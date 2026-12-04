using Pmvni.Acompanhamento;
using Xunit;

namespace Pmvni.Acompanhamento.Testes;

public class ExibicaoAlvaraTestes
{
    [Theory]
    [InlineData("OBRA RESIDENCIAL NA RUA JOÃO PAULO II, 450, VILA BETANEA INDEFERIDO", "", "OBRA RESIDENCIAL", "RUA JOÃO PAULO II, 450, VILA BETANEA", "INDEFERIDO")]
    [InlineData("HABITE-SE NA AV. ANGELO ALTOE, S/N", "", "HABITE-SE", "AV. ANGELO ALTOE, S/N", "")]
    [InlineData("DESMEMBRAMENTO EM 6 SALAS", "", "DESMEMBRAMENTO EM 6 SALAS", "", "")]
    [InlineData("OBRA", "Rua Central", "OBRA", "Rua Central", "")]
    public void Separa_endereco_e_preserva_situacao(string tipo, string endereco, string assunto, string esperado, string situacao)
    {
        var linha = ExibicaoAlvara.De(new Alvara(2026, "", "", tipo, "", endereco, ""));
        Assert.Equal((assunto, esperado, situacao), (linha.Assunto, linha.Endereco, linha.Situacao));
    }

    [Theory]
    [InlineData("OBRA ANULADO", "", "", "OBRA", "", "ANULADO", "")]
    [InlineData("OBRA ALVARÁ NÃO CONCEDIDO", "", "Conferido", "OBRA", "", "ALVARÁ NÃO CONCEDIDO", "Conferido")]
    [InlineData("OBRA", "CANCELADO – 195,93 m²", "", "OBRA", "195,93", "CANCELADO", "")]
    [InlineData("OBRA", "APENSADO AO PROCESSO 1000/2021", "", "OBRA", "", "", "APENSADO AO PROCESSO 1000/2021")]
    [InlineData("OBRA", "21,5 E 18,0 m²", "", "OBRA", "21,5 E 18,0", "", "")]
    [InlineData("OBRA", "246,00 m²; 58,00 M2; 274,12 m ²", "", "OBRA", "246,00; 58,00; 274,12", "", "")]
    public void Preserva_os_dados_da_planilha_na_coluna_correta(string tipo, string area, string obs,
        string assuntoExibido, string areaExibida, string situacaoExibida, string obsExibida)
    {
        var linha = new Alvara(2012, "Exemplo", "123/2012", tipo, area, "", obs);
        Assert.Equal(new ExibicaoAlvara(assuntoExibido, areaExibida, situacaoExibida, obsExibida), ExibicaoAlvara.De(linha));
    }
}
