namespace Pmvni.Correio;

/// <summary>Aplica somente o que pôde ser reconfirmado na mesma pasta e geração. Uma consulta com
/// falha nunca vira uma lista de exclusões. O chamador ainda confere a versão local ao terminar.</summary>
public static class AtualizacaoDaLista
{
    public const int Limite = 150;

    internal static IEnumerable<Resumo> OrigensDasMarcas(IEnumerable<Conversa> conversas)
    {
        var contexto = conversas.DistinctBy(c => (c.Ultima.Mensagem.Chave.ContaId, c.Id))
            .SelectMany(c => c.Cartoes.Reverse()).SelectMany(c => c.Ocorrencias).DistinctBy(m => m.Chave);
        // Priorize a remoção e a troca de responsável. Inclua também as ocorrências
        // sem marca, pois outro computador pode ter acabado de atribuir uma.
        return contexto.OrderByDescending(m => m.Etiquetas.Length != 0);
    }

    public static async Task<BalancoOperacao> ConferirAsync(ICorreioRemoto sessao, IEnumerable<Resumo> carregadas,
        CancellationToken ct)
    {
        var anteriores = carregadas.Where(r => r.Chave.ContaId == sessao.Conta.Id).DistinctBy(r => r.Chave).Take(Limite).ToArray();
        if (anteriores.Length == 0) return new([], [], [], [], false, null);
        var recentes = (await sessao.AtualizarResumosAsync(anteriores.Select(r => r.Chave).ToArray(), ct)
            .ConfigureAwait(false)).ToDictionary(r => r.Chave);
        ct.ThrowIfCancellationRequested();
        if (recentes.Keys.Except(anteriores.Select(r => r.Chave)).Any())
            throw new InvalidOperationException("A geração da pasta mudou. Atualize a lista.");
        var alteradas = new List<Resumo>();
        var removidas = new List<Chave>();
        foreach (var antes in anteriores)
        {
            if (!recentes.TryGetValue(antes.Chave, out var depois))
            {
                removidas.Add(antes.Chave);
                continue;
            }
            if (!Operacoes.MesmaMensagem(antes, depois))
                throw new InvalidOperationException("A mensagem mudou no servidor. Atualize a pasta.");
            if (depois.ModSeq < antes.ModSeq) continue;
            if (antes.Estrela != depois.Estrela || antes.Lida != depois.Lida || antes.Respondida != depois.Respondida ||
                antes.Rascunho != depois.Rascunho || antes.ModSeq != depois.ModSeq ||
                !antes.Etiquetas.ToHashSet(StringComparer.Ordinal).SetEquals(depois.Etiquetas))
                alteradas.Add(depois);
        }
        return new(alteradas, [], removidas, [], false, null);
    }
}
