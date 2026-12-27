namespace Pmvni.Correio;

/// <summary>Operações de uma única conta. A seleção do analista e da etiqueta pertence
/// ao catálogo da conta. Um MOVE sem confirmação exige conferência antes de excluir a origem.</summary>
public interface IMigracaoDePastas
{
    Task<IReadOnlyList<string>> ChavesDaEntradaAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    Task<Chave> MoverParaEntradaAsync(Chave origem, string etiqueta, CancellationToken ct);
    async Task<Chave> MoverParaEntradaAsync(Chave origem, string etiqueta,
        Func<CancellationToken, Task> antesDeMover, CancellationToken ct)
    {
        await antesDeMover(ct).ConfigureAwait(false);
        return await MoverParaEntradaAsync(origem, etiqueta, ct).ConfigureAwait(false);
    }

    Task RemoverSeVaziaAsync(string pasta, uint uidValidity, CancellationToken ct);
}
