namespace Pmvni.Correio;

internal sealed class CapacidadeCatalogoException(string mensagem) : InvalidOperationException(mensagem);

internal interface ICatalogoRemoto
{
    Task<IReadOnlyList<string>> LerCatalogoAsync(CancellationToken ct);
    Task AcrescentarCatalogoAsync(string json, CancellationToken ct);
}
