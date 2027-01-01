using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class FilaModalTestes
{
    [Fact]
    public async Task janelas_na_mesma_thread_esperam_a_vez_e_cancelamento_na_fila_nao_abre_a_caixa()
    {
        var fechar = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ordem = new List<string>();
        using var cancelar = new CancellationTokenSource();
        var agenda = FilaModal.ExecutarAsync(() => { ordem.Add("agenda"); return fechar.Task; });
        var outraJanela = FilaModal.ExecutarAsync(() => { ordem.Add("outra"); return Task.FromResult(""); }, cancelar.Token);
        var atualizar = FilaModal.ExecutarAsync(() => { ordem.Add("atualização"); return Task.FromResult(1); });
        cancelar.Cancel();
        Assert.Equal(["agenda"], ordem);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => outraJanela);
        Assert.False(atualizar.IsCompleted);
        fechar.SetResult("fechou");
        Assert.Equal("fechou", await agenda);
        Assert.Equal(1, await atualizar);
        Assert.Equal(["agenda", "atualização"], ordem);
    }

    [Fact]
    public async Task outra_thread_pode_exibir_e_uma_falha_libera_a_fila()
    {
        var fechar = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var primeiro = FilaModal.ExecutarAsync(() => fechar.Task);
        var proximo = FilaModal.ExecutarAsync(() => Task.FromResult(2));
        var paralelo = Task.Factory.StartNew(() => FilaModal.ExecutarAsync(() => Task.FromResult(3)),
            default, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        try { Assert.Equal(3, await paralelo.WaitAsync(TimeSpan.FromSeconds(5))); }
        finally { fechar.SetException(new InvalidOperationException()); }
        await Assert.ThrowsAsync<InvalidOperationException>(() => primeiro);
        Assert.Equal(2, await proximo);
    }

    [Fact]
    public void troca_de_contraste_remove_vidro_e_volta_ao_recurso_atual_inclusive_na_reabertura()
    {
        foreach (var local in new[] { false, true })
        {
            var vinculo = new FundoDePopup<string>(local);
            Assert.Equal("vidro claro", vinculo.Resolver("claro", "vidro claro"));
            foreach (var contraste in new[] { "preto", "branco" })
                Assert.Equal(local ? contraste : null, vinculo.Resolver(contraste, null));
            Assert.Equal("vidro escuro", vinculo.Resolver("escuro", "vidro escuro"));
            Assert.Equal(local ? "escuro" : null, vinculo.Resolver("escuro", null));
            Assert.Equal("vidro claro", vinculo.Resolver("claro", "vidro claro"));
        }
    }
}
