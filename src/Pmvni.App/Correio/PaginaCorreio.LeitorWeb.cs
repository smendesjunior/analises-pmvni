using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;
using Pmvni.Legislacao;
using System.Text;
namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    async Task MostrarWebAsync(Grid painel, Stream? documento, LeituraFormatada? leitura, Resumo m, CancellationToken ct)
    {
        bool pdf = documento != null;
        var ambiente = await ((MainWindow)janela).AmbienteCorreioAsync(ct);
        ct.ThrowIfCancellationRequested();
        var web = leitorEmail = new WebView2 { AllowDrop = false };
        AutomationProperties.SetName(web, pdf ? "Leitor de PDF recebido" : "Mensagem formatada");
        painel.Children.Add(web);
        var opcoes = FabricaWebView2.OpcoesController(ambiente);
        opcoes.ProfileName = "LeituraEmail";
        await web.EnsureCoreWebView2Async(ambiente, opcoes);
        ct.ThrowIfCancellationRequested();
        var core = web.CoreWebView2;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsScriptEnabled = pdf;
        core.Settings.IsStatusBarEnabled = false;
        var origem = "https://" + Guid.NewGuid().ToString("N") + ".pmvni.invalid/";
        var pagina = origem + "leitura.html";
        var politica = pdf
            ? "script-src 'self' 'wasm-unsafe-eval'; worker-src 'self'; connect-src 'self'; img-src data: blob:; font-src 'self' data: blob:"
            : "img-src 'self'; script-src 'none'";
        var cabecalhos = "\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\n" +
            "Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'; " + politica;
        core.NewWindowRequested += (_, e) => { e.Handled = true; };
        core.DownloadStarting += (_, e) => { e.Cancel = true; e.Handled = true; };
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.FrameNavigationStarting += (_, e) => e.Cancel = true;
        core.NavigationStarting += (_, e) =>
        {
            if (e.Uri == pagina && !e.IsRedirected && !ct.IsCancellationRequested) return;
            e.Cancel = true;
            if (pdf || !e.IsUserInitiated || ct.IsCancellationRequested || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var url) ||
                url.Scheme is not ("https" or "http") || url.UserInfo != "" || e.Uri.StartsWith(origem, StringComparison.Ordinal)) return;
            Fazer(async () =>
            {
                if (await ConfirmarAsync("Abrir no navegador?", "Verifique o endereço completo antes de continuar.\n" + url.AbsoluteUri, "Abrir") &&
                    !ct.IsCancellationRequested) await Windows.System.Launcher.LaunchUriAsync(url);
            });
        };
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += async (sender, e) =>
        {
            var espera = e.GetDeferral();
            try
            {
                e.Response = ambiente.CreateWebResourceResponse(null, 403, "Forbidden", "Cache-Control: no-store");
                var url = e.Request.Uri;
                if (ct.IsCancellationRequested || e.Request.Method != "GET" || !url.StartsWith(origem, StringComparison.Ordinal)) return;
                var arquivo = url[origem.Length..];
                string tipo = "application/octet-stream";
                Stream? fluxo = null;
                if (arquivo == "leitura.html")
                {
                    tipo = "text/html; charset=utf-8";
                    fluxo = pdf ? typeof(PaginaCorreio).Assembly.GetManifestResourceStream("Pmvni.App.LerPdfEmail.html") :
                        new MemoryStream(Encoding.UTF8.GetBytes(leitura!.Html), writable: false);
                }
                else if (pdf && arquivo == "documento.pdf")
                {
                    tipo = "application/pdf";
                    fluxo = documento!;
                    fluxo.Position = 0;
                }
                else if (pdf && arquivo == "LerPdfEmail.js")
                {
                    tipo = "text/javascript; charset=utf-8";
                    fluxo = typeof(PaginaCorreio).Assembly.GetManifestResourceStream("Pmvni.App.LerPdfEmail.js");
                }
                else if (pdf && arquivo.StartsWith("pdfjs/", StringComparison.Ordinal) &&
                    RecursosLegislacao.ShaPdfJs.ContainsKey(arquivo[6..]) && RecursosLegislacao.Ler(arquivo) is { } dados)
                {
                    tipo = Path.GetExtension(arquivo) switch { ".js" or ".mjs" => "text/javascript; charset=utf-8",
                        ".wasm" => "application/wasm", _ => tipo };
                    fluxo = new MemoryStream(dados, false);
                }
                else if (leitura != null && arquivo.StartsWith("imagem/", StringComparison.Ordinal) &&
                    int.TryParse(arquivo.AsSpan(7), out int i) && i >= 0 && i < leitura.Fontes.Count)
                {
                    (fluxo, tipo) = await LerImagemAsync(leitura.Fontes[i], m, ct);
                }
                if (fluxo == null) return;
                ct.ThrowIfCancellationRequested();
                e.Response = ambiente.CreateWebResourceResponse(fluxo.AsRandomAccessStream(), 200, "OK", "Content-Type: " + tipo + cabecalhos);
            }
            catch (Exception) { /* O recurso permanece bloqueado também em caso de falha ou cancelamento. */ }
            finally { try { espera.Complete(); } catch (Exception) when (ct.IsCancellationRequested) { } }
        };
        core.ProcessFailed += (_, _) =>
        {
            if (ReferenceEquals(web, leitorEmail) && !ct.IsCancellationRequested)
                Informar("Leitura interrompida. Feche esta aba e abra a mensagem novamente.");
        };
        core.Navigate(pagina);
    }

    async Task<(Stream, string)> LerImagemAsync(FonteImagem imagem, Resumo m, CancellationToken ct)
    {
        await filaImagens.WaitAsync(ct);
        try
        {
            var tmp = central.Cofre.Temporario();
            try
            {
                string tipo;
                if (imagem.Incorporada is { } a && a.Tipo is "image/jpeg" or "image/png" or "image/gif" or "image/webp")
                {
                    tipo = a.Tipo;
                    await Sessao(m.Chave).SalvarAnexoAsync(m.Chave, a.Parte, tmp, ct);
                    if (tmp.Length > 8 * 1024 * 1024) throw new InvalidDataException();
                }
                else if (imagem.Remota != null)
                    tipo = await LeituraFormatada.BaixarImagemAsync(imagem.Remota, tmp, ct);
                else throw new InvalidDataException();
                ct.ThrowIfCancellationRequested();
                tmp.Position = 0;
                leiturasAbertas.Add(tmp);
                return (tmp, tipo);
            }
            catch { tmp.Dispose(); throw; }
        }
        finally { filaImagens.Release(); }
    }
}
