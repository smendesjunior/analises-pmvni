using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Pmvni.App;

/// <summary>Pílulas de ligar e desligar como as do WinStatusBar (correções 2026-11-15): os estados nativos do ToggleButton/AppBarToggleButton,
/// cantos inteiramente arredondados e, quando ligado, o fundo na cor de destaque do Windows (o botão "acende"). Usadas onde o botão
/// mostra um estado: filtros do painel de seções, ferramentas do editor de figuras e os botões de alternar da faixa.</summary>
public static class Pilulas
{
    /// <summary>ToggleButton comum (filtros, ferramentas): 32 px de altura, raio 8, ligado = destaque do sistema (padrão do WinUI).</summary>
    public static void Estilizar(ToggleButton b)
    {
        b.ClearValue(Control.BackgroundProperty);
        b.ClearValue(Control.ForegroundProperty);
        b.ClearValue(Control.BorderBrushProperty);
        b.Height = 32;
        b.MinHeight = 0;
        b.MinWidth = 0;
        b.Padding = new Thickness(11, 0, 12, 0);
        b.CornerRadius = (CornerRadius)Application.Current.Resources["ControlCornerRadius"];
        b.VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>O modo marcado usa os recursos de seleção do tema (ferramentas do editor de figuras).</summary>
    public static void Estilizar(AppBarToggleButton b)
    {
        b.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioFaixa"];
    }

    /// <summary>Os botões de alternar da faixa (Painel lateral, Janela do grupo, Marcas…) têm o formato e o tamanho dos outros botões
    /// (28/11/2026): ligado não pinta o fundo; o estado aparece pelo visto no lugar do ícone (como "Original"), e o hover é o mesmo.</summary>
    public static void EstilizarNaFaixa(AppBarToggleButton b)
    {
        b.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioFaixa"];
        var r = Application.Current.Resources;
        foreach (var (marcado, normal) in new[]
                 {
                     ("AppBarToggleButtonBackgroundChecked", "AppBarButtonBackground"),
                     ("AppBarToggleButtonBackgroundCheckedPointerOver", "AppBarButtonBackgroundPointerOver"),
                     ("AppBarToggleButtonBackgroundCheckedPressed", "AppBarButtonBackgroundPressed"),
                     ("AppBarToggleButtonBackgroundCheckedDisabled", "AppBarButtonBackgroundDisabled"),
                     ("AppBarToggleButtonForegroundChecked", "AppBarButtonForeground"),
                     ("AppBarToggleButtonForegroundCheckedPointerOver", "AppBarButtonForegroundPointerOver"),
                     ("AppBarToggleButtonForegroundCheckedPressed", "AppBarButtonForegroundPressed"),
                     ("AppBarToggleButtonBorderBrushChecked", "AppBarButtonBorderBrush"),
                     ("AppBarToggleButtonBorderBrushCheckedPointerOver", "AppBarButtonBorderBrushPointerOver"),
                     ("AppBarToggleButtonBorderBrushCheckedPressed", "AppBarButtonBorderBrushPressed"),
                 })
            if (r.TryGetValue(normal, out var pincel)) b.Resources[marcado] = pincel;
        if (b.Icon is FontIcon icone)
        {
            var glifo = icone.Glyph;
            void Indicar() => icone.Glyph = b.IsChecked == true ? Glifos.Marca : glifo;
            b.Checked += (_, _) => Indicar();
            b.Unchecked += (_, _) => Indicar();
            Indicar();
        }
    }
}
