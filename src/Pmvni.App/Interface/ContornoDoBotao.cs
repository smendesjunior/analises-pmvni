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

    Grid? sombraUI;
    Border? luzUI;
    Microsoft.UI.Xaml.Controls.Primitives.ButtonBase? botaoUI;
    long? fichaUI;
    public ContornoDoBotao()
    {
        SizeChanged+=(_,_)=>{Desenhar();AtualizarRelevoUI();};
        Loaded+=(_,_)=>{
            if(Children.Count<2 || Children[0] is not Path fundo || fichaUI!=null)return;
            fichaUI=fundo.RegisterPropertyChangedCallback(Path.FillProperty,(_,_)=>AtualizarRelevoUI());
            AtualizarRelevoUI();
        };
        Unloaded+=(_,_)=>{
            if(fichaUI is long id && Children.Count>0 && Children[0] is Path fundo)fundo.UnregisterPropertyChangedCallback(Path.FillProperty,id);
            fichaUI=null;
            if(botaoUI!=null){
                botaoUI.PointerEntered-=RealcarUI;botaoUI.PointerExited-=RealcarUI;
                botaoUI.PointerCaptureLost-=RealcarUI;
                botaoUI.PointerPressed-=RealcarUI;botaoUI.PointerReleased-=RealcarUI;
                botaoUI=null;
            }
        };
    }
    void RealcarUI(object sender,Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)=>LuzUI();
    void LuzUI(){
        if(botaoUI==null||sombraUI==null||luzUI==null)return;
        sombraUI.Opacity=botaoUI.IsPressed?.12:botaoUI.IsPointerOver?1:.75;
        luzUI.Opacity=botaoUI.IsPressed?.35:botaoUI.IsPointerOver?1:.83;
    }
    DependencyObject? DonoUI(){
        for(var p=VisualTreeHelper.GetParent(this);p!=null;p=VisualTreeHelper.GetParent(p))
            if(p is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase)return p;
        return null;
    }
    void AtualizarRelevoUI()
    {
        if(!IsLoaded||Children.Count<2||ActualHeight<=0||ActualWidth<=0)return;
        var preenchimento=((Path)Children[0]).Fill;
        bool acao=preenchimento is LinearGradientBrush faixa && faixa.GradientStops.Count==2 &&
            AparenciaDoMotor.Pincel(this,"PmvniAcaoUI") is LinearGradientBrush padrao &&
            padrao.GradientStops.Count==2 && (ReferenceEquals(faixa,padrao) ||
            (faixa.GradientStops[0].Color==padrao.GradientStops[0].Color && faixa.GradientStops[1].Color==padrao.GradientStops[1].Color));
        if(!acao){
            if(sombraUI!=null)sombraUI.Visibility=Visibility.Collapsed;
            if(luzUI!=null)luzUI.Visibility=Visibility.Collapsed;
            return;
        }
        if(botaoUI==null && DonoUI() is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase b){
            botaoUI=b;
            b.PointerEntered+=RealcarUI;b.PointerExited+=RealcarUI;
            b.PointerPressed+=RealcarUI;b.PointerReleased+=RealcarUI;
            b.PointerCaptureLost+=RealcarUI;
        }
        if(sombraUI==null){
            sombraUI=new Grid{IsHitTestVisible=false};
            SetZIndex(sombraUI,-1);
            for(int j=6;j>0;j--){
                var tinta=Windows.UI.Color.FromArgb((byte)Math.Round((8-j)*.95),12,21,18);
                sombraUI.Children.Add(new Border{Background=new SolidColorBrush(tinta)});
            }
            luzUI=new Border{BorderThickness=new(1),IsHitTestVisible=false,
                BorderBrush=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(0,1),GradientStops={
                    new GradientStop{Color=Windows.UI.Color.FromArgb(99,255,255,255),Offset=0},
                    new GradientStop{Color=Windows.UI.Color.FromArgb(35,255,255,255),Offset=.48},
                    new GradientStop{Color=Windows.UI.Color.FromArgb(6,255,255,255),Offset=1}}}};
            Children.Add(sombraUI);Children.Add(luzUI);
        }
        sombraUI.Visibility=luzUI!.Visibility=Visibility.Visible;
        sombraUI.Width=luzUI.Width=ActualWidth;
        sombraUI.Height=luzUI.Height=ActualHeight;
        var limiteRaio=Math.Min(ActualHeight/2,ActualWidth/2);
        var raio=Raio.TopLeft>0?Math.Min(Raio.TopLeft,limiteRaio):limiteRaio;
        luzUI.CornerRadius=new(raio);
        for(int j=6;j>0;j--){
            var camada=(Border)sombraUI.Children[6-j];double v=j*.73;
            camada.Margin=new(-v,1,-v,-v*1.55);
            camada.CornerRadius=new(raio+v);
        }
        if(Vidro.MovimentoAtivo){
            sombraUI.OpacityTransition??=new ScalarTransition{Duration=TimeSpan.FromMilliseconds(Ritmo.Sobre)};
            luzUI.OpacityTransition??=new ScalarTransition{Duration=TimeSpan.FromMilliseconds(Ritmo.Sobre)};
        }else{
            sombraUI.OpacityTransition=null;
            luzUI.OpacityTransition=null;
        }
        LuzUI();
    }
    static void AoMudar(DependencyObject alvo, DependencyPropertyChangedEventArgs _) => ((ContornoDoBotao)alvo).Desenhar();

    void Desenhar()
    {
        if (Children.Count < 2 || ActualWidth <= 0 || ActualHeight <= 0) return;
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
