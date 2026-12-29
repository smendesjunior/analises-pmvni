namespace Pmvni.Correio.Testes.Transporte;

public class EtiquetasDosEnviosImapTestes
{
    [ComServidor]
    public async Task GmailAgrupaConversasEmUmaBuscaSemPedirCorpos()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync("--gmail");
        await using var remoto = lab.Sessao();
        using var prazo = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = prazo.Token;
        var originais = (await remoto.PaginaAsync("INBOX", null, 8, ct)).Itens;
        var respostas = originais.Select(m => m with
        {
            Chave = m.Chave with { Pasta = "Sent" },
            MessageId = "resposta-" + m.MessageId, EmRespostaA = m.MessageId
        }).ToArray();
        Assert.True(respostas.DistinctBy(m => m.GmailThreadId).Count() > 1);
        var antes = await lab.EstatisticasAsync();
        List<Resumo> recebidos = [];
        await foreach (var etapa in ConsultaDeEtiquetas.ContextoDosEnviosAsync(remoto,
            [new("INBOX", FuncaoPasta.Entrada)], respostas, ct))
        {
            Assert.Empty(etapa.Avisos);
            recebidos.AddRange(etapa.Itens);
        }
        Assert.All(originais, original => Assert.Contains(recebidos, m => m.Chave == original.Chave));
        var depois = await lab.EstatisticasAsync();
        Assert.Equal(1, depois["SEARCH"] - antes.GetValueOrDefault("SEARCH"));
        Assert.Equal(0, depois.GetValueOrDefault("corpos"));
    }
}
