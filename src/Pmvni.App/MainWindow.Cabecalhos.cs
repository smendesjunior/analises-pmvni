using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>2026-12-02: medição dos cabeçalhos de módulo (estilo PmvniCabecalhoModulo) para o modo --captura: as bordas do cartão do
/// cabeçalho contra as da barra de botões (faixa de opções), o espaço acima (da barra ao cabeçalho) e abaixo (do cabeçalho ao primeiro
/// elemento visível da página), a altura, o ícone e os textos.</summary>
public sealed partial class MainWindow
{
    void IntegrarCabecalhos()
    {
        Faixa.Integrar(Relatorios.TopoDaFaixa, Modulo.Relatorios);
        Faixa.Integrar(TopoCad, Modulo.Cad);
        Faixa.Integrar(TopoPdf, Modulo.Pdf);
        Faixa.Integrar(TopoCorreio, Modulo.Correio);
        Faixa.SizeChanged += AoRedimensionarCabecalhoCorreio;
    }

    void ObservarCabecalho(FrameworkElement estado) =>
        estado.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => SelecionarCabecalho());

    void SelecionarCabecalho()
    {
        if (moduloAtual == Modulo.Relatorios)
        {
            var faixa = projetosImapAbertos ? Faixas.ProjetosAprovados
                : !novoRelatorioAberto ? Faixas.Para(Modulo.Relatorios)
                : NR.MonitorNativo.Visibility == Visibility.Visible ? Faixas.MonitorAnalise : Faixas.FormularioAnalise;
            if (!ReferenceEquals(Faixa.Definicao, faixa)) Faixa.Montar(faixa, faixa.AbaPadrao);
        }
        Faixa.ApresentarTopo(TopoSelecionado());
    }

    // Os eventos de visibilidade também ocorrem no meio de uma troca de módulo.
    // Só apresentar cabeçalhos já montados, sem criar a página que está saindo.
    Grid? TopoSelecionado() => moduloAtual switch
    {
        Modulo.Relatorios when projetosImapAbertos => projetosImapCriados?.TopoDaFaixa,
        Modulo.Relatorios when novoRelatorioCriado?.Visibility == Visibility.Visible =>
            novoRelatorioCriado.MonitorNativo.Visibility == Visibility.Visible
                ? novoRelatorioCriado.TopoMonitor : novoRelatorioCriado.TopoDaFaixa,
        Modulo.Relatorios => Relatorios.TopoDaFaixa,
        Modulo.Despachos when novoDespachoCriado?.Visibility != Visibility.Visible => despachosCriados?.TopoDaFaixa,
        Modulo.Despachos when novoDespachoCriado?.PainelConferencia.Visibility == Visibility.Visible => novoDespachoCriado.TopoConferencia,
        Modulo.Processos => processosCriados?.TopoDaFaixa,
        Modulo.Legislacao => legislacaoCriada?.TopoDaFaixa,
        Modulo.Acompanhamento => acompanhamentoCriado?.TopoDaFaixa,
        Modulo.Alvaras => alvarasCriados?.TopoDaFaixa,
        Modulo.Imoveis when imoveisCriados?.CabecalhoImoveis.Visibility == Visibility.Visible => imoveisCriados.TopoDaFaixa,
        Modulo.Ajustes when ajustesCriados?.Rolagem.Visibility == Visibility.Visible => ajustesCriados.TopoDaFaixa,
        Modulo.Correio => TopoCorreio,
        Modulo.Pdf => TopoPdf,
        Modulo.Cad => TopoCad,
        _ => null
    };

    // Cenário de desenvolvimento com perfil isolado: a faixa real nas duas larguras.
    async Task ConferirBuscaDoCabecalhoAsync(string pasta, int largura, JsonObject medida)
    {
        // Lista local determinística. Não disparar pesquisa nas pastas ou no índice da estação.
        var termoAnterior = CaixaPesquisa.Text;
        var definindoAntes = definindoPesquisa;
        definindoPesquisa = true;
        try
        {
            CaixaPesquisa.Text = "relatório";
            var exemplos = new ItemPesquisaGeral[]
            {
                new(TipoResultadoGeral.Modulo, "Relatórios", "Análise de projetos", Glifos.DoModulo(Modulo.Relatorios), "relatorios"),
                new(TipoResultadoGeral.Funcao, "Novo relatório", "Relatórios · Página Inicial", Glifos.DoModulo(Modulo.Relatorios), "novo"),
                new(TipoResultadoGeral.Ajuste, "Modelos de relatório", "Ajustes · Modelos", Glifos.DoModulo(Modulo.Ajustes), "modelos")
            };
            MostrarResultadosGerais(CaixaPesquisa.Text, PesquisaGeral.Pesquisar(CaixaPesquisa.Text, exemplos), false, true);
            Raiz.UpdateLayout();
            await Task.Delay(300);
            var menu = molduraGeral.TransformToVisual(Raiz).TransformPoint(default);
            var campo = MolduraPesquisa.TransformToVisual(Raiz).TransformPoint(default);
            medida["largura_busca"] = MolduraPesquisa.ActualWidth;
            medida["largura_resultados"] = molduraGeral.ActualWidth;
            medida["itens_resultados"] = linhasGeral.Count;
            if (AtalhoPesquisa.Visibility == Visibility.Visible)
            {
                var selo = AtalhoPesquisa.TransformToVisual(MolduraPesquisa).TransformPoint(default);
                var direita = MolduraPesquisa.ActualWidth - selo.X - AtalhoPesquisa.ActualWidth;
                var recuo = MolduraPesquisa.CornerRadius.TopRight - AtalhoPesquisa.CornerRadius.TopRight;
                if (Math.Abs(direita - recuo) > 1 || Math.Abs(selo.Y - recuo) > 1 ||
                    FocoPesquisa.CornerRadius.TopRight != MolduraPesquisa.CornerRadius.TopRight)
                    throw new InvalidOperationException("O selo Ctrl + K ou o contorno de foco perdeu o alinhamento com a pesquisa.");
            }
            if (!ListaGeralAberta || linhasGeral.Count != exemplos.Length || selecionadoGeral != 0 ||
                linhasGeral.Any(l => l.Linha.ActualHeight < 1) || MolduraPesquisa.BorderBrush is null ||
                molduraGeral.ActualWidth + 1 < MolduraPesquisa.ActualWidth ||
                Math.Abs(menu.X - Math.Min(campo.X, Raiz.ActualWidth - molduraGeral.ActualWidth)) > 1 ||
                menu.Y < campo.Y + MolduraPesquisa.ActualHeight - 1)
                throw new InvalidOperationException("Resultados ausentes ou desalinhados na busca do cabeçalho.");
            await CapturaXaml.CapturarXamlAsync(molduraGeral, Path.Combine(pasta, $"{largura}-Pesquisa.png"));
            // O menu inicial deve começar sem destaque preso e aceitar as setas e a ação nativa da linha, mesmo sem termo.
            CaixaPesquisa.Text = "";
            Sugerir();
            Raiz.UpdateLayout();
            if (selecionadoGeral != -1)
                throw new InvalidOperationException("O menu inicial da pesquisa não deve iniciar com item preso em destaque.");
            MoverSelecaoGeral(+1);
            var indiceRelatorios = linhasGeral.FindIndex(l => l.Item is { Tipo: TipoResultadoGeral.Modulo, Modulo: Modulo.Relatorios });
            if (selecionadoGeral != 0 || indiceRelatorios < 0 ||
                listaGeral.Children.OfType<Button>().ElementAtOrDefault(indiceRelatorios) is not { } botao || botao.AllowFocusOnInteraction)
                throw new InvalidOperationException("Os atalhos da pesquisa perderam a navegação por teclado ou o botão de abertura.");
            new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(botao).Invoke();
            await Task.Delay(150);
            if (ListaGeralAberta || moduloAtual != Modulo.Relatorios)
                throw new InvalidOperationException("O atalho Relatórios não foi acionado na pesquisa.");
        }
        finally
        {
            FecharPesquisaGeral();
            CaixaPesquisa.Text = termoAnterior;
            definindoPesquisa = definindoAntes;
        }
    }

    // Somente no modo --captura com perfil isolado. Os dados entram pelos métodos
    // normais do monitor, sem iniciar uma análise ou abrir arquivos do usuário.
    async Task CapturarMonitorPausadoAsync(string pasta, int largura)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")))
            throw new InvalidOperationException("A captura do monitor requer um perfil de teste.");
        string[] titulos = ["Área construída", "Identificação do imóvel", "Cotas de implantação", "Afastamento frontal",
            "Taxa de ocupação", "Área permeável", "Quadro de áreas", "Planta de cobertura", "Vagas de garagem",
            "Corte transversal", "Acessibilidade", "Fachada frontal", "Afastamento lateral", "Altura do muro",
            "Cota da soleira", "Alinhamento", "Acesso de veículos", "Registro de responsabilidade técnica"];
        var dados = titulos.Select((titulo, i) => new AchadoExecucao($"Item {i + 1:00}", i + 1, titulo,
            i switch { 0 => "DIVERGENCIA_INTERNA", 2 or 17 => "NAO_COMPROVADO", 3 or 12 => "NAO_ATENDE", _ => "ATENDE" }, true)).ToArray();
        NR.MostrarIdentificacao("3210/2026", "Marina Duarte");
        var agora = DateTimeOffset.Now;
        NR.MostrarEstimativa(new("auditar_relatorio", 75, 88, agora.AddSeconds(150), PeloEditor: true));
        NR.MostrarResumo(false, null, [("Preparo", EstadoEtapa.Feita), ("Análise", EstadoEtapa.Feita),
            ("Conferência", EstadoEtapa.Feita), ("Relatório", EstadoEtapa.Feita),
            (FluxoNovoRelatorio.NomeDaEtapa("auditar_relatorio"), EstadoEtapa.Agora), ("Revisão final", EstadoEtapa.Pendente)],
            "Editor", "Auditoria cruzada", resultado: "pausada");
        NR.MostrarAchados(dados);
        NR.MostrarRelogios(TimeSpan.FromSeconds(1100), agora);
        await Task.Delay(800);
        if (NR.SituacaoExibida != "Análise pausada" || NR.PercentualExibido != "88%")
            throw new InvalidOperationException($"Monitor fora do estado de teste: {NR.SituacaoExibida} {NR.PercentualExibido}");
        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"{largura}-Pausa.png"));
        var cartoes = NosDe(NR.MonitorNativo).OfType<Button>()
            .Where(b => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).StartsWith("Não atende: 2", StringComparison.Ordinal)).ToArray();
        if (cartoes.Length != 1) throw new InvalidOperationException("O indicador não corresponde às duas pendências da amostra.");
        static void Acionar(Button botao)
        {
            var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(botao);
            if (peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke) is not
                Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider comando)
                throw new InvalidOperationException("O botão não expõe o comando de acionamento.");
            comando.Invoke();
        }
        Acionar(cartoes[0]);
        await Task.Delay(420);
        if (!NosDe(NR.MonitorNativo).OfType<TextBlock>().Any(t => t.Text == "2 registros"))
            throw new InvalidOperationException("O filtro de descobertas não atualizou a lista.");
        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"{largura}-Filtrado.png"));
        Acionar(NosDe(NR.MonitorNativo).OfType<Button>().Single(b =>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b).StartsWith("Não atende: 2", StringComparison.Ordinal)));
        await Task.Delay(400);
        if (!NosDe(NR.MonitorNativo).OfType<TextBlock>().Any(t => t.Text == "18 registros"))
            throw new InvalidOperationException("A segunda seleção não removeu o filtro de descobertas.");
        var caixa = PaginaNovoRelatorio.DialogoDoMonitor("Auditoria cruzada",
            "As áreas informadas na planta e no memorial são diferentes. Confira o quadro de áreas e o memorial antes de concluir a revisão.");
        caixa.XamlRoot = Raiz.XamlRoot;
        caixa.RequestedTheme = Raiz.ActualTheme;
        VisualDialogos.Preparar(caixa, Glifos.Grafico);
        var exibicao = caixa.ShowAsync();
        try
        {
            await Task.Delay(550);
            if (Movimento.TransparenciaPermitida &&
                !NosDe(caixa).OfType<Border>().Any(b => b.Name == "BackgroundElement" &&
                    b.Background is AcrylicBrush && b.Child is Grid { Background: DesfoqueDoFundo { AmostraDaJanelaAtiva: true } }))
                throw new InvalidOperationException("O diálogo do Monitor perdeu a placa acrílica ou a amostra do fundo.");
            await CapturaXaml.CapturarXamlAsync(caixa, Path.Combine(pasta, $"{largura}-Dialogo.png"));
            var botao = NosDe(caixa).OfType<FecharDialogo>().Single(b => b.Visibility == Visibility.Visible);
            Acionar(botao);
            for (var tentativa = 0; tentativa < 50 && exibicao.Status == Windows.Foundation.AsyncStatus.Started; tentativa++)
                await Task.Delay(20);
            if (exibicao.Status != Windows.Foundation.AsyncStatus.Completed)
                throw new InvalidOperationException("O botão no título não fechou a janela.");
        }
        finally { if (exibicao.Status == Windows.Foundation.AsyncStatus.Started) caixa.Hide(); }
        await exibicao;
    }

    async Task CapturarFaixasAsync(string pasta)
    {
        if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_TEMA") is "escuro")
            Raiz.RequestedTheme = ElementTheme.Dark;
        else if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_TEMA") is "claro")
            Raiz.RequestedTheme = ElementTheme.Light;
        // Os seletores são montados com os modelos e plugins do laboratório. A
        // captura isolada não depende de conta, CLI nem cache da estação.
        if (Environment.GetEnvironmentVariable("PMVNI_KIT_RAIZ") is { Length: > 0 } kit &&
            Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR") is { Length: > 0 } perfil)
            OpcoesAgentes = () => new Pmvni.Agentes.OpcoesLocalizacao(perfil, Path.Combine(perfil, "codex"), [], kit, null)
                { PastaKitAnalise = kit };
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter janela) janela.Restore();
        await Task.Delay(700);
        var medidas = new JsonArray();
        var escala = Raiz.XamlRoot?.RasterizationScale ?? 1;
        foreach (var largura in new[] { 1600, 980 })
        {
            if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter atual &&
                atual.State != Microsoft.UI.Windowing.OverlappedPresenterState.Restored)
            {
                atual.Restore();
                await Task.Delay(350);
            }
            AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(largura * escala), (int)(850 * escala)));
            await Task.Delay(350);
            foreach (var m in Faixas.Disponiveis)
            {
                var origem = DestinoAtual();
                if (m == Modulo.Ajustes) await IrParaCategoriaAsync(CategoriasAjustes.Modelos);
                else await MudarModuloAsync(m);
                if (m == Modulo.WhatsApp) Faixa.EstadoAtendimento(true, true, "Atendimento · Equipe de teste");
                else Faixa.EstadoAtendimento(false);
                await Task.Delay(350);
                var medida = MedirCabecalhoDoModulo();
                // A mensagem precisa pertencer a uma vista ativa, inclusive quando há um mapa ou um navegador aberto.
                for (DependencyObject? p = VisualTreeHelper.GetParent(AvisoDoModulo); p != null; p = VisualTreeHelper.GetParent(p))
                    if (p is FrameworkElement { Visibility: Visibility.Collapsed } && p is not AreaDeAvisos)
                        throw new InvalidOperationException($"O módulo {m} encaminhou o aviso para uma vista oculta.");
                medida["largura"] = Raiz.ActualWidth;
                medida["altura_faixa"] = Faixa.ActualHeight;
                var posicao = Faixa.CartaoFaixa.TransformToVisual(MolduraBarras).TransformPoint(new Windows.Foundation.Point());
                medida["recuos_faixa"] = new JsonArray(posicao.X, posicao.Y,
                    MolduraBarras.ActualWidth - posicao.X - Faixa.CartaoFaixa.ActualWidth);
                if (MolduraBarras.Opacity > 0 && Faixa.Visibility == Visibility.Visible)
                {
                    var recuo = MolduraBarras.CornerRadius.TopLeft - Faixa.CartaoFaixa.CornerRadius.TopLeft;
                    var direitaFaixa = MolduraBarras.ActualWidth - posicao.X - Faixa.CartaoFaixa.ActualWidth;
                    // TransformToVisual usa float. A 150%, 1 DIP pode voltar como 1,000078.
                    static bool ForaDoRecuo(double valor, double esperado) => Math.Round(Math.Abs(valor - esperado), 3) > 1;
                    if (ForaDoRecuo(posicao.X, recuo) || ForaDoRecuo(posicao.Y, recuo) || ForaDoRecuo(direitaFaixa, recuo))
                        throw new InvalidOperationException($"A faixa do módulo {m} perdeu o alinhamento com a moldura. Esperado {recuo}, recuos {posicao.X}, {posicao.Y}, {direitaFaixa}.");
                }
                if (m == Modulo.Ajustes)
                {
                    var pagina = PaginaDeAjustes;
                    if (origem.Modulo != m && (paginaVisitada < 1 || paginasVisitadas[paginaVisitada - 1] != origem ||
                        pagina.CategoriaAtual != CategoriasAjustes.Modelos))
                        throw new InvalidOperationException("O atalho de Ajustes criou uma página intermediária no histórico.");
                    medida["seletor"] = (pagina.CaixaPreDefinicao.SelectedItem as ComboBoxItem)?.Content?.ToString();
                    medida["salvar"] = pagina.SalvarPreDefinicao.IsEnabled && salvarPreDefinicao is not null;
                    var origemFaixa = Faixa.CartaoFaixa.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point());
                    var origemMenu = pagina.Menu.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point());
                    var conteudo = (FrameworkElement)pagina.Rolagem.Content;
                    var origemConteudo = conteudo.TransformToVisual(pagina.Rolagem).TransformPoint(new Windows.Foundation.Point());
                    var topo = origemMenu.Y - origemFaixa.Y - Faixa.CartaoFaixa.ActualHeight;
                    var direita = pagina.Rolagem.ActualWidth - origemConteudo.X - conteudo.ActualWidth;
                    medida["recuos_ajustes"] = new JsonArray(origemConteudo.X, topo, direita);
                    if (Math.Abs(topo - 8) > 1 || Math.Abs(origemConteudo.X - 12) > 1 || Math.Abs(direita - 12) > 1)
                        throw new InvalidOperationException($"Recuos inesperados em Configurações. Esquerda {origemConteudo.X}, topo {topo}, direita {direita}.");
                }
                medidas.Add(medida);
                await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"{largura}-{m}.png"));
                if (Faixas.Para(m) is { SomenteComandos: true } web) Faixa.ConferirFaixaWeb(web);
                if (m == Modulo.Pdf)
                {
                    var inicial = Faixa.Compacta;
                    foreach (var esperado in new[] { !inicial, inicial })
                    {
                        await ComandoPdfAsync(CatalogoPdf.Acoes[IdRecolherFaixaPdf]);
                        if (Faixa.Compacta != esperado || Faixa.Rotulo(IdRecolherFaixaPdf) != (esperado ? "Expandir faixa" : "Recolher faixa"))
                            throw new InvalidOperationException("O comando de expandir ou recolher a faixa do PDF não alternou o modo.");
                    }
                }
                if (m == Modulo.WhatsApp)
                {
                    if (!Faixa.AtendimentoVisivel) throw new InvalidOperationException("O atendimento não apareceu na faixa do WhatsApp.");
                    var botoesAtendimento = Faixa.ControlesAtendimento.Children.OfType<Button>().ToArray();
                    if (botoesAtendimento.Length != 3 || botoesAtendimento.Take(2).Any(b => b.AllowFocusOnInteraction))
                        throw new InvalidOperationException("Os menus do atendimento devem preservar o foco da conversa.");
                    foreach (var botao in botoesAtendimento)
                    {
                        var x = botao.TransformToVisual(Faixa).TransformPoint(new Windows.Foundation.Point()).X;
                        if (botao.ActualWidth <= 0 || x < -1 || x + botao.ActualWidth > Faixa.ActualWidth + 1)
                            throw new InvalidOperationException("Um botão do atendimento ficou fora da faixa do WhatsApp.");
                    }
                }
                if (m == Modulo.Imoveis)
                {
                    I.Aviso.Content = new Button { Content = "Ação do boletim anterior" };
                    MostrarMensagem(InfoBarSeverity.Warning, "Teste de mensagem", "Outra operação");
                    if (I.Aviso.Content != null || !I.Aviso.IsOpen || I.Aviso.Title != "Teste de mensagem")
                        throw new InvalidOperationException("O aviso conservou uma ação de outro imóvel.");
                    I.Aviso.IsOpen = false;
                }
                if (m == Modulo.Ajustes) await SeletoresPerfilPlugin.CapturarRealcesAsync(PaginaDeAjustes, pasta, largura);
                if (m == Modulo.Relatorios)
                {
                    var resultado = TextoPesquisa.Text;
                    TextoPesquisa.Text = "Este PDF não tem texto pesquisável.";
                    Raiz.UpdateLayout();
                    medida["largura_digitacao"] = CaixaPesquisa.ActualWidth;
                    if (CaixaPesquisa.ActualWidth < 90)
                        throw new InvalidOperationException("O resultado ocupou o espaço de digitação da pesquisa.");
                    TextoPesquisa.Text = resultado;
                    await ConferirBuscaDoCabecalhoAsync(pasta, largura, medida);
                    R.AvisoBloqueio.Message = "Revise o nome e o cargo na assinatura antes de publicar.";
                    R.AvisoMensagem.Title = "Consulta à IA cancelada";
                    R.AvisoMensagem.Message = "Nada mudou no item.";
                    R.AvisoBloqueio.IsOpen = R.AvisoMensagem.IsOpen = true;
                    await Task.Delay(400);
                    await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"{largura}-Avisos.png"));
                    R.AvisoBloqueio.IsOpen = R.AvisoMensagem.IsOpen = false;
                    novoRelatorioAberto = true;
                    AtualizarPaginasDeRelatorios();
                    foreach (var monitor in new[] { false, true })
                    {
                        NR.MostrarExecucao(monitor);
                        if (monitor && Environment.GetEnvironmentVariable("PMVNI_CAPTURA_MONITOR") == "1")
                            await CapturarMonitorPausadoAsync(pasta, largura);
                        await Task.Delay(300);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, $"{largura}-{(monitor ? "Monitor" : "Formulario")}.png"));
                    }
                    NR.MostrarExecucao(false);
                    novoRelatorioAberto = false;
                    AtualizarPaginasDeRelatorios();
                }
            }
        }
        File.WriteAllText(Path.Combine(pasta, "faixas.json"), medidas.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    internal JsonObject MedirCabecalhoDoModulo()
    {
        var r = new JsonObject { ["modulo"] = moduloAtual.ToString() };
        Windows.Foundation.Rect Caixa(FrameworkElement e) => e.TransformToVisual(Raiz).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
        bool Visivel(FrameworkElement e)
        {
            for (DependencyObject? o = e; o is not null; o = VisualTreeHelper.GetParent(o))
                if (o is UIElement { Visibility: Visibility.Collapsed } or UIElement { Opacity: 0 }) return false;
            return e.ActualWidth > 0 && e.ActualHeight > 0;
        }
        IEnumerable<FrameworkElement> Todos(DependencyObject o)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
                if (VisualTreeHelper.GetChild(o, i) is FrameworkElement f) { yield return f; foreach (var x in Todos(f)) yield return x; }
        }
        // BCI, GED e selos inserem navegadores transparentes no início de AreaPaginas.
        var pagina = AreaPaginas.Children.OfType<FrameworkElement>().FirstOrDefault(p => p is not WebView2 && Visivel(p));
        if (pagina is null) { r["sem_cabecalho"] = true; return r; }
        r["integrado"] = Faixa.TemTitulo;
        var cab = Faixa.TemTitulo ? (Grid)Faixa.CartaoFaixa.Child : Todos(pagina).OfType<Grid>().FirstOrDefault(g => g.Tag is "PmvniCabecalhoModulo" && Visivel(g));
        var barra = Visivel(Faixa.CartaoFaixa) ? Faixa.CartaoFaixa : null;
        var area = Caixa(AreaPaginas);
        r["area_x0"] = area.X; r["area_x1"] = area.X + area.Width;
        if (barra is not null) { var b = Caixa(barra); r["barra_x0"] = b.X; r["barra_x1"] = b.X + b.Width; r["barra_base"] = b.Y + b.Height; }
        if (cab is null) { r["sem_cabecalho"] = true; return r; }
        var c = Caixa(cab);
        r["cab_x0"] = c.X; r["cab_x1"] = c.X + c.Width; r["cab_topo"] = c.Y; r["cab_altura"] = c.Height;
        if (barra is not null) r["espaco_acima"] = Faixa.TemTitulo ? 0 : c.Y - (Caixa(barra).Y + Caixa(barra).Height);
        // O primeiro elemento visível abaixo do cabeçalho (fora dele), com largura de conteúdo.
        var dentro = new HashSet<FrameworkElement>(Todos(cab)) { cab };
        var abaixo = Todos(pagina).Where(e => !dentro.Contains(e) && Visivel(e) && e.ActualWidth > 120 && e is Control or Panel or Border)
            .Select(Caixa).Where(b => b.Y >= c.Y + c.Height - 0.5 && b.Height > 8).Select(b => b.Y).DefaultIfEmpty(double.NaN).Min();
        r["espaco_abaixo"] = double.IsNaN(abaixo) ? null : abaixo - (c.Y + c.Height);
        var icone = Todos(cab).OfType<IconeDeModulo>().FirstOrDefault(Visivel);
        if (icone is not null) r["icone"] = $"{icone.ActualWidth}x{icone.ActualHeight}";
        var textos = Todos(cab).OfType<TextBlock>().Where(t => Visivel(t) && t.Text.Length > 0).Take(3)
            .Select(t => $"{t.FontSize}/{t.FontWeight.Weight}:{t.Text[..Math.Min(24, t.Text.Length)]}");
        r["textos"] = string.Join(" | ", textos);
        r["padding"] = cab.Padding.ToString();
        MedirBlocos(pagina, r, barra is null ? null : Caixa(barra));
        return r;
    }

    /// <summary>Os blocos-cartão da página (borda, cantos arredondados e fundo; os de fora, não os de dentro de outro cartão): a borda de
    /// cada um contra a barra de botões e os espaços entre vizinhos (vertical: um abaixo do outro; horizontal: lado a lado).</summary>
    void MedirBlocos(FrameworkElement pagina, JsonObject r, Windows.Foundation.Rect? barra)
    {
        Windows.Foundation.Rect Caixa(FrameworkElement e) => e.TransformToVisual(Raiz).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
        bool Visivel(FrameworkElement e)
        {
            for (DependencyObject? o = e; o is not null; o = VisualTreeHelper.GetParent(o))
                if (o is UIElement { Visibility: Visibility.Collapsed } or UIElement { Opacity: 0 }) return false;
            return e.ActualWidth > 120 && e.ActualHeight > 20;
        }
        static bool Cartao(FrameworkElement e) => e switch
        {
            Grid g => g.BorderThickness.Left > 0 && g.CornerRadius.TopLeft > 0 && g.Background is not null,
            Border b => b.BorderThickness.Left > 0 && b.CornerRadius.TopLeft > 0 && b.Background is not null,
            _ => false,
        };
        var blocos = new List<Windows.Foundation.Rect>();
        void Visitar(DependencyObject o, bool dentroDeCartao)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                if (VisualTreeHelper.GetChild(o, i) is not FrameworkElement f) continue;
                if (f is ListViewItem or ScrollContentPresenter && dentroDeCartao) continue;
                var cartao = !dentroDeCartao && Cartao(f) && Visivel(f);
                if (cartao) blocos.Add(Caixa(f));
                if (f is not ListView and not WebView2) Visitar(f, dentroDeCartao || cartao);
            }
        }
        Visitar(pagina, false);
        var lista = new JsonArray();
        foreach (var b in blocos.OrderBy(b => b.Y).ThenBy(b => b.X))
            lista.Add($"x {b.X - (barra?.X ?? 0):0.#}..{(barra is { } bb ? bb.X + bb.Width - (b.X + b.Width) : 0):0.#} y {b.Y:0.#} h {b.Height:0.#}");
        r["blocos"] = lista;
        var verticais = new SortedSet<double>();
        var horizontais = new SortedSet<double>();
        foreach (var a in blocos)
            foreach (var b in blocos)
            {
                if (a == b) continue;
                var sobrepoeX = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X) > 20;
                var sobrepoeY = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y) > 20;
                var gv = b.Y - (a.Y + a.Height);
                if (sobrepoeX && gv >= -0.5 && !blocos.Any(c => c != a && c != b && c.Y >= a.Y + a.Height - 0.5 && c.Y + c.Height <= b.Y + 0.5
                        && Math.Min(c.X + c.Width, a.X + a.Width) - Math.Max(c.X, a.X) > 20)) verticais.Add(Math.Round(gv, 1));
                var gh = b.X - (a.X + a.Width);
                if (sobrepoeY && gh >= -0.5 && !blocos.Any(c => c != a && c != b && c.X >= a.X + a.Width - 0.5 && c.X + c.Width <= b.X + 0.5
                        && Math.Min(c.Y + c.Height, a.Y + a.Height) - Math.Max(c.Y, a.Y) > 20)) horizontais.Add(Math.Round(gh, 1));
            }
        r["espacos_verticais"] = string.Join(" ", verticais);
        r["espacos_horizontais"] = string.Join(" ", horizontais);
        if (barra is { } br && blocos.Count > 0)
        {
            r["borda_esq_min"] = Math.Round(blocos.Min(b => b.X) - br.X, 1);
            r["borda_dir_min"] = Math.Round(blocos.Min(b => br.X + br.Width - (b.X + b.Width)), 1);
        }
    }
}
