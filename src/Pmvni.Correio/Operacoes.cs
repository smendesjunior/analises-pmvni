namespace Pmvni.Correio;

public sealed record RetornoOperacao(Resumo Confirmada, Alteracao? Inversa = null, Chave? Origem = null);
public sealed record BalancoOperacao(IReadOnlyList<Resumo> Confirmadas, IReadOnlyList<RetornoOperacao> Retornos,
    IReadOnlyList<Chave> Removidas, IReadOnlyList<Chave> Falhas, bool Interrompida, string? Aviso);

/// <summary>O alvo é a ocorrência gravada no momento do clique. Toda ação de lote é revalidada
/// antes de cada gravação. Só existe retorno para ações efetivamente confirmadas pelo servidor.</summary>
public sealed class Operacoes(Func<string, ICorreioRemoto> sessao)
{
    internal static bool MesmaMensagem(Resumo anterior, Resumo atual) =>
        atual.Chave == anterior.Chave && anterior.MessageId == atual.MessageId &&
        anterior.GmailMessageId == atual.GmailMessageId && anterior.Bytes == atual.Bytes &&
        anterior.Data == atual.Data && anterior.Assunto == atual.Assunto && anterior.De == atual.De;

    public async Task<Resumo> ConferirAsync(Resumo anterior, CancellationToken ct)
    {
        var atual = await sessao(anterior.Chave.ContaId).ResumoAsync(anterior.Chave, ct).ConfigureAwait(false);
        if (!MesmaMensagem(anterior, atual))
            throw new InvalidOperationException("A mensagem mudou ou foi substituída. Atualize a pasta.");
        return atual;
    }

    // O servidor pode concluir o comando sem COPYUID, ou indicar um UID que
    // deixou de identificar a mesma mensagem. Não arme Desfazer nem um aviso
    // clicável até confirmar a ocorrência na pasta de destino.
    internal static async Task<Resumo> ConferirDestinoAsync(ICorreioRemoto sessao, Resumo original, string pasta,
        Chave? informada, CancellationToken ct, uint? validadeEsperada = null)
    {
        static InvalidOperationException Incerta() =>
            new("Não foi possível confirmar a mensagem no destino. Confira a pasta antes de repetir a operação.");
        if (informada is not { Uid: > 0, UidValidity: > 0 } chave ||
            chave.ContaId != original.Chave.ContaId || chave.ContaId != sessao.Conta.Id ||
            chave.Pasta != pasta || validadeEsperada.HasValue && chave.UidValidity != validadeEsperada)
            throw Incerta();
        var destino = await sessao.ResumoAsync(chave, ct).ConfigureAwait(false);
        if (!MesmaMensagem(original with { Chave = chave }, destino) ||
            original.Para != destino.Para || original.Cc != destino.Cc)
            throw Incerta();
        return destino;
    }

    static void ConferirEstado(Resumo antes, Resumo atual, Alteracao delta)
    {
        if (delta.Lida.HasValue && antes.Lida != atual.Lida ||
            delta.Estrela.HasValue && antes.Estrela != atual.Estrela ||
            delta.Respondida.HasValue && antes.Respondida != atual.Respondida ||
            antes.UsaMarcadoresGmail != atual.UsaMarcadoresGmail ||
            (delta.Adicionar ?? []).Concat(delta.Remover ?? []).Any(k =>
                antes.Etiquetas.Contains(k, antes.ComparadorEtiquetas) != atual.Etiquetas.Contains(k, atual.ComparadorEtiquetas)))
            throw new InvalidOperationException("A marcação foi alterada em outro dispositivo. Atualize a pasta e confira.");
    }

    public Task<BalancoOperacao> AlterarAsync(IEnumerable<Resumo> itens, Alteracao mudanca, CancellationToken ct) =>
        ExecutarAsync(itens.Select(m => (m, mudanca)), null, false, false, ct);

    public Task<BalancoOperacao> MoverAsync(IEnumerable<Resumo> itens, string pasta, bool copiar, CancellationToken ct) =>
        ExecutarAsync(itens.Select(m => (m, new Alteracao())), pasta, copiar, false, ct);

    public Task<BalancoOperacao> ExcluirAsync(IEnumerable<Resumo> itens, CancellationToken ct) =>
        ExecutarAsync(itens.Select(m => (m, new Alteracao())), null, false, true, ct);

    public async Task<BalancoOperacao> DesfazerAsync(IEnumerable<RetornoOperacao> operacoes, CancellationToken ct)
    {
        var estados = operacoes.ToArray();
        if (estados.Any(o => o.Origem != null))
        {
            var confirmadas = new List<Resumo>();
            var removidas = new List<Chave>();
            var falhas = new List<Chave>();
            foreach (var item in estados)
            {
                if (ct.IsCancellationRequested) break;
                var chave = item.Confirmada.Chave;
                try
                {
                    if (item.Origem is not { } origem || origem.ContaId != chave.ContaId)
                        throw new InvalidOperationException();
                    var s = sessao(chave.ContaId);
                    var pasta = await s.PaginaAsync(origem.Pasta, null, 1, ct).ConfigureAwait(false);
                    if (pasta.UidValidity != origem.UidValidity) throw new InvalidOperationException();
                    var atual = await ConferirAsync(item.Confirmada, ct).ConfigureAwait(false);
                    if (atual.ModSeq != item.Confirmada.ModSeq || atual.Lida != item.Confirmada.Lida ||
                        atual.Estrela != item.Confirmada.Estrela || atual.UsaMarcadoresGmail != item.Confirmada.UsaMarcadoresGmail ||
                        !atual.Etiquetas.ToHashSet(atual.ComparadorEtiquetas).SetEquals(item.Confirmada.Etiquetas))
                        throw new InvalidOperationException();
                    var nova = await s.MoverAsync(chave, origem.Pasta, false, ct).ConfigureAwait(false);
                    removidas.Add(chave);
                    confirmadas.Add(await ConferirDestinoAsync(s, atual, origem.Pasta, nova, ct, origem.UidValidity)
                        .ConfigureAwait(false));
                }
                catch (Exception) when (!ct.IsCancellationRequested) { falhas.Add(chave); }
                catch (OperationCanceledException) { break; }
            }
            return new(confirmadas, [], removidas, falhas, ct.IsCancellationRequested,
                falhas.Count > 0 ? "Não foi possível confirmar o retorno de todos os itens. Confira as duas pastas no servidor." : null);
        }
        return await ExecutarAsync(estados.Select(o => (o.Confirmada,
            o.Inversa ?? throw new InvalidOperationException("Operação irreversível."))), null, false, false, ct).ConfigureAwait(false);
    }

    async Task<BalancoOperacao> ExecutarAsync(IEnumerable<(Resumo Mensagem, Alteracao Mudanca)> pedidos,
        string? destino, bool copiar, bool excluir, CancellationToken ct)
    {
        var confirmadas = new List<Resumo>();
        var retornos = new List<RetornoOperacao>();
        var removidas = new List<Chave>();
        var falhas = new List<Chave>();
        string? aviso = null;
        string? conta = null;
        foreach (var (m, delta) in pedidos.DistinctBy(p => p.Mensagem.Chave))
        {
            if (ct.IsCancellationRequested) break;
            var chave = m.Chave;
            conta ??= chave.ContaId;
            try
            {
                if (destino != null && conta != chave.ContaId)
                    throw new InvalidOperationException("Escolha itens da mesma conta.");
                var s = sessao(chave.ContaId);
                var atual = await ConferirAsync(m, ct).ConfigureAwait(false);
                if (excluir)
                {
                    await s.ExcluirAsync(chave, ct).ConfigureAwait(false);
                    removidas.Add(chave);
                    continue;
                }
                if (destino != null)
                {
                    var depois = await s.MoverAsync(chave, destino, copiar, ct).ConfigureAwait(false);
                    if (!copiar) removidas.Add(chave);
                    var confirmada = await ConferirDestinoAsync(s, atual, destino, depois, ct).ConfigureAwait(false);
                    confirmadas.Add(confirmada);
                    if (!copiar) retornos.Add(new(confirmada, Origem: chave));
                    continue;
                }
                ConferirEstado(m, atual, delta);
                var resultado = await s.AlterarAsync(chave, delta with { SeModSeq = atual.ModSeq }, ct).ConfigureAwait(false);
                if (resultado.Chave != chave) throw new InvalidDataException();
                confirmadas.Add(resultado);
                var comparador = atual.ComparadorEtiquetas;
                var incluir = (delta.Remover ?? []).Intersect(atual.Etiquetas, comparador).Except(resultado.Etiquetas, comparador).ToArray();
                var retirar = (delta.Adicionar ?? []).Except(atual.Etiquetas, comparador).Intersect(resultado.Etiquetas, comparador).ToArray();
                var inversa = new Alteracao(delta.Lida != null && atual.Lida != resultado.Lida ? atual.Lida : null,
                    delta.Estrela != null && atual.Estrela != resultado.Estrela ? atual.Estrela : null, incluir, retirar);
                if (inversa.Lida != null || inversa.Estrela != null || incluir.Length + retirar.Length > 0)
                    retornos.Add(new(resultado, inversa));
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                falhas.Add(chave);
                aviso ??= e is InvalidOperationException && e.GetType().Namespace == "System" ?
                    e.Message : "O servidor não confirmou a operação. Confira a conexão e atualize a pasta.";
            }
            catch (Exception) when (ct.IsCancellationRequested) { break; }
        }
        return new(confirmadas, retornos, removidas, falhas, ct.IsCancellationRequested, aviso);
    }
}
