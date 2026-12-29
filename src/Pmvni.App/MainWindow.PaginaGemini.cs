using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Compartilha a sessão do Google com o diálogo de análise, sem executar a automação dele.
    // A mesma página permanece aberta ao alternar entre os módulos.
    WebView2? webGemini;

    Task EntrarNoGeminiAsync()
    {
        if (fechada || webGemini is not null || Autoteste.Ativo || TravaDeProgramas.Permitidos is not null ||
            Argumentos.Atual is not { Captura: null, AnexarLeis: null }) return Task.CompletedTask;
        return PrepararPaginaGeminiAsync();
    }

    async Task PrepararPaginaGeminiAsync()
    {
        var web = webGemini = new WebView2 { AllowDrop = true };
        AutomationProperties.SetName(web, "Google Gemini");
        PaginaSites.EncaixarNaMoldura(AreaGemini, web, FundoSite);
        ProgressoGemini.Visibility = Visibility.Visible;
        AvisoGemini.IsOpen = false;
        try
        {
            var ambiente = await AmbienteDaTelaAsync();
            if (fechada || webGemini != web) return;
            await web.EnsureCoreWebView2Async(ambiente, PastaDados.PerfisWeb.Gemini.Opcoes(ambiente));
            if (fechada || webGemini != web) return;
            AtualizarMemoriaWeb();
            var core = web.CoreWebView2;
            ConfigurarWebViewGemini(core);
            if (Autoteste.Ativo) SimularGeminiSemRede(core);
            var navegacao = new NavegacaoSite();
            core.NavigationStarting += (_, e) =>
            {
                if (!DestinoInternoGemini(e.Uri))
                {
                    e.Cancel = true;
                    if (e.IsUserInitiated) AbrirLinkGemini(e.Uri);
                    return;
                }
                navegacao.Iniciar(e.NavigationId);
                ProgressoGemini.Visibility = Visibility.Visible;
                AvisoGemini.IsOpen = false;
            };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (DestinoInternoGemini(e.Uri)) core.Navigate(e.Uri);
                else if (e.IsUserInitiated) AbrirLinkGemini(e.Uri);
            };
            core.HistoryChanged += (_, _) =>
            {
                if (moduloAtual == Modulo.Gemini && webGemini == web) AtualizarComandos();
            };
            core.NavigationCompleted += (_, e) =>
            {
                if (fechada || webGemini != web || !navegacao.Concluir(e.NavigationId, null, e.IsSuccess)) return;
                ProgressoGemini.Visibility = Visibility.Collapsed;
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                    AvisarFalhaGemini("Confira a conexão e use Atualizar para tentar novamente.");
                if (moduloAtual == Modulo.Gemini) AtualizarComandos();
            };
            core.ProcessFailed += (_, e) =>
            {
                if (e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or
                    CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (fechada || webGemini != web) return;
                    FecharPaginaGemini();
                    AvisarFalhaGemini("O navegador foi encerrado. Use Atualizar para reabrir o Gemini.");
                });
            };
            core.Navigate(GeminiWebView.Endereco);
        }
        catch (Exception e)
        {
            if (fechada || webGemini != web) return;
            RegistroErros.Gravar("gemini.abrir", e);
            FecharPaginaGemini();
            AvisarFalhaGemini("Use Atualizar para tentar novamente ou abra o Gemini no navegador.");
        }
    }

    static bool DestinoInternoGemini(string? endereco) =>
        Uri.TryCreate(endereco, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.IsDefaultPort &&
        uri.UserInfo.Length == 0 && uri.Host is "gemini.google.com" or "accounts.google.com" or "consent.google.com";

    void AbrirLinkGemini(string endereco)
    {
        if (!fechada && moduloAtual == Modulo.Gemini && ConfigSites.DestinoExterno(endereco) is { Scheme: "https" })
            Soltar(() => AbrirPaginaNoNavegadorAsync(endereco, Modulo.Gemini));
    }

    void AvisarFalhaGemini(string mensagem)
    {
        ProgressoGemini.Visibility = Visibility.Collapsed;
        AvisoGemini.Title = "O Gemini não abriu";
        AvisoGemini.Message = mensagem;
        AvisoGemini.IsOpen = true;
        if (moduloAtual == Modulo.Gemini) AtualizarComandos();
    }

    void FecharPaginaGemini()
    {
        if (webGemini is not { } web) return;
        webGemini = null;
        PaginaSites.RetirarDaMoldura(AreaGemini, web);
        try { web.Close(); }
        catch (Exception e) { RegistroErros.Gravar("gemini.fechar", e); }
    }
}
