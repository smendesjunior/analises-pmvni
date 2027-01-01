using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Settings;
using Microsoft.Web.WebView2.Core;
using Pmvni.Legislacao;
using System.Text.Json;
using TravaDeProgramas = Pmvni.Revisao.TravaDeProgramas;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // A abertura e a primeira navegação já ocorreram. Só inicia os cenários pedidos para este pacote.
    async Task ExecutarAutotestesAsync(string versaoWebView2)
    {
        var pedidos = Environment.GetEnvironmentVariable("PMVNI_CENARIOS") ?? "abertura";
        var executados = new List<string>();
        foreach (var nome in pedidos.Split(',', StringSplitOptions.TrimEntries))
        {
            try
            {
                switch (nome)
                {
                    case "abertura":
                        if (executados.Count == 0 && moduloAtual == Modulo.Relatorios)
                            ConferirAberturaSemPaginasOcultas();
                        break;
                    case "paginas":
                        ConferirCriacaoDasPaginas();
                        break;
                    case "ajustes-atualizacao": await ConferirCartoesDeAtualizacaoAsync(); break;
                    case "comandos":
                        ConferirComandos();
                        await ConferirAlternadorDaFaixaAsync();
                        await FaixaDeOpcoes.ConferirCliquesAsync();
                        await ConferirCartoesIniciaisAsync();
                        break;
                    case "imoveis": await ConferirRelatorioImoveisAsync(); break;
                    case "atendimento-whatsapp": await ConferirAtendimentoAsync(); break;
                    case "avisos": await AreaDeAvisos.ConferirAsync(); break;
                    case "baloes":
                        await ConferirBaloesDoTrilhoAsync();
                        await Baloes.ConferirTrocaDeAbaAsync(Faixa);
                        break;
                    case "sites":
                        ExigirSucesso(await AutotesteJanelas.ConferirAsync(PaginaDeSites));
                        await ConferirNavegadoresDeConsultaAsync();
                        await ConferirPaginaGeminiAsync();
                        break;
                    case "agentes": ExigirSucesso(AutotesteDosAgentes()); break;
                    case "consumo": await AutotesteConsumo.ConferirAsync(); break;
                    case "edicao": await ConferirJanelasDeEdicaoAsync(); break;
                    case "despacho":
                        ConferirMolduraDoDespacho();
                        await AutotesteGrupoDespacho.ConferirAsync();
                        break;
                    case "correio":
                        await ConferirComandosDoCorreioAsync();
                        await ConferirBuscaCorreioAsync();
                        break;
                    case "correio-integracao": await ConferirArranqueDoCorreioAsync(); break;
                    case "correio-visual": await ConferirVisualCorreioAsync(); break;
                    case "correio-historico": await ConferirHistoricoCorreioAsync(); break;
                    case "correio-assinatura-lida": await ConferirAssinaturaLidaAsync(); break;
                    case "correio-pesquisa-em-curso": await ConferirPesquisaEmCursoAsync(); break;
                    case "correio-unificada": await ConferirEntradaUnificadaAsync(); break;
                    case "correio-retomada": await ConferirRetomadaCorreioAsync(); break;
                    case "correio-pendencias": await ConferirPendenciaCorreioAsync(false); break;
                    case "correio-pendencias-reinicio": await ConferirPendenciaCorreioAsync(true); break;
                    case "correio-interacoes": await ConferirInteracoesCorreioAsync(); break;
                    case "correio-interacoes-reinicio": await ConferirInteracoesCorreioAsync(true); break;
                    case "correio-seletor": await ConferirSeletorEmailAsync(); break;
                    case "correio-instalacao": await ConferirAtualizacaoSemPacoteAsync(); break;
                    case "correio-fluxo": await ConferirFluxoCorreioAsync(false); break;
                    case "correio-reinicio": await ConferirFluxoCorreioAsync(true); break;
                    case "correio-documentos": await ConferirVisoresEmailAsync(); break;
                    case "cad":
                        ConferirHistoricoCad();
                        await ConferirCicloDoCadAsync();
                        break;
                    case "pdfjs": Autoteste.ConferirPdfJs(); ConferirSelecaoDaLei(); await ConferirLinhaDaLeiAsync(); break;
                    case "pdf": await ConferirPdfIsoladoAsync(); break;
                    default: throw new ArgumentException("Cenário desconhecido.");
                }
                executados.Add(nome);
            }
            catch (Exception e) { throw new InvalidOperationException($"Falha no cenário {nome}.", e); }
        }
        Autoteste.GravarSucesso(versaoWebView2, executados);

        static void ExigirSucesso(Dictionary<string, object?> dados)
        {
            if (dados.GetValueOrDefault("ok") is not true)
                throw new InvalidOperationException(JsonSerializer.Serialize(dados));
        }
    }

    async Task ConferirNavegadoresDeConsultaAsync()
    {
        // A validação usa o perfil temporário e não navega aos portais.
        if (!Autoteste.Ativo) throw new InvalidOperationException("Fora do autoteste.");
        try
        {
            var antiga = GpiOcultoAsync();
            LimparConsultaGpi();
            var nova = GpiOcultoAsync();
            try { await antiga.WaitAsync(TimeSpan.FromSeconds(15)); }
            catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or System.Runtime.InteropServices.COMException) { }
            var core = await nova.WaitAsync(TimeSpan.FromSeconds(15));
            if (gpiOculto is null || !ReferenceEquals(criandoGpiOculto, nova) || !ReferenceEquals(await GpiOcultoAsync(), core))
                throw new InvalidOperationException("A consulta anterior invalidou o GPI da sessão seguinte.");
            await filaFicha.WaitAsync();
            try
            {
                EncerrarGpiOcioso();
                if (gpiOculto is null) throw new InvalidOperationException("O GPI fechou durante a consulta.");
            }
            finally { LiberarFilaGpi(); }
            if (ociosoGpi?.Interval != TimeSpan.FromMinutes(1))
                throw new InvalidOperationException("Prazo incorreto do GPI.");
            EncerrarGpiOcioso();
            if (gpiOculto is not null || criandoGpiOculto is not null || ociosoGpi?.IsEnabled == true)
                throw new InvalidOperationException("O GPI ficou aberto sem consultas.");
            await GedOcultoAsync().WaitAsync(TimeSpan.FromSeconds(15));
            MarcarUsoDoGed();
            using (consultaGedAtiva = new CancellationTokenSource())
            {
                EncerrarGedOcioso();
                if (gedOculto is null || ociosoGed?.Interval != TimeSpan.FromMinutes(1))
                    throw new InvalidOperationException("Proteção ou prazo incorreto do GED.");
            }
            consultaGedAtiva = null;
            EncerrarGedOcioso();
            if (gedOculto is not null || criandoGedOculto is not null || ociosoGed?.IsEnabled == true)
                throw new InvalidOperationException("O GED ficou aberto.");
        }
        finally { LimparConsultaGpi(); FecharGedOculto(); }
    }

    static void SimularGeminiSemRede(CoreWebView2 core)
    {
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (sender, e) =>
        {
            const string pagina = "<!doctype html><title>Gemini de teste</title><textarea></textarea>";
            e.Response = e.Request.Uri == GeminiWebView.Endereco && e.ResourceContext == CoreWebView2WebResourceContext.Document
                ? sender.Environment.CreateWebResourceResponse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(pagina)).AsRandomAccessStream(),
                    200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store")
                : sender.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
        };
    }

    async Task ConferirPaginaGeminiAsync()
    {
        var raiz = Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR");
        if (!Autoteste.Ativo || string.IsNullOrWhiteSpace(raiz) ||
            !Path.GetFullPath(Path.Combine(raiz, "gemini-web")).Equals(RaizGeminiWeb, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Use um perfil de autoteste para conferir o Gemini.");
        var anterior = moduloAtual;
        try
        {
            await manipuladores[ComandosApp.ModuloGemini]();
            await PrepararPaginaGeminiAsync().WaitAsync(TimeSpan.FromSeconds(20));
            var core = SiteAtual ?? throw new InvalidOperationException("O navegador do Gemini não foi criado.");
            var folhas = R.Navegador.CoreWebView2;
            if (core.BrowserProcessId != folhas.BrowserProcessId || core.Profile.ProfileName == folhas.Profile.ProfileName ||
                core.Profile.IsInPrivateModeEnabled || !folhas.Profile.IsInPrivateModeEnabled)
                throw new InvalidOperationException("Gemini e documentos devem compartilhar o navegador com perfis separados.");
            for (var i = 0; i < 100 && ProgressoGemini.Visibility == Visibility.Visible; i++) await Task.Delay(100);
            if (core.Source != GeminiWebView.Endereco || core.DocumentTitle != "Gemini de teste" ||
                core.Settings.AreHostObjectsAllowed || core.Settings.IsWebMessageEnabled || AvisoGemini.IsOpen ||
                AreaGemini.Visibility != Visibility.Visible || Faixa.Definicao?.Modulo != Modulo.Gemini)
                throw new InvalidOperationException("A página isolada do Gemini não abriu na faixa esperada.");
            if (!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
            {
                var web = webGemini ?? throw new InvalidOperationException("O Gemini de teste perdeu a superfície.");
                async Task EsperarCorAsync(byte canal)
                {
                    CorDeCabecalhoWeb.Reamostrar(web);
                    for (int i = 0; i < 40; i++)
                    {
                        if (FundoSite.Background is SolidColorBrush { Color: var cor } &&
                            cor.A == 255 && cor.R == canal && cor.G == canal && cor.B == canal) return;
                        await Task.Delay(100);
                    }
                    throw new InvalidOperationException($"A faixa do Gemini não prolongou a cor {canal} até a borda direita.");
                }

                // Primeiro comprove que o branco posterior não é o fundo inicial do navegador.
                await core.ExecuteScriptAsync("""
                    document.body.style.cssText = 'margin:0;min-height:200vh;background:#202020';
                    document.querySelector('textarea').style.marginTop = '110px';
                    """);
                await EsperarCorAsync(32);
                await core.ExecuteScriptAsync("""
                    const topo = document.createElement('header');
                    topo.style.cssText = 'position:fixed;inset:0 0 auto;height:80px;background:white;border-top:3px solid #202020';
                    // Controles sobre o cabeçalho, como o botão de nova conversa e o avatar.
                    topo.innerHTML = '<button style="position:absolute;left:25%;top:4px;width:42px;height:42px;border-radius:50%;background:#161616">+</button>' +
                        '<div role="button" style="position:absolute;left:48%;top:0"><span style="display:block;background:red;width:105px;height:30px">Ação</span></div>' +
                        '<div style="position:absolute;right:5%;top:2px;background:#888;width:36px;height:36px"></div>';
                    document.body.prepend(topo);
                    """);
                await EsperarCorAsync(255);
                var altura = web.ActualHeight;
                var pincel = FundoSite.Background;
                var mudou = false;
                var observar = FundoSite.RegisterPropertyChangedCallback(Border.BackgroundProperty, (_, _) => mudou = true);
                void Redimensionou(object sender, SizeChangedEventArgs e) => mudou = true;
                web.SizeChanged += Redimensionou;
                try
                {
                    await core.ExecuteScriptAsync("""
                        window.redimensionamentos = 0;
                        window.addEventListener('resize', () => window.redimensionamentos++);
                        """);
                    for (int i = 0; i < 4; i++)
                    {
                        CorDeCabecalhoWeb.Reamostrar(web);
                        await Task.Delay(150);
                    }
                    await Task.Delay(1500);
                    if (mudou || !ReferenceEquals(FundoSite.Background, pincel) || web.ActualHeight != altura ||
                        await core.ExecuteScriptAsync("window.redimensionamentos") != "0")
                        throw new InvalidOperationException("A leitura repetida do cabeçalho trocou a cor ou redimensionou a página.");
                    if (Environment.GetEnvironmentVariable("PMVNI_CAPTURA_FAIXA_SITE") == "1")
                        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(raiz, "gemini-faixa.png"));
                }
                finally
                {
                    web.SizeChanged -= Redimensionou;
                    FundoSite.UnregisterPropertyChangedCallback(Border.BackgroundProperty, observar);
                }
            }
            await core.ExecuteScriptAsync("document.querySelector('textarea').value = 'rascunho'");
            await MudarModuloAsync(Modulo.Relatorios);
            if (AreaGemini.Visibility != Visibility.Collapsed || FocoWeb.Tentar(webGemini) || SiteAtual is not null || core.IsSuspended ||
                core.MemoryUsageTargetLevel != CoreWebView2MemoryUsageTargetLevel.Low)
                throw new InvalidOperationException("O Gemini continuou ativo fora da sua página.");
            await MudarModuloAsync(Modulo.Gemini);
            if (!ReferenceEquals(core, SiteAtual) || core.MemoryUsageTargetLevel != CoreWebView2MemoryUsageTargetLevel.Normal ||
                await core.ExecuteScriptAsync("document.querySelector('textarea').value") != "\"rascunho\"")
                throw new InvalidOperationException("A troca de módulo perdeu o rascunho do Gemini.");
            if (!DestinoInternoGemini("https://accounts.google.com/") || DestinoInternoGemini("http://gemini.google.com/") ||
                DestinoInternoGemini("https://gemini.google.com.exemplo.invalid/") || DestinoInternoGemini("file:///C:/"))
                throw new InvalidOperationException("Destinos incorretos para navegação no Gemini.");
        }
        finally
        {
            FecharPaginaGemini();
            await MudarModuloAsync(anterior);
        }
    }

    // O cenário de abertura mede apenas a página inicial, mesmo após criar o leitor de teste.
    void ConferirAberturaSemPaginasOcultas()
    {
        var carregada = AreaPaginas.Children.OfType<FrameworkElement>()
            .FirstOrDefault(p => p.Name?.StartsWith("PaginaDe", StringComparison.Ordinal) == true);
        if (carregada is not null)
            throw new InvalidOperationException($"{carregada.Name} foi criada na abertura de Relatórios.");
    }

    // Acessar uma página não deve criar as demais nem
    // deixar uma segunda cópia na árvore quando o comando ou a navegação volta a ela.
    void ConferirCriacaoDasPaginas()
    {
        void Conferir<T>(Func<T> obter, int linhas = 1) where T : FrameworkElement
        {
            var existente = AreaPaginas.Children.OfType<T>().SingleOrDefault();
            int antes = AreaPaginas.Children.Count;
            var pagina = obter();
            if (!ReferenceEquals(pagina, obter()) || AreaPaginas.Children.Count != antes + (existente is null ? 1 : 0) ||
                !AreaPaginas.Children.Contains(pagina) || Grid.GetRowSpan(pagina) != linhas ||
                (existente is null ? pagina.Visibility != Visibility.Collapsed : !ReferenceEquals(existente, pagina)))
                throw new InvalidOperationException($"Criação sob demanda inválida em {pagina.Name}.");
        }
        Conferir(() => PaginaDeNovoRelatorio);
        Conferir(() => PaginaDeNovoDespacho, linhas: 2);
        Conferir(() => PaginaDeProcessos);
        Conferir(() => PaginaDeDespachos);
        Conferir(() => PaginaDeLegislacao, linhas: 2);
        Conferir(() => PaginaDeImoveis);
        Conferir(() => PaginaDeAcompanhamento);
        Conferir(() => PaginaDeAlvaras);
        // O fundo do site ocupa também a linha sob a faixa flutuante.
        Conferir(() => PaginaDeSites, linhas: 2);
        Conferir(() => PaginaDeAjustes);
    }

    async Task ConferirCartoesDeAtualizacaoAsync()
    {
        var pagina = PaginaDeAjustes;
        string[] adiadas = [CategoriasAjustes.Relatorios, CategoriasAjustes.Modulos, CategoriasAjustes.Ia, CategoriasAjustes.Sobre];
        var anteriores = adiadas.Where(pagina.CategoriaPronta).ToArray();
        // A busca precisa achar os rótulos antes de ativar a categoria.
        SincronizarAjustes();
        MostrarArquivosNosAjustes();
        MostrarEstadoAtualizacao(new EstadoAtualizacao(EtapaAtualizacao.EmDia, "Teste de atualização."));
        var opcoes = pagina.OpcoesDaTela();
        if (!anteriores.SequenceEqual(adiadas.Where(pagina.CategoriaPronta)) ||
            adiadas.Any(tag => !opcoes.Any(o => o.Categoria == tag)) || pagina.PainelSites.Children.Count == 0)
            throw new InvalidOperationException("A pesquisa dos ajustes perdeu opções ou iniciou categorias ocultas.");
        await IrParaCategoriaAsync(CategoriasAjustes.Relatorios);
        var intervalos = pagina.CaixaIntervalo;
        await IrParaCategoriaAsync(CategoriasAjustes.Modulos);
        if (pagina.CaixaOrdemDespachos.SelectedIndex < 0 || string.IsNullOrWhiteSpace(pagina.TextoSoffice.Text))
            throw new InvalidOperationException("A categoria Módulos abriu sem os valores atuais.");
        await IrParaCategoriaAsync(CategoriasAjustes.Relatorios);
        if (!ReferenceEquals(intervalos, pagina.CaixaIntervalo) || intervalos.SelectedIndex < 0 ||
            intervalos.Items.Count != Ajustes.Intervalos.Count())
            throw new InvalidOperationException("Reabrir Relatórios e revisão perdeu a seleção ou repetiu opções.");
        await IrParaCategoriaAsync(CategoriasAjustes.Sobre);
        var notas = pagina.TextoOQueMudou;
        const string amostra = "- **Meus processos** mostra os resultados por conta.\n- Consulte **Acompanhar** nos favoritos.";
        var estado = new EstadoAtualizacao(EtapaAtualizacao.EmDia, "Editor, plugins e e-mail em dia.", amostra);
        MostrarEstadoAtualizacao(estado);
        MostrarEstadoAtualizacao(estado);
        var trechos = notas.Inlines.OfType<Microsoft.UI.Xaml.Documents.Run>().ToArray();
        if (!trechos.Where(t => t.FontWeight.Weight == Tipografia.PesoNegrito.Weight).Select(t => t.Text)
                .SequenceEqual(["Meus processos", "Acompanhar"]) || trechos.Any(t => t.Text?.Contains("**") == true))
            throw new InvalidOperationException("Confira os destaques das notas em Sistema.");
        pagina.ExpansorOQueMudou.IsExpanded = true;
        var painel = pagina.CartoesDeAtualizacao;
        if (painel.Children.OfType<Border>().Count() != 3)
            throw new InvalidOperationException("Faltam os três cartões de atualização.");
        foreach (var largura in new[] { 880, 420, 880 })
        {
            painel.Width = largura;
            Raiz.UpdateLayout();
            await Task.Delay(120);
            Raiz.UpdateLayout();
            foreach (var cartao in painel.Children.OfType<Border>())
            {
                var conteudo = (Panel)((StackPanel)cartao.Child).Children[0];
                var texto = (StackPanel)conteudo.Children[0];
                if (conteudo is Grid grade && (largura < LinhaAjuste.LarguraMinima) != (grade.RowSpacing > 0))
                    throw new InvalidOperationException("O espaçamento da linha não acompanhou a largura do cartão.");
                if (largura < LinhaAjuste.LarguraMinima) continue;
                var centro = texto.TransformToVisual(cartao).TransformPoint(default).Y + texto.ActualHeight / 2;
                if (texto.ActualHeight <= 0 || Math.Abs(centro - cartao.ActualHeight / 2) > 1)
                    throw new InvalidOperationException($"Texto fora do centro do cartão. Centro {centro}, esperado {cartao.ActualHeight / 2}.");
            }
        }
        painel.ClearValue(FrameworkElement.WidthProperty);
        pagina.Rolagem.ChangeView(null, 0, null, true);
        Raiz.UpdateLayout();
        await Task.Delay(350);
        if (Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR") is { Length: > 0 } pasta)
            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, "cartoes-atualizacao.png"));
        await ConferirModaisAsync();
    }

    // A janela auxiliar e a principal usam a mesma thread de UI e XamlRoots distintos.
    async Task ConferirModaisAsync()
    {
        var area = new Grid();
        var janela = new Window { Content = area };
        var carregou = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        area.Loaded += (_, _) => carregou.TrySetResult();
        var primeiro = new ContentDialog { Title = "Diálogo de teste", Content = new TextBox { Text = "Exemplo" }, CloseButtonText = "Fechar" };
        var aviso = VisualDialogos.Atualizacao(new(EtapaAtualizacao.Pronta, "Versão de teste"));
        using var cancelar = new CancellationTokenSource();
        var abriu = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var atualizacao = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        primeiro.Opened += (_, _) => abriu.TrySetResult();
        aviso.Opened += (_, _) => atualizacao.TrySetResult();
        var limite = TimeSpan.FromSeconds(10);
        try
        {
            App.MostrarJanela(janela);
            await carregou.Task.WaitAsync(limite);
            primeiro.XamlRoot = area.XamlRoot;
            var inicial = VisualDialogos.ExibirAsync(primeiro, cancelar.Token, glifo: Glifos.Ano);
            await abriu.Task.WaitAsync(limite);
            var proximo = filaDialogos.MostrarAsync(aviso, Glifos.Atualizar);
            foreach (var tema in new[] { ElementTheme.Light, ElementTheme.Dark, ElementTheme.Light })
            {
                primeiro.RequestedTheme = tema;
                await Task.Delay(100);
                if (atualizacao.Task.IsCompleted || proximo.IsCompleted || primeiro.XamlRoot != area.XamlRoot)
                    throw new InvalidOperationException("O aviso da atualização não aguardou o diálogo da outra janela.");
                var fundo = NosDe(primeiro).OfType<Border>().FirstOrDefault(b => b.Name == "BackgroundElement");
                if (fundo?.Child is Grid { Background: DesfoqueDoFundo vidro } && vidro.TemaMenu != tema)
                    throw new InvalidOperationException("O diálogo aberto conservou a cor do tema anterior.");
            }
            cancelar.Cancel();
            await inicial.WaitAsync(limite);
            await atualizacao.Task.WaitAsync(limite);
            if (aviso.XamlRoot != Raiz.XamlRoot || aviso.XamlRoot == area.XamlRoot)
                throw new InvalidOperationException("O aviso da atualização abriu na janela incorreta.");
            aviso.Hide();
            await proximo.WaitAsync(limite);
        }
        finally
        {
            cancelar.Cancel();
            if (primeiro.IsLoaded) primeiro.Hide();
            if (aviso.IsLoaded) aviso.Hide();
            janela.Close();
        }
    }

    void ConferirMolduraDoDespacho()
    {
        var anterior = moduloAtual;
        var visibilidade = PaginaDeNovoDespacho.Visibility;
        var faixa = Faixa.Visibility;
        try
        {
            moduloAtual = Modulo.Despachos;
            PaginaDeNovoDespacho.Visibility = Visibility.Visible;
            Faixa.Visibility = Visibility.Collapsed;
            AtualizarMolduraDasPaginas();
            Raiz.UpdateLayout();
            var origem = AreaPaginas.TransformToVisual(MolduraBarras).TransformPoint(default);
            if (MolduraBarras.Opacity != 1 || MolduraBarras.BorderBrush is null || MolduraBarras.Background is not null ||
                Grid.GetRowSpan(MolduraBarras) != 2 || origem.X <= 0 || origem.X + AreaPaginas.ActualWidth >= MolduraBarras.ActualWidth ||
                origem.Y + AreaPaginas.ActualHeight >= MolduraBarras.ActualHeight)
                throw new InvalidOperationException("A moldura deve envolver o despacho inteiro e deixar o fundo cinza visível.");
            var painel = N.PainelOrigem.TransformToVisual(MolduraBarras).TransformPoint(default);
            var direita = MolduraBarras.ActualWidth - painel.X - N.PainelOrigem.ActualWidth;
            var recuo = MolduraBarras.CornerRadius.TopRight - N.PainelOrigem.CornerRadius.TopRight;
            if (Math.Abs(direita - recuo) > 1 || Math.Abs(painel.Y - recuo) > 1)
                throw new InvalidOperationException("A moldura do despacho sem faixa perdeu o alinhamento com o painel de origem.");

            PaginaDeNovoDespacho.Visibility = Visibility.Collapsed;
            Faixa.Visibility = Visibility.Visible;
            AtualizarMolduraDasPaginas();
            if (MolduraBarras.CornerRadius.TopRight != MolduraBarras.CornerRadius.TopLeft)
                throw new InvalidOperationException("A moldura da faixa conservou o canto do painel de origem.");
            if (MolduraBarras.Background is null)
                throw new InvalidOperationException("A lista de despachos perdeu o fundo do tema.");
        }
        finally
        {
            moduloAtual = anterior;
            PaginaDeNovoDespacho.Visibility = visibilidade;
            Faixa.Visibility = faixa;
            AtualizarMolduraDasPaginas();
        }
    }

    // O teste de PDF monta a faixa e o navegador diretamente, fora da navegação normal do módulo.
    // Não deixe a última aba, a rolagem da conversa ou a troca de foco interferirem no cenário seguinte.
    async Task ConferirPdfIsoladoAsync()
    {
        var painel = PainelPdf.Visibility;
        var vazio = VazioPdf.Visibility;
        var definicao = Faixa.Definicao;
        var aba = Faixa.AbaAtual;
        try { await ConferirPaginaPdfAsync(); }
        finally
        {
            PainelPdf.Visibility = painel;
            VazioPdf.Visibility = vazio;
            if (definicao is not null) Faixa.Montar(definicao, Faixas.IndiceDaAba(definicao, aba));
            Raiz.UpdateLayout();
        }
        var fim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => fim.TrySetResult()))
            await fim.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    // Usa o modelo real do ItemsRepeater sem associá-lo ao acervo da estação.
    async Task ConferirLinhaDaLeiAsync()
    {
        var pagina = new PaginaAjustes();
        var lei = new LinhaAnexo("teste", "Lei A", Esfera.Federal, "lei.pdf", "1 KB", "1 página", "hoje", null);
        pagina.ListaAnexos.ItemsSource = new[] { lei };
        pagina.MostrarCategoria(CategoriasAjustes.Legislacao);
        AreaPaginas.Children.Add(pagina);
        try
        {
            Raiz.UpdateLayout();
            var linha = (Grid)pagina.ListaAnexos.GetOrCreateElement(0);
            var comandos = NosDe(linha).OfType<Button>().Where(b => b.Content is "Excluir" or "Substituir arquivo…").ToList();
            if (comandos.Count != 2 || comandos.Any(b => !ReferenceEquals(b.DataContext, lei)))
                throw new InvalidOperationException("Os botões da lista não identificaram a lei exibida.");
            var titulo = linha.Children.OfType<TextBox>().Single();
            var esfera = linha.Children.OfType<ComboBox>().Single();
            await pagina.ConferirEdicaoDaLeiAsync(titulo, esfera);
        }
        finally { AreaPaginas.Children.Remove(pagina); }
    }

    void ConferirSelecaoDaLei()
    {
        var lei = new Anexo("teste", "", "Lei fictícia", Esfera.Municipal, "lei.pdf", 0, 2, [], DateTimeOffset.Now, null);
        var blocos = LeituraPadronizada.Estruturar(["Art. 1º Primeira regra.\n§ 1º Detalhe do parágrafo.", "Art. 2º Segunda regra."]);
        try
        {
            P.Visibility = Visibility.Visible;
            // A abertura real desenha a folha antes de selecionar o modo e antes do primeiro layout.
            Desenhar(lei, blocos, EstadoFiguras.Prontas);
            leituraPadronizadaLigada = true;
            P.ModoLeitura.SelectedItem = P.ModoPadronizado;
            AplicarModoLeitura();
            if (selecaoNaLei || IntervalosDaLei().Any() || SelecaoPadronizada().Texto.Length != 0)
                throw new InvalidOperationException("A lei recém-aberta deve começar sem texto selecionado.");
            P.UpdateLayout();
            var texto = P.TextoPadronizado.Children.OfType<RichTextBlock>().SingleOrDefault();
            if (texto is not { IsTextSelectionEnabled: true })
                throw new InvalidOperationException("A seleção da lei não atravessa os artigos.");
            texto.Focus(FocusState.Programmatic);
            if (BuscarNaLeitura("Segunda", 0, 1) is not { Total: 1, Pagina: 2 } ||
                texto.TextHighlighters.Single().Ranges.Single() is not { StartIndex: var inicio, Length: 7 } ||
                inicio != "Art. 1º Primeira regra.§ 1º Detalhe do parágrafo.Art. 2º ".Length)
                throw new InvalidOperationException("A busca realçou o trecho errado depois de um resumo.");
            LimparRealce();
            texto.SelectAll();
            if (!texto.SelectedText.Contains("Primeira regra.") || !texto.SelectedText.Contains("Detalhe do parágrafo.") ||
                !texto.SelectedText.Contains("Segunda regra."))
                throw new InvalidOperationException($"Seleção incompleta na lei ({texto.ActualWidth} x {texto.ActualHeight}, {texto.Blocks.Count} blocos). {texto.SelectedText}");
            var total = SelecaoPadronizada();
            if (total.PaginaInicial != 1 || total.PaginaFinal != 2 ||
                total.Texto != "Art. 1º Primeira regra.\r\n§ 1º Detalhe do parágrafo.\r\nArt. 2º Segunda regra.")
                throw new InvalidOperationException("Cópia da lei com páginas, rótulos ou resumos indevidos. " + total);
            var de = blocosDoLeitor.First().Paragrafo.Inlines.Last().ContentStart;
            var ate = blocosDoLeitor.Last().Paragrafo.Inlines.Last().ContentStart;
            texto.Select(de.GetPositionAtOffset(9, Microsoft.UI.Xaml.Documents.LogicalDirection.Forward),
                ate.GetPositionAtOffset(7, Microsoft.UI.Xaml.Documents.LogicalDirection.Forward));
            var parcial = SelecaoPadronizada();
            if (parcial.Texto != "regra.\r\n§ 1º Detalhe do parágrafo.\r\nArt. 2º Segunda")
                throw new InvalidOperationException("A seleção parcial da lei cortou o texto. " + parcial);
            var intervalos = IntervalosDaLei().ToArray();
            var figura = new FiguraPdf(1, 1, 0, 0, 1, 1, OrigemFigura.Falhou, "", [], 0);
            Desenhar(lei, [blocos[0], new BlocoLei(TipoBlocoLei.Figura, "Figura", "", 1, figura), .. blocos.Skip(1)], EstadoFiguras.Prontas);
            P.UpdateLayout();
            RestaurarSelecaoDaLei(intervalos);
            if (!selecaoNaLei || SelecaoPadronizada() != parcial)
                throw new InvalidOperationException("A carga das figuras alterou a seleção.");
            Desenhar(lei, LeituraPadronizada.Estruturar(["Art. 1º Início", "continuação do artigo."]), EstadoFiguras.Prontas);
            P.UpdateLayout();
            var trecho = blocosDoLeitor.Single();
            documentoLei!.Select(trecho.Posicao(trecho.Texto.IndexOf("continuação", StringComparison.Ordinal)), trecho.Paragrafo.ContentEnd);
            if (SelecaoPadronizada() is not { PaginaInicial: 2, PaginaFinal: 2, Texto: "continuação do artigo." } ||
                BuscarNaLeitura("continuação", 0, 1) is not { Total: 1, Pagina: 2 })
                throw new InvalidOperationException("A cópia ou a busca perdeu a página do trecho selecionado.");
        }
        finally
        {
            P.Visibility = Visibility.Collapsed;
            EsconderLeituraPadronizada();
            P.Leitor.Visibility = Visibility.Visible;
            selecaoNaLei = false;
        }
    }

    async Task ConferirCicloDoCadAsync()
    {
        var anterior = moduloAtual;
        try
        {
            for (int i = 0; i < 2; i++)
            {
                await MudarModuloAsync(Modulo.Cad);
                await EntrarNoCadAsync();
                var core = webCad?.CoreWebView2 ?? throw new InvalidOperationException("CAD não abriu. " + InfoMensagemAtual.Message);
                try { await paginaCadPronta.Task.WaitAsync(TimeSpan.FromSeconds(15)); }
                catch (TimeoutException e)
                {
                    var estado = await core.ExecuteScriptAsync("[document.readyState,typeof window.CadChecks,typeof window.chrome?.webview]");
                    throw new InvalidOperationException($"CAD sem sinal de pronto na abertura {i + 1}. {core.Source} {estado}", e);
                }
                if (core.BrowserProcessId != R.Navegador.CoreWebView2.BrowserProcessId || !core.Profile.IsInPrivateModeEnabled)
                    throw new InvalidOperationException("O CAD não compartilhou o navegador dos documentos em modo privado.");
                await MudarModuloAsync(Modulo.Relatorios);
                if (webCad is not null || cadPronto)
                    throw new InvalidOperationException("O CAD sem desenho ficou aberto ao sair do módulo.");
            }
        }
        finally { await MudarModuloAsync(anterior); }
    }

    static void ConferirHistoricoCad()
    {
        using var historico = JsonDocument.Parse("""
            {"historico":[{"modelo":"a","pergunta":"x","resposta":"y"},{"modelo":"b"},{"pergunta":"sem modelo"}]}
            """);
        if (HistoricoDaConversaCad(historico.RootElement, "a").Length != 1 ||
            HistoricoDaConversaCad(historico.RootElement, "c").Length != 0)
            throw new InvalidOperationException("Histórico CAD misturou modelos.");
    }

    void ConferirSeloWhatsApp()
    {
        var expandido = TrilhoModulos.Expandido;
        try
        {
            foreach (var largo in new[] { false, true })
            {
                TrilhoModulos.Expandido = largo;
                pendenciasWhatsApp.Reiniciar(Environment.TickCount64);
                foreach (var (geral, visiveis, esperado) in new (int, int, string?)[]
                    { (17, 2, "17"), (0, 4, "4"), (120, 0, "99+"), (0, 0, null) })
                {
                    AplicarContagemWhatsApp("WhatsApp", geral, visiveis);
                    TrilhoModulos.UpdateLayout();
                    if (TrilhoModulos.TextoDoSelo(Modulo.WhatsApp) != esperado ||
                        (esperado != null && !TrilhoModulos.SeloComEspaco(Modulo.WhatsApp)))
                        throw new InvalidOperationException($"Selo do WhatsApp sem espaço ou incorreto (expandido={largo}, esperado={esperado}).");
                }
            }
        }
        finally
        {
            LimparPendenciasWhatsApp();
            TrilhoModulos.Expandido = expandido;
        }
    }

    void ConferirSeletorDeModelos()
    {
        // Exercita o ComboBox real sem aplicar um perfil na estação.
        var aplicar = aplicarPreDefinicao;
        var pagina = PaginaDeAjustes;
        var caixa = pagina.CaixaPreDefinicao;
        var chamadas = new List<string>();
        aplicarPreDefinicao = chamadas.Add;
        try
        {
            MontarPreDefinicoes(pagina, Pmvni.Agentes.Provedor.ChatGpt, CatalogoIa.Reserva(FonteIa.Codex).Modelos, "astra", "Sem cópia salva.");
            if (caixa.SelectedItem is not ComboBoxItem { Content: "Astra" } || !pagina.SalvarPreDefinicao.IsEnabled)
                throw new InvalidOperationException("A pré-definição Astra não foi reconhecida.");
            MarcarPreDefinicao(caixa, PreDefinicoesModelos.Personalizada);
            if (caixa.SelectedIndex != -1 || caixa.PlaceholderText != "Personalizado" || chamadas.Count > 0)
                throw new InvalidOperationException("A edição manual deve indicar Personalizado sem reaplicar a família.");
            caixa.SelectedItem = caixa.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, "sol"));
            MontarPreDefinicoes(pagina, Pmvni.Agentes.Provedor.Antigravity, CatalogoIa.ModelosAntigravity, PreDefinicoesModelos.Padrao, null);
            caixa.SelectedItem = caixa.Items.OfType<ComboBoxItem>().Single(i => Equals(i.Tag, PreDefinicoesModelos.Salva));
            if (!chamadas.SequenceEqual(new[] { "sol", PreDefinicoesModelos.Salva }))
                throw new InvalidOperationException("A troca do plugin disparou uma escolha inesperada.");
        }
        finally { aplicarPreDefinicao = aplicar; }
    }

    async Task ConferirBaloesDoTrilhoAsync()
    {
        var trilho = TrilhoModulos;
        var fixado = trilho.Expandido;
        var emPrevia = trilho.EmPrevia;
        try
        {
            trilho.FecharPrevia();
            trilho.Expandido = false;
            Raiz.UpdateLayout();
            var botao = trilho.Botao(Modulo.Relatorios)!;
            await Baloes.ConferirAsync(botao);
            trilho.AbrirPrevia();
            Raiz.UpdateLayout();
            if (!trilho.EmPrevia) throw new InvalidOperationException("A prévia da barra não abriu para o teste de dicas.");
            await Baloes.ConferirAsync(botao);
        }
        finally
        {
            trilho.FecharPrevia();
            trilho.Expandido = fixado;
            if (emPrevia) trilho.AbrirPrevia();
            Raiz.UpdateLayout();
        }
    }

    void ConferirPreviaDoTrilho()
    {
        var trilho = TrilhoModulos;
        var fixado = trilho.Expandido;
        var emPrevia = trilho.EmPrevia;
        var altura = trilho.Height;
        (double Largura, double X, double Y) Pagina()
        {
            Raiz.UpdateLayout();
            var origem = AreaPaginas.TransformToVisual(Raiz).TransformPoint(default);
            return (AreaPaginas.ActualWidth, origem.X, origem.Y);
        }

        try
        {
            trilho.FecharPrevia();
            trilho.Expandido = false;
            var pagina = Pagina();
            var compacta = trilho.ActualWidth;
            trilho.AbrirPrevia();
            if (Pagina() != pagina || !trilho.EmPrevia || trilho.Expandido || trilho.ActualWidth <= compacta)
                throw new InvalidOperationException("A prévia da barra não abriu sobre a página ou alterou a posição dela.");

            var botao = trilho.Botao(moduloAtual) ?? throw new InvalidOperationException("Módulo ativo sem botão na barra.");
            var nome = NosDe(botao).OfType<TextBlock>().Single(t => t.Text == Modulos.Rotulo(moduloAtual));
            var icone = NosDe(botao).OfType<IconeDeModulo>().Single();
            var raiz = Raiz.XamlRoot.Content;
            var centro = nome.TransformToVisual(raiz).TransformPoint(new Windows.Foundation.Point(nome.ActualWidth / 2, nome.ActualHeight / 2));
            var alvo = VisualTreeHelper.FindElementsInHostCoordinates(centro, raiz).FirstOrDefault();
            if (nome.Visibility != Visibility.Visible || nome.ActualWidth <= 0 ||
                nome.TransformToVisual(icone).TransformPoint(default).X < icone.ActualWidth ||
                centro.X <= trilho.TransformToVisual(raiz).TransformPoint(default).X + compacta ||
                alvo is null || !DentroDe(alvo, botao))
                throw new InvalidOperationException("O nome do módulo ativo deve aparecer ao lado do ícone e receber o clique na prévia.");

            if (!trilho.FecharPrevia() || Pagina() != pagina || trilho.ActualWidth != compacta || nome.Visibility != Visibility.Collapsed)
                throw new InvalidOperationException("A barra não voltou ao modo compacto com a página no mesmo lugar.");
            trilho.AbrirPrevia();
            trilho.Expandido = true;
            trilho.AbrirPrevia();
            if (trilho.FecharPrevia() || Pagina().Largura >= pagina.Largura || !trilho.Expandido || trilho.ActualWidth <= compacta)
                throw new InvalidOperationException("Sair da barra fixada deve manter os nomes e o espaço reservado.");

            var vidro = (Border)trilho.FindName("Vidro");
            var lista = (Grid)trilho.FindName("Lista");
            // A seleção é pintada no próprio fundo de cada botão, sem uma segunda camada móvel.
            Border Selecao(Modulo modulo) => (Border)((Grid)trilho.Botao(modulo)!.Content).Children[0];
            var primeiro = trilho.Modulos.First(m => !Modulos.Embaixo(m));
            var topo = trilho.Botao(primeiro)!;
            var fundo = (Border)((Grid)topo.Content).Children[0];
            var limite = ((CornerRadius)Application.Current.Resources["PmvniRaioItemTrilho"]).TopLeft;
            foreach (var medida in new[] { 360d, altura })
            {
                trilho.Height = medida;
                Raiz.UpdateLayout();
                trilho.Marcar(primeiro);
                Raiz.UpdateLayout();
                var raio = Math.Min(limite, Math.Min(topo.ActualWidth, topo.ActualHeight) / 2);
                if ((medida == 360 && topo.Height != 32) || raio <= 0 ||
                    Math.Abs(topo.CornerRadius.TopLeft - raio) > .01 ||
                    Math.Abs(fundo.CornerRadius.TopLeft - raio) > .01 ||
                    Selecao(primeiro).Background is not SolidColorBrush { Color.A: > 0 } ||
                    Math.Abs(vidro.CornerRadius.TopLeft - raio - (lista.Margin.Top - vidro.Margin.Top)) > .01)
                    throw new InvalidOperationException($"O trilho de {topo.ActualHeight} DIP perdeu a concentricidade do botão, fundo, seleção ou vidro.");

                trilho.Marcar(Modulo.Ajustes);
                var pe = trilho.Botao(Modulo.Ajustes)!.CornerRadius.BottomLeft;
                if (Selecao(Modulo.Ajustes).CornerRadius.BottomLeft != pe || Selecao(Modulo.Ajustes).Background is not SolidColorBrush { Color.A: > 0 } ||
                    Math.Abs(vidro.CornerRadius.BottomLeft - pe - (lista.Margin.Bottom - vidro.Margin.Bottom)) > .01)
                    throw new InvalidOperationException("A seleção de Ajustes perdeu o raio do rodapé ao compactar o trilho.");
            }
        }
        finally
        {
            trilho.Height = altura;
            trilho.Marcar(moduloAtual);
            trilho.FecharPrevia();
            trilho.Expandido = fixado;
            if (emPrevia) trilho.AbrirPrevia();
            Raiz.UpdateLayout();
        }
    }

    static void ConferirMotorInterface()
    {
        var recursos = Application.Current.Resources;
        if (MotorInterface.Altura <= 0 || MotorInterface.Raio.TopLeft <= 0)
            throw new InvalidOperationException("As medidas do motor não foram carregadas.");
        foreach (var chave in new[] { "PmvniBotaoComum", "PmvniBotaoPrimarioStyle", "PmvniBaseToggleButton",
            "PmvniBaseToggleSwitch", "PmvniAjusteAlternar", "PmvniAlternadorFaixa", "PmvniPilulaVerde",
            "PmvniTituloPilula", "PmvniVarFormatarMensagem", "PmvniVarBotaoSimples", "PmvniVarPesquisaInicialEmail" })
            if (recursos[chave] is not Style)
                throw new InvalidOperationException($"Estilo ausente na janela: {chave}.");

        foreach (var chave in new[] { "PmvniBotaoComum", "PmvniBotaoPrimarioStyle", "PmvniBotaoTonalStyle" })
        {
            var b = new Button { Style = (Style)recursos[chave] };
            if (b.Height != MotorInterface.Altura || b.MinHeight != MotorInterface.Altura ||
                b.CornerRadius.TopLeft != MotorInterface.Raio.TopLeft)
                throw new InvalidOperationException($"O botão {chave} não segue o motor.");
        }
        var titulo = new TextBlock { Style = (Style)recursos["PmvniTituloPilula"] };
        if (titulo.FontWeight.Weight != Tipografia.PesoNegrito.Weight || titulo.FontSize != Tipografia.Corpo ||
            titulo.FontFamily.Source != Tipografia.Interface.Source)
            throw new InvalidOperationException("Título da pílula fora da escala central.");
        var interruptor = new ToggleSwitch { Style = (Style)recursos["PmvniAjusteAlternar"] };
        if (interruptor.FontSize != (double)recursos["PmvniTextoInterruptor"])
            throw new InvalidOperationException("O interruptor de Ajustes não herda o tamanho do texto.");

        foreach (var arquivo in new[] { "cad.html", "pdf.html", "despacho.html", "LerPdfEmail.html", "visor.html", "cena3d.html" })
        {
            using var leitor = new StreamReader(arquivo is "visor.html" or "cena3d.html"
                ? new MemoryStream(MotorInterface.Html(arquivo, Imoveis.DadosVisor.Recurso(arquivo)), writable: false)
                : MotorInterface.Html(arquivo));
            var html = leitor.ReadToEnd();
            if (!html.Contains("--pmvni-raio:") || !html.Contains("var(--pmvni-raio,") || !html.Contains("var(--pmvni-botao,"))
                throw new InvalidOperationException($"Sem a medida central dos controles em {arquivo}.");
        }
    }

    async Task ConferirAlternadorDaFaixaAsync()
    {
        // Use uma faixa isolada para variar o espaço sem redimensionar a janela do usuário.
        var faixa = new FaixaDeOpcoes { Width = 680, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        var revisao = Faixas.Para(Modulo.Relatorios).Abas.Single(a => a.Nome == "Revisão");
        var marcas = revisao.Comandos.Single(c => c.Id == ComandosApp.RevisaoMarcas);
        var comparar = revisao.Comandos.Single(c => c.Id == ComandosApp.RevisaoComparar);
        faixa.Ligar(marcas.Id, true);
        faixa.Montar(new(Modulo.Relatorios, [new(revisao.Nome, [comparar, marcas])]), 0);
        var barra = (CommandBar)faixa.FindName("Barra");
        var botao = barra.PrimaryCommands.OfType<AppBarToggleButton>().Single();
        var primeiro = barra.PrimaryCommands.OfType<AppBarButton>().Single();
        var icone = (FontIcon)botao.Icon;
        static void ConferirMaisComandos(Button mais)
        {
            var fundo = NosDe(mais).OfType<ContentPresenter>().Single(p => p.Name == "ContentPresenter");
            var alvo = MotorInterface.Altura;
            var lado = alvo - 2 * GeometriaDoMotor.MargemDoRealce.Top;
            bool Centralizado(FrameworkElement parte)
            {
                var centro = parte.TransformToVisual(mais).TransformPoint(new(parte.ActualWidth / 2, parte.ActualHeight / 2));
                return Math.Abs(centro.X - mais.ActualWidth / 2) <= 1 && Math.Abs(centro.Y - mais.ActualHeight / 2) <= 1;
            }
            if (Math.Abs(mais.ActualWidth - alvo) > 1 || Math.Abs(mais.ActualHeight - alvo) > 1 ||
                Math.Abs(fundo.ActualWidth - lado) > 1 || Math.Abs(fundo.ActualHeight - lado) > 1 ||
                fundo.CornerRadius.TopLeft != MedidasDaPilula.Raio(lado, lado, MotorInterface.Raio.TopLeft) ||
                !Centralizado(fundo) || mais.Content is not FontIcon pontos || pontos.Glyph != Glifos.MaisOpcoes ||
                pontos.ActualHeight < Tipografia.Glifo16 - 1 || !Centralizado(pontos))
                throw new InvalidOperationException($"Mais comandos fora do centro ou deformado. Botão {mais.ActualWidth} × {mais.ActualHeight}, realce {fundo.ActualWidth} × {fundo.ActualHeight}.");
        }
        static void ConferirRealce(Microsoft.UI.Xaml.Controls.Primitives.ButtonBase comando)
        {
            var largura = comando.ActualWidth;
            var altura = comando.ActualHeight;
            var id = comando.Tag ?? comando.Name;
            var marcado = comando is AppBarToggleButton { IsChecked: true };
            var animavel = comando is not AppBarButton { IsInOverflow: true } and not AppBarToggleButton { IsInOverflow: true };
            if ((animavel && !Movimento.GetAmpliarAoApontar(comando)) || !Movimento.GetPressao(comando))
                throw new InvalidOperationException($"O comando {id} perdeu o realce (animável={animavel}, pressão={Movimento.GetPressao(comando)}, ampliação={Movimento.GetAmpliarAoApontar(comando)}).");
            void Estado(string nome, bool pressionado, bool sobre)
            {
                VisualStateManager.GoToState(comando, nome, false);
                if (!Movimento.AplicarEscalaBotao(comando, pressionado, sobre))
                    throw new InvalidOperationException($"Não animou {id} em {nome} ({largura} x {altura}).");
                var escala = Movimento.EscalaDestino(comando);
                if ((pressionado && animavel ? escala >= 1 : sobre && animavel
                        ? escala <= 1 || escala > 1 + Ritmo.AmpliacaoMaxima || (escala - 1) * largura > Ritmo.AmpliacaoBordas + .01
                        : escala != 1)
                    || largura != comando.ActualWidth || altura != comando.ActualHeight)
                    throw new InvalidOperationException($"Escala ou medida incorreta em {id} no estado {nome}.");
            }
            Estado(marcado ? "CheckedPointerOver" : "PointerOver", false, true);
            Estado(marcado ? "CheckedPressed" : "Pressed", true, true);
            Estado(marcado ? "CheckedPointerOver" : "PointerOver", false, true);
            Estado(marcado ? "Checked" : "Normal", false, false);
        }
        bool TextoVisivel(string nome) => NosDe(botao).OfType<TextBlock>().Any(t => t.Name == nome &&
            t.Visibility == Visibility.Visible && t.Text == marcas.Rotulo && t.ActualWidth > 0 && !t.IsTextTrimmed);
        async Task Conferir(Func<bool> pronto, string etapa)
        {
            for (int i = 0; i < 80; i++)
            {
                await Task.Delay(25);
                faixa.UpdateLayout();
                if (botao.IsChecked == true && pronto()) return;
            }
            throw new InvalidOperationException($"Alternador da faixa em {etapa}. Largura {botao.ActualWidth}, menu {botao.IsInOverflow}, posição {botao.LabelPosition}, ligado {botao.IsChecked}, glifo original {icone.Glyph == marcas.Glifo}.");
        }
        bool Expandido() => !botao.IsInOverflow && botao.ActualWidth > GeometriaDoMotor.LarguraComando &&
            TextoVisivel("TextLabel") && icone.Glyph == Glifos.Marca;

        AreaPaginas.Children.Add(faixa);
        try
        {
            await Conferir(Expandido, "faixa expandida");
            ConferirRealce(primeiro);
            ConferirRealce(botao);
            // As inversões no mesmo quadro terminam em repouso. Gestos em quadros
            // distintos precisam continuar animando a pressão e a soltura reais.
            if (Movimento.EscalaEnviada(botao) != 1 || !Movimento.AplicarEscalaBotao(botao, true, true))
                throw new InvalidOperationException("A sequência de realces deixou uma escala intermediária na faixa.");
            await Conferir(() => Movimento.EscalaEnviada(botao) < 1, "pressão no compositor");
            Movimento.AplicarEscalaBotao(botao, false, true);
            await Conferir(() => Movimento.EscalaEnviada(botao) > 1, "soltura no compositor");
            Movimento.AplicarEscalaBotao(botao, false, false);
            await Conferir(() => Movimento.EscalaEnviada(botao) == 1, "retorno ao repouso");
            faixa.Compacta = true;
            await Conferir(() => !botao.IsInOverflow && !TextoVisivel("TextLabel") &&
                Math.Abs(botao.ActualWidth - GeometriaDoMotor.LarguraComando) <= 1, "faixa compacta");
            ConferirRealce(botao);
            barra.Width = GeometriaDoMotor.LarguraComando * 1.5;
            await Conferir(() => botao.IsInOverflow && icone.Glyph == marcas.Glifo &&
                botao.LabelPosition == CommandBarLabelPosition.Default, "entrada no menu");
            var mais = NosDe(barra).OfType<Button>().Single(b => b.Name == "MoreButton");
            ConferirMaisComandos(mais);
            ConferirRealce(mais);
            barra.IsOpen = true;
            await Conferir(() => botao.IsInOverflow && botao.ActualWidth > GeometriaDoMotor.LarguraComando &&
                TextoVisivel("OverflowTextLabel"), "rótulo do menu");
            barra.IsOpen = false;
            faixa.Compacta = false;
            barra.Width = double.NaN;
            await Conferir(Expandido, "volta do menu");
            ConferirRealce(primeiro);
            ConferirRealce(botao);

            faixa.Montar(PaginaCorreio.FaixaEmail(), 0);
            var pesquisar = (Button)((ContentControl)faixa.FindName("VagaSecundario")).Content;
            var atualizar = barra.PrimaryCommands.OfType<AppBarButton>().Single(b => Equals(b.Tag, ComandosApp.CorreioAtualizar));
            await Conferir(() => pesquisar.IsLoaded && pesquisar.ActualWidth > 0 && atualizar.IsLoaded &&
                atualizar.ActualWidth > 0 && !atualizar.IsInOverflow, "e-mail nos dois lados do divisor");
            ConferirRealce(pesquisar);
            ConferirRealce(atualizar);
            var realce = NosDe(atualizar).OfType<Border>().Single(b => b.Name == "AppBarButtonInnerBorder");
            if (realce.BackgroundTransition != null)
                throw new InvalidOperationException("Atualizar voltou a interpolar o fundo antes de mostrar a cor do ponteiro.");
            var rolagem = (ScrollViewer)TrilhoModulos.FindName("Rolagem");
            var topo = ((StackPanel)TrilhoModulos.FindName("Cima")).Children.OfType<Button>().First();
            // A interação do trilho é aplicada ao glifo e à superfície, sem ampliar o texto.
            var glifo = NosDe(topo).OfType<IconeDeModulo>().Single();
            if (glifo.ActualWidth <= 0 || glifo.Opacity == 0 || glifo.Visibility != Visibility.Visible ||
                Movimento.GetAmpliarAoApontar(topo) || Movimento.GetPressao(topo))
                throw new InvalidOperationException("O glifo do trilho desapareceu ou o botão inteiro voltou a mudar de escala.");
            var inicio = topo.TransformToVisual(rolagem).TransformPoint(default).X;
            if (inicio < 2 || rolagem.ActualWidth - topo.ActualWidth - inicio < 2)
                throw new InvalidOperationException($"Sem folga para o salto no trilho ({inicio}, {topo.ActualWidth}, {rolagem.ActualWidth}).");
        }
        finally
        {
            barra.IsOpen = false;
            AreaPaginas.Children.Remove(faixa);
        }
    }

    void ConferirComandos()
    {
        // Verifica no runtime do pacote, depois de os estilos e controles terem sido carregados.
        foreach (var opcao in new[] { XamlChangeId.DefaultStyleOptimizations, XamlChangeId.OptimizeApplyStyles,
            XamlChangeId.IconNoGridOptimization, XamlChangeId.DeferContextFlyoutInit })
            if (!XamlOptionalChanges.IsChangeEnabled(opcao))
                throw new InvalidOperationException($"A otimização de interface {opcao} não foi ativada.");
        ConferirMotorInterface();
        foreach (var (botao, glifo) in new[]
        {
            (BotaoPesquisaAnterior, Glifos.Voltar), (BotaoPesquisaProxima, Glifos.Avancar),
            (BotaoDesfazer, Glifos.Desfazer), (BotaoRefazer, Glifos.Refazer),
        })
        {
            if (botao.Content is not StackPanel painel || !painel.Children.OfType<FontIcon>().Any(i => i.Glyph == glifo))
                throw new InvalidOperationException($"O botão {botao.Name} abriu sem o ícone do comando.");
        }
        ConferirPreviaDoTrilho();
        ConferirSeloWhatsApp();
        ConferirSeletorDeModelos();
        var faltantes = Faixas.Disponiveis.SelectMany(m => Faixas.Comandos(Faixas.Para(m)).Concat(Faixas.CartoesDaTelaInicial(m)))
            .Where(c => c.Tipo != TipoComando.Menu && !manipuladores.ContainsKey(c.Id)).Select(c => c.Id).Distinct().ToList();
        if (faltantes.Count > 0) throw new InvalidOperationException("Comandos sem ação: " + string.Join(", ", faltantes));
        foreach (var m in Faixas.Disponiveis)
        {
            var botao = TrilhoModulos.Botao(m);
            if (botao is null || Baloes.Conteudo(botao) is not { } dica ||
                dica.Titulo != (Modulos.TemAtalho(m) ? Modulos.Dica(m) : Modulos.Rotulo(m)) ||
                string.IsNullOrWhiteSpace(dica.Descricao) || ToolTipService.GetToolTip(botao) is not null)
                throw new InvalidOperationException($"Balão de {m} ausente, incompleto ou duplicado.");
        }
    }
}

public sealed partial class PaginaAjustes
{
    internal async Task ConferirEdicaoDaLeiAsync(TextBox titulo, ComboBox esfera)
    {
        var gravados = new List<string>();
        TituloEditado = (_, texto) => { gravados.Add(texto); return Task.FromResult<string?>(null); };
        titulo.Text = "Lei B";
        await AplicarTituloAsync(titulo);
        await AplicarTituloAsync(titulo);
        titulo.Text = "Lei A";
        await AplicarTituloAsync(titulo);
        if (!gravados.SequenceEqual(["Lei B", "Lei A"]))
            throw new InvalidOperationException("A confirmação repetida ou a volta ao título original falhou.");
        EsferaEscolhida = (_, _) => Task.FromResult(false);
        esfera.SelectedIndex = IndiceDaEsfera(Esfera.Municipal);
        if (esfera.SelectedIndex != IndiceDaEsfera(Esfera.Federal))
            throw new InvalidOperationException("A lista manteve uma esfera recusada pelo acervo.");
    }
}
