using MimeKit;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public class HerancaAssinaturaTestes
{
    [Fact]
    public void SeletorMostraUmCartaoPorPessoaPreservandoOAtualSemAlterarOsArquivos()
    {
        var a = new CartaoInstitucional("Ana  Souza", "primeiro", "a");
        var b = new CartaoInstitucional("ANA SOUZA", "revisado", "b");
        var c = new CartaoInstitucional("Outra pessoa", "terceiro", "c");
        var itens = new[] { a, b, c };
        Assert.Equal(new[] { b, c }, CartoesInstitucionais.ParaEscolha(itens, null));
        Assert.Equal(new[] { a, c }, CartoesInstitucionais.ParaEscolha(itens, a));
        Assert.Equal(3, itens.Length);
    }

    [Fact]
    public void SomenteIdentidadeDeContaGoogleRecebePrefixo()
    {
        var identidade = new CartaoInstitucional("Ana", "assinatura", Pronto: true);
        var servidor = new Servidor("imap.gmail.com", 993, "ana");
        var conta = new Conta("teste", "ana@example.org", servidor, servidor);
        Assert.Equal("Google · Ana · identidade", CartoesInstitucionais.RotuloParaEscolha(identidade, identidade, conta));
        Assert.Equal("Ana · cartão", CartoesInstitucionais.RotuloParaEscolha(new("Ana", "texto", "local"), identidade, conta));
        Assert.Equal("Ana · identidade", CartoesInstitucionais.RotuloParaEscolha(identidade, identidade,
            conta with { Imap = servidor with { Host = "imap.exemplo.org" } }));
    }

    [Theory]
    [InlineData(1400, 700, 0, 492, 246)]
    [InlineData(1400, 700, 840, 492, 246)]
    [InlineData(1400, 700, 270, 270, 135)]
    [InlineData(1600, 400, 1000, 984, 246)]
    [InlineData(200, 300, 900, 164, 246)]
    public void CartaoMedeSeisCentimetrosEMeioMantendoProporcaoMesmoAntesDeCarregarOPainel(
        int origemX, int origemY, double larguraDisponivel, int largura, int altura)
    {
        Assert.Equal(CartaoInstitucional.AlturaCartao, (int)Math.Round(6.5 * 96 / 2.54));
        Assert.Equal((largura, altura), CartaoInstitucional.Medida(origemX, origemY, larguraDisponivel));
    }

    [Fact]
    public async Task DesfazerTrocaReativaSomenteOOriginalReferenciadoEAoFecharLiberaOHistorico()
    {
        using var lab = new LaboratorioComposicao();
        var conta = LaboratorioComposicao.Conta;
        var cartao = await CartoesInstitucionais.GuardarAsync(lab.Cofre, "Analista", "Equipe", LaboratorioComposicao.Pixel, default);
        using var mensagem = new MensagemEmEdicao(conta) { Para = "destino@editor.invalid" };
        var anterior = (await CartoesInstitucionais.AbrirAsync(lab.Cofre, cartao, default))!;
        var atual = (await CartoesInstitucionais.AbrirAsync(lab.Cofre, cartao, default))!;
        mensagem.DefinirAssinatura(cartao, anterior);
        var original = mensagem.Assinatura;
        mensagem.DefinirAssinatura(cartao, atual);
        var substituta = mensagem.Assinatura;
        Assert.Same(atual, Assert.Single(mensagem.Arquivos));
        Assert.Empty(mensagem.Anexos);
        void Conferir(ArquivoDaMensagem esperado)
        {
            using var mime = mensagem.Montar(false);
            Assert.Equal(esperado.Cid, Assert.Single(mime.BodyParts, i => i.ContentType.MimeType == "image/png").ContentId);
            Assert.Empty(mime.Attachments);
        }
        Conferir(atual);
        Assert.Null(mensagem.ImagemDoEditor("desconhecida"));
        Assert.Same(anterior, mensagem.ImagemDoEditor(anterior.Cid!));
        Assert.Same(anterior, mensagem.ImagemDoEditor(anterior.Cid!));
        mensagem.EditarAssinatura(original, false);
        Conferir(anterior);
        mensagem.EditarAssinatura(substituta, false);
        Conferir(atual);
        mensagem.DefinirAssinatura(null);
        using (var semCartao = mensagem.Montar(false))
            Assert.DoesNotContain(semCartao.BodyParts, i => i.ContentType.MimeType == "image/png");
        mensagem.Dispose();
        Assert.Throws<ObjectDisposedException>(() => anterior.AbrirLeitura());
        Assert.Throws<ObjectDisposedException>(() => atual.AbrirLeitura());
    }

    [Fact]
    public async Task FalhaAoInserirCartaoPreservaTextoEBloqueiaEnvioAteConfirmarMesmoAoReabrir()
    {
        using var lab = new LaboratorioComposicao();
        var conta = LaboratorioComposicao.Conta;
        using var mensagem = new MensagemEmEdicao(conta) { Para = "destino@editor.invalid", Corpo = new("Mensagem") };
        var cartao = await CartoesInstitucionais.GuardarAsync(lab.Cofre, "Analista", "Equipe", LaboratorioComposicao.Pixel, default);
        mensagem.DefinirAssinatura(cartao, await CartoesInstitucionais.AbrirAsync(lab.Cofre, cartao, default));
        mensagem.FalhaNaAssinatura(new AvisoComposicao("Limite de 48 imagens."));
        Assert.Null(mensagem.Assinatura);
        Assert.Empty(mensagem.Arquivos);
        Assert.True(mensagem.AssinaturaHerdada);
        Assert.Contains("48 imagens", Assert.Throws<AvisoComposicao>(() => mensagem.Montar(false)).Message);
        using var rascunho = mensagem.Montar(true);
        Assert.DoesNotContain(rascunho.BodyParts, parte => parte.ContentType.MimeType == "image/png");
        using var relido = await RelidoAsync(rascunho);
        using var retomada = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, null, relido, ModoEscrita.Rascunho, default);
        Assert.NotNull(retomada.AvisoAssinatura);
        Assert.Throws<AvisoComposicao>(() => retomada.Montar(false));
        retomada.DefinirAssinatura(null);
        using var envio = retomada.Montar(false);
        Assert.Equal("Mensagem", envio.TextBody);
    }

    [Theory]
    [InlineData("interno", 0)]
    [InlineData("interno", 1)]
    [InlineData("outra", 0)]
    [InlineData("outra", 1)]
    public async Task CartaoPreservaTamanhoEPngOriginalAoSalvarReabrirEEnviar(string idConta, int indiceIdentidade)
    {
        using var lab = new LaboratorioComposicao();
        var conta = LaboratorioComposicao.Conta with { Id = idConta };
        var identidade = conta.Identidades[indiceIdentidade];
        using var mensagem = new MensagemEmEdicao(conta) { Para = "destino@editor.invalid", Corpo = new("Mensagem") };
        var cartao = await CartoesInstitucionais.GuardarAsync(lab.Cofre, "Analista", "Equipe", LaboratorioComposicao.Pixel, default);
        await PadraoDeAssinatura.SalvarAsync(lab.Cofre, conta, identidade, cartao, false, default);
        await mensagem.SelecionarRemetenteAsync(lab.Cofre, identidade, null, default);
        Assert.Contains("height=\"246\"", mensagem.Assinatura!.CorpoHtml(mensagem.Assinatura.Cid));
        using var rascunho = mensagem.Montar(true);
        using var relido = await RelidoAsync(rascunho);
        using var reaberta = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, null, relido, ModoEscrita.Rascunho, default);
        using var envio = reaberta.Montar(false);
        foreach (var mime in new[] { relido, envio })
        {
            var png = Assert.Single(mime.BodyParts.OfType<MimePart>(), p => p.ContentType.MimeType == "image/png");
            Assert.Equal(mensagem.Assinatura!.Cid, png.ContentId);
            using var bytes = new MemoryStream();
            await png.Content!.DecodeToAsync(bytes);
            Assert.Equal(LaboratorioComposicao.Pixel, bytes.ToArray());
            Assert.Contains("width=\"246\"", mime.HtmlBody);
            Assert.Contains("height=\"246\"", mime.HtmlBody);
            Assert.Contains("max-width:100%;height:auto", mime.HtmlBody);
            Assert.Equal(2, mime.HtmlBody!.Split("cid:" + png.ContentId).Length);
        }
    }

    [Fact]
    public void LeituraDeCartaoAntigoRecuperaAlturaSemRedimensionarOutrasImagens()
    {
        var html = "<div>Atenciosamente,<br><img alt='Equipe' height='700' src='cid:cartao'></div>" +
            "<img src='cid:planta' alt='Planta'>";
        var leitura = LeituraFormatada.Preparar(html,
            [new("1", "c.png", "image/png", 500, "cartao"), new("2", "p.png", "image/png", 900, "planta")],
            false, "Atenciosamente,\nEquipe");
        Assert.Contains("imagem/0\" alt=\"Equipe\" style=\"height:246px;width:auto;max-width:100%;object-fit:contain;object-position:left", leitura.Html);
        Assert.DoesNotContain("246px", leitura.Html.Split("imagem/1")[1]);
    }

    static Conta ContaComAssinaturas()
    {
        string png = Convert.ToBase64String(LaboratorioComposicao.Pixel);
        var html = AssinaturasDaIdentidade.PrepararHtml("<table><tr><td><strong>Equipe de Análise</strong></td>" +
            $"<td><img alt='Símbolo da equipe' src='data:image/png;base64,{png}'></td></tr></table>" +
            "<script>conteudoAtivo()</script><img alt='Externa' src='https://site.invalid/imagem.png'>");
        return LaboratorioComposicao.Conta with
        {
            Identidades =
            [
                new("Titular", "editor@editor.invalid", "Equipe <editor@editor.invalid>") { AssinaturaHtml = false },
                new("Alternativa", "alias@editor.invalid", html) { AssinaturaHtml = true }
            ]
        };
    }

    static VinculoIdentidade Vinculo(Conta c, int i, bool incluir) =>
        new(c.Id, c.Identidades[i].Endereco, null, [], true, true, incluir, incluir);

    static MimeMessage Origem()
    {
        var mensagem = new MimeMessage { Body = new TextPart("plain") { Text = "Histórico da conversa." } };
        mensagem.From.Add(MailboxAddress.Parse("autor@teste.invalid"));
        mensagem.To.Add(MailboxAddress.Parse("alias@editor.invalid"));
        return mensagem;
    }

    static async Task<MimeMessage> RelidoAsync(MimeMessage mensagem)
    {
        using var memoria = new MemoryStream();
        await mensagem.WriteToAsync(memoria);
        memoria.Position = 0;
        return await MimeMessage.LoadAsync(memoria);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RespostaHerdaHtmlDaIdentidadeAlvoEReabreSemDuplicarImagemOuCitacao(bool todos)
    {
        using var lab = new LaboratorioComposicao();
        var conta = ContaComAssinaturas();
        using var origem = Origem();
        var chave = new Chave(conta.Id, "Entrada", 1, 1);
        var modo = todos ? ModoEscrita.Todos : ModoEscrita.Resposta;
        using var atual = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, chave, origem, modo, default);
        atual.AplicarVinculo(Vinculo(conta, 1, true));
        atual.Corpo = new("Resposta de teste");
        Assert.Equal("alias@editor.invalid", atual.Identidade.Endereco);
        Assert.True(atual.AssinaturaHerdada);
        using var rascunho = atual.Montar(true);
        using var relido = await RelidoAsync(rascunho);
        using var retomado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, new(conta.Id, "Rascunhos", 2, 3),
            relido, ModoEscrita.Rascunho, default);
        retomado.RetomarVinculo(chave, modo);
        Assert.True(retomado.AssinaturaHerdada);
        using var envio = retomado.Montar(false);
        var png = Assert.Single(envio.BodyParts.OfType<MimePart>(), p => p.ContentType.MimeType == "image/png");
        Assert.NotNull(png.ContentId);
        Assert.Contains("cid:" + png.ContentId, envio.HtmlBody);
        Assert.Contains("<strong>", envio.HtmlBody);
        Assert.DoesNotContain("site.invalid", envio.HtmlBody);
        Assert.DoesNotContain("conteudoAtivo", envio.HtmlBody);
        Assert.DoesNotContain("data:image/", envio.HtmlBody);
        Assert.True(envio.TextBody!.IndexOf("Equipe de Análise", StringComparison.Ordinal) <
            envio.TextBody.IndexOf("Histórico da conversa", StringComparison.Ordinal));
        retomado.EscolherIdentidade(conta.Identidades[0], Vinculo(conta, 0, true));
        using var outro = retomado.Montar(false);
        Assert.DoesNotContain(outro.BodyParts, p => p.ContentType.MimeType == "image/png");
        Assert.Contains("Equipe <editor@editor.invalid>", outro.TextBody);
        Assert.Contains("&lt;editor@editor.invalid&gt;", outro.HtmlBody);
        Assert.DoesNotContain("Equipe de Análise", outro.TextBody);
    }

    [Fact]
    public async Task EditarNoCorpoConservaOOriginalNaIdentidadeEUmaUnicaImagemNoRascunho()
    {
        using var lab = new LaboratorioComposicao();
        var conta = ContaComAssinaturas();
        using var mensagem = new MensagemEmEdicao(conta) { Para = "destino@editor.invalid", Corpo = new("Envio de teste.") };
        var identidade = conta.Identidades[1];
        await mensagem.SelecionarRemetenteAsync(lab.Cofre, identidade, null, default);
        await mensagem.PrepararImagensDaAssinaturaAsync(lab.Cofre, default);
        await mensagem.PrepararImagensDaAssinaturaAsync(lab.Cofre, default);
        var cid = Assert.Single(mensagem.Arquivos).Cid;
        Assert.NotNull(cid);
        var revisada = new CartaoInstitucional("Alternativa", "Equipe revisada", Pronto: true,
            Html: $"<strong>Equipe revisada</strong><img src=\"cid:{cid}\">");
        mensagem.EditarAssinatura(revisada, true);
        using var salvo = mensagem.Montar(true);
        using var relido = await RelidoAsync(salvo);
        using var retomada = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, null, relido, ModoEscrita.Rascunho, default);
        Assert.Equal("Envio de teste.", retomada.Corpo.Texto);
        Assert.Equal(revisada.Texto, retomada.Assinatura?.Texto);
        using var envio = retomada.Montar(false);
        Assert.Equal(2, envio.TextBody!.Split(revisada.Texto).Length);
        Assert.Equal(2, envio.HtmlBody!.Split(revisada.Texto).Length);
        Assert.Equal(cid, Assert.Single(envio.BodyParts.OfType<MimePart>(), p => p.ContentType.MimeType == "image/png").ContentId);
        mensagem.EditarAssinatura(null, false);
        using var removida = mensagem.Montar(false);
        Assert.DoesNotContain(removida.BodyParts, p => p.ContentType.MimeType == "image/png");
        Assert.Contains("Equipe de Análise", CartaoInstitucional.DaIdentidade(identidade)!.Texto);
    }

    [Fact]
    public async Task ReaplicarAssinaturaDoRascunhoConservaOsCidsETrocarAnalistaRemoveSoOsAnteriores()
    {
        using var lab = new LaboratorioComposicao();
        var dados = Convert.ToBase64String(LaboratorioComposicao.Pixel);
        var conta = LaboratorioComposicao.Conta with
        {
            Identidades =
            [
                new("Titular", "editor@editor.invalid", $"<b>Titular</b><img src='data:image/png;base64,{dados}'><img src='data:image/png;base64,{dados}'>")
                    { AssinaturaHtml = true },
                new("Outra", "equipe@editor.invalid", "Outra equipe")
            ]
        };
        using var original = new MensagemEmEdicao(conta) { Para = "destino@editor.invalid" };
        var cidCorpo = ArquivoDaMensagem.NovoCid();
        using var pixel = new MemoryStream(LaboratorioComposicao.Pixel);
        original.Arquivos.Add(await ArquivoDaMensagem.CopiarAsync(lab.Cofre, pixel, "mapa.png", "image/png", cidCorpo, null, default));
        original.Corpo = new("Mapa", $"<p>Mapa</p><img src=\"cid:{cidCorpo}\">");
        using var rascunho = original.Montar(true);
        using var mime = await RelidoAsync(rascunho);
        using var retomada = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, new(conta.Id, "Rascunhos", 2, 3),
            mime, ModoEscrita.Rascunho, default);
        Assert.Equal(3, retomada.Arquivos.Count);
        retomada.DefinirAssinatura(retomada.Assinatura, herdada: true);
        Assert.Null(retomada.AvisoAssinatura);
        using var reaplicada = retomada.Montar(false);
        var ids = reaplicada.BodyParts.Where(p => p.ContentType.MimeType == "image/png").Select(p => p.ContentId).ToArray();
        Assert.Equal(3, ids.Distinct().Count());
        Assert.All(ids, id => Assert.Contains("cid:" + id, reaplicada.HtmlBody));
        await retomada.SelecionarRemetenteAsync(lab.Cofre, conta.Identidades[1], null, default);
        using var alterada = retomada.Montar(false);
        Assert.Equal(cidCorpo, Assert.Single(alterada.BodyParts, p => p.ContentType.MimeType == "image/png").ContentId);
        Assert.Contains("Outra equipe", alterada.HtmlBody);
        Assert.DoesNotContain("Titular", alterada.HtmlBody);
    }

    [Fact]
    public async Task RascunhoComImagemDeAssinaturaAusenteExigeEscolhaAntesDeTransmitir()
    {
        using var lab = new LaboratorioComposicao();
        var conta = ContaComAssinaturas();
        using var autor = new MensagemEmEdicao(conta) { Para = "destino@editor.invalid" };
        autor.EscolherIdentidade(conta.Identidades[1]);
        using var original = autor.Montar(true);
        using var lida = await RelidoAsync(original);
        var relacionadas = Assert.Single(lida.BodyParts.OfType<MimePart>(), p => p.ContentType.MimeType == "image/png");
        relacionadas.ContentId = "outro@editor.invalid";
        using var retomada = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, new(conta.Id, "Rascunhos", 6, 1),
            lida, ModoEscrita.Rascunho, default);
        Assert.NotNull(retomada.AvisoAssinatura);
        Assert.Throws<AvisoComposicao>(() => retomada.Montar(false));
        retomada.DefinirAssinatura(null);
        using var corrigida = retomada.Montar(false);
        Assert.DoesNotContain("cid:", corrigida.HtmlBody);
    }

    [Fact]
    public async Task ARegraDeCadaAliasValeAoTrocarSemAlterarCartaoEscolhido()
    {
        using var lab = new LaboratorioComposicao();
        var conta = ContaComAssinaturas();
        using var origem = Origem();
        using var atual = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, new(conta.Id, "Entrada", 2, 1), origem,
            ModoEscrita.Encaminhar, default);
        atual.AplicarVinculo(Vinculo(conta, 1, false));
        Assert.Null(atual.Assinatura);
        atual.EscolherIdentidade(conta.Identidades[0], Vinculo(conta, 0, true));
        Assert.Equal("Equipe <editor@editor.invalid>", atual.Assinatura!.Texto);
        atual.EscolherIdentidade(conta.Identidades[1], Vinculo(conta, 1, false));
        Assert.Null(atual.Assinatura);
        var manual = new CartaoInstitucional("Exemplo", "Escolha explícita");
        atual.DefinirAssinatura(manual);
        atual.EscolherIdentidade(conta.Identidades[0], Vinculo(conta, 0, true));
        Assert.Equal(manual, atual.Assinatura);
    }

    [Fact]
    public void AssinaturaEmTextoSimplesNaoAnexaPngDoEndereco()
    {
        var conta = ContaComAssinaturas();
        using var atual = new MensagemEmEdicao(conta) { Para = "teste@teste.invalid", Simples = true };
        atual.EscolherIdentidade(conta.Identidades[1]);
        using var envio = atual.Montar(false);
        Assert.Null(envio.HtmlBody);
        Assert.DoesNotContain(envio.BodyParts, p => p.ContentType.MimeType == "image/png");
        Assert.Contains("Símbolo da equipe", envio.TextBody);
    }

    [Fact]
    public async Task RetomaAssinaturaDaIdentidadeAoVoltarParaHtmlSemAnexarImagemEmTexto()
    {
        using var lab = new LaboratorioComposicao();
        var conta = ContaComAssinaturas();
        using var atual = new MensagemEmEdicao(conta) { Para = "destino@teste.invalid", Simples = true };
        atual.EscolherIdentidade(conta.Identidades[1]);
        using var rascunho = atual.Montar(true);
        using var relido = await RelidoAsync(rascunho);
        using var retomado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta,
            new(conta.Id, "Rascunhos", 2, 1), relido, ModoEscrita.Rascunho, default);
        Assert.True(retomado.Simples);
        Assert.False(retomado.TemAnexo);
        using var simples = retomado.Montar(false);
        Assert.Empty(simples.Attachments);
        retomado.Simples = false;
        using var rico = retomado.Montar(false);
        var png = Assert.Single(rico.BodyParts.OfType<MimePart>(), p => p.ContentType.MimeType == "image/png");
        Assert.Contains("cid:" + png.ContentId, rico.HtmlBody);
        Assert.Empty(rico.Attachments);
    }

    [Fact]
    public async Task UmaAssinaturaInvalidaDoTitularNaoImpedeResponderPelaAlternativa()
    {
        using var lab = new LaboratorioComposicao();
        var conta = ContaComAssinaturas();
        conta.Identidades[0] = conta.Identidades[0] with
        {
            Assinatura = "<img src='data:image/png;base64,####'>", AssinaturaHtml = true
        };
        using var origem = Origem();
        using var atual = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, null, origem, ModoEscrita.Resposta, default);
        Assert.Equal(conta.Identidades[1], atual.Identidade);
        Assert.Throws<InvalidDataException>(() => atual.EscolherIdentidade(conta.Identidades[0]));
        Assert.Equal(conta.Identidades[1], atual.Identidade);
        Assert.Single(atual.Assinatura!.Imagens);
    }

    [Fact]
    public async Task AoConverterParaTextoNaoReanexaImagemRemovidaNemApagaOOriginalDaVersaoRica()
    {
        using var lab = new LaboratorioComposicao();
        var conta = ContaComAssinaturas();
        using var estado = new MensagemEmEdicao(conta) { Para = "destino@teste.invalid", Simples = true };
        foreach (var cid in new[] { "imagem", "imagem2", "imagem3" })
        {
            using var dados = new MemoryStream(LaboratorioComposicao.Pixel);
            estado.Arquivos.Add(await ArquivoDaMensagem.CopiarAsync(lab.Cofre, dados,
                cid + ".png", "image/png", cid, null, default));
        }
        estado.Corpo = new("Imagem 2", "<p><img src=\"cid:imagem2\"></p>");
        Assert.Equal("imagem2", Assert.Single(estado.Anexos).Cid);
        using var simples = estado.Montar(false);
        Assert.Equal("imagem2.png", Assert.Single(simples.Attachments.OfType<MimePart>()).FileName);
        Assert.True(estado.RetirarAnexo(estado.Arquivos[1]));
        Assert.False(estado.TemAnexo);
        using var semAnexo = estado.Montar(false);
        Assert.Empty(semAnexo.Attachments);
        estado.Simples = false;
        using var rico = estado.Montar(false);
        Assert.Empty(rico.Attachments);
        Assert.Equal("imagem2", Assert.Single(rico.BodyParts.OfType<MimePart>(), p => p.ContentType.MimeType == "image/png").ContentId);
    }

    [Fact]
    public async Task CartaoDoCatalogoValeApenasParaAIdentidadeEContaConfiguradas()
    {
        using var lab = new LaboratorioComposicao();
        var conta = ContaComAssinaturas();
        var titular = conta.Identidades[0];
        var alias = conta.Identidades[1];
        var cartao = await CartoesInstitucionais.GuardarAsync(lab.Cofre, "Equipe técnica",
            "Equipe técnica\nSetor fictício", LaboratorioComposicao.Pixel, default);
        await PadraoDeAssinatura.SalvarAsync(lab.Cofre, conta, alias, cartao, false, default);
        Assert.False((await PadraoDeAssinatura.ObterAsync(lab.Cofre, conta with { Id = "vizinha" }, alias, default)).Configurado);
        Assert.False((await PadraoDeAssinatura.ObterAsync(lab.Cofre, conta, titular, default)).Configurado);
        using var origem = Origem();
        using var estado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, null, origem, ModoEscrita.Resposta, default);
        await estado.SelecionarRemetenteAsync(lab.Cofre, alias, Vinculo(conta, 1, true), default);
        using var resposta = estado.Montar(false);
        Assert.Contains("Setor fictício", resposta.TextBody);
        Assert.DoesNotContain("Equipe de Análise", resposta.TextBody);
        Assert.Single(resposta.BodyParts.OfType<MimePart>(), p => p.ContentType.MimeType == "image/png");
        await estado.SelecionarRemetenteAsync(lab.Cofre, titular, Vinculo(conta, 0, true), default);
        Assert.Empty(estado.Arquivos);
        Assert.Equal(titular.Assinatura, estado.Assinatura!.Texto);
        await estado.SelecionarRemetenteAsync(lab.Cofre, alias, Vinculo(conta, 1, false), default);
        Assert.Null(estado.Assinatura);
        await PadraoDeAssinatura.SalvarAsync(lab.Cofre, conta, alias, null, true, default);
        await estado.SelecionarRemetenteAsync(lab.Cofre, titular, null, default);
        await estado.SelecionarRemetenteAsync(lab.Cofre, alias, null, default);
        Assert.Contains("Equipe de Análise", estado.Assinatura!.Texto);
    }

    [Fact]
    public async Task PadraoAusentePedeConferenciaInclusiveAoReabrirORascunho()
    {
        using var lab = new LaboratorioComposicao();
        var conta = ContaComAssinaturas();
        var alias = conta.Identidades[1];
        var cartao = await CartoesInstitucionais.GuardarAsync(lab.Cofre, "Equipe técnica", "Equipe fictícia",
            LaboratorioComposicao.Pixel, default);
        await PadraoDeAssinatura.SalvarAsync(lab.Cofre, conta, alias, cartao, false, default);
        lab.Cofre.Apagar(cartao.Imagem!);
        using var estado = new MensagemEmEdicao(conta) { Para = "destino@teste.invalid", Corpo = new("Conteúdo protegido") };
        await estado.SelecionarRemetenteAsync(lab.Cofre, alias, null, default);
        Assert.NotNull(estado.AvisoAssinatura);
        Assert.Throws<AvisoComposicao>(() => estado.Montar(false));
        using var rascunho = estado.Montar(true);
        using var relido = await RelidoAsync(rascunho);
        using var retomado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, new(conta.Id, "Rascunhos", 8, 9),
            relido, ModoEscrita.Rascunho, default);
        Assert.Throws<AvisoComposicao>(() => retomado.Montar(false));
        retomado.DefinirAssinatura(null);
        using var revisado = retomado.Montar(false);
        Assert.Equal("Conteúdo protegido", revisado.TextBody);
    }

    [Theory]
    [InlineData("data:image/svg+xml;base64,QUJD")]
    [InlineData("data:image/png;base64,###")]
    [InlineData("data:image/gif;base64,aW52YWxpZG8=")]
    public void DadosDeImagemInvalidosExigemRevisao(string src)
    {
        Assert.Throws<InvalidDataException>(() => AssinaturasDaIdentidade.PrepararHtml($"<img src='{src}'>"));
    }
}
