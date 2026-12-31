using System.Collections.ObjectModel;
using System.Text;
using Microsoft.UI.Dispatching;
using Pmvni.Agentes;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Uma análise recusada antes da partida (o motivo exato, em português): nada foi copiado nem iniciado.</summary>
internal sealed class AnaliseRecusadaException(string mensagem) : Exception(mensagem);

/// <summary>A cópia dos anexos parou no meio (disco cheio, arquivo preso): nada foi iniciado, mas as cópias já feitas ficaram em <see cref="Pasta"/>.</summary>
internal sealed class CopiaInterrompidaException(string pasta, Exception causa) : Exception(causa.Message, causa)
{
    public string Pasta { get; } = pasta;
}

/// <summary>Uma análise em andamento (desenho §12.7): pertence à janela, não à página; trocar de módulo ou de relatório não a interrompe.</summary>
public sealed class ExecucaoEmCurso
{
    const int MaximoDeLinhas = 2000;
    readonly ObservableCollection<string> linhas = [];

    internal ExecucaoEmCurso(Provedor provedor, Processo processo, RegistroExecucao registro, DateTime inicioUtc, Pecas pecas, string? texto, OrquestradorAnalise orquestrador, bool retomada,
        bool relogioProprio = false)
    {
        Provedor = provedor;
        Processo = processo;
        Registro = registro;
        InicioUtc = inicioUtc;
        // 2026-11-30: a reauditoria tem relógio próprio (começa em zero agora); antes herdava o início e o tempo ativo da análise original
        // e o monitor mostrava "2 h 06 min" para uma reauditoria de dois minutos. Ela também não grava o tempo no registro da análise.
        this.relogioProprio = relogioProprio;
        relogio = relogioProprio ? new RelogioAnalise(TimeSpan.Zero, TimeProvider.System, inicioUtc)
            : new RelogioAnalise(registro.TempoAtivoGravado, TimeProvider.System, RegistroExecucao.LerInicio(registro.Pasta) ?? inicioUtc);
        Pecas = pecas;
        Texto = texto;
        Orquestrador = orquestrador;
        Retomada = retomada;
    }

    public Provedor Provedor { get; }
    public Processo Processo { get; }
    public RegistroExecucao Registro { get; }
    /// <summary>A pasta do processo em que a análise trabalha (a do próprio processo).</summary>
    internal string PastaDeTrabalho => Processo.Pasta;
    /// <summary>O registro da execução (<c>&lt;processo&gt;\.pmvni-ai\editor\&lt;execução&gt;</c>).</summary>
    internal string RegistroDeTrabalho => Registro.Pasta;
    public DateTime InicioUtc { get; }

    readonly RelogioAnalise relogio;
    readonly bool relogioProprio;
    internal TimeSpan TempoAtivo => relogio.TempoAtivo;
    internal TimeSpan TempoDecorrido => relogio.TempoDecorrido;

    internal async Task<FimAnalise> AcompanharTempoAsync(Func<Task<FimAnalise>> executar)
    {
        using var cancelar = new CancellationTokenSource();
        var gravacao = GravarPeriodicamenteAsync(cancelar.Token);
        try { return await executar(); }
        finally
        {
            relogio.Parar();
            cancelar.Cancel();
            await gravacao;
            await Task.Run(GravarTempo);
        }
    }

    async Task GravarPeriodicamenteAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                GravarTempo();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    void GravarTempo()
    {
        if (relogioProprio) return;
        try { Registro.GravarTempoAtivo(TempoAtivo); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { RegistroErros.Gravar("analise.tempo", e); }
    }

    /// <summary>As últimas 2.000 linhas de andamento, na thread da janela.</summary>
    public IReadOnlyList<string> Linhas => linhas;

    internal ObservableCollection<string> LinhasObservaveis => linhas;

    /// <summary>A situação mais recente que a execução anunciou (etapa, rótulo e rodada).</summary>
    public SituacaoKit? Situacao { get; private set; }

    internal Task<FimAnalise>? Conclusao { get; set; }
    internal FimAnalise? ResultadoDaEntrega { get; set; }
    public Task<FimAnalise> Fim { get; internal set; } = null!;

    public Pecas Pecas { get; }
    public string? Texto { get; }
    internal OrquestradorAnalise Orquestrador { get; }

    /// <summary>A execução continua um registro anterior.</summary>
    public bool Retomada { get; }
    internal bool PausaSolicitada { get; set; }

    internal CancellationTokenSource Cancelamento { get; } = new();

    /// <summary>O editor deixou de acompanhar esta execução: o fim dela não muda nada na tela nem nos ajustes.</summary>
    internal bool Abandonada { get; set; }

    internal string? PastaAnaliseChatGpt { get; init; }
    /// <summary>2026-11-29: a execução é uma reauditoria (só a auditoria final); o relatório que estava aberto quando foi pedida.</summary>
    internal PedidoReauditoria? Reauditoria { get; init; }
    public string UltimaMensagem => Path.Combine(PastaAnaliseChatGpt ?? RegistroDeTrabalho, "ultima-mensagem.md");

    internal void Aplicar(LoteProgresso lote)
    {
        var novas = lote.Linhas;
        if (novas.Count >= MaximoDeLinhas)
        {
            linhas.Clear();
            foreach (var l in novas.Skip(novas.Count - MaximoDeLinhas)) linhas.Add(l);
        }
        else
        {
            var excesso = linhas.Count + novas.Count - MaximoDeLinhas;
            for (var i = 0; i < excesso; i++) linhas.RemoveAt(0);
            foreach (var l in novas) linhas.Add(l);
        }
        if (lote.Situacao is { } situacao)
        {
            Situacao = situacao;
            if (PrevisaoDoPlugin.EmEspera(situacao.Codigo)) relogio.EmEspera(true);
            else if (situacao.Codigo is "EM_ANDAMENTO" or "RODANDO") relogio.EmEspera(false);
        }
    }
}

/// <summary>Liga a página Novo relatório ao serviço da Tarefa 19 (desenho §12.2–§12.7): trava do processo, registro, anexos copiados para a pasta da
/// execução, <c>pedido.md</c>/<c>anexos.json</c> e a partida pelo <see cref="OrquestradorAnalise"/> (o plugin analise-chatgpt ou analise-claude). O andamento
/// chega agrupado (<see cref="ProgressoAgrupado"/>, no máximo 10 vezes por segundo) e passa à thread da janela. Nada aqui analisa: o agente instalado no
/// computador faz tudo.</summary>
internal sealed class SessaoNovoRelatorio(DispatcherQueue janela, Func<OrquestradorAnalise> orquestrador, Func<Pecas> pecas, string raizDados,
    Func<string>? rotaCodex = null)
{
    readonly List<ExecucaoEmCurso> execucoes = [];
    readonly CancellationTokenSource encerramento = new();
    volatile bool encerrada;

    /// <summary>As execuções em andamento, da mais antiga à mais nova.</summary>
    public IReadOnlyList<ExecucaoEmCurso> Execucoes => execucoes;

    /// <summary>Linhas novas ou situação nova numa execução (na thread da janela).</summary>
    public event Action<ExecucaoEmCurso>? Atualizada;

    public bool EmAndamento(string pastaProcesso) =>
        execucoes.Any(e => string.Equals(Path.GetFullPath(e.Processo.Pasta), Path.GetFullPath(pastaProcesso), StringComparison.OrdinalIgnoreCase));

    public ExecucaoEmCurso? Do(string pastaProcesso) =>
        execucoes.FirstOrDefault(e => string.Equals(Path.GetFullPath(e.Processo.Pasta), Path.GetFullPath(pastaProcesso), StringComparison.OrdinalIgnoreCase));

    internal void Remover(ExecucaoEmCurso e) => execucoes.Remove(e);

    /// <summary>Trava → registro → anexos copiados → <c>pedido.md</c>/<c>anexos.json</c> → partida. Recusa antes da partida (peça faltando, execução no processo,
    /// falha ao copiar, retomada com outro plugin): <see cref="AnaliseRecusadaException"/> ou a exceção do disco, com a trava solta e nada iniciado.</summary>
    public async Task<ExecucaoEmCurso?> AnalisarAsync(Provedor p, Processo pr, IReadOnlyList<(string Origem, DestinoAnexo Destino)> anexos, string? texto,
        string? registroAnterior = null, string? pastaQgis = null, string? pastaKit = null, string? pastaKitSessao = null,
        CancellationToken cancelarPreparo = default, IReadOnlyList<string?>? conteudosSelecionados = null)
    {
        using var preparacao = CancellationTokenSource.CreateLinkedTokenSource(encerramento.Token, cancelarPreparo);
        var ct = preparacao.Token;
        ct.ThrowIfCancellationRequested();
        var pc = pecas();
        if (FluxoNovoRelatorio.MotivoDesabilitado(p, pr, EmAndamento(pr.Pasta), pc) is { } motivo)
            throw new AnaliseRecusadaException(motivo);
        // Na retomada, null pede o original. Uma edição vazia apaga a instrução nesta rodada.
        if (registroAnterior is null && string.IsNullOrWhiteSpace(texto)) texto = null;

        var orq = orquestrador();
        var (trava, registro, arquivados) = await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var t = TravaExecucao.Tentar(pr.Pasta, p) ?? throw new AnaliseRecusadaException(FluxoNovoRelatorio.EmAndamento);
            try
            {
                var registroPlugin = registroAnterior is null ? RegistroExecucao.Criar(pr.Pasta, p, DateTime.Now)
                    : RegistroExecucao.Abrir(registroAnterior, pr.Pasta);
                try
                {
                    // Um registro do fluxo antigo (sem plugin atual) ou de outro plugin nunca é retomado.
                    if (registroAnterior is not null && OrquestradorAnalise.ProvedorDoRegistro(registroAnterior) != p)
                        throw new AnaliseRecusadaException("A retomada precisa usar o plugin original.");
                    var selecao = registroPlugin.LerAnexosCategorizados();
                    if (registroAnterior is null)
                    {
                        var trabalho = Path.Combine(registroPlugin.Pasta, "pecas-anexadas");
                        var planoLocal = Arquivamento.Planejar(trabalho, anexos, ct);
                        // Se a seleção mudou no disco depois da prévia, preserve o formulário inteiro.
                        for (var i = 0; i < planoLocal.Count; i++)
                        {
                            var item = planoLocal[i];
                            ct.ThrowIfCancellationRequested();
                            if (item.Recusa is { } motivoAnexo) throw new AnaliseRecusadaException(motivoAnexo);
                            if (conteudosSelecionados?[i] is { } esperado && item.Sha256 != esperado)
                                throw new AnaliseRecusadaException(item.AvisoAlteracao);
                            if (new FileInfo(item.Origem).Length == 0)
                                throw new AnaliseRecusadaException(Path.GetFileName(item.Origem) + " está vazio.");
                        }
                        Directory.CreateDirectory(trabalho);
                        try
                        {
                            selecao = Arquivamento.Arquivar(trabalho, planoLocal, ct);
                            ct.ThrowIfCancellationRequested();
                            if (selecao.FirstOrDefault(a => a.Tamanho == 0) is { } vazio)
                                throw new IOException(Path.GetFileName(vazio.Origem) + " ficou vazio durante a cópia.");
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            throw new CopiaInterrompidaException(trabalho, ex);
                        }
                        registroPlugin.Atualizar(o => { o["plugin"] = OrquestradorAnalise.NomeDoPlugin(p); o["area_local_solicitada"] = false; });
                        registroPlugin.GravarAnexos(selecao);
                    }
                    ct.ThrowIfCancellationRequested();
                    if (registroAnterior is not null && texto is null)
                        texto = registroPlugin.PedidoOriginal();
                    registroPlugin.GravarPedido(texto ?? "");
                    return (t, registroPlugin, selecao);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    if (registroAnterior is null) RegistrarCancelamentoDoPreparo(registroPlugin);
                    registroPlugin.Dispose();
                    throw;
                }
                catch { registroPlugin.Dispose(); throw; }
            }
            catch { t.Dispose(); throw; }   // falha antes da partida: a trava sai e nada é iniciado
        });

        if (ct.IsCancellationRequested)
        {
            // Cancelamento enquanto o resultado da cópia aguardava a fila da janela.
            try
            {
                if (registroAnterior is null) await Task.Run(() => RegistrarCancelamentoDoPreparo(registro));
            }
            finally { registro.Dispose(); trava.Dispose(); }
            throw new OperationCanceledException(ct);
        }
        // A trava pega antes de copiar os anexos passa ao orquestrador, que a segura até o fim (nunca fica um instante sem dono).
        var e = new ExecucaoEmCurso(p, pr, registro, DateTime.UtcNow, pc, texto, orq, retomada: registroAnterior is not null)
        {
            PastaAnaliseChatGpt = OrquestradorAnalise.PastaAnaliseChatGpt(raizDados, pr.Pasta, registro.Pasta, p),
        };
        var progresso = Progresso(e);
        var pedido = new PedidoExecucao(p, pr, pc, ModoAcesso.Conta, raizDados, texto, arquivados, registro)
        {
            RotaCodex = rotaCodex?.Invoke(), Retomar = registroAnterior is not null, PastaQgis = pastaQgis, PastaKit = pastaKit,
            PastaKitSessao = pastaKitSessao ?? pastaKit,
            NomeProfissional = Pmvni.Composicao.Profissional.Atual?.NomeLinha,
            CargoProfissional = Pmvni.Composicao.Profissional.Atual?.Cargo(),
        };
        e.Fim = e.AcompanharTempoAsync(() => RodarAsync(() => orq.ExecutarAsync(pedido, progresso, e.Cancelamento.Token, trava), progresso, trava));
        execucoes.Add(e);
        return e;
    }

    /// <summary>2026-11-29 (Reauditar): só a auditoria final da execução <paramref name="execucao"/>, no mesmo registro, com o perfil escolhido
    /// (vale só para ela). Recusa antes da partida (outra análise no processo, plugin ausente): <see cref="AnaliseRecusadaException"/>.</summary>
    public async Task<ExecucaoEmCurso> ReauditarAsync(ExecucaoDoRelatorio execucao, PedidoReauditoria reauditoria,
        string? pastaQgis = null, string? pastaKit = null, string? pastaKitSessao = null)
    {
        var p = reauditoria.Perfil.Provedor;
        var pr = execucao.Processo;
        var pc = pecas();
        if (FluxoNovoRelatorio.MotivoDesabilitado(p, pr, EmAndamento(pr.Pasta), pc) is { } motivo)
            throw new AnaliseRecusadaException(motivo);
        if (OrquestradorAnalise.MotivoSemReauditoria(reauditoria.Pasta) is { } semPasta)
            throw new AnaliseRecusadaException(semPasta);
        var orq = orquestrador();
        var (trava, registro, anexos) = await Task.Run(() =>
        {
            var t = TravaExecucao.Tentar(pr.Pasta, p) ?? throw new AnaliseRecusadaException(FluxoNovoRelatorio.EmAndamento);
            try
            {
                var r = RegistroExecucao.Abrir(execucao.Registro, pr.Pasta);
                try { return (t, r, r.LerAnexosCategorizados()); }
                catch { r.Dispose(); throw; }
            }
            catch { t.Dispose(); throw; }
        });
        if (encerrada)
        {
            trava.Dispose();
            registro.Dispose();
            throw new AnaliseRecusadaException("A janela foi fechada antes da partida; nada foi iniciado.");
        }
        var e = new ExecucaoEmCurso(p, pr, registro, DateTime.UtcNow, pc, null, orq, retomada: true, relogioProprio: true)
        {
            PastaAnaliseChatGpt = reauditoria.Pasta,
            Reauditoria = reauditoria,
        };
        var progresso = Progresso(e);
        var pedido = new PedidoExecucao(p, pr, pc, ModoAcesso.Conta, raizDados, null, anexos, registro)
        {
            RotaCodex = rotaCodex?.Invoke(), Retomar = true, Reauditoria = reauditoria, PastaQgis = pastaQgis, PastaKit = pastaKit,
            PastaKitSessao = pastaKitSessao ?? pastaKit,
            NomeProfissional = Pmvni.Composicao.Profissional.Atual?.NomeLinha,
            CargoProfissional = Pmvni.Composicao.Profissional.Atual?.Cargo(),
        };
        e.Fim = e.AcompanharTempoAsync(() => RodarAsync(() => orq.ExecutarAsync(pedido, progresso, e.Cancelamento.Token, trava), progresso, trava));
        execucoes.Add(e);
        return e;
    }

    ProgressoAgrupado Progresso(ExecucaoEmCurso e) => new(lote => janela.TryEnqueue(() =>
    {
        e.Aplicar(lote);
        Atualizada?.Invoke(e);
    }));

    static async Task<FimAnalise> RodarAsync(Func<Task<FimAnalise>> executar, ProgressoAgrupado progresso, IDisposable? trava)
    {
        try { return await Task.Run(executar); }
        finally
        {
            progresso.Dispose();     // entrega o que faltar antes do fim (na mesma fila da janela)
            trava?.Dispose();
        }
    }

    static void RegistrarCancelamentoDoPreparo(RegistroExecucao registro)
    {
        try { registro.Atualizar(o => { o["situacao"] = "cancelada"; o["mensagem"] = "A preparação foi cancelada antes do início da análise."; }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MensagensDeErro.ParaUsuario(e); }
    }

    /// <summary>Encerra a sessão do plugin (Codex ou Claude Code) desta execução pelo cancelamento dela. false = nada a encerrar (a execução já terminou).</summary>
    public Task<bool> CancelarAsync(ExecucaoEmCurso e)
    {
        // 2026-11-28: a conclusão descarta o CTS; um cancelamento que chega depois dela não tem mais o que encerrar.
        try { e.Cancelamento.Cancel(); }
        catch (ObjectDisposedException) { return Task.FromResult(false); }
        return Task.FromResult(true);
    }

    /// <summary>Cancela as execuções ativas e impede a partida de análises que ainda estavam copiando anexos.</summary>
    public void Encerrar()
    {
        encerrada = true;
        encerramento.Cancel();
        foreach (var e in execucoes.ToList())
            try { e.Cancelamento.Cancel(); }
            catch (ObjectDisposedException) { }
    }
}
