using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>Parte visual de ProgressRing. Mantém a automação, os nomes, os limites e
/// o ciclo de vida dos controles nativos, inclusive nas pílulas de 14 DIP.</summary>
public sealed partial class ArcoDoMotor : Grid
{
    readonly Grid disco = new() { Width = 100, Height = 100 };
    readonly Ellipse fundo = new() { Margin = new Thickness(9), Opacity = .19 };
    readonly Microsoft.UI.Xaml.Shapes.Path arco = new() { StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
    readonly Ellipse ponta = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly ArcSegment curva = new() { Size = new Size(41, 41), SweepDirection = SweepDirection.Clockwise };
    readonly List<(DependencyProperty Propriedade, long Token)> escutas = [];
    ProgressRing? dono;
    bool girando;
    XamlRoot? raiz;

    public ArcoDoMotor()
    {
        IsHitTestVisible = false;
        arco.Data = new PathGeometry { Figures = { new PathFigure { StartPoint = new Point(50, 9), Segments = { curva } } } };
        disco.Children.Add(fundo);
        disco.Children.Add(arco);
        disco.Children.Add(ponta);
        Children.Add(new Viewbox { Child = disco });
        Loaded += Ligar;
        Unloaded += Desligar;
        SizeChanged += (_, _) => Atualizar();
    }

    void Ligar(object sender, RoutedEventArgs e)
    {
        for (var p = VisualTreeHelper.GetParent(this); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is ProgressRing controle)
            {
                dono = controle;
                break;
            }
        if (dono == null) return;
        foreach (var dp in new[] { ProgressRing.IsActiveProperty, ProgressRing.IsIndeterminateProperty,
            ProgressRing.MinimumProperty, ProgressRing.MaximumProperty, ProgressRing.ValueProperty,
            Control.ForegroundProperty, VisibilityProperty })
            escutas.Add((dp, dono.RegisterPropertyChangedCallback(dp, (_, _) => Atualizar())));
        raiz = XamlRoot;
        raiz.Changed += MudouRaiz;
        AparenciaDoMotor.MovimentoMudou += Atualizar;
        Atualizar();
    }

    void MudouRaiz(XamlRoot sender, XamlRootChangedEventArgs args) => Atualizar();

    void Desligar(object sender, RoutedEventArgs e)
    {
        if (dono == null) return;
        AparenciaDoMotor.MovimentoMudou -= Atualizar;
        if (raiz != null) raiz.Changed -= MudouRaiz;
        raiz = null;
        foreach (var (dp, token) in escutas) dono.UnregisterPropertyChangedCallback(dp, token);
        escutas.Clear();
        Girar(false);
        dono = null;
    }

    void Atualizar()
    {
        if (dono == null) return;
        var ativo = dono.IsActive && dono.Visibility == Visibility.Visible;
        disco.Visibility = ativo ? Visibility.Visible : Visibility.Collapsed;
        Girar(ativo && dono.IsIndeterminate && Movimento.Permitido && raiz?.IsHostVisible == true);
        if (!ativo) return;
        var fracao = dono.IsIndeterminate ? .317 :
            dono.Maximum > dono.Minimum ? Math.Clamp((dono.Value - dono.Minimum) / (dono.Maximum - dono.Minimum), 0, 1) : 0;
        var angulo = Math.Min(.99999, fracao) * Math.Tau;
        var fim = new Point(50 + 41 * Math.Sin(angulo), 50 - 41 * Math.Cos(angulo));
        var espessura = ActualWidth <= 21 ? 10 : 7;
        arco.StrokeThickness = fundo.StrokeThickness = espessura;
        arco.Stroke = fundo.Stroke = ponta.Fill = dono.Foreground;
        curva.Point = fim;
        curva.IsLargeArc = fracao > .5;
        ponta.Width = ponta.Height = espessura * 1.56;
        ponta.Margin = new Thickness(fim.X - ponta.Width / 2, fim.Y - ponta.Height / 2, 0, 0);
        ponta.Visibility = arco.Visibility = fracao > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Girar(bool ligar)
    {
        if (girando == ligar) return;
        girando = ligar;
        var v = ElementCompositionPreview.GetElementVisual(disco);
        if (!ligar)
        {
            v.StopAnimation(nameof(v.RotationAngleInDegrees));
            v.RotationAngleInDegrees = 0;
            return;
        }
        v.CenterPoint = new Vector3(50, 50, 0);
        var giro = v.Compositor.CreateScalarKeyFrameAnimation();
        giro.InsertKeyFrame(0, 0);
        giro.InsertKeyFrame(1, 360, v.Compositor.CreateLinearEasingFunction());
        giro.Duration = TimeSpan.FromMilliseconds(1180);
        giro.IterationBehavior = AnimationIterationBehavior.Forever;
        v.StartAnimation(nameof(v.RotationAngleInDegrees), giro);
    }
}
