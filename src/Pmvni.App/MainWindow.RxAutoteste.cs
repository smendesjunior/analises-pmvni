using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // O navegador isolado recebe uma página local, sem conta ou mensagens.
    static void PaginaDeTesteRx(CoreWebView2 core)
    {
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (sender, e) =>
        {
            if (e.Request.Uri.StartsWith("chrome-extension://", StringComparison.Ordinal)) return;
            const string html = """
                <!doctype html><body><div id="app"><div><div id="pane-side"></div></div></div>
                <footer><div contenteditable="true" role="textbox">Rascunho</div></footer></body>
                """;
            e.Response = e.ResourceContext == CoreWebView2WebResourceContext.Document && PendenciasWhatsApp.EhWhatsApp(e.Request.Uri)
                ? sender.Environment.CreateWebResourceResponse(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(html)).AsRandomAccessStream(),
                    200, "OK", "Content-Type: text/html; charset=utf-8")
                : sender.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
        };
    }

    async Task ConferirRxAsync()
    {
        var raiz = Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR");
        if (!Autoteste.Ativo || string.IsNullOrWhiteSpace(raiz) || Directory.Exists(PastaWhatsApp) ||
            !Path.GetFullPath(Path.Combine(raiz, "WhatsApp")).Equals(Path.GetFullPath(PastaWhatsApp), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Use uma pasta nova de autoteste sem perfil do WhatsApp.");
        await MudarModuloAsync(Modulo.WhatsApp);
        await PrepararWhatsAppAsync();
        var core = NucleoWhatsApp ?? throw new InvalidOperationException("WebView do WhatsApp indisponível.");
        // Inspecione a notificação construída pelo próprio Windows, sem exibi-la.
        var avatar = new Uri(Path.Combine(raiz, "foto-ficticia.png"));
        var exemplo = AvisoDoSistema.WhatsApp("Equipe de teste", "Pedido recebido", 1, true);
        var conteudo = NotificacoesWindows.Montar(exemplo, false, "ensaio", avatar).Payload;
        var toast = System.Xml.Linq.XDocument.Parse(conteudo);
        if (!toast.Descendants("image").Any(i => (string?)i.Attribute("placement") == "appLogoOverride" &&
                (string?)i.Attribute("hint-crop") == "circle" && (string?)i.Attribute("src") == avatar.AbsoluteUri) ||
            !toast.Descendants("text").Any(t => t.Value.Contains("Equipe de teste")) ||
            !toast.Descendants("text").Any(t => t.Value == "Pedido recebido"))
            throw new InvalidOperationException("O aviso perdeu o nome, a mensagem ou a imagem da conversa.");
        for (int n = 0; n < 100 && !Faixa.RxVisivel; n++)
        {
            await Task.Delay(100);
            await AtualizarRxAsync();
        }
        if (!Faixa.RxVisivel || await core.ExecuteScriptAsync("document.querySelector('footer')?.innerText==='Rascunho'") != "true")
            throw new InvalidOperationException("O RX incluído não se integrou à faixa no perfil novo.");
        await core.ExecuteScriptAsync("chrome.webview.postMessage({tipo:'pmvni-whatsapp-pronto'})");
        for (int i = 0; i < 50 && !pendenciasWhatsApp.RecebeAvisosDaPagina; i++) await Task.Delay(50);
        await MudarModuloAsync(Modulo.Relatorios);
        if (!UsarBannerInterno(moduloAtual, true, true) || UsarBannerInterno(Modulo.WhatsApp, true, true) ||
            UsarBannerInterno(moduloAtual, false, true) || UsarBannerInterno(moduloAtual, true, false) ||
            !NotificacoesWindows.Montar(exemplo, false, "ensaio", null, somenteCentral: true).SuppressDisplay ||
            NotificacoesWindows.Montar(exemplo, false, "ensaio", null).SuppressDisplay)
            throw new InvalidOperationException("O aviso do WhatsApp não alternou entre o Editor e o Windows.");
        MostrarAvisoInternoWhatsApp(exemplo, "ensaio");
        Raiz.UpdateLayout();
        if (!AvisoInternoWhatsApp.IsOpen || AvisoInternoWhatsApp.ActualWidth <= 0 || AvisoInternoWhatsApp.ActualHeight <= 0 ||
            AvisoInternoWhatsApp.Title != exemplo.Titulo || AvisoInternoWhatsApp.Message != exemplo.Mensagem)
            throw new InvalidOperationException("O aviso do WhatsApp não apareceu sobre os relatórios.");
        var privado = AvisoDoSistema.WhatsApp("Equipe de teste", "Pedido recebido", 2, false);
        MostrarAvisoInternoWhatsApp(privado, null);
        if (AvisoInternoWhatsApp.Title != "WhatsApp" || !AvisoInternoWhatsApp.Message.StartsWith("2 não lidas") ||
            chaveInternaWhatsApp != null)
            throw new InvalidOperationException("O alerta sem prévia reteve dados da conversa anterior.");
        if (core.IsSuspended || core.MemoryUsageTargetLevel != CoreWebView2MemoryUsageTargetLevel.Low ||
            relogioWhatsApp.Interval != TimeSpan.FromSeconds(30) ||
            await core.ExecuteScriptAsync("document.querySelector('footer')?.innerText==='Rascunho'") != "true")
            throw new InvalidOperationException("O WhatsApp oculto deve economizar memória e continuar recebendo mensagens.");
        try
        {
            var site = await GpiOcultoAsync();
            if (site.BrowserProcessId != core.BrowserProcessId || site.Profile.ProfileName == core.Profile.ProfileName)
                throw new InvalidOperationException("O novo WhatsApp deve compartilhar o navegador dos sites com perfil próprio.");
        }
        finally { FecharGpiOculto(); }
        await MudarModuloAsync(Modulo.WhatsApp);
        if (AvisoInternoWhatsApp.IsOpen || fecharAvisoInternoWhatsApp?.IsEnabled == true)
            throw new InvalidOperationException("O aviso interno continuou aberto sobre o WhatsApp.");
        if (core.MemoryUsageTargetLevel != CoreWebView2MemoryUsageTargetLevel.Normal || core != NucleoWhatsApp ||
            relogioWhatsApp.Interval != TimeSpan.FromSeconds(4))
            throw new InvalidOperationException("O WhatsApp não voltou ao uso normal de memória.");
        var chave = PaginaDeAjustes.AlternarVisualWhatsApp;
        var inicial = ajustes.VisualWhatsApp;
        if (!chave.IsEnabled || chave.IsOn != inicial) throw new InvalidOperationException("A chave de aparência não acompanhou o perfil.");
        try
        {
            foreach (var ligado in new[] { inicial, !inicial, inicial })
            {
                chave.IsOn = ligado;
                var conferir = $$"""
                    (() => {
                      const ativo = document.documentElement.classList.contains("pmvni-wa-fluent");
                      const painel = document.querySelector("#app > div");
                      const integrado = painel && !!getComputedStyle(painel).getPropertyValue("--pmvni-wa-painel");
                      return ativo === {{(ligado ? "true" : "false")}} && integrado === (ativo && !matchMedia("(forced-colors: active)").matches)
                        && document.querySelector("footer")?.innerText === "Rascunho";
                    })()
                    """;
                for (int n = 0; await core.ExecuteScriptAsync(conferir) != "true"; n++)
                {
                    if (n == 50) throw new InvalidOperationException("A mudança de visual não chegou à página de teste do WhatsApp.");
                    await Task.Delay(50);
                }
            }
        }
        finally { chave.IsOn = inicial; }
        var botoes = Faixa.ControlesRx.Children.OfType<Button>().ToArray();
        if (botoes[0].IsEnabled)
        {
            await ComandoRxAsync("atendente", botoes[0]);
            if (!painelRxAberto) throw new InvalidOperationException("O menu de atendimento não abriu.");
            await ComandoRxAsync("fechar", null);
        }
        var opcoes = ComandoRxAsync("opcoes", botoes[2]);
        ContentDialog? janela = null;
        try
        {
            for (int n = 0; n < 150 && !opcoes.IsCompleted; n++)
            {
                await Task.Delay(100);
                janela ??= VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot).Select(p => p.Child)
                    .OfType<ContentDialog>().FirstOrDefault(d => d.Title?.ToString() == "RX Assistente");
                if (janela?.Content is Grid grade && grade.Children.OfType<WebView2>().FirstOrDefault()?.CoreWebView2 is { } navegador &&
                    await navegador.ExecuteScriptAsync("!!document.querySelector('#settingsArea,#loginView')") == "true") return;
            }
            throw new InvalidOperationException("A página local de opções do RX não abriu no diálogo.");
        }
        finally
        {
            janela?.Hide();
            if (janela != null || opcoes.IsCompleted) await opcoes.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
