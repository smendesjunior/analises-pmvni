using System.Collections.Concurrent;

namespace Pmvni.Correio;

// Calendário dos lembretes de e-mail. Pontos facultativos contam como dias úteis.
public static class CalendarioDoCorreio
{
    public static string TextoDiasCorridos(int dias) => dias == 1 ? "1 dia" : $"{dias} dias";
    public static string TextoDiasUteis(int dias) => dias == 1 ? "1 dia útil" : $"{dias} dias úteis";

    public static int DiasCorridos(DateTimeOffset envio, DateTimeOffset agora) =>
        Math.Max(0, (agora.LocalDateTime.Date - envio.LocalDateTime.Date).Days);

    public static int DiasUteis(DateTimeOffset envio, DateTimeOffset agora)
    {
        var inicio = envio.LocalDateTime;
        var fim = agora.LocalDateTime;
        if (fim.Date <= inicio.Date) return 0;
        // O quinto dia útil só se completa na hora local do lembrete.
        if (fim.TimeOfDay < inicio.TimeOfDay) fim = fim.AddDays(-1);
        int dias = -Acumulado(inicio.Year)[inicio.DayOfYear];
        for (int ano = inicio.Year; ano < fim.Year; ano++)
            dias += Acumulado(ano)[^1];
        return dias + Acumulado(fim.Year)[fim.DayOfYear];
    }

    // A lista inteira compartilha os totais por data, inclusive nos próximos recálculos.
    private static readonly ConcurrentDictionary<int, int[]> totais = new();
    private static int[] Acumulado(int ano) => totais.GetOrAdd(ano, static ano =>
    {
        var primeiro = new DateOnly(ano, 1, 1);
        var dias = new int[new DateOnly(ano, 12, 31).DayOfYear + 1];
        for (int i = 1; i < dias.Length; i++)
            dias[i] = dias[i - 1] + (DiaUtil(primeiro.AddDays(i - 1)) ? 1 : 0);
        return dias;
    });

    private static bool DiaUtil(DateOnly dia) =>
        dia.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !Feriado(dia);

    internal static DateTimeOffset Vencimento(DateTimeOffset envio)
    {
        var local = envio.LocalDateTime;
        var dia = DateOnly.FromDateTime(local);
        var restantes = 5;
        while (restantes > 0)
        {
            dia = dia.AddDays(1);
            if (DiaUtil(dia)) restantes--;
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
