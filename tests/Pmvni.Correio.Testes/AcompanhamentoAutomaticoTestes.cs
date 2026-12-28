using System.Threading.Channels;

namespace Pmvni.Correio.Testes;

public class AcompanhamentoAutomaticoTestes
{
    // Duas segundas-feiras para as conferências com relógio controlado.
    static readonly DateTimeOffset envio = new(new DateTime(2048, 8, 3, 14, 0, 0, DateTimeKind.Local));
    static readonly DateTimeOffset vencimento = envio.AddDays(7);
    readonly ServidorEmMemoria caixa;
    readonly List<LembreteConversa> avisos = [];
    bool falharEntrada;
    int consultasEntrada;

    public AcompanhamentoAutomaticoTestes() => caixa = new() { Consultar = Buscar };

    Preferencias Configuracao => new()
    {
        Contas = [caixa.Conta],
        Etiquetas = [new("a", "ana", "Ana", "#336699", TipoEtiqueta.Responsavel),
            new("a", "bia", "Bia", "#336699", TipoEtiqueta.Responsavel)],
        AnalistasDosProcessos = [new("a", "ana")]
    };

    CentralCorreio Abrir(Temporarios perfil)
    {
        var central = new CentralCorreio(new(perfil.Pasta), (_, _) => caixa);
        central.Lembrete += avisos.Add;
        return central;
    }

    async Task IniciarAsync(CentralCorreio central, Preferencias? opcoes = null)
    {
        await central.AlterarAsync(_ => opcoes ?? Configuracao);
        await central.IniciarAsync(default);
    }

    Task<bool> ConferirAsync(CentralCorreio central, DateTimeOffset agora, bool reconectou = false) =>
        central.ConferirProcessosAsync(caixa, reconectou, agora, default);

    Resumo Enviar(uint uid, DateTimeOffset data, string etiqueta = "ana")
    {
        var pedido = new Resumo(new("a", "Sent", 4, uid), $"Processo {uid}/2048", caixa.Conta.Endereco, data)
        {
            Para = "autor@exemplo.invalid", MessageId = $"pedido{uid}@exemplo.invalid", Etiquetas = [etiqueta]
        };
        caixa.Itens.Add(pedido.Chave, (pedido, ""));
        return pedido;
    }

    Resumo Responder(Resumo pedido, bool automatica = false)
    {
        uint uid = automatica ? 91u : 92u;
        var resposta = new Resumo(new("a", "INBOX", 4, uid), "Re: " + pedido.Assunto, pedido.Para,
            pedido.Data.AddMinutes(automatica ? 1 : 2))
        {
            Para = pedido.De, MessageId = $"resposta{uid}@exemplo.invalid", EmRespostaA = pedido.MessageId,
            Automatica = automatica
        };
        caixa.Itens.Add(resposta.Chave, (resposta, ""));
        return resposta;
    }

    PaginaRemota Buscar(string pasta, ConsultaRemota consulta, uint? antes, int limite)
    {
        if (pasta == "INBOX")
        {
            // A expansão das referências da resposta não é uma nova conversa.
            if (consulta.Historico == null) consultasEntrada++;
            if (falharEntrada) throw new IOException("Entrada indisponível");
        }
        var itens = caixa.Itens.Values.Select(x => x.Resumo).Where(m => m.Chave.Pasta == pasta &&
            (antes == null || m.Chave.Uid < antes) &&
            (consulta.UidMinimo == null || m.Chave.Uid >= consulta.UidMinimo) &&
            (consulta.Desde == null || m.Data.LocalDateTime >= consulta.Desde) &&
            (consulta.Referencias == null || Conversas.Referencias(m).Any(consulta.Referencias.Contains)))
            .OrderByDescending(m => m.Chave.Uid).ToArray();
        return new(itens.Take(limite).ToArray(), itens.Length > limite, 4);
    }

    [Fact]
    public async Task MonitorOnlineIniciaAcompanhamentoIgnoraRetornoAutomaticoEEncerraComRespostaHumana()
    {
        using var perfil = new Temporarios();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = prazo.Token;
        var pedido = Enviar(12, DateTimeOffset.Now.AddMinutes(-5));
        var pronto = new TaskCompletionSource<Action<AvisoCaixa>>(TaskCreationOptions.RunContinuationsAsynchronously);
        caixa.Vigia = (informar, token) =>
        {
            pronto.TrySetResult(informar);
            return Task.Delay(Timeout.Infinite, token);
        };
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        var mudancas = Channel.CreateUnbounded<IReadOnlyList<Resumo>>();
        var chegadas = Channel.CreateUnbounded<Chegada>();
        central.AcompanhamentoAlterado += novas => mudancas.Writer.TryWrite(novas);
        central.Chegou += chegada => chegadas.Writer.TryWrite(chegada);
        var avisar = await pronto.Task.WaitAsync(ct);

        avisar(new(0, 4, 91));
        Assert.Equal(pedido.Chave, Assert.Single(await mudancas.Reader.ReadAsync(ct)).Chave);
        var previsto = CalendarioDoCorreio.Vencimento(pedido.Data);
        Assert.Equal(previsto, Assert.Single(central.Opcoes.Conversas).PrazoAutomatico);

        var automatica = Responder(pedido, automatica: true);
        avisar(new(1, 4, 92));
        Assert.Equal(automatica.Chave, (await chegadas.Reader.ReadAsync(ct)).Mensagem.Chave);
        var espera = Assert.Single(central.Opcoes.Conversas);
        Assert.Equal(pedido.Chave, espera.Referencia);
        Assert.Equal(previsto, espera.PrazoAutomatico);
        Assert.False(mudancas.Reader.TryRead(out _));

        var humana = Responder(pedido);
        avisar(new(2, 4, 93));
        Assert.Equal(humana.Chave, (await chegadas.Reader.ReadAsync(ct)).Mensagem.Chave);
        Assert.Empty(await mudancas.Reader.ReadAsync(ct));
        Assert.Empty(central.Opcoes.Conversas);
        Assert.Empty(avisos);
    }

    [Fact]
    public async Task NovoEnvioRenovaOPrazoEEncerramentoManualSobreviveAoProximoCicloEReinicio()
    {
        using var perfil = new Temporarios();
        var pedido = Enviar(12, envio);
        await using (var central = Abrir(perfil))
        {
            await IniciarAsync(central);
            Assert.True(await ConferirAsync(central, envio, reconectou: true));
            Assert.Equal(vencimento, Assert.Single(central.Opcoes.Conversas).PrazoAutomatico);
            var novo = pedido with
            {
                Chave = pedido.Chave with { Uid = 13 }, Data = envio.AddDays(1),
                MessageId = "novo@exemplo.invalid", EmRespostaA = pedido.MessageId, Etiquetas = []
            };
            caixa.Itens.Add(novo.Chave, (novo, ""));
            Assert.True(await ConferirAsync(central, novo.Data));
            var renovado = Assert.Single(central.Opcoes.Conversas);
            Assert.Equal(novo.Chave, renovado.Referencia);
            Assert.Equal(novo.Data, renovado.EnvioAutomatico);
            Assert.Equal(vencimento.AddDays(1), renovado.PrazoAutomatico);
            Assert.True(await ConferirAsync(central, vencimento));
            Assert.Empty(avisos);

            var conversa = Assert.Single(Conversas.Agrupar([pedido, novo], central.Opcoes.Etiquetas));
            await central.AlterarAsync(p => p.Alterar(conversa, c => c with { PrazoAutomatico = null }));
            Assert.Empty(central.Opcoes.Conversas);
            Assert.True(await ConferirAsync(central, vencimento.AddMinutes(5)));
            Assert.Empty(central.Opcoes.Conversas);
        }
        await using var retomada = Abrir(perfil);
        await retomada.IniciarAsync(default);
        Assert.True(await ConferirAsync(retomada, vencimento.AddDays(1), reconectou: true));
        Assert.Empty(retomada.Opcoes.Conversas);
        Assert.Empty(avisos);
    }

    [Fact]
    public async Task PrimeiroUsoIncluiVencidosDoAnalistaSemAvisosRetroativosEReconfereAntesDoAvisoFuturo()
    {
        using var perfil = new Temporarios();
        var antigo = Enviar(10, envio.AddDays(-10));
        Enviar(11, envio.AddHours(-1), "bia");
        var pedido = Enviar(12, envio);
        var conversa = Assert.Single(Conversas.Agrupar([pedido], Configuracao.Etiquetas));
        await using (var central = Abrir(perfil))
        {
            await IniciarAsync(central);
            Assert.True(central.Opcoes.AcompanhamentoAutomatico);
            Assert.True(await ConferirAsync(central, envio.AddMinutes(1), reconectou: true));
            Assert.Equal(2, central.Opcoes.Conversas.Length);
            Assert.Contains(central.Opcoes.Conversas, c => c.Referencia == antigo.Chave &&
                c.PrazoAutomatico == CalendarioDoCorreio.Vencimento(antigo.Data));
            var p = Assert.Single(central.Opcoes.Conversas, c => c.Referencia == pedido.Chave);
            Assert.Equal(pedido.Chave, p.Referencia);
            Assert.Equal(envio, p.EnvioAutomatico);
            Assert.Equal(vencimento, p.PrazoAutomatico);
            Assert.Null(p.Prazo);
            Assert.True(p.EmEspera);
            Assert.True(central.Opcoes.Exibir(conversa, "aguardando", envio));
            Assert.True(central.Opcoes.Exibir(conversa, "prazo", envio));
            Assert.Empty(avisos);
        }
        await using (var retomada = Abrir(perfil))
        {
            await retomada.IniciarAsync(default);
            Assert.Equal(vencimento, Assert.Single(retomada.Opcoes.Conversas, c => c.Referencia == pedido.Chave).PrazoEfetivo);
            Assert.True(await ConferirAsync(retomada, vencimento.AddMinutes(-1), reconectou: true));
            Assert.Empty(avisos);
            var anteriores = consultasEntrada;
            Assert.True(await ConferirAsync(retomada, vencimento));
            Assert.True(consultasEntrada > anteriores);
            var aviso = Assert.Single(avisos);
            Assert.True(aviso.Automatico);
            Assert.True(aviso.Prazo);
            Assert.Equal(pedido.Chave, aviso.Destino);
            Assert.True(await ConferirAsync(retomada, vencimento.AddMinutes(5)));
        }
        await using var reaberta = Abrir(perfil);
        await reaberta.IniciarAsync(default);
        Assert.True(await ConferirAsync(reaberta, vencimento.AddHours(1), reconectou: true));
        Assert.Single(avisos);
        Assert.Equal((0, 0, 0), (caixa.Submissoes, caixa.Alteracoes, caixa.Movimentos));
    }

    [Fact]
    public async Task MigracaoDeCursorAnteriorIncluiEnviosVelhosDoAnalistaSemReavisarMasAvisaOFuturoQueVenceuOffline()
    {
        using var perfil = new Temporarios();
        var antigo = Enviar(1, envio.AddYears(-2));
        Enviar(2, envio.AddMonths(-1), "bia");
        Responder(Enviar(3, envio.AddMonths(-1)));
        var recente = Enviar(4, envio);
        var grupo = Assert.Single(Conversas.Agrupar([recente], Configuracao.Etiquetas));
        var anterior = Configuracao.Alterar(grupo, p => p with { PrazoAutomatico = vencimento, EnvioAutomatico = envio })
            with { EnviosConferidos = new() { ["a"] = new("Sent", 4, 4, envio) } };
        await using var central = Abrir(perfil);
        await IniciarAsync(central, anterior);
        Assert.True(await ConferirAsync(central, vencimento.AddDays(2), true));
        Assert.Equal(2, central.Opcoes.Conversas.Length);
        Assert.Contains(central.Opcoes.Conversas, p => p.Referencia == antigo.Chave && p.EnvioAutomatico == antigo.Data);
        Assert.Equal(recente.Chave, Assert.Single(avisos).Destino);
        Assert.True(await ConferirAsync(central, vencimento.AddDays(3), true));
        Assert.Single(avisos);
    }

    [Fact]
    public async Task MaisDeUmaPaginaRecuperaAntigosAposReinicioIncluindoNovosEnviosSemReabrirEncerrados()
    {
        using var perfil = new Temporarios();
        var antigo = Enviar(1, envio.AddYears(-2));
        for (uint uid = 2; uid <= Buscador.PorPagina; uid++)
        {
            var m = Enviar(uid, envio.AddMonths(-1));
            caixa.Itens[m.Chave] = (m with { Assunto = "Mensagem sem processo" }, "");
        }
        var ultimo = antigo with { Chave = antigo.Chave with { Uid = Buscador.PorPagina + 1 },
            EmRespostaA = antigo.MessageId, MessageId = "renovado@exemplo.invalid", Data = envio.AddDays(-32) };
        caixa.Itens.Add(ultimo.Chave, (ultimo, ""));
        var outro = Enviar(Buscador.PorPagina + 2, envio.AddDays(-25));
        await using (var central = Abrir(perfil))
        {
            await IniciarAsync(central);
            Assert.True(await ConferirAsync(central, envio, true));
            Assert.Equal(2, central.Opcoes.Conversas.Length);
            var grupo = Assert.Single(Conversas.Agrupar([ultimo], Configuracao.Etiquetas));
            await central.AlterarAsync(p => p.Alterar(grupo, c => c with { PrazoAutomatico = null }, encerramentoManual: true));
            Assert.Equal(outro.Chave, Assert.Single(central.Opcoes.Conversas).Referencia);
            Assert.Empty(avisos);
        }
        var novo = Enviar(Buscador.PorPagina + 3, envio);
        await using var retomada = Abrir(perfil);
        await retomada.IniciarAsync(default);
        Assert.True(await ConferirAsync(retomada, envio.AddMinutes(5), true));
        Assert.Equal(2, retomada.Opcoes.Conversas.Length);
        Assert.Contains(retomada.Opcoes.Conversas, c => c.Referencia == novo.Chave);
        Assert.Contains(retomada.Opcoes.Conversas, c => c.Referencia == outro.Chave);
        Assert.Empty(avisos);
    }

    [Fact]
    public async Task MonitorPercorreProximaPaginaMesmoSemNovaChegada()
    {
        using var perfil = new Temporarios();
        var agora = DateTimeOffset.Now;
        var antigo = Enviar(1, agora.AddYears(-2));
        for (uint uid = 2; uid <= Buscador.PorPagina + 1; uid++)
        {
            var m = Enviar(uid, agora.AddMonths(-1));
            caixa.Itens[m.Chave] = (m with { Assunto = "Sem processo" }, "");
        }
        caixa.Vigia = (informar, ct) =>
        {
            informar(new(0, 4, 91));
            return Task.Delay(Timeout.Infinite, ct);
        };
        var resultado = new TaskCompletionSource<Chave>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var central = Abrir(perfil);
        central.AcompanhamentoAlterado += lote =>
        {
            foreach (var m in lote) resultado.TrySetResult(m.Chave);
        };
        await IniciarAsync(central);
        Assert.Equal(antigo.Chave, await resultado.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(avisos);
    }

    [Fact]
    public async Task DevolveLotesPequenosSemReconsultarTodasAsConversasEContinuaComNovaSelecao()
    {
        using var perfil = new Temporarios();
        for (uint i = 1; i <= 10; i++) Enviar(i, envio.AddMinutes(-i));
        var anterior = Enviar(11, envio.AddMonths(-1), "bia");
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        Assert.True(central.ConferindoHistorico);
        Assert.True(await ConferirAsync(central, envio));
        Assert.InRange(central.Opcoes.Conversas.Length, 1, 4);
        Assert.True(central.ConferindoHistorico);
        int maiorLote = 0;
        caixa.Atualizacao = chaves =>
        {
            maiorLote = Math.Max(maiorLote, chaves.Count);
            return chaves.Select(c => caixa.Itens[c].Resumo).ToArray();
        };
        int etapas = 0;
        while (central.ConferindoHistorico && etapas++ < 10)
            Assert.True(await ConferirAsync(central, envio));
        Assert.False(central.ConferindoHistorico);
        Assert.Equal(10, central.Opcoes.Conversas.Length);
        Assert.InRange(maiorLote, 1, 4);
        Assert.Equal(11, consultasEntrada);
        await central.AlterarAsync(p => p with { AnalistasDosProcessos = [.. p.AnalistasDosProcessos, new("a", "bia")] });
        Assert.True(central.ConferindoHistorico);
        Assert.True(await ConferirAsync(central, envio, true));
        Assert.Contains(central.Opcoes.Conversas, p => p.Referencia == anterior.Chave);
        Assert.Empty(avisos);
    }

    [Fact]
    public async Task FalhaNaPaginaPreservaAFrenteAntigaESalvaOEnvioAtual()
    {
        using var perfil = new Temporarios();
        var antigo = Enviar(1, envio.AddYears(-2));
        var novo = Enviar(2, envio);
        caixa.FalhasDePagina = 1;
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        Assert.False(await ConferirAsync(central, envio));
        Assert.Equal(novo.Chave, Assert.Single(central.Opcoes.Conversas).Referencia);
        Assert.True(central.ConferindoHistorico);
        Assert.True(await ConferirAsync(central, envio.AddMinutes(5)));
        Assert.False(central.ConferindoHistorico);
        Assert.Contains(central.Opcoes.Conversas, p => p.Referencia == antigo.Chave);
        Assert.Empty(avisos);
    }

    [Fact]
    public async Task PrimeiraMensagemCopiadaComAtrasoParaPastaAntesVaziaTambemAparece()
    {
        using var perfil = new Temporarios();
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        Assert.True(await ConferirAsync(central, envio));
        Assert.False(central.ConferindoHistorico);
        var antigo = Enviar(1, envio.AddMonths(-3));
        Assert.True(await ConferirAsync(central, envio.AddHours(2)));
        Assert.Equal(antigo.Chave, Assert.Single(central.Opcoes.Conversas).Referencia);
        Assert.Empty(avisos);
    }

    [Fact]
    public async Task RevisaAntigosEmRodizioEEncerraMesmoQuandoARespostaFoiDesviadaDaEntrada()
    {
        using var perfil = new Temporarios();
        for (uint i = 1; i <= 8; i++) Enviar(i, envio.AddMonths(-1));
        var ultimo = Enviar(9, envio.AddMonths(-1));
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        for (int i = 0; i < 3; i++) Assert.True(await ConferirAsync(central, envio));
        Assert.False(central.ConferindoHistorico);
        Assert.Equal(9, central.Opcoes.Conversas.Length);
        var resposta = Responder(ultimo);
        caixa.Itens.Remove(resposta.Chave);
        var movida = resposta with { Chave = resposta.Chave with { Pasta = "Drafts" } };
        caixa.Itens[movida.Chave] = (movida, "");
        for (int i = 1; i <= 3; i++)
        {
            var quantidade = consultasEntrada;
            Assert.True(await ConferirAsync(central, envio.AddMinutes(5 * i)));
            Assert.InRange(consultasEntrada - quantidade, 1, 4);
        }
        Assert.Equal(8, central.Opcoes.Conversas.Length);
        Assert.DoesNotContain(central.Opcoes.Conversas, p => p.Referencia == ultimo.Chave);
        Assert.Empty(avisos);
    }

    [Fact]
    public async Task TrocaDeAnalistaNaoReabreUmEnvioEncerradoManualmente()
    {
        using var perfil = new Temporarios();
        var antigo = Enviar(1, envio.AddMonths(-2));
        var outro = Enviar(2, envio.AddMonths(-1), "bia");
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        Assert.True(await ConferirAsync(central, envio));
        var grupo = Assert.Single(Conversas.Agrupar([antigo], Configuracao.Etiquetas));
        await central.AlterarAsync(p => p.Alterar(grupo, c => c with { PrazoAutomatico = null }, encerramentoManual: true));
        await central.AlterarAsync(p => p with { AnalistasDosProcessos = [new("a", "bia")] });
        Assert.True(await ConferirAsync(central, envio, true));
        Assert.Equal(outro.Chave, Assert.Single(central.Opcoes.Conversas).Referencia);
        await central.AlterarAsync(p => p with { AnalistasDosProcessos = [new("a", "ana")] });
        Assert.True(await ConferirAsync(central, envio, true));
        Assert.Empty(central.Opcoes.Conversas);
        Assert.Empty(avisos);
    }

    [Fact]
    public async Task RespostaRecebidaComEditorFechadoEncerraAEsperaAoReconectarAntesDoVencimento()
    {
        using var perfil = new Temporarios();
        var pedido = Enviar(12, envio);
        await using (var central = Abrir(perfil))
        {
            await IniciarAsync(central);
            Assert.True(await ConferirAsync(central, envio, reconectou: true));
            Assert.True(Assert.Single(central.Opcoes.Conversas).EmEspera);
        }
        Responder(pedido);
        await using var retomada = Abrir(perfil);
        await retomada.IniciarAsync(default);
        Assert.True(await ConferirAsync(retomada, envio.AddDays(2), reconectou: true));
        Assert.Empty(retomada.Opcoes.Conversas);
        Assert.True(await ConferirAsync(retomada, vencimento));
        Assert.Empty(avisos);
    }

    [Fact]
    public async Task PrazoManualPrevaleceEDesligarAcompanhamentoPreservaMarcacoesManuais()
    {
        using var perfil = new Temporarios();
        var pedido = Enviar(12, envio);
        var conversa = Assert.Single(Conversas.Agrupar([pedido], Configuracao.Etiquetas));
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        Assert.True(await ConferirAsync(central, envio, reconectou: true));
        Assert.Equal(vencimento, Assert.Single(central.Opcoes.Conversas).PrazoAutomatico);
        var manual = vencimento.AddDays(3);
        await central.AlterarAsync(p => p.Alterar(conversa, c => c with { Prazo = manual, Aguardando = true }));
        Assert.True(await ConferirAsync(central, vencimento));
        Assert.Equal(manual, Assert.Single(central.Opcoes.Conversas).PrazoEfetivo);
        Assert.Empty(avisos);
        await central.AlterarAsync(p => p with { AcompanhamentoAutomatico = false });
        var atual = Assert.Single(central.Opcoes.Conversas);
        Assert.Null(atual.PrazoAutomatico);
        Assert.Null(atual.EnvioAutomatico);
        Assert.Equal(manual, atual.PrazoEfetivo);
        Assert.True(atual.Aguardando);
    }

    [Fact]
    public async Task DesligarRemoveAEsperaAutomaticaImediatamenteEAEscolhaPersiste()
    {
        using var perfil = new Temporarios();
        Enviar(12, envio);
        await using (var central = Abrir(perfil))
        {
            await IniciarAsync(central);
            Assert.True(await ConferirAsync(central, envio, reconectou: true));
            Assert.True(Assert.Single(central.Opcoes.Conversas).EmEspera);
            await central.AlterarAsync(p => p with { AcompanhamentoAutomatico = false });
            Assert.Empty(central.Opcoes.Conversas);
        }
        caixa.Consultas.Clear();
        await using var retomada = Abrir(perfil);
        await retomada.IniciarAsync(default);
        Assert.False(retomada.Opcoes.AcompanhamentoAutomatico);
        Assert.True(await ConferirAsync(retomada, vencimento, reconectou: true));
        Assert.Empty(caixa.Consultas);
        Assert.Empty(retomada.Opcoes.Conversas);
        Assert.Empty(avisos);
    }

    [Theory]
    [InlineData(false, "a")]
    [InlineData(true, null)]
    [InlineData(true, "b")]
    public async Task DesligadoOuSemAnalistaDestaContaNaoConsultaMensagens(bool ativo, string? contaAnalista)
    {
        using var perfil = new Temporarios();
        Enviar(12, envio);
        await using var central = Abrir(perfil);
        await IniciarAsync(central, Configuracao with
        {
            AcompanhamentoAutomatico = ativo,
            AnalistasDosProcessos = contaAnalista == null ? [] : [new(contaAnalista, "ana")]
        });
        Assert.True(await ConferirAsync(central, envio, reconectou: true));
        Assert.Empty(caixa.Consultas);
        Assert.Empty(central.Opcoes.Conversas);
    }

    [Fact]
    public async Task AdicionarAnalistaPreservaPrazoVencidoEEncerrarDuranteFalhaNaoReabre()
    {
        using var perfil = new Temporarios();
        var pedido = Enviar(12, envio);
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        Assert.True(await ConferirAsync(central, envio));
        Assert.True(await ConferirAsync(central, vencimento));
        await central.AlterarAsync(p => p with { AnalistasDosProcessos = [.. p.AnalistasDosProcessos, new("a", "bia")] });
        Assert.True(await ConferirAsync(central, vencimento.AddMinutes(10), true));
        Assert.Equal(vencimento, Assert.Single(central.Opcoes.Conversas).PrazoAvisado);
        Assert.Single(avisos);
        falharEntrada = true;
        Assert.False(await ConferirAsync(central, vencimento.AddMinutes(15), true));
        var grupo = Conversas.Agrupar([pedido], Configuracao.Etiquetas).Single();
        await central.AlterarAsync(p => p.Alterar(grupo, x => x with { PrazoAutomatico = null }));
        falharEntrada = false;
        Assert.True(await ConferirAsync(central, vencimento.AddMinutes(20), true));
        Assert.Empty(central.Opcoes.Conversas);
        Assert.Single(avisos);
    }

    [Fact]
    public async Task ConfirmacaoTardiaDaEntregaNaoPerdeEnvioNemCriaPrazoDuranteIncerteza()
    {
        using var perfil = new Temporarios();
        var pedido = Enviar(12, envio);
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        Pendencia[] pendentes = [new("a", pedido.MessageId, envio, null, AceiteSmtp.Incerto, [], CopiaConfirmada: true)];
        await central.Cofre.GravarAsync("envios/1/a", pendentes);
        await ConferirAsync(central, envio);
        Assert.Empty(central.Opcoes.Conversas);
        await central.Cofre.GravarAsync("envios/1/a", Array.Empty<Pendencia>());
        Assert.True(await ConferirAsync(central, envio.AddMinutes(5)));
        Assert.Equal(vencimento, Assert.Single(central.Opcoes.Conversas).PrazoAutomatico);
    }

    [Fact]
    public async Task AtribuicaoTardiaDoAnalistaMantemDataDoEnvioEEncerramentoIndividual()
    {
        using var perfil = new Temporarios();
        var pedido = Enviar(12, envio, "bia");
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        Assert.True(await ConferirAsync(central, envio));
        Assert.Empty(central.Opcoes.Conversas);
        pedido = pedido with { Etiquetas = ["ana"] };
        caixa.Itens[pedido.Chave] = (pedido, "");
        Assert.True(await ConferirAsync(central, envio.AddHours(1), true));
        Assert.Equal(vencimento, Assert.Single(central.Opcoes.Conversas).PrazoAutomatico);
        var grupo = Conversas.Agrupar([pedido], Configuracao.Etiquetas).Single();
        await central.AlterarAsync(p => p.Alterar(grupo, x => x with { PrazoAutomatico = null }));
        Assert.True(await ConferirAsync(central, envio.AddHours(2), true));
        Assert.Empty(central.Opcoes.Conversas);
    }

    [Fact]
    public async Task HistoricoParcialNaoPerdeEnvioNemGeraAvisoSemConfirmarQueNaoHouveResposta()
    {
        using var perfil = new Temporarios();
        var pedido = Enviar(12, envio);
        await using var central = Abrir(perfil);
        await IniciarAsync(central);
        falharEntrada = true;
        Assert.False(await ConferirAsync(central, envio, reconectou: true));
        Assert.Empty(central.Opcoes.Conversas);
        falharEntrada = false;
        Assert.True(await ConferirAsync(central, envio.AddMinutes(5)));
        Assert.Equal(vencimento, Assert.Single(central.Opcoes.Conversas).PrazoAutomatico);
        Responder(pedido);
        falharEntrada = true;
        Assert.False(await ConferirAsync(central, vencimento));
        Assert.Equal(vencimento, Assert.Single(central.Opcoes.Conversas).PrazoAutomatico);
        Assert.Empty(avisos);
        falharEntrada = false;
        Assert.True(await ConferirAsync(central, vencimento.AddMinutes(5)));
        Assert.Empty(central.Opcoes.Conversas);
        Assert.Empty(avisos);
    }
}
