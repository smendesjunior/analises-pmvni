using System.Text;
using System.Text.Json;
using MimeKit;
using Pmvni.Correio.Migracao;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes;

public class RetomadaCorreioTestes
{
    static readonly DateTimeOffset agora = new(2048, 8, 3, 14, 0, 0, TimeSpan.Zero);
    static readonly Resumo envio = new(new("a", "Sent", 4, 12), "Processo 12/2048", "ana@exemplo.invalid", agora)
        { Para = "bia@exemplo.invalid", MessageId = "pedido@exemplo.invalid", Etiquetas = ["ana"] };
    static Conversa Grupo(Resumo item) => Assert.Single(Conversas.Agrupar([item], []));

    [Fact]
    public void IdentificadorAmbiguoNaoCruzaPreferenciasNemApagaOutroRegistro()
    {
        var outra = envio with { Chave = new("a", "INBOX", 4, 33), De = envio.Para, Assunto = "Outro assunto" };
        var grupos = Conversas.Agrupar([envio, outra], []);
        var a = grupos.Single(c => c.Contem(envio.Chave));
        var b = grupos.Single(c => c.Contem(outra.Chave));
        var dados = new Preferencias().Alterar(a, p => p with { Fixada = true, Aguardando = true });
        dados = JsonSerializer.Deserialize<Preferencias>(JsonSerializer.Serialize(dados))!;
        Assert.False(dados.DaConversa(b).Fixada);
        Assert.False(dados.DaConversa(Grupo(outra)).Aguardando);
        Assert.False(dados.DaConversa(Grupo(outra with { MessageId = "filha@exemplo.invalid", EmRespostaA = envio.MessageId })).Aguardando);
        dados = dados.Alterar(b, p => p with { Silenciada = true });
        Assert.False(dados.DaConversa(a).Silenciada);
        dados = dados.Alterar(b, p => p with { Silenciada = false });
        Assert.True(Assert.Single(dados.Conversas).Fixada);
        Assert.True(dados.DaConversa(Grupo(envio)).Aguardando);
        var avulsa = new Preferencias().Alterar(Grupo(envio), p => p with { Fixada = true });
        Assert.False(avulsa.DaConversa(Grupo(outra)).Fixada);
        var filha = outra with { MessageId = "filha@exemplo.invalid", Referencias = [envio.MessageId] };
        var aposColisao = avulsa.ConferirIdentificador(outra);
        Assert.False(aposColisao.DaConversa(Grupo(filha)).Fixada);
        Assert.True(aposColisao.DaConversa(Grupo(envio)).Fixada);
        Assert.False(aposColisao.Alterar(Grupo(envio), p => p with { Aguardando = true }).DaConversa(Grupo(filha)).Fixada);
    }

    [Fact]
    public async Task RetomadaFinalizaAceiteComCopiaSemReenviarNemResolverIncertos()
    {
        using var perfil = new Temporarios();
        using var mensagem = new MimeMessage { Date = agora, Subject = envio.Assunto, MessageId = envio.MessageId,
            Body = new TextPart("plain") { Text = "Teste" } };
        mensagem.From.Add(MailboxAddress.Parse(envio.De));
        mensagem.To.Add(MailboxAddress.Parse(envio.Para));
        var caixa = new ServidorEmMemoria();
        await caixa.AnexarAsync("Sent", mensagem, false, default);
        var cofre = new CofreCorreio(perfil.Pasta);
        var p = new Pendencia("a", envio.MessageId, agora, null, AceiteSmtp.Aceito, [], true, true, "Sent");
        await cofre.GravarMimeAsync("pendente/" + Conversas.ChaveLocal("a", p.Id), mensagem, default);
        await cofre.GravarAsync("envios/1/a", new[] { p, p with { Id = "outra@exemplo.invalid", Aceite = AceiteSmtp.Incerto } });
        var concluiu = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var central = new CentralCorreio(cofre, (_, _) => caixa);
        central.Aviso += texto => { if (texto.Contains("confirmada")) concluiu.TrySetResult(); };
        await central.AlterarAsync(x => x with { Contas = [caixa.Conta] });
        await central.IniciarAsync(default);
        await concluiu.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(AceiteSmtp.Incerto, Assert.Single(await central.Entrega.PendentesAsync("a", default)).Aceite);
        Assert.True(await central.Entrega.BloquearReenvioAsync("a", p.Id, default));
        Assert.Single(caixa.Itens);
        Assert.Equal(0, caixa.Submissoes);
    }

    static ServidorEmMemoria Caixa()
    {
        ServidorEmMemoria caixa = null!;
        caixa = new() { Consultar = (pasta, consulta, antes, limite) =>
        {
            var itens = caixa.Itens.Values.Select(x => x.Resumo).Where(m => m.Chave.Pasta == pasta &&
                (antes == null || m.Chave.Uid < antes) && (consulta.UidMinimo == null || m.Chave.Uid >= consulta.UidMinimo) &&
                (consulta.Referencias == null || Conversas.Referencias(m).Any(consulta.Referencias.Contains)))
                .OrderByDescending(m => m.Chave.Uid).ToArray();
            return new(itens.Take(limite).ToArray(), itens.Length > limite, caixa.ValidadePagina);
        } };
        caixa.Itens.Add(envio.Chave, (envio, ""));
        return caixa;
    }

    static Preferencias Opcoes(Conta conta) => new() { Contas = [conta], AnalistasDosProcessos = [new("a", "ana")],
        Etiquetas = [new("a", "ana", "Ana", "#336699", TipoEtiqueta.Responsavel)] };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NovaGeracaoVinculaSomenteEnvioConfirmadoOuPreservaPrazoSemAtribuirResposta(bool encontrado)
    {
        using var perfil = new Temporarios();
        var caixa = Caixa();
        await using var central = new CentralCorreio(new(perfil.Pasta), (_, _) => caixa);
        await central.AlterarAsync(_ => Opcoes(caixa.Conta));
        Assert.True(await central.ConferirProcessosAsync(caixa, true, agora, default));
        var inicial = Assert.Single(central.Opcoes.Conversas);
        caixa.ValidadePagina = 5;
        caixa.Itens.Clear();
        var atual = envio with { Chave = new("a", "Sent", 5, 51) };
        if (encontrado) caixa.Itens.Add(atual.Chave, (atual, ""));
        int avisos = 0;
        central.Aviso += _ => avisos++;
        for (int i = 0; i < 2; i++)
            Assert.True(await central.ConferirProcessosAsync(caixa, true, agora.AddHours(i + 1), default));
        var final = Assert.Single(central.Opcoes.Conversas);
        Assert.Equal(inicial.PrazoAutomatico, final.PrazoAutomatico);
        Assert.Equal(!encontrado, final.EnvioNaoLocalizado);
        if (encontrado) Assert.Equal(atual.Chave, final.Referencia);
        Assert.Equal(encontrado ? 0 : 1, avisos);
    }

    [Fact]
    public void RemoverAliasNaoTransformaEnvioAcompanhadoEmRespostaExterna()
    {
        var conta = new ServidorEmMemoria().Conta;
        var grupo = Assert.Single(Conversas.Agrupar([envio], Opcoes(conta).Etiquetas));
        var opcoes = Opcoes(conta).Alterar(grupo, p => p with { PrazoAutomatico = agora.AddDays(7), EnvioAutomatico = agora });
        var atual = conta with { Endereco = "atual@exemplo.invalid", Pastas = new() { [FuncaoPasta.Enviados] = "Sent" } };
        Assert.False(EsperaDeProcesso.Resposta(atual, envio));
        Assert.NotNull(EsperaDeProcesso.Calcular(grupo, atual, opcoes, "Sent"));
        Assert.Null(EsperaDeProcesso.Calcular(grupo, atual, Opcoes(atual), "Sent"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchVazioSoDescartaUidComExclusaoConfirmada(bool apagado)
    {
        using var perfil = new Temporarios();
        var caixa = Caixa();
        caixa.Atualizacao = _ => [];
        if (apagado) caixa.Itens.Clear();
        await using var central = new CentralCorreio(new(perfil.Pasta), (_, _) => caixa);
        await central.AlterarAsync(_ => Opcoes(caixa.Conta));
        await central.AlterarAsync(p => p with { EnviosConferidos = new() { ["a"] = new("Sent", 4, 12, agora)
            { AntesUid = 0, Revisar = [new(12, Pendente: true)] } } });
        Assert.Equal(apagado, await central.ConferirProcessosAsync(caixa, true, agora, default));
        Assert.Equal(apagado, central.Opcoes.EnviosConferidos["a"].Revisar.Length == 0);
        caixa.Atualizacao = null;
        Assert.True(await central.ConferirProcessosAsync(caixa, true, agora.AddMinutes(1), default));
        Assert.Empty(central.Opcoes.EnviosConferidos["a"].Revisar);
        Assert.Equal(apagado, central.Opcoes.Conversas.Length == 0);
    }

    [Fact]
    public async Task QuedaAntesDoAvisoRetomaSomenteAPublicacaoDaChegada()
    {
        using var perfil = new Temporarios();
        var caixa = new ServidorEmMemoria();
        var item = envio with { Chave = new("a", "INBOX", 4, 1) };
        caixa.Itens.Add(item.Chave, (item, ""));
        caixa.Vigia = (publicar, ct) => { publicar(new(0, 4, 1)); publicar(new(1, 4, 2)); return Task.Delay(-1, ct); };
        var falhou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? token = null;
        await using (var central = new CentralCorreio(new(perfil.Pasta), (_, _) => caixa))
        {
            await central.AlterarAsync(p => p with { Contas = [caixa.Conta],
                Regras = [new("a", "Classificar", "ana", "", "", null, "teste")] });
            central.Chegou += m => { token = m.Token; throw new IOException(); };
            central.Aviso += _ => falhou.TrySetResult();
            await central.IniciarAsync(default);
            await falhou.Task.WaitAsync(TimeSpan.FromSeconds(8));
        }
        caixa.Vigia = (publicar, ct) => { publicar(new(1, 4, 2)); return Task.Delay(-1, ct); };
        var chegou = new TaskCompletionSource<Chegada>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var retomada = new CentralCorreio(new(perfil.Pasta), (_, _) => caixa);
        retomada.Chegou += m => chegou.TrySetResult(m);
        await retomada.IniciarAsync(default);
        var aviso = await chegou.Task.WaitAsync(TimeSpan.FromSeconds(8));
        Assert.Equal(token, aviso.Token);
        Assert.Contains("teste", aviso.Mensagem.Etiquetas);
        Assert.Equal(1, caixa.Alteracoes);
    }

    [Fact]
    public async Task MovimentoSemReciboSoPermiteConferirODestinoAposReabrir()
    {
        using var perfil = new Temporarios();
        var caixa = new ServidorEmMemoria { RespostaMovimento = _ => throw new IOException() };
        var item = envio with { Chave = new("a", "INBOX", 4, 1) };
        caixa.Itens.Add(item.Chave, (item, ""));
        caixa.Vigia = (publicar, ct) => { publicar(new(0, 4, 1)); publicar(new(1, 4, 2)); return Task.Delay(-1, ct); };
        var falhou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (var central = new CentralCorreio(new(perfil.Pasta), (_, _) => caixa))
        {
            await central.AlterarAsync(p => p with { Contas = [caixa.Conta],
                Regras = [new("a", "Mover", "ana", "", "", "Arquivo", null)] });
            central.Aviso += _ => falhou.TrySetResult();
            await central.IniciarAsync(default);
            await falhou.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        caixa.Vigia = (publicar, ct) => { publicar(new(0, 4, 2)); return Task.Delay(-1, ct); };
        var chegou = new TaskCompletionSource<Chegada>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var retomada = new CentralCorreio(new(perfil.Pasta), (_, _) => caixa);
        retomada.Chegou += m => chegou.TrySetResult(m);
        await retomada.IniciarAsync(default);
        var aviso = await chegou.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal("Arquivo", aviso.Mensagem.Chave.Pasta);
        Assert.Equal(1, caixa.Movimentos);
        Assert.Single(caixa.Itens);
    }

    [Fact]
    public void CapacidadeDoDiarioPreservaHistoricoV1ESinalizaLimiteTerminal()
    {
        CorreioMailKit.ConferirCapacidade(8192, 16 * 1024 * 1024, true);
        CorreioMailKit.ConferirCapacidade(16384, 32 * 1024 * 1024);
        Assert.Throws<CapacidadeCatalogoException>(() => CorreioMailKit.ConferirCapacidade(16384, 1, true));
        Assert.Throws<CapacidadeCatalogoException>(() => CorreioMailKit.ConferirCapacidade(25, 32 * 1024 * 1024, true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Message-ID: <teste@exemplo.invalid>\r\n")]
    public async Task EmlAvulsoComConfirmacaoPerdidaReabreReciboSemRepetirAppend(string cabecalho)
    {
        var bytes = Encoding.UTF8.GetBytes(cabecalho + "Subject: Teste\r\nDate: Mon, 3 Aug 2048 14:00:00 +0000\r\n" +
            "From: ana@exemplo.invalid\r\nTo: bia@exemplo.invalid\r\nContent-Type: text/plain\r\n\r\nMensagem\r\n");
        using var perfil = new Temporarios();
        var caixa = new ServidorEmMemoria { PerderConfirmacao = true, OriginalDeCorpoTruncado = bytes };
        for (int i = 0; i < 2; i++)
        {
            using var arquivo = new MemoryStream(bytes);
            using var mensagem = await MimeMessage.LoadAsync(arquivo);
            await using var central = new CentralCorreio(new(perfil.Pasta), (_, _) => caixa);
            await central.AlterarAsync(p => p with { Contas = [caixa.Conta] });
            await central.IniciarAsync(default);
            var resultado = await MigradorCorreio.ImportarEmlAsync(central, caixa.Conta,
                new("INBOX", FuncaoPasta.Entrada), mensagem, default);
            Assert.Equal(i == 0, resultado.Conferir);
            Assert.Single(caixa.Itens);
            Assert.Equal(0, caixa.Submissoes);
        }
    }
}
