using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Pmvni.Correio.Migracao;

internal sealed partial class LeitorDePerfil
{
    internal async Task LerDadosAsync(IReadOnlyList<EntradaPerfil> arquivos, CancellationToken ct)
    {
        var catalogos = Identificadores(PrefixoContato)
            .Select(id => (Id: id, Arquivo: Valor(PrefixoContato + id + ".filename")))
            .Where(x => x.Arquivo.Length > 0).ToLookup(x => x.Arquivo, Igual);
        foreach (var entrada in arquivos)
        {
            ct.ThrowIfCancellationRequested();
            if (entrada.Pasta) continue;
            var nome = entrada.Relativo.Replace('\\', '/');
            var minusculo = nome.ToLowerInvariant();
            try
            {
                if (minusculo.EndsWith(".sqlite") && !nome.Contains('/') &&
                    (minusculo.StartsWith("abook") || minusculo == "history.sqlite" || catalogos.Contains(nome)))
                {
                    var registro = catalogos[nome].ToArray();
                    var provedor = registro.Length == 1 ? provedores.Find(p => p.Id == OrigemPerfil + "contatos/" + registro[0].Id) : null;
                    await ConsultarCopiaAsync(entrada, db => LerContatos(db, provedor?.Id ?? OrigemPerfil + nome, ct), ct)
                        .ConfigureAwait(false);
                }
                else if (minusculo is "calendar-data/local.sqlite" or "calendar-data/cache.sqlite")
                    await ConsultarCopiaAsync(entrada, db => LerAgenda(db, ct), ct).ConfigureAwait(false);
                else if ((minusculo.EndsWith(".vcf") || minusculo.EndsWith(".ics")) &&
                    (!nome.Contains('/') || minusculo.StartsWith("calendar-data/") || minusculo.StartsWith("addressbooks/")))
                {
                    await using var fonte = File.OpenRead(MigradorCorreio.Resolver(Raiz, entrada.Relativo));
                    if (minusculo.EndsWith(".vcf"))
                        pessoas.AddRange(await Intercambio.LerVCardAsync(fonte, "", OrigemPerfil + nome, ct).ConfigureAwait(false));
                    else
                        agenda.AddRange(await Intercambio.LerIcsAsync(fonte, "", OrigemPerfil + nome, ct).ConfigureAwait(false));
                }
                else if (minusculo.EndsWith(".mab"))
                    Avisar("Catálogo antigo MAB preservado. Revise os contatos no perfil anterior.");
            }
            catch (Exception e) when (e is SqliteException or InvalidDataException or FormatException or
                TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException or OverflowException)
            {
                Avisar("Um catálogo ou calendário não pôde ser lido integralmente. Confira a cópia protegida.");
            }
        }
    }

    // Mesmo com Mode=ReadOnly o SQLite pode precisar de arquivos auxiliares para WAL.
    // Toda abertura ocorre em uma cópia de trabalho descartável, nunca no perfil ou no backup verificado.
    async Task ConsultarCopiaAsync(EntradaPerfil entrada, Action<SqliteConnection> ler, CancellationToken ct)
    {
        var dir = MigradorCorreio.Resolver(Path.GetDirectoryName(Raiz)!, "leitura-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var banco = Path.Combine(dir, "dados.sqlite");
        try
        {
            foreach (var sufixo in new[] { "", "-wal", "-journal" })
            {
                var fonte = MigradorCorreio.Resolver(Raiz, entrada.Relativo + sufixo);
                if (!File.Exists(fonte)) continue;
                await using var origem = File.OpenRead(fonte);
                await using var destino = new FileStream(banco + sufixo, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await origem.CopyToAsync(destino, ct).ConfigureAwait(false);
            }
            var opcoes = new SqliteConnectionStringBuilder
            {
                DataSource = banco, Mode = SqliteOpenMode.ReadOnly, Pooling = false, Cache = SqliteCacheMode.Private, DefaultTimeout = 3
            };
            using var db = new SqliteConnection(opcoes.ConnectionString);
            db.Open();
            using var comando = db.CreateCommand();
            comando.CommandText = "PRAGMA trusted_schema=OFF; PRAGMA query_only=ON;";
            comando.ExecuteNonQuery();
            ler(db);
        }
        finally
        {
            foreach (var sufixo in new[] { "", "-wal", "-shm", "-journal" }) File.Delete(banco + sufixo);
            Directory.Delete(dir, false);
        }
    }

    static HashSet<string> Tabelas(SqliteConnection db) => LinhasBanco(db,
        "SELECT name FROM sqlite_schema WHERE type='table' AND sql LIKE 'CREATE TABLE %'", default)
        .Select(linha => linha["name"]).ToHashSet(Igual);

    // Consultas com nomes fixos. Não preparar SQL encontrado no perfil.
    static IEnumerable<Dictionary<string, string>> LinhasBanco(SqliteConnection db, string sql, CancellationToken ct)
    {
        using var comando = db.CreateCommand();
        comando.CommandText = sql;
        using var leitor = comando.ExecuteReader();
        while (leitor.Read())
        {
            ct.ThrowIfCancellationRequested();
            var linha = new Dictionary<string, string>(Igual);
            for (int i = 0; i < leitor.FieldCount; i++)
            {
                if (leitor.IsDBNull(i)) continue;
                var valor = leitor.GetValue(i);
                if (valor is byte[] { Length: > Intercambio.Limite } or string { Length: > Intercambio.Limite })
                    throw new InvalidDataException("O registro ultrapassa o limite de intercâmbio.");
                linha[leitor.GetName(i)] = valor is byte[] bytes ? Encoding.UTF8.GetString(bytes)
                    : Convert.ToString(valor, CultureInfo.InvariantCulture) ?? "";
            }
            yield return linha;
        }
    }

    void LerContatos(SqliteConnection db, string origem, CancellationToken ct)
    {
        var tabelas = Tabelas(db);
        if (!tabelas.Contains("properties")) throw new InvalidDataException("Catálogo desconhecido.");
        var porId = new Dictionary<string, PessoaCorreio>(StringComparer.Ordinal);
        var campos = new Dictionary<string, string>(Igual);
        string? anterior = null;
        foreach (var linha in LinhasBanco(db,
            "SELECT card, name, value FROM properties WHERE card IS NOT NULL AND name IS NOT NULL ORDER BY card", ct))
        {
            string id = linha["card"];
            if (id != anterior)
            {
                Concluir();
                campos.Clear();
                anterior = id;
            }
            campos[linha["name"]] = linha.GetValueOrDefault("value", "");
        }
        Concluir();
        pessoas.AddRange(porId.Values);

        void Concluir()
        {
            if (anterior == null) return;
            string referencia = origem + "/" + anterior;
            var vcard = campos.GetValueOrDefault("_vCard") ?? campos.GetValueOrDefault("vCard");
            if (!string.IsNullOrWhiteSpace(vcard))
            {
                try
                {
                    var contatos = Intercambio.LerVCard(vcard, "", origem, ct);
                    if (contatos.Length == 1)
                    {
                        porId[anterior] = contatos[0] with { Origem = referencia };
                        return;
                    }
                }
                catch (InvalidDataException) { }
                Avisar("Há um vCard incompleto. Os campos independentes foram preservados.");
            }
            var nome = campos.GetValueOrDefault("DisplayName") ??
                (campos.GetValueOrDefault("FirstName") + " " + campos.GetValueOrDefault("LastName")).Trim();
            var lista = new[] { "PrimaryEmail", "SecondEmail" }.Select(k => Intercambio.Email(campos.GetValueOrDefault(k, "")))
                .OfType<string>().Distinct(Igual);
            var enderecos = string.Join(", ", lista);
            var telefone = campos.GetValueOrDefault("WorkPhone") ?? campos.GetValueOrDefault("CellularNumber") ??
                campos.GetValueOrDefault("HomePhone");
            if (nome.Length == 0 && enderecos.Length == 0 && telefone == null) return;
            porId[anterior] = new("", nome.Length == 0 ? enderecos : nome, enderecos, telefone,
                campos.GetValueOrDefault("Company"), vcard, referencia);
        }

        if (!tabelas.Contains("lists") || !tabelas.Contains("list_cards")) return;
        var grupos = new Dictionary<string, (string Nome, HashSet<string> Membros)>();
        foreach (var linha in LinhasBanco(db,
            "SELECT l.uid, l.name, m.card FROM lists l LEFT JOIN list_cards m ON l.uid=m.list WHERE l.uid IS NOT NULL", ct))
        {
            string id = linha["uid"];
            if (!grupos.TryGetValue(id, out var grupo))
                grupos[id] = grupo = (linha.GetValueOrDefault("name", "Grupo"), new HashSet<string>(Igual));
            if (!linha.TryGetValue("card", out var chave)) continue;
            if (porId.TryGetValue(chave, out var membro))
                grupo.Membros.UnionWith(membro.Enderecos.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
            else Avisar("Uma lista contém um contato sem correspondência. Revise os destinatários.");
        }
        foreach (var (id, grupo) in grupos)
            pessoas.Add(new PessoaCorreio("", grupo.Nome, string.Join(", ", grupo.Membros), Origem: origem + "/lista/" + id)
            { Grupo = true });
    }

    static DateTimeOffset? DataPerfil(Dictionary<string, string> item, string chave)
    {
        if (!long.TryParse(item.GetValueOrDefault(chave), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us))
            return null;
        var data = DateTimeOffset.UnixEpoch.AddTicks(checked(us * 10));
        var fuso = item.GetValueOrDefault(chave + "_tz");
        if (string.IsNullOrEmpty(fuso) || fuso == "UTC") return data;
        if (fuso == "floating") return new DateTimeOffset(DateTime.SpecifyKind(data.UtcDateTime, DateTimeKind.Unspecified));
        try { return TimeZoneInfo.ConvertTime(data, TimeZoneInfo.FindSystemTimeZoneById(fuso)); }
        catch (TimeZoneNotFoundException) { return data; }
        catch (InvalidTimeZoneException) { return data; }
    }

    void LerAgenda(SqliteConnection db, CancellationToken ct)
    {
        var tabelas = Tabelas(db);
        if (!tabelas.Contains("cal_events") && !tabelas.Contains("cal_todos"))
            throw new InvalidDataException("Calendário desconhecido.");
        var propriedades = new Dictionary<string, Dictionary<string, string>>();
        var extras = new Dictionary<string, StringBuilder>();
        static string Id(Dictionary<string, string> linha, string campo) => linha.GetValueOrDefault("cal_id") +
            "/" + linha.GetValueOrDefault(campo) + "/" + linha.GetValueOrDefault("recurrence_id");
        foreach (var tabela in new[] { "cal_properties", "cal_recurrence", "cal_attendees", "cal_alarms",
            "cal_attachments", "cal_relations" }.Where(tabelas.Contains))
        {
            foreach (var linha in LinhasBanco(db, "SELECT * FROM " + tabela, ct))
            {
                var id = Id(linha, "item_id");
                if (tabela == "cal_properties")
                {
                    if (!propriedades.TryGetValue(id, out var dados)) propriedades[id] = dados = new(Igual);
                    var chave = linha.GetValueOrDefault("key", "");
                    dados[chave] = linha.GetValueOrDefault("value", "");
                    if (chave is "DESCRIPTION" or "LOCATION") continue;
                    if (linha.TryGetValue("icalStringList", out var lista))
                    {
                        try
                        {
                            foreach (var valor in JsonSerializer.Deserialize<string[]>(lista) ?? []) Anotar(id, valor);
                        }
                        catch (JsonException) { Avisar("Propriedade adicional de agenda preservada no backup."); }
                    }
                }
                else if (linha.TryGetValue("icalString", out var ical)) Anotar(id, ical);
            }
        }

        void Anotar(string id, string valor)
        {
            if (valor.Length > Intercambio.Limite || valor.Contains("END:VEVENT", StringComparison.OrdinalIgnoreCase) ||
                valor.Contains("END:VTODO", StringComparison.OrdinalIgnoreCase)) return;
            if (!extras.TryGetValue(id, out var conteudo)) extras[id] = conteudo = new();
            conteudo.Append(valor.Trim()).Append("\r\n");
        }

        foreach (var tabela in new[] { "cal_events", "cal_todos" }.Where(tabelas.Contains))
        {
            bool tarefa = tabela == "cal_todos";
            foreach (var linha in LinhasBanco(db, "SELECT * FROM " + tabela, ct))
            {
                if (!linha.TryGetValue("id", out var uid)) continue;
                var id = Id(linha, "id");
                var campos = propriedades.GetValueOrDefault(id);
                var de = DataPerfil(linha, tarefa ? "todo_entry" : "event_start");
                var fim = DataPerfil(linha, tarefa ? "todo_due" : "event_end");
                if (de == null && !tarefa) { Avisar("Compromisso sem data preservado no backup."); continue; }
                bool concluido = linha.ContainsKey("todo_completed") || linha.GetValueOrDefault("todo_complete") == "100" ||
                    linha.GetValueOrDefault("ical_status") == "COMPLETED";
                bool dia = int.TryParse(linha.GetValueOrDefault("flags"), out int flags) && (flags & 8) != 0;
                var evento = new Compromisso("", uid, linha.GetValueOrDefault("title", ""),
                    de ?? fim ?? DateTimeOffset.MinValue, fim, campos?.GetValueOrDefault("DESCRIPTION") ?? "",
                    campos?.GetValueOrDefault("LOCATION") ?? "", tarefa, concluido, Origem: OrigemPerfil + "agenda/" + id)
                    { DiaInteiro = dia, SemData = de == null && fim == null };
                string tipo = tarefa ? "VTODO" : "VEVENT";
                var ics = Intercambio.Ics(evento);
                var dados = extras.GetValueOrDefault(id)?.ToString() ?? "";
                if (DataPerfil(linha, "recurrence_id") is { } recorrencia)
                    dados += "RECURRENCE-ID:" + recorrencia.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'",
                        CultureInfo.InvariantCulture) + "\r\n";
                if (dados.Length > 0) ics = ics.Replace("END:" + tipo + "\r\n", dados + "END:" + tipo + "\r\n");
                agenda.Add(evento with { Ics = ics });
            }
        }
    }
}
