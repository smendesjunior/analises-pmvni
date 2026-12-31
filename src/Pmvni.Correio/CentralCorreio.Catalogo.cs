namespace Pmvni.Correio;

public sealed partial class CentralCorreio
{
    internal void SolicitarCatalogo(string id)
    {
        if (ciclos.TryGetValue(id, out var ciclo)) ciclo.AtualizarEtiquetas.Writer.TryWrite(true);
    }

    // O IDLE da Entrada não sinaliza alterações no diário de etiquetas de outro PC.
    // A página aberta já o consulta mais frequentemente. Sem a página, ler apenas
    // o catálogo da conta conectada, sem buscar mensagens ou manter outro leitor.
    internal TimeSpan IntervaloCatalogo { get; init; } = TimeSpan.FromMinutes(1);

    async Task AcompanharEtiquetasAsync(CicloConta ciclo, CancellationToken ct)
    {
        if (ciclo.Remoto is not ICatalogoRemoto) return;
        var id = ciclo.Remoto.Conta.Id;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                using (var espera = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    espera.CancelAfter(IntervaloCatalogo);
                    try { await ciclo.AtualizarEtiquetas.Reader.ReadAsync(espera.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        var ultima = Interlocked.Read(ref ciclo.UltimaConsultaEtiquetas);
                        if (ultima != 0 && Environment.TickCount64 - ultima < IntervaloCatalogo.TotalMilliseconds) continue;
                    }
                    catch (System.Threading.Channels.ChannelClosedException) { return; }
                }
                // Uma estação sem edições também precisa ler o catálogo publicado pelas demais.
                if (ciclo.LimiteCatalogo != null) return;
                if (AvisoAtual(id)?.Online != true) continue;
                try
                {
                    // LIST identifica contas Gmail antes de publicar qualquer metadado.
                    // Chaves IMAP antigas sem marcador não pertencem ao catálogo Gmail.
                    await PastasAsync(id, ct).ConfigureAwait(false);
                    await SincronizarCatalogoAsync(id, ct, []).ConfigureAwait(false);
                }
                catch (Exception) when (ct.IsCancellationRequested) { return; }
                catch (CapacidadeCatalogoException erro) { Informar(erro.Message); return; }
                catch (Exception)
                {
                    // A instalação e a leitura de e-mails não dependem de permissões
                    // de escrita no catálogo. O ciclo da página também tenta novamente.
                    await Task.Delay(TimeSpan.FromMinutes(1), ct).ConfigureAwait(false);
                    ciclo.AtualizarEtiquetas.Writer.TryWrite(true);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    // A leitura do diário e a confirmação de uma edição da mesma conta são
    // serializadas. Não bloquear as demais preferências durante a espera no IMAP.
    internal async Task<bool> SincronizarCatalogoAsync(string id, CancellationToken ct, IReadOnlyList<string> anunciadas)
    {
        if (!ciclos.TryGetValue(id, out var ciclo) || ciclo.Remoto is not ICatalogoRemoto servidor)
            throw new InvalidOperationException("A conta não está disponível para sincronizar as etiquetas.");
        await ciclo.Catalogo.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (ciclo.LimiteCatalogo != null) throw ciclo.LimiteCatalogo;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (!ReferenceEquals(ciclo.Remoto, Sessao(id))) throw new OperationCanceledException();
                var baseLocal = Opcoes;
                var dados = await CatalogoCompartilhado.SincronizarAsync(baseLocal, id, servidor, ct, anunciadas).ConfigureAwait(false);
                Interlocked.Exchange(ref ciclo.UltimaConsultaEtiquetas, Environment.TickCount64);
                if (ReferenceEquals(dados, baseLocal)) return false;
                await gravacao.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    ExigirAberta();
                    if (!ReferenceEquals(ciclo.Remoto, Sessao(id))) throw new OperationCanceledException();
                    var atual = Opcoes;
                    // Se houver outra edição enquanto o servidor responde, a nova
                    // rodada usará os IDs já confirmados em vez de reenviá-los.
                    if (atual.Etiquetas != baseLocal.Etiquetas || atual.EdicoesEtiquetas != baseLocal.EdicoesEtiquetas ||
                        atual.ContasGmail != baseLocal.ContasGmail) continue;
                    var nova = atual with { Etiquetas = dados.Etiquetas, EdicoesEtiquetas = dados.EdicoesEtiquetas };
                    await Cofre.GravarAsync(Configuracao, nova, ct).ConfigureAwait(false);
                    preferencias = nova;
                    return true;
                }
                finally { gravacao.Release(); }
            }
        }
        catch (CapacidadeCatalogoException erro)
        {
            ciclo.LimiteCatalogo = erro;
            throw;
        }
        finally { ciclo.Catalogo.Release(); }
    }
}
