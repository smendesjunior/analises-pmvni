namespace Pmvni.Correio;

// Calendário dos lembretes de e-mail. Pontos facultativos contam como dias úteis.
internal static class CalendarioDoCorreio
{
    internal static DateTimeOffset Vencimento(DateTimeOffset envio)
    {
        var local = envio.LocalDateTime;
        var dia = DateOnly.FromDateTime(local);
        var restantes = 5;
        while (restantes > 0)
        {
            dia = dia.AddDays(1);
            if (dia.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !Feriado(dia))
                restantes--;
        }

        return new DateTimeOffset(dia.ToDateTime(TimeOnly.FromDateTime(local), DateTimeKind.Local));
    }

    private static bool Feriado(DateOnly dia)
    {
        // Feriados nacionais, do ES e de Venda Nova do Imigrante (Decreto 5.306/2026).
        if ((dia.Month, dia.Day) is (1, 1) or (4, 21) or (5, 1) or (9, 7) or (10, 12)
            or (11, 2) or (11, 15) or (11, 20) or (12, 25)
            or (5, 10) or (6, 29)) // Emancipação e São Pedro.
            return true;

        // Paixão de Cristo, Nossa Senhora da Penha e Corpus Christi.
        return dia.Month is >= 3 and <= 6 && dia.DayNumber - Pascoa(dia.Year).DayNumber is -2 or 8 or 60;
    }

    private static DateOnly Pascoa(int ano)
    {
        // Algoritmo de Meeus/Jones/Butcher para o calendário gregoriano.
        var cicloLunar = ano % 19;
        var seculo = ano / 100;
        var anoNoSeculo = ano % 100;
        var correcao = (seculo - (seculo + 8) / 25 + 1) / 3;
        var epacta = (19 * cicloLunar + seculo - seculo / 4 - correcao + 15) % 30;
        var ajuste = (32 + 2 * (seculo % 4) + 2 * (anoNoSeculo / 4) - epacta - anoNoSeculo % 4) % 7;
        var semanas = (cicloLunar + 11 * epacta + 22 * ajuste) / 451;
        var data = epacta + ajuste - 7 * semanas + 114;
        return new DateOnly(ano, data / 31, data % 31 + 1);
    }
}
