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
public sealed partial class PaginaProcessos
{
    internal Func<string,Task>? FiltrarAnoUI;
    internal Func<OrdemProcessos,Task>? OrdenarUI;
    public static string IdentificarUI(Pmvni.Revisao.Processo processo)=>ListasPastas.NumeroDoProcesso(processo)??"—";
    void IniciarAcervoUI(){
        AlcaListaUI.Ligar(QuadroListaUI,420,AjustarAcervoUI);
        ListaProcessos.SelectionChanged+=(_,_)=>AjustarAcervoUI();
        SizeChanged+=(_,_)=>AjustarAcervoUI();
        BotaoNumeroUI.Click+=async(_,_)=>{if(OrdenarUI!=null)await OrdenarUI(OrdemProcessos.Numero);};
        NomeUI.Click+=async(_,_)=>{if(OrdenarUI!=null)await OrdenarUI(OrdemProcessos.Requerente);};
        Loaded+=(_,_)=>AjustarAcervoUI();
        AjustarAcervoUI();
    }
    void AjustarAcervoUI(){
        QuadroListaUI.Width=Math.Clamp(AlcaListaUI.Preferida,268,Math.Max(268,ActualWidth*.42));
        QuadroListaUI.Padding=new(0,0,(double)Application.Current.Resources["PmvniEspacoModulo"],0);
        Grid.SetRow(BuscaUI,1);Grid.SetColumn(BuscaUI,0);Grid.SetColumnSpan(BuscaUI,3);
        ContagemUI.Visibility=Visibility.Collapsed;
        if(Vidro.Pronto)Vidro.Tipo(TituloUI,19,610,true);
    }
    internal void AnosUI(IReadOnlyList<LinhaProcesso> lista,int? ano,OrdemProcessos ordem){
        FaixaAnosUI.Children.Clear();
        void Criar(int? filtro,int total){
            var ativo=ano==filtro;
            var b=new Button{Content=(filtro?.ToString()??"Todos")+" · "+total};
            b.Style=(Style)Application.Current.Resources[ativo?"PmvniBaseDestaque":"PmvniBaseButton"];
            if(Vidro.Pronto&&!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast){
                b.Background=ativo?Vidro.C("Destaque"):Vidro.Fundo("FundoCartao");
                b.Foreground=ativo?(Brush)Application.Current.Resources["PmvniTextoNavegacaoAtiva"]:Vidro.C("Texto");
                b.BorderBrush=Vidro.C("Contorno");
            }
            if(ativo)b.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
            b.Click+=async(_,_)=>{if(FiltrarAnoUI!=null)await FiltrarAnoUI(filtro?.ToString()??"");};
            FaixaAnosUI.Children.Add(RelevoUI.Envolver(b,()=>ativo));
        }
        Criar(null,lista.Count);
        foreach(var g in lista.Where(l=>l.Processo.Ano.HasValue).GroupBy(l=>l.Processo.Ano).OrderByDescending(g=>g.Key))Criar(g.Key,g.Count());
        BotaoNumeroUI.Content=ordem==OrdemProcessos.Numero?"Processo ↓":"Processo";
        NomeUI.Content=ordem==OrdemProcessos.Requerente?"Requerente ↑":"Requerente";
    }
}
internal static class NavegacaoUI
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<NavigationView,TrilhoUI> ativos=new();
    internal static void Vincular(NavigationView menu,Grid lateral){
        if(!Vidro.Pronto||new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)return;
        ativos.GetValue(menu,_=>new TrilhoUI(menu,lateral)).Mover(false);
    }
    sealed class TrilhoUI{
        readonly Border fita=new(){CornerRadius=new(20),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,IsHitTestVisible=false};
        readonly NavigationView menu;
        readonly Grid lateral;
        bool iniciou;
        public TrilhoUI(NavigationView n,Grid g){
            menu=n;lateral=g;Grid.SetRowSpan(fita,99);Grid.SetColumnSpan(fita,99);
            lateral.Children.Insert(0,fita);
            n.SelectionChanged+=(_,_)=>Mover(true);
            n.SizeChanged+=(_,_)=>Mover(false);
            n.ActualThemeChanged+=(_,_)=>Mover(false);
            n.Loaded+=(_,_)=>{
                if(!iniciou){n.LayoutUpdated-=AoPrimeiroLayout;n.LayoutUpdated+=AoPrimeiroLayout;}
                Mover(false);
            };
            n.Unloaded+=(_,_)=>n.LayoutUpdated-=AoPrimeiroLayout;
            n.AddHandler(UIElement.PointerWheelChangedEvent,new PointerEventHandler((_,_)=>Mover(false)),true);
            n.LayoutUpdated+=AoPrimeiroLayout;
        }
        void AoPrimeiroLayout(object? sender,object e){
            if(iniciou){menu.LayoutUpdated-=AoPrimeiroLayout;return;}
            if(menu.IsLoaded)Posicionar(false);
        }
        internal void Mover(bool animar)=>menu.DispatcherQueue.TryEnqueue(()=>Posicionar(animar));
        void Posicionar(bool animar){
            if(menu.SelectedItem is not NavigationViewItem item||!item.IsLoaded||item.ActualWidth<1||lateral.XamlRoot==null)return;
            var p=item.TransformToVisual(lateral).TransformPoint(default);
            // O ponto é relativo ao painel. A fita já está dentro da borda dele.
            float x = (float)(p.X + 4 - lateral.BorderThickness.Left - lateral.Padding.Left);
            float y = (float)(p.Y + 2 - lateral.BorderThickness.Top - lateral.Padding.Top);
            fita.Width=Math.Max(1,item.ActualWidth-8);fita.Height=Math.Max(1,item.ActualHeight-4);
            fita.Background=Vidro.C("Destaque");
            if(iniciou&&animar&&Vidro.MovimentoAtivo)
                Movimento.DeslizarPara(fita,new(x,y,0),animar:true);
            else fita.Translation=new(x,y,0);
            if(!iniciou){iniciou=true;menu.LayoutUpdated-=AoPrimeiroLayout;}
        }
    }
}
