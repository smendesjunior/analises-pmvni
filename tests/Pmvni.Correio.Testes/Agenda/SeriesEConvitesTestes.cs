using System.Text;
using Pmvni.Correio.Agenda;
using Pmvni.Correio.Composicao;
using Pmvni.Correio.Migracao;
using Pmvni.Correio.Testes.Composicao;

namespace Pmvni.Correio.Testes.Agenda;

public class SeriesEConvitesTestes
{
    static async Task<Compromisso[]> Ler(string conteudo, string metodo = "")
    {
        using var dados = new MemoryStream(Encoding.UTF8.GetBytes("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" +
            (metodo.Length > 0 ? "METHOD:" + metodo + "\r\n" : "") + conteudo + "END:VCALENDAR\r\n"));
        return await Intercambio.LerIcsAsync(dados, "interno", "arquivo/ics", default);
    }

    const string Base = "BEGIN:VEVENT\r\nUID:teste@exemplo.invalid\r\nSUMMARY:Reunião\r\n" +
        "DTSTART:20261201T130000Z\r\nDTEND:20261201T140000Z\r\n";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ImportarSerieComCancelamentoDaPrimeiraDataPreservaExcecao(bool inverter)
    {
        const string serie = Base + "RRULE:FREQ=WEEKLY;COUNT=3\r\nEND:VEVENT\r\n";
        const string excecao = Base + "RECURRENCE-ID:20261201T130000Z\r\nSTATUS:CANCELLED\r\nEND:VEVENT\r\n";
        var dados = await Ler((inverter ? excecao + serie : serie + excecao) + excecao);
        var lote = new LoteAgenda([], dados).Preparar(new());
        Assert.Equal(2, lote.Total);
        Assert.Equal(1, lote.Ignorados);
        using var lab = new LaboratorioComposicao();
        await lab.Cofre.GravarAsync("calendario", lote.Adicionar(new()));
        var reaberta = await lab.Cofre.LerAsync<Preferencias>("calendario", default);
        Assert.NotNull(reaberta);
        Assert.Empty(lote.Preparar(reaberta).Agenda);
        var agenda = SeriesAgenda.Projetar(reaberta.Agenda, new(2026, 12, 1), new(2027, 1, 1), default);
        Assert.Equal([8, 15], reaberta.Agenda.SelectMany(agenda.Datas).Select(a => a.Inicio.UtcDateTime.Day).Order());
    }

    [Fact]
    public async Task PeriodoLocalDoPainelExpandeOsDiasDaSerie()
    {
        var dados = await Ler(Base + "RRULE:FREQ=DAILY;COUNT=3\r\nEND:VEVENT\r\n");
        var inicio = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Local);
        var serie = SeriesAgenda.Projetar(dados, inicio, inicio.AddMonths(15), default);
        Assert.Equal(0, serie.NaoExpandidas);
        Assert.Equal([1, 2, 3], serie.Datas(Assert.Single(dados)).Select(a => a.Inicio.UtcDateTime.Day));
    }

    [Fact]
    public async Task SerieSemanalExcluiUmaDataENaoDuplicaOEventoBase()
    {
        var dados = await Ler(Base + "RRULE:FREQ=WEEKLY;COUNT=4\r\nEXDATE:20261208T130000Z\r\nEND:VEVENT\r\n");
        var item = Assert.Single(dados);
        var series = SeriesAgenda.Projetar(dados, new(2026, 12, 1), new(2027, 1, 1), default);
        Assert.Equal(0, series.NaoExpandidas);
        Assert.Equal([1, 15, 22], series.Datas(item).Select(a => a.Inicio.UtcDateTime.Day));
        Assert.All(series.Datas(item), a => Assert.Equal(TimeSpan.FromHours(1), a.Fim - a.Inicio));
        Assert.Single(dados);
    }

    [Fact]
    public async Task SeriesSemFimSaoLimitadasERegrasDensasPreservadasParaRevisao()
    {
        var dados = await Ler(Base + "RRULE:FREQ=DAILY\r\nEND:VEVENT\r\n");
        var series = SeriesAgenda.Projetar(dados, new(2026, 12, 1), new(2027, 1, 1), default);
        Assert.Equal(31, series.Total);
        var densa = await Ler(Base + "RRULE:FREQ=SECONDLY\r\nEND:VEVENT\r\n");
        var parcial = SeriesAgenda.Projetar(densa, new(2026, 12, 1), new(2027, 1, 1), default);
        Assert.Equal(1, parcial.NaoExpandidas);
        Assert.Same(densa[0], Assert.Single(parcial.Datas(densa[0])));
    }

    [Fact]
    public async Task InstanciaRemarcadaSubstituiSomenteSuaData()
    {
        var dados = await Ler(Base + "RRULE:FREQ=WEEKLY;COUNT=4\r\nEND:VEVENT\r\n" +
            "BEGIN:VEVENT\r\nUID:teste@exemplo.invalid\r\nSUMMARY:Novo dia\r\nRECURRENCE-ID:20261215T130000Z\r\n" +
            "DTSTART:20261216T130000Z\r\nDTEND:20261216T140000Z\r\nEND:VEVENT\r\n");
        var series = SeriesAgenda.Projetar(dados, new(2026, 12, 1), new(2027, 1, 1), default);
        Assert.Equal(0, series.NaoExpandidas);
        Assert.Equal([1, 8, 16, 22], dados.SelectMany(series.Datas).Select(a => a.Inicio.UtcDateTime.Day).Order());
    }

    const string Convite = Base + "SEQUENCE:3\r\nORGANIZER;CN=\"Exemplo: equipe\":mailto:org@teste.invalid\r\n" +
        "ATTENDEE:mailto:alias@editor.invalid\r\nATTENDEE:mailto:terceiro@teste.invalid\r\nEND:VEVENT\r\n";

    [Theory]
    [InlineData(Participacao.Aceita, "ACCEPTED")]
    [InlineData(Participacao.Talvez, "TENTATIVE")]
    [InlineData(Participacao.Recusada, "DECLINED")]
    public async Task RespostaManualUsaSomenteIdentidadeConvidadaESemOutrosParticipantes(object participacao, string status)
    {
        using var lab = new LaboratorioComposicao();
        var conta = LaboratorioComposicao.Conta;
        var evento = Assert.Single(await Ler(Convite, "REQUEST"));
        var convite = Assert.IsType<ConviteAgenda>(ConviteAgenda.Ler(evento));
        var identidade = Assert.Single(convite.Convidados(conta));
        Assert.Equal("alias@editor.invalid", identidade.Endereco);
        Assert.Throws<InvalidOperationException>(() => convite.Preparar(conta, evento, conta.Identidades[0], Participacao.Aceita));
        var resposta = convite.Preparar(conta, evento, identidade, (Participacao)participacao);
        Assert.Equal("org@teste.invalid", resposta.Para);
        Assert.Contains("METHOD:REPLY", resposta.Ics);
        Assert.Contains("SEQUENCE:3", resposta.Ics);
        Assert.Contains("PARTSTAT=" + status, resposta.Ics);
        Assert.DoesNotContain("terceiro@", resposta.Ics);
        using var arquivo = new MemoryStream(Encoding.UTF8.GetBytes(resposta.Ics));
        using var anexo = await ArquivoDaMensagem.CopiarAsync(lab.Cofre, arquivo, "resposta.ics",
            "text/calendar; charset=UTF-8; method=REPLY", null, null, default);
        using var parte = anexo.CriarParte(false);
        Assert.Equal("text/calendar", parte.ContentType.MimeType);
        Assert.Equal("REPLY", parte.ContentType.Parameters["method"]);
    }

    [Theory]
    [InlineData("CANCEL")]
    [InlineData("REPLY")]
    [InlineData("PUBLISH")]
    [InlineData("")]
    public async Task ConviteSemPedidoOuComCancelamentoNaoHabilitaResposta(string metodo)
    {
        var evento = Assert.Single(await Ler(Convite, metodo));
        var convite = Assert.IsType<ConviteAgenda>(ConviteAgenda.Ler(evento));
        Assert.Empty(convite.Convidados(LaboratorioComposicao.Conta));
    }

    [Fact]
    public async Task EnderecosDeOrganizadorComParametrosNaoViramDestinatarios()
    {
        var dados = await Ler(Convite.Replace("org@teste.invalid", "org@teste.invalid?cc=terceiro@teste.invalid"), "REQUEST");
        Assert.Null(ConviteAgenda.Ler(Assert.Single(dados)));
    }
}
