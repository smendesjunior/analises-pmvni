namespace Pmvni.Correio;

// A fronteira das mensagens não lidas pode ser muito mais antiga que a primeira lida.
// Ao trocar de grupo, reinicie o UID na mesma geração da pasta.
internal readonly record struct CursorDaLista(bool Lidas, uint? Antes);

internal sealed record PaginaDaLista(IReadOnlyList<Resumo> Itens, uint UidValidity, CursorDaLista? Proxima)
{
    internal static async Task<PaginaDaLista> CarregarAsync(ICorreioRemoto sessao, string pasta,
        CursorDaLista cursor, CancellationToken ct)
    {
        var itens = new List<Resumo>(Buscador.PorPagina);
        uint? validade = null;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var consulta = new ConsultaRemota(NaoLidas: !cursor.Lidas) { SomenteLidas = cursor.Lidas };
            var lote = await sessao.BuscarAsync(pasta, consulta, cursor.Antes, Buscador.PorPagina - itens.Count, ct)
                .ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            validade ??= lote.UidValidity;
            if (validade == 0 || lote.UidValidity != validade || lote.HaMais && lote.Itens.Count == 0 ||
                lote.Itens.Any(m => m.Chave.ContaId != sessao.Conta.Id || m.Chave.Pasta != pasta ||
                    m.Chave.UidValidity != validade || m.Chave.Uid == 0 || m.Chave.Uid >= cursor.Antes))
                throw new InvalidDataException("A pasta mudou no servidor. Atualize a lista.");

            // Uma mensagem pode ser lida entre SEARCH e FETCH. A chave continua a mesma.
            itens.AddRange(lote.Itens);
            if (lote.HaMais)
                return new(itens, lote.UidValidity, new(cursor.Lidas, lote.Itens.Min(m => m.Chave.Uid)));
            if (cursor.Lidas) return new(itens, lote.UidValidity, null);
            cursor = new(true, null);
            if (itens.Count >= Buscador.PorPagina) return new(itens, lote.UidValidity, cursor);
        }
    }
}
