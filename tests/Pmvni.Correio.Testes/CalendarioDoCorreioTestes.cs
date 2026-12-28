using System.Globalization;

namespace Pmvni.Correio.Testes;

public sealed class CalendarioDoCorreioTestes
{
    [Theory]
    [InlineData("2026-06-08", "2026-06-15")] // Semana comum, sem contar o envio.
    [InlineData("2026-03-15", "2026-03-20")] // Envio no domingo.
    [InlineData("2026-02-09", "2026-02-16")] // Carnaval é ponto facultativo.
    [InlineData("2026-03-30", "2026-04-07")] // Paixão de Cristo.
    [InlineData("2026-04-06", "2026-04-14")] // Nossa Senhora da Penha.
    [InlineData("2026-04-14", "2026-04-22")] // Tiradentes.
    [InlineData("2026-04-27", "2026-05-05")] // Dia do Trabalho.
    [InlineData("2027-05-03", "2027-05-11")] // Emancipação municipal.
    [InlineData("2026-06-01", "2026-06-09")] // Corpus Christi. Dia 5 conta.
    [InlineData("2026-06-22", "2026-06-30")] // São Pedro.
    [InlineData("2026-08-31", "2026-09-08")] // Independência.
    [InlineData("2026-10-05", "2026-10-13")] // Nossa Senhora Aparecida.
    [InlineData("2026-10-26", "2026-11-03")] // Finados.
    [InlineData("2027-11-08", "2027-11-16")] // Proclamação da República.
    [InlineData("2026-11-16", "2026-11-24")] // Consciência Negra.
    [InlineData("2026-12-21", "2026-12-29")] // Natal.
    [InlineData("2026-12-28", "2027-01-05")] // Virada de ano.
    [InlineData("2027-03-22", "2027-03-30")] // Paixão de Cristo muda de data.
    public void ContaCincoDiasUteisAPartirDoDiaSeguinteMantendoAHoraLocal(string envio, string vencimento)
    {
        var resultado = CalendarioDoCorreio.Vencimento(HorarioLocal(envio).ToUniversalTime());

        var esperado = HorarioLocal(vencimento);
        Assert.Equal(esperado, resultado);
        Assert.Equal(esperado.Offset, resultado.Offset);
    }

    private static DateTimeOffset HorarioLocal(string data) =>
        DateTimeOffset.ParseExact(data + " 23:17:31", "yyyy-MM-dd HH:mm:ss",
            CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal);
}
