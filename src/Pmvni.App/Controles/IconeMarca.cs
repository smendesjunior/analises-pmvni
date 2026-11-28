using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>Glifo de marca oficial (2026-11-28): Google Maps e QGIS, monocromáticos como os FontIcon do app (herdam o Foreground), em
/// 16×16 px. O desenho (path de 24×24 do Simple Icons, CC0) está em Recursos/IconesMarcas.xaml como texto; cada ícone monta a sua própria
/// Geometry, reduzida a 2/3, porque uma Geometry do WinUI só pode ser usada por um elemento de cada vez (num Style compartilhado, só o
/// primeiro ícone aparecia). Uso: <c>&lt;local:IconeMarca Marca="GoogleMaps"/&gt;</c> ou <c>Marca="Qgis"</c>.</summary>
public sealed class IconeMarca : PathIcon
{
    public static readonly DependencyProperty MarcaProperty = DependencyProperty.Register(
        nameof(Marca), typeof(string), typeof(IconeMarca), new PropertyMetadata(null, (o, _) => ((IconeMarca)o).Montar()));

    /// <summary>"GoogleMaps" ou "Qgis".</summary>
    public string? Marca
    {
        get => (string?)GetValue(MarcaProperty);
        set => SetValue(MarcaProperty, value);
    }

    /// <summary>Lado do ícone em pixels (16 por padrão, o tamanho dos FontIcon dos botões).</summary>
    public double Lado
    {
        get => lado;
        set { lado = value; Montar(); }
    }
    double lado = 16;

    public IconeMarca()
    {
        Width = Height = 16;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
    }

    void Montar()
    {
        Width = Height = Lado;
        if (Marca is not { Length: > 0 } m || !Application.Current.Resources.TryGetValue("PmvniCaminho" + m, out var caminho) || caminho is not string d)
        {
            Data = null;
            return;
        }
        var g = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), d);
        g.Transform = new ScaleTransform { ScaleX = Lado / 24, ScaleY = Lado / 24 };
        Data = g;
    }
}
