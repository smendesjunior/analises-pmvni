using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    static readonly Lazy<string> PonteRx = new(() =>
    {
        using var fluxo = typeof(MainWindow).Assembly.GetManifestResourceStream("Pmvni.App.barra-rx.js")!;
        using var leitor = new StreamReader(fluxo);
        return "(" + leitor.ReadToEnd() + "\n)";
    });
    bool lendoRx, opcoesRx, painelRxAberto;
    int sequenciaRx;

    void RegistrarBarraRx()
    {
        Faixa.AcaoRx += (acao, botao) => Soltar(() => ComandoRxAsync(acao, botao));
        // A página só recebe Escape e cliques dentro do WebView. Complete a dispensa no XAML.
        Raiz.PreviewKeyDown += (_, e) =>
        {
            if (!painelRxAberto || e.Key != Windows.System.VirtualKey.Escape) return;
            e.Handled = true;
            FecharPainelRx();
        };
        Raiz.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (!painelRxAberto || e.OriginalSource is not DependencyObject origem) return;
            if (DentroDe(origem, Faixa.ControlesRx) || (webWhatsApp is { } web && DentroDe(origem, web))) return;
            FecharPainelRx();
        }), handledEventsToo: true);
        // Os botões ficam à direita e mudam de tamanho com a largura. O centro anterior perde a validade.
        Faixa.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width != e.PreviousSize.Width) FecharPainelRx();
        };
    }

    void FecharPainelRx()
    {
        if (painelRxAberto) Soltar(() => ComandoRxAsync("fechar", null));
    }

    async Task AtualizarRxAsync()
    {
        if (lendoRx || fechada || moduloAtual != Modulo.WhatsApp) return;
        lendoRx = true;
        try { await ComandoRxAsync("estado", null); }
        finally { lendoRx = false; }
    }

    // A ponte dá acesso só aos controles da extensão. O conteúdo da conversa não passa pela faixa.
    async Task ComandoRxAsync(string acao, Button? botao)
    {
        if (acao is "fechar" or "opcoes") painelRxAberto = false;
        if (fechada || NucleoWhatsApp is not { } core || !PendenciasWhatsApp.EhWhatsApp(core.Source)) return;
        // Escape também deve valer enquanto o primeiro clique espera a resposta do WebView.
        if (acao is "atendente" or "atalhos") painelRxAberto = true;
        var pagina = navegacaoWhatsApp;
        var chamada = ++sequenciaRx;
        try
        {
            var centro = .5;
            if (botao is { IsLoaded: true } && webWhatsApp is { ActualWidth: > 0 } web)
            {
                var ponto = botao.TransformToVisual(web).TransformPoint(new Windows.Foundation.Point(botao.ActualWidth / 2, 0));
                centro = Math.Clamp(ponto.X / web.ActualWidth, 0, 1);
            }
            var comando = acao == "opcoes" ? "fechar" : acao;
            var retorno = await core.ExecuteScriptAsync(PonteRx.Value + "(" + JsonSerializer.Serialize(comando) + "," +
                JsonSerializer.Serialize(centro) + ")");
            if (fechada || pagina != navegacaoWhatsApp || NucleoWhatsApp != core || !PendenciasWhatsApp.EhWhatsApp(core.Source)) return;
            if (acao == "opcoes") { await ConfigurarRxAsync(core); return; }
            if (chamada != sequenciaRx || acao == "fechar") return;
            using var doc = JsonDocument.Parse(retorno);
            var rx = doc.RootElement;
            if (rx.ValueKind != JsonValueKind.Object || !rx.TryGetProperty("presente", out var existe) ||
                existe.ValueKind != JsonValueKind.True)
            {
                painelRxAberto = false;
                Faixa.EstadoRx(false);
                return;
            }
            painelRxAberto = rx.GetProperty("painel").GetString() is "atendente" or "atalhos";
            var nome = rx.GetProperty("nome").GetString()?.Trim() ?? "";
            Faixa.EstadoRx(true, rx.GetProperty("ativo").GetBoolean(), nome[..Math.Min(nome.Length, 160)]);
        }
        catch (Exception e)
        {
            if (fechada || pagina != navegacaoWhatsApp) return;
            RegistroErros.Gravar("whatsapp.rx.faixa", e);
            if (acao != "opcoes")
            {
                painelRxAberto = false;
                Faixa.EstadoRx(false);
                try { await core.ExecuteScriptAsync(PonteRx.Value + "('soltar',0)"); }
                catch (Exception) { /* página em navegação */ }
            }
            if (botao != null) AvisarWhatsApp(InfoBarSeverity.Warning, "RX Assistente", "Não foi possível abrir o controle. Atualize o WhatsApp e confira Extensões.");
        }
    }

    async Task ConfigurarRxAsync(CoreWebView2 principal, string? pagina = null)
    {
        if (opcoesRx || fechada) return;
        opcoesRx = true;
        WebView2? janela = null;
        try
        {
            var guardadas = LerExtensoesWhatsApp().Where(EhRxAssistente).Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var extensao = (await principal.Profile.GetBrowserExtensionsAsync()).FirstOrDefault(x =>
                x.IsEnabled && (EhRxAssistente(x.Id) || guardadas.Contains(x.Id)));
            if (fechada || moduloAtual != Modulo.WhatsApp) return;
            if (extensao == null)
            {
                AvisarWhatsApp(InfoBarSeverity.Warning, "RX Assistente", "Ative o RX Assistente em Extensões para editar as opções.");
                return;
            }
            var painel = new Grid();
            void Dimensionar(object? sender, SizeChangedEventArgs? args)
            {
                painel.Width = Math.Clamp(Raiz.ActualWidth - 120, 280, 880);
                painel.Height = Math.Clamp(Raiz.ActualHeight - 215, 180, 620);
            }
            Dimensionar(null, null);
            var web = janela = new WebView2();
            AutomationProperties.SetName(web, "Preferências do RX Assistente");
            painel.Children.Add(web);
            var dialogo = new ContentDialog
            {
                XamlRoot = Raiz.XamlRoot, Title = "RX Assistente", Content = painel, CloseButtonText = "Fechar",
            };
            dialogo.Resources["ContentDialogMaxWidth"] = 940d;
            var iniciado = false;
            web.Loaded += async (_, _) =>
            {
                if (iniciado) return;
                iniciado = true;
                try
                {
                    await web.EnsureCoreWebView2Async(await AmbienteWhatsApp());
                    if (fechada || !web.IsLoaded) return;
                    var core = web.CoreWebView2;
                    core.Settings.AreDevToolsEnabled = false;
                    core.NavigationStarting += (_, e) => e.Cancel = !Uri.TryCreate(e.Uri, UriKind.Absolute, out var destino) ||
                        destino.Scheme != "chrome-extension" || destino.Host != extensao.Id ||
                        destino.AbsolutePath is not ("/options.html" or "/login.html");
                    core.NewWindowRequested += (_, e) => e.Handled = true;
                    core.NavigationCompleted += (_, e) =>
                    {
                        if (!e.IsSuccess && web.IsLoaded && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                            dialogo.Content = new TextBlock { Text = "Não foi possível carregar as opções desta versão do RX Assistente.", TextWrapping = TextWrapping.Wrap };
                    };
                    await AplicarTemaWhatsAppAsync(core);
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(ScriptTemaWhatsApp());
                    var caminho = pagina == "/login.html" ? "/login.html" : "/options.html";
                    if (!fechada && web.IsLoaded) core.Navigate($"chrome-extension://{extensao.Id}{caminho}");
                }
                catch (Exception e)
                {
                    if (fechada || !web.IsLoaded) return;
                    RegistroErros.Gravar("whatsapp.rx.opcoes", e);
                    dialogo.Content = new TextBlock { Text = "As configurações do RX Assistente não abriram. Confira a extensão instalada.", TextWrapping = TextWrapping.Wrap };
                }
            };
            Raiz.SizeChanged += Dimensionar;
            try { await filaDialogos.MostrarAsync(dialogo); }
            finally { Raiz.SizeChanged -= Dimensionar; }
        }
        finally
        {
            opcoesRx = false;
            janela?.Close();
        }
        await AtualizarRxAsync();
    }
}
