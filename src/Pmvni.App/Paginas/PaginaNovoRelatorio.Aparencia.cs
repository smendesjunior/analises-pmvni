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
public sealed partial class PaginaNovoRelatorio
{
    bool curtaUI;
    int selecionadoUI=-1,sobreUI=-1;
    readonly List<Button> botoesUI=[];
    readonly Dictionary<string,double> vistasUI=[];
    ControlTemplate PlanoUI=>(ControlTemplate)Application.Current.Resources["PmvniBotaoPlano"];
    internal void AcoesUI(double largura){
        BotoesExecucao.Espaco=7;
        var botoes=new[]{BotaoMostrarRegistro,BotaoNovaAnalise,BotaoPausarAnalise,BotaoCancelarAnalise};
        string[] titulos=["Abrir registro","Nova análise","Pausar","Cancelar"];
        int[] icones=[6,7,11,9],larguras=[133,132,107,106];
        for(int i=0;i<4;i++){
            var b=botoes[i];b.Margin=new(0);var p=(StackPanel)b.Content;
            var t=(TextBlock)p.Children[1];t.Text=titulos[i];Vidro.Tipo(t,Vidro.N("FonteAcao",14),(ushort)(i==2?620:450));
            bool curto=largura<1100;t.Visibility=curto?Visibility.Collapsed:Visibility.Visible;
            t.Foreground=b.Foreground=Vidro.C(i==2?"TintaAtiva":"Texto");
            p.Children.RemoveAt(0);p.Children.Insert(0,Vidro.Icone(icones[i],17,t.Foreground));
            b.Template=PlanoUI;b.MinWidth=b.MinHeight=0;b.Width=curto?34:larguras[i];b.Height=Vidro.N("AlturaAcao",32);
            b.Padding=new(0);b.HorizontalContentAlignment=HorizontalAlignment.Center;b.CornerRadius=new(b.Height/2);
            b.BorderThickness=new(i==0?0:1);b.BorderBrush=Vidro.C(i==2?"Interior":"Contorno");
            b.Background=i==2?AparenciaDoMotor.Pincel(b,"PmvniAcaoUI"):i==0?new SolidColorBrush(Microsoft.UI.Colors.Transparent):Vidro.C("Interior");
            if(i==2){
                b.Shadow=null;b.BorderBrush=AparenciaDoMotor.Pincel(b,"PmvniBordaAcaoUI");
                b.Template=(ControlTemplate)Application.Current.Resources["PmvniModeloDestaque"];
                b.BorderThickness=new(1);
            }
            AutomationProperties.SetName(b,titulos[i]);ToolTipService.SetToolTip(b,titulos[i]);
        }
    }
    Button Plano(string nome){
        var b=new Button{Template=PlanoUI,Height=double.NaN,MinWidth=0,Padding=new(0),BorderThickness=new(0),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent)};
        AutomationProperties.SetName(b,nome);return b;
    }
    internal void MontarMenuUI(){
        JanelaMonitor.RowDefinitions.Add(new(){Height=GridLength.Auto});JanelaMonitor.RowDefinitions.Add(new(){Height=new(1,GridUnitType.Star)});
        Destinos.SizeChanged+=(_,_)=>{if(curtaUI)DisporHorizontalUI();};
        for(int i=0;i<4;i++){
            int n=i;string nome=(string)((NavigationViewItem)MenuMonitor.MenuItems[i]).Content;
            var b=Plano(nome);
            var p=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            p.Children.Add(Vidro.Icone(n,17,Vidro.C("Texto")));p.Children.Add(new TextBlock{Text=nome,VerticalAlignment=VerticalAlignment.Center});
            b.Content=p;b.CornerRadius=new(24);b.VerticalAlignment=VerticalAlignment.Top;
            b.Click+=(_,_)=>MenuMonitor.SelectedItem=MenuMonitor.MenuItems[n];
            b.PointerEntered+=(_,_)=>{sobreUI=n;PintarMenuUI();};
            b.PointerExited+=(_,_)=>{if(sobreUI==n)sobreUI=-1;PintarMenuUI();};
            b.KeyDown+=(_,e)=>{
                int d=e.Key switch{Windows.System.VirtualKey.Down or Windows.System.VirtualKey.Right=>1,Windows.System.VirtualKey.Up or Windows.System.VirtualKey.Left=>-1,_=>0};
                if(d==0)return;int alvo=(n+4+d)%4;botoesUI[alvo].Focus(FocusState.Keyboard);MenuMonitor.SelectedItem=MenuMonitor.MenuItems[alvo];e.Handled=true;
            };
            botoesUI.Add(b);Destinos.Children.Add(b);
        }
        MenuMonitor.RegisterPropertyChangedCallback(NavigationView.SelectedItemProperty,(_,_)=>SelecionarUI(true));
        SelecionarUI(false);
    }
    double larguraMenuUI=233;
    internal void AjustarPainelUI(double w){
        larguraMenuUI=w<=960?154:w<=1110?180:Math.Min(Vidro.N("Lateral",233),Math.Max(180,w*.165));
        if(!curtaUI)LateralNova.Width=larguraMenuUI;
    }
    double passoHorizontalUI;
    void DisporHorizontalUI(){
        if(!curtaUI||Destinos.ActualWidth<40)return;
        passoHorizontalUI=(Destinos.ActualWidth+5)/4;
        Pista.Width=Math.Max(10,passoHorizontalUI-5);
        for(int i=0;i<botoesUI.Count;i++){
            var b=botoesUI[i];b.Width=Pista.Width;b.Margin=new(i*passoHorizontalUI,0,0,0);
            var p=(StackPanel)b.Content;p.Spacing=6;p.Children[0].Visibility=passoHorizontalUI<106?Visibility.Collapsed:Visibility.Visible;
        }
        SelecionarUI(false);
    }
    internal void LarguraUI(int faixa){
        curtaUI=faixa==0;
        LateralNova.Width=curtaUI?double.NaN:larguraMenuUI;
        JanelaMonitor.RowSpacing=curtaUI?7:0;
        foreach(var el in new FrameworkElement[]{LateralNova,AroLateral,PapelMonitor,AroPapel}){
            bool menu=el==LateralNova||el==AroLateral;
            Grid.SetRow(el,curtaUI&&menu?0:1);Grid.SetColumn(el,curtaUI||menu?0:1);Grid.SetColumnSpan(el,curtaUI?2:1);
        }
        LateralNova.Height=curtaUI?44:double.NaN;
        CabecalhoProcesso.Visibility=curtaUI?Visibility.Collapsed:Visibility.Visible;
        Destinos.Margin=curtaUI?new(4,3,4,3):new(10,0,10,12);
        CabecalhoFixo.Padding=faixa<=1?new(8,8,8,2):new(20,20,20,0);
        ConteudoMonitor.Padding=faixa<=1?new(8,10,8,18):new(20,12,20,24);
        var h=Vidro.N("AlturaNavegacao",40);var passo=h+Vidro.N("IntervaloNavegacao",5);
        if(curtaUI)h=36;
        Destinos.Height=curtaUI?h:passo*3+h;
        Pista.Width=double.NaN;Pista.HorizontalAlignment=curtaUI?HorizontalAlignment.Left:HorizontalAlignment.Stretch;
        Pista.CornerRadius=new(h/2);Pista.BorderThickness=new(0,1,0,0);Pista.BorderBrush=Vidro.C("Interior");Pista.Height=h;Pista.Background=Vidro.C("Destaque");Pista.Shadow??=new ThemeShadow();
        for(int i=0;i<botoesUI.Count;i++){
            var b=botoesUI[i];b.Width=double.NaN;b.HorizontalAlignment=curtaUI?HorizontalAlignment.Left:HorizontalAlignment.Stretch;b.Height=h;b.Margin=new(0,curtaUI?0:i*passo,0,0);
            var p=(StackPanel)b.Content;p.Spacing=13;p.Margin=new(curtaUI?0:15,0,0,0);p.HorizontalAlignment=curtaUI?HorizontalAlignment.Center:HorizontalAlignment.Left;
            p.Children[1].Visibility=p.Children[0].Visibility=Visibility.Visible;
            ToolTipService.SetToolTip(b,curtaUI?AutomationProperties.GetName(b):null);
        }
        if(curtaUI)DisporHorizontalUI();SelecionarUI(false);
    }
    void SelecionarUI(bool animar){
        var n=MenuMonitor.MenuItems.IndexOf(MenuMonitor.SelectedItem);if(n<0||n>3)return;
        float y=(float)(n*(Vidro.N("AlturaNavegacao",40)+Vidro.N("IntervaloNavegacao",5)));
        float x=curtaUI?(float)(n*passoHorizontalUI):0;if(curtaUI)y=0;
        if(selecionadoUI>=0&&animar&&Vidro.MovimentoAtivo){
            var c=ElementCompositionPreview.GetElementVisual(Pista).Compositor;
            var a=c.CreateVector3KeyFrameAnimation();a.Duration=TimeSpan.FromMilliseconds(Math.Max(1,Vidro.N("DeslizarMs",345)));
            a.Target="Translation";a.InsertExpressionKeyFrame(0,"this.StartingValue");a.InsertKeyFrame(1,new(x,y,5),c.CreateCubicBezierEasingFunction(new(.2f,.82f),new(.2f,1)));
            Pista.StartAnimation(a);
        }else{Pista.Translation=new(x,y,5);}
        selecionadoUI=n;PintarMenuUI();
        if(animar&&n<botoesUI.Count)Vidro.Mover((StackPanel)botoesUI[n].Content,"Opacity",.52f,1,320,75);
    }
    void PintarMenuUI(){
        for(int i=0;i<botoesUI.Count;i++){
            bool atual=i==selecionadoUI;var b=botoesUI[i];var p=(StackPanel)b.Content;var t=(TextBlock)p.Children[1];
            Vidro.Tipo(t,Vidro.N("FonteNavegacao",14),(ushort)(atual?620:450));
            if(atual)t.Foreground=Vidro.C("TintaAtiva");
            ((TracoUI)((Canvas)((Viewbox)p.Children[0]).Child).Children[0]).Stroke=atual?t.Foreground:Vidro.C("Secundario");
            b.Background=!atual&&i==sobreUI?Vidro.C("FundoHover"):new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            AutomationProperties.SetItemStatus(b,atual?"Selecionado":"");
        }
    }
    internal void VisualMonitorUI(){
        Vidro.Aro(AroLateral,Vidro.N("RaioCartao",17),.74,"AroJanela");Vidro.Aro(AroPapel,Vidro.N("RaioCartao",17),.25,"AroJanela");
        Vidro.Cartao(LateralNova,"Superficie",0,3);Vidro.Cartao(PapelMonitor,"Papel",0,2);
        CabecalhoProcesso.Margin=new(17,19,17,18);
        var p=(StackPanel)CabecalhoProcesso.Children[0];var titulo=(TextBlock)p.Children[1];
        p.Children.RemoveAt(0);p.Children.Insert(0,Vidro.Icone(6,17,Vidro.C("Secundario")));
        Vidro.Tipo(titulo,13,500);titulo.Foreground=Vidro.C("Secundario");
        Vidro.Tipo(NavProcesso,Vidro.N("FonteProcesso",29),620,true);
        var barra=(Border)CabecalhoProcesso.Children[2];barra.Background=Vidro.C("Contorno");barra.Margin=new(0,12,0,11);
        var rotulo=(TextBlock)((StackPanel)CabecalhoProcesso.Children[3]).Children[0];Vidro.Tipo(rotulo,13);rotulo.Foreground=Vidro.C("Secundario");
        Vidro.Tipo(NavRequerente,Vidro.N("FonteNome",15),550);
        AtualizarMonitor(true);
    }
    void EntrarUI(string? anterior,string proxima){
        if(anterior!=null)vistasUI[anterior]=RolagemConteudo.VerticalOffset;
        if(vistasUI.TryGetValue(proxima,out var y))DispatcherQueue.TryEnqueue(()=>{if(AbaAtual==proxima)RolagemConteudo.ChangeView(null,y,null,true);});
        string[] ordem=["Resumo","Etapas","Consumo","Log"];
        var dir=Array.IndexOf(ordem,proxima)>Array.IndexOf(ordem,anterior)?1:-1;
        int j=0;
        foreach(var e in ConteudoMonitor.Children.OfType<FrameworkElement>()){
            int atraso=(int)Vidro.N("IntervaloPainelMs",28)*j++;double ms=Vidro.N("EntradaPainelMs",320);
            Vidro.Mover(e,"Opacity",0,1,ms,atraso,true);Vidro.Mover(e,curtaUI?"Translation.X":"Translation.Y",dir*(curtaUI?13:11),0,ms,atraso,true);
        }
    }
}
