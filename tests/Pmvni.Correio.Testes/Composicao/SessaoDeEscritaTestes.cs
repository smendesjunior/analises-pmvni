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

    readonly Conta secundaria = new("segunda", "obras@prefeitura.invalid",
        new("imap.prefeitura.invalid", 993, "obras"), new("smtp.prefeitura.invalid", 465, "obras"))
    {
        Nome = "Obras",
        Identidades = [new("Equipe", "equipe@prefeitura.invalid", "Equipe de projetos")]
    };

    [Fact]
    public async Task SeletorDeIncluiOutrasContasMasExigeConexaoEIdentidadeDaContaCorreta()
    {
        using var lab = new LaboratorioComposicao();
        var inativa = secundaria with { Ativa = false };
        var opcoes = RemetenteDeEscrita.Listar([inativa, conta], conta.Id);
        Assert.Equal(4, opcoes.Length);
        Assert.Equal(conta.Id, opcoes[0].ContaId);
        Assert.Equal(secundaria.Endereco, opcoes[2].Identidade.Endereco);
        Assert.Contains("Conectar", opcoes[3].Rotulo);
        Assert.Contains("via " + secundaria.Endereco, opcoes[3].Rotulo);
        var servicos = Servicos(lab) with { Contas = () => [conta, inativa] };
        using var sessao = new SessaoDeEscrita(servicos, Nova());
        var id = sessao.Edicao.Id;
        await Assert.ThrowsAsync<AvisoComposicao>(() => sessao.MudarRemetenteAsync(opcoes[2] with { Ativa = true }, default));
        await Assert.ThrowsAsync<AvisoComposicao>(() =>
            sessao.MudarRemetenteAsync(opcoes[0] with { Identidade = opcoes[3].Identidade }, default));
        Assert.Equal(conta.Id, sessao.Edicao.Conta.Id);
        Assert.Equal(id, sessao.Edicao.Id);
        Assert.False(sessao.Alterada);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task TrocarAliasMantemCriptografiaEscolhidaEAplicaProtecaoDoNovoRemetente(
        bool marcada, bool? padraoDoAlias)
    {
        using var lab = new LaboratorioComposicao();
        var servicos = Servicos(lab) with
        {
            SegurancaIdentidade = (id, email) => padraoDoAlias is bool padrao
                ? new SegurancaIdentidade(id, email, false, padrao, "", "Destino", "", false, false) : null
        };
        using var sessao = new SessaoDeEscrita(servicos, Nova());
        var edicao = sessao.Edicao;
        edicao.AplicarSeguranca(new(conta.Id, edicao.Identidade.Endereco, false, false, "", "Origem", "", false, false));
        edicao.Criptografar = marcada;
        var escolha = RemetenteDeEscrita.Listar(servicos.Contas(), conta.Id)[1];
        await sessao.MudarRemetenteAsync(escolha, default);

        bool cifrar = marcada || padraoDoAlias == true;
        Assert.Equal(escolha.Identidade, edicao.Identidade);
        Assert.Equal(padraoDoAlias.HasValue ? "Destino" : null, edicao.Seguranca?.CertificadoCifra);
        Assert.Equal(cifrar, edicao.Criptografar);
        using var rascunho = edicao.Montar(rascunho: true);
        Assert.Equal(cifrar, CamposDeRascunho.Ler(rascunho)!.Criptografar);
        edicao.Cco = "oculta@teste.invalid";
        if (cifrar) Assert.Throws<AvisoComposicao>(() => edicao.Conferir());
        else Assert.Single(edicao.Conferir().Cco);
    }

    [Fact]
    public async Task TrocaDuranteGravacaoPreservaOriginalEUsaContaAssinaturaETransporteEscolhidos()
    {
        using var lab = new LaboratorioComposicao();
        var iniciou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var liberar = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var destino = new Chave(secundaria.Id, "Rascunhos", 29, 12);
        var identidade = secundaria.Identidades[0];
        await PadraoDeAssinatura.SalvarAsync(lab.Cofre, secundaria, identidade,
            new("Bia", "Bia\nObras"), false, default);
        List<(string Conta, Chave? Anterior)> gravacoes = [];
        (string? Conta, Chave? Rascunho, string? De, string? Texto) enviado = default;
        var servicos = Servicos(lab) with
        {
            Contas = () => [conta, secundaria],
            SegurancaIdentidade = (id, email) => new(id, email, false, false, "", "", "", true, false),
            SalvarRascunhoAsync = async (id, _, anterior, _, _) =>
            {
                gravacoes.Add((id, anterior));
                if (id != conta.Id) return destino;
                iniciou.SetResult();
                await liberar.Task;
                return Remota();
            },
            EnviarAsync = (id, mime, chave, _, _) =>
            {
                enviado = (id, chave, mime.From.Mailboxes.Single().Address, mime.TextBody);
                return Task.FromResult(new ResultadoEnvio(EstadoEnvio.Concluido, "", []));
            }
        };
        using var sessao = new SessaoDeEscrita(servicos, Nova());
        var edicao = sessao.Edicao;
        var original = edicao.Id;
        edicao.Cc = "copia@teste.invalid";
        edicao.Cco = "oculta@teste.invalid";
        using var arquivo = new MemoryStream([1, 2, 3]);
        edicao.Arquivos.Add(await ArquivoDaMensagem.CopiarAsync(lab.Cofre, arquivo, "teste.txt", "text/plain", null, null, default));
        var salvando = sessao.SalvarAsync();
        await iniciou.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var selecao = RemetenteDeEscrita.Listar(servicos.Contas(), conta.Id).Last();
        var troca = sessao.MudarRemetenteAsync(selecao, default);
        Assert.False(troca.IsCompleted);
        liberar.SetResult();
        Assert.True(await salvando);
        Assert.True(await troca);
        Assert.Equal(secundaria.Id, edicao.Conta.Id);
        Assert.NotEqual(original, edicao.Id);
        Assert.Null(edicao.Rascunho);
        Assert.Equal(identidade, edicao.Identidade);
        Assert.Equal(secundaria.Id, edicao.Seguranca?.ContaId);
        Assert.True(edicao.SolicitarLeitura);
        Assert.Equal("teste.txt", Assert.Single(edicao.Anexos).Nome);
        Assert.Equal("copia@teste.invalid", edicao.Cc);
        Assert.Equal("oculta@teste.invalid", edicao.Cco);
        Assert.Equal("destino@teste.invalid", edicao.Para);
        Assert.Equal("Revisão", edicao.Assunto);
        Assert.Equal(EstadoEnvio.Concluido, (await sessao.EnviarAsync(0, null, null, default)).Estado);
        Assert.Equal([(conta.Id, (Chave?)null), (secundaria.Id, (Chave?)null)], gravacoes);
        Assert.Equal(secundaria.Id, enviado.Conta);
        Assert.Equal(destino, enviado.Rascunho);
        Assert.Equal(identidade.Endereco, enviado.De);
        Assert.Contains("Inicial", enviado.Texto);
        Assert.Contains("Bia", enviado.Texto);
        Assert.DoesNotContain("Equipe de projetos", enviado.Texto);
    }

    [Fact]
    public async Task RespostaPorOutraContaMantemConversaSemGravarChavesDaContaOriginal()
    {
        using var lab = new LaboratorioComposicao();
        using var recebida = new MimeMessage { Body = new TextPart("plain") { Text = "Mensagem recebida" } };
        recebida.From.Add(MailboxAddress.Parse("autor@teste.invalid"));
        recebida.To.Add(MailboxAddress.Parse(conta.Endereco));
        recebida.MessageId = "origem@teste.invalid";
        var origem = new Chave(conta.Id, "INBOX", 1, 2);
        var edicao = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, origem, recebida, ModoEscrita.Resposta, default);
        var servicos = Servicos(lab) with
        {
            Contas = () => [conta, secundaria],
            Vinculo = (id, email) => new(id, email, null, [], true, true, false, false),
            SalvarRascunhoAsync = (_, _, _, _, _) => throw new IOException("offline")
        };
        using var sessao = new SessaoDeEscrita(servicos, edicao);
        Assert.False(await sessao.MudarRemetenteAsync(RemetenteDeEscrita.Listar(servicos.Contas(), conta.Id).Last(), default));
        Assert.Null(edicao.Assinatura);
        Assert.False(await sessao.SalvarAsync());
        var indice = new IndiceDeEdicao(lab.Cofre);
        Assert.Empty(await indice.ListarAsync(conta.Id));
        var dados = Assert.Single(await indice.ListarAsync(secundaria.Id));
        Assert.Null(dados.Origem);
        Assert.Null(dados.Rascunho);
        using var copia = await servicos.RecuperarAsync(secundaria.Id, dados.Id, default);
        Assert.NotNull(copia);
        Assert.Equal("origem@teste.invalid", copia.InReplyTo);
        Assert.Contains("Mensagem recebida", copia.TextBody);
        Assert.Equal("autor@teste.invalid", copia.To.Mailboxes.Single().Address);
    }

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
        Assert.Empty(sessao.Situacao);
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
