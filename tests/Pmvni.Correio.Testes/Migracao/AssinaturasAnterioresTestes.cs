using System.Text;
using System.Text.Json;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Migracao;

public sealed class AssinaturasAnterioresTestes
{
    const string Pixel = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";
    static void Opcoes(PerfilSintetico ensaio, params (string Nome, object Valor)[] valores) =>
        File.AppendAllLines(Path.Combine(ensaio.Perfil, "prefs.js"), valores.Select(v =>
            $"user_pref({JsonSerializer.Serialize(v.Nome)}, {JsonSerializer.Serialize(v.Valor)});"));

    [Fact]
    public async Task PreservaTextoLiteralHtmlComImagensDoPerfilEAcentuacaoSemRede()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        const string assinatura = "  Atenciosamente,\r\nEquipe <contato@teste.invalid>\r\n";
        Opcoes(ensaio, ("mail.identity.id1.htmlSigText", assinatura), ("mail.identity.id1.htmlSigFormat", false),
            ("mail.identity.id2.sig_file-rel", "[ProfD]dados/rodape.html"));
        ensaio.Gravar("dados/rodape.html", $"<b>Área técnica</b><img src='minha%20marca.png' onload='executar()'>" +
            $"<img src='data:image/png;base64,{Pixel}'><script>proibido()</script>");
        File.WriteAllBytes(Path.Combine(ensaio.Perfil, "dados", "minha marca.png"), Convert.FromBase64String(Pixel));
        await using var central = ensaio.Abrir();
        var relatorio = await ensaio.Migrador.ImportarAsync(central, null, default);
        Assert.Empty(relatorio.AssinaturasPendentes);
        Assert.Equal(2, Assert.Single(relatorio.Contas).Assinaturas);
        var identidades = Assert.Single(central.Opcoes.Contas).Identidades;
        Assert.False(identidades[0].AssinaturaHtml);
        Assert.Equal(assinatura, identidades[0].Assinatura);
        Assert.True(identidades[1].AssinaturaHtml);
        var html = identidades[1].Assinatura;
        Assert.DoesNotContain("executar", html);
        Assert.DoesNotContain("proibido", html);
        Assert.DoesNotContain("minha%20marca", html);
        var mime = AssinaturasDaIdentidade.ParaMensagem(html);
        Assert.Equal(2, mime.Imagens.Length);
        Assert.Contains("cid:", mime.Html);
        Assert.All(mime.Imagens, imagem => Assert.Equal(Convert.FromBase64String(Pixel), imagem.Dados));
        Assert.Equal(0, ensaio.Sessoes);
    }

    [Fact]
    public async Task RecuperacaoDeArquivoExternoExigeEscolhaERejeitaSubstituicaoIndevida()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        string externo = Path.Combine(ensaio.Raiz, "assinatura-externa.txt");
        File.WriteAllText(externo, "Não deve ser lida automaticamente.");
        Opcoes(ensaio, ("mail.identity.id2.sig_file-rel", "[ProfD]../assinatura-externa.txt"),
            ("mail.identity.id2.sig_file", externo), ("mail.identity.id2.htmlSigText", "Assinatura anterior"));
        var migrador = ensaio.Migrador;
        await using var central = ensaio.Abrir();
        await using var bloqueado = File.Open(externo, FileMode.Open, FileAccess.Read, FileShare.None);
        var relatorio = await migrador.ImportarAsync(central, null, default);
        var pendente = Assert.Single(relatorio.AssinaturasPendentes);
        Assert.Equal("alias@exemplo.invalid", pendente.Endereco);
        Assert.Equal("assinatura-externa.txt", pendente.NomeArquivo);
        Assert.DoesNotContain(externo, JsonSerializer.Serialize(relatorio));
        var antes = Assert.Single(central.Opcoes.Contas);
        Assert.Equal("Assinatura anterior", antes.Identidades[1].Assinatura);
        using var remoto = new MemoryStream(Encoding.UTF8.GetBytes("<p>texto</p><img src='https://site.invalid/fora.png'>"));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            migrador.RecuperarAssinaturaAsync(central, pendente, "remota.html", remoto, default));
        using var selecionado = new MemoryStream(Encoding.UTF8.GetBytes("Selecionada pelo usuário"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => migrador.RecuperarAssinaturaAsync(central,
            pendente with { Endereco = antes.Endereco }, "teste.txt", selecionado, default));
        await migrador.RecuperarAssinaturaAsync(central, pendente, "teste.txt", selecionado, default);
        var depois = Assert.Single(central.Opcoes.Contas);
        Assert.Equal(antes.Identidades[0], depois.Identidades[0]);
        Assert.Equal("Selecionada pelo usuário", depois.Identidades[1].Assinatura);
        Assert.False(depois.Identidades[1].AssinaturaHtml);
        Assert.Empty((await migrador.UltimoAsync(central, default))!.AssinaturasPendentes);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            migrador.RecuperarAssinaturaAsync(central, pendente, "teste.txt", selecionado, default));
        await migrador.RestaurarAsync(central, default);
        Assert.Equal(depois.Identidades[1], Assert.Single(central.Opcoes.Contas).Identidades[1]);
        Assert.Equal(0, ensaio.Sessoes);
    }

    [Fact]
    public async Task ReconheceAssinaturaDoPerfilComEspacosEGuardaConfirmacaoDeArquivoIgualAoTextoAlternativo()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        ensaio.Gravar("assinaturas/área técnica.txt", "Área técnica");
        Opcoes(ensaio, ("mail.identity.id1.attach_signature", true),
            ("mail.identity.id1.sig_file-rel", "[ProfD]assinaturas/%C3%A1rea%20t%C3%A9cnica.txt"),
            ("mail.identity.id2.sig_file-rel", "[ProfD]%2E%2E/externa.txt"),
            ("mail.identity.id2.htmlSigText", "Assinatura em texto"));
        var migrador = ensaio.Migrador;
        await using (var central = ensaio.Abrir())
        {
            var relatorio = await migrador.ImportarAsync(central, null, default);
            var item = Assert.Single(relatorio.AssinaturasPendentes);
            var conta = Assert.Single(central.Opcoes.Contas);
            Assert.Equal("Área técnica", conta.Identidades[0].Assinatura);
            Assert.Equal("alias@exemplo.invalid", item.Endereco);
            using var arquivo = new MemoryStream(Encoding.UTF8.GetBytes("Assinatura em texto"));
            await migrador.RecuperarAssinaturaAsync(central, item, "externa.txt", arquivo, default);
            Assert.Empty((await migrador.UltimoAsync(central, default))!.AssinaturasPendentes);
        }
        await using var reaberta = ensaio.Abrir();
        await reaberta.IniciarAsync(default);
        Assert.Empty((await migrador.UltimoAsync(reaberta, default))!.AssinaturasPendentes);
        Assert.Equal("Assinatura em texto", Assert.Single(reaberta.Opcoes.Contas).Identidades[1].Assinatura);
        Assert.Equal(0, ensaio.Sessoes);
    }

    [Fact]
    public async Task EtiquetasHerdamChaveCoresOrdemEHierarquiaSemMesclarContas()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        Opcoes(ensaio,
            ("mail.accountmanager.accounts", "account1,account2,account3"),
            ("mail.account.account3.server", "server3"), ("mail.account.account3.identities", "id3"),
            ("mail.server.server3.type", "imap"), ("mail.server.server3.hostname", "imap.exemplo.invalid"),
            ("mail.server.server3.userName", "bia@exemplo.invalid"), ("mail.server.server3.socketType", 3),
            ("mail.identity.id3.useremail", "bia@exemplo.invalid"),
            ("mailnews.tags.etiqueta.legada.tag", "Setor/Processo Área A"),
            ("mailnews.tags.etiqueta.legada.color", "#ABCDEF"), ("mailnews.tags.etiqueta.legada.ordinal", "00-antes"),
            ("mailnews.tags.a.tag", "Setor/Área A"), ("mailnews.tags.a.color", "#123abc"),
            ("mailnews.tags.a.ordinal", "zz-ultima"), ("mailnews.tags.r.tag", "Setor/Comum"));
        await using var central = ensaio.Abrir();
        var migracao = await ensaio.Migrador.ImportarAsync(central, null, default);
        Assert.Equal(2, migracao.Contas.Length);
        Assert.All(migracao.Contas, conta => Assert.Equal(5, conta.Etiquetas));
        foreach (var conta in central.Opcoes.Contas)
        {
            var etiquetas = central.Opcoes.Etiquetas.Where(e => e.ContaId == conta.Id).OrderBy(e => e.Ordem).ToArray();
            Assert.Equal(["dono", "etiqueta.legada", "outra", "r", "a"], etiquetas.Select(e => e.Chave));
            Assert.Equal("00-antes", etiquetas[1].OrdemOriginal);
            Assert.Equal("#ABCDEF", etiquetas[1].Cor);
            Assert.Equal("Setor/Processo Área A", etiquetas[1].Nome);
            Assert.Equal(TipoEtiqueta.Responsavel, etiquetas[1].Tipo);
            Assert.Equal(TipoEtiqueta.Categoria, etiquetas[3].Tipo);
            Assert.Equal(TipoEtiqueta.Responsavel, etiquetas[4].Tipo);
            var exata = Etiqueta.Desconhecida(conta.Id, "Setor/Área A", central.Opcoes.Etiquetas);
            Assert.Equal("Setor/Área A", exata.Chave);
            Assert.Equal("#123abc", exata.Cor);
            var outraPasta = Etiqueta.Desconhecida(conta.Id, "Outro/Area A", central.Opcoes.Etiquetas);
            Assert.Equal(TipoEtiqueta.Responsavel, outraPasta.Tipo);
            Assert.Equal("Outro/Area A", outraPasta.Chave);
            Assert.NotEqual(exata.Cor, outraPasta.Cor);
        }
        var independente = Etiqueta.Desconhecida("outra-conta", "Setor/Área A", central.Opcoes.Etiquetas);
        Assert.Equal(TipoEtiqueta.Categoria, independente.Tipo);
        Assert.NotEqual("#123abc", independente.Cor);
        Assert.Equal(10, central.Opcoes.Etiquetas.Length);
    }

    [Fact]
    public async Task SigFileAbsolutoInternoEImagemSemHtmlAcompanhamIdentidadeCorreta()
    {
        using var ensaio = new PerfilSintetico();
        ensaio.Preencher();
        var local = Path.Combine(ensaio.Perfil, "imagem.png");
        File.WriteAllBytes(local, Convert.FromBase64String(Pixel));
        Opcoes(ensaio, ("mail.identity.id1.attach_signature", true), ("mail.identity.id1.sig_file", local),
            ("mail.identity.id2.sig_file-rel", "[ProfD]legada.txt"));
        File.WriteAllBytes(Path.Combine(ensaio.Perfil, "legada.txt"), Encoding.Latin1.GetBytes("Assinatura de revisão"));
        await using var central = ensaio.Abrir();
        var relatorio = await ensaio.Migrador.ImportarAsync(central, null, default);
        Assert.Empty(relatorio.AssinaturasPendentes);
        var contas = Assert.Single(central.Opcoes.Contas);
        Assert.Contains("data:image/png;base64," + Pixel, contas.Identidades[0].Assinatura);
        Assert.True(contas.Identidades[0].AssinaturaHtml);
        Assert.Equal("Assinatura de revisão", contas.Identidades[1].Assinatura);
        Assert.False(contas.Identidades[1].AssinaturaHtml);
    }
}
