using Pmvni.Correio.Composicao;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Agenda;

internal sealed record RevisaoAgenda(Compromisso Anterior, Compromisso Nova)
{
    internal int SequenciaAnterior => Intercambio.Sequencia(Anterior);
    internal int SequenciaNova => Intercambio.Sequencia(Nova);
    internal bool PodeSubstituir => Anterior.Remoto == null && !Nova.FusoPendente &&
        SequenciaAnterior >= 0 && SequenciaNova >= SequenciaAnterior && Anterior.Origem == Nova.Origem &&
        string.Equals(ConviteAgenda.Ler(Anterior)?.Organizador, ConviteAgenda.Ler(Nova)?.Organizador,
            StringComparison.OrdinalIgnoreCase);
}

internal sealed record LoteAgenda(PessoaCorreio[] Pessoas, Compromisso[] Agenda, int Ignorados = 0)
{
    internal RevisaoAgenda[] Revisoes { get; init; } = [];
    internal int Total => Pessoas.Length + Agenda.Length;
    internal IEnumerable<string> Titulos => Pessoas.Select(p => p.Nome).Concat(Agenda.Select(a => a.Titulo));

    internal static async Task<LoteAgenda> LerAsync(string conta, string nome, Stream arquivo, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(conta)) throw new InvalidOperationException("Escolha uma conta para importar.");
        return Path.GetExtension(nome).ToLowerInvariant() switch
        {
            ".vcf" or ".vcard" => new(await Intercambio.LerVCardAsync(arquivo, conta, "arquivo/vcf", ct).ConfigureAwait(false), []),
            ".csv" or ".tsv" => new(await ContatosCsv.LerAsync(arquivo, conta, ct).ConfigureAwait(false), []),
            ".ics" => new([], await Intercambio.LerIcsAsync(arquivo, conta, "arquivo/ics", ct).ConfigureAwait(false)),
            _ => throw new InvalidDataException("Escolha um arquivo de contatos VCF ou CSV, ou um calendário ICS.")
        };
    }

    // Uma nova versão do mesmo UID requer uma decisão separada da importação de itens novos.
    internal LoteAgenda Preparar(Preferencias atuais)
    {
        var origens = atuais.Pessoas.Where(p => p.Origem != null).Select(p => (p.ContaId, p.Origem)).ToHashSet();
        var enderecos = atuais.Pessoas.Select(ChavePessoa).ToHashSet();
        // Uma exceção da primeira ocorrência pode ter o mesmo início da série.
        static (string, string, bool, DateTimeOffset, string?) ChaveEvento(Compromisso a) =>
            (a.ContaId, a.Id, a.Tarefa, a.Inicio, Intercambio.Instancia(a));
        var eventos = atuais.Agenda.Select(ChaveEvento).ToHashSet();
        var fontes = atuais.Agenda.Where(a => a.Origem != null).ToLookup(a => (a.ContaId, a.Origem));
        var recebidas = new HashSet<(string, string)>();
        var revisoes = new List<RevisaoAgenda>();
        var pessoas = Pessoas.Where(p => p.Remoto == null && (p.Origem == null || origens.Add((p.ContaId, p.Origem))) &&
            enderecos.Add(ChavePessoa(p))).ToArray();
        var agenda = new List<Compromisso>();
        foreach (var item in Agenda.Where(a => a.Remoto == null))
        {
            if (item.Origem != null)
            {
                var chave = (item.ContaId, item.Origem);
                if (!recebidas.Add(chave)) continue;
                if (fontes[chave].FirstOrDefault() is { } anterior)
                {
                    if (anterior != item && anterior.Id == item.Id && anterior.Tarefa == item.Tarefa &&
                        !fontes[chave].Skip(1).Any()) revisoes.Add(new(anterior, item));
                    continue;
                }
            }
            if (eventos.Add(ChaveEvento(item))) agenda.Add(item);
        }
        return new(pessoas, [.. agenda], Ignorados + Total - pessoas.Length - agenda.Count) { Revisoes = [.. revisoes] };

        static (string Conta, string Nome, string Enderecos, bool Grupo, string Telefone) ChavePessoa(PessoaCorreio p) =>
            (p.ContaId, p.Nome.Trim().ToUpperInvariant(), p.Enderecos.Trim().ToUpperInvariant(), p.Grupo, p.Telefone?.Trim() ?? "");
    }

    internal Preferencias Adicionar(Preferencias atuais, IEnumerable<RevisaoAgenda>? confirmadas = null)
    {
        var novos = Preparar(atuais);
        if (novos.Total != Total) throw CatalogoAgenda.Conflito();
        foreach (var revisao in confirmadas ?? [])
        {
            if (!Revisoes.Contains(revisao) || !revisao.PodeSubstituir) throw CatalogoAgenda.Conflito();
            atuais = CatalogoAgenda.Alterar(atuais, revisao.Anterior.ContaId, revisao.Anterior, revisao.Nova);
        }
        return atuais with { Pessoas = [.. atuais.Pessoas, .. Pessoas], Agenda = [.. atuais.Agenda, .. Agenda] };
    }
}

internal static class CatalogoAgenda
{
    internal static InvalidOperationException Conflito() =>
        new("Os dados mudaram durante a edição. Atualize e confira a versão atual antes de tentar novamente.");

    internal static bool DaConta(string origem, string conta) => origem.Length == 0 || origem == conta;

    internal static PessoaCorreio Validar(PessoaCorreio pessoa)
    {
        if (string.IsNullOrWhiteSpace(pessoa.Nome) || pessoa.Nome.Any(char.IsControl))
            throw new FormatException("Informe o nome do contato ou grupo.");
        if (!Enderecamento.TentarLer(pessoa.Enderecos, out var enderecos))
            throw new FormatException("Confira os e-mails. Separe vários endereços por vírgula ou ponto e vírgula.");
        if (pessoa.Grupo && enderecos.Length == 0)
            throw new FormatException("Informe pelo menos um e-mail para o grupo.");
        return pessoa with
        {
            Nome = pessoa.Nome.Trim(),
            Enderecos = string.Join(", ", enderecos.Select(a => a.Address).Distinct(StringComparer.OrdinalIgnoreCase)),
            Empresa = pessoa.Empresa?.Trim(),
            Telefone = pessoa.Telefone?.Trim()
        };
    }

    internal static Compromisso Validar(Compromisso item)
    {
        if (string.IsNullOrWhiteSpace(item.Titulo)) throw new FormatException("Preencha o título.");
        if (item.SemData && (!item.Tarefa || item.Fim != null))
            throw new FormatException("Confira a data de início e o prazo.");
        if (item.Fim is { } fim && (fim < item.Inicio || fim == item.Inicio && !item.Tarefa))
            throw new FormatException("O fim deve ficar depois do início.");
        return item with { Titulo = item.Titulo.Trim(), Local = item.Local.Trim(), Descricao = item.Descricao.Trim() };
    }

    internal static DateTimeOffset InstanteLocal(DateTimeOffset data, TimeSpan hora, DateTimeOffset? anterior = null)
    {
        var local = DateTime.SpecifyKind(data.Date + hora, DateTimeKind.Unspecified);
        if (TimeZoneInfo.Local.IsInvalidTime(local)) throw new FormatException("Este horário não existe no fuso local.");
        if (anterior is { } antes && antes.LocalDateTime == local) return antes;
        if (TimeZoneInfo.Local.IsAmbiguousTime(local))
            throw new FormatException("Este horário ocorre duas vezes no fuso local. Escolha um horário sem ambiguidade.");
        return new(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    internal static bool Ativo(Compromisso c) =>
        c.Remoto?.Ausente != true && !c.FusoPendente && !Intercambio.Cancelado(c);

    internal static bool Ocorre(Compromisso c, DateTime dia)
    {
        if (c.SemData || !Ativo(c)) return false;
        if (c.Tarefa) return Data(c, c.Fim ?? c.Inicio) == dia.Date;
        var inicio = Data(c, c.Inicio);
        if (inicio == dia.Date) return true;
        if (inicio > dia.Date || c.Fim == null) return false;
        // Em iCalendar, DTEND de evento de dia inteiro é exclusivo.
        return (c.DiaInteiro ? c.Fim.Value.Date : c.Fim.Value.LocalDateTime) > dia.Date;
    }

    internal static DateTime Data(Compromisso c, DateTimeOffset valor) => c.DiaInteiro ? valor.Date : valor.LocalDateTime.Date;

    internal static string Quando(Compromisso c)
    {
        if (c.FusoPendente) return "Fuso não reconhecido. Confira o ICS original.";
        if (!c.Tarefa && c.SemData) return "Sem data";
        if (c.SemData) return "Sem prazo";
        if (c.Tarefa)
        {
            var data = c.Fim ?? c.Inicio;
            return c.DiaInteiro ? data.ToString("dd/MM/yyyy") : data.LocalDateTime.ToString("dd/MM/yyyy · HH:mm");
        }
        if (c.DiaInteiro)
            return c.Fim is { } fim && (fim.Date - c.Inicio.Date).TotalDays > 1
                ? $"{c.Inicio:dd/MM/yyyy} a {fim.AddDays(-1):dd/MM/yyyy} · Dia inteiro"
                : $"{c.Inicio:dd/MM/yyyy} · Dia inteiro";
        var de = c.Inicio.LocalDateTime;
        return de.ToString("dd/MM/yyyy · HH:mm") + (c.Fim?.LocalDateTime is { } ate ?
            " – " + ate.ToString(ate.Date == de.Date ? "HH:mm" : "dd/MM/yyyy HH:mm") : "");
    }

    internal static Preferencias Alterar(Preferencias p, string conta, PessoaCorreio? anterior, PessoaCorreio? novo)
    {
        var revisao = Atualizar(p.Pessoas, conta, anterior, novo, c => c.ContaId);
        if (anterior != null && (anterior.Enderecos != novo?.Enderecos || anterior.Grupo != novo?.Grupo))
            Intercambio.AtualizarGrupos(revisao, anterior);
        return p with { Pessoas = revisao };
    }

    internal static Preferencias Alterar(Preferencias p, string conta, Compromisso? anterior, Compromisso? novo) =>
        p with { Agenda = Atualizar(p.Agenda, conta, anterior, novo, c => c.ContaId) };

    static T[] Atualizar<T>(T[] atuais, string conta, T? anterior, T? novo, Func<T, string> origem) where T : class
    {
        if (anterior == null)
        {
            if (novo == null || origem(novo) != conta) throw Conflito();
            return [.. atuais, novo];
        }
        if (!DaConta(origem(anterior), conta) || novo != null && origem(novo) != origem(anterior)) throw Conflito();
        int i = Array.FindIndex(atuais, a => ReferenceEquals(a, anterior));
        if (i < 0)
        {
            i = Array.IndexOf(atuais, anterior);
            if (i < 0 || i != Array.LastIndexOf(atuais, anterior)) throw Conflito();
        }
        if (novo == null) return [.. atuais.AsSpan(0, i), .. atuais.AsSpan(i + 1)];
        var revisao = (T[])atuais.Clone();
        revisao[i] = novo;
        return revisao;
    }
}
