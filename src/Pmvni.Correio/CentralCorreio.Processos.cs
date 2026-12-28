namespace Pmvni.Correio;

public sealed partial class CentralCorreio
{
    public event Action<IReadOnlyList<Resumo>>? AcompanhamentoAlterado;

    static bool Acompanha(Preferencias p, string conta) => p.AcompanhamentoAutomatico &&
        p.Contas.Any(c => c.Id == conta && c.Ativa) && p.AnalistasDosProcessos.Any(e => e.ContaId == conta);

    static bool MesmoFiltro(Preferencias a, Preferencias b, string conta) =>
        a.AcompanhamentoAutomatico == b.AcompanhamentoAutomatico &&
        a.AnalistasDosProcessos.Where(e => e.ContaId == conta).ToHashSet()
            .SetEquals(b.AnalistasDosProcessos.Where(e => e.ContaId == conta));

    static Preferencias AtualizarFiltros(Preferencias antes, Preferencias depois)
    {
        // Trocar a seleção de uma conta não reinicia o relógio das demais.
        // Se parte da seleção foi mantida, reavalie os vínculos no servidor.
        // Isso preserva inclusive prazos vencidos e já avisados do mesmo analista.
        var mantidas = antes.AnalistasDosProcessos.Intersect(depois.AnalistasDosProcessos)
            .Select(e => e.ContaId).ToHashSet();
        var alteradas = antes.AnalistasDosProcessos.Select(e => e.ContaId)
            .Where(id => !depois.AcompanhamentoAutomatico || !mantidas.Contains(id)).ToHashSet();
        if (alteradas.Count == 0) return depois;
        return depois with
        {
            EnviosConferidos = depois.EnviosConferidos.Where(p => !alteradas.Contains(p.Key)).ToDictionary(),
            Conversas = depois.Conversas.Select(p => p.PrazoAutomatico != null &&
                p.Referencia is { } r && alteradas.Contains(r.ContaId) ?
                p with { PrazoAutomatico = null, EnvioAutomatico = null, PrazoAvisado = p.Prazo == null ? null : p.PrazoAvisado }
                : p).Where(p => p.Manter).ToArray()
        };
    }

    async Task MonitorarProcessosAsync(CicloConta ciclo, CancellationToken ct)
    {
        var conta = ciclo.Remoto.Conta.Id;
        var revisar = DateTimeOffset.MinValue;
        bool avisou = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                using var espera = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (Acompanha(Opcoes, conta) && AvisoAtual(conta)?.Online == true)
                    espera.CancelAfter(TimeSpan.FromMinutes(5));
                bool reconectou = false;
                try { reconectou = await ciclo.ReverProcessos.Reader.ReadAsync(espera.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                if (!Acompanha(Opcoes, conta) || AvisoAtual(conta)?.Online != true) continue;

                var agora = DateTimeOffset.Now;
                bool completa = false;
                try
                {
                    bool rever = reconectou || agora >= revisar;
                    completa = await ConferirProcessosAsync(ciclo.Remoto, rever, agora, ct).ConfigureAwait(false);
                    if (rever) revisar = agora.AddHours(1);
                }
                catch (Exception) when (!ct.IsCancellationRequested) { }
                if (!completa && !avisou && Acompanha(Opcoes, conta))
                    Informar("Nem todos os acompanhamentos puderam ser conferidos. O Editor tentará novamente.");
                avisou = !completa;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    static bool Venceu(PreferenciaConversa p, DateTimeOffset agora) =>
        p.Prazo == null && p.PrazoAutomatico <= agora && p.PrazoAutomatico != p.PrazoAvisado;

    internal async Task<bool> ConferirProcessosAsync(ICorreioRemoto remoto, bool reconectou,
        DateTimeOffset agora, CancellationToken ct)
    {
        var inicial = Opcoes;
        var conta = remoto.Conta;
        var id = conta.Id;
        if (!Acompanha(inicial, id)) return true;
        var anterior = inicial.EnviosConferidos.GetValueOrDefault(id);
        var lote = await ConsultaDeEnvios.BuscarAsync(remoto, anterior, agora, ct).ConfigureAwait(false);
        var pasta = lote.Posicao.Pasta;
        var incertos = (await Entrega.PendentesAsync(id, ct).ConfigureAwait(false))
            .Where(p => p.Aceite != AceiteSmtp.Aceito).Select(p => Conversas.Id(p.Id)).ToHashSet();
        var resultados = new List<(Conversa Conversa, EsperaDeProcesso? Espera)>();
        var vistas = new HashSet<Chave>();
        var revisar = anterior?.Pasta == pasta && anterior.Validade == lote.Posicao.Validade
            ? anterior.Revisar.ToDictionary(r => r.Uid) : [];
        bool completa = true;
        // No Gmail, Todos os e-mails já contém as cópias arquivadas e os marcadores.
        var gmail = lote.Pastas.Where(p => p.Nome == pasta ||
            p.Funcao is FuncaoPasta.Entrada or FuncaoPasta.Todas).ToArray();
        bool temTodas = gmail.Any(p => p.Funcao == FuncaoPasta.Todas && p.Selecionavel);

        async Task<bool> VerificarAsync(Resumo envio, bool novo)
        {
            ct.ThrowIfCancellationRequested();
            if (vistas.Contains(envio.Chave)) return true;
            var historico = await Buscador.HistoricoAsync(remoto, envio,
                temTodas && envio.GmailThreadId != null ? gmail : lote.Pastas, ct,
                verificarTodaConversa: true).ConfigureAwait(false);
            if (historico.Parcial)
            {
                // Os prazos ativos já possuem uma fila de reconferência.
                if (novo) revisar[envio.Chave.Uid] = new(envio.Chave.Uid);
                return false;
            }
            var grupo = Conversas.Agrupar(historico.Itens, inicial.Etiquetas, envio.Chave,
                referencias: inicial.ReferenciasEtiquetas).Single(c => c.Contem(envio.Chave));
            foreach (var m in grupo.Cartoes.SelectMany(c => c.Ocorrencias))
            {
                vistas.Add(m.Chave);
                if (m.Chave.Pasta == pasta) revisar.Remove(m.Chave.Uid);
            }
            var espera = EsperaDeProcesso.Calcular(grupo, conta, inicial, pasta);
            if (espera != null)
            {
                var ultimo = grupo.Cartoes.SelectMany(c => c.Ocorrencias).First(m => m.Chave == espera.Vinculo.Referencia);
                if (incertos.Contains(Conversas.Id(ultimo.MessageId)))
                {
                    revisar[ultimo.Chave.Uid] = new(ultimo.Chave.Uid);
                    return true;
                }
                // Uma instalação nova não deve gerar uma enxurrada de avisos retroativos.
                if (anterior == null && espera.Vencimento < agora && inicial.Configurada(grupo)?.PrazoAutomatico == null)
                    return true;
            }
            // A etiqueta de analista pode chegar depois da cópia de Enviados.
            // Reconfira apenas envios sem resposta e ainda dentro do prazo.
            else if (EsperaDeProcesso.Calcular(grupo, conta, inicial with { AnalistasDosProcessos = [] }, pasta)
                is { Vinculo.Referencia: { } chave } semFiltro && semFiltro.Vencimento > agora)
                revisar[chave.Uid] = new(chave.Uid, semFiltro.Vencimento);
            resultados.Add((grupo, espera));
            return true;
        }

        // Uma falha isolada não deve obrigar a reler os outros envios, nem
        // reabrir um prazo encerrado manualmente. Guarde somente os UIDs faltantes.
        var anteriores = revisar.Values.Where(r => reconectou || r.AguardarEtiquetaAte == null ||
                r.AguardarEtiquetaAte <= agora)
            .Select(r => new Chave(id, pasta, lote.Posicao.Validade, r.Uid)).ToArray();
        var candidatos = lote.Envios.AsEnumerable();
        foreach (var chaves in anteriores.Chunk(Buscador.PorPagina))
        {
            var resumos = await remoto.AtualizarResumosAsync(chaves, ct).ConfigureAwait(false);
            foreach (var chave in chaves) revisar.Remove(chave.Uid);
            candidatos = candidatos.Concat(resumos.Where(m => chaves.Contains(m.Chave)));
        }
        foreach (var envio in candidatos.OrderByDescending(m => m.Chave.Uid))
        {
            if (vistas.Contains(envio.Chave) || !EsperaDeProcesso.Candidato(envio, conta, pasta)) continue;
            if (anterior == null && CalendarioDoCorreio.Vencimento(envio.Data) < agora) continue;
            if (incertos.Contains(Conversas.Id(envio.MessageId)))
            {
                revisar[envio.Chave.Uid] = new(envio.Chave.Uid);
                continue;
            }
            completa &= await VerificarAsync(envio, novo: true).ConfigureAwait(false);
        }
        // IDLE cobre a Entrada. Confira também respostas recebidas com o Editor fechado
        // ou movidas direto para outra pasta. Nunca avise com histórico incompleto.
        foreach (var p in inicial.Conversas)
        {
            if (p.PrazoAutomatico == null || p.Referencia is not { } chave || chave.ContaId != id ||
                vistas.Contains(chave) || !(reconectou || Venceu(p, agora))) continue;
            try
            {
                var envio = await remoto.ResumoAsync(chave, ct).ConfigureAwait(false);
                if (envio.Chave != chave || chave.Pasta != pasta || !await VerificarAsync(envio, novo: false).ConfigureAwait(false))
                    completa = false;
            }
            catch (Exception) when (!ct.IsCancellationRequested) { completa = false; }
        }

        var novos = new List<Resumo>();
        var avisar = new List<PreferenciaConversa>();
        bool mudou = false;
        ct.ThrowIfCancellationRequested();
        await AlterarAsync(atual =>
        {
            if (!Acompanha(atual, id) || !MesmoFiltro(inicial, atual, id) ||
                atual.EnviosConferidos.GetValueOrDefault(id) != anterior) return atual;
            var final = atual;
            foreach (var (grupo, espera) in resultados)
            {
                var previa = inicial.Configurada(grupo);
                // Uma resposta, remoção ou edição local durante o FETCH tem precedência.
                if (!ReferenceEquals(previa, atual.Configurada(grupo))) continue;
                if (espera == null)
                {
                    if (previa?.PrazoAutomatico == null) continue;
                    bool respondeu = grupo.Cartoes.Any(c => c.Mensagem.Data >= previa.EnvioAutomatico &&
                        EsperaDeProcesso.Resposta(conta, c.Mensagem));
                    final = final.Alterar(grupo, p => p with { PrazoAutomatico = null, Aguardando = p.Aguardando && !respondeu });
                    mudou = true;
                    continue;
                }
                if (previa?.EnvioAutomatico > espera.Envio) continue;
                if (previa?.PrazoAutomatico != espera.Vencimento || previa.Referencia != espera.Vinculo.Referencia ||
                    previa.EnvioAutomatico != espera.Envio)
                {
                    final = final.Alterar(grupo, p => p with { PrazoAutomatico = espera.Vencimento,
                        EnvioAutomatico = espera.Envio, Referencia = espera.Vinculo.Referencia });
                    novos.Add(grupo.Cartoes.SelectMany(c => c.Ocorrencias).First(m => m.Chave == espera.Vinculo.Referencia));
                    mudou = true;
                }
                if (final.Configurada(grupo) is { } vigente && Venceu(vigente, agora)) avisar.Add(vigente);
            }
            // Gravar a posição no mesmo registro dos prazos. Sem tráfego novo,
            // basta atualizar o dia de retomada uma vez por dia.
            var pendentes = revisar.Values.OrderBy(r => r.Uid).ToArray();
            if (anterior == null || anterior.Pasta != pasta || !pendentes.SequenceEqual(anterior.Revisar) ||
                anterior.Validade != lote.Posicao.Validade || anterior.UltimoUid != lote.Posicao.UltimoUid ||
                anterior.ConferidoEm.LocalDateTime.Date != agora.LocalDateTime.Date)
                final = final with { EnviosConferidos = new(final.EnviosConferidos)
                    { [id] = lote.Posicao with { Revisar = pendentes } } };
            return final;
        }, ct).ConfigureAwait(false);
        if (mudou) AcompanhamentoAlterado?.Invoke(novos);
        foreach (var p in avisar) await LembrarAsync(p, ct, agora).ConfigureAwait(false);
        return completa;
    }
}
