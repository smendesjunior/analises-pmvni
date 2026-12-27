using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Windows.Graphics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;
using VirtualKey = Windows.System.VirtualKey;
using VirtualKeyModifiers = Windows.System.VirtualKeyModifiers;

namespace Pmvni.App;

/// <summary>Shell do app (desenho §5.5, §9, §9.1): barra de título (ícone, "Proc. NNNN/AAAA · Requerente", estado de gravação), faixa de
/// opções do módulo (por dados: <see cref="Faixas"/>), trilho de módulos (<see cref="Faixas.Disponiveis"/>) e as páginas, criadas uma vez
/// e trocadas por Visibility. Módulo Relatórios: o pacote <c>.rpmvni</c> (importar, abrir, salvar, salvar como, exportar, fechar) numa
/// <see cref="SessaoEdicao"/> e as folhas A4 na <see cref="PaginaRelatorios"/>. Nada pesado roda na thread da interface: só os awaits
/// voltam a ela.</summary>
public sealed partial class MainWindow : Window, ITelaEdicao
{
    const string TituloPadrao = "Análise de Projetos – PMVNI";
    /// <summary>O título fixo da barra (a marca é o brasão ao lado); o documento aberto vai no subtítulo.</summary>
    static readonly double[] PassosZoom = [0.5, 0.67, 0.75, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3];
    static readonly TimeSpan LimiteTela = TimeSpan.FromSeconds(15);

    readonly ObservableCollection<ItemNavegacao> itensNavegacao = [];
    readonly DispatcherQueueTimer reajuste;
    readonly Dictionary<string, Func<Task>> manipuladores = new(StringComparer.Ordinal);
    readonly Ajustes ajustes;
    ModeloCarregado? modelo;
    HostOculto? hostComposicao;
    DocumentoWeb? documento;
    bool visualizacaoDisponivel;
    SessaoEdicao? sessao;
    Modulo moduloAtual = Modulo.Relatorios;
    bool ocupado, fechada, fecharDeVez, fechando;
    double zoom = 1;
    bool sincronizandoZoom, enviandoZoom;
    double? zoomSolicitado;
    string modoZoom = "manual"; // manual | largura | pagina
    int folhaAtual, totalFolhas;
    bool mudandoCaixaFolha;
    string textoEstado = "";
    string tituloDaSessao = TituloPadrao;
    bool NaTelaDasFolhas => ComandosApp.NaTelaDasFolhas(moduloAtual, novoRelatorioAberto);

    PaginaRelatorios R => Relatorios;

    // ---------- acessores ----------
    internal SessaoEdicao? Sessao => sessao;
    internal Recomposicao? Aberto => sessao?.Atual;
    internal DocumentoWeb? Documento => documento;
    internal double Zoom => zoom;
    internal bool Ocupado => ocupado;
    internal IndicadorAvisos IndicadorLayout => R.IndicadorLayout;
    internal IReadOnlyList<ItemNavegacao> Itens => itensNavegacao;
    internal bool PainelVisivel => R.PainelNavegacao.Visibility == Visibility.Visible;

    internal static void AplicarIconeDaJanela(Window janela)
    {
        try { janela.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Recursos", "app.ico")); }
        catch (Exception e) { RegistroErros.Gravar("icone", e); }
    }

    // O contraste do Windows pode usar fundo escuro mesmo se o Editor estiver no tema claro.
    // As três apresentações da marca usam os mesmos dois SVGs do dicionário da janela.
    void AcompanharContrasteDaMarca()
    {
        SvgImageSource Arte(string tema) =>
            (SvgImageSource)((ResourceDictionary)Raiz.Resources.ThemeDictionaries[tema])["ImagemCabecalhoPmvni"];
        var clara = Arte("Light");
        var escura = Arte("Default");
        var altoContraste = Arte("HighContrast");
        var paraClaro = clara.UriSource;
        var paraEscuro = escura.UriSource;
        var cores = new Windows.UI.ViewManagement.UISettings();
        static double Linear(double canal)
        {
            canal /= 255;
            return canal <= .04045 ? canal / 12.92 : Math.Pow((canal + .055) / 1.055, 2.4);
        }
        void Atualizar()
        {
            if (fechada) return;
            Uri? contraste = null;
            if (acessibilidadeConsulta.HighContrast)
            {
                var fundo = cores.UIElementColor(Windows.UI.ViewManagement.UIElementType.Window);
                double luminancia = .2126 * Linear(fundo.R) + .7152 * Linear(fundo.G) + .0722 * Linear(fundo.B);
                // Ponto de contraste igual entre os verdes de "Projetos" nos dois arquivos (#185A3D e #89DDB2).
                contraste = luminancia < .23948 ? paraEscuro : paraClaro;
            }
            // Os botões da janela acompanham a página, mesmo quando o tema do Editor difere do Windows.
            // Alto contraste devolve todos os estados (inclusive passar o ponteiro e pressionar) ao sistema.
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                var tema = contraste != null ? TitleBarTheme.Legacy :
                    Raiz.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
                if (AppWindow.TitleBar.PreferredTheme != tema) AppWindow.TitleBar.PreferredTheme = tema;
            }
            if (clara.UriSource != (contraste ?? paraClaro)) clara.UriSource = contraste ?? paraClaro;
            if (escura.UriSource != (contraste ?? paraEscuro)) escura.UriSource = contraste ?? paraEscuro;
            if (contraste != null && altoContraste.UriSource != contraste) altoContraste.UriSource = contraste;
        }
        Atualizar();
        void Mudou(Windows.UI.ViewManagement.UISettings _, object args) => DispatcherQueue.TryEnqueue(Atualizar);
        Raiz.ActualThemeChanged += (_, _) => Atualizar();
        try
        {
            cores.ColorValuesChanged += Mudou;
            Closed += (_, _) =>
            {
                try { cores.ColorValuesChanged -= Mudou; }
                catch (System.Runtime.InteropServices.COMException) { }
            };
        }
        catch (System.Runtime.InteropServices.COMException e) { System.Diagnostics.Debug.WriteLine("[marca] contraste: " + e.Message); }
    }

    public MainWindow()
    {
        InitializeComponent();
        // Nesta Window os x:Bind dos glifos só seriam inicializados na primeira ativação.
        // Também desenhe os comandos se a janela abrir em segundo plano, sem tomar o foco.
        Bindings.Initialize();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(BarraTitulo);
        AcompanharContrasteDaMarca();
        MolduraPesquisa.Tapped += (_, _) => CaixaPesquisa.Focus(FocusState.Pointer);
        // A altura do selo Ctrl + K acompanha a escala de texto do Windows.
        // Deixe à direita a mesma folga que ele já tem acima e abaixo.
        void AlinharAtalhoPesquisa(object sender, SizeChangedEventArgs args)
        {
            if (AtalhoPesquisa.ActualHeight <= 0 || MolduraPesquisa.ActualHeight <= 0) return;
            var recuo = GeometriaDoMotor.Recuo(MolduraPesquisa.ActualHeight / 2,
                AtalhoPesquisa.ActualHeight / 2, MolduraPesquisa.BorderThickness.Right);
            if (AtalhoPesquisa.Margin.Right != recuo) AtalhoPesquisa.Margin = new(0, 0, recuo, 0);
        }
        MolduraPesquisa.SizeChanged += AlinharAtalhoPesquisa;
        AtalhoPesquisa.SizeChanged += AlinharAtalhoPesquisa;
        // O realce é uma camada independente. A borda de repouso acompanha o tema
        // inclusive após a perda de foco, sem medir novamente o texto ou o atalho.
        bool sobrePesquisa = false;
        void AtualizarBordaPesquisa()
        {
            if (!Movimento.Permitido) FocoPesquisa.OpacityTransition = null;
            else FocoPesquisa.OpacityTransition ??= new ScalarTransition { Duration = TimeSpan.FromMilliseconds(Ritmo.Sobre) };
            FocoPesquisa.Opacity = CaixaPesquisa.FocusState != FocusState.Unfocused ? 1 : sobrePesquisa ? .48 : 0;
        }
        MolduraPesquisa.PointerEntered += (_, _) => { sobrePesquisa = true; AtualizarBordaPesquisa(); };
        MolduraPesquisa.PointerExited += (_, _) => { sobrePesquisa = false; AtualizarBordaPesquisa(); };
        CaixaPesquisa.GotFocus += (_, _) => AtualizarBordaPesquisa();
        CaixaPesquisa.LostFocus += (_, _) => AtualizarBordaPesquisa();
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        BarraTitulo.Loaded += (_, _) =>
        {
            BarraTitulo.XamlRoot.Changed += (_, _) => AtualizarMargensDaBarraDeTitulo();
            AtualizarMargensDaBarraDeTitulo();
        };
        BarraTitulo.LayoutUpdated += (_, _) => AtualizarRegioesDaBarraDeTitulo();
        Perguntas.Atual = filaDialogos = new PerguntasDaJanela(this, () => Raiz.XamlRoot);
        ajustes = CarregarAjustes();
        if ((Autoteste.Ativo || Argumentos.Atual.Captura is not null) &&
            !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)))
            ajustes.IsolarFontesDeTeste(PastaDados.Raiz);
        if (ajustes.SomenteLeitura) PaginaDeAjustes.InformarGravacao("Não foi possível carregar os ajustes. Reabra o editor para tentar de novo.");
        else if (PastaDados.AjustesNaOrigem) PaginaDeAjustes.InformarGravacao("O Editor está usando os ajustes locais anteriores. Reabra o Editor para tentar copiá-los novamente.");
        // 2026-12-02: a largura dos painéis laterais ajustada pela alça fica nos Ajustes (NaN = voltou à de fábrica).
        AlcaDeLargura.LarguraGuardada = chave => ajustes.LargurasPaineis.TryGetValue(chave, out var l) ? l : null;
        AlcaDeLargura.LarguraMudou = (chave, largura) =>
        {
            if (double.IsNaN(largura)) ajustes.LargurasPaineis.Remove(chave); else ajustes.LargurasPaineis[chave] = largura;
            SalvarAjustes();
        };
        Pmvni.Composicao.Profissional.Atual = ajustes.Profissional;   // assinatura de despachos e relatórios (Ajustes)
        AplicarTemaDosAjustes();
        Raiz.Loaded += (_, _) => DimensionarJanela();
        // Fora da passada de layout (2026-11-16): mexer em larguras dentro do SizeChanged, com a escala do monitor mudando, entrava em
        // ciclo de layout e o editor fechava ao trocar de monitor.
        Raiz.SizeChanged += (_, e) => { var l = e.NewSize.Width; DispatcherQueue.TryEnqueue(() => { if (!fechada) AplicarLargura(l); }); };
        CabecalhoEsquerdo.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(() => { if (!fechada) AjustarPesquisa(Raiz.ActualWidth); }); // processo aberto/fechado muda o espaço da pesquisa
        // Os grupos aparecem e somem conforme o módulo: o espaço da caixa é refeito (senão "Próxima" ficava cortado na borda).
        GrupoOcorrencias.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(() => { if (!fechada) AjustarPesquisa(Raiz.ActualWidth); });
        GrupoHistorico.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(() => { if (!fechada) AjustarPesquisa(Raiz.ActualWidth); });
        GrupoHistorico.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) =>
            DispatcherQueue.TryEnqueue(() => { if (!fechada) AplicarLargura(Raiz.ActualWidth); }));
        // A pílula da análise em andamento (2026-11-17: pesquisa e Anterior/Próxima cortavam na borda) muda de largura a cada minuto e ao
        // aparecer/sumir: a pesquisa e os rótulos se refazem (AplicarLargura devolve os rótulos quando ela some).
        BotaoAnalise.SizeChanged += (_, _) => DispatcherQueue.TryEnqueue(() => { if (!fechada) AjustarPesquisa(Raiz.ActualWidth); });
        BotaoAnalise.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => DispatcherQueue.TryEnqueue(() =>
        {
            if (fechada) return;
            MolduraAnalise.Visibility = BotaoAnalise.Visibility;
            AplicarLargura(Raiz.ActualWidth);
        }));
        // O resultado da pesquisa só ocupa lugar quando tem texto: vazio, deixava o espaço entre a caixa e Anterior/Próximo maior que o
        // do outro lado (2026-11-16).
        TextoPesquisa.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            TextoPesquisa.Visibility = string.IsNullOrEmpty(TextoPesquisa.Text) ? Visibility.Collapsed : Visibility.Visible;
            DispatcherQueue.TryEnqueue(() => { if (!fechada) AjustarPesquisa(Raiz.ActualWidth); });
        });
        R.ListaNavegacao.ItemsSource = itensNavegacao;
        R.ListaNavegacao.ItemClick += AoClicarItem;
        R.ControleZoom.ValueChanged += (_, e) =>
        {
            if (!sincronizandoZoom && R.ControleZoom.IsEnabled)
            {
                zoomSolicitado = e.NewValue / 100;
                if (!enviandoZoom) Soltar(AplicarZoomDoControleAsync);
            }
        };
        R.BotaoMenos.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.ExibirMenos);
        R.BotaoMais.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.ExibirMais);
        R.BotaoLargura.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.ExibirLargura);
        R.BotaoPagina.Click += async (_, _) => await ExecutarComandoAsync(ComandosApp.ExibirPagina);
        // "Folha n de M" (M4): digitar o número e Enter leva à folha; "Ir à folha N" do indicador de layout (A2) também.
        R.CaixaFolha.ValueChanged += async (_, e) =>
        {
            if (mudandoCaixaFolha || double.IsNaN(e.NewValue) || sessao?.Atual is null) return;
            await TentarAsync(() => IrParaFolhaAsync((int)e.NewValue));
        };
        R.IndicadorLayout.IrParaFolha += async folha => await TentarAsync(() => IrParaFolhaAsync(folha));
        IniciarEstadoVazio();
        R.Navegador.Opacity = 0; // nada aberto: só o texto de "importe ou abra"
        reajuste = DispatcherQueue.GetForCurrentThread().CreateTimer();
        reajuste.Interval = TimeSpan.FromMilliseconds(250);
        reajuste.IsRepeating = false;
        reajuste.Tick += async (_, _) => { if (modoZoom != "manual" && sessao?.Atual is not null) await TentarAsync(() => AjustarAsync(modoZoom)); };
        R.AreaCentral.SizeChanged += (_, _) => { if (modoZoom != "manual") reajuste.Start(); };
        Raiz.ActualThemeChanged += (_, _) => AplicarTemaWeb();
        AplicarIconeDaJanela(this);

        RegistrarManipuladores();
        RegistrarManipuladoresRevisao();
        RegistrarManipuladoresFiguras();
        RegistrarManipuladoresImpressao();
        IniciarRevisao();
        RegistrarAtalhos();
        IniciarGravacao();
        IniciarPesquisa();
        IniciarVoceSabia();
        BotaoDesfazer.IsEnabledChanged += (_, _) => AtualizarDicasEdicao();
        BotaoRefazer.IsEnabledChanged += (_, _) => AtualizarDicasEdicao();
        AtualizarDicasEdicao();
        AjustarIconeDoRodape(R.BotaoMenos, Glifos.Diminuir);
        AjustarIconeDoRodape(R.BotaoMais, Glifos.Aumentar);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(R.BotaoLargura, "Ajustar largura");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(R.BotaoPagina, "Página inteira");
        IniciarAjustes();
        IniciarLegislacaoAjustes();
        IniciarLegislacao();
        IniciarImoveis();
        IniciarAcompanhamento();
        IniciarAlvaras();
        IniciarPastas();
        IniciarNovoDespacho();
        IniciarAssinatura();
        InstalarCertificadosDoKitEmSegundoPlano();
        IniciarAgentes();
        IniciarNovoRelatorio();
        IniciarComparativo();
        IntegrarCabecalhos();
        Faixa.ComandoInvocado += async id => await ExecutarComandoAsync(id);
        TrilhoModulos.Montar(Faixas.Disponiveis);
        TrilhoModulos.ModuloEscolhido += async m => await TentarAsync(() => MudarModuloAsync(m));
        Raiz.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape && TrilhoModulos.FecharPrevia()) e.Handled = true;
        };
        Baloes.Instalar(this);
        // Ajustes › Geral › "Ao abrir o editor": o último módulo usado (padrão) ou o escolhido.
        ObservarMemoriaWeb();
        var inicial = ajustes.ModuloAoAbrir();
        MontarModulo(Faixas.Disponiveis.Contains(inicial) ? inicial : Modulo.Relatorios);
        if (ajustes.IniciarCorreio && TravaDeProgramas.Permitidos is null && !UsandoCorreio && Environment.GetCommandLineArgs().Length == 1)
            _ = IniciarCorreioAsync();
        AplicarPaineisDosAjustes();
        AppWindow.Changed += (_, e) =>
        {
            if (e.DidSizeChange || e.DidPositionChange || e.DidPresenterChange)
            {
                GuardarRetanguloDaJanela();
            }
        };

        Activated += (_, e) =>
        {
            if (fechada) return;
            janelaAtiva = e.WindowActivationState != WindowActivationState.Deactivated;
            if (moduloAtual == Modulo.WhatsApp) ConfigurarAvisosWhatsApp();
            if (!janelaAtiva) TrilhoModulos.FecharPrevia();
            if (!janelaAtiva) PararVigiaPlanilha();
            else if (moduloAtual == Modulo.Acompanhamento && Ac.Progresso.Visibility != Visibility.Visible)
                Soltar(EntrarNoAcompanhamentoAsync);
            SincronizarRelogioRevisao();
            Atualizador.Agendar(janelaAtiva);
            RelogioQuadros.Pausar(!janelaAtiva);
            PaginaDeSites.AtivarPeriodicos(janelaAtiva && Modulos.EhSite(moduloAtual));
            if (janelaAtiva) AtualizarRegioesDaBarraDeTitulo();
            if (janelaAtiva) AtualizarTituloAnalise();
        };
        AppWindow.Closing += AoFecharJanela;
        Closed += (_, _) =>
        {
            GuardarJanelaNosAjustes();
            if (ajustes.NavegacaoPendente) SalvarAjustes();
            fechada = true;
            PararSelos();
            LiberarCorreio();
            fimDaOperacao?.TrySetResult();
            consultaGedAtiva?.Cancel();
            vidaAcompanhamento.Cancel();
            cancelarBase?.Cancel();
            camadasVisor.Invalidar();
            cancelarPesquisa?.Cancel();
            PararVigiaPlanilha();
            ProcessoInterno.EncerrarSessao();
            sessaoNR.Encerrar();      // nenhum Codex fica sem dono (nem um que ainda ia partir)
            EncerrarComparativoAoFechar();
            leituraDaLista?.Cancel(); // a leitura das pastas de processos em segundo plano para junto com a janela
            leituraDoDetalhe?.Cancel();
            // Um preparo em curso para (até ~3 s; senão a árvore do soffice é encerrada já, antes de o processo terminar) e a pasta de
            // trabalho do despacho sai.
            novo?.EncerrarAoFechar(TimeSpan.FromSeconds(3));
            PararTemporizadores();
            relogioAnalise.Stop();
            cancelarAnexo?.Cancel(); // a anexação em andamento para (o arquivo em processamento não entra)
            sessaoCompactadosNR?.Dispose();
            cancelarReindexacao.Cancel();
            // O leitor e o extrator da legislação (controller oculto sobre esta janela) saem antes da janela.
            try { _ = leitorPdf?.DisposeAsync().AsTask(); } catch { }
            try { _ = legislacao.DisposeAsync().AsTask(); } catch { }
            try { documento?.Dispose(); } catch { }
            try { LimparConsultaGpi(); } catch { }
            try { FecharGedOculto(); } catch { }
            try { leitorImoveis?.Close(); } catch { }
            try { I.NavegadorGoogleMaps.Close(); } catch { }
            try { N.DocumentoEditavel.Close(); } catch { }
            FecharPdf();
            vidaCad.Cancel();
            try { webCad?.Close(); } catch { }
            FecharWhatsApp();
            FecharPaginaGemini();
            try { webVisor?.Close(); } catch { }   // 2026-11-28: o Visualizador QGIS e as janelas soltas (boletim, evidência) também
            FecharJanelasSoltas();
            try { R.Navegador.Close(); } catch { }
            try { P.Leitor.Close(); } catch { }
            try { P.FecharPortal(); } catch { }
            PaginaDeSites.FecharNavegadores();
            try { hostComposicao?.Dispose(); } catch { }
        };
        Raiz.Loaded += AoCarregar;
        void AoCarregar(object sender, RoutedEventArgs e)
        {
            Raiz.Loaded -= AoCarregar;
            // Sem antecipação, o módulo inicial e os serviços que precisarem de um site
            // abrem o próprio navegador. O selo do Essencial já usa uma consulta temporária.
            if (ajustes.AnteciparSites && !Autoteste.Ativo && Argumentos.Atual is { Captura: null, AnexarLeis: null })
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => _ = PrepararSitesAoAbrirAsync());
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => _ = IniciarAsync());
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, IniciarSelos);
            // Uma sessão já configurada pode receber mensagens antes da primeira visita ao módulo.
            if (ajustes.IniciarWhatsApp && !Autoteste.Ativo && Argumentos.Atual is { Captura: null, AnexarLeis: null } && Directory.Exists(PastaWhatsApp))
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => Soltar(EntrarNoWhatsAppAsync));
        }
    }

    // ---------- inicialização ----------

    /// <summary>Tamanho inicial em DIPs (1600 x 1000), reduzido para caber na área de trabalho do monitor; com Ajustes › Geral › "Lembrar
    /// tamanho e posição" ligado (fora do roteiro), o retângulo guardado, se ainda cabe num monitor.</summary>
    void DimensionarJanela()
    {
        if (ajustes.LembrarJanela && ajustes.Janela is { Valida: true } g)
        {
            var retangulo = new Windows.Graphics.RectInt32(g.X, g.Y, g.Largura, g.Altura);
            if (DisplayArea.GetFromRect(retangulo, DisplayAreaFallback.None) is { } monitor)
            {
                var util = monitor.WorkArea;
                var ajustada = LayoutDaJanela.Restaurar(g, util.X, util.Y, util.Width, util.Height);
                retangulo = new RectInt32(ajustada.X, ajustada.Y, ajustada.Largura, ajustada.Altura);
                AppWindow.MoveAndResize(retangulo);
                ultimoRetangulo = retangulo;
                if (g.Maximizada && AppWindow.Presenter is OverlappedPresenter p) p.Maximize();
                return;
            }
        }
        var escala = Raiz.XamlRoot?.RasterizationScale ?? 1.0;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)Math.Min(1600 * escala, area.Width * 0.96), (int)Math.Min(1000 * escala, area.Height * 0.96)));
    }

    Windows.Graphics.RectInt32? ultimoRetangulo;

    /// <summary>O último retângulo da janela fora de maximizada (é o que volta ao reabrir, maximizada ou não).</summary>
    void GuardarRetanguloDaJanela()
    {
        try
        {
            if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
                ultimoRetangulo = new Windows.Graphics.RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine("[janela] " + e.Message); }
    }

    void GuardarJanelaNosAjustes()
    {
        if (!ajustes.LembrarJanela) return;
        try
        {
            var maximizada = apresentadorAntesDoPdf != null ? maximizadaAntesDoPdf
                : AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
            var r = ultimoRetangulo ?? new Windows.Graphics.RectInt32(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);
            var g = new JanelaGuardada(r.X, r.Y, r.Width, r.Height, maximizada);
            if (!g.Valida) return;
            ajustes.Janela = g;
            SalvarAjustes();
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine("[janela] " + e.Message); }
    }

    /// <summary>Aplica os rótulos da faixa e reparte a largura entre os controles do cabeçalho.</summary>
    void AplicarLargura(double largura)
    {
        if (double.IsNaN(largura) || largura <= 0) largura = Raiz.ActualWidth;
        Faixa.Compacta = LayoutDaJanela.FaixaCompacta(largura, ajustes.FaixaRotulos, moduloAtual, compactoPdf);
        if (moduloAtual == Modulo.Pdf)
            Faixa.DefinirRotulo(IdRecolherFaixaPdf, Faixa.Compacta ? "Expandir faixa" : "Recolher faixa");
        TextosAnalise.Visibility = Visibility.Visible;
        BlocoProcesso.MaxWidth = BlocoCad.MaxWidth = largura < 1250 ? 180 : 300;
        TextoRequerente.Visibility = largura < 1300 || string.IsNullOrEmpty(TextoRequerente.Text)
            ? Visibility.Collapsed : Visibility.Visible;
        // Auditoria de interface (2026-11-17): em 1366 px a 125% os rótulos cortavam ("Próxim", "Pes"); abaixo de 1300 ficam só os
        // ícones (a dica e o Narrador continuam com o nome).
        RotuloAnterior.Visibility = RotuloProximo.Visibility = largura < 1300 ? Visibility.Collapsed : Visibility.Visible;
        // Ainda mais estreita: o selo fica só com o ícone (o texto vai na dica) e o requerente sai do cabeçalho (fica na dica do processo).
        var seloCompacto = largura < 1300;
        TextoGravacao.Visibility = seloCompacto ? Visibility.Collapsed : Visibility.Visible;
        SeloGravacao.Width = seloCompacto ? 32 : double.NaN;
        SeloGravacao.Padding = seloCompacto ? new Thickness(0) : new Thickness(10, 0, 10, 0);
        AjustarPesquisa(largura);
        if (sessao is not null) AjustarPropriedadesALargura();
    }

    bool margensDoTituloPendentes;

    void AtualizarMargensDaBarraDeTitulo()
    {
        if (fechada || BarraTitulo.XamlRoot is not { } raiz) return;
        var barra = AppWindow.TitleBar;
        var medidas = LayoutDaJanela.MargensDoTitulo(barra.LeftInset, barra.RightInset, raiz.RasterizationScale);
        margensDoTituloPendentes = medidas is null;
        if (medidas is not { } margens) return;
        MargemSistemaEsquerda.Width = new GridLength(margens.Esquerda);
        MargemSistemaDireita.Width = new GridLength(margens.Direita);
        AjustarPesquisa(Raiz.ActualWidth);
    }

    RectInt32[] regioesInterativas = [];
    FrameworkElement[]? controlesDaBarraDeTitulo;

    void AtualizarRegioesDaBarraDeTitulo()
    {
        if (!janelaAtiva || fechada || BarraTitulo.XamlRoot is not { } raiz) return;
        var escala = raiz.RasterizationScale;
        var barra = AppWindow.TitleBar;
        var esquerda = barra.LeftInset;
        var reservaDireita = barra.RightInset;
        if (LayoutDaJanela.MargensDoTitulo(esquerda, reservaDireita, escala) is null) return;
        // XamlRoot.Changed pode ter recebido medidas inválidas. Releia fora da passada de layout.
        if (margensDoTituloPendentes)
            margensDoTituloPendentes = !DispatcherQueue.TryEnqueue(AtualizarMargensDaBarraDeTitulo);
        var direita = (int)Math.Floor(BarraTitulo.ActualWidth * escala) - reservaDireita;
        if (direita <= esquerda) return;

        controlesDaBarraDeTitulo ??= [BlocoProcesso, BlocoCad, SeloGravacao, BotaoAnalise, BotaoDesfazer, BotaoRefazer, MolduraPesquisa,
            BotaoPesquisaAnterior, BotaoPesquisaProxima, FaixaVoceSabia];   // a faixa e os selos recebem o cursor (pausa e dicas)
        var regioes = new List<RectInt32>(controlesDaBarraDeTitulo.Length);
        foreach (var controle in controlesDaBarraDeTitulo)
        {
            if (GrupoHistorico.Visibility != Visibility.Visible && (controle == BotaoDesfazer || controle == BotaoRefazer)) continue;
            if (controle.Visibility != Visibility.Visible || controle.ActualWidth <= 0 || controle.ActualHeight <= 0) continue;
            var origem = controle.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point());
            var x = Math.Max(esquerda, (int)Math.Floor(origem.X * escala));
            var y = (int)Math.Floor(origem.Y * escala);
            var fimX = Math.Min(direita, (int)Math.Ceiling((origem.X + controle.ActualWidth) * escala));
            var fimY = (int)Math.Ceiling((origem.Y + controle.ActualHeight) * escala);
            if (fimX > x && fimY > y) regioes.Add(new RectInt32(x, y, fimX - x, fimY - y));
        }
        if (regioesInterativas.SequenceEqual(regioes)) return;
        regioesInterativas = regioes.ToArray();
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id)
            .SetRegionRects(NonClientRegionKind.Passthrough, regioesInterativas);
        // O cabeçalho também muda ao abrir uma análise ou processo, sem redimensionar a janela.
        if (ListaGeralAberta) PosicionarListaGeral();
    }

    void AjustarPesquisa(double largura)
    {
        if (double.IsNaN(largura) || largura <= 0) largura = Raiz.ActualWidth;
        if (largura <= 0) return;
        RotuloDesfazer.Visibility = RotuloRefazer.Visibility = largura >= 1240 ? Visibility.Visible : Visibility.Collapsed;
        double Largura(FrameworkElement e) => e.Visibility == Visibility.Visible ? e.ActualWidth + e.Margin.Left + e.Margin.Right : 0;
        var ocupado = Largura(CabecalhoEsquerdo) + Largura(MolduraAnalise) + Largura(GrupoHistorico) + Largura(GrupoOcorrencias);
        var botoesDaJanelaEFolgas = MargemSistemaEsquerda.Width.Value + MargemSistemaDireita.Width.Value + 84;
        var sobra = largura - ocupado - botoesDaJanelaEFolgas;
        // Sem espaço para a caixa (2026-11-17: "Próxima" cortado na borda): primeiro os rótulos de Anterior/Próxima saem (ficam os ícones,
        // com a dica e o nome para o Narrador); depois os textos da pílula da análise (fica o anel, com o texto na dica); a caixa de pesquisa usa o espaço liberado.
        if (sobra < 220 && RotuloProximo.Visibility == Visibility.Visible)
        {
            var rotulos = new FrameworkElement[] { RotuloAnterior, RotuloProximo };
            sobra += rotulos.Where(r => r.Visibility == Visibility.Visible).Sum(r => r.ActualWidth + 8);
            foreach (var r in rotulos) r.Visibility = Visibility.Collapsed;
        }
        if (sobra < 180 && MolduraAnalise.Visibility == Visibility.Visible && TextosAnalise.Visibility == Visibility.Visible)
        {
            sobra += TextosAnalise.ActualWidth + 12;
            TextosAnalise.Visibility = Visibility.Collapsed;
        }
        AjustarBotaoDoCabecalho(BotaoPesquisaAnterior, RotuloAnterior);
        AjustarBotaoDoCabecalho(BotaoPesquisaProxima, RotuloProximo);
        AjustarBotaoDoCabecalho(BotaoDesfazer, RotuloDesfazer);
        AjustarBotaoDoCabecalho(BotaoRefazer, RotuloRefazer);
        var analiseCompacta = TextosAnalise.Visibility == Visibility.Collapsed;
        BotaoAnalise.Width = analiseCompacta ? 32 : double.NaN;
        BotaoAnalise.MinWidth = analiseCompacta ? 32 : 0;
        BotaoAnalise.Padding = analiseCompacta ? new Thickness(0) : new Thickness(12, 0, 12, 0);
        // Só muda com diferença visível: larguras que oscilam frações de pixel entre monitores não refazem o layout sem parar.
        // A marca cede espaço ao processo ou desenho aberto antes de cortar os comandos à direita.
        var limiteMarca = largura < 1100 ? 369d : 492d;
        var disponivel = Math.Floor(MarcaPrefeitura.ActualWidth + sobra - 180);
        const double minimoMarca = 300d;
        var compacta = disponivel < minimoMarca;
        MarcaCompacta.Visibility = compacta ? Visibility.Visible : Visibility.Collapsed;
        ArteCabecalho.Visibility = compacta ? Visibility.Collapsed : Visibility.Visible;
        var marca = Math.Clamp(disponivel, minimoMarca, limiteMarca);
        if (!compacta && Math.Abs(ArteCabecalho.Width - marca) >= 1)
        {
            ArteCabecalho.Width = marca;
            ArteCabecalho.Height = marca * 80 / 492;
        }
        var nova = Math.Round(Math.Clamp(sobra, 140, 640));
        TextoPesquisa.MaxWidth = LayoutDaJanela.LimiteResultado(nova);
        CaixaPesquisa.PlaceholderText = nova >= 460 ? PesquisaGeral.Placeholder : "Pesquisar…";
        // 5.5.1: o resultado da pesquisa ocupa o lugar do "Ctrl + K" dentro da caixa.
        ExibirAtalhoPesquisa(moduloAtual, nova);
        if (Math.Abs(MolduraPesquisa.Width - nova) >= 1) MolduraPesquisa.Width = nova;
    }

    static void AjustarBotaoDoCabecalho(Button botao, TextBlock rotulo)
    {
        var compacto = rotulo.Visibility == Visibility.Collapsed;
        botao.Width = compacto ? 32 : double.NaN;
        if (compacto) botao.Padding = MotorInterface.SemRecuo; else botao.ClearValue(Control.PaddingProperty);
    }

    /// <summary>Ajustes › Relatórios e revisão › "Painéis ao abrir": com "Lembrar", o painel lateral como ficou. (O painel Propriedades
    /// deu lugar à janela do grupo em 28/11/2026, que abre ao clicar num grupo; <c>PainelPropriedades</c> fica nos ajustes só por
    /// compatibilidade.)</summary>
    void AplicarPaineisDosAjustes()
    {
        if (!ajustes.LembrarPaineis) return;
        R.PainelNavegacao.Visibility = ajustes.PainelLateral ? Visibility.Visible : Visibility.Collapsed;
        Faixa.Ligar(ComandosApp.ExibirPainel, ajustes.PainelLateral);
    }

    /// <summary>Guarda o estado do painel lateral (só com "Lembrar" ligado).</summary>
    void LembrarPaineis()
    {
        if (!ajustes.LembrarPaineis) return;
        var lateral = R.PainelNavegacao.Visibility == Visibility.Visible;
        if (lateral == ajustes.PainelLateral) return;
        ajustes.PainelLateral = lateral;
        SalvarAjustes();
    }

    void MostrarAbertura(bool mostrar)
    {
        AberturaEditor.Visibility = mostrar ? Visibility.Visible : Visibility.Collapsed;
        BarraAbertura.IsIndeterminate = mostrar;
    }

    // A lista inicial, a importação sem abertura e a sincronização do correio não precisam de um navegador.
    // A abertura é serializada por Ocupar. O autoteste também exercita o controlador real e a primeira navegação.
    async Task PrepararFolhasAsync()
    {
        if (documento is not null) return;
        var relogioAbertura = DispatcherQueue.CreateTimer();
        relogioAbertura.IsRepeating = false;
        relogioAbertura.Interval = TimeSpan.FromMilliseconds(450);
        relogioAbertura.Tick += (_, _) =>
        {
            if (!fechada && NaTelaDasFolhas) MostrarAbertura(true);
        };
        if (!Autoteste.Ativo && Argumentos.Atual is { Captura: null, AnexarLeis: null, CanalEntrega: null }) relogioAbertura.Start();
        try { await CriarFolhasAsync(); }
        finally
        {
            relogioAbertura.Stop();
            if (!fechada) MostrarAbertura(false);
        }
    }

    async Task CriarFolhasAsync()
    {
        var ambiente = await AmbienteDaTelaAsync();
        if (fechada) throw new OperationCanceledException();
        Exception? erroController = null;
        void AoInicializar(WebView2 _, CoreWebView2InitializedEventArgs e) => erroController = e.Exception;
        R.Navegador.CoreWebView2Initialized += AoInicializar;
        try
        {
            await R.Navegador.EnsureCoreWebView2Async(ambiente, FabricaWebView2.OpcoesController(ambiente));
        }
        finally { R.Navegador.CoreWebView2Initialized -= AoInicializar; }
        if (fechada) throw new OperationCanceledException();
        var core = R.Navegador.CoreWebView2 ??
            throw new InvalidOperationException("O WebView2 não abriu o controlador da janela do Editor.", erroController);
        if (Autoteste.Ativo) return;
        await DicasWeb.InstalarAsync(core);
        if (fechada) throw new OperationCanceledException();
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsPinchZoomEnabled = false;
        documento = new DocumentoWeb(core);
        documento.Recebida += AoReceberDaWeb;
        R.Navegador.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) => AgendarCoresDaFolha()), true);
        R.Navegador.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => AgendarCoresDaFolha()), true);
        AtualizarMemoriaWeb();
        AplicarTemaWeb();
    }

    async Task IniciarAsync()
    {
        try
        {
            if (FabricaWebView2.VersaoDisponivel() is null)
            {
                if (Autoteste.Ativo) { Autoteste.GravarErro("WebView2 Runtime ausente."); Application.Current.Exit(); return; }
                MostrarMensagem(InfoBarSeverity.Error, "Falta o WebView2 Runtime", FabricaWebView2.ExplicacaoSemRuntime);
                AtualizarComandos();
                return;
            }
            visualizacaoDisponivel = true;
            if (Autoteste.Ativo)
            {
                await PrepararFolhasAsync();
                var ambiente = R.Navegador.CoreWebView2.Environment;
                R.Navegador.CoreWebView2.NavigationCompleted += async (_, e) =>
                {
                    if (e.IsSuccess)
                    {
                        try { await ExecutarAutotestesAsync(ambiente.BrowserVersionString); }
                        catch (Exception erro) { Autoteste.GravarErro(erro.ToString()); }
                    }
                    else Autoteste.GravarErro("NavigationCompleted: " + e.WebErrorStatus);
                    Application.Current.Exit();
                };
                R.Navegador.NavigateToString("<p>ok</p>");
                return;
            }

            AtualizarComandos();

            var args = Argumentos.Atual;
            if (args is { CanalEntrega: null, Captura: null, AnexarLeis: null })
                _ = TentarAsync(MostrarPendenciasDeAnaliseAsync);
            if (args.Captura is { } pastaCaptura)
            {
                // Desenvolvimento: um PNG da janela em cada módulo, e fecha.
                Directory.CreateDirectory(pastaCaptura);
                var cenarioJanela = Environment.GetEnvironmentVariable("PMVNI_CAPTURA_APENAS");
                if (cenarioJanela == "galeria")
                {
                    try { await CapturarGaleriaAsync(pastaCaptura); }
                    catch (Exception e) { await File.WriteAllTextAsync(Path.Combine(pastaCaptura, "falha.txt"), e.ToString()); }
                    Application.Current.Exit();
                    return;
                }
                if (cenarioJanela == "faixas")
                {
                    try { await CapturarFaixasAsync(pastaCaptura); }
                    catch (Exception e) { await File.WriteAllTextAsync(Path.Combine(pastaCaptura, "falha.txt"), e.ToString()); }
                    Application.Current.Exit();
                    return;
                }
                if (cenarioJanela is "janela-relatorio" or "janela-despacho" or "janela-mapa" or "progresso" or "leis" or "acompanhamento" or "anexos"
                    or "aprendizado" or "cabecalho")
                {
                    try
                    {
                        if (cenarioJanela == "cabecalho") await ConferirCabecalhoAsync(pastaCaptura);
                        else if (cenarioJanela == "janela-relatorio") await ConferirJanelaRelatorioAsync(pastaCaptura);
                        else if (cenarioJanela == "janela-mapa") await ConferirJanelaMapaAsync(pastaCaptura);
                        else if (cenarioJanela == "progresso") await ConferirProgressoAsync(pastaCaptura);
                        else if (cenarioJanela == "anexos") await ConferirAnexosAsync(pastaCaptura);
                        else if (cenarioJanela == "leis") await ConferirNavegacaoLeisAsync(pastaCaptura);
                        else if (cenarioJanela == "acompanhamento") await ConferirListaAcompanhamentoAsync(pastaCaptura);
                        else if (cenarioJanela == "aprendizado") await ConferirAprendizadoAsync(pastaCaptura);
                        else await ConferirGeracaoComJanelaAbertaAsync(pastaCaptura);
                    }
                    catch (Exception e) { await File.WriteAllTextAsync(Path.Combine(pastaCaptura, "falha.txt"), e.ToString()); }
                    Application.Current.Exit();
                    return;
                }
                // PMVNI_CAPTURA_SO_DESPACHO: só os quadros dos despachos (o resto leva vários minutos).
                if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_SO_DESPACHO") is { Length: > 0 }) goto CapturaDosDespachos;
                // PMVNI_CAPTURA_APENAS=editar-processo: só o diálogo "Editar processo" do Acompanhamento (MainWindow.CapturaEditarProcesso.cs).
                if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_APENAS") == "editar-processo")
                {
                    await CapturarEditarProcessoAsync(pastaCaptura);
                    Application.Current.Exit();
                    return;
                }
                // A emissão do projeto aprovado: marcas postas, arrastadas e reescolhidas, e o PDF. PMVNI_CAPTURA_APENAS=aprovacao grava só ela.
                try { await JanelaAprovacao.CapturarAsync(pastaCaptura, TemaAtual); } catch (Exception e) { RegistroErros.Gravar("captura.aprovacao", e); }
                if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_APENAS") == "aprovacao") { Application.Current.Exit(); return; }
                var cabecalhos = new System.Text.Json.Nodes.JsonArray();
                foreach (var m in Faixas.Disponiveis)
                {
                    try
                    {
                        await MudarModuloAsync(m);
                        if (m == Modulo.Imoveis && Environment.GetEnvironmentVariable("PMVNI_CAPTURA_CONSULTA") is { Length: > 0 } consulta)
                        {
                            I.CaixaValor.Text = consulta;
                            await PesquisarImoveisAsync(1);
                        }
                        await Task.Delay(900);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "janela-" + m.ToString().ToLowerInvariant() + ".png"));
                        cabecalhos.Add(MedirCabecalhoDoModulo());   // 2026-12-02: alinhamento e espaços do cabeçalho do módulo
                    }
                    catch (Exception e) { RegistroErros.Gravar("captura", e); }
                }
                File.WriteAllText(Path.Combine(pastaCaptura, "cabecalhos.json"), cabecalhos.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                // 2026-12-02: o trilho cabe sem rolagem em janelas de 700 a 1000 DIP de altura?
                try
                {
                    var tamanhoTrilho = AppWindow.Size;
                    var escalaTrilho = Raiz.XamlRoot?.RasterizationScale ?? 1.0;
                    var trilho = new System.Text.Json.Nodes.JsonArray();
                    foreach (var alturaJanela in new[] { 1000, 900, 800, 750, 700 })
                    {
                        AppWindow.Resize(new Windows.Graphics.SizeInt32(tamanhoTrilho.Width, (int)(alturaJanela * escalaTrilho)));
                        await Task.Delay(500);
                        trilho.Add(new System.Text.Json.Nodes.JsonObject { ["altura_janela"] = Raiz.ActualHeight, ["sobra_rolagem"] = TrilhoModulos.SobraDeRolagem });
                    }
                    AppWindow.Resize(tamanhoTrilho);
                    File.WriteAllText(Path.Combine(pastaCaptura, "trilho.json"), trilho.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                }
                catch (Exception e) { RegistroErros.Gravar("captura", e); }
                try { await CapturarTelasIniciaisAsync(pastaCaptura); } catch (Exception e) { RegistroErros.Gravar("captura", e); }
                // 5.5.0: a faixa "Você sabia?" em três larguras e nos dois temas, com as bordas medidas (faixa x Anterior e Refazer).
                try
                {
                    await MudarModuloAsync(Modulo.Relatorios);
                    var tamanho = AppWindow.Size;
                    var escala = Raiz.XamlRoot?.RasterizationScale ?? 1.0;
                    var medidas = new System.Text.Json.Nodes.JsonArray();
                    foreach (var tema in new[] { ElementTheme.Light, ElementTheme.Dark })
                        foreach (var largura in new[] { 1000, 1280, 1600 })
                        {
                            Raiz.RequestedTheme = tema;
                            AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(largura * escala), tamanho.Height));
                            await Task.Delay(700);
                            var b = BordasDaFaixaVoceSabia;
                            medidas.Add(new System.Text.Json.Nodes.JsonObject { ["tema"] = tema.ToString(), ["largura"] = Raiz.ActualWidth,
                                ["faixa_inicio"] = b.Faixa0, ["faixa_fim"] = b.Faixa1, ["anterior_inicio"] = b.Anterior0, ["refazer_fim"] = b.Refazer1,
                                ["faixa_topo"] = FaixaVoceSabia.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point()).Y, ["faixa_altura"] = FaixaVoceSabia.ActualHeight,
                                ["controles_topo"] = GrupoOcorrencias.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point()).Y,
                                ["barra_altura"] = BarraTitulo.ActualHeight, ["dica"] = TextoDaDicaAtual });
                            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, $"voce-sabia-{tema.ToString().ToLowerInvariant()}-{largura}.png"));
                        }
                    Raiz.RequestedTheme = ElementTheme.Default;
                    TextoPesquisa.Text = "3 de 12";   // 5.5.1: o resultado dentro da caixa, no lugar do "Ctrl + K"
                    await Task.Delay(500);
                    await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "voce-sabia-pesquisa.png"));
                    TextoPesquisa.Text = "";
                    AppWindow.Resize(tamanho);
                    // 5.5.2: a troca continua com a janela minimizada e em segundo plano (relógio acelerado para 2 s só aqui).
                    MudarIntervaloDasDicas(TimeSpan.FromSeconds(2));
                    async Task<int> ContarTrocas(int segundos)
                    {
                        var vistas = new List<string> { TextoDaDicaAtual };
                        for (var i = 0; i < segundos * 2; i++)
                        {
                            await Task.Delay(500);
                            if (TextoDaDicaAtual != vistas[^1]) vistas.Add(TextoDaDicaAtual);
                        }
                        return vistas.Count - 1;
                    }
                    var presenter = AppWindow.Presenter as OverlappedPresenter;
                    var antes = ContadoresDasDicas;
                    presenter?.Minimize();
                    var minimizada = await ContarTrocas(9);
                    var estavaMinimizada = presenter?.State == OverlappedPresenterState.Minimized;
                    var durante = ContadoresDasDicas;
                    medidas.Add(new System.Text.Json.Nodes.JsonObject { ["teste"] = "contadores_minimizada",
                        ["batidas"] = durante.Batidas - antes.Batidas, ["puladas_troca"] = durante.PuladasTroca - antes.PuladasTroca,
                        ["puladas_cursor"] = durante.PuladasCursor - antes.PuladasCursor, ["diretas"] = durante.Diretas - antes.Diretas,
                        ["texto_atual"] = TextoDaDicaAtual });
                    presenter?.Restore();
                    await Task.Delay(800);
                    var restaurada = await ContarTrocas(9);
                    medidas.Add(new System.Text.Json.Nodes.JsonObject { ["teste"] = "troca_continua", ["trocas_minimizada_9s"] = minimizada,
                        ["estava_minimizada"] = estavaMinimizada, ["trocas_restaurada_9s"] = restaurada, ["janela_ativa"] = janelaAtiva,
                        ["opacidade_final"] = TextoVoceSabia.Opacity });
                    MudarIntervaloDasDicas(TimeSpan.FromSeconds(30));
                    File.WriteAllText(Path.Combine(pastaCaptura, "voce-sabia.json"), medidas.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                }
                catch (Exception e) { RegistroErros.Gravar("captura", e); }
                await MudarModuloAsync(Modulo.Ajustes);
                foreach (var categoria in CategoriasAjustes.Menu)
                {
                    PaginaDeAjustes.MostrarCategoria(categoria.Tag);
                    await Task.Delay(250);
                    await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, $"config-{categoria.Tag}.png"));
                }
                try { await CapturarComparativoAsync(pastaCaptura); } catch (Exception e) { RegistroErros.Gravar("captura", e); }
                // A página de um processo, em Lista e em Miniaturas (o processo cujo nome começa por PMVNI_CAPTURA_PROCESSO, ou o primeiro).
                try
                {
                    await MudarModuloAsync(Modulo.Processos);
                    await AguardarLeiturasAsync();
                    var inicio = Environment.GetEnvironmentVariable("PMVNI_CAPTURA_PROCESSO");
                    if (ProcessosMostrados.Count > 0)
                    {
                        if (!string.IsNullOrEmpty(inicio)) await EscolherProcessoNaListaAsync(inicio);
                        else await EscolherProcessoAsync(ProcessosMostrados[0].Processo);
                        await AguardarLeiturasAsync();
                        var exibicao = ExibicaoArquivos.DosAjustes(ajustes.ArquivosAgrupar, ajustes.ArquivosOrdenar, ajustes.ArquivosDecrescente);
                        PaginaDoProcesso.DefinirExibicao(exibicao, false);
                        await Task.Delay(1200);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "processo-lista.png"));
                        PaginaDoProcesso.DefinirExibicao(exibicao, true);
                        await Task.Delay(6000);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "processo-miniaturas.png"));
                    }
                }
                catch (Exception e) { RegistroErros.Gravar("captura", e); }
                // Acompanhamento de processos com uma planilha de teste (PMVNI_CAPTURA_PLANILHA = um .xlsx; uma cópia é usada) e o processo
                // selecionado na tabela; depois Ajustes › Pastas e fontes de dados e Sistema.
                try
                {
                    if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_PLANILHA") is { Length: > 0 } xlsx && File.Exists(xlsx))
                    {
                        var copia = Path.Combine(pastaCaptura, "acompanhamento.xlsx");
                        File.Copy(xlsx, ArquivoGerado.Caminho(copia), true);
                        ajustes.PlanilhaAcompanhamento = copia;
                        ajustes.AcompanhamentoDetectar = false;
                        planilha = null;
                        await MudarModuloAsync(Modulo.Acompanhamento);
                        await EntrarNoAcompanhamentoAsync();
                        await Task.Delay(1500);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "acompanhamento.png"));
                        // Tabela rolada para o lado: as colunas fixas (Nº e Processo) com a mesma cor do resto e o traço de separação.
                        PaginaDeAcompanhamento.RolagemTabela.ChangeView(260, null, null, disableAnimation: true);
                        await Task.Delay(700);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "acompanhamento-rolada.png"));
                        PaginaDeAcompanhamento.RolagemTabela.ChangeView(0, null, null, disableAnimation: true);
                        if (PaginaDeAcompanhamento.Lista.Items.Count > 0) PaginaDeAcompanhamento.Lista.SelectedIndex = 0;
                        await Task.Delay(900);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "acompanhamento-selecao.png"));
                        await MudarModuloAsync(Modulo.Ajustes);
                        PaginaDeAjustes.MostrarCategoria(CategoriasAjustes.Pastas);
                        await Task.Delay(900);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "ajustes-fontes.png"));
                        PaginaDeAjustes.MostrarCategoria(CategoriasAjustes.Sobre);
                        await Task.Delay(900);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "ajustes-sobre.png"));
                        // Ajustes › Kit PMVNI (2026-12-06): o resumo e os cartões dos módulos, depois da verificação.
                        PaginaDeAjustes.MostrarCategoria(CategoriasAjustes.Kit);
                        await Task.Delay(6000);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "ajustes-kit.png"));
                        // Ajustes › Inteligência artificial › Modelos de IA (2026-11-17): espera a leitura das peças e das listas e rola até a seção.
                        PaginaDeAjustes.MostrarCategoria(CategoriasAjustes.Ia);
                        await Task.Delay(1500);
                        try { await tarefaDosAgentes; } catch (Exception e) { System.Diagnostics.Debug.WriteLine("[captura] " + e.Message); }
                        for (var i = 0; i < 60 && CatalogoDeModelos.Atualizando; i++) await Task.Delay(1000);
                        PaginaDeAjustes.CaixaIaFonte.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0.0, AnimationDesired = false });
                        await Task.Delay(900);
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "ajustes-modelos-ia.png"));
                        // Selos circulares de pendentes (um algarismo, dois algarismos e "99+"), nos dois temas.
                        TrilhoModulos.DefinirSelo(Modulo.Correio, 3, SeloDePendentes.NaoLidas(3));
                        TrilhoModulos.DefinirSelo(Modulo.Essencial, 18, SeloDePendentes.Encaminhados(18));
                        TrilhoModulos.DefinirSelo(Modulo.Acompanhamento, 128, SeloDePendentes.SemAtualizacao(128, DiasParaSeloDoAcompanhamento));
                        await Task.Delay(300);
                        await CapturaXaml.CapturarXamlAsync(TrilhoModulos, Path.Combine(pastaCaptura, "trilho.png"));
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "trilho-selos-janela.png"));
                        var temaDosSelos = Raiz.RequestedTheme;
                        foreach (var tema in new[] { ElementTheme.Light, ElementTheme.Dark })
                        {
                            Raiz.RequestedTheme = tema;
                            await Task.Delay(500);
                            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, $"trilho-selos-{tema.ToString().ToLowerInvariant()}.png"));
                        }
                        Raiz.RequestedTheme = temaDosSelos;
                        // Erro de gravação com a planilha presa (como aberta no Excel): o aviso fixo das pendentes.
                        await MudarModuloAsync(Modulo.Acompanhamento);
                        if (planilha?.Linhas.FirstOrDefault() is { } primeira && planilha.Coluna(Pmvni.Acompanhamento.ChaveColuna.Status) is { } colStatus)
                        {
                            using (new FileStream(copia, FileMode.Open, FileAccess.Read, FileShare.Read))
                            {
                                await MudarCampoAsync(primeira, colStatus, colStatus.Opcoes.LastOrDefault() ?? "ARQUIVADO");
                                await Task.Delay(900);
                                await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "acompanhamento-pendentes.png"));
                            }
                            await GravarPendentesAsync(manual: true);
                            await Task.Delay(900);
                            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "acompanhamento-pendentes-gravadas.png"));
                            // Diálogo (fica fora da árvore da janela): marca no disco para quem captura a tela inteira.
                            _ = EditarProcessoAsync(planilha.Linhas.FirstOrDefault());
                            await Task.Delay(1500);
                            File.WriteAllText(ArquivoGerado.Caminho(Path.Combine(pastaCaptura, "dialogo-pronto.txt")), "editar");
                            await Task.Delay(5000);
                        }
                    }
                }
                catch (Exception e) { RegistroErros.Gravar("captura", e); }
                // Um relatório de teste (PMVNI_CAPTURA_DADOS = um dados.json) com o painel de Propriedades de um item e de um ambiente.
                try
                {
                    if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_DADOS") is { Length: > 0 } dadosCaptura && File.Exists(dadosCaptura))
                    {
                        await MudarModuloAsync(Modulo.Relatorios);
                        var pacoteCaptura = Path.Combine(pastaCaptura, "exemplo.rpmvni");
                        if (File.Exists(pacoteCaptura)) File.Delete(pacoteCaptura);
                        if (await ImportarParaAsync(dadosCaptura, pacoteCaptura) && sessao is { } sc)
                        {
                            await Task.Delay(1500);
                            var p = sc.Revisao.Projeto;
                            if (itensNavegacao.FirstOrDefault(i => !i.Secao && i.Ref is not null && p.Item(i.Ref) is not null)?.Ref is { } item)
                            {
                                await SelecionarAsync(item);
                                await Task.Delay(1200);
                                await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "propriedades-item.png"));
                            }
                            if (TabelasRevisao.Ids(p).FirstOrDefault(i => i.Contains("ambiente", StringComparison.OrdinalIgnoreCase)) is { } amb)
                            {
                                await SelecionarAsync(amb);
                                await Task.Delay(1200);
                                await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "propriedades-ambiente.png"));
                            }
                        }
                    }
                }
                catch (Exception e) { RegistroErros.Gravar("captura", e); }
                // Novo relatório com um compactado anexado (PMVNI_CAPTURA_COMPACTADO = um .zip/.rar/.7z).
                try
                {
                    if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_COMPACTADO") is { Length: > 0 } compactado && File.Exists(compactado))
                    {
                        await MudarModuloAsync(Modulo.Relatorios);
                        if (await NovoRelatorioAsync())
                        {
                            await AguardarNovoRelatorioAsync();
                            await SoltarArquivosAsync([compactado]);
                            await Task.Delay(1500);
                            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "novo-relatorio-compactado.png"));
                            NR.AvisoMensagem.IsOpen = false;
                            var tema = NR.RequestedTheme;
                            try
                            {
                                foreach (var variante in new[] { ("claro", ElementTheme.Light, 1440), ("escuro", ElementTheme.Dark, 1440), ("compacto", ElementTheme.Light, 640) })
                                {
                                    NR.Width = variante.Item3;
                                    NR.Height = 860;
                                    NR.RequestedTheme = variante.Item2;
                                    await Task.Delay(450);
                                    await CapturaXaml.CapturarXamlAsync((Grid)NR.Content, Path.Combine(pastaCaptura, $"analise-{variante.Item1}.png"));
                                    if (variante.Item1 == "compacto")
                                    {
                                        NR.PainelFormulario.ChangeView(null, NR.PainelFormulario.ScrollableHeight, null, true);
                                        await Task.Delay(250);
                                        await CapturaXaml.CapturarXamlAsync((Grid)NR.Content, Path.Combine(pastaCaptura, "analise-compacto-provedores.png"));
                                        NR.PainelFormulario.ChangeView(null, 0, null, true);
                                    }
                                }
                            }
                            finally { NR.Width = NR.Height = double.NaN; NR.RequestedTheme = tema; }
                        }
                    }
                }
                catch (Exception e) { RegistroErros.Gravar("captura", e); }
                // Novo despacho de correção (com a pasta de processos do ajuste, se houver).
                CapturaDosDespachos:
                try
                {
                    await MudarModuloAsync(Modulo.Despachos);
                    await AbrirNovoDespachoAsync(TipoDespacho.Correcao);
                    await Task.Delay(2500);
                    await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pastaCaptura, "novo-despacho.png"));
                }
                catch (Exception e) { RegistroErros.Gravar("captura", e); }
                try { await CapturarGruposDoDespachoAsync(pastaCaptura); } catch (Exception e) { RegistroErros.Gravar("captura", e); }
                try { await CapturarEditorDeTextoAsync(pastaCaptura); } catch (Exception e) { RegistroErros.Gravar("captura", e); }
                Application.Current.Exit();
            }
            else if (args.AnexarLeis is { } pastaLeis && Directory.Exists(pastaLeis))
            {
                await MudarModuloAsync(Modulo.Legislacao);
                await AnexarLegislacaoAsync(Directory.GetFiles(pastaLeis, "*.pdf", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase).ToList());
            }
            else if (args.Dados is { } arquivo)
            {
                if (Path.GetExtension(arquivo).ToLowerInvariant() is ".rpmvni" or ".pmvrel")
                {
                    var abriu = await AbrirPacoteAsync(arquivo);
                    if (args.CanalEntrega is { } canal)
                    {
                        var hash = abriu && sessao is not null && MesmoRegistro(sessao.Caminho, arquivo) ? sessao.Disco.Sha256 : "";
                        try { await JanelaEntrega.ConfirmarAsync(canal, hash); }
                        catch (Exception e) when (e is IOException or TimeoutException) { RegistroErros.Gravar("entrega.confirmar", e); Close(); return; }
                        if (!abriu) Close();
                    }
                }
                else if (Path.GetExtension(arquivo).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    await MudarModuloAsync(Modulo.Pdf);
                    await AbrirDocumentoPdfAsync(arquivo);
                }
                else if (Path.GetExtension(arquivo).ToLowerInvariant() is ".dwg" or ".dxf")
                {
                    // A abertura pelo Explorer já é uma operação, inclusive enquanto a página carrega.
                    await operacaoCad.WaitAsync();
                    cadEmOperacao = true;
                    try
                    {
                        await MudarModuloAsync(Modulo.Cad);
                        await EntrarNoCadAsync();
                        await paginaCadPronta.Task.WaitAsync(TimeSpan.FromSeconds(30));
                        await AbrirDocumentoCadAsync(arquivo, false);
                    }
                    finally
                    {
                        cadEmOperacao = false;
                        operacaoCad.Release();
                        LiberarCadVazio();
                        HabilitarFaixaCad();
                    }
                }
                else await ImportarComSeletorAsync(arquivo);
            }
        }
        catch (Exception e)
        {
            if (Autoteste.Ativo) { Autoteste.GravarErro(e.ToString()); Application.Current.Exit(); return; }
            MostrarMensagem(InfoBarSeverity.Error, "Não foi possível iniciar a visualização", Erro(e));
        }
    }

    internal static async Task AplicarTemaWebViewAsync(Microsoft.Web.WebView2.Core.CoreWebView2 web, bool escuro)
    {
        try
        {
            web.Profile.PreferredColorScheme = escuro ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
            await web.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
                "{\"features\":[{\"name\":\"prefers-color-scheme\",\"value\":\"" + (escuro ? "dark" : "light") + "\"}]}");
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine("[tema] " + e.Message); }
    }

    /// <summary>O tema do app vai para a página (prefers-color-scheme): só o fundo fora das folhas muda; as folhas seguem brancas.
    /// O perfil InPrivate não repassa <c>Profile.PreferredColorScheme</c> à página depois de criado: o tema vai também pela
    /// emulação do CDP (só a característica prefers-color-scheme; a mídia continua a de tela).</summary>
    async void AplicarTemaWeb()
    {
        if (R.Navegador.CoreWebView2 is { } web)
            await AplicarTemaWebViewAsync(web, Raiz.ActualTheme == ElementTheme.Dark);
        AplicarTemaLeitor();
        PaginaDeNovoDespacho.AplicarTemaDocumento();
        AplicarTemaVisor();
    }

    // Só na thread da janela. Pedidos simultâneos de módulos diferentes aguardam a mesma criação.
    Task<CoreWebView2Environment>? ambienteDaTela;
    Task<CoreWebView2Environment> AmbienteDaTelaAsync(CancellationToken ct = default, int segundos = 60)
    {
        if (ambienteDaTela is { IsFaulted: true } or { IsCanceled: true }) ambienteDaTela = null;
        return (ambienteDaTela ??= FabricaWebView2.CriarAmbienteAsync()).WaitAsync(TimeSpan.FromSeconds(segundos), ct);
    }

    void AplicarTemaDosAjustes() => Raiz.RequestedTheme = ajustes.Tema switch
    {
        "claro" => ElementTheme.Light,
        "escuro" => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    static Ajustes CarregarAjustes()
    {
        try { return Ajustes.Carregar(PastaDados.Itinerante); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            RegistroErros.Gravar("ajustes.carregar", e);
            return new Ajustes { SomenteLeitura = true };
        }
    }

    async Task GuardarNavegacaoAsync()
    {
        try
        {
            if (await ajustes.SalvarNavegacaoAsync(PastaDados.Itinerante) && !fechada)
                PaginaDeAjustes.InformarGravacao(null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            RegistroErros.Gravar("ajustes.navegacao", e);
            if (!fechada && ajustes.NavegacaoPendente)
                PaginaDeAjustes.InformarGravacao("Ajustes não salvos. Verifique o acesso à pasta de dados e tente de novo.");
        }
    }

    bool SalvarAjustes(bool restaurar = false)
    {
        if (ajustes.SomenteLeitura) return false;
        try
        {
            ajustes.Salvar(PastaDados.Itinerante, restaurar);
            if (!fechada) PaginaDeAjustes.InformarGravacao(null);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            RegistroErros.Gravar("ajustes.salvar", e);
            if (!fechada) PaginaDeAjustes.InformarGravacao("Ajustes não salvos. Verifique o acesso à pasta de dados e tente de novo.");
            return false;
        }
    }

    // ---------- módulos e faixa ----------

    internal Task MudarModuloAsync(Modulo m) => MudarModuloAsync(m, null);

    // O atalho para uma categoria deve registrar somente o destino final, depois de aceitar a saída do módulo.
    async Task MudarModuloAsync(Modulo m, Action? selecionarAjuste)
    {
        if (!Faixas.Disponiveis.Contains(m)) throw new ArgumentOutOfRangeException(nameof(m), m, "Módulo indisponível.");
        // Sair de Despachos com um despacho em edição (passo 2 ou 3) pergunta antes de descartar; "Continuar editando" fica onde está.
        if (m != moduloAtual && !await SairDoNovoDespachoAsync())
        {
            TrilhoModulos.Marcar(moduloAtual);
            return;
        }
        // Trocar de módulo grava o que falta (na fila de comandos, como todo Salvar). Seguro sem await: GravarNaVezAsync trata toda
        // exceção (InfoBar de erro ou de conflito) e devolve false.
        if (m != moduloAtual && sessao is { Estado: EstadoGravacao.NaoSalvo }) _ = GravarAgoraAsync();
        if (m != moduloAtual || Faixa.Definicao?.Modulo != m) MontarModulo(m, selecionarAjuste);
        else if (m == Modulo.Ajustes) selecionarAjuste?.Invoke();
    }

    bool janelaAtiva;

    // No despacho, só o preenchimento sai para mostrar o Mica. Ao sair, o estilo volta a seguir o tema.
    void AtualizarMolduraDasPaginas()
    {
        if (moduloAtual == Modulo.Despachos && PaginaNovoDespachoVisivel)
            MolduraBarras.Background = null;
        else
            MolduraBarras.ClearValue(Border.BackgroundProperty);

        var ocultarMoldura = moduloAtual switch
        {
            Modulo.Relatorios => !novoRelatorioAberto && R.TextoVazio.Visibility == Visibility.Collapsed,
            Modulo.Imoveis => I.VistaRelatorio.Visibility == Visibility.Visible,
            Modulo.Legislacao or Modulo.Pdf => true,
            _ => false,
        };
        MolduraBarras.Opacity = ocultarMoldura ? 0 : 1;

        // Sem a faixa comum, o painel de origem ocupa o canto superior direito.
        // Os 8 DIP entre os dois contornos já incluem a borda da moldura.
        var raio = (CornerRadius)Application.Current.Resources["PmvniRaioExternoJanela"];
        if (moduloAtual == Modulo.Despachos && PaginaNovoDespachoVisivel && Faixa.Visibility == Visibility.Collapsed)
        {
            var recuo = Raiz.ColumnDefinitions[3].Width.Value - MolduraBarras.Margin.Right;
            raio.TopRight = GeometriaDoMotor.RaioExterno(N.PainelOrigem.CornerRadius.TopRight, recuo, 0);
        }
        MolduraBarras.CornerRadius = raio;
    }

    void AtualizarVisibilidadeDaFaixa()
    {
        // 2026-12-11: o CAD usa a faixa do app como os outros módulos (a página dele não tem mais barra própria).
        var faixaPropria = moduloAtual == Modulo.Despachos && novo != null && N.DocumentoEditavel.Visibility == Visibility.Visible;
        var visibilidade = faixaPropria ? Visibility.Collapsed : Visibility.Visible;
        if (Faixa.Visibility == visibilidade) return;
        Faixa.Visibility = visibilidade;
        AtualizarMolduraDasPaginas();
    }

    void MontarModulo(Modulo m, Action? selecionarAjuste = null)
    {
        var anterior = moduloAtual;
        if (anterior == Modulo.Pdf && m != Modulo.Pdf)
        {
            RestaurarJanelaDoPdf();
            compactoPdf = null;
        }
        if (anterior != m && AvisoDaPagina.IsOpen) AvisoDaPagina.IsOpen = false;
        moduloAtual = m;
        if (anterior == Modulo.Cad && m != Modulo.Cad) LiberarCadVazio();
        AtualizarMemoriaWeb();
        if (m == Modulo.Pdf || anterior == Modulo.Pdf) AplicarLargura(Raiz.ActualWidth);
        if (m != Modulo.Acompanhamento) PararVigiaPlanilha();
        PaginaDeSites.AtivarPeriodicos(janelaAtiva && Modulos.EhSite(m));

        AtualizarPaginasDeRelatorios();
        AtualizarPaginasDeDespachos();
        PaginaDeProcessos.Visibility = m == Modulo.Processos ? Visibility.Visible : Visibility.Collapsed;
        PaginaDeLegislacao.Visibility = m == Modulo.Legislacao ? Visibility.Visible : Visibility.Collapsed;
        PaginaDeAjustes.Visibility = m == Modulo.Ajustes ? Visibility.Visible : Visibility.Collapsed;
        PaginaDeSites.Visibility = Modulos.EhSite(m) ? Visibility.Visible : Visibility.Collapsed;
        if (!Modulos.EhSite(m)) PaginaDeSites.Ocultar();
        PainelPdf.Visibility = m == Modulo.Pdf ? Visibility.Visible : Visibility.Collapsed;
        PainelCad.Visibility = m == Modulo.Cad ? Visibility.Visible : Visibility.Collapsed;
        AreaWhatsApp.Visibility = m == Modulo.WhatsApp ? Visibility.Visible : Visibility.Collapsed;
        AreaGemini.Visibility = m == Modulo.Gemini ? Visibility.Visible : Visibility.Collapsed;
        if (m == Modulo.WhatsApp || anterior == Modulo.WhatsApp) ConfigurarAvisosWhatsApp();
        PaginaDeImoveis.Visibility = m == Modulo.Imoveis ? Visibility.Visible : Visibility.Collapsed;
        PaginaDeAcompanhamento.Visibility = m == Modulo.Acompanhamento ? Visibility.Visible : Visibility.Collapsed;
        PaginaDeAlvaras.Visibility = m == Modulo.Alvaras ? Visibility.Visible : Visibility.Collapsed;
        if (Modulos.EhSite(m) && TravaDeProgramas.Permitidos is null) Soltar(() => PaginaDeSites.MostrarAsync(m));
        if (m == Modulo.Ajustes)
        {
            AtualizarPaginaDePastas();
            // A seleção explícita já dispara CategoriaMostrada com as consultas da categoria de destino.
            if (selecionarAjuste != null) selecionarAjuste();
            else
            {
                if (PaginaDeAjustes.CategoriaAtual == CategoriasAjustes.Sobre) PaginaDeAjustes.TextoVersoes.Text = RelatorioDiagnostico();
                if (IaVisivel) AtualizarAgentes();
                if (PaginaDeAjustes.CategoriaAtual == CategoriasAjustes.Legislacao) Soltar(EntrarNaLegislacaoDosAjustesAsync);
            }
        }
        AlternarCorreio(UsandoCorreio);
        SelecionarCabecalho();
        if (Faixa.Definicao?.Modulo != m)
        {
            // Monte a faixa contextual diretamente. O modelo básico do Correio seria
            // descartado na primeira sincronização, antes mesmo de ser exibido.
            var f = m switch
            {
                Modulo.Pdf => FaixaPdfVisivel(),
                Modulo.Correio => PaginaCorreio.FaixaEmail(paginaEmail?.Categoria ?? ""),
                _ => Faixas.Para(m)
            };
            Faixa.Montar(f, f.AbaPadrao);
            if (m == Modulo.Correio) SincronizarFaixaContextual();
        }
        Soltar(() => AtualizarModelosAsync(forcar: false)); // o registro de modelos do kit, lido uma vez por pasta do kit (habilita o Novo despacho)
        if (m == Modulo.Pdf) AtualizarModeloPdf();
        TrilhoModulos.Marcar(m);
        if (anterior != m) Faixa.AnimarTrocaDeModulo();
        TrocarPesquisaDeModulo(anterior, m);
        EntrarNoModuloDePastas(m);
        SincronizarPastas();
        AtualizarComandos();
        // Na fila (logo depois do comando que trocou de módulo, antes dos seguintes): a lista e o leitor ficam prontos na ordem dos comandos.
        if (m == Modulo.Legislacao) Soltar(() => NaFilaAsync(EntrarNaLegislacaoAsync));
        if (m == Modulo.Cad) Soltar(EntrarNoCadAsync);
        if (m == Modulo.WhatsApp) Soltar(EntrarNoWhatsAppAsync);
        if (m == Modulo.Gemini) Soltar(EntrarNoGeminiAsync);
        if (m == Modulo.Imoveis) Soltar(EntrarEmImoveisAsync);
        if (m == Modulo.Acompanhamento) Soltar(EntrarNoAcompanhamentoAsync);
        if (m == Modulo.Alvaras) Soltar(EntrarEmAlvarasAsync);
        RegistrarPaginaVisitada();
        if (ajustes.Modulo != m) { ajustes.Modulo = m; Soltar(GuardarNavegacaoAsync); }
    }

    void RegistrarManipuladores()
    {
        RegistrarComandosCad();
        RegistrarPdf();
        RegistrarComandosWhatsApp();
        PaginaSites.MontarMoldura(AreaGemini);
        // A faixa controla somente o navegador do módulo visível.
        manipuladores[ComandosApp.SiteVoltar] = () => { if (SiteAtual is { CanGoBack: true } c) c.GoBack(); return Task.CompletedTask; };
        manipuladores[ComandosApp.SiteAvancar] = () => { if (SiteAtual is { CanGoForward: true } c) c.GoForward(); return Task.CompletedTask; };
        manipuladores[ComandosApp.SiteAtualizar] = () =>
        {
            if (moduloAtual == Modulo.Gemini && webGemini is null) return EntrarNoGeminiAsync();
            SiteAtual?.Reload();
            return Task.CompletedTask;
        };
        manipuladores[ComandosApp.SiteInicio] = () => { SiteAtual?.Navigate(Modulos.Endereco(moduloAtual)); return Task.CompletedTask; };
        manipuladores[ComandosApp.SiteNavegador] = () => AbrirPaginaNoNavegadorAsync(EnderecoSiteExterno, moduloAtual);
        PaginaDeSites.EstadoMudou += AtualizarComandos;
        manipuladores[ComandosApp.ArquivoImportar] = ImportarPeloSeletorAsync;
        manipuladores[ComandosApp.ArquivoAbrir] = AbrirPeloSeletorAsync;
        manipuladores[ComandosApp.ArquivoSalvar] = SalvarAsync;
        manipuladores[ComandosApp.ArquivoSalvarComo] = SalvarComoAsync;
        manipuladores[ComandosApp.EmitirProcessoAprovado] = EmitirProcessoAprovadoAsync;
        manipuladores[ComandosApp.ArquivoExportarPdf] = ExportarPeloSeletorAsync;
        manipuladores[ComandosApp.ArquivoFechar] = async () => await FecharSessaoAsync();
        manipuladores[ComandosApp.ArquivoDescartar] = DescartarRascunhoDoRelatorioAsync;
        manipuladores[ComandosApp.ExibirMenos] = DiminuirAsync;
        manipuladores[ComandosApp.ExibirMais] = () => ZoomAsync(new { zoom = PassosZoom.FirstOrDefault(p => p > zoom + 0.001, PassosZoom[^1]) }, "manual");
        manipuladores[ComandosApp.ExibirLargura] = () => AjustarAsync("largura");
        manipuladores[ComandosApp.ExibirPagina] = () => AjustarAsync("pagina");
        manipuladores[ComandosApp.ExibirPainel] = () => { AlternarPainel(); return Task.CompletedTask; };
        RegistrarAcoesDoCorreio();
        manipuladores[ComandosApp.AjudaAtalhos] = MostrarAtalhosAsync;
        manipuladores[ComandosApp.AjudaSobre] = MostrarSobreAsync;
        // Ctrl+1 … Ctrl+5: o módulo do trilho (como clicar nele).
        foreach (var m in Faixas.Disponiveis)
        {
            var modulo = m;
            manipuladores[Modulos.Comando(modulo)] = () => MudarModuloAsync(modulo);
        }
    }

    /// <summary>Executa o comando da faixa (ou do atalho) pelo id, se ele existe e está habilitado.</summary>
    /// <summary>Na fila de comandos (<see cref="NaFilaAsync"/>): espera o anterior terminar e, na sua vez, confere se está habilitado (o
    /// motivo aparece se não estiver). Ctrl+F foca a caixa de pesquisa da barra de título.</summary>
    internal Task ExecutarComandoAsync(string id) => ExecutarComandoRegistradoAsync(id, navegacaoLeis.Documento);

    Task ExecutarComandoRegistradoAsync(string id, long? documentoLeiNaOrigem) => NaFilaAsync(async () =>
    {
        if (moduloAtual == Modulo.Correio && id == ComandosApp.PesquisaFocar) id = ComandosApp.CorreioPesquisar;
        if (!manipuladores.TryGetValue(id, out var acao)) return;
        // Delete, Ctrl+Z, zoom e os outros comandos do relatório não valem com a lista de processos à vista: o relatório fica escondido.
        // 2026-11-28 (UI-10): o Exportar PDF (Ctrl+E) também não; em Imóveis a tecla vai ao Salvar PDF… do imóvel (Atalhos.MapaImoveis).
        if (moduloAtual != Modulo.Relatorios && ComandosApp.SoNoModuloRelatorios(id)) return;
        // A pesquisa geral e a fila também podem entregar um comando depois que as folhas saíram da tela.
        if (novoRelatorioAberto && ComandosApp.RequerFolhasVisiveis(id))
        {
            MostrarMensagem(InfoBarSeverity.Informational, "Comando do relatório", "Volte às folhas do relatório para usar este comando.");
            return;
        }
        // O Novo processo é também o primário de Imóveis (2026-11-28, UI-01: antes era descartado aqui).
        if (id.StartsWith("processos.", StringComparison.Ordinal) && moduloAtual != Modulo.Processos && !ComandosApp.ValeForaDeProcessos(id)) return;
        // Os comandos do leitor só valem com a Legislação à vista.
        if (id.StartsWith("legislacao.", StringComparison.Ordinal) && moduloAtual != Modulo.Legislacao) return;
        if (documentoLeiNaOrigem != navegacaoLeis.Documento && id.StartsWith("legislacao.", StringComparison.Ordinal) &&
            id is not (ComandosApp.LegislacaoConsultar or ComandosApp.LegislacaoAnexar or ComandosApp.LegislacaoGerenciar or ComandosApp.LegislacaoLista or ComandosApp.LegislacaoEscopoTodas)) return;
        if (id.StartsWith("despachos.", StringComparison.Ordinal) && moduloAtual != Modulo.Despachos && !ComandosApp.ValeForaDeDespachos(id)) return;
        // Ctrl+K pode iniciar a sessão antes de montar a primeira página de mensagens.
        if (!PodeAbrirPainelDoCorreio(id) && !Faixa.Habilitado(id)) { AvisarIndisponivel(id); return; }
        await TentarAsync(acao);
    });

    /// <summary>Atalhos de teclado (<see cref="Atalhos.Mapa"/>) com o foco fora das folhas; dentro delas a página repassa a tecla na
    /// mensagem <c>atalho</c>, pelo mesmo mapa. Numa caixa de texto, Delete, Ctrl+Z e Ctrl+Y ficam com ela.</summary>
    void RegistrarAtalhos()
    {
        // Correção 2026-11-16: com atalhos na raiz, o WinUI cria sozinho uma dica com o primeiro deles ("Ctrl+O"), que aparecia solta
        // sobre a janela sempre que o ponteiro parava num espaço vazio. As dicas dos botões já mostram cada atalho.
        Raiz.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        Raiz.KeyboardAccelerators.Clear();
        SairTelaCheiaPdf.Click += async (_, _) => await TentarAsync(() =>
        {
            RestaurarJanelaDoPdf();
            return Task.CompletedTask;
        });
        foreach (var atalho in Atalhos.TeclasDaJanela)
        {
            foreach (var (mods, tecla) in Teclas(atalho))
            {
                var k = new KeyboardAccelerator { Modifiers = mods, Key = tecla };
                k.Invoked += async (_, a) =>
                {
                    // A mesma tecla vale o comando do módulo à vista (Ctrl+0: largura das folhas ou da lei; Ctrl+C só no leitor).
                    if (Atalhos.Comando(atalho, moduloAtual, novoRelatorioAberto, entradaEscolhida?.Tipo) is not { } id || TeclaDoControleComFoco(id)) { a.Handled = false; return; }
                    a.Handled = true;
                    await ExecutarComandoAsync(id);
                };
                Raiz.KeyboardAccelerators.Add(k);
            }
        }
    }

    static IEnumerable<(VirtualKeyModifiers, VirtualKey)> Teclas(string atalho)
    {
        var partes = atalho.Split('+');
        var mods = VirtualKeyModifiers.None;
        foreach (var p in partes[..^1])
            mods |= p switch { "Ctrl" => VirtualKeyModifiers.Control, "Shift" => VirtualKeyModifiers.Shift, "Alt" => VirtualKeyModifiers.Menu, _ => VirtualKeyModifiers.None };
        switch (partes[^1])
        {
            // No teclado principal o sinal pode exigir Shift, como nas folhas e no leitor de leis.
            case "Plus":
                yield return (mods, (VirtualKey)187);
                yield return (mods | VirtualKeyModifiers.Shift, (VirtualKey)187);
                yield return (mods, VirtualKey.Add);
                break;
            case "Minus":
                yield return (mods, (VirtualKey)189);
                yield return (mods | VirtualKeyModifiers.Shift, (VirtualKey)189);
                yield return (mods, VirtualKey.Subtract);
                break;
            case "0": yield return (mods, VirtualKey.Number0); yield return (mods, VirtualKey.NumberPad0); break;
            // Ctrl+1 … Ctrl+5 (trilho): "1" não pode ir para Enum.TryParse (viraria o valor numérico 1, o botão esquerdo do mouse).
            case [var d] when d is >= '1' and <= '9':
                yield return (mods, VirtualKey.Number0 + (d - '0'));
                yield return (mods, VirtualKey.NumberPad0 + (d - '0'));
                break;
            case "ArrowUp": yield return (mods, VirtualKey.Up); break;
            case "ArrowDown": yield return (mods, VirtualKey.Down); break;
            case var t when Enum.TryParse<VirtualKey>(t, out var k): yield return (mods, k); break;
        }
    }

    /// <summary>Habilita cada comando pelo contexto (nada aberto, ocupado, somente leitura, exportação bloqueada).</summary>
    void AtualizarComandos()
    {
        if (fechada) return;
        AtualizarComandosDeImoveis();
        AtualizarComandosDoAcompanhamento();
        var pronto = visualizacaoDisponivel && !ocupado;
        var temRelatorio = pronto && sessao?.Atual is not null;
        var folhas = temRelatorio && !novoRelatorioAberto;     // a página Novo relatório esconde as folhas: os comandos delas ficam desabilitados
        // Um verde à vista: com o Novo relatório ou o Novo despacho aberto, o verde é o botão do fluxo (Analisar, Gerar e conferir, Gravar).
        Faixa.DestacarPrimario(!(moduloAtual == Modulo.Relatorios && novoRelatorioAberto) && !(moduloAtual == Modulo.Despachos && PaginaNovoDespachoVisivel));
        Faixa.Habilitar(ComandosApp.ArquivoImportar, pronto);
        var site = SiteAtual;
        Faixa.Habilitar(ComandosApp.SiteVoltar, site?.CanGoBack == true);
        Faixa.Habilitar(ComandosApp.SiteAvancar, site?.CanGoForward == true);
        Faixa.Habilitar(ComandosApp.SiteAtualizar, site is not null || (moduloAtual == Modulo.Gemini && webGemini is null));
        Faixa.Habilitar(ComandosApp.SiteInicio, site is not null);
        Faixa.Habilitar(ComandosApp.SiteNavegador, TravaDeProgramas.Permitidos is null && ConfigSites.DestinoExterno(EnderecoSiteExterno) is not null);
        Faixa.Habilitar(ComandosApp.ArquivoAbrir, pronto);
        Faixa.Habilitar(ComandosApp.ArquivoSalvar, folhas && sessao is { SomenteLeitura: false });
        Faixa.Habilitar(ComandosApp.ArquivoSalvarComo, folhas);
        var desatualizada = sessao is { Desatualizada: true };
        Faixa.Habilitar(ComandosApp.ArquivoExportarPdf, folhas && PodeExportar(sessao?.Atual) && !desatualizada);
        if (desatualizada) Faixa.DefinirDica(ComandosApp.ArquivoExportarPdf, "A exportação está bloqueada: " + SessaoEdicao.TextoDesatualizada);
        // 2026-11-28 (UI-19): sem bloqueio do conteúdo, o motivo do botão desabilitado é a operação em andamento (antes a dica mostrava
        // como motivo a descrição "Exportar o relatório em PDF…"). Os bloqueios de estouro e de rascunho vêm de MostrarRecomposicao.
        else if (sessao?.Atual is { } atual && PodeExportar(atual))
            Faixa.DefinirDica(ComandosApp.ArquivoExportarPdf, ocupado ? "Aguarde a operação em andamento terminar." : "");
        // 2026-11-28 (UI-04): a emissão não depende do relatório, mas espera a operação em andamento (como Abrir e Importar).
        Faixa.Habilitar(ComandosApp.EmitirProcessoAprovado, pronto);
        R.AvisoDesatualizado.IsOpen = desatualizada;
        Faixa.Habilitar(ComandosApp.ArquivoFechar, pronto && !novoRelatorioAberto && sessao is not null);
        Faixa.Habilitar(ComandosApp.ArquivoDescartar, pronto && !novoRelatorioAberto && sessao is { TemAlteracoesNaoGravadas: true });
        Faixa.DefinirDica(ComandosApp.ArquivoDescartar, sessao is { TemAlteracoesNaoGravadas: false } ? "Não há alterações desde a última gravação." : "");
        Faixa.Habilitar(ComandosApp.ArquivoRecentes, pronto && haRecentes);
        AtualizarPesquisaHabilitada(folhas);
        Faixa.Habilitar(ComandosApp.ExibirMenos, folhas && zoom > PassosZoom[0] + 0.001);
        Faixa.Habilitar(ComandosApp.ExibirMais, folhas && zoom < PassosZoom[^1] - 0.001);
        Faixa.Habilitar(ComandosApp.ExibirLargura, folhas);
        Faixa.Habilitar(ComandosApp.ExibirPagina, folhas);
        Faixa.Habilitar(ComandosApp.ExibirPainel, !novoRelatorioAberto);
        Faixa.Ligar(ComandosApp.ExibirPainel, PainelVisivel);
        AtualizarComandosRevisao(folhas);
        AtualizarComandosPastas(pronto);
        AtualizarComandosNovoDespacho();
        AtualizarComandosNovoRelatorio();
        AtualizarComandosLegislacao();
        AtualizarComandosDeImpressao(pronto, temRelatorio, PodeExportar(sessao?.Atual) && !desatualizada, desatualizada ? SessaoEdicao.TextoDesatualizada : null);
        R.ControleZoom.IsEnabled = folhas;
        R.BotaoMenos.IsEnabled = Faixa.Habilitado(ComandosApp.ExibirMenos);
        R.BotaoMais.IsEnabled = Faixa.Habilitado(ComandosApp.ExibirMais);
        R.BotaoLargura.IsEnabled = R.BotaoPagina.IsEnabled = folhas;
        // Desabilitado diz o motivo (M6); habilitado, o atalho.
        const string voltarAsFolhas = "Volte às folhas do relatório para usar este comando.";
        var motivoFolhas = novoRelatorioAberto ? voltarAsFolhas
            : ocupado ? "Aguarde a operação em andamento terminar."
            : !temRelatorio ? "Abra ou importe um relatório para usar este comando." : null;
        var motivoMenos = motivoFolhas ?? (R.BotaoMenos.IsEnabled ? null : "O zoom já está no mínimo.");
        var motivoMais = motivoFolhas ?? (R.BotaoMais.IsEnabled ? null : "O zoom já está no máximo.");
        Faixa.DefinirDica(ComandosApp.ExibirMenos, motivoMenos ?? "");
        Faixa.DefinirDica(ComandosApp.ExibirMais, motivoMais ?? "");
        foreach (var id in new[] { ComandosApp.ExibirLargura, ComandosApp.ExibirPagina,
            ComandosApp.RevisaoMarcas, ComandosApp.RevisaoSomenteAlterados })
            Faixa.DefinirDica(id, motivoFolhas ?? "");
        Faixa.DefinirDica(ComandosApp.ExibirPainel, voltarAsFolhas);
        // 2026-11-29: Janela do grupo só com um grupo selecionado (ou aberta); habilitado e dica em MainWindow.JanelaGrupo.cs.
        AtualizarComandoJanelaGrupo();
        AtualizarDicaDeComando(R.BotaoMenos, ComandosApp.ExibirMenos, "Diminuir o zoom", motivoMenos);
        AtualizarDicaDeComando(R.BotaoMais, ComandosApp.ExibirMais, "Aumentar o zoom", motivoMais);
        AtualizarDicaDeComando(R.BotaoLargura, ComandosApp.ExibirLargura, "Ajustar largura", motivoFolhas);
        AtualizarDicaDeComando(R.BotaoPagina, ComandosApp.ExibirPagina, "Página inteira", motivoFolhas);
    }

    void AtualizarDicasEdicao()
    {
        AtualizarDicaDeComando(BotaoDesfazer, ComandosApp.EditarDesfazer, "Desfazer",
            BotaoDesfazer.IsEnabled ? null : "Nenhuma alteração pode ser desfeita.");
        AtualizarDicaDeComando(BotaoRefazer, ComandosApp.EditarRefazer, "Refazer",
            BotaoRefazer.IsEnabled ? null : "Nenhuma alteração pode ser refeita.");
    }

    static void AjustarIconeDoRodape(Button botao, string glifo)
    {
        if (botao.Content is not FontIcon icone) return;
        icone.Glyph = glifo;
        icone.ClearValue(FontIcon.FontSizeProperty);
        icone.Style = (Style)Application.Current.Resources["PmvniIconeAcao"];
    }

    /// <summary>Atualiza a dica de um comando da moldura quando seu contexto muda.</summary>
    static void AtualizarDicaDeComando(DependencyObject botao, string id, string nome, string? motivo)
    {
        var d = DicasComandos.DoComando(id, nome, Modulo.Relatorios, motivo);
        if (Dicas.De(botao) != d) Dicas.Aplicar(botao, d);
    }

    /// <summary>Leva as folhas à folha <paramref name="folha"/> (1 = primeira), da caixa "Folha n de M" ou de "Ir à folha N" do indicador.</summary>
    internal async Task IrParaFolhaAsync(int folha)
    {
        if (documento is null || sessao?.Atual is null) return;
        var d = await documento.ChamarAsync("rolarPara", new { folha = Math.Clamp(folha, 1, Math.Max(1, totalFolhas)) }, LimiteTela);
        AplicarEstadoDaWeb(d);
    }

    /// <summary>As telas iniciais: Relatórios (Novo relatório, Abrir relatório, Importar análise da IA e os recentes que ainda existem),
    /// Processos (tela vazia M5) e Despachos (os tipos do menu Novo despacho da faixa, em cartões).</summary>
    void IniciarEstadoVazio()
    {
        R.TextoVazio.Definir(Modulo.Relatorios, "Nenhum relatório aberto", "Comece um novo relatório ou continue um trabalho existente.");
        R.TextoVazio.AdicionarSecao("Começar",
        [
            new(ComandosApp.RelatoriosNovo, "Novo relatório", "Solicitar um novo relatório à IA.", "relatorio-novo"),
            new(ComandosApp.ArquivoAbrir, "Abrir relatório", "Selecionar um arquivo .rpmvni.", "relatorio-abrir"),
            new(ComandosApp.ArquivoImportar, "Importar análise da IA", "Importar o dados.json do kit de análise.", "relatorio-importar-ia"),
            new(ComandosApp.RelatoriosComparar, "Comparar projetos", "Comparar dois projetos e dizer se estão iguais.", "relatorio-comparar"),
            // 2026-12-06: saiu da aba Arquivo da faixa; o comando é o mesmo (Faixas.CartoesDaTelaInicial o mantém na busca).
            new(ComandosApp.EmitirProcessoAprovado, "Emitir projeto aprovado", "Carimbar e assinar cópias das pranchas aprovadas.", "relatorio-emitir-aprovado"),
        ], maxColunas: 3, larguraMinima: 200, vertical: true);
        R.TextoVazio.MostrarRecentes();
        R.TextoVazio.DefinirRecentes([]);
        R.TextoVazio.DefinirRodape("Os relatórios são abertos no editor para consulta e edição.");
        R.TextoVazio.ComandoEscolhido += async id => await ExecutarComandoAsync(id);
        R.TextoVazio.RecenteEscolhido += async caminho => await AbrirRecenteAsync(caminho);
        // Processos (M5 completo): título, frase (o texto da lista vazia) e os botões de atualizar e de onde vêm os itens.
        PaginaDeProcessos.Vazio.Definir(Modulo.Processos, "Nenhum processo", "",
            ("Atualizar lista", Glifos.Atualizar, ComandosApp.ProcessosAtualizar), ("Abrir Ajustes", ComandosApp.ModuloAjustes));
        // Despachos: os tipos do menu Novo despacho da faixa (os mesmos ids e rótulos), agrupados como no protótipo; a correção automática
        // continua só no menu. Correção e Aprovação mantêm a escolha do relatório anexado no fluxo do Novo despacho.
        var d = PaginaDeDespachos.Vazio;
        d.Definir(Modulo.Despachos, "Criar despacho", "Selecione o tipo de despacho. Em Correção e Aprovação, é possível anexar um relatório.");
        var menuDespachos = Faixas.Comandos(Faixas.Para(Modulo.Despachos)).Single(c => c.Id == ComandosApp.DespachosNovo);
        string Rotulo(string id) => menuDespachos.Itens!.Single(c => c.Id == id).Rotulo;
        CartaoAcao Cartao(string id, string descricao, string glifo) => new(id, Rotulo(id), descricao, glifo);
        d.AdicionarSecao("Análise de projetos",
        [
            Cartao(ComandosApp.DespachosNovoCorrecao, "Solicitar ajustes e complementações ao projeto.", "despacho-correcao"),
            Cartao(ComandosApp.DespachosNovoAprovacao, "Formalizar a aprovação do projeto analisado.", "despacho-aprovacao"),
        ], maxColunas: 2, larguraMinima: 300);
        d.AdicionarSecao("Movimentação de processos",
        [
            Cartao(ComandosApp.DespachosNovoEntrega, "Registrar a retirada de documentos do setor.", "despacho-retirada"),
            Cartao(ComandosApp.DespachosNovoDevolucao, "Registrar o retorno de documentos ao setor.", "despacho-devolucao"),
        ], maxColunas: 2, larguraMinima: 300);
        d.AdicionarSecao("Outros despachos",
        [
            Cartao(ComandosApp.DespachosNovoGenerico, "Elaborar um despacho personalizado para outras finalidades.", "despacho-uso-geral"),
        ], maxColunas: 1, larguraMinima: 300);
        d.DefinirRodape("Os despachos emitidos ficam disponíveis nas respectivas pastas dos processos.",
            ("Consultar em Processos", Glifos.Avancar, ComandosApp.ModuloProcessos));
        PaginaDeProcessos.Vazio.ComandoEscolhido += async id => await ExecutarComandoAsync(id);
        d.ComandoEscolhido += async id => await ExecutarComandoAsync(id);
    }

    // ---------- importar e abrir ----------

    async Task ImportarPeloSeletorAsync()
    {
        var json = await Perguntas.Atual.AbrirArquivoAsync(".json");
        if (json is not null) await ImportarComSeletorAsync(json);
    }

    /// <summary>Importar um dados.json escolhido (pelo seletor ou na linha de comando): pergunta onde gravar o <c>.rpmvni</c> novo, com
    /// o nome <c>Relatorio_NNNN_AAAA.rpmvni</c> do processo da capa.</summary>
    async Task ImportarComSeletorAsync(string json)
    {
        string? processo = null;
        try { processo = DadosRelatorio.DeBytes(await File.ReadAllBytesAsync(json), "").Processo; }
        catch (JsonException) { /* a importação diz o que há de errado */ }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MostrarMensagem(InfoBarSeverity.Error, "Não foi possível ler o dados.json", Erro(e));
            return;
        }
        var (n, a) = NomesArquivo.DoProcessoDaCapa(processo);
        var pmvrel = await Perguntas.Atual.SalvarArquivoAsync(NomesArquivo.Importacao(n, a), ".rpmvni");
        if (pmvrel is null || !DestinoNovo(pmvrel)) return;
        await ImportarParaAsync(json, pmvrel);
    }

    /// <summary>O seletor de salvar pode criar o arquivo vazio: esse pode sair. Um arquivo com conteúdo nunca é sobrescrito.</summary>
    bool DestinoNovo(string caminho)
    {
        try
        {
            var info = new FileInfo(caminho);
            if (!info.Exists) return true;
            if (info.Length == 0) { info.Delete(); return true; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        MostrarMensagem(InfoBarSeverity.Warning, "O arquivo já existe", $"{Path.GetFileName(caminho)} já existe e não será sobrescrito. Escolha outro nome.");
        return false;
    }

    /// <summary>Importa o dados.json do kit para o <c>.rpmvni</c> novo <paramref name="pmvrel"/> (recusa se ele existe) e o abre.
    /// <paramref name="abrir"/> = false: só cria o <c>.rpmvni</c> (vai para os Recentes; o que está aberto não muda).</summary>
    internal async Task<bool> ImportarParaAsync(string json, string pmvrel, bool abrir = true, bool entrega = false,
        Action<ImportacaoRecusadaException>? aoRecusar = null)
    {
        if (ocupado || aplicando || !visualizacaoDisponivel) { AvisarOcupado(); return false; }
        Ocupar(OperacaoEditor.Importar);
        try
        {
            modelo ??= await Task.Run(ModeloOficial.Carregar);
            await SessaoEdicao.ImportarAsync(json, pmvrel, modelo, entrega);
        }
        catch (ImportacaoRecusadaException e)
        {
            aoRecusar?.Invoke(e);
            MostrarMensagem(InfoBarSeverity.Error, "O dados.json foi recusado", string.Join(Environment.NewLine, e.Erros.Take(8)));
            return false;
        }
        catch (Exception e)
        {
            MostrarMensagem(InfoBarSeverity.Error, "Não foi possível importar o dados.json", Erro(e));
            return false;
        }
        finally { Liberar(); }
        if (!abrir)
        {
            RegistrarRecente(pmvrel);
            return true;
        }
        return await AbrirPacoteAsync(pmvrel);
    }

    async Task AbrirPeloSeletorAsync()
    {
        var arquivo = await Perguntas.Atual.AbrirArquivoAsync(".rpmvni;.pmvrel");
        if (arquivo is not null) await AbrirPacoteAsync(arquivo);
    }

    /// <summary>Abre o pacote: fecha o atual (gravando o que faltar), lê e trava, oferece a recuperação do diário, recompõe e aplica na
    /// tela, e começa o diário. Devolve false se falhar (o motivo aparece num InfoBar).</summary>
    internal async Task<bool> AbrirPacoteAsync(string pmvrel, PacoteAberto? recarga = null)
    {
        if (ocupado || aplicando || !visualizacaoDisponivel) { AvisarOcupado(); return false; }
        // Abrir um relatório leva a Relatórios: um despacho em edição pergunta antes de ser descartado.
        if (!await SairDoNovoDespachoAsync()) return false;
        if (sessao is not null && !await FecharSessaoAsync()) return false;
        FecharPaginaNovoRelatorio();   // o relatório aberto aparece nas folhas (a página Novo relatório fica como estava, por trás)
        // Abrir (ou importar, ou escolher um recente) com os Ajustes à vista: o relatório aparece no módulo Relatórios.
        if (moduloAtual != Modulo.Relatorios) MontarModulo(Modulo.Relatorios);
        Ocupar(OperacaoEditor.Abrir);
        SessaoEdicao? nova = null;
        try
        {
            modelo ??= await Task.Run(ModeloOficial.Carregar);
            // Localização sem mapa (gerador novo dos plugins, 29/11/2026): o mapa nativo pela base QGIS dos Ajustes, senão o aviso embutido.
            var mapa = recarga is null ? Pmvni.Agentes.OrquestradorAnalise.MapaNativoAoAbrir(await ajustes.ResolverPastaQgisAsync()) : null;
            nova = await SessaoEdicao.AbrirAsync(pmvrel, modelo, this, PastaDados.Raiz, mapa, recarga);
            // Diário deixado por uma queda: antes de compor (a recuperação muda o projeto) e antes de começar o diário novo.
            var avisoRecuperacao = await RecuperarSeHouverAsync(nova);
            Ocupar(OperacaoEditor.Compor);
            await PrepararFolhasAsync();
            zoom = 1;
            modoZoom = "manual";
            var r = await nova.RecomporAsync();
            if (fechada) return false;
            sessao = nova;
            nova = null;
            selecionado = ultimoCampo = itemNasPropriedades = null;
            mostrarOriginal = false;
            LimparAvisos();
            LigarSessao(sessao);
            MostrarRecomposicao(r);
            sessao.IniciarDiario();
            if (sessao.SomenteLeitura) MostrarSomenteLeitura(sessao);
            if (AvisoDaEntrega.Abertura(sessao.Conteudo.Manifesto.Avisos, avisoRecuperacao) is { } avisoEntrega)
                MostrarAvisoDaEntrega(avisoEntrega);
            if (sessao.Estado == EstadoGravacao.NaoSalvo) ReiniciarAutosave(); // o que foi recuperado também é gravado sozinho
            R.Navegador.Opacity = 1;
            R.TextoVazio.Visibility = Visibility.Collapsed;
            AtualizarMolduraDasPaginas();
            if (!novoRelatorioAberto) SelecionarAbaInicialDe(Modulo.Relatorios);
            RegistrarRecente(sessao.Caminho);
            // 2026-11-30: relatório gravado antes da limpeza automática do campo Referência: tira as citações mortas depois de liberar a janela.
            if (!sessao.SomenteLeitura && ReferenciasCruzadas.LimparReferencias(sessao.Revisao.Projeto).Count > 0)
            {
                var origem = sessao;
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, async () =>
                {
                    if (ReferenceEquals(sessao, origem)) await LimparReferenciasMortasAsync();
                });
            }
            return true;
        }
        catch (Exception e)
        {
            // A montagem dos painéis também pode falhar depois de a janela assumir a sessão.
            if (sessao is { } incompleta) await DescartarSessaoAsync(incompleta);
            else await ReiniciarRelatorioAsync();
            if (e is PacoteInvalidoException)
                MostrarMensagem(InfoBarSeverity.Error, "O arquivo não é um relatório válido", e.Message);
            else
                MostrarMensagem(InfoBarSeverity.Error, "Não foi possível abrir o relatório", e is RecomposicaoRecusadaException rr ? string.Join(Environment.NewLine, rr.Erros.Take(8)) : Erro(e));
            return false;
        }
        finally
        {
            if (nova is not null) await nova.DisposeAsync();
            Liberar();
        }
    }

    /// <summary>Fechar a janela (desenho §5.1): cancela o fechamento e, na fila de comandos (depois do que já está nela e de uma operação
    /// em andamento), grava e fecha; só pergunta se a gravação falhar (<see cref="FecharSessaoAsync"/>).</summary>
    async void AoFecharJanela(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (fechando && !fecharDeVez) { args.Cancel = true; return; }
        if (fecharDeVez || (!ConferirPlanilhaAoFechar && !cadModificado && !cadEmOperacao && sessao is null && novo is null && !ocupado && naFila == 0 && !sessaoNR.Execucoes.Any(e => !e.Abandonada)))
        {
            // 2026-11-28 (OBS-31): o fechamento é certo; antes de a janela sair, os cookies dos sites são guardados uma última vez (o
            // PaginaSites.GuardarTudoAsync existia para isso e nunca era chamado: perdia-se até um minuto de sessão dos sites).
            if (sitesGuardados || !PaginaDeSites.TemNavegadores)
            {
                if (correioEncerrado || inicioCorreio == null) return;
                args.Cancel = true;
                await EncerrarCorreioEFecharAsync();
                // Se a saída foi cancelada no rascunho, o próximo pedido deve conferir as edições de novo.
                if (!correioEncerrado && !encerrandoCorreio) fecharDeVez = sitesGuardados = false;
                return;
            }
            args.Cancel = true;
            if (fechando) return;
            fechando = true;
            try
            {
                await GuardarSitesAoFecharAsync();
                if (ConferirPlanilhaAoFechar && !await PodeFecharComPlanilhaAsync()) return;
            }
            catch (Exception e) { MostrarMensagem(InfoBarSeverity.Error, "Não foi possível fechar", Erro(e)); return; }
            finally { fechando = false; }
            fecharDeVez = true;
            if (!fechada) Close();
            return;
        }
        args.Cancel = true;
        if (fechando) return;
        fechando = true;
        try
        {
            if (!await PodeFecharCadAsync()) return;
            // Análises em andamento (desenho §12.7): o ChatGPT pergunta (Continuar ⇒ não fecha); o Claude só informa e segue sozinho.
            var tratadas = new HashSet<ExecucaoEmCurso>();
            if (!await PodeFecharComAnalisesAsync(tratadas)) return;
            if (ocupado || naFila > 0)
                MostrarMensagem(InfoBarSeverity.Informational, "Aguarde", "A janela fecha assim que a operação em andamento terminar.");
            var fechar = await NaFilaAsync(async () =>
            {
                // Abrir, importar ou exportar chamados fora da fila (linha de comando, roteiro): termina antes.
                while (ocupado && !fechada) await (fimDaOperacao ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
                // Um despacho em edição (passo 2 ou 3) pergunta antes de ser descartado; nada dele foi gravado na pasta do processo.
                if (!await SairDoNovoDespachoAsync()) return false;
                // Uma análise que partiu enquanto a janela esperava a vez (o Analisar copiava os anexos) pergunta agora, como as outras.
                if (!await PodeFecharComAnalisesAsync(tratadas)) return false;
                return await FecharSessaoAsync();
            });
            if (fechar && !fechada)
            {
                await GuardarSitesAoFecharAsync();
                if (!await PodeFecharComPlanilhaAsync() || fechada) return;
                fecharDeVez = true;
                Close();
            }
        }
        catch (Exception e) { MostrarMensagem(InfoBarSeverity.Error, "Não foi possível fechar", Erro(e)); }
        finally { fechando = false; }
    }

    bool sitesGuardados;

    /// <summary>Guarda os cookies dos sites abertos uma única vez ao fechar (até 3 s: a janela não fica presa a um site que não responde).</summary>
    async Task GuardarSitesAoFecharAsync()
    {
        if (sitesGuardados) return;
        sitesGuardados = true;
        try { await PaginaDeSites.GuardarTudoAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (Exception e) { RegistroErros.Gravar("sites.guardar.fechar", e); }
    }

    // ---------- gravar ----------

    Task SalvarAsync() => GravarNaVezAsync();

    async Task SalvarComoAsync()
    {
        if (sessao is not { } s || !await ConcluirParaGravarAsync(s, salvarComo: true)) return;
        var destino = await Perguntas.Atual.SalvarArquivoAsync(Path.GetFileName(s.Caminho), ".rpmvni");
        if (destino is null || !ReferenceEquals(sessao, s)) return;
        if (s.RecusaSalvarComo(destino) is { } recusa)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Não foi possível salvar", recusa);
            return;
        }
        if (!string.Equals(Path.GetFullPath(destino), s.Caminho, StringComparison.OrdinalIgnoreCase) && !DestinoNovo(destino)) return;
        try
        {
            await s.GravarComoAsync(destino);
            if (!ReferenceEquals(sessao, s)) return;
            R.AvisoConflito.IsOpen = false;
            falhaSalvamentoNotificada = null;
            RegistrarRecente(s.Caminho);
            AtualizarBarra();
            MostrarMensagem(InfoBarSeverity.Success, "Relatório salvo", s.Caminho);
        }
        catch (ConflitoNoDiscoException) { MostrarConflito(); }
        catch (Exception e) { MostrarMensagem(InfoBarSeverity.Error, "Não foi possível salvar", Erro(e)); }
    }

    // ---------- estado na tela ----------

    void AtualizarBarra()
    {
        if (fechada) return;
        var r = sessao?.Atual;
        // O nome do arquivo entra no título quando a capa não tem processo nem requerente: segue o arquivo atual (Salvar como).
        var titulo = r is null || sessao is null ? null : TituloJanela.De(r.Dados.Processo, r.Dados.Requerente, Path.GetFileNameWithoutExtension(sessao.Caminho));
        textoEstado = sessao is null ? "" : EstadoGravacaoTexto.Texto(sessao.Estado, sessao.SalvoEmLocal);
        // Cabeçalho (correções 2026-11-15): a marca fica sempre "Análise de Projetos"; o processo aberto vai em duas linhas (o número em
        // cima, maior e em negrito; o requerente embaixo) e o estado de gravação num selo com ícone. O Subtitle da TitleBar não é mais usado.
        var (principal, secundaria) = r is null || sessao is null ? ("", "")
            : TituloJanela.Linhas(r.Dados.Processo, r.Dados.Requerente, Path.GetFileNameWithoutExtension(sessao.Caminho));
        TextoProcesso.Text = principal;
        TextoRequerente.Text = secundaria;
        TextoRequerente.Visibility = secundaria.Length == 0 || Raiz.ActualWidth is > 0 and < 1300 ? Visibility.Collapsed : Visibility.Visible;
        if (titulo is null) ToolTipService.SetToolTip(BlocoProcesso, null);
        else Dicas.Aplicar(BlocoProcesso, titulo, "O processo e o requerente do relatório aberto.");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(TextoProcesso, principal.Length == 0 ? "" : "Processo aberto: " + principal);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(TextoRequerente, secundaria.Length == 0 ? "" : "Requerente: " + secundaria);
        AtualizarSeloGravacao();
        tituloDaSessao = titulo is null ? TituloPadrao : titulo + " — " + TituloPadrao;
        AtualizarComandos();
    }

    /// <summary>O selo do estado de gravação no cabeçalho: texto ("Salvo 14:32"), ícone e tom (verde, amarelo, vermelho ou neutro).</summary>
    void AtualizarSeloGravacao()
    {
        if (sessao is not { } s || textoEstado.Length == 0) { SeloGravacao.Visibility = Visibility.Collapsed; return; }
        var tom = EstadoGravacaoTexto.Tom(s.Estado);
        var nome = tom switch { TomSelo.Sucesso => "Sucesso", TomSelo.Atencao => "Atencao", TomSelo.Erro => "Erro", _ => "Neutro" };
        SeloGravacao.Style = (Style)Application.Current.Resources["PmvniSelo" + nome];
        IconeGravacao.Style = (Style)Application.Current.Resources["PmvniIconeSelo" + nome];
        IconeGravacao.Glyph = EstadoGravacaoTexto.Glifo(s.Estado);
        TextoGravacao.Text = textoEstado;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SeloGravacao, "Estado de gravação: " + textoEstado);
        Dicas.Aplicar(SeloGravacao, textoEstado, "Mostra se as alterações do relatório já estão gravadas no arquivo; Ctrl+S salva.");
    }

    /// <summary>Auditoria de interface (2026-11-17): o processo aberto e o selo "Salvo" são do relatório: só aparecem no módulo Relatórios (no
    /// Novo despacho de outro processo, o "Proc. 9001/2026 · Salvo" no topo confundia).</summary>
    void AtualizarCabecalhoDoModulo()
    {
        var titulo = NaTelaDasFolhas ? tituloDaSessao : TituloPadrao;
        if (Title != titulo) Title = titulo;
        var noRelatorio = NaTelaDasFolhas && TextoProcesso.Text.Length > 0;
        BlocoProcesso.Visibility = noRelatorio ? Visibility.Visible : Visibility.Collapsed;
        // CAD: o desenho aberto fica no mesmo lugar do cabeçalho (MainWindow.Cad.cs).
        DivisoriaProcesso.Visibility = noRelatorio | AtualizarCabecalhoCad() ? Visibility.Visible : Visibility.Collapsed;
        SeloGravacao.Visibility = sessao is not null && textoEstado.Length > 0 && NaTelaDasFolhas ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Exportar só com o relatório composto sem estouro. 2026-11-29: os erros finais (itens incompletos, campos [ ] em aberto,
    /// conferência da revisão) só avisam; o PDF sai assim mesmo.</summary>
    static bool PodeExportar(Recomposicao? r) => r is not null && r.Composicao.Plano.Estouros.Count == 0;

    void MostrarRecomposicao(Recomposicao r)
    {
        if (fechada) return;
        navegacaoCompleta = r.Navegacao;
        AtualizarPaineis();
        var plano = r.Composicao.Plano;
        var estouros = plano.Estouros.Count;
        R.TextoComposicao.Text = estouros == 0
            ? $"{r.Composicao.Folhas} folhas"
            : estouros == 1 ? "1 bloco excede a página" : $"{estouros} blocos excedem a página";
        if (r.Preparado.ErrosFinais.Count > 0) R.TextoComposicao.Text += " · " + DescreverRascunho(r.Preparado.ErrosFinais);

        // Avisos de layout (auditoria A2): no indicador do rodapé (padrão) ou, com Ajustes › Geral › Aparência › "Faixas no topo", nas InfoBars
        // de antes. A lista é a mesma nos dois modos: nenhum aviso some.
        var foraDaArea = r.Aplicacao.FolhasQueTransbordamNaLargura;
        var avisosLayout = AvisosLayout.Montar(plano.Escala, plano.AvisosLargura.Count, foraDaArea,
            plano.Estouros.Select(e => (e.Folha, DescreverEstouro(e))).ToList());
        var emFaixas = ajustes.AvisosLayout == "faixas";
        R.IndicadorLayout.Mostrar(emFaixas ? Array.Empty<AvisoLayout>() : avisosLayout);

        R.AvisoLargura.IsOpen = false;
        if (emFaixas && plano.AvisosLargura.Count > 0)
        {
            R.AvisoLargura.Title = "";
            R.AvisoLargura.Message = AvisosLayout.TextoReducao(plano.Escala);
            R.AvisoLargura.IsOpen = true;
        }

        R.AvisoForaDaArea.IsOpen = false;
        if (emFaixas && foraDaArea.Count > 0)
        {
            R.AvisoForaDaArea.Title = "";
            R.AvisoForaDaArea.Message = DescreverForaDaArea(foraDaArea);
            R.AvisoForaDaArea.IsOpen = true;
        }

        R.AvisoEstouro.IsOpen = false;
        if (estouros > 0)
        {
            R.AvisoEstouro.Title = estouros == 1 ? "Há um bloco maior que a página" : $"Há {estouros} blocos maiores que a página";
            R.AvisoEstouro.Message = string.Join(Environment.NewLine, plano.Estouros.Select(DescreverEstouro));
            R.AvisoEstouro.IsOpen = emFaixas;
            Faixa.DefinirDica(ComandosApp.ArquivoExportarPdf, "A exportação está bloqueada: " + string.Join(" ", plano.Estouros.Select(DescreverEstouro))
                + " Corrija o conteúdo para exportar o PDF.");
        }
        else if (r.Preparado.ErrosFinais.Count > 0)
        {
            Faixa.DefinirDica(ComandosApp.ArquivoExportarPdf, "Relatório incompleto: " + DescreverRascunho(r.Preparado.ErrosFinais)
                + ". O PDF sai assim mesmo, com os campos em aberto.");
        }
        else
        {
            Faixa.DefinirDica(ComandosApp.ArquivoExportarPdf, "");
        }

        // O que falta também à vista (só aviso: a exportação não é bloqueada): o estouro já tem o seu aviso.
        R.AvisoBloqueio.IsOpen = estouros == 0 && r.Preparado.ErrosFinais.Count > 0;
        if (R.AvisoBloqueio.IsOpen)
        {
            R.AvisoBloqueio.Message = DescreverRascunho(r.Preparado.ErrosFinais) + ". O PDF pode ser exportado assim mesmo: "
                + string.Join(" ", r.Preparado.ErrosFinais.Distinct().Take(3)) + (r.Preparado.ErrosFinais.Distinct().Count() > 3 ? " …" : "");
        }
        AtualizarBarra();
        ReaplicarPesquisa();
    }

    /// <summary>"Folha 14: há conteúdo além da borda lateral da área útil …" (informativo: nada é cortado no editor).</summary>
    internal static string DescreverForaDaArea(IReadOnlyList<int> folhas) =>
        (folhas.Count == 1 ? $"Folha {folhas[0]}: há conteúdo" : $"Folhas {string.Join(", ", folhas)}: há conteúdo")
        + " além da borda lateral da área útil (marcado com a faixa vermelha). Nada é cortado no PDF do editor; o gerador do kit cortaria esse trecho.";

    /// <summary>"Rascunho: há campos [ ] não preenchidos (N)" quando a conferência sem rascunho recusa colchetes.</summary>
    internal static string DescreverRascunho(IReadOnlyList<string> erros)
    {
        var colchetes = erros.FirstOrDefault(e => e.StartsWith("Campos ainda não preenchidos", StringComparison.Ordinal));
        if (colchetes is null) return $"Rascunho: a conferência tem {erros.Distinct().Count()} erro(s)";
        var n = colchetes[(colchetes.IndexOf(':') + 1)..].Split("; ").Length;
        return $"Rascunho: há campos [ ] não preenchidos ({n}{(colchetes.EndsWith('…') ? "+" : "")})";
    }

    void Reiniciar()
    {
        if (fechada) return;
        LimparPaineis();
        LimparAvisos();
        LimparPesquisa();
        R.TextoComposicao.Text = "";
        R.TextoFolha.Text = "";
        totalFolhas = 0;
        R.PainelFolha.Visibility = Visibility.Collapsed;
        R.Navegador.Opacity = 0;
        R.TextoVazio.Visibility = Visibility.Visible;
        AtualizarMolduraDasPaginas();
        Faixa.DefinirDica(ComandosApp.ArquivoExportarPdf, "Abra um relatório para exportar o PDF.");
        AtualizarBarra();
    }

    static string DescreverEstouro(Estouro e)
    {
        var bloco = e.Ref is null ? "bloco sem identificação" : $"bloco '{e.Ref}'";
        var ci = CultureInfo.GetCultureInfo("pt-BR");
        return e.LarguraMm is { } l
            ? string.Format(ci, "Folha {0}: {1} mais largo que a página ({2:0.#} mm).", e.Folha, bloco, l)
            : string.Format(ci, "Folha {0}: {1} não cabe na página (altura do conteúdo: {2:0.#} mm).", e.Folha, bloco, e.AlturaMm);
    }

    // ---------- exportar ----------

    async Task ExportarPeloSeletorAsync()
    {
        if (sessao?.Atual is not { } r) return;
        // Regra do kit (2026-11-17): o PDF fica na pasta do relatório (a DESPACHO NN do processo, onde está o .rpmvni), com o mesmo nome;
        // no fim o Explorador abre a pasta com o PDF selecionado. Relatório fora de uma pasta conhecida: pergunta onde salvar, como antes.
        var pastaRelatorio = Path.GetDirectoryName(sessao.Caminho);
        if (pastaRelatorio is { Length: > 0 } && Directory.Exists(pastaRelatorio))
        {
            var destino = Path.Combine(pastaRelatorio, Path.GetFileNameWithoutExtension(sessao.Caminho) + ".pdf");
            if (File.Exists(destino) && !await Perguntas.Atual.ConfirmarAsync("Substituir o PDF?",
                    $"Já existe {Path.GetFileName(destino)} na pasta do relatório. Gerar de novo substitui esse arquivo.", "Substituir", "Cancelar", destrutiva: true))
                return;
            if ((await ExportarParaAsync(destino)).Ok) AberturaExterna.MostrarNoExplorador(destino);
            return;
        }
        var nome = r.Dados.Processo is { } p ? "Relatório " + string.Concat(p.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c)) : "Relatório";
        var arquivo = await Perguntas.Atual.SalvarArquivoAsync(nome, ".pdf");
        if (arquivo is null) return;
        var ok = (await ExportarParaAsync(arquivo)).Ok;
        // O seletor cria o arquivo vazio; se a exportação não gravou nada, não deixa o zero byte para trás.
        if (!ok) try { if (new FileInfo(arquivo).Length == 0) File.Delete(arquivo); } catch { }
        else AberturaExterna.MostrarNoExplorador(arquivo);
    }

    /// <summary>Exporta o relatório aberto para <paramref name="caminhoPdf"/>. Avisos pedem confirmação inclusive no rascunho.
    /// Recusa se o pacote mudou no disco. Devolve o resultado ou o motivo da recusa (também num InfoBar).
    /// <paramref name="paraImprimir"/> (Imprimir, 2026-11-17): o mesmo PDF, num arquivo temporário; os textos falam de impressão e não há
    /// aviso de "PDF exportado" (a janela de impressão abre em seguida).</summary>
    internal Task<(bool Ok, ResultadoExportacao? Resultado, string? Erro, Exception? Excecao)> ExportarParaAsync(string caminhoPdf, bool paraImprimir = false) =>
        PrepararPdfDoRelatorioAsync(caminhoPdf, paraImprimir ? DestinoPdfRelatorio.Impressao : DestinoPdfRelatorio.Arquivo);

    async Task<(bool Ok, ResultadoExportacao? Resultado, string? Erro, Exception? Excecao)> PrepararPdfDoRelatorioAsync(string caminhoPdf, DestinoPdfRelatorio destino)
    {
        var recusada = destino.Recusa;
        void AvisarFalhaNaExportacao(string motivo) => NotificacoesWindows.Mostrar(AssuntoAviso.Exportacao,
            destino.Notificacao,
            motivo, sessao?.Atual?.Dados.Processo);

        if (sessao?.Atual is null) return (false, null, "Nenhum relatório aberto.", null);
        if (ocupado || aplicando) { AvisarOcupado(); return (false, null, "A janela está ocupada.", null); }
        if (!await ConcluirParaGravarAsync(sessao))
            return (false, null, "Há edições pendentes no relatório.", null);
        if (sessao?.Atual is not { } r) return (false, null, "Nenhum relatório aberto.", null);
        if (sessao.Desatualizada)
        {
            var desatualizada = new ExportacaoDivergenteException(SessaoEdicao.TextoDesatualizada);
            MostrarMensagem(InfoBarSeverity.Error, recusada, desatualizada.Message);
            AvisarFalhaNaExportacao("O relatório está desatualizado. Confira a versão no disco.");
            return (false, null, desatualizada.Message, desatualizada);
        }
        // Alterações que o arquivo não tem e não pode receber agora (trava perdida, conflito): o PDF viria da memória e o recibo levaria
        // o sha de um pacote sem elas. Recusa e aponta Salvar como / Salvar como cópia.
        if (sessao.TemAlteracoesNaoGravadas && (sessao.SomenteLeitura || sessao.Estado == EstadoGravacao.Conflito))
        {
            var semGravar = new ExportacaoDivergenteException(TextosGravacao.ExportarSemGravar(sessao.Estado == EstadoGravacao.Conflito));
            if (sessao.Estado == EstadoGravacao.Conflito) MostrarConflito();
            MostrarMensagem(InfoBarSeverity.Error, recusada, semGravar.Message);
            AvisarFalhaNaExportacao("Há alterações sem salvar. Salve uma cópia do relatório antes de prosseguir.");
            return (false, null, semGravar.Message, semGravar);
        }
        var avisos = r.Preparado.AvisosExportacao;
        if (avisos.Count > 0
            && !await Perguntas.Atual.ConfirmarAsync(destino.Pergunta, string.Join(Environment.NewLine, avisos),
                destino.Acao, "Cancelar", destrutiva: false))
            return (false, null, destino.Cancelamento, null);
        // Durante o diálogo de confirmação o batimento da trava pode ter colocado a sessão em somente leitura ou conflito.
        if (sessao.TemAlteracoesNaoGravadas && (sessao.SomenteLeitura || sessao.Estado == EstadoGravacao.Conflito))
        {
            var semGravar = new ExportacaoDivergenteException(TextosGravacao.ExportarSemGravar(sessao.Estado == EstadoGravacao.Conflito));
            if (sessao.Estado == EstadoGravacao.Conflito) MostrarConflito();
            MostrarMensagem(InfoBarSeverity.Error, recusada, semGravar.Message);
            AvisarFalhaNaExportacao("Há alterações sem salvar. Salve uma cópia do relatório antes de prosseguir.");
            return (false, null, semGravar.Message, semGravar);
        }
        Ocupar(destino == DestinoPdfRelatorio.Anexo ? new OperacaoEditor("Preparando o anexo", "Gerando o PDF do relatório para o e-mail.")
            : destino == DestinoPdfRelatorio.Impressao ? OperacaoEditor.Imprimir : OperacaoEditor.Exportar);
        R.AvisoMensagem.IsOpen = false;
        try
        {
            // O recibo leva o sha256 do pacote gravado: o que ainda não foi gravado vai antes para o arquivo.
            // Com um salvamento automático em curso, espera ele (a gravação vai na fila do gravador): o disco e o "esperado" batem.
            if (sessao.Estado is EstadoGravacao.NaoSalvo or EstadoGravacao.Salvando) await sessao.GravarAsync();
            var x = await sessao.ExportarAsync(caminhoPdf);
            if (destino == DestinoPdfRelatorio.Arquivo)
            {
                RegistrarVereditoDoRelatorio(sessao);   // aprendizado do analista: só grava se o relatório foi editado
                MostrarMensagem(x.Avisos.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success, "PDF exportado", string.Join(" ", x.Avisos) + $" {x.Folhas} folhas em {x.CaminhoPdf}. Recibo: {Path.GetFileName(x.CaminhoRecibo)}.");
                var folhas = x.Folhas == 1 ? "1 folha" : $"{x.Folhas} folhas";
                NotificacoesWindows.Mostrar(AssuntoAviso.Exportacao,
                    x.Avisos.Count > 0 ? "PDF exportado com avisos" : "PDF e recibo gravados",
                    $"PDF com {folhas}." + (x.Avisos.Count > 0 ? $" Confira os avisos em Relatórios ({x.Avisos.Count})." : " Recibo salvo junto ao arquivo."),
                    r.Dados.Processo);
            }
            return (true, x, null, null);
        }
        catch (ConflitoNoDiscoException e)
        {
            MostrarConflito();
            MostrarMensagem(InfoBarSeverity.Error, recusada, ExportacaoDivergenteException.ArquivoMudou);
            AvisarFalhaNaExportacao("O arquivo mudou no disco. Resolva o conflito de versões.");
            return (false, null, ExportacaoDivergenteException.ArquivoMudou, e);
        }
        catch (ConferenciaFinalException e)
        {
            MostrarMensagem(InfoBarSeverity.Error, destino.Bloqueio + ": o relatório ainda não está completo", string.Join(Environment.NewLine, e.Erros));
            AvisarFalhaNaExportacao("A conferência final encontrou pendências. Revise os itens sinalizados.");
            return (false, null, e.Message, e);
        }
        catch (Exception e) when (e is ExportacaoRecusadaException or ExportacaoDivergenteException)
        {
            MostrarMensagem(InfoBarSeverity.Error, recusada, e.Message);
            AvisarFalhaNaExportacao("Confira os avisos de exportação e a versão do relatório aberto.");
            return (false, null, e.Message, e);
        }
        catch (Exception e)
        {
            var texto = Erro(e);
            MostrarMensagem(InfoBarSeverity.Error, destino.Falha, texto);
            AvisarFalhaNaExportacao("Confira o acesso à pasta de destino e os avisos em Relatórios.");
            return (false, null, texto, e);
        }
        finally { Liberar(); }
    }

    // ---------- ITelaEdicao ----------

    DocumentoWeb ITelaEdicao.Tela => documento ?? throw new InvalidOperationException("A tela ainda não está pronta.");

    bool ITelaEdicao.MarcasVisiveis => ajustes.MarcasRevisao;

    async Task<HostOculto> ITelaEdicao.HostAsync()
    {
        if (hostComposicao is { Inutilizavel: true }) await DescartarHostComposicaoAsync(); // processo do WebView2 caiu
        return hostComposicao ??= await HostOculto.CriarAsync(1024, 1400);
    }

    Task ITelaEdicao.DescartarHostAsync() => DescartarHostComposicaoAsync();

    async Task ITelaEdicao.AjustarZoomAsync(bool primeiraVez, ResultadoAplicacao a)
    {
        // Ao abrir, 100 % por padrão ou a escolha em Ajustes. Recompor mantém o zoom da edição.
        if (primeiraVez && ajustes.ZoomInicial == "pagina") await ZoomAsync(new { ajustar = "pagina" }, "pagina");
        else if (primeiraVez && ajustes.ZoomInicial == "100") await ZoomAsync(new { zoom = 1.0 }, "manual");
        else if (primeiraVez) await ZoomAsync(new { ajustar = "largura", maximo = 1.0, transbordam = a.FolhasMarcadas });
        else if (modoZoom == "manual") await ZoomAsync(new { zoom });
        else await ZoomAsync(new { ajustar = modoZoom });
    }

    // 2026-11-29: ocultar, excluir, restaurar ou incluir um item recompõe e RECARREGA a página da tela; a página nova era pintada no topo
    // (sem folhas, depois sem zoom) e só voltava ao lugar no estadoEditor: a vista "ia e voltava". Agora a imagem da vista de antes cobre o
    // WebView (TelaCongelada, na PaginaRelatorios) da troca de página até a âncora restaurada estar pintada.
    async Task ITelaEdicao.CongelarAsync()
    {
        if (fechada || R.Navegador.CoreWebView2 is not { } web || R.Navegador.ActualWidth < 1 || R.Navegador.ActualHeight < 1) return;
        using var fluxo = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fluxo);
        fluxo.Seek(0);
        var imagem = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage();
        await imagem.SetSourceAsync(fluxo);
        R.TelaCongelada.Source = imagem;
        R.TelaCongelada.Visibility = Visibility.Visible;
        // As margens do PNG agora são transparentes. Evita ver a folha nova subindo nos vãos
        // da captura sem suspender o layout do WebView ou a restauração da rolagem.
        R.Navegador.Opacity = 0;
    }

    async Task ITelaEdicao.DescongelarAsync()
    {
        if (R.TelaCongelada.Visibility != Visibility.Visible) return;
        // A rolagem restaurada pelo estadoEditor é síncrona na página, mas o WebView ainda precisa apresentar o quadro novo: alguns quadros
        // de folga antes de tirar a imagem, senão aparece por um instante o quadro antigo (a página no topo).
        await Task.Delay(TimeSpan.FromMilliseconds(60));
        R.Navegador.Opacity = R.TextoVazio.Visibility == Visibility.Collapsed ? 1 : 0;
        R.TelaCongelada.Visibility = Visibility.Collapsed;
        R.TelaCongelada.Source = null;
        AgendarCoresDaFolha();
    }

    async Task DescartarHostComposicaoAsync()
    {
        var h = hostComposicao;
        hostComposicao = null;
        if (h is not null) try { await h.DisposeAsync(); } catch (Exception e) { System.Diagnostics.Debug.WriteLine("[host] " + e.Message); }
    }

    // ---------- zoom, rolagem e folha visível ----------

    Task DiminuirAsync()
    {
        if (zoom <= PassosZoom[0] + 0.001) return Task.CompletedTask; // piso do zoom manual: 50 % (os ajustes podem ir a 25 %)
        return ZoomAsync(new { zoom = PassosZoom.LastOrDefault(p => p < zoom - 0.001, PassosZoom[0]) }, "manual");
    }

    async Task AplicarZoomDoControleAsync()
    {
        enviandoZoom = true;
        try
        {
            while (zoomSolicitado is { } valor)
            {
                zoomSolicitado = null;
                await ZoomAsync(new { zoom = valor }, "manual");
            }
        }
        finally { enviandoZoom = false; }
    }

    Task AjustarAsync(string modo) => ZoomAsync(new { ajustar = modo }, modo);

    /// <summary>Manda o zoom à página web (transform: scale; nunca recompõe) e atualiza o rodapé com a resposta.</summary>
    internal async Task ZoomAsync(object pedido, string? modo = null)
    {
        if (documento is null) return;
        var d = await documento.ChamarAsync("definirZoom", pedido, LimiteTela);
        if (modo is not null) modoZoom = modo;
        AplicarEstadoDaWeb(d);
    }

    internal async Task RolarParaAsync(ItemNavegacao item)
    {
        if (documento is null) return;
        var d = item.Ref is null
            ? await documento.ChamarAsync("rolarPara", new { folha = item.Folha }, LimiteTela)
            : await documento.ChamarAsync("rolarPara", new { @ref = item.Ref }, LimiteTela);
        AplicarEstadoDaWeb(d);
    }

    async void AoClicarItem(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ItemNavegacao item) return;
        // Item do relatório: seleciona (folhas, Propriedades e faixa) e rola até ele; seção, capa ou figura: só rola.
        if (!item.Secao && item.Ref is not null && sessao?.Revisao.Projeto.Item(item.Ref) is not null) await NaFilaAsync(() => TentarAsync(() => SelecionarAsync(item.Ref)));
        else await TentarAsync(() => RolarParaAsync(item));
    }

    async void AoReceberDaWeb(Pmvni.Composicao.Web.Ponte.MensagemWeb m)
    {
        switch (m.Tipo)
        {
            case "folhaVisivel":
                AplicarEstadoDaWeb(m.Dados);
                break;
            default:
                // Eventos de interação (selecionado, pedirEdicao, editar, edicaoCancelada, atalho, menuContexto, excluidoClicado)
                // chegam com id "evento-N"; as respostas às chamadas do host (mesmos tipos, outro id) já foram entregues a quem chamou.
                if (m.Id.StartsWith("evento-", StringComparison.Ordinal))
                    try { await AoEventoDaPaginaAsync(m); }
                    catch (Exception e) { MostrarMensagem(InfoBarSeverity.Error, "A operação falhou", Erro(e)); }
                break;
        }
    }

    void AplicarEstadoDaWeb(JsonElement d)
    {
        if (fechada) return;
        AgendarCoresDaFolha();
        if (d.TryGetProperty("zoom", out var z) && z.ValueKind == JsonValueKind.Number)
        {
            zoom = z.GetDouble();
            if (!enviandoZoom)
            {
                sincronizandoZoom = true;
                try { R.ControleZoom.Value = zoom * 100; }
                finally { sincronizandoZoom = false; }
            }
            R.TextoZoom.Text = Math.Round(zoom * 100).ToString("0", CultureInfo.InvariantCulture) + " %";
            AtualizarComandos();
        }
        if (d.TryGetProperty("folha", out var f) && f.ValueKind == JsonValueKind.Number && d.TryGetProperty("total", out var t) && t.ValueKind == JsonValueKind.Number)
        {
            folhaAtual = f.GetInt32();
            totalFolhas = t.GetInt32();
            R.TextoFolha.Text = $"de {totalFolhas}";
            mudandoCaixaFolha = true;
            try
            {
                R.CaixaFolha.Maximum = Math.Max(1, totalFolhas);
                R.CaixaFolha.Value = folhaAtual;
            }
            finally { mudandoCaixaFolha = false; }
            R.PainelFolha.Visibility = totalFolhas > 0 ? Visibility.Visible : Visibility.Collapsed;
            MarcarItemAtual(folhaAtual);
        }
    }

    /// <summary>O item da lista da folha na tela: o primeiro que começa nela ou, se nenhum, o último que começou antes.</summary>
    void MarcarItemAtual(int folha)
    {
        ItemNavegacao? escolhido = itensNavegacao.FirstOrDefault(i => i.Folha == folha) ?? itensNavegacao.LastOrDefault(i => i.Folha < folha);
        foreach (var i in itensNavegacao) i.Atual = ReferenceEquals(i, escolhido);
    }

    void AlternarPainel()
    {
        R.PainelNavegacao.Visibility = PainelVisivel ? Visibility.Collapsed : Visibility.Visible;
        if (PainelVisivel) Movimento.Lateral(R.PainelNavegacao, esquerda: true);
        Faixa.Ligar(ComandosApp.ExibirPainel, PainelVisivel);
        LembrarPaineis();
    }

    // ---------- ajuda ----------

    Task MostrarAtalhosAsync()
    {
        var lista = new StackPanel { Spacing = 9, MinWidth = Math.Clamp(Raiz.ActualWidth - 128, 0, 390) };
        // Só os atalhos que fazem algo (todos, desde a pesquisa da Tarefa 11) no módulo à vista: fora de Relatórios, os do relatório
        // (Delete, Ctrl+Z, zoom, Ctrl+E…) não fazem nada (2026-11-28, UI-11).
        foreach (var (atalho, id) in Atalhos.MapaDe(moduloAtual, novoRelatorioAberto, entradaEscolhida?.Tipo).Where(a => manipuladores.ContainsKey(a.Value)))
        {
            var rotulo = moduloAtual == Modulo.Correio && id == ComandosApp.PesquisaFocar
                ? "Pesquisar mensagens no e-mail" : RotuloDoComando(id);
            var linha = new Grid { ColumnSpacing = 24 };
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            linha.Children.Add(VisualDialogos.Texto(rotulo, "PmvniTextoCorpo"));
            var textoTecla = atalho == "Ctrl+F" && id == ComandosApp.PesquisaFocar ? "Ctrl+K ou Ctrl+F" : Atalhos.Legivel(atalho);
            var tecla = new Border
            {
                Style = VisualDialogos.Estilo("PmvniResumoFlutuante"), Padding = new Thickness(10, 4, 10, 4),
                Child = VisualDialogos.Texto(textoTecla, "PmvniAjusteTitulo")
            };
            Grid.SetColumn(tecla, 1);
            linha.Children.Add(tecla);
            lista.Children.Add(linha);
        }
        return MostrarDialogoAsync("Atalhos de teclado", new ScrollViewer { Content = lista, MaxHeight = 506, Padding = MotorInterface.RecuoRolagemCurto }, Glifos.Atalhos);
    }

    /// <summary>Ajuda › Sobre: leva a Ajustes › Sistema (2026-11-17, como o WinStatusBar).</summary>
    async Task MostrarSobreAsync()
    {
        await IrParaCategoriaAsync(CategoriasAjustes.Sobre);
    }

    /// <summary>As perguntas da janela: os diálogos montados aqui passam pela mesma fila (o WinUI recusa dois ContentDialog abertos).</summary>
    PerguntasDaJanela filaDialogos = null!;

    async Task MostrarDialogoAsync(string titulo, UIElement conteudo, string glifo = Glifos.Sobre)
    {
        // A fila esconde a janela embutida do E-mail enquanto o diálogo está aberto (ela o cobriria).
        var d = new ContentDialog { XamlRoot = Raiz.XamlRoot, Title = titulo, Content = conteudo, CloseButtonText = "Fechar" };
        await filaDialogos.MostrarAsync(d, glifo);
    }

    // ---------- estado da janela ----------

    TaskCompletionSource? fimDaOperacao;

    internal void Ocupar(OperacaoEditor operacao)
    {
        if (fechada) return;
        ocupado = true;
        R.TituloEspera.Text = operacao.Titulo;
        R.TextoEspera.Text = operacao.Detalhe;
        R.Anel.IsActive = true;
        R.Espera.Visibility = Visibility.Visible;
        AtualizarComandos();
    }

    internal void Liberar()
    {
        if (fechada) return;
        ocupado = false;
        fimDaOperacao?.TrySetResult();
        fimDaOperacao = null;
        R.Anel.IsActive = false;
        R.Espera.Visibility = Visibility.Collapsed;
        if (JanelaGrupoAberta) AtualizarPropriedades();
        AtualizarComandos();
    }

    void AvisarOcupado() =>
        MostrarMensagem(InfoBarSeverity.Warning, "Aguarde", "Outra operação ainda está em andamento; tente de novo quando ela terminar.");

    void LimparAvisos()
    {
        R.AvisoLargura.IsOpen = false;
        R.AvisoEstouro.IsOpen = false;
        R.AvisoForaDaArea.IsOpen = false;
        R.AvisoBloqueio.IsOpen = false;
        R.AvisoMensagem.IsOpen = false;
        R.AvisoConflito.IsOpen = false;
        R.AvisoSomenteLeitura.IsOpen = false;
        R.AvisoDiario.IsOpen = false;
        R.AvisoDesatualizado.IsOpen = false;
        R.IndicadorLayout.Mostrar(Array.Empty<AvisoLayout>());
    }

    /// <summary>O aviso sempre pertence à vista ativa ou à linha comum logo abaixo da faixa.</summary>
    InfoBar AvisoDoModulo => moduloAtual switch
    {
        Modulo.Processos => PaginaDeProcessos.AvisoMensagem,
        Modulo.Legislacao => PaginaDeLegislacao.AvisoMensagem,
        Modulo.Despachos => novo is not null ? PaginaDeNovoDespacho.AvisoMensagem : PaginaDeDespachos.AvisoMensagem,
        Modulo.Relatorios when novoRelatorioAberto => PaginaDeNovoRelatorio.AvisoMensagem,
        Modulo.Relatorios => R.AvisoMensagem,
        Modulo.Imoveis => I.Aviso,
        Modulo.Acompanhamento => PaginaDeAcompanhamento.Aviso,
        Modulo.Alvaras => PaginaDeAlvaras.Aviso,
        Modulo.WhatsApp when avisoWhatsApp != null => avisoWhatsApp,
        _ => AvisoDaPagina,
    };

    internal InfoBar InfoMensagemAtual => AvisoDoModulo;

    internal ContextoEdicao? ContextoDaEdicao() => NaTelaDasFolhas && sessao is { } s
        ? new(s.Estado, aplicando, pendentes.Quantidade > 0 || pendentes.GruposGuardados.Count > 0, s.Desatualizada, amostrandoCores)
        : null;

    // Algumas notificações nativas chegam em sequência ao mudar o foco, sem pilha e sem uma
    // operação em curso. O App já as registrou. Reconfira a mesma visualização na próxima volta
    // do despachante antes de atribuir uma falha à última operação do usuário.
    bool verificandoLeitura;
    (CoreWebView2 Core, ulong Documento)? verificandoEssencial;

    // Em 24/12 o WinUI entregou E_UNEXPECTED sem pilha com o foco no navegador do
    // Essencial. Só dispensar o aviso se a mesma página responder após o evento.
    bool ConferirLeituraDoEssencial(Exception erro, WebView2 foco)
    {
        if (!NavegacaoSite.NotificacaoNativa(erro) || PaginaDeSites.LeituraDoEssencial(foco) is not { } pagina)
            return false;
        if (verificandoEssencial is { } emCurso) return emCurso == pagina;
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                if (fechada || fechando) return;
                bool MesmaLeitura() => moduloAtual == Modulo.Essencial && !ocupado && !aplicando && naFila == 0 &&
                    Raiz.XamlRoot is { } raiz && ReferenceEquals(FocusManager.GetFocusedElement(raiz), foco) &&
                    Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(raiz).Count == 0 &&
                    PaginaDeSites.LeituraDoEssencial(foco) == pagina;
                if (MesmaLeitura())
                {
                    var resposta = await pagina.Core.ExecuteScriptAsync(NavegacaoSite.VerificarLeitura)
                        .AsTask().WaitAsync(TimeSpan.FromSeconds(2));
                    if (resposta == "true" && MesmaLeitura()) return;
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                RegistroErros.Gravar("essencial.conferir-leitura", e);
            }
            finally { verificandoEssencial = null; }
            if (!fechada && !fechando && moduloAtual == Modulo.Essencial)
                AvisarErroInesperado(erro, verificarLeitura: false);
        })) return false;
        verificandoEssencial = pagina;
        return true;
    }

    bool RecuperarLeituraNativa(Exception? erro, ContextoEdicao? edicao)
    {
        if (erro is not System.Runtime.InteropServices.COMException { StackTrace: null or "" } nativa ||
            unchecked((uint)nativa.HResult) is not (0x8000FFFF or 0x80040154) || fechadoOuOcupado() ||
            Raiz.XamlRoot is not { } raiz) return false;
        bool fechadoOuOcupado() => fechada || fechando || ocupado || aplicando || naFila != 0;
        try
        {
            if (Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(raiz).Count != 0) return false;
            var foco = FocusManager.GetFocusedElement(raiz);
            var modulo = moduloAtual;
            if (modulo == Modulo.Essencial)
                return foco is WebView2 web && ConferirLeituraDoEssencial(nativa, web);
            var aberta = sessao;
            var leitor = navegacaoLeis.Documento;
            var previa = aberta?.Atual;
            bool Coerente()
            {
                if (modulo == Modulo.Legislacao)
                    return navegacaoLeis.AindaAberto(leitor) && leiAberta is not null && leitorPdf is not null &&
                        !leitorCaiu && !P.AvisoErro.IsOpen && !P.AvisoSemCopia.IsOpen && paginaLei > 0 &&
                        paginaLei <= totalPaginasLei && (NaLeituraPadronizada
                            ? documentoLei is { IsLoaded: true } && blocosDoLeitor.Count > 0
                            : P.Leitor is { IsLoaded: true, CoreWebView2: not null });
                return aberta is { Estado: EstadoGravacao.Salvo, TemAlteracoesNaoGravadas: false, Desatualizada: false } &&
                    previa is not null && !ReferenceEquals(falhaSalvamentoNotificada, aberta) &&
                    R.Navegador is { IsLoaded: true, CoreWebView2: not null } && !R.AvisoConflito.IsOpen &&
                    !R.AvisoDiario.IsOpen && !R.AvisoDesatualizado.IsOpen;
            }
            if (modulo == Modulo.Legislacao)
            {
                if (foco is not (Button or RichTextBlock) || nativa.HResult != unchecked((int)0x8000FFFF)) return false;
            }
            else if (modulo != Modulo.Relatorios || foco is not (Button or SelectorBarItem or WebView2) ||
                edicao is not { Gravacao: EstadoGravacao.Salvo, EdicaoPendente: false, PreviaDesatualizada: false, AmostrandoCores: false } ||
                ultimosErros.Count != 0) return false;
            if (!Coerente()) return false;
            if (verificandoLeitura) return true;
            verificandoLeitura = DispatcherQueue.TryEnqueue(() =>
            {
                verificandoLeitura = false;
                if (fechadoOuOcupado() || modulo != moduloAtual || (modulo == Modulo.Legislacao
                    ? !navegacaoLeis.AindaAberto(leitor) : aberta != sessao || previa != aberta?.Atual || !NaTelaDasFolhas)) return;
                try
                {
                    if (!Coerente()) { AvisarErroInesperado(erro, verificarLeitura: false); return; }
                    if (modulo == Modulo.Legislacao) AtualizarRodapeLegislacao();
                    AtualizarComandos();
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    RegistroErros.Gravar("interface.atualizar-leitura", e);
                    AvisarErroInesperado(e, verificarLeitura: false);
                }
            });
            return verificandoLeitura;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            RegistroErros.Gravar("interface.conferir-leitura", e);
            return false;
        }
    }

    /// <summary>Erro que ninguém tratou (auditoria 2026-11-16): o editor continua aberto, com o aviso; o detalhe já foi para o registro.
    /// Avisos repetidos em menos de 5 s não se empilham.</summary>
    internal void AvisarErroInesperado(Exception? erro, bool verificarLeitura = true)
    {
        if (fechada) return;
        try
        {
            var contexto = ContextoDaEdicao();
            if (verificarLeitura && RecuperarLeituraNativa(erro, contexto)) return;
            if (erro is System.Runtime.InteropServices.COMException { StackTrace: null or "" } nativa &&
                contexto is { Aplicando: false, EdicaoPendente: false, PreviaDesatualizada: false } &&
                JanelaGrupoAberta && sessao is { } atual && RecuperarCampoValidado(atual, nativa.HResult)) return;
            if ((DateTime.UtcNow - ultimoErroInesperado).TotalSeconds < 5) return;
            ultimoErroInesperado = DateTime.UtcNow;
            if (contexto is { } edicao && JanelaGrupoAberta && sessao is { } aberta)
            {
                // Um erro genérico nunca deve substituir as instruções para recuperar uma gravação que falhou.
                if (ReferenceEquals(falhaSalvamentoNotificada, aberta) && R.AvisoMensagem.IsOpen &&
                    R.AvisoMensagem.Severity == InfoBarSeverity.Error) return;
                // O evento nativo pode chegar depois da validação. O histórico e o arquivo têm estados distintos.
                var mensagem = edicao switch
                {
                    { Gravacao: EstadoGravacao.Conflito } => "O arquivo mudou no disco. Confira o aviso de conflito antes de continuar.",
                    { PreviaDesatualizada: true } => "A prévia está desatualizada. Use Recompor e confira a alteração.",
                    { EdicaoPendente: true } => "Há edições sem validação. Confira os campos marcados antes de fechar o relatório.",
                    { Aplicando: false, Gravacao: EstadoGravacao.NaoSalvo } when aberta.TemAlteracoesNaoGravadas =>
                        "Há alterações no histórico. Confira o campo e o indicador de gravação antes de fechar o relatório.",
                    _ => "Confira a alteração no histórico e o indicador de gravação antes de repetir a operação."
                };
                MostrarMensagem(InfoBarSeverity.Error, "Erro na interface do relatório", mensagem + " Se o erro se repetir, veja Ajustes › Sistema.");
            }
            else MostrarMensagem(InfoBarSeverity.Error, "Erro inesperado", "A última operação falhou e pode não ter sido concluída. O editor continua aberto; se repetir, veja Ajustes › Sistema.");
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine("[erro] " + e.Message); }
    }
    DateTime ultimoErroInesperado;

    void MostrarMensagem(InfoBarSeverity severidade, string titulo, string mensagem)
    {
        if (fechada) return;
        if (moduloAtual == Modulo.Imoveis)
        {
            MostrarAvisoImoveis(severidade, titulo, mensagem);
            return;
        }
        var aviso = AvisoDoModulo;
        aviso.ActionButton = null;   // o botão de uma mensagem anterior (ex.: "Importar relatório") não fica na seguinte
        aviso.Severity = severidade;
        aviso.Title = titulo;
        aviso.Message = mensagem;
        aviso.IsOpen = true;
    }

    /// <summary>O texto de uma falha para um aviso: falha de disco ou de permissão em português (o detalhe técnico só no registro);
    /// as exceções do editor, já em português, como vieram.</summary>
    static string Erro(Exception e) => MensagensDeErro.ParaUsuario(e);

    async Task TentarAsync(Func<Task> acao)
    {
        try { await acao(); }
        catch (Exception e) { MostrarMensagem(InfoBarSeverity.Error, "A operação falhou", Erro(e)); }
    }
}
