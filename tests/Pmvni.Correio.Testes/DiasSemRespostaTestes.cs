using System.Globalization;

namespace Pmvni.Correio.Testes;

public sealed class DiasSemRespostaTestes
{
    [Theory]
    [InlineData("2026-06-12 15:30", "2026-06-11 20:00", 0, 0)]
    [InlineData("2026-06-12 15:30", "2026-06-12 23:59", 0, 0)]
    [InlineData("2026-06-12 23:59", "2026-06-13 00:00", 1, 0)]
    [InlineData("2026-06-12 15:30", "2026-06-15 15:29", 3, 0)]
    [InlineData("2026-06-12 15:30", "2026-06-15 15:30", 3, 1)]
    [InlineData("2026-06-26 15:30", "2026-06-30 15:30", 4, 1)] // São Pedro.
    [InlineData("2026-12-24 17:00", "2027-01-04 16:59", 11, 4)] // Natal e Ano-Novo.
    [InlineData("2026-12-24 17:00", "2027-01-05 17:00", 12, 6)] // Continua após o lembrete.
    [InlineData("2024-02-28 08:00", "2024-03-01 08:00", 2, 2)]
    public void ContaDatasLocaisECompletaCadaDiaUtilNoHorarioDoEnvio(string envio, string agora,
        int corridos, int uteis)
    {
        var inicio = Local(envio).ToUniversalTime();
        var fim = Local(agora);
        Assert.Equal(corridos, CalendarioDoCorreio.DiasCorridos(inicio, fim));
        Assert.Equal(uteis, CalendarioDoCorreio.DiasUteis(inicio, fim));
    }

    [Theory]
    [InlineData("2026-03-30 23:00")] // Paixão de Cristo.
    [InlineData("2026-04-06 11:21")] // Nossa Senhora da Penha.
    [InlineData("2026-06-01 00:00")] // Corpus Christi.
    [InlineData("2026-12-28 18:00")] // Virada do ano.
    public void ContadorAlcancaCincoExatamenteNoVencimento(string data)
    {
        var envio = Local(data);
        var prazo = CalendarioDoCorreio.Vencimento(envio);
        Assert.Equal(4, CalendarioDoCorreio.DiasUteis(envio, prazo.AddTicks(-1)));
        Assert.Equal(5, CalendarioDoCorreio.DiasUteis(envio, prazo));
    }

    [Fact]
    public void ContaTodosOsAnosIntermediariosNoHistorico()
    {
        var envio = Local("2024-12-31 08:00");
        var agora = Local("2027-01-04 08:00");
        // 2025 e 2026 têm 261 dias de segunda a sexta. Descontar 8 e 12 feriados úteis.
        Assert.Equal(503, CalendarioDoCorreio.DiasUteis(envio, agora));
    }

    [Theory]
    [InlineData(0, "0 dias", "0 dias úteis")]
    [InlineData(1, "1 dia", "1 dia útil")]
    [InlineData(2, "2 dias", "2 dias úteis")]
    public void ExibeUnidadesDeEspera(int dias, string corridos, string uteis)
    {
        Assert.Equal(corridos, CalendarioDoCorreio.TextoDiasCorridos(dias));
        Assert.Equal(uteis, CalendarioDoCorreio.TextoDiasUteis(dias));
    }

    private static DateTimeOffset Local(string texto) =>
        DateTimeOffset.ParseExact(texto, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal);
}
