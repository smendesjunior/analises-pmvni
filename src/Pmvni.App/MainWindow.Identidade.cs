using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Input;
using Windows.UI.ViewManagement;

namespace Pmvni.App;
public sealed partial class MainWindow
{
    bool escuro, sobreDica;
    static bool Animar => Movimento.Permitido;
    static double MedidaUI(string nome) => nome switch
    {
        "RaioDica" => 17,
        "RaioSelo" => 14,
        "RaioCampo" => 16,
        "RaioMenu" => 21,
        "RaioLinha" => 14,
        "RaioFaixa" => 17,
        "EspacoMenu" => 7,
        "DistanciaMenu" => 7,
        "AlturaLinha" => 38,
        "EspacoGrupos" => 9,
        "FonteDica" => 13,
        "FonteCampo" => 13,
        "FonteMenu" => 14,
        "FonteProcesso" => 29,
        "Lateral" => 233,
        "EntradaDicaMs" => 270,
        "EntradaMenuMs" => 260,
        "EntradaLinhaMs" => 230,
        "SubidaDica" => 6,
        "Seta" => 2,
        "EscalaClique" => 0.965,
        "TrilhoAberto" => 218,
        "TrilhoFechado" => 50,
        "TrilhoRaio" => 22,
        "ItemRaio" => 20,
        "ItemAltura" => 40,
        "Glifo" => 21,
        "Traco" => 1.32,
        "FonteTrilho" => 14,
        "EscalaHover" => 1.15,
        "HoverMs" => 280,
        "EsperaTrilhoMs" => 220,
        "AbrirTrilhoMs" => 270,
        "NomesMs" => 160,
        "AtrasoNomesMs" => 55,
        "DesfoqueTrilho" => 18,
        "AlturaFaixa" => 51,
        "AlturaAcao" => 32,
        "RaioCartao" => 17,
        "FonteTitulo" => 24,
        "FonteAcao" => 14,
        "FonteSecao" => 22,
        "FonteNome" => 15,
        "FonteNavegacao" => 14,
        "FonteLegenda" => 13,
        "FonteStatus" => 12,
        "FontePorcentagem" => 37,
        "AlturaNavegacao" => 40,
        "IntervaloNavegacao" => 5,
        "DeslizarMs" => 345,
        "EntradaPainelMs" => 320,
        "IntervaloPainelMs" => 28,
        "ExpandirMs" => 250,
        "Anel" => 220,
        "Malha" => 1.0,
        "IntensidadeSombra" => 0.58,
        "Luz" => 1,
        "AlturaEtapa" => 49,
        "EsperaEtapaMs" => 360,
        "TrocaEtapaMs" => 55,
        "LarguraDicaEtapa" => 253,
        "FontePagina" => 26,
        "FonteGrupo" => 20,
        "FonteCartao" => 16,
        "DescricaoCartao" => 13,
        "AlturaCartao" => 80,
        "EspacoCartoes" => 12,
        "EspacoGruposPagina" => 19,
        "RaioAcao" => 16,
        "EntradaCartaoMs" => 260,
        "ZoomAnel" => 1.09,
        "ZoomAnelMs" => 380,
        "RelevoPilulas" => 0.2,
        _ => throw new ArgumentOutOfRangeException(nameof(nome), nome, "Medida desconhecida")
    };
    SolidColorBrush Cor(string nome)
    {
        var valor = nome switch
        {
            "Fundo" => escuro ? 0xFF161617u : 0xFFE5E5E7u,
            "Texto" => escuro ? 0xFFF3F3F5u : 0xFF202126u,
            "Secundario" => escuro ? 0xFFBFBFC7u : 0xFF50535Bu,
            "Destaque" => 0xFF236444u,
            "TextoDestaque" => escuro ? 0xFF92C7A8u : 0xFF236444u,
            "Superficie" => escuro ? 0x4F24252Au : 0x4BF6F6FBu,
            "Interior" => escuro ? 0x12FFFFFFu : 0x77FFFFFFu,
            "Contorno" => escuro ? 0x26FFFFFFu : 0x26111218u,
            "Campo" => escuro ? 0x73121318u : 0x87FFFFFFu,
            "Selecao" => escuro ? 0x16FFFFFFu : 0x11151725u,
            "FundoHover" => escuro ? 0x16FFFFFFu : 0x0D202130u,
            "FundoAtivo" => escuro ? 0x33B3D8C2u : 0x8AC6D7CFu,
            "VidroTrilho" => escuro ? 0xC427282Du : 0xC5F2F2F5u,
            "BrilhoTrilho" => escuro ? 0x12FFFFFFu : 0xC9FFFFFFu,
            "Topo" => escuro ? 0x24FFFFFFu : 0xC7FFFFFFu,
            "Base" => escuro ? 0x27000000u : 0x15141620u,
            "BordaFina" => escuro ? 0x1CFFFFFFu : 0x15000000u,
            "Divisao" => escuro ? 0x19FFFFFFu : 0x19222633u,
            "Papel" => escuro ? 0x0BFFFFFFu : 0x45FAFAFFu,
            "Vidro" => escuro ? 0xB32C2D32u : 0x9EFEFEFFu,
            "TomTitulo" => escuro ? 0xFFFAFAFAu : 0xFF1B1C20u,
            "TintaAtiva" => 0xFFFFFFFFu,
            "Painel" => escuro ? 0x09FFFFFFu : 0x26FDFDFFu,
            "Aro" => escuro ? 0x21FFFFFFu : 0x150A0C15u,
            "AroJanela" => escuro ? 0x34000000u : 0x17141620u,
            "Reflexo" => escuro ? 0x17FFFFFFu : 0xABFFFFFFu,
            "FundoDicaEtapa" => escuro ? 0xC12B2C32u : 0xACFAFAFDu,
            "FundoCartao" => escuro ? 0xC02C2D32u : 0xA6FCFCFFu,
            "RealceCartao" => escuro ? 0xE4393B42u : 0xE6FFFFFFu,
            _ => throw new ArgumentOutOfRangeException(nameof(nome), nome, "Cor desconhecida")
        };
        return new(Windows.UI.Color.FromArgb((byte)(valor >> 24), (byte)(valor >> 16), (byte)(valor >> 8), (byte)valor));
    }
    void IniciarInterface()
    {
        ArteCabecalho.SizeChanged+=(_,_)=>RasterizarMarcaUI();
        PrepararFaixa();AplicarUI();
        Raiz.SizeChanged += (_, e) =>
        {
            if ((e.PreviousSize.Width <= 850) != (e.NewSize.Width <= 850))
                filaDeLayout.Solicitar(AjusteDeLayout.Escala | AjusteDeLayout.Largura);
        };
        Raiz.ActualThemeChanged+=(_,_)=>AplicarUI();
        FaixaVoceSabia.AddHandler(UIElement.TappedEvent,new TappedEventHandler((_,e)=>{
            if(e.OriginalSource is DependencyObject o && DentroDe(o,ProximaDica))return;
            AoAvancarDica(ProximaDica,new RoutedEventArgs());e.Handled=true;
        }),true);
        FaixaVoceSabia.PointerEntered+=(_,_)=>SobreDica(true);
        FaixaVoceSabia.PointerExited+=(_,_)=>{SobreDica(false);Pressionar(false);};
        FaixaVoceSabia.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>Pressionar(true)),true);
        FaixaVoceSabia.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler((_,_)=>Pressionar(false)),true);
        FaixaVoceSabia.PointerCaptureLost+=(_,_)=>Pressionar(false);
        FaixaVoceSabia.PointerCanceled+=(_,_)=>Pressionar(false);
        CaixaPesquisa.GotFocus+=(_,_)=>SugerirSeVazio();
        CaixaPesquisa.AddHandler(UIElement.TappedEvent,new TappedEventHandler((_,_)=>SugerirSeVazio()),true);
    }
    static readonly (double x,double y,double w,double h,double rx)[] filetesMarcaUI=[(1156.5,111,3,267,1.5),(1179,136.5,10.5,70.5,5.25),(1179,211.5,10.5,70.5,5.25),(1179,286.5,10.5,70.5,5.25),(1239,402,630,4.5,2.25),(1878,402,105,4.5,2.25),(1990.5,402,105,4.5,2.25),(2103,402,105,4.5,2.25)];
    void RasterizarMarcaUI(){
        var dpi=Raiz.XamlRoot?.RasterizationScale??1;
        double Alinhar(double x)=>Math.Round(x*dpi)/dpi;
        var w=Alinhar(ArteCabecalho.ActualWidth);
        var h=Alinhar(ArteCabecalho.ActualHeight);
        if(w<=0||h<=0)return;
        var sx=w/2154;var sy=h/350;
        for(var i=0;i<10;i++){
            var curva=((Microsoft.UI.Xaml.Shapes.Path)ArteCabecalho.Children[i]).Data;
            var escala=i<8?.5845:1;
            var x=i<8?-8:-74;
            var y=i<8?-5.5:-76;
            if(curva.Transform is not Microsoft.UI.Xaml.Media.MatrixTransform tr)
                curva.Transform=tr=new Microsoft.UI.Xaml.Media.MatrixTransform();
            tr.Matrix=new Microsoft.UI.Xaml.Media.Matrix(escala*sx,0,0,escala*sy,x*sx,y*sy);
        }
        for(var i=0;i<filetesMarcaUI.Length;i++){
            var r=(Microsoft.UI.Xaml.Shapes.Rectangle)ArteCabecalho.Children[10+i];
            var v=filetesMarcaUI[i];
            Canvas.SetLeft(r,Alinhar((v.x-74)*sx));Canvas.SetTop(r,Alinhar((v.y-76)*sy));
            r.Width=Math.Max(1/dpi,Alinhar(v.w*sx));r.Height=Math.Max(1/dpi,Alinhar(v.h*sy));
            r.RadiusX=r.RadiusY=v.rx*sx;
        }
    }
    void AplicarUI()
    {
        escuro=Raiz.ActualTheme==ElementTheme.Dark;
        TrilhoModulos.Configurar(MedidaUI,Cor,Raiz.ActualWidth);
        Raiz.ColumnDefinitions[0].Width=new GridLength(TrilhoModulos.LarguraReservada);
        if(new AccessibilitySettings().HighContrast)return;
        Raiz.UseLayoutRounding=true;
        Vidro.EscalaDaJanela(Raiz.XamlRoot?.RasterizationScale??1);
        AtualizarProfundidadeUI(MedidaUI("RelevoPilulas"));
        Raiz.Background=Cor("Fundo");
        if(Microsoft.UI.Windowing.AppWindowTitleBar.IsCustomizationSupported()){
            var barra=AppWindow.TitleBar;
            var cinza=Cor("Fundo").Color;
            barra.BackgroundColor=barra.InactiveBackgroundColor=cinza;
            barra.ButtonBackgroundColor=barra.ButtonInactiveBackgroundColor=cinza;
            barra.ForegroundColor=barra.ButtonForegroundColor=Cor("Texto").Color;
            barra.InactiveForegroundColor=barra.ButtonInactiveForegroundColor=Cor("Secundario").Color;
        }
        RasterizarMarcaUI();
        FaixaVoceSabia.Background=Cor(sobreDica?"Interior":"Superficie");
        FaixaVoceSabia.BorderBrush=SeloVoceSabia.BorderBrush=GrupoOcorrencias.BorderBrush=MolduraPesquisa.BorderBrush=Cor("Contorno");
        SeloVoceSabia.Background=Cor("Interior");GrupoOcorrencias.Background=Cor("Superficie");
        TextoVoceSabia.Foreground=RotuloVoceSabia.Foreground=CaixaPesquisa.Foreground=Cor("Texto");
        ((FontIcon)((StackPanel)SeloVoceSabia.Child).Children[0]).Foreground=ProximaDica.Foreground=IconePesquisa.Foreground=Cor("Secundario");
        FaixaVoceSabia.CornerRadius=new(MedidaUI("RaioDica"));SeloVoceSabia.CornerRadius=new(MedidaUI("RaioSelo"));
        TextoVoceSabia.FontSize=RotuloVoceSabia.FontSize=MedidaUI("FonteDica");
        TextoVoceSabia.FontWeight=new Windows.UI.Text.FontWeight{Weight=450};

        MolduraPesquisa.CornerRadius=FocoPesquisa.CornerRadius=new(MedidaUI("RaioCampo"));
        MolduraPesquisa.Background=Cor("Campo");CaixaPesquisa.FontSize=MedidaUI("FonteCampo");
        FocoPesquisa.BorderBrush=Cor("Destaque");FocoPesquisa.BorderThickness=new(0,0,0,2);
        FocoPesquisa.Margin=new(0);
        AtalhoPesquisa.CornerRadius=new(6);
        Faixa.CartaoFaixa.CornerRadius=new(MedidaUI("RaioFaixa"));
        molduraGeral.CornerRadius=new(MedidaUI("RaioMenu"));molduraGeral.BorderThickness=new(1);
        molduraGeral.Padding=new(0);rolagemGeral.Padding=new(MedidaUI("EspacoMenu"));
        AplicarFaixaVisual();
        if(ListaGeralAberta){PosicionarListaGeral();FormatarLinhas();}
    }
    void SugerirSeVazio()
    {
        if (!ListaGeralAberta && !fechada && CaixaPesquisa.Text.Trim().Length == 0) Sugerir();
    }
    void Sugerir()
    {
        var catalogo = funcoesGeral ??= PesquisaGeral.Funcoes();
        var acoes = new List<ItemPesquisaGeral>();
        Acao(ComandosApp.ArquivoAbrir, "Escolher um arquivo .rpmvni ou .pmvrel", "Abrir relatório");
        Acao(ComandosApp.CorreioNovo, "Escrever uma mensagem");
        if (novo is not { Gravando: true } && (modelos is null ||
            FluxoNovoDespacho.MotivoDesabilitado(Pmvni.Revisao.TipoDespacho.Generico, modelos, false) is null))
            Acao(ComandosApp.DespachosNovoGenerico, "Definir título e texto livres", "Novo despacho de uso geral");
        Acao(ComandosApp.ProcessosNovo, "Criar a pasta do processo");
        Acao(ComandosApp.PdfAbrir, "Escolher um PDF para análise");

        var modulos = catalogo.Where(x => x.Tipo == TipoResultadoGeral.Modulo && x.Modulo.HasValue)
            .OrderByDescending(x => x.Modulo == Modulo.Relatorios)
            .Select(x => Sugestao(x, x.Titulo, x.Modulo switch
            {
                Modulo.Relatorios => "Abrir relatórios e acompanhar análises",
                Modulo.Despachos => "Escolher um modelo de despacho",
                Modulo.Processos => "Consultar processos e documentos",
                Modulo.Legislacao => "Pesquisar nas leis anexadas",
                Modulo.Ajustes => "Configurar o Editor",
                _ => Modulos.Descricao(x.Modulo!.Value)
            })).ToArray();
        MostrarResultadosGerais("", [new("Ações rápidas", acoes), new("Módulos", modulos)], false, true);

        void Acao(string id, string descricao, string? titulo = null)
        {
            var item = catalogo.FirstOrDefault(x => x.Tipo == TipoResultadoGeral.Funcao && x.Dado is string comando && comando == id);
            if (item is not null) acoes.Add(Sugestao(item, titulo ?? item.Titulo, descricao));
        }

        static ItemPesquisaGeral Sugestao(ItemPesquisaGeral item, string titulo, string descricao) =>
            new(item.Tipo, titulo, descricao, item.Glifo, item.Chave, dado: item.Dado, modulo: item.Modulo)
            { Atalhos = item.Atalhos };
    }
    void PosicionarSugestoes(double x,double y)
    {
        var topo=y+MedidaUI("DistanciaMenu");
        var w=Math.Min(Math.Max(300,MolduraPesquisa.ActualWidth),Raiz.ActualWidth);
        molduraGeral.Width=w;molduraGeral.MaxHeight=Math.Max(0,Math.Min(Math.Min(405,Raiz.ActualHeight*.65),Raiz.ActualHeight-topo));
        resultadosGeral.HorizontalOffset=Math.Clamp(x+MolduraPesquisa.ActualWidth-w,0,Math.Max(0,Raiz.ActualWidth-w));
        resultadosGeral.VerticalOffset=topo;
    }
    void FormatarLinhas()
    {
        foreach(var (_,l) in linhasGeral)
        {
            l.Margin=new(0);l.MinHeight=MedidaUI("AlturaLinha");
            var descricao=(TextBlock)l.FindName("Onde");
            descricao.Foreground=Cor("Secundario");
            descricao.FontSize=12;
            descricao.Visibility=string.IsNullOrEmpty(descricao.Text)?Visibility.Collapsed:Visibility.Visible;
            var painel=(Grid)l.Children[2];painel.Padding=new(13,7,13,7);painel.ColumnSpacing=10;
            ((Grid)l.FindName("Icone")).Width=22;
            var t=(TextBlock)l.FindName("Titulo");t.FontSize=MedidaUI("FonteMenu");t.Foreground=Cor("Texto");
            var realce=(Border)l.FindName("Realce");realce.CornerRadius=new(MedidaUI("RaioLinha"));realce.Background=Cor("Selecao");realce.BorderThickness=new(0);
            var marca=(Border)l.FindName("Marca");marca.CornerRadius=new(MedidaUI("RaioLinha"));marca.BorderThickness=new(0);
        }
    }
    void SobreDica(bool sim)
    {
        sobreDica=sim;
        if(!new AccessibilitySettings().HighContrast)FaixaVoceSabia.Background=Cor(sim?"Interior":"Superficie");
        if(!Animar)return;
        var f=(FontIcon)ProximaDica.Content;
        f.TranslationTransition=new Vector3Transition{Duration=TimeSpan.FromMilliseconds(230)};
        f.Translation=new((float)(sim?MedidaUI("Seta"):0),0,0);
    }
    void Pressionar(bool sim)
    {
        var e=ConjuntoDicaUI;
        if(!Animar){e.ScaleTransition=null;e.Scale=new(1,1,1);return;}
        e.CenterPoint=new((float)e.ActualWidth/2,(float)e.ActualHeight/2,0);
        e.ScaleTransition=new Vector3Transition{Duration=TimeSpan.FromMilliseconds(sim?90:215)};
        var k=sim?(float)MedidaUI("EscalaClique"):1f;e.Scale=new(k,k,1);
    }
    void AnimarDica()
    {
        EntradaUI(TextoVoceSabia,MedidaUI("EntradaDicaMs"),(float)MedidaUI("SubidaDica"),.22f);
    }
    void AnimarMenu()
    {
        // Nunca mover ou escalar o visual que recebe o ponteiro.
        if (!Animar) return;
        var visual = ElementCompositionPreview.GetElementVisual(molduraGeral);
        var aparecer = visual.Compositor.CreateScalarKeyFrameAnimation();
        aparecer.InsertKeyFrame(0, .55f);
        aparecer.InsertKeyFrame(1, 1);
        aparecer.Duration = TimeSpan.FromMilliseconds(MedidaUI("EntradaMenuMs"));
        visual.StartAnimation("Opacity", aparecer);
    }
    void EntradaUI(FrameworkElement el,double ms,float y,float op,int atraso=0,bool menu=false)
    {
        if(!Animar||ms<=0)return;
        var v=ElementCompositionPreview.GetElementVisual(el);
        var c=v.Compositor;
        var curva=c.CreateCubicBezierEasingFunction(menu?new(.23f,.93f):new(.2f,.78f),menu?new(.26f,1):new(.24f,1));
        void Mover(string prop,float a,float b)
        {
            var anim=c.CreateScalarKeyFrameAnimation();
            anim.InsertKeyFrame(0,a);anim.InsertKeyFrame(1,b,curva);anim.Duration=TimeSpan.FromMilliseconds(ms);
            anim.DelayTime=TimeSpan.FromMilliseconds(atraso);
            anim.DelayBehavior=Microsoft.UI.Composition.AnimationDelayBehavior.SetInitialValueBeforeDelay;
            v.StartAnimation(prop,anim);
        }
        ElementCompositionPreview.SetIsTranslationEnabled(el,true);
        Mover("Translation.Y",y,0);Mover("Opacity",op,1);
        if(menu){v.CenterPoint=new((float)el.Width/2,0,0);Mover("Scale.X",.958f,1);Mover("Scale.Y",.958f,1);}
    }
}
