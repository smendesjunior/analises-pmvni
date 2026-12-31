using MimeKit;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public class RecuperacaoComposicaoTestes
{
    static Conta Conta => LaboratorioComposicao.Conta;
    static Chave Rascunho(uint uid) => new(Conta.Id, "Rascunhos", 31, uid);
    static Chave Origem => new(Conta.Id, "Entrada", 55, 9);
    static MensagemEmEdicao Nova() => new(Conta)
        { Para = "destino@editor.invalid", Corpo = new("Versão de teste"), Assunto = "Parecer" };

    static ServicosDeComposicao Servicos(LaboratorioComposicao lab) =>
        new(lab.Cofre, () => [Conta], _ => [],
            (_, _, anterior, _, _) => Task.FromResult(Rascunho((anterior?.Uid ?? 0) + 1)),
            (_, _, _, _, _) => throw new InvalidOperationException("Não deveria tentar SMTP."),
            (c, id, m, ct) => lab.Cofre.GravarMimeAsync(c + id, m, ct),
            (c, id, ct) => lab.Cofre.LerMimeAsync(c + id, ct),
            (c, id, _) => { lab.Cofre.Apagar(c + id); return Task.CompletedTask; },
            (_, _) => Task.CompletedTask, _ => { });

    [Theory]
    [InlineData("")]
    [InlineData("outra@externo.invalid")]
    [InlineData("editor@editor.invalid, equipe@externo.invalid")]
    public async Task RecuperacaoNuncaConfirmaRemetentePorInferencia(string de)
    {
        using var lab = new LaboratorioComposicao();
        using var original = new MimeMessage { Body = new TextPart("plain") { Text = "Mensagem de exemplo" } };
        if (de.Length > 0) original.From.AddRange(InternetAddressList.Parse(de));
        original.To.Add(MailboxAddress.Parse("destino@editor.invalid"));
        var servicos = Servicos(lab);
        var inicial = await MensagemEmEdicao.CarregarAsync(lab.Cofre, Conta, Rascunho(1), original, ModoEscrita.Rascunho, default);
        using var primeira = new SessaoDeEscrita(servicos with
        {
            SalvarRascunhoAsync = (_, _, _, _, _) => throw new InvalidOperationException("O remetente ainda não foi escolhido.")
        }, inicial);
        Assert.True(inicial.RevisarIdentidade);
        inicial.Corpo = new("Mensagem revisada");
        primeira.Alterar(false);
        Assert.False(await primeira.SalvarAsync());
        Assert.True(primeira.Protegida);
        Assert.Contains("Escolha o remetente", primeira.Situacao);
        using var copia = await servicos.RecuperarAsync(Conta.Id, inicial.Id, default);
        Assert.NotNull(copia);
        Assert.Equal(original.From.ToString(), copia.From.ToString());
        var relida = await MensagemEmEdicao.CarregarAsync(lab.Cofre, Conta, Rascunho(1), copia, ModoEscrita.Rascunho, default);
        using var segunda = new SessaoDeEscrita(servicos, relida, pendente: true);
        Assert.True(relida.RevisarIdentidade);
        Assert.Throws<AvisoComposicao>(() => relida.Montar(false));
        relida.EscolherIdentidade(Conta.Identidades[1]);
        segunda.Alterar(false);
        Assert.True(await segunda.SalvarAsync());
        using var corrigida = relida.Montar(false);
        Assert.Equal(Conta.Identidades[1].Endereco, Assert.Single(corrigida.From.Mailboxes).Address);
        Assert.Contains("Mensagem revisada", corrigida.TextBody);
    }

    [Fact]
    public async Task FalhaDeDiscoNaoInventaPendenciaNemPerdeAVersaoAnterior()
    {
        using var lab = new LaboratorioComposicao();
        var indice = new IndiceDeEdicao(lab.Cofre);
        var servicos = Servicos(lab);
        bool falhar = true;
        using var sessao = new SessaoDeEscrita(servicos with
        {
            ProtegerAsync = (conta, id, m, ct) => falhar ? throw new IOException() : servicos.ProtegerAsync(conta, id, m, ct),
            SalvarRascunhoAsync = (_, _, _, _, _) => throw new IOException()
        }, Nova());
        sessao.Alterar(false);
        Assert.False(await sessao.SalvarAsync());
        Assert.Empty(await indice.ListarAsync(Conta.Id));
        falhar = false;
        Assert.False(await sessao.SalvarAsync());
        var anterior = Assert.Single(await indice.ListarAsync(Conta.Id));
        Assert.True(anterior.Pendente);
        falhar = true;
        sessao.Edicao.Corpo = new("Nova revisão ainda em memória");
        sessao.Alterar(false);
        Assert.False(await sessao.SalvarAsync());
        Assert.False(sessao.Protegida);
        Assert.Equal(anterior, Assert.Single(await indice.ListarAsync(Conta.Id)));
        using var salva = await servicos.RecuperarAsync(Conta.Id, anterior.Id, default);
        Assert.Contains("Versão de teste", salva!.TextBody);
        Assert.DoesNotContain("ainda em memória", salva.TextBody);
    }

    [Fact]
    public async Task CancelamentoDuranteProtecaoNaoOcultaOAtalhoConfirmado()
    {
        using var lab = new LaboratorioComposicao();
        using var cancelar = new CancellationTokenSource();
        var indice = new IndiceDeEdicao(lab.Cofre);
        var anterior = new VinculoDeEdicao(Conta.Id, "resposta@editor.invalid", Origem, ModoEscrita.Resposta,
            Rascunho(1), DateTimeOffset.UtcNow, false);
        await indice.GuardarAsync(anterior);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            indice.ProtegerAsync(anterior with { Pendente = true }, ct =>
            {
                cancelar.Cancel();
                return Task.FromCanceled(ct);
            }, cancelar.Token));
        Assert.Equal(anterior, Assert.Single(await indice.ListarAsync(Conta.Id)));
    }

    [Fact]
    public async Task ReabrirSomenteARevisaoVinculadaMesmoQuandoORascunhoDeOrigemNaoTinhaId()
    {
        using var lab = new LaboratorioComposicao();
        var indice = new IndiceDeEdicao(lab.Cofre);
        var vinculo = new VinculoDeEdicao(Conta.Id, "resposta@editor.invalid", Origem, ModoEscrita.Todos,
            Rascunho(4), DateTimeOffset.UtcNow, true);
        await indice.GuardarAsync(vinculo);
        Assert.Equal(vinculo, await indice.RevisaoAsync(Rascunho(4), null, default));
        Assert.Equal(vinculo, await indice.RevisaoAsync(Rascunho(4), vinculo.Id, default));
        await Assert.ThrowsAsync<AvisoComposicao>(() => indice.RevisaoAsync(Rascunho(4), "outro@editor.invalid", default));
        await Assert.ThrowsAsync<AvisoComposicao>(() => indice.RevisaoAsync(Rascunho(3), vinculo.Id, default));
        Assert.Null(await indice.RevisaoAsync(Rascunho(4) with { ContaId = "outra" }, vinculo.Id, default));
        Assert.Equal(vinculo, Assert.Single(await indice.ListarAsync(Conta.Id)));
    }

    [Fact]
    public async Task RetornoDoMesmoUidNaoConfirmaUmaEdicao()
    {
        using var lab = new LaboratorioComposicao();
        using var s = new SessaoDeEscrita(Servicos(lab) with
        {
            SalvarRascunhoAsync = (_, _, anterior, _, _) => Task.FromResult(anterior!.Value)
        }, Nova());
        s.Edicao.Rascunho = Rascunho(2);
        s.Alterar(false);
        Assert.False(await s.SalvarAsync());
        Assert.True(s.Protegida && s.Alterada);
        Assert.Equal(LocalDoRascunho.Pendente, s.Estado);
        Assert.Equal(Rascunho(2), s.Edicao.Rascunho);
    }

    [Fact]
    public async Task FalhaDeDescarteRemotoConservaArquivoProtegidoParaRepeticaoExplicita()
    {
        using var lab = new LaboratorioComposicao();
        var servicos = Servicos(lab);
        var indice = new IndiceDeEdicao(lab.Cofre);
        int descartes = 0;
        using var s = new SessaoDeEscrita(servicos with
        {
            SalvarRascunhoAsync = (_, _, _, _, _) => throw new IOException(),
            DescartarAsync = (_, _) => ++descartes == 1 ? throw new IOException() : Task.CompletedTask
        }, Nova());
        s.Edicao.Rascunho = Rascunho(2);
        s.Alterar(false);
        Assert.False(await s.SalvarAsync());
        await Assert.ThrowsAsync<IOException>(() => s.DescartarAsync(default));
        Assert.True(s.Protegida && !s.Bloqueada);
        Assert.Equal(Rascunho(2), Assert.Single(await indice.ListarAsync(Conta.Id)).Rascunho);
        using (var recuperada = await servicos.RecuperarAsync(Conta.Id, s.Edicao.Id, default))
            Assert.Contains("Versão de teste", recuperada!.TextBody);
        await s.DescartarAsync(default);
        Assert.Equal(2, descartes);
        Assert.True(s.Bloqueada);
        Assert.Empty(await indice.ListarAsync(Conta.Id));
        Assert.Null(await servicos.RecuperarAsync(Conta.Id, s.Edicao.Id, default));
    }

    [Fact]
    public async Task FalhaLocalDepoisDaExclusaoNaoRepeteODescarteNemAnunciaACopiaExcluida()
    {
        using var lab = new LaboratorioComposicao();
        int descartes = 0, limpezas = 0;
        var inicial = Nova();
        inicial.Rascunho = Rascunho(3);
        using var s = new SessaoDeEscrita(Servicos(lab) with
        {
            DescartarAsync = (_, _) => { descartes++; return Task.CompletedTask; },
            ApagarAsync = (_, _, _) => ++limpezas == 1 ? throw new IOException() : Task.CompletedTask
        }, inicial);
        Assert.Equal(LocalDoRascunho.Servidor, s.Estado);
        await Assert.ThrowsAsync<AvisoComposicao>(() => s.DescartarAsync(default));
        Assert.NotEqual(LocalDoRascunho.Servidor, s.Estado);
        Assert.True(s.Alterada);
        Assert.Null(s.Edicao.Rascunho);
        await s.DescartarAsync(default);
        Assert.Equal(1, descartes);
        Assert.Equal(2, limpezas);
        Assert.True(s.Bloqueada);
    }

    [Fact]
    public async Task SalvarModeloCriaIdentificadorProprioSemSubstituirORascunho()
    {
        using var lab = new LaboratorioComposicao();
        var original = Nova();
        original.Rascunho = Rascunho(22);
        string? id = null, texto = null;
        using var s = new SessaoDeEscrita(Servicos(lab) with
        {
            SalvarModeloAsync = (contaId, mensagem, _) =>
            {
                id = mensagem.MessageId;
                texto = mensagem.TextBody;
                return Task.FromResult(new Chave(contaId, "Modelos", 6, 9));
            }
        }, original);
        s.Alterar(false);
        await s.SalvarModeloAsync(default);
        Assert.NotNull(id);
        Assert.NotEqual(original.Id, id);
        Assert.Contains("Versão de teste", texto);
        Assert.Equal(Rascunho(22), s.Edicao.Rascunho);
        Assert.True(s.Alterada);
        await s.DescartarAsync(default);
        await Assert.ThrowsAsync<AvisoComposicao>(() => s.SalvarModeloAsync(default));
    }

    [Fact]
    public async Task ModeloSemIdentificacaoDoServidorNaoEhConfirmado()
    {
        using var lab = new LaboratorioComposicao();
        using var s = new SessaoDeEscrita(Servicos(lab) with
        {
            SalvarModeloAsync = (_, _, _) => Task.FromResult(new Chave(Conta.Id, "", 1, 2))
        }, Nova());
        await Assert.ThrowsAsync<AvisoComposicao>(() => s.SalvarModeloAsync(default));
        Assert.Null(s.Edicao.Rascunho);
    }

    [Fact]
    public async Task PreferenciasEMensagensProntasFicamNaContaSelecionada()
    {
        using var lab = new LaboratorioComposicao();
        var preferencias = new PreferenciasDeEscrita(false, false, 9, false);
        await preferencias.SalvarAsync(lab.Cofre, Conta.Id, default);
        Assert.Equal(preferencias, await PreferenciasDeEscrita.LerAsync(lab.Cofre, Conta.Id, default));
        Assert.Equal(new PreferenciasDeEscrita(), await PreferenciasDeEscrita.LerAsync(lab.Cofre, "outra", default));
        var resposta = new RespostaPronta("Análise preliminar", "Enviado para conferência.");
        await RespostaPronta.SalvarAsync(lab.Cofre, Conta.Id, [resposta], default);
        var item = Assert.Single(await RespostaPronta.LerAsync(lab.Cofre, Conta.Id, default));
        Assert.True(Enderecamento.Contem(item.Titulo, "analise"));
        Assert.True(Enderecamento.Contem(item.Texto, "CONFERENCIA"));
        Assert.Empty(await RespostaPronta.LerAsync(lab.Cofre, "outra", default));
    }

    [Fact]
    public async Task ReiniciaAInatividadeESalvaSomenteAUltimaRevisao()
    {
        using var lab = new LaboratorioComposicao();
        var relogio = new Relogio();
        var terminou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> gravados = [];
        using var s = new SessaoDeEscrita(Servicos(lab) with
        {
            SalvarRascunhoAsync = (_, m, _, _, _) =>
            {
                gravados.Add(m.TextBody!);
                return Task.FromResult(Rascunho(4));
            }
        }, Nova(), relogio: relogio);
        s.Mudou += () => { if (s.Estado == LocalDoRascunho.Servidor) terminou.TrySetResult(); };
        s.Alterar();
        s.Edicao.Corpo = new("Última revisão");
        s.Alterar();
        await relogio.AvancarAsync();
        await terminou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Última revisão", Assert.Single(gravados));
        Assert.Equal(3, relogio.Segundos);
    }

    [Fact]
    public async Task CancelarAoConfirmarORascunhoNaoRecriaAgendamentoAoSalvarNovamente()
    {
        using var lab = new LaboratorioComposicao();
        using var cancelar = new CancellationTokenSource();
        using var s = new SessaoDeEscrita(Servicos(lab), Nova());
        s.Mudou += () => { if (s.Estado == LocalDoRascunho.Servidor) cancelar.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            s.EnviarAsync(0, DateTimeOffset.UtcNow.AddHours(1), null, cancelar.Token));
        Assert.False(s.Enviando || s.Bloqueada);
        s.Edicao.Assunto = "Revisado após cancelar";
        s.Alterar(false);
        Assert.True(await s.SalvarAsync());
        Assert.Empty(await new IndiceDeEdicao(lab.Cofre).ListarAsync(Conta.Id));
        Assert.Null(s.Agendado);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AgendamentoComInterrupcaoOuAlteracaoExigeNovaRevisao(bool suspensao)
    {
        using var lab = new LaboratorioComposicao();
        var indice = new IndiceDeEdicao(lab.Cofre);
        var relogio = new Relogio();
        var prazo = relogio.GetUtcNow().AddSeconds(20);
        int envios = 0;
        using var s = new SessaoDeEscrita(Servicos(lab) with
        {
            AbrirRascunhoAsync = (_, _) => Task.FromResult(new MimeMessage { MessageId = "outra@editor.invalid" }),
            EnviarAsync = (_, _, _, _, _) =>
            {
                envios++;
                return Task.FromResult(new ResultadoEnvio(EstadoEnvio.Concluido, "Concluído", []));
            }
        }, Nova(), relogio: relogio);
        var enviar = s.EnviarAsync(0, prazo, null, default);
        await relogio.Agendou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var agendado = Assert.Single(await indice.ListarAsync(Conta.Id));
        Assert.Equal(prazo, agendado.Agendado);
        Assert.False(agendado.Pendente);
        await relogio.AvancarAsync(suspensao ? 90 : 0);
        await Assert.ThrowsAsync<AvisoComposicao>(() => enviar);
        Assert.Null(s.Agendado);
        Assert.Equal(0, envios);
        Assert.Empty(await indice.ListarAsync(Conta.Id));
        Assert.NotNull(s.Edicao.Rascunho);
        Assert.False(s.Bloqueada);
    }

    [Fact]
    public async Task AgendamentoComUidAntigoAindaDisponivelEBloqueadoPorSegundaRevisao()
    {
        using var lab = new LaboratorioComposicao();
        var relogio = new Relogio();
        var edicao = Nova();
        var conta = Conta with { Pastas = new() { [FuncaoPasta.Rascunhos] = "Drafts" } };
        var primeira = new Resumo(new(Conta.Id, "Drafts", 4, 1), "Revisão", conta.Endereco, relogio.GetUtcNow())
            { Rascunho = true, MessageId = edicao.Id };
        var outra = primeira with { Chave = primeira.Chave with { Uid = 2 } };
        var caixa = new ServidorEmMemoria { Conta = conta,
            Consultar = (_, _, _, _) => new([outra, primeira], false, 4) };
        var entrega = new Entrega(lab.Cofre, _ => caixa);
        using var sessao = new SessaoDeEscrita(Servicos(lab) with
        {
            SalvarRascunhoAsync = (_, _, _, _, _) => Task.FromResult(primeira.Chave),
            AbrirRascunhoAsync = (_, _) => Task.FromResult(new MimeMessage { MessageId = edicao.Id }),
            RascunhoUnicoAsync = entrega.RascunhoUnicoAsync,
            EnviarAsync = entrega.EnviarAsync
        }, edicao, relogio: relogio);
        var envio = sessao.EnviarAsync(0, relogio.GetUtcNow().AddSeconds(20), null, default);
        await relogio.AvancarAsync();
        await Assert.ThrowsAsync<AvisoComposicao>(() => envio);
        Assert.Equal(edicao.Id, Assert.Single(caixa.Consultas).MessageId);
        Assert.Equal(0, caixa.Submissoes);
    }

    sealed class Relogio : TimeProvider
    {
        readonly DateTimeOffset inicial = new(2026, 1, 15, 12, 0, 0, TimeSpan.Zero);
        readonly System.Collections.Concurrent.ConcurrentQueue<Alarme> temporizadores = new();
        internal TaskCompletionSource Agendou { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Segundos { get; private set; }
        public override DateTimeOffset GetUtcNow() => inicial.AddSeconds(Segundos);
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var item = new Alarme(callback, state, dueTime);
            temporizadores.Enqueue(item);
            Agendou.TrySetResult();
            return item;
        }
        public async Task AvancarAsync(int intervaloAdicional = 0)
        {
            await Agendou.Task.WaitAsync(TimeSpan.FromSeconds(5));
            while (temporizadores.TryDequeue(out var alarme))
            {
                if (alarme.Cancelado) continue;
                Segundos += (int)alarme.Atraso.TotalSeconds + intervaloAdicional;
                alarme.Disparar();
                return;
            }
            throw new InvalidOperationException("Não havia temporizador pendente.");
        }

        sealed class Alarme(TimerCallback callback, object? estado, TimeSpan atraso) : ITimer
        {
            internal bool Cancelado { get; private set; }
            internal TimeSpan Atraso { get; private set; } = atraso;
            internal void Disparar() => callback(estado);
            public bool Change(TimeSpan dueTime, TimeSpan period) { Atraso = dueTime; return !Cancelado; }
            public void Dispose() => Cancelado = true;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }
}
