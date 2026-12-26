using System.IO.Compression;
using System.Text;
using Pmvni.Correio.Composicao;
using Pmvni.Correio.Testes.Composicao;

namespace Pmvni.Correio.Testes.Migracao;

public sealed class CartoesMigradosTestes
{
    const string Origem = "extensions/cartoes-fluent@local.invalid.xpi";
    const string Dados = """
        {"versao":1,"cartoes":[{"arquivo":"01.png","nome":"Pessoa Fictícia","cargo":"Equipe A"}],
         "rodape":["Setor de teste","equipe@exemplo.invalid"]}
        """;
    // Apenas delimitadores e literais fictícios. Este texto não é um programa executável.
    const string Complemento = """
        function inboxLabelList(
        const knownColors = {"sul":"#124578","norte":"#778899"};
        test(leaf) || ["sul","norte"].includes(ownerName)
        toLowerCase() === "ana@exemplo.invalid" ? knownColors[label.ownerName]
        function inboxMessageLabels(
        function installInstitutionalSignatures(
        const entries = [["Pessoa Fictícia","Equipe A","01.png"]];
        return [name, role,"Setor de teste","equipe@exemplo.invalid"];
        """;

    static MemoryStream Montar(string indice, string texto, string imagem = "assinaturas/01.png", bool extra = false)
    {
        var resultado = new MemoryStream();
        using (var zip = new ZipArchive(resultado, ZipArchiveMode.Create, true))
        {
            using (var recurso = zip.CreateEntry(indice).Open()) recurso.Write(Encoding.UTF8.GetBytes(texto));
            using (var recurso = zip.CreateEntry(imagem).Open()) recurso.Write(LaboratorioComposicao.Pixel);
            if (extra) zip.CreateEntry("invalido.js");
        }
        resultado.Position = 0;
        return resultado;
    }

    static void Preencher(PerfilSintetico ensaio)
    {
        ensaio.Preencher();
        using var xpi = Montar("api.js", Complemento);
        File.WriteAllBytes(ensaio.Gravar(Origem, ""), xpi.ToArray());
        File.AppendAllText(Path.Combine(ensaio.Perfil, "prefs.js"), """
            user_pref("mail.accountmanager.accounts", "account1,account3");
            user_pref("mail.account.account3.server", "server3");
            user_pref("mail.account.account3.identities", "id3");
            user_pref("mail.server.server3.type", "imap");
            user_pref("mail.server.server3.hostname", "imap.exemplo.invalid");
            user_pref("mail.server.server3.userName", "bia@exemplo.invalid");
            user_pref("mail.server.server3.socketType", 3);
            user_pref("mail.server.server3.port", 993);
            user_pref("mail.identity.id3.useremail", "bia@exemplo.invalid");
            user_pref("mail.identity.id3.smtpServer", "smtp1");
            user_pref("mailnews.tags.outra.tag", "Recepção/Nórte");
            user_pref("mailnews.tags.outra.color", "#987654");
            """);
    }

    [Fact]
    public async Task UsaSomenteLiteraisDoComplementoMantemEscopoDaCorERestauraOIndice()
    {
        using var ensaio = new PerfilSintetico();
        Preencher(ensaio);
        var originais = ensaio.Resumo(ensaio.Perfil);
        await using var central = ensaio.Abrir();
        var migrador = ensaio.Migrador;
        var relatorio = await migrador.ImportarAsync(central, null, default);
        Assert.Equal(1, relatorio.Cartoes);
        var cartao = Assert.Single(await CartoesInstitucionais.ListarAsync(central.Cofre, default));
        Assert.Equal("Pessoa Fictícia", cartao.Nome);
        Assert.Equal("Pessoa Fictícia\nEquipe A\nSetor de teste\nequipe@exemplo.invalid", cartao.Descricao);
        using var imagem = await CartoesInstitucionais.AbrirAsync(central.Cofre, cartao, default);
        Assert.NotNull(imagem);
        var opcoes = central.Opcoes;
        var contaA = Assert.Single(opcoes.Contas, c => c.Imap.Usuario == "ana@exemplo.invalid").Id;
        var contaB = Assert.Single(opcoes.Contas, c => c.Imap.Usuario == "bia@exemplo.invalid").Id;
        Assert.Equal(4, opcoes.ReferenciasEtiquetas.Length);
        Assert.All(opcoes.ReferenciasEtiquetas.Where(r => r.ContaId == contaB), r => Assert.Null(r.CorGmail));
        Assert.All(opcoes.Etiquetas.Where(t => t.Chave == "outra"), e =>
        {
            Assert.Equal(TipoEtiqueta.Responsavel, e.Tipo);
            Assert.Equal("#987654", e.Cor);
        });
        PastaRemota[] pastas = [new("Equipe/SUL") { Gmail = true }, new("Outra/SUL") { Gmail = true },
            new("Recepção/Nórte") { Gmail = true }, new("INBOX", FuncaoPasta.Entrada) { Gmail = true },
            new("[Gmail]/Starred") { Gmail = true }, new("Fora")];
        var atual = opcoes.ComMarcadores(contaA, pastas).ComMarcadores(contaB, pastas);
        Assert.Same(atual, atual.ComMarcadores(contaA, pastas));
        Assert.True(atual.UsaMarcadoresGmail(contaA));
        Assert.True(atual.ChaveAnteriorSemMarcador(contaA, "outra"));
        Assert.Equal(2, atual.Etiquetas.Count(e => e.ContaId == contaA && e.ImportadaImap));
        Assert.DoesNotContain(atual.Catalogo(contaA, []), e => e.Chave is "dono" or "outra");
        Assert.Contains(atual.Catalogo(contaA, []), e => e.Chave == "Recepção/Nórte");
        var marcadores = atual.Etiquetas.Where(e => e.MarcadorGmail).ToArray();
        Assert.Equal(6, marcadores.Length);
        Assert.All(marcadores, e => Assert.Equal(TipoEtiqueta.Responsavel, e.Tipo));
        Assert.Equal("#124578", Assert.Single(marcadores, e => e.ContaId == contaA && e.Chave == "Equipe/SUL").Cor);
        Assert.NotEqual("#124578", Assert.Single(marcadores, e => e.ContaId == contaB && e.Chave == "Equipe/SUL").Cor);
        Assert.Equal("#987654", Assert.Single(marcadores, e => e.ContaId == contaA && e.Chave == "Recepção/Nórte").Cor);
        var removida = atual.ComMarcadores(contaA, pastas[1..]);
        Assert.DoesNotContain(removida.Etiquetas, e => e.ContaId == contaA && e.Chave == "Equipe/SUL");
        Assert.Contains(removida.Etiquetas, e => e.ContaId == contaB && e.Chave == "Equipe/SUL");
        Assert.Equal(relatorio.Backup, (await migrador.ImportarAsync(central, null, default)).Backup);
        Assert.Single(await CartoesInstitucionais.ListarAsync(central.Cofre, default));
        await migrador.RestaurarAsync(central, default);
        Assert.Empty(central.Opcoes.ReferenciasEtiquetas);
        Assert.Empty(await CartoesInstitucionais.ListarAsync(central.Cofre, default));
        Assert.Equal(originais, ensaio.Resumo(ensaio.Perfil));
    }

    [Fact]
    public async Task GmailSoExibeChaveAnteriorSeConfirmadaPeloServidorESemDesfigurarPerfil()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        await using var inicial = ensaio.Abrir();
        await ensaio.Migrador.ImportarAsync(inicial, null, default);
        var original = inicial.Opcoes;
        var id = Assert.Single(original.Contas).Id;
        var entrada = new PastaRemota("INBOX", FuncaoPasta.Entrada) { Gmail = true };
        var semMarcadores = original.ComMarcadores(id, [entrada]);
        Assert.True(semMarcadores.UsaMarcadoresGmail(id));
        Assert.Empty(semMarcadores.Catalogo(id, []));
        Assert.Equal(original.Etiquetas, semMarcadores.Etiquetas);
        Assert.Same(semMarcadores, semMarcadores.ComMarcadores(id, [entrada]));
        var marcadores = new[] { entrada, new PastaRemota("dono") { Gmail = true } };
        await inicial.AlterarAsync(p => p.ComMarcadores(id, marcadores));
        Assert.Throws<CorreioEmUsoException>(() => ensaio.Abrir());
        await inicial.DisposeAsync();
        await using var reaberta = ensaio.Abrir();
        await reaberta.IniciarAsync(default);
        var atual = reaberta.Opcoes;
        Assert.Same(atual, atual.ComMarcadores(id, marcadores));
        var dono = Assert.Single(atual.Catalogo(id, []));
        Assert.Equal("dono", dono.Chave);
        Assert.True(dono.ImportadaImap);
        Assert.True(dono.MarcadorGmail);
        Assert.Equal("#123456", dono.Cor);
        Assert.False(atual.ChaveAnteriorSemMarcador(id, "dono"));
        Assert.True(atual.ChaveAnteriorSemMarcador(id, "outra"));
        Assert.Equal(original.Etiquetas.Length, atual.Etiquetas.Length);
        var comum = atual.ComMarcadores(id, [entrada with { Gmail = false }]);
        Assert.False(comum.UsaMarcadoresGmail(id));
        Assert.False(comum.ChaveAnteriorSemMarcador(id, "outra"));
        Assert.Equal(original.Etiquetas, comum.Etiquetas);
        Assert.Equal(2, comum.Catalogo(id, []).Count());
    }

    [Fact]
    public async Task NaoExecutaRegraComChaveImapForaDoCatalogoGmailMesmoAntesDeListarPastas()
    {
        using var pasta = new Temporarios();
        var remoto = new ServidorEmMemoria();
        var chave = new Chave(remoto.Conta.Id, "INBOX", 4, 2);
        var mensagem = new Resumo(chave, "Parecer", "teste@exemplo.invalid", DateTimeOffset.UtcNow) { GmailMessageId = 77 };
        remoto.Itens.Add(chave, (mensagem, "Teste"));
        remoto.Vigia = (avisar, ct) =>
        {
            avisar(new(0, 4, 2));
            avisar(new(1, 4, 3));
            return Task.Delay(Timeout.Infinite, ct);
        };
        var chegada = new TaskCompletionSource<Chegada>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var central = new CentralCorreio(new(pasta.Pasta), (_, _) => remoto);
        await central.AlterarAsync(p => p with
        {
            Contas = [remoto.Conta],
            Etiquetas = [new Etiqueta(chave.ContaId, "$label1", "Revisar", "#ABCDEF", TipoEtiqueta.Categoria)
                { ImportadaImap = true }],
            Regras = [new(chave.ContaId, "Regra com chave antiga", "", "", "Parecer", "Sent", "$label1", true)]
        });
        central.Chegou += msg => chegada.TrySetResult(msg);
        await central.IniciarAsync(default);
        var recebida = (await chegada.Task.WaitAsync(TimeSpan.FromSeconds(10))).Mensagem;
        Assert.False(recebida.Lida);
        Assert.Empty(recebida.Etiquetas);
        Assert.Equal(0, remoto.Movimentos);
        Assert.Equal(0, remoto.Alteracoes);
    }

    sealed class CancelarConclusao(CancellationTokenSource parar) : IProgress<string>
    {
        public void Report(string value) { if (value.StartsWith("Concluindo", StringComparison.Ordinal)) parar.Cancel(); }
    }

    [Fact]
    public async Task InterrupcaoNaoExibeCartaoParcialERestaurarPreservaCartaoRevisadoOuAnterior()
    {
        using var ensaio = new PerfilSintetico();
        Preencher(ensaio);
        await using var central = ensaio.Abrir();
        var migrador = ensaio.Migrador;
        using var parar = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            migrador.ImportarAsync(central, new CancelarConclusao(parar), parar.Token));
        Assert.Empty(await CartoesInstitucionais.ListarAsync(central.Cofre, default));
        Assert.Null(central.Opcoes.ImportacaoCorreio);
        Assert.Equal(1, (await migrador.ImportarAsync(central, null, default)).Cartoes);
        Assert.Single(Directory.EnumerateDirectories(ensaio.Raiz, "Migracao-*"));
        await CartoesInstitucionais.GuardarAsync(central.Cofre, "Revisada", "Novo texto", LaboratorioComposicao.Pixel, default);
        for (int i = 0; i < 2; i++)
        {
            await migrador.RestaurarAsync(central, default);
            Assert.Equal("Revisada", Assert.Single(await CartoesInstitucionais.ListarAsync(central.Cofre, default)).Nome);
            if (i == 0) await migrador.ImportarAsync(central, null, default);
        }
        Assert.Equal(0, ensaio.Sessoes);
    }

    [Fact]
    public async Task PacoteDeDadosTemSomenteJsonEPngSemCaminhosExternosOuDuplicatas()
    {
        using var ensaio = new PerfilSintetico();
        await using var central = ensaio.Abrir();
        foreach (var pacote in new[] { Montar("assinaturas.json", Dados, extra: true),
            Montar("assinaturas.json", Dados, "../01.png"), Montar("assinaturas.json", Dados.Replace("01.png", "../01.png")),
            Montar("assinaturas.json", Dados.Replace("\"versao\":1", "\"versao\":3")), Montar("api.js", Complemento) })
        {
            using (pacote) await Assert.ThrowsAsync<InvalidDataException>(() =>
                CartoesInstitucionais.ImportarPacoteAsync(central.Cofre, pacote, default));
        }
        Assert.Empty(await CartoesInstitucionais.ListarAsync(central.Cofre, default));
        using var correto = Montar("assinaturas.json", Dados);
        Assert.Equal(1, await CartoesInstitucionais.ImportarPacoteAsync(central.Cofre, correto, default));
        correto.Position = 0;
        Assert.Equal(0, await CartoesInstitucionais.ImportarPacoteAsync(central.Cofre, correto, default));
        var cartao = Assert.Single(await CartoesInstitucionais.ListarAsync(central.Cofre, default));
        Assert.Equal("Pessoa Fictícia\nEquipe A\nSetor de teste\nequipe@exemplo.invalid", cartao.Descricao);
    }
}
