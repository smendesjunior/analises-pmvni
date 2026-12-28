using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;

namespace Pmvni.App;

/// <summary>Uma extensão do WhatsApp guardada em <c>&lt;dados&gt;\WhatsApp\extensoes.json</c>: o id que o WebView2 deu a ela, o nome do
/// manifesto, a pasta descompactada de onde foi instalada e se está ligada.</summary>
internal sealed record ExtensaoWhatsApp(string Id, string Nome, string Pasta, bool Ligada);

/// <summary>Uma extensão instalada no Chrome ou no Edge do usuário, oferecida em "Importar do Chrome/Edge…".</summary>
internal sealed record ExtensaoDoNavegador(string Navegador, string Id, string Nome, string Versao, string Pasta);

/// <summary>WhatsApp Web (2026-12-11): módulo do trilho com um navegador próprio (WebView2), criado ao abrir o Editor se já houver perfil e mantido enquanto o
/// app está aberto. O perfil é separado do perfil dos sistemas da Prefeitura:
/// o login pelo código QR permanece entre as sessões e as extensões instaladas aqui valem só no WhatsApp.
/// Extensões do Chrome: a Chrome Web Store não instala num navegador embutido; o app instala a pasta de uma extensão descompactada (com
/// manifest.json) ou copia uma já instalada no Chrome/Edge do usuário para <c>&lt;dados&gt;\WhatsApp\Extensoes</c> e instala a cópia (a pasta
/// do navegador some quando ele atualiza a extensão). O que foi instalado fica em <c>extensoes.json</c> e é reinstalado ao abrir, se o
/// perfil o perdeu.</summary>
public sealed partial class MainWindow
{
    static Task<CoreWebView2Environment>? ambienteWhatsApp;
    WebView2? webWhatsApp;
    Task? iniciandoWhatsApp;
    InfoBar? avisoWhatsApp;
    readonly PendenciasWhatsApp pendenciasWhatsApp = new();
    readonly AvisosWhatsApp avisosWhatsApp = new();
    readonly DispatcherTimer relogioWhatsApp = new() { Interval = TimeSpan.FromSeconds(4) };
    bool lendoSeloWhatsApp;
    int navegacaoWhatsApp;
    readonly DispatcherTimer esperaAvisoWhatsApp = new() { Interval = TimeSpan.FromSeconds(2) };
    CoreWebView2Notification? ultimoAvisoWhatsApp;
    uint? idAvisoWhatsApp;
    string? chaveDoAvisoWhatsApp;
    long? ultimoAvisoPorContagem;
    long? ultimaChegadaWhatsApp;

    static string EnderecoWhatsApp => Modulos.Endereco(Modulo.WhatsApp);
    static string PastaWhatsApp => Path.Combine(PastaDados.Raiz, "WhatsApp");
    static string ArquivoExtensoesWhatsApp => Path.Combine(PastaWhatsApp, "extensoes.json");
    static string PastaCopiasWhatsApp => Path.Combine(PastaWhatsApp, "Extensoes");
    const string IdRxAssistente = "dhkemlpgbbicbooajgkiekdmmgbbmcdo";
    const string VersaoRxAssistente = "1.0.205";
    static string PastaRxIncluida => Path.Combine(PastaCopiasWhatsApp, "RXAssistente-" + VersaoRxAssistente);
    static string RxRemovida => Path.Combine(PastaWhatsApp, "rx-assistente.removida");
    static bool EhRxAssistente(string id) => string.Equals(id, IdRxAssistente, StringComparison.OrdinalIgnoreCase);
    static bool EhRxAssistente(ExtensaoWhatsApp ext) =>
        CopiaExtensaoWhatsApp.Identificar(ext.Id, ext.Pasta, IdRxAssistente, PastaCopiasWhatsApp);

    const string AjudaExtensoesWhatsApp =
        "O RX Assistente vem com o Editor e pode ser desligado, removido ou reinstalado aqui. As extensões valem só no WhatsApp deste app. Use \"Adicionar extensão…\" " +
        "com a pasta de uma extensão descompactada (a que contém o manifest.json) ou \"Importar do Chrome/Edge…\" para copiar uma que já " +
        "está instalada no seu navegador. Extensões que dependem do botão na barra do navegador podem não funcionar por completo.";

    CoreWebView2? NucleoWhatsApp => webWhatsApp?.CoreWebView2;

    /// <summary>A página e as opções do RX precisam do mesmo perfil. Preserve a vinculação anterior.</summary>
    static async Task IniciarWebViewWhatsAppAsync(WebView2 web)
    {
        var perfil = PastaDados.PerfisWeb.WhatsApp;
        if (ambienteWhatsApp is { IsFaulted: true } or { IsCanceled: true }) ambienteWhatsApp = null;   // falhou: a próxima visita tenta de novo
        var ambiente = await (ambienteWhatsApp ??= perfil.Nome is not null ? PaginaSites.Ambiente() :
            CoreWebView2Environment.CreateWithOptionsAsync(string.Empty, perfil.Pasta,
                new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true }).AsTask());
        await web.EnsureCoreWebView2Async(ambiente, perfil.Opcoes(ambiente));
    }

    void RegistrarComandosWhatsApp()
    {
        RegistrarBarraRx();
        relogioWhatsApp.Tick += async (_, _) => await AtualizarSeloWhatsAppAsync();
        esperaAvisoWhatsApp.Tick += (_, _) =>
        {
            esperaAvisoWhatsApp.Stop();
            if (!fechada && !WhatsAppEmFoco && pendenciasWhatsApp.Total > 0)
            {
                var resumo = AvisoDoSistema.WhatsApp(null, null, pendenciasWhatsApp.Total, false);
                if (EnviarAvisoWhatsApp(resumo) is > 0 and var id)
                {
                    EncerrarAvisoWhatsApp(substituto: id);
                    idAvisoWhatsApp = id;
                    ultimoAvisoPorContagem = Environment.TickCount64;
                }
            }
        };
        Raiz.ActualThemeChanged += async (_, _) =>
        {
            if (!fechada && NucleoWhatsApp is { } core) await AplicarTemaWhatsAppAsync(core);
        };
        manipuladores[ComandosApp.WhatsAppVoltar] = () => { if (NucleoWhatsApp is { CanGoBack: true } c) c.GoBack(); return Task.CompletedTask; };
        manipuladores[ComandosApp.WhatsAppAvancar] = () => { if (NucleoWhatsApp is { CanGoForward: true } c) c.GoForward(); return Task.CompletedTask; };
        manipuladores[ComandosApp.WhatsAppAtualizar] = () =>
        {
            if (NucleoWhatsApp is not { } core) return EntrarNoWhatsAppAsync();
            core.Reload();
            return Task.CompletedTask;
        };
        manipuladores[ComandosApp.WhatsAppInicio] = () => { NucleoWhatsApp?.Navigate(EnderecoWhatsApp); return Task.CompletedTask; };
        manipuladores[ComandosApp.WhatsAppNavegador] = () => AbrirPaginaNoNavegadorAsync(EnderecoWhatsApp, Modulo.WhatsApp);
        manipuladores[ComandosApp.WhatsAppExtensaoAdicionar] = AdicionarExtensaoWhatsAppAsync;
        manipuladores[ComandosApp.WhatsAppExtensaoImportar] = ImportarExtensaoWhatsAppAsync;
        manipuladores[ComandosApp.WhatsAppExtensoes] = GerenciarExtensoesWhatsAppAsync;
    }

    void HabilitarFaixaWhatsApp(bool permitirNovaTentativa = false)
    {
        if (fechada || moduloAtual != Modulo.WhatsApp) return;
        var core = NucleoWhatsApp;
        var pronto = core is not null;
        Faixa.Habilitar(ComandosApp.WhatsAppVoltar, core?.CanGoBack == true);
        Faixa.Habilitar(ComandosApp.WhatsAppAvancar, core?.CanGoForward == true);
        Faixa.Habilitar(ComandosApp.WhatsAppAtualizar, pronto || permitirNovaTentativa);
        Faixa.Habilitar(ComandosApp.WhatsAppInicio, pronto);
        Faixa.Habilitar(ComandosApp.WhatsAppNavegador, Pmvni.Revisao.TravaDeProgramas.Permitidos is null);
        Faixa.Habilitar(ComandosApp.WhatsAppExtensaoAdicionar, pronto);
        Faixa.Habilitar(ComandosApp.WhatsAppExtensaoImportar, pronto);
        Faixa.Habilitar(ComandosApp.WhatsAppExtensoes, pronto);
    }

    /// <summary>Ao entrar no módulo: cria o navegador na primeira vez (uma criação em curso é reaproveitada; uma que falhou é refeita).</summary>
    async Task EntrarNoWhatsAppAsync()
    {
        HabilitarFaixaWhatsApp();
        // Como nos sistemas da Prefeitura: no roteiro (programas travados) nenhum site é aberto.
        if (fechada || Autoteste.Ativo || Argumentos.Atual.Captura is not null || Pmvni.Revisao.TravaDeProgramas.Permitidos is not null) return;
        if (NucleoWhatsApp is not null) { await AtualizarRxAsync(); return; }
        try
        {
            await (iniciandoWhatsApp ??= PrepararWhatsAppAsync());
            if (!fechada && avisoWhatsApp is { Severity: InfoBarSeverity.Error, Title: "O WhatsApp não abriu" } aviso)
                aviso.IsOpen = false;
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("whatsapp", e);
            AvisarWhatsApp(InfoBarSeverity.Error, "O WhatsApp não abriu", $"{e.Message} Use Atualizar para tentar novamente.");
        }
        finally
        {
            iniciandoWhatsApp = null;
            HabilitarFaixaWhatsApp(permitirNovaTentativa: true);
        }
    }

    void MontarAreaWhatsApp()
    {
        if (avisoWhatsApp is not null) return;
        PaginaSites.MontarMoldura(AreaWhatsApp);
        avisoWhatsApp = new InfoBar
        {
            IsClosable = true, IsOpen = false, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12),
        };
        Canvas.SetZIndex(avisoWhatsApp, 11);
        AreaWhatsApp.Children.Add(avisoWhatsApp);
    }

    /// <summary>Os avisos do módulo aparecem sobre o site (o aviso comum da janela fica na página Relatórios, escondida aqui).</summary>
    void AvisarWhatsApp(InfoBarSeverity severidade, string titulo, string mensagem)
    {
        if (fechada) return;
        MontarAreaWhatsApp();
        var aviso = avisoWhatsApp!;
        aviso.ActionButton = null;
        aviso.Severity = severidade;
        aviso.Title = titulo;
        aviso.Message = mensagem;
        aviso.AbrirAviso();
    }

    async Task AplicarTemaWhatsAppAsync(CoreWebView2 core)
    {
        try
        {
            var escuro = Raiz.ActualTheme == ElementTheme.Dark;
            core.Profile.PreferredColorScheme = escuro ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
            // O perfil pode estar aberto há horas. Atualiza a mídia da página sem recarregar uma conversa.
            var recurso = new { name = "prefers-color-scheme", value = escuro ? "dark" : "light" };
            await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia",
                JsonSerializer.Serialize(new { features = new[] { recurso } }));
        }
        catch (Exception e) { if (!fechada) RegistroErros.Gravar("whatsapp.tema", e); }
    }

    // A cor dos painéis é uma preferência desta estação. Uma troca não recarrega o documento nem muda a conta.
    void ConfigurarVisualWhatsApp()
    {
        if (fechada || NucleoWhatsApp is not { } core) return;
        try
        {
            if (!PendenciasWhatsApp.EhWhatsApp(core.Source)) return;
            core.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                tipo = "pmvni-whatsapp-visual", integrado = ajustes.VisualWhatsApp
            }));
        }
        catch (Exception e) { if (!fechada) RegistroErros.Gravar("whatsapp.visual", e); }
    }

    static string ScriptTemaWhatsApp()
    {
        using var recurso = typeof(MainWindow).Assembly.GetManifestResourceStream("Pmvni.App.tema-whatsapp.css")!;
        using var leitor = new StreamReader(recurso);
        return $$"""
            (() => {
              if (window !== window.top) return;
              const rx = location.protocol === "chrome-extension:" && location.hostname === "{{IdRxAssistente}}";
              if (!rx && location.origin !== "https://web.whatsapp.com") return;
              const modo = matchMedia("(prefers-color-scheme: dark)");
              const folha = new CSSStyleSheet();
              folha.replaceSync({{JsonSerializer.Serialize(leitor.ReadToEnd())}});
              document.adoptedStyleSheets = [...document.adoptedStyleSheets, folha];
              let integrado = false;
              // O script da extensão roda isolado. Apenas o sinal fixo de erro cruza a ponte.
              if (!rx) document.addEventListener("pmvni-rx-erro", evento => {
                evento.preventDefault();
                window.chrome?.webview?.postMessage?.("pmvni-rx-erro");
              });
              if (!rx) window.chrome?.webview?.addEventListener("message", ({data}) => {
                if (data?.tipo !== "pmvni-whatsapp-visual" || typeof data.integrado !== "boolean") return;
                integrado = data.integrado;
                document.documentElement?.classList.toggle("pmvni-wa-fluent", integrado);
              });
              function aplicar() {
                const raiz = document.documentElement;
                if (!raiz) return;
                raiz.classList.toggle("pmvni-rx", rx);
                raiz.style.colorScheme = modo.matches ? "dark" : "light";
                if (rx) return;
                raiz.classList.toggle("pmvni-wa-fluent", integrado);
                // Apenas a aparência desta visualização. Mantém intactas as preferências da conta.
                for (const el of [raiz, document.body]) {
                  if (!el) continue;
                  el.classList.toggle("dark", modo.matches);
                  if (modo.matches && el.classList.contains("light")) el.classList.remove("light");
                  const tema = modo.matches ? "dark" : "light";
                  if (["dark", "light"].includes(el.dataset.theme) && el.dataset.theme !== tema)
                    el.dataset.theme = tema;
                }
              }
              modo.addEventListener("change", aplicar);
              aplicar();
              document.addEventListener("DOMContentLoaded", () => {
                aplicar();
                if (!rx) {
                  const observar = new MutationObserver(aplicar);
                  for (const el of [document.documentElement, document.body])
                    if (el) observar.observe(el, {attributes:true,attributeFilter:["class", "data-theme"]});
                }
              }, {once:true});
            })();
            """;
    }

    async Task PrepararWhatsAppAsync()
    {
        MontarAreaWhatsApp();
        var web = new WebView2 { AllowDrop = true };
        AutomationProperties.SetName(web, "WhatsApp Web");
        PaginaSites.EncaixarNaMoldura(AreaWhatsApp, web);
        try
        {
            // O perfil mantém as extensões após a atualização do Editor. Corrija a cópia incluída
            // antes de iniciar o navegador, sem reinstalar, reativar ou mudar a versão importada.
            await Task.Run(AtualizarScriptRxIncluido);
            if (fechada) { web.Close(); return; }
            await IniciarWebViewWhatsAppAsync(web);
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            if (Autoteste.Ativo) PaginaDeTesteRx(core);
            // O agente de usuário fica o padrão do WebView2 (Edge atual), que o WhatsApp Web aceita.
            await AplicarTemaWhatsAppAsync(core);
            await core.AddScriptToExecuteOnDocumentCreatedAsync(ScriptTemaWhatsApp());
            using (var fluxo = typeof(MainWindow).Assembly.GetManifestResourceStream("Pmvni.App.avisos-whatsapp.js")!)
            using (var leitor = new StreamReader(fluxo))
                await core.AddScriptToExecuteOnDocumentCreatedAsync(leitor.ReadToEnd());
            await RestaurarExtensoesWhatsAppAsync(core.Profile);
            await InstalarRxIncluidaAsync(core.Profile);
            core.PermissionRequested += AoPedirPermissaoWhatsApp;
            core.WebMessageReceived += (_, e) =>
            {
                if (fechada || NucleoWhatsApp != core || !PendenciasWhatsApp.EhWhatsApp(e.Source) ||
                    !PendenciasWhatsApp.EhWhatsApp(core.Source)) return;
                var json = e.WebMessageAsJson;
                if (json == "\"pmvni-rx-erro\"") RegistroErros.Aviso("rx.comando");
                else if (json == "\"pmvni-rx-alterado\"")
                {
                    if (moduloAtual == Modulo.WhatsApp) Soltar(AtualizarRxAsync);
                }
                else if (relogioWhatsApp.IsEnabled && ChegadaWhatsApp.DaPagina(json, MostrarPreviaWhatsApp) is { } chegada)
                {
                    if (chegada.Pronta)
                    {
                        pendenciasWhatsApp.PaginaPronta(Environment.TickCount64);
                        AjustarIntervaloWhatsApp();
                        esperaAvisoWhatsApp.Stop();
                        return;
                    }
                    esperaAvisoWhatsApp.Stop();
                    pendenciasWhatsApp.RegistrarOcorrencia(Environment.TickCount64);
                    if (!chegada.Silenciada && !WhatsAppEmFoco) EntregarAvisoWhatsApp(chegada);
                }
            };
            var navegacao = new NavegacaoSite();
            core.NavigationStarting += (_, e) =>
            {
                navegacao.Iniciar(e.NavigationId);
                LimparPendenciasWhatsApp();
            };
            core.DocumentTitleChanged += async (_, _) =>
            {
                if (fechada || !relogioWhatsApp.IsEnabled || NucleoWhatsApp != core || !PendenciasWhatsApp.EhWhatsApp(core.Source)) return;
                // Em segundo plano o JavaScript pode demorar. O título chega pelo
                // WebView mesmo se uma leitura anterior da lista ainda estiver pendente.
                var titulo = core.DocumentTitle;
                if (PendenciasWhatsApp.LerTotal(titulo) is > 0)
                    AplicarContagemWhatsApp(titulo, null, 0);
                await AtualizarSeloWhatsAppAsync();
            };
            try
            {
                core.NotificationReceived += AoReceberAvisoWhatsApp;
                await core.Profile.SetPermissionStateAsync(CoreWebView2PermissionKind.Notifications,
                    EnderecoWhatsApp, CoreWebView2PermissionState.Allow);
            }
            catch (Exception e) { RegistroErros.Gravar("whatsapp.notificacoes", e); }
            // Links das conversas e janelas novas: abrem no navegador do Windows; o WhatsApp continua na página dele.
            core.NewWindowRequested += async (_, e) =>
            {
                e.Handled = true;
                await AbrirPaginaNoNavegadorAsync(e.Uri, Modulo.WhatsApp);
            };
            core.HistoryChanged += (_, _) => HabilitarFaixaWhatsApp();
            core.NavigationCompleted += (_, e) =>
            {
                // Um redirecionamento ou uma nova carga pode terminar antes da anterior.
                // Só a navegação atual pode retirar o aviso de erro ou reativar as notificações.
                if (fechada || !navegacao.Concluir(e.NavigationId, null, e.IsSuccess)) return;
                if (e.IsSuccess && PendenciasWhatsApp.EhWhatsApp(core.Source))
                {
                    relogioWhatsApp.Start();
                    ConfigurarVisualWhatsApp();
                    ConfigurarAvisosWhatsApp();
                    Soltar(AtualizarSeloWhatsAppAsync);
                }
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    AvisarWhatsApp(InfoBarSeverity.Warning, "A página não abriu",
                        $"{EnderecoWhatsApp} não respondeu ({e.WebErrorStatus}). Confira a conexão e use Atualizar.");
                else if (avisoWhatsApp is { Severity: InfoBarSeverity.Warning, Title: "A página não abriu" } aviso) aviso.IsOpen = false;
                HabilitarFaixaWhatsApp();
            };
            if (fechada) { web.Close(); return; }
            webWhatsApp = web;
            AtualizarMemoriaWeb();
            await AplicarTemaWhatsAppAsync(core);
            if (fechada) return;
            core.Navigate(EnderecoWhatsApp);
        }
        catch
        {
            PaginaSites.RetirarDaMoldura(AreaWhatsApp, web);
            try { web.Close(); } catch (Exception) { }
            if (webWhatsApp == web) webWhatsApp = null;
            throw;
        }
    }

    /// <summary>Notificações, microfone, câmera e leitura da área de transferência: liberados para o WhatsApp Web (mensagens de voz, chamadas
    /// e colar imagens), sem a pergunta do navegador. Pedidos de outros endereços seguem o padrão do WebView2 (perguntar).</summary>
    static void AoPedirPermissaoWhatsApp(CoreWebView2 sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        if (!PendenciasWhatsApp.EhWhatsApp(e.Uri)) return;
        if (e.PermissionKind is CoreWebView2PermissionKind.Notifications or CoreWebView2PermissionKind.Microphone
            or CoreWebView2PermissionKind.Camera or CoreWebView2PermissionKind.ClipboardRead)
        {
            e.State = CoreWebView2PermissionState.Allow;
            e.Handled = true;
        }
    }

    bool WhatsAppEmFoco => !fechada && janelaAtiva && moduloAtual == Modulo.WhatsApp && JanelaDesenhada();
    bool MostrarPreviaWhatsApp => ajustes.PreviaWhatsApp && !ajustes.SomenteLeitura;

    // Título e avisos continuam chegando por evento. Com o observador da página ativo,
    // a varredura da lista oculta é apenas uma conferência periódica.
    void AjustarIntervaloWhatsApp()
    {
        var oculto = moduloAtual != Modulo.WhatsApp || !JanelaDesenhada();
        var intervalo = TimeSpan.FromSeconds(oculto && pendenciasWhatsApp.RecebeAvisosDaPagina ? 30 : 4);
        if (relogioWhatsApp.Interval != intervalo) relogioWhatsApp.Interval = intervalo;
    }

    void ConfigurarAvisosWhatsApp()
    {
        if (moduloAtual == Modulo.WhatsApp) FecharAvisoInternoWhatsApp();
        if (fechada || !relogioWhatsApp.IsEnabled || NucleoWhatsApp is not { } core) return;
        if (WhatsAppEmFoco) esperaAvisoWhatsApp.Stop();
        try
        {
            if (!PendenciasWhatsApp.EhWhatsApp(core.Source)) return;
            core.PostWebMessageAsJson(JsonSerializer.Serialize(new
            {
                tipo = "pmvni-whatsapp-config", previa = MostrarPreviaWhatsApp, foco = WhatsAppEmFoco
            }));
        }
        catch (Exception e) { GravarErroDeSelo("whatsapp.avisos.configurar", e); }
    }

    void LimparPendenciasWhatsApp()
    {
        navegacaoWhatsApp++;
        if (!fechada) Faixa.EstadoRx(false);
        relogioWhatsApp.Stop();
        esperaAvisoWhatsApp.Stop();
        EncerrarAvisoWhatsApp();
        FecharAvisoInternoWhatsApp();
        avisosWhatsApp.Reiniciar();
        ultimaChegadaWhatsApp = null;
        pendenciasWhatsApp.Reiniciar(Environment.TickCount64);
        if (!fechada) AjustarIntervaloWhatsApp();
        if (!fechada) TrilhoModulos.DefinirSelo(Modulo.WhatsApp, null, null);
    }

    async Task AtualizarSeloWhatsAppAsync()
    {
        if (fechada || lendoSeloWhatsApp || !relogioWhatsApp.IsEnabled || NucleoWhatsApp is not { } core) return;
        var pagina = navegacaoWhatsApp;
        lendoSeloWhatsApp = true;
        try
        {
            if (!PendenciasWhatsApp.EhWhatsApp(core.Source)) return;
            if (moduloAtual == Modulo.WhatsApp) await AtualizarRxAsync();
            if (fechada || pagina != navegacaoWhatsApp || !PendenciasWhatsApp.EhWhatsApp(core.Source)) return;
            var leitura = await core.ExecuteScriptAsync(PendenciasWhatsApp.LerPagina);
            if (fechada || pagina != navegacaoWhatsApp || !PendenciasWhatsApp.EhWhatsApp(core.Source)) return;
            using var json = JsonDocument.Parse(leitura);
            var dados = json.RootElement;
            int? geral = null;
            int visiveis = 0;
            if (dados.ValueKind == JsonValueKind.Object)
            {
                geral = dados.GetProperty("geral").GetInt32();
                visiveis = dados.GetProperty("visiveis").GetInt32();
            }
            AplicarContagemWhatsApp(core.DocumentTitle, geral, visiveis);
        }
        catch (Exception e)
        {
            if (!fechada && pagina == navegacaoWhatsApp) GravarErroDeSelo("whatsapp.contagem", e);
        }
        finally { lendoSeloWhatsApp = false; }
    }

    void AplicarContagemWhatsApp(string titulo, int? geral, int visiveis)
    {
        var aumentou = pendenciasWhatsApp.Atualizar(titulo, Environment.TickCount64, geral, visiveis);
        var total = pendenciasWhatsApp.Total;
        TrilhoModulos.DefinirSelo(Modulo.WhatsApp, total, total is { } n ? SeloDePendentes.NaoLidas(n) : null);
        // A lista e a conversa aberta podem receber o texto antes da atualização do contador.
        if (total == 0 && (ultimaChegadaWhatsApp is not { } t || Environment.TickCount64 - t >= 6000)) EncerrarAvisoWhatsApp();
        if (total is null or 0 || WhatsAppEmFoco) esperaAvisoWhatsApp.Stop();
        else if (aumentou && !esperaAvisoWhatsApp.IsEnabled) esperaAvisoWhatsApp.Start();
    }

    void AoReceberAvisoWhatsApp(CoreWebView2 sender, CoreWebView2NotificationReceivedEventArgs e)
    {
        if (fechada || NucleoWhatsApp != sender || !PendenciasWhatsApp.EhWhatsApp(e.SenderOrigin)) return;
        esperaAvisoWhatsApp.Stop();
        pendenciasWhatsApp.RegistrarOcorrencia(Environment.TickCount64);
        try
        {
            if (WhatsAppEmFoco) { e.Handled = true; return; }
            var exibir = MostrarPreviaWhatsApp;
            if (!exibir) e.Handled = true;
            var aviso = e.Notification;
            var chegada = ChegadaWhatsApp.Criar(aviso.Tag + "|" + aviso.Timestamp.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                exibir ? aviso.Title : null, exibir ? aviso.Body : null, exibir ? aviso.IconUri : null, exibir);
            var entregue = EntregarAvisoWhatsApp(chegada, aviso);
            if (entregue is null && !e.Handled && !AvisoInternoWhatsApp.IsOpen) return; // Sem suporte no Windows, preserve o aviso autorizado do navegador.
            e.Handled = true;
            // ReportClosed e ReportClicked só são válidos após ReportShown.
            if (entregue != true || aviso == ultimoAvisoWhatsApp) return;
            aviso.ReportShown();
            ultimoAvisoWhatsApp = aviso;
            aviso.CloseRequested += AoFecharAvisoWhatsApp;
        }
        catch (Exception erro) { RegistroErros.Gravar("whatsapp.aviso.exibir", erro); }
    }

    // true permite vincular o clique ao aviso nativo. false indica repetição e null, indisponibilidade.
    bool? EntregarAvisoWhatsApp(ChegadaWhatsApp chegada, CoreWebView2Notification? nativo = null)
    {
        var agora = Environment.TickCount64;
        var acao = avisosWhatsApp.Receber(chegada, nativo != null, agora);
        if (acao == AcaoAvisoWhatsApp.Repetido) return false;
        if (acao == AcaoAvisoWhatsApp.Vincular) return idAvisoWhatsApp != null && ultimoAvisoWhatsApp == null;
        var completar = acao == AcaoAvisoWhatsApp.Completar;
        if (completar && idAvisoWhatsApp == null) return false;
        var silenciosa = completar || nativo?.IsSilent == true || (ultimoAvisoPorContagem is { } t && agora - t < 8000);
        var mensagem = AvisoDoSistema.WhatsApp(chegada.Nome, chegada.Texto, pendenciasWhatsApp.Total, MostrarPreviaWhatsApp);
        var chave = completar ? chaveDoAvisoWhatsApp : Guid.NewGuid().ToString("N");
        var id = EnviarAvisoWhatsApp(mensagem, silenciosa, chave, chegada.Id, MostrarPreviaWhatsApp ? chegada.Foto : null);
        if (id == null) return null;
        if (id == 0) return false;
        // Uma miniatura que chegou depois do aviso substitui o mesmo cartão mantendo a ação original.
        if (!completar) EncerrarAvisoWhatsApp(substituto: id);
        idAvisoWhatsApp = id;
        chaveDoAvisoWhatsApp = chave;
        ultimaChegadaWhatsApp = agora;
        return true;
    }

    void AoFecharAvisoWhatsApp(CoreWebView2Notification sender, object args)
    {
        if (sender == ultimoAvisoWhatsApp) EncerrarAvisoWhatsApp();
    }

    void EncerrarAvisoWhatsApp(bool clicado = false, uint? substituto = null)
    {
        if (idAvisoWhatsApp is { } id && substituto != id) _ = NotificacoesWindows.RemoverAsync(id);
        idAvisoWhatsApp = null;
        chaveDoAvisoWhatsApp = null;
        ultimoAvisoPorContagem = null;
        if (ultimoAvisoWhatsApp is not { } aviso) return;
        ultimoAvisoWhatsApp = null;
        try
        {
            aviso.CloseRequested -= AoFecharAvisoWhatsApp;
            // O WebView2 encerra o aviso ao receber o clique. ReportClosed só vale para dispensa.
            if (clicado) aviso.ReportClicked();
            else aviso.ReportClosed();
        }
        catch (Exception e) { RegistroErros.Gravar("whatsapp.aviso.fechar", e); }
    }

    void FecharWhatsApp()
    {
        LimparPendenciasWhatsApp();
        try { webWhatsApp?.Close(); } catch (Exception) { }
        webWhatsApp = null;
    }

    // ---------- extensões ----------

    static List<ExtensaoWhatsApp> LerExtensoesWhatsApp(bool exigirLeitura = false)
    {
        try
        {
            if (!File.Exists(ArquivoExtensoesWhatsApp)) return [];
            return JsonSerializer.Deserialize<List<ExtensaoWhatsApp>>(File.ReadAllText(ArquivoExtensoesWhatsApp))?
                .Where(x => x?.Id is not null && x.Pasta is not null).ToList() ?? [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            RegistroErros.Gravar("whatsapp.extensoes.ler", e);
            if (exigirLeitura) throw;
            return [];
        }
    }

    static void GravarExtensoesWhatsApp(List<ExtensaoWhatsApp> lista, bool exigirGravacao = false)
    {
        try
        {
            Directory.CreateDirectory(PastaWhatsApp);
            var temporario = ArquivoExtensoesWhatsApp + ".tmp";
            File.WriteAllText(temporario, JsonSerializer.Serialize(lista, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporario, ArquivoExtensoesWhatsApp, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            RegistroErros.Gravar("whatsapp.extensoes.gravar", e);
            if (exigirGravacao) throw;
        }
    }

    static void AtualizarScriptRxIncluido()
    {
        if (File.Exists(RxRemovida) || !Directory.Exists(PastaRxIncluida) ||
            !LerExtensoesWhatsApp().Any(g => string.Equals(g.Pasta, PastaRxIncluida, StringComparison.OrdinalIgnoreCase))) return;
        var destino = Path.Combine(PastaRxIncluida, "content.js");
        using var origem = typeof(MainWindow).Assembly.GetManifestResourceStream("Pmvni.App.RXAssistente.content.js")
            ?? throw new IOException("Script ausente do RX Assistente.");
        using var fluxo = new MemoryStream();
        origem.CopyTo(fluxo);
        var script = fluxo.ToArray();
        if (File.Exists(destino) && File.ReadAllBytes(destino).AsSpan().SequenceEqual(script)) return;
        var temporario = destino + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporario, script);
            File.Move(temporario, destino, overwrite: true);
        }
        finally { if (File.Exists(temporario)) File.Delete(temporario); }
    }

    // A cópia incluída tem pasta própria. O WebView2 mantém login e dados no perfil, fora desta pasta.
    static void ExtrairRxIncluida()
    {
        const string prefixo = "Pmvni.App.RXAssistente.";
        var assembly = typeof(MainWindow).Assembly;
        Directory.CreateDirectory(PastaRxIncluida);
        foreach (var recurso in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefixo, StringComparison.Ordinal)))
        {
            if (Autoteste.Ativo && recurso == prefixo + "background.js")
            {
                // No perfil descartável, a página de opções não deve consultar a conta Google.
                File.WriteAllText(Path.Combine(PastaRxIncluida, "background.js"),
                    "chrome.runtime.onMessage.addListener((msg, sender, reply) => reply({configured:true,connected:false}));");
                continue;
            }
            using var origem = assembly.GetManifestResourceStream(recurso) ?? throw new IOException("Recurso ausente do RX Assistente.");
            using var destino = File.Create(Path.Combine(PastaRxIncluida, recurso[prefixo.Length..]));
            origem.CopyTo(destino);
        }
        using var manifesto = ManifestoDaExtensao(PastaRxIncluida);
        if (manifesto is null || TextoDoManifesto(manifesto.RootElement, "version") != VersaoRxAssistente)
            throw new IOException("A versão do RX Assistente incluída no Editor é inválida.");
    }

    async Task<bool> InstalarRxIncluidaAsync(CoreWebView2Profile perfil, bool reinstalar = false)
    {
        try
        {
            if (!reinstalar && File.Exists(RxRemovida)) return false;
            var lista = LerExtensoesWhatsApp(exigirLeitura: true);
            if ((await perfil.GetBrowserExtensionsAsync()).Any(e => EhRxAssistente(e.Id))) return false;
            if (reinstalar) lista.RemoveAll(g => EhRxAssistente(g) && string.Equals(g.Pasta, PastaRxIncluida, StringComparison.OrdinalIgnoreCase));
            // Não substituir uma versão importada, inclusive quando a pasta dela estiver indisponível.
            if (lista.Any(EhRxAssistente))
            {
                if (reinstalar) throw new IOException("O Editor já tem uma versão do RX Assistente registrada. Verifique a pasta dessa versão.");
                return false;
            }
            await Task.Run(ExtrairRxIncluida);
            var rx = await perfil.AddBrowserExtensionAsync(PastaRxIncluida);
            lista.Add(new ExtensaoWhatsApp(rx.Id, rx.Name, PastaRxIncluida, rx.IsEnabled));
            GravarExtensoesWhatsApp(lista, exigirGravacao: true);
            if (reinstalar) File.Delete(RxRemovida);
            return true;
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("whatsapp.rx", e);
            AvisarWhatsApp(InfoBarSeverity.Warning, "O RX Assistente não pôde ser instalado", e.Message);
            return false;
        }
    }

    /// <summary>Ao abrir: o perfil guarda as extensões instaladas; a que ele perdeu (perfil apagado, pasta de dados nova) é instalada de
    /// novo da pasta guardada, e a que foi desligada continua desligada.</summary>
    async Task RestaurarExtensoesWhatsAppAsync(CoreWebView2Profile perfil)
    {
        try
        {
            var guardadas = LerExtensoesWhatsApp();
            if (guardadas.Count == 0) return;
            var instaladas = (await perfil.GetBrowserExtensionsAsync()).ToList();
            var mudou = false;
            for (var i = 0; i < guardadas.Count; i++)
            {
                var g = guardadas[i];
                try
                {
                    if (instaladas.FirstOrDefault(x => string.Equals(x.Id, g.Id, StringComparison.OrdinalIgnoreCase)) is { } ja)
                    {
                        if (EhRxAssistente(g) && !ja.IsEnabled && g.Ligada)
                        {
                            // A desativação no perfil também prevalece sobre um registro antigo.
                            guardadas[i] = g with { Ligada = false };
                            mudou = true;
                        }
                        else if (ja.IsEnabled != g.Ligada) await ja.EnableAsync(g.Ligada);
                        continue;
                    }
                    if (EhRxAssistente(g) && File.Exists(RxRemovida)) continue;
                    if (string.Equals(g.Pasta, PastaRxIncluida, StringComparison.OrdinalIgnoreCase)) await Task.Run(ExtrairRxIncluida);
                    if (!File.Exists(Path.Combine(g.Pasta, "manifest.json")))
                    {
                        if (EhRxAssistente(g)) throw new IOException("A pasta do RX Assistente importado não está disponível.");
                        continue;
                    }
                    var nova = await perfil.AddBrowserExtensionAsync(g.Pasta);
                    if (!g.Ligada) await nova.EnableAsync(false);
                    guardadas[i] = g with { Id = nova.Id };
                    mudou = true;
                }
                catch (Exception e)
                {
                    RegistroErros.Gravar("whatsapp.extensao." + g.Id, e);
                    if (EhRxAssistente(g)) AvisarWhatsApp(InfoBarSeverity.Warning, "O RX Assistente não pôde ser restaurado", e.Message);
                }
            }
            if (mudou) GravarExtensoesWhatsApp(guardadas);
        }
        catch (Exception e) { RegistroErros.Gravar("whatsapp.extensoes", e); }
    }

    static readonly JsonDocumentOptions LeituraDeManifesto = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    static JsonDocument? ManifestoDaExtensao(string pasta)
    {
        try { return JsonDocument.Parse(File.ReadAllText(Path.Combine(pasta, "manifest.json")), LeituraDeManifesto); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    static string? TextoDoManifesto(JsonElement objeto, params string[] caminho)
    {
        foreach (var parte in caminho)
            if (objeto.ValueKind != JsonValueKind.Object || !objeto.TryGetProperty(parte, out objeto)) return null;
        return objeto.ValueKind == JsonValueKind.String ? objeto.GetString() : null;
    }

    /// <summary>O nome da extensão pelo manifesto; um nome traduzido (<c>__MSG_chave__</c>) vem de <c>_locales</c>, em português se houver.</summary>
    static string? NomeDaExtensao(string pasta)
    {
        using var manifesto = ManifestoDaExtensao(pasta);
        if (manifesto is null || TextoDoManifesto(manifesto.RootElement, "name") is not { Length: > 0 } nome) return null;
        if (!nome.StartsWith("__MSG_", StringComparison.OrdinalIgnoreCase) || !nome.EndsWith("__", StringComparison.Ordinal) || nome.Length <= 8) return nome;
        var chave = nome[6..^2];
        foreach (var idioma in new[] { "pt_BR", "pt_PT", "pt", TextoDoManifesto(manifesto.RootElement, "default_locale"), "en", "en_US" })
        {
            if (string.IsNullOrEmpty(idioma)) continue;
            try
            {
                var arquivo = Path.Combine(pasta, "_locales", idioma, "messages.json");
                if (!File.Exists(arquivo)) continue;
                using var mensagens = JsonDocument.Parse(File.ReadAllText(arquivo), LeituraDeManifesto);
                if (mensagens.RootElement.ValueKind != JsonValueKind.Object) continue;
                foreach (var p in mensagens.RootElement.EnumerateObject())
                    if (string.Equals(p.Name, chave, StringComparison.OrdinalIgnoreCase) && TextoDoManifesto(p.Value, "message") is { Length: > 0 } traduzido)
                        return traduzido;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return nome;
    }

    /// <summary>A página de opções da extensão (ou a janelinha do botão dela), relativa à pasta; null se o manifesto não tem nenhuma.</summary>
    static string? PaginaDeOpcoesDaExtensao(string pasta)
    {
        using var manifesto = ManifestoDaExtensao(pasta);
        if (manifesto is null) return null;
        var raiz = manifesto.RootElement;
        var pagina = TextoDoManifesto(raiz, "options_ui", "page") ?? TextoDoManifesto(raiz, "options_page")
            ?? TextoDoManifesto(raiz, "action", "default_popup") ?? TextoDoManifesto(raiz, "browser_action", "default_popup");
        return string.IsNullOrWhiteSpace(pagina) ? null : pagina.TrimStart('/');
    }

    static bool DentroDasCopiasWhatsApp(string pasta) => CopiaExtensaoWhatsApp.DentroDasCopias(pasta, PastaCopiasWhatsApp);

    /// <summary>Instala a extensão da pasta no perfil do WhatsApp, guarda-a e recarrega a página. As guardadas que <paramref name="substitui"/>
    /// aponta (a mesma pasta, ou a versão anterior de uma importada) saem antes.</summary>
    async Task InstalarExtensaoWhatsAppAsync(string pasta, Func<ExtensaoWhatsApp, bool> substitui, string? copiarDe = null)
    {
        if (NucleoWhatsApp is not { } core) return;
        var guardadas = LerExtensoesWhatsApp(exigirLeitura: true);
        var antigas = guardadas.Where(substitui).ToList();
        var removeu = false;
        async Task LiberarAsync()
        {
            if (antigas.Count == 0) return;
            foreach (var instalada in await core.Profile.GetBrowserExtensionsAsync())
                if (antigas.Any(a => string.Equals(a.Id, instalada.Id, StringComparison.OrdinalIgnoreCase)))
                {
                    await instalada.RemoveAsync();
                    removeu = true;
                }
        }
        CoreWebView2BrowserExtension nova;
        try
        {
            if (copiarDe is null)
            {
                await LiberarAsync();
                nova = await core.Profile.AddBrowserExtensionAsync(pasta);
            }
            else nova = await CopiaExtensaoWhatsApp.InstalarAsync(copiarDe, pasta, LiberarAsync,
                async () => await core.Profile.AddBrowserExtensionAsync(pasta));
        }
        catch
        {
            // O registro anterior continua íntegro até a instalação da nova cópia.
            if (removeu) await RestaurarExtensoesWhatsAppAsync(core.Profile);
            throw;
        }
        var nome = NomeDaExtensao(pasta) ?? nova.Name;
        guardadas.RemoveAll(g => antigas.Contains(g) || string.Equals(g.Id, nova.Id, StringComparison.OrdinalIgnoreCase));
        var registro = new ExtensaoWhatsApp(nova.Id, nome, pasta, true);
        guardadas.Add(registro);
        try { GravarExtensoesWhatsApp(guardadas, exigirGravacao: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            core.Reload();
            AvisarWhatsApp(InfoBarSeverity.Warning, "Extensão instalada sem salvar a configuração",
                $"A instalação de {nome} pode não persistir na próxima abertura. {e.Message}");
            return;
        }
        if (EhRxAssistente(registro)) File.Delete(RxRemovida);
        foreach (var antiga in antigas)
            if (!string.Equals(antiga.Pasta, pasta, StringComparison.OrdinalIgnoreCase) && DentroDasCopiasWhatsApp(antiga.Pasta))
                try { Directory.Delete(antiga.Pasta, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        core.Reload();
        AvisarWhatsApp(InfoBarSeverity.Success, "Extensão adicionada", $"\"{nome}\" foi instalada e o WhatsApp foi recarregado.");
    }

    /// <summary>"Adicionar extensão…": a pasta de uma extensão descompactada (a que contém o manifest.json).</summary>
    async Task AdicionarExtensaoWhatsAppAsync()
    {
        if (NucleoWhatsApp is null) return;
        try
        {
            if (await Perguntas.Atual.EscolherPastaAsync() is not { Length: > 0 } pasta) return;
            if (!File.Exists(Path.Combine(pasta, "manifest.json")))
            {
                AvisarWhatsApp(InfoBarSeverity.Warning, "Esta pasta não é uma extensão",
                    "Escolha a pasta da extensão descompactada, a que contém o arquivo manifest.json. " +
                    "Para uma extensão da Chrome Web Store, instale-a no Chrome ou no Edge e use \"Importar do Chrome/Edge…\".");
                return;
            }
            await InstalarExtensaoWhatsAppAsync(pasta, g => string.Equals(g.Pasta, pasta, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("whatsapp.extensao.adicionar", e);
            AvisarWhatsApp(InfoBarSeverity.Error, "A extensão não foi instalada", e.Message);
        }
    }

    /// <summary>As extensões instaladas no Chrome e no Edge do usuário (todos os perfis), pela versão mais nova de cada uma; temas ficam de fora.</summary>
    static List<ExtensaoDoNavegador> ExtensoesDosNavegadores()
    {
        var achadas = new Dictionary<string, (Version Versao, ExtensaoDoNavegador Extensao)>(StringComparer.OrdinalIgnoreCase);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var (navegador, dados) in new[] { ("Chrome", Path.Combine(local, "Google", "Chrome", "User Data")),
                                                   ("Edge", Path.Combine(local, "Microsoft", "Edge", "User Data")) })
        {
            try
            {
                if (!Directory.Exists(dados)) continue;
                foreach (var perfil in Directory.EnumerateDirectories(dados))
                {
                    var extensoes = Path.Combine(perfil, "Extensions");
                    if (!Directory.Exists(extensoes)) continue;
                    foreach (var pastaDoId in Directory.EnumerateDirectories(extensoes))
                    {
                        var id = Path.GetFileName(pastaDoId);
                        foreach (var pastaDaVersao in Directory.EnumerateDirectories(pastaDoId))
                        {
                            var texto = Path.GetFileName(pastaDaVersao);
                            if (!Version.TryParse(texto.Split('_')[0], out var versao)) versao = new Version();
                            var chave = navegador + "|" + id;
                            if (achadas.TryGetValue(chave, out var atual) && atual.Versao >= versao) continue;
                            using var manifesto = ManifestoDaExtensao(pastaDaVersao);
                            if (manifesto is null || manifesto.RootElement.ValueKind != JsonValueKind.Object
                                || manifesto.RootElement.TryGetProperty("theme", out _)) continue;
                            var nome = NomeDaExtensao(pastaDaVersao) ?? id;
                            achadas[chave] = (versao, new ExtensaoDoNavegador(navegador, id, nome, texto.Split('_')[0], pastaDaVersao));
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { RegistroErros.Gravar("whatsapp.extensoes." + navegador, e); }
        }
        return achadas.Values.Select(v => v.Extensao)
            .OrderByDescending(x => EhRxAssistente(x.Id))
            .ThenByDescending(x => EhRxAssistente(x.Id) && x.Navegador == "Edge")
            .ThenBy(x => x.Nome, StringComparer.CurrentCultureIgnoreCase).ThenBy(x => x.Navegador, StringComparer.Ordinal).ToList();
    }

    /// <summary>"Importar do Chrome/Edge…": lista as extensões instaladas nos navegadores do usuário e instala uma cópia da escolhida.</summary>
    async Task ImportarExtensaoWhatsAppAsync()
    {
        if (NucleoWhatsApp is null) return;
        try
        {
            var disponiveis = await Task.Run(ExtensoesDosNavegadores);
            if (disponiveis.Count == 0)
            {
                AvisarWhatsApp(InfoBarSeverity.Informational, "Nenhuma extensão encontrada",
                    "Não há extensões instaladas no Chrome nem no Edge deste usuário. Instale a extensão num deles pela loja e importe de novo, " +
                    "ou use \"Adicionar extensão…\" com a pasta de uma extensão descompactada.");
                return;
            }
            var principal = disponiveis.FindIndex(x => EhRxAssistente(x.Id));
            var itens = disponiveis.Select((x, i) => $"{x.Nome} · {x.Navegador} · versão {x.Versao}" +
                (i == principal ? " · Principal" : "")).ToList();
            var escolha = await Perguntas.Atual.EscolherNaListaAsync("Importar extensão do Chrome ou do Edge",
                "Escolha a extensão para usar no WhatsApp deste app. A importação cria uma cópia sem alterar a extensão do navegador. " +
                "Para atualizar a cópia, importe a nova versão.", itens, principal, "Importar");
            if (escolha is not { } indice || indice < 0 || indice >= disponiveis.Count) return;
            await InstalacaoDoNavegadorWhatsAppAsync(disponiveis[indice]);
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("whatsapp.extensao.importar", e);
            AvisarWhatsApp(InfoBarSeverity.Error, "A extensão não foi importada", e.Message);
        }
    }

    async Task InstalacaoDoNavegadorWhatsAppAsync(ExtensaoDoNavegador escolhida)
    {
        if (NucleoWhatsApp is null) return;
        var prefixo = escolhida.Id + "_";
        var destino = Path.Combine(PastaCopiasWhatsApp, prefixo + escolhida.Versao);
        if (!DentroDasCopiasWhatsApp(destino) || !File.Exists(Path.Combine(escolhida.Pasta, "manifest.json")))
            throw new IOException("A extensão não está mais disponível. Abra a lista de importação novamente.");
        await InstalarExtensaoWhatsAppAsync(destino, g => DentroDasCopiasWhatsApp(g.Pasta)
            && (Path.GetFileName(g.Pasta.TrimEnd(Path.DirectorySeparatorChar)).StartsWith(prefixo, StringComparison.OrdinalIgnoreCase)
                || (EhRxAssistente(escolhida.Id) && g.Pasta == PastaRxIncluida)), escolhida.Pasta);
    }

    (ContentDialog Dialogo, StackPanel Painel, TextBlock Vazio, ScrollViewer Conteudo, Button Reinstalar) DialogoExtensoesWhatsApp(bool semExtensoes, bool temRx)
    {
        var painel = new StackPanel { Spacing = 12, MinWidth = Math.Clamp(Raiz.ActualWidth - 112, 0, 460) };
        painel.Children.Add(VisualDialogos.Texto(AjudaExtensoesWhatsApp, "PmvniSecondaryTextStyle"));
        var vazio = new TextBlock
        {
            Text = "Nenhuma extensão instalada no WhatsApp.", TextWrapping = TextWrapping.Wrap,
            Visibility = semExtensoes ? Visibility.Visible : Visibility.Collapsed,
        };
        painel.Children.Add(vazio);
        var reinstalar = new Button
        {
            Content = $"Reinstalar RX Assistente {VersaoRxAssistente}",
            Visibility = temRx ? Visibility.Collapsed : Visibility.Visible,
        };
        painel.Children.Add(reinstalar);
        var conteudo = new ScrollViewer { MaxHeight = 480, Content = painel };
        var dialogo = new ContentDialog { Title = "Extensões do WhatsApp", CloseButtonText = "Fechar", Content = conteudo };
        return (dialogo, painel, vazio, conteudo, reinstalar);
    }

    /// <summary>"Extensões": as instaladas no perfil do WhatsApp, cada uma com ligar/desligar, opções (se o manifesto tem página) e remover.</summary>
    async Task GerenciarExtensoesWhatsAppAsync()
    {
        if (NucleoWhatsApp is not { } core) return;
        try
        {
            var instaladas = (await core.Profile.GetBrowserExtensionsAsync()).ToList();
            var guardadas = LerExtensoesWhatsApp(exigirLeitura: true);
            // O WebView2 pode atribuir outro ID à cópia. A pasta importada mantém o ID do navegador.
            var idsRx = guardadas.Where(EhRxAssistente)
                .Select(g => g.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            idsRx.Add(IdRxAssistente);
            var (dialogo, painel, vazio, conteudo, reinstalar) =
                DialogoExtensoesWhatsApp(instaladas.Count == 0, instaladas.Any(x => idsRx.Contains(x.Id)));
            // Fechar ou usar Esc pode terminar o diálogo antes de o WebView confirmar a alteração.
            // A lista só aceita uma ação de cada vez. Antes de recarregar, aguardamos a última.
            Task alteracao = Task.CompletedTask;
            async Task AlterarAsync(Func<Task> aplicar)
            {
                if (!conteudo.IsEnabled) return;
                conteudo.IsEnabled = false;
                try { await (alteracao = aplicar()); }
                finally { conteudo.IsEnabled = true; }
            }
            var mudou = false;
            var restantes = instaladas.Count;
            string? abrir = null;
            var reinstalarRx = false;
            reinstalar.Click += (_, _) => { reinstalarRx = true; dialogo.Hide(); };
            foreach (var extensao in instaladas.OrderByDescending(x => idsRx.Contains(x.Id)))
            {
                var ext = extensao;
                var guardada = guardadas.FirstOrDefault(g => string.Equals(g.Id, ext.Id, StringComparison.OrdinalIgnoreCase));
                var nome = guardada?.Nome is { Length: > 0 } n ? n : ext.Name;
                var linha = new Grid { ColumnSpacing = 8 };
                linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                linha.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var rotulo = new TextBlock { Text = nome, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
                if (idsRx.Contains(ext.Id))
                {
                    rotulo.Text += " · Principal";
                    rotulo.FontWeight = Tipografia.PesoForte;
                }
                linha.Children.Add(rotulo);

                var chave = new ToggleSwitch { IsOn = ext.IsEnabled, OnContent = "Ligada", OffContent = "Desligada", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(chave, "Ligar ou desligar " + nome);
                var ajustando = false;
                chave.Toggled += async (_, _) => await AlterarAsync(async () =>
                {
                    if (ajustando) return;
                    var ligar = chave.IsOn;
                    try
                    {
                        var lista = LerExtensoesWhatsApp(exigirLeitura: true);
                        await ext.EnableAsync(ligar);
                        mudou = true;
                        var i = lista.FindIndex(g => string.Equals(g.Id, ext.Id, StringComparison.OrdinalIgnoreCase));
                        if (i >= 0) { lista[i] = lista[i] with { Ligada = ligar }; GravarExtensoesWhatsApp(lista, exigirGravacao: true); }
                    }
                    catch (Exception e)
                    {
                        RegistroErros.Gravar("whatsapp.extensao.ligar", e);
                        ajustando = true;
                        chave.IsOn = ext.IsEnabled;
                        ajustando = false;
                        rotulo.Text = nome + " (não foi possível salvar a alteração)";
                    }
                });
                Grid.SetColumn(chave, 1);
                linha.Children.Add(chave);

                if (guardada is not null && PaginaDeOpcoesDaExtensao(guardada.Pasta) is { } pagina)
                {
                    var opcoes = new Button { Content = "Opções", VerticalAlignment = VerticalAlignment.Center };
                    AutomationProperties.SetName(opcoes, "Opções de " + nome);
                    ToolTipService.SetToolTip(opcoes, idsRx.Contains(ext.Id) ? "Abre as opções do RX Assistente sem sair da conversa." :
                        "Abre a página de opções da extensão no lugar do WhatsApp. Use Página inicial para voltar às conversas.");
                    opcoes.Click += (_, _) => { abrir = $"chrome-extension://{ext.Id}/{pagina}"; dialogo.Hide(); };
                    Grid.SetColumn(opcoes, 2);
                    linha.Children.Add(opcoes);
                }

                var remover = new Button { Content = "Remover", VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(remover, "Remover " + nome);
                ToolTipService.SetToolTip(remover, "Tira a extensão do WhatsApp deste app. A do Chrome ou do Edge não é alterada.");
                remover.Click += async (_, _) => await AlterarAsync(async () =>
                {
                    try
                    {
                        var lista = LerExtensoesWhatsApp(exigirLeitura: true);
                        bool rx = idsRx.Contains(ext.Id);
                        if (rx) File.WriteAllText(RxRemovida, VersaoRxAssistente);
                        try { await ext.RemoveAsync(); }
                        catch
                        {
                            if (rx) File.Delete(RxRemovida);
                            throw;
                        }
                        mudou = true;
                        if (rx) reinstalar.Visibility = Visibility.Visible;
                        var saiu = lista.Where(g => string.Equals(g.Id, ext.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                        lista.RemoveAll(g => saiu.Contains(g));
                        GravarExtensoesWhatsApp(lista, exigirGravacao: true);
                        foreach (var s in saiu)
                            if (DentroDasCopiasWhatsApp(s.Pasta))
                                try { Directory.Delete(s.Pasta, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                        linha.Visibility = Visibility.Collapsed;
                        if (--restantes == 0) vazio.Visibility = Visibility.Visible;
                    }
                    catch (Exception e)
                    {
                        RegistroErros.Gravar("whatsapp.extensao.remover", e);
                        rotulo.Text = nome + " (não foi possível remover: " + e.Message + ")";
                    }
                });
                Grid.SetColumn(remover, 3);
                linha.Children.Add(remover);
                painel.Children.Add(linha);
            }
            await filaDialogos.MostrarAsync(dialogo, Glifos.Gerenciar);
            await alteracao;
            if (fechada || NucleoWhatsApp is not { } agora) return;
            if (reinstalarRx) mudou |= await InstalarRxIncluidaAsync(agora.Profile, reinstalar: true);
            if (abrir is not null && Uri.TryCreate(abrir, UriKind.Absolute, out var configuracao) &&
                idsRx.Contains(configuracao.Host))
            {
                if (mudou) agora.Reload();
                await ConfigurarRxAsync(agora, configuracao.AbsolutePath);
            }
            else if (abrir is not null) agora.Navigate(abrir);
            else if (mudou) agora.Reload();   // ligar, desligar e remover valem a partir da próxima carga da página
        }
        catch (Exception e)
        {
            RegistroErros.Gravar("whatsapp.extensoes.gerenciar", e);
            AvisarWhatsApp(InfoBarSeverity.Error, "Não foi possível listar as extensões", e.Message);
        }
    }
}
