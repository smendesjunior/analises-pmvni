namespace Pmvni.Correio.Testes;

public class AvisosCorreioTestes
{
    readonly ServidorEmMemoria caixa = new();
    Resumo Item(uint uid, string? resposta = null)
    {
        var chave = new Chave("a", "INBOX", 4, uid);
        var item = new Resumo(chave, "Revisão", "bia@exemplo.invalid", DateTimeOffset.Now)
            { MessageId = "msg" + uid + "@teste.invalid", EmRespostaA = resposta ?? "" };
        caixa.Itens[chave] = (item, "Texto fictício");
        return item;
    }

    async Task<CentralCorreio> CriarAsync(Temporarios pasta, Preferencias preferencias)
    {
        var central = new CentralCorreio(new(pasta.Pasta), (_, _) => caixa);
        await central.AlterarAsync(_ => preferencias);
        await central.IniciarAsync(default);
        return central;
    }

    static TaskCompletionSource<T> Sinal<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task DuasJanelasNaoIniciamSincronizacaoOuEntregaNoMesmoCofre()
    {
        using var pasta = new Temporarios();
        using var outroPerfil = new Temporarios();
        CentralCorreio Nova(string caminho) => new(new(caminho), (_, _) => caixa);
        await using (var central = Nova(pasta.Pasta))
        {
            await central.AlterarAsync(p => p with { Notificar = false });
            await central.IniciarAsync(default);
            await using var outra = Nova(outroPerfil.Pasta);
            await outra.IniciarAsync(default);
            Assert.True(outra.Opcoes.Notificar);
            Assert.Throws<CorreioEmUsoException>(() => Nova(Path.Combine(pasta.Pasta, ".")));
            Assert.False(central.Opcoes.Notificar);
        }
        await using var reaberta = Nova(pasta.Pasta);
        await reaberta.IniciarAsync(default);
        Assert.False(reaberta.Opcoes.Notificar);
    }

    [Fact]
    public async Task SeloAdiadoUsaOEstadoMaisRecenteDasDuasContasEAoPausar()
    {
        using var pasta = new Temporarios();
        var outra = new ServidorEmMemoria { Conta = caixa.Conta with { Id = "b", Endereco = "bia@exemplo.invalid" } };
        var a = Sinal<Action<AvisoCaixa>>();
        var b = Sinal<Action<AvisoCaixa>>();
        caixa.Vigia = (enviar, ct) => { a.TrySetResult(enviar); return Task.Delay(Timeout.Infinite, ct); };
        outra.Vigia = (enviar, ct) => { b.TrySetResult(enviar); return Task.Delay(Timeout.Infinite, ct); };
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = prazo.Token;
        await using var central = new CentralCorreio(new(pasta.Pasta), (c, _) => c.Id == "a" ? caixa : outra);
        var fila = System.Threading.Channels.Channel.CreateUnbounded<EstadoCaixa>();
        central.EstadoAlterado += estado => fila.Writer.TryWrite(estado);
        await central.AlterarAsync(p => p with { Contas = [caixa.Conta, outra.Conta] }, ct);
        await central.IniciarAsync(ct);
        var avisarA = await a.Task.WaitAsync(ct);
        var avisarB = await b.Task.WaitAsync(ct);
        avisarA(new(3, 4, 7));
        var pendente = await fila.Reader.ReadAsync(ct);
        Assert.Null(pendente.TotalNaoLidas);
        avisarB(new(5, 4, 8));
        Assert.Equal(8, (await fila.Reader.ReadAsync(ct)).TotalNaoLidas);
        avisarA(new(1, 4, 7));
        Assert.Equal(6, (await fila.Reader.ReadAsync(ct)).TotalNaoLidas);
        // O Dispatcher executa agora a primeira ação, depois das outras duas.
        var atual = central.EstadoAtual(pendente.ContaId);
        Assert.Equal(6, atual!.TotalNaoLidas);
        Assert.Equal(1, atual.Aviso.NaoLidas);
        avisarB(new(null, 0, null, false));
        Assert.Null((await fila.Reader.ReadAsync(ct)).TotalNaoLidas);
        Assert.Null(central.EstadoAtual("a")!.TotalNaoLidas);
        await central.AlterarAsync(p => p with { Contas = [caixa.Conta, outra.Conta with { Ativa = false }] }, ct);
        await central.SincronizarContasAsync(ct);
        Assert.Equal(1, (await fila.Reader.ReadAsync(ct)).TotalNaoLidas);
        Assert.Null(central.EstadoAtual("b"));
        Assert.Equal(1, central.NaoLidas);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegraDeMovimentoSoNotificaQuandoDestinoCorrespondeAMensagem(bool uidIncorreto)
    {
        using var pasta = new Temporarios();
        var mensagem = Item(2);
        var outra = mensagem with { Chave = new("a", "Arquivo", 4, 77), MessageId = "outra@exemplo.invalid" };
        caixa.Itens[outra.Chave] = (outra, "Outra mensagem");
        if (uidIncorreto) caixa.RespostaMovimento = _ => outra.Chave;
        var pronto = Sinal<Action<AvisoCaixa>>();
        caixa.Vigia = (informar, ct) =>
        {
            informar(new(1, 4, 2));
            pronto.TrySetResult(informar);
            return Task.Delay(Timeout.Infinite, ct);
        };
        var preferencias = new Preferencias { Contas = [caixa.Conta],
            Regras = [new("a", "Arquivar", "bia", "", "", "Arquivo", null)] };
        var resposta = Sinal<Chegada?>();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        await using var central = await CriarAsync(pasta, preferencias);
        central.Aviso += _ => resposta.TrySetResult(null);
        central.Chegou += msg => resposta.TrySetResult(msg);
        var avisar = await pronto.Task.WaitAsync(prazo.Token);
        avisar(new(2, 4, 3));
        var chegada = await resposta.Task.WaitAsync(prazo.Token);
        Assert.Equal(1, caixa.Movimentos);
        if (uidIncorreto) Assert.Null(chegada);
        else
        {
            Assert.NotNull(chegada);
            Assert.Equal(mensagem.MessageId, chegada.Mensagem.MessageId);
            Assert.Equal("Arquivo", chegada.Mensagem.Chave.Pasta);
            Assert.Equal(chegada.Mensagem.Chave, await central.ResolverAvisoAsync(chegada.Token, prazo.Token));
        }
    }

    [Fact]
    public async Task SeloMostraDesconexaoMesmoComBuscaDeChegadaPendente()
    {
        using var pasta = new Temporarios();
        var avisar = Sinal<Action<AvisoCaixa>>();
        var falhou = Sinal<bool>();
        var offline = Sinal<EstadoCaixa>();
        caixa.FalhasDePagina = int.MaxValue;
        caixa.Vigia = (enviar, ct) =>
        {
            enviar(new(0, 4, 2));
            avisar.TrySetResult(enviar);
            return Task.Delay(Timeout.Infinite, ct);
        };
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        var ct = prazo.Token;
        await using var central = await CriarAsync(pasta, new() { Contas = [caixa.Conta] });
        central.Aviso += _ => falhou.TrySetResult(true);
        central.EstadoAlterado += e => { if (!e.Aviso.Online) offline.TrySetResult(e); };
        var enviar = await avisar.Task.WaitAsync(ct);
        enviar(new(1, 4, 3));
        await falhou.Task.WaitAsync(ct);
        enviar(new(1, 4, 3, false));
        Assert.Null((await offline.Task.WaitAsync(ct)).TotalNaoLidas);
        Assert.Null(central.NaoLidas);
    }

    [Fact]
    public async Task RajadaInicialPreservaAPrimeiraFaixaComTodasAsChegadasEmOrdem()
    {
        using var pasta = new Temporarios();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct = prazo.Token;
        for (uint i = 1; i <= 96; i++) Item(i);
        caixa.Vigia = (informar, token) =>
        {
            informar(new(0, 4, 1));
            for (uint i = 1; i <= 96; i++)
            {
                informar(new((int)i, 4, i + 1));
                informar(new((int)i, 4, i + 1));
            }
            return Task.Delay(Timeout.Infinite, token);
        };
        await using var central = new CentralCorreio(new(pasta.Pasta), (_, _) => caixa);
        await central.AlterarAsync(p => p with { Contas = [caixa.Conta], Notificar = false });
        var entregues = System.Threading.Channels.Channel.CreateUnbounded<uint>();
        central.Chegou += msg => entregues.Writer.TryWrite(msg.Mensagem.Chave.Uid);
        await central.IniciarAsync(ct);
        for (uint i = 1; i <= 96; i++) Assert.Equal(i, await entregues.Reader.ReadAsync(ct));
        Assert.Equal(96, central.NaoLidas);
        Assert.False(entregues.Reader.TryRead(out _));
    }

    [Fact]
    public async Task NovasFaixasDuranteProcessamentoNaoRepetemRegrasNemPulamUids()
    {
        using var pasta = new Temporarios();
        var modo = Sinal<Action<AvisoCaixa>>();
        var fim = Sinal<bool>();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        for (uint i = 2; i <= 105; i++) Item(i);
        caixa.Vigia = (informar, ct) =>
        {
            informar(new(1, 4, 2));
            modo.TrySetResult(informar);
            return Task.Delay(Timeout.Infinite, ct);
        };
        await using var central = await CriarAsync(pasta, new()
        {
            Contas = [caixa.Conta], Notificar = false,
            Regras = [new("a", "Classificar", "bia", "", "", null, "rever")]
        });
        var enviar = await modo.Task.WaitAsync(prazo.Token);
        var ordem = new List<uint>();
        central.Chegou += aviso =>
        {
            uint uid = aviso.Mensagem.Chave.Uid;
            ordem.Add(uid);
            if (uid == 3)
            {
                for (uint i = 6; i <= 105; i++) enviar(new((int)i, 4, i + 1));
                enviar(new(105, 4, 106));
            }
            if (uid == 105) fim.TrySetResult(true);
        };
        enviar(new(5, 4, 6));
        await fim.Task.WaitAsync(prazo.Token);
        Assert.Equal(Enumerable.Range(2, 104).Select(i => (uint)i), ordem);
        Assert.Equal(104, caixa.Alteracoes);
        Assert.Equal(105, central.NaoLidas);
    }

    [Fact]
    public async Task RajadasDeGeracoesDiferentesNaoReaplicamRegrasAosUidsDaCaixaNova()
    {
        using var pasta = new Temporarios();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        for (uint i = 1; i <= 101; i++) Item(i);
        caixa.Vigia = (informar, ct) =>
        {
            informar(new(0, 3, 1));
            informar(new(99, 3, 100));
            informar(new(100, 4, 101));
            informar(new(101, 4, 102));
            return Task.Delay(Timeout.Infinite, ct);
        };
        await using var central = new CentralCorreio(new(pasta.Pasta), (_, _) => caixa);
        await central.AlterarAsync(p => p with
        {
            Contas = [caixa.Conta], Notificar = false,
            Regras = [new("a", "Classificar", "bia", "", "", null, "rever")]
        });
        var fim = Sinal<Chave>();
        central.Chegou += aviso => fim.TrySetResult(aviso.Mensagem.Chave);
        await central.IniciarAsync(prazo.Token);
        Assert.Equal(new Chave("a", "INBOX", 4, 101), await fim.Task.WaitAsync(prazo.Token));
        Assert.Equal(1, caixa.Alteracoes);
    }

    [Fact]
    public async Task RetomaFetchPerdidoUmaVezComAlteracaoLocalEIdentificadorDeAvisoPrivado()
    {
        using var pasta = new Temporarios();
        var mensagem = Item(2);
        caixa.FalhasDePagina = 1;
        var enviar = Sinal<Action<AvisoCaixa>>();
        caixa.Vigia = (informar, ct) =>
        {
            informar(new(1, 4, 2));
            enviar.TrySetResult(informar);
            return Task.Delay(Timeout.Infinite, ct);
        };
        var p = new Preferencias { Contas = [caixa.Conta], Regras = [new("a", "Classificar", "bia", "", "", null, "rever")] };
        var recebeu = Sinal<Chegada>();
        string token;
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await using (var central = await CriarAsync(pasta, p))
        {
            central.Chegou += msg => recebeu.TrySetResult(msg);
            var avisar = await enviar.Task.WaitAsync(prazo.Token);
            avisar(new(2, 4, 3));
            avisar(new(2, 4, 3));
            var aviso = await recebeu.Task.WaitAsync(prazo.Token);
            token = aviso.Token;
            Assert.True(Guid.TryParseExact(token, "N", out _));
            Assert.False(aviso.MostrarPrevia);
            Assert.Equal(mensagem.Chave, await central.ResolverAvisoAsync(token, prazo.Token));
            Assert.Equal(["rever"], aviso.Mensagem.Etiquetas);
            Assert.Equal(2, central.NaoLidas);
        }
        Assert.Equal(1, caixa.Alteracoes);
        await using var seguinte = new CentralCorreio(new(pasta.Pasta), (_, _) => caixa);
        Assert.Null(await seguinte.ResolverAvisoAsync("ana@invalido", default));
        Assert.Equal(mensagem.Chave, await seguinte.ResolverAvisoAsync(token, default));
    }

    [Fact]
    public async Task SilencioDeUmaConversaPreservaNotificacaoDeOutraEAoResponderDeixaDeAguardar()
    {
        using var pasta = new Temporarios();
        var inicial = Item(1);
        var resposta = Item(2, inicial.MessageId);
        var avulsa = Item(3);
        var c = Conversas.Agrupar([inicial], []).Single();
        var p = new Preferencias { Contas = [caixa.Conta] };
        p = p.Alterar(c, x => x with { Silenciada = true, Aguardando = true });
        var pronto = Sinal<Action<AvisoCaixa>>();
        caixa.Vigia = (informar, ct) =>
        {
            informar(new(1, 4, 2));
            pronto.TrySetResult(informar);
            return Task.Delay(Timeout.Infinite, ct);
        };
        await using var central = await CriarAsync(pasta, p);
        var recebidos = new List<Chegada>();
        var dois = Sinal<bool>();
        central.Chegou += c => { recebidos.Add(c); if (recebidos.Count == 2) dois.TrySetResult(true); };
        var avisar = await pronto.Task.WaitAsync(TimeSpan.FromSeconds(4));
        avisar(new(3, 4, 4));
        await dois.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(recebidos.Single(r => r.Mensagem.Chave == resposta.Chave).Token);
        Assert.NotEmpty(recebidos.Single(r => r.Mensagem.Chave == avulsa.Chave).Token);
        Assert.False(central.Opcoes.DaConversa(c).Aguardando);
        Assert.True(central.Opcoes.DaConversa(c).Silenciada);
    }

    [Fact]
    public void ConversaLongaReconheceTantoORamoInicialQuantoARespostaMaisRecente()
    {
        var mensagens = Enumerable.Range(1, 132)
            .Select(i => Item((uint)i, i == 1 ? null : $"msg{i - 1}@teste.invalid")).ToArray();
        var conversa = Assert.Single(Conversas.Agrupar(mensagens, []));
        var config = new Preferencias().Alterar(conversa, x => x with { Fixada = true });
        Assert.InRange(Assert.Single(config.Conversas).Vinculos!.Length, 1, 64);
        foreach (var pai in new[] { mensagens[0], mensagens[^1] })
        {
            var soFilha = Assert.Single(Conversas.Agrupar([Item(133, pai.MessageId)], []));
            Assert.True(config.DaConversa(soFilha).Fixada);
        }
    }

    [Fact]
    public void MesmoIdRfcComThreadsGmailDiferentesNaoCompartilhaSilencio()
    {
        var raiz = Item(1) with { GmailThreadId = 1501, GmailMessageId = 1111 };
        var outra = Item(2) with { GmailThreadId = 1502, GmailMessageId = 1112, MessageId = raiz.MessageId };
        var par = Conversas.Agrupar([raiz, outra], []);
        var config = new Preferencias().Alterar(par.Single(c => c.Contem(raiz.Chave)), p => p with { Silenciada = true });
        Assert.False(config.DaConversa(par.Single(c => c.Contem(outra.Chave))).Silenciada);
        var filho = Item(3) with { GmailThreadId = 1501, GmailMessageId = 1113 };
        Assert.True(config.DaConversa(Assert.Single(Conversas.Agrupar([filho], []))).Silenciada);
        var outraConta = filho with { Chave = filho.Chave with { ContaId = "b" } };
        Assert.False(config.DaConversa(Assert.Single(Conversas.Agrupar([outraConta], []))).Silenciada);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(Buscador.PorPagina + 6)]
    public async Task RespostasEncadeadasSemReferencesRespeitamSilencioInclusiveEntrePaginas(int quantidade)
    {
        using var pasta = new Temporarios();
        var inicial = Item(1);
        var anterior = inicial;
        for (uint i = 2; i <= quantidade + 1; i++) anterior = Item(i, anterior.MessageId);
        var avulsa = Item((uint)quantidade + 7);
        var p = new Preferencias { Contas = [caixa.Conta] };
        p = p.Alterar(Assert.Single(Conversas.Agrupar([inicial], [])), x => x with { Silenciada = true });
        var pronto = Sinal<Action<AvisoCaixa>>();
        caixa.Vigia = (informar, ct) =>
        {
            informar(new(1, 4, 2));
            pronto.TrySetResult(informar);
            return Task.Delay(Timeout.Infinite, ct);
        };
        await using var central = await CriarAsync(pasta, p);
        var recebidos = new List<Chegada>();
        var fim = Sinal<bool>();
        central.Chegou += c => { recebidos.Add(c); if (recebidos.Count == quantidade + 1) fim.TrySetResult(true); };
        var avisar = await pronto.Task.WaitAsync(TimeSpan.FromSeconds(5));
        avisar(new(quantidade + 2, 4, avulsa.Chave.Uid + 1));
        await fim.Task.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(avulsa.Chave, Assert.Single(recebidos, r => r.Token != "").Mensagem.Chave);
        Assert.Equal(anterior.Chave, Assert.Single(central.Opcoes.Conversas).Referencia);
        Assert.True(central.Opcoes.DaConversa(Assert.Single(Conversas.Agrupar([Item(200, inicial.MessageId)], []))).Silenciada);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PrazoEAdiamentoDisparamUmaUnicaVezMesmoAoReabrir(bool prazo, bool notificar)
    {
        using var pasta = new Temporarios();
        var original = Item(8);
        var c = Conversas.Agrupar([original], []).Single();
        var config = new Preferencias { Contas = [caixa.Conta], Notificar = notificar };
        DateTimeOffset previsto = DateTimeOffset.UtcNow.AddHours(-1);
        int ocorrencias = 0;
        await using (var central = await CriarAsync(pasta, config))
        {
            var sinal = Sinal<LembreteConversa>();
            central.Lembrete += msg => { Interlocked.Increment(ref ocorrencias); sinal.TrySetResult(msg); };
            await central.AlterarAsync(p => p.Alterar(c, x => prazo ? x with { Prazo = previsto } : x with { Adiada = previsto }));
            var aviso = await sinal.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(prazo, aviso.Prazo);
            Assert.Equal(notificar, aviso.Token.Length > 0);
            if (notificar) Assert.Equal(original.Chave, await central.ResolverAvisoAsync(aviso.Token, default));
            Assert.True(central.Opcoes.Exibir(c, null, DateTimeOffset.UtcNow));
            Assert.Equal(prazo, central.Opcoes.Exibir(c, "prazo", DateTimeOffset.UtcNow));
        }
        await using var reinicio = new CentralCorreio(new(pasta.Pasta), (_, _) => caixa);
        reinicio.Lembrete += _ => Interlocked.Increment(ref ocorrencias);
        await reinicio.IniciarAsync(default);
        Assert.Null(CentralCorreio.ProximoLembrete(reinicio.Opcoes.DaConversa(c)));
        Assert.Equal(1, ocorrencias);
    }

    [Fact]
    public async Task MudancaDeConfiguracaoCancelaAvisoFuturoEAberturaSemContasPodeSerEncerrada()
    {
        using var pasta = new Temporarios();
        await using var central = await CriarAsync(pasta, new());
        var c = Conversas.Agrupar([Item(9)], []).Single();
        var futuro = DateTimeOffset.Now.AddMonths(2);
        await central.AlterarAsync(p => (p with { Contas = [caixa.Conta] }).Alterar(c, x => x with { Prazo = futuro }));
        Assert.Equal(futuro, CentralCorreio.ProximoLembrete(central.Opcoes.DaConversa(c)));
        await central.AlterarAsync(p => p.Alterar(c, x => x with { Prazo = null }));
        Assert.Empty(central.Opcoes.Conversas);
        await central.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }
}
