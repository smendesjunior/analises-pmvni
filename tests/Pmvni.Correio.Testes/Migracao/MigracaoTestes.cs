using System.Text.Json;
using Pmvni.Correio.Migracao;

namespace Pmvni.Correio.Testes.Migracao;

public sealed class MigracaoTestes
{
    sealed class Progresso(Action<string> aoInformar) : IProgress<string>
    {
        public void Report(string valor) => aoInformar(valor);
    }

    [Fact]
    public async Task InventarioEImportacaoNaoTocamEmPerfisDeOutraOrigem()
    {
        using var ensaio = new PerfilSintetico();
        var migrador = ensaio.Migrador;
        Assert.False((await migrador.InventariarAsync(default)).Encontrado);
        Assert.False(Directory.Exists(ensaio.Raiz));
        Assert.Throws<ArgumentException>(() => new MigradorCorreio(Path.Combine(ensaio.Raiz, "PerfilPessoal")));
        Assert.Throws<InvalidDataException>(() => MigradorCorreio.Resolver(ensaio.Raiz, "Perfil/../prefs.js"));
        Assert.Throws<InvalidDataException>(() => MigradorCorreio.Resolver(ensaio.Raiz, "Perfil/prefs.js:ads"));
        await using var central = ensaio.Abrir();
        Assert.False((await migrador.ImportarAsync(central, null, default)).Encontrado);
        Assert.Null(central.Opcoes.ImportacaoCorreio);
        Assert.Empty(Directory.EnumerateDirectories(ensaio.Raiz, "Migracao-*"));
    }

    [Fact]
    public async Task ImportaAposBackupSomenteContasInativasPreservaVinculosENaoRepeteNoReinicio()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        Directory.CreateDirectory(Path.Combine(ensaio.Perfil, "pasta-vazia"));
        var originais = ensaio.Resumo(ensaio.Perfil);
        var migrador = ensaio.Migrador;
        var inventario = await migrador.InventariarAsync(default);
        Assert.True(inventario.Encontrado);
        Assert.Empty(inventario.Backup);
        Assert.Equal(originais.Length, inventario.Arquivos);
        Assert.Equal(2, Assert.Single(inventario.Contas).Identidades);
        Assert.Single(Directory.GetDirectories(ensaio.Raiz));
        RelatorioMigracao importacao;
        await using (var central = ensaio.Abrir())
        {
            importacao = await migrador.ImportarAsync(central, null, default);
            Assert.True(importacao.Encontrado);
            Assert.Empty(importacao.Pendentes);
            Assert.Equal(originais, ensaio.Resumo(Path.Combine(importacao.Backup, "Perfil")));
            Assert.True(Directory.Exists(Path.Combine(importacao.Backup, "Perfil", "pasta-vazia")));
            var p = central.Opcoes;
            Assert.Equal(Path.GetFileName(importacao.Backup), p.ImportacaoCorreio);
            Assert.True(p.Compacta);
            Assert.True(p.RecentesPrimeiro);
            Assert.False(p.Notificar);
            Assert.DoesNotContain("segredo-descartado", JsonSerializer.Serialize(p));
            var conta = Assert.Single(p.Contas);
            Assert.False(conta.Ativa);
            Assert.Equal("Equipe", conta.Nome);
            Assert.Equal(Autenticacao.OAuth2, conta.Imap.Autenticacao);
            Assert.Equal(Tls.Direto, conta.Imap.Tls);
            Assert.Equal(465, conta.Smtp.Porta);
            Assert.Equal("INBOX.Sent", conta.Pastas[FuncaoPasta.Enviados]);
            Assert.Equal("INBOX.MeuRascunho", conta.Pastas[FuncaoPasta.Rascunhos]);
            Assert.Equal(CopiaEnviados.Confirmar, conta.Copia);
            Assert.Equal(2, conta.Identidades.Length);
            Assert.True(conta.Minha("alias@exemplo.invalid"));
            Assert.Equal("coletivo@exemplo.invalid", conta.Identidades[0].ResponderPara);
            Assert.Contains("Equipe", conta.Identidades[0].Assinatura);
            Assert.DoesNotContain("<script", conta.Identidades[0].Assinatura);
            Assert.Equal("Assinatura de texto", conta.Identidades[1].Assinatura);
            Assert.Equal(2, p.VinculosIdentidades.Length);
            Assert.True(p.SegurancaIdentidades[0].Assinar);
            Assert.Equal("12345678", p.SegurancaIdentidades[1].ChavePgp);
            Assert.Equal(2, p.Etiquetas.Length);
            Assert.Equal("dono", p.Etiquetas[0].Chave);
            Assert.Equal(TipoEtiqueta.Responsavel, p.Etiquetas[0].Tipo);
            Assert.Equal("#123456", p.Etiquetas[0].Cor);
            var regra = Assert.Single(p.Regras);
            Assert.False(regra.Ativa);
            Assert.Equal("INBOX.Acompanhamento", regra.Pasta);
            Assert.Equal("outra", regra.Etiqueta);
            Assert.Equal("Parecer", regra.Assunto);
            Assert.Contains(importacao.Avisos, a => a.Contains("filtros avançados"));
            Assert.Equal(4, p.Provedores.Length);
            Assert.All(p.Provedores, provedor => Assert.False(provedor.Ativo));
            Assert.Contains(p.Provedores, t => t.Tipo == TipoProvedor.Ics && t.Endereco.Length == 0);
        }
        await using var reaberta = ensaio.Abrir();
        await reaberta.IniciarAsync(default);
        Assert.Equal(importacao.Backup, (await migrador.UltimoAsync(reaberta, default))!.Backup);
        Assert.Equal(importacao.Backup, (await migrador.ImportarAsync(reaberta, null, default)).Backup);
        Assert.Single(reaberta.Opcoes.Contas);
        Assert.Empty(reaberta.Ativas);
        Assert.Equal(0, ensaio.Sessoes);
        await migrador.RestaurarAsync(reaberta, default);
        Assert.Empty(reaberta.Opcoes.Contas);
        Assert.Empty(reaberta.Opcoes.Etiquetas);
        Assert.Empty(reaberta.Opcoes.Provedores);
        Assert.Null(reaberta.Opcoes.ImportacaoCorreio);
        Assert.Equal(originais, ensaio.Resumo(ensaio.Perfil));
        Assert.Equal(originais, ensaio.Resumo(Path.Combine(importacao.Backup, "Perfil")));
    }

    [Fact]
    public async Task ReabrePendenciasPorContaSemLiberarEnvioOuDestinoNaoIdentificado()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        ensaio.Gravar("user.js", """
            user_pref("mail.identity.id2.smtpServer", "ausente");
            user_pref("mail.identity.id2.draft_folder", "imap://outra%40exemplo.invalid:segredo@outro.invalid/INBOX/Drafts?token=privado");
            user_pref("mail.identity.id2.fcc_folder", "mailbox://nobody@Local%20Folders/Enviados");
            user_pref("mail.identity.id1.htmlSigText", "<strong>Assinatura adicional</strong>");
            user_pref("mailnews.labels.description.1", "Aguardando");
            user_pref("mailnews.labels.color.1", "#0A34AC");
            user_pref("mailnews.labels.description.2", "Legado");
            user_pref("mailnews.tags.$label2.tag", "Atual");
            user_pref("mailnews.tags.outra.color", "#765432");
            user_pref("mailnews.tags.dono.tag", executar());
            """);
        var migrador = ensaio.Migrador;
        await using (var inicial = ensaio.Abrir()) await migrador.ImportarAsync(inicial, null, default);
        await using var central = ensaio.Abrir();
        await central.IniciarAsync(default);
        var relatorio = (await migrador.UltimoAsync(central, default))!;
        var resumo = Assert.Single(relatorio.Contas);
        var conta = Assert.Single(central.Opcoes.Contas);
        var identidade = conta.Identidades[1].Endereco;
        Assert.Contains("Assinatura adicional", conta.Identidades[0].Assinatura);
        Assert.Equal("Aguardando", central.Opcoes.Etiquetas.Single(e => e.Chave == "$label1").Nome);
        Assert.Equal("#0A34AC", central.Opcoes.Etiquetas.Single(e => e.Chave == "$label1").Cor);
        Assert.Equal("Atual", central.Opcoes.Etiquetas.Single(e => e.Chave == "$label2").Nome);
        Assert.Equal("#765432", central.Opcoes.Etiquetas.Single(e => e.Chave == "outra").Cor);
        Assert.Equal("PROCESSOS EQUIPE A", central.Opcoes.Etiquetas.Single(e => e.Chave == "dono").Nome);
        Assert.Equal(3, resumo.VinculosPendentes.Length);
        Assert.All(resumo.VinculosPendentes, v => Assert.Equal(identidade, v.Endereco));
        Assert.Contains(resumo.VinculosPendentes, v => v.Campo == "SMTP" && v.Origem == "ausente");
        Assert.Contains(resumo.VinculosPendentes, v => v.Campo == "Rascunhos" && v.Origem == "outro.invalid · INBOX/Drafts");
        Assert.DoesNotContain("segredo", JsonSerializer.Serialize(relatorio));
        Assert.DoesNotContain("privado", JsonSerializer.Serialize(resumo.VinculosPendentes));
        var filtro = Assert.Single(resumo.FiltrosPendentes);
        Assert.Equal("Encaminhamento", filtro.Nome);
        Assert.True(filtro.Ativa);
        Assert.Equal("Todas as mensagens", filtro.Condicao);
        Assert.Equal("Encaminhar para alguem@teste.invalid", Assert.Single(filtro.Acoes));
        Assert.False(Assert.Single(central.Opcoes.Regras).Ativa);
        central.ConferirIdentidade(conta, conta.Endereco, FuncaoPasta.Enviados);
        Assert.Throws<InvalidOperationException>(() => central.ConferirIdentidade(conta, identidade, FuncaoPasta.Enviados));
        Assert.Throws<InvalidOperationException>(() => central.ConferirIdentidade(conta, identidade, FuncaoPasta.Rascunhos));
        await central.AlterarAsync(p => p with
        {
            VinculosIdentidades = p.VinculosIdentidades.Select(v => v.Endereco == identidade ?
                v with { RevisarSmtp = false, RevisarPastas = [] } : v).ToArray()
        });
        central.ConferirIdentidade(conta, identidade, FuncaoPasta.Enviados);
        central.ConferirIdentidade(conta, identidade, FuncaoPasta.Rascunhos);
        Assert.Equal(0, ensaio.Sessoes);
        await migrador.RestaurarAsync(central, default);
        Assert.Single(central.Opcoes.Contas);
    }

    [Fact]
    public async Task PreservaOrdemDeFiltrosHomonimosSemConverterParcialmenteAcoesOuCondicoes()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        ensaio.Gravar("ImapMail/caixa/msgFilterRules.dat", """
            version="9"
            name="Triagem"
            enabled="yes"
            action="Mark read"
            condition="AND (subject,contains,Parecer)"
            name="Triagem"
            enabled="no"
            action="AddTag"
            actionValue="outra"
            condition="AND (from,contains,@exemplo.invalid)"
            name="Incerto"
            action="Mark read"
            action="Custom"
            actionValue="segredo-nao-exibir"
            condition="AND (subject,contains,Teste)"
            name="Duplicado"
            action="Mark read"
            condition="AND (subject,contains,Texto)"
            condition="AND (from,contains,Texto)"
            name="Outra conta"
            action="Move to folder"
            actionValue="imap://user:segredo@outro.invalid/Sent#privado"
            condition="AND (subject,contains,Parecer)"
            """);
        await using var central = ensaio.Abrir();
        var migrador = ensaio.Migrador;
        var relatorio = await migrador.ImportarAsync(central, null, default);
        Assert.Equal(["Triagem", "Triagem (2)"], central.Opcoes.Regras.Select(r => r.Nome));
        Assert.All(central.Opcoes.Regras, r => Assert.False(r.Ativa));
        var resumo = Assert.Single(relatorio.Contas);
        Assert.Equal(["Incerto", "Duplicado", "Outra conta"], resumo.FiltrosPendentes.Select(f => f.Nome));
        Assert.DoesNotContain("segredo", JsonSerializer.Serialize(resumo));
        Assert.DoesNotContain("privado", JsonSerializer.Serialize(resumo));
        Assert.Equal("Mover para outro.invalid · Sent", resumo.FiltrosPendentes[2].Acoes[0]);
        Assert.Equal(relatorio.Backup, (await migrador.ImportarAsync(central, null, default)).Backup);
        Assert.Equal(2, central.Opcoes.Regras.Length);
        await migrador.RestaurarAsync(central, default);
        Assert.Empty(central.Opcoes.Regras);
    }

    [Fact]
    public async Task ReversaoNaoApagaEdicoesPosteriores()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        await using var central = ensaio.Abrir();
        var migrador = ensaio.Migrador;
        await central.AlterarAsync(p => p with { Pessoas = [new("", "Existente", "a@teste.invalid")] });
        await migrador.ImportarAsync(central, null, default);
        await central.AlterarAsync(p => p with
        {
            Pessoas = [.. p.Pessoas, new("", "Posterior", "b@teste.invalid")],
            Etiquetas = [p.Etiquetas[0] with { Nome = "Nome revisado" }, p.Etiquetas[1]],
            Provedores = [p.Provedores[0] with { Nome = "Novo nome" }, .. p.Provedores.Skip(1)]
        });
        await migrador.RestaurarAsync(central, default);
        Assert.Null(central.Opcoes.ImportacaoCorreio);
        Assert.Equal(2, central.Opcoes.Pessoas.Length);
        Assert.Equal("Novo nome", Assert.Single(central.Opcoes.Provedores).Nome);
        Assert.Equal("Nome revisado", central.Opcoes.Etiquetas[0].Nome);
        Assert.Single(central.Opcoes.Contas);
        Assert.Equal(0, ensaio.Sessoes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InterrupcaoPermiteRetomadaSemAceitarBackupAdulterado(bool adulterar)
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        for (int n = 1; n < 20; n++) ensaio.Gravar($"dados/{n}.txt", $"exemplo-{n}");
        await using var central = ensaio.Abrir();
        using var cancelar = new CancellationTokenSource();
        var progresso = new Progresso(etapa =>
        {
            if (etapa.StartsWith("Cópia de segurança · 11")) cancelar.Cancel();
        });
        var migrador = ensaio.Migrador;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            migrador.ImportarAsync(central, progresso, cancelar.Token));
        Assert.Null(central.Opcoes.ImportacaoCorreio);
        Assert.Empty(central.Opcoes.Contas);
        string copia = Assert.Single(Directory.GetDirectories(ensaio.Raiz, "Migracao-*"));
        if (adulterar)
        {
            var arquivo = Path.Combine(copia, "Perfil", "assinatura.txt");
            File.WriteAllText(arquivo, new string('x', (int)new FileInfo(arquivo).Length));
            await Assert.ThrowsAsync<InvalidDataException>(() => migrador.ImportarAsync(central, null, default));
            Assert.Null(central.Opcoes.ImportacaoCorreio);
        }
        var relatorio = await migrador.ImportarAsync(central, null, default);
        Assert.Equal(!adulterar, copia == relatorio.Backup);
        Assert.Equal(ensaio.Resumo(ensaio.Perfil), ensaio.Resumo(Path.Combine(relatorio.Backup, "Perfil")));
    }

    [Fact]
    public async Task HistoricoInstantaneoFicaSeparadoDaContaAtivaEPreservaExclusoes()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        const string arquivo = "logs/irc/apelido/equipe/2026-12-20.json";
        ensaio.Gravar(arquivo, """
            {"date":"2026-12-20T10:00:00Z","name":"#equipe","protocol":"irc","account":"apelido","isChat":true}
            {"date":"2026-12-20T10:01:00Z","who":"bia","text":"texto removido","flags":["incoming"],"remoteId":"abc"}
            {"date":"2026-12-20T10:02:00Z","who":"bia","text":"<b>Publicação</b> <script>invalido()</script>","flags":["incoming"],"remoteId":"xyz"}
            {"date":"2026-12-20T10:03:00Z","who":"bia","text":"","flags":["deleted"],"remoteId":"abc"}
            """);
        await using var central = ensaio.Abrir();
        var migrador = ensaio.Migrador;
        var relatorio = await migrador.ImportarAsync(central, null, default);
        var tudo = await migrador.ConversasAnterioresAsync(central, "", default);
        var item = Assert.Single(tudo);
        Assert.Equal("apelido · #equipe", item.Conversa);
        Assert.Contains("Publicação", item.Texto);
        Assert.DoesNotContain("invalido", item.Texto);
        Assert.Single(await migrador.ConversasAnterioresAsync(central, "publicacao", default));
        Assert.Empty(await migrador.ConversasAnterioresAsync(central, "removido", default));
        Assert.Equal(0, ensaio.Sessoes);
        File.AppendAllText(Path.Combine(relatorio.Backup, "Perfil", arquivo), "alterado");
        await Assert.ThrowsAsync<InvalidDataException>(() => migrador.ConversasAnterioresAsync(central, "", default));
    }

    [Fact]
    public async Task BloqueioOuAlteracaoConcorrenteImpedemAplicacaoParcial()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        await using var central = ensaio.Abrir();
        var migrador = ensaio.Migrador;
        using (File.Open(Path.Combine(ensaio.Perfil, "parent.lock"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            await Assert.ThrowsAsync<IOException>(() => migrador.ImportarAsync(central, null, default));
        await Assert.ThrowsAsync<IOException>(() => migrador.ImportarAsync(central, new Progresso(etapa =>
        {
            if (etapa.StartsWith("Cópia de segurança")) ensaio.Gravar("novo", "arquivo criado durante a leitura");
        }), default));
        Assert.Null(central.Opcoes.ImportacaoCorreio);
        Assert.Empty(central.Opcoes.Contas);
    }
}
