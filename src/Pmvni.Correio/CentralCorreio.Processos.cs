namespace Pmvni.Correio;

public sealed partial class CentralCorreio
{
    public event Action<IReadOnlyList<Resumo>>? AcompanhamentoAlterado;

    // Cada conversa pode exigir várias pesquisas IMAP. Compartilhe a conexão
    // com a Entrada e publique resultados à medida que ficam disponíveis.
    const int ConversasPorEtapa = 4;
    public bool ConferindoHistorico
    {
        get
        {
            var p = Opcoes;
            return p.Contas.Any(c => Acompanha(p, c.Id) && p.EnviosConferidos.GetValueOrDefault(c.Id)?.Continuar != false);
        }
    }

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
        var ampliadas = depois.AnalistasDosProcessos.Except(antes.AnalistasDosProcessos)
            .Select(e => e.ContaId).ToHashSet();
        if (alteradas.Count == 0 && ampliadas.Count == 0) return depois;
        return depois with
        {
            // As dispensas pertencem à geração da pasta, não ao filtro da vez.
            EnviosConferidos = depois.EnviosConferidos.Where(p => !alteradas.Contains(p.Key) || p.Value.Encerrados.Length > 0)
                .ToDictionary(p => p.Key, p => alteradas.Contains(p.Key)
                    ? new PosicaoEnvios(p.Value.Pasta, p.Value.Validade, 0, default) { Encerrados = p.Value.Encerrados }
                    : ampliadas.Contains(p.Key) ? p.Value with { AntesUid = null } : p.Value),
            Conversas = depois.Conversas.Select(p => p.PrazoAutomatico != null &&
                p.Referencia is { } r && alteradas.Contains(r.ContaId) ?
                p with { PrazoAutomatico = null, EnvioAutomatico = null, IdentidadeEnvio = null,
                    EnvioNaoLocalizado = false, PrazoAvisado = p.Prazo == null ? null : p.PrazoAvisado }
                : p).Where(p => p.Manter).ToArray()
        };
    }

    async Task MonitorarProcessosAsync(CicloConta ciclo, CancellationToken ct)
    {
        var conta = ciclo.Remoto.Conta.Id;
        var revisar = DateTimeOffset.MinValue;
        bool avisou = false, avancou = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                using var espera = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (Acompanha(Opcoes, conta) && AvisoAtual(conta)?.Online == true)
                    espera.CancelAfter(avancou && Opcoes.EnviosConferidos.GetValueOrDefault(conta)?.Continuar == true
                        ? TimeSpan.FromSeconds(2) : TimeSpan.FromMinutes(5));
                bool reconectou = false;
                try { reconectou = await ciclo.ReverProcessos.Reader.ReadAsync(espera.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                if (!Acompanha(Opcoes, conta) || AvisoAtual(conta)?.Online != true) continue;

                var agora = DateTimeOffset.Now;
                bool completa = false;
                var inicio = Opcoes.EnviosConferidos.GetValueOrDefault(conta);
                try
                {
                    bool rever = reconectou || agora >= revisar;
                    completa = await ConferirProcessosAsync(ciclo.Remoto, rever, agora, ct).ConfigureAwait(false);
                    if (rever) revisar = agora.AddHours(1);
                }
                catch (Exception) when (!ct.IsCancellationRequested) { }
                avancou = inicio != Opcoes.EnviosConferidos.GetValueOrDefault(conta);
                if (!completa && !avisou && Acompanha(Opcoes, conta))
                    Informar("Nem todos os acompanhamentos puderam ser conferidos. O Editor tentará novamente.");
                avisou = !completa;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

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
        var posicao = anterior?.Pasta == pasta && anterior.Validade == lote.Posicao.Validade ? anterior : lote.Posicao;
        var revisar = posicao.Revisar.ToDictionary(r => r.Uid);
        var encerrados = posicao.Encerrados.ToHashSet();
        var antes = posicao.AntesUid;
        var ultimoRevisto = posicao.UltimoRevisto;
        uint ultimoUid = lote.Posicao.UltimoUid;
        // Um envio novo pode entrar durante a varredura, inclusive uma cópia
        // com data antiga. A consulta incremental já cobriu esse intervalo.
        if (antes == null && posicao.UltimoUid > 0 && ultimoUid > posicao.UltimoUid)
            antes = posicao.UltimoUid + 1;
        // Não dispare lembretes em massa ao recuperar o passado. O início é
        // persistido para que um prazo vencido durante uma desconexão ainda avise.
        var inicio = posicao.InicioHistorico ?? (posicao.ConferidoEm == default ? agora : posicao.ConferidoEm);
        bool Venceu(PreferenciaConversa p) => p.Prazo == null && p.PrazoAutomatico >= inicio &&
            p.PrazoAutomatico <= agora && p.PrazoAutomatico != p.PrazoAvisado;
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
                // Examinar um envio antigo pode revelar outro, mais recente, já
                // encerrado manualmente durante uma etapa anterior da varredura.
                if (encerrados.Contains(ultimo.Chave.Uid)) return true;
                if (incertos.Contains(Conversas.Id(ultimo.MessageId)))
                {
                    revisar[envio.Chave.Uid] = new(envio.Chave.Uid);
                    return true;
                }
            }
            // A etiqueta de analista pode chegar depois da cópia de Enviados.
            // Reconfira apenas envios sem resposta e ainda dentro do prazo.
            else if (EsperaDeProcesso.Calcular(grupo, conta, inicial with { AnalistasDosProcessos = [] }, pasta)
                is { } semFiltro && semFiltro.Vencimento > agora)
                revisar[envio.Chave.Uid] = new(envio.Chave.Uid, semFiltro.Vencimento);
            resultados.Add((grupo, espera));
            return true;
        }

        // Uma falha isolada não deve obrigar a reler os outros envios, nem
        // reabrir um prazo encerrado manualmente. Guarde somente os UIDs faltantes.
        foreach (var r in posicao.Revisar)
            if (!r.Pendente && (reconectou || r.AguardarEtiquetaAte <= agora ||
                r.AguardarEtiquetaAte == null && !posicao.Continuar))
                revisar[r.Uid] = r with { Pendente = true };
        var anteriores = revisar.Values.Where(r => r.Pendente).OrderByDescending(r => r.Uid)
            .Take(ConversasPorEtapa)
            .Select(r => new Chave(id, pasta, lote.Posicao.Validade, r.Uid)).ToArray();
        var candidatos = lote.Envios.AsEnumerable();
        if (anteriores.Length > 0)
        {
            var resumos = await remoto.AtualizarResumosAsync(anteriores, ct).ConfigureAwait(false);
            foreach (var chave in anteriores)
            {
                if (remoto is not Transporte.CorreioMailKit && !resumos.Any(m => m.Chave == chave))
                {
                    // Um FETCH com OK pode omitir uma mensagem existente. Só uma
                    // busca vazia nesse UID e nessa geração confirma a exclusão.
                    var busca = await remoto.BuscarAsync(pasta, new() { UidMinimo = chave.Uid },
                        chave.Uid == uint.MaxValue ? null : chave.Uid + 1, 1, ct).ConfigureAwait(false);
                    if (busca.UidValidity != chave.UidValidity || busca.HaMais || busca.Itens.Count != 0)
                    {
                        completa = false;
                        continue;
                    }
                }
                revisar.Remove(chave.Uid);
            }
            candidatos = candidatos.Concat(resumos.Where(m => anteriores.Contains(m.Chave)));
        }
        int orcamento = ConversasPorEtapa;
        async Task ExaminarAsync(Resumo envio)
        {
            if (vistas.Contains(envio.Chave) || encerrados.Contains(envio.Chave.Uid) ||
                !EsperaDeProcesso.Candidato(envio, conta, pasta, inicial)) return;
            if (orcamento == 0)
            {
                revisar[envio.Chave.Uid] = new(envio.Chave.Uid, Pendente: true);
                return;
            }
            if (incertos.Contains(Conversas.Id(envio.MessageId)))
            {
                revisar[envio.Chave.Uid] = new(envio.Chave.Uid);
                return;
            }
            orcamento--;
            completa &= await VerificarAsync(envio, novo: true).ConfigureAwait(false);
        }
        foreach (var envio in candidatos.OrderByDescending(m => m.Chave.Uid))
            await ExaminarAsync(envio).ConfigureAwait(false);

        // O cursor regressivo só avança até o último UID examinado. Os envios
        // novos continuam a usar UltimoUid, mesmo no meio de uma pasta grande.
        var ativos = inicial.Conversas.Where(p => p.PrazoAutomatico != null && p.Referencia?.ContaId == id).ToArray();
        if (antes != 0 && orcamento > 0)
        {
            try
            {
                var anterioresDaPasta = await lote.AnterioresAsync(remoto, antes, ct).ConfigureAwait(false);
                var monitorados = ativos.Select(p => p.Referencia!.Value).ToHashSet();
                int lidos = 0;
                foreach (var envio in anterioresDaPasta.Itens)
                {
                    if (!revisar.ContainsKey(envio.Chave.Uid) && !monitorados.Contains(envio.Chave))
                        await ExaminarAsync(envio).ConfigureAwait(false);
                    antes = envio.Chave.Uid;
                    ultimoUid = Math.Max(ultimoUid, envio.Chave.Uid);
                    lidos++;
                    if (orcamento == 0) break;
                }
                if (!anterioresDaPasta.HaMais && lidos == anterioresDaPasta.Itens.Count) antes = 0;
            }
            catch (Exception) when (!ct.IsCancellationRequested) { completa = false; }
        }
        // IDLE cobre a Entrada. Confira também respostas recebidas com o Editor fechado
        // ou movidas direto para outra pasta. Nunca avise com histórico incompleto.
        // Distribua a revisão dos prazos antigos em rodízio, sem repassar toda
        // a pasta a cada conexão. Os lembretes devidos têm prioridade.
        bool MesmaGeracao(PreferenciaConversa p) => p.Referencia is { } r &&
            r.Pasta == pasta && r.UidValidity == lote.Posicao.Validade;
        var antigos = ativos.Where(p => MesmaGeracao(p) && !Venceu(p) && !vistas.Contains(p.Referencia!.Value))
            .OrderBy(p => p.Referencia!.Value.Uid <= ultimoRevisto).ThenBy(p => p.Referencia!.Value.Uid)
            .Take(ConversasPorEtapa);
        foreach (var p in ativos.Where(p => MesmaGeracao(p) && Venceu(p))
            .Concat(reconectou || !posicao.Continuar ? antigos : []))
        {
            if (p.Referencia is not { } chave || vistas.Contains(chave)) continue;
            if (!Venceu(p)) ultimoRevisto = chave.Uid;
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
        bool mudou = false, perdeuReferencia = false;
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
                if (previa?.PrazoAutomatico != null && !MesmaGeracao(previa))
                {
                    // Durante a nova varredura, uma referência em comum não
                    // basta para migrar um prazo nem para dar baixa por resposta.
                    var correspondentes = grupo.Cartoes.SelectMany(c => c.Ocorrencias)
                        .Where(m => m.Chave.Pasta == pasta && m.Chave.UidValidity == lote.Posicao.Validade &&
                            m.Data == previa.EnvioAutomatico && (previa.IdentidadeEnvio is { } identidade
                                ? Conversas.Impressao(m) == identidade
                                : previa.Vinculos?.Contains(Conversas.Id(m.MessageId)) == true &&
                                    grupo.IdsAmbiguos?.Contains(Conversas.Id(m.MessageId)) != true));
                    if (correspondentes.Take(2).Count() != 1) continue;
                }
                if (espera == null)
                {
                    if (previa?.PrazoAutomatico == null) continue;
                    bool respondeu = grupo.Cartoes.Any(c => c.Mensagem.Data >= previa.EnvioAutomatico &&
                        EsperaDeProcesso.Resposta(conta, c, pasta, inicial));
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
                if (final.Configurada(grupo) is { } vigente && Venceu(vigente)) avisar.Add(vigente);
            }
            // Gravar a posição no mesmo registro dos prazos. Sem tráfego novo,
            // basta atualizar o dia de retomada uma vez por dia.
            var pendentes = revisar.Values.OrderBy(r => r.Uid).ToArray();
            var proxima = posicao with { AntesUid = antes, UltimoUid = ultimoUid, UltimoRevisto = ultimoRevisto,
                InicioHistorico = inicio, Revisar = pendentes.SequenceEqual(posicao.Revisar) ? posicao.Revisar : pendentes };
            if (!proxima.Continuar && completa)
            {
                var semOrigem = final.Conversas.Where(p => p.PrazoAutomatico != null && p.Referencia?.ContaId == id &&
                    !MesmaGeracao(p) && !p.EnvioNaoLocalizado).ToHashSet();
                if (semOrigem.Count != 0)
                {
                    final = final with { Conversas = final.Conversas.Select(p => semOrigem.Contains(p)
                        ? p with { EnvioNaoLocalizado = true } : p).ToArray() };
                    perdeuReferencia = mudou = true;
                }
            }
            if ((anterior?.Continuar ?? true) != proxima.Continuar) mudou = true;
            if (proxima != anterior || anterior.ConferidoEm.LocalDateTime.Date != agora.LocalDateTime.Date)
                final = final with { EnviosConferidos = new(final.EnviosConferidos)
                    { [id] = proxima with { ConferidoEm = agora } } };
            return final;
        }, ct).ConfigureAwait(false);
        if (perdeuReferencia)
            Informar($"A pasta de enviados de {conta.Endereco} mudou. Há prazos preservados sem envio localizado. Confira Acompanhar.");
        if (mudou) AcompanhamentoAlterado?.Invoke(novos);
        foreach (var p in avisar) await LembrarAsync(p, ct, agora).ConfigureAwait(false);
        return completa;
    }
}
