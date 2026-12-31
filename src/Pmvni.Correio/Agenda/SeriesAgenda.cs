using System.Text;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Evaluation;

namespace Pmvni.Correio.Agenda;

/// <summary>As ocorrências existem só na área aberta. O calendário original continua sendo uma única série.</summary>
internal sealed class SeriesAgenda
{
    const int Limite = 4096;
    readonly Dictionary<Compromisso, List<Compromisso>> porOrigem = new(ReferenceEqualityComparer.Instance);
    internal int NaoExpandidas { get; private set; }
    internal int Total { get; private set; }
    internal static bool Serie(Compromisso e) => e.Ics is { } texto &&
        (texto.Contains("\nRRULE:", StringComparison.OrdinalIgnoreCase) ||
         texto.Contains("\nRDATE", StringComparison.OrdinalIgnoreCase) ||
         texto.Contains("\nRECURRENCE-ID", StringComparison.OrdinalIgnoreCase));

    internal static SeriesAgenda Projetar(IEnumerable<Compromisso> dados, DateTime desde, DateTime ate, CancellationToken ct)
    {
        var resultado = new SeriesAgenda();
        foreach (var grupo in dados.Where(a => !a.Tarefa && a.Remoto?.Ausente != true && !a.FusoPendente && Serie(a)).GroupBy(a =>
                     (a.ContaId, a.Id, Provedor: a.Remoto?.ProvedorId, a.Remoto?.Recurso)))
        {
            ct.ThrowIfCancellationRequested();
            var itens = grupo.ToArray();
            if (resultado.Total >= Limite || itens.Length > 256 || itens.Sum(i => (long)i.Ics!.Length) > 1024 * 1024)
            {
                resultado.NaoExpandidas++;
                continue;
            }
            try
            {
                var texto = new StringBuilder("BEGIN:VCALENDAR\r\nPRODID:-//PMVNI//Correio//PT-BR\r\nVERSION:2.0\r\n");
                foreach (var item in itens) Acrescentar(item.Ics!, texto);
                texto.Append("END:VCALENDAR\r\n");
                var calendario = Ical.Net.Calendar.Load(texto.ToString());
                if (calendario?.Events.Count != itens.Length || calendario.Events.Count(e => e.RecurrenceIdentifier == null) != 1)
                    throw new InvalidDataException();
                // DateTime.Today traz Kind.Local. A grade usa o dia civil selecionado
                // e o CalDateTime não aceita o marcador Local. Preserve a meia-noite.
                var inicioDaGrade = desde.Kind == DateTimeKind.Local
                    ? DateTime.SpecifyKind(desde.Date, DateTimeKind.Unspecified) : desde.Date;
                var ocorrencias = calendario.GetOccurrences(new CalDateTime(inicioDaGrade), new EvaluationOptions
                {
                    MaxUnmatchedIncrementsLimit = 256
                });
                var eventos = calendario.Events.ToList();
                var datas = itens.Select(_ => new List<Compromisso>()).ToArray();
                int contagem = 0;
                foreach (var o in ocorrencias)
                {
                    ct.ThrowIfCancellationRequested();
                    if (++contagem > 1024 || resultado.Total + contagem > Limite) throw new InvalidDataException();
                    if (o.Source is not CalendarEvent evento) throw new InvalidDataException();
                    var inicio = Instante(o.Period.StartTime);
                    if (inicio.LocalDateTime.Date >= ate.Date) break;
                    if (evento.Status?.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase) == true) continue;
                    // A igualdade do Ical.Net pode considerar só o UID, comum à
                    // série e a suas exceções. Use a origem real da ocorrência.
                    int i = eventos.FindIndex(e => ReferenceEquals(e, evento));
                    if (i < 0) throw new InvalidDataException();
                    DateTimeOffset? fim = o.Period.EffectiveEndTime is { } final ? Instante(final) : null;
                    datas[i].Add(itens[i] with { Inicio = inicio, Fim = fim });
                }
                for (int i = 0; i < itens.Length; i++)
                {
                    resultado.porOrigem[itens[i]] = datas[i];
                    resultado.Total += datas[i].Count;
                }
            }
            catch (Exception erro) when (erro is not OperationCanceledException and not OutOfMemoryException)
            {
                // A série original permanece em Todos, sem inventar datas quando uma regra não é representável.
                resultado.NaoExpandidas++;
            }
        }
        return resultado;
    }

    internal IEnumerable<Compromisso> Datas(Compromisso item)
    {
        if (!CatalogoAgenda.Ativo(item)) return [];
        if (porOrigem.TryGetValue(item, out var ocorrencias)) return ocorrencias;
        return [item];
    }

    static DateTimeOffset Instante(CalDateTime valor)
    {
        if (!valor.HasTime || valor.IsFloating)
            return new DateTimeOffset(DateTime.SpecifyKind(valor.Value, DateTimeKind.Unspecified));
        return new DateTimeOffset(DateTime.SpecifyKind(valor.AsUtc, DateTimeKind.Utc)).ToLocalTime();
    }

    static void Acrescentar(string bruto, StringBuilder texto)
    {
        using var leitor = new StringReader(bruto.Replace("\r\n ", "").Replace("\r\n\t", ""));
        bool evento = false;
        int aninhado = 0;
        while (leitor.ReadLine() is { } linha)
        {
            if (linha.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                texto.Append("BEGIN:VEVENT\r\n");
                evento = true;
                continue;
            }
            if (!evento) continue;
            if (linha.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                texto.Append("END:VEVENT\r\n");
                return;
            }
            if (linha.StartsWith("BEGIN:", StringComparison.OrdinalIgnoreCase)) aninhado++;
            if (linha.StartsWith("END:", StringComparison.OrdinalIgnoreCase)) aninhado--;
            if (aninhado != 0) continue;
            int fim = linha.IndexOfAny([':', ';']);
            if (fim < 1 || fim > 32) continue;
            string campo = linha[..fim].ToUpperInvariant();
            if (campo is not ("UID" or "DTSTAMP" or "DTSTART" or "DTEND" or "DURATION" or "SEQUENCE" or
                "STATUS" or "RRULE" or "RDATE" or "EXDATE" or "RECURRENCE-ID")) continue;
            if (linha.Length > 8192) throw new InvalidDataException();
            if (campo == "RRULE")
            {
                // Regras de segundos/minutos ou listas combinatórias excedem a precisão da grade diária.
                if (linha.Length > 1024 || linha.Count(c => c == ',') > 32 ||
                    linha.Contains("FREQ=SECONDLY", StringComparison.OrdinalIgnoreCase) ||
                    linha.Contains("FREQ=MINUTELY", StringComparison.OrdinalIgnoreCase) ||
                    linha.Contains("BYSECOND=", StringComparison.OrdinalIgnoreCase) ||
                    linha.Contains("BYMINUTE=", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException();
            }
            texto.Append(linha).Append("\r\n");
        }
        throw new InvalidDataException();
    }
}
