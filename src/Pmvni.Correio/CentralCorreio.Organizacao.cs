namespace Pmvni.Correio;

public sealed record PastaOrganizacao(Conta Conta, PastaRemota Pasta, Etiqueta Etiqueta, int Quantidade)
{
    internal uint MaiorUid { get; init; }
}

public sealed class PlanoOrganizacao
{
    internal PlanoOrganizacao(CentralCorreio origem, List<PastaOrganizacao> pastas, List<string> avisos)
    {
        Origem = origem;
        Pastas = pastas.AsReadOnly();
        Avisos = avisos.AsReadOnly();
    }

    internal CentralCorreio Origem { get; }
    internal int Iniciado;
    public IReadOnlyList<PastaOrganizacao> Pastas { get; }
    public IReadOnlyList<string> Avisos { get; }
}

public sealed record ResultadoOrganizacao(int Movidas, int Removidas, IReadOnlyList<string> Avisos);

public sealed partial class CentralCorreio
{
    // Uma alteração na Entrada pode despertar o IDLE antes que MOVE devolva o
    // COPYUID. Serialize apenas a entrega desse evento com a confirmação do UID.
    // As demais contas continuam a receber avisos normalmente.
    sealed record RetornoIncerto(string Id, long Bytes, DateTimeOffset Data, string Etiqueta, long Ate);
    sealed class ChegadasDaOrganizacao
    {
        internal readonly SemaphoreSlim Porta = new(1, 1);
        internal readonly HashSet<Chave> Retornos = [];
        internal readonly List<RetornoIncerto> Incertos = [];
    }
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<ICorreioRemoto, ChegadasDaOrganizacao> organizacoes = new();

    async Task<bool> RetornoDaOrganizacaoAsync(ICorreioRemoto remoto, Resumo mensagem, CancellationToken ct)
    {
        if (!organizacoes.TryGetValue(remoto, out var estado)) return false;
        await estado.Porta.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (estado.Retornos.Remove(mensagem.Chave)) return true;
            if (estado.Incertos.Count == 0) return false;
            // Um MOVE sem resposta não é um recibo. A correspondência serve
            // somente para não executar regras sobre o próprio retorno pelo IDLE.
            long agora = Environment.TickCount64;
            estado.Incertos.RemoveAll(r => r.Ate < agora);
            int i = estado.Incertos.FindIndex(r => r.Id == mensagem.MessageId && r.Bytes == mensagem.Bytes &&
                r.Data == mensagem.Data && mensagem.Etiquetas.Contains(r.Etiqueta, StringComparer.OrdinalIgnoreCase));
            if (i < 0) return false;
            estado.Incertos.RemoveAt(i);
            return true;
        }
        finally { estado.Porta.Release(); }
    }

    async Task LiberarRetornosAsync(ICorreioRemoto remoto, uint validade, uint proximo, CancellationToken ct)
    {
        if (!organizacoes.TryGetValue(remoto, out var estado)) return;
        await estado.Porta.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            estado.Retornos.RemoveWhere(c => c.UidValidity != validade || c.Uid < proximo);
            if (estado.Retornos.Count == 0) estado.Retornos.TrimExcess();
        }
        finally { estado.Porta.Release(); }
    }

    // As confirmações contêm apenas identificadores e ficam no cofre do Editor.
    // Uma interrupção depois do envio e antes da resposta nunca autoriza DELETE.
    sealed record RegistroPasta(uint Validade, string Etiqueta, int Lotes, Chave? Pendente = null);
    const int LoteOrganizacao = 32;
    static string DiarioPasta(Conta conta, string pasta) =>
        // Alterar a senha, a porta ou o SMTP não resolve um MOVE inconclusivo.
        "organizar/1/" + Conversas.ChaveLocal(conta.Id,
            $"{conta.Imap.Host.TrimEnd('.').ToUpperInvariant()}\n{conta.Imap.Usuario}\n{pasta}");

    static async Task<IReadOnlyList<PastaDeAnalista>> CorrespondenciasAsync(Preferencias opcoes,
        ICorreioRemoto sessao, IMigracaoDePastas servidor, CancellationToken ct, List<string>? avisos = null)
    {
        var conta = sessao.Conta;
        var pastas = await sessao.PastasAsync(ct).ConfigureAwait(false);
        // LIST inclui as não inscritas. Após interrupção na reserva do nome,
        // manter também uma eventual pasta recriada fora de qualquer nova rodada.
        var reservas = pastas.Where(p => p.Nome.AsSpan(p.Nome.LastIndexOf(p.Delimitador) + 1)
            .StartsWith("PMVNI-recuperar-", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (reservas.Length != 0)
        {
            if (avisos == null) throw MudouPasta();
            foreach (var reserva in reservas)
                avisos.Add($"{conta.Endereco} · Confira {reserva.Nome} em todas as pastas, inclusive as não inscritas. " +
                    "A reorganização desta conta está suspensa até a recuperação.");
            return [];
        }
        if (!pastas.Any(p => p.Funcao == FuncaoPasta.Comum && p.Selecionavel && !p.Compartilhada && !p.Gmail))
            return [];
        var chaves = await servidor.ChavesDaEntradaAsync(ct).ConfigureAwait(false);
        var catalogo = opcoes.Catalogo(conta.Id, []).ToList();
        var nomes = catalogo.Select(e => e.Chave).ToHashSet(opcoes.ComparadorEtiquetas(conta.Id));
        foreach (var chave in chaves)
            if (nomes.Add(chave))
                catalogo.Add(Etiqueta.Desconhecida(conta.Id, chave, opcoes.Etiquetas, opcoes.ReferenciasEtiquetas));
        return PastasDeAnalistas.Identificar(opcoes, conta, pastas, catalogo);
    }

    static InvalidOperationException MudouPasta() => new(
        "A pasta, a etiqueta ou a conta mudou. Atualize a lista e confira novamente.");

    static void ConferirPagina(PaginaRemota pagina, string conta, string nome, uint validade, int quantidade)
    {
        if (validade == 0 || pagina.UidValidity != validade || pagina.Total != quantidade ||
            quantidade < 0 || (pagina.Itens.Count == 0) != (quantidade == 0) || pagina.Itens.Count > quantidade ||
            pagina.HaMais != (pagina.Itens.Count < quantidade) ||
            pagina.Itens.Any(m => m.Chave.ContaId != conta || m.Chave.Pasta != nome ||
                m.Chave.UidValidity != validade || m.Chave.Uid == 0) ||
            pagina.Itens.DistinctBy(m => m.Chave).Count() != pagina.Itens.Count)
            throw MudouPasta();
    }

    public async Task<PlanoOrganizacao> PrepararOrganizacaoAsync(CancellationToken ct)
    {
        ExigirAberta();
        var opcoes = Opcoes;
        var itens = new List<PastaOrganizacao>();
        var avisos = new List<string>();
        foreach (var conta in opcoes.Contas)
        {
            ct.ThrowIfCancellationRequested();
            if (!conta.Ativa || !sessoes.TryGetValue(conta.Id, out var sessao) || sessao is not IMigracaoDePastas servidor)
            {
                avisos.Add($"{conta.Endereco} · Conta indisponível ou pausada. Pastas preservadas.");
                continue;
            }
            try
            {
                var candidatas = await CorrespondenciasAsync(opcoes, sessao, servidor, ct, avisos).ConfigureAwait(false);
                foreach (var item in candidatas)
                {
                    var nome = item.Pasta.Nome;
                    var diario = await Cofre.LerAsync<RegistroPasta>(DiarioPasta(conta, nome), ct).ConfigureAwait(false);
                    var primeira = await sessao.PaginaAsync(nome, null, 1, ct).ConfigureAwait(false);
                    int total = primeira.Total ?? -1;
                    uint validade = primeira.UidValidity;
                    ConferirPagina(primeira, conta.Id, nome, validade, total);
                    if (item.Pasta.UidValidity is > 0 && item.Pasta.UidValidity != validade ||
                        diario != null && (diario.Pendente != null || diario.Validade != validade || diario.Etiqueta != item.Etiqueta.Chave))
                    {
                        avisos.Add($"{conta.Endereco} · {nome} requer conferência. A pasta será preservada.");
                        continue;
                    }
                    itens.Add(new(conta, item.Pasta with { Total = total, UidValidity = validade }, item.Etiqueta, total)
                        { MaiorUid = primeira.Itens.FirstOrDefault()?.Chave.Uid ?? 0 });
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                itens.RemoveAll(i => i.Conta.Id == conta.Id);
                avisos.Add($"{conta.Endereco} · Não foi possível conferir a conta. Pastas preservadas.");
            }
        }
        ct.ThrowIfCancellationRequested();
        return new(this, itens, avisos);
    }

    public async Task<ResultadoOrganizacao> OrganizarPorEtiquetasAsync(PlanoOrganizacao plano,
        IProgress<string>? progresso, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plano);
        if (!ReferenceEquals(plano.Origem, this) || Interlocked.Exchange(ref plano.Iniciado, 1) != 0) throw MudouPasta();
        using var fim = CancellationTokenSource.CreateLinkedTokenSource(ct, vida.Token);
        var token = fim.Token;
        long total = plano.Pastas.Sum(p => (long)p.Quantidade);
        int movidas = 0, removidas = 0;
        var avisos = plano.Avisos.ToList();
        foreach (var item in plano.Pastas)
        {
            string titulo = $"{item.Conta.Endereco} · {item.Pasta.Nome}";
            await atualizar.WaitAsync(token).ConfigureAwait(false);
            try
            {
                ExigirAberta();
                var sessao = Sessao(item.Conta.Id);
                if (sessao is not IMigracaoDePastas servidor || sessao.Conta.Imap != item.Conta.Imap ||
                    sessao.Conta.Endereco != item.Conta.Endereco) throw MudouPasta();
                progresso?.Report($"{titulo} · Conferindo a pasta");
                await OrganizarPastaAsync(item, sessao, servidor, () =>
                {
                    movidas++;
                    progresso?.Report($"{titulo} · {movidas} de {total} mensagens na Entrada");
                }, token).ConfigureAwait(false);
                removidas++;
                await AlterarAsync(p => p with
                {
                    Favoritos = p.Favoritos.Where(f => f.ContaId != item.Conta.Id || f.Pasta != item.Pasta.Nome).ToArray()
                }, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception erro) when (!token.IsCancellationRequested)
            {
                // Texto de IMAP pode conter conteúdo da mensagem. Somente diagnóstico local.
                var motivo = erro is InvalidOperationException && erro.Source == typeof(CentralCorreio).Assembly.GetName().Name
                    ? erro.Message : "Não foi possível confirmar a operação. Confira a pasta e a Entrada antes de repetir.";
                avisos.Add($"{titulo} · {motivo}");
            }
            finally { atualizar.Release(); }
        }
        token.ThrowIfCancellationRequested();
        return new(movidas, removidas, avisos.AsReadOnly());
    }

    sealed record ReciboMovimento(Chave Origem, Chave Destino, string Id, long Bytes, DateTimeOffset Data);

    async Task OrganizarPastaAsync(PastaOrganizacao item, ICorreioRemoto sessao, IMigracaoDePastas servidor,
        Action confirmado, CancellationToken ct)
    {
        string id = item.Conta.Id, pasta = item.Pasta.Nome, chave = item.Etiqueta.Chave;
        uint validade = item.Pasta.UidValidity ?? throw MudouPasta();
        string arquivo = DiarioPasta(item.Conta, pasta);
        string Lote(int n) => $"{arquivo}/{n}";

        async Task RevalidarAsync()
        {
            var candidatas = await CorrespondenciasAsync(Opcoes, sessao, servidor, ct).ConfigureAwait(false);
            if (!candidatas.Any(c => c.Pasta.Nome == pasta && c.Etiqueta.Chave == chave &&
                c.Etiqueta.Nome == item.Etiqueta.Nome && (c.Pasta.UidValidity is null or 0 || c.Pasta.UidValidity == validade)))
                throw MudouPasta();
        }

        await RevalidarAsync().ConfigureAwait(false);
        var registro = await Cofre.LerAsync<RegistroPasta>(arquivo, ct).ConfigureAwait(false)
            ?? new RegistroPasta(validade, chave, 0);
        if (registro.Pendente != null || registro.Validade != validade || registro.Etiqueta != chave) throw MudouPasta();

        var estado = organizacoes.GetOrCreateValue(sessao);
        int restantes = item.Quantidade;
        uint? anterior = null;
        while (true)
        {
            // Sempre volte ao começo da origem. Uma nova entrega, inclusive em
            // substituição a outra mensagem retirada, invalida a seleção revisada.
            ct.ThrowIfCancellationRequested();
            var pagina = await sessao.PaginaAsync(pasta, null, LoteOrganizacao, ct).ConfigureAwait(false);
            ConferirPagina(pagina, id, pasta, validade, restantes);
            if (restantes == 0) break;
            uint maior = pagina.Itens.Max(m => m.Chave.Uid);
            if (anterior == null ? maior != item.MaiorUid : maior >= anterior.Value) throw MudouPasta();
            anterior = pagina.Itens.Min(m => m.Chave.Uid);
            var lote = new List<ReciboMovimento>(pagina.Itens.Count);
            foreach (var mensagem in pagina.Itens)
            {
                ct.ThrowIfCancellationRequested();
                var origem = mensagem.Chave;
                if (mensagem.Rascunho) throw new InvalidOperationException("A pasta contém um rascunho. Revise a pasta antes de continuar.");
                await estado.Porta.WaitAsync(ct).ConfigureAwait(false);
                Chave destino;
                bool iniciou = false;
                try
                {
                    // Grave antes da escrita remota. Sem a resposta inequívoca do
                    // servidor, uma nova execução não deve repetir nem inferir o destino.
                    destino = await servidor.MoverParaEntradaAsync(origem, chave,
                        async token =>
                        {
                            var pendente = registro with
                            {
                                Pendente = origem,
                                Lotes = registro.Lotes + (lote.Count == 0 ? 0 : 1)
                            };
                            await Cofre.GravarAsync(arquivo, pendente, token).ConfigureAwait(false);
                            iniciou = true;
                        }, ct).ConfigureAwait(false);
                    if (estado.Retornos.Count != 0 && estado.Retornos.First().UidValidity != destino.UidValidity)
                        estado.Retornos.Clear();
                    if (destino.ContaId != id || destino.Pasta != "INBOX" || destino.Uid == 0 || destino.UidValidity == 0 ||
                        !estado.Retornos.Add(destino)) throw MudouPasta();
                }
                catch
                {
                    if (iniciou && mensagem.Bytes > 0 && !string.IsNullOrWhiteSpace(mensagem.MessageId))
                        estado.Incertos.Add(new(mensagem.MessageId, mensagem.Bytes, mensagem.Data, chave,
                            Environment.TickCount64 + 600_000));
                    throw;
                }
                finally { estado.Porta.Release(); }

                lote.Add(new(origem, destino, mensagem.MessageId, mensagem.Bytes, mensagem.Data));
                // Pare em fronteiras confirmadas, preservando o último lote mesmo
                // se o usuário tiver acabado de cancelar ou a janela for fechada.
                await Cofre.GravarAsync(Lote(registro.Lotes), lote, CancellationToken.None).ConfigureAwait(false);
                await Cofre.GravarAsync(arquivo, registro with { Lotes = registro.Lotes + 1 }, CancellationToken.None)
                    .ConfigureAwait(false);
                restantes--;
                confirmado();
            }
            registro = registro with { Lotes = registro.Lotes + 1 };
        }

        // Releitura de todos os destinos, inclusive os confirmados antes de uma
        // pausa anterior. Memória limitada ao lote, sem corpos nem anexos.
        for (int n = 0; n < registro.Lotes; n++)
        {
            var recibos = await Cofre.LerAsync<ReciboMovimento[]>(Lote(n), ct).ConfigureAwait(false);
            if (recibos == null || recibos.Length is 0 or > LoteOrganizacao) throw MudouPasta();
            var lidos = await sessao.AtualizarResumosAsync(recibos.Select(r => r.Destino).ToArray(), ct).ConfigureAwait(false);
            if (lidos.Count != recibos.Length || recibos.Any(r => !lidos.Any(m => m.Chave == r.Destino &&
                m.MessageId == r.Id && m.Bytes == r.Bytes && m.Data == r.Data &&
                m.Etiquetas.Contains(chave, StringComparer.OrdinalIgnoreCase))))
                throw new InvalidOperationException("A Entrada não confirmou todas as mensagens etiquetadas. A pasta foi preservada.");

            if (Opcoes.Conversas.Any(p => p.Referencia is { } origem && recibos.Any(r => r.Origem == origem)))
            {
                var mapa = recibos.ToDictionary(r => r.Origem, r => r.Destino);
                await AlterarAsync(p => p with { Conversas = p.Conversas.Select(c => c.Referencia is { } original &&
                    mapa.TryGetValue(original, out var nova) ? c with { Referencia = nova } : c).ToArray() }, ct)
                    .ConfigureAwait(false);
            }
        }
        await RevalidarAsync().ConfigureAwait(false);
        var fim = await sessao.PaginaAsync(pasta, null, 1, ct).ConfigureAwait(false);
        ConferirPagina(fim, id, pasta, validade, 0);
        ct.ThrowIfCancellationRequested();
        await servidor.RemoverSeVaziaAsync(pasta, validade, ct).ConfigureAwait(false);
        Cofre.Apagar(arquivo);
        for (int n = 0; n < registro.Lotes; n++) Cofre.Apagar(Lote(n));
    }
}
