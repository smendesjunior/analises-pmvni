using MimeKit;
using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class PreviasTestes
{
    [Fact]
    public void UmaLinhaSemControleDeDirecaoOuParIncompleto()
    {
        Assert.Equal("Prévia em uma linha", CorreioMailKit.NormalizarPrevia("\tPrévia\r\nem\u0000uma  \u202Elinha\u200F "));
        var texto = new string('p', 179);
        Assert.Equal(texto, CorreioMailKit.NormalizarPrevia(texto + "📧"));
        Assert.Equal("📧", CorreioMailKit.NormalizarPrevia("📧\uFFFD"));
    }

    [ComServidor]
    public async Task TrechosSomenteSobDemandaSemAbrirAnexosNemMarcarLeitura()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        var lote = await remoto.PaginaAsync("INBOX", null, 64, default);
        var alvo = lote.Itens.First();
        Assert.Empty(alvo.Previa);
        Assert.NotNull(alvo.OrigemPrevia);
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("corpos"));
        Assert.Contains("parecer de laboratório", await remoto.PreviaAsync(alvo, default));
        var grande = lote.Itens.Single(m => m.MessageId == "anexo@laboratorio.invalid");
        Assert.Contains("Correspondência fictícia", await remoto.PreviaAsync(grande, default));
        var boletim = lote.Itens.Last();
        Assert.Contains("Documento de laboratorio", await remoto.PreviaAsync(boletim, default));
        var dados = await lab.EstatisticasAsync();
        Assert.Equal(3, dados["corpos"]);
        Assert.InRange(dados["bytesCorpo"], 1L, 3L * CorreioMailKit.LimitePrevia);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => remoto.PreviaAsync(alvo, new(true)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            remoto.PreviaAsync(alvo with { Chave = alvo.Chave with { ContaId = "outra" } }, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            remoto.PreviaAsync(alvo with { Chave = boletim.Chave }, default));
        Assert.Equal(3, (await lab.EstatisticasAsync())["corpos"]);
        await using var segunda = lab.Sessao();
        Assert.False((await segunda.ResumoAsync(alvo.Chave, default)).Lida);
    }

    [ComServidor]
    public async Task ExtensaoPreviewTemPrioridadeEAusenciaDeTextoUsaApenasUmTrecho()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--previas");
        await using var remoto = lab.Sessao();
        var lote = await remoto.PaginaAsync("INBOX", null, 12, default);
        var nativa = lote.Itens[0];
        Assert.Equal("Prévia do laboratório · UID 64", await remoto.PreviaAsync(nativa, default));
        Assert.Null(nativa.OrigemPrevia);
        var antes = await lab.EstatisticasAsync();
        Assert.Equal(0, antes.GetValueOrDefault("corpos"));
        var semTexto = lote.Itens[1];
        Assert.Equal(63u, semTexto.Chave.Uid);
        Assert.Empty(semTexto.Previa);
        Assert.Contains("Revisão da planta", await remoto.PreviaAsync(semTexto, default));
        Assert.Equal(1, (await lab.EstatisticasAsync())["corpos"]);
    }

    [ComServidor]
    public async Task TextoGrandeComTransferenciaCodificadaHtmlSemScriptETxtAnexoNaoViraPrevia()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var s = lab.Sessao();
        async Task<Resumo> GravarAsync(TextPart corpo)
        {
            using var mime = new MimeMessage
            {
                Subject = "Prévia sintética", Date = DateTimeOffset.UtcNow,
                MessageId = Guid.NewGuid().ToString("N") + "@laboratorio.invalid", Body = corpo
            };
            mime.From.Add(MailboxAddress.Parse("ana@laboratorio.invalid"));
            mime.To.Add(MailboxAddress.Parse("bia@laboratorio.invalid"));
            var chave = await s.AnexarAsync("Drafts", mime, true, default);
            Assert.NotNull(chave);
            return await s.ResumoAsync(chave.Value, default);
        }
        foreach (var codificacao in new[] { ContentEncoding.Base64, ContentEncoding.QuotedPrintable })
        {
            var texto = await GravarAsync(new TextPart("plain")
            {
                Text = "Olá, ação! " + new string('x', 16000), ContentTransferEncoding = codificacao
            });
            var previa = await s.PreviaAsync(texto, default);
            Assert.StartsWith("Olá, ação! ", previa);
            Assert.Equal(180, previa.Length);
        }
        var html = await GravarAsync(new TextPart("html")
        {
            Text = "<style>segredo</style><script>armadilha</script><p>Trecho válido</p><img src='https://remoto.invalid/x'>"
        });
        Assert.Equal("Trecho válido", await s.PreviaAsync(html, default));
        var anexo = await GravarAsync(new TextPart("plain") { Text = "não exibir", FileName = "dados.txt" });
        Assert.Null(anexo.OrigemPrevia);
        Assert.Empty(await s.PreviaAsync(anexo, default));
        var depois = await lab.EstatisticasAsync();
        Assert.Equal(3, depois["corpos"]);
        Assert.InRange(depois["bytesCorpo"], 2L * CorreioMailKit.LimitePrevia, 3L * CorreioMailKit.LimitePrevia);
    }
}
