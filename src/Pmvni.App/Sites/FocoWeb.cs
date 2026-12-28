using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

internal static class FocoWeb
{
    // Após um await a aba pode ter mudado ou a janela já estar fechando.
    // O WinUI mantém Visibility.Visible no filho de uma página recolhida.
    internal static bool Tentar(WebView2? web, FocusState estado = FocusState.Programmatic)
    {
        try
        {
            if (web is not { IsLoaded: true, XamlRoot.IsHostVisible: true }) return false;
            for (DependencyObject? pai = web; pai is not null; pai = VisualTreeHelper.GetParent(pai))
                if (pai is UIElement { Visibility: Visibility.Collapsed }) return false;
            return web.CoreWebView2 is { IsSuspended: false } && web.Focus(estado);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or NotImplementedException)
        {
            System.Diagnostics.Debug.WriteLine("[foco WebView2] " + e.Message);
            return false;
        }
    }
}
