using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>Glifo vetorial do módulo, compartilhado pelo trilho e pelo cabeçalho.</summary>
public sealed class IconeDeModulo : UserControl
{
    public static readonly DependencyProperty ModuloProperty = DependencyProperty.Register(
        nameof(Modulo), typeof(Modulo), typeof(IconeDeModulo),
        new PropertyMetadata((Modulo)(-1), (o, e) => ((IconeDeModulo)o).Desenhar((Modulo)e.NewValue)));

    public Modulo Modulo
    {
        get => (Modulo)GetValue(ModuloProperty);
        set => SetValue(ModuloProperty, value);
    }

    readonly Microsoft.UI.Xaml.Shapes.Path desenho = new()
    {
        StrokeThickness = 1.2,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
    };

    internal bool Destacado { set => desenho.StrokeThickness = value ? 1.45 : 1.2; }
    internal bool Desenhado => desenho.Data is not null && ActualWidth > 0 && ActualHeight > 0;

    public IconeDeModulo()
    {
        Width = Height = 26;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        IsHitTestVisible = false;
        AutomationProperties.SetAccessibilityView(this, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        Style = (Style)Application.Current.Resources["PmvniGlifoModuloStyle"];
        desenho.SetBinding(Microsoft.UI.Xaml.Shapes.Shape.StrokeProperty,
            new Binding { Source = this, Path = new PropertyPath(nameof(Foreground)) });
        Content = new Viewbox { Child = new Canvas { Width = 24, Height = 24, Children = { desenho } } };
    }

    // As formas mantêm os motivos dos ícones dos módulos, desenhados em uma grade de 24 DIP.
    void Desenhar(Modulo modulo)
    {
        var caminho = modulo switch
        {
            Modulo.Correio => "M3 10L6 7M18 7L21 10M6 12V5Q6 3 8 3H16Q18 3 18 5V12M9 6.5H15M9 9.5H15 M3 10L12 15.5L21 10V19Q21 21 19 21H5Q3 21 3 19Z",
            Modulo.Relatorios => "M6 2.5H14L19.5 8V19.5Q19.5 21.5 17.5 21.5H6Q4 21.5 4 19.5V4.5Q4 2.5 6 2.5Z M14 2.5V7Q14 8 15 8H19.5M7 12H16.5M7 15H16.5M7 18H13",
            Modulo.Despachos => "M18 7V5Q18 3 16 3H6Q4 3 4 5V19Q4 21 6 21H15Q18 21 18 18V16M7 7H14M7 10.5H13M7 14H10 M12.5 15.5L19.5 8.5Q20.2 7.8 21 8.6L22 9.6Q22.8 10.4 22 11.2L15 18L11.5 19Z M18 10L20.5 12.5",
            Modulo.Processos => "M3 20Q2 20 2 18V6Q2 4 4 4H8L11 7H18Q20 7 20 9V10M6 12Q6.4 10 8 10H20.5Q22.3 10 21.8 12L19.8 18.5Q19.4 20 17.8 20H3L6 12Z",
            Modulo.Legislacao => "M3 3H7.5V21H3Z M7.5 3H12V21H7.5M3 7H12M3 17H12 M13 5L17.2 3.6L22.4 19.8L18.2 21.2Z M14.3 9L18.5 7.6M17 17.5L21.2 16.1",
            Modulo.Acompanhamento => "M2.5 21H21.5M4 21V13.5H8V21M10 21V9H14V21M16 21V4H20V21",
            Modulo.Alvaras => "M10 21H5Q3 21 3 19V5Q3 3 5 3H15Q17 3 17 5V10M6 7H14M6 10H13M6 13H9 M22 17A5 5 0 1 1 12 17A5 5 0 1 1 22 17Z M14.8 17L16.4 18.6L19.3 15.6",
            Modulo.Imoveis => "M20 10C20 15 12 22 12 22S4 15 4 10A8 8 0 1 1 20 10Z M7.5 10.5L12 6.5L16.5 10.5M9 9.2V14H15V9.2",
            Modulo.Essencial => "M8 7V5Q8 3.5 9.5 3.5H14.5Q16 3.5 16 5V7M3 7H21Q22 7 22 9V18Q22 20 20 20H4Q2 20 2 18V9Q2 7 3 7Z M2 10.5Q12 15 22 10.5M10 13H14V15.5H10Z",
            Modulo.Gpi => "M2.5 8L12 2.5L21.5 8V9.5H2.5Z M5.5 9.5V18M9.8 9.5V18M14.2 9.5V18M18.5 9.5V18M4 18H20V21H4Z",
            Modulo.Alfresco => "M3 9V8Q3 3 8 3H9Q10 3 10 4V5Q10 10 5 10H4Q3 10 3 9Z M14 9V8Q14 3 19 3H20Q21 3 21 4V5Q21 10 16 10H15Q14 10 14 9Z M3 20V19Q3 14 8 14H9Q10 14 10 15V16Q10 21 5 21H4Q3 21 3 20Z M14 20V19Q14 14 19 14H20Q21 14 21 15V16Q21 21 16 21H15Q14 21 14 20Z",
            Modulo.Ajustes => "M10 3H14L14.5 5.4L16 6.3L18.3 5.5L20.4 9L18.7 10.8V13.2L20.4 15L18.3 18.5L16 17.7L14.5 18.6L14 21H10L9.5 18.6L8 17.7L5.7 18.5L3.6 15L5.3 13.2V10.8L3.6 9L5.7 5.5L8 6.3L9.5 5.4Z M15 12A3 3 0 1 1 9 12A3 3 0 1 1 15 12Z",
            _ => throw new ArgumentOutOfRangeException(nameof(modulo)),
        };
        desenho.Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), caminho);
    }
}
