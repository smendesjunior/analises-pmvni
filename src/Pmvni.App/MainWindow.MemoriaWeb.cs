using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Os portais municipais têm suspensão própria em NavegadorSite. Nas outras páginas
    // reduza a memória sem interromper scripts, downloads, avisos ou edição.
    void ObservarMemoriaWeb()
    {
        foreach (UIElement painel in new UIElement[] { R, N.DocumentoEditavel, I.VistaVisor, I.VistaGoogleMaps, I.VistaRelatorio })
            painel.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => AtualizarMemoriaWeb());
        P.ConsultaMudou += AtualizarMemoriaWeb;
        foreach (var web in new[] { N.DocumentoEditavel, I.NavegadorGoogleMaps, P.NavegadorPortal })
            web.CoreWebView2Initialized += (_, _) => AtualizarMemoriaWeb();

        // Minimizar também oculta a página selecionada. Evite consultar todos os controles
        // a cada pixel de redimensionamento da janela.
        var visivel = JanelaDesenhada();
        AppWindow.Changed += (_, _) =>
        {
            if (fechada) return;
            var agora = JanelaDesenhada();
            if (visivel == agora) return;
            visivel = agora;
            AtualizarMemoriaWeb();
        };
    }

    void AtualizarMemoriaWeb()
    {
        if (fechada) return;
        Modulo? ativo = JanelaDesenhada() ? moduloAtual : null;
        if (webWhatsApp is not null) AjustarIntervaloWhatsApp();
        AjustarMemoriaWeb(webWhatsApp, ativo == Modulo.WhatsApp);
        AjustarMemoriaWeb(webGemini, ativo == Modulo.Gemini);
        AjustarMemoriaWeb(webCad, ativo == Modulo.Cad);
        AjustarMemoriaWeb(webPdf, ativo == Modulo.Pdf);
        AjustarMemoriaWeb(R.Navegador, ativo == Modulo.Relatorios && !novoRelatorioAberto && (sessao is not null || ocupado));
        AjustarMemoriaWeb(N.DocumentoEditavel, ativo == Modulo.Despachos && N.DocumentoEditavel.Visibility == Visibility.Visible);
        AjustarMemoriaWeb(P.Leitor, ativo == Modulo.Legislacao && !P.ConsultaVisivel && P.Leitor.Visibility == Visibility.Visible);
        AjustarMemoriaWeb(P.NavegadorPortal, ativo == Modulo.Legislacao && P.ConsultaVisivel);
        AjustarMemoriaWeb(webVisor, ativo == Modulo.Imoveis && I.VistaVisor.Visibility == Visibility.Visible);
        AjustarMemoriaWeb(I.NavegadorGoogleMaps, ativo == Modulo.Imoveis && I.VistaGoogleMaps.Visibility == Visibility.Visible);
        AjustarMemoriaWeb(leitorImoveis, ativo == Modulo.Imoveis && I.VistaRelatorio.Visibility == Visibility.Visible);
    }

    static void AjustarMemoriaWeb(WebView2? web, bool visivel)
    {
        try
        {
            if (web?.CoreWebView2 is not { } core) return;
            var nivel = visivel ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
            if (core.MemoryUsageTargetLevel != nivel) core.MemoryUsageTargetLevel = nivel;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or NotImplementedException or NotSupportedException or InvalidCastException)
        {
            // Otimização opcional em runtimes anteriores ou durante o encerramento do processo.
            System.Diagnostics.Debug.WriteLine("[memória WebView2] " + e.Message);
        }
    }
}
