using MimeKit;
using Pmvni.Correio.Composicao;
using Pmvni.Correio.Testes.Composicao;

namespace Pmvni.Correio.Testes;

public sealed class CorpoMensagemTestes
{
    [Theory]
    [InlineData("original.eml")]
    [InlineData(null)]
    public async Task AnexosEmlIncluemMensagemCompletaEArquivoBinario(string? nome)
    {
        var encaminhada = new MessagePart
        {
            Message = Alternativas("Texto encaminhado"),
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment)
        };
        if (nome != null) encaminhada.ContentDisposition.FileName = nome;
        byte[] bytes = [0, 255, 42, 99];
        var corpo = new BodyBuilder { TextBody = "Segue o material" };
        corpo.Attachments.Add("anexo.pdf", bytes);
        corpo.Attachments.Add(encaminhada);
        using var entrada = new MimeMessage { Body = corpo.ToMessageBody() };
        using var origem = new MemoryStream(Bytes(entrada));
        using var lida = await MimeMessage.LoadAsync(origem, MimeContentStorage.Source);
        var anexos = ArquivoRecebido.DaMensagem(lida).ToArray();
        Assert.Equal(["anexo.pdf", nome ?? "mensagem.eml"], anexos.Select(a => a.Nome));
        using var pdf = new MemoryStream();
        await anexos[0].Baixar(pdf, default);
        Assert.Equal(bytes, pdf.ToArray());
        using var eml = new MemoryStream();
        await anexos[1].Baixar(eml, default);
        eml.Position = 0;
        using var reaberta = await MimeMessage.LoadAsync(eml);
        Assert.Equal("alternativas@teste.invalid", reaberta.MessageId);
        Assert.Equal("Texto encaminhado", reaberta.TextBody?.TrimEnd());
    }

    const string Html = "<p>Parecer <strong>123</strong></p><script>ignorar()</script>";
    static MimeMessage Alternativas(string simples)
    {
        var m = new MimeMessage
        {
            Subject = "Assunto fictício",
            MessageId = "alternativas@teste.invalid",
            Body = new MultipartAlternative
            {
                new TextPart("plain") { Text = simples },
                new TextPart("html") { Text = Html }
            }
        };
        m.From.Add(MailboxAddress.Parse("autor@teste.invalid"));
        m.To.Add(MailboxAddress.Parse("editor@editor.invalid"));
        return m;
    }

    static byte[] Bytes(MimeMessage m)
    {
        using var fluxo = new MemoryStream();
        m.WriteTo(fluxo);
        return fluxo.ToArray();
    }

    [Theory]
    [InlineData(null, "Parecer 123")]
    [InlineData("", "Parecer 123")]
    [InlineData(" \t\r\n ", "Parecer 123")]
    [InlineData("  Linha 1\r\n Linha 2 \t", "  Linha 1\r\n Linha 2 \t")]
    public void LeituraPreservaTextoValidoOuExtraiHtmlSemExecutarConteudo(string? simples, string esperado)
    {
        Assert.Equal(esperado, CorpoMensagem.ExtrairTexto(simples, Html));
        Assert.Equal(simples ?? "", CorpoMensagem.ExtrairTexto(simples, null));
        Assert.Equal(simples ?? "", CorpoMensagem.ExtrairTexto(simples, ""));
    }

    [Theory]
    [InlineData("", "Parecer 123")]
    [InlineData(" \t\r\n ", "Parecer 123")]
    [InlineData("Alternativa original", "Alternativa original")]
    public async Task ResponderEncaminharEReabrirPreservamTextoEOriginal(string simples, string esperado)
    {
        using var lab = new LaboratorioComposicao();
        using var m = Alternativas(simples);
        var original = Bytes(m);
        Assert.Equal(Html, m.HtmlBody);
        var conta = LaboratorioComposicao.Conta;
        foreach (var modo in new[] { ModoEscrita.Resposta, ModoEscrita.Todos, ModoEscrita.Encaminhar,
            ModoEscrita.Rascunho, ModoEscrita.Modelo })
        {
            using var estado = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta,
                new Chave(conta.Id, "INBOX", 4, 1), m, modo, default);
            var trecho = modo is ModoEscrita.Rascunho or ModoEscrita.Modelo ? estado.Corpo : estado.Citacao!;
            Assert.Contains(esperado, trecho.Texto);
            Assert.DoesNotContain("ignorar", trecho.Texto);
            Assert.Contains("Parecer", trecho.Html);
            using var editada = estado.Montar(rascunho: true);
            Assert.Contains(esperado, editada.TextBody);
        }
        Assert.Equal(original, Bytes(m));
    }

    [Theory]
    [InlineData(true, "", "Parecer 123")]
    [InlineData(true, "\t \r\n", "Parecer 123")]
    [InlineData(true, "Alternativa original", "Alternativa original")]
    [InlineData(false, "", "Parecer 123")]
    [InlineData(false, "\t \r\n", "Parecer 123")]
    [InlineData(false, "Alternativa original", "Alternativa original")]
    public async Task ImpressaoEHistoricoReleemCorpoTruncadoDoEml(bool individual, string simples, string esperado)
    {
        using var temp = new Temporarios();
        using var m = Alternativas(simples);
        var original = Bytes(m);
        var remoto = new ServidorEmMemoria { OriginalDeCorpoTruncado = original };
        var chave = await remoto.AnexarAsync("INBOX", m, false, default);
        var cofre = new CofreCorreio(temp.Pasta);
        Assert.NotNull(chave);
        var unica = individual ? chave : null;
        var destino = Path.Combine(temp.Pasta, unica == null ? "historico.pdf" : "individual.pdf");
        Assert.Equal(1, await Exportacao.ExportarAsync([remoto], cofre, destino, null, default, unica));
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(destino);
        var texto = string.Concat(pdf.GetPages().Select(p => p.Text));
        Assert.Contains(esperado, texto);
        Assert.DoesNotContain("ignorar", texto);
        if (esperado != "Parecer 123") Assert.DoesNotContain("Parecer 123", texto);
        Assert.Equal(original, Bytes(m));
    }
}
