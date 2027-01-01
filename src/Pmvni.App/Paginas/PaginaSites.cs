using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

/// <summary>Os sistemas da Prefeitura na barra lateral (2026-11-16): um navegador por site (WebView2), criado na primeira visita e mantido
/// enquanto o app está aberto. O perfil é próprio dos sites (separado do relatório), em <c>&lt;dados&gt;\Sites</c>.
/// 2026-11-17 — login persistente até o usuário sair (<see cref="CofreSites"/>): os cookies de cada site são guardados a cada página e devolvidos
/// antes da primeira página (os de sessão viram duradouros); a cada 5 minutos o app renova a sessão dos sites abertos; se mesmo assim o servidor
/// pedir login e houver usuário e senha guardados, o app entra sozinho. A criação é idempotente (uma tarefa por site; falha libera nova tentativa)
/// e <see cref="ObterAsync"/> dá o navegador de um site sem trocar o que está à vista (o BCI do GPI usa).</summary>
public sealed partial class PaginaSites : Grid
{
    static readonly Modulo[] Sites = [Modulo.Essencial, Modulo.Gpi, Modulo.Alfresco];
    readonly Dictionary<Modulo, NavegadorSite> navegadores = new();
    readonly Dictionary<Modulo, Task<CoreWebView2>> criando = new();
    sealed class TentativaLogin
    {
        internal bool EmCurso;
        internal DateTime EnviadaEm;
    }
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<CoreWebView2, TentativaLogin> tentativasLogin = new();
    readonly Border progresso = Trabalhando.Quadro("Carregando a página…");
    readonly TextBlock? textoProgresso;
    readonly InfoBar aviso = new() { IsClosable = true, IsOpen = false, Severity = InfoBarSeverity.Warning, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12) };
    static Task<CoreWebView2Environment>? ambiente;
    readonly DispatcherTimer renovar = new() { Interval = TimeSpan.FromMinutes(5) };
    // 2026-11-17 (correção): os sites de página única (Essencial, GPI) entram sem nova navegação; os cookies são guardados também a cada
    // minuto e logo depois de cada mudança de endereço, apenas para o host do portal.
    readonly DispatcherTimer guardar = new() { Interval = TimeSpan.FromMinutes(1) };
    Modulo? atual;
    bool janelaVisivel = true, periodicosAtivos;
    readonly RestauracaoSites restauracaoCookies = new();
    readonly Dictionary<Modulo, NavegacaoSite> navegacoes = [];

    /// <summary>O quadro "Carregando a página…" só aparece se o site À VISTA está carregando.</summary>
    void MostrarProgresso()
    {
        var carregandoSite = atual is { } a && navegacoes.GetValueOrDefault(a)?.Carregando == true;
        var estavaVisivel = progresso.Visibility == Visibility.Visible;
        progresso.Visibility = carregandoSite ? Visibility.Visible : Visibility.Collapsed;
        if (carregandoSite && !estavaVisivel && textoProgresso is not null
            && AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            FrameworkElementAutomationPeer.CreatePeerForElement(textoProgresso)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    void MostrarErroDeNavegacao(Modulo m)
    {
        if (atual != m) return;
        aviso.ActionButton = null;
        var erro = navegacoes.GetValueOrDefault(m)?.Erro;
        if (erro is null) { aviso.IsOpen = false; return; }
        aviso.Title = "A página não abriu";
        aviso.Message = erro;
        aviso.IsOpen = true;
    }

    /// <summary>Muda quando a navegação do site à vista muda (voltar/avançar disponíveis).</summary>
    public event Action? EstadoMudou;

    public PaginaSites()
    {
        progresso.VerticalAlignment = VerticalAlignment.Top;
        progresso.HorizontalAlignment = HorizontalAlignment.Center;
        progresso.Margin = new Thickness(12);
        if (progresso.Child is StackPanel painel)
        {
            textoProgresso = painel.Children.OfType<TextBlock>().FirstOrDefault();
            if (textoProgresso is not null)
            {
                textoProgresso.Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"];
                textoProgresso.TextAlignment = TextAlignment.Center;
                AutomationProperties.SetLiveSetting(textoProgresso, AutomationLiveSetting.Polite);
            }
            foreach (var anel in painel.Children.OfType<ProgressRing>()) Trabalhando.SetAutomatico(anel, false);
        }
        Canvas.SetZIndex(progresso, 10);
        Canvas.SetZIndex(aviso, 11);
        Children.Add(progresso);
        Children.Add(aviso);
        renovar.Tick += async (_, _) => await RenovarSessoesAsync();
        guardar.Tick += async (_, _) =>
        {
            if (atual is { } m && Atual is { } c && !CofreSites.Saiu(Raiz, m)) await GuardarCookiesAsync(m, c);
        };
    }

    internal void AtivarPeriodicos(bool ativo)
    {
        periodicosAtivos = ativo;
        if (ativo && janelaVisivel) { renovar.Start(); guardar.Start(); }
        else { renovar.Stop(); guardar.Stop(); }
    }

    internal void DefinirJanelaVisivel(bool visivel)
    {
        if (janelaVisivel == visivel) return;
        janelaVisivel = visivel;
        if (atual is { } m && navegadores.TryGetValue(m, out var navegador)) navegador.Exibir(true, visivel);
        AtivarPeriodicos(periodicosAtivos);
    }

    internal void Ocultar()
    {
        atual = null;
        foreach (var navegador in navegadores.Values) navegador.Exibir(false);
    }

    internal void FecharNavegadores()
    {
        AtivarPeriodicos(false);
        var anteriores = navegadores.Values.ToArray();
        criando.Clear();
        navegadores.Clear();
        navegacoes.Clear();
        atual = null;
        foreach (var web in anteriores)
        {
            RetirarDaMoldura(this, web.Web);
            try { web.Dispose(); } catch (Exception e) { RegistroErros.Gravar("sites.fechar", e); }
        }
    }

    /// <summary>Depois de cada página ou mudança de endereço: tenta entrar (o formulário dos sites de página única aparece depois do
    /// carregamento) e guarda os cookies.</summary>
    Task AposMudancaAsync(Modulo m, NavegadorSite navegador, CoreWebView2 core, bool esperarRota = false) =>
        navegador.VerificarMudancaAsync(async ct =>
        {
            if (esperarRota) await Task.Delay(2500, ct);
            foreach (var espera in new[] { 0, 1500, 4000 })
            {
                if (espera > 0) await Task.Delay(espera, ct);
                if (await EntrarSozinhoAsync(m, core)) return;
                ct.ThrowIfCancellationRequested();
            }
            await GuardarCookiesAsync(m, core);
        });

    static string Raiz => Pmvni.Composicao.Web.PastaDados.Raiz;

    internal static Task<CoreWebView2Environment> Ambiente()
    {
        if (ambiente is { IsFaulted: true } or { IsCanceled: true }) ambiente = null;   // falhou: a próxima visita tenta de novo
        return ambiente ??= CoreWebView2Environment.CreateWithOptionsAsync(string.Empty, Pmvni.Composicao.Web.PastaDados.PerfisWeb.Sites,
            new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = true }).AsTask();
    }

    /// <summary>Extensões do Edge/Chrome que valem nos sistemas (escolha do usuário, 2026-11-16): o iCloud Senhas (id do Edge e do Chrome).</summary>
    static readonly string[] Extensoes = ["mfbcdcnpokpoajjciilocoachedjkima", "pejdijmoenmkgeppbflobdenhhabjlaj"];
    static Task? extensoesCarregadas;
    static string? avisoExtensao;

    static Task CarregarExtensoesAsync(CoreWebView2Profile perfil) => extensoesCarregadas ??= CarregarAsync(perfil);

    static async Task CarregarAsync(CoreWebView2Profile perfil)
    {
        try
        {
            var instaladas = await perfil.GetBrowserExtensionsAsync();
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (var id in Extensoes)
            {
                var pasta = new[] { Path.Combine(local, "Microsoft", "Edge"), Path.Combine(local, "Google", "Chrome") }
                    .Select(navegador => Path.Combine(navegador, "User Data", "Default", "Extensions", id))
                    .Where(Directory.Exists).SelectMany(Directory.GetDirectories)
                    .OrderByDescending(d => Version.TryParse(Path.GetFileName(d).Split('_')[0], out var v) ? v : new Version())
                    .FirstOrDefault();
                if (pasta is null) continue;
                var destino = Path.Combine(Raiz, "ExtensoesSites", id);
                var atual = instaladas.FirstOrDefault(e => e.Id == id);
                var habilitada = atual?.IsEnabled ?? true;
                var estado = await ExtensaoSite.AtualizarAsync(pasta, destino, atual is not null,
                    async () => await atual!.RemoveAsync(), async () =>
                    {
                        var nova = await perfil.AddBrowserExtensionAsync(destino);
                        if (nova.Id != id)
                        {
                            if (!instaladas.Any(e => e.Id == nova.Id)) await nova.RemoveAsync();
                            throw new InvalidDataException("A identidade da extensão não corresponde à do navegador.");
                        }
                        if (nova.IsEnabled != habilitada) await nova.EnableAsync(habilitada);
                    }, erro => RegistroErros.Gravar("sites.extensao." + id, erro));
                if (estado != EstadoExtensaoSite.Atualizada)
                {
                    avisoExtensao = estado == EstadoExtensaoSite.AnteriorMantida
                        ? "O iCloud Senhas continua com a versão anterior."
                        : "O iCloud Senhas não está disponível. Confira a extensão no navegador.";
                }
            }
        }
        catch (Exception e)
        {
            avisoExtensao = "Não foi possível conferir o iCloud Senhas.";
            RegistroErros.Gravar("sites.extensoes", e);
        }
    }

    public CoreWebView2? Atual => atual is { } m && navegadores.TryGetValue(m, out var w) ? w.CoreWebView2 : null;

    /// <summary>Mostra o site do módulo (cria o navegador na primeira vez).</summary>
    public async Task MostrarAsync(Modulo m)
    {
        if (Argumentos.Atual is not { Captura: null, AnexarLeis: null }) return;
        atual = m;
        foreach (var (mod, w) in navegadores) w.Exibir(mod == m, janelaVisivel);
        MostrarProgresso();
        MostrarErroDeNavegacao(m);
        try
        {
            var reutilizar = criando.GetValueOrDefault(m)?.IsCompletedSuccessfully == true;
            var core = await ObterAsync(m);
            if (reutilizar && !restauracaoCookies.Completa) await PrepararPerfilAsync(core);
        }
        catch (OperationCanceledException) when (!navegadores.ContainsKey(m)) { return; }
        catch (Exception e)
        {
            RegistroErros.Gravar("sites", e);
            OferecerNovaTentativa(m, "O navegador não abriu", e.Message);
        }
        if (atual == m && navegadores.TryGetValue(m, out var web)) web.Exibir(true, janelaVisivel);
        EstadoMudou?.Invoke();
    }

    void OferecerNovaTentativa(Modulo m, string titulo, string mensagem)
    {
        if (atual != m) return;
        var tentar = new Button { Content = "Tentar novamente" };
        tentar.Click += async (_, _) => { if (atual == m) await MostrarAsync(m); };
        aviso.ActionButton = tentar;
        aviso.Title = titulo;
        aviso.Message = mensagem;
        aviso.IsOpen = true;
    }

    /// <summary>O selo não deve acordar a página de trabalho nem aguardar um script suspenso.</summary>
    internal CoreWebView2? Existente(Modulo m) => navegadores.TryGetValue(m, out var w) && !w.Indisponivel ? w.CoreWebView2 : null;

    internal (CoreWebView2 Core, ulong Documento)? LeituraDoEssencial(WebView2 foco)
    {
        const Modulo m = Modulo.Essencial;
        if (atual != m || aviso.IsOpen || JanelaPopupSite.Abertas > 0 ||
            !navegadores.TryGetValue(m, out var navegador) || navegador.Web != foco ||
            !foco.IsLoaded || foco.Visibility != Visibility.Visible ||
            navegacoes.GetValueOrDefault(m)?.DocumentoPronto is not { } id ||
            Existente(m) is not { } core || (tentativasLogin.TryGetValue(core, out var login) && login.EmCurso) ||
            !Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Host != Host(m)) return null;
        return (core, id);
    }

    /// <summary>O navegador pronto do site (cria na primeira vez; uma criação em curso é reaproveitada; uma que falhou é refeita).</summary>
    public Task<CoreWebView2> ObterAsync(Modulo m)
    {
        if (criando.TryGetValue(m, out var t) && !t.IsFaulted && !t.IsCanceled) return t;
        return criando[m] = CriarAsync(m);
    }

    internal Border? FundoCabecalho { get; set; }

    internal static Border EncaixarNaMoldura(Grid area, WebView2 web, Border? fundo)
    {
        // O recorte pertence ao pai, pois o WebView2 gerencia seu próprio visual.
        // Em cima a emenda com o prolongamento do cabeçalho é reta.
        var superficie = new Border { Child = web };
        if (fundo is not null)
        {
            CantosArredondados.Aplicar(superficie, fundo.CornerRadius.BottomLeft, somenteEmbaixo: true);
            CorDeCabecalhoWeb.Acompanhar(web, fundo);
        }
        area.Children.Insert(0, superficie);
        return superficie;
    }

    internal static void RetirarDaMoldura(Grid area, WebView2 web)
    {
        var superficie = area.Children.OfType<Border>().FirstOrDefault(b => b.Child == web);
        if (superficie is null) return;
        superficie.Child = null;
        area.Children.Remove(superficie);
    }

    async Task<CoreWebView2> CriarAsync(Modulo m)
    {
        if (navegadores.Remove(m, out var velho)) { RetirarDaMoldura(this, velho.Web); try { velho.Dispose(); } catch (Exception) { } }
        var web = new WebView2 { AllowDrop = true, Visibility = atual == m && janelaVisivel ? Visibility.Visible : Visibility.Collapsed };
        AutomationProperties.SetName(web, Modulos.Rotulo(m));
        var navegacao = navegacoes[m] = new NavegacaoSite();
        var navegador = navegadores[m] = new NavegadorSite(web, () => navegacao.Carregando ||
            (web.CoreWebView2 is { } c && tentativasLogin.TryGetValue(c, out var login) && login.EmCurso));
        void ConferirAberto()
        {
            if (navegadores.GetValueOrDefault(m) != navegador) throw new OperationCanceledException();
        }
        EncaixarNaMoldura(this, web, FundoCabecalho);
        try
        {
            var ambiente = await Ambiente();
            ConferirAberto();
            await web.EnsureCoreWebView2Async(ambiente);
            ConferirAberto();
            var core = web.CoreWebView2;
            await CarregarExtensoesAsync(core.Profile);
            ConferirAberto();
            await PrepararPerfilAsync(core);
            ConferirAberto();
            core.Settings.AreDevToolsEnabled = false;
            // 2026-11-17 (correção, usuária Izabela): o preenchimento do próprio WebView2 trazia um login antigo ("izabelat") por cima do
            // login guardado em Ajustes. O único login que o app usa é o de Ajustes (CofreSites); sem ele, o campo fica vazio.
            core.Settings.IsPasswordAutosaveEnabled = ConfigSites.PreenchimentoDoNavegador;
            core.Settings.IsGeneralAutofillEnabled = ConfigSites.PreenchimentoDoNavegador;
            await LimparPreenchimentoAntigoAsync(core.Profile);
            ConferirAberto();
            // 1.0.0: o quadro "Carregando" acompanha o site à vista; antes, uma página que terminava de carregar com outro site à vista
            // deixava o quadro (e o brilho dele) aceso para sempre.
            core.NavigationStarting += (_, e) =>
            {
                if (navegacoes.GetValueOrDefault(m) != navegacao) return;
                navegador.CancelarVerificacao();
                navegacao.Iniciar(e.NavigationId);
                MostrarProgresso();
                MostrarErroDeNavegacao(m);
            };
            core.NavigationCompleted += async (_, e) =>
            {
                string? erro = null;
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    erro = e.WebErrorStatus == CoreWebView2WebErrorStatus.HostNameNotResolved
                        ? $"Este computador não encontrou o endereço {new Uri(Modulos.Endereco(m)).Host}: ele só existe na rede da Prefeitura (ou pela VPN). Conecte-se a ela e use Atualizar."
                        : $"{Modulos.Endereco(m)} não respondeu ({e.WebErrorStatus}). Confira a conexão e use Atualizar.";
                if (navegacoes.GetValueOrDefault(m) != navegacao ||
                    !navegacao.Concluir(e.NavigationId, erro, e.IsSuccess && e.HttpStatusCode is >= 200 and < 400)) return;
                MostrarProgresso();
                MostrarErroDeNavegacao(m);
                if (atual == m) EstadoMudou?.Invoke();
                if (e.IsSuccess) await AposMudancaAsync(m, navegador, core);
            };
            core.ProcessFailed += (_, e) =>
            {
                if (navegacoes.GetValueOrDefault(m) != navegacao) return;
                var encerrou = e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessExited;
                navegacao.InvalidarDocumento(encerrou);
                if (!encerrou) return;
                // A tarefa concluída ainda aponta para o navegador encerrado. A nova tentativa
                // deve criar outro WebView, inclusive se o site estava em segundo plano.
                criando.Remove(m);
                navegacoes.Remove(m);
                navegadores.Remove(m);
                RetirarDaMoldura(this, web);
                try { navegador.Dispose(); } catch (Exception erro) { RegistroErros.Gravar("sites.fechar", erro); }
                MostrarProgresso();
                if (atual != m) return;
                OferecerNovaTentativa(m, "O navegador foi encerrado", "Tente abrir o site novamente.");
                EstadoMudou?.Invoke();
            };
            core.HistoryChanged += (_, _) => { if (atual == m) EstadoMudou?.Invoke(); };
            core.SourceChanged += async (_, e) =>
            {
                // Uma página nova já será conferida em NavigationCompleted. Aqui
                // restam as mudanças de rota dos portais de página única.
                if (e.IsNewDocument || navegacoes.GetValueOrDefault(m) != navegacao) return;
                try { await AposMudancaAsync(m, navegador, core, esperarRota: true); }
                catch (Exception erro) { RegistroErros.Gravar("sites.endereco", erro); }
            };
            // 1.0.0: janela nova pedida pelo site = janela auxiliar de verdade (JanelaPopupSite), com window.opener e sessão preservados.
            // Antes o pedido navegava esta própria página para o endereço do popup, e o visualizador de documentos do Essencial abria cinza.
            core.NewWindowRequested += (s, e) => JanelaPopupSite.Atender(s, e, Modulos.Rotulo(m), ActualTheme, null);
            core.Navigate(Modulos.Endereco(m));
            navegador.Exibir(atual == m, janelaVisivel);
            return core;
        }
        catch (Exception erro)
        {
            if (navegadores.GetValueOrDefault(m) != navegador) throw new OperationCanceledException(null, erro);
            navegacoes.Remove(m);
            MostrarProgresso();
            navegadores.Remove(m);
            RetirarDaMoldura(this, web);
            try { navegador.Dispose(); } catch (Exception) { }
            throw;
        }
    }

    /// <summary>Partilha a restauração em curso. Uma falha admite nova tentativa na entrada seguinte.</summary>
    public Task PrepararPerfilAsync(CoreWebView2 core)
    {
        var gestor = core.CookieManager;
        return restauracaoCookies.TentarAsync(
            async () => (await gestor.GetCookiesAsync(null)).Select(c => new ChaveCookieSite(c.Domain, c.Path, c.Name)),
            () => Sites.SelectMany(m => CofreSites.ParaRestaurar(Raiz, m)),
            c =>
            {
                var k = gestor.CreateCookie(c.Nome, c.Valor, c.Dominio, c.Caminho);
                k.IsSecure = c.Seguro;
                k.IsHttpOnly = c.SoHttp;
                k.SameSite = (CoreWebView2CookieSameSiteKind)c.MesmoSite;
                k.Expires = DateTimeOffset.UtcNow.AddYears(10).ToUnixTimeSeconds();
                gestor.AddOrUpdateCookie(k);
            }, e => RegistroErros.Gravar("sites.restaurar", e));
    }

    static Task? preenchimentoLimpo;

    /// <summary>Uma vez por abertura: apaga senhas e dados de formulário que o WebView2 guardou no perfil dos sites (não toca nos cookies).</summary>
    static Task LimparPreenchimentoAntigoAsync(CoreWebView2Profile perfil) => preenchimentoLimpo ??= LimparAsync(perfil);

    static async Task LimparAsync(CoreWebView2Profile perfil)
    {
        if (!ConfigSites.ApagarPreenchimentoGuardado) return;
        try { await perfil.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.PasswordAutosave | CoreWebView2BrowsingDataKinds.GeneralAutofill); }
        catch (Exception e) { RegistroErros.Gravar("sites.preenchimento", e); }
    }

    static string Host(Modulo m) => new Uri(Modulos.Endereco(m)).Host;

    static async Task<List<CookieSite>> CookiesDoPortalAsync(Modulo m, CoreWebView2 core) =>
        (await core.CookieManager.GetCookiesAsync(null)).Where(c => CofreSites.Exclusivo(m, c.Domain))
            .Select(c => new CookieSite(c.Name, c.Value, c.Domain, c.Path, c.IsSecure, c.IsHttpOnly, (int)c.SameSite)).ToList();

    bool DocumentoValido(Modulo m, CoreWebView2 core, ulong id) =>
        navegadores.GetValueOrDefault(m)?.CoreWebView2 == core &&
        navegacoes.GetValueOrDefault(m)?.DocumentoPronto == id &&
        Uri.TryCreate(core.Source, UriKind.Absolute, out var uri) &&
        string.Equals(uri.GetLeftPart(UriPartial.Authority), new Uri(Modulos.Endereco(m)).GetLeftPart(UriPartial.Authority),
            StringComparison.OrdinalIgnoreCase);

    internal async Task<bool> LembrarSessaoAsync(Modulo m, bool confirmado)
    {
        if (!confirmado || !navegadores.TryGetValue(m, out var web) || web.CoreWebView2 is not { } core ||
            navegacoes.GetValueOrDefault(m)?.DocumentoPronto is not { } id || !DocumentoValido(m, core, id)) return false;
        web.Retomar();
        var lista = await CookiesDoPortalAsync(m, core);
        if (!DocumentoValido(m, core, id) || await TemSenhaAVistaAsync(core)) return false;
        return CofreSites.LembrarSessao(Raiz, m, lista, DocumentoValido(m, core, id), confirmado);
    }

    /// <summary>Guarda todos os cookies do site (só depois que o usuário entrou: com campo de senha à vista, nada muda).</summary>
    async Task GuardarCookiesAsync(Modulo m, CoreWebView2 core)
    {
        try
        {
            if (!restauracaoCookies.Completa || CofreSites.Saiu(Raiz, m) ||
                navegacoes.GetValueOrDefault(m)?.DocumentoPronto is not { } id || !DocumentoValido(m, core, id) ||
                await TemSenhaAVistaAsync(core)) return;
            var lista = await CookiesDoPortalAsync(m, core);
            if (lista.Count == 0 || CofreSites.Saiu(Raiz, m) || !DocumentoValido(m, core, id)) return;
            CofreSites.GuardarCookies(Raiz, m, lista);
        }
        catch (Exception e) { RegistroErros.Gravar("sites.guardar", e); }
    }

    static async Task<bool> TemSenhaAVistaAsync(CoreWebView2 core)
    {
        try
        {
            var r = await core.ExecuteScriptAsync(ScriptsSites.Chamar(ScriptsSites.Login, null));
            using var d = JsonDocument.Parse(r);
            return d.RootElement.ValueKind != JsonValueKind.Object || d.RootElement.GetProperty("senha").GetBoolean();
        }
        catch (Exception) { return true; }
    }

    /// <summary>Com campo de senha à vista e login guardado: entra sozinho (no máximo uma vez por minuto, para não insistir num login recusado).</summary>
    internal async Task<bool> EntrarSozinhoAsync(Modulo m, CoreWebView2 core, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var tentativa = tentativasLogin.GetValue(core, _ => new TentativaLogin());
        if (tentativa.EmCurso || DateTime.UtcNow - tentativa.EnviadaEm < TimeSpan.FromMinutes(1)) return false;
        tentativa.EmCurso = true;
        try
        {
            var origem = new Uri(Modulos.Endereco(m)).GetLeftPart(UriPartial.Authority);
            if (!Uri.TryCreate(core.Source, UriKind.Absolute, out var pagina) ||
                !string.Equals(pagina.GetLeftPart(UriPartial.Authority), origem, StringComparison.OrdinalIgnoreCase)) return false;
            if (CofreSites.Saiu(Raiz, m) || !CofreSites.TemLogin(Raiz, m)) return false;
            var endereco = core.Source;
            // No Essencial o formulário aparece antes do componente de verificação.
            // Esperar não consome uma tentativa de login e deixa a verificação interativa disponível.
            if (m == Modulo.Essencial) await Task.Delay(800, ct);
            var limite = DateTime.UtcNow.AddSeconds(90);
            var confirmada = false;
            while (core.Source == endereco && DateTime.UtcNow < limite && !CofreSites.Saiu(Raiz, m)
                && tentativasLogin.TryGetValue(core, out var atual) && ReferenceEquals(atual, tentativa))
            {
                ct.ThrowIfCancellationRequested();
                var estado = await core.ExecuteScriptAsync(ScriptsSites.Chamar(ScriptsSites.Login, new { origem })).AsTask().WaitAsync(ct);
                ct.ThrowIfCancellationRequested();
                using var documento = JsonDocument.Parse(estado);
                var dados = documento.RootElement;
                if (dados.ValueKind != JsonValueKind.Object || !dados.GetProperty("senha").GetBoolean()) return false;
                var pronta = dados.TryGetProperty("pronta", out var ok) && ok.ValueKind == JsonValueKind.True;
                if (dados.TryGetProperty("aguardando", out _) || (pronta && !confirmada))
                {
                    confirmada = pronta;
                    await Task.Delay(500, ct);
                    continue;
                }
                if (core.Source != endereco || CofreSites.Saiu(Raiz, m) || CofreSites.LerLogin(Raiz, m) is not { } cred) return false;
                ct.ThrowIfCancellationRequested();
                var r = await core.ExecuteScriptAsync(ScriptsSites.Chamar(ScriptsSites.Login,
                    new { origem, usuario = cred.Usuario, senha = cred.Senha, confirmada = pronta })).AsTask().WaitAsync(ct);
                using var d = JsonDocument.Parse(r);
                if (d.RootElement.ValueKind != JsonValueKind.Object) return false;
                if (d.RootElement.GetProperty("enviado").GetBoolean())
                {
                    tentativa.EnviadaEm = DateTime.UtcNow;
                    return true;
                }
                if (!d.RootElement.TryGetProperty("aguardando", out _) && !d.RootElement.TryGetProperty("pronta", out _)) return false;
                confirmada = false;
                await Task.Delay(500, ct);
            }
            return false;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) { RegistroErros.Gravar("sites.login", e); return false; }
        finally { tentativa.EmCurso = false; }
    }

    /// <summary>Logo depois de "Guardar login": se o site já está aberto pedindo senha, entra.</summary>
    public async Task EntrarAgoraAsync(Modulo m)
    {
        if (navegadores.TryGetValue(m, out var w) && w.CoreWebView2 is { } core)
        {
            w.Retomar();
            tentativasLogin.Remove(core);
            await AposMudancaAsync(m, w, core);
        }
    }

    /// <summary>A cada 5 minutos: renova a sessão dos sites abertos e guarda os cookies (que o servidor pode ter trocado).</summary>
    async Task RenovarSessoesAsync()
    {
        foreach (var (m, w) in navegadores.ToList())
        {
            if (m == Modulo.Essencial || m != atual || w.CoreWebView2 is not { } core || CofreSites.Saiu(Raiz, m)) continue;
            try
            {
                await core.ExecuteScriptAsync(ScriptsSites.Chamar(ScriptsSites.ManterViva, null));
                if (!await EntrarSozinhoAsync(m, core)) await GuardarCookiesAsync(m, core);
            }
            catch (Exception e) { RegistroErros.Gravar("sites.renovar", e); }
        }
    }

    /// <summary>O GED pode abrir uma janela auxiliar antes da primeira visita aos sites.</summary>
    internal bool TemNavegadores => navegadores.Count > 0 || JanelaPopupSite.Abertas > 0;

    /// <summary>Ao fechar o app: guarda os cookies uma última vez (MainWindow.AoFecharJanela, 2026-11-28).</summary>
    public async Task GuardarTudoAsync()
    {
        AtivarPeriodicos(false);
        JanelaPopupSite.FecharTodas();
        foreach (var (m, w) in navegadores.ToList())
            if (w.CoreWebView2 is { } core && !CofreSites.Saiu(Raiz, m))
            {
                w.CancelarVerificacao();
                w.Retomar();
                await GuardarCookiesAsync(m, core);
            }
    }

    /// <summary>"Sair" (Ajustes): apaga os cookies do site no perfil e no cofre, o login guardado, e volta à página inicial.</summary>
    public async Task SairAsync(Modulo m)
    {
        CofreSites.Sair(Raiz, m);
        WebView2? temporario = null;
        try
        {
            var w = navegadores.GetValueOrDefault(m);
            w?.CancelarVerificacao();
            var core = w?.CoreWebView2;
            if (core is not null) tentativasLogin.Remove(core);
            core ??= navegadores.Values.Select(web => web.CoreWebView2).FirstOrDefault(c => c is not null);
            if (core is null && criando.TryGetValue(m, out var criacao)) core = await criacao;
            if (core is null)
            {
                if (!Directory.Exists(Path.Combine(Raiz, "Sites"))) return;
                // O perfil pode existir sem que nenhum portal tenha sido aberto nesta sessão.
                // Acesse apenas os cookies locais, sem navegar nem iniciar outro login.
                temporario = new WebView2 { Visibility = Visibility.Collapsed };
                Children.Add(temporario);
                await temporario.EnsureCoreWebView2Async(await Ambiente());
                core = temporario.CoreWebView2;
            }
            var gestor = core.CookieManager;
            // DeleteCookie só enfileira a exclusão. Confirme no mesmo navegador
            // antes de fechar o controle temporário ou recarregar o portal.
            for (var tentativa = 0; ; tentativa++)
            {
                var cookies = (await gestor.GetCookiesAsync(null))
                    .Where(c => CofreSites.Exclusivo(m, c.Domain)).ToList();
                if (cookies.Count == 0) break;
                if (tentativa == 3) throw new InvalidOperationException("O navegador ainda mantém a sessão do site.");
                foreach (var cookie in cookies) gestor.DeleteCookie(cookie);
            }
            if (navegadores.TryGetValue(m, out var web) && web.CoreWebView2 is { } dele)
            {
                web.Retomar();
                dele.Navigate(Modulos.Endereco(m));
            }
        }
        catch (Exception e)
        {
            throw new InvalidOperationException("O login guardado foi apagado. Não foi possível confirmar a saída no navegador. Tente sair novamente.", e);
        }
        finally
        {
            if (temporario is not null)
            {
                Children.Remove(temporario);
                try { temporario.Close(); } catch (Exception e) { RegistroErros.Gravar("sites.saida.fechar", e); }
            }
        }
    }

    /// <summary>O Editor só pode atestar o estado local, nunca o fim da sessão externa.</summary>
    public static string Situacao(Modulo m) =>
        (CofreSites.Saiu(Raiz, m) ? "Saída local. A sessão compartilhada pode continuar ativa. Para voltar a lembrar, entre no portal e selecione Lembrar sessão." :
        CofreSites.LerCookies(Raiz, m).Count > 0 ? "Sessão lembrada neste computador" + (CofreSites.TemLogin(Raiz, m) ? " · entra sozinho se o site pedir" : "") :
        CofreSites.TemLogin(Raiz, m) ? "Entra sozinho com o login guardado" : "Ainda não entrou por aqui") +
        (avisoExtensao is null ? "" : " " + avisoExtensao);
}
