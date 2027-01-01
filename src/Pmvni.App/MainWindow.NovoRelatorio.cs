using System.Globalization;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Pmvni.App;

/// <summary>Uma linha da lista de anexos. O nome e o detalhe acompanham o arquivo no modelo reciclado pelo WinUI.</summary>
public sealed class AnexoNovo(string origem, long tamanho, DestinoAnexo destino, ArquivoExtraido? extracao = null)
{
    public string Origem { get; } = origem;
    internal ArquivoExtraido? Extracao { get; } = extracao;
    public string? Compactado => Extracao?.Compactado;
    public string? Interno => Extracao?.Interno;
    public string OrigemDaSelecao { get; init; } = origem;
    public string? Sha256Selecao { get; init; }
    public string Nome { get; } = Path.GetFileName(origem);
    public long Tamanho { get; } = tamanho;
    public DestinoAnexo Destino { get; set; } = destino;
    /// <summary>O usuário escolheu o destino (trocar de processo não o muda).</summary>
    public bool Escolhido { get; set; }

    public string AcaoRemover => "Remover " + Nome + " da lista";
    public string Detalhe
    {
        get
        {
            var detalhe = ListasPastas.TextoDoTamanho(Tamanho);
            if (Compactado is null) return detalhe;
            detalhe = Path.GetFileName(Compactado) + " · " + detalhe;
            if (Interno is { } dentro && dentro.Contains('/'))
                detalhe = "pasta " + dentro[..dentro.LastIndexOf('/')].Replace("/", " › ") + " · " + detalhe;
            return detalhe;
        }
    }
}

/// <summary>Novo relatório pelos agentes locais (Tarefa 20; desenho §12.2–§12.7, §12.11): "Novo relatório" na faixa de Relatórios e de Processos abre a página
/// Novo relatório no lugar das folhas (processo, anexos por botão ou arrastando, pedido, "Analisar com o ChatGPT"/"Analisar com o Claude"), o aviso único por
/// provedor, a vista da execução (andamento, cancelar, registro), as execuções em segundo plano (pertencem à janela; o título mostra a mais antiga), o fechamento
/// com análises e a retomada do Claude na abertura. O editor só inicia o agente do computador e importa o relatório que o kit declara. Analisar entra na fila de
/// comandos só até a partida: a análise em andamento nunca prende a fila.</summary>
public sealed partial class MainWindow
{
    /// <summary>Um relatório da IA que ainda não foi importado: a análise do Claude que terminou com o editor fechado (sem <see cref="Documento"/>: procurado no
    /// <c>delivery.json</c>) ou uma importação que falhou ou foi cancelada (com o documento já localizado). Sai da lista só depois de importado.</summary>
    internal sealed record ImportacaoPendente(Provedor Provedor, Processo Processo, string Registro, string? Documento, string? Pdf,
        bool ParaRevisao = false);
    sealed record AcaoEntrega(ImportacaoPendente Pendente, bool Corrigir);

    SessaoNovoRelatorio sessaoNR = null!;
    bool novoRelatorioAberto, partindoNR, preenchendoNR;
    ExecucaoEmCurso? execucaoMostrada, ultimoResultadoNR;
    bool retomadaNoAviso;
    IReadOnlyList<Processo> processosNR = [];
    Processo? processoNR;
    readonly PedidosDoFormulario pedidosNR = new();
    bool preenchendoPedidoNR;
    void MostrarPedidoDoProcesso(string? pasta)
    {
        preenchendoPedidoNR = true;
        try { PedidoTexto = pedidosNR.Texto(pasta, ajustes.PedidoPadrao); }
        finally { preenchendoPedidoNR = false; }
    }
    List<AnexoNovo> anexosNR = [];
    readonly Dictionary<string, List<AnexoNovo>> rascunhosAnexos = new(StringComparer.OrdinalIgnoreCase);
    bool importandoAnexos, iniciandoAnalise;
    int carregamentosProcessosNR, leiturasDestinoNR;
    bool SelecaoProcessoBloqueada => importandoAnexos || iniciandoAnalise || partindoNR || operacaoGeminiWeb is not null || carregamentosProcessosNR > 0;
    bool FormularioOcupado => SelecaoProcessoBloqueada || leiturasDestinoNR > 0;
    readonly List<string> recusasNR = [];
    /// <summary>A pasta temporária desta janela onde os compactados anexados são abertos (apagada ao fechar; sobras de mais de 1 dia, ao abrir outro).</summary>
    Compactados.Sessao? sessaoCompactadosNR;
    readonly List<ImportacaoPendente> importacoesPendentes = [];
    Task tarefaListaNR = Task.CompletedTask;
    DispatcherQueueTimer relogioAnalise = null!;
    /// <summary>Estados da pílula da análise no cabeçalho (redesign 2026-11-17). Inativa = sem análise (a pílula some).</summary>
    internal enum EstadoPilulaAnalise { Inativa, EmAndamento, Concluida, Pausada, Erro, ConferenciaPendente }
    EstadoPilulaAnalise estadoPilula;
    /// <summary>O fim mais recente, mostrado na pílula até o usuário clicar nela ou outra análise começar (a concluída sai sozinha).</summary>
    (EstadoPilulaAnalise Estado, string Detalhe, string? Mensagem, string Titulo)? fimNaPilula;
    DispatcherQueueTimer? relogioFimPilula;

    PaginaNovoRelatorio NR => PaginaDeNovoRelatorio;

    // ---------- acessores ----------
    internal PaginaNovoRelatorio NovoRelatorio => PaginaDeNovoRelatorio;
    internal bool PaginaNovoRelatorioVisivel => novoRelatorioCriado?.Visibility == Visibility.Visible;
    /// <summary>Quem inicia os agentes (o roteiro põe o cenário do agente falso e intervalos curtos).</summary>
    internal OrquestradorAnalise Orquestrador { get; set; } = new();

    Button BotaoDoProvedor(Provedor p) => p switch
    {
        Provedor.ChatGpt => NR.BotaoChatGpt, Provedor.Claude => NR.BotaoClaude, Provedor.Antigravity => NR.BotaoAntigravity, _ => throw new ArgumentOutOfRangeException(nameof(p)),
    };


    /// <summary>Retomar uma execução gravada pelo fluxo antigo de análise (o plugin "analise" do kit anterior) é recusado com esta mensagem; o registro
    /// continua no histórico e, se houver relatório, ele abre.</summary>
    internal const string RetomadaLegada = OrquestradorAnalise.RetomadaDoFluxoAntigo;

    async Task<ExecucaoEmCurso?> AnalisarComPerfilAsync(Provedor p, Processo processo, IReadOnlyList<(string Origem, DestinoAnexo Destino)> anexos, string? texto, IReadOnlyList<AnexoNovo>? enviados, string? registroAnterior = null)
    {
        if (registroAnterior is not null && OrquestradorAnalise.ProvedorDoRegistro(registroAnterior) != p)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Análise indisponível", RetomadaLegada);
            return null;
        }
        if (registroAnterior is not null)
        {
            var anterior = await Task.Run(() => AnaliseHistorica.Ler(processo, registroAnterior));
            if (anterior is null || anterior.Situacao == "descartada")
            {
                MostrarMensagem(InfoBarSeverity.Informational, "Retomada indisponível",
                    anterior is null ? "Não foi possível conferir o registro da análise." : "Esta análise foi descartada.");
                return null;
            }
        }
        return await PartirAsync(async ct => await sessaoNR.AnalisarAsync(p, processo, anexos, texto,
            registroAnterior: registroAnterior, pastaQgis: await ajustes.ResolverPastaQgisAnaliseAsync(), pastaKit: ajustes.PastaKit,
            pastaKitSessao: ajustes.PastaKitEfetiva, cancelarPreparo: ct,
            conteudosSelecionados: enviados?.Select(a => a.Sha256Selecao).ToArray()), enviados);
    }

    internal string PedidoTexto
    {
        get => NR.CaixaPedido.Text;
        set => NR.CaixaPedido.Text = value;
    }

    internal Task AguardarNovoRelatorioAsync() => tarefaListaNR;

    // A janela recebe comandos e acompanha execuções e retomadas mesmo sem abrir o formulário.
    void IniciarSessaoNovoRelatorio()
    {
        sessaoNR = new SessaoNovoRelatorio(DispatcherQueue.GetForCurrentThread(), () => Orquestrador, () => pecasAgentes, PastaDados.Raiz, () => ajustes.RotaCodex);
        sessaoNR.Atualizada += e => { if (ReferenceEquals(e, execucaoMostrada)) RenderizarExecucao(e); };
        manipuladores[ComandosApp.RelatoriosNovo] = async () => await AbrirNovoRelatorioNaVezAsync();
        IniciarIndicadorAnalise();
    }

    void IniciarNovoRelatorio()
    {
        var n = NR;
        n.EvidenciasSolicitadas += (_, _) => AbrirEvidenciasDoMonitor();
        n.ParcelaSolicitada += (evidencia, recorte) =>
        {
            if (execucaoMostrada is { } e) ExibirEvidenciaDaParcela(e.Processo.Pasta, e.Registro.Pasta, evidencia, recorte);
        };
        n.CaixaFiltro.TextChanged += (_, e) =>
        {
            if (SelecaoProcessoBloqueada) return;
            var digitando = e.Reason == AutoSuggestionBoxTextChangeReason.UserInput;
            PreencherProcessosNR(processoNR, digitando);
            n.CaixaFiltro.IsSuggestionListOpen = digitando
                && n.CaixaFiltro.ItemsSource is SugestaoProcesso[] { Length: > 0 } && n.CaixaFiltro.Text.Trim().Length > 0;
        };
        n.CaixaFiltro.QuerySubmitted += async (_, e) =>
        {
            if (!SelecaoProcessoBloqueada && e.ChosenSuggestion is SugestaoProcesso selecionada && Mesmo(selecionada.Processo) is { } p)
                await TentarAsync(() => EscolherProcessoNovoRelatorioAsync(p));
        };
        n.CaixaProcesso.SelectionChanged += (_, _) =>
        {
            if (!preenchendoNR && !SelecaoProcessoBloqueada && n.CaixaProcesso.SelectedItem is ComboBoxItem { Tag: Processo p })
                _ = TentarAsync(() => EscolherProcessoNovoRelatorioAsync(p));
        };
        n.BotaoCriarProcesso.Click += async (_, _) => await DuranteCargaDeProcessosNRAsync(() => NaFilaAsync(() => TentarAsync(CriarProcessoNaVezAsync)));
        MontarCategoriasDeAnexos();
        n.CaixaPedido.BeforeTextChanging += (_, e) =>
        {
            if (!preenchendoPedidoNR) pedidosNR.Editar(processoNR?.Pasta, e.NewText);
        };
        n.BotaoChatGpt.Click += async (_, _) => await AnalisarAsync(Provedor.ChatGpt);
        n.BotaoClaude.Click += async (_, _) => await AnalisarAsync(Provedor.Claude);
        n.BotaoAntigravity.Click += async (_, _) => await AnalisarAsync(Provedor.Antigravity);
        IniciarGeminiWebNoRelatorio();
        n.BotaoVoltarRelatorio.Click += (_, _) => FecharPaginaNovoRelatorio();
        n.BotaoExecucoes.Click += (_, _) => { if (sessaoNR.Execucoes.FirstOrDefault(e => !e.Abandonada) is { } e) MostrarExecucaoNR(e); };
        n.BotaoNovaAnalise.Click += (_, _) => MostrarFormularioNR();
        n.BotaoPausarAnalise.Click += async (_, _) =>
        {
            if (execucaoMostrada is not { } e || e.PausaSolicitada) return;
            await TentarAsync(async () =>
            {
                e.PausaSolicitada = true;
                try
                {
                    if (await sessaoNR.CancelarAsync(e)) return;
                    MostrarMensagem(InfoBarSeverity.Warning, "A pausa não foi confirmada", "O controlador pode já ter terminado a execução.");
                }
                catch { e.PausaSolicitada = false; throw; }
                e.PausaSolicitada = false;
            });
        };
        n.BotaoCancelarAnalise.Click += async (_, _) => { if (execucaoMostrada is { } e) await TentarAsync(async () => await CancelarAnaliseAsync(e)); };
        n.BotaoHistoricoMonitor.Click += async (_, _) => await TentarAsync(() => ConsultarMonitorSalvoAsync(null));
        n.BotaoEvidenciasPdf.Click += (_, _) => AbrirEvidenciasDoMonitor();
        n.LinkEvidenciasPdf.Click += (_, _) => AbrirEvidenciasDoMonitor();
        n.BotaoMostrarRegistro.Click += (_, _) => { if (execucaoMostrada is { } e) AberturaExterna.MostrarNoExplorador(e.RegistroDeTrabalho); };
        n.BotaoMostrarRegistroResultado.Click += (_, _) => { if (ultimoResultadoNR is { } e) AberturaExterna.MostrarNoExplorador(e.RegistroDeTrabalho); };
        n.BotaoDescartar.Click += async (_, _) =>
        {
            n.BotaoDescartar.IsEnabled = false;
            try { await TentarAsync(EscolherDescarteAsync); }
            finally { if (!fechada) n.BotaoDescartar.IsEnabled = true; }
        };
        n.BotaoContinuar.Click += async (_, _) => await TentarAsync(async () => await EscolherContinuacaoAsync());
        // 3.5.1: Retomar e Descartar análise sobem para a faixa de opções, ao lado do "Novo relatório" (pedido do usuário).
        // Na faixa elas têm o visual comum dos comandos: o verde ali é só o primário (Novo relatório).
        var acoesRetomada = n.DestacarAcoesRetomada();
        foreach (var b in new[] { n.BotaoContinuar, n.BotaoDescartar }) FaixaDeOpcoes.ComoComandoDaFaixa(b);
        Faixa.VagaExtra.Content = acoesRetomada;
        n.BotaoImportarPendente.Click += async (_, _) => await TentarAsync(() => ResolverEntregaPendenteAsync(n.BotaoImportarPendente.Tag as AcaoEntrega));
        n.DetalhesSelecionados += async (_, _) =>
        {
            if (execucaoMostrada is { Provedor: Provedor.ChatGpt } e) await MostrarUltimaMensagemAsync(e);
        };
        AtualizarBotoesNR();
    }

    void IniciarIndicadorAnalise()
    {
        BotaoAnalise.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(async () =>
        {
            if (estadoPilula is EstadoPilulaAnalise.Concluida or EstadoPilulaAnalise.ConferenciaPendente or EstadoPilulaAnalise.Pausada or EstadoPilulaAnalise.Erro)
            {
                // A análise já terminou: a pílula sai; pausada ou com erro, abre o Novo relatório, onde estão o motivo e "Continuar a análise".
                var estado = estadoPilula;
                fimNaPilula = null;
                AtualizarTituloAnalise();
                if (estado is EstadoPilulaAnalise.Pausada or EstadoPilulaAnalise.Erro) await AbrirNovoRelatorioNaVezAsync();
                return;
            }
            if (sessaoNR.Execucoes.FirstOrDefault(e => !e.Abandonada) is not { } e) return;
            if (!await AbrirNovoRelatorioNaVezAsync()) return;
            MostrarExecucaoNR(e);
        }));
        Dicas.Aplicar(BotaoAnalise, "Análise em andamento", "Abre a tela que acompanha a análise que a IA está fazendo agora.");

        relogioAnalise = DispatcherQueue.GetForCurrentThread().CreateTimer();
        relogioAnalise.Interval = TimeSpan.FromSeconds(1);
        relogioAnalise.IsRepeating = true;
        relogioAnalise.Tick += (_, _) =>
        {
            var monitorVisivel = PaginaNovoRelatorioVisivel && NR.VistaDaExecucao;
            if ((!janelaAtiva && !monitorVisivel) || !AppWindow.IsVisible ||
                AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized }) return;
            AtualizarTituloAnalise();
            if (monitorVisivel && execucaoMostrada is { Fim.IsCompleted: false } e)
            {
                AtualizarRelogioDaExecucao(e);
                _ = AtualizarAchadosAsync(e);
            }
        };
    }

    // ---------- abrir e fechar a página ----------

    /// <summary>"Novo relatório" (o caminho do comando, com a origem do módulo atual): na fila de comandos.</summary>
    internal Task<bool> NovoRelatorioAsync() => NaFilaAsync(AbrirNovoRelatorioNaVezAsync);

    async Task<bool> AbrirNovoRelatorioNaVezAsync()
    {
        var origem = moduloAtual;
        var selecionado = origem == Modulo.Processos ? processoEscolhido : null;
        var aberto = origem == Modulo.Relatorios ? sessao?.Caminho : null;
        if (moduloAtual != Modulo.Relatorios) await MudarModuloAsync(Modulo.Relatorios);
        if (moduloAtual != Modulo.Relatorios) return false;
        OcultarProjetosImap();
        novoRelatorioAberto = true;
        AtualizarPaginasDeRelatorios();
        RegistrarPaginaVisitada();
        AtualizarComandos();
        // Ao voltar, mantenha o destino da importação e o acesso ao botão de cancelamento.
        if (importandoAnexos)
        {
            MostrarFormularioNR();
            MostrarMensagem(InfoBarSeverity.Informational, "Importação em andamento", "Aguarde a importação dos anexos antes de trocar de processo.");
            return true;
        }
        // Com execução em andamento, a página abre na vista dela (a do processo sugerido, se houver; senão a mais antiga).
        var emCurso = sessaoNR.Execucoes.Where(e => !e.Abandonada).ToList();
        if (execucaoMostrada is null && emCurso.Count > 0) MostrarExecucaoNR(emCurso[0]);
        else if (execucaoMostrada is null) NR.MostrarExecucao(false);
        // Ajustes › Inteligência artificial › Pedido padrão: o texto que já vem na caixa (só se ela estiver vazia; nada digitado se perde).
        MostrarPedidoDoProcesso(processoNR?.Pasta);
        tarefaListaNR = DuranteCargaDeProcessosNRAsync(() => CarregarProcessosNRAsync(origem, selecionado, aberto));
        await tarefaListaNR;
        await LerPecasAsync();
        AtualizarBotoesNR();
        return true;
    }

    void FecharPaginaNovoRelatorio()
    {
        if (!FolhasOcultas) return;
        OcultarProjetosImap();
        novoRelatorioAberto = false;
        AtualizarPaginasDeRelatorios();
        RegistrarPaginaVisitada();
        AtualizarComandos();
    }

    /// <summary>Exibe apenas uma página de Relatórios, mantendo as demais em memória.</summary>
    void AtualizarPaginasDeRelatorios()
    {
        if (fechada) return;
        var relatorios = moduloAtual == Modulo.Relatorios;
        if (!relatorios) OcultarProjetosImap();
        R.Visibility = NaTelaDasFolhas ? Visibility.Visible : Visibility.Collapsed;
        SincronizarRelogioRevisao();
        if (relatorios && novoRelatorioAberto && !projetosImapAbertos) NR.Visibility = Visibility.Visible;
        else if (novoRelatorioCriado is { } pagina) pagina.Visibility = Visibility.Collapsed;
        if (projetosImapCriados is { } projetos) projetos.Visibility = projetosImapAbertos ? Visibility.Visible : Visibility.Collapsed;
        AtualizarMolduraDasPaginas();
    }

    void AtualizarComandosNovoRelatorio()
    {
        Faixa.Habilitar(ComandosApp.RelatoriosNovo, visualizacaoDisponivel);
        if (fechada || novoRelatorioCriado is not { } pagina) return;
        pagina.BotaoExecucoes.Visibility = sessaoNR?.Execucoes.Any(e => !e.Abandonada) == true ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------- processo ----------

    async Task DuranteCargaDeProcessosNRAsync(Func<Task> carregar)
    {
        carregamentosProcessosNR++;
        try
        {
            AtualizarBotoesNR();
            await carregar();
        }
        finally
        {
            carregamentosProcessosNR--;
            AtualizarBotoesNR();
        }
    }

    async Task CarregarProcessosNRAsync(Modulo origem, Processo? selecionado, string? aberto)
    {
        var raiz = ajustes.PastaProcessosEfetiva;
        IReadOnlyList<Processo> lista;
        try { lista = await Task.Run(() => Directory.Exists(raiz) ? Processos.Listar(raiz, CancellationToken.None).Itens : (IReadOnlyList<Processo>)[]); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Não foi possível ler a pasta de processos", Erro(e));
            lista = [];
        }
        if (fechada) return;
        processosNR = lista;
        var sugerido = FluxoNovoRelatorio.Sugerir(origem, selecionado, aberto, lista);
        // Se a pasta indicada por Processos sumiu, não reutilize o rascunho de outra pasta.
        var escolher = Mesmo(sugerido ?? processoNR);
        PreencherProcessosNR(escolher);
        await EscolherProcessoNovoRelatorioAsync(escolher);
        if (fechada) return;
        if (lista.Count == 0)
            MostrarMensagem(InfoBarSeverity.Informational, "Nenhum processo", "Nenhum processo foi encontrado na pasta de processos (" + raiz + "). Use Criar processo….");
        else if (sugerido is not null && escolher is null)
            MostrarMensagem(InfoBarSeverity.Warning, "Processo indisponível", "O processo selecionado não está mais na lista. Escolha o processo novamente.");
    }

    /// <summary>O processo da lista lida com a mesma pasta (a lista de Processos é de outra leitura).</summary>
    Processo? Mesmo(Processo? p) =>
        p is null ? null : processosNR.FirstOrDefault(x => string.Equals(Path.GetFullPath(x.Pasta), Path.GetFullPath(p.Pasta), StringComparison.OrdinalIgnoreCase));

    void PreencherProcessosNR(Processo? escolher, bool digitando = false)
    {
        if (fechada) return;
        var n = NR;
        // 1.0.0: filtro por número, ano e requerente (Processos.Filtrar), com o resultado à vista. O processo escolhido fica sempre na lista,
        // mesmo fora do filtro (marcado), porque o Analisar parte para ele; limpar o filtro devolve a lista inteira.
        var (itens, unico, texto) = ListasPastas.FiltrarNovoRelatorio(processosNR, n.CaixaFiltro.Text, escolher);
        n.CaixaFiltro.ItemsSource = itens.Where(i => !i.ForaDoFiltro)
            .Select(i => new SugestaoProcesso(i.Processo)).ToArray();
        n.TextoFiltroProcessos.Text = texto;
        n.TextoFiltroProcessos.Visibility = texto.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        preenchendoNR = true;
        try
        {
            n.CaixaProcesso.Items.Clear();
            foreach (var (processo, fora) in itens)
                n.CaixaProcesso.Items.Add(new ComboBoxItem
                {
                    Content = (ListasPastas.NumeroDoProcesso(processo) is { } num ? num + " · " + (processo.Requerente ?? processo.NomePasta) : processo.NomePasta)
                        + (fora ? "  (escolhido)" : ""),
                    Tag = processo,
                });
            n.CaixaProcesso.SelectedItem = n.CaixaProcesso.Items.OfType<ComboBoxItem>().FirstOrDefault(i =>
                i.Tag is Processo p && escolher is not null && string.Equals(p.Pasta, escolher.Pasta, StringComparison.OrdinalIgnoreCase));
        }
        finally { preenchendoNR = false; }
        // Um único processo achado pelo filtro e nenhum escolhido: passa a ser o escolhido, como se clicado na lista.
        if (digitando && unico is not null && n.CaixaFiltro.FocusState != FocusState.Unfocused)
            n.CaixaProcesso.SelectedItem = n.CaixaProcesso.Items.OfType<ComboBoxItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, unico));
    }

    /// <summary>O processo da análise: a pasta à vista, os destinos padrão das linhas que o usuário não escolheu e a prévia de novo.</summary>
    internal async Task EscolherProcessoNovoRelatorioAsync(Processo? p)
    {
        if (!string.Equals(processoNR?.Pasta, p?.Pasta, StringComparison.OrdinalIgnoreCase))
        {
            pedidosNR.Selecionar(processoNR?.Pasta, p?.Pasta);
            MostrarPedidoDoProcesso(p?.Pasta);
            // Anexos temporários acompanham a primeira seleção. Depois pertencem à pasta escolhida.
            if (processoNR is { } anterior)
            {
                if (anexosNR.Count > 0) rascunhosAnexos[anterior.Pasta] = anexosNR;
                anexosNR = [];
            }
            if (p is not null && rascunhosAnexos.Remove(p.Pasta, out var guardados))
                anexosNR.AddRange(guardados);
            recusasNR.Clear();
            NR.TextoRecusas.Text = "";
            NR.DetalhesAnexos.Visibility = Visibility.Collapsed;
            NR.AvisoMensagem.IsOpen = false;
            RenderizarAnexos();
        }
        processoNR = p;
        NR.TextoPastaProcesso.Text = p?.Pasta ?? "";
        NR.TextoPastaProcesso.Visibility = string.IsNullOrEmpty(NR.TextoPastaProcesso.Text) ? Visibility.Collapsed : Visibility.Visible;
        var mostrado = (NR.CaixaProcesso.SelectedItem as ComboBoxItem)?.Tag as Processo;
        if (p is not null && !string.Equals(mostrado?.Pasta, p.Pasta, StringComparison.OrdinalIgnoreCase)) PreencherProcessosNR(p);
        else if (p is null && mostrado is not null) NR.CaixaProcesso.SelectedItem = null;
        if (p is not null)
        {
            // A pesquisa deve manter o foco se o usuário continuar digitando enquanto a pasta é lida.
            leiturasDestinoNR++;
            try
            {
                AtualizarBotoesNR();
                var (padrao, revisao) = await Task.Run(() => (Arquivamento.Padrao(p.Pasta), Arquivamento.RevisaoAtual(p.Pasta)));
                if (fechada || !ReferenceEquals(processoNR, p)) return;
                foreach (var a in anexosNR)
                {
                    if (!a.Escolhido) a.Destino = padrao;
                    if (a.Destino == DestinoAnexo.ReapresentacaoAtual && revisao is null) a.Destino = DestinoAnexo.ReapresentacaoNova;
                }
            }
            finally
            {
                leiturasDestinoNR--;
                AtualizarBotoesNR();
            }
        }
        AtualizarPreviaNR();
    }

    /// <summary>Pergunta número, ano e requerente (sugerido) e cria a pasta do processo (ou usa a existente). null = cancelado ou recusado.
    /// Usado pelo "Criar processo…", pelo "Novo processo" de Processos e Imóveis e pelo boletim cadastral (2026-11-17).</summary>
    internal async Task<Processo?> CriarPastaProcessoAsync(string? requerente = null)
    {
        var dados = await Perguntas.Atual.PedirNovoProcessoAsync(requerente ?? "");
        if (dados is null) return null;
        var raiz = ajustes.PastaProcessosEfetiva;
        Processo p;
        bool criado;
        try { (p, criado) = await Task.Run(() => CriacaoProcesso.Criar(raiz, dados.Numero, dados.Ano, dados.Requerente)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MostrarMensagem(InfoBarSeverity.Error, "O processo não foi criado", e is ArgumentException ? e.Message.Split(" (Parameter")[0] : Erro(e));
            return null;
        }
        if (criado) MostrarMensagem(InfoBarSeverity.Success, "Processo criado", p.Pasta);
        else MostrarMensagem(InfoBarSeverity.Informational, "O processo já existe", FluxoNovoRelatorio.TextoProcessoExiste(dados.Numero, dados.Ano, p.Pasta));
        processosLidos = false;   // Processos lê a pasta de novo na próxima visita
        return p;
    }

    async Task CriarProcessoNaVezAsync()
    {
        if (await CriarPastaProcessoAsync() is not { } p || fechada) return;
        var raiz = ajustes.PastaProcessosEfetiva;
        IReadOnlyList<Processo> lista;
        string? falha = null;
        try { lista = await Task.Run(() => Processos.Listar(raiz, CancellationToken.None).Itens); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A pasta já foi confirmada. Uma falha na releitura não pode deixar outro processo selecionado.
            lista = [p];
            falha = Erro(e);
        }
        if (fechada) return;
        processosNR = lista.Any(x => string.Equals(x.Pasta, p.Pasta, StringComparison.OrdinalIgnoreCase)) ? lista : lista.Append(p).ToList();
        var escolhido = Mesmo(p) ?? p;
        NR.CaixaFiltro.Text = "";
        PreencherProcessosNR(escolhido);
        await EscolherProcessoNovoRelatorioAsync(escolhido);
        if (!fechada && falha is not null)
            MostrarMensagem(InfoBarSeverity.Warning, "Não foi possível atualizar a lista completa de processos", falha);
    }

    // ---------- anexos ----------

    static readonly (DestinoAnexo Destino, string Nome, string Glifo, string? Descricao)[] CategoriasDoFormulario =
    [
        (DestinoAnexo.ProjetoInicial, "Projetos e memoriais", Glifos.Projetos, null),
        (DestinoAnexo.Bci, "BCI", Glifos.Cadastro, null),
        (DestinoAnexo.ArtRrt, "ART/RRT", Glifos.Certificado, null),
        (DestinoAnexo.EscrituraCertidao, "Escritura ou certidão de inteiro teor", Glifos.Escritura, null),
        (DestinoAnexo.OutrosDocumentos, "Documentos", Glifos.Pasta, null)
    ];
    readonly Dictionary<DestinoAnexo, LinhaCategoriaAnexos> linhasDeAnexos = [];

    static DestinoAnexo CategoriaDoDestino(DestinoAnexo destino) => destino switch
    {
        DestinoAnexo.ReapresentacaoAtual or DestinoAnexo.ReapresentacaoNova => DestinoAnexo.ProjetoInicial,
        DestinoAnexo.Documento => DestinoAnexo.OutrosDocumentos,
        _ => destino
    };

    void MontarCategoriasDeAnexos()
    {
        foreach (var (destino, nome, glifo, descricao) in CategoriasDoFormulario)
        {
            var linha = new LinhaCategoriaAnexos { Tag = destino };
            linha.Configurar(nome, glifo, descricao, async (_, _) => await TentarAsync(() => AnexarAsync(destino)));
            linha.Remover += RemoverAnexo;
            linha.ArquivosSoltos += (_, e) => AoSoltarAnexos(destino, e);
            AutomationPropertiesNome(linha, nome);
            linhasDeAnexos.Add(destino, linha);
            NR.CategoriasAnexos.Children.Add(linha);
        }
    }

    async Task DuranteImportacaoAsync(Func<Task> importar)
    {
        if (fechada || FormularioOcupado || ProcessoEmExecucao) return;
        importandoAnexos = true;
        AtualizarBotoesNR();
        try { await importar(); }
        finally { importandoAnexos = false; if (!fechada) AtualizarBotoesNR(); }
    }

    internal Task AnexarAsync(DestinoAnexo? categoria = null) => DuranteImportacaoAsync(async () =>
    {
        var pasta = processoNR?.Pasta;
        var caminhos = await Perguntas.Atual.AbrirArquivosAsync();
        if (caminhos is not null && pasta == processoNR?.Pasta) await AdicionarAnexosAsync(caminhos, [], categoria);
    });

    internal Task SoltarArquivosAsync(IReadOnlyList<string> caminhos, DestinoAnexo? categoria = null) =>
        DuranteImportacaoAsync(() => AdicionarAnexosAsync(caminhos, [], categoria));

    async void AoSoltarAnexos(DestinoAnexo categoria, DragEventArgs e)
    {
        e.Handled = true;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems) || FormularioOcupado || ProcessoEmExecucao)
        {
            e.AcceptedOperation = DataPackageOperation.None;
            return;
        }
        var adiamento = e.GetDeferral();
        e.AcceptedOperation = DataPackageOperation.Copy;
        try
        {
            await DuranteImportacaoAsync(async () =>
            {
                var pasta = processoNR?.Pasta;
                var itens = await e.DataView.GetStorageItemsAsync();
                var caminhos = new List<string>();
                var recusas = new List<string>();
                foreach (var item in itens)
                {
                    if (item is StorageFolder) recusas.Add(string.Format(Arquivamento.MsgPasta, item.Name));
                    else if (item is StorageFile && !string.IsNullOrWhiteSpace(item.Path)) caminhos.Add(item.Path);
                    else recusas.Add(FluxoNovoRelatorio.ItemSemCaminho(item.Name));
                }
                if (pasta == processoNR?.Pasta) await AdicionarAnexosAsync(caminhos, recusas, categoria);
            });
        }
        catch (Exception x) { MostrarMensagem(InfoBarSeverity.Error, "Não foi possível anexar", Erro(x)); }
        finally { adiamento.Complete(); }
    }

    /// <summary>Confere cada arquivo e conserva a escolha por categoria na lista antes de arquivá-lo.</summary>
    async Task AdicionarAnexosAsync(IReadOnlyList<string> caminhos, IReadOnlyList<string> recusasDeFora, DestinoAnexo? categoria)
    {
        if (fechada) return;
        // Compactados (.zip, .rar, .7z; pedido do usuário, 2026-11-16): o kit não descompacta, então o editor abre o arquivo numa pasta
        // temporária e cada arquivo de dentro entra como um anexo comum, com o destino sugerido pela regra do kit (documento ou projeto).
        var pasta = processoNR?.Pasta;
        var deCompactado = new Dictionary<string, (string Origem, ArquivoExtraido Arquivo)>(StringComparer.OrdinalIgnoreCase);
        var avisosCompactados = new List<string>();
        var abertos = new List<string>();
        if (caminhos.Any(c => Compactados.EhCompactado(c) && File.Exists(c)))
        {
            var lista = new List<string>();
            var limparAntigos = true;
            foreach (var c in caminhos)
            {
                if (!Compactados.EhCompactado(c) || !File.Exists(c)) { lista.Add(c); continue; }
                NR.TextoArraste.Visibility = Visibility.Visible;
                NR.TextoArraste.Text = "Abrindo " + Path.GetFileName(c) + "…";
                Movimento.Suspenso(NR.TextoArraste);
                // Compactado grande pode levar minutos: "Cancelar abertura" para a extração (nada dele entra como anexo).
                using var cancelar = new CancellationTokenSource();
                void AoCancelar(object s, RoutedEventArgs a) => cancelar.Cancel();
                NR.BotaoCancelarAbertura.Click += AoCancelar;
                NR.BotaoCancelarAbertura.Visibility = Visibility.Visible;
                try
                {
                    var sessao = sessaoCompactadosNR ??= new Compactados.Sessao();
                    var token = cancelar.Token;
                    var r = await Task.Run(() =>
                    {
                        if (limparAntigos)
                        {
                            if (Argumentos.Atual.Captura is null)
                                Compactados.LimparAntigos(TimeSpan.FromDays(1), exceto: sessao.Caminho);
                            limparAntigos = false;
                        }
                        token.ThrowIfCancellationRequested();
                        return sessao.Extrair(c, token);
                    }, token);
                    // O clique pode ter chegado enquanto a continuação aguardava a fila da janela.
                    token.ThrowIfCancellationRequested();
                    if (fechada || pasta != processoNR?.Pasta) return;
                    var origemCompactado = Path.GetFullPath(c);
                    foreach (var a in r.Arquivos) { lista.Add(a.Caminho); deCompactado[Path.GetFullPath(a.Caminho)] = (origemCompactado, a); }
                    avisosCompactados.AddRange(r.Avisos);
                    if (r.Arquivos.Count > 0) abertos.Add($"{Path.GetFileName(c)} ({r.Arquivos.Count} {(r.Arquivos.Count == 1 ? "arquivo" : "arquivos")})");
                }
                catch (OperationCanceledException)
                {
                    avisosCompactados.Add($"A abertura de {Path.GetFileName(c)} foi cancelada; nenhum arquivo dele entrou.");
                }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    RegistroErros.Gravar("anexo.compactado", e);
                    avisosCompactados.Add(e is InvalidDataException ? e.Message : $"{Path.GetFileName(c)} não pôde ser aberto: {Erro(e).TrimEnd('.')}.");
                }
                finally
                {
                    NR.BotaoCancelarAbertura.Click -= AoCancelar;
                    if (!fechada)
                    {
                        NR.BotaoCancelarAbertura.Visibility = Visibility.Collapsed;
                        NR.TextoArraste.Text = "";
                        NR.TextoArraste.Visibility = Visibility.Collapsed;
                    }
                }
                if (fechada || pasta != processoNR?.Pasta) return;
            }
            caminhos = lista;
            recusasDeFora = [.. recusasDeFora, .. avisosCompactados];
        }
        var recusasEntrada = recusasDeFora.ToList();
        var novos = new List<string>(caminhos.Count);
        var selecionados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in caminhos)
        {
            string completo;
            try { completo = Path.GetFullPath(c); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { recusasEntrada.Add("Caminho inválido: " + c); continue; }
            if (!selecionados.Add(completo))
            {
                recusasEntrada.Add(Path.GetFileName(completo) + " foi selecionado mais de uma vez.");
                continue;
            }
            novos.Add(completo);
        }
        var base_ = Path.Combine(PastaDados.Raiz, "prever-anexos");   // a conferência só lê o anexo
        var conferidos = await Task.Run(() =>
        {
            var padrao = pasta is null ? DestinoAnexo.ProjetoInicial : Arquivamento.Padrao(pasta);
            var plano = Arquivamento.Planejar(base_, novos.Select(n => (n, DestinoAnexo.Documento)).ToList());
            return plano.Select(x =>
            {
                long tamanho = 0;
                var recusa = x.Recusa;
                if (recusa is null)
                {
                    try
                    {
                        using var arquivo = File.Open(x.Origem, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        tamanho = arquivo.Length;
                        if (tamanho == 0) recusa = Path.GetFileName(x.Origem) + " está vazio.";
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    { recusa = string.Format(Arquivamento.MsgIlegivel, Path.GetFileName(x.Origem), Erro(e)); }
                }
                return (x.Origem, Recusa: recusa, Tamanho: tamanho, Padrao: padrao, x.Sha256);
            }).ToList();
        });
        if (fechada || pasta != processoNR?.Pasta) return;
        recusasNR.Clear();
        recusasNR.AddRange(recusasEntrada);
        // NUL não ocorre em caminhos. A identidade usa o compactado original e o caminho interno,
        // pois cada nova extração recebe uma pasta temporária diferente.
        static string ChaveAnexo(DestinoAnexo destino, string origem, string? interno) =>
            $"{(int)CategoriaDoDestino(destino)}\0{origem}\0{interno}";
        var presentes = anexosNR.Select(a => ChaveAnexo(a.Destino, a.OrigemDaSelecao, a.Extracao?.Chave))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var versoes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var alterados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in anexosNR)
            if (a.Extracao is { } extraida) versoes[a.OrigemDaSelecao] = extraida.VersaoCompactado;
        var adicionados = 0;
        foreach (var (origem, recusa, tamanho, padrao, sha256) in conferidos)
        {
            if (recusa is not null) { recusasNR.Add(recusa); continue; }
            var deArquivo = deCompactado.TryGetValue(origem, out var entrada);
            var extraido = entrada.Arquivo;
            var origemDaSelecao = deArquivo ? entrada.Origem : origem;
            var destino = categoria switch
            {
                DestinoAnexo.ProjetoInicial => padrao,
                { } escolhido => escolhido,
                _ => extraido is null ? padrao : Compactados.SugerirDestino(extraido.Interno, padrao)
            };
            if (extraido is not null)
            {
                if (extraido.Sha256 != sha256)
                {
                    recusasNR.Add(Path.GetFileName(origem) + " mudou após a extração. Abra o compactado novamente.");
                    continue;
                }
                if (versoes.TryGetValue(origemDaSelecao, out var anterior) && anterior != extraido.VersaoCompactado)
                {
                    if (alterados.Add(origemDaSelecao))
                        recusasNR.Add(Path.GetFileName(origemDaSelecao) + " mudou. Mantive os anexos anteriores. Para usar a nova versão, remova os anteriores e abra o compactado novamente.");
                    continue;
                }
                versoes[origemDaSelecao] = extraido.VersaoCompactado;
            }
            if (!presentes.Add(ChaveAnexo(destino, origemDaSelecao, extraido?.Chave)))
            {
                recusasNR.Add(Path.GetFileName(origem) + " já está nesta categoria.");
                continue;
            }
            adicionados++;
            anexosNR.Add(new AnexoNovo(origem, tamanho, destino, extraido)
                { OrigemDaSelecao = origemDaSelecao, Sha256Selecao = sha256, Escolhido = CategoriaDoDestino(destino) != DestinoAnexo.ProjetoInicial });
            if (deArquivo) deCompactado.Remove(origem);
        }
        MostrarResultadoDosAnexos(abertos, adicionados);
        AtualizarPreviaNR();
        // Restam apenas as cópias recusadas desta abertura. As anteriores podem estar em outros rascunhos.
        if (deCompactado.Count > 0 && sessaoCompactadosNR is { } dona)
            await Task.Run(() =>
            {
                foreach (var sobra in deCompactado.Values) dona.Descartar(sobra.Arquivo);
            });
    }

    void MostrarResultadoDosAnexos(List<string> abertos, int adicionados)
    {
        var aviso = NR.AvisoMensagem;
        var texto = string.Join(Environment.NewLine, recusasNR);
        bool resumir = recusasNR.Count > 3 || texto.Length > 200 || texto.Count(c => c == '\n') > 2;
        NR.TextoRecusas.Text = texto;
        NR.DetalhesAnexos.Visibility = recusasNR.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NR.DetalhesAnexos.IsExpanded = recusasNR.Count > 0 && !resumir;
        if (recusasNR.Count == 0 && (abertos.Count == 0 || adicionados == 0))
        {
            // A barra também exibe avisos da análise. Limpe apenas o resultado da seleção anterior.
            if (aviso.Title is "Confira os anexos" or "Compactado aberto" or "Compactados abertos")
                aviso.IsOpen = false;
            return;
        }

        // A abertura pode terminar depois de a pessoa ter saído deste módulo.
        aviso.ActionButton = null;
        if (recusasNR.Count > 0)
        {
            aviso.Severity = InfoBarSeverity.Warning;
            aviso.Title = "Confira os anexos";
            if (!resumir) aviso.Message = texto;
            else
            {
                var recebidos = adicionados switch
                {
                    0 => "Nenhum arquivo novo.",
                    1 => "Um arquivo anexado.",
                    _ => $"{adicionados} arquivos anexados."
                };
                aviso.Message = recebidos + (recusasNR.Count == 1 ? " Há um aviso." : $" Há {recusasNR.Count} avisos.");
                var botao = new Button { Content = "Ver detalhes" };
                IconeDeAcao.SetGlifo(botao, Glifos.Lista);
                Dicas.Aplicar(botao, "Ver detalhes", "Mostra a lista completa dos avisos sobre os anexos.");
                botao.Click += (_, _) =>
                {
                    NR.DetalhesAnexos.IsExpanded = true;
                    NR.DetalhesAnexos.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 });
                };
                aviso.ActionButton = botao;
            }
        }
        else
        {
            aviso.Severity = InfoBarSeverity.Informational;
            aviso.Title = abertos.Count == 1 ? "Compactado aberto" : "Compactados abertos";
            var lista = string.Join(", ", abertos);
            aviso.Message = lista.Length <= 200 ? lista + "." : $"{abertos.Count} compactados processados.";
        }
        aviso.AbrirAviso();
    }

    /// <summary>A caixa Destino da linha (começa em 0; o roteiro escolhe pela posição na tela, resolvida na hora).</summary>
    internal void DefinirDestino(int linha, DestinoAnexo d) => DefinirDestino(anexosNR[linha], d);

    internal void RemoverAnexo(int linha) => RemoverAnexo(anexosNR[linha]);

    // Os controles de cada linha guardam o próprio anexo (não a posição): um clique que chega antes de a lista ser redesenhada nunca muda outra linha.
    void DefinirDestino(AnexoNovo a, DestinoAnexo d)
    {
        if (!anexosNR.Contains(a)) return;
        a.Destino = d;
        a.Escolhido = true;
        AtualizarPreviaNR();
    }

    void RemoverAnexo(AnexoNovo a)
    {
        if (!anexosNR.Remove(a)) return;
        if (!FormularioOcupado && !ProcessoEmExecucao && a.Extracao is { } temporario)
            sessaoCompactadosNR?.Descartar(temporario);
        AtualizarPreviaNR();
    }

    void AtualizarPreviaNR()
    {
        RenderizarAnexos();
        AtualizarBotoesNR();
    }

    void RenderizarAnexos()
    {
        var porCategoria = anexosNR.ToLookup(a => CategoriaDoDestino(a.Destino));
        foreach (var (categoria, linha) in linhasDeAnexos)
            linha.MostrarArquivos(porCategoria[categoria].ToArray());
    }

    static void AutomationPropertiesNome(DependencyObject d, string nome) => Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(d, nome);

    // ---------- os botões Analisar ----------

    /// <summary>Por que "Analisar com o …" está desabilitado (desenho §12.11); null = pode analisar.</summary>
    internal string? MotivoBotao(Provedor p) =>
        FluxoNovoRelatorio.MotivoDesabilitado(p, processoNR, processoNR is not null && sessaoNR.EmAndamento(processoNR.Pasta), pecasAgentes);

    bool ProcessoEmExecucao => processoNR is not null && sessaoNR.EmAndamento(processoNR.Pasta);

    void AtualizarBotoesNR()
    {
        if (fechada || novoRelatorioCriado is null) return;
        NR.CaixaFiltro.IsEnabled = NR.CaixaProcesso.IsEnabled = !SelecaoProcessoBloqueada;
        NR.BotaoCriarProcesso.IsEnabled = !FormularioOcupado;
        NR.CaixaPedido.IsEnabled = !FormularioOcupado && !ProcessoEmExecucao;
        foreach (var linha in linhasDeAnexos.Values) linha.IsEnabled = !FormularioOcupado && !ProcessoEmExecucao;
        foreach (var p in Provedores.DaAnalise)
        {
            var botao = BotaoDoProvedor(p);
            var texto = p switch { Provedor.Claude => NR.TextoMotivoClaude, Provedor.Antigravity => NR.TextoMotivoAntigravity, _ => NR.TextoMotivoChatGpt };
            var motivo = carregamentosProcessosNR > 0 || leiturasDestinoNR > 0 ? "Aguarde a leitura do processo."
                : MotivoBotao(p) ?? (importandoAnexos ? "Aguarde a importação dos anexos." : FormularioOcupado ? "Uma análise está sendo iniciada." : null);
            var servico = Provedores.Nome(p);
            var dica = DicasComandos.Livre("Analisar com o " + servico, $"Manda o processo, os anexos e o pedido para o {servico} analisar e montar o relatório.", motivo: motivo);
            AtualizarDicaDeDisponibilidade(botao, dica);
            texto.Text = motivo ?? "";
            texto.Visibility = motivo is null || motivo == FluxoNovoRelatorio.EscolhaOProcesso ? Visibility.Collapsed : Visibility.Visible;
            // 2026-11-16: a versão instalada do plugin que vai fazer a análise, sempre à vista (também gravada no execucao.json).
            var versao = pecasAgentes.VersaoDoPluginAtual(p);
            var rotulo = (p switch { Provedor.Claude => "Pelo Claude Code · ", Provedor.Antigravity => "Pelo Antigravity · ", _ => "Pelo Codex · " })
                + (versao is not null ? "v" + versao : ReferenceEquals(pecasAgentes, PecasNaoLidas) ? "(verificando versão…)" : "(versão não encontrada)");
            var vaga = p switch { Provedor.Claude => NR.TextoPluginClaude, Provedor.Antigravity => NR.TextoPluginAntigravity, _ => NR.TextoPluginChatGpt };
            if (vaga.Text != rotulo) vaga.Text = rotulo;
        }
        // 2026-11-29: as opções (ChatGPT, Claude e, desde 2026-12-11, Antigravity) aparecem sempre; a escolhida em Ajustes fica como primária.
        NR.CartaoPluginChatGpt.Visibility = Visibility.Visible;
        NR.CartaoClaude.Visibility = Visibility.Visible;
        NR.CartaoAntigravity.Visibility = Visibility.Visible;
        // 2026-11-29: os dois botões ficam disponíveis e iguais; Ajustes › Modelos da análise só escolhe os modelos de cada etapa.
        NR.AvisoEscolhaUI.Visibility = processoNR is null ? Visibility.Visible : Visibility.Collapsed;
        var motivoGemini = carregamentosProcessosNR > 0 || leiturasDestinoNR > 0 ? "Aguarde a leitura do processo."
            : operacaoGeminiWeb is not null ? "Uma sessão do Gemini Web está aberta."
            : processoNR is null ? FluxoNovoRelatorio.EscolhaOProcesso
            : ProcessoEmExecucao ? FluxoNovoRelatorio.EmAndamento
            : (!ReferenceEquals(pecasAgentes, PecasNaoLidas) && pecasAgentes.Node is null) ? "Instale o Node.js para gerar o relatório."
            : importandoAnexos ? "Aguarde a importação dos anexos."
            : FormularioOcupado ? "Uma análise está sendo iniciada." : null;
        AtualizarDicaDeDisponibilidade(NR.BotaoGeminiWeb, DicasComandos.Livre(
            "Analisar com Gemini Web",
            "Envia o processo, a base QGIS e a legislação do kit ao Gemini Web (Modo Tarefas · Neon) e monta o relatório editável.",
            motivo: motivoGemini));
        NR.AnelPartida.IsActive = partindoNR;
        NR.AnelPartida.Visibility = partindoNR ? Visibility.Visible : Visibility.Collapsed;
        AtualizarComandosNovoRelatorio();
    }

    /// <summary>O clique em "Analisar com o …": na fila de comandos só até a partida. null = não partiu (o motivo à vista).</summary>
    internal async Task<ExecucaoEmCurso?> AnalisarAsync(Provedor p)
    {
        if (FormularioOcupado) return null;
        var pastaSolicitada = processoNR?.Pasta;
        iniciandoAnalise = true;
        try
        {
            AtualizarBotoesNR();
            return await NaFilaAsync(() => AnalisarNaVezAsync(p, pastaSolicitada));
        }
        finally { iniciandoAnalise = false; AtualizarBotoesNR(); }
    }

    async Task<ExecucaoEmCurso?> AnalisarNaVezAsync(Provedor p, string? pastaSolicitada)
    {
        NR.AvisoMensagem.IsOpen = false;
        NR.AvisoResultado.IsOpen = false;
        if (!string.Equals(pastaSolicitada, processoNR?.Pasta, StringComparison.OrdinalIgnoreCase))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "A seleção mudou", "Confira o processo e os anexos antes de iniciar a análise novamente.");
            return null;
        }
        await LerPecasAsync();    // as peças do disco, como estão agora
        if (MotivoBotao(p) is { } motivo)
        {
            AtualizarBotoesNR();
            MostrarMensagem(InfoBarSeverity.Warning, "Não é possível analisar agora", motivo);
            return null;
        }
        var a = ajustes.Agentes[p];
        if (FluxoNovoRelatorio.PrecisaAviso(a))
        {
            if (!await Perguntas.Atual.ConfirmarAsync(FluxoNovoRelatorio.AvisoTitulo(p), FluxoNovoRelatorio.TextoAviso(p), FluxoNovoRelatorio.AvisoSim, FluxoNovoRelatorio.AvisoNao, destrutiva: false))
                return null;    // recusar não copia nada e não inicia nada
            a.AvisoVersao = Ajustes.VersaoAviso;
            a.AvisoEm = DateTimeOffset.UtcNow;
            SalvarAjustes();
            MostrarAgentes();
        }
        var processo = processoNR!;
        if (!await Task.Run(() => Directory.Exists(processo.Pasta)))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Processo indisponível", "Não foi possível acessar a pasta do processo. Confira a seleção e tente novamente.");
            return null;
        }
        if (fechada) return null;
        var instantaneo = anexosNR.ToList();      // o que foi enviado: um anexo posto durante a cópia fica na lista para a próxima
        var anexos = instantaneo.Select(x => (x.Origem, x.Destino)).ToList();
        return await AnalisarComPerfilAsync(p, processo, anexos, PedidoTexto, instantaneo);
    }

    /// <param name="enviados">Os anexos da lista que foram para esta partida (saem da lista depois dela); null = a lista não muda.</param>
    async Task<ExecucaoEmCurso?> PartirAsync(Func<CancellationToken, Task<ExecucaoEmCurso?>> partir, IReadOnlyList<AnexoNovo>? enviados)
    {
        if (partindoNR || fechada) return null;
        using var cancelar = new CancellationTokenSource();
        void Cancelar(object sender, RoutedEventArgs args)
        {
            NR.BotaoCancelarPartida.IsEnabled = false;
            cancelar.Cancel();
        }
        if (enviados is { Count: > 0 })
        {
            NR.BotaoCancelarPartida.IsEnabled = true;
            NR.BotaoCancelarPartida.Click += Cancelar;
            NR.BotaoCancelarPartida.Visibility = Visibility.Visible;
        }
        partindoNR = true;
        AtualizarBotoesNR();
        ExecucaoEmCurso? e;
        try { e = await partir(cancelar.Token); }
        catch (OperationCanceledException) when (cancelar.IsCancellationRequested || fechada)
        {
            if (!fechada) MostrarMensagem(InfoBarSeverity.Informational, "Preparação cancelada",
                "A análise não foi iniciada. Os anexos e o pedido continuam no formulário.");
            return null;
        }
        catch (AnaliseRecusadaException x)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "A análise não foi iniciada", x.Message);
            return null;
        }
        catch (CopiaInterrompidaException x)
        {
            MostrarMensagem(InfoBarSeverity.Error, "A análise não foi iniciada", FluxoNovoRelatorio.TextoCopiaInterrompida(Erro(x.InnerException!), x.Pasta));
            return null;
        }
        catch (Exception x)
        {
            MostrarMensagem(InfoBarSeverity.Error, "A análise não foi iniciada", Erro(x) + ". Nada foi iniciado.");
            return null;
        }
        finally
        {
            if (enviados is { Count: > 0 })
            {
                NR.BotaoCancelarPartida.Click -= Cancelar;
                NR.BotaoCancelarPartida.Visibility = Visibility.Collapsed;
            }
            partindoNR = false;
            AtualizarBotoesNR();
        }
        if (e is null) return null;
        pedidosNR.Enviado(e.Processo.Pasta, e.Texto);
        EsquecerImportacaoPendente(e.Registro.Pasta);
        // 2026-11-30: a reauditoria não é guardada como análise a continuar: se ela falhar ou o Editor fechar, a reabertura não retoma a análise inteira.
        if (e.Reauditoria is null && !ajustes.ExecucoesChatGpt.Any(x => MesmoRegistro(x.Registro, e.Registro.Pasta)))
        {
            // Guardada já na partida: se o editor cair, a reabertura oferece continuar de onde parou.
            ajustes.ExecucoesChatGpt.Add(new ExecucaoClaudePendente(e.Processo.Pasta, e.Registro.Pasta));
            SalvarAjustes();
        }
        e.Conclusao = ConcluirAsync(e);
        _ = CarregarHistoricoAsync();
        if (enviados is not null)
        {
            // Os anexos enviados já estão na pasta da execução. Só eles saem da lista.
            foreach (var a in enviados) anexosNR.Remove(a);
            recusasNR.Clear();
            NR.TextoRecusas.Text = "";
            NR.DetalhesAnexos.Visibility = Visibility.Collapsed;
            RenderizarAnexos();
        }
        if (fechada) return e;
        if (novoRelatorioAberto) MostrarExecucaoNR(e);
        AtualizarTituloAnalise();
        AtualizarBotoesNR();
        return e;
    }

    async Task EscolherContinuacaoAsync()
    {
        var processo = continuarChatGpt?.Processo ?? ultimoResultadoNR?.Processo;
        var registro = continuarChatGpt?.Registro ?? ultimoResultadoNR?.Registro.Pasta;
        var original = continuarChatGpt?.Provedor ?? ultimoResultadoNR?.Provedor;
        if (processo is null || registro is null || original is null || !retomadaNoAviso)
        {
            await EscolherHistoricoPendenteAsync();
            return;
        }
        var (escolha, _) = await PerguntarRetomadaAsync(processo, registro, original.Value);
        if (escolha is null) return;
        // Outra análise pode terminar e substituir o aviso enquanto a pergunta fica aberta.
        await ContinuarComOutraIaAsync(escolha.Value, processo, registro);
    }

    async Task<bool> ConfirmarDescarteAsync(Processo processo, string registro) =>
        await ConfirmarDescarteAsync(await Task.Run(() => AnaliseHistorica.Ler(processo, registro)));

    Task<bool> PodeDescartarAsync(AnaliseHistorica item)
    {
        if (fechada || sessaoNR.EmAndamento(item.Processo.Pasta)) return Task.FromResult(false);
        var salva = RetomadaSalva(item, ajustes.ExecucoesChatGpt);
        return Task.Run(() => item.PodeDescartar(salva));
    }

    async Task<bool> ConfirmarDescarteAsync(AnaliseHistorica? item)
    {
        if (fechada) return false;
        if (item is null || !await PodeDescartarAsync(item))
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Descarte indisponível", "Não foi possível confirmar uma análise interrompida sem relatório.");
            return false;
        }
        if (!await Perguntas.Atual.ConfirmarAsync("Descartar análise interrompida?",
            $"{IdentificacaoDescarte(item)}\n\nA análise sairá da lista de retomada. O histórico, os documentos e os relatórios do processo serão mantidos.",
            "Descartar", "Manter", destrutiva: true)) return false;
        var salva = RetomadaSalva(item, ajustes.ExecucoesChatGpt);
        if (fechada || sessaoNR.EmAndamento(item.Processo.Pasta) || !await Task.Run(() => item.TentarDescartar(salva)))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Análise preservada", "A situação mudou enquanto você confirmava. Confira a lista de retomada.");
            return false;
        }
        var registro = item.Registro;
        EsquecerPendenteChatGpt(registro);
        EsquecerImportacaoPendente(registro);
        _ = CarregarHistoricoAsync();
        bool chat = continuarChatGpt is { } cg && MesmoRegistro(cg.Registro, registro);
        bool resultado = ultimoResultadoNR is { } r && MesmoRegistro(r.Registro.Pasta, registro);
        if (chat) continuarChatGpt = null;
        if (resultado) ultimoResultadoNR = null;
        if ((chat || (resultado && continuarChatGpt is null)) && retomadaNoAviso)
        {
            retomadaNoAviso = false;
            NR.AvisoResultado.IsOpen = false;
        }
        if (resultado && fimNaPilula is { Estado: EstadoPilulaAnalise.Pausada or EstadoPilulaAnalise.Erro })
        {
            fimNaPilula = null;
            AtualizarTituloAnalise();
        }
        MostrarMensagem(InfoBarSeverity.Success, "Análise descartada", $"{IdentificacaoDescarte(item)} saiu da lista de retomada.");
        return true;
    }

    // ---------- vista da execução ----------

    static string PastaEvidenciasDoMonitor(ExecucaoEmCurso e) => Path.Combine(e.PastaDeTrabalho, ".pmvni-ai", "cache-pdf");

    void AbrirEvidenciasDoMonitor()
    {
        if (execucaoMostrada is { } e && Directory.Exists(PastaEvidenciasDoMonitor(e)))
            AberturaExterna.MostrarNoExplorador(PastaEvidenciasDoMonitor(e));
    }

    void MostrarExecucaoNR(ExecucaoEmCurso e)
    {
        if (fechada) return;
        if (novoRelatorioAberto && !ReferenceEquals(execucaoMostrada, e)) SelecionarAbaInicialDe(Modulo.Relatorios);
        execucaoMostrada = e;
        NR.MostrarEvidencias(Directory.Exists(PastaEvidenciasDoMonitor(e)));
        NR.MostrarAchados([]);
        NR.ReiniciarFiltroDescobertas();
        NR.ReiniciarEstimativa();
        NR.MostrarProgresso(null);
        NR.MostrarConsumo([]);
        NR.ModelosConfigurados = "";
        NR.ConferenciaNumericaExibida = null;
        NR.MostrarDetalhesDasEtapas(DetalhesDasEtapas.Vazio);
        NR.ConsumoDoPlugin = null;
        NR.ArquivoDoDiario = null;
        NR.ProvedorDoMonitor = e.Provedor;
        NR.MonitorChatGpt = e.PastaAnaliseChatGpt is null ? null : MonitorAnaliseChatGpt.Aguardando with
            { Reauditoria = e.Reauditoria is not null, ReauditoriaIntegral = e.Reauditoria?.Itens.Count == 0 };
        if (e.PastaAnaliseChatGpt is { } pastaPlugin) _ = CarregarReferenciaAsync(e, pastaPlugin);
        _ = AtualizarAchadosAsync(e);
        NR.LigarLinhas(e.LinhasObservaveis);
        NR.MostrarExecucao(true);
        NR.TextoUltimaMensagem.Text = "";
        ultimaMensagemLida = null;
        RenderizarExecucao(e);
        AtualizarComandosNovoRelatorio();
    }

    async Task CarregarReferenciaAsync(ExecucaoEmCurso execucao, string pasta)
    {
        if (execucao.Reauditoria is not null) return;
        var referencia = await Task.Run(() => HistoricoDoPlugin.Ler(pasta, execucao.Provedor));
        if (!fechada && ReferenceEquals(execucaoMostrada, execucao)) NR.HistoricoPlugin = referencia;
    }

    void MostrarFormularioNR()
    {
        if (novoRelatorioAberto && execucaoMostrada is not null) SelecionarAbaInicialDe(Modulo.Relatorios);
        execucaoMostrada = null;
        NR.LigarLinhas(null);
        NR.MostrarExecucao(false);
        AtualizarBotoesNR();
    }

    readonly PerfilAoVivoCodex perfilAoVivo = new();
    // 2026-11-28: a trava é por execução; a leitura de uma não descarta a da execução que passou a ser mostrada.
    readonly Dictionary<ExecucaoEmCurso, TaskCompletionSource> lendoAchados = [];

    /// <summary>O Monitor da execução: as rodadas, o perfil em atividade e o consumo que o plugin grava na pasta da análise, lidos a cada segundo fora da
    /// thread da janela.</summary>
    async Task<MonitorAnaliseChatGpt?> AtualizarAchadosAsync(ExecucaoEmCurso e)
    {
        var concluida = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!lendoAchados.TryAdd(e, concluida)) return null;
        try
        {
            if (e.PastaAnaliseChatGpt is not { } pasta) return null;
            // O fim de uma reauditoria em segundo plano precisa somente da cobertura da tentativa atual.
            if (!ReferenceEquals(execucaoMostrada, e))
                return await Task.Run(() => OrquestradorAnalise.LerMonitorChatGpt(pasta, e.Reauditoria?.Itens, e.InicioUtc));
            var casaCodex = OpcoesAgentes().CodexHome;
            var (monitor, resumo) = await Task.Run(() =>
            {
                var atual = OrquestradorAnalise.LerMonitorChatGpt(pasta, e.Reauditoria?.Itens, e.InicioUtc, e.Registro.Pasta);
                var tentativa = DiarioAnaliseChatGpt.Listar(Path.Combine(pasta, DiarioAnaliseChatGpt.Pasta))
                    .FirstOrDefault(t => t.Consumo.Inicio.UtcDateTime >= e.InicioUtc);
                var perfil = e.Provedor == Provedor.ChatGpt ? perfilAoVivo.Ler(pasta, casaCodex) : null;
                if (perfil is null && tentativa.Consumo?.ModeloCoordenador is { Length: > 0 } modelo)
                    perfil = new PerfilRodadaChatGpt(0, modelo, "") { Papel = "Sessão" };
                var roteiro = e.Provedor == Provedor.ChatGpt ? tentativa.Consumo?.Roteiro : null;
                return (atual with { PerfilAtivo = perfil, Roteiro = roteiro }, tentativa);
            });
            if (!fechada && ReferenceEquals(e, execucaoMostrada))
            {
                NR.ConsumoDoPlugin = resumo.Consumo;
                NR.ArquivoDoDiario = resumo.Arquivo;
                if (monitor.Rodadas.Count > 0 || monitor.Reauditoria || monitor.Roteiro is not null) NR.MonitorChatGpt = monitor;
                else if (NR.MonitorChatGpt is { } anterior && anterior.PerfilAtivo != monitor.PerfilAtivo)
                    NR.MonitorChatGpt = anterior with { PerfilAtivo = monitor.PerfilAtivo };
                RenderizarExecucao(e);
            }
            return monitor;
        }
        // Chamada sem await (_ = …): qualquer falha da leitura fica no registro de erros, nunca como exceção não observada.
        catch (Exception x) when (x is not OutOfMemoryException) { RegistroErros.Gravar("analise.achados", x); return null; }
        finally
        {
            lendoAchados.Remove(e);
            concluida.TrySetResult();
        }
    }

    void AtualizarRelogioDaExecucao(ExecucaoEmCurso e)
    {
        NR.MostrarIdentificacao(FluxoNovoRelatorio.Identificacao(e.Processo), e.Processo.Requerente);
        if (NR.DetalhesVisiveis && e.Provedor == Provedor.ChatGpt) _ = MostrarUltimaMensagemAsync(e);
        NR.MostrarRelogios(e.TempoAtivo, DateTimeOffset.Now, e.TempoDecorrido);
    }

    void RenderizarExecucao(ExecucaoEmCurso e)
    {
        if (fechada) return;
        var n = NR;
        // Claude: o kit informa a etapa; ChatGPT (Tarefa 12): o editor monta a mesma situação a partir do controlador (etapa, cota, decisão).
        var claude = Provedores.PeloKit(e.Provedor) || e.Situacao is not null;
        n.PainelClaude.Visibility = Visibility.Visible;
        n.PainelUltimaMensagem.Visibility = e.Provedor == Provedor.ChatGpt ? Visibility.Visible : Visibility.Collapsed;
        var rodando = e.Fim is null || !e.Fim.IsCompleted;
        string? erro = null;
        IReadOnlyList<(string Nome, EstadoEtapa Estado)> etapas = [];
        var chatgpt = e.PastaAnaliseChatGpt is not null;
        IReadOnlyList<string> ordem = e.Reauditoria is not null
            ? ["preparar_fontes", "auditar_relatorio", "salvar_relatorio"] : OrquestradorAnalise.EtapasAnaliseChatGpt;
        var resultado = e.ResultadoDaEntrega ?? (e.Fim is { IsCompletedSuccessfully: true } encerrada ? encerrada.Result : null);
        var espera = rodando && PrevisaoDoPlugin.EmEspera(e.Situacao?.Codigo);
        if (claude)
        {
            var s = e.Situacao;
            erro = string.IsNullOrWhiteSpace(s?.Erro) ? null : s!.Erro;
            var etapa = s?.Etapa ?? n.ProgressoAtual?.Etapa ?? n.EstimativaAtual?.Etapa;
            if (chatgpt && n.MonitorChatGpt is { } monitor) etapa = monitor.EtapaAtual(etapa);
            etapas = FluxoNovoRelatorio.Etapas(etapa, s?.Codigo ?? "", ordem,
                entregaConfirmada: chatgpt ? resultado?.Situacao == "concluida" : null);
            // A etapa em que o kit informou erro fica vermelha.
            if (erro is not null) etapas = etapas.Select(x => x.Estado == EstadoEtapa.Agora ? (x.Nome, EstadoEtapa.Erro) : x).ToList();
        }
        else
        {
            etapas = FluxoNovoRelatorio.Etapas(n.ProgressoAtual?.Etapa ?? n.EstimativaAtual?.Etapa, "", ordem);
        }
        if (resultado?.Situacao == "concluida"
            || !chatgpt && n.EstimativaAtual is { PeloEditor: true, Etapa: null, PercentualGeral: 100 } && erro is null)
            etapas = FluxoNovoRelatorio.Etapas(null, "CONCLUIDO", ordem);
        if (!claude && e.Linhas.LastOrDefault() is { } ultima && ultima.StartsWith("Erro: ", StringComparison.Ordinal))
        {
            erro = ultima[6..];
            etapas = etapas.Select(x => x.Estado == EstadoEtapa.Agora ? (x.Nome, EstadoEtapa.Erro) : x).ToList();
        }
        if (chatgpt)
        {
            n.PerfilChatGptAtivo = rodando && !espera && e.Situacao?.Etapa is "analisar_grupos" or "auditar_relatorio"
                ? n.MonitorChatGpt?.PerfilAtivo ?? e.Situacao?.RodadaChatGpt : null;
            n.AtividadeChatGpt = resultado?.Mensagem ?? resultado?.Situacao switch
            {
                "concluida" => resultado.AvisoCobertura ?? "Entrega confirmada pelo Editor.",
                "aguardando_abertura" => "Relatório salvo. Aguardando confirmação da abertura.",
                OrquestradorAnalise.AguardandoAplicacao => "Aplicando a revisão no relatório.",
                "cancelada" => e.PausaSolicitada ? "Análise pausada." : "Análise cancelada.",
                _ => e.Situacao?.Rotulo
            };
            if (resultado?.Situacao is "falhou" or "sem_resultado" or "interrompida" or "cota_esgotada")
            {
                erro = n.AtividadeChatGpt ?? "A análise foi interrompida. Confira os registros.";
                etapas = etapas.Select(x => x.Estado == EstadoEtapa.Agora ? (x.Nome, EstadoEtapa.Erro) : x).ToList();
            }
        }
        n.MostrarResumo(rodando, erro, etapas, Provedores.Nome(e.Provedor), chatgpt ? n.AtividadeChatGpt : e.Situacao?.Rotulo ?? e.Situacao?.Codigo,
            espera, e.PausaSolicitada && resultado?.Situacao == "cancelada" ? "pausada" : resultado?.Situacao,
            conferenciaPendente: e.Reauditoria is null && !string.IsNullOrWhiteSpace(resultado?.AvisoCobertura));
        AtualizarRelogioDaExecucao(e);
    }

    (string Caminho, DateTime Escrita, long Tamanho)? ultimaMensagemLida;
    ExecucaoEmCurso? lendoMensagem;

    async Task MostrarUltimaMensagemAsync(ExecucaoEmCurso e)
    {
        if (ReferenceEquals(lendoMensagem, e)) return;
        lendoMensagem = e;
        try
        {
            var anterior = ultimaMensagemLida;
            var resultado = await Task.Run(() =>
            {
                var arquivo = new FileInfo(e.UltimaMensagem);
                var chave = (e.UltimaMensagem, arquivo.LastWriteTimeUtc, arquivo.Exists ? arquivo.Length : -1L);
                if (anterior == chave) return (chave, texto: (string?)null);
                if (!arquivo.Exists) return (chave, texto: "O ChatGPT ainda não deixou a última mensagem.");
                using var fs = new FileStream(e.UltimaMensagem, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var leitor = new StreamReader(fs, Encoding.UTF8);
                var buffer = new char[200_000];
                var lidos = leitor.ReadBlock(buffer, 0, buffer.Length);
                return (chave, texto: lidos == 0 ? "O ChatGPT ainda não deixou a última mensagem." : new string(buffer, 0, lidos));
            });
            if (ReferenceEquals(execucaoMostrada, e) && resultado.texto is { } texto)
            {
                ultimaMensagemLida = resultado.chave;
                NR.TextoUltimaMensagem.Text = texto;
            }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            if (ReferenceEquals(execucaoMostrada, e))
            {
                ultimaMensagemLida = null;
                NR.TextoUltimaMensagem.Text = "A última mensagem não pôde ser lida: " + Erro(x);
            }
        }
        finally { if (ReferenceEquals(lendoMensagem, e)) lendoMensagem = null; }
    }

    /// <summary>"Cancelar análise", com a confirmação do provedor. true = cancelou (o Codex foi encerrado, ou o processo do kit).</summary>
    internal async Task<bool> CancelarAnaliseAsync(ExecucaoEmCurso e)
    {
        // Ajustes › Inteligência artificial › "Confirmar antes de cancelar uma análise" (padrão: ligado, como sempre).
        if (ajustes.ConfirmarCancelar && !await Perguntas.Atual.ConfirmarAsync(FluxoNovoRelatorio.CancelarTitulo(e.Provedor),
                FluxoNovoRelatorio.CancelarTexto(e.Provedor), FluxoNovoRelatorio.CancelarAnalise, FluxoNovoRelatorio.Voltar))
            return false;
        var ok = await sessaoNR.CancelarAsync(e);
        if (!ok) MostrarMensagem(InfoBarSeverity.Warning, "A análise não foi cancelada", "O processo da análise do kit não foi encontrado (ele pode já ter terminado).");
        return ok;
    }

    async Task<FimAnalise> ConcluirAsync(ExecucaoEmCurso e)
    {
        // Começa dentro do comando Analisar (que está na vez da fila): o fim chega muito depois, fora dele, e a importação espera a vez como qualquer comando.
        naVez.Value = false;
        FimAnalise fim;
        try { fim = await e.Fim; }
        catch (Exception x) { fim = new FimAnalise("falhou", null, null, "A análise não pôde ser executada: " + Erro(x) + ". Veja o registro: " + e.Registro.Pasta + ".", null); }
        // O relógio deixa de consultar a pasta ao terminar a sessão. Espere a leitura em curso
        // e inclua os últimos arquivos da IA antes de exibir o resultado para abertura.
        if (lendoAchados.TryGetValue(e, out var leitura)) await leitura.Task;
        string? coberturaReauditoria = null;
        var incompatibilidades = false;
        var conferirIndices = false;
        var vaiAplicar = e.Reauditoria is not null && fim.Situacao == OrquestradorAnalise.AguardandoAplicacao;
        if (!fechada && !e.Abandonada && (ReferenceEquals(execucaoMostrada, e) || vaiAplicar))
        {
            var monitorFinal = await AtualizarAchadosAsync(e);
            if (vaiAplicar && monitorFinal is { Reauditoria: true } m)
                coberturaReauditoria = AvisoDaEntrega.CoberturaDaReauditoria(m.ReauditoriaIntegral, m.CoberturaConfirmada,
                    m.Auditoria.Feitos, m.Auditoria.Total, m.Revisao.Secoes, m.Revisao.Controles, m.Revisao.VersaoDivergente);
            // Uma retomada pode entregar um pacote antigo. A leitura deve pertencer a esta execução,
            // pois o monitor visível pode já estar exibindo outro processo quando a fila liberar a janela.
            if (e.Reauditoria is null && fim is { Situacao: "aguardando_abertura", AvisoCobertura: null } &&
                monitorFinal?.IdDaExecucao is { Length: > 0 } && OrquestradorAnalise.AvisoDeCobertura(monitorFinal) is { } aviso)
                fim = fim with { AvisoCobertura = aviso };
            if (!fechada && ReferenceEquals(execucaoMostrada, e)) RenderizarExecucao(e);
        }
        if (fim.Situacao == "aguardando_abertura" && fim.Documento is not null && e.PastaAnaliseChatGpt is { } trabalho)
        {
            try
            {
                var pacote = Path.Combine(trabalho, "relatorio.rpmvni");
                var espera = 1;
                // 2026-11-28: tentativas limitadas; a espera pela outra janela (até 3 min) fica fora da fila de comandos.
                const int maximoTentativas = 8;
                var tentativas = 0;
                var destinoSalvo = fim.Documento;
                while (!fechada && !e.Abandonada)
                {
                    e.Cancelamento.Token.ThrowIfCancellationRequested();
                    if (++tentativas > maximoTentativas)
                    {
                        fim = fim with { Mensagem = $"O Editor não confirmou a abertura do relatório. Confira o arquivo em {destinoSalvo}." };
                        break;
                    }
                    try
                    {
                        // Uma reauditoria que diverge da capa só pode ser conferida na sessão.
                        var destino = fim.Documento!;
                        destinoSalvo = destino;
                        var paraRevisao = e.Reauditoria is not null || MesmoRegistro(destino, pacote);
                        var hash = await Task.Run(() => EstadoDisco.Ler(destino).Sha256);
                        if (fim.Entrega?.Confere(destino, hash) != true)
                            throw new OrquestradorAnalise.PublicacaoEditada(destino);
                        var naJanela = await NaFilaAsync<bool?>(async () =>
                        {
                            e.Cancelamento.Token.ThrowIfCancellationRequested();
                            if (sessao is not null && MesmoRegistro(sessao.Caminho, destino) && sessao.Disco.Sha256 == hash) return true;
                            if (sessao is not null || novo is { Passo: PassoNovoDespacho.Conteudo or PassoNovoDespacho.Conferencia } or { Preparando: true } or { Gravando: true })
                                return null;
                            return await AbrirPacoteAsync(destino) && sessao is not null &&
                                MesmoRegistro(sessao.Caminho, destino) && sessao.Disco.Sha256 == hash;
                        });
                        e.Cancelamento.Token.ThrowIfCancellationRequested();
                        var abriu = naJanela ?? await JanelaEntrega.AbrirAsync(destino, hash, e.Cancelamento.Token);
                        if (!abriu) throw new IOException("O Editor ainda não confirmou a abertura do relatório.");
                        var situacao = paraRevisao ? "para_revisao" : "concluida";
                        fim = fim with { Situacao = situacao, Documento = destino };
                        // A abertura foi confirmada pela janela. Uma falha ao anotar
                        // esse fato não deve abrir nem publicar o pacote novamente.
                        try
                        {
                            if (!await Task.Run(() => DiarioAnaliseChatGpt.ConfirmarAbertura(trabalho, fim.Entrega, destino, hash)))
                                fim = fim with { AvisoDiario = DiarioAnaliseChatGpt.AvisoIndisponivel };
                            using var registro = RegistroExecucao.Abrir(e.Registro.Pasta, e.Processo.Pasta);
                            if (e.Reauditoria is { } revisao) RegistrarSituacaoDaReauditoria(registro, revisao, situacao);
                            else if (registro.ConfirmarEntrega(fim.Entrega!, situacao)) EsquecerPendenteChatGpt(e.Registro.Pasta);
                            else fim = fim with { AvisoDiario = DiarioAnaliseChatGpt.AvisoIndisponivel };
                        }
                        catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
                        {
                            RegistroErros.Gravar("entrega.registro", erro);
                            fim = fim with { AvisoDiario = DiarioAnaliseChatGpt.AvisoIndisponivel };
                        }
                        break;
                    }
                    catch (OrquestradorAnalise.PublicacaoEditada ex)
                    {
                        fim = fim with { Mensagem = ex.Message };
                        break;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        e.Cancelamento.Token.ThrowIfCancellationRequested();
                        RegistroErros.Gravar("entrega.abrir", ex);
                        await Task.Delay(TimeSpan.FromSeconds(espera), e.Cancelamento.Token);
                        espera = Math.Min(60, espera * 2);
                    }
                }
            }
            catch (OperationCanceledException) when (e.Cancelamento.IsCancellationRequested) { fim = fim with { Situacao = "cancelada" }; }
        }
        // 2026-11-30 (Reauditar): o pacote fica na pasta da execução; o resultado entra no relatório aberto como alteração
        // com histórico, sem desfazer as edições do analista (nada é publicado na etapa).
        if (fim.Situacao == OrquestradorAnalise.AguardandoAplicacao && e.Reauditoria is not null && fim.Documento is { } resultado && !fechada && !e.Abandonada)
        {
            try
            {
                // 2026-11-30: a aplicação obedece ao Cancelar (antes o Cancelar só parava a IA, que já tinha terminado). Sem prazo: ela espera
                // a vez na fila de comandos; cancelada antes da vez, não aplica nada depois (a conferência do token fica dentro da vez).
                var token = e.Cancelamento.Token;
                var aplicacao = AplicarResultadoDaIaAsync(e, resultado, token, coberturaReauditoria);
                if (await Task.WhenAny(aplicacao, Task.Delay(Timeout.Infinite, token)) != aplicacao)
                {
                    fim = fim with
                    {
                        Situacao = "cancelada",
                        Mensagem = "O resultado está pronto na pasta da execução, mas não entrou no relatório aberto. Peça de novo quando quiser.",
                    };
                    _ = aplicacao.ContinueWith(t => { if (t.Exception is { } x) RegistroErros.Gravar("reauditar.aplicar", x); }, TaskScheduler.Default);
                }
                else if (await aplicacao is { } ressalvas)
                {
                    (incompatibilidades, conferirIndices) = ressalvas;
                    fim = fim with { Situacao = "concluida", Documento = e.Reauditoria.RelatorioOriginal };
                }
                else fim = fim with { Mensagem = "O resultado está pronto na pasta da execução, mas o relatório não pôde ser aberto para recebê-lo. Abra o relatório e peça de novo." };
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                RegistroErros.Gravar("reauditar.aplicar", ex);
                fim = fim with { Situacao = "falhou", Mensagem = "O resultado não pôde entrar no relatório: " + Erro(ex) };
            }
        }
        e.ResultadoDaEntrega = fim;
        if (!fechada && ReferenceEquals(execucaoMostrada, e)) RenderizarExecucao(e);
        sessaoNR.Remover(e);
        e.Cancelamento.Dispose();
        if (e.Reauditoria is not null && !fechada) AtualizarComandos();   // 2026-11-29: "Reauditar" volta a valer para o relatório aberto
        if (fechada) return fim;
        if (e.Abandonada) { AtualizarTituloAnalise(); AtualizarBotoesNR(); return fim; }
        var notificacao = AvisoDaEntrega.Notificacao(fim.Situacao == "para_revisao", e.Reauditoria is not null,
            fim.AvisoCobertura, coberturaReauditoria, incompatibilidades, conferirIndices);
        // 2026-11-28: um registro ilegível ou outra falha depois do fim não pode deixar a pílula, os botões e o formulário presos.
        try
        {
            var paraRevisao = fim.Situacao == "para_revisao";
            var comRelatorio = (fim.Situacao == "concluida" || paraRevisao) && fim.Documento is not null;
            if (Provedores.PeloKit(e.Provedor) && !comRelatorio && !e.PausaSolicitada) EsquecerImportacaoPendente(e.Registro.Pasta);
            // Fica nos ajustes só o que dá para continuar (falha, cancelamento ou interrupção com a pasta da análise preservada).
            // 2026-12-03: a reauditoria (ou as vistas refeitas) que falha, para ou é cancelada não é uma análise a retomar nem a descartar: a
            // análise já foi entregue e a lista de análises a continuar fica como estava.
            var reauditoria = e.Reauditoria is not null;
            var continuavel = !reauditoria && fim.Situacao is "cota_esgotada" or "falhou" or "cancelada" or "sem_resultado" or "interrompida" or "aguardando_abertura"
                && await Task.Run(() => ContinuavelChatGpt(e.Processo.Pasta, e.Registro.Pasta));
            if (!reauditoria && !comRelatorio && !continuavel && !e.PausaSolicitada && fim.Situacao is not ("sem_resultado" or "aguardando_abertura")) EsquecerPendenteChatGpt(e.Registro.Pasta);
            if (ReferenceEquals(execucaoMostrada, e)) MostrarFormularioNR();
            // O relatório do plugin já foi aberto pela publicação acima (na janela ou na janela de entrega); aqui só o aviso.
            if (comRelatorio)
            {
                var nestaJanela = sessao is not null && MesmoRegistro(sessao.Caminho, fim.Documento!);
                if (paraRevisao)
                {
                    var capa = fim.Mensagem ?? "A capa indica outro processo. O relatório está disponível para conferência e não foi publicado na pasta do processo escolhido.";
                    var complemento = nestaJanela && AvisoDoModulo is { IsOpen: true, Severity: InfoBarSeverity.Warning or InfoBarSeverity.Informational } anterior
                        ? anterior.Message : fim.AvisoCobertura;
                    MostrarMensagem(InfoBarSeverity.Warning, "Confira a identificação do processo",
                        string.IsNullOrWhiteSpace(complemento) ? capa : capa + Environment.NewLine + complemento);
                }
                else if (!reauditoria && nestaJanela && fim.AvisoCobertura is { } cobertura && !TemAvisoNoModulo)
                    MostrarMensagem(InfoBarSeverity.Warning, AvisoDaEntrega.ConferenciaPendente, cobertura);
                else if (fim.AvisoDiario is { } avisoDiario && !TemAvisoNoModulo)
                    MostrarMensagem(InfoBarSeverity.Warning, "Relatório aberto", avisoDiario);
                NotificacoesWindows.Mostrar(AssuntoAviso.Analise, notificacao.Titulo,
                    Provedores.Nome(e.Provedor) + " · " + notificacao.Mensagem + (fim.AvisoDiario == null ? "" : " " + fim.AvisoDiario), e.Processo.Protocolo);
            }
            else
            {
                MostrarResultadoNR(e, fim, continuavel);
                if (!e.PausaSolicitada && fim.Situacao is "aguardando_abertura" or "cota_esgotada")
                {
                    var abertura = fim.Situacao == "aguardando_abertura";
                    var titulo = abertura ? "Abertura do relatório pendente" : "Cota da IA esgotada";
                    var proximo = reauditoria ? "O relatório não foi alterado. Consulte o registro da revisão."
                        : abertura ? "Confira no Editor o local do relatório salvo."
                        : continuavel ? "Use Retomar análise para continuar o trabalho salvo."
                        : "Confira o registro da análise em Relatórios.";
                    NotificacoesWindows.Mostrar(AssuntoAviso.Analise, titulo,
                        Provedores.Nome(e.Provedor) + " · " + proximo, e.Processo.Protocolo);
                }
            }
        }
        catch (Exception x) when (x is not OutOfMemoryException)
        {
            RegistroErros.Gravar("analise.concluir", x);
            if (!fechada)
            {
                if (ReferenceEquals(execucaoMostrada, e)) MostrarFormularioNR();
                MostrarMensagem(InfoBarSeverity.Error, "A análise terminou com um erro", "Não foi possível concluir o fim da análise: " + Erro(x) + ". Veja o registro: " + e.Registro.Pasta + ".");
            }
        }
        finally
        {
            if (!fechada)
            {
                RegistrarFimNaPilula(e, fim, coberturaReauditoria, notificacao);
                AtualizarTituloAnalise();
                AtualizarBotoesNR();
            }
        }
        if (fechada) return fim;
        try { await CarregarHistoricoAsync(); }
        catch (Exception x) when (x is not OutOfMemoryException) { RegistroErros.Gravar("analise.historico", x); }
        return fim;
    }

    static void RegistrarSituacaoDaReauditoria(RegistroExecucao registro, PedidoReauditoria revisao, string situacao)
    {
        if (revisao.EntradaNoRegistro is not { } tentativa) return;
        registro.Atualizar(o =>
        {
            if (o["reauditorias"] is System.Text.Json.Nodes.JsonArray lista &&
                lista.OfType<System.Text.Json.Nodes.JsonObject>().LastOrDefault(x => x["tentativa"]?.ToString() == tentativa) is { } entrada)
                entrada["situacao"] = situacao;
        });
    }

    /// <summary>A análise do ChatGPT a continuar com "Continuar a análise" (fim com falha, cancelamento ou decisão sem resposta, ou achada na reabertura).</summary>
    sealed record ContinuacaoChatGpt(Processo Processo, string Registro, Provedor Provedor = Provedor.ChatGpt);

    ContinuacaoChatGpt? continuarChatGpt;

    /// <summary>Dá para continuar a análise: o registro é de um plugin atual (analise-chatgpt ou analise-claude) e a pasta da análise nos dados do Editor
    /// ainda existe. Um registro do fluxo antigo nunca é continuado.</summary>
    static bool ContinuavelChatGpt(string pastaProcesso, string pastaRegistro) =>
        OrquestradorAnalise.RegistroAnaliseChatGpt(pastaRegistro)
        && Directory.Exists(OrquestradorAnalise.PastaAnaliseChatGpt(PastaDados.Raiz, pastaProcesso, pastaRegistro));

    void EsquecerPendenteChatGpt(string registro)
    {
        if (ajustes.ExecucoesChatGpt.RemoveAll(x => MesmoRegistro(x.Registro, registro)) > 0) SalvarAjustes();
    }

    /// <summary>Na abertura (2026-11-17): uma análise do ChatGPT que não terminou (o editor caiu ou a cota acabou) é oferecida para continuar de onde parou.</summary>
    static bool AnaliseEntregueSoComReauditoria(string registro)
    {
        try
        {
            var arquivo = Path.Combine(registro, "execucao.json");
            if (!File.Exists(arquivo) || System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(arquivo)) is not System.Text.Json.Nodes.JsonObject o) return false;
            return o["reauditorias"] is System.Text.Json.Nodes.JsonArray { Count: > 0 }
                && o["pmvrel"]?.GetValueKind() == System.Text.Json.JsonValueKind.String && File.Exists(o["pmvrel"]!.GetValue<string>());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { return false; }
    }

    internal async Task MostrarPendenciasDeAnaliseAsync()
    {
        await AtualizarReferenciasDeRegistroAsync(ajustes.ExecucoesChatGpt);
        await CarregarHistoricoAsync();
        if (fechada) return;
        // 2026-11-29: saiu a busca por "continuidade.json" (o fluxo antigo o gravava; o atual nunca grava, e a condição nunca valia).
        // As análises a continuar são as que o Editor registrou em ExecucoesChatGpt ao parar.
        foreach (var pend in ajustes.ExecucoesChatGpt.ToList())
        {
            if (!OrquestradorAnalise.RegistroAnaliseChatGpt(pend.Registro)) continue;
            if (sessaoNR.EmAndamento(pend.Processo)) continue;
            var historico = historicoAnalises.FirstOrDefault(h => MesmoRegistro(h.Registro, pend.Registro));
            if (historico is null) continue;
            if (historico is { Situacao: "descartada" } or { Situacao: "concluida" or "para_revisao", Pacote: not null })
            {
                EsquecerPendenteChatGpt(pend.Registro);
                continue;
            }
            // 2026-11-30: até a 5.3.2 a reauditoria entrava aqui e trocava a situação da análise; uma análise já entregue (com o relatório
            // publicado) que só tem reauditorias depois dela não é retomada: refazer seria repetir a análise inteira.
            if (await Task.Run(() => AnaliseEntregueSoComReauditoria(pend.Registro)))
            {
                EsquecerPendenteChatGpt(pend.Registro);
                continue;
            }
            var valido = await Task.Run(() => RegistroExecucao.MotivoInvalido(pend.Processo, pend.Registro) is not null
                ? false : RegistroExecucao.PastaDisponivel(pend.Registro));
            if (valido is null) continue;
            if (valido == false) { EsquecerPendenteChatGpt(pend.Registro); continue; }
            var processo = await ProcessoDaPastaAsync(pend.Processo);
            var ia = OrquestradorAnalise.ProvedorDoRegistro(pend.Registro) ?? Provedor.ChatGpt;
            if (await MostrarRecusaGuardadaAsync(ia, processo, pend.Registro)) break;
            if (historico.Situacao is "concluida" or "para_revisao")
            {
                var entrega = new ImportacaoPendente(ia, processo, pend.Registro, historico.Documento, historico.Pdf, historico.Situacao == "para_revisao");
                if (!importacoesPendentes.Any(i => MesmoRegistro(i.Registro, pend.Registro))) importacoesPendentes.Add(entrega);
                // Antes da abertura só sabemos que há um arquivo disponível. O manifesto é lido na importação.
                MostrarImportacaoPendente(entrega, FluxoNovoRelatorio.TextoKitTerminou(ia, processo),
                    entrega.ParaRevisao ? InfoBarSeverity.Warning : InfoBarSeverity.Informational);
                break;
            }
            continuarChatGpt = new ContinuacaoChatGpt(processo, pend.Registro, ia);
            var aviso = NR.AvisoResultado;
            aviso.Severity = InfoBarSeverity.Warning;
            aviso.Title = $"Uma análise com o {Provedores.Nome(ia)} ficou pela metade";
            aviso.Message = $"A análise de {FluxoNovoRelatorio.Identificacao(processo)} parou antes da entrega. Clique em \"Retomar análise\" para seguir de onde parou.";
            if (fechada) return;
            retomadaNoAviso = true;
            NR.BotaoImportarPendente.Visibility = Visibility.Collapsed;
            NR.BotaoMostrarRegistroResultado.Visibility = Visibility.Collapsed;
            aviso.AbrirAviso();
            if (!PaginaNovoRelatorioVisivel) MostrarAvisoDeRetomada(aviso, processo, pend.Registro);
            break;   // uma de cada vez: a próxima aparece na próxima abertura
        }
    }

    /// <summary>A análise terminou sem relatório: mostra o motivo e oferece acesso ao registro e à retomada quando disponível.</summary>
    static string NomeDaEtapaRefeita(ExecucaoEmCurso e) => "A reauditoria";

    void MostrarResultadoNR(ExecucaoEmCurso e, FimAnalise fim, bool continuavelChatGpt = false)
    {
        if (e.Reauditoria is not null)
        {
            // 2026-12-03: fim próprio da reauditoria, sem Retomar nem Descartar (o Descartar gravava "descartada" na análise já entregue).
            // ultimoResultadoNR e continuarChatGpt não mudam: os botões de retomada continuam valendo só para a análise a que pertencem.
            var etapa = NomeDaEtapaRefeita(e);
            var servico = Provedores.Nome(e.Provedor);
            var (gravidade, tituloDaEtapa) = fim.Situacao switch
            {
                "cancelada" => (InfoBarSeverity.Informational, $"{etapa} com o {servico} foi cancelada"),
                "cota_esgotada" => (InfoBarSeverity.Warning, $"A cota do {servico} acabou"),
                "interrompida" => (InfoBarSeverity.Error, $"{etapa} com o {servico} parou"),
                _ => (InfoBarSeverity.Error, $"{etapa} com o {servico} não foi concluída"),
            };
            var motivo = (fim.Mensagem ?? fim.Situacao).TrimEnd();
            MostrarMensagem(gravidade, tituloDaEtapa, motivo.Contains("de novo", StringComparison.OrdinalIgnoreCase) ? motivo
                : motivo + " O relatório aberto não foi alterado; peça de novo quando quiser.");
            return;
        }
        ultimoResultadoNR = e;
        continuarChatGpt = continuavelChatGpt ? new ContinuacaoChatGpt(e.Processo, e.Registro.Pasta, e.Provedor) : null;
        var aviso = NR.AvisoResultado;
        var nome = Provedores.Nome(e.Provedor);
        aviso.Severity = fim.Situacao == "cancelada" ? InfoBarSeverity.Informational : InfoBarSeverity.Error;
        aviso.Title = fim.Situacao switch
        {
            "cancelada" => $"A análise com o {nome} foi cancelada",
            "aguardando_abertura" => "Abertura do relatório pendente",
            "interrompida" => $"A análise com o {nome} parou",
            "cota_esgotada" => $"A cota do {nome} acabou",
            _ => $"A análise com o {nome} não gerou relatório",
        };
        if (fim.Situacao is "cota_esgotada" or "aguardando_abertura") aviso.Severity = InfoBarSeverity.Warning;
        aviso.Message = (fim.Mensagem ?? fim.Situacao)
            + (fim.Situacao == "falhou" && continuavelChatGpt ? " Use \"Retomar análise\" para seguir de onde parou." : "");
        retomadaNoAviso = e.PausaSolicitada || (Provedores.PeloKit(e.Provedor) && fim.Situacao is "falhou" or "interrompida" or "cota_esgotada" or "cancelada") || continuavelChatGpt;
        if (e.PausaSolicitada)
        {
            aviso.Severity = InfoBarSeverity.Informational;
            aviso.Title = $"Análise com {nome} pausada";
            aviso.Message = "O tempo ativo foi guardado. Retome a análise para continuar.";
        }
        NR.BotaoImportarPendente.Visibility = Visibility.Collapsed;
        NR.BotaoMostrarRegistroResultado.Visibility = Visibility.Visible;
        aviso.AbrirAviso();
        if (!PaginaNovoRelatorioVisivel)
        {
            if (continuavelChatGpt) MostrarAvisoDeRetomada(aviso, e.Processo, e.Registro.Pasta);
            else MostrarMensagem(aviso.Severity, aviso.Title, aviso.Message);
        }
    }

    void MostrarAvisoDeRetomada(InfoBar origem, Processo processo, string registro)
    {
        MostrarMensagem(origem.Severity, origem.Title, origem.Message);
        var aviso = AvisoDoModulo;
        var transparente = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        var acoes = new Button { Padding = MotorInterface.SemRecuo, BorderThickness = MotorInterface.SemBorda, IsTabStop = false, Background = transparente };
        foreach (var chave in new[] { "ButtonBackground", "ButtonBackgroundPointerOver", "ButtonBackgroundPressed", "ButtonBorderBrush", "ButtonBorderBrushPointerOver", "ButtonBorderBrushPressed" })
            acoes.Resources[chave] = transparente;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(acoes, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var botao = new Button { Content = "Retomar análise" };
        IconeDeAcao.SetGlifo(botao, Glifos.Executar);
        Dicas.Aplicar(botao, "Retomar análise", $"Continuar a análise de {FluxoNovoRelatorio.Identificacao(processo)}.");
        botao.Click += async (_, _) =>
        {
            botao.IsEnabled = false;
            try { await TentarAsync(() => AbrirHistoricoAsync(processo, registro)); }
            finally { botao.IsEnabled = true; }
        };
        // "Descartar" ao lado de "Retomar análise" (2026-12-11). O aviso só aceita um botão de ação: os dois vão dentro de um botão sem
        // visual próprio, que não recebe foco nem reage ao mouse.
        var descartar = new Button { Content = "Descartar" };
        IconeDeAcao.SetGlifo(descartar, Glifos.Excluir);
        Dicas.Aplicar(descartar, "Descartar", $"Tira a análise de {FluxoNovoRelatorio.Identificacao(processo)} da retomada. O que ela já produziu continua na pasta do processo.");
        descartar.Click += async (_, _) => await TentarAsync(() => ConfirmarDescarteAsync(processo, registro));
        var linha = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        linha.Children.Add(botao);
        linha.Children.Add(descartar);
        acoes.Content = linha;
        aviso.ActionButton = acoes;
    }

    // ---------- barra de título ----------

    /// <summary>"Analisando com o ChatGPT · 0001/2099 · 12 min" da execução mais antiga ("+N" com mais de uma); null sem execução.</summary>
    internal string? TituloAnalise
    {
        get
        {
            var ativas = sessaoNR.Execucoes.Where(e => !e.Abandonada).ToList();
            if (ativas.Count == 0) return null;
            var e = ativas[0];
            return FluxoNovoRelatorio.TituloExecucao(e.Provedor, e.Processo, e.TempoAtivo)
                   + (ativas.Count > 1 ? " +" + (ativas.Count - 1).ToString(CultureInfo.InvariantCulture) : "");
        }
    }

    void AtualizarTituloAnalise()
    {
        if (fechada) return;
        var titulo = TituloAnalise;
        if (titulo is not null)
        {
            // Em andamento: o texto vem do serviço ("Analisando com o Claude · 19486/2026 · 13 min"), em duas linhas.
            fimNaPilula = null;
            relogioFimPilula?.Stop();
            var corte = titulo.IndexOf(" · ", StringComparison.Ordinal);
            MostrarPilulaAnalise(EstadoPilulaAnalise.EmAndamento, corte < 0 ? titulo : titulo[..corte], corte < 0 ? "" : titulo[(corte + 3)..], null);
            if (!relogioAnalise.IsRunning) relogioAnalise.Start();
            return;
        }
        relogioAnalise.Stop();
        if (fimNaPilula is { } f)
            MostrarPilulaAnalise(f.Estado, f.Estado switch
            {
                EstadoPilulaAnalise.Concluida => "Análise concluída",
                EstadoPilulaAnalise.ConferenciaPendente => f.Titulo,
                EstadoPilulaAnalise.Pausada => "Análise pausada",
                _ => "Análise",
            }, f.Detalhe, f.Mensagem);
        else MostrarPilulaAnalise(EstadoPilulaAnalise.Inativa, "", "", null);
    }

    /// <summary>O fim da execução na pílula (redesign 2026-11-17), com o processo e o tempo que ela levou. Cancelada não fica: a pílula some.</summary>
    void RegistrarFimNaPilula(ExecucaoEmCurso e, FimAnalise fim, string? coberturaReauditoria, AvisoDaEntrega notificacao)
    {
        var cobertura = e.Reauditoria is null ? fim.AvisoCobertura : coberturaReauditoria;
        EstadoPilulaAnalise? estado = fim.Situacao switch
        {
            "concluida" when fim.Documento is not null && notificacao.Tom == TomDaEntrega.Atencao => EstadoPilulaAnalise.ConferenciaPendente,
            "concluida" when fim.Documento is not null => EstadoPilulaAnalise.Concluida,
            "concluida" => EstadoPilulaAnalise.Erro,   // terminou sem relatório para importar (o motivo fica no Novo relatório)
            "interrompida" or "cota_esgotada" or "aguardando_abertura" => EstadoPilulaAnalise.Pausada,
            "falhou" or "sem_resultado" => EstadoPilulaAnalise.Erro,
            _ => null,
        };
        if (estado is null or EstadoPilulaAnalise.Erro) { fimNaPilula = null; return; }
        var titulo = FluxoNovoRelatorio.TituloExecucao(e.Provedor, e.Processo, e.TempoAtivo);
        var corte = titulo.IndexOf(" · ", StringComparison.Ordinal);
        fimNaPilula = (estado.Value, corte < 0 ? FluxoNovoRelatorio.Identificacao(e.Processo) : titulo[(corte + 3)..],
            estado == EstadoPilulaAnalise.ConferenciaPendente ? cobertura ?? notificacao.Mensagem : fim.Mensagem, notificacao.Titulo);
        // A concluída sai sozinha depois de um minuto (o relatório já foi aberto ou oferecido em "Relatório pronto").
        relogioFimPilula?.Stop();
        if (estado is not (EstadoPilulaAnalise.Concluida or EstadoPilulaAnalise.ConferenciaPendente)) return;
        relogioFimPilula ??= DispatcherQueue.GetForCurrentThread().CreateTimer();
        relogioFimPilula.Interval = TimeSpan.FromMinutes(1);
        relogioFimPilula.IsRepeating = false;
        relogioFimPilula.Tick -= AoVencerFimPilula;
        relogioFimPilula.Tick += AoVencerFimPilula;
        relogioFimPilula.Start();
    }

    void AoVencerFimPilula(DispatcherQueueTimer t, object o)
    {
        if (fimNaPilula is { Estado: EstadoPilulaAnalise.Concluida or EstadoPilulaAnalise.ConferenciaPendente }) { fimNaPilula = null; AtualizarTituloAnalise(); }
    }

    /// <summary>Pinta a pílula: o anel (na cor de destaque do Windows) gira só em andamento; nos outros estados, o ícone do estado na cor
    /// semântica do tema (sucesso, atenção, crítico). O texto completo vai na dica e no nome para o Narrador.</summary>
    void MostrarPilulaAnalise(EstadoPilulaAnalise estado, string principal, string detalhe, string? mensagem)
    {
        estadoPilula = estado;
        TextoBotaoAnalise.Text = principal;
        DetalheBotaoAnalise.Text = detalhe.Length == 0 ? "" : "· " + detalhe;
        DetalheBotaoAnalise.Visibility = detalhe.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var emAndamento = estado == EstadoPilulaAnalise.EmAndamento;
        HaloDoMonitor.Ativo = emAndamento;
        AnelAnalise.IsActive = emAndamento;
        AnelAnalise.Visibility = emAndamento ? Visibility.Visible : Visibility.Collapsed;
        static Visibility Se(bool v) => v ? Visibility.Visible : Visibility.Collapsed;
        IconeAnaliseConcluida.Visibility = Se(estado == EstadoPilulaAnalise.Concluida);
        IconeAnalisePausada.Glyph = estado == EstadoPilulaAnalise.ConferenciaPendente ? Glifos.Avisos : Glifos.Pausado;
        IconeAnalisePausada.Visibility = Se(estado is EstadoPilulaAnalise.Pausada or EstadoPilulaAnalise.ConferenciaPendente);

        var nome = estado switch
        {
            EstadoPilulaAnalise.EmAndamento => "Análise em andamento",
            EstadoPilulaAnalise.Concluida => "Análise concluída",
            EstadoPilulaAnalise.ConferenciaPendente => principal,
            EstadoPilulaAnalise.Pausada => "Análise pausada",
            _ => "Análise",
        };
        var descricao = estado switch
        {
            EstadoPilulaAnalise.EmAndamento => $"{principal} · {detalhe}. Abre a tela que acompanha a análise que a IA está fazendo agora.",
            EstadoPilulaAnalise.Concluida => $"{detalhe}. Clique para dispensar.",
            EstadoPilulaAnalise.ConferenciaPendente => $"{detalhe}. {mensagem} Clique para dispensar.",
            _ => $"{detalhe}. {mensagem ?? ""} Clique para ver o resultado no Novo relatório.".Replace("  ", " ", StringComparison.Ordinal),
        };
        Dicas.Aplicar(BotaoAnalise, nome, descricao);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(BotaoAnalise, estado == EstadoPilulaAnalise.Inativa ? nome
            : estado == EstadoPilulaAnalise.ConferenciaPendente ? $"{nome}. {descricao}" : $"{nome}: {principal}, {detalhe}");
        BotaoAnalise.Visibility = estado == EstadoPilulaAnalise.Inativa ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- fechar e reabrir ----------

    /// <summary>Confirma a pausa das análises, guarda a retomada e encerra os processos pertencentes à sessão.</summary>
    /// <param name="tratadas">As execuções já perguntadas/informadas neste fechamento (a segunda checagem, na fila, só olha as novas).</param>
    internal async Task<bool> PodeFecharComAnalisesAsync(HashSet<ExecucaoEmCurso>? tratadas = null)
    {
        var ativas = sessaoNR.Execucoes.Where(e => !e.Abandonada && tratadas?.Contains(e) != true).ToList();
        foreach (var e in ativas)
        {
            // Ajustes › Inteligência artificial › "Avisar ao fechar…" desligado: fecha e cancela sem perguntar.
            if (ajustes.ConfirmarFechar && !await Perguntas.Atual.ConfirmarAsync(FluxoNovoRelatorio.FecharTitulo, FluxoNovoRelatorio.TextoFechar(e.Provedor, e.Processo), FluxoNovoRelatorio.FecharSim, FluxoNovoRelatorio.FecharNao))
                return false;
        }
        foreach (var e in ativas)
        {
            await sessaoNR.CancelarAsync(e);
            await Task.WhenAny(e.Fim, Task.Delay(TimeSpan.FromSeconds(5)));
            // Pausada ao fechar (2026-11-17): fica nos ajustes para a reabertura perguntar se retoma de onde parou.
            // 2026-12-03: a reauditoria não entra (a reabertura retomaria a análise inteira, já entregue).
            if (e.Reauditoria is null && !ajustes.ExecucoesChatGpt.Any(x => MesmoRegistro(x.Registro, e.Registro.Pasta)))
                ajustes.ExecucoesChatGpt.Add(new ExecucaoClaudePendente(e.Processo.Pasta, e.Registro.Pasta));
            SalvarAjustes();
        }
        tratadas?.UnionWith(ativas);
        return true;
    }

    /// <summary>"Retomar a análise?" na reabertura: continuar com o plugin original ou agora não (null). Um registro do fluxo antigo é recusado com
    /// <see cref="RetomadaLegada"/>.</summary>
    async Task<(Provedor? Ia, bool Descartada)> PerguntarRetomadaAsync(Processo processo, string registro, Provedor original, string? motivo = null)
    {
        if (OrquestradorAnalise.ProvedorDoRegistro(registro) != original)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Análise histórica", RetomadaLegada);
            return (null, false);
        }
        Provedor[] provedores = [original];
        var itens = provedores.Select(p => $"Retomar com o {Provedores.Nome(p)}").Append("Agora não").ToArray();
        var texto = $"A análise de {FluxoNovoRelatorio.Identificacao(processo)} com o {Provedores.Nome(original)} parou"
            + (string.IsNullOrWhiteSpace(motivo) ? "." : $": {motivo}")
            + " A retomada usa as rodadas já confirmadas no registro.";
        var instrucao = pedidosNR.ParaRetomar(processo.Pasta);
        texto += instrucao is null ? " Será usado o pedido gravado nesta análise."
            : string.IsNullOrWhiteSpace(instrucao) ? " O pedido foi limpo no formulário."
            : "\nPedido atualizado: " + instrucao;
        var item = await Task.Run(() => AnaliseHistorica.Ler(processo, registro));
        var podeDescartar = item is not null && await PodeDescartarAsync(item);
        if (fechada) return (null, false);
        var indice = await Perguntas.Atual.EscolherNaListaAsync(FluxoNovoRelatorio.RetomarTitulo, texto, itens, 0, "Retomar", podeDescartar ? "Descartar análise" : "");
        if (podeDescartar && indice == itens.Length)
        {
            return (null, await ConfirmarDescarteAsync(item));
        }
        return (indice is int i && i >= 0 && i < provedores.Length ? provedores[i] : null, false);
    }

    /// <summary>Continua a análise do registro (sem anexos novos); a retomada só vale com o plugin que fez a análise.</summary>
    Task<ExecucaoEmCurso?> ContinuarComOutraIaAsync(Provedor p, Processo processo, string pastaRegistro, bool usarPedidoDoFormulario = true) => NaFilaAsync(async () =>
    {
        await LerPecasAsync();
        var iniciada = await AnalisarComPerfilAsync(p, processo, [], usarPedidoDoFormulario ? pedidosNR.ParaRetomar(processo.Pasta) : null, enviados: null, registroAnterior: pastaRegistro);
        if (iniciada is not null)
        {
            var alvo = continuarChatGpt?.Registro ?? ultimoResultadoNR?.Registro.Pasta;
            if (retomadaNoAviso && alvo is not null && MesmoRegistro(alvo, pastaRegistro))
            {
                continuarChatGpt = null;
                retomadaNoAviso = false;
                NR.AvisoResultado.IsOpen = false;
            }
            else if (!retomadaNoAviso && NR.BotaoImportarPendente.Tag is AcaoEntrega entrega && MesmoRegistro(entrega.Pendente.Registro, pastaRegistro))
                NR.AvisoResultado.IsOpen = false;
        }
        return iniciada;
    });

    async Task AtualizarReferenciasDeRegistroAsync(List<ExecucaoClaudePendente> pendentes)
    {
        var alterou = false;
        foreach (var item in pendentes.ToArray())
        {
            var atual = await Task.Run(() => ControlesDoProcesso.RegistroAtual(item.Processo, item.Registro));
            var indice = pendentes.IndexOf(item);
            if (indice < 0 || MesmoRegistro(item.Registro, atual)) continue;
            var migrado = item with { Registro = atual };
            if (pendentes.Contains(migrado)) pendentes.RemoveAt(indice);
            else pendentes[indice] = migrado;
            alterou = true;
        }
        if (alterou) SalvarAjustes();
    }

    static bool MesmoRegistro(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    /// <summary>A análise sai da lista do "Importar relatório".</summary>
    void EsquecerImportacaoPendente(string registro) => importacoesPendentes.RemoveAll(i => MesmoRegistro(i.Registro, registro));

    /// <summary>"Importar relatório" à vista (na página e, fora dela, na mensagem do módulo, sem apagar o motivo de uma falha que já esteja lá).</summary>
    async Task ResolverEntregaPendenteAsync(AcaoEntrega? acao)
    {
        if (acao is null) return;
        var c = acao.Pendente;
        if (acao.Corrigir)
        {
            if (await Task.Run(() => RegistroExecucao.MotivoDaRecusaAtual(c.Processo.Pasta, c.Provedor, c.Registro)) is null)
            {
                await ImportarPendenteAsync(c with { Documento = null, Pdf = null });
                return;
            }
            if (await ContinuarComOutraIaAsync(c.Provedor, c.Processo, c.Registro, usarPedidoDoFormulario: false) is not null)
                importacoesPendentes.RemoveAll(i => MesmoRegistro(i.Registro, c.Registro));
        }
        else await ImportarPendenteAsync(c);
    }

    async Task<bool> MostrarRecusaGuardadaAsync(Provedor ia, Processo processo, string registro)
    {
        var motivo = await Task.Run(() => RegistroExecucao.MotivoDaRecusaAtual(processo.Pasta, ia, registro));
        if (motivo is null) return false;
        var pendente = new ImportacaoPendente(ia, processo, registro, null, null);
        if (!importacoesPendentes.Any(i => MesmoRegistro(i.Registro, registro))) importacoesPendentes.Add(pendente);
        MostrarImportacaoPendente(pendente, motivo, InfoBarSeverity.Error, corrigir: true);
        return true;
    }

    void MostrarImportacaoPendente(ImportacaoPendente imp, string mensagem, InfoBarSeverity severidade, bool corrigir = false)
    {
        if (fechada) return;
        var aviso = NR.AvisoResultado;
        aviso.Severity = severidade;
        aviso.Title = severidade == InfoBarSeverity.Error ? "O relatório não foi importado"
            : imp.ParaRevisao ? "Versão para revisão disponível" : "Relatório disponível para importar";
        aviso.Message = mensagem;
        var acao = corrigir ? "Corrigir entrega e retomar" : "Importar relatório";
        var alvo = new AcaoEntrega(imp, corrigir);
        NR.BotaoImportarPendente.Tag = alvo;
        NR.BotaoImportarPendente.Content = acao;
        AutomationPropertiesNome(NR.BotaoImportarPendente, acao);
        NR.BotaoImportarPendente.Visibility = Visibility.Visible;
        retomadaNoAviso = false;
        NR.BotaoMostrarRegistroResultado.Visibility = Visibility.Collapsed;
        aviso.AbrirAviso();
        if (!PaginaNovoRelatorioVisivel)
        {
            var modulo = AvisoDoModulo;
            if (modulo.IsOpen && modulo.Severity == InfoBarSeverity.Error && modulo.ActionButton != null) return;
            MostrarMensagem(severidade, aviso.Title, mensagem);
            var botao = new Button { Content = acao };
            IconeDeAcao.SetGlifo(botao, Glifos.ImportarAnalise);
            AutomationPropertiesNome(botao, acao);
            Dicas.Aplicar(botao, acao, mensagem);
            botao.Click += async (_, _) => await TentarAsync(() => ResolverEntregaPendenteAsync(alvo));
            modulo.ActionButton = botao;
        }
    }

    /// <summary>"Importar relatório": a do Claude que terminou com o editor fechado procura o <c>delivery.json</c> do kit (mais novo que o início da execução);
    /// a que já tem o documento (a importação de antes não aconteceu) só importa. A pendência só sai da lista (e dos ajustes) depois de importar; uma falha ou
    /// um cancelamento deixa o "Importar relatório" à vista para tentar de novo.</summary>
    internal async Task<bool> ImportarPendenteAsync(ImportacaoPendente imp)
    {
        NR.AvisoResultado.IsOpen = false;
        if (imp.Documento is not null) return await ImportarAsync(imp);
        if (await Task.Run(() => RegistroExecucao.MotivoInvalido(imp.Processo.Pasta, imp.Registro)) is { } invalido)
        {
            EsquecerImportacaoPendente(imp.Registro);
            MostrarMensagem(InfoBarSeverity.Warning, "Uma análise guardada nos ajustes foi descartada", invalido);
            return false;
        }
        if (await Task.Run(() => LerInicio(imp.Registro)) is not { } inicio)
        {
            EsquecerImportacaoPendente(imp.Registro);
            MostrarMensagem(InfoBarSeverity.Warning, "O relatório não foi importado", FluxoNovoRelatorio.TextoSemInicio(imp.Processo, imp.Registro, Provedores.PeloKit(imp.Provedor) ? imp.Provedor : Provedor.Claude));
            return false;
        }
        var doKit = imp.Provedor;
        var r = await Task.Run(() => RecuperacaoAnaliseLocal.EntregaPublicada(imp.Processo.Pasta, Path.GetFileName(imp.Registro))
            ?? ResultadoAnalise.Localizar(imp.Processo.Pasta, doKit, inicio.UtcDateTime, imp.Registro));
        if (r.Documento is null)
        {
            MostrarImportacaoPendente(imp, r.Motivo ?? "", InfoBarSeverity.Error);
            return false;
        }
        return await ImportarAsync(imp with { Documento = r.Documento, Pdf = r.Pdf, ParaRevisao = r.ParaRevisao });
    }

    /// <summary>Importa o documento que o kit declarou e abre o <c>.rpmvni</c>; só então a pendência sai e o registro recebe o <c>.rpmvni</c>.
    /// <paramref name="abrirDireto"/> (lido na vez da fila) false ⇒ só cria o <c>.rpmvni</c> e mostra "Relatório pronto" com "Abrir relatório";
    /// null = gesto do usuário ("Importar relatório"): abre.</summary>
    async Task<bool> ImportarAsync(ImportacaoPendente imp, Func<bool>? abrirDireto = null, Action<string>? aoRecusar = null)
    {
        var abriu = false;
        ImportacaoRecusadaException? recusa = null;
        var pmvrel = await NaFilaAsync(async () =>
        {
            abriu = abrirDireto?.Invoke() ?? true;
            if (string.Equals(Path.GetExtension(imp.Documento), ".rpmvni", StringComparison.OrdinalIgnoreCase))
            {
                var pacote = imp.Documento!;
                if (!File.Exists(pacote)) return null;
                // A abertura já registra o recente. Recusa ou cancelamento mantém a entrega pendente.
                if (abriu) return await AbrirPacoteAsync(pacote) ? sessao?.Caminho : null;
                RegistrarRecente(pacote);
                return pacote;
            }
            return await ImportarAnaliseParaAsync(imp.Processo, imp.Documento!, abriu, e => recusa = e);
        });
        if (pmvrel is null)
        {
            if (!importacoesPendentes.Any(i => MesmoRegistro(i.Registro, imp.Registro))) importacoesPendentes.Add(imp);
            else importacoesPendentes[importacoesPendentes.FindIndex(i => MesmoRegistro(i.Registro, imp.Registro))] = imp;
            if (recusa?.Sha256 is { } sha)
            {
                aoRecusar?.Invoke(recusa.Message);
                try
                {
                    var erros = recusa.Erros;
                    await Task.Run(() =>
                    {
                        using var registro = RegistroExecucao.Abrir(imp.Registro, imp.Processo.Pasta);
                        registro.RecusarEntrega(imp.Provedor, imp.Documento!, sha, erros);

                    });
                    MostrarImportacaoPendente(imp, string.Join(Environment.NewLine, erros.Take(8)), InfoBarSeverity.Error, corrigir: true);
                    return false;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    MostrarImportacaoPendente(imp, recusa.Message + Environment.NewLine + "Falha ao registrar a recusa: " + Erro(ex), InfoBarSeverity.Error);
                    return false;
                }
            }
            MostrarImportacaoPendente(imp, FluxoNovoRelatorio.TextoNaoImportado(imp.Provedor, imp.Processo), InfoBarSeverity.Error);
            return false;
        }
        EsquecerImportacaoPendente(imp.Registro);
        EsquecerPendenteChatGpt(imp.Registro);
        try
        {
            using var registro = RegistroExecucao.Abrir(imp.Registro, imp.Processo.Pasta);
            registro.Atualizar(o =>
            {
                o["pmvrel"] = pmvrel;
                o["document"] = imp.Documento;
                o["situacao"] = imp.ParaRevisao ? "para_revisao" : "concluida";
            });
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or InvalidOperationException) { System.Diagnostics.Debug.WriteLine("[registro] " + x.Message); }
        // A fila pode já ter passado para outro relatório quando esta continuação recuperar a janela.
        if (fechada || abriu && (sessao is null || !MesmoRegistro(sessao.Caminho, pmvrel))) return true;
        if (AvisoDaEntrega.Importacao(imp.Provedor, pmvrel, imp.Pdf, abriu, imp.ParaRevisao, TemAvisoNoModulo) is { } aviso)
        {
            if (abriu) MostrarAvisoDaEntrega(aviso);
            else MostrarRelatorioPronto(aviso, pmvrel);
        }
        return true;
    }

    void MostrarAvisoDaEntrega(AvisoDaEntrega aviso) =>
        MostrarMensagem(aviso.Tom switch
        {
            TomDaEntrega.Atencao => InfoBarSeverity.Warning,
            TomDaEntrega.Sucesso => InfoBarSeverity.Success,
            _ => InfoBarSeverity.Informational,
        }, aviso.Titulo, aviso.Mensagem);

    /// <summary>"Relatório pronto" no módulo à vista, com "Abrir relatório" (na fila, como Abrir; quem decide abrir é o usuário).</summary>
    void MostrarRelatorioPronto(AvisoDaEntrega aviso, string pmvrel)
    {
        if (fechada) return;
        MostrarAvisoDaEntrega(aviso);
        var botao = new Button { Content = FluxoNovoRelatorio.AbrirRelatorio };
        IconeDeAcao.SetGlifo(botao, Glifos.Abrir);
        AutomationPropertiesNome(botao, FluxoNovoRelatorio.AbrirRelatorio);
        Dicas.Aplicar(botao, FluxoNovoRelatorio.AbrirRelatorio, "Abre o relatório que a IA acabou de montar, para revisar.");
        botao.Click += async (_, _) => await AbrirRelatorioProntoAsync(pmvrel);
        AvisoDoModulo.ActionButton = botao;
        RelatorioPronto = pmvrel;
    }

    /// <summary>O último "Relatório pronto" oferecido (o roteiro aperta "Abrir relatório" por aqui).</summary>
    internal string? RelatorioPronto { get; private set; }

    internal Task AbrirRelatorioProntoAsync(string pmvrel) => NaFilaAsync(() => TentarAsync(async () =>
    {
        AvisoDoModulo.IsOpen = false;
        await AbrirPacoteAsync(pmvrel);
    }));

    async Task<Processo> ProcessoDaPastaAsync(string pasta)
    {
        var raiz = ajustes.PastaProcessosEfetiva;
        try
        {
            var achado = await Task.Run(() => Directory.Exists(raiz)
                ? Processos.Listar(raiz, CancellationToken.None).Itens.FirstOrDefault(p => string.Equals(Path.GetFullPath(p.Pasta), Path.GetFullPath(pasta), StringComparison.OrdinalIgnoreCase))
                : null);
            if (achado is not null) return achado;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new Processo(pasta, Path.GetFileName(pasta.TrimEnd('\\')), null, null, null);
    }

    static DateTimeOffset? LerInicio(string pastaRegistro) => RegistroExecucao.LerInicio(pastaRegistro);
}

internal sealed record SugestaoProcesso(Processo Processo)
{
    public string Rotulo => Processo.Protocolo is { } numero ? numero + " · " + (Processo.Requerente ?? Processo.NomePasta) : Processo.NomePasta;
}
