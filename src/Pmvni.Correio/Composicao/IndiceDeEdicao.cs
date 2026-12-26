namespace Pmvni.Correio.Composicao;

/// <summary>Após confirmação guarda somente o vínculo para reencontrar o rascunho no IMAP.</summary>
internal sealed record VinculoDeEdicao(
    string ContaId, string Id, Chave? Origem, ModoEscrita Modo, Chave? Rascunho,
    DateTimeOffset Data, bool Pendente, DateTimeOffset? Agendado = null);

internal sealed class IndiceDeEdicao(CofreCorreio cofre)
{
    static readonly SemaphoreSlim Fila = new(1, 1);
    static string ChaveIndice(string contaId) => "composicao/indice/v1/" + contaId;

    internal async Task<VinculoDeEdicao[]> ListarAsync(string contaId, CancellationToken ct = default)
    {
        var dados = await cofre.LerAsync<VinculoDeEdicao[]>(ChaveIndice(contaId), ct).ConfigureAwait(false) ?? [];
        return [.. dados.Where(v => v.ContaId == contaId && (v.Origem == null || v.Origem.Value.ContaId == contaId) &&
            (v.Rascunho == null || v.Rascunho.Value.ContaId == contaId))];
    }

    internal Task RemoverAsync(string contaId, string id, CancellationToken ct = default) =>
        AtualizarAsync(contaId, id, null, ct);

    internal Task GuardarAsync(VinculoDeEdicao vinculo, CancellationToken ct = default) =>
        AtualizarAsync(vinculo.ContaId, vinculo.Id, vinculo.Pendente || vinculo.Origem != null || vinculo.Agendado != null ? vinculo : null, ct);

    internal async Task<VinculoDeEdicao?> RevisaoAsync(Chave origem, string? id, CancellationToken ct)
    {
        var todos = await ListarAsync(origem.ContaId, ct).ConfigureAwait(false);
        var chaveExata = todos.FirstOrDefault(v => v.Rascunho == origem);
        // Um rascunho importado sem Message-ID recebe seu primeiro identificador
        // na recuperação protegida, enquanto a ocorrência IMAP continua a mesma.
        if (string.IsNullOrWhiteSpace(id)) return chaveExata;
        var mesmoId = todos.FirstOrDefault(v => v.Id == id);
        if (chaveExata != null && chaveExata.Id != id ||
            mesmoId is { Pendente: true } && mesmoId.Rascunho != origem)
            throw new AvisoComposicao("Há outra revisão vinculada a esta mensagem. Confira Rascunhos pendentes antes de editar a cópia do servidor.");
        return chaveExata;
    }

    internal async Task ProtegerAsync(VinculoDeEdicao vinculo, Func<CancellationToken, Task> gravar, CancellationToken ct)
    {
        var anterior = await AtualizarAsync(vinculo.ContaId, vinculo.Id, vinculo, ct).ConfigureAwait(false);
        try { await gravar(ct).ConfigureAwait(false); }
        catch
        {
            // O cofre publica cada MIME atomicamente. Uma escrita recusada ou
            // cancelada deixa a versão anterior válida, inclusive seu atalho IMAP.
            await AtualizarAsync(vinculo.ContaId, vinculo.Id, anterior, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    async Task<VinculoDeEdicao?> AtualizarAsync(string contaId, string id, VinculoDeEdicao? novo, CancellationToken ct)
    {
        await Fila.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var anteriores = await ListarAsync(contaId, ct).ConfigureAwait(false);
            var dados = anteriores.Where(d => d.Id != id);
            if (novo != null) dados = dados.Prepend(novo);
            // O limite abrange somente atalhos para respostas já existentes no servidor.
            var manter = dados.Where(d => d.Pendente || d.Agendado != null)
                .Concat(dados.Where(d => !d.Pendente && d.Agendado == null).Take(256)).ToArray();
            if (manter.Length == 0) cofre.Apagar(ChaveIndice(contaId));
            else await cofre.GravarAsync(ChaveIndice(contaId), manter, ct).ConfigureAwait(false);
            return anteriores.FirstOrDefault(d => d.Id == id);
        }
        finally { Fila.Release(); }
    }
}

internal sealed record PreferenciasDeEscrita(bool AvisarAnexo = true, bool RevisarExternos = true, int Atraso = 0,
    bool Ortografia = true)
{
    static string ChavePreferencias(string contaId) => "composicao/preferencias/v1/" + contaId;
    internal static async Task<PreferenciasDeEscrita> LerAsync(CofreCorreio cofre, string contaId, CancellationToken ct) =>
        await cofre.LerAsync<PreferenciasDeEscrita>(ChavePreferencias(contaId), ct).ConfigureAwait(false) ?? new();
    internal Task SalvarAsync(CofreCorreio cofre, string contaId, CancellationToken ct) =>
        cofre.GravarAsync(ChavePreferencias(contaId), this, ct);
}

internal sealed record RespostaPronta(string Titulo, string Texto)
{
    static string ChaveRespostas(string contaId) => "composicao/respostas/v1/" + contaId;
    internal static async Task<RespostaPronta[]> LerAsync(CofreCorreio cofre, string contaId, CancellationToken ct) =>
        await cofre.LerAsync<RespostaPronta[]>(ChaveRespostas(contaId), ct).ConfigureAwait(false) ?? [];
    internal static Task SalvarAsync(CofreCorreio cofre, string contaId, IEnumerable<RespostaPronta> respostas, CancellationToken ct) =>
        cofre.GravarAsync(ChaveRespostas(contaId), respostas.ToArray(), ct);
}
