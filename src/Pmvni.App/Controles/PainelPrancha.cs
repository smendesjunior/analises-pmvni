using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

internal static class PainelPrancha
{
    internal static Border Separador() => new()
    {
        Style = (Style)Application.Current.Resources["PmvniDivisoriaGrupoCabecalho"],
        Margin = new Thickness(6, 6, 6, 6), Height = 20, VerticalAlignment = VerticalAlignment.Center,
    };

    static Grid ComSombraSuperior(Border faixa)
    {
        var sombra = new Border { Style = (Style)Application.Current.Resources["PmvniSombraTopoFaixa"] };
        sombra.Margin = GeometriaDoMotor.MargemSombra(faixa, sombra);
        return new Grid { Children = { sombra, faixa } };
    }

    internal static Grid FaixaDaJanela(string titulo, string glifo, FrameworkElement comandos,
        FrameworkElement? abas = null, FrameworkElement? estado = null)
    {
        var estilos = Application.Current.Resources;
        var topo = new Grid { MinHeight = 38, Margin = new Thickness(10, 2, 10, 2), ColumnSpacing = 9 };
        topo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topo.ColumnDefinitions.Add(new ColumnDefinition());
        var identidade = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 9,
            VerticalAlignment = VerticalAlignment.Center };
        identidade.Children.Add(new FontIcon { Glyph = glifo, Style = (Style)estilos["PmvniIconeAcao"], FontSize = Tipografia.Glifo20 });
        identidade.Children.Add(Titulo(titulo));
        topo.Children.Add(identidade);
        if (abas is not null)
        {
            identidade.Children.Add(Separador());
            Grid.SetColumn(abas, 1);
            topo.Children.Add(abas);
        }
        if (estado is not null)
        {
            topo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(estado, 2);
            topo.Children.Add(estado);
        }
        var corpo = new Border { Style = (Style)estilos["PmvniPainelComandosFaixa"],
            Padding = GeometriaDoMotor.RecuoFaixa, CornerRadius = GeometriaDoMotor.RaioPainelComandos,
            Child = comandos };
        return ComSombraSuperior(new Border
        {
            Style = (Style)estilos["PmvniAjusteGrupo"], Margin = new Thickness(12, 8, 12, 0),
            BorderThickness = MotorInterface.BordaSemTopo,
            CornerRadius = GeometriaDoMotor.RaioFaixa(true),
            Child = new StackPanel { Children = { topo, corpo } }
        });
    }

    internal static void EstilarComandos(CommandBar barra)
    {
        barra.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        barra.OverflowButtonVisibility = CommandBarOverflowButtonVisibility.Auto;
        barra.VerticalAlignment = VerticalAlignment.Center;
        FaixaDeOpcoes.PrepararMaisComandos(barra);
        foreach (var comando in barra.PrimaryCommands)
        {
            if (comando is not Control botao || botao is not (AppBarButton or AppBarToggleButton)) continue;
            if (botao is AppBarToggleButton alternador)
            {
                Pilulas.EstilizarNaFaixa(alternador);
                FaixaDeOpcoes.DimensionarAlternador(alternador, barra);
            }
            botao.Height = MotorInterface.Altura;
            botao.VerticalAlignment = VerticalAlignment.Center;
            botao.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioFaixa"];
            if (botao is AppBarButton { LabelPosition: CommandBarLabelPosition.Collapsed })
                botao.Width = GeometriaDoMotor.LarguraComando;
            FaixaDeOpcoes.AlinharRotulo(botao);
        }
    }

    internal static Grid Faixa(CommandBar barra)
    {
        EstilarComandos(barra);
        return ComSombraSuperior(new Border
        {
            Style = (Style)Application.Current.Resources["PmvniAjusteGrupo"],
            Margin = new Thickness(12, 4, 12, 0), Padding = GeometriaDoMotor.RecuoFaixa,
            CornerRadius = GeometriaDoMotor.RaioBarra, Child = barra,
        });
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
        Text = texto, Style = (Style)Application.Current.Resources["PmvniTextoForte"],
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    internal static void Dimensionar(Window janela, Window? origem = null)
    {
        var referencia = origem ?? janela;
        var area = DisplayArea.GetFromWindowId(referencia.AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var escala = (referencia.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1;
        var largura = (int)Math.Min(1536 * escala, area.Width * .94);
        var altura = (int)Math.Min(960 * escala, area.Height * .94);
        // 2026-11-29: centraliza na área de trabalho. Só o Resize mantinha o canto da posição padrão do Windows e, com 94% da tela de
        // largura, a borda direita (painel lateral, "Cancelar") ficava fora do monitor.
        janela.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(area.X + (area.Width - largura) / 2, area.Y + (area.Height - altura) / 2, largura, altura));
    }
}
