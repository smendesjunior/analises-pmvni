using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Pmvni.App;

/// <summary>O Canvas não participa da medida do rótulo. O traçado em DIP acompanha as duas
/// dimensões reais, sem esticar um círculo para obter uma pílula nem recortar pixels.</summary>
public sealed class ContornoDoBotao : Canvas
{
    public static readonly DependencyProperty RaioProperty = DependencyProperty.Register(
        nameof(Raio), typeof(CornerRadius), typeof(ContornoDoBotao), new PropertyMetadata(new CornerRadius(), AoMudar));
    public CornerRadius Raio { get => (CornerRadius)GetValue(RaioProperty); set => SetValue(RaioProperty, value); }

    public static readonly DependencyProperty EspessuraProperty = DependencyProperty.Register(
        nameof(Espessura), typeof(Thickness), typeof(ContornoDoBotao), new PropertyMetadata(new Thickness(), AoMudar));
    public Thickness Espessura { get => (Thickness)GetValue(EspessuraProperty); set => SetValue(EspessuraProperty, value); }

    public static readonly DependencyProperty PreenchimentoProperty = DependencyProperty.Register(
        nameof(Preenchimento), typeof(BackgroundSizing), typeof(ContornoDoBotao),
        new PropertyMetadata(BackgroundSizing.InnerBorderEdge, AoMudar));
    public BackgroundSizing Preenchimento
    {
        get => (BackgroundSizing)GetValue(PreenchimentoProperty);
        set => SetValue(PreenchimentoProperty, value);
    }

    public ContornoDoBotao() => SizeChanged += (_, _) => Desenhar();
    static void AoMudar(DependencyObject alvo, DependencyPropertyChangedEventArgs _) => ((ContornoDoBotao)alvo).Desenhar();

    void Desenhar()
    {
        if (Children.Count != 2 || ActualWidth <= 0 || ActualHeight <= 0) return;
        var fundo = (Path)Children[0];
        var borda = (Path)Children[1];
        var espessura = Espessura;
        var recuo = espessura;
        if (Preenchimento == BackgroundSizing.OuterBorderEdge)
        {
            // A borda opaca já cobre a extremidade. Sobrepor duas vezes o mesmo
            // arco escureceria os pixels de cobertura parcial nas tangentes.
            recuo = borda.Fill is SolidColorBrush { Color.A: 255, Opacity: 1 }
                ? new Thickness(espessura.Left / 2, espessura.Top / 2, espessura.Right / 2, espessura.Bottom / 2)
                : default;
        }
        fundo.Data = new PathGeometry { Figures = { Tracar(recuo) } };
        if (espessura == default)
        {
            borda.Data = null;
            return;
        }
        borda.Data = new PathGeometry { FillRule = FillRule.EvenOdd, Figures = { Tracar(default), Tracar(espessura) } };
    }

    PathFigure Tracar(Thickness recuo)
    {
        var pontos = new PointCollection();
        double limite = Math.Min(ActualWidth, ActualHeight) / 2;
        double direita = ActualWidth - recuo.Right, baixo = ActualHeight - recuo.Bottom;
        void Canto(double x, double y, double raio, int sx, int sy)
        {
            raio = Math.Min(raio, limite);
            var rx = Math.Max(0, raio - (sx < 0 ? recuo.Left : recuo.Right));
            var ry = Math.Max(0, raio - (sy < 0 ? recuo.Top : recuo.Bottom));
            if (rx == 0 || ry == 0) { pontos.Add(new Point(x, y)); return; }
            foreach (var (u, v) in GeometriaDoMotor.ArcoDoBotao)
            {
                var (a, b) = sx == sy ? (u, v) : (v, u);
                pontos.Add(new Point(x - sx * rx * (1 - a), y - sy * ry * (1 - b)));
            }
        }
        var r = Raio;
        Canto(recuo.Left, recuo.Top, r.TopLeft, -1, -1);
        Canto(direita, recuo.Top, r.TopRight, 1, -1);
        Canto(direita, baixo, r.BottomRight, 1, 1);
        Canto(recuo.Left, baixo, r.BottomLeft, -1, 1);
        var inicio = pontos[0];
        pontos.RemoveAt(0);
        return new PathFigure { StartPoint = inicio, IsClosed = true, IsFilled = true,
            Segments = { new PolyLineSegment { Points = pontos } } };
    }
}
