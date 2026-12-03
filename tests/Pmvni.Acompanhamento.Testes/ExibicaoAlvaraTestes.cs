using Pmvni.Acompanhamento;
using Xunit;

namespace Pmvni.Acompanhamento.Testes;

public class ExibicaoAlvaraTestes
{
    [Theory]
    [InlineData("OBRA ANULADO", "", "", "OBRA", "", "ANULADO", "")]
    [InlineData("OBRA ALVARÁ NÃO CONCEDIDO", "", "Conferido", "OBRA", "", "ALVARÁ NÃO CONCEDIDO", "Conferido")]
    [InlineData("OBRA", "CANCELADO – 195,93 m²", "", "OBRA", "195,93", "CANCELADO", "")]
    [InlineData("OBRA", "APENSADO AO PROCESSO 1000/2021", "", "OBRA", "", "", "APENSADO AO PROCESSO 1000/2021")]
    [InlineData("OBRA", "21,5 E 18,0 m²", "", "OBRA", "21,5 E 18,0 m²", "", "")]
    public void Preserva_os_dados_da_planilha_na_coluna_correta(string tipo, string area, string obs,
        string assuntoExibido, string areaExibida, string situacaoExibida, string obsExibida)
    {
        var linha = new Alvara(2012, "Exemplo", "123/2012", tipo, area, "", obs);
        Assert.Equal(new ExibicaoAlvara(assuntoExibido, areaExibida, situacaoExibida, obsExibida), ExibicaoAlvara.De(linha));
    }
}
