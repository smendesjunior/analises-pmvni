using MimeKit;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public class MensagemEmEdicaoTestes
{
    static readonly Chave Fonte = new("interno", "Entrada", 5, 7);
    static readonly Chave Rascunho = new("interno", "Rascunhos", 21, 2);

    static MimeMessage Exemplo()
    {
        var mensagem = new MimeMessage
        {
            Subject = "Processo 172/2026",
            MessageId = "origem@exemplo.invalid",
            InReplyTo = "pai@exemplo.invalid",
            Body = new TextPart("plain") { Text = "O documento está anexo." }
        };
        mensagem.To.Add(MailboxAddress.Parse("alias@editor.invalid"));
        mensagem.From.Add(MailboxAddress.Parse("autor@autor.invalid"));
        mensagem.ReplyTo.Add(MailboxAddress.Parse("retorno@autor.invalid"));
        return mensagem;
    }

    static async Task<MimeMessage> ReabrirAsync(MimeMessage mensagem)
    {
        using var memoria = new MemoryStream();
        await mensagem.WriteToAsync(memoria);
        memoria.Position = 0;
        return await MimeMessage.LoadAsync(memoria);
    }

    [Theory]
    [InlineData("alias@café.invalid", "alias@xn--caf-dma.invalid")]
    [InlineData("alias@xn--caf-dma.invalid", "alias@café.invalid")]
    public async Task ResponderEReabrirPreservaAliasInternacionalSemCopiaParaSi(string configurado, string recebido)
    {
        using var lab = new LaboratorioComposicao();
        var conta = LaboratorioComposicao.Conta with { Identidades = [new("Equipe", configurado)] };
        using var entrada = Exemplo();
        entrada.To.Clear();
        entrada.To.Add(MailboxAddress.Parse(recebido));
        entrada.Cc.AddRange(InternetAddressList.Parse("colega@editor.invalid, " + configurado));
        using var resposta = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, Fonte, entrada, ModoEscrita.Todos, default);
        using var envio = resposta.Montar(false);
        Assert.Equal(configurado, Assert.Single(envio.From.Mailboxes).Address);
        Assert.Equal("colega@editor.invalid", Assert.Single(envio.Cc.Mailboxes).Address);
        Assert.Equal("retorno@autor.invalid", Assert.Single(envio.To.Mailboxes).Address);

        envio.From.Clear();
        envio.From.Add(MailboxAddress.Parse(recebido));
        using var reaberta = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, Rascunho, envio, ModoEscrita.Rascunho, default);
        Assert.False(reaberta.RevisarIdentidade);
        Assert.Equal(configurado, reaberta.Identidade.Endereco);
        var complemento = Enderecamento.Resposta(conta, envio, false);
        Assert.Equal("retorno@autor.invalid", Assert.Single(complemento.Para).Address);
    }

    [Fact]
    public async Task EncaminharConviteComContentIdPreservaMetodoEAnexo()
    {
        using var lab = new LaboratorioComposicao();
        using var entrada = Exemplo();
        var convite = new TextPart("calendar")
        {
            ContentId = "convite@teste.invalid", Text = "BEGIN:VCALENDAR\r\nEND:VCALENDAR\r\n"
        };
        convite.ContentType.Parameters["method"] = "REQUEST";
        entrada.Body = new Multipart("mixed") { entrada.Body!, convite };
        using var estado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, LaboratorioComposicao.Conta, Fonte, entrada,
            ModoEscrita.Encaminhar, default);
        Assert.True(estado.TemAnexo);
        estado.Para = "alvo@teste.invalid";
        using var mime = estado.Montar(false);
        using var relido = await ReabrirAsync(mime);
        var anexo = Assert.Single(relido.Attachments);
        Assert.Equal("text/calendar", anexo.ContentType.MimeType);
        Assert.Equal("REQUEST", anexo.ContentType.Parameters["method"]);
    }

    [Fact]
    public void ReabrirMantemRecibosDoRascunhoSemIgnorarChaveDaIdentidade()
    {
        using var estado = new MensagemEmEdicao(LaboratorioComposicao.Conta)
        { Para = "alvo@teste.invalid", SolicitarLeitura = true };
        estado.AplicarSeguranca(new(estado.Conta.Id, estado.Identidade.Endereco, true, false,
            "", "", "chave-de-teste", false, false), aplicarPadroes: false);
        Assert.True(estado.SolicitarLeitura);
        Assert.True(estado.ExigeOpenPgp);
        Assert.Throws<AvisoComposicao>(() => estado.Conferir());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RascunhoCompletoSobreviveAReaberturaEAssinaturaContinuaAntesDoHistorico(bool simples)
    {
        using var lab = new LaboratorioComposicao();
        using var entrada = Exemplo();
        using var estado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, LaboratorioComposicao.Conta, Fonte, entrada,
            ModoEscrita.Resposta, default);
        Assert.Equal("alias@editor.invalid", estado.Identidade.Endereco);
        Assert.Equal("retorno@autor.invalid", estado.Para);
        Assert.Equal("origem@exemplo.invalid", estado.EmRespostaA);
        Assert.Equal(["pai@exemplo.invalid", "origem@exemplo.invalid"], estado.Referencias);
        estado.Corpo = new("Olá,\n\nConferi.\n", "<div><b>Olá,</b><br><br>Conferi.<br></div>");
        estado.Simples = simples;
        estado.Cc = "copia@editor.invalid";
        estado.Cco = "oculto@editor.invalid";
        estado.SolicitarLeitura = estado.SolicitarEntrega = true;
        estado.Importante = true;
        var cartao = await CartoesInstitucionais.GuardarAsync(lab.Cofre, "Exemplo", "Exemplo\nAnálise", LaboratorioComposicao.Pixel, default);
        estado.DefinirAssinatura(cartao, await CartoesInstitucionais.AbrirAsync(lab.Cofre, cartao, default));
        using var pdf = new MemoryStream("%PDF-teste"u8.ToArray());
        estado.Arquivos.Add(await ArquivoDaMensagem.CopiarAsync(lab.Cofre, pdf, "documento.pdf", "application/pdf", null, null, default));
        using var mime = estado.Montar(true);
        using var relido = await ReabrirAsync(mime);
        using var retomado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, LaboratorioComposicao.Conta, Rascunho, relido, ModoEscrita.Rascunho, default);
        Assert.Equal(estado.Id, retomado.Id);
        Assert.Equal(estado.Rascunho ?? Rascunho, retomado.Rascunho);
        Assert.Equal(estado.Simples, retomado.Simples);
        Assert.Equal(estado.Corpo.Texto, retomado.Corpo.Texto);
        Assert.Contains("Atenciosamente", retomado.Assinatura?.Texto);
        Assert.Contains("O documento está anexo", retomado.Citacao?.Texto);
        Assert.Equal(estado.Cc, retomado.Cc);
        Assert.Equal(estado.Cco, retomado.Cco);
        Assert.True(retomado.Importante && retomado.SolicitarLeitura && retomado.SolicitarEntrega);
        Assert.Contains(retomado.Arquivos, i => i.Nome == "documento.pdf" && i.Tamanho == pdf.Length);
        using var paraSmtp = retomado.Montar(false);
        Assert.DoesNotContain(paraSmtp.Headers, h => h.Field.StartsWith("X-PMVNI", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(estado.Id, paraSmtp.MessageId);
        var texto = paraSmtp.TextBody!;
        Assert.True(texto.IndexOf("Atenciosamente", StringComparison.Ordinal) < texto.IndexOf("escreveu", StringComparison.Ordinal));
        if (simples)
        {
            Assert.Null(paraSmtp.HtmlBody);
            Assert.Single(retomado.Arquivos);
        }
        else
        {
            Assert.Contains("<b>", paraSmtp.HtmlBody);
            Assert.Contains("cid:" + estado.Assinatura!.Cid, paraSmtp.HtmlBody);
            Assert.Equal(2, retomado.Arquivos.Count);
        }
    }

    [Fact]
    public async Task RascunhoParcialPermiteRetomarEnderecoIncompletoSemTransmitirMetadados()
    {
        using var lab = new LaboratorioComposicao();
        using var estado = new MensagemEmEdicao(LaboratorioComposicao.Conta) { Para = "incomple@", Cco = "privado@", Corpo = new("Teste") };
        using var mime = estado.Montar(true);
        using var relido = await ReabrirAsync(mime);
        using var retomado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, LaboratorioComposicao.Conta, Rascunho, relido, ModoEscrita.Rascunho, default);
        Assert.Equal(estado.Para, retomado.Para);
        Assert.Equal(estado.Cco, retomado.Cco);
        Assert.Throws<AvisoComposicao>(() => retomado.Montar(false));
        retomado.Para = "um@teste.invalid";
        retomado.Cco = "";
        using var smtp = retomado.Montar(false);
        Assert.DoesNotContain(smtp.Headers, h => h.Field.StartsWith("X-PMVNI", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RascunhoEditadoExternamenteReabreInteiro()
    {
        using var lab = new LaboratorioComposicao();
        using var estado = new MensagemEmEdicao(LaboratorioComposicao.Conta) { Simples = true, Corpo = new("Antigo") };
        using var mime = estado.Montar(true);
        mime.Body = new TextPart("plain") { Text = "Revisão externa, sem divisões." };
        using var retomado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, LaboratorioComposicao.Conta, Rascunho, mime, ModoEscrita.Rascunho, default);
        Assert.Equal("Revisão externa, sem divisões.", retomado.Corpo.Texto);
    }

    [Fact]
    public async Task EncaminhamentoPreservaCidEAnexosMasNaoCcoNemScript()
    {
        using var lab = new LaboratorioComposicao();
        using var origem = Exemplo();
        origem.Bcc.Add(MailboxAddress.Parse("oculto@exemplo.invalid"));
        var body = new BodyBuilder
        {
            HtmlBody = "<p><b>Primeiro</b><img src='cid:teste@editor.invalid'><script>alert(1)</script><img src='https://rastreador.invalid'></p>",
            TextBody = "Primeiro"
        };
        body.LinkedResources.Add("imagem.png", LaboratorioComposicao.Pixel).ContentId = "teste@editor.invalid";
        body.Attachments.Add("anexo.txt", "rev A"u8.ToArray());
        origem.Body = body.ToMessageBody();
        using var estado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, LaboratorioComposicao.Conta, Fonte, origem,
            ModoEscrita.Encaminhar, default);
        Assert.Empty(estado.Para);
        Assert.Empty(estado.Cco);
        Assert.Empty(estado.Referencias);
        estado.Para = "novo@teste.invalid";
        using var saida = estado.Montar(false);
        Assert.Contains("cid:teste@editor.invalid", saida.HtmlBody);
        Assert.Contains("<b>Primeiro</b>", saida.HtmlBody);
        Assert.DoesNotContain("script", saida.HtmlBody);
        Assert.DoesNotContain("rastreador", saida.HtmlBody);
        Assert.DoesNotContain("oculto", saida.TextBody);
        Assert.Single(saida.Attachments);
        Assert.Contains(saida.BodyParts, p => p.ContentId == "teste@editor.invalid");
    }

    [Fact]
    public async Task NaoCruzaContasAoResponder()
    {
        using var lab = new LaboratorioComposicao();
        using var origem = Exemplo();
        await Assert.ThrowsAsync<AvisoComposicao>(() => MensagemEmEdicao.CarregarAsync(lab.Cofre, LaboratorioComposicao.Conta,
            Fonte with { ContaId = "outra" }, origem, ModoEscrita.Resposta, default));
    }
}
