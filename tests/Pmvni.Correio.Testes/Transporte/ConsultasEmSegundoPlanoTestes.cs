using Pmvni.Correio.Transporte;

namespace Pmvni.Correio.Testes.Transporte;

public sealed class ConsultasEmSegundoPlanoTestes
{
    [ComServidor]
    public async Task PesquisaPorFaixasEncontraTextoApenasNoCorpoDepoisDeDuasFaixasVazias()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync(quantidade: 351);
        await using var principal = lab.Sessao();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var etapas = await Buscador.EtapasPesquisaAsync([principal], Pesquisa.Interpretar("laboratorio 0."),
            "INBOX", null, limite.Token).ToListAsync();
        Assert.Empty(etapas.SelectMany(e => e.Avisos));
        Assert.False(etapas[^1].Parcial);
        Assert.True(etapas.Count >= 4);
        Assert.Empty(etapas.Take(3).SelectMany(e => e.Itens));
        Assert.Equal("Informe 00000 - lote de teste", Assert.Single(etapas.SelectMany(e => e.Itens)).Assunto);
    }

    [Fact]
    public async Task UmaAuxiliarPorContaCriadaSobDemandaEDescartadaComAPrincipal()
    {
        const string email = "ana@laboratorio.invalid";
        var conta = new Conta("a", email, new("127.0.0.1", 993, email), new("127.0.0.1", 465, email));
        await using var principal = new CorreioMailKit(conta, (_, _) => throw new InvalidOperationException());
        var auxiliares = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => ConsultaEmSegundoPlano.Para(principal))));
        var auxiliar = auxiliares[0];
        Assert.NotSame(principal, auxiliar);
        Assert.Same(principal.Conta, auxiliar.Conta);
        Assert.All(auxiliares, item => Assert.Same(auxiliar, item));
        Assert.Same(auxiliar, ConsultaEmSegundoPlano.Para(auxiliar));
        await principal.DisposeAsync();
        Assert.Throws<ObjectDisposedException>(() => ConsultaEmSegundoPlano.Para(principal));
        Assert.Throws<ObjectDisposedException>(() => ConsultaEmSegundoPlano.Para(auxiliar));
    }

    [ComServidor]
    public async Task DesconectarContaInterrompeBuscaPresaEImpedeAbrirOutraSessao()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var principal = lab.Sessao();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var auxiliar = ConsultaEmSegundoPlano.Para(principal);
        await lab.ControlarAsync("pausar-busca");
        var tarefa = auxiliar.BuscarAsync("INBOX", new(Assunto: "parecer"), null, 10, limite.Token);
        try
        {
            while ((await lab.EstatisticasAsync()).GetValueOrDefault("SEARCH") == 0)
                await Task.Delay(25, limite.Token);
            await principal.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarefa);
            Assert.False(limite.IsCancellationRequested);
            Assert.Throws<ObjectDisposedException>(() => ConsultaEmSegundoPlano.Para(principal));
        }
        finally { await lab.ControlarAsync("retomar-busca"); }
    }

    [ComServidor]
    public async Task PesquisaRetidaNoServidorNaoImpedeLerMensagemConferirRespostaOuBaixarAnexo()
    {
        await using var lab = await ServidorDeEnsaio.CriarAsync();
        await using var principal = lab.Sessao();
        using var limite = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var ct = limite.Token;
        var pastas = await principal.PastasAsync(ct);
        var alvo = (await principal.PaginaAsync("INBOX", null, 1, ct)).Itens.Single();
        var pdf = Assert.Single(alvo.Anexos, a => a.Tipo == "application/pdf");
        var auxiliar = ConsultaEmSegundoPlano.Para(principal);
        async Task ContextoAsync()
        {
            var resposta = alvo with { Chave = alvo.Chave with { Pasta = "Sent" }, EmRespostaA = alvo.MessageId };
            await foreach (var etapa in ConsultaDeEtiquetas.ContextoDosEnviosAsync(principal, pastas, [resposta], ct))
                Assert.Empty(etapa.Avisos);
        }

        foreach (var iniciar in new Func<Task>[]
        {
            () => ConsultaDeEtiquetas.ContarAsync(principal, pastas, new(), ct),
            ContextoAsync,
            () => Buscador.HistoricoAsync(auxiliar, alvo, pastas, ct)
        })
        {
            var antes = (await lab.EstatisticasAsync()).GetValueOrDefault("SEARCH");
            await lab.ControlarAsync("pausar-busca");
            var consulta = iniciar();
            try
            {
                while ((await lab.EstatisticasAsync()).GetValueOrDefault("SEARCH") == antes)
                    await Task.Delay(25, ct);
                using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
                prazo.CancelAfter(TimeSpan.FromSeconds(5));
                var leitura = prazo.Token;
                Assert.Equal(alvo.MessageId, (await principal.ResumoAsync(alvo.Chave, leitura)).MessageId);
                Assert.Contains("parecer de laboratório", (await principal.CorpoAsync(alvo.Chave, leitura)).Texto);
                using var fluxo = new MemoryStream();
                await principal.SalvarAnexoAsync(alvo.Chave, pdf.Parte, fluxo, leitura);
                Assert.True(fluxo.GetBuffer().AsSpan().StartsWith("%PDF-"u8));
                Assert.False(consulta.IsCompleted);
            }
            finally { await lab.ControlarAsync("retomar-busca"); }
            await consulta;
        }
        await principal.DisposeAsync();
        var dados = await lab.EstatisticasAsync();
        Assert.Equal(2, dados["LOGOUT"]);
        Assert.Equal(0, dados.GetValueOrDefault("STORE"));
    }
}
