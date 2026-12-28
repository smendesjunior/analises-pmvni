using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Migracao;

public sealed class AplicativoAnteriorTestes
{
    static string Aplicativo(PerfilSintetico ensaio) =>
        Path.Combine(ensaio.Raiz, "Editor-5.7.8-Correio-1", "Correio");

    static CentralCorreio Preparar(PerfilSintetico ensaio, bool online = true, Action<Action<AvisoCaixa>>? observar = null)
    {
        ensaio.Preencher();
        var pasta = Directory.CreateDirectory(Aplicativo(ensaio)).FullName;
        File.WriteAllText(Path.Combine(pasta, "thunderbird.exe"), "simulacro");
        File.WriteAllText(Path.Combine(pasta, "application.ini"), "[App]\r\nName=Thunderbird\r\nVersion=162.0");
        File.WriteAllText(Path.Combine(ensaio.Raiz, "correio-pmvni-v1.json"),
            "{\"pacoteSha256\":\"" + new string('a', 64) + "\"}", System.Text.Encoding.UTF8);
        return new CentralCorreio(new(Path.Combine(ensaio.Raiz, "Nativo")), (conta, _) =>
            new ServidorEmMemoria
            {
                Conta = conta,
                Vigia = (enviar, ct) =>
                {
                    observar?.Invoke(enviar);
                    enviar(new(0, 1, 5, online));
                    return Task.Delay(Timeout.Infinite, ct);
                }
            });
    }

    static async Task AtivarAsync(CentralCorreio central)
    {
        var pronto = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        central.EstadoAlterado += _ => pronto.TrySetResult();
        var conta = Assert.Single(central.Opcoes.Contas) with { Ativa = true };
        await central.SalvarContaAsync(conta, new("teste", "teste"), default);
        await pronto.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SomenteAposAcessoConfirmadoMoveUmaVezSemAlterarPerfilOuAplicativosVizinhos(bool relatorioAntigo)
    {
        using var ensaio = new PerfilSintetico();
        await using var central = Preparar(ensaio);
        var migrador = ensaio.Migrador;
        var original = ensaio.Resumo(ensaio.Perfil);
        var programa = ensaio.Resumo(Aplicativo(ensaio));
        string outro = Path.Combine(ensaio.Raiz, "thunderbird.exe");
        File.WriteAllText(outro, "outro");
        Assert.False(await migrador.ArquivarAplicativoAnteriorAsync(central, default));
        var relatorio = await migrador.ImportarAsync(central, null, default);
        Assert.True(relatorio.TodasAsContasReconhecidas);
        if (relatorioAntigo)
            await new CofreCorreio(relatorio.Backup).GravarAsync("migracao/perfil-editor/1/relatorio",
                relatorio with { TodasAsContasReconhecidas = null });
        Assert.False(await migrador.ArquivarAplicativoAnteriorAsync(central, default));
        Assert.True(migrador.AplicativoAnteriorPresente);
        await AtivarAsync(central);
        Assert.True(await migrador.ArquivarAplicativoAnteriorAsync(central, default));
        Assert.False(migrador.AplicativoAnteriorPresente);
        Assert.False(await migrador.ArquivarAplicativoAnteriorAsync(central, default));
        Assert.Equal(programa, ensaio.Resumo(Path.Combine(relatorio.Backup, "Thunderbird-PMVNI")));
        Assert.Equal(original, ensaio.Resumo(ensaio.Perfil));
        Assert.Equal(original, ensaio.Resumo(Path.Combine(relatorio.Backup, "Perfil")));
        Assert.Equal("outro", File.ReadAllText(outro));
    }

    [Theory]
    [InlineData("offline")]
    [InlineData("pop3")]
    [InlineData("conta-incompleta")]
    public async Task PreservaAplicativoQuandoFaltaUmaCaixaOuConexao(string caso)
    {
        using var ensaio = new PerfilSintetico();
        await using var central = Preparar(ensaio, online: caso != "offline");
        if (caso != "offline") ensaio.Gravar("user.js", "user_pref(\"mail.server.server2.type\", \"" +
            (caso == "pop3" ? "pop3" : "imap") + "\");");
        var migrador = ensaio.Migrador;
        var relatorio = await migrador.ImportarAsync(central, null, default);
        await AtivarAsync(central);
        Assert.False(MigradorCorreio.PodeArquivarAplicativoAnterior(central, relatorio));
        Assert.False(await migrador.ArquivarAplicativoAnteriorAsync(central, default));
        if (caso == "pop3")
        {
            await new CofreCorreio(relatorio.Backup).GravarAsync("migracao/perfil-editor/1/relatorio",
                relatorio with { TodasAsContasReconhecidas = null });
            Assert.False(await migrador.ArquivarAplicativoAnteriorAsync(central, default));
        }
        Assert.True(migrador.AplicativoAnteriorPresente);
    }

    [Theory]
    [InlineData("origem")]
    [InlineData("copia")]
    [InlineData("marcador")]
    [InlineData("programa")]
    [InlineData("outro-perfil")]
    public async Task PreservaAplicativoSeAlgumaConferenciaFalhar(string caso)
    {
        using var ensaio = new PerfilSintetico();
        await using var central = Preparar(ensaio);
        var migrador = ensaio.Migrador;
        var relatorio = await migrador.ImportarAsync(central, null, default);
        await AtivarAsync(central);
        var arquivo = caso switch
        {
            "origem" => Path.Combine(ensaio.Perfil, "prefs.js"),
            "copia" => Path.Combine(relatorio.Backup, "Perfil", "prefs.js"),
            "marcador" => Path.Combine(ensaio.Raiz, "correio-pmvni-v1.json"),
            "programa" => Path.Combine(Aplicativo(ensaio), "application.ini"),
            _ => Path.Combine(Aplicativo(ensaio), "prefs.js")
        };
        File.WriteAllText(arquivo, "alterado");
        await Assert.ThrowsAsync<InvalidDataException>(() => migrador.ArquivarAplicativoAnteriorAsync(central, default));
        Assert.True(migrador.AplicativoAnteriorPresente);
        Assert.Equal("alterado", File.ReadAllText(arquivo));
    }

    [Fact]
    public async Task RecusaAtalhoInternoParaOutraPastaQuandoSistemaPermiteCriarLinks()
    {
        using var ensaio = new PerfilSintetico();
        await using var central = Preparar(ensaio);
        var migrador = ensaio.Migrador;
        await migrador.ImportarAsync(central, null, default);
        await AtivarAsync(central);
        var link = Path.Combine(Aplicativo(ensaio), "atalho");
        var alvo = Directory.CreateDirectory(Path.Combine(ensaio.Raiz, "outra-pasta"));
        try { Directory.CreateSymbolicLink(link, alvo.FullName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        await Assert.ThrowsAsync<InvalidDataException>(() => migrador.ArquivarAplicativoAnteriorAsync(central, default));
        Assert.True(migrador.AplicativoAnteriorPresente);
        Assert.Empty(alvo.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task RetomaComMesmoRelatorioAposDesbloqueioEReconexaoSemReimportar()
    {
        using var ensaio = new PerfilSintetico();
        Action<AvisoCaixa>? avisar = null;
        await using var central = Preparar(ensaio, observar: enviar => avisar = enviar);
        var migrador = ensaio.Migrador;
        var relatorio = await migrador.ImportarAsync(central, null, default);
        var original = ensaio.Resumo(ensaio.Perfil);
        await AtivarAsync(central);
        Assert.NotNull(avisar);
        Assert.True(MigradorCorreio.PodeArquivarAplicativoAnterior(central, relatorio));
        using (File.OpenRead(Path.Combine(Aplicativo(ensaio), "thunderbird.exe")))
            await Assert.ThrowsAsync<IOException>(() => migrador.ArquivarAplicativoAnteriorAsync(central, default));

        avisar(new(0, 1, 5, false));
        Assert.False(MigradorCorreio.PodeArquivarAplicativoAnterior(central, relatorio));
        Assert.False(await migrador.ArquivarAplicativoAnteriorAsync(central, default));
        Assert.True(migrador.AplicativoAnteriorPresente);
        avisar(new(0, 1, 5, true));
        Assert.True(MigradorCorreio.PodeArquivarAplicativoAnterior(central, relatorio));
        Assert.True(await migrador.ArquivarAplicativoAnteriorAsync(central, default));
        Assert.False(migrador.AplicativoAnteriorPresente);
        Assert.True(Directory.Exists(Path.Combine(relatorio.Backup, "Thunderbird-PMVNI")));
        Assert.Equal(original, ensaio.Resumo(ensaio.Perfil));
    }

    [Fact]
    public async Task NaoForcaFechamentoNemSubstituiDestinoOcupado()
    {
        using var ensaio = new PerfilSintetico();
        await using var central = Preparar(ensaio);
        var migrador = ensaio.Migrador;
        var relatorio = await migrador.ImportarAsync(central, null, default);
        await AtivarAsync(central);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            migrador.ArquivarAplicativoAnteriorAsync(central, new CancellationToken(true)));
        using (File.OpenRead(Path.Combine(Aplicativo(ensaio), "thunderbird.exe")))
            await Assert.ThrowsAsync<IOException>(() => migrador.ArquivarAplicativoAnteriorAsync(central, default));
        var destino = Directory.CreateDirectory(Path.Combine(relatorio.Backup, "Thunderbird-PMVNI"));
        await Assert.ThrowsAsync<IOException>(() => migrador.ArquivarAplicativoAnteriorAsync(central, default));
        Assert.Empty(destino.EnumerateFileSystemInfos());
        Assert.True(migrador.AplicativoAnteriorPresente);
    }
}
