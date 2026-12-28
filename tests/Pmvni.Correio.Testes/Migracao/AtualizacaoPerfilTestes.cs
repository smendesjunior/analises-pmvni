namespace Pmvni.Correio.Testes.Migracao;

public sealed class AtualizacaoPerfilTestes
{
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
