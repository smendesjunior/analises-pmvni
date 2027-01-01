namespace Pmvni.App;

// O WinUI admite um ContentDialog por thread de interface, mesmo em janelas
// diferentes. Guarde a fila de entrada até o fim do await, inclusive em erro.
internal static class FilaModal
{
    [ThreadStatic] static SemaphoreSlim? fila;

    internal static async Task<T> ExecutarAsync<T>(Func<Task<T>> exibir, CancellationToken ct = default)
    {
        var local = fila ??= new SemaphoreSlim(1, 1);
        await local.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            return await exibir();
        }
        finally { local.Release(); }
    }
}

// Um fundo vindo do estilo precisa de ClearValue para voltar ao tema.
// Quando o template forneceu o valor local, restaure o recurso do tema atual.
internal sealed class FundoDePopup<T>(bool local) where T : class
{
    internal T? Aplicado { get; private set; }
    internal T? Resolver(T recurso, T? vidro) => Aplicado = vidro ?? (local ? recurso : null);
}
