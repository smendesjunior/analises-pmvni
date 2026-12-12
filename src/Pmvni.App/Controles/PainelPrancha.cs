using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

internal static class PainelPrancha
{
    internal static Border Faixa(CommandBar barra, FrameworkElement? conteudo = null)
    {
        barra.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        barra.OverflowButtonVisibility = CommandBarOverflowButtonVisibility.Auto;
        barra.Resources["AppBarThemeCompactHeight"] = 36d;
        barra.Resources["AppBarButtonInnerBorderMargin"] = new Thickness(0);
        return new Border
        {
            Style = (Style)Application.Current.Resources["PmvniAjusteGrupo"],
            Margin = new Thickness(12, 4, 12, 0), Padding = new Thickness(6, 3, 6, 3),
            CornerRadius = new CornerRadius(8), Child = conteudo ?? barra,
        };
    }

    internal static Grid Cartao()
        => new() { Style = (Style)Application.Current.Resources["PmvniPainelLateral"] };

    internal static Grid Quadro(FrameworkElement titulo, FrameworkElement conteudo, string glifo)
    {
        var cartao = Cartao();
        cartao.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cartao.RowDefinitions.Add(new RowDefinition());
        var faixa = new Grid { ColumnSpacing = 10, Padding = new Thickness(16, 12, 16, 12) };
        faixa.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        faixa.ColumnDefinitions.Add(new ColumnDefinition());
        faixa.Children.Add(new FontIcon { Glyph = glifo, Style = (Style)Application.Current.Resources["PmvniIconeAcao"] });
        Grid.SetColumn(titulo, 1);
        faixa.Children.Add(titulo);
        cartao.Children.Add(faixa);
        Grid.SetRow(conteudo, 1);
        cartao.Children.Add(conteudo);
        return cartao;
    }

    internal static TextBlock Titulo(string texto) => new()
    {
        Text = texto, Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    internal static void Dimensionar(Window janela)
    {
        var area = DisplayArea.GetFromWindowId(janela.AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var escala = (janela.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1;
        var largura = (int)Math.Min(1536 * escala, area.Width * .94);
        var altura = (int)Math.Min(960 * escala, area.Height * .94);
        // 2026-11-29: centraliza na área de trabalho. Só o Resize mantinha o canto da posição padrão do Windows e, com 94% da tela de
        // largura, a borda direita (painel lateral, "Cancelar") ficava fora do monitor.
        janela.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(area.X + (area.Width - largura) / 2, area.Y + (area.Height - altura) / 2, largura, altura));
    }
}
