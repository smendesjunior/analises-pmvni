namespace Pmvni.Correio.Testes.Migracao;

public sealed class AtualizacaoPerfilTestes
{
    sealed class PausaNaCopia(ManualResetEventSlim continuar) : IProgress<string>
    {
        public TaskCompletionSource Copiando { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Report(string etapa)
        {
            if (!etapa.StartsWith("Cópia de segurança", StringComparison.Ordinal) || !Copiando.TrySetResult()) return;
            if (!continuar.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException();
        }
    }

    [Fact]
    public async Task AbreCaixaEAlteraPreferenciasEnquantoCopiaPerfilSemDisputarSessao()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        await using var central = ensaio.Abrir();
        using var continuar = new ManualResetEventSlim();
        var progresso = new PausaNaCopia(continuar);
        var copia = ensaio.Migrador.PrepararAtualizacaoAsync(central, progresso, default);
        try
        {
            await progresso.Copiando.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await central.IniciarAsync(default).WaitAsync(TimeSpan.FromSeconds(5));
            await central.AlterarAsync(p => p with { Unificada = true }).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(copia.IsCompleted);
        }
        finally { continuar.Set(); }
        Assert.NotNull(await copia);
        Assert.True(central.Opcoes.Unificada);
        Assert.False(Assert.Single(central.Opcoes.Contas).Ativa);
        Assert.Equal(0, ensaio.Sessoes);
    }

    [Fact]
    public async Task PerfilAusenteOuSemPreferenciasNaoCriaCofreNemMarcaImportacao()
    {
        using var ensaio = new PerfilSintetico();
        Assert.Null(await ensaio.Migrador.PrepararAtualizacaoAsync(default));
        Assert.False(Directory.Exists(ensaio.Raiz));
        ensaio.Gravar("resto.txt", "sem conta");
        Assert.Null(await ensaio.Migrador.PrepararAtualizacaoAsync(default));
        Assert.Single(Directory.GetDirectories(ensaio.Raiz));
    }

    [Fact]
    public async Task RetomaDepoisDoBloqueioImportaUmaVezERespeitaReversaoMesmoAoReabrir()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        var migrador = ensaio.Migrador;
        var trava = ensaio.Gravar("parent.lock", "");
        using (File.Open(trava, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAsync<IOException>(() => migrador.PrepararAtualizacaoAsync(default));
        File.Delete(trava);
        var originais = ensaio.Resumo(ensaio.Perfil);
        var veio = await migrador.PrepararAtualizacaoAsync(default);
        Assert.NotNull(veio);
        Assert.Equal(originais, ensaio.Resumo(Path.Combine(veio.Backup, "Perfil")));
        Assert.Null(await migrador.PrepararAtualizacaoAsync(default));
        Assert.Single(Directory.GetDirectories(ensaio.Raiz, "Migracao-*"));
        await using (var central = ensaio.Abrir())
        {
            await central.IniciarAsync(default);
            Assert.False(Assert.Single(central.Opcoes.Contas).Ativa);
            Assert.Empty(central.Ativas);
            Assert.Equal(0, ensaio.Sessoes);
            await migrador.RestaurarAsync(central, default);
        }
        Assert.Null(await migrador.PrepararAtualizacaoAsync(default));
        await using var reaberta = ensaio.Abrir();
        await reaberta.IniciarAsync(default);
        Assert.True(reaberta.Opcoes.ImportacaoRevertida);
        Assert.Empty(reaberta.Opcoes.Contas);
        // Ainda é possível solicitar outra importação manual.
        Assert.True((await migrador.ImportarAsync(reaberta, null, default)).Encontrado);
        Assert.False(reaberta.Opcoes.ImportacaoRevertida);
        Assert.Equal(originais, ensaio.Resumo(ensaio.Perfil));
    }

    [Theory]
    [InlineData("mesma", 1)]
    [InlineData("pausada", 1)]
    [InlineData("smtp", 2)]
    [InlineData("usuario", 2)]
    [InlineData("metodo", 2)]
    [InlineData("ambigua", 3)]
    public async Task MantemConfiguracaoEAssociacaoApenasSeCaixaUnicaEIdentica(string caso, int esperado)
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        const string email = "ana@exemplo.invalid";
        var existente = new Conta("nativa", email,
            new("IMAP.exemplo.invalid", 993, caso == "usuario" ? "outro" : email, Tls.Direto,
                caso == "metodo" ? Autenticacao.Senha : Autenticacao.OAuth2),
            new(caso == "smtp" ? "outro.invalid" : "smtp.exemplo.invalid", 465, email))
        {
            Ativa = caso != "pausada", Identidades = [new("Ana atual", email, "minha assinatura")]
        };
        await using (var central = ensaio.Abrir())
            await central.AlterarAsync(p => p with { Contas = caso == "ambigua" ?
                [existente, existente with { Id = "segunda" }] : [existente] });

        var resultado = await ensaio.Migrador.PrepararAtualizacaoAsync(default);
        Assert.NotNull(resultado);
        await using var reaberta = ensaio.Abrir();
        await reaberta.CarregarAsync(default);
        var prefs = reaberta.Opcoes;
        Assert.Equal(esperado, prefs.Contas.Length);
        var original = Assert.Single(prefs.Contas, c => c.Id == existente.Id);
        Assert.Equal(existente.Ativa, original.Ativa);
        Assert.Equal("minha assinatura", Assert.Single(original.Identidades).Assinatura);
        var id = Assert.Single(resultado.Contas).Id;
        Assert.Equal(esperado == 1, id == original.Id);
        Assert.All(prefs.Etiquetas, e => Assert.Equal(id, e.ContaId));
        Assert.DoesNotContain(prefs.VinculosIdentidades, v => v.ContaId == existente.Id);
        Assert.DoesNotContain(prefs.SegurancaIdentidades, v => v.ContaId == existente.Id);
        Assert.All(prefs.Regras, r => { Assert.Equal(id, r.ContaId); Assert.False(r.Ativa); });
        Assert.Equal(0, ensaio.Sessoes);
        if (caso == "mesma")
        {
            await reaberta.AlterarAsync(p => p with
            {
                Etiquetas = p.Etiquetas.Select(e => e.Chave == "dono" ? e with { Nome = "EDITADA" } : e).ToArray()
            });
            await ensaio.Migrador.RestaurarAsync(reaberta, default);
            Assert.True(Assert.Single(reaberta.Opcoes.Contas).Ativa);
            Assert.Equal("EDITADA", Assert.Single(reaberta.Opcoes.Etiquetas).Nome);
            Assert.Empty(reaberta.Opcoes.Regras);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task GmailImportadoSoAcompanhaMetodoConfirmadoParaMesmoDestino(bool trocarPorta, bool emRevisao)
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        ensaio.Gravar("user.js", """
            user_pref("mail.server.server1.hostname", "imap.gmail.com");
            user_pref("mail.identity.id1.fcc_folder", "imap://ana%40exemplo.invalid@imap.gmail.com/INBOX/Sent");
            user_pref("mail.smtpserver.smtp1.hostname", "smtp.gmail.com");
            user_pref("mail.smtpserver.smtp1.authMethod", 10);
            user_pref("mail.identity.id2.smtpServer", "outro");
            user_pref("mail.smtpserver.outro.hostname", "outro.exemplo.invalid");
            user_pref("mail.smtpserver.outro.try_ssl", 3);
            """);
        await ensaio.Migrador.PrepararAtualizacaoAsync(default);
        await using var central = new CentralCorreio(new(Path.Combine(ensaio.Raiz, "Nativo")),
            (conta, _) => new ServidorEmMemoria { Conta = conta });
        await central.CarregarAsync(default);
        var importada = Assert.Single(central.Opcoes.Contas);
        if (emRevisao) await central.AlterarAsync(p => p with
        {
            VinculosIdentidades = p.VinculosIdentidades.Select(v => v with { RevisarSmtp = true }).ToArray()
        });
        var gmail = importada with
        {
            Ativa = true, Imap = importada.Imap with { Autenticacao = Autenticacao.SenhaDeAplicativo },
            Smtp = importada.Smtp with { Autenticacao = Autenticacao.SenhaDeAplicativo, Porta = trocarPorta ? 587 : 465 }
        };
        await central.SalvarContaAsync(gmail, new("teste", "teste"), default);
        void Conferir() => central.ConferirIdentidade(gmail, gmail.Endereco, FuncaoPasta.Enviados);
        if (trocarPorta || emRevisao) Assert.Throws<InvalidOperationException>(Conferir);
        else Conferir();
        Assert.Throws<InvalidOperationException>(() =>
            central.ConferirIdentidade(gmail, "alias@exemplo.invalid", FuncaoPasta.Enviados));
    }

    [Fact]
    public async Task OutraJanelaOuCancelamentoNaoGravaImportacaoParcial()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        var migrador = ensaio.Migrador;
        await using (var central = ensaio.Abrir())
            await Assert.ThrowsAsync<CorreioEmUsoException>(() => migrador.PrepararAtualizacaoAsync(default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            migrador.PrepararAtualizacaoAsync(new CancellationToken(canceled: true)));
        Assert.Empty(Directory.GetDirectories(ensaio.Raiz, "Migracao-*"));
        Assert.NotNull(await migrador.PrepararAtualizacaoAsync(default));
    }
}
