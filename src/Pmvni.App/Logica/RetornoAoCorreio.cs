namespace Pmvni.App;

/// <summary>Evita sobrepor a criação e a liberação de várias árvores XAML
/// quando o usuário alterna os módulos em rápida sucessão.</summary>
internal sealed class RetornoAoCorreio
{
    const int Amostras = 6, Limite = 4, IntervaloMs = 1500;
    readonly Queue<WeakReference> retiradas = new(Amostras);
    readonly Func<Task> iniciarEspera;
    Task? liberacao;
    long retiradaEm;

    internal RetornoAoCorreio() : this(static () => Task.Run(GC.WaitForPendingFinalizers)) { }
    internal RetornoAoCorreio(Func<Task> iniciar) => iniciarEspera = iniciar;

    internal void RegistrarSaida(WeakReference pagina, long agora)
    {
        if (retiradas.Count == Amostras) retiradas.Dequeue();
        retiradas.Enqueue(pagina);
        retiradaEm = agora;
    }

    // É apenas um sinal de carga. Nunca recuperamos a página pela referência.
    internal bool HaAcumulo(long agora)
    {
        long decorrido = agora - retiradaEm;
        if (decorrido is < 0 or >= IntervaloMs || retiradas.Count < Limite) return false;
        int vivas = 0;
        foreach (var pagina in retiradas)
            if (pagina.IsAlive && ++vivas == Limite) return true;
        return false;
    }

    // Chamado pela janela. Somente a thread de trabalho observa a fila do
    // runtime, sem solicitar uma coleta. O WinRT precisa da thread livre da
    // janela para soltar os controles. Uma espera presa não cria outras.
    internal async Task AguardarAsync(Action indicar, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (liberacao is not { IsCompleted: false }) liberacao = iniciarEspera();
        var atual = liberacao;
        if (atual.IsCompleted) { await atual; return; }

        using var aviso = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            // Evite piscar o indicador nas esperas curtas. Uma demora em
            // qualquer outro finalizador do processo não impede a abertura.
            var mostrar = Task.Delay(150, aviso.Token);
            if (await Task.WhenAny(atual, mostrar) == mostrar)
            {
                ct.ThrowIfCancellationRequested();
                if (!atual.IsCompleted) indicar();
                try { await atual.WaitAsync(TimeSpan.FromMilliseconds(500), ct); }
                catch (TimeoutException) { }
            }
            else await atual;
        }
        finally { aviso.Cancel(); }
    }
}
