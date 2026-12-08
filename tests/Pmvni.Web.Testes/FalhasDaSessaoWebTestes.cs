using Pmvni.Composicao.Web;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class FalhasDaSessaoWebTestes
{
    [Fact]
    public async Task Erro_na_fila_sta_interrompe_operacao_pendente_e_o_host_continua_responsivo()
    {
        using var host = await HostOculto.CriarAsync(320, 240);
        var erro = new InvalidOperationException("falha fictícia do trabalho enfileirado");
        var liberar = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var pendente = host.ExecutarAsync(_ =>
            {
                var contexto = SynchronizationContext.Current!;
                Assert.Same(contexto, contexto.CreateCopy());
                contexto.Post(_ => throw erro, null);
                return liberar.Task;
            });
            var observado = await Assert.ThrowsAsync<InvalidOperationException>(() => pendente.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Same(erro, observado.InnerException);
            Assert.Same(erro, host.UltimoErroInterno);
            Assert.Equal("2", await host.ExecutarAsync(async c => await c.ExecuteScriptAsync("1 + 1")));
        }
        finally { liberar.TrySetResult(true); }
    }

    [Fact]
    public async Task Arquivo_em_uso_no_fechamento_informa_a_pasta_que_precisa_de_limpeza()
    {
        var host = await HostOculto.CriarAsync(320, 240);
        var documento = host.Documento;
        Exception? evento = null;
        documento.FalhaAoApagarPasta += erro => evento = erro;
        var arquivo = Path.Combine(documento.PastaSessao, "aberto.tmp");
        try
        {
            using (File.Open(arquivo, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await host.DisposeAsync();
                Assert.IsType<IOException>(documento.ErroAoApagarPasta, exactMatch: false);
                Assert.Same(documento.ErroAoApagarPasta, evento);
                Assert.True(File.Exists(arquivo));
            }
        }
        finally
        {
            await host.DisposeAsync();
            if (Directory.Exists(documento.PastaSessao)) Directory.Delete(documento.PastaSessao, true);
        }
    }
}
