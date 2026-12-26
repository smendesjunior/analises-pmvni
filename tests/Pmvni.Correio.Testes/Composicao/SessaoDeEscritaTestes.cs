using MimeKit;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public class SessaoDeEscritaTestes
{
    readonly Conta conta = LaboratorioComposicao.Conta;
    static Chave Remota(uint uid = 1) => new("interno", "Rascunhos", 48, uid);
    MensagemEmEdicao Nova() => new(conta) { Para = "destino@teste.invalid", Assunto = "Revisão", Corpo = new("Inicial") };

    ServicosDeComposicao Servicos(LaboratorioComposicao lab) =>
        new(lab.Cofre, () => [conta], _ => [],
            (_, _, _, revisao, _) => Task.FromResult(Remota((uint)revisao)),
            (_, _, _, _, _) => Task.FromResult(new ResultadoEnvio(EstadoEnvio.Concluido, "Concluído", [])),
            (c, id, m, ct) => lab.Cofre.GravarMimeAsync(c + id, m, ct),
            (c, id, ct) => lab.Cofre.LerMimeAsync(c + id, ct),
            (c, id, _) => { lab.Cofre.Apagar(c + id); return Task.CompletedTask; },
            (_, _) => Task.CompletedTask, _ => { });

    [Fact]
    public async Task GravacaoLentaNaoSobrepoeOutraEdicao()
    {
        using var lab = new LaboratorioComposicao();
        var bloqueio = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var iniciou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        List<(long Id, string? Texto, Chave? Anterior)> gravadas = [];
        var servicos = Servicos(lab) with
        {
            SalvarRascunhoAsync = async (_, m, anterior, revisao, _) =>
            {
                if (revisao == 1) { iniciou.SetResult(); await bloqueio.Task; }
                gravadas.Add((revisao, m.TextBody, anterior));
                return Remota((uint)revisao);
            }
        };
        using var sessao = new SessaoDeEscrita(servicos, Nova());
        sessao.Alterar(false);
        var primeira = sessao.SalvarAsync();
        await iniciou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        sessao.Edicao.Corpo = new("Texto mais recente");
        sessao.Alterar(false);
        var segunda = sessao.SalvarAsync();
        bloqueio.SetResult();
        Assert.True(await primeira);
        Assert.True(await segunda);
        Assert.Equal(2, gravadas.Count);
        Assert.Equal((1, "Inicial", null), gravadas[0]);
        Assert.Equal((2, "Texto mais recente", Remota()), gravadas[1]);
        Assert.False(sessao.Alterada || sessao.Protegida);
        Assert.Equal(LocalDoRascunho.Servidor, sessao.Estado);
        Assert.Empty(Directory.GetFiles(lab.Pasta));
    }

    [Fact]
    public async Task OfflinePreservaPendenteProtegidaERetomaSemPerderConteudo()
    {
        using var lab = new LaboratorioComposicao();
        var servicos = Servicos(lab) with { SalvarRascunhoAsync = (_, _, _, _, _) => throw new IOException("offline") };
        var indice = new IndiceDeEdicao(lab.Cofre);
        using (var primeira = new SessaoDeEscrita(servicos, Nova()))
        {
            primeira.Edicao.Corpo = new("Dados exclusivamente sintéticos");
            primeira.Alterar(false);
            Assert.False(await primeira.SalvarAsync());
            Assert.True(primeira.Protegida && primeira.Alterada);
            Assert.Equal(LocalDoRascunho.Pendente, primeira.Estado);
            Assert.DoesNotContain("salvo no servidor", primeira.Situacao);
        }

        var dados = Assert.Single(await indice.ListarAsync(conta.Id));
        Assert.True(dados.Pendente);
        Assert.Empty(await indice.ListarAsync("outra"));
        using var mime = await servicos.RecuperarAsync(conta.Id, dados.Id, default);
        Assert.NotNull(mime);
        var reaberta = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, null, mime, ModoEscrita.Rascunho, default);
        using var segunda = new SessaoDeEscrita(Servicos(lab), reaberta, pendente: true);
        Assert.Equal("Dados exclusivamente sintéticos", segunda.Edicao.Corpo.Texto);
        Assert.True(await segunda.SalvarAsync());
        Assert.Null(await servicos.RecuperarAsync(conta.Id, dados.Id, default));
        Assert.Empty(await indice.ListarAsync(conta.Id));
    }

    [Fact]
    public async Task FalhaDuplaNaoMostraMensagemProtegidaOuSalva()
    {
        using var lab = new LaboratorioComposicao();
        var servicos = Servicos(lab) with
        {
            SalvarRascunhoAsync = (_, _, _, _, _) => throw new IOException("offline"),
            ProtegerAsync = (_, _, _, _) => throw new IOException("disco")
        };
        using var sessao = new SessaoDeEscrita(servicos, Nova());
        sessao.Alterar(false);
        Assert.False(await sessao.SalvarAsync());
        Assert.Equal(LocalDoRascunho.Falha, sessao.Estado);
        Assert.False(sessao.Protegida);
    }

    [Theory]
    [InlineData(EstadoEnvio.AConfirmar)]
    [InlineData(EstadoEnvio.CopiaPendente)]
    [InlineData(EstadoEnvio.Parcial)]
    public async Task AceiteParcialIncertoOuSemCopiaBloqueiaReenvioEDescarte(EstadoEnvio resultado)
    {
        using var lab = new LaboratorioComposicao();
        int envios = 0;
        var servicos = Servicos(lab) with
        {
            EnviarAsync = (_, _, _, _, _) =>
            {
                envios++;
                return Task.FromResult(new ResultadoEnvio(resultado, "Revisar", ["recusado@teste.invalid"]));
            }
        };
        using var sessao = new SessaoDeEscrita(servicos, Nova());
        var retorno = await sessao.EnviarAsync(0, null, null, default);
        Assert.Equal(resultado, retorno.Estado);
        Assert.Single(retorno.Recusados);
        Assert.True(sessao.Bloqueada);
        Assert.NotNull(sessao.Edicao.Rascunho);
        await Assert.ThrowsAsync<AvisoComposicao>(() => sessao.EnviarAsync(0, null, null, default));
        await Assert.ThrowsAsync<AvisoComposicao>(() => sessao.DescartarAsync(default));
        Assert.Equal(1, envios);
    }

    [Fact]
    public async Task QuedaSemConfirmacaoTambemTrava()
    {
        using var lab = new LaboratorioComposicao();
        using var sessao = new SessaoDeEscrita(Servicos(lab) with
        {
            EnviarAsync = (_, _, _, _, _) => throw new IOException("transporte indisponível")
        }, Nova());
        Assert.Equal(EstadoEnvio.AConfirmar, (await sessao.EnviarAsync(0, null, null, default)).Estado);
        Assert.True(sessao.Bloqueada);
    }

    [Fact]
    public async Task CancelamentoAntesDoSmtpEDuploCliqueNaoSubmetem()
    {
        using var lab = new LaboratorioComposicao();
        int envios = 0;
        var servicos = Servicos(lab) with
        {
            EnviarAsync = (_, _, _, _, _) => { envios++; return Task.FromResult(new ResultadoEnvio(EstadoEnvio.Concluido, "", [])); }
        };
        using var sessao = new SessaoDeEscrita(servicos, Nova());
        using var cancelamento = new CancellationTokenSource();
        var emEspera = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tarefa = sessao.EnviarAsync(120, null, new Progresso(p => { if (p.Etapa == EtapaEnvio.Aguardando) emEspera.TrySetResult(); }), cancelamento.Token);
        await emEspera.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<AvisoComposicao>(() => sessao.EnviarAsync(0, null, null, default));
        cancelamento.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarefa);
        Assert.Equal(0, envios);
        Assert.False(sessao.Bloqueada || sessao.Enviando);
        Assert.Equal(EstadoEnvio.Concluido, (await sessao.EnviarAsync(0, null, null, default)).Estado);
        Assert.Equal(1, envios);
    }

    [Fact]
    public async Task PrazoVencidoExigeRevisaoESemEnvio()
    {
        using var lab = new LaboratorioComposicao();
        int envios = 0;
        using var sessao = new SessaoDeEscrita(Servicos(lab) with
        {
            EnviarAsync = (_, _, _, _, _) => { envios++; return Task.FromResult(new ResultadoEnvio(EstadoEnvio.Concluido, "", [])); }
        }, Nova());
        await Assert.ThrowsAsync<AvisoComposicao>(() => sessao.EnviarAsync(0, DateTimeOffset.Now.AddMinutes(-5), null, default));
        Assert.Equal(0, envios);
        Assert.NotNull(sessao.Edicao.Rascunho);
        Assert.False(sessao.Bloqueada);
    }

    [Fact]
    public async Task ChaveDeOutraContaNaoConfirmaRascunho()
    {
        using var lab = new LaboratorioComposicao();
        using var sessao = new SessaoDeEscrita(Servicos(lab) with
        {
            SalvarRascunhoAsync = (_, _, _, _, _) => Task.FromResult(Remota() with { ContaId = "outra" })
        }, Nova());
        Assert.False(await sessao.SalvarAsync());
        Assert.True(sessao.Protegida);
        Assert.Null(sessao.Edicao.Rascunho);
    }

    sealed class Progresso(Action<ProgressoDeEnvio> aoMudar) : IProgress<ProgressoDeEnvio>
    {
        public void Report(ProgressoDeEnvio value) => aoMudar(value);
    }
}
