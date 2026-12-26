using System.Text;
using Pmvni.Correio.Agenda;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Agenda;

public sealed class RepeticaoLocalTestes
{
    static Compromisso Modelo()
    {
        DateTimeOffset inicio = new(new DateTime(2026, 12, 9, 11, 30, 0, DateTimeKind.Local));
        return new("a", "teste", "Revisão", inicio, inicio.AddHours(1), "Descrição", "", false, Origem: "local/teste");
    }

    [Theory]
    [InlineData(1, "DAILY", 1)]
    [InlineData(2, "WEEKLY", 7)]
    [InlineData(3, "MONTHLY", 31)]
    [InlineData(4, "YEARLY", 365)]
    public async Task CalendarioLocalPreservaHoraCivilEPermiteRevisarOCiclo(int codigo, string freq, int dias)
    {
        var dado = Modelo();
        var repeticao = new RepeticaoLocal((FrequenciaLocal)codigo, 3);
        var salvo = dado with { Ics = repeticao.Gerar(dado) };
        Assert.Contains($"RRULE:FREQ={freq};COUNT=3", salvo.Ics);
        Assert.Contains("DTSTART:20261209T113000\r\n", salvo.Ics);
        Assert.Equal(repeticao, RepeticaoLocal.Ler(salvo));
        using var entrada = new MemoryStream(Encoding.UTF8.GetBytes(salvo.Ics));
        var lido = Assert.Single(await Intercambio.LerIcsAsync(entrada, "a", "arquivo", default));
        Assert.Null(RepeticaoLocal.Ler(lido));
        var serie = SeriesAgenda.Projetar([lido], new(2026, 11, 1), new(2030, 1, 1), default);
        Assert.Equal(0, serie.NaoExpandidas);
        var instantes = serie.Datas(lido).Select(i => i.Inicio.LocalDateTime).ToArray();
        Assert.Equal(3, instantes.Length);
        Assert.Equal(dado.Inicio.LocalDateTime.AddDays(dias), instantes[1]);
        var semCiclo = new RepeticaoLocal().Gerar(salvo);
        Assert.DoesNotContain("RRULE", semCiclo);
        Assert.Equal(1, semCiclo.Split("DTSTART:").Length - 1);
    }

    [Fact]
    public void DiaInteiroMantemFimExclusivoERecusaSubstituirCalendarioComplexo()
    {
        var dado = Modelo();
        dado = dado with { Inicio = dado.Inicio.Date, Fim = dado.Inicio.Date.AddDays(1), DiaInteiro = true };
        var regra = new RepeticaoLocal(FrequenciaLocal.Diaria, 3);
        var salvo = regra.Gerar(dado);
        Assert.Contains("DTEND;VALUE=DATE:20261210", salvo);
        Assert.Throws<FormatException>(() => regra.Gerar(dado with
        {
            Ics = salvo.Replace("END:VEVENT", "EXDATE;VALUE=DATE:20261210\r\nEND:VEVENT")
        }));
        Assert.Throws<FormatException>(() => regra.Gerar(dado with { Remoto = new("p", "evento.ics", "\"123\"") }));
        Assert.Throws<FormatException>(() => (regra with { Total = 1000 }).Gerar(dado));
    }
}
