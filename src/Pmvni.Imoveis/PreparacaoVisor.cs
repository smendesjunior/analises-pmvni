namespace Pmvni.Imoveis;

/// <summary>Estado da janela. O seletor de terreno, os alvarás e o mapa compartilham a mesma geração
/// de camadas. Ao reler a base, interrompe o cálculo antigo sem bloquear a interface.</summary>
public sealed class PreparacaoVisor
{
    readonly Func<BaseQgis, CancellationToken, byte[]> gerar;
    CancellationTokenSource? cancelamento;

    public PreparacaoVisor() : this(DadosVisor.Gerar) { }
    internal PreparacaoVisor(Func<BaseQgis, CancellationToken, byte[]> gerar) => this.gerar = gerar;

    public BaseQgis? Base { get; private set; }
    public Task<byte[]>? Atual { get; private set; }

    public Task<byte[]> Obter(BaseQgis b)
    {
        if (ReferenceEquals(Base, b) && Atual is { IsFaulted: false, IsCanceled: false } atual) return atual;
        Invalidar();
        Base = b;
        cancelamento = new CancellationTokenSource();
        var ct = cancelamento.Token;
        return Atual = Task.Run(() => gerar(b, ct), ct);
    }

    public void Invalidar()
    {
        var origem = cancelamento;
        var anterior = Atual;
        Base = null;
        Atual = null;
        cancelamento = null;
        if (origem is null || anterior is null) return;
        if (!anterior.IsCompleted) origem.Cancel();
        _ = anterior.ContinueWith(t =>
        {
            // O aquecimento dos alvarás pode não ter chegado a ter um leitor.
            _ = t.Exception;
            origem.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
