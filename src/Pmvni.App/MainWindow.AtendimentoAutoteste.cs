using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // O navegador isolado recebe uma página local, sem conta ou mensagens.
    static void PaginaDeTesteAtendimento(CoreWebView2 core)
    {
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (sender, e) =>
        {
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

    async Task ConferirAtendimentoAsync()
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
        for (int n = 0; n < 100 && !Faixa.AtendimentoVisivel; n++) await Task.Delay(100);
        if ((await core.Profile.GetBrowserExtensionsAsync()).Any(x => EhAtendimentoAntigo(x.Id)) || LerExtensoesWhatsApp().Count != 0)
            throw new InvalidOperationException("O perfil de teste recebeu uma extensão.");
        if (!await ExecutarAtendimentoAsync(core, "estado"))
            throw new InvalidOperationException("O compositor de atendimento não iniciou.");
        if (!Faixa.AtendimentoVisivel || await core.ExecuteScriptAsync("document.querySelector('footer')?.innerText==='Rascunho'") != "true")
            throw new InvalidOperationException("O atendimento não se integrou à faixa no perfil novo.");
        await core.ExecuteScriptAsync("chrome.webview.postMessage({tipo:'pmvni-whatsapp-pronto'})");
        for (int i = 0; i < 50 && !pendenciasWhatsApp.RecebeAvisosDaPagina; i++) await Task.Delay(50);
        await MudarModuloAsync(Modulo.Relatorios);
        if (!UsarBannerInterno(moduloAtual, true, true) || UsarBannerInterno(Modulo.WhatsApp, true, true) ||
            UsarBannerInterno(moduloAtual, false, true) || UsarBannerInterno(moduloAtual, true, false) ||
            !NotificacoesWindows.Montar(exemplo, false, "ensaio", null, somenteCentral: true).SuppressDisplay ||
            NotificacoesWindows.Montar(exemplo, false, "ensaio", null).SuppressDisplay)
            throw new InvalidOperationException("O aviso do WhatsApp não alternou entre o Editor e o Windows.");
        MostrarAvisoInternoWhatsApp(exemplo, "ensaio", "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAYAAACqaXHeAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAACKSURBVHhe7dAhAQBADIDA9Tcr9N32ngogziCZfXtmw2DTAAabBjDYNIDBpgEMNg1gsGkAg00DGGwawGDTAAabBjDYNIDBpgEMNg1gsGkAg00DGGwawGDTAAabBjDYNIDBpgEMNg1gsGkAg00DGGwawGDTAAabBjDYNIDBpgEMNg1gsGkAg00DGGw+8CKSpGT3AicAAAAASUVORK5CYII=");
        Raiz.UpdateLayout();
        if (AvisoInternoWhatsApp.IconSource is not ImageIconSource || !AvisoInternoWhatsApp.IsOpen || AvisoInternoWhatsApp.ActualWidth <= 0 || AvisoInternoWhatsApp.ActualHeight <= 0 ||
            AvisoInternoWhatsApp.Title != exemplo.Titulo || AvisoInternoWhatsApp.Message != exemplo.Mensagem)
            throw new InvalidOperationException("O aviso do WhatsApp não apareceu sobre os relatórios.");
        var privado = AvisoDoSistema.WhatsApp("Equipe de teste", "Pedido recebido", 2, false);
        MostrarAvisoInternoWhatsApp(privado, null);
        if (AvisoInternoWhatsApp.IconSource != null || AvisoInternoWhatsApp.Title != "WhatsApp" || !AvisoInternoWhatsApp.Message.StartsWith("2 não lidas") ||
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
        var botoes = Faixa.ControlesAtendimento.Children.OfType<Button>().ToArray();
        if (!botoes[0].IsEnabled || atendimento == null) throw new InvalidOperationException("Atendimento inativo no perfil novo.");
        var simulado = atendimento with
        {
            Atendentes = [new("um", "Analista A"), new("dois", "Analista B")], IdAtivo = "dois",
            Atalhos = [new("Local", "Exemplo de atalho")]
        };
        var migrado = MesclarAtendimento(simulado, new AtendimentoAnterior(true, "antigo", "",
            [new("antigo", "*Atendimento: Arq. Analista A | Equipe*")], "", "{atendente}", [new("Endereço", "Exemplo")]));
        if (migrado is not { IdAtivo: "dois", Atendentes.Count: 2, Setor: "Equipe" } ||
            migrado.Atendentes[0].Nome != "Arq. Analista A" || migrado.Modelo != ModeloPadraoAtendimento ||
            migrado.Atalhos.Single().Texto != "Exemplo")
            throw new InvalidOperationException("A migração alterou o perfil ou duplicou a equipe.");
        if (AtendimentoValido(simulado with { IdAtivo = "" }) || AtendimentoValido(simulado with { IdAtivo = "ausente" }) ||
            !AtendimentoValido(simulado with { Ativo = false, IdAtivo = "" }))
            throw new InvalidOperationException("O atendimento ativo deve exigir um atendente cadastrado.");
        var arquivo = Path.Combine(raiz, "backup-atendimento.json");
        File.WriteAllText(arquivo, """
            {"Formato":"pmvni.editor.atendimento","Versao":1,"Configuracao":{
              "Ativo":true,"IdAtivo":"a","Atendentes":[{"Id":"a","Nome":"Eng. Analista"}],"Setor":"Equipe",
              "Assinar":false,"Modelo":"\n*{atendente}*\r\n{empresa}","IntervaloMinutos":5,"Frequencia":2,
              "ReinicioMinutos":15,"Atalhos":[{"Nome":"Local","Texto":"Exemplo de atalho"}]}}
            """);
        var antigo = LerBackupAtendimento(arquivo);
        if (antigo.Modelo != "*{atendente}*\n{empresa}" || antigo.Atendentes.Single().Nome != "Eng. Analista" ||
            antigo.IdAtivo != "a" || antigo.Setor != "Equipe" || antigo.Atalhos.Single() != simulado.Atalhos.Single())
            throw new InvalidOperationException("A restauração perdeu a assinatura ou os atalhos anteriores.");
        GravarBackupAtendimento(arquivo, antigo);
        var restaurado = LerBackupAtendimento(arquivo);
        if (restaurado.Modelo != antigo.Modelo || restaurado.Atalhos.Single() != antigo.Atalhos.Single() ||
            File.ReadAllText(arquivo).Contains("\"Frequencia\""))
            throw new InvalidOperationException("O backup não preservou as opções atuais de atendimento.");
        await SalvarAtendimentoAsync(core, simulado);
        if (LerAtendimento() is not { IdAtivo: "dois", Atendentes.Count: 2, Atalhos.Count: 1 })
            throw new InvalidOperationException("As opções não persistiram.");
        await ComandoAtendimentoAsync("atendente", botoes[0]);
        if (menuAtendimento == null || menuAtendimento.Items.OfType<ToggleMenuFlyoutItem>().Single(i => i.IsChecked).Text != "Analista B")
            throw new InvalidOperationException("O menu perdeu a seleção do atendente.");
        await ComandoAtendimentoAsync("fechar", null);
        await Task.Delay(250);
        await ComandoAtendimentoAsync("atalhos", botoes[1]);
        if (menuAtendimento?.Items.FirstOrDefault() is not MenuFlyoutItem { Text: "Local" })
            throw new InvalidOperationException("Os atalhos não abriram na faixa.");
        await ComandoAtendimentoAsync("fechar", null);
        await Task.Delay(250);
        var opcoes = ComandoAtendimentoAsync("opcoes", botoes[2]);
        ContentDialog? janela = null;
        try
        {
            for (int n = 0; n < 150 && !opcoes.IsCompleted; n++)
            {
                await Task.Delay(100);
                janela ??= VisualTreeHelper.GetOpenPopupsForXamlRoot(Raiz.XamlRoot).Select(p => p.Child)
                    .OfType<ContentDialog>().FirstOrDefault(d => d.Title?.ToString() == "Atendimento do WhatsApp");
                if (janela?.Content is StackPanel painel && painel.Children.OfType<SelectorBar>().Single() is { Items.Count: 4 } abas)
                {
                    abas.SelectedItem = abas.Items[1];
                    if (painel.Children.OfType<ScrollViewer>().Single().Content is not StackPanel assinatura ||
                        assinatura.Children.OfType<TextBox>().Single().Text != simulado.Modelo ||
                        assinatura.Children.Any(c => c is NumberBox or ToggleSwitch))
                        throw new InvalidOperationException("A aba Assinatura ainda permite deixar mensagens sem assinatura.");
                    return;
                }
            }
            throw new InvalidOperationException("O diálogo nativo de atendimento não abriu.");
        }
        finally
        {
            janela?.Hide();
            if (janela != null || opcoes.IsCompleted) await opcoes.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
