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
    readonly Canvas camadaEtapas=new(){IsHitTestVisible=false};
    readonly List<Button> alvosEtapas=[];
    readonly List<Button> botoesListaEtapasUI=[];
    Button? alvoDica;
    Button? atualDica;
    int geracaoDica;
    int indiceDica=-1;
    internal void LigarDicas(Grid raiz){
        Grid.SetRowSpan(camadaEtapas,3);Grid.SetColumnSpan(camadaEtapas,4);
        Canvas.SetZIndex(camadaEtapas,100);
        AutomationProperties.SetAccessibilityView(camadaEtapas,Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        raiz.Children.Add(camadaEtapas);
        raiz.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>FecharDicaEtapa()),true);
        raiz.AddHandler(UIElement.KeyDownEvent,new KeyEventHandler((_,e)=>{
            if(e.Key is Windows.System.VirtualKey.Escape or Windows.System.VirtualKey.Enter)FecharDicaEtapa();
        }),true);
        raiz.SizeChanged+=(_,_)=>FecharDicaEtapa();
        RolagemConteudo.ViewChanged+=(_,_)=>FecharDicaEtapa();
        MonitorNativo.RegisterPropertyChangedCallback(VisibilityProperty,(_,_)=>FecharDicaEtapa());
        RegisterPropertyChangedCallback(VisibilityProperty,(_,_)=>FecharDicaEtapa());
        Unloaded+=(_,_)=>FecharDicaEtapa();
    }
    internal void FecharDicaEtapa(){
        geracaoDica++;alvoDica=null;atualDica=null;indiceDica=-1;
        camadaEtapas.Children.Clear();
    }
    void AmpliarNo(Button b,bool ampliar){
        if(b.Content is not Grid g || g.Children[0] is not FrameworkElement marcador)return;
        var v=ElementCompositionPreview.GetElementVisual(marcador);
        v.CenterPoint=new(13,13,0);
        if(!Vidro.MovimentoAtivo){v.StopAnimation("Scale");v.Scale=Vector3.One;return;}
        var c=v.Compositor;var a=c.CreateVector3KeyFrameAnimation();
        a.InsertExpressionKeyFrame(0,"this.StartingValue");
        a.InsertKeyFrame(1,ampliar?new(1.22f,1.22f,1):Vector3.One,c.CreateCubicBezierEasingFunction(new(.2f,1.65f),new(.35f,1)));
        a.Duration=TimeSpan.FromMilliseconds(320);v.StartAnimation("Scale",a);
        Vidro.Mover(marcador,"Translation.Y",ampliar?0:-2,ampliar?-2:0,280);
    }
    Button NoDaTrilha(Grid g,int i,string nome,EstadoEtapa estado){
        var b=Plano($"{i+1:00} {nome}");b.Tag="DicaDaTrilhaUI";b.Content=g;b.VerticalAlignment=VerticalAlignment.Stretch;
        b.CornerRadius=new(9);b.FocusVisualMargin=new(-2);b.UseSystemFocusVisuals=true;
        var desc=DescricaoDaEtapa(nome);
        void Descrever(){
            var taxa=(int?)Math.Round(PercentualDaEtapa(nome,estado).Valor??-1);
            var progresso=taxa>=0?$"{taxa}%":SituacaoDaEtapa(estado,execucaoAtivaNaBarra);
            AutomationProperties.SetHelpText(b,progresso+". "+desc);
            if(atualDica==b && indiceDica==i && taxa!=ultimaTaxaDica)MostrarDicaEtapa(b,i);
        }
        Descrever();atualizarCamposCabecalho.Add(Descrever);
        b.PointerEntered+=(_,e)=>{
            if(e.Pointer.PointerDeviceType!=Microsoft.UI.Input.PointerDeviceType.Mouse)return;
            AmpliarNo(b,true);AgendarDicaEtapa(b,i,false);
        };
        b.PointerExited+=(_,_)=>{AmpliarNo(b,false);if(alvoDica==b){geracaoDica++;alvoDica=null;}};
        b.GotFocus+=(_,_)=>{if(b.FocusState==FocusState.Keyboard)AgendarDicaEtapa(b,i,true);};
        b.LostFocus+=(_,_)=>{if(alvoDica==b||atualDica==b)FecharDicaEtapa();};
        b.Unloaded+=(_,_)=>{if(alvoDica==b||atualDica==b)FecharDicaEtapa();};
        b.Click+=(_,_)=>AbrirEtapaUI(i,b.FocusState==FocusState.Keyboard);
        alvosEtapas.Add(b);return b;
    }
    int ultimaTaxaDica;
    TextBlock? numeroDicaUI;
    Grid? trilhoDicaUI;
    Border? progressoDicaUI;
    void MoverProgressoUI(int valor,bool imediato){
        if(numeroDicaUI==null||trilhoDicaUI==null||progressoDicaUI==null)return;
        numeroDicaUI.Text=valor<0?"—":valor+"%";
        double novo=Math.Clamp(valor/100d,0,1);
        var v=ElementCompositionPreview.GetElementVisual(progressoDicaUI);
        if(imediato||!Vidro.MovimentoAtivo){
            v.StopAnimation("Scale.X");
            v.Scale=new((float)novo,1,1);
        }else{
            var a=v.Compositor.CreateScalarKeyFrameAnimation();
            a.InsertExpressionKeyFrame(0,"this.StartingValue");
            a.InsertKeyFrame(1,(float)novo);
            a.Duration=TimeSpan.FromMilliseconds(160);
            v.StartAnimation("Scale.X",a);
        }
        ultimaTaxaDica=valor;
    }
    async void AgendarDicaEtapa(Button b,int i,bool imediato){
        int vez=++geracaoDica;alvoDica=b;
        if(!imediato)await Task.Delay((int)(atualDica==null?Vidro.N("EsperaEtapaMs",360):Vidro.N("TrocaEtapaMs",55)));
        if(vez!=geracaoDica||!b.IsLoaded||b!=alvoDica||camadaEtapas.XamlRoot==null||!VistaDaExecucao||Visibility!=Visibility.Visible)return;
        MostrarDicaEtapa(b,i);
    }
    void MostrarDicaEtapa(Button b,int i){
        if(i<0||i>=etapasMostradas.Length||!b.IsLoaded||camadaEtapas.XamlRoot==null)return;
        var (nome,estado)=etapasMostradas[i];var alta=new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        int valor=(int)Math.Round(PercentualDaEtapa(nome,estado).Valor??-1);
        if(atualDica==b&&indiceDica==i&&camadaEtapas.Children.Count>0){
            if(valor!=ultimaTaxaDica)MoverProgressoUI(valor,false);
            return;
        }
        bool entrar=atualDica==null;
        ultimaTaxaDica=valor;indiceDica=i;atualDica=b;
        var cab=ColunasUI(3,-1,0);
        var titulo=TextoUI(nome,13,615);titulo.TextWrapping=TextWrapping.Wrap;
        var taxa=TextoUI(valor<0?"—":valor+"%",12,400,"Secundario");
        NaUI(cab,0,titulo);NaUI(cab,1,taxa);
        var texto=TextoUI(DescricaoDaEtapa(nome),12.5);
        texto.TextWrapping=TextWrapping.Wrap;texto.TextTrimming=TextTrimming.None;
        var barra=new Grid{Height=4,Margin=new(0,8,0,8),Background=Vidro.C("Divisao"),CornerRadius=new(2)};
        numeroDicaUI=taxa;trilhoDicaUI=barra;
        progressoDicaUI=new Border{Background=Vidro.C("Destaque"),CornerRadius=new(2)};
        barra.Children.Add(progressoDicaUI);MoverProgressoUI(valor,true);
        var pilha=new StackPanel{Children={cab,barra,texto},Margin=new(15,13,15,13)};
        var baseDica=new Grid{CornerRadius=new(15),BorderBrush=Vidro.Borda(),BorderThickness=new(1)};
        var tinta=Vidro.C("FundoDicaEtapa");
        if(!alta && Movimento.TransparenciaPermitida){
            baseDica.Children.Add(new Border{Background=new DesfoqueDoFundo{FallbackColor=Vidro.C("Fundo").Color}});
            baseDica.Children.Add(new Border{Background=Vidro.Fundo("FundoDicaEtapa")});
        }else{
            baseDica.Background=alta?(Brush)Application.Current.Resources["SystemColorWindowColorBrush"]:new SolidColorBrush(Color.FromArgb(255,tinta.Color.R,tinta.Color.G,tinta.Color.B));
            if(alta)titulo.Foreground=taxa.Foreground=texto.Foreground=baseDica.BorderBrush=(Brush)Application.Current.Resources["SystemColorWindowTextColorBrush"];
        }
        baseDica.Children.Add(pilha);
        var capa=Vidro.Moldura(baseDica,3.1,15);
        capa.Width=Math.Clamp(Vidro.N("LarguraDicaEtapa",253),Math.Min(160,Math.Max(0,camadaEtapas.ActualWidth-16)),Math.Max(0,camadaEtapas.ActualWidth-16));
        capa.Measure(new(capa.Width,double.PositiveInfinity));var h=capa.DesiredSize.Height;
        var pos=b.TransformToVisual(camadaEtapas).TransformPoint(default);
        var x=Math.Clamp(pos.X+(b.ActualWidth-capa.Width)/2,8,Math.Max(8,camadaEtapas.ActualWidth-capa.Width-8));
        var y=pos.Y>h+12?pos.Y-h-8:pos.Y+b.ActualHeight+7;
        Canvas.SetLeft(capa,x);Canvas.SetTop(capa,Math.Clamp(y,8,Math.Max(8,camadaEtapas.ActualHeight-h-8)));
        camadaEtapas.Children.Clear();camadaEtapas.Children.Add(capa);
        if(entrar){
            var visual=ElementCompositionPreview.GetElementVisual(capa);
            visual.CenterPoint=new((float)(pos.X+b.ActualWidth/2-x),(float)h,0);
            Vidro.Mover(capa,"Opacity",0,1,260);Vidro.Mover(capa,"Translation.Y",5,0,260);
            Vidro.Mover(capa,"Scale.X",.958f,1,260);Vidro.Mover(capa,"Scale.Y",.958f,1,260);
        }
    }
    void AbrirEtapaUI(int i,bool teclado){
        FecharDicaEtapa();
        if(i<0||i>=etapasMostradas.Length)return;
        etapaAberta=i;var estava=AbaAtual=="Etapas";
        MenuMonitor.SelectedItem=MenuMonitor.MenuItems[1];
        if(estava)DesenharPagina("Etapas");
        DispatcherQueue.TryEnqueue(()=>{
            if(AbaAtual!="Etapas"||i>=botoesListaEtapasUI.Count)return;
            var linha=botoesListaEtapasUI[i];if(teclado)linha.Focus(FocusState.Keyboard);
            linha.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=Vidro.MovimentoAtivo});
        });
    }
    static TextBlock TextoUI(string s,double n=13,ushort peso=400,string cor="Texto"){
        var t=new TextBlock{Text=s,TextAlignment=TextAlignment.Left,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        Vidro.Tipo(t,n,peso,n>=20);t.Foreground=Vidro.C(cor);return t;
    }
    static Grid ColunasUI(double gap,params double[] tamanhos){
        var g=new Grid{ColumnSpacing=gap};
        foreach(var t in tamanhos)g.ColumnDefinitions.Add(new(){Width=t==0?GridLength.Auto:t<0?new(-t,GridUnitType.Star):new(t)});
        return g;
    }
    static void NaUI(Grid g,int col,FrameworkElement e){Grid.SetColumn(e,col);g.Children.Add(e);}
    static Grid BarraUI(double taxa,string tom){
        var g=new Grid{Height=5,CornerRadius=new(3),Background=Vidro.C("Divisao"),VerticalAlignment=VerticalAlignment.Center};
        var traco=new Border{CornerRadius=new(3),Background=Vidro.C(tom),HorizontalAlignment=HorizontalAlignment.Left};
        g.Children.Add(traco);g.SizeChanged+=(_,e)=>traco.Width=e.NewSize.Width*Math.Clamp(taxa,0,1);
        if(taxa>0)Vidro.Mover(traco,"Scale.X",0,1,440);return g;
    }
}
