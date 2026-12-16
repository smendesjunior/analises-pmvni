using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace Pmvni.App;

/// <summary>Suspende só a página de um portal municipal fora da tela. Não recarrega nem navega ao voltar.</summary>
internal sealed class NavegadorSite : IDisposable
{
    readonly DispatcherTimer ocioso;
    readonly Func<bool> ocupado;
    bool fechado, suspendendo;
    internal WebView2 Web { get; }
    internal CoreWebView2? CoreWebView2 => Web.CoreWebView2;
    internal bool Indisponivel
    {
        get
        {
            // Um processo do navegador pode terminar entre a troca de módulo e a leitura do selo.
            try { return fechado || suspendendo || CoreWebView2 is not { IsSuspended: false }; }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException or NotImplementedException)
            { return true; }
        }
    }

    internal NavegadorSite(WebView2 web, Func<bool> ocupado, TimeSpan? espera = null)
    {
        Web = web;
        this.ocupado = ocupado;
        ocioso = new DispatcherTimer { Interval = espera ?? TimeSpan.FromMinutes(1) };
        ocioso.Tick += AoFicarOcioso;
    }

    internal void Exibir(bool ativo)
    {
        if (fechado) return;
        Web.Visibility = ativo ? Visibility.Visible : Visibility.Collapsed;
        if (ativo) Retomar();
        else if (!ocioso.IsEnabled && !Indisponivel) ocioso.Start();
    }

    // A saída, a gravação de cookies e o login manual também podem precisar da página oculta.
    internal void Retomar()
    {
        if (fechado) return;
        ocioso.Stop();
        try { if (CoreWebView2 is { IsSuspended: true } core) core.Resume(); }
        catch (Exception e) when (e is not OutOfMemoryException) { RegistroErros.Gravar("sites.retomar", e); }
        if (Web.Visibility == Visibility.Collapsed) ocioso.Start();
    }

    async void AoFicarOcioso(object? sender, object e)
    {
        if (fechado || suspendendo || Web.Visibility != Visibility.Collapsed) return;
        try
        {
            if (ocupado() || JanelaPopupSite.Abertas > 0 || CoreWebView2 is not { } core || core.IsDocumentPlayingAudio) return;
            suspendendo = true;
            ocioso.Stop();
            var aceitou = await core.TrySuspendAsync();
            if (fechado) return;
            // A troca de módulo pode ter ocorrido durante a chamada ao WebView2.
            if (Web.Visibility == Visibility.Visible || ocioso.IsEnabled || ocupado() || JanelaPopupSite.Abertas > 0) Retomar();
            else if (!aceitou) ocioso.Start();
        }
        catch (Exception erro) when (erro is not OutOfMemoryException)
        {
            // A suspensão é opcional. Uma recusa do runtime não fecha a página do usuário.
            ocioso.Stop();
            if (!fechado) RegistroErros.Gravar("sites.suspender", erro);
        }
        finally { suspendendo = false; }
    }

    public void Dispose()
    {
        if (fechado) return;
        fechado = true;
        ocioso.Stop();
        ocioso.Tick -= AoFicarOcioso;
        Web.Close();
    }
}
