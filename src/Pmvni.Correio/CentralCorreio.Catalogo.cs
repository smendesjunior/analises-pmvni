namespace Pmvni.Correio;

public sealed partial class CentralCorreio
{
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
