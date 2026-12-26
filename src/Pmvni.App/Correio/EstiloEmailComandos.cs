using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;

namespace Pmvni.App;

/// <summary>Conserva o comando nativo, inclusive o comportamento no menu de overflow.</summary>
internal static class EstiloEmailComandos
{
    const string ChaveDaMarca = "PmvniMarcaDoComando";

    internal static void Marcar(Control comando, Marca? marca)
    {
        comando.ActualThemeChanged -= Pintar;
        if (marca == null)
        {
            if (!comando.Resources.ContainsKey(ChaveDaMarca)) return;
            comando.Resources.Remove(ChaveDaMarca);
        }
        else
        {
            comando.Resources[ChaveDaMarca] = marca;
            comando.ActualThemeChanged += Pintar;
        }
        Pintar(comando, null);
    }

    static void Pintar(FrameworkElement elemento, object? _)
    {
        if (elemento is not Control comando) return;
        // Na faixa, o destaque pertence ao ícone. O botão conserva integralmente o estilo,
        // a área de foco e os estados de interação dos comandos vizinhos.
        if (comando is AppBarButton botao)
        {
            if (botao.Icon is FontIcon simbolo)
            {
                if (botao.Resources.TryGetValue(ChaveDaMarca, out var dado) && dado is Marca ativa &&
                    !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
                    simbolo.Foreground = CoresEmail.Paleta(ativa.Etiqueta, botao.ActualTheme).Texto;
                else simbolo.ClearValue(IconElement.ForegroundProperty);
            }
            return;
        }
        if (!comando.Resources.TryGetValue(ChaveDaMarca, out var valor) || valor is not Marca marca ||
            new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
        {
            comando.ClearValue(Control.BackgroundProperty);
            comando.ClearValue(Control.BorderBrushProperty);
            comando.ClearValue(Control.ForegroundProperty);
            comando.ClearValue(Control.BorderThicknessProperty);
            comando.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioFaixa"];
            return;
        }
        var (fundo, contorno, texto) = CoresEmail.Paleta(marca.Etiqueta, comando.ActualTheme);
        comando.Background = fundo;
        comando.BorderBrush = contorno;
        comando.Foreground = texto;
        comando.BorderThickness = MotorInterface.Borda;
        comando.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioFaixa"];
    }
}
