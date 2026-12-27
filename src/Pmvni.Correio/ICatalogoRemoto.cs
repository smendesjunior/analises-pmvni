namespace Pmvni.Correio;

internal interface ICatalogoRemoto
{
    Task<IReadOnlyList<string>> LerCatalogoAsync(CancellationToken ct);
    Task AcrescentarCatalogoAsync(string json, CancellationToken ct);
}
