using System.Globalization;
using System.Text;
using System.Xml;
using MimeKit;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Migracao;

/// <summary>vCard e iCalendar como dados. Não segue URI, não aceita convites nem executa alarmes.</summary>
public static class Intercambio
{
    internal const int Limite = 8 * 1024 * 1024;
    static readonly CultureInfo Invariante = CultureInfo.InvariantCulture;
    sealed record Campo(string Chave, string Valor, string[] Parametros)
    {
        public string? Parametro(string chave) => Parametros.FirstOrDefault(p =>
            p.StartsWith(chave + "=", StringComparison.OrdinalIgnoreCase))?[(chave.Length + 1)..].Trim('"');
    }

    static async Task<string> LerAsync(Stream entrada, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var bloco = new byte[32 * 1024];
        int lidos;
        while ((lidos = await entrada.ReadAsync(bloco, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + lidos > Limite) throw new InvalidDataException("O arquivo de intercâmbio ultrapassa 8 MiB.");
            buffer.Write(bloco, 0, lidos);
        }
        buffer.Position = 0;
        using var texto = new StreamReader(buffer, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: true);
        return await texto.ReadToEndAsync(ct).ConfigureAwait(false);
    }

    static IEnumerable<string> Linhas(string conteudo)
    {
        var atual = new StringBuilder();
        bool codificado = false;
        using var leitor = new StringReader(conteudo);
        while (leitor.ReadLine() is { } linha)
        {
            if (codificado && atual.Length > 0 && atual[^1] == '=')
            {
                atual.Length--;
                atual.Append(linha);
            }
            else if (linha.Length > 0 && linha[0] is ' ' or '\t' && atual.Length > 0)
                atual.Append(linha.AsSpan(1));
            else
            {
                if (atual.Length > 0) yield return atual.ToString();
                atual.Clear();
                atual.Append(linha);
                codificado = linha.Contains(";ENCODING=QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase);
            }
        }
        if (atual.Length > 0) yield return atual.ToString();
    }

    static Campo? Interpretar(string linha)
    {
        bool aspas = false;
        int i = 0;
        for (; i < linha.Length; i++)
        {
            if (linha[i] == '"') aspas = !aspas;
            if (!aspas && linha[i] == ':') break;
        }
        if (i < 1 || i >= linha.Length || i > 4096) return null;
        var partes = linha[..i].Split(';');
        var chave = partes[0].Split('.')[^1].ToUpperInvariant();
        var campo = new Campo(chave, linha[(i + 1)..], partes[1..]);
        if (string.Equals(campo.Parametro("ENCODING"), "QUOTED-PRINTABLE", StringComparison.OrdinalIgnoreCase))
        {
            var bytes = Encoding.ASCII.GetBytes(campo.Valor);
            int pos = 0;
            for (int j = 0; j < bytes.Length; j++)
            {
                if (bytes[j] == '=' && j + 2 < bytes.Length &&
                    byte.TryParse(campo.Valor.AsSpan(j + 1, 2), NumberStyles.HexNumber, Invariante, out var b))
                {
                    bytes[pos++] = b;
                    j += 2;
                }
                else bytes[pos++] = bytes[j];
            }
            campo = campo with { Valor = CorreioMailKit.Codificacao(campo.Parametro("CHARSET")).GetString(bytes, 0, pos) };
        }
        return campo;
    }

    sealed record FusoArquivo(TimeZoneInfo Zona, string Declaracao);
    sealed record Componente(string Tipo, List<Campo> Campos, string Original, string? Metodo)
    {
        public IReadOnlyDictionary<string, FusoArquivo>? Fusos { get; init; }
        public string? Antes { get; init; }
        public string? Depois { get; init; }
        public Campo? Obter(string nome) => Campos.FirstOrDefault(c => c.Chave == nome);
        public string Texto(string nome) => Desescapar(Obter(nome)?.Valor ?? "");
        public string Id => Texto("UID") is { Length: > 0 } uid ? uid : Conversas.ChaveLocal(Tipo, Original);
    }

    static IEnumerable<Componente> Componentes(string dados, bool agenda, CancellationToken ct)
    {
        string? tipo = null;
        string? metodo = null;
        int calendario = 0;
        Componente? unico = null;
        StringBuilder? antes = null, depois = null;
        int nivel = 0;
        var campos = new List<Campo>();
        var original = new StringBuilder();
        Dictionary<string, FusoArquivo>? fusos = null;
        StringBuilder? declaracao = null;
        List<Campo>? fuso = null;
        foreach (var linha in Linhas(dados))
        {
            ct.ThrowIfCancellationRequested();
            var campo = Interpretar(linha);
            if (campo is null) continue;
            // METHOD pertence ao VCALENDAR. Ignorar extensões dentro de VTIMEZONE, VALARM e outros
            // componentes e não transportar a intenção de um calendário para o próximo no arquivo.
            if (agenda && tipo == null)
            {
                if (campo.Chave == "BEGIN" && campo.Valor.Equals("VCALENDAR", StringComparison.OrdinalIgnoreCase))
                {
                    if (calendario != 0) throw new InvalidDataException("Há um calendário dentro de outro.");
                    calendario = 1;
                    metodo = null;
                    fusos = new(StringComparer.Ordinal);
                    antes = new StringBuilder("BEGIN:VCALENDAR\r\n");
                    continue;
                }
                if (calendario == 1 && campo.Chave == "BEGIN" &&
                    campo.Valor.Equals("VTIMEZONE", StringComparison.OrdinalIgnoreCase))
                {
                    fuso = [];
                    declaracao = new();
                }
                if (declaracao != null) declaracao.Append(linha).Append("\r\n");
                if (fuso != null && fuso.Count <= 128) fuso.Add(campo);
                if (calendario == 2 && campo.Chave == "END" &&
                    campo.Valor.Equals("VTIMEZONE", StringComparison.OrdinalIgnoreCase) && fuso != null)
                {
                    if (FusoFixo(fuso) is { } zona && declaracao is { Length: <= 1024 })
                        fusos!.TryAdd(zona.Id, new(zona, declaracao.ToString()));
                    fuso = null;
                    declaracao = null;
                }
                if (calendario > 0 && campo.Chave == "END")
                {
                    if (--calendario == 0)
                    {
                        if (!campo.Valor.Equals("VCALENDAR", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("O fim do calendário não confere.");
                        if (unico != null)
                            yield return unico with { Metodo = metodo, Antes = antes!.ToString(),
                                Depois = depois!.Append("END:VCALENDAR\r\n").ToString() };
                        unico = null;
                        fusos = null;
                        antes = depois = null;
                        metodo = null;
                    }
                    else (depois ?? antes)?.Append(linha).Append("\r\n");
                    continue;
                }
                if (calendario > 0 && campo.Chave == "BEGIN" &&
                    (calendario > 1 || campo.Valor.ToUpperInvariant() is not ("VEVENT" or "VTODO")))
                {
                    if (++calendario > 20) throw new InvalidDataException("Há seções aninhadas em excesso.");
                    (depois ?? antes)?.Append(linha).Append("\r\n");
                    continue;
                }
                if (calendario == 1 && campo.Chave == "METHOD")
                {
                    string token = campo.Valor.Trim().ToUpperInvariant();
                    if (metodo != null || token.Length is 0 or > 32 || !token.All(char.IsAsciiLetter))
                        throw new InvalidDataException("Método de calendário inválido ou repetido.");
                    metodo = token;
                    (depois ?? antes)?.Append("METHOD:").Append(token).Append("\r\n");
                    continue;
                }
                if (calendario > 0 && campo.Chave != "BEGIN")
                {
                    (depois ?? antes)?.Append(linha).Append("\r\n");
                    continue;
                }
                if (unico != null)
                {
                    // Uma coleção não pode multiplicar um VTIMEZONE grande por milhares de itens.
                    // Conserve a moldura completa somente para um recurso de calendário unitário.
                    yield return unico;
                    unico = null;
                    antes = depois = null;
                }
            }
            if (campo.Chave == "BEGIN")
            {
                if (tipo is null)
                {
                    var nome = campo.Valor.ToUpperInvariant();
                    if (agenda ? nome is not ("VEVENT" or "VTODO") : nome != "VCARD") continue;
                    tipo = nome;
                }
                if (++nivel > 20) throw new InvalidDataException("Há seções aninhadas em excesso.");
            }
            if (tipo is null) continue;
            original.Append(linha).Append("\r\n");
            if (campo.Chave == "END" && --nivel == 0)
            {
                if (!campo.Valor.Equals(tipo, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("O fim da seção não confere.");
                var item = new Componente(tipo, campos, original.ToString(), metodo) { Fusos = fusos };
                if (antes != null)
                {
                    unico = item;
                    depois = new StringBuilder();
                }
                else yield return item;
                tipo = null;
                campos = [];
                original.Clear();
            }
            else if (nivel == 1 && campo.Chave is not ("BEGIN" or "END")) campos.Add(campo);
        }
        if (tipo != null || calendario != 0) throw new InvalidDataException("Arquivo incompleto. Falta o fim de uma seção.");
    }

    static string Desescapar(string valor)
    {
        if (!valor.Contains('\\')) return valor;
        var texto = new StringBuilder();
        for (int i = 0; i < valor.Length; i++)
        {
            if (valor[i] == '\\' && i + 1 < valor.Length)
                texto.Append(valor[++i] is 'n' or 'N' ? '\n' : valor[i]);
            else texto.Append(valor[i]);
        }
        return texto.ToString();
    }

    static string Escapar(string valor) => valor.Replace("\\", "\\\\").ReplaceLineEndings("\\n")
        .Replace(",", "\\,").Replace(";", "\\;").Replace("\0", "");

    internal static string Dobrar(string original)
    {
        // RFC 6350 / RFC 5545 usam 75 octetos, preservando cada escalar UTF-8.
        var destino = new StringBuilder();
        foreach (var linha in Linhas(original))
        {
            int bytes = 0;
            foreach (var caractere in linha.EnumerateRunes())
            {
                if (bytes + caractere.Utf8SequenceLength > 75)
                {
                    destino.Append("\r\n ");
                    bytes = 1;
                }
                destino.Append(caractere);
                bytes += caractere.Utf8SequenceLength;
            }
            destino.Append("\r\n");
        }
        return destino.ToString();
    }

    public static async Task<PessoaCorreio[]> LerVCardAsync(Stream entrada, string contaId, string origem, CancellationToken ct)
    {
        var dados = await LerAsync(entrada, ct).ConfigureAwait(false);
        return LerVCard(dados, contaId, origem, ct);
    }

    internal static PessoaCorreio[] LerVCard(string dados, string contaId, string origem, CancellationToken ct)
    {
        var cartoes = Componentes(dados, false, ct).ToArray();
        if (cartoes.Length == 0) throw new InvalidDataException("Nenhum contato vCard foi encontrado.");
        var enderecos = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var cartao in cartoes)
        {
            var emails = Emails(cartao);
            if (!enderecos.TryAdd(LimparId(cartao.Id), emails)) enderecos[LimparId(cartao.Id)] = [];
        }

        var pessoas = new List<PessoaCorreio>();
        foreach (var cartao in cartoes)
        {
            var membros = cartao.Campos.Where(c => c.Chave is "MEMBER" or "X-ADDRESSBOOKSERVER-MEMBER").ToArray();
            var grupo = membros.Length > 0 || cartao.Texto("KIND").Equals("group", StringComparison.OrdinalIgnoreCase) ||
                cartao.Texto("X-ADDRESSBOOKSERVER-KIND").Equals("group", StringComparison.OrdinalIgnoreCase);
            var emails = Resolver(cartao, membros, enderecos);
            var nome = cartao.Texto("FN");
            if (nome.Length == 0)
            {
                var partes = cartao.Texto("N").Split(';');
                nome = string.Join(' ', partes.Skip(1).Append(partes[0]).Where(s => s.Length > 0)).Trim();
            }
            if (nome.Length == 0) nome = emails.FirstOrDefault() ?? "Contato sem nome";
            pessoas.Add(new(contaId, nome, string.Join(", ", emails), cartao.Texto("TEL"), cartao.Texto("ORG"),
                Dobrar(cartao.Original), origem + "/" + cartao.Id) { Grupo = grupo });
        }
        return [.. pessoas];
    }

    static string LimparId(string id) => id.StartsWith("urn:uuid:", StringComparison.OrdinalIgnoreCase) ? id[9..] : id;
    static string[] Emails(Componente cartao) => cartao.Campos.Where(c => c.Chave == "EMAIL")
        .Select(c => Email(c.Valor.Trim())).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    static HashSet<string> Resolver(Componente cartao, Campo[] membros, Dictionary<string, string[]> enderecos)
    {
        var emails = new HashSet<string>(Emails(cartao), StringComparer.OrdinalIgnoreCase);
        foreach (var membro in membros)
        {
            if (membro.Valor.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            {
                if (Email(membro.Valor) is { } direto) emails.Add(direto);
            }
            else if (enderecos.TryGetValue(LimparId(membro.Valor), out var referencias)) emails.UnionWith(referencias);
            else if (Email(membro.Valor) is { } email) emails.Add(email);
        }
        return emails;
    }

    // O vCard original preserva os vínculos MEMBER. O compositor lê os endereços
    // resolvidos, que devem acompanhar a mesma alteração do catálogo sem esperar novo GET.
    internal static void AtualizarGrupos(PessoaCorreio[] revisao, PessoaCorreio anterior)
    {
        if (anterior.Remoto?.Ausente == true || anterior.VCard == null || anterior.Origem == null) return;
        bool MesmoCatalogo(PessoaCorreio item) => item.ContaId == anterior.ContaId && item.VCard != null &&
            item.Remoto?.Ausente != true && item.Remoto?.ProvedorId == anterior.Remoto?.ProvedorId;
        if (!revisao.Any(p => p.Grupo && MesmoCatalogo(p))) return;
        static Componente? Ler(PessoaCorreio item)
        {
            // Um catálogo antigo pode ter mantido os campos avulsos de um vCard incompleto.
            try { return Componentes(item.VCard!, false, default).FirstOrDefault(); }
            catch (InvalidDataException) { return null; }
        }
        if (Ler(anterior) is not { } origem || !anterior.Origem.EndsWith("/" + origem.Id, StringComparison.Ordinal)) return;
        string prefixo = anterior.Origem[..^origem.Id.Length];
        string uid = LimparId(origem.Id);
        bool DaColecao(PessoaCorreio p) => MesmoCatalogo(p) && p.Origem?.StartsWith(prefixo, StringComparison.Ordinal) == true;
        Dictionary<string, string[]>? enderecos = null;
        for (int i = 0; i < revisao.Length; i++)
        {
            var grupo = revisao[i];
            if (!grupo.Grupo || !DaColecao(grupo) || Ler(grupo) is not { } cartao || grupo.Origem != prefixo + cartao.Id) continue;
            var membros = cartao.Campos.Where(c => c.Chave is "MEMBER" or "X-ADDRESSBOOKSERVER-MEMBER").ToArray();
            if (!membros.Any(m => !m.Valor.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) &&
                LimparId(m.Valor).Equals(uid, StringComparison.OrdinalIgnoreCase))) continue;
            if (enderecos == null)
            {
                enderecos = new(StringComparer.OrdinalIgnoreCase);
                foreach (var pessoa in revisao.Where(DaColecao))
                {
                    if (Ler(pessoa) is not { } contato || pessoa.Origem != prefixo + contato.Id) continue;
                    string id = LimparId(contato.Id);
                    if (!enderecos.TryAdd(id, Emails(contato))) enderecos[id] = [];
                }
                // Um UID removido também pode ter a aparência de um endereço.
                enderecos.TryAdd(uid, []);
            }
            var atual = string.Join(", ", Resolver(cartao, membros, enderecos));
            if (grupo.Enderecos != atual) revisao[i] = grupo with { Enderecos = atual };
        }
    }

    internal static string? Email(string texto)
    {
        if (texto.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)) texto = texto[7..];
        return !texto.Any(char.IsControl) && MailboxAddress.TryParse(texto.Trim(), out var caixa) &&
            !string.IsNullOrEmpty(caixa.Domain) ? caixa.Address : null;
    }

    // Uma exportação avulsa não acompanha o catálogo necessário para resolver os UID.
    // O arquivo inclui somente os membros do grupo que aparecem na ficha.
    internal static string ExportarVCard(PessoaCorreio pessoa) =>
        !pessoa.Grupo && pessoa.VCard != null ? pessoa.VCard : VCard(pessoa);

    public static string VCard(PessoaCorreio pessoa) => VCard(pessoa, null);

    internal static string VCard(PessoaCorreio pessoa, PessoaCorreio? anterior)
    {
        var cartao = pessoa.VCard is { Length: > 0 } bruto ? Componentes(bruto, false, default).Single() : null;
        var versao = !pessoa.Grupo && cartao?.Texto("VERSION") == "3.0" ? "3.0" : "4.0";
        var texto = new StringBuilder($"BEGIN:VCARD\r\nVERSION:{versao}\r\n");
        void CampoTexto(string chave, string? valor)
        {
            if (!string.IsNullOrWhiteSpace(valor)) texto.Append(chave).Append(':').Append(Escapar(valor)).Append("\r\n");
        }
        CampoTexto("UID", cartao?.Texto("UID") is { Length: > 0 } id ? id :
            Conversas.ChaveLocal(pessoa.ContaId, pessoa.Origem ?? pessoa.Nome + pessoa.Enderecos));
        // O formulário oferece o primeiro telefone/empresa e os e-mails resolvidos. Não
        // eliminar números secundários, grupos item1, TYPE/PREF ou vínculos por UID ao
        // corrigir um campo diferente. O vCard de origem continua sendo a referência.
        var novos = new Dictionary<string, string?> { ["FN"] = pessoa.Nome, ["TEL"] = pessoa.Telefone, ["ORG"] = pessoa.Empresa };
        var preservarLista = anterior?.VCard != null && anterior.VCard == pessoa.VCard &&
            anterior.Grupo == pessoa.Grupo && anterior.Enderecos == pessoa.Enderecos;
        var enderecos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!preservarLista && InternetAddressList.TryParse(pessoa.Enderecos, out var lista))
            foreach (var mail in lista.Mailboxes) enderecos.Add(mail.Address);
        if (pessoa.Grupo && !preservarLista) CampoTexto("KIND", "group");
        int nivel = 0;
        if (cartao != null)
            foreach (var linha in Linhas(cartao.Original))
            {
                var campo = Interpretar(linha);
                if (campo?.Chave == "BEGIN") nivel++;
                if (nivel > 1) texto.Append(linha).Append("\r\n");
                if (campo?.Chave == "END") nivel--;
                if (nivel > 1) continue;
                if (campo == null || campo.Chave is "BEGIN" or "VERSION" or "UID" or "END") continue;
                if (novos.Remove(campo.Chave, out var novo) && novo != Desescapar(campo.Valor))
                {
                    // Um valor alterado é emitido em UTF-8. Nenhum parâmetro de
                    // codificação da versão anterior deve mudar sua interpretação.
                    var cabecalho = campo.Parametro("ENCODING") != null || campo.Parametro("CHARSET") != null
                        ? campo.Chave : linha[..(linha.Length - campo.Valor.Length - 1)];
                    CampoTexto(cabecalho, novo);
                    continue;
                }
                if (!preservarLista)
                {
                    if (campo.Chave is "KIND" or "X-ADDRESSBOOKSERVER-KIND") continue;
                    if (campo.Chave is "EMAIL" or "MEMBER" or "X-ADDRESSBOOKSERVER-MEMBER")
                    {
                        // Grupo exportado sem a coleção de origem usa os endereços já
                        // resolvidos, na ordem apresentada, inclusive os membros por UID.
                        if (pessoa.Grupo || campo.Chave != "EMAIL" || Email(campo.Valor) is not { } email ||
                            !enderecos.Remove(email)) continue;
                    }
                }
                texto.Append(linha).Append("\r\n");
            }
        foreach (var (chave, valor) in novos) CampoTexto(chave, valor);
        foreach (var endereco in enderecos)
            CampoTexto(pessoa.Grupo ? "MEMBER" : "EMAIL", (pessoa.Grupo ? "mailto:" : "") + endereco);
        return Dobrar(texto.Append("END:VCARD\r\n").ToString());
    }

    // Um identificador particular pode descrever um deslocamento constante.
    // Uma transição ou recorrência desconhecida não pode ser tratada como fixa.
    static TimeZoneInfo? FusoFixo(List<Campo> campos)
    {
        if (campos.Count > 128 || campos.Any(c => c.Chave is "RRULE" or "RDATE" ||
            c.Chave == "BEGIN" && c.Valor.Equals("DAYLIGHT", StringComparison.OrdinalIgnoreCase))) return null;
        var id = campos.FirstOrDefault(c => c.Chave == "TZID")?.Valor;
        var valores = campos.Where(c => c.Chave == "TZOFFSETTO").ToArray();
        if (string.IsNullOrWhiteSpace(id) || id.Length > 255 || id.Any(char.IsControl) ||
            valores is not [var valor] || valor.Valor.Length != 5 || valor.Valor[0] is not ('+' or '-') ||
            campos.FirstOrDefault(c => c.Chave == "TZOFFSETFROM")?.Valor != valor.Valor ||
            !TimeSpan.TryParseExact(valor.Valor[1..], "hhmm", Invariante, out var offset) ||
            offset > TimeSpan.FromHours(14)) return null;
        return TimeZoneInfo.CreateCustomTimeZone(id, valor.Valor[0] == '-' ? -offset : offset, id, id);
    }

    static TimeZoneInfo Zona(Campo campo, Componente item)
    {
        if (campo.Valor.EndsWith('Z')) return TimeZoneInfo.Utc;
        var id = campo.Parametro("TZID");
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Local;
        if (item.Fusos?.TryGetValue(id, out var fuso) == true) return fuso.Zona;
        return TimeZoneInfo.FindSystemTimeZoneById(id);
    }

    static DateTimeOffset Instante(Campo campo, Componente item)
    {
        var valor = campo.Valor;
        if (!DateTime.TryParseExact(valor.TrimEnd('Z'), ["yyyyMMdd", "yyyyMMdd'T'HHmm", "yyyyMMdd'T'HHmmss"],
                Invariante, DateTimeStyles.None, out var local))
            throw new InvalidDataException("Data inválida no calendário.");
        if (valor.EndsWith('Z')) return new DateTimeOffset(local, TimeSpan.Zero);
        var zona = Zona(campo, item);
        if (zona.IsInvalidTime(local)) throw new InvalidDataException("Horário inexistente no fuso informado.");
        return new DateTimeOffset(local, zona.GetUtcOffset(local));
    }

    static (DateTimeOffset Inicio, DateTimeOffset? Fim, bool SemData, bool DiaInteiro) Datas(Componente item)
    {
        bool tarefa = item.Tipo == "VTODO";
        var de = item.Obter("DTSTART");
        var ate = item.Obter(tarefa ? "DUE" : "DTEND");
        if (de == null && !tarefa && !Cancelado(item)) throw new InvalidDataException("O compromisso não informa o início.");
        var data = de ?? ate;
        var inicio = data is null ? DateTimeOffset.MinValue : Instante(data, item);
        DateTimeOffset? fim = ate is null ? null : Instante(ate, item);
        if (fim == null && data != null && item.Obter("DURATION") is { } duracao)
        {
            // Dias e semanas são nominais no fuso de DTSTART. Só as unidades
            // após T contam tempo decorrido, inclusive quando o relógio muda.
            var intervalo = duracao.Valor.StartsWith('+') ? duracao.Valor[1..] : duracao.Valor;
            if (intervalo == "P") throw new InvalidDataException("Duração inválida no calendário.");
            var zona = Zona(data, item);
            var baseLocal = inicio;
            int separador = intervalo.IndexOfAny(['D', 'W']);
            if (separador > 1 && intervalo.StartsWith('P') &&
                int.TryParse(intervalo[1..separador], NumberStyles.None, Invariante, out var dias))
            {
                var local = inicio.DateTime.AddDays(dias * (intervalo[separador] == 'W' ? 7d : 1d));
                if (zona.IsInvalidTime(local)) throw new InvalidDataException("Fim inexistente no fuso informado.");
                baseLocal = new(local, zona.GetUtcOffset(local));
                intervalo = "P" + intervalo[(separador + 1)..];
            }
            fim = intervalo == "P" ? baseLocal : TimeZoneInfo.ConvertTime(baseLocal + XmlConvert.ToTimeSpan(intervalo), zona);
        }
        return (inicio, fim, data is null, data?.Valor.Length == 8);
    }

    static bool Cancelado(Componente item) => item.Metodo == "CANCEL" ||
        item.Texto("STATUS").Equals("CANCELLED", StringComparison.OrdinalIgnoreCase);

    internal static bool Cancelado(Compromisso evento) => evento.Ics is { } dados &&
        dados.Contains("CANCEL", StringComparison.OrdinalIgnoreCase) &&
        Componentes(dados, true, default).FirstOrDefault() is { } item && Cancelado(item);

    internal static int Sequencia(Compromisso evento)
    {
        if (evento.Ics is not { } dados ||
            Componentes(dados, true, default).FirstOrDefault()?.Obter("SEQUENCE") is not { } campo) return 0;
        return int.TryParse(campo.Valor, NumberStyles.None, Invariante, out var valor) ? valor : -1;
    }

    static bool Concluida(Componente item) =>
        item.Texto("STATUS").Equals("COMPLETED", StringComparison.OrdinalIgnoreCase) ||
        item.Obter("COMPLETED") != null || item.Texto("PERCENT-COMPLETE") == "100";

    internal static string? Instancia(Compromisso evento)
    {
        if (evento.Ics is not { } dados || !dados.Contains("RECURRENCE-ID", StringComparison.OrdinalIgnoreCase))
            return null;
        return Componentes(dados, true, default).FirstOrDefault()?.Obter("RECURRENCE-ID")?.Valor;
    }

    public static async Task<Compromisso[]> LerIcsAsync(Stream entrada, string contaId, string origem, CancellationToken ct)
    {
        var dados = await LerAsync(entrada, ct).ConfigureAwait(false);
        var eventos = new List<Compromisso>();
        foreach (var item in Componentes(dados, true, ct))
        {
            bool tarefa = item.Tipo == "VTODO";
            bool semFuso = false;
            (DateTimeOffset inicio, DateTimeOffset? fim, bool semData, bool diaInteiro) datas;
            try { datas = Datas(item); }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                // Um TZID desconhecido não invalida os outros itens da coleção.
                // Conserve o ICS para conferência sem projetar uma data inventada.
                semFuso = true;
                datas = (DateTimeOffset.MinValue, null, true, false);
            }
            var (inicio, fim, semData, diaInteiro) = datas;
            var concluido = Concluida(item);
            var sufixo = item.Obter("RECURRENCE-ID") is { } instancia ? "/" + instancia.Valor : "";
            eventos.Add(new(contaId, item.Id, item.Texto("SUMMARY"), inicio, fim, item.Texto("DESCRIPTION"),
                item.Texto("LOCATION"), tarefa, concluido, Calendario(item.Original, item), origem + "/" + item.Id + sufixo)
            { SemData = semData, DiaInteiro = diaInteiro, FusoPendente = semFuso });
        }
        if (eventos.Count == 0) throw new InvalidDataException("Nenhum compromisso ou tarefa foi encontrado.");
        return [.. eventos];
    }

    static string Calendario(string componente, Componente? item)
    {
        if (item?.Antes != null) return Dobrar(item.Antes + componente + item.Depois);
        // Na separação de uma coleção, só repetir as declarações fixas pequenas
        // usadas nas datas deste compromisso. O ICS exportado continua autônomo.
        var fusos = item?.Fusos is not { Count: > 0 } zonas ? "" : string.Concat(item.Campos
            .Where(c => c.Chave is "DTSTART" or "DTEND" or "DUE").Select(c => c.Parametro("TZID"))
            .OfType<string>().Distinct().Take(3).Select(id => zonas.GetValueOrDefault(id)?.Declaracao));
        return Dobrar("BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//PMVNI//Correio//PT-BR\r\n" +
            (item?.Metodo == null ? "" : "METHOD:" + item.Metodo + "\r\n") + fusos + componente + "END:VCALENDAR\r\n");
    }

    public static string Ics(Compromisso evento)
    {
        if (evento.FusoPendente && evento.Ics != null) return evento.Ics;
        string tipo = evento.Tarefa ? "VTODO" : "VEVENT";
        var texto = new StringBuilder("BEGIN:" + tipo + "\r\n");
        void Adicionar(string nome, string valor)
        {
            if (valor.Length > 0) texto.Append(nome).Append(':').Append(Escapar(valor)).Append("\r\n");
        }
        void Data(string campo, DateTimeOffset instante)
        {
            if (evento.DiaInteiro) Adicionar(campo + ";VALUE=DATE", instante.ToString("yyyyMMdd", Invariante));
            else Adicionar(campo, instante.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", Invariante));
        }
        var anterior = evento.Ics is { Length: > 0 } bruto ? Componentes(bruto, true, default).FirstOrDefault() : null;
        var manterDatas = anterior?.Tipo == tipo &&
            Datas(anterior) == (evento.Inicio, evento.Fim, evento.SemData, evento.DiaInteiro);
        var manterTitulo = anterior?.Texto("SUMMARY") == evento.Titulo;
        var manterDescricao = anterior?.Texto("DESCRIPTION") == evento.Descricao;
        var manterLocal = anterior?.Texto("LOCATION") == evento.Local;
        Adicionar("UID", evento.Id);
        Adicionar("DTSTAMP", DateTimeOffset.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", Invariante));
        if (!manterTitulo) Adicionar("SUMMARY", evento.Titulo);
        if (!manterDatas && !evento.SemData) Data("DTSTART", evento.Inicio);
        if (!manterDatas && evento.Fim is { } fim) Data(evento.Tarefa ? "DUE" : "DTEND", fim);
        if (!manterDescricao) Adicionar("DESCRIPTION", evento.Descricao);
        if (!manterLocal) Adicionar("LOCATION", evento.Local);
        // Alterar título, data ou descrição não altera progresso, cancelamento
        // nem o instante de conclusão informado pelo provedor da tarefa.
        bool mudarEstado = evento.Tarefa && (anterior?.Tipo != tipo || Concluida(anterior) != evento.Concluido);
        if (mudarEstado) Adicionar("STATUS", evento.Concluido ? "COMPLETED" : "NEEDS-ACTION");
        if (anterior != null)
        {
            int nivel = 0;
            foreach (var linha in Linhas(anterior.Original))
            {
                var chave = Interpretar(linha)?.Chave;
                if (chave == "BEGIN") nivel++;
                if (nivel > 1 || chave switch
                {
                    "BEGIN" or "END" or "UID" or "DTSTAMP" => false,
                    "DTSTART" or "DTEND" or "DURATION" or "DUE" => manterDatas,
                    "SUMMARY" => manterTitulo, "DESCRIPTION" => manterDescricao, "LOCATION" => manterLocal,
                    "STATUS" or "PERCENT-COMPLETE" or "COMPLETED" => !mudarEstado,
                    _ => true
                })
                    texto.Append(linha).Append("\r\n");
                if (chave == "END") nivel--;
            }
        }
        return Calendario(texto.Append("END:").Append(tipo).Append("\r\n").ToString(), anterior);
    }
}
