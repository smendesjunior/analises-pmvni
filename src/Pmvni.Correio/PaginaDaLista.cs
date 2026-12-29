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
internal sealed record OrdemDaLista(string Conta, string Pasta, uint Validade, uint[] Uids);
internal interface IListaPorData
{
    Task<OrdemDaLista?> OrdenarPorDataAsync(string pasta, CancellationToken ct);
}

internal readonly record struct CursorDaLista(uint? Antes, uint? AntesNaoLidas)
{
    internal OrdemDaLista? Ordem { get; init; }
    internal int Posicao { get; init; }
}

internal sealed record PaginaDaLista(IReadOnlyList<Resumo> Itens, uint UidValidity, CursorDaLista? Proxima)
{
    // A pasta principal reúne as cópias de envio pessoais reconhecidas pelo LIST da
    // própria conta. Abrir o histórico diretamente continua mostrando só aquela origem.
    internal static string[] OrigensDeEnvios(IReadOnlyList<PastaRemota> pastas, string aberta)
    {
        static bool Historico(PastaRemota p) => p is { OutrosEnvios: true, Funcao: FuncaoPasta.Comum,
            Selecionavel: true, Compartilhada: false } && !p.Nome.Equals("INBOX", StringComparison.OrdinalIgnoreCase);
        var atual = pastas.FirstOrDefault(p => p.Nome == aberta && p.Selecionavel);
        if (atual == null || aberta.Equals("INBOX", StringComparison.OrdinalIgnoreCase)) return [];
        if (atual.Funcao != FuncaoPasta.Enviados) return Historico(atual) ? [aberta] : [];
        if (atual.Compartilhada) return [aberta];
        return pastas.Where(Historico).Select(p => p.Nome).Prepend(aberta).Distinct(StringComparer.Ordinal).ToArray();
    }

    internal static void IncluirAusentes(List<Resumo> resumos, IEnumerable<Resumo> recebidas)
    {
        var conhecidas = resumos.Select(m => m.Chave).ToHashSet();
        resumos.AddRange(recebidas.Where(m => conhecidas.Add(m.Chave)));
    }

    internal static async Task<PaginaDaLista> CarregarAsync(ICorreioRemoto sessao, string pasta,
        CursorDaLista cursor, CancellationToken ct, IReadOnlySet<Chave>? conhecidas = null)
    {
        var pagina = await CarregarLoteAsync(sessao, pasta, cursor, ct).ConfigureAwait(false);
        if ((cursor.Antes == null && cursor.Ordem == null) || conhecidas is not { Count: > 0 }) return pagina;

        // Um lote cronológico inteiro pode já estar na seção de não lidas. Nesse
        // caso a altura da lista não muda e não haverá nova descida do usuário.
        // O cursor avança na ordem de datas ou reduz o intervalo de UIDs.
        // Preserve também as marcas atualizadas.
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
        ct.ThrowIfCancellationRequested();
        // Mensagens importadas recebem UIDs novos mesmo se forem antigas. A lista usa
        // a data do cabeçalho, sem alterar a fronteira de sincronização e de pesquisa.
        var ordem = cursor.Ordem;
        if (ordem == null && cursor.Antes == null && sessao is IListaPorData porData)
            ordem = await porData.OrdenarPorDataAsync(pasta, ct).ConfigureAwait(false);
        if (ordem != null)
            return await CarregarPorDataAsync(sessao, pasta, ordem, cursor, ct).ConfigureAwait(false);

        // Sem SORT, preserve o FETCH incremental, mesmo quando o servidor recusa SEARCH.
        var lote = await sessao.PaginaAsync(pasta, cursor.Antes, Buscador.PorPagina, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        Conferir(lote, sessao.Conta.Id, pasta, cursor.Antes);
        if (!lote.HaMais) return new(lote.Itens, lote.UidValidity, null);
        var antes = lote.Itens.Min(m => m.Chave.Uid);
        uint? naoLidas = cursor.Antes == null ? antes :
            cursor.AntesNaoLidas is { } limite ? Math.Min(antes, limite) : null;
        return new(lote.Itens, lote.UidValidity, new(antes, naoLidas));
    }

    static async Task<PaginaDaLista> CarregarPorDataAsync(ICorreioRemoto sessao, string pasta,
        OrdemDaLista ordem, CursorDaLista cursor, CancellationToken ct)
    {
        if (ordem.Conta != sessao.Conta.Id || ordem.Pasta != pasta || ordem.Validade == 0)
            throw new InvalidDataException("A origem da lista mudou. Atualize a pasta.");
        int posicao = cursor.Posicao;
        while (posicao < ordem.Uids.Length)
        {
            ct.ThrowIfCancellationRequested();
            int quantidade = Math.Min(Buscador.PorPagina, ordem.Uids.Length - posicao);
            var chaves = new Chave[quantidade];
            for (int i = 0; i < quantidade; i++)
                chaves[i] = new(ordem.Conta, pasta, ordem.Validade, ordem.Uids[posicao++]);
            var itens = await sessao.AtualizarResumosAsync(chaves, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var recebidas = itens.ToDictionary(m => m.Chave);
            var lista = chaves.Where(recebidas.ContainsKey).Select(chave => recebidas[chave]).ToArray();
            if (lista.Length != itens.Count) throw new InvalidDataException("A pasta mudou durante a leitura.");
            if (lista.Length == 0) continue; // O lote pode ter sido movido após o SORT.
            CursorDaLista? proxima = posicao == ordem.Uids.Length ? null : new CursorDaLista(null,
                cursor.Ordem == null ? uint.MaxValue : cursor.AntesNaoLidas) { Ordem = ordem, Posicao = posicao };
            return new(lista, ordem.Validade, proxima);
        }
        return new([], ordem.Validade, null);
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
