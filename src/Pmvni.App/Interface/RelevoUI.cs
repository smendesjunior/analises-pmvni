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
internal static class RelevoUI
{
    static LinearGradientBrush Pintura(bool ativo,double luz){
        var cor=Vidro.C(ativo?"Destaque":"FundoCartao").Color;
        var g=new LinearGradientBrush{StartPoint=new(.42,0),EndPoint=new(.58,1)};
        foreach(var (p,f) in new[]{(0d,.085),(.42,.014),(1d,0d)}){
            byte L(byte c)=>(byte)Math.Clamp(Math.Round(c+(255-c)*(f+luz)),0,255);
            g.GradientStops.Add(new GradientStop{Offset=p,Color=Color.FromArgb(cor.A,L(cor.R),L(cor.G),L(cor.B))});
        }
        return g;
    }
    internal static FrameworkElement Envolver(Button b,Func<bool> ativo){
        Movimento.SetAmpliarAoApontar(b,false);
        var casa=new Grid{VerticalAlignment=VerticalAlignment.Center};
        casa.Children.Add(b);
        var luz=new Border{IsHitTestVisible=false,BorderThickness=new(1),CornerRadius=new(16)};
        casa.Children.Add(luz);
        var transicaoPressao=new Vector3Transition{Duration=TimeSpan.FromMilliseconds(Ritmo.Pressionar)};
        var transicaoRepouso=new Vector3Transition{Duration=TimeSpan.FromMilliseconds(Ritmo.Sobre)};
        bool sobre=false,pressionado=false;
        void Atualizar(){
            if(!Vidro.Pronto||new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)return;
            var verde=ativo();
            var h=Vidro.N("AlturaAcao",32);
            var raio=h/2;
            b.Height=b.MinHeight=h;b.CornerRadius=luz.CornerRadius=new(raio);
            b.FontSize=14;b.FontWeight=new(){Weight=(ushort)(verde?625:440)};
            b.Padding=new(13,0,13,0);b.BorderThickness=new(1);
            b.Shadow=null;Elevacao.SetAltura(b,0);
            var neutro=b.Tag is string && !verde;
            b.Background=neutro?new SolidColorBrush(Microsoft.UI.Colors.Transparent):verde?(Brush)AparenciaDoMotor.Pincel(b,"PmvniAcaoUI"):Pintura(false,0);
            b.BorderBrush=neutro?new SolidColorBrush(Microsoft.UI.Colors.Transparent):Vidro.C("Contorno");
            b.Foreground=Vidro.C(verde?"TintaAtiva":"Texto");
            if(b.Content is StackPanel pilha){
                foreach(var t in pilha.Children.OfType<TextBlock>()){Vidro.Tipo(t,14,(ushort)(verde?630:430));t.ClearValue(TextBlock.ForegroundProperty);}
            }
            // O ContornoDoBotao desenha a luz e a sombra no mesmo visual do fundo.
            luz.BorderBrush=verde||neutro?null:Vidro.Borda();
            if(verde)b.BorderBrush=AparenciaDoMotor.Pincel(b,"PmvniBordaAcaoUI");
            Realcar();
        }
        void Realcar(){
            luz.Opacity=!b.IsEnabled?0:pressionado?.35:sobre?1:.83;
            if(!Vidro.MovimentoAtivo){casa.TranslationTransition=null;casa.Translation=Vector3.Zero;return;}
            var alvoTransicao=pressionado?transicaoPressao:transicaoRepouso;
            if(!ReferenceEquals(casa.TranslationTransition,alvoTransicao))casa.TranslationTransition=alvoTransicao;
            casa.Translation=new(0,b.IsEnabled&&sobre&&!pressionado?-1:0,0);
        }
        b.Loaded+=(_,_)=>{TelaInicial.RevisarEstilosUI+=Atualizar;Atualizar();};
        b.Unloaded+=(_,_)=>TelaInicial.RevisarEstilosUI-=Atualizar;
        b.IsEnabledChanged+=(_,_)=>Realcar();
        b.RegisterPropertyChangedCallback(FrameworkElement.StyleProperty,(_,_)=>{if(b.IsLoaded)Atualizar();});
        b.PointerEntered+=(_,_)=>{sobre=true;Realcar();};
        b.PointerExited+=(_,_)=>{sobre=pressionado=false;Realcar();};
        b.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>{pressionado=true;Realcar();}),true);
        b.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler((_,_)=>{pressionado=false;Realcar();}),true);
        b.PointerCaptureLost+=(_,_)=>{pressionado=false;Realcar();};
        Atualizar();return casa;
    }
}
