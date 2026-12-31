using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using System.Numerics;
using Windows.UI;
using TracoUI=Microsoft.UI.Xaml.Shapes.Path;
namespace Pmvni.App;
internal static class Vidro
{
    static Func<string,double>? medida;
    static Func<string,SolidColorBrush>? cor;
    static Func<bool>? animar;
    internal static bool Pronto=>medida!=null;
    internal static bool MovimentoAtivo=>Movimento.Permitido && animar?.Invoke()!=false;
    internal static void Iniciar(Func<string,double> m,Func<string,SolidColorBrush> c,Func<bool> a){medida=m;cor=c;animar=a;}
    internal static double N(string k,double v)=>medida?.Invoke(k)??v;
    internal static SolidColorBrush C(string k)=>cor?.Invoke(k)??new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    internal static void Tipo(TextBlock t,double n,ushort peso=400,bool titulo=false,bool corDoEstilo=false){
        t.FontFamily=new(titulo?"Segoe UI Variable Display, Segoe UI":"Segoe UI Variable Text, Segoe UI");t.FontSize=n;
        t.FontWeight=new(){Weight=peso};
        if (!corDoEstilo) t.Foreground=C(titulo?"TomTitulo":"Texto");
    }
    internal static LinearGradientBrush Borda(){
        var b=new LinearGradientBrush{StartPoint=new(.5,0),EndPoint=new(.5,1)};
        foreach(var (o,k) in new[]{(0d,"Topo"),(.12,"Reflexo"),(.86,"Reflexo"),(1d,"Interior")})b.GradientStops.Add(new GradientStop{Offset=o,Color=C(k).Color});
        return b;
    }
    internal static Brush Fundo(string tom){
        var tinta=C(tom);
        if(C("Texto").Color.R>=128 || !AparenciaDoMotor.VidroAtivo)return tinta;
        var b=new LinearGradientBrush{StartPoint=new(0,0),EndPoint=new(.88,1)};
        var c=tinta.Color;var luz=Math.Clamp(N("Luz",1),0,1.2)*(AparenciaDoMotor.Vidro/100d);
        foreach(var (o,p) in new[]{(0d,.58),(.19,.18),(.47,0d),(.73,.02),(1d,.23)}){
            byte Luz(byte v)=>(byte)(v+(255-v)*p*luz);
            b.GradientStops.Add(new(){Offset=o,Color=Color.FromArgb((byte)(c.A+(255-c.A)*p*luz*.65),Luz(c.R),Luz(c.G),Luz(c.B))});
        }
        return b;
    }
    internal static double EscalaUI { get; private set; }=1;
    internal static double Alinhar(double v)=>Math.Round(v*EscalaUI,MidpointRounding.AwayFromZero)/EscalaUI;
    internal static double Filete=>Alinhar(1);
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Grid,GeometriaUI> moldurasUI=new();
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Border,GeometriaUI> caixasUI=new();
    sealed record GeometriaUI(double Raio,double Forca,string Tinta,bool Noite=false,double Escala=0,Color CorAro=default);
    internal static void EscalaDaJanela(double escala){
        if(!double.IsFinite(escala)||escala<=0||EscalaUI==escala)return;
        EscalaUI=escala;
        foreach(var (b,geo) in caixasUI){
            b.BorderThickness=new(Filete);
            b.CornerRadius=new(Alinhar(geo.Raio));
        }
        foreach(var (g,geo) in moldurasUI.ToArray()) Aro(g,geo.Raio,geo.Forca,geo.Tinta);
    }
    internal static void Cartao(Border b,string tom="Vidro",double r=0,double sombra=5){
        var raio=r>0?r:N("RaioCartao",17);
        caixasUI.AddOrUpdate(b,new(raio,sombra,tom));
        b.UseLayoutRounding=true;b.BorderThickness=new(Filete);b.CornerRadius=new(Alinhar(raio));b.BorderBrush=Borda();b.Background=tom is "Papel" or "Painel"?C(tom):Fundo(tom);
        b.Shadow=null;b.Translation=Vector3.Zero;
    }
    // Filete externo e sombra distribuídos fora da caixa, sem retirar espaço interno.
    internal static void Aro(Grid fundo,double raio,double profundidade=1,string tinta="Aro"){
        bool noite=C("Texto").Color.R>128;
        var corAro=C(tinta);
        var estado=new GeometriaUI(raio,profundidade,tinta,noite,EscalaUI,corAro.Color);
        if(moldurasUI.TryGetValue(fundo,out var anterior)&&anterior==estado&&fundo.Children.Count==7)return;
        moldurasUI.AddOrUpdate(fundo,estado);
        var raioAlinhado=Alinhar(raio);
        fundo.UseLayoutRounding=true;fundo.IsHitTestVisible=false;
        double forca=Math.Clamp(N("IntensidadeSombra",1),0,3)*profundidade;
        bool reutilizar=fundo.Children.Count==7&&fundo.Children.All(c=>c is Border);
        if(!reutilizar)fundo.Children.Clear();
        for(int j=6;j>=1;j--){
            var a=(byte)Math.Clamp(Math.Round((noite?5:1.65)*(7-j)*forca),0,100);
            var corSombra=Color.FromArgb(a,12,15,26);
            double v=Alinhar(j*.86);
            var margem=new Thickness(-v,Filete,-v,-Alinhar(j*.86*1.47));
            var canto=new CornerRadius(raioAlinhado+v);
            var idx=6-j;
            if(reutilizar&&(Border)fundo.Children[idx] is { } camada){
                camada.BorderThickness=new(Filete);camada.CornerRadius=canto;camada.Margin=margem;
                if(camada.BorderBrush is SolidColorBrush sb)sb.Color=corSombra;
                else camada.BorderBrush=new SolidColorBrush(corSombra);
            }else{
                fundo.Children.Add(new Border{UseLayoutRounding=true,BorderThickness=new(Filete),
                    BorderBrush=new SolidColorBrush(corSombra),CornerRadius=canto,Margin=margem});
            }
        }
        var cantoAro=new CornerRadius(raioAlinhado+Filete);
        var margemAro=new Thickness(-Filete);
        if(reutilizar&&(Border)fundo.Children[6] is { } aro){
            aro.Margin=margemAro;aro.BorderThickness=new(Filete);aro.BorderBrush=corAro;aro.CornerRadius=cantoAro;
        }else{
            fundo.Children.Add(new Border{Margin=margemAro,UseLayoutRounding=true,BorderThickness=new(Filete),BorderBrush=corAro,CornerRadius=cantoAro});
        }
    }
    internal static Grid Moldura(FrameworkElement b,double sombra=1,double raio=0){
        var g=new Grid();var baseUI=new Grid();Aro(baseUI,raio>0?raio:N("RaioCartao",17),sombra);
        g.Children.Add(baseUI);g.Children.Add(b);return g;
    }
    internal static readonly string[] formas=[
    "M3 3H10V10H3Z M14 3H21V10H14Z M3 14H10V21H3Z M14 14H21V21H14Z",
    "M3 6L5 8L9 4 M13 5H21 M13 12H21 M13 19H21 M3 17L5 19L9 15",
    "M5 21V15 M12 21V3 M19 21V9",
    "M14 2H6Q4 2 4 4V20Q4 22 6 22H18Q20 22 20 20V8L14 2V8H20 M8 9H10 M8 13H16 M8 17H16",
    "M3 3V21H21 M7 16C10 1 16 23 20 5",
    "M3 4V10H9 M3.5 10A9 9 0 1 1 4 16 M12 7V12L16 14",
    "M2 17V6Q2 4 4 4H9L12 7H18Q20 7 20 9V11 M2 18L5 11H22L19 19Q19 20 17 20H4Q2 20 2 18Z",
    "M5 12H19 M12 5V19","M5 3L20 12L5 21Z","M6 6L18 18 M18 6L6 18","M6 9L12 15L18 9",
    "M8 5V19 M16 5V19","M4 12H20 M11 5L4 12L11 19","M4 12H20 M13 5L20 12L13 19",
    "M10 5H3 M12 19H3 M14 3V7 M16 17V21 M21 12H12 M21 19H16 M21 5H14 M8 10V14 M8 12H3",
    "M20.985 12.486a9 9 0 1 1 -9.473 -9.472c.405 -.022 .617 .46 .402 .803a6 6 0 0 0 8.268 8.268c.344 -.215 .825 -.004 .803 .401",
    "M12 8A4 4 0 1 0 12 16A4 4 0 1 0 12 8 M12 2V4 M12 20V22 M4.93 4.93L6.34 6.34 M17.66 17.66L19.07 19.07 M2 12H4 M20 12H22 M6.34 17.66L4.93 19.07 M19.07 4.93L17.66 6.34"];
    internal static Viewbox Icone(int i,double lado,Brush tinta){
        var path=new TracoUI{Data=(Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry),formas[i]),Stroke=tinta,StrokeThickness=1.65,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round};
        if(i==8)path.Fill=tinta;
        var v=new Viewbox{Width=lado,Height=lado,UseLayoutRounding=true,VerticalAlignment=VerticalAlignment.Center,Child=new Canvas{Width=24,Height=24,Children={path}}};
        AutomationProperties.SetAccessibilityView(v,Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);return v;
    }
    internal static void Mover(FrameworkElement e,string prop,float de,float para,double ms,int atraso=0,bool painel=false){
        if(!MovimentoAtivo||ms<=0)return;
        var v=ElementCompositionPreview.GetElementVisual(e);var c=v.Compositor;
        if(prop.StartsWith("Translation"))ElementCompositionPreview.SetIsTranslationEnabled(e,true);
        var a=c.CreateScalarKeyFrameAnimation();a.Duration=TimeSpan.FromMilliseconds(ms);a.DelayTime=TimeSpan.FromMilliseconds(atraso);
        a.DelayBehavior=Microsoft.UI.Composition.AnimationDelayBehavior.SetInitialValueBeforeDelay;
        var curva=c.CreateCubicBezierEasingFunction(painel?new(.18f,.78f):new(.2f,.82f),painel?new(.19f,1):new(.2f,1));
        a.InsertKeyFrame(0,de);a.InsertKeyFrame(1,para,curva);v.StartAnimation(prop,a);
    }
    internal static void Hover(Button b,double altura=1){
        void Mudar(float y){
            var v=ElementCompositionPreview.GetElementVisual(b);
            if(!MovimentoAtivo){v.StopAnimation("Translation.Y");b.Translation=Vector3.Zero;return;}
            var c=v.Compositor;
            var a=c.CreateScalarKeyFrameAnimation();
            a.InsertExpressionKeyFrame(0,"this.StartingValue");
            a.InsertKeyFrame(1,y,Movimento.CurvaPadrao(c));
            a.Duration=TimeSpan.FromMilliseconds(Ritmo.Sobre);
            ElementCompositionPreview.SetIsTranslationEnabled(b,true);
            v.StartAnimation("Translation.Y",a);
        }
        b.PointerEntered+=(_,_)=>Mudar((float)-altura);b.PointerExited+=(_,_)=>Mudar(0);
        b.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>Mudar(0)),true);
    }
}
