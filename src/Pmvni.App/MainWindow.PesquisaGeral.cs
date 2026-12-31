using System.Globalization;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Legislacao;
using Pmvni.Revisao;
using ChaveColunaAc = Pmvni.Acompanhamento.ChaveColuna;
using LinhaDaPlanilha = Pmvni.Acompanhamento.LinhaProcesso;
using VirtualKey = Windows.System.VirtualKey;

namespace Pmvni.App;

/// <summary>Pesquisa geral na caixa da barra de título (2026-11-17). Digitar continua filtrando o módulo à vista como antes (folhas do
/// relatório, lista de Processos, planilha, leis); além disso, abaixo da caixa abre uma lista com o que o app inteiro tem com
/// aquele termo, agrupada por tipo: funções da faixa e módulos, ajustes, processos, planilha do Acompanhamento, arquivos (relatórios e
/// despachos), leis e trechos do texto das leis. ↑/↓ escolhem, Enter abre, Esc fecha (o segundo Esc faz o de sempre). O catálogo e a
/// comparação são de <see cref="PesquisaGeral"/>; aqui ficam a lista, a leitura em segundo plano (cancelável) e o que cada escolha faz.</summary>
public sealed partial class MainWindow
{
    static readonly TimeSpan EsperaPesquisaGeral = TimeSpan.FromMilliseconds(150);
    static readonly TimeSpan ValidadeDosArquivos = TimeSpan.FromMinutes(3);
    static readonly TimeSpan ValidadeDasLeis = TimeSpan.FromMinutes(1);

    DispatcherQueueTimer esperaGeral = null!;
    CancellationTokenSource? pesquisaGeralCts;
    Border molduraGeral = null!;
    Popup resultadosGeral = null!;
    StackPanel listaGeral = null!;
    ScrollViewer rolagemGeral = null!;
    TextBlock rodapeGeral = null!;
    readonly List<(ItemPesquisaGeral Item, Grid Linha)> linhasGeral = [];
    int selecionadoGeral = -1;
    int apontadoGeral = -1;
    string termoGeralMostrado = "";

    // Fontes (cada uma reaproveita os itens enquanto a lista de origem é a mesma).
    IReadOnlyList<ItemPesquisaGeral>? funcoesGeral, ajustesGeral;
    (object? Fonte, IReadOnlyList<ItemPesquisaGeral> Itens) processosGeral = (null, []), despachosGeral = (null, []), planilhaGeral = (null, []), leisGeral = (null, []);
    IReadOnlyList<ItemPesquisaGeral> processosLidosGeral = [], arquivosGeral = [];
    string? pastaLidaGeral;
    DateTime arquivosLidosEm;
    string avisoPastasGeral = "";
    bool falhaLeisGeral;
    bool pesquisaIncompleta;
    Task leituraGeral = Task.CompletedTask;
    CancellationTokenSource? leituraDePastasGeral;
    IReadOnlyList<Anexo> leisLidasGeral = [];
    DateTime leisLidasEm;
    Task leituraDasLeisGeral = Task.CompletedTask;

    // ---------- acessores ----------
    internal bool ListaGeralAberta => resultadosGeral?.IsOpen == true;

    void IniciarPesquisaGeral()
    {
        esperaGeral = DispatcherQueue.GetForCurrentThread().CreateTimer();
        esperaGeral.Interval = EsperaPesquisaGeral;
        esperaGeral.IsRepeating = false;
        esperaGeral.Tick += (_, _) =>
        {
            esperaGeral.Stop();
            _ = PesquisarGeralAsync();
        };
        MontarListaGeral();
        CaixaPesquisa.AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(AoTeclarNaPesquisaGeral), handledEventsToo: true);
        CaixaPesquisa.LostFocus += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (Raiz.XamlRoot is null) return;
            if (FocusManager.GetFocusedElement(Raiz.XamlRoot) is DependencyObject f && (ReferenceEquals(f, CaixaPesquisa) || DentroDe(f, molduraGeral))) return;
            FecharPesquisaGeral();
        });
        // Clique fora da caixa e da lista fecha a lista (inclusive em área que não recebe foco).
        Raiz.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.OriginalSource is not DependencyObject o) return;
            if (DentroDe(o, molduraGeral) || DentroDe(o, MolduraPesquisa)) return;
            FecharPesquisaGeral();
        }), handledEventsToo: true);
        Activated += (_, e) => { if (e.WindowActivationState == WindowActivationState.Deactivated) FecharPesquisaGeral(); };
        Closed += (_, _) => { esperaGeral.Stop(); pesquisaGeralCts?.Cancel(); leituraDePastasGeral?.Cancel(); };
        CaixaPesquisa.PlaceholderText = PesquisaGeral.Placeholder;
        AutomationProperties.SetName(CaixaPesquisa, PesquisaGeral.NomeAcessivel);
    }

    static bool DentroDe(DependencyObject o, DependencyObject alvo)
    {
        for (DependencyObject? x = o; x is not null; x = VisualTreeHelper.GetParent(x) ?? (x as FrameworkElement)?.Parent)
            if (ReferenceEquals(x, alvo)) return true;
        return false;
    }

    /// <summary>A lista sobrepõe o conteúdo abaixo da área de arraste da barra de título.</summary>
    void MontarListaGeral()
    {
        molduraGeral = (Border)((DataTemplate)Application.Current.Resources["PmvniResultadosPesquisa"]).LoadContent();
        rolagemGeral = (ScrollViewer)molduraGeral.FindName("Rolagem");
        listaGeral = (StackPanel)molduraGeral.FindName("Lista");
        rodapeGeral = (TextBlock)molduraGeral.FindName("Rodape");
        molduraGeral.HorizontalAlignment = HorizontalAlignment.Left;
        molduraGeral.VerticalAlignment = VerticalAlignment.Top;
        // O Popup recebe o ponteiro acima da página. O campo continua editável e
        // o clique externo é tratado na raiz, sem consumir o próximo comando.
        resultadosGeral = new Popup { Child = molduraGeral, IsLightDismissEnabled = false, ShouldConstrainToRootBounds = true };
        Closed += (_, _) => resultadosGeral.IsOpen = false;
    }

    // ---------- digitação e teclado ----------

    /// <summary>Chamado a cada letra (fora de quando o app escreve na caixa): espera 150 ms a digitação assentar.</summary>
    void AgendarPesquisaGeral()
    {
        esperaGeral.Stop();
        pesquisaGeralCts?.Cancel();
        if (!PesquisaGeral.PodeSugerir(CaixaPesquisa.Text, CaixaPesquisa.FocusState != FocusState.Unfocused))
        {
            FecharPesquisaGeral();
            return;
        }
        esperaGeral.Start();
    }

    void AoTeclarNaPesquisaGeral(object sender, KeyRoutedEventArgs e)
    {
        if (!ListaGeralAberta)
        {
            // ↓ com termo e a lista fechada: abre de novo.
            if (e.Key == VirtualKey.Down)
            {
                e.Handled = true;
                esperaGeral.Stop();
                _ = PesquisarGeralAsync(selecionarPrimeiro: true);
            }
            return;
        }
        switch (e.Key)
        {
            case VirtualKey.F5 when pesquisaIncompleta:
                e.Handled = true;
                arquivosLidosEm = leisLidasEm = default;
                _ = PesquisarGeralAsync();
                break;
            case VirtualKey.Down: e.Handled = true; MoverSelecaoGeral(+1); break;
            case VirtualKey.Up: e.Handled = true; MoverSelecaoGeral(-1); break;
            case VirtualKey.PageDown: e.Handled = true; MoverSelecaoGeral(+5); break;
            case VirtualKey.PageUp: e.Handled = true; MoverSelecaoGeral(-5); break;
            case VirtualKey.Enter when AlvoGeral >= 0 && AlvoGeral < linhasGeral.Count
                && CaixaPesquisa.Text.Trim() == termoGeralMostrado:
                // Só com um resultado escolhido; sem escolha, o Enter segue para o módulo (próxima ocorrência etc.).
                e.Handled = true;
                _ = EscolherResultadoGeralAsync(linhasGeral[AlvoGeral].Item);
                break;
            case VirtualKey.Escape:
                // O primeiro Esc fecha a lista; o seguinte faz o de sempre (limpa a caixa).
                e.Handled = true;
                FecharPesquisaGeral();
                break;
            case VirtualKey.Tab:
                FecharPesquisaGeral();
                break;
        }
    }

    void MoverSelecaoGeral(int passo)
    {
        if (linhasGeral.Count == 0) return;
        var novo = selecionadoGeral < 0 ? (passo > 0 ? 0 : linhasGeral.Count - 1) : Math.Clamp(selecionadoGeral + passo, 0, linhasGeral.Count - 1);
        SelecionarGeral(novo, anunciar: true);
    }

    void SelecionarGeral(int indice, bool anunciar)
    {
        apontadoGeral = -1;
        selecionadoGeral = indice;
        AtualizarRealceLinhasGeral();
        if (indice < 0 || indice >= linhasGeral.Count) return;
        var linha = linhasGeral[indice].Linha;
        linha.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
        if (anunciar)
            Anunciar($"{linhasGeral[indice].Item.NomeAcessivel}. {(indice + 1).ToString(CultureInfo.InvariantCulture)} de {linhasGeral.Count.ToString(CultureInfo.InvariantCulture)}");
    }

    int AlvoGeral => apontadoGeral >= 0 ? apontadoGeral : selecionadoGeral;

    void AtualizarRealceLinhasGeral()
    {
        // Apenas uma linha fica destacada por vez: o ponteiro tem prioridade visual imediata,
        // e ao sair da lista o destaque volta à seleção do teclado (se houver).
        int ativo = AlvoGeral;
        for (var i = 0; i < linhasGeral.Count; i++) Realcar(linhasGeral[i].Linha, i == ativo);
    }

    static void Realcar(Grid linha, bool sim)
    {
        if (linha.FindName("Realce") is UIElement r) AplicarRealceGeral(r, sim ? 1 : 0);
        ((TextBlock)linha.FindName("Titulo")).FontWeight = new Windows.UI.Text.FontWeight { Weight = (ushort)(sim ? 550 : 400) };
        if (linha.FindName("Marca") is UIElement m) m.Opacity = sim ? 1 : 0;
    }

    static void AplicarRealceGeral(UIElement realce, double opacidade)
    {
        if (realce.Opacity == opacidade) return;
        realce.OpacityTransition = Movimento.Permitido
            ? realce.OpacityTransition ?? new ScalarTransition { Duration = TimeSpan.FromMilliseconds(Ritmo.Sobre) }
            : null;
        realce.Opacity = opacidade;
    }

    /// <summary>O Narrador lê o resultado escolhido com as setas e a contagem quando a lista muda (o foco fica na caixa).</summary>
    void Anunciar(string texto)
    {
        try
        {
            var peer = FrameworkElementAutomationPeer.FromElement(CaixaPesquisa) ?? FrameworkElementAutomationPeer.CreatePeerForElement(CaixaPesquisa);
            peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, texto, "pmvni.pesquisa.geral");
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine("[pesquisa geral] " + e.Message); }
    }

    void FecharPesquisaGeral()
    {
        // Também vale antes da primeira resposta. Perder o foco ou mudar de módulo durante
        // a espera da digitação ou a leitura das pastas não deve reabrir a lista.
        esperaGeral.Stop();
        pesquisaGeralCts?.Cancel();
        if (!ListaGeralAberta) return;
        resultadosGeral.IsOpen = false;
        selecionadoGeral = -1;
        apontadoGeral = -1;
    }

    // ---------- a pesquisa ----------

    /// <summary>Duas etapas, ambas canceladas por uma letra nova: (1) o que está em memória (funções, ajustes, processos e despachos já lidos,
    /// planilha, leis, recentes), na hora; (2) depois da leitura das pastas dos processos e do índice de texto das leis, em segundo plano.</summary>
    internal async Task PesquisarGeralAsync(bool selecionarPrimeiro = false)
    {
        pesquisaGeralCts?.Cancel();
        var cts = new CancellationTokenSource();
        pesquisaGeralCts = cts;
        var ct = cts.Token;
        var termo = CaixaPesquisa.Text.Trim();
        try
        {
            if (!fechada && termo.Length == 0) { Sugerir(); return; }
            if (termo.Length < PesquisaGeral.MinimoDoTermo || fechada) { FecharPesquisaGeral(); return; }

            GarantirFontesDaPesquisaGeral();
            // As leituras podem terminar durante a primeira busca, depois da cópia dos itens.
            var lendoFontes = !leituraGeral.IsCompleted || !leituraDasLeisGeral.IsCompleted;
            var itens = ItensEmMemoriaGeral();
            var grupos = await Task.Run(() => PesquisaGeral.Pesquisar(termo, itens, ct), ct);
            if (ct.IsCancellationRequested || fechada) return;
            var comTexto = PesquisaGeral.Normalizar(termo).Length >= 3 && legislacao is not null;
            var pendente = lendoFontes || comTexto;
            MostrarResultadosGerais(termo, grupos, pendente, selecionarPrimeiro);
            // 2026-11-28 (APP-26): sem leitura em curso nem texto de lei a procurar, a etapa 2 só remontava a mesma lista.
            if (!pendente) return;

            // Etapa 2: espera as leituras em curso e procura também no texto das leis.
            try { await leituraGeral.WaitAsync(ct); } catch (Exception e) when (e is not OperationCanceledException) { }
            try { await leituraDasLeisGeral.WaitAsync(ct); } catch (Exception e) when (e is not OperationCanceledException) { }
            IReadOnlyList<ItemPesquisaGeral> trechos = [];
            bool falhaTexto = false;
            if (comTexto)
            {
                try
                {
                    var indice = await legislacao!.IndiceAsync().WaitAsync(ct);
                    var achados = await Task.Run(() => indice.Pesquisar(termo, 6), ct);
                    var leis = LeisConhecidas().DistinctBy(a => a.Id).ToDictionary(a => a.Id, StringComparer.Ordinal);
                    trechos = PesquisaGeral.DeTrechos(achados.Resultados.Take(6), leis, termo);
                }
                catch (Exception e) when (e is not OperationCanceledException) { falhaTexto = true; RegistroErros.Gravar("pesquisa.geral.leis", e); }
            }
            if (ct.IsCancellationRequested || fechada) return;
            var todos = ItensEmMemoriaGeral().Concat(trechos).ToList();
            grupos = await Task.Run(() => PesquisaGeral.Pesquisar(termo, todos, ct), ct);
            if (ct.IsCancellationRequested || fechada) return;
            // Não desconectar o botão sob o ponteiro entre pressionar e soltar. Se o clique
            // concluir a pesquisa, o cancelamento impede que a etapa 2 volte a abrir o menu.
            while (listaGeral.Children.OfType<Button>().Any(b => b.IsPressed))
                await Task.Delay(32, ct);
            ct.ThrowIfCancellationRequested();
            MostrarResultadosGerais(termo, grupos, pendente: false, selecionarPrimeiro, falhaTexto);
        }
        catch (OperationCanceledException) { /* uma letra nova assumiu */ }
        catch (Exception e) { RegistroErros.Gravar("pesquisa.geral", e); }
        finally
        {
            // Cada pesquisa libera o seu CTS ao terminar; o campo só é limpo se ainda é o dela (uma letra nova já pôs outro).
            if (ReferenceEquals(pesquisaGeralCts, cts)) pesquisaGeralCts = null;
            cts.Dispose();
        }
    }

    /// <summary>Tudo o que já está em memória, na ordem de prioridade dos duplicados (o despacho lido pelo módulo antes do achado na varredura).</summary>
    List<ItemPesquisaGeral> ItensEmMemoriaGeral()
    {
        funcoesGeral ??= PesquisaGeral.Funcoes();
        ajustesGeral ??= PesquisaGeral.Ajustes(PaginaDeAjustes.OpcoesDaTela());
        var lista = new List<ItemPesquisaGeral>(funcoesGeral.Count + ajustesGeral.Count + 256);
        lista.AddRange(funcoesGeral);
        lista.AddRange(ajustesGeral);
        // Processos: a lista do módulo, se já foi lida; senão, a leitura da própria pesquisa.
        if (linhasProcessos.Count > 0)
            lista.AddRange(Reaproveitar(ref processosGeral, linhasProcessos, () => PesquisaGeral.DeProcessos(linhasProcessos.Select(l => l.Processo))));
        else lista.AddRange(processosLidosGeral);
        if (planilha is { } p)
            lista.AddRange(Reaproveitar(ref planilhaGeral, p, () => PesquisaGeral.DeAcompanhamento(p.Linhas.Select(ParaAcompanhado))));
        lista.AddRange(PesquisaGeral.DeRecentes(ajustes.Recentes));
        if (todosDespachos.Count > 0)
            lista.AddRange(Reaproveitar(ref despachosGeral, todosDespachos, () => PesquisaGeral.DeDespachos(todosDespachos)));
        lista.AddRange(arquivosGeral);
        var leis = LeisConhecidas();
        lista.AddRange(Reaproveitar(ref leisGeral, leis, () => PesquisaGeral.DeLeis(leis)));
        return lista;
    }

    static IReadOnlyList<ItemPesquisaGeral> Reaproveitar(ref (object? Fonte, IReadOnlyList<ItemPesquisaGeral> Itens) cache, object fonte, Func<IReadOnlyList<ItemPesquisaGeral>> criar)
    {
        if (!ReferenceEquals(cache.Fonte, fonte)) cache = (fonte, criar());
        return cache.Itens;
    }

    static ProcessoAcompanhado ParaAcompanhado(LinhaDaPlanilha l) =>
        new(l.Processo, l.Texto(ChaveColunaAc.Requerente), l.Status, l.ProcessoNormalizado);

    IReadOnlyList<Anexo> LeisConhecidas() => anexosDoModulo.Count > 0 ? anexosDoModulo : leisLidasGeral;

    /// <summary>Começa (em segundo plano, sem prender a tela) a leitura do que ainda não está em memória ou ficou velho: as pastas dos processos
    /// (processos, relatórios e arquivos das pastas DESPACHO) e a lista de leis anexadas.</summary>
    void GarantirFontesDaPesquisaGeral()
    {
        var pasta = ajustes.PastaProcessosEfetiva;
        if (leituraGeral.IsCompleted && (!string.Equals(pastaLidaGeral, pasta, StringComparison.OrdinalIgnoreCase) || DateTime.UtcNow - arquivosLidosEm > ValidadeDosArquivos))
            leituraGeral = LerPastasDaPesquisaGeralAsync(pasta);
        if (leituraDasLeisGeral.IsCompleted && anexosDoModulo.Count == 0 && legislacao is not null && DateTime.UtcNow - leisLidasEm > ValidadeDasLeis)
            leituraDasLeisGeral = LerLeisDaPesquisaGeralAsync();
    }

    void InvalidarPastasDaPesquisaGeral()
    {
        FecharPesquisaGeral();
        leituraDePastasGeral?.Cancel();
        leituraGeral = Task.CompletedTask;
        pastaLidaGeral = null;
        avisoPastasGeral = "";
        processosLidosGeral = arquivosGeral = [];
        processosGeral = despachosGeral = (null, []);
    }

    async Task LerPastasDaPesquisaGeralAsync(string pasta)
    {
        using var origem = leituraDePastasGeral = new CancellationTokenSource();
        var ct = origem.Token;
        try
        {
            var (processos, arquivos, aviso) = await Task.Run(() =>
            {
                if (!Directory.Exists(pasta)) throw new DirectoryNotFoundException();
                var lidos = Processos.Listar(pasta, ct);
                string mensagem = lidos.Avisos.Count > 0 ? "Lista de processos incompleta." : "";
                var lista = PesquisaGeral.ArquivosDosProcessos(lidos.Itens, ct, avisar: m => mensagem = m);
                return (PesquisaGeral.DeProcessos(lidos.Itens), PesquisaGeral.DeArquivos(lista), mensagem);
            }, ct);
            if (ct.IsCancellationRequested || fechada) return;
            avisoPastasGeral = aviso;
            if (aviso.Length > 0 && pastaLidaGeral == pasta && arquivosGeral.Count > 0)
            {
                avisoPastasGeral += " Exibindo a última leitura completa.";
                arquivosLidosEm = default;
                return;
            }
            processosLidosGeral = processos;
            arquivosGeral = arquivos;
            // 2026-11-28 (APP-26): só uma leitura bem-sucedida marca a pasta como lida; uma falha volta a tentar na próxima pesquisa.
            pastaLidaGeral = pasta;
            arquivosLidosEm = aviso.Length == 0 ? DateTime.UtcNow : default;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (ct.IsCancellationRequested || fechada) return;
            avisoPastasGeral = "Pastas indisponíveis.";
            if (pastaLidaGeral != pasta) processosLidosGeral = arquivosGeral = [];
            else if (arquivosGeral.Count > 0) avisoPastasGeral += " Exibindo a última leitura.";
            arquivosLidosEm = default;
            if (e is not DirectoryNotFoundException) RegistroErros.Gravar("pesquisa.geral.pastas", e);
        }
        finally { if (ReferenceEquals(leituraDePastasGeral, origem)) leituraDePastasGeral = null; }
    }

    async Task LerLeisDaPesquisaGeralAsync()
    {
        try
        {
            var leis = await Task.Run(legislacao.Acervo.Listar);
            if (!fechada) leisLidasGeral = leis;
            falhaLeisGeral = false;
            leisLidasEm = DateTime.UtcNow;
        }
        catch (Exception e) { falhaLeisGeral = true; RegistroErros.Gravar("pesquisa.geral.leis", e); }
    }

    // ---------- a lista ----------

    void MostrarResultadosGerais(string termo, IReadOnlyList<GrupoPesquisaGeral> grupos, bool pendente, bool selecionarPrimeiro,
        bool falhaTexto = false)
    {
        if (fechada || CaixaPesquisa.Text.Trim() != termo) return;
        var mesmoTermo = termo == termoGeralMostrado && ListaGeralAberta;
        var chaveAntes = mesmoTermo && selecionadoGeral >= 0 && selecionadoGeral < linhasGeral.Count ? linhasGeral[selecionadoGeral].Item.Chave : null;
        termoGeralMostrado = termo;
        listaGeral.Children.Clear();
        linhasGeral.Clear();
        foreach (var g in grupos)
        {
            if (g.Itens.Count > 0) listaGeral.Children.Add(CabecalhoGeral(g.Nome));
            foreach (var item in g.Itens)
            {
                var botao = LinhaGeral(item, linhasGeral.Count);
                linhasGeral.Add((item, (Grid)botao.Content));
                listaGeral.Children.Add(botao);
            }
        }
        var aviso = pendente ? "" : (avisoPastasGeral + (falhaTexto || falhaLeisGeral ? " Consulta de leis incompleta." : "")).Trim();
        pesquisaIncompleta = aviso.Length > 0;
        if (linhasGeral.Count == 0)
            listaGeral.Children.Add(CabecalhoGeral(pendente ? "Procurando…" : aviso.Length > 0
                ? "Sem resultados nas fontes consultadas." : $"Nada encontrado para “{termo}”.", vazio: true));
        rodapeGeral.Visibility = termo.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        rodapeGeral.TextWrapping = TextWrapping.Wrap;
        rodapeGeral.Text = (pendente ? "Procurando também nas pastas dos processos e no texto das leis…  " :
            aviso.Length > 0 ? aviso + "  F5 tenta de novo.  " : "")
            + (linhasGeral.Count > 0 ? "↑↓ escolhem · Enter abre · Esc fecha" : "Esc fecha");
        // A escolha continua no mesmo item quando a lista se completa; sem escolha, só com termo digitado e nos módulos sem pesquisa própria
        // já escolhe o primeiro (no menu inicial vazio nada começa preso em destaque até o usuário apontar ou teclar).
        var indice = chaveAntes is null ? -1 : linhasGeral.FindIndex(l => l.Item.Chave == chaveAntes);
        if (indice < 0 && linhasGeral.Count > 0 && (selecionarPrimeiro || (termo.Length > 0 && !pesquisaDoModuloHabilitada))) indice = 0;
        apontadoGeral = -1;
        AbrirListaGeral();
        if (!mesmoTermo) rolagemGeral.ChangeView(null, 0, null, disableAnimation: true);
        SelecionarGeral(indice, anunciar: false);
        if (!mesmoTermo || !pendente)
            Anunciar(aviso.Length > 0 ? aviso : linhasGeral.Count == 0 ? (pendente ? "Procurando" : "Nenhum resultado")
                : linhasGeral.Count == 1 ? "1 resultado" : $"{linhasGeral.Count.ToString(CultureInfo.InvariantCulture)} resultados");
    }

    void AbrirListaGeral()
    {
        molduraGeral.RequestedTheme = Raiz.ActualTheme;
        PosicionarListaGeral();
        if (!ListaGeralAberta)
        {
            resultadosGeral.XamlRoot = Raiz.XamlRoot;
            resultadosGeral.IsOpen = true;
            DesfoqueDoFundo.AplicarNoPopup(molduraGeral);
            AnimarMenu();
        }
        else DesfoqueDoFundo.AplicarNoPopup(molduraGeral);
        FormatarLinhas();
    }

    void PosicionarListaGeral()
    {
        var canto = MolduraPesquisa.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point(0, MolduraPesquisa.ActualHeight));
        PosicionarSugestoes(canto.X,canto.Y);
    }

    static FrameworkElement CabecalhoGeral(string texto, bool vazio = false)
    {
        var t = new TextBlock
        {
            Text = texto,
            TextWrapping = TextWrapping.Wrap,
            Margin = vazio ? new Thickness(10, 12, 10, 12) : new Thickness(10, 10, 10, 4),
            Style = (Style)Application.Current.Resources[vazio ? "PmvniSecondaryTextStyle" : "PmvniPainelCartaoTitulo"],
        };
        if (!vazio) { AutomationProperties.SetName(t, texto); AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2); }
        return t;
    }

    Button LinhaGeral(ItemPesquisaGeral item, int indice)
    {
        var botao = (Button)((DataTemplate)Application.Current.Resources["PmvniAcaoResultadoPesquisa"]).LoadContent();
        var linha = (Grid)((DataTemplate)Application.Current.Resources["PmvniResultadoPesquisa"]).LoadContent();
        botao.Content = linha;
        var icone = (Grid)linha.FindName("Icone");
        if (item is { Tipo: TipoResultadoGeral.Modulo, Modulo: Modulo marca } && marca is Modulo.WhatsApp or Modulo.Gemini)
            icone.Children.Add(new IconeDeModulo
            {
                Modulo = marca, Width = 20, Height = 20,
                Style = (Style)Application.Current.Resources["PmvniGlifoModuloInativoStyle"],
            });
        else
        {
            var glifo = item switch
            {
                { Tipo: TipoResultadoGeral.Funcao, Dado: string id } => FaixaDeOpcoes.GlifoDoComando(id, item.Glifo),
                { Tipo: TipoResultadoGeral.Modulo, Modulo: Modulo modulo } => Glifos.DoModulo(modulo),
                _ => item.Glifo,
            };
            var fonte = new FontIcon { Glyph = glifo, Style = (Style)Application.Current.Resources["PmvniIconeAcaoSecundario"] };
            AutomationProperties.SetAccessibilityView(fonte, AccessibilityView.Raw);
            icone.Children.Add(fonte);
        }
        // 1.0.0: o trecho que casa com o termo fica em negrito (a cor continua a do tema, claro ou escuro).
        var titulo = (TextBlock)linha.FindName("Titulo");
        foreach (var (texto, marcado) in PesquisaGeral.Destacar(item.Titulo, termoGeralMostrado))
        {
            var trecho = new Microsoft.UI.Xaml.Documents.Run { Text = texto };
            if (marcado) trecho.FontWeight = Tipografia.PesoNegrito;
            titulo.Inlines.Add(trecho);
        }
        var categoria = (TextBlock)linha.FindName("Categoria");
        var onde = (TextBlock)linha.FindName("Onde");
        categoria.Text = termoGeralMostrado.Length == 0 ? item.Atalhos.FirstOrDefault() ?? "›" : item.Categoria;
        onde.Text = item.Onde;
        AutomationProperties.SetName(botao, item.NomeAcessivel);
        ToolTipService.SetToolTip(botao, item.NomeAcessivel);
        // O Button decide entre clique, toque e rolagem. O foco continua na caixa para as setas e Enter.
        botao.PointerEntered += (_, _) => { apontadoGeral = indice; AtualizarRealceLinhasGeral(); };
        botao.PointerExited += (_, _) => { if (apontadoGeral == indice) { apontadoGeral = -1; AtualizarRealceLinhasGeral(); } };
        botao.Click += async (_, _) =>
        {
            if (!ListaGeralAberta || CaixaPesquisa.Text.Trim() != termoGeralMostrado ||
                indice >= linhasGeral.Count || !ReferenceEquals(linha, linhasGeral[indice].Linha)) return;
            await EscolherResultadoGeralAsync(item);
        };
        return botao;
    }

    // ---------- escolher um resultado ----------

    /// <summary>Fecha a lista, limpa a caixa (o filtro do módulo volta ao normal, como apagar o termo) e vai ao resultado.</summary>
    internal async Task EscolherResultadoGeralAsync(ItemPesquisaGeral item)
    {
        FecharPesquisaGeral();
        if (CaixaPesquisa.Text.Length > 0) CaixaPesquisa.Text = "";
        await TentarAsync(() => IrAoResultadoGeralAsync(item));
    }

    async Task IrAoResultadoGeralAsync(ItemPesquisaGeral item)
    {
        switch (item.Tipo)
        {
            case TipoResultadoGeral.Modulo when item.Modulo is { } m:
                await MudarModuloAsync(m);
                break;
            case TipoResultadoGeral.Funcao when item.Dado is string id:
                if (id == PesquisaGeral.ComandoAparencia)
                {
                    AbrirAparencia(BotaoAparencia, new RoutedEventArgs());
                    break;
                }
                if (id == PesquisaGeral.ComandoAlternarTema)
                {
                    AlternarTemaRapido(BotaoTemaRapido, new RoutedEventArgs());
                    break;
                }
                // Comandos globais (tema, ajuda, atalhos, aparência) atuam no módulo atual sem trocar de tela.
                bool comandoGlobal = ComandosApp.TemaDoComando(id) is not null || id is ComandosApp.AjudaAtalhos or ComandosApp.AjudaSobre;
                // O comando vale no módulo à vista se a faixa dele o tem (Imprimir, Ajuda, Novo despacho…); senão, vai ao módulo dele primeiro.
                var alvo = comandoGlobal || Faixas.Comandos(Faixas.Para(moduloAtual)).Any(c => c.Id == id) ? moduloAtual : item.Modulo ?? moduloAtual;
                if (alvo != moduloAtual)
                {
                    await MudarModuloAsync(alvo);
                    if (moduloAtual != alvo) return;
                }
                if (id.StartsWith("correio.", StringComparison.Ordinal))
                {
                    // A primeira entrada ainda mostra o modelo provisório da faixa.
                    var geracao = geracaoEmail;
                    if (aberturaEmail is { } abertura) await abertura;
                    if (fechada || geracaoEmail != geracao || moduloAtual != Modulo.Correio || paginaEmail is null) return;
                    if (PesquisaGeral.ApenasLocalizarNoCorreio(id))
                    {
                        var aba = Faixa.LocalizarComandoNaAba(id);
                        var mensagem = aba is null
                            ? "Abra a lista de mensagens para acessar este comando."
                            : $"Confira a conta e a seleção antes de usar o comando na aba {aba}.";
                        MostrarMensagem(InfoBarSeverity.Informational, item.Titulo, mensagem);
                        return;
                    }
                }
                await ExecutarComandoAsync(id);
                break;
            case TipoResultadoGeral.Ajuste when item.Dado is OpcaoAjusteTela opcao:
                await MudarModuloAsync(Modulo.Ajustes, () => PaginaDeAjustes.MostrarOpcao(opcao));
                break;
            case TipoResultadoGeral.Processo when item.Dado is Processo p:
                await IrAoProcessoPelaPesquisaAsync(p);
                break;
            case TipoResultadoGeral.Acompanhamento when item.Dado is string chave:
                await IrAoAcompanhamentoPelaPesquisaAsync(chave);
                break;
            case TipoResultadoGeral.Relatorio when item.Dado is string caminho:
                if (!File.Exists(caminho)) { MostrarMensagem(InfoBarSeverity.Warning, "O relatório não foi encontrado", caminho); return; }
                await NaFilaAsync(() => TentarAsync(() => AbrirPacoteAsync(caminho)));
                break;
            case TipoResultadoGeral.Despacho or TipoResultadoGeral.Documento when item.Dado is string caminho:
                if (!File.Exists(caminho)) { MostrarMensagem(InfoBarSeverity.Warning, "O arquivo não foi encontrado", caminho); return; }
                AbrirNoPrograma(caminho);
                break;
            case TipoResultadoGeral.Lei when item.Dado is string idLei:
                await MudarModuloAsync(Modulo.Legislacao);
                if (moduloAtual == Modulo.Legislacao) await AbrirLeiAsync(idLei);
                break;
            case TipoResultadoGeral.TrechoDeLei when item.Dado is TrechoAchado t:
                await MudarModuloAsync(Modulo.Legislacao);
                if (moduloAtual == Modulo.Legislacao) await AbrirResultadoAsync(t.Resultado, t.Termo);
                break;
        }
    }

    /// <summary>Como "Ir ao processo" dos Despachos: o processo à vista na lista (sem filtro de ano nem de termo), escolhido, com o detalhe lido.</summary>
    async Task IrAoProcessoPelaPesquisaAsync(Processo p)
    {
        if (moduloAtual != Modulo.Processos && !await SairDoNovoDespachoAsync()) return;
        if (fechada) return;
        anoProcessos = null;
        termosPesquisa[Modulo.Processos] = "";
        processoEscolhido = p;
        entradaEscolhida = null;
        detalheAtual = null;
        SincronizarPastas();
        if (moduloAtual == Modulo.Processos) MontarModulo(Modulo.Processos); // já à vista: monta de novo com o escolhido
        else await MudarModuloAsync(Modulo.Processos);
    }

    /// <summary>Abre o Acompanhamento com a busca no número do processo e seleciona a linha sem iniciar a edição.</summary>
    async Task IrAoAcompanhamentoPelaPesquisaAsync(string chave)
    {
        await MudarModuloAsync(Modulo.Acompanhamento);
        if (fechada || moduloAtual != Modulo.Acompanhamento) return;
        // A planilha pode estar sendo lida (entrar no módulo relê se mudou): espera um pouco por ela.
        var termoInicial = CaixaPesquisa.Text;
        for (var i = 0; i < 40 && (planilha is null || Ac.Progresso.Visibility == Visibility.Visible); i++)
        {
            await Task.Delay(75);
            if (fechada || moduloAtual != Modulo.Acompanhamento || CaixaPesquisa.Text != termoInicial) return;
        }
        if (planilha is null) return;
        // A pesquisa geral inclui a planilha inteira. Preserve os filtros compatíveis com o destino.
        var destino = planilha.Linhas.FirstOrDefault(l => l.ProcessoNormalizado == chave);
        if (destino is not null && !PassaNoFiltro(destino, "", "")) LimparFiltrosAcompanhamento();
        definindoPesquisa = true;
        try { CaixaPesquisa.Text = chave; }
        finally { definindoPesquisa = false; }
        termosPesquisa[Modulo.Acompanhamento] = chave;
        Ac.CaixaBusca.Text = chave; // filtra a tabela (PreencherLista)
        if (ultimaBuscaAplicada != chave) PreencherLista();
        var item = processosNaTela.FirstOrDefault(l => l.ProcessoNormalizado == chave);
        if (item is not null) RevelarProcesso(item);
    }
}
