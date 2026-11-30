using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>2026-11-29: Reauditar. Refaz só a auditoria final de um relatório gerado pela análise com IA (o relatório inteiro, pela faixa
/// Revisão, ou um item, pela janela do grupo), na pasta da execução que ainda está neste computador, sem refazer os 15 grupos. A janela de
/// escolha (provedor, modelo e nível) vale só para essa reauditoria. O andamento é o de uma análise (pílula do título e monitor); ao
/// terminar, o relatório reauditado abre no lugar do que estava aberto.</summary>
public sealed partial class MainWindow
{
    /// <summary>A execução do relatório aberto (null = não veio de uma análise com IA cuja pasta ainda existe, ou a procura não terminou).</summary>
    ExecucaoDoRelatorio? execucaoDoAberto;
    string? execucaoProcuradaPara;

    /// <summary>O relatório aberto pode ser reauditado agora: tem a pasta da execução e não há análise em andamento no processo.</summary>
    bool Reauditavel => sessao is not null && execucaoDoAberto is { } x && MesmoRegistro(execucaoProcuradaPara ?? "", sessao.Caminho)
        && !sessaoNR.EmAndamento(x.Processo.Pasta);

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
                if (itemNasPropriedades is not null && ItemSelecionado is { } it) MostrarReauditarNaJanela(it);
            }
            catch (Exception x) when (x is not OutOfMemoryException) { RegistroErros.Gravar("reauditar.procurar", x); }
        }
    }

    /// <summary>O id interno do item no registro da IA (o "id" do dados.json, que a importação guarda em <see cref="ItemRevisao.Outros"/>).</summary>
    static string? IdDaIa(ItemRevisao it) => it.Outros["id"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    /// <summary>"Reauditar este item" na janela do grupo: só num item vindo da IA, num relatório reauditável.</summary>
    void MostrarReauditarNaJanela(ItemRevisao it)
    {
        R.PropReauditar.Visibility = Reauditavel && !it.Criado && IdDaIa(it) is not null ? Visibility.Visible : Visibility.Collapsed;
        R.PropReauditar.IsEnabled = Reauditavel;
    }

    Task ReauditarItemAsync()
    {
        if (ItemSelecionado is not { } it || IdDaIa(it) is not { } id) return Task.CompletedTask;
        var numero = sessao?.Revisao.Projeto.NumeroAtual(it.Id) is { } n ? $"{n:00}" : null;
        return ReauditarAsync([id], numero);
    }

    /// <summary>Faixa › Revisão › Reauditar (itens vazio) ou o item da janela do grupo.</summary>
    async Task ReauditarAsync(IReadOnlyList<string> itens, string? numeroDoItem = null)
    {
        if (sessao is null) return;
        var caminho = sessao.Caminho;
        var execucao = execucaoDoAberto ?? await Task.Run(() => ExecucaoDoRelatorio.Localizar(caminho));
        if (execucao is null)
        {
            MostrarMensagem(InfoBarSeverity.Informational, FluxoReauditoria.Titulo, FluxoReauditoria.SemExecucao);
            return;
        }
        if (sessaoNR.EmAndamento(execucao.Processo.Pasta))
        {
            MostrarMensagem(InfoBarSeverity.Informational, FluxoReauditoria.Titulo, FluxoNovoRelatorio.EmAndamento);
            return;
        }
        await LerPecasAsync();
        if (await EscolherPerfilDaReauditoriaAsync(execucao, itens.Count, numeroDoItem) is not { } perfil) return;
        // O relatório reauditado é montado a partir dos registros da IA: o que estava sem gravar neste relatório é gravado antes.
        if (sessao is { TemAlteracoesNaoGravadas: true }) await GravarAgoraAsync();
        var pedido = new PedidoReauditoria(execucao.Pasta, perfil, itens, caminho);
        var iniciada = await PartirAsync(async () => await sessaoNR.ReauditarAsync(execucao, pedido, ajustes.PastaQgis, ajustes.PastaKit, ajustes.PastaKitEfetiva), null);
        if (iniciada is null) return;
        MostrarMensagem(InfoBarSeverity.Informational, FluxoReauditoria.Titulo, FluxoReauditoria.Iniciada(itens.Count));
        AtualizarComandos();
        if (ItemSelecionado is { } it) MostrarReauditarNaJanela(it);
    }

    /// <summary>Os modelos de um provedor para a janela (Codex ou Claude Code instalados) e o perfil já marcado (o da auditoria no plugin).</summary>
    (IReadOnlyList<ModeloIa> Modelos, PerfilDoPlugin? Padrao) ModelosDaReauditoria(Provedor p)
    {
        var catalogo = CatalogoDeModelos.Lista(p == Provedor.Claude ? FonteIa.ClaudeCode : FonteIa.Codex).Modelos;
        var modelos = FluxoReauditoria.Modelos(p, catalogo);
        string? modelo = null, esforco = null;
        try
        {
            if (pecasAgentes.SkillDoPlugin(p) is { } skill && File.Exists(Path.Combine(skill, "references", "perfil-auditoria.json"))
                && JsonNode.Parse(File.ReadAllText(Path.Combine(skill, "references", "perfil-auditoria.json"))) is JsonObject perfil)
            {
                modelo = perfil["modelo"]?.GetValue<string>();
                esforco = perfil["esforco"]?.GetValue<string>();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { }
        return (modelos, FluxoReauditoria.Padrao(modelos, modelo, esforco) is { } x ? new PerfilDoPlugin(x.Modelo, x.Esforco) : null);
    }

    /// <summary>A janela de escolha: ChatGPT ou Claude, o modelo e a inteligência. null = cancelada. A escolha não vai para os Ajustes.</summary>
    async Task<PerfilReauditoria?> EscolherPerfilDaReauditoriaAsync(ExecucaoDoRelatorio execucao, int itens, string? numeroDoItem)
    {
        var conteudo = new StackPanel { Spacing = 12, MinWidth = 380 };
        conteudo.Children.Add(new TextBlock { Text = FluxoReauditoria.Explicacao(itens, numeroDoItem), TextWrapping = TextWrapping.Wrap });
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
        conteudo.Children.Add(new TextBlock { Text = FluxoReauditoria.Nota, TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"] });
        var dlg = new ContentDialog
        {
            XamlRoot = Raiz.XamlRoot, Title = itens == 0 ? FluxoReauditoria.Titulo : FluxoReauditoria.TituloItem,
            Content = new ScrollViewer { Content = conteudo, MaxHeight = 560, Padding = new Thickness(0, 0, 14, 0) },
            PrimaryButtonText = "Reauditar", CloseButtonText = "Cancelar", DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = Raiz.ActualTheme,
        };
        Provedor provedor = execucao.Provedor;
        PerfilDoPlugin? escolhido = null;
        void Mostrar(Provedor p)
        {
            provedor = p;
            var (modelos, padrao) = ModelosDaReauditoria(p);
            var motivo = OrquestradorAnalise.MotivoDoPlugin(p, pecasAgentes)
                ?? (padrao is null ? "Nenhum modelo de " + Provedores.Nome(p) + " foi encontrado neste computador." : null);
            aviso.Text = motivo ?? "";
            aviso.Visibility = motivo is null ? Visibility.Collapsed : Visibility.Visible;
            escolhido = padrao;
            if (padrao is null) { lugar.Content = null; dlg.IsPrimaryButtonEnabled = false; return; }
            var seletores = new SeletoresPerfilPlugin();
            seletores.Configurar("Auditoria final", padrao, padrao, modelos, novo => { escolhido = novo; return true; });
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
