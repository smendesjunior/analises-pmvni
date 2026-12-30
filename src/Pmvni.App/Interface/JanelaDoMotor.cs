using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>
/// Configuração central de todas as janelas auxiliares e flutuantes do Editor.
/// Alterar o ícone, o material de fundo, os balões ou o tema das janelas aqui
/// alcança todas as janelas secundárias e flutuantes sem repetir código.
/// </summary>
internal static class JanelaDoMotor
{
    /// <summary>Configura uma janela secundária do Editor com ícone, tema, Mica, fundo padrão e balões do motor.</summary>
    internal static void Configurar(Window janela, FrameworkElement raiz, ElementTheme tema,
        bool mica = true, bool fundoPadrao = true, FrameworkElement? acompanharTemaDe = null)
    {
        MainWindow.AplicarIconeDaJanela(janela);
        if (fundoPadrao && raiz.Style is null)
            raiz.Style = (Style)Application.Current.Resources["PmvniFundoJanelaStyle"];
        if (mica && janela.SystemBackdrop is null)
            janela.SystemBackdrop = new MicaBackdrop();
        raiz.RequestedTheme = tema;
        if (!ReferenceEquals(janela.Content, raiz))
            janela.Content = raiz;
        Baloes.Instalar(janela);
        AparenciaDoMotor.Acompanhar(janela, raiz);
        if (acompanharTemaDe is not null)
        {
            void AoMudarTema(FrameworkElement origem, object _) => raiz.RequestedTheme = origem.ActualTheme;
            acompanharTemaDe.ActualThemeChanged += AoMudarTema;
            janela.Closed += (_, _) => acompanharTemaDe.ActualThemeChanged -= AoMudarTema;
        }
    }

    /// <summary>Configura uma janela flutuante com acrílico do motor, recorte arredondado, sombra própria e barra de título integrada.</summary>
    internal static void ConfigurarFlutuante(Window janela, FrameworkElement painel, Func<double> raioDaBase,
        Action<bool, bool>? aoAtualizarMaterial = null, FrameworkElement? acompanharTemaDe = null)
    {
        MainWindow.AplicarIconeDaJanela(janela);
        if (acompanharTemaDe is not null)
        {
            painel.RequestedTheme = acompanharTemaDe.ActualTheme;
            void AoMudarTema(FrameworkElement origem, object _) => painel.RequestedTheme = origem.ActualTheme;
            acompanharTemaDe.ActualThemeChanged += AoMudarTema;
            janela.Closed += (_, _) => acompanharTemaDe.ActualThemeChanged -= AoMudarTema;
        }
        if (!ReferenceEquals(janela.Content, painel))
            janela.Content = painel;
        var moldura = MolduraFlutuante.Acompanhar(janela, painel, raioDaBase);
        var barra = AppWindowTitleBar.IsCustomizationSupported() ? janela.AppWindow.TitleBar : null;
        MaterialFlutuante.Acompanhar(janela, painel, (acrilico, altoContraste) =>
        {
            aoAtualizarMaterial?.Invoke(acrilico, altoContraste);
            moldura();
            if (barra is null) return;
            var tema = altoContraste ? TitleBarTheme.Legacy :
                painel.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
            if (barra.PreferredTheme != tema) barra.PreferredTheme = tema;
            barra.ButtonBackgroundColor = barra.ButtonInactiveBackgroundColor =
                altoContraste ? null : Microsoft.UI.Colors.Transparent;
        });
        Baloes.Instalar(janela);
        AparenciaDoMotor.Acompanhar(janela, painel);
    }
}
