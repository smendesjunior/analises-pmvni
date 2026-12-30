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
public sealed partial class FaixaDeOpcoes
{
    internal void AcertarFaixa(){
        Vidro.Aro(AroFaixa,Vidro.N("RaioFaixa",17),.62,"AroJanela");
        SombraFaixa.Visibility=Visibility.Collapsed;
        Vidro.Cartao(CartaoFaixa,"Superficie",Vidro.N("RaioFaixa",17),3);
        CartaoFaixa.Margin=new(0,8,0,7);
        LinhaTopo.Margin=new(14,0,8,0);var dpi=XamlRoot?.RasterizationScale??1;
        LinhaTopo.MinHeight=Math.Max(38,(Math.Round(Vidro.N("AlturaFaixa",51)*dpi)-2*Math.Round(dpi))/dpi);
        Identidade.ColumnSpacing=10;IconePagina.EspessuraTrilho=Vidro.N("Traco",1.32);IconePagina.Foreground=Vidro.C("Secundario");
        var separador=(Border)Identidade.Children[2];separador.Height=35;separador.Margin=new(5,0,0,0);separador.Background=Vidro.C("Contorno");
        foreach(var b in Titulos.Children.OfType<Border>())if(b.Child is TextBlock t){Vidro.Tipo(t,Vidro.N("FonteTitulo",24),620,true);t.VerticalAlignment=VerticalAlignment.Center;}
        foreach(var a in Abas.Items){a.FontSize=14;a.FontWeight=new(){Weight=(ushort)(a.IsSelected?600:450)};a.Foreground=Vidro.C("Texto");a.Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent);}
    }
}
public sealed partial class MainWindow
{
    int tamanhoUI=-1;
    void PrepararFaixa(){
        LigarPaginasUI();
        FaixaVoceSabia.SizeChanged+=(_,e)=>AroDicas.Width=e.NewSize.Width;
        void AnimarAparencia(Grid casa,Button b,Border capa){
            void Sobre(bool ativo){
                capa.Background=Vidro.Fundo(ativo?"Vidro":"Superficie");
                casa.TranslationTransition=Animar?new Vector3Transition{Duration=TimeSpan.FromMilliseconds(240)}:null;
                casa.Translation=new(0,ativo&&Animar?-1:0,0);
            }
            void Pressao(bool ativo){
                casa.CenterPoint=new((float)casa.ActualWidth/2,17,0);float k=Animar&&ativo?.965f:1;
                casa.ScaleTransition=Animar?new Vector3Transition{Duration=TimeSpan.FromMilliseconds(ativo?90:215)}:null;
                casa.Scale=new(k,k,1);
            }
            b.PointerEntered+=(_,_)=>Sobre(true);b.PointerExited+=(_,_)=>{Sobre(false);Pressao(false);};
            b.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>Pressao(true)),true);
            b.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler((_,_)=>Pressao(false)),true);
            b.PointerCaptureLost+=(_,_)=>Pressao(false);
        }
        AnimarAparencia(CasaTema,BotaoTemaRapido,GrupoTemaRapido);
        AnimarAparencia(CasaAparencia,BotaoAparencia,CapaAparencia);
        var escala=Raiz.XamlRoot.RasterizationScale;
        Raiz.XamlRoot.Changed+=(r,_)=>{if(r.RasterizationScale!=escala){escala=r.RasterizationScale;AplicarUI();}};
    }
    void TamanhoAparenciaUI(double w){
        var curta=w<=850;
        double recuo=curta?6:MedidaUI("RecuoAparencia");
        CapaAparencia.Width=w>1110?109:curta?31:34;
        GrupoTemaRapido.Width=curta?30:34;
        CapaAparencia.Height=GrupoTemaRapido.Height=curta?32:34;
        BotaoAparencia.Width=CapaAparencia.Width-2;
        BotaoTemaRapido.Width=GrupoTemaRapido.Width-2;
        BotaoAparencia.Height=BotaoTemaRapido.Height=CapaAparencia.Height-2;
        BotaoAparencia.Padding=new(w>1110?11:0,0,w>1110?11:0,0);
        GrupoAparencia.Spacing=w>1110?7:w<=740?6:4;
        GrupoAparencia.Margin=new(0,0,recuo,0);
        BarraTitulo.Height=w<=630?59:w<=740?65:curta?84:92;
        FaixaVoceSabia.Visibility=w<=740?Visibility.Collapsed:Visibility.Visible;
        AroDicas.Visibility=FaixaVoceSabia.Visibility;
        FaixaVoceSabia.Margin=AroDicas.Margin=curta?new(0,5,0,5):new(0,8,0,8);
        BlocoFerramentas.Margin=w<=740?new(0,(BarraTitulo.Height-32)/2,0,0):new(0,0,0,curta?5:8);
    }
    void AplicarFaixaVisual(){
        Vidro.Aro(AroExterno,25,.3,"AroJanela");
        Vidro.Aro(AroAparencia,17,.55,"Divisao");Vidro.Aro(AroTema,17,.55,"Divisao");
        Vidro.Aro(AroDicas,18,.55,"Divisao");Vidro.Aro(AroOcorrencias,16,.55,"Divisao");Vidro.Aro(AroPesquisa,16,.55,"Divisao");
        FaixaVoceSabia.BorderBrush=MolduraPesquisa.BorderBrush=Vidro.Borda();
        FaixaVoceSabia.Background=Vidro.Fundo("Superficie");
        GrupoAparencia.Margin=new(0,0,MedidaUI("RecuoAparencia"),0);
        GrupoAparencia.VerticalAlignment=VerticalAlignment.Center;
        TamanhoAparenciaUI(Raiz.ActualWidth);
        CabecalhoEsquerdo.Margin=new(9,0,25,0);
        Vidro.Cartao(MolduraBarras,"Painel",25,0);
        Faixa.AcertarFaixa();
        foreach(var b in new[]{CapaAparencia,GrupoTemaRapido,GrupoOcorrencias}){
            b.Height=b==GrupoOcorrencias?32:34;b.MinHeight=0;Vidro.Cartao(b,"Superficie",17,2);
        }
        BotaoTemaRapido.Template=BotaoAparencia.Template=(ControlTemplate)Application.Current.Resources["PmvniBotaoPlano"];
        BotaoTemaRapido.HorizontalContentAlignment=BotaoAparencia.HorizontalContentAlignment=HorizontalAlignment.Center;
        BotaoTemaRapido.BorderThickness=BotaoAparencia.BorderThickness=new(0);
        BotaoTemaRapido.Background=BotaoAparencia.Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        BotaoTemaRapido.Margin=BotaoAparencia.Margin=new(0);
        BotaoTemaRapido.Content=Vidro.Icone(escuro?16:15,17,Cor("Texto"));
        var painelAparencia=(StackPanel)BotaoAparencia.Content;painelAparencia.Spacing=7;painelAparencia.HorizontalAlignment=HorizontalAlignment.Center;
        painelAparencia.Children.RemoveAt(0);painelAparencia.Children.Insert(0,Vidro.Icone(14,17,Cor("Texto")));
        BotaoAparencia.MinWidth=BotaoAparencia.MinHeight=BotaoTemaRapido.MinHeight=0;
        BotaoTemaRapido.Width=BotaoTemaRapido.Height=32;BotaoTemaRapido.MinWidth=0;BotaoTemaRapido.Padding=new(0);
        BotaoAparencia.Height=32;BotaoAparencia.HorizontalAlignment=HorizontalAlignment.Stretch;TamanhoAparenciaUI(Raiz.ActualWidth);Vidro.Tipo(TextoAparencia,13,450);
        foreach(var b in new[]{BotaoPesquisaAnterior,BotaoPesquisaProxima}){
            var p=(StackPanel)b.Content;var t=b==BotaoPesquisaAnterior?RotuloAnterior:RotuloProximo;
            t.FontSize=14;t.FontWeight=new(){Weight=400};b.Height=30;b.MinHeight=0;b.Margin=new(0);
            b.Resources["ButtonBackgroundPointerOver"]=Cor("FundoHover");
        }
        Pilulas.SetAdaptar(AtalhoPesquisa,false);AtalhoPesquisa.Background=Cor("Superficie");AtalhoPesquisa.BorderBrush=Cor("Contorno");AtalhoPesquisa.CornerRadius=new(6);
        AtalhoPesquisa.BorderThickness=new(1);AtalhoPesquisa.Height=19;AtalhoPesquisa.Padding=new(5,0,5,0);
        var texto=(TextBlock)AtalhoPesquisa.Child;Vidro.Tipo(texto,12);texto.Foreground=Cor("Secundario");
        tamanhoUI = -1;
        DimensoesUI();
        novoRelatorioCriado?.VisualMonitorUI();
        PintarPaginaUI();
    }
    void PrepararMonitor(PaginaNovoRelatorio pagina)
    {
        pagina.MontarMenuUI();
        pagina.LigarDicas(Raiz);
        pagina.MenuMonitor.OpenPaneLength = MedidaUI("Lateral");
        foreach (var botao in new[] { pagina.BotaoMostrarRegistro, pagina.BotaoNovaAnalise, pagina.BotaoPausarAnalise, pagina.BotaoCancelarAnalise })
            Vidro.Hover(botao);
        tamanhoUI = -1;
        DimensoesUI();
        pagina.VisualMonitorUI();
    }
    void DimensoesUI(){
        if (novoRelatorioCriado is null) return;
        int k=Raiz.ActualWidth switch{<=850=>0,<1100=>1,<1360=>2,_=>3};
        NR.AjustarPainelUI(Raiz.ActualWidth);if(tamanhoUI==k)return;tamanhoUI=k;
        NR.AcoesUI(Raiz.ActualWidth);NR.LarguraUI(k);
    }
}
