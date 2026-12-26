using System.Globalization;
using System.Text;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Agenda;

internal enum FrequenciaLocal { Unica, Diaria, Semanal, Mensal, Anual }

/// <summary>Uma série nativa é um único VEVENT. Regras, exceções e fusos vindos de
/// outros calendários continuam no arquivo importado, sem conversão pelo formulário.</summary>
internal sealed record RepeticaoLocal(FrequenciaLocal Frequencia = FrequenciaLocal.Unica, int Total = 10)
{
    static readonly string[] Regras = ["", "DAILY", "WEEKLY", "MONTHLY", "YEARLY"];

    internal static RepeticaoLocal? Ler(Compromisso? anterior)
    {
        if (anterior == null) return new();
        if (anterior.Tarefa || anterior.SemData || anterior.Remoto != null ||
            anterior.Origem != "local/" + anterior.Id) return null;
        if (string.IsNullOrEmpty(anterior.Ics)) return new();
        RepeticaoLocal? regra = null;
        using var leitor = new StringReader(anterior.Ics.Replace("\r\n ", "").Replace("\r\n\t", ""));
        while (leitor.ReadLine() is { } linha)
        {
            if (linha.StartsWith("RRULE:", StringComparison.OrdinalIgnoreCase))
            {
                if (regra != null || linha[6..].Split(';') is not [var frequencia, var contador] ||
                    !frequencia.StartsWith("FREQ=", StringComparison.Ordinal) ||
                    !contador.StartsWith("COUNT=", StringComparison.Ordinal) ||
                    !int.TryParse(contador[6..], NumberStyles.None, CultureInfo.InvariantCulture, out int total) ||
                    total is < 2 or > 999) return null;
                int indice = Array.IndexOf(Regras, frequencia[5..]);
                if (indice <= 0) return null;
                regra = new((FrequenciaLocal)indice, total);
                continue;
            }
            if (linha.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase) &&
                linha is not ("BEGIN:VCALENDAR" or "BEGIN:VEVENT")) return null;
            int fim = linha.IndexOfAny([';', ':']);
            if (fim > 0 && linha[..fim].ToUpperInvariant() is "EXDATE" or "RDATE" or "EXRULE" or
                "RECURRENCE-ID" or "ATTENDEE" or "ORGANIZER" or "METHOD") return null;
        }
        return regra ?? new();
    }

    internal string Gerar(Compromisso compromisso)
    {
        if (Ler(compromisso) == null || !Enum.IsDefined(Frequencia) ||
            Frequencia != FrequenciaLocal.Unica && Total is < 2 or > 999)
            throw new FormatException("Confira a repetição do compromisso local.");
        var original = Intercambio.Ics(compromisso);
        var saida = new StringBuilder();
        using var leitor = new StringReader(original.Replace("\r\n ", "").Replace("\r\n\t", ""));
        while (leitor.ReadLine() is { } linha)
        {
            if (linha.StartsWith("RRULE:", StringComparison.OrdinalIgnoreCase)) continue;
            if (linha == "END:VEVENT" && Frequencia != FrequenciaLocal.Unica)
                saida.Append("RRULE:FREQ=").Append(Regras[(int)Frequencia]).Append(";COUNT=")
                    .Append(Total.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
            // A hora civil das ocorrências acompanha o fuso local, inclusive na mudança
            // do horário de verão. Compromissos sem repetição usam o instante UTC.
            if (!compromisso.DiaInteiro && linha.StartsWith("DTSTART:", StringComparison.Ordinal))
                linha = "DTSTART:" + Hora(compromisso.Inicio);
            if (!compromisso.DiaInteiro && linha.StartsWith("DTEND:", StringComparison.Ordinal) && compromisso.Fim is { } fim)
                linha = "DTEND:" + Hora(fim);
            saida.Append(linha).Append("\r\n");
        }
        return Intercambio.Dobrar(saida.ToString());
    }

    string Hora(DateTimeOffset data) => Frequencia == FrequenciaLocal.Unica
        ? data.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)
        : data.LocalDateTime.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);
}
