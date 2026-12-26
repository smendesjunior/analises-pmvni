using System.Globalization;
using Pmvni.Correio.Composicao;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Agenda;

internal enum Participacao { Aceita, Talvez, Recusada }

internal sealed record RespostaConvite(string ContaId, Identidade De, string Para, string Assunto, string Texto, string Ics);

/// <summary>Somente os campos explícitos do convite geram uma resposta. Nenhum URL é aberto.</summary>
internal sealed record ConviteAgenda(string Metodo, string Organizador, string[] Participantes,
    string Id, int Sequencia, bool Cancelado, string? Instancia)
{
    internal static ConviteAgenda? Ler(Compromisso evento)
    {
        if (evento.Tarefa || evento.Ics is not { } bruto || !bruto.Contains("ORGANIZER", StringComparison.OrdinalIgnoreCase))
            return null;
        using var linhas = new StringReader(bruto.Replace("\r\n ", "").Replace("\r\n\t", ""));
        string metodo = "", organizador = "", id = "";
        string? instancia = null;
        int sequencia = 0, nivel = 0;
        bool cancelado = false, temSequencia = false;
        var participantes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (linhas.ReadLine() is { } linha)
        {
            int separador = linha.IndexOfAny([':', ';']);
            if (separador < 1) continue;
            string campo = linha[..separador].ToUpperInvariant();
            if (campo == "BEGIN") { nivel++; continue; }
            if (campo == "END") { nivel--; continue; }
            if (nivel == 1 && campo == "METHOD") metodo = linha[(separador + 1)..].ToUpperInvariant();
            if (nivel != 2 || campo is not ("SEQUENCE" or "UID" or "STATUS" or "ORGANIZER" or "ATTENDEE" or "RECURRENCE-ID")) continue;
            bool aspas = false;
            for (; separador < linha.Length; separador++)
            {
                if (linha[separador] == '"') aspas = !aspas;
                if (linha[separador] == ':' && !aspas) break;
            }
            if (separador == linha.Length) return null;
            string valor = linha[(separador + 1)..];
            switch (campo)
            {
                case "UID":
                    if (id != "" || valor.Length is < 1 or > 2048 || valor.Any(char.IsControl)) return null;
                    id = valor;
                    break;
                case "SEQUENCE":
                    if (temSequencia || !int.TryParse(valor, NumberStyles.None, CultureInfo.InvariantCulture, out sequencia)) return null;
                    temSequencia = true;
                    break;
                case "STATUS":
                    if (valor.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase)) cancelado = true;
                    break;
                case "RECURRENCE-ID":
                    if (instancia != null || linha.Length > 512 || linha.Any(char.IsControl) ||
                        !DateTime.TryParseExact(valor.TrimEnd('Z'), ["yyyyMMdd", "yyyyMMdd'T'HHmmss"],
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return null;
                    instancia = linha;
                    break;
                case "ORGANIZER":
                    if (organizador != "" || Email(valor) is not { } remetente) return null;
                    organizador = remetente;
                    break;
                case "ATTENDEE":
                    if (Email(valor) is { } email) participantes.Add(email);
                    break;
            }
        }
        return organizador == "" || id == "" ? null :
            new(metodo, organizador, [.. participantes], id, sequencia, cancelado || metodo == "CANCEL", instancia);

        static string? Email(string valor)
        {
            if (!valor.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || valor.Contains('?') || valor.Contains('#'))
                return null;
            var endereco = Uri.UnescapeDataString(valor[7..]);
            return Enderecamento.TentarLer(endereco, out var emails) && emails.Length == 1 &&
                endereco.Equals(emails[0].Address, StringComparison.OrdinalIgnoreCase) ? emails[0].Address : null;
        }
    }

    internal Identidade[] Convidados(Conta conta) => Cancelado || Metodo != "REQUEST" || conta.Minha(Organizador) ? [] :
        [.. Enderecamento.Identidades(conta).Where(i => Participantes.Contains(i.Endereco, StringComparer.OrdinalIgnoreCase))];

    internal RespostaConvite Preparar(Conta conta, Compromisso evento, Identidade identidade, Participacao escolha)
    {
        if (evento.ContaId != conta.Id || !Convidados(conta).Contains(identidade) ||
            Ler(evento) is not { } atual || atual.Id != Id || atual.Sequencia != Sequencia || atual.Organizador != Organizador ||
            atual.Instancia != Instancia || !atual.Convidados(conta).Contains(identidade))
            throw new InvalidOperationException("Confira o convite e a identidade da conta antes de responder.");
        var (status, acao) = escolha switch
        {
            Participacao.Aceita => ("ACCEPTED", "Aceito"),
            Participacao.Talvez => ("TENTATIVE", "Talvez"),
            Participacao.Recusada => ("DECLINED", "Recusado"),
            _ => throw new ArgumentOutOfRangeException(nameof(escolha))
        };
        string data = DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        string inicio = evento.DiaInteiro
            ? "DTSTART;VALUE=DATE:" + evento.Inicio.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            : "DTSTART:" + evento.Inicio.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        string ics = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//PMVNI//Correio//PT-BR\r\nMETHOD:REPLY\r\nBEGIN:VEVENT\r\n" +
            $"UID:{Id}\r\nDTSTAMP:{data}\r\nSEQUENCE:{Sequencia.ToString(CultureInfo.InvariantCulture)}\r\n" +
            inicio + "\r\n" +
            (Instancia == null ? "" : Instancia + "\r\n") +
            $"ORGANIZER:mailto:{Organizador}\r\nATTENDEE;PARTSTAT={status}:mailto:{identidade.Endereco}\r\n" +
            "END:VEVENT\r\nEND:VCALENDAR\r\n";
        string titulo = new(evento.Titulo.Where(c => !char.IsControl(c)).Take(240).ToArray());
        return new(conta.Id, identidade, Organizador, acao + ": " + titulo,
            $"Convite · {titulo}\n{CatalogoAgenda.Quando(evento)}\n\nResposta · {acao}", Intercambio.Dobrar(ics));
    }
}
