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
public sealed partial class TelaInicial
{
    readonly List<Action> formatosUI=[];
    bool ativaUI;
    internal static event Action? RevisarEstilosUI;
    internal static void AtualizarAbertasUI()=>RevisarEstilosUI?.Invoke();
    void PrepararInicioUI(){
        Loaded+=(_,_)=>{
            if(ativaUI)return;
            ativaUI=true;RevisarEstilosUI+=EstiloInicialUI;
            EstiloInicialUI();AnimarGruposUI();
        };
        Unloaded+=(_,_)=>{ativaUI=false;RevisarEstilosUI-=EstiloInicialUI;};
        RegisterPropertyChangedCallback(VisibilityProperty,(_,_)=>{if(ativaUI&&Visibility==Visibility.Visible)AnimarGruposUI();});
    }
    void AnimarGruposUI(){
        if(!Vidro.MovimentoAtivo)return;
        var k=0;foreach(var e in Secoes.Children.OfType<FrameworkElement>()){
            var ms=Vidro.N("EntradaCartaoMs",260);
            Vidro.Mover(e,"Opacity",0,1,ms,k*28,true);Vidro.Mover(e,"Translation.Y",8,0,ms,k++*28,true);
        }
    }
    void EstiloInicialUI(){
        if(!Vidro.Pronto||new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)return;
        Secoes.Spacing=Vidro.N("EspacoGruposPagina",19);
        Vidro.Tipo(Titulo,Vidro.N("FontePagina",26),620,true);
        Vidro.Tipo(Frase,14);Frase.Foreground=Vidro.C("Secundario");
        Vidro.Tipo(TextoRodape,12);TextoRodape.Foreground=Vidro.C("Secundario");
        BotaoRodape.Background=Vidro.Fundo("FundoCartao");
        BotaoRodape.CornerRadius=new(16);BotaoRodape.BorderBrush=Vidro.C("Contorno");
        BotaoRodape.MinHeight=32;BotaoRodape.Padding=new(13,4,13,4);
        foreach(var aplicar in formatosUI)aplicar();
    }
    void FormatarSecaoUI(TextBlock texto,Border? total){
        formatosUI.Add(()=>{
            Vidro.Tipo(texto,Vidro.N("FonteGrupo",20),600,true);
            if(total==null)return;
            total.Background=Vidro.C("Interior");total.BorderBrush=Vidro.C("BordaFina");
            total.BorderThickness=new(1);total.CornerRadius=new(12);total.MinWidth=28;total.Height=24;total.Padding=new(8,0,8,0);
            var t=(TextBlock)total.Child;Vidro.Tipo(t,12,500);t.VerticalAlignment=VerticalAlignment.Center;t.HorizontalAlignment=HorizontalAlignment.Center;
        });
    }
    static readonly ScalarTransition transicaoRealceUI = new() { Duration = TimeSpan.FromMilliseconds(Ritmo.Sobre) };
    void FormatarAcaoUI(Button b,TextBlock titulo,TextBlock descricao,FontIcon seta,bool vertical){
        var sobre=false;var pressionado=false;
        void Aplicar(){
            if(!Vidro.Pronto||new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)return;
            var r=Vidro.N("RaioAcao",16);b.CornerRadius=new(r);
            b.BorderBrush=Vidro.C("Aro");b.BorderThickness=new(1);
            b.Background=Vidro.Fundo("FundoCartao");
            if(!vertical)b.MinHeight=Vidro.N("AlturaCartao",80);
            Vidro.Tipo(titulo,Vidro.N("FonteCartao",16),600);
            Vidro.Tipo(descricao,Vidro.N("DescricaoCartao",13));descricao.Foreground=Vidro.C("Secundario");
            titulo.MaxLines=descricao.MaxLines=0;
            seta.Foreground=Vidro.C("Secundario");
            if(!b.IsLoaded||VisualTreeHelper.GetChildrenCount(b)==0)return;
            if(VisualTreeHelper.GetChild(b,0) is not Grid raiz)return;
            if(raiz.FindName("ReflexoAcao") is Border luz){
                luz.CornerRadius=new(Math.Max(0,r-1));luz.BorderBrush=Vidro.Borda();
            }
            if(raiz.FindName("RealceAcao") is Border hover){
                hover.CornerRadius=new(Math.Max(0,r-1));
                hover.Background=Vidro.Fundo("RealceCartao");
                hover.OpacityTransition=Vidro.MovimentoAtivo?transicaoRealceUI:null;
            }
        }
        void Realcar(){
            if(!b.IsLoaded||!b.IsEnabled||!Vidro.Pronto||new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)return;
            var ativo=sobre||b.FocusState==FocusState.Keyboard;
            if(VisualTreeHelper.GetChildrenCount(b)>0&&VisualTreeHelper.GetChild(b,0) is Grid raiz&&raiz.FindName("RealceAcao") is Border brilho)
                brilho.Opacity=pressionado?.28:ativo?.93:0;
            seta.Foreground=Vidro.C(ativo?"TextoDestaque":"Secundario");
        }
        formatosUI.Add(Aplicar);
        b.Loaded+=(_,_)=>{Aplicar();Realcar();};
        b.PointerEntered+=(_,_)=>{sobre=true;Realcar();};
        b.PointerExited+=(_,_)=>{sobre=pressionado=false;Realcar();};
        b.GotFocus+=(_,_)=>Realcar();b.LostFocus+=(_,_)=>Realcar();
        b.PointerCaptureLost+=(_,_)=>{pressionado=false;Realcar();};
        b.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>{pressionado=true;Realcar();}),true);
        b.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler((_,_)=>{pressionado=false;Realcar();}),true);
    }
}
