namespace Pmvni.Correio;

public sealed partial class CentralCorreio
{
    // A primeira conexão pode ter ocorrido enquanto o perfil ainda era copiado.
    // Não iniciar sessões nem exigir que a página do E-mail esteja aberta.
    internal void SincronizarEtiquetasImportadas()
    {
        foreach (var ciclo in ciclos.Values)
            ciclo.AtualizarEtiquetas.Writer.TryWrite(true);
    }

    async Task AcompanharEtiquetasAsync(CicloConta ciclo, CancellationToken ct)
    {
        if (ciclo.Remoto is not ICatalogoRemoto) return;
        var id = ciclo.Remoto.Conta.Id;
        try
        {
            await foreach (var _ in ciclo.AtualizarEtiquetas.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (AvisoAtual(id)?.Online != true || (Opcoes.ImportacaoCorreio == null &&
                    !Opcoes.EdicoesEtiquetas.Any(e => e.ContaId == id))) continue;
                try
                {
                    // LIST identifica contas Gmail antes de publicar qualquer metadado.
                    // Chaves IMAP antigas sem marcador não pertencem ao catálogo Gmail.
                    await PastasAsync(id, ct).ConfigureAwait(false);
                    await SincronizarCatalogoAsync(id, ct, []).ConfigureAwait(false);
                }
                catch (Exception) when (ct.IsCancellationRequested) { return; }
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
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (!ReferenceEquals(ciclo.Remoto, Sessao(id))) throw new OperationCanceledException();
                var baseLocal = Opcoes;
                var dados = await CatalogoCompartilhado.SincronizarAsync(baseLocal, id, servidor, ct, anunciadas).ConfigureAwait(false);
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
        finally { ciclo.Catalogo.Release(); }
    }
}
