using System.Text;
using Microsoft.Data.Sqlite;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Migracao;

public sealed class IntercambioTestes
{
    static MemoryStream Arquivo(string texto) => new(Encoding.UTF8.GetBytes(texto));

    [Fact]
    public async Task VCardComAcentosGruposEExtensoesMantemUnicodeELinhasDe75Octetos()
    {
        using var entrada = Arquivo("""
            BEGIN:VCARD
            VERSION:2.1
            UID:abc
            FN;ENCODING=QUOTED-PRINTABLE;CHARSET=ISO-8859-1:Jo=E3o
            EMAIL;TYPE=WORK:joao@
             teste.invalid
            TEL;TYPE=HOME:+55(27)00000000
            X-CAMPO:preservar
            END:VCARD
            BEGIN:VCARD
            VERSION:4.0
            UID:grupo
            FN:Grupo
            KIND:group
            MEMBER:urn:uuid:abc
            MEMBER:mailto:dupla@teste.invalid
            END:VCARD
            """);
        var pessoas = await Intercambio.LerVCardAsync(entrada, "a", "sintetico", default);
        Assert.Equal(2, pessoas.Length);
        Assert.Equal("João", pessoas[0].Nome);
        Assert.Equal("joao@teste.invalid", pessoas[0].Enderecos);
        Assert.Equal("+55(27)00000000", pessoas[0].Telefone);
        Assert.True(pessoas[1].Grupo);
        Assert.Equal("joao@teste.invalid, dupla@teste.invalid", pessoas[1].Enderecos);
        var editada = pessoas[0] with { Nome = "João, ✉️ " + new string('ç', 100) + " 😀" };
        string salvo = Intercambio.VCard(editada);
        Assert.Contains("X-CAMPO:preservar", salvo);
        Assert.All(salvo.Split("\r\n"), linha => Assert.True(Encoding.UTF8.GetByteCount(linha) <= 75));
        using var retorno = Arquivo(salvo + Intercambio.VCard(pessoas[1]));
        var recuperadas = await Intercambio.LerVCardAsync(retorno, "a", "sintetico", default);
        Assert.Equal(editada.Nome, recuperadas[0].Nome);
        Assert.Equal(pessoas[1].Enderecos, recuperadas[1].Enderecos);
    }

    [Fact]
    public async Task ICalendarMantemFusoRecorrenciaEDistingueTarefaSemPrazo()
    {
        using var entrada = Arquivo("""
            BEGIN:VCALENDAR
            VERSION:2.0
            BEGIN:VEVENT
            UID:evento
            DTSTART;TZID=America/Sao_Paulo:20261221T090000
            DURATION:PT90M
            SUMMARY:Reunião de
              equipe
            DESCRIPTION:Duas\nlinhas
            RRULE:FREQ=WEEKLY;COUNT=3
            BEGIN:VALARM
            TRIGGER:-PT5M
            ACTION:DISPLAY
            DESCRIPTION:Lembrete
            END:VALARM
            END:VEVENT
            BEGIN:VTODO
            UID:tarefa
            SUMMARY:Revisar
            STATUS:COMPLETED
            END:VTODO
            BEGIN:VEVENT
            UID:dia
            SUMMARY:Dia inteiro
            DTSTART;VALUE=DATE:20261224
            DTEND;VALUE=DATE:20261225
            END:VEVENT
            END:VCALENDAR
            """);
        var itens = await Intercambio.LerIcsAsync(entrada, "a", "agenda", default);
        Assert.Equal(3, itens.Length);
        Assert.Equal("Reunião de equipe", itens[0].Titulo);
        Assert.Equal("Duas\nlinhas", itens[0].Descricao.ReplaceLineEndings("\n"));
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero), itens[0].Inicio);
        Assert.Equal(TimeSpan.FromMinutes(90), itens[0].Fim - itens[0].Inicio);
        Assert.True(itens[1].SemData && itens[1].Concluido && itens[1].Tarefa);
        Assert.True(itens[2].DiaInteiro);
        var saida = Intercambio.Ics(itens[0] with { Titulo = "Novo título" });
        Assert.Contains("RRULE:FREQ=WEEKLY;COUNT=3", saida);
        Assert.Contains("BEGIN:VALARM", saida);
        Assert.DoesNotContain("DTSTART", Intercambio.Ics(itens[1]));
        Assert.Contains("DTSTART;VALUE=DATE:20261224", Intercambio.Ics(itens[2]));
        using var retorno = Arquivo(saida);
        var recuperado = Assert.Single(await Intercambio.LerIcsAsync(retorno, "a", "agenda", default));
        Assert.Equal(itens[0].Inicio, recuperado.Inicio);
        Assert.Equal(itens[0].Descricao, recuperado.Descricao);
    }

    [Fact]
    public async Task CalendarioUnitarioConservaExtensoesFusoDuracaoEParametrosAoEditarTitulo()
    {
        const string fuso = "BEGIN:VTIMEZONE\r\nTZID:America/Sao_Paulo\r\nBEGIN:STANDARD\r\n" +
            "DTSTART:20190217T000000\r\nTZOFFSETFROM:-0200\r\nTZOFFSETTO:-0300\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\n";
        const string antes = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Agenda//Provedor//PT\r\n" +
            "X-WR-CALNAME:Agenda de equipe\r\nX-WR-TIMEZONE:America/Sao_Paulo\r\n" + fuso;
        const string evento = "BEGIN:VEVENT\r\nUID:unico\r\nSUMMARY:Anterior\r\n" +
            "DTSTART;TZID=America/Sao_Paulo:20261221T090000\r\nDURATION:PT90M\r\n" +
            "LOCATION;LANGUAGE=pt-BR:Sala 5\r\nX-UNIDADE:Projetos\r\nEND:VEVENT\r\n";
        const string depois = "X-FIM:Valor preservado\r\nEND:VCALENDAR\r\n";
        using var entrada = Arquivo(antes + evento + depois);
        var item = Assert.Single(await Intercambio.LerIcsAsync(entrada, "conta", "agenda", default));
        Assert.Equal(antes + evento + depois, item.Ics);
        var revisado = Intercambio.Ics(item with { Titulo = "Revisado" });
        Assert.StartsWith(antes, revisado);
        Assert.EndsWith(depois, revisado);
        Assert.Contains("DTSTART;TZID=America/Sao_Paulo:20261221T090000", revisado);
        Assert.Contains("DURATION:PT90M", revisado);
        Assert.Contains("LOCATION;LANGUAGE=pt-BR:Sala 5", revisado);
        Assert.Contains("X-UNIDADE:Projetos", revisado);
        Assert.DoesNotContain("SUMMARY:Anterior", revisado);
        using var retorno = Arquivo(revisado);
        var lido = Assert.Single(await Intercambio.LerIcsAsync(retorno, "conta", "agenda", default));
        Assert.Equal("Revisado", lido.Titulo);
        Assert.Equal(item.Inicio, lido.Inicio);
        Assert.Equal(item.Fim, lido.Fim);
        var outroDia = Intercambio.Ics(item with { Inicio = item.Inicio.AddDays(1), Fim = item.Fim?.AddDays(1) });
        Assert.DoesNotContain("20261221T090000", outroDia);
        using var mudanca = Arquivo(outroDia);
        var alterado = Assert.Single(await Intercambio.LerIcsAsync(mudanca, "conta", "agenda", default));
        Assert.Equal(item.Inicio.AddDays(1), alterado.Inicio);
        Assert.Equal(item.Fim?.AddDays(1), alterado.Fim);
    }

    [Fact]
    public async Task MetodoPertenceAoCalendarioEPersisteNaEdicaoSemDispararAcoes()
    {
        static string Agenda(string metodo) => "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" +
            (metodo.Length == 0 ? "" : $"METHOD:{metodo}\r\n") +
            "BEGIN:VEVENT\r\nUID:exemplo\r\nDTSTART:20261221T100000Z\r\nSUMMARY:Equipe\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        using var entrada = Arquivo(Agenda("request") + Agenda("CANCEL") + Agenda("REPLY") + Agenda(""));
        var itens = await Intercambio.LerIcsAsync(entrada, "", "", default);
        Assert.Equal(4, itens.Length);
        foreach (var (item, metodo) in itens.Take(3).Zip(new[] { "REQUEST", "CANCEL", "REPLY" }))
        {
            Assert.Contains("METHOD:" + metodo + "\r\n", item.Ics);
            Assert.Contains("METHOD:" + metodo + "\r\n", Intercambio.Ics(item with { Titulo = "Revisado" }));
        }
        Assert.DoesNotContain("METHOD:", itens[3].Ics);
        using var malformado = Arquivo(Agenda("REPLY:foo"));
        await Assert.ThrowsAsync<InvalidDataException>(() => Intercambio.LerIcsAsync(malformado, "", "", default));
    }

    [Fact]
    public async Task RecusaFormatoIncompletoEArquivoGrande()
    {
        using var vazio = Arquivo("BEGIN:VCARD\nFN:Sem término");
        await Assert.ThrowsAsync<InvalidDataException>(() => Intercambio.LerVCardAsync(vazio, "", "", default));
        using var excessivo = new MemoryStream(new byte[Intercambio.Limite + 1]);
        await Assert.ThrowsAsync<InvalidDataException>(() => Intercambio.LerIcsAsync(excessivo, "", "", default));
    }

    [Fact]
    public async Task CatalogosSQLiteComGruposEventosETarefasSaoLidosEmCopiaDescartavel()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        void Banco(string relativo, string comandos)
        {
            string caminho = ensaio.Gravar(relativo, "");
            using var banco = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = caminho, Pooling = false
            }.ConnectionString);
            banco.Open();
            using var comando = banco.CreateCommand();
            comando.CommandText = "PRAGMA journal_mode=WAL; " + comandos;
            comando.ExecuteNonQuery();
        }
        Banco("abook.sqlite", """
            CREATE TABLE properties(card TEXT, name TEXT, value TEXT);
            INSERT INTO properties VALUES('u1','DisplayName','Ana'), ('u1','PrimaryEmail','ana@teste.invalid'),
              ('u2','_vCard','BEGIN:VCARD
            VERSION:4.0
            FN:Bia
            EMAIL:bia@teste.invalid
            END:VCARD');
            CREATE TABLE lists(uid TEXT, name TEXT);
            INSERT INTO lists VALUES('lista1','Dupla');
            CREATE TABLE list_cards(list TEXT, card TEXT);
            INSERT INTO list_cards VALUES('lista1','u1'), ('lista1','u2');
            """);
        Banco("calendar-data/local.sqlite", """
            CREATE TABLE cal_events(cal_id TEXT, id TEXT, title TEXT, event_start INTEGER, event_end INTEGER, flags INTEGER);
            INSERT INTO cal_events VALUES('cal', 'e1', 'Vistoria', 1800000000000000, 1800003600000000, 0);
            CREATE TABLE cal_todos(cal_id TEXT, id TEXT, title TEXT, todo_entry INTEGER, todo_due INTEGER, todo_completed INTEGER);
            INSERT INTO cal_todos VALUES('cal','t1','Conferir',NULL,NULL,1800000000000000);
            CREATE TABLE cal_properties(cal_id TEXT, item_id TEXT, key TEXT, value TEXT);
            INSERT INTO cal_properties VALUES('cal','e1','LOCATION','Sala 1'), ('cal','e1','DESCRIPTION','Descrição');
            CREATE TABLE cal_recurrence(cal_id TEXT, item_id TEXT, icalString TEXT);
            INSERT INTO cal_recurrence VALUES('cal','e1','RRULE:FREQ=WEEKLY');
            """);
        var antes = ensaio.Resumo(ensaio.Perfil);
        await using var central = ensaio.Abrir();
        var relatorio = await ensaio.Migrador.ImportarAsync(central, null, default);
        Assert.Equal(3, relatorio.Pessoas);
        Assert.Equal(2, relatorio.Compromissos);
        Assert.Equal("ana@teste.invalid, bia@teste.invalid", central.Opcoes.Pessoas.Single(p => p.Grupo).Enderecos);
        var evento = central.Opcoes.Agenda.Single(a => !a.Tarefa);
        Assert.Equal("Sala 1", evento.Local);
        Assert.Equal("Descrição", evento.Descricao);
        Assert.Equal(1800000000, evento.Inicio.ToUnixTimeSeconds());
        Assert.Contains("RRULE:FREQ=WEEKLY", evento.Ics);
        var tarefa = central.Opcoes.Agenda.Single(a => a.Tarefa);
        Assert.True(tarefa.SemData && tarefa.Concluido);
        Assert.Equal(antes, ensaio.Resumo(ensaio.Perfil));
        Assert.Equal(antes, ensaio.Resumo(Path.Combine(relatorio.Backup, "Perfil")));
        Assert.Empty(Directory.GetDirectories(relatorio.Backup, "leitura-*"));
    }
}
