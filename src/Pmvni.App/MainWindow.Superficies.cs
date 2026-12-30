using Pmvni.App.Correio.Composicao;
using Pmvni.Correio.Composicao;
using Pmvni.Correio;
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
public sealed partial class MainWindow
{
    bool paginasLigadasUI;
    readonly Grid basePaginaUI=new(){IsHitTestVisible=false,Visibility=Visibility.Collapsed};
    readonly Grid aroPaginaUI=new();
    readonly Border papelPaginaUI=new();
    void LigarPaginasUI(){
        basePaginaUI.Children.Add(aroPaginaUI);basePaginaUI.Children.Add(papelPaginaUI);
        AreaPaginas.Children.Insert(0,basePaginaUI);
        var indicePdf=VazioPdf.Children.IndexOf(AbrirPdf);
        VazioPdf.Children.RemoveAt(indicePdf);
        VazioPdf.Children.Insert(indicePdf,RelevoUI.Envolver(AbrirPdf,()=>true));
        paginasLigadasUI=true;
        R.TextoVazio.RegisterPropertyChangedCallback(UIElement.VisibilityProperty,(_,_)=>RepintarPaginasUI());
        VazioPdf.RegisterPropertyChangedCallback(UIElement.VisibilityProperty,(_,_)=>RepintarPaginasUI());
    }
    bool enfileiradoUI;
    void RepintarPaginasUI(){
        if(!paginasLigadasUI||enfileiradoUI)return;
        enfileiradoUI=true;
        DispatcherQueue.TryEnqueue(()=>{enfileiradoUI=false;PintarPaginaUI();});
    }
    void PintarPaginaUI(){
        if(!paginasLigadasUI||!Vidro.Pronto||new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)return;
        if(moduloAtual==Modulo.Pdf){
            bool vazio=VazioPdf.Visibility==Visibility.Visible;
            MolduraBarras.Opacity=vazio?1:0;
            LateralPdf.CornerRadius=vazio
                ? new CornerRadius(GeometriaDoMotor.RaioInterno(Vidro.N("RaioCartao",17),LateralPdf.Margin.Right,0))
                : (CornerRadius)Application.Current.Resources["PmvniRaioJanelaFlutuante"];
        }
        Faixa.AcertarFaixa();MolduraBarras.Background=moduloAtual==Modulo.Despachos&&PaginaNovoDespachoVisivel?null:Cor("Painel");AroExterno.Opacity=MolduraBarras.Opacity;
        var inicial=moduloAtual switch{
            Modulo.Despachos=>novo is null,
            Modulo.Relatorios=>!novoRelatorioAberto&&R.TextoVazio.Visibility==Visibility.Visible,
            Modulo.Pdf=>VazioPdf.Visibility==Visibility.Visible,
            _=>false
        };
        basePaginaUI.Visibility=inicial?Visibility.Visible:Visibility.Collapsed;
        if(inicial){
            Vidro.Aro(aroPaginaUI,Vidro.N("RaioCartao",17),.58);
            Vidro.Cartao(papelPaginaUI,"Papel");
        }
        TelaInicial.AtualizarAbertasUI();
    }
}
internal static class PaineisUI
{
    internal static void Aplicar(FrameworkElement e){
        if(!Vidro.Pronto||new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)return;
        e.UseLayoutRounding=true;var raio=new CornerRadius(Vidro.Alinhar(Vidro.N("RaioCartao",17)));
        if(e is Grid g){
            g.Background=Vidro.Fundo("Papel");g.CornerRadius=raio;g.BorderBrush=Vidro.C("Aro");g.BorderThickness=new(Vidro.Filete);
        }
        if(e is Border b){
            b.Background=Vidro.Fundo("FundoCartao");b.CornerRadius=raio;b.BorderThickness=new(Vidro.Filete);b.BorderBrush=Vidro.C("Aro");
        }
    }
    internal static void Ligar(FrameworkElement e){
        void Pintar()=>Aplicar(e);
        void Soltar(object o,RoutedEventArgs a){TelaInicial.RevisarEstilosUI-=Pintar;e.Unloaded-=Soltar;}
        e.Unloaded+=Soltar;TelaInicial.RevisarEstilosUI+=Pintar;Pintar();
    }
}


public sealed partial class PaginaAcompanhamento { void AoCarregarPainelUI(object o,Microsoft.UI.Xaml.RoutedEventArgs a)=>PaineisUI.Ligar((Microsoft.UI.Xaml.FrameworkElement)o); }
public sealed partial class PaginaAjustes { void AoCarregarPainelUI(object o,Microsoft.UI.Xaml.RoutedEventArgs a)=>PaineisUI.Ligar((Microsoft.UI.Xaml.FrameworkElement)o); }
public sealed partial class PaginaAlvaras { void AoCarregarPainelUI(object o,Microsoft.UI.Xaml.RoutedEventArgs a)=>PaineisUI.Ligar((Microsoft.UI.Xaml.FrameworkElement)o); }
public sealed partial class PaginaImoveis { void AoCarregarPainelUI(object o,Microsoft.UI.Xaml.RoutedEventArgs a)=>PaineisUI.Ligar((Microsoft.UI.Xaml.FrameworkElement)o); }
public sealed partial class PaginaLegislacao { void AoCarregarPainelUI(object o,Microsoft.UI.Xaml.RoutedEventArgs a)=>PaineisUI.Ligar((Microsoft.UI.Xaml.FrameworkElement)o); }
public sealed partial class PaginaNovoDespacho { void AoCarregarPainelUI(object o,Microsoft.UI.Xaml.RoutedEventArgs a)=>PaineisUI.Ligar((Microsoft.UI.Xaml.FrameworkElement)o); }
public sealed partial class PaginaNovoRelatorio { void AoCarregarPainelUI(object o,Microsoft.UI.Xaml.RoutedEventArgs a)=>PaineisUI.Ligar((Microsoft.UI.Xaml.FrameworkElement)o); }
public sealed partial class PaginaProcessos { void AoCarregarPainelUI(object o,Microsoft.UI.Xaml.RoutedEventArgs a)=>PaineisUI.Ligar((Microsoft.UI.Xaml.FrameworkElement)o); }
public sealed partial class PaginaRelatorios { void AoCarregarPainelUI(object o,Microsoft.UI.Xaml.RoutedEventArgs a)=>PaineisUI.Ligar((Microsoft.UI.Xaml.FrameworkElement)o); }
