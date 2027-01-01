using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Novo despacho (Tarefa 16; desenho §10.2–§10.9): o menu "Novo despacho ▾" de Despachos, Processos e Relatórios (só os tipos do
/// registro do kit, desabilitados com o motivo quando o modelo falta ou não confere), a página Novo despacho no lugar da lista de Despachos
/// (origem → prévia editável → conferência das páginas do PDF → gravar na pasta do processo) e o "Gerar PDF" de um despacho do editor que
/// ficou só em DOCX. Nada é gravado na pasta do processo antes de "Gravar na pasta do processo"; o kit é só lido. Os botões da página passam
/// pela fila de comandos; só o "Cancelar" da espera não (ele interrompe o preparo que está na vez).</summary>
public sealed partial class MainWindow
{
    SessaoNovoDespacho? novo;
    ModelosDisponiveis? modelos;
    string? kitLido;
    Task tarefaDosModelos = Task.CompletedTask, tarefaDoRecibo = Task.CompletedTask;
    string? docxSemPdf;
    Entrega? ultimaEntrega;
    IConversorPdf? conversor;
    bool preenchendoNovo;
    /// <summary>A IA responde a uma instrução da caixa acima da prévia (null = nenhuma); fechar ou descartar o despacho a cancela.</summary>
    CancellationTokenSource? iaDaInstrucao;
    /// <summary>A IA resume as exigências do despacho montado a partir do relatório (2026-12-07; null = nenhum resumo em curso); fechar,
    /// descartar ou trocar o relatório o cancela, e o botão "Cancelar o resumo" da faixa também.</summary>
    CancellationTokenSource? iaDoResumo;
    /// <summary>Alguma IA está respondendo sobre o despacho (instrução ou resumo): nada de gerar nem de exigência nova enquanto isso.</summary>
    bool IaRespondendo => iaDaInstrucao is not null || iaDoResumo is not null;
    /// <summary>A correção automática está em curso: o relatório é carregado sem o resumo da IA (entram as exigências como estão no relatório).</summary>
    bool automatico;

    PaginaNovoDespacho N => PaginaDeNovoDespacho;

    // ---------- acessores ----------
    internal PaginaNovoDespacho NovoDespacho => PaginaDeNovoDespacho;
    internal SessaoNovoDespacho? DespachoEmEdicao => novo;
    /// <summary>Quem converte o DOCX em PDF: o que o computador tiver, o Word primeiro e o LibreOffice depois (o roteiro troca por um ausente
    /// para o caso "sem conversor").</summary>
    internal IConversorPdf Conversor
    {
        // Um perfil do LibreOffice só, persistente, em <dados>\lo (Ruling T16-C4): a 1ª conversão inicializa o perfil; as seguintes o reaproveitam.
        // 2026-12-06: o Word (Office) é o conversor principal; o LibreOffice fica de reserva para quem não tem Office ou se o Word falhar.
        get => conversor ??= new ConversorPreferido(new ConversorWord(),
            new ConversorLibreOffice(ConversorLibreOffice.Localizar(ajustes.Soffice), raizPerfil: Path.Combine(PastaDados.Raiz, "lo")));
        set => conversor = value;
    }
    /// <summary>A data local de hoje (a da etapa nova); o roteiro fixa.</summary>
    internal Func<DateOnly> Hoje { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);
    internal string PastaKitEfetiva => ajustes.PastaKitEfetiva;
    internal Entrega? UltimaEntrega => ultimaEntrega;
    internal Button BotaoAbrirPdfGravado => PaginaDeDespachos.BotaoAbrirPdfGravado;
    internal bool PaginaNovoDespachoVisivel => novoDespachoCriado?.Visibility == Visibility.Visible;

    void IniciarNovoDespacho()
    {
        foreach (var id in new[] { ComandosApp.DespachosNovoCorrecao, ComandosApp.DespachosNovoAprovacao, ComandosApp.DespachosNovoEntrega, ComandosApp.DespachosNovoDevolucao, ComandosApp.DespachosNovoGenerico })
        {
            var tipo = ComandosApp.TipoDoNovoDespacho(id)!.Value;
            manipuladores[id] = async () => await AbrirNovoDespachoAsync(tipo);
        }
        manipuladores[ComandosApp.DespachosNovoCorrecaoAutomatica] = async () => await AbrirCorrecaoAutomaticaAsync();
        manipuladores[ComandosApp.DespachosRascunhos] = MostrarRascunhosAsync;
        manipuladores[ComandosApp.DespachosGerarPdf] = async () => { if (docxSemPdf is { } d) await AbrirGerarPdfAsync(d); };
        manipuladores[ComandosApp.DespachosAdicionarExigencia] = () =>
        {
            if (PodeAdicionarExigencia)
                AdicionarExigenciaNaFolha();
            return Task.CompletedTask;
        };
    }

    void IniciarPaginaNovoDespacho()
    {
        var n = N;
        foreach (var t in RegistroModelos.TiposEmitidos)
            n.CaixaTipo.Items.Add(new ComboBoxItem { Content = RegistroModelos.Rotulo(t), Tag = t });
        n.CaixaTipo.SelectionChanged += (_, _) =>
        {
            if (!preenchendoNovo && n.CaixaTipo.SelectedItem is ComboBoxItem { Tag: TipoDespacho t }) NaOrigem(() => TrocarTipoNaVezAsync(t));
        };
        n.CaixaProcesso.SelectionChanged += (_, _) =>
        {
            if (!preenchendoNovo && n.CaixaProcesso.SelectedItem is ComboBoxItem { Tag: Processo p }) NaOrigem(() => TrocarProcessoNaVezAsync(p));
        };
        // 2026-12-02: busca do processo (número, ano ou nome), com o filtro do Novo relatório sobre os processos da lista.
        n.CaixaBuscaProcesso.TextChanged += (_, e) =>
        {
            if (e.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
            var todos = n.CaixaProcesso.Items.OfType<ComboBoxItem>().Select(i => i.Tag).OfType<Processo>().ToList();
            var termo = n.CaixaBuscaProcesso.Text;
            var achados = termo.Trim().Length == 0 ? []
                : ListasPastas.FiltrarNovoRelatorio(todos, termo, null).Itens.Select(i => new SugestaoProcesso(i.Processo)).ToArray();
            n.CaixaBuscaProcesso.ItemsSource = achados;
            n.CaixaBuscaProcesso.IsSuggestionListOpen = achados.Length > 0;
        };
        n.CaixaBuscaProcesso.QuerySubmitted += (_, e) =>
        {
            var escolhido = e.ChosenSuggestion as SugestaoProcesso
                ?? (n.CaixaBuscaProcesso.ItemsSource as SugestaoProcesso[] is { Length: 1 } unico ? unico[0] : null);
            if (escolhido is null) return;
            // Selecionar na lista dispara a troca de processo (SelectionChanged), como a escolha à mão.
            n.CaixaProcesso.SelectedItem = n.CaixaProcesso.Items.OfType<ComboBoxItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, escolhido.Processo));
            n.CaixaBuscaProcesso.Text = "";
            n.CaixaBuscaProcesso.ItemsSource = null;
        };
        n.BotaoNovoProcesso.Click += (_, _) => NaOrigem(NovoProcessoNoDespachoAsync);
        n.BotaoSemProcesso.Click += (_, _) => NaOrigem(DespachoSemProcessoAsync);
        n.CaixaRelatorio.SelectionChanged += (_, _) =>
        {
            if (!preenchendoNovo && n.CaixaRelatorio.SelectedItem is ComboBoxItem { Tag: string c }) NaOrigem(() => TrocarRelatorioNaVezAsync(c));
        };
        n.CaixaEtapa.SelectionChanged += (_, _) =>
        {
            if (!preenchendoNovo && n.CaixaEtapa.SelectedItem is ComboBoxItem { Tag: EtapaDespacho e }) NaOrigem(() => TrocarEtapaNaVezAsync(e));
        };
        // Correções 2026-11-15: editar direto na prévia, exigência escrita à mão, pasta nova e instrução para a IA.
        n.PedirAIaNoEditor = PedirAIaNoEditorAsync;
        LigarGruposDoDespacho();
        n.BotaoNovaPasta.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(CriarPastaNovaNaVezAsync));
        n.BotaoEscolherRelatorio.Click += (_, _) => NaOrigem(EscolherRelatorioNaVezAsync);
        n.BotaoAutomatico.Click += (_, _) => NaOrigem(AutomaticoNoPainelNaVezAsync);
        n.InstruirDocumento = instrucao => AplicarInstrucaoAsync(instrucao);
        n.RevisarDocumento = acao => AplicarInstrucaoAsync("", acao);
        n.CancelarInstrucao += CancelarInstrucaoDoDespacho;
        n.EstadoIaNaFolhaAlterado += () =>
        {
            if (!fechada && novo is { } s) HabilitarGerar(s);
        };
        n.MenuDespachoPedido += ponto => Faixa.AbrirMenuDespacho(n.DocumentoEditavel, ponto);
        n.RascunhosPedidos += async () => await ExecutarComandoAsync(ComandosApp.DespachosRascunhos);
        n.PrimeiraExigencia += () =>
        {
            if (PodeAdicionarExigencia && novo!.Rascunho!.Pendencias.All(p => !p.Incluida))
                AdicionarExigenciaNaFolha(novo.Rascunho.GrupoPadrao);
        };
        n.DocumentoEditavel.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => AtualizarVisibilidadeDaFaixa());
        n.BotaoGerar.Click += async (_, _) => await GerarEConferirAsync();
        n.BotaoInterromper.Click += (_, _) => novo?.Interromper(); // fora da fila: o preparo que ele interrompe está na vez
        n.BotaoVoltar.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(() => { VoltarParaEdicao(); return Task.CompletedTask; }));
        // A releitura da lista depois de gravar pode falhar (pasta na rede): o aviso fica na tela, sem exceção solta.
        n.BotaoGravar.Click += async (_, _) => await TentarAsync(() => GravarDespachoAsync());
        Task FecharPainel() => NaFilaAsync(() => TentarAsync(async () => { await SairDoNovoDespachoAsync(); }));
        n.BotaoCancelar.Click += async (_, _) => await FecharPainel();
        n.FecharOrigem.Click += async (_, _) => await FecharPainel();
        n.BotaoMarcarTodas.Click += (_, _) => { foreach (var c in n.CaixasDasPaginas) c.IsChecked = true; };
    }

    void LigarEntregaDoDespacho(PaginaDespachos d)
    {
        d.BotaoAbrirDocxGravado.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(() => { AbrirNoPrograma(ultimaEntrega?.Docx); return Task.CompletedTask; }));
        d.BotaoAbrirPdfGravado.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(() => { AbrirNoPrograma(ultimaEntrega?.Pdf); return Task.CompletedTask; }));
        d.BotaoMostrarGravado.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(() =>
        {
            if (ultimaEntrega is { } e) AberturaExterna.MostrarNoExplorador(e.Docx);
            return Task.CompletedTask;
        }));
    }

    void IniciarKitNosAjustes()
    {
        PaginaDeAjustes.BotaoEscolherKit.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(async () =>
        {
            if (await Perguntas.Atual.EscolherPastaAsync() is { } pasta) DefinirPastaKit(pasta);
        }));
        PaginaDeAjustes.BotaoKitPadrao.Click += async (_, _) => await NaFilaAsync(() => TentarAsync(() => { DefinirPastaKit(null); return Task.CompletedTask; }));
        MostrarKitNosAjustes();
    }

    /// <summary>Uma troca na origem (tipo, processo, relatório, etapa) entra na fila.</summary>
    void NaOrigem(Func<Task> acao) => _ = NaFilaAsync(() => TentarAsync(acao));

    // ---------- registro de modelos do kit e a faixa ----------

    /// <summary>Lê o registro do kit em segundo plano se a pasta do kit mudou desde a última leitura (ou se <paramref name="forcar"/>).</summary>
    Task AtualizarModelosAsync(bool forcar)
    {
        var kit = ajustes.PastaKitEfetiva;
        if (!forcar && kitLido == kit) return tarefaDosModelos;
        kitLido = kit;
        return tarefaDosModelos = LerModelosAsync(kit);
    }

    /// <summary>O registro de modelos (desenho §10.1), lido de novo; a faixa e a página Ajustes passam a mostrar o que ele diz.</summary>
    async Task<ModelosDisponiveis> LerModelosAsync(string kit)
    {
        ModelosDisponiveis m;
        try
        {
            // Auditoria 2026-11-28: os modelos vêm sempre de 02 - MODELOS DE DOCUMENTOS do kit.
            var fontes = FontesDosModelosAtuais(kit);
            m = await Task.Run(() => FormularioDespacho.IncluirModelos(RegistroModelos.Ler(fontes, kit), kit));
        }
        catch (Exception e)
        {
            var motivo = "O registro de modelos do kit não pôde ser lido (" + Erro(e) + ").";
            m = new ModelosDisponiveis([], new Dictionary<TipoDespacho, string> { [TipoDespacho.Correcao] = motivo, [TipoDespacho.Aprovacao] = motivo });
        }
        if (fechada || !string.Equals(kit, ajustes.PastaKitEfetiva, StringComparison.Ordinal)) return m;
        modelos = m;
        kitLido = kit;
        MostrarKitNosAjustes();
        AtualizarComandos();
        return m;
    }

    IReadOnlyList<FonteModelos> FontesDosModelosAtuais(string kit)
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ")))
            return [FontesModelos.DoKitAtual(kit)];
        var instalado = ComponentesDoKit.FonteDoKit(OrigensDoKitDoComputador()).KitLocal;
        var pastas = string.IsNullOrWhiteSpace(ajustes.PastaKit)
            ? new[] { instalado, Ajustes.PastaKitPadrao }
            : new[] { kit, instalado, Ajustes.PastaKitPadrao };
        return pastas.Distinct(StringComparer.OrdinalIgnoreCase).Select(FontesModelos.DoKitAtual).ToArray();
    }

    /// <summary>Ajustes › Pasta do kit PMVNI (null = a padrão): vale na hora; o registro é lido de novo.</summary>
    internal void DefinirPastaKit(string? pasta)
    {
        var qgisAnterior = ajustes.PastasQgis;
        ajustes.PastaKit = string.IsNullOrWhiteSpace(pasta) ? null : pasta;
        SalvarAjustes();
        AplicarPastaKit(qgisAnterior);
    }

    void AplicarPastaKit(PastasDaBase qgisAnterior)
    {
        if (qgisAnterior != ajustes.PastasQgis) InvalidarBaseImoveis();
        AtualizarAjustesDasBases();
        modelos = null;
        MostrarKitNosAjustes();
        AtualizarComandos();
        _ = AtualizarModelosAsync(forcar: true);
        AtualizarAgentes();   // o kit tem a versão e a política do análise pro
    }

    // 2026-12-06: os cartões da Biblioteca de modelos são montados em MainWindow.Ajustes.cs (MostrarBibliotecaDeModelos).
    void MostrarKitNosAjustes() => MostrarBibliotecaDeModelos();

    void AtualizarComandosNovoDespacho()
    {
        AtualizarVisibilidadeDaFaixa();
        var compondo = novo is not null;
        Faixa.Habilitar(ComandosApp.DespachosNovo, novo is not { Gravando: true });
        Faixa.Habilitar(ComandosApp.DespachosRascunhos, novo is not { Gravando: true });
        foreach (var (id, t) in new[] { (ComandosApp.DespachosNovoCorrecao, TipoDespacho.Correcao), (ComandosApp.DespachosNovoCorrecaoAutomatica, TipoDespacho.Correcao),
                     (ComandosApp.DespachosNovoAprovacao, TipoDespacho.Aprovacao), (ComandosApp.DespachosNovoEntrega, TipoDespacho.Entrega),
                     (ComandosApp.DespachosNovoDevolucao, TipoDespacho.Devolucao), (ComandosApp.DespachosNovoGenerico, TipoDespacho.Generico) })
        {
            var motivo = modelos is { } m ? FluxoNovoDespacho.MotivoDesabilitado(t, m, novo is { Gravando: true }) : "Lendo os modelos do kit…";
            Faixa.Habilitar(id, motivo is null);
            despachosCriados?.Vazio.HabilitarAcao(id, motivo); // os botões da tela vazia seguem a faixa
            Faixa.DefinirDica(id, motivo ?? (ComandosApp.EhCorrecaoAutomatica(id)
                ? "Despacho de correção com todos os itens pendentes do relatório mais recente do processo, direto para a conferência"
                : "Novo despacho de " + RegistroModelos.Rotulo(t).ToLower(Formatos.Cultura) + " a partir do relatório revisado"));
        }
        Faixa.Habilitar(ComandosApp.DespachosGerarPdf, !compondo && docxSemPdf is not null);
        Faixa.Habilitar(ComandosApp.DespachosAdicionarExigencia, PodeAdicionarExigencia);
    }

    /// <summary>Despachos mostra a lista ou, com um despacho em edição, a página Novo despacho no lugar dela.</summary>
    void AtualizarPaginasDeDespachos()
    {
        var despachos = moduloAtual == Modulo.Despachos;
        if (despachos && novo is null) PaginaDeDespachos.Visibility = Visibility.Visible;
        else if (despachosCriados is { } lista) lista.Visibility = Visibility.Collapsed;
        if (despachos && novo is not null) PaginaDeNovoDespacho.Visibility = Visibility.Visible;
        else if (novoDespachoCriado is { } editor) editor.Visibility = Visibility.Collapsed;
        AtualizarMolduraDasPaginas();
        if (despachos) RegistrarPaginaVisitada();
    }

    // ---------- Gerar PDF: o despacho escolhido ----------

    /// <summary>O DOCX do despacho escolhido que tem recibo do editor com <c>sem_pdf_motivo</c> e ainda não tem o PDF (lido em segundo plano).</summary>
    void AtualizarDespachoSemPdf()
    {
        var escolhido = despachoEscolhido;
        docxSemPdf = null;
        if (escolhido is null) { tarefaDoRecibo = Task.CompletedTask; return; }
        tarefaDoRecibo = LerReciboAsync(escolhido);
    }

    async Task LerReciboAsync(LinhaDespacho escolhido)
    {
        string? docx = null;
        try { docx = await Task.Run(() => DocxSemPdfDe(escolhido.Despacho)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (fechada || !ReferenceEquals(despachoEscolhido, escolhido)) return;
        docxSemPdf = docx;
        AtualizarComandos();
    }

    static string? DocxSemPdfDe(Despacho d)
    {
        foreach (var docx in d.Arquivos.Where(a => string.Equals(Path.GetExtension(a), ".docx", StringComparison.OrdinalIgnoreCase)))
        {
            var recibo = ReciboDespacho.CaminhoDe(docx);
            if (!File.Exists(recibo) || File.Exists(Path.ChangeExtension(docx, ".pdf"))) continue;
            try
            {
                var r = ReciboDespacho.Ler(recibo);
                if (r["recibo_versao"] is JsonValue v && v.TryGetValue<int>(out var versao) && versao == ReciboDespacho.Versao
                    && r["sem_pdf_motivo"] is JsonValue m && m.TryGetValue<string>(out var motivo) && motivo.Length > 0)
                    return docx;
            }
            // Uma chave duplicada só falha ao acessar o JsonObject. Continue a busca nos outros recibos da pasta.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException
                or InvalidOperationException or InvalidDataException) { }
        }
        return null;
    }

    // ---------- abrir ----------

    /// <summary>"Novo despacho ▸ tipo" (o menu de qualquer módulo): na fila de comandos, com a origem do módulo atual.</summary>
    internal Task<bool> NovoDespachoAsync(TipoDespacho t) => NaFilaAsync(() => AbrirNovoDespachoAsync(t));

    /// <summary>Abre a página no módulo Despachos com a origem sugerida (<see cref="FluxoNovoDespacho.Sugerir"/>) e, se nada impede, já no
    /// passo 2. true = o rascunho está pronto para editar; false = a página ficou no passo 1 (o motivo à vista) ou não abriu.</summary>
    async Task<bool> AbrirNovoDespachoAsync(TipoDespacho t, FichaRascunho? retomar = null)
    {
        if (retomar is null && !automatico && novo is { SoPdf: false, Preparando: false, Gravando: false } atual
            && atual.Passo != PassoNovoDespacho.Conferencia && atual.Tipo != t)
        {
            await TrocarTipoNaVezAsync(t);
            return atual.Tipo == t && atual.Rascunho is not null;
        }
        if (!await SairDoNovoDespachoAsync()) return false;
        var kit = ajustes.PastaKitEfetiva;
        kitLido = kit;
        // O registro é a autoridade (desenho §10.1): lido de novo a cada abertura do Novo despacho.
        var leitura = LerModelosAsync(kit);
        tarefaDosModelos = leitura;
        var lidos = await leitura;
        if (FluxoNovoDespacho.MotivoDesabilitado(t, lidos, false) is { } motivo)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Novo despacho indisponível", motivo);
            return false;
        }
        var origem = moduloAtual;
        var selecionado = origem switch
        {
            Modulo.Processos => processoEscolhido,
            Modulo.Despachos => despachoEscolhido?.Despacho.Processo ?? processoEscolhido,
            _ => null,
        };
        var aberto = origem == Modulo.Relatorios ? sessao?.Caminho : null;
        await MudarModuloAsync(Modulo.Despachos);
        if (moduloAtual != Modulo.Despachos) return false;

        var s = SessaoNovoDespacho.Novo(t, kit, Path.Combine(PastaDados.Raiz, "despachos"));
        var solicitado = retomar;
        s.LerGuardado = (p, tipo) =>
        {
            var lido = RascunhosGuardados.Ler(RaizRascunhos, p.Pasta, tipo);
            // O relatório pode demorar a abrir. A conferência da versão vale no instante de montar a folha.
            var esperado = solicitado;
            solicitado = null;
            if (esperado is not null && tipo == esperado.Tipo && MesmoDespacho(esperado) && lido?.Ficha.Sha256 != esperado.Sha256)
                throw new InvalidOperationException("O rascunho mudou. Abra a lista novamente para conferir a versão atual.");
            return lido;
        };
        novo = s;
        PaginaDeDespachos.AvisoGravado.IsOpen = false;
        N.Reiniciar("Novo despacho");
        AtualizarPaginasDeDespachos();
        AtualizarComandos();
        N.MostrarEspera(OperacaoEditor.Ler);
        try
        {
            var raiz = ajustes.PastaProcessosEfetiva;
            var hoje = Hoje();
            var (processos, sugestao, modelo) = await Task.Run(() =>
            {
                EmissaoDespacho.LimparOrfas(s.RaizTrabalho);
                IReadOnlyList<Processo> lista = Directory.Exists(raiz) ? Processos.Listar(raiz, CancellationToken.None).Itens : [];
                OrigemSugerida sug;
                if (retomar is not null)
                {
                    sug = FluxoNovoDespacho.Retomar(retomar, lista, PastaSemProcesso, hoje);
                    if (sug.Processo is { } avulso && !lista.Contains(avulso)) lista = [.. lista, avulso];
                }
                else sug = FluxoNovoDespacho.Sugerir(origem, selecionado, aberto, lista, p => Processos.Detalhar(p, CancellationToken.None, Pmvni.Agentes.ControlesDoProcesso.RaizLegada(p.Pasta)).Relatorios, hoje);
                return (lista, sug, SessaoNovoDespacho.LerModelo(lidos, t));
            });
            if (!ReferenceEquals(novo, s)) return false;
            s.DefinirModelo(modelo);
            s.Processos = processos;
            PreencherOrigem(s);
            if (sugestao.Processo is not { } p)
            {
                if (retomar is not null)
                {
                    N.MostrarAviso(InfoBarSeverity.Warning, "Processo indisponível",
                        "Confira o acesso à pasta do processo e a raiz configurada em Ajustes. O rascunho foi mantido.");
                    return false;
                }
                N.MostrarAviso(InfoBarSeverity.Informational, "Escolha o processo",
                    processos.Count == 0 ? "Nenhum processo foi encontrado na pasta de processos (" + raiz + ")." : "Escolha na lista o processo do despacho.");
                return false;
            }
            return await CarregarProcessoAsync(s, p, sugestao.Pacote, sugestao.Etapa, retomar is not null);
        }
        finally
        {
            if (ReferenceEquals(novo, s)) N.MostrarEspera(null);
        }
    }

    /// <summary>O processo escolhido: os relatórios base e as etapas; depois o relatório (o sugerido ou o mais novo).</summary>
    async Task<bool> CarregarProcessoAsync(SessaoNovoDespacho s, Processo p, string? pacote, EtapaDespacho? etapa, bool retomando = false)
    {
        var hoje = Hoje();
        var (relatorios, etapas, sugerida) = await Task.Run(() => SessaoNovoDespacho.LerProcesso(p, hoje));
        if (!await ResolverJanelaDoDespachoAsync(s)) return false;
        EncerrarConsultasDoDespacho();
        s.DefinirProcesso(p, relatorios, etapas, etapa ?? sugerida);
        if (!retomando) pacote ??= FluxoNovoDespacho.MaisNovo(relatorios);
        else if (pacote is not null) s.RelatoriosEscolhidos.Add(pacote);
        PreencherOrigem(s);
        N.MostrarPasso(PassoNovoDespacho.Origem, false);
        N.MostrarBloqueios([]);
        // Despacho não depende de relatório (correções 2026-11-15): sem .rpmvni, começa em branco com o cabeçalho do processo.
        if (pacote is null) return MontarSemRelatorio(s);
        return await CarregarPacoteAsync(s, pacote);
    }

    /// <summary>O relatório base: sempre a versão gravada (o aberto com alterações é gravado antes); bloqueios param no passo 1; o aviso da
    /// aprovação pede confirmação; senão, o rascunho (passo 2).</summary>
    async Task<bool> CarregarPacoteAsync(SessaoNovoDespacho s, string caminho, bool substituir = false, bool reler = false)
    {
        void RelatorioRecusado(string motivo)
        {
            if (!ReferenceEquals(novo, s)) return;
            // A caixa muda antes da leitura. Volte à origem do rascunho que continua na tela.
            PreencherOrigem(s);
            if (s.Rascunho is not null && iaDoResumo is not null)
                MostrarMensagem(InfoBarSeverity.Warning, "O relatório não foi trocado", motivo);
            else if (s.Rascunho is not null)
                N.MostrarAviso(InfoBarSeverity.Warning, "O relatório não foi trocado", motivo);
            else
            {
                N.CaixaRelatorio.SelectedIndex = -1;
                N.MostrarBloqueios([motivo]);
                MostrarPassoAtual(s);
            }
        }

        N.MostrarBloqueios([]);
        if (sessao is { } aberta && string.Equals(Path.GetFullPath(aberta.Caminho), Path.GetFullPath(caminho), StringComparison.OrdinalIgnoreCase)
            && aberta.Estado != EstadoGravacao.Salvo && !(aberta.Estado == EstadoGravacao.SomenteLeitura && !aberta.TemAlteracoesNaoGravadas))
        {
            if (!await GravarAgoraAsync())
            {
                RelatorioRecusado(FluxoNovoDespacho.NaoSalvou);
                return false;
            }
        }
        if (!ReferenceEquals(novo, s) || s.Processo is not { } processo) return false;
        PacoteAberto pacote;
        IReadOnlyList<string> bloqueios, avisos;
        try
        {
            var tipo = s.Tipo;
            (pacote, bloqueios, avisos) = await Task.Run(() =>
            {
                var lido = Pacote.Ler(caminho);
                return (lido, ConteudoDespacho.Bloqueios(tipo, lido, processo),
                    ConteudoDespacho.Avisos(tipo, lido.Conteudo.Projeto));
            });
        }
        catch (Exception e) when (e is PacoteInvalidoException or IOException or UnauthorizedAccessException)
        {
            RelatorioRecusado("O relatório " + Path.GetFileName(caminho) + " não pôde ser lido: " + Erro(e));
            return false;
        }
        if (!await ResolverJanelaDoDespachoAsync(s)) return false;
        // O automático só pode abandonar o rascunho depois de ler e validar o relatório.
        if ((substituir || reler) && bloqueios.Count > 0)
        {
            if (s.Rascunho is not null) RelatorioRecusado(string.Join(Environment.NewLine, bloqueios));
            else N.MostrarBloqueios(bloqueios);
            return false;
        }
        if (substituir && FluxoNovoDespacho.TemEdicoes(s.Rascunho) &&
            !await Perguntas.Atual.ConfirmarAsync("Substituir o despacho pelo relatório?",
                "As exigências e os campos que você já editou neste despacho serão trocados pelos do relatório.", "Substituir", "Continuar editando", destrutiva: true))
            return false;
        if (!ReferenceEquals(novo, s)) return false;
        // Na releitura após conflito, uma recusa mantém o rascunho e a origem anterior intactos.
        if (reler)
            foreach (var aviso in avisos)
                if (!await Perguntas.Atual.ConfirmarAsync("Emitir a aprovação?", aviso, "Emitir mesmo assim", "Voltar", destrutiva: false)
                    || !ReferenceEquals(novo, s)) return false;
        EncerrarConsultasDoDespacho();
        s.DefinirPacote(caminho, pacote, bloqueios);
        PreencherOrigem(s);
        if (bloqueios.Count > 0)
        {
            N.MostrarBloqueios(bloqueios);
            MostrarPassoAtual(s);
            return false;
        }
        foreach (var aviso in avisos)
        {
            if (!reler && !await Perguntas.Atual.ConfirmarAsync("Emitir a aprovação?", aviso, "Emitir mesmo assim", "Voltar", destrutiva: false))
            {
                if (ReferenceEquals(novo, s)) N.CaixaRelatorio.SelectedIndex = -1;
                MostrarPassoAtual(s);
                return false;
            }
            s.AvisosConfirmados.Add(aviso);
        }
        if (!ReferenceEquals(novo, s)) return false;
        // GuardarRascunho só substitui a cópia em disco quando o novo rascunho já estiver montado.
        if (substituir) s.EsquecerEdicoes();
        s.Montar();
        PreencherConteudo(s);
        MostrarPassoAtual(s);
        AvisarRecuperado(s);
        // 2026-12-07: relatório anexado, as exigências entram montadas pelo editor (ResumoExigencias, sem IA) e a IA as reescreve de forma
        // resumida, por assunto; se ela falhar, fica o despacho determinístico com o motivo à vista. A correção automática espera o resumo
        // antes de gerar; no fluxo comum ele roda em paralelo (a tela já mostra o rascunho e permite cancelar).
        if (s.PedeResumoIa)
        {
            if (automatico)
            {
                N.MostrarEspera(null); // a folha com o rascunho determinístico e o "Cancelar o resumo" ficam à vista enquanto a IA responde
                await ResumirComIaAsync(s);
            }
            else _ = ResumirComIaAsync(s);
        }
        return true;
    }

    // ---------- resumo da IA (2026-12-07) ----------

    void CancelarResumo()
    {
        var atual = iaDoResumo;
        iaDoResumo = null;
        atual?.Cancel();
    }

    bool AvisarResumoEmAndamento()
    {
        if (iaDoResumo is not { } atual) return false;
        N.MostrarAviso(InfoBarSeverity.Informational, FluxoNovoDespacho.TituloResumindo,
            "Aguarde ou cancele o resumo antes de pedir outro ajuste.", FluxoNovoDespacho.RotuloCancelarResumo,
            () => { if (ReferenceEquals(iaDoResumo, atual)) atual.Cancel(); });
        return true;
    }

    void CancelarInstrucaoDoDespacho()
    {
        if (iaDaInstrucao is not { } atual) return;
        iaDaInstrucao = null;
        atual.Cancel();
        if (fechada) return;
        N.EstadoInstrucao(false);
        if (novo is { } s) HabilitarGerar(s);
        AtualizarDesfazerDoDespacho();
    }

    void EncerrarConsultasDoDespacho()
    {
        // O aviso e a ação de tentar novamente pertencem ao rascunho que está saindo.
        N.AvisoMensagem.IsOpen = false;
        N.AvisoMensagem.ActionButton = null;
        if (novo is { } s) s.MotivoSemResumo = null;
        CancelarResumo();
        CancelarInstrucaoDoDespacho();
        N.OcultarDocumento(trocarDespacho: true);
    }

    /// <summary>A IA reescreve o despacho montado a partir do relatório de forma resumida (<see cref="IaDespacho.PromptResumo"/>): a entrada
    /// é a lista determinística (as pendências incluídas, já sem excluídos e ocultos) e a resposta troca as exigências do rascunho
    /// (<see cref="RascunhoDespacho.SubstituirExigencias"/>), com Desfazer, mantendo protocolo, requerente e assunto. Enquanto responde, a
    /// faixa diz "Resumindo…" com "Cancelar o resumo". A resposta é descartada se o despacho foi editado ou saiu da edição no meio. Em
    /// qualquer falha (sem programa, login vencido, erro, tempo, resposta inválida ou vazia, cancelamento) fica o despacho determinístico,
    /// com o motivo e "Tentar o resumo de novo". Nenhum erro da IA derruba o editor.</summary>
    async Task ResumirComIaAsync(SessaoNovoDespacho s)
    {
        if (fechada || !ReferenceEquals(novo, s) || s is not { Passo: PassoNovoDespacho.Conteudo, Preparando: false, Rascunho: { } r }) return;
        CancelarResumo();
        var cancelar = new CancellationTokenSource();
        iaDoResumo = cancelar;
        s.MotivoSemResumo = null;
        N.MostrarAviso(InfoBarSeverity.Informational, FluxoNovoDespacho.TituloResumindo, FluxoNovoDespacho.Resumindo(r),
            FluxoNovoDespacho.RotuloCancelarResumo, () => { try { cancelar.Cancel(); } catch (ObjectDisposedException) { } });
        HabilitarGerar(s);
        AtualizarDesfazerDoDespacho();
        var itens = r.Pendencias.Count(p => p.Incluida);
        string? motivo = null;
        try
        {
            var retrato = r.Salvar();
            var pecas = await LerPecasAsync();
            cancelar.Token.ThrowIfCancellationRequested();
            // A IA e o modelo de Ajustes › Inteligência artificial › Modelos de IA, com o tempo-limite do resumo.
            var ia = PrepararIa(pecas, IaDespacho.LimiteResumo);
            var saida = await IaDespacho.PerguntarAsync(ia.Claude, ia.Codex, IaDespacho.PromptResumo(r), cancelar.Token, null, null, ia.Opcoes);
            cancelar.Token.ThrowIfCancellationRequested();
            if (fechada || !ReferenceEquals(novo, s) || !ReferenceEquals(s.Rascunho, r)) return;
            await N.ConcluirDigitacaoAsync();
            cancelar.Token.ThrowIfCancellationRequested();
            if (fechada || !ReferenceEquals(novo, s) || !ReferenceEquals(s.Rascunho, r)) return;
            if (s.Passo != PassoNovoDespacho.Conteudo || s.Preparando) motivo = FluxoNovoDespacho.ResumoDescartadoSaiu;
            else if (N.GrupoAguardandoIa || !r.Salvar().Igual(retrato)) motivo = FluxoNovoDespacho.ResumoDescartadoEdicao;
            else if (IaDespacho.LerResumo(saida, r) is not { } novas) motivo = IaDespacho.Ler(saida) is null ? FluxoNovoDespacho.ResumoInvalido : FluxoNovoDespacho.ResumoVazio;
            else
            {
                MudarRascunho(r, () =>
                {
                    r.SubstituirExigencias(novas);
                    r.DefinirResumoIa(true);
                });
                iaDoResumo = null; // o "Gerar" do redesenho abaixo já vale
                N.MostrarAviso(InfoBarSeverity.Success, FluxoNovoDespacho.TituloResumido, FluxoNovoDespacho.Resumido(r, itens));
                PreencherConteudo(s);
                return;
            }
        }
        catch (Exception) when (cancelar.IsCancellationRequested)
        {
            // Cancelado pelo botão: o motivo fica à vista; pelo fechamento ou pela troca do relatório: nada a dizer.
            if (!fechada && ReferenceEquals(novo, s) && ReferenceEquals(s.Rascunho, r) && ReferenceEquals(iaDoResumo, cancelar)) motivo = FluxoNovoDespacho.ResumoCancelado;
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("ia", e);
            motivo = e is InvalidOperationException or IOException ? e.Message : "a chamada à IA falhou: " + Erro(e);
        }
        finally
        {
            if (ReferenceEquals(iaDoResumo, cancelar)) iaDoResumo = null;
            cancelar.Dispose();
            if (!fechada && ReferenceEquals(novo, s))
            {
                HabilitarGerar(s);
                AtualizarDesfazerDoDespacho();
            }
        }
        if (motivo is null || fechada || !ReferenceEquals(novo, s) || !ReferenceEquals(s.Rascunho, r)) return;
        s.MotivoSemResumo = motivo;
        N.MostrarAviso(InfoBarSeverity.Warning, FluxoNovoDespacho.TituloExigenciasSemIa, FluxoNovoDespacho.ExigenciasSemIa(r, motivo),
            FluxoNovoDespacho.RotuloTentarResumo, () =>
            {
                if (ReferenceEquals(novo, s) && ReferenceEquals(s.Rascunho, r) && r.Pendencias.Any(p => p.Incluida)) _ = ResumirComIaAsync(s);
            });
    }

    // ---------- correção automática (2026-11-16) ----------

    /// <summary>"Novo despacho ▸ Correção automática" (de Relatórios, Processos ou Despachos), na fila de comandos: abre o Novo despacho de
    /// correção com o processo e o relatório da origem (o aberto em Relatórios, ou o mais recente do processo escolhido), monta todas as
    /// exigências dos itens pendentes (situação efetiva diferente de ATENDE; excluídos ficam de fora) e segue direto para a conferência.
    /// true = as páginas estão prontas para conferir; false = parou antes, com o motivo à vista.</summary>
    async Task<bool> AbrirCorrecaoAutomaticaAsync()
    {
        automatico = true;
        try
        {
            // O despacho que já estava em edição só é trocado se o usuário aceitou descartá-lo (SairDoNovoDespachoAsync): com
            // "Continuar editando" (ou durante a gravação) a página não abriu uma sessão nova, e a correção automática não pode seguir
            // gerando e indo para a conferência em cima do rascunho antigo.
            var antes = novo;
            await AbrirNovoDespachoAsync(TipoDespacho.Correcao);
            if (novo is null || ReferenceEquals(novo, antes)) return false;
            return await ConcluirAutomaticoAsync();
        }
        finally { automatico = false; }
    }

    /// <summary>O botão "Criar automaticamente a partir do relatório" do painel (tipo Correção): usa o relatório escolhido na caixa ou, sem
    /// ele, o mais recente do processo; o que já foi editado só é trocado depois de confirmar.</summary>
    async Task AutomaticoNoPainelNaVezAsync()
    {
        if (novo is not { SoPdf: false, Tipo: TipoDespacho.Correcao } s || s.Passo == PassoNovoDespacho.Conferencia || s.Preparando) return;
        var caminho = FluxoNovoDespacho.RelatorioDoAutomatico(s.Pacote is null ? null : s.CaminhoPacote, s.Relatorios);
        automatico = true;
        try
        {
            if (s.Processo is not null && caminho is not null && !await CarregarPacoteAsync(s, caminho, substituir: true)) return;
            await ConcluirAutomaticoAsync();
        }
        finally { automatico = false; }
    }

    /// <summary>Depois de a origem ser lida: gera e mostra a conferência, ou para onde for preciso com a mensagem do
    /// <see cref="FluxoNovoDespacho.PlanejarAutomatico"/> (sem processo, sem relatório, relatório que não serve, falta preencher).</summary>
    async Task<bool> ConcluirAutomaticoAsync()
    {
        // A página não abriu (modelo indisponível, troca de módulo recusada): o motivo já está à vista.
        if (novo is not { SoPdf: false, Tipo: TipoDespacho.Correcao } s) return false;
        // Relatório ilegível ou que não pôde ser salvo: o motivo já está na faixa de bloqueio, mesmo sem a sessão ter o pacote.
        var plano = N.AvisoBloqueio.IsOpen && s.Bloqueios.Count == 0
            ? FluxoNovoDespacho.PlanejarAutomatico(s.Processo, "", [N.AvisoBloqueio.Message], null)
            : FluxoNovoDespacho.PlanejarAutomatico(s.Processo, s.Pacote is null ? null : s.CaminhoPacote, s.Bloqueios, s.Rascunho);
        if (plano.Destino == DestinoAutomatico.Conferir)
        {
            await GerarEConferirNaVezAsync();
            // Não gerou (erro ou cancelado): a mensagem do preparo fica; nada de "despacho criado".
            if (!ReferenceEquals(novo, s) || s.Passo != PassoNovoDespacho.Conferencia
                || !FluxoNovoDespacho.ConferenciaPronta(s.Preparacao, N.CaixasDasPaginas.Count)) return false;
        }
        // 2026-12-07: o resumo da IA que não entrou é dito junto com o resultado (as exigências saíram como estão no relatório).
        var semResumo = s.MotivoSemResumo is { } m ? " As exigências entraram sem o resumo da IA: " + m.TrimEnd('.') + "." : "";
        N.MostrarAviso(plano.Destino == DestinoAutomatico.Conferir ? InfoBarSeverity.Success : InfoBarSeverity.Warning, plano.Titulo, plano.Mensagem + semResumo);
        return plano.Destino == DestinoAutomatico.Conferir;
    }

    // ---------- trocas na origem ----------

    async Task<bool> ResolverJanelaDoDespachoAsync(SessaoNovoDespacho s, bool paraGerar = false)
    {
        if (!ReferenceEquals(novo, s)) return false;
        if (!await N.ConcluirDigitacaoAsync())
        {
            if (ReferenceEquals(novo, s)) PreencherOrigem(s);
            return false;
        }
        if (!ReferenceEquals(novo, s)) return false;
        if (GuardarRascunho(s) || paraGerar) return true;
        PreencherOrigem(s);
        return false;
    }

    async Task TrocarTipoNaVezAsync(TipoDespacho t)
    {
        if (novo is not { SoPdf: false } s || t == s.Tipo) return;
        if (modelos is not { } m || FluxoNovoDespacho.MotivoDesabilitado(t, m, false) is { } motivo)
        {
            N.MostrarAviso(InfoBarSeverity.Warning, "Tipo indisponível",
                modelos is { } mm ? FluxoNovoDespacho.MotivoDesabilitado(t, mm, false)! : "Os modelos do kit ainda não foram lidos.");
            PreencherOrigem(s);
            return;
        }
        var modelo = await Task.Run(() => SessaoNovoDespacho.LerModelo(m, t));
        if (!await ResolverJanelaDoDespachoAsync(s)) return;
        EncerrarConsultasDoDespacho();
        s.DefinirModelo(modelo);
        RegistrarPaginaVisitada();
        if (s.CaminhoPacote is { } c) await CarregarPacoteAsync(s, c);
        else if (s.Etapa is not null) MontarSemRelatorio(s);
        else { PreencherOrigem(s); MostrarPassoAtual(s); }
    }

    /// <summary>"Novo processo…" no Novo despacho (2026-11-17, pedido do usuário): cria a pasta e já a escolhe.</summary>
    async Task NovoProcessoNoDespachoAsync()
    {
        if (novo is not { SoPdf: false } s || await CriarPastaProcessoAsync() is not { } p) return;
        var mesmo = s.Processos.FirstOrDefault(x => string.Equals(x.Pasta, p.Pasta, StringComparison.OrdinalIgnoreCase));
        if (mesmo is null) { s.Processos = s.Processos.Append(p).ToList(); mesmo = p; }
        PreencherOrigem(s);
        await TrocarProcessoNaVezAsync(mesmo);
        PreencherOrigem(s);
    }

    static string PastaSemProcesso => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Despachos sem processo");

    static bool EhDespachoSemProcesso(Processo? p) =>
        p is not null && (
            string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(p.Pasta)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(PastaSemProcesso)),
                StringComparison.OrdinalIgnoreCase)
            || (p.Numero is null && p.Ano is null && string.Equals(p.NomePasta, "Sem processo", StringComparison.OrdinalIgnoreCase)));

    /// <summary>"Sem processo" (2026-11-17, pedido do usuário: "libera o template para edição", sem caixa de diálogo): o despacho não fica
    /// ligado a um processo; o modelo abre na hora para preencher protocolo, requerente e o resto na folha, e ao gravar o usuário escolhe
    /// a pasta de destino no Windows.</summary>
    async Task DespachoSemProcessoAsync()
    {
        if (novo is not { SoPdf: false } s) return;
        var pasta = PastaSemProcesso;
        Directory.CreateDirectory(pasta);
        var p = new Processo(pasta, "Sem processo", null, null, null);
        var mesmo = s.Processos.FirstOrDefault(x => string.Equals(x.Pasta, p.Pasta, StringComparison.OrdinalIgnoreCase));
        if (mesmo is null) { s.Processos = s.Processos.Append(p).ToList(); mesmo = p; }
        PreencherOrigem(s);
        await TrocarProcessoNaVezAsync(mesmo);
        PreencherOrigem(s);
    }

    async Task TrocarProcessoNaVezAsync(Processo p)
    {
        if (novo is not { SoPdf: false } s || s.Processo == p) return;
        N.AvisoMensagem.IsOpen = false;
        await CarregarProcessoAsync(s, p, null, null);
    }

    bool MontarSemRelatorio(SessaoNovoDespacho s)
    {
        EncerrarConsultasDoDespacho();
        s.SemRelatorio();
        N.MostrarBloqueios([]);
        if (s.Etapa is null) return false;
        s.Montar();
        PreencherOrigem(s);
        PreencherConteudo(s);
        MostrarPassoAtual(s);
        AvisarRecuperado(s);
        return true;
    }

    async Task TrocarRelatorioNaVezAsync(string caminho)
    {
        if (caminho.Length == 0)
        {
            if (novo is { SoPdf: false, Etapa: not null } s0 && (s0.Pacote is not null || s0.Rascunho is null)
                && await ResolverJanelaDoDespachoAsync(s0)) MontarSemRelatorio(s0);
            return;
        }
        if (novo is not { SoPdf: false } s || string.Equals(s.CaminhoPacote, caminho, StringComparison.OrdinalIgnoreCase) && s.Rascunho is not null) return;
        await CarregarPacoteAsync(s, caminho);
    }

    async Task TrocarEtapaNaVezAsync(EtapaDespacho e)
    {
        if (novo is not { SoPdf: false } s || s.Etapa?.Nome == e.Nome || !await ResolverJanelaDoDespachoAsync(s)) return;
        EncerrarConsultasDoDespacho();
        s.DefinirEtapa(e);
        if (s.Rascunho is not null) PreencherConteudo(s);
    }

    /// <summary>"Escolher arquivo…" do relatório base: o seletor (um <c>.rpmvni</c> de qualquer pasta ou o <c>dados.json</c> da análise).</summary>
    async Task EscolherRelatorioNaVezAsync()
    {
        if (novo is not { SoPdf: false, Processo: not null } s) return;
        var caminho = await Perguntas.Atual.AbrirArquivoAsync(FluxoNovoDespacho.FiltroArquivoBase);
        if (caminho is null || !ReferenceEquals(novo, s)) return;
        await UsarRelatorioEscolhidoAsync(s, caminho);
    }

    /// <summary>O arquivo escolhido à mão entra na lista e fica escolhido. O <c>dados.json</c> é importado antes, pelo Importador, para um
    /// <c>.rpmvni</c> novo no lugar que o usuário escolher (nada é gravado na pasta do processo sem ele escolher). true = o rascunho está pronto.</summary>
    internal async Task<bool> UsarRelatorioEscolhidoAsync(SessaoNovoDespacho s, string caminho)
    {
        switch (FluxoNovoDespacho.TipoDoArquivoBase(caminho))
        {
            case ArquivoBase.Pacote:
                break;
            case ArquivoBase.DadosJson:
                string? processo = null;
                try { processo = DadosRelatorio.DeBytes(await File.ReadAllBytesAsync(caminho), "").Processo; }
                catch (Exception e) when (e is JsonException or IOException) { /* a importação diz o que há de errado */ }
                var (num, ano) = NomesArquivo.DoProcessoDaCapa(processo);
                var pmvrel = await Perguntas.Atual.SalvarArquivoAsync(NomesArquivo.Importacao(num, ano), ".rpmvni");
                if (pmvrel is null || !DestinoNovo(pmvrel) || !await ImportarParaAsync(caminho, pmvrel, abrir: false)) return false;
                caminho = pmvrel;
                break;
            default:
                MostrarMensagem(InfoBarSeverity.Warning, "Arquivo não serve", FluxoNovoDespacho.ArquivoNaoServe);
                return false;
        }
        if (!ReferenceEquals(novo, s)) return false;
        if (!s.RelatoriosEscolhidos.Contains(caminho, StringComparer.OrdinalIgnoreCase)) s.RelatoriosEscolhidos.Add(caminho);
        PreencherOrigem(s);
        return await CarregarPacoteAsync(s, caminho);
    }

    // ---------- a página ----------

    void PreencherOrigem(SessaoNovoDespacho s)
    {
        if (fechada) return;
        var n = N;
        preenchendoNovo = true;
        try
        {
            n.CaixaTipo.SelectedItem = n.CaixaTipo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is TipoDespacho t && t == s.Tipo);
            n.CaixaTipo.IsEnabled = !s.SoPdf;
            n.CaixaProcesso.Items.Clear();
            foreach (var p in s.Processos)
                n.CaixaProcesso.Items.Add(new ComboBoxItem { Content = ListasPastas.NumeroDoProcesso(p) is { } num ? num + " · " + (p.Requerente ?? p.NomePasta) : p.NomePasta, Tag = p });
            n.CaixaProcesso.SelectedItem = n.CaixaProcesso.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is Processo p && p == s.Processo);
            n.CaixaRelatorio.Items.Clear();
            n.CaixaRelatorio.Items.Add(new ComboBoxItem { Content = "Sem relatório (escrever o despacho)", Tag = "" });
            foreach (var (caminho, escolhido) in FluxoNovoDespacho.RelatoriosDaLista(s.Relatorios, s.RelatoriosEscolhidos))
                n.CaixaRelatorio.Items.Add(new ComboBoxItem
                {
                    Content = Path.GetFileName(caminho)
                              + (sessao is { } a && string.Equals(a.Caminho, caminho, StringComparison.OrdinalIgnoreCase) ? "  (aberto em Relatórios)"
                                  : escolhido ? "  (escolhido)" : ""),
                    Tag = caminho,
                });
            n.CaixaRelatorio.SelectedItem = s.CaminhoPacote is null && s.Rascunho is null ? null : n.CaixaRelatorio.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => i.Tag is string c && string.Equals(c, s.CaminhoPacote ?? "", StringComparison.OrdinalIgnoreCase));
            n.CaixaEtapa.Items.Clear();
            foreach (var e in s.Etapas)
                n.CaixaEtapa.Items.Add(new ComboBoxItem { Content = e.Nome + (e.Nova ? "  (nova)" : ""), Tag = e });
            n.CaixaEtapa.SelectedItem = n.CaixaEtapa.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag is EtapaDespacho e && e.Nome == s.Etapa?.Nome);
            n.CaixaBuscaProcesso.IsEnabled = n.CaixaProcesso.IsEnabled = !s.SoPdf;
            n.CaixaRelatorio.IsEnabled = n.CaixaEtapa.IsEnabled = n.BotaoEscolherRelatorio.IsEnabled =
                n.BotaoNovaPasta.IsEnabled = !s.SoPdf && s.Processo is not null;
            n.BotaoAutomatico.Visibility = !s.SoPdf && s.Tipo == TipoDespacho.Correcao ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { preenchendoNovo = false; }
    }

    /// <summary>Passo 2: a prévia por grupos (2026-12-06: os campos saíram da barra lateral; tudo se edita na janela de cada grupo), o que
    /// falta e a janela do grupo aberta.</summary>
    void PreencherConteudo(SessaoNovoDespacho s)
    {
        if (s.Rascunho is null || fechada) return;
        AtualizarPrevia();
    }

    /// <summary>Uma alteração no passo 2 vai para o rascunho (texto puro, uma linha) e a prévia é redesenhada.</summary>
    void Editar(Action<RascunhoDespacho> mudar)
    {
        if (novo is not { Passo: PassoNovoDespacho.Conteudo, Rascunho: { } r }) return;
        MudarRascunho(r, () => mudar(r));
        AtualizarPrevia();
    }

    /// <summary>Onde os rascunhos de despacho ficam guardados (<see cref="RascunhosGuardados"/>): fora da pasta de trabalho, que é limpa.</summary>
    static string RaizRascunhos => Path.Combine(PastaDados.Raiz, "rascunhos-despacho");

    /// <summary>2026-12-07: cada revisão do despacho é gravada sozinha; sem nada editado, o rascunho guardado sai (o despacho é o do relatório).</summary>
    bool GuardarRascunho(SessaoNovoDespacho s)
    {
        if (s is not { SoPdf: false, Salvamento: { } disco, Rascunho: { } r } || s.Gravando) return true;
        var salvo = disco.Salvar(RaizRascunhos, r, s.CaminhoPacote, DateTimeOffset.Now);
        if (salvo) N.AvisoRascunho.IsOpen = false;
        else if (!N.AvisoRascunho.IsOpen) N.AvisoRascunho.AbrirAviso();
        return salvo;
    }

    void AvisarRecuperado(SessaoNovoDespacho s)
    {
        if (ReferenceEquals(novo, s)) N.MostrarRecuperacao(s.Recuperado?.GravadoEm);
    }

    void AtualizarPrevia()
    {
        if (novo is not { } s || fechada) return;
        GuardarRascunho(s);
        N.MostrarPrevia(s.Previa(comOcultos: true), s.Layout,
            s.Tipo == TipoDespacho.Correcao ? s.Rascunho?.ExigenciasComBolinhas : null);
        AtualizarDesfazerDoDespacho();
        if (s.Rascunho is not { } r) return;
        N.MostrarFaltando(r.Faltando());
        HabilitarGerar(s);
    }

    /// <summary>"Gerar e conferir" só vale no passo 2, com o que falta preenchido, fora do preparo e sem a IA respondendo (instrução ou resumo).</summary>
    void HabilitarGerar(SessaoNovoDespacho s)
    {
        var aguardandoIa = IaRespondendo || N.GrupoAguardandoIa;
        N.BotaoGerar.IsEnabled = s is { Passo: PassoNovoDespacho.Conteudo, Preparando: false, Rascunho: { } r } && FluxoNovoDespacho.PodeGerar(r)
            && !aguardandoIa;
        if (aguardandoIa) DicasDeBotoesDoDespacho.Atualizar(N.BotaoGerar, "Aguarde a resposta ou cancele o ajuste com IA antes de gerar.");
        else N.AtualizarDicasDaEdicao();
    }

    /// <summary>Um trecho editado direto na folha vai para o rascunho (<see cref="ConteudoDespacho.AplicarEdicao"/>): cabeçalho, data, título
    /// de grupo, texto ou fundamento da exigência, tipo de obra e área. O rascunho é o que vai para o DOCX e o PDF.</summary>
    internal void EditarPelaPrevia(string chave, string texto)
    {
        if (novo is not { Passo: PassoNovoDespacho.Conteudo, Rascunho: { } r } s) return;
        var aplicou = false;
        MudarRascunho(r, () => aplicou = ConteudoDespacho.AplicarEdicao(r, chave, texto));
        if (aplicou) PreencherConteudo(s);
    }

    /// <summary>O texto editado no editor de texto formatado (2026-12-02): o texto puro e a formatação vão ao rascunho, que leva os dois
    /// ao DOCX e ao PDF (<see cref="ConteudoDespacho.AplicarEdicaoRica"/>).</summary>
    internal void EditarPelaPreviaRica(string chave, TextoRico rico)
    {
        if (novo is not { Passo: PassoNovoDespacho.Conteudo, Rascunho: { } r } s) return;
        var aplicou = false;
        MudarRascunho(r, () => aplicou = ConteudoDespacho.AplicarEdicaoRica(r, chave, rico));
        if (aplicou) PreencherConteudo(s);
    }

    string? ContextoDaEdicaoDoDespacho(string chave)
    {
        if (novo is not { Rascunho: { } r } s) return null;
        var previa = novo!.Previa(comOcultos: true);
        var id = previa.FirstOrDefault(p => p.TrechosOuTexto.Any(t => t.Chave == chave))?.Grupo;
        var grupo = id is null ? null : GruposDespacho.Descrever(previa, r, id);
        return IaAjusteTexto.Contexto(r, chave, grupo);
    }

    /// <summary>"Ajustar com IA" na caixa do texto da exigência: a mesma IA do "Ajustar o item com a IA" (Codex com o modelo e o esforço
    /// de Ajustes › Inteligência artificial, sem abrir arquivos; sem o Codex, o Claude Code), com o grupo, o título do item e o fundamento
    /// como contexto. Devolve a resposta crua; a caixa a limpa (<see cref="IaAjusteTexto.Ler"/>) e o usuário confere antes de gravar.</summary>
    async Task<string> AjustarTextoDaExigenciaAsync(string chave, string texto, CancellationToken ct)
    {
        var partes = chave.Split(':', 3);
        var pendencia = novo?.Rascunho?.Pendencias.FirstOrDefault(p => partes.Length >= 2 && p.ItemId == partes[1]);
        var prompt = IaAjusteTexto.Prompt(texto, pendencia?.Grupo, pendencia?.Titulo, pendencia?.Fundamento, ContextoDaEdicaoDoDespacho(chave));
        var pecas = await LerPecasAsync();
        ct.ThrowIfCancellationRequested();
        // A IA, o modelo e o nível escolhidos em Ajustes › Inteligência artificial › Modelos de IA (2026-11-17).
        var ia = PrepararIa(pecas, ModeloIaAjuste.Limite);
        return await IaDespacho.PerguntarAsync(ia.Claude, ia.Codex, prompt, ct, null, null, ia.Opcoes);
    }

    /// <summary>"Ajustar com IA" do editor de texto (2026-12-02): a instrução livre do usuário e o texto em Markdown simples vão ao Luna 6
    /// no esforço alto (<see cref="PrepararIaFixa"/>); a resposta volta crua (o editor a limpa e a lê como texto formatado).</summary>
    async Task<string> PedirAIaNoEditorAsync(string chave, string instrucao, string markdown, CancellationToken ct)
    {
        if (AvisarResumoEmAndamento()) throw new OperationCanceledException();
        if (iaDaInstrucao is not null)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Ajuste em andamento", "Aguarde ou cancele a revisão do despacho antes de ajustar o trecho.");
            throw new OperationCanceledException();
        }
        var partes = chave.Split(':', 3);
        var pendencia = novo?.Rascunho?.Pendencias.FirstOrDefault(p => partes.Length >= 2 && p.ItemId == partes[1]);
        var prompt = IaAjusteTexto.PromptLivre(instrucao, markdown, novo?.Tipo, pendencia?.Grupo, pendencia?.Titulo, pendencia?.Fundamento, ContextoDaEdicaoDoDespacho(chave));
        var pecas = await LerPecasAsync();
        ct.ThrowIfCancellationRequested();
        var ia = PrepararIaFixa(pecas, ModeloEditorTexto, EsforcoEditorTexto, IaDespacho.Limite);
        return await IaDespacho.PerguntarAsync(ia.Claude, ia.Codex, prompt, ct, null, null, ia.Opcoes);
    }

    /// <summary>"Criar pasta…": pede o nome e cria a pasta no processo; ela vira a pasta da etapa.</summary>
    async Task CriarPastaNovaNaVezAsync()
    {
        if (novo is not { SoPdf: false, Processo: { } processo } s) return;
        var sugestao = Pmvni.Revisao.Etapas.Nova(processo.Pasta, Hoje()).Nome;
        var entrada = await Perguntas.Atual.PedirTextoAsync("Criar pasta da etapa",
            "Informe o nome completo da etapa ou uma descrição para acrescentar a " + sugestao + ".", sugestao);
        if (string.IsNullOrWhiteSpace(entrada) || !ReferenceEquals(novo, s)) return;
        if (Pmvni.Revisao.Etapas.NomeParaCriar(entrada, sugestao) is not { } nome)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Nome de pasta inválido", "Use uma descrição sem caracteres proibidos ou uma etapa com data válida, como " + sugestao + ".");
            return;
        }
        if (!await ResolverJanelaDoDespachoAsync(s)) return;
        var pasta = Path.Combine(processo.Pasta, nome);
        try { Directory.CreateDirectory(pasta); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            MostrarMensagem(InfoBarSeverity.Error, "A pasta não foi criada", Erro(e));
            return;
        }
        var (_, etapas, _) = await Task.Run(() => SessaoNovoDespacho.LerProcesso(processo, Hoje()));
        if (!ReferenceEquals(novo, s)) return;
        if (etapas.FirstOrDefault(e => !e.Nova && string.Equals(e.Nome, nome, StringComparison.OrdinalIgnoreCase)) is not { } etapa)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "A etapa não foi selecionada", "Confira se a pasta está acessível dentro do processo.");
            return;
        }
        EncerrarConsultasDoDespacho();
        s.DefinirEtapa(etapa);
        s.AtualizarEtapas(etapas);
        PreencherOrigem(s);
        if (s.Rascunho is not null) PreencherConteudo(s);
    }

    /// <summary>A caixa acima da prévia: a IA reescreve as exigências conforme a instrução (nada é gravado).</summary>
    async Task AplicarInstrucaoAsync(string instrucao, RevisaoDespacho? revisao = null)
    {
        // Auditoria 2026-11-28: uma consulta por vez (dois Enter não abrem duas IAs), com cancelamento próprio (fechar ou descartar o despacho
        // encerra o programa da IA), a caixa e o "Gerar" desabilitados enquanto ela responde e, na volta, o passo conferido de novo.
        if (AvisarResumoEmAndamento() || iaDaInstrucao is not null || novo is not { Passo: PassoNovoDespacho.Conteudo, Preparando: false, Rascunho: { } r } s) return;
        if (revisao is null && string.IsNullOrWhiteSpace(instrucao))
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Instrução para a IA", "Descreva o que mudar no despacho.");
            return;
        }
        if (N.GrupoAguardandoIa)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Ajuste de texto em andamento", "Aguarde a resposta ou cancele a IA do trecho antes de ajustar o despacho inteiro.");
            return;
        }
        var n = N;
        using var cancelar = new CancellationTokenSource();
        iaDaInstrucao = cancelar;
        n.EstadoInstrucao(true);
        HabilitarGerar(s);
        AtualizarDesfazerDoDespacho();
        try
        {
            await n.ConcluirDigitacaoAsync();
            cancelar.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(novo, s) || !ReferenceEquals(s.Rascunho, r)) return;
            var retrato = r.Salvar();
            var previa = s.Previa();
            var campos = IaDespacho.CamposDaPrevia(previa);
            var pedido = revisao is { } acao ? IaRevisaoDespacho.Prompt(acao, previa, campos) : IaDespacho.Prompt(r, instrucao, campos);
            var pecas = await LerPecasAsync();
            cancelar.Token.ThrowIfCancellationRequested();
            // A IA e o modelo de Ajustes › Inteligência artificial › Modelos de IA (2026-11-17), com o tempo-limite de sempre do despacho.
            var ia = PrepararIa(pecas, null);
            var saida = await IaDespacho.PerguntarAsync(ia.Claude, ia.Codex, pedido, cancelar.Token, null, null, ia.Opcoes);
            cancelar.Token.ThrowIfCancellationRequested();
            await n.ConcluirDigitacaoAsync();
            cancelar.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(novo, s) || !ReferenceEquals(s.Rascunho, r)) return;
            if (s.Passo != PassoNovoDespacho.Conteudo || s.Preparando)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Resposta da IA descartada", "O despacho saiu da edição enquanto a IA respondia; a resposta foi descartada para o PDF e o recibo continuarem iguais. Volte à edição e aplique a instrução de novo.");
                return;
            }
            if (n.GrupoAguardandoIa || !r.Salvar().Igual(retrato))
            {
                MostrarMensagem(InfoBarSeverity.Warning, "Resposta da IA descartada", "O despacho foi editado enquanto a IA respondia; a resposta foi descartada para não apagar a sua edição. Aplique a instrução de novo.");
                return;
            }
            if (IaDespacho.LerEdicao(saida, r.Tipo, campos, revisao) is not { } edicao)
            {
                MostrarMensagem(InfoBarSeverity.Warning, "A IA não alterou o despacho", revisao.HasValue
                    ? "A resposta não respeitou o formato ou os dados protegidos do despacho. O texto original foi mantido."
                    : "A resposta da IA não veio no formato esperado; nada mudou.");
                return;
            }
            if (edicao.Lista is { Exigencias.Count: 0 } && r.Pendencias.Any(x => x.Incluida))
            {
                MostrarMensagem(InfoBarSeverity.Warning, "A IA não alterou o despacho", "A IA devolveu o despacho sem nenhuma exigência; nada mudou. Reescreva a instrução se a ideia era tirar todas.");
                return;
            }
            MudarRascunho(r, () => IaDespacho.AplicarEdicao(r, edicao, campos));
            if (revisao is { } modo)
            {
                var mudou = !r.Salvar().Igual(retrato);
                if (mudou) PreencherConteudo(s);
                var resultado = mudou ? "Confira as alterações na prévia. Desfazer recupera o texto anterior." : "A IA manteve o texto original.";
                if (edicao.Inconsistencias.Count > 0 || edicao.Correcoes.Count > 0)
                {
                    var alerta = edicao.Inconsistencias.Count > 0;
                    var notas = string.Join("\n\n", edicao.Inconsistencias.Select(x => "• " + x));
                    if (edicao.Correcoes.Count > 0) notas += (alerta ? "\n\n" : "") + "Correções de gramática e ortografia\n\n" +
                        string.Join("\n\n", edicao.Correcoes);
                    n.MostrarAviso(alerta ? InfoBarSeverity.Warning : InfoBarSeverity.Success,
                        alerta ? "A IA apontou possíveis inconsistências" : "Revisão concluída", resultado,
                        alerta ? "Ver observações" : "Ver correções", () => _ = filaDialogos.InformarAsync("Revisão do despacho", notas));
                }
                else n.MostrarAviso(mudou ? InfoBarSeverity.Success : InfoBarSeverity.Informational,
                    modo == RevisaoDespacho.Reescrever ? "Reescrita concluída" : "Revisão concluída", resultado);
                return;
            }
            if (r.Salvar().Igual(retrato))
            {
                MostrarMensagem(InfoBarSeverity.Informational, "A IA manteve o despacho", "O conteúdo recebido já está na prévia. Especifique a alteração desejada.");
                return;
            }
            MostrarMensagem(InfoBarSeverity.Success, "Despacho ajustado", "Confira as alterações na prévia. Desfazer recupera a versão anterior.");
            n.EstadoInstrucao(true, limpar: true);
            PreencherConteudo(s);
        }
        catch (Exception) when (cancelar.IsCancellationRequested) { } // Uma resposta tardia não pertence ao novo pedido.
        catch (Exception e)
        {
            // Auditoria 2026-11-16: nenhum erro da IA (JSON, tempo, rede, processo) derruba o editor; o detalhe vai para o registro.
            RegistroErros.Gravar("ia", e);
            MostrarMensagem(InfoBarSeverity.Error, "A IA não respondeu", e is InvalidOperationException or IOException ? e.Message : "A chamada à IA falhou: " + Erro(e));
        }
        finally
        {
            if (ReferenceEquals(iaDaInstrucao, cancelar))
            {
                iaDaInstrucao = null;
                if (!fechada && ReferenceEquals(novo, s))
                {
                    n.EstadoInstrucao(false);
                    HabilitarGerar(s);
                    AtualizarDesfazerDoDespacho();
                }
            }
        }
    }

    void MostrarPassoAtual(SessaoNovoDespacho s)
    {
        if (fechada || !ReferenceEquals(novo, s)) return;
        N.MostrarPasso(s.Passo, s.SoPdf);
        if (s.Passo == PassoNovoDespacho.Conteudo) AtualizarPrevia();
    }

    // ---------- passo 3: gerar e conferir ----------

    async Task RelerFonteDoDespachoAsync(SessaoNovoDespacho s, RelatorioDoDespachoMudouException erro)
    {
        if (!ReferenceEquals(novo, s) || s.CaminhoPacote is not { } caminho) return;
        if (s.Passo == PassoNovoDespacho.Conferencia) VoltarParaEdicao();
        MostrarPassoAtual(s);
        if (!await Perguntas.Atual.ConfirmarAsync("Conferir a versão atual do relatório?",
            erro.Message + "\n\nAo reler, o Editor mantém suas edições nos campos e itens correspondentes e as exigências manuais. Confira os itens alterados ou excluídos antes de gerar novamente.",
            "Reler relatório", "Manter rascunho") || !ReferenceEquals(novo, s)) return;
        await CarregarPacoteAsync(s, caminho, reler: true);
    }

    /// <summary>"Gerar e conferir ▸": DOCX, validação e PDF na pasta de trabalho (nada na pasta do processo) e as páginas para conferir.</summary>
    internal Task GerarEConferirAsync() => NaFilaAsync(() => TentarAsync(GerarEConferirNaVezAsync));

    async Task GerarEConferirNaVezAsync()
    {
        // Auditoria 2026-11-28: com a IA respondendo (instrução ou resumo), não gera (a resposta mudaria o rascunho depois do PDF).
        if (IaRespondendo || novo is not { Passo: PassoNovoDespacho.Conteudo, Rascunho: { } r } s) return;
        if (N.GrupoAguardandoIa)
        {
            N.MostrarAviso(InfoBarSeverity.Informational, "Ajuste de texto em andamento", "Aguarde a resposta da IA ou cancele o ajuste na faixa de ferramentas antes de gerar.");
            return;
        }
        if (!await ResolverJanelaDoDespachoAsync(s, paraGerar: true) || !FluxoNovoDespacho.PodeGerar(r)) return;
        N.AvisoMensagem.IsOpen = false;
        N.LimparConferencia();
        // Assinatura digital (2026-11-16): com certificado configurado, a senha é pedida (ou lida do cofre) ANTES de gerar; cancelada ou
        // errada, nada é gerado nem gravado. Sem certificado, o despacho sai como sempre.
        var (certificado, desistir) = await PrepararAssinaturaAsync();
        if (desistir || !ReferenceEquals(novo, s)) { certificado?.Dispose(); return; }
        using var _ = certificado;
        // O certificado pode vir da rede. A folha continuou recebendo texto enquanto ele era lido.
        if (!await ResolverJanelaDoDespachoAsync(s, paraGerar: true) || s.Passo != PassoNovoDespacho.Conteudo ||
            !ReferenceEquals(s.Rascunho, r) || IaRespondendo || N.GrupoAguardandoIa || !FluxoNovoDespacho.PodeGerar(r)) return;
        var assinador = certificado is null ? null : new AssinadorComCertificado(certificado, AgoraDaAssinatura, ajustes.MostrarCertificadoDespacho);
        N.MostrarEspera(certificado is null ? OperacaoEditor.Emitir : OperacaoEditor.Assinar);
        try { await s.PrepararAsync(Conversor, assinador); }
        catch (RelatorioDoDespachoMudouException e)
        {
            if (ReferenceEquals(novo, s)) N.MostrarEspera(null);
            await RelerFonteDoDespachoAsync(s, e);
            return;
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(novo, s)) { N.MostrarEspera(null); MostrarPassoAtual(s); }
            return;
        }
        catch (Exception e)
        {
            if (!ReferenceEquals(novo, s)) return;
            N.MostrarEspera(null);
            MostrarMensagem(InfoBarSeverity.Error, "O despacho não pôde ser gerado", e is DespachoIncompletoException di ? string.Join(Environment.NewLine, di.Faltando) : Erro(e));
            MostrarPassoAtual(s);
            return;
        }
        if (!ReferenceEquals(novo, s)) { s.Descartar(); return; }
        N.MostrarEspera(null);
        await MostrarConferenciaAsync(s);
    }

    /// <summary>Passo 3 na tela: os erros da validação (e "Voltar e editar"), ou cada página do PDF com a sua caixa, ou o erro de que o PDF não foi gerado (e nada é gravado).</summary>
    async Task MostrarConferenciaAsync(SessaoNovoDespacho s)
    {
        if (s.Preparacao is not { } p) return;
        var n = N;
        n.LimparConferencia();
        n.MostrarPasso(PassoNovoDespacho.Conferencia, s.SoPdf);
        n.SeloConferencia.Visibility = s.SoPdf ? Visibility.Collapsed : Visibility.Visible;
        n.TextoTituloConferencia.Text = s.SoPdf ? "Gerar PDF · " + Path.GetFileName(s.DocxGravado) : "Conferência";
        if (p.Erros.Count > 0)
        {
            n.AvisoErros.Message = string.Join(Environment.NewLine, p.Erros);
            n.AvisoErros.AbrirAviso();
            AtualizarGravar(s);
            return;
        }
        if (p.Pdf is null)
        {
            // 2026-12-07: sem PDF o despacho falha à vista (antes saía só o DOCX, com um aviso fácil de passar despercebido, e a
            // gravação dizia "Despacho gravado"). O motivo fica na página, numa notificação do Windows e no registro desta estação.
            n.AvisoSemPdf.Message = p.MensagemSemPdf ?? "O PDF não foi gerado.";
            n.AvisoSemPdf.AbrirAviso();
            RegistroErros.Gravar("despacho.sem-pdf." + (p.SemPdfMotivo ?? "SEM_MOTIVO") + " · "
                + (Conversor is ConversorPreferido pref ? pref.Deteccao : Conversor.Versao ?? "sem Word e sem LibreOffice"),
                new InvalidOperationException(p.SemPdfMotivo));
            AtualizarGravar(s);
            return;
        }
        n.TextoFontes.Text = "Fontes do PDF: " + string.Join(", ", p.Fontes) + (Conversor.Versao is { } v ? " · " + v : "")
                             + " · " + TextosAssinatura.NaConferencia(p.Assinatura);
        var escala = Raiz.XamlRoot?.RasterizationScale ?? 1.0;
        IReadOnlyList<Microsoft.UI.Xaml.Media.ImageSource> paginas;
        try { paginas = await s.PaginasAsync((uint)Math.Round(600 * escala)); }
        catch (Exception e)
        {
            MostrarMensagem(InfoBarSeverity.Error, "As páginas do PDF não puderam ser mostradas", Erro(e) + ". Sem conferir as páginas, o despacho não é gravado.");
            paginas = [];
        }
        if (!ReferenceEquals(novo, s)) return;
        n.MostrarPaginas(paginas, (pagina, conferida) =>
        {
            if (conferida) s.Conferidas.Add(pagina); else s.Conferidas.Remove(pagina);
            AtualizarGravar(s);
        });
        AtualizarGravar(s);
    }

    void AtualizarGravar(SessaoNovoDespacho s)
    {
        N.BotaoGravar.Content = !s.SoPdf && EhDespachoSemProcesso(s.Processo)
            ? "Escolher pasta e gravar…"
            : "Gravar na pasta do processo";
        N.BotaoGravar.IsEnabled = s.Preparacao is { } p && FluxoNovoDespacho.PodeGravar(p, s.Conferidas) && N.CaixasDasPaginas.Count == p.Paginas;
        var motivo = s.Preparacao switch
        {
            null => "Aguarde a preparação do documento.",
            { Erros.Count: > 0 } => "Corrija os erros indicados na conferência.",
            { Pdf: null } => "A conversão não gerou o PDF: sem ele, o despacho não é gravado.",
            { Pdf: not null, Paginas: int paginas } when N.CaixasDasPaginas.Count != paginas => "As páginas do PDF não estão disponíveis para conferência.",
            _ => "Confira e marque todas as páginas do PDF.",
        };
        N.AtualizarDicaDeGravacao(motivo);
    }

    void VoltarParaEdicao()
    {
        if (novo is not { Passo: PassoNovoDespacho.Conferencia, SoPdf: false } s) return;
        s.VoltarParaEdicao();
        N.LimparConferencia();
        MostrarPassoAtual(s);
    }

    // ---------- gravar ----------

    /// <summary>"Gravar na pasta do processo": na fila. null se não gravou (o motivo à vista).</summary>
    internal Task<Entrega?> GravarDespachoAsync() => NaFilaAsync(GravarDespachoNaVezAsync);

    async Task<Entrega?> GravarDespachoNaVezAsync()
    {
        if (novo is not { Passo: PassoNovoDespacho.Conferencia, Preparacao: { } p } s) return null;
        if (!FluxoNovoDespacho.ConferenciaPronta(p, N.CaixasDasPaginas.Count) || !FluxoNovoDespacho.PodeGravar(p, s.Conferidas)) return null;
        string? pastaDestino = null;
        if (!s.SoPdf && EhDespachoSemProcesso(s.Processo))
        {
            pastaDestino = await Perguntas.Atual.EscolherPastaAsync();
            if (string.IsNullOrWhiteSpace(pastaDestino) || !ReferenceEquals(novo, s)) return null;
        }
        N.MostrarEspera(OperacaoEditor.Gravar);
        Entrega e;
        DespachoPendente? pendente = null;
        try
        {
            Action<Entrega, JsonObject>? antesDoPdf = null;
            if (p.Pdf is not null && s.UrlQr is not null && !Autoteste.Ativo && Argumentos.Atual.Captura is null)
            {
                var preparar = PrepararRegistroDespacho(s, p);
                antesDoPdf = (entrega, recibo) => pendente = preparar(entrega, recibo);
            }
            e = s.SoPdf ? await s.GravarPdfAsync(Conversor.Versao, ContextoUsuario.Atual(), antesDoPdf)
                : await s.GravarAsync(p.Pdf is null ? null : Conversor.Versao, ContextoUsuario.Atual(), VersaoDoApp(), pastaDestino, antesDoPdf);
        }
        catch (RelatorioDoDespachoMudouException erro)
        {
            if (ReferenceEquals(novo, s)) N.MostrarEspera(null);
            await RelerFonteDoDespachoAsync(s, erro);
            return null;
        }
        catch (Exception x)
        {
            if (ReferenceEquals(novo, s)) N.MostrarEspera(null);
            MostrarMensagem(InfoBarSeverity.Error, "Gravação do despacho interrompida", Erro(x) + ".");
            if (ReferenceEquals(novo, s)) AtualizarGravar(s);
            return null;
        }
        if (ReferenceEquals(novo, s)) N.MostrarEspera(null);
        ultimaEntrega = e;
        // Gravado na pasta do processo: o rascunho guardado já não serve (o próximo despacho começa do relatório).
        var manteveRascunho = !s.SoPdf && s.Salvamento?.Apagar(RaizRascunhos) == false;
        // 2026-12-21 (aprendizado do analista): o despacho emitido registra o que o analista fez com os itens da IA. O só-PDF não é emissão.
        if (!s.SoPdf) RegistrarVereditoDoDespacho(s);
        novo = null;
        AtualizarPaginasDeDespachos();
        var arquivos = new[] { e.Docx, e.Pdf, e.Recibo }.Count(a => a is not null);
        var aviso = PaginaDeDespachos.AvisoGravado;
        aviso.Title = "Despacho gravado";
        aviso.Message = $"{arquivos} arquivos em {e.Pasta}. Recibo: {Path.GetFileName(e.Recibo)}.";
        if (manteveRascunho) aviso.Message += " O rascunho local mudou ou está inacessível. Confira em Rascunhos.";
        PaginaDeDespachos.BotaoAbrirPdfGravado.Visibility = e.Pdf is null ? Visibility.Collapsed : Visibility.Visible;
        aviso.IsOpen = true;
        var formatos = string.Join(", ", new[] { e.Docx is null ? null : "DOCX", e.Pdf is null ? null : "PDF",
            e.Recibo is null ? null : "recibo" }.OfType<string>());
        NotificacoesWindows.Mostrar(AssuntoAviso.Despacho, s.SoPdf ? "PDF do despacho gravado" : "Despacho gravado",
            $"{formatos} · Confira os arquivos na pasta do despacho.", s.Processo?.Protocolo);
        // Ajustes › Módulos › Despachos e PDF › "Abrir o PDF depois de gravar" (padrão: desligado, como sempre).
        if (ajustes.DespachoAbrirPdf && e.Pdf is { } pdfGravado) AbrirNoPrograma(pdfGravado);
        // Gerar despacho abre a pasta onde ele foi gravado (a DESPACHO NN do processo, regra do kit), com o PDF — ou o Word — selecionado.
        if ((e.Pdf ?? e.Docx) is { } gravado) AberturaExterna.MostrarNoExplorador(gravado);
        // A lista é relida (a pasta nova, ou o PDF novo, aparecem) e o despacho gravado fica escolhido.
        despachoEscolhido = null;
        tarefaDaLista = CarregarListasAsync(comDespachos: true);
        await tarefaDaLista;
        EscolherDespachoNaLista(l => string.Equals(Path.GetFullPath(l.Despacho.Pasta), Path.GetFullPath(e.Pasta), StringComparison.OrdinalIgnoreCase));
        await tarefaDoRecibo;
        AtualizarComandos();
        if (pendente is not null) await RegistrarDespachoGravadoAsync(pendente, p.Pdf!, aviso);
        return e;
    }

    static string VersaoDoApp() =>
        typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? typeof(MainWindow).Assembly.GetName().Version?.ToString() ?? "?";

    // ---------- Gerar PDF ----------

    /// <summary>Despachos › Gerar PDF: abre a página direto no passo 3 com o PDF de uma cópia do DOCX gravado (que tem de conferir com o
    /// recibo) e grava só o PDF e o recibo atualizado. true = há páginas para conferir.</summary>
    async Task<bool> AbrirGerarPdfAsync(string docx)
    {
        if (!await SairDoNovoDespachoAsync()) return false;
        await MudarModuloAsync(Modulo.Despachos);
        if (moduloAtual != Modulo.Despachos) return false;
        var s = SessaoNovoDespacho.ParaPdf(docx, Path.Combine(PastaDados.Raiz, "despachos"));
        novo = s;
        PaginaDeDespachos.AvisoGravado.IsOpen = false;
        N.Reiniciar("Gerar PDF");
        PreencherOrigem(s);
        N.MostrarPasso(PassoNovoDespacho.Conferencia, soPdf: true);
        AtualizarPaginasDeDespachos();
        AtualizarComandos();
        var (certificado, desistir) = await PrepararAssinaturaAsync();
        if (desistir || !ReferenceEquals(novo, s))
        {
            certificado?.Dispose();
            if (ReferenceEquals(novo, s)) FecharNovoDespacho();
            return false;
        }
        using var _ = certificado;
        N.MostrarEspera(OperacaoEditor.Converter);
        try { await s.PrepararPdfAsync(Conversor, certificado is null ? null : new AssinadorComCertificado(certificado, AgoraDaAssinatura, ajustes.MostrarCertificadoDespacho)); }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(novo, s)) FecharNovoDespacho();
            return false;
        }
        catch (Exception e)
        {
            if (ReferenceEquals(novo, s)) N.MostrarEspera(null);
            MostrarMensagem(InfoBarSeverity.Error, "O PDF não pôde ser gerado", Erro(e));
            return false;
        }
        if (!ReferenceEquals(novo, s)) { s.Descartar(); return false; }
        N.MostrarEspera(null);
        await MostrarConferenciaAsync(s);
        return ReferenceEquals(novo, s) && FluxoNovoDespacho.ConferenciaPronta(s.Preparacao, N.CaixasDasPaginas.Count);
    }

    // ---------- fechar ----------

    /// <summary>Fecha a página sem gravar (a lista volta): o preparo para e a pasta de trabalho sai. Nada foi gravado na pasta do processo.</summary>
    void FecharNovoDespacho()
    {
        if (novo is not { } s) return;
        // Auditoria 2026-11-28: fechar ou descartar encerra também a IA que responde a uma instrução ou resume (o programa dela é encerrado).
        EncerrarConsultasDoDespacho();
        novo = null;
        s.Descartar();
        if (fechada) return;
        N.MostrarEspera(null);
        AtualizarPaginasDeDespachos();
        AtualizarComandos();
    }

    /// <summary>Trocar de módulo, abrir outro Novo despacho ou fechar o app: com a página no passo 2 ou 3, pergunta antes de descartar.
    /// true = pode seguir (a página foi fechada); false = "Continuar editando".</summary>
    async Task<bool> SairDoNovoDespachoAsync(bool imediata = false)
    {
        if (novo is not { } s) return true;
        if (s.Gravando)
        {
            // A gravação na pasta do processo está em curso: nada de "Nada foi gravado"; a troca fica para depois dela.
            MostrarMensagem(InfoBarSeverity.Informational, "Aguarde", FluxoNovoDespacho.GravandoAguarde);
            return false;
        }
        bool Atual() => !fechada && ReferenceEquals(novo, s) && !s.Gravando;
        var avulso = s.Rascunho is not null && (s.Processo is null || imediata && EhDespachoSemProcesso(s.Processo));
        async Task<DecisaoDespacho> Escolher()
        {
            if (s.Rascunho is null)
                return await Perguntas.Atual.ConfirmarAsync("Interromper a preparação do PDF?",
                    "O documento de origem será mantido.", "Interromper", "Continuar aguardando")
                    ? DecisaoDespacho.Salvar : DecisaoDespacho.Continuar;
            var resposta = await filaDialogos.MostrarAsync(new ContentDialog
            {
                Title = avulso ? "Fechar o despacho avulso?" : "Interromper a preparação do despacho?",
                Content = "O rascunho local pode ser retomado em Despachos. Nada será emitido na pasta do processo.",
                PrimaryButtonText = "Salvar rascunho e fechar",
                SecondaryButtonText = "Descartar",
                CloseButtonText = imediata || s.Preparando ? "Continuar aguardando" : "Continuar editando",
                DefaultButton = ContentDialogButton.Close
            }, Glifos.Documento);
            return resposta switch
            {
                ContentDialogResult.Primary => DecisaoDespacho.Salvar,
                ContentDialogResult.Secondary => DecisaoDespacho.Descartar,
                _ => DecisaoDespacho.Continuar
            };
        }
        async Task<bool> Salvar()
        {
            if (!Atual() || s.Rascunho is null) return Atual();
            if (!await N.ConcluirDigitacaoAsync() || !Atual() || s.Rascunho is not { } r) return false;
            if (s.Processo is null) s.SalvamentoAvulso(PastaSemProcesso);
            if (s.Salvamento is not { } disco) return false;
            if (GuardarRascunho(s)) return true;
            if (disco.Sha256 is not null && !File.Exists(RascunhosGuardados.Caminho(RaizRascunhos, s.Processo?.Pasta ?? PastaSemProcesso, s.Tipo))
                && await Perguntas.Atual.ConfirmarAsync("Recriar o rascunho ausente?",
                    "A cópia local foi removida. Deseja salvar novamente o texto atual?", "Recriar", "Continuar editando")
                && Atual() && ReferenceEquals(s.Rascunho, r) && disco.RecuperarAusente(RaizRascunhos, r, s.CaminhoPacote, DateTimeOffset.Now))
                return true;
            MostrarMensagem(InfoBarSeverity.Warning, "Rascunho não salvo",
                "A cópia local mudou ou está indisponível. A edição continua aberta. Confira o arquivo antes de tentar novamente.");
            return false;
        }

        if (!await SaidaDespacho.ResolverAsync(s.Gravando, s.Preparando, avulso, Escolher, Salvar,
            () => Perguntas.Atual.ConfirmarAsync(avulso ? "Descartar as edições do despacho avulso?" : "Descartar as edições deste despacho?",
                "As alterações ainda não salvas serão perdidas. O rascunho já gravado será mantido.",
                "Descartar", "Continuar editando", destrutiva: true)) || !Atual()) return false;
        FecharNovoDespacho();
        return true;
    }
}
