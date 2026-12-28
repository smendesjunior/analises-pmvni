using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Registre os eventos de cada módulo só quando ele for criado. Consultar a memória
    // na abertura ou ao minimizar não deve materializar páginas que ainda não existem.
    void ObservarMemoriaWeb(PaginaImoveis pagina)
    {
        foreach (var painel in new UIElement[] { pagina.VistaVisor, pagina.VistaGoogleMaps, pagina.VistaRelatorio })
            painel.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => AtualizarMemoriaWeb());
        pagina.NavegadorGoogleMaps.CoreWebView2Initialized += (_, _) => AtualizarMemoriaWeb();
    }

    void ObservarMemoriaWeb(PaginaLegislacao pagina)
    {
        pagina.ConsultaMudou += AtualizarMemoriaWeb;
        pagina.NavegadorPortal.CoreWebView2Initialized += (_, _) => AtualizarMemoriaWeb();
    }

    void ObservarMemoriaWeb(PaginaNovoDespacho pagina)
    {
        pagina.DocumentoEditavel.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => AtualizarMemoriaWeb());
        pagina.DocumentoEditavel.CoreWebView2Initialized += (_, _) => AtualizarMemoriaWeb();
    }

    void ObservarMemoriaWeb(PaginaSites pagina) => pagina.DefinirJanelaVisivel(JanelaDesenhada());

    void ObservarMemoriaWeb()
    {
        R.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => AtualizarMemoriaWeb());

        // Minimizar também oculta a página selecionada. Evite consultar todos os controles
        // a cada pixel de redimensionamento da janela.
        var visivel = JanelaDesenhada();
        AppWindow.Changed += (_, _) =>
        {
            if (fechada) return;
            var agora = JanelaDesenhada();
            if (visivel == agora) return;
            visivel = agora;
            sitesCriados?.DefinirJanelaVisivel(agora);
            if (moduloAtual == Modulo.WhatsApp) ConfigurarAvisosWhatsApp();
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
        if (novoDespachoCriado is { } n)
            AjustarMemoriaWeb(n.DocumentoEditavel, ativo == Modulo.Despachos && n.DocumentoEditavel.Visibility == Visibility.Visible);
        if (legislacaoCriada is { } p)
        {
            AjustarMemoriaWeb(p.Leitor, ativo == Modulo.Legislacao && !p.ConsultaVisivel && p.Leitor.Visibility == Visibility.Visible);
            AjustarMemoriaWeb(p.NavegadorPortal, ativo == Modulo.Legislacao && p.ConsultaVisivel);
        }
        if (imoveisCriados is { } i)
        {
            AjustarMemoriaWeb(webVisor, ativo == Modulo.Imoveis && i.VistaVisor.Visibility == Visibility.Visible);
            AjustarMemoriaWeb(i.NavegadorGoogleMaps, ativo == Modulo.Imoveis && i.VistaGoogleMaps.Visibility == Visibility.Visible);
            AjustarMemoriaWeb(leitorImoveis, ativo == Modulo.Imoveis && i.VistaRelatorio.Visibility == Visibility.Visible);
        }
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
