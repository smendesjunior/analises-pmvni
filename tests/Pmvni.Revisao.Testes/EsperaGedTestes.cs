using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

public class EsperaGedTestes
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task prazo_abrange_leitura_e_entrada_pendentes(bool entrar)
    {
        var fora = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var operacao = EsperaGed.AguardarAsync(
            () => entrar ? Task.FromResult("""{"login":true}""") : fora.Task,
            _ => new TaskCompletionSource<bool>().Task, default, TimeSpan.FromMilliseconds(80));
        Assert.Same(operacao, await Task.WhenAny(operacao, Task.Delay(TimeSpan.FromSeconds(2))));
        await Assert.ThrowsAsync<TimeoutException>(() => operacao);
    }

    [Fact]
    public async Task cancelar_nao_espera_o_navegador_e_nao_indica_timeout()
    {
        using var cts = new CancellationTokenSource();
        var resposta = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var operacao = EsperaGed.AguardarAsync(() => resposta.Task, null, cts.Token);
        cts.Cancel();
        try
        {
            Assert.Same(operacao, await Task.WhenAny(operacao, Task.Delay(TimeSpan.FromSeconds(2))));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operacao);
        }
        finally { resposta.TrySetResult("""{"ok":true}"""); }
    }

    [Fact]
    public async Task transicao_entre_paginas_admite_null_e_recupera_os_titulos()
    {
        var respostas = new Queue<string>(["null", "{}", """{"ok":true,"titulos":["Documento"]}"""]);
        var r = await EsperaGed.AguardarAsync(() => Task.FromResult(respostas.Dequeue()), null, default);
        Assert.Equal("Documento", r.GetProperty("titulos")[0].GetString());
        Assert.Empty(respostas);
    }
}
