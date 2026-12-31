using System.Text;
using Pmvni.Correio.Agenda;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Agenda;

public class CatalogoAgendaTestes
{
    static MemoryStream Dados(string texto) => new(Encoding.UTF8.GetBytes(texto));

    static async Task<LoteAgenda> ImportarAsync(string linha, string metodo = "", string fuso = "")
    {
        using var dados = Dados("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + metodo + fuso +
            "BEGIN:VEVENT\r\nUID:teste@exemplo.invalid\r\nSUMMARY:Visita\r\n" + linha +
            "\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        return await LoteAgenda.LerAsync("a", "visita.ics", dados, default);
    }

    [Theory]
    [InlineData("", "DTSTART:20260309T090000Z")]
    [InlineData("METHOD:CANCEL\r\n", "STATUS:CANCELLED")]
    public async Task RevisaoOuCancelamentoSoAlteraImportacaoAposConfirmacao(string metodo, string campo)
    {
        var inicial = await ImportarAsync("SEQUENCE:1\r\nDTSTART:20260307T090000Z");
        var locais = inicial.Adicionar(new());
        var revisao = (await ImportarAsync("SEQUENCE:2\r\n" + campo, metodo)).Preparar(locais);
        var conflito = Assert.Single(revisao.Revisoes);
        Assert.True(conflito.PodeSubstituir);
        Assert.Equal(2, conflito.SequenciaNova);
        Assert.Same(locais.Agenda[0], Assert.Single(revisao.Adicionar(locais).Agenda));
        var atual = revisao.Adicionar(locais, [conflito]);
        Assert.Equal(conflito.Nova, Assert.Single(atual.Agenda));
        Assert.Equal(metodo == "", CatalogoAgenda.Ativo(atual.Agenda[0]));
        Assert.False(Assert.Single(inicial.Preparar(atual).Revisoes).PodeSubstituir);
        Assert.Throws<InvalidOperationException>(() => revisao.Adicionar(atual, [conflito]));
    }

    [Theory]
    [InlineData("STATUS:CANCELLED", "")]
    [InlineData("", "METHOD:CANCEL\r\n")]
    public async Task CanceladoSemOrganizadorPermaneceNoHistoricoMasForaDosDiasAtivos(string status, string metodo)
    {
        var item = Assert.Single((await ImportarAsync("DTSTART;VALUE=DATE:20260307\r\n" + status, metodo)).Agenda);
        Assert.Null(ConviteAgenda.Ler(item));
        Assert.True(Intercambio.Cancelado(item));
        Assert.False(CatalogoAgenda.Ocorre(item, new DateTime(2026, 3, 7)));
        Assert.Empty(new SeriesAgenda().Datas(item));
        Assert.Contains("CANCEL", item.Ics);
    }

    [Fact]
    public async Task AusenteNoProvedorPreservaIcsMasNaoApareceNaGradeNemNasListasAtivas()
    {
        var evento = Assert.Single((await ImportarAsync("DTSTART;VALUE=DATE:20260307")).Agenda);
        var ausente = evento with { Remoto = new("p", "visita.ics", null, true, true) };
        Assert.False(CatalogoAgenda.Ativo(ausente));
        Assert.False(CatalogoAgenda.Ocorre(ausente, new DateTime(2026, 3, 7)));
        Assert.Empty(new SeriesAgenda().Datas(ausente));
        Assert.Equal(evento.Ics, ausente.Ics);
    }

    [Fact]
    public async Task FusoFixoDoArquivoEItemIncompativelNaoPrejudicamOutroEvento()
    {
        const string zona = "BEGIN:VTIMEZONE\r\nTZID:Local-Ficticio\r\nBEGIN:STANDARD\r\n" +
            "DTSTART:20000101T000000\r\nTZOFFSETFROM:-0300\r\nTZOFFSETTO:-0300\r\nEND:STANDARD\r\nEND:VTIMEZONE\r\n";
        var evento = Assert.Single((await ImportarAsync("DTSTART;TZID=Local-Ficticio:20260307T090000", fuso: zona)).Agenda);
        Assert.False(evento.FusoPendente);
        Assert.Equal(TimeSpan.FromHours(-3), evento.Inicio.Offset);
        Assert.Contains(zona, evento.Ics);
        var varios = await ImportarAsync("DTSTART;TZID=Local-Ficticio:20260307T090000\r\nEND:VEVENT\r\n" +
            "BEGIN:VEVENT\r\nUID:segundo\r\nDTSTART:20260308T140000Z", fuso: zona);
        Assert.Contains(zona, Intercambio.Ics(varios.Agenda[0] with { Titulo = "Novo título" }));
        Assert.DoesNotContain(zona, varios.Agenda[1].Ics);
        var lote = await ImportarAsync("DTSTART;TZID=Fuso-Inexistente:20260307T100000\r\nEND:VEVENT\r\n" +
            "BEGIN:VEVENT\r\nUID:segundo\r\nDTSTART:20260308T140000Z");
        Assert.Equal(2, lote.Total);
        Assert.True(lote.Agenda[0].FusoPendente);
        Assert.Contains("Fuso-Inexistente", lote.Agenda[0].Ics);
        Assert.False(CatalogoAgenda.Ativo(lote.Agenda[0]));
        Assert.True(CatalogoAgenda.Ativo(lote.Agenda[1]));
    }

    [Theory]
    [InlineData("P1D", 8, 14)]
    [InlineData("P1W", 14, 14)]
    [InlineData("P1DT2H", 8, 16)]
    [InlineData("PT24H", 8, 15)]
    public async Task DuracaoNominalUsaDiaCivilMasHorasUsamTempoDecorrido(string duracao, int dia, int hora)
    {
        var evento = Assert.Single((await ImportarAsync("DTSTART;TZID=America/New_York:20260307T100000\r\nDURATION:" + duracao)).Agenda);
        Assert.Equal(new DateTimeOffset(2026, 3, dia, hora, 0, 0, TimeSpan.Zero), evento.Fim);
        Assert.Equal(TimeSpan.FromHours(-4), evento.Fim!.Value.Offset);
    }

    [Theory]
    [InlineData(",")]
    [InlineData(";")]
    [InlineData("\t")]
    public async Task CsvPortuguesAceitaColunasEntreAspasEIgnoraRepeticao(string separador)
    {
        using var arquivo = Dados($"Nome{separador}Sobrenome{separador}E-mail{separador}Empresa{separador}Celular\r\n" +
            $"Contato{separador}Sintético{separador}a@equipe.invalid{separador}\"Exemplo{separador} Teste\"{separador}111\r\n");
        var lote = await LoteAgenda.LerAsync("a", "dados.CSV", arquivo, default);
        var pessoa = Assert.Single(lote.Pessoas);
        Assert.Equal("Contato Sintético", pessoa.Nome);
        Assert.Equal("111", pessoa.Telefone);
        Assert.Equal($"Exemplo{separador} Teste", pessoa.Empresa);
        var resultado = lote.Adicionar(new());
        Assert.Equal(1, lote.Preparar(resultado).Ignorados);
        Assert.Empty(lote.Preparar(resultado).Pessoas);
        Assert.Throws<InvalidOperationException>(() => lote.Adicionar(resultado));
        Assert.Single(lote.Preparar(new() { Pessoas = [pessoa with { ContaId = "b" }] }).Pessoas);
    }

    [Fact]
    public async Task CsvLegadoWindows1252PreservaAcentosEMembrosDoGrupo()
    {
        var codificacao = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        using var dados = new MemoryStream(codificacao.GetBytes("sep=;\r\nDisplay Name;Primary Email;Secondary Email;Grupo\r\n" +
            "Revisão;a@equipes.invalid;b@equipes.invalid;Sim"));
        var pessoa = Assert.Single((await LoteAgenda.LerAsync("teste", "grupo.csv", dados, default)).Pessoas);
        Assert.True(pessoa.Grupo);
        Assert.Equal("Revisão", pessoa.Nome);
        Assert.Equal("a@equipes.invalid, b@equipes.invalid", pessoa.Enderecos);
        using var vcard = Dados(Intercambio.VCard(pessoa));
        var grupo = Assert.Single((await LoteAgenda.LerAsync("teste", "grupo.vcf", vcard, default)).Pessoas);
        Assert.True(grupo.Grupo);
        Assert.Equal(pessoa.Enderecos, grupo.Enderecos);
    }

    [Theory]
    [InlineData("Coluna,Outra\nA,B")]
    [InlineData("Nome,Email\nA,quebrado")]
    [InlineData("Nome,Email\nA,um@equipe.invalid,valor-extra")]
    [InlineData("Nome,Email\nA,\"sem-fechar")]
    public async Task CsvInvalidoInterrompeAntesDaGravacao(string texto)
    {
        using var arquivo = Dados(texto);
        await Assert.ThrowsAsync<InvalidDataException>(() => LoteAgenda.LerAsync("teste", "dados.csv", arquivo, default));
    }

    [Fact]
    public async Task ConviteNaoSobrescreveVersaoLocalNemExecutaAlarme()
    {
        const string conteudo = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nMETHOD:REQUEST\r\nBEGIN:VEVENT\r\nUID:abc\r\n" +
            "SUMMARY:Vistoria\r\nDTSTART;VALUE=DATE:20261120\r\nDTEND;VALUE=DATE:20261123\r\n" +
            "ATTENDEE:mailto:convidado@teste.invalid\r\nBEGIN:VALARM\r\nACTION:DISPLAY\r\nEND:VALARM\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n";
        using var a = Dados(conteudo);
        var lote = await LoteAgenda.LerAsync("equipe", "convite.ics", a, default);
        var original = Assert.Single(lote.Agenda);
        var dia = new DateTime(2026, 11, 20);
        Assert.True(CatalogoAgenda.Ocorre(original, dia));
        Assert.True(CatalogoAgenda.Ocorre(original, dia.AddDays(2)));
        Assert.False(CatalogoAgenda.Ocorre(original, dia.AddDays(3)));
        Assert.True(ClienteAgendaDav.RequerPreservacao(original.Ics));
        Assert.Contains("ATTENDEE", original.Ics);
        Assert.Contains("VALARM", original.Ics);
        var locais = lote.Adicionar(new());
        using var b = Dados(conteudo.Replace("20261120", "20261121"));
        var alterada = await LoteAgenda.LerAsync("equipe", "novo.ics", b, default);
        Assert.Equal(1, alterada.Preparar(locais).Ignorados);
        Assert.Equal(dia, locais.Agenda[0].Inicio.Date);
    }

    [Fact]
    public async Task TarefaSemInicioSoComPrazoPodeSerConcluidaEReaberta()
    {
        using var arquivo = Dados("BEGIN:VCALENDAR\r\nBEGIN:VTODO\r\nUID:t\r\nSUMMARY:Analisar\r\nDUE;VALUE=DATE:20261003\r\nEND:VTODO\r\nEND:VCALENDAR");
        var a = Assert.Single((await LoteAgenda.LerAsync("equipe", "teste.ics", arquivo, default)).Agenda);
        Assert.True(a.Tarefa);
        Assert.True(CatalogoAgenda.Ocorre(a, new(2026, 10, 3)));
        var concluido = CatalogoAgenda.Validar(a with { Concluido = true });
        using var saida = Dados(Intercambio.Ics(concluido));
        Assert.True(Assert.Single((await LoteAgenda.LerAsync("equipe", "saida.ics", saida, default)).Agenda).Concluido);
    }

    [Fact]
    public void AlteracaoEExclusaoConferemContaERevisao()
    {
        var a = new PessoaCorreio("a", "Equipe", "a@exemplo.invalid");
        var outro = a with { ContaId = "b" };
        var p = new Preferencias { Pessoas = [a, outro] };
        Assert.Throws<InvalidOperationException>(() => CatalogoAgenda.Alterar(p, "b", a, null));
        Assert.Throws<InvalidOperationException>(() => CatalogoAgenda.Alterar(p, "a", a, outro));
        var novo = a with { Nome = "Equipe de análise" };
        var revisao = CatalogoAgenda.Alterar(p, "a", a, novo);
        Assert.Throws<InvalidOperationException>(() => CatalogoAgenda.Alterar(revisao, "a", a, null));
        Assert.Equal(outro, Assert.Single(CatalogoAgenda.Alterar(revisao, "a", novo, null).Pessoas));
    }
}
