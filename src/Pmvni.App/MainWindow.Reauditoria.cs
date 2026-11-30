using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>2026-11-29: Reauditar; 2026-11-30: Refazer as vistas. Refaz só uma etapa de um relatório gerado pela análise com IA (a auditoria
/// final, do relatório inteiro ou de um item; ou as vistas de implantação e volumetria do Diagrama dos índices), na pasta da execução que ainda
/// está neste computador, sem refazer os 15 grupos. A janela de escolha (provedor, modelo e nível) vale só para essa execução. O andamento é o
/// de uma análise (pílula do título e monitor); ao terminar, o resultado entra no relatório aberto como alteração com histórico
/// (<see cref="ResultadoDaIa"/>, um Desfazer), sem desfazer as edições do analista.</summary>
public sealed partial class MainWindow
{
    /// <summary>A execução do relatório aberto (null = não veio de uma análise com IA cuja pasta ainda existe, ou a procura não terminou).</summary>
    ExecucaoDoRelatorio? execucaoDoAberto;
    string? execucaoProcuradaPara;
    /// <summary>O que o botão da janela do grupo faz agora ("Reauditar este item" ou "Refazer as vistas").</summary>
    Func<Task>? acaoReauditarNaJanela;

    /// <summary>O relatório aberto pode ter uma etapa refeita agora: tem a pasta da execução e não há análise em andamento no processo.</summary>
    bool Reauditavel => sessao is not null && execucaoDoAberto is { } x && MesmoRegistro(execucaoProcuradaPara ?? "", sessao.Caminho)
        && !sessaoNR.EmAndamento(x.Processo.Pasta);

    /// <summary>O relatório aberto tem as vistas do Diagrama dos índices.</summary>
    bool TemVistas => sessao?.Revisao.Projeto.Documento["diagrama"] is JsonObject d
        && (d[VistasDoDiagrama.Planta] is JsonObject || d[VistasDoDiagrama.Volumetria] is JsonObject);

    /// <summary>Procura (fora da thread da janela) a execução do relatório aberto quando ele muda; ao achar, atualiza os comandos.</summary>
    void ProcurarExecucaoDoAberto()
    {
        var caminho = sessao?.Caminho;
        if (caminho is null) { execucaoDoAberto = null; execucaoProcuradaPara = null; return; }
        if (execucaoProcuradaPara is not null && MesmoRegistro(execucaoProcuradaPara, caminho)) return;
        execucaoProcuradaPara = caminho;
        execucaoDoAberto = null;
        _ = ProcurarAsync();
        async Task ProcurarAsync()
        {
            try
            {
                var achada = await Task.Run(() => ExecucaoDoRelatorio.Localizar(caminho));
                if (fechada || sessao is null || !MesmoRegistro(sessao.Caminho, caminho)) return;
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
        if (!Reauditavel || it.Criado || IdDaIa(it) is null) { R.PropReauditar.Visibility = Visibility.Collapsed; return; }
        MostrarBotaoDaJanela(FluxoReauditoria.TituloItem,
            "A IA refaz só a auditoria final deste item e do grupo dele, com o modelo e o nível que você escolher; a auditoria dos demais itens fica como está.",
            ReauditarItemAsync);
    }

    /// <summary>"Refazer as vistas" na janela da vista do diagrama (situação do lote ou volumetria).</summary>
    void MostrarRefazerVistasNaJanela()
    {
        if (!Reauditavel || !TemVistas) { R.PropReauditar.Visibility = Visibility.Collapsed; return; }
        MostrarBotaoDaJanela(FluxoReauditoria.TituloVistas,
            "O agente gráfico desenha de novo as vistas de implantação e volumetria, com o modelo e o nível que você escolher; só as imagens mudam.",
            () => RefazerAsync(EtapaRefeita.Vistas, []));
    }

    Task ReauditarItemAsync()
    {
        if (ItemSelecionado is not { } it || IdDaIa(it) is not { } id) return Task.CompletedTask;
        var numero = sessao?.Revisao.Projeto.NumeroAtual(it.Id) is { } n ? $"{n:00}" : null;
        return RefazerAsync(EtapaRefeita.Auditoria, [id], numero);
    }

    /// <summary>Faixa › Revisão › Reauditar (itens vazio).</summary>
    Task ReauditarAsync(IReadOnlyList<string> itens) => RefazerAsync(EtapaRefeita.Auditoria, itens);

    /// <summary>A partida: a janela de escolha e a execução (no mesmo registro da análise).</summary>
    async Task RefazerAsync(EtapaRefeita etapa, IReadOnlyList<string> itens, string? numeroDoItem = null)
    {
        if (sessao is null) return;
        var caminho = sessao.Caminho;
        var execucao = execucaoDoAberto ?? await Task.Run(() => ExecucaoDoRelatorio.Localizar(caminho));
        var titulo = FluxoReauditoria.TituloDa(etapa, itens.Count);
        if (execucao is null)
        {
            MostrarMensagem(InfoBarSeverity.Informational, titulo, FluxoReauditoria.SemExecucao);
            return;
        }
        if (etapa == EtapaRefeita.Vistas && !TemVistas)
        {
            MostrarMensagem(InfoBarSeverity.Informational, titulo, FluxoReauditoria.SemVistas);
            return;
        }
        if (sessaoNR.EmAndamento(execucao.Processo.Pasta))
        {
            MostrarMensagem(InfoBarSeverity.Informational, titulo, FluxoNovoRelatorio.EmAndamento);
            return;
        }
        await LerPecasAsync();
        if (await EscolherPerfilAsync(execucao, etapa, itens.Count, numeroDoItem) is not { } perfil) return;
        // O resultado entra neste relatório: o que estava sem gravar é gravado antes (a aplicação vai para o histórico depois dele).
        if (sessao is { TemAlteracoesNaoGravadas: true }) await GravarAgoraAsync();
        var pedido = new PedidoReauditoria(execucao.Pasta, perfil, itens, caminho, etapa);
        var iniciada = await PartirAsync(async () => await sessaoNR.ReauditarAsync(execucao, pedido, ajustes.PastaQgis, ajustes.PastaKit, ajustes.PastaKitEfetiva), null);
        if (iniciada is null) return;
        MostrarMensagem(InfoBarSeverity.Informational, titulo, FluxoReauditoria.Iniciada(etapa, itens.Count));
        AtualizarComandos();
        if (JanelaGrupoAberta) AtualizarPropriedades();
    }

    /// <summary>O fim de uma reauditoria (ou das vistas refeitas): o pacote da pasta da execução entra no relatório pedido (reaberto, se outro
    /// estiver aberto) como um Lote com histórico. true = aplicado (mesmo sem mudança).</summary>
    async Task<bool> AplicarResultadoDaIaAsync(ExecucaoEmCurso e, string pacote, CancellationToken cancelar)
    {
        var r = e.Reauditoria!;
        var titulo = FluxoReauditoria.TituloDa(r.Etapa, r.Itens.Count);
        return await NaFilaAsync(async () =>
        {
            if (cancelar.IsCancellationRequested) return false;
            if (r.RelatorioOriginal is { } original && (sessao is null || !MesmoRegistro(sessao.Caminho, original)))
                if (!await AbrirPacoteAsync(original)) return false;
            // 2026-11-30: o resultado só entra com a página do relatório à vista. Com o Monitor de análise na frente, concluir a edição aberta
            // e recompor esperavam a página escondida sem fim, e a reauditoria ficava parada em "aguardando_aplicacao".
            FecharPaginaNovoRelatorio();
            if (sessao is not { } s) return false;
            var conteudo = await Task.Run(() => Pacote.Ler(pacote, completarMapa: false).Conteudo);
            if (cancelar.IsCancellationRequested) return false;
            string texto;
            if (r.Etapa == EtapaRefeita.Vistas)
            {
                var (lote, trocadas) = ResultadoDaIa.Vistas(s.Revisao.Projeto, conteudo, s.AdicionarImagem);
                if (lote is not null) await AplicarAsync(lote);
                texto = FluxoReauditoria.Aplicado(r.Etapa, 0, [], 0, trocadas.Count);
            }
            else
            {
                var mescla = ResultadoDaIa.Mesclar(s.Revisao.Projeto, conteudo.Projeto, r.Itens, ResultadoDaIa.ValoresDaIa(s.Revisao.HistoricoCompleto));
                if (mescla.Lote is not null) await AplicarAsync(mescla.Lote);
                texto = FluxoReauditoria.Aplicado(r.Etapa, mescla.Alterados, mescla.Preservados, mescla.SemCorrespondencia);
            }
            MostrarMensagem(InfoBarSeverity.Success, titulo, texto);
            return true;
        });
    }

    /// <summary>Os modelos de um provedor para a janela (Codex ou Claude Code instalados) e o perfil já marcado (o do plugin para a etapa).</summary>
    (IReadOnlyList<ModeloIa> Modelos, PerfilDoPlugin? Padrao) ModelosDaReauditoria(Provedor p, EtapaRefeita etapa)
    {
        var catalogo = ModelosDoProvedor(p);
        var modelos = FluxoReauditoria.Modelos(p, catalogo);
        string? modelo = null, esforco = null;
        try
        {
            var nome = etapa == EtapaRefeita.Vistas ? "perfil-grafica.json" : "perfil-auditoria.json";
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

    /// <summary>A janela de escolha: ChatGPT ou Claude, o modelo e a inteligência. null = cancelada. A escolha não vai para os Ajustes.</summary>
    async Task<PerfilReauditoria?> EscolherPerfilAsync(ExecucaoDoRelatorio execucao, EtapaRefeita etapa, int itens, string? numeroDoItem)
    {
        // 2026-11-30: a lista do Codex é relida pela rota da análise antes de abrir a janela (guardada há mais de 30 min), para mostrar os
        // modelos que a conta oferece agora; sem resposta, vale a guardada.
        if (pecasAgentes.Codex is not null && (CatalogoDeModelos.Lista(FonteIa.Codex).LidaEm ?? DateTimeOffset.MinValue) < DateTimeOffset.UtcNow.AddMinutes(-30))
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Modelos", "Lendo os modelos da conta pela rota da análise…");
            try { await Task.Run(() => CatalogoDeModelos.AtualizarAsync(pecasAgentes, [FonteIa.Codex], CancellationToken.None)); }
            catch (Exception e) { System.Diagnostics.Debug.WriteLine("[modelos] " + e.Message); }
        }
        var conteudo = new StackPanel { Spacing = 12, MinWidth = 380 };
        conteudo.Children.Add(new TextBlock { Text = FluxoReauditoria.Explicacao(etapa, itens, numeroDoItem), TextWrapping = TextWrapping.Wrap });
        var provedores = new RadioButtons { Header = "Inteligência artificial", MaxColumns = 2 };
        foreach (var p in new[] { Provedor.ChatGpt, Provedor.Claude })
            provedores.Items.Add(new RadioButton { Content = Provedores.Nome(p), Tag = p });
        conteudo.Children.Add(provedores);
        var lugar = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        conteudo.Children.Add(lugar);
        var aviso = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        if (Application.Current.Resources.TryGetValue("SystemFillColorCautionBrush", out var cor) && cor is Microsoft.UI.Xaml.Media.Brush pincel)
            aviso.Foreground = pincel;
        conteudo.Children.Add(aviso);
        var nota = new TextBlock { Text = FluxoReauditoria.Nota(etapa), TextWrapping = TextWrapping.Wrap };
        if (Application.Current.Resources.TryGetValue("PmvniSecondaryTextStyle", out var estilo) && estilo is Style est) nota.Style = est;
        conteudo.Children.Add(nota);
        var dlg = new ContentDialog
        {
            XamlRoot = Raiz.XamlRoot, Title = FluxoReauditoria.TituloDa(etapa, itens),
            Content = new ScrollViewer { Content = conteudo, MaxHeight = 560, Padding = new Thickness(0, 0, 14, 0) },
            PrimaryButtonText = etapa == EtapaRefeita.Vistas ? "Refazer" : "Reauditar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = Raiz.ActualTheme,
        };
        Provedor provedor = execucao.Provedor;
        PerfilDoPlugin? escolhido = null;
        void Mostrar(Provedor p)
        {
            provedor = p;
            var (modelos, padrao) = ModelosDaReauditoria(p, etapa);
            var motivo = OrquestradorAnalise.MotivoDoPlugin(p, pecasAgentes)
                ?? (padrao is null ? "Nenhum modelo de " + Provedores.Nome(p) + " foi encontrado neste computador." : null);
            aviso.Text = motivo ?? "";
            aviso.Visibility = motivo is null ? Visibility.Collapsed : Visibility.Visible;
            escolhido = padrao;
            if (padrao is null) { lugar.Content = null; dlg.IsPrimaryButtonEnabled = false; return; }
            var seletores = new SeletoresPerfilPlugin();
            seletores.Configurar(FluxoReauditoria.Agente(etapa), padrao, padrao, modelos, novo => { escolhido = novo; return true; });
            lugar.Content = seletores;
            dlg.IsPrimaryButtonEnabled = motivo is null;
        }
        provedores.SelectionChanged += (_, _) => { if (provedores.SelectedItem is RadioButton { Tag: Provedor p }) Mostrar(p); };
        provedores.SelectedIndex = execucao.Provedor == Provedor.Claude ? 1 : 0;
        Mostrar(execucao.Provedor);
        if (await dlg.ShowAsync() != ContentDialogResult.Primary || escolhido is null) return null;
        return new PerfilReauditoria(provedor, escolhido.Modelo, escolhido.Esforco);
    }
}
