using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class ContagensImapTestes
{
    [Fact]
    public async Task CancelamentoAntesDaFilaDispensaConexao()
    {
        const string endereco = "ana@laboratorio.invalid";
        var conta = new Conta("a", endereco, new("127.0.0.1", 993, endereco), new("127.0.0.1", 465, endereco));
        await using var remoto = new CorreioMailKit(conta, (_, _) => throw new InvalidOperationException());
        using var cancelado = new CancellationTokenSource();
        cancelado.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            remoto.NaoLidasDaPastaAsync("INBOX", null, cancelado.Token));
    }

    [ComServidor]
    public Task ImapIncluiAntigasERespostasSemSolicitarPrevias() => ConferirNaoLidasAsync(gmail: false);

    [ComServidor]
    public Task GmailConservaMarcadorCompletoEIdsDeConversa() => ConferirNaoLidasAsync(gmail: true);

    static async Task ConferirNaoLidasAsync(bool gmail)
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(gmail ? "--gmail" : "--previas", 10_000);
        await using var remoto = lab.Sessao();
        IContagemEtiquetas contagem = remoto;
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var ct = prazo.Token;
        var recente = Assert.Single((await remoto.PaginaAsync("INBOX", null, 1, ct)).Itens);
        Assert.NotEmpty(recente.Anexos);
        string etiqueta = gmail ? "Setor/Área & Norte" : "equipe-norte";
        var antiga = await remoto.AlterarAsync(recente.Chave with { Uid = 1 },
            new(Lida: false, Adicionar: [etiqueta]), ct);
        var lida = await remoto.AlterarAsync(recente.Chave with { Uid = 2 },
            new(Lida: true, Adicionar: [etiqueta]), ct);
        await remoto.AlterarAsync(recente.Chave, new(Adicionar: [etiqueta]), ct);
        await lab.ControlarAsync("receber");

        var antes = await lab.EstatisticasAsync();
        var todas = await contagem.NaoLidasDaPastaAsync("INBOX", recente.Chave.UidValidity, ct);
        var depois = await lab.EstatisticasAsync();
        Assert.Equal(1, depois["SEARCH"] - antes.GetValueOrDefault("SEARCH"));
        Assert.Equal(1, depois["FETCH"] - antes["FETCH"]);
        Assert.Equal(todas.Count, depois["envelopes"] - antes["envelopes"]);
        Assert.Equal(antes.GetValueOrDefault("preview"), depois.GetValueOrDefault("preview"));
        Assert.Equal(0, depois.GetValueOrDefault("corpos"));
        Assert.Equal(0, depois.GetValueOrDefault("incompativeis"));
        Assert.DoesNotContain(todas, r => r.Chave == lida.Chave);
        Assert.Contains(todas, r => r.Chave == antiga.Chave && r.Etiquetas.Contains(etiqueta));
        Assert.All(todas, r =>
        {
            Assert.False(r.Lida);
            Assert.Empty(r.Previa);
            Assert.Null(r.OrigemPrevia);
            Assert.Empty(r.Anexos);
            Assert.Equal(gmail, r.MarcadoresGmail);
            Assert.Equal(gmail, r.GmailMessageId.HasValue);
            Assert.Equal(gmail, r.GmailThreadId.HasValue);
        });
        var parecer = Assert.Single(todas, r => r.Chave == recente.Chave);
        Assert.Equal(recente.MessageId, parecer.MessageId);
        Assert.Equal(recente.Bytes, parecer.Bytes);
        Assert.Equal(recente.GmailMessageId, parecer.GmailMessageId);
        Assert.Equal(recente.GmailThreadId, parecer.GmailThreadId);
        Assert.Contains(etiqueta, parecer.Etiquetas);
        var resposta = Assert.Single(todas, r => r.EmRespostaA == parecer.MessageId);
        Assert.Contains(parecer.MessageId, resposta.Referencias);
        Assert.DoesNotContain(etiqueta, resposta.Etiquetas);
        var conversa = Assert.Single(Conversas.Agrupar(todas, []), c => c.Contem(resposta.Chave));
        Assert.Contains(conversa.Ultima.Marcas, m => m.Herdada && m.Etiqueta.Chave == etiqueta);

        await remoto.MoverAsync(parecer.Chave, "Archives", copiar: true, ct);
        var copia = Assert.Single(await contagem.NaoLidasDaPastaAsync("Archives", null, ct));
        var agrupadas = Conversas.Agrupar([parecer, copia], []);
        Assert.Equal(2, Assert.Single(Assert.Single(agrupadas).Cartoes).Ocorrencias.Count);
    }

    [ComServidor]
    public async Task MaisDeUmLoteNaoRepetePesquisaNemDeduplicaUidsPeloMessageId()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = prazo.Token;
        var origem = Assert.Single((await remoto.PaginaAsync("INBOX", null, 1, ct)).Itens);
        for (int i = 0; i < 301; i++)
            await remoto.MoverAsync(origem.Chave, "Archives", copiar: true, ct);

        var antes = await lab.EstatisticasAsync();
        var todas = await remoto.NaoLidasDaPastaAsync("Archives", null, ct);
        var depois = await lab.EstatisticasAsync();
        Assert.Equal(301, todas.Count);
        Assert.Equal(301, todas.Select(r => r.Chave).Distinct().Count());
        Assert.All(todas, r => Assert.Equal(origem.MessageId, r.MessageId));
        Assert.Equal(1, depois["SEARCH"] - antes.GetValueOrDefault("SEARCH"));
        Assert.Equal(2, depois["FETCH"] - antes["FETCH"]);
        Assert.Equal(0, depois.GetValueOrDefault("corpos"));
    }

    [ComServidor]
    public async Task SoResultadoCompletoAutorizaContagemInclusiveZero()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--incremental");
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = prazo.Token;
        Assert.Empty(await remoto.NaoLidasDaPastaAsync("Sent", null, ct));
        Assert.Equal(0, (await lab.EstatisticasAsync()).GetValueOrDefault("FETCH"));
        await lab.ControlarAsync("omitir-envelope");
        await Assert.ThrowsAsync<InvalidOperationException>(() => remoto.NaoLidasDaPastaAsync("INBOX", null, ct));
        var atuais = await remoto.NaoLidasDaPastaAsync("INBOX", null, ct);
        var validade = atuais.First().Chave.UidValidity;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            remoto.NaoLidasDaPastaAsync("INBOX", validade + 1, ct));
        await lab.ControlarAsync("sem-acesso-busca");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            remoto.NaoLidasDaPastaAsync("INBOX", validade, ct));
        var dados = await lab.EstatisticasAsync();
        Assert.Equal(1, dados["recusasBusca"]);
        Assert.Equal(0, dados.GetValueOrDefault("corpos"));
    }
}
