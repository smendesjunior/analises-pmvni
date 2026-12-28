namespace Pmvni.Correio;

// Um gesto pode emitir vários eventos e terminar sem mudar o último deslocamento.
// Exija uma descida efetiva e uma nova aproximação antes de pedir outro lote.
internal sealed class FimDaLista
{
    // Ao realizar as últimas linhas, o WinUI recalcula a altura da lista
    // agrupada. Antecipe o lote na última faixa, limitada a cerca de três linhas.
    static bool PertoDoFim(double posicao, double limite) =>
        limite > 0 && posicao > 0 && limite - posicao <= Math.Clamp(limite * .1, 4, 270);
    double anterior;
    bool descendo, solicitado;

    internal void Reiniciar(double posicao, double limite)
    {
        anterior = posicao;
        descendo = false;
        solicitado = PertoDoFim(posicao, limite);
    }

    internal bool Chegou(double posicao, double limite, bool intermediaria)
    {
        if (posicao != anterior) descendo = posicao > anterior;
        anterior = posicao;
        bool noFim = PertoDoFim(posicao, limite);
        if (!noFim) solicitado = false;
        if (intermediaria) return false;
        bool pedir = noFim && descendo && !solicitado;
        descendo = false;
        solicitado |= pedir;
        return pedir;
    }
}

// A leitura cronológica e a consulta complementar de não lidas têm fronteiras
// independentes. Um UID antigo da segunda não pode fazer a primeira saltar itens.
internal readonly record struct CursorDaLista(uint? Antes, uint? AntesNaoLidas);

internal sealed record PaginaDaLista(IReadOnlyList<Resumo> Itens, uint UidValidity, CursorDaLista? Proxima)
{
    internal static void IncluirAusentes(List<Resumo> resumos, IEnumerable<Resumo> recebidas)
    {
        var conhecidas = resumos.Select(m => m.Chave).ToHashSet();
        resumos.AddRange(recebidas.Where(m => conhecidas.Add(m.Chave)));
    }

    internal static async Task<PaginaDaLista> CarregarAsync(ICorreioRemoto sessao, string pasta,
        CursorDaLista cursor, CancellationToken ct, IReadOnlySet<Chave>? conhecidas = null)
    {
        var pagina = await CarregarLoteAsync(sessao, pasta, cursor, ct).ConfigureAwait(false);
        if (cursor.Antes == null || conhecidas is not { Count: > 0 }) return pagina;

        // Um lote cronológico inteiro pode já estar na seção de não lidas. Nesse
        // caso a altura da lista não muda e não haverá nova descida do usuário.
        // Conferir exige UIDs estritamente menores a cada lote, logo o avanço
        // fica limitado às chaves conhecidas. Preserve também as marcas atualizadas.
        List<Resumo>? repetidas = null;
        while (pagina.Proxima is { } proxima && pagina.Itens.All(m => conhecidas.Contains(m.Chave)))
        {
            (repetidas ??= []).AddRange(pagina.Itens);
            var seguinte = await CarregarLoteAsync(sessao, pasta, proxima, ct).ConfigureAwait(false);
            if (seguinte.UidValidity != pagina.UidValidity) return seguinte;
            pagina = seguinte;
        }
        if (repetidas == null) return pagina;
        repetidas.AddRange(pagina.Itens);
        return pagina with { Itens = repetidas };
    }

    static async Task<PaginaDaLista> CarregarLoteAsync(ICorreioRemoto sessao, string pasta,
        CursorDaLista cursor, CancellationToken ct)
    {
        // O FETCH da página funciona mesmo quando o servidor recusa SEARCH.
        // Jamais pedir todos os UIDs lidos para preencher a tela.
        ct.ThrowIfCancellationRequested();
        var lote = await sessao.PaginaAsync(pasta, cursor.Antes, Buscador.PorPagina, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        Conferir(lote, sessao.Conta.Id, pasta, cursor.Antes);
        if (!lote.HaMais) return new(lote.Itens, lote.UidValidity, null);
        var antes = lote.Itens.Min(m => m.Chave.Uid);
        uint? naoLidas = cursor.Antes == null ? antes :
            cursor.AntesNaoLidas is { } limite ? Math.Min(antes, limite) : null;
        return new(lote.Itens, lote.UidValidity, new(antes, naoLidas));
    }

    internal static async Task<(IReadOnlyList<Resumo> Itens, CursorDaLista Cursor)> NaoLidasAnterioresAsync(
        ICorreioRemoto sessao, string pasta, CursorDaLista cursor, uint validade, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (cursor.AntesNaoLidas is not { } antes || antes <= 1) return ([], cursor);
        var lote = await sessao.BuscarAsync(pasta, new(NaoLidas: true), antes, Buscador.PorPagina, ct)
            .ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        Conferir(lote, sessao.Conta.Id, pasta, antes);
        if (lote.UidValidity != validade) throw new InvalidDataException("A geração da pasta mudou.");
        uint? proxima = lote.HaMais ? lote.Itens.Min(m => m.Chave.Uid) : null;
        return (lote.Itens.Where(m => !m.Lida).ToArray(), cursor with { AntesNaoLidas = proxima });
    }

    static void Conferir(PaginaRemota lote, string conta, string pasta, uint? antes)
    {
        if (lote.UidValidity == 0 || lote.HaMais && lote.Itens.Count == 0 ||
            lote.Itens.Any(m => m.Chave.ContaId != conta || m.Chave.Pasta != pasta ||
                m.Chave.UidValidity != lote.UidValidity || m.Chave.Uid == 0 || m.Chave.Uid >= antes))
            throw new InvalidDataException("A pasta mudou no servidor. Atualize a lista.");
    }
}
