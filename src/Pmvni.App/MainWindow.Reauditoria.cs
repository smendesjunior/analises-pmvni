using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>2026-11-29: Reauditar. Refaz só a auditoria final de um relatório gerado pela análise com IA (do relatório inteiro ou de um item), na pasta da execução que ainda
/// está neste computador, sem refazer os 15 grupos. A janela de escolha (provedor, modelo e nível) vale só para essa execução. O andamento é o
/// de uma análise (pílula do título e monitor); ao terminar, o resultado entra no relatório aberto como alteração com histórico
/// (<see cref="ResultadoDaIa"/>, um Desfazer), sem desfazer as edições do analista.</summary>
public sealed partial class MainWindow
{
    /// <summary>A execução do relatório aberto (null = não veio de uma análise com IA cuja pasta ainda existe, ou a procura não terminou).</summary>
    ExecucaoDoRelatorio? execucaoDoAberto;
    string? execucaoProcuradaPara;
    SessaoEdicao? sessaoProcurada;
    /// <summary>O que o botão da janela do grupo faz agora ("Reauditar este item" ou "Reauditar com instrução").</summary>
    Func<Task>? acaoReauditarNaJanela;
    bool preparandoReauditoria;

    /// <summary>O relatório aberto pode ter uma etapa refeita agora: tem a pasta da execução e não há análise em andamento no processo.</summary>
    bool Reauditavel => Editavel && sessao is not null && execucaoDoAberto is { } x && MesmoRegistro(execucaoProcuradaPara ?? "", sessao.Caminho)
        && ReferenceEquals(sessaoProcurada, sessao) && x.OriginalSha256 == ExecucaoDoRelatorio.Identidade(sessao.Conteudo)
        && !sessaoNR.EmAndamento(x.Processo.Pasta);

    /// <summary>Procura (fora da thread da janela) a execução do relatório aberto quando ele muda; ao achar, atualiza os comandos.</summary>
    void ProcurarExecucaoDoAberto()
    {
        var atual = sessao;
        if (atual is null) { execucaoDoAberto = null; execucaoProcuradaPara = null; sessaoProcurada = null; return; }
        var caminho = atual.Caminho;
        if (ReferenceEquals(sessaoProcurada, atual) && execucaoProcuradaPara is not null && MesmoRegistro(execucaoProcuradaPara, caminho)) return;
        sessaoProcurada = atual;
        execucaoProcuradaPara = caminho;
        execucaoDoAberto = null;
        _ = ProcurarAsync();
        async Task ProcurarAsync()
        {
            try
            {
                var achada = await Task.Run(() => ExecucaoDoRelatorio.Localizar(caminho, ExecucaoDoRelatorio.Identidade(atual.Conteudo)));
                if (fechada || !ReferenceEquals(sessao, atual) || !MesmoRegistro(atual.Caminho, caminho)) return;
                execucaoDoAberto = achada;
                AtualizarComandos();
                if (JanelaGrupoAberta) AtualizarPropriedades();
            }
            catch (Exception x) when (x is not OutOfMemoryException) { RegistroErros.Gravar("reauditar.procurar", x); }
        }
    }

    /// <summary>O id interno do item no registro da IA (o "id" do dados.json, que a importação guarda em <see cref="ItemRevisao.Outros"/>).</summary>
    static string? IdDaIa(ItemRevisao it) => it.Outros["id"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    void MostrarBotaoDaJanela(string rotulo, string dica, Func<Task> acao)
    {
        R.PropReauditar.Content = rotulo;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(R.PropReauditar, rotulo);
        Dicas.Aplicar(R.PropReauditar, rotulo, dica);
        acaoReauditarNaJanela = acao;
        R.PropReauditar.Visibility = Visibility.Visible;
        R.PropReauditar.IsEnabled = Reauditavel;
    }

    /// <summary>"Reauditar este item" na janela do grupo: só num item vindo da IA, num relatório reauditável.</summary>
    void MostrarReauditarNaJanela(ItemRevisao it)
    {
        if (!Reauditavel || !it.Incluido || it.Criado || IdDaIa(it) is null) { R.PropReauditar.Visibility = Visibility.Collapsed; return; }
        MostrarBotaoDaJanela(FluxoReauditoria.TituloItem,
            "A IA refaz só a auditoria final deste item e do grupo dele, com o modelo e o nível que você escolher; a auditoria dos demais itens fica como está.",
            ReauditarItemAsync);
    }

    /// <summary>2026-12-02: "Reauditar com instrução" na janela de uma linha das tabelas grandes (índices urbanísticos, iluminação e
    /// ventilação): o relatório inteiro, com o pedido livre do analista.</summary>
    void MostrarReauditarComInstrucaoNaJanela(string linha)
    {
        // Outras linhas ficam como estão.
        if (!TabelasRevisao.TentarLer(linha, out var bloco, out _) || !ResultadoDaIa.BlocosDaInstrucao.Contains(bloco)) return;
        if (!Reauditavel) { R.PropReauditar.Visibility = Visibility.Collapsed; return; }
        MostrarBotaoDaJanela(FluxoReauditoria.TituloInstrucao, FluxoReauditoria.DicaInstrucao,
            () => RefazerAsync(EtapaRefeita.Auditoria, [], comInstrucao: true, grupo: linha));
    }

    Task ReauditarItemAsync()
    {
        if (ItemSelecionado is not { } it || IdDaIa(it) is not { } id) return Task.CompletedTask;
        var numero = sessao?.Revisao.Projeto.NumeroAtual(it.Id) is { } n ? $"{n:00}" : null;
        return RefazerAsync(EtapaRefeita.Auditoria, [id], numero, grupo: it.Id);
    }

    /// <summary>Faixa › Revisão › Reauditar (itens vazio).</summary>
    Task ReauditarAsync(IReadOnlyList<string> itens) => RefazerAsync(EtapaRefeita.Auditoria, itens);

    /// <summary>A partida: a janela de escolha e a execução (no mesmo registro da análise).</summary>
    async Task RefazerAsync(EtapaRefeita etapa, IReadOnlyList<string> itens, string? numeroDoItem = null, bool comInstrucao = false, string? grupo = null)
    {
        // A ação da janela e a da faixa chegam por rotas diferentes. Um clique duplo
        // durante a leitura dos modelos não pode abrir duas escolhas nem iniciar dois pedidos.
        if (preparandoReauditoria || !Editavel || sessao is not { } origem) return;
        preparandoReauditoria = true;
        try { await PrepararReauditoriaAsync(origem, etapa, itens, numeroDoItem, comInstrucao, grupo); }
        finally { preparandoReauditoria = false; }
    }

    async Task PrepararReauditoriaAsync(SessaoEdicao origem, EtapaRefeita etapa, IReadOnlyList<string> itens,
        string? numeroDoItem, bool comInstrucao, string? grupo)
    {
        var caminho = origem.Caminho;
        var versao = versaoJanelaGrupo;
        bool MesmaOrigem() => !fechada && Editavel && ReferenceEquals(sessao, origem) && MesmoRegistro(origem.Caminho, caminho) &&
            (grupo is null || JanelaGrupoAberta && versaoJanelaGrupo == versao && grupoNaJanela == grupo);
        var identidade = ExecucaoDoRelatorio.Identidade(origem.Conteudo);
        var execucao = await Task.Run(() => ExecucaoDoRelatorio.Localizar(caminho, identidade));
        if (!MesmaOrigem()) return;
        var titulo = comInstrucao ? FluxoReauditoria.TituloInstrucao : FluxoReauditoria.TituloDa(etapa, itens.Count);
        if (execucao is null)
        {
            MostrarMensagem(InfoBarSeverity.Informational, titulo, FluxoReauditoria.SemExecucao);
            return;
        }
        if (sessaoNR.EmAndamento(execucao.Processo.Pasta))
        {
            MostrarMensagem(InfoBarSeverity.Informational, titulo, FluxoNovoRelatorio.EmAndamento);
            return;
        }
        await LerPecasAsync();
        if (!MesmaOrigem() || await EscolherPerfilAsync(execucao, etapa, itens.Count, numeroDoItem, comInstrucao) is not { } escolha) return;
        var (perfil, instrucao) = escolha;
        // O resultado entra neste relatório: o que estava sem gravar é gravado antes (a aplicação vai para o histórico depois dele).
        if (!MesmaOrigem()) return;
        if ((origem.TemAlteracoesNaoGravadas || pendentes.Quantidade > 0) && !await GravarAgoraAsync()) return;
        if (!MesmaOrigem() || pendentes.Quantidade > 0) return;
        var contexto = grupo is not null ? ContextoParaAjuste(origem.Revisao.Projeto, grupo) : null;
        var pedido = new PedidoReauditoria(execucao.Pasta, perfil, itens, origem.Caminho, etapa, instrucao, contexto)
            { OriginalSha256 = identidade };
        var qgis = await ajustes.ResolverPastaQgisAnaliseAsync();
        if (!MesmaOrigem()) return;
        var iniciada = await PartirAsync(async _ => await sessaoNR.ReauditarAsync(execucao, pedido, qgis, ajustes.PastaKit, ajustes.PastaKitEfetiva), null);
        if (iniciada is null) return;
        MostrarMensagem(InfoBarSeverity.Informational, titulo, instrucao is not null ? FluxoReauditoria.IniciadaInstrucao : FluxoReauditoria.Iniciada(etapa, itens.Count));
        AtualizarComandos();
        if (JanelaGrupoAberta) AtualizarPropriedades();
    }

    /// <summary>O fim de uma reauditoria: o pacote da pasta da execução entra no relatório pedido (reaberto, se outro
    /// estiver aberto) como um Lote com histórico. Devolve as ressalvas da aplicação ou null se não aplicou.</summary>
    async Task<(bool Incompatibilidades, bool ConferirIndices)?> AplicarResultadoDaIaAsync(ExecucaoEmCurso e, string pacote,
        CancellationToken cancelar, string? cobertura)
    {
        var r = e.Reauditoria!;
        var titulo = string.IsNullOrWhiteSpace(r.Instrucao) ? FluxoReauditoria.TituloDa(r.Etapa, r.Itens.Count) : FluxoReauditoria.TituloInstrucao;
        return await NaFilaAsync<(bool Incompatibilidades, bool ConferirIndices)?>(async () =>
        {
            if (cancelar.IsCancellationRequested) return null;
            if (r.RelatorioOriginal is { } original && (sessao is null || !MesmoRegistro(sessao.Caminho, original)))
                if (!await AbrirPacoteAsync(original)) return null;
            // 2026-11-30: o resultado só entra com a página do relatório à vista. Com o Monitor de análise na frente, concluir a edição aberta
            // e recompor esperavam a página escondida sem fim, e a reauditoria ficava parada em "aguardando_aplicacao".
            FecharPaginaNovoRelatorio();
            if (sessao is not { SomenteLeitura: false } s || cancelar.IsCancellationRequested) return null;
            using var trava = await Task.Run(() => TravaExecucao.Tentar(e.Processo.Pasta, r.Perfil.Provedor));
            if (trava is null) return null;
            var conteudo = await Task.Run(() => r.ConferirResultado(e.Registro.Pasta, pacote));
            bool PodeAplicar() => !fechada && !cancelar.IsCancellationRequested && ReferenceEquals(sessao, s) &&
                r.RelatorioOriginal is not null && MesmoRegistro(s.Caminho, r.RelatorioOriginal) &&
                ExecucaoDoRelatorio.Identidade(s.Conteudo) == r.OriginalSha256;
            if (!PodeAplicar()) return null;
            var valoresDaIa = ResultadoDaIa.ValoresDaIa(s.Revisao.HistoricoCompleto);
            var mescla = ResultadoDaIa.Mesclar(s.Revisao.Projeto, conteudo.Projeto, r.Itens, valoresDaIa);
            // 2026-12-02: com a instrução do analista, as tabelas (índices, iluminação e ventilação) também entram, no mesmo lote.
            var comInstrucao = !string.IsNullOrWhiteSpace(r.Instrucao);
            if (comInstrucao)
                mescla = ResultadoDaIa.Juntar(mescla, ResultadoDaIa.MesclarTabelas(s.Revisao.Projeto, conteudo.Projeto, ResultadoDaIa.BlocosDaInstrucao, valoresDaIa));
            if (mescla.Lote is not null && !await AplicarResultadoDaRevisaoAsync(s, mescla.Lote, PodeAplicar)) return null;
            // Ainda sob a trava da execução, sem regravar uma tentativa posterior à mescla.
            try
            {
                using var registro = RegistroExecucao.Abrir(e.Registro.Pasta, e.Processo.Pasta);
                RegistrarSituacaoDaReauditoria(registro, r, "aplicada");
            }
            catch (Exception erro) when (erro is IOException or UnauthorizedAccessException or InvalidOperationException or System.Text.Json.JsonException)
            {
                RegistroErros.Gravar("reauditar.registro", erro);
                const string aviso = "O resultado entrou no relatório, mas não foi possível registrar a aplicação na execução.";
                cobertura = string.IsNullOrWhiteSpace(cobertura) ? aviso : cobertura + Environment.NewLine + aviso;
            }
            var indices = AvisoDaEntrega.IndicesDaProposta(conteudo.Manifesto.Avisos, comInstrucao);
            MostrarResultadoDaMescla(titulo, r.Etapa, mescla, cobertura, indices);
            return (mescla.SemCorrespondencia > 0, indices.Count > 0);
        });
    }

    void MostrarResultadoDaMescla(string titulo, EtapaRefeita etapa, ResultadoDaIa.Mescla mescla, string? cobertura = null,
        IReadOnlyList<string>? indices = null)
    {
        if (fechada) return;
        var texto = FluxoReauditoria.Aplicado(etapa, mescla);
        var conferirIndices = indices is { Count: > 0 };
        MostrarAvisoDaEntrega(AvisoDaEntrega.Aplicacao(titulo, texto, mescla.SemCorrespondencia > 0, cobertura, conferirIndices));
        var detalhes = FluxoReauditoria.DetalhesDaMescla(mescla);
        if (detalhes is null && !conferirIndices) return;
        var soIndices = detalhes is null;
        var tituloDetalhes = conferirIndices ? "Conferência da proposta da IA" : "Linhas mantidas na reauditoria";
        if (indices is { Count: > 0 })
        {
            var separador = Environment.NewLine + Environment.NewLine;
            var alertas = string.Join(separador, indices);
            detalhes = detalhes is null ? alertas : alertas + separador + "Linhas mantidas na reauditoria" + separador + detalhes;
        }
        var botao = new Button { Content = soIndices ? "Conferir índices" : "Conferir linhas" };
        botao.Click += async (_, _) => await TentarAsync(() => MostrarDialogoAsync(tituloDetalhes, new ScrollViewer
        {
            MaxHeight = 420,
            Content = new TextBlock { Text = detalhes, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true },
        }));
        AvisoDoModulo.ActionButton = botao;
    }

    /// <summary>Os modelos de um provedor para a janela (programas locais da análise) e o perfil já marcado (o do plugin para a etapa).</summary>
    (IReadOnlyList<ModeloIa> Modelos, PerfilDoPlugin? Padrao) ModelosDaReauditoria(Provedor p, EtapaRefeita etapa)
    {
        var catalogo = ModelosDoProvedor(p);
        var modelos = FluxoReauditoria.Modelos(p, catalogo);
        string? modelo = null, esforco = null;
        try
        {
            const string nome = "perfil-auditoria.json";
            if (pecasAgentes.SkillDoPlugin(p) is { } skill && File.Exists(Path.Combine(skill, "references", nome))
                && JsonNode.Parse(File.ReadAllText(Path.Combine(skill, "references", nome))) is JsonObject perfil)
            {
                modelo = perfil["modelo"]?.GetValue<string>();
                esforco = perfil["esforco"]?.GetValue<string>();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { }
        return (modelos, FluxoReauditoria.Padrao(modelos, modelo, esforco) is { } x ? new PerfilDoPlugin(x.Modelo, x.Esforco) : null);
    }

    /// <summary>Seleção do provedor, do modelo e do nível de inteligência. null = cancelada. A escolha não vai para os Ajustes.</summary>
    async Task<(PerfilReauditoria Perfil, string? Instrucao)?> EscolherPerfilAsync(ExecucaoDoRelatorio execucao, EtapaRefeita etapa, int itens, string? numeroDoItem,
        bool comInstrucao = false)
    {
        // 2026-11-30: a lista do Codex é relida pela rota da análise antes de abrir a janela (guardada há mais de 1 minuto), para mostrar os
        // modelos que a conta oferece agora; sem resposta, vale a guardada.
        if (pecasAgentes.Codex is not null || pecasAgentes.Claude is not null)
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Modelos", "Lendo os modelos das contas…");
            await AtualizarListasAntigasAsync(FonteIa.Codex, FonteIa.ClaudeCode, FonteIa.AnthropicApi);
        }
        return await DialogoReauditoriaAsync(execucao.Provedor, etapa, itens, numeroDoItem, comInstrucao, p =>
        {
            var (modelos, padrao) = ModelosDaReauditoria(p, etapa);
            return (modelos, padrao, OrquestradorAnalise.MotivoDoPlugin(p, pecasAgentes));
        });
    }

    // O diálogo recebe os modelos disponíveis e devolve uma escolha. A execução só começa em PrepararReauditoriaAsync.
    async Task<(PerfilReauditoria Perfil, string? Instrucao)?> DialogoReauditoriaAsync(Provedor inicial, EtapaRefeita etapa,
        int itens, string? numeroDoItem, bool comInstrucao,
        Func<Provedor, (IReadOnlyList<ModeloIa> Modelos, PerfilDoPlugin? Padrao, string? Bloqueio)> opcoes)
    {
        var conteudo = new StackPanel { Spacing = 12, MinWidth = Math.Clamp(Raiz.ActualWidth - 112, 0, 380) };
        conteudo.Children.Add(new TextBlock { Text = comInstrucao ? FluxoReauditoria.ExplicacaoInstrucao : FluxoReauditoria.Explicacao(etapa, itens, numeroDoItem), TextWrapping = TextWrapping.Wrap });
        // 2026-12-02: o pedido livre do analista (obrigatório neste caminho); a IA interpreta o comando.
        var caixaInstrucao = new TextBox
        {
            Header = FluxoReauditoria.RotuloInstrucao, PlaceholderText = FluxoReauditoria.ExemploInstrucao, AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap, MinHeight = 96, MaxHeight = 220, TextAlignment = TextAlignment.Left,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(caixaInstrucao, FluxoReauditoria.RotuloInstrucao);
        if (comInstrucao) conteudo.Children.Add(caixaInstrucao);
        var provedores = new RadioButtons { Header = "Inteligência artificial", MaxColumns = 3 };
        foreach (var p in Provedores.DaAnalise)
            provedores.Items.Add(new RadioButton { Content = Provedores.Nome(p), Tag = p });
        conteudo.Children.Add(provedores);
        var lugar = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        conteudo.Children.Add(lugar);
        var aviso = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        if (Application.Current.Resources.TryGetValue("SystemFillColorCautionBrush", out var cor) && cor is Microsoft.UI.Xaml.Media.Brush pincel)
            aviso.Foreground = pincel;
        conteudo.Children.Add(aviso);
        var nota = new TextBlock { Text = comInstrucao ? FluxoReauditoria.NotaInstrucao : FluxoReauditoria.Nota(etapa), TextWrapping = TextWrapping.Wrap };
        if (Application.Current.Resources.TryGetValue("PmvniSecondaryTextStyle", out var estilo) && estilo is Style est) nota.Style = est;
        conteudo.Children.Add(nota);
        var dlg = new ContentDialog
        {
            XamlRoot = Raiz.XamlRoot, Title = comInstrucao ? FluxoReauditoria.TituloInstrucao : FluxoReauditoria.TituloDa(etapa, itens),
            Content = new ScrollViewer { Content = conteudo, MaxHeight = 560, Padding = MotorInterface.RecuoRolagem },
            PrimaryButtonText = "Reauditar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = Raiz.ActualTheme,
        };
        Provedor provedor = inicial;
        PerfilDoPlugin? escolhido = null;
        var modeloOk = false;
        void Liberar() => dlg.IsPrimaryButtonEnabled = modeloOk && (!comInstrucao || FluxoReauditoria.Instrucao(caixaInstrucao.Text) is not null);
        caixaInstrucao.TextChanged += (_, _) => Liberar();
        void Mostrar(Provedor p)
        {
            provedor = p;
            var (modelos, padrao, bloqueio) = opcoes(p);
            var motivo = bloqueio ?? (padrao is null ? "Nenhum modelo de " + Provedores.Nome(p) + " foi encontrado neste computador." : null);
            aviso.Text = motivo ?? "";
            aviso.Visibility = motivo is null ? Visibility.Collapsed : Visibility.Visible;
            escolhido = padrao;
            if (padrao is null) { lugar.Content = null; modeloOk = false; Liberar(); return; }
            var seletores = new SeletoresPerfilPlugin();
            seletores.Configurar(FluxoReauditoria.Agente(etapa), padrao, padrao, modelos, novo => { escolhido = novo; return true; });
            lugar.Content = seletores;
            modeloOk = motivo is null;
            Liberar();
        }
        provedores.SelectionChanged += (_, _) => { if (provedores.SelectedItem is RadioButton { Tag: Provedor p }) Mostrar(p); };
        provedores.SelectedIndex = Provedores.DaAnalise.ToList().IndexOf(inicial);
        if (lugar.Content is null) Mostrar(inicial);
        if (await filaDialogos.MostrarAsync(dlg) != ContentDialogResult.Primary || escolhido is null || !modeloOk ||
            provedores.SelectedItem is not RadioButton { Tag: Provedor selecionado } || selecionado != provedor) return null;
        var instrucao = comInstrucao ? FluxoReauditoria.Instrucao(caixaInstrucao.Text) : null;
        if (comInstrucao && instrucao is null) return null;
        return (new PerfilReauditoria(provedor, escolhido.Modelo, escolhido.Esforco), instrucao);
    }
}
