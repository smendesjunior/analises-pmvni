using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;

namespace Pmvni.Correio.Transporte;

public sealed partial class CorreioMailKit
{
    // Cada conta guarda apenas a posição e até uma página de UIDs por pasta, nunca o MIME.
    sealed record Marco(uint Validade, ulong ModSeq, UniqueId[] Uids);
    readonly Dictionary<string, Marco> _marcos = new(StringComparer.Ordinal);
    long _versaoDaEntrada, _revisaoRemota;
    int _monitorAtivo;

    void Registrar(IMailFolder pasta, IEnumerable<UniqueId> uids)
    {
        if (!pasta.Supports(FolderFeature.ModSequences) || pasta.HighestModSeq == 0) return;
        if (_marcos.Count >= 8 && !_marcos.ContainsKey(pasta.FullName))
            _marcos.Remove(_marcos.Keys.First(k => !Entrada(k)));
        _marcos[pasta.FullName] = new Marco(pasta.UidValidity, pasta.HighestModSeq,
            uids.Where(u => u.IsValid).Distinct().Take(100).OrderBy(u => u.Id).ToArray());
    }

    void AtualizarEntrada(string pasta)
    {
        if (Entrada(pasta)) Interlocked.Increment(ref _versaoDaEntrada);
    }

    void MudancaRemota(string pasta)
    {
        if (Entrada(pasta)) Interlocked.Increment(ref _revisaoRemota);
    }

    async Task<IMailFolder> AbrirAsync(ImapClient cliente, string nome, bool alterar, CancellationToken ct)
    {
        var pasta = await PastaAsync(cliente, nome, ct).ConfigureAwait(false);
        if (!Selecionavel(pasta)) throw new InvalidOperationException("A pasta não permite abrir mensagens.");
        var acesso = alterar ? FolderAccess.ReadWrite : FolderAccess.ReadOnly;
        if (!pasta.IsOpen || (alterar && pasta.Access != FolderAccess.ReadWrite))
        {
            _marcos.TryGetValue(pasta.FullName, out var anterior);
            var ressincronizar = _qresync && anterior is not null;
            if (ressincronizar)
            {
                // O MailKit atualiza a pasta e entrega VANISHED/FETCH durante o próprio SELECT.
                void Mudou(object? _, EventArgs e) => MudancaRemota(pasta.FullName);
                pasta.MessagesVanished += Mudou;
                pasta.MessageFlagsChanged += Mudou;
                pasta.MessageLabelsChanged += Mudou;
                try
                {
                    await pasta.OpenAsync(acesso, anterior!.Validade, anterior.ModSeq, anterior.Uids, ct).ConfigureAwait(false);
                }
                catch (ImapCommandException)
                {
                    _qresync = false;
                    ressincronizar = false;
                }
                finally
                {
                    pasta.MessagesVanished -= Mudou;
                    pasta.MessageFlagsChanged -= Mudou;
                    pasta.MessageLabelsChanged -= Mudou;
                }
            }
            if (!ressincronizar) await pasta.OpenAsync(acesso, ct).ConfigureAwait(false);
            if (anterior is not null)
            {
                if (anterior.Validade != pasta.UidValidity)
                {
                    _marcos.Remove(pasta.FullName);
                    MudancaRemota(pasta.FullName);
                }
                else if (pasta.Supports(FolderFeature.ModSequences) && anterior.ModSeq != pasta.HighestModSeq)
                {
                    if (!ressincronizar && anterior.Uids.Length > 0)
                    {
                        // CONDSTORE não comunica as exclusões. Confira somente a página conhecida.
                        var presentes = await pasta.SearchAsync(SearchQuery.Uids(anterior.Uids), ct).ConfigureAwait(false);
                        var pedido = new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Flags |
                            MessageSummaryItems.ModSeq) { ChangedSince = anterior.ModSeq };
                        if (presentes.Count != anterior.Uids.Length ||
                            (await pasta.FetchAsync(anterior.Uids, pedido, ct).ConfigureAwait(false)).Count > 0)
                            MudancaRemota(pasta.FullName);
                        Registrar(pasta, presentes);
                    }
                    else Registrar(pasta, anterior.Uids);
                }
            }
        }
        if (pasta.UidValidity == 0)
            throw new InvalidOperationException("O servidor não informou a validade dos identificadores da pasta.");
        if (alterar && pasta.Access != FolderAccess.ReadWrite)
            throw new InvalidOperationException("A pasta está aberta somente para leitura no servidor.");
        return pasta;
    }

    void ValidarChave(Chave chave)
    {
        if (!string.Equals(chave.ContaId, Conta.Id, StringComparison.Ordinal) || chave.Uid == 0 ||
            chave.UidValidity == 0 || string.IsNullOrWhiteSpace(chave.Pasta))
            throw MensagemMudou();
    }

    async Task<IMailFolder> AbrirAsync(ImapClient cliente, Chave chave, bool alterar, CancellationToken ct)
    {
        ValidarChave(chave);
        var pasta = await AbrirAsync(cliente, chave.Pasta, alterar, ct).ConfigureAwait(false);
        if (pasta.UidValidity != chave.UidValidity) throw MensagemMudou();
        return pasta;
    }

    readonly record struct EstadoEntrada(AvisoCaixa Aviso, bool Idle, long Versao, int Quantidade, bool PorStatus);

    static async Task<int> ContarNaoLidasAsync(ImapClient cliente, IMailFolder pasta, CancellationToken ct)
    {
        var filtro = SearchQuery.NotSeen.And(SearchQuery.NotDeleted);
        return cliente.Capabilities.Contains(ImapCapability.ESearch)
            ? (await pasta.SearchAsync(SearchOptions.Count, filtro, ct).ConfigureAwait(false)).Count
            : (await pasta.SearchAsync(filtro, ct).ConfigureAwait(false)).Count;
    }

    async Task<EstadoEntrada> ConsultarEntradaAsync(ImapClient cliente, CancellationToken ct)
    {
        var pasta = cliente.Inbox;
        int naoLidas;
        uint? proximo;
        bool porStatus = !pasta.IsOpen;
        if (porStatus)
        {
            await pasta.StatusAsync(StatusItems.Unread | StatusItems.UidValidity | StatusItems.UidNext | StatusItems.Count, ct)
                .ConfigureAwait(false);
            naoLidas = pasta.Unread;
            proximo = pasta.UidNext?.Id;
        }
        else
        {
            naoLidas = await ContarNaoLidasAsync(cliente, pasta, ct).ConfigureAwait(false);
            proximo = pasta.UidNext?.Id;
            // EXISTS não precisa incluir UIDNEXT. No modo selecionado STATUS é inadequado,
            // por isso confirme o último UID sem pedir cabeçalhos, estrutura nem conteúdo.
            if (pasta.Count > 0)
            {
                var indice = pasta.Count - 1;
                var lote = await pasta.FetchAsync(indice, indice, new FetchRequest(MessageSummaryItems.UniqueId), ct)
                    .ConfigureAwait(false);
                if (lote.FirstOrDefault(m => m.Index == indice)?.UniqueId is { IsValid: true, Id: < uint.MaxValue } ultimo)
                    proximo = Math.Max(proximo ?? 0, ultimo.Id + 1);
            }
        }
        return new(new AvisoCaixa(naoLidas, pasta.UidValidity, proximo)
            { RevisaoRemota = Interlocked.Read(ref _revisaoRemota) },
            cliente.Capabilities.Contains(ImapCapability.Idle), Interlocked.Read(ref _versaoDaEntrada), pasta.Count, porStatus);
    }

    async Task<bool> AguardarEntradaAsync(ImapClient cliente, EstadoEntrada anterior, CancellationToken ct)
    {
        bool conferirLeitura = anterior.PorStatus || !cliente.Inbox.IsOpen;
        var pasta = await AbrirAsync(cliente, cliente.Inbox.FullName, false, ct).ConfigureAwait(false);
        // STATUS, notificação à interface e SELECT não formam uma operação atômica.
        // O SELECT já inclui o que chegou nesse intervalo e o servidor não precisa
        // repetir EXISTS durante o IDLE. Reconte antes de iniciar a espera.
        if (Interlocked.Read(ref _versaoDaEntrada) != anterior.Versao ||
            Interlocked.Read(ref _revisaoRemota) != anterior.Aviso.RevisaoRemota) return true;
        // Outra sessão pode ter marcado uma mensagem como lida sem alterar EXISTS ou UIDNEXT.
        // Só repita a contagem ao selecionar a pasta, antes de iniciar o IDLE.
        if ((conferirLeitura && await ContarNaoLidasAsync(cliente, pasta, ct).ConfigureAwait(false) != anterior.Aviso.NaoLidas) ||
            pasta.UidValidity != anterior.Aviso.UidValidity || pasta.Count != anterior.Quantidade ||
            pasta.UidNext?.Id > (anterior.Aviso.ProximoUid ?? 0))
        {
            MudancaRemota(pasta.FullName);
            return true;
        }
        using var fim = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var limite = new CancellationTokenSource();
        // No TLS, solicite DONE antes de interromper a leitura do socket. Se o servidor não responder,
        // o segundo token força o descarte da sessão em até cinco segundos.
        using var vigia = fim.Token.Register(() => limite.CancelAfter(TimeSpan.FromSeconds(5)));
        fim.CancelAfter(TimeSpan.FromMinutes(8));
        var mudou = false;
        void Mudou(object? _, EventArgs e)
        {
            mudou = true;
            fim.Cancel();
        }
        lock (_ordem)
        {
            if (_aguardando > 0 || fim.IsCancellationRequested) return false;
            _sairDoIdle = fim;
        }
        pasta.CountChanged += Mudou;
        pasta.MessageExpunged += Mudou;
        pasta.MessagesVanished += Mudou;
        pasta.MessageFlagsChanged += Mudou;
        pasta.MessageLabelsChanged += Mudou;
        pasta.UidValidityChanged += Mudou;
        try
        {
            await cliente.IdleAsync(fim.Token, limite.Token).ConfigureAwait(false);
            if (mudou) MudancaRemota(pasta.FullName);
            return mudou;
        }
        finally
        {
            lock (_ordem) _sairDoIdle = null;
            pasta.CountChanged -= Mudou;
            pasta.MessageExpunged -= Mudou;
            pasta.MessagesVanished -= Mudou;
            pasta.MessageFlagsChanged -= Mudou;
            pasta.MessageLabelsChanged -= Mudou;
            pasta.UidValidityChanged -= Mudou;
        }
    }

    public async Task MonitorarAsync(Action<AvisoCaixa> avisar, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(avisar);
        using var vida = CancellationTokenSource.CreateLinkedTokenSource(ct, _vida.Token);
        if (Interlocked.CompareExchange(ref _monitorAtivo, 1, 0) != 0)
            throw new InvalidOperationException("A conta já está sendo monitorada.");
        var anterior = (Aviso: (AvisoCaixa?)null, Versao: 0L);
        var falhas = 0;
        try
        {
            while (!vida.IsCancellationRequested)
            {
                try
                {
                    var atual = await NaFilaAsync(ConsultarEntradaAsync, vida.Token, monitor: true).ConfigureAwait(false);
                    vida.Token.ThrowIfCancellationRequested();
                    if (atual.Aviso != anterior.Aviso || atual.Versao != anterior.Versao)
                    {
                        anterior = (atual.Aviso, atual.Versao);
                        avisar(atual.Aviso);
                    }
                    var mudou = atual.Idle && await NaFilaAsync((cliente, token) => AguardarEntradaAsync(cliente, atual, token),
                        vida.Token, monitor: true).ConfigureAwait(false);
                    falhas = 0;
                    if (!mudou) await Task.Delay(atual.Idle ? 1_000 : 60_000, vida.Token).ConfigureAwait(false);
                    // Sem IDLE, STATUS e UIDNEXT não revelam trocas de etiqueta ou estrela.
                    if (!atual.Idle) Interlocked.Increment(ref _revisaoRemota);
                }
                catch (Exception ex) when (!vida.IsCancellationRequested && ex is
                    IOException or TimeoutException or InvalidOperationException or NotSupportedException)
                {
                    if (anterior.Aviso?.Online != false)
                    {
                        var offline = new AvisoCaixa(anterior.Aviso?.NaoLidas, anterior.Aviso?.UidValidity ?? 0,
                            anterior.Aviso?.ProximoUid, false) { RevisaoRemota = anterior.Aviso?.RevisaoRemota ?? 0 };
                        anterior = (offline, anterior.Versao);
                        avisar(offline);
                        // Uma interrupção de rede pode ocultar notificações entre duas sessões.
                        Interlocked.Increment(ref _revisaoRemota);
                    }
                    var espera = Math.Min(300, (ex is InvalidOperationException ? 60 : 2) << Math.Min(8, falhas++));
                    await Task.Delay(TimeSpan.FromSeconds(espera), vida.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (vida.IsCancellationRequested) { }
        finally { Volatile.Write(ref _monitorAtivo, 0); }
    }
}
