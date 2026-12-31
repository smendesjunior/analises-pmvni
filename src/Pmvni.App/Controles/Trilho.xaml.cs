using System.Numerics;
using System.Diagnostics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>Trilho de módulos com glifos e indicador de seleção. A janela troca a página ao receber
/// <see cref="ModuloEscolhido"/> e chama <see cref="Marcar"/> para atualizar o destaque.</summary>
public sealed partial class Trilho : UserControl
{
    sealed record Item(Button Botao, Border Fundo, TextBlock Rotulo, IconeDeModulo Icone,
        Border Selo, TextBlock SeloTexto, Grid Linha);

    readonly Dictionary<Modulo, Item> itens = new();
    readonly HashSet<Modulo> sob = new();
    readonly HashSet<Modulo> pressionados = new();
    /// <summary>Os selos de pendentes pedidos (sobrevivem a um novo <see cref="Montar"/>).</summary>
    readonly Dictionary<Modulo, (int Quantidade, string? Descricao)> selos = new();
    Modulo? atual;
    readonly DispatcherTimer espera=new(){Interval=TimeSpan.FromMilliseconds(220)};
    readonly Windows.UI.ViewManagement.AccessibilitySettings acesso=new();
    readonly BrushTransition fundoSuave=new(){Duration=TimeSpan.FromMilliseconds(170)};
    double aberta=218, compacta=50, glifo=21, traco=1.22, fonte=14, raioItem=20, altura=40, zoom=1.15;
    double tempoBarra=270, tempoGlifo=280, tempoNomes=160, atrasoNomes=55;
    bool movimento=true, estreita, ponteiro;
    bool Animar => movimento && Movimento.Permitido && IsLoaded;
    SolidColorBrush texto=new(Microsoft.UI.Colors.Black), cinza=new(Microsoft.UI.Colors.Gray), verde=new(Microsoft.UI.Colors.Green);
    SolidColorBrush hover=new(Microsoft.UI.Colors.Transparent), ativo=new(Microsoft.UI.Colors.Transparent), brilho=new(Microsoft.UI.Colors.Transparent);
    readonly SolidColorBrush vazio=new(Microsoft.UI.Colors.Transparent);
    double larguraBase => compacta-(estreita?6:0);
    internal double LarguraReservada => (Expandido ? aberta : larguraBase) + 2;
    public event Action<bool>? ExpansaoAlterada;
    public bool Expandido
    {
        get;
        set
        {
            if(field==value)return;
            espera.Stop();field=value;EmPrevia=false;
            var nome = value ? "Desafixar barra lateral" : "Fixar barra lateral";
            AutomationProperties.SetName(Alternar, nome);
            Dicas.Aplicar(Alternar, nome, value ? "Recolhe os nomes dos módulos." : "Mantém os nomes visíveis ao lado dos ícones.");
            AtualizarApresentacao();
            ExpansaoAlterada?.Invoke(value);
        }
    }
    internal bool EmPrevia {get;private set;}
    public Trilho()
    {
        InitializeComponent();
        Dicas.Aplicar(Alternar, "Fixar barra lateral", "Mantém os nomes visíveis ao lado dos ícones.");
        PrepararBotao(Alternar);
        Alternar.Click+=(_,_)=>Expandido=!Expandido;
        Alternar.PointerEntered+=(_,_)=>FundoAlternar.Background=hover;
        Alternar.PointerExited+=(_,_)=>FundoAlternar.Background=vazio;
        Raiz.PointerEntered+=(_,e)=>{ponteiro=true;AguardarPrevia(e);};
        Raiz.PointerExited+=(_,_)=>{ponteiro=false;if(!FocoInterno())FecharPrevia();};
        Raiz.PointerCanceled+=(_,_)=>FecharPrevia();
        espera.Tick+=(_,_)=>{espera.Stop();AbrirPrevia();};
        Raiz.GotFocus+=(_,_)=>{
            if(XamlRoot!=null && FocusManager.GetFocusedElement(XamlRoot) is Control {FocusState:FocusState.Keyboard}) AbrirPrevia();
        };
        Raiz.LostFocus+=(_,_)=>DispatcherQueue.TryEnqueue(()=>{
            if(XamlRoot!=null && !ponteiro && !FocoInterno())FecharPrevia();
        });
        Loaded+=(_,_)=>{AjustarBotoes();Terminar();};
        Unloaded+=(_,_)=>{espera.Stop();EmPrevia=false;PararAnimacoesGlifos();Terminar();};
        SizeChanged+=(_,e)=>{if(Math.Abs(e.NewSize.Height-e.PreviousSize.Height)>.1)AjustarBotoes();};
        Rolagem.ViewChanged+=(_,_)=>Baloes.FecharAoRolar(Rolagem);
    }
    bool FocoInterno()=>Alternar.FocusState==FocusState.Keyboard || itens.Values.Any(t=>t.Botao.FocusState==FocusState.Keyboard);
    void PrepararBotao(Button b)
    {
        Movimento.SetPressao(b,false);
        Movimento.SetAmpliarAoApontar(b,false);
        b.MinWidth=0;b.MinHeight=0;
        b.FocusVisualMargin=new(-2);
    }
    void AguardarPrevia(PointerRoutedEventArgs e)
    {
        if(!Expandido&&!EmPrevia&&!espera.IsEnabled && e.Pointer.PointerDeviceType==PointerDeviceType.Mouse && !e.Pointer.IsInContact)
            espera.Start();
    }
    internal void AbrirPrevia()
    {
        espera.Stop();
        if(!IsLoaded||Expandido||EmPrevia)return;
        EmPrevia=true;AtualizarApresentacao();
    }
    internal bool FecharPrevia()
    {
        espera.Stop();
        if(!EmPrevia)return false;
        EmPrevia=false;AtualizarApresentacao();return true;
    }
    internal void Configurar(Func<string,double> medida, Func<string,SolidColorBrush> cor,double largura)
    {
        double N(string k,double min,double max)=>Math.Clamp(medida(k),min,max);
        aberta=N("TrilhoAberto",180,340);compacta=N("TrilhoFechado",48,74);
        estreita=largura<=850;
        raioItem=N("ItemRaio",0,40);altura=N("ItemAltura",32,56);
        glifo=N("Glifo",14,26);traco=N("Traco",.5,3);fonte=N("FonteTrilho",10,20);
        zoom=N("EscalaHover",1,1.35);tempoGlifo=N("HoverMs",1,1200);tempoBarra=N("AbrirTrilhoMs",1,1200);
        tempoNomes=N("NomesMs",1,1200);atrasoNomes=N("AtrasoNomesMs",0,500);
        espera.Interval=TimeSpan.FromMilliseconds(N("EsperaTrilhoMs",1,1200));
        movimento=Movimento.Permitido;
        texto=cor("Texto");cinza=cor("Secundario");verde=cor("TextoDestaque");hover=cor("FundoHover");ativo=cor("FundoAtivo");brilho=cor("BrilhoTrilho");
        var dark=ActualTheme==ElementTheme.Dark;
        var sistema=new Windows.UI.ViewManagement.UISettings();
        if(acesso.HighContrast)
        {
            texto=cinza=new(sistema.UIElementColor(Windows.UI.ViewManagement.UIElementType.WindowText));
            ativo=hover=new(sistema.UIElementColor(Windows.UI.ViewManagement.UIElementType.Highlight));
            verde=new(sistema.UIElementColor(Windows.UI.ViewManagement.UIElementType.HighlightText));
            brilho=vazio;
        }
        static LinearGradientBrush Gradiente(Point de,Point ate,params (double offset,byte a,byte r,byte g,byte b)[] cores)
        {
            var brush=new LinearGradientBrush{StartPoint=de,EndPoint=ate};
            foreach(var c in cores)brush.GradientStops.Add(new GradientStop{Offset=c.offset,Color=Windows.UI.Color.FromArgb(c.a,c.r,c.g,c.b)});
            return brush;
        }
        Vidro.BorderBrush=acesso.HighContrast?texto:dark?
            Gradiente(new(0,0),new(0,1),(0,33,255,255,255),(.08,18,255,255,255),(.92,18,255,255,255),(1,51,0,0,0)):
            Gradiente(new(0,0),new(0,1),(0,184,255,255,255),(.08,201,255,255,255),(.92,201,255,255,255),(1,27,20,22,32));
        var baseCor=acesso.HighContrast?sistema.UIElementColor(Windows.UI.ViewManagement.UIElementType.Window):dark?Windows.UI.Color.FromArgb(255,48,48,51):Microsoft.UI.Colors.White;
        // Complete o alfa antes do desfoque, inclusive sobre uma WebView2. O trilho muda
        // de largura sem atravessar os comandos do documento com opacidade parcial.
        var baseTrilho = acesso.HighContrast ? baseCor : cor("Fundo").Color;
        var temaTrilho = dark ? ElementTheme.Dark : ElementTheme.Light;
        if (Plano.Background is not DesfoqueDoFundo atualPlano || atualPlano.TemaMenu != temaTrilho || atualPlano.BaseAmostra != baseTrilho)
            Plano.Background = new DesfoqueDoFundo
            {
                FallbackColor = baseTrilho, BaseAmostra = baseTrilho,
                TemaMenu = temaTrilho
            };
        Tinta.Background = AparenciaDoMotor.VidroAtivo ? cor("VidroTrilho") : new SolidColorBrush(baseTrilho);
        var escalaReflexo = AparenciaDoMotor.VidroAtivo ? AparenciaDoMotor.Vidro / 100d : 0;
        byte RAlfa(double a) => (byte)Math.Round(a * escalaReflexo);
        Reflexo.Background=!AparenciaDoMotor.VidroAtivo?vazio:dark?
            Gradiente(new(0,0),new(1,1),(0,RAlfa(18),255,255,255),(.38,0,255,255,255),(.68,RAlfa(2),255,255,255),(1,RAlfa(10),255,255,255)):
            Gradiente(new(0,0),new(1,1),(0,RAlfa(104),255,255,255),(.37,0,255,255,255),(.67,RAlfa(5),255,255,255),(1,RAlfa(82),255,255,255));
        PainelIcone.Stroke=texto;
        CaixaAlternar.Width=larguraBase-12;
        FundoAlternar.BackgroundTransition=Animar?fundoSuave:null;
        foreach(var m in itens.Keys)ConfigurarItem(m);
        AjustarBotoes();Terminar();
    }
    void ConfigurarItem(Modulo m)
    {
        var t=itens[m];
        var linha=t.Linha;
        linha.ColumnDefinitions[0].Width=new(larguraBase-12);
        t.Rotulo.TextWrapping=TextWrapping.NoWrap;t.Rotulo.MaxLines=1;t.Rotulo.TextTrimming=TextTrimming.Clip;
        t.Icone.UseLayoutRounding=true;t.Icone.Width=t.Icone.Height=glifo;
        t.Icone.EspessuraTrilho=traco;
        t.Rotulo.FontWeight=new Windows.UI.Text.FontWeight{Weight=450};
        t.Rotulo.FontSize=fonte;
        t.Rotulo.FontFamily=new FontFamily("Segoe UI Variable Text, Segoe UI");
        t.Fundo.BackgroundTransition=Animar?fundoSuave:null;
        t.Icone.MostrarPreenchido(m==atual || m is Modulo.Gemini or Modulo.WhatsApp,false);
        Pintar(m);
    }
    void AjustarBotoes()
    {
        var h = Math.Clamp(Math.Floor(((ActualHeight > 0 ? ActualHeight : 850) - 55) / 17), 32, altura);
        Alternar.Height=h;
        var raio = Math.Min(raioItem, Math.Min(h, Mostrar ? aberta - 12 : larguraBase - 12) / 2);
        var r = new CornerRadius(raio);
        Vidro.CornerRadius = new CornerRadius(raio + Lista.Margin.Top - Vidro.Margin.Top);
        FundoAlternar.CornerRadius=Alternar.CornerRadius=r;
        foreach(var t in itens.Values){t.Botao.Height=h;t.Botao.CornerRadius=t.Fundo.CornerRadius=r;}
    }
    public void Marcar(Modulo m)
    {
        atual=m;
        foreach(var (id,t) in itens)
        {
            t.Icone.MostrarPreenchido(id==m||id is Modulo.Gemini or Modulo.WhatsApp,false);
            AutomationProperties.SetItemStatus(t.Botao,id==m?"Selecionado":"");
            Pintar(id);
        }
        if(Botao(m) is {IsLoaded:true} b)b.StartBringIntoView(new BringIntoViewOptions{AnimationDesired=false});
    }
    void Pintar(Modulo m)
    {
        var t=itens[m];
        var sobre=sob.Contains(m);
        var selecionado=m==atual;
        var cor=selecionado||sobre&&acesso.HighContrast?verde:texto;
        t.Icone.Foreground=m==Modulo.Gemini&&!acesso.HighContrast?cinza:cor;
        t.Rotulo.Foreground=cor;
        t.Fundo.Background=selecionado?ativo:sobre?hover:vazio;
        t.Fundo.BorderThickness=selecionado?new Thickness(0,1,0,0):default;
        t.Fundo.BorderBrush=brilho;
        if(selecionado&&t.Fundo.Shadow==null){t.Fundo.Shadow=new ThemeShadow();Elevacao.SetAltura(t.Fundo,3);}
        if(!selecionado&&t.Fundo.Shadow!=null){t.Fundo.Shadow=null;Elevacao.SetAltura(t.Fundo,0);}
        AnimarGlifoUI(t.Icone,sobre);
        Escalar(t.Fundo,pressionados.Contains(m)?.965f:1,pressionados.Contains(m)?90:215,false);
    }
    sealed class EstadoGlifoUI(double inicioPx, double fimPx, double dpi, long t0)
    {
        public double InicioPx = inicioPx, FimPx = fimPx, Dpi = dpi;
        public long T0 = t0;
    }
    readonly Dictionary<IconeDeModulo, EstadoGlifoUI> animacoesGlifo = [];
    bool quadroGlifosLigado;

    void PararAnimacoesGlifos()
    {
        animacoesGlifo.Clear();
        if (quadroGlifosLigado) { CompositionTarget.Rendering -= QuadroGlifos; quadroGlifosLigado = false; }
    }

    void QuadroGlifos(object? sender, object e)
    {
        if (animacoesGlifo.Count == 0) { PararAnimacoesGlifos(); return; }
        var agora = Stopwatch.GetTimestamp();
        List<IconeDeModulo>? concluidos = null;
        foreach (var (icone, st) in animacoesGlifo)
        {
            var t = !Animar || !icone.IsLoaded ? 1 : Math.Min(1, Stopwatch.GetElapsedTime(st.T0, agora).TotalMilliseconds / tempoGlifo);
            var p = 1 - Math.Pow(1 - t, 3);
            var lado = Math.Round(st.InicioPx + (st.FimPx - st.InicioPx) * p) / st.Dpi;
            if (icone.TamanhoUI != lado) icone.AjustarVetorUI(lado);
            if (t >= 1) (concluidos ??= []).Add(icone);
        }
        if (concluidos != null) foreach (var ic in concluidos) animacoesGlifo.Remove(ic);
        if (animacoesGlifo.Count == 0) PararAnimacoesGlifos();
    }

    void AnimarGlifoUI(IconeDeModulo icone,bool sobre)
    {
        double dpi=XamlRoot?.RasterizationScale??1;
        double atual=icone.TamanhoUI>0?icone.TamanhoUI:icone.Width;
        double inicioPx=Math.Round(atual*dpi);
        double fimPx=Math.Round(glifo*dpi*(sobre&&Animar?zoom:1));
        if(!Animar||!icone.IsLoaded||inicioPx==fimPx){
            animacoesGlifo.Remove(icone);
            var lado=fimPx/dpi;
            if(icone.TamanhoUI!=lado)icone.AjustarVetorUI(lado);
            if(animacoesGlifo.Count==0)PararAnimacoesGlifos();
            return;
        }
        if(animacoesGlifo.TryGetValue(icone,out var existente)&&existente.FimPx==fimPx&&existente.Dpi==dpi)return;
        animacoesGlifo[icone]=new(inicioPx,fimPx,dpi,Stopwatch.GetTimestamp());
        if(!quadroGlifosLigado){quadroGlifosLigado=true;CompositionTarget.Rendering+=QuadroGlifos;}
    }
    void Escalar(FrameworkElement e,float escala,double ms,bool mola)
    {
        var v=ElementCompositionPreview.GetElementVisual(e);
        if(!Animar){v.StopAnimation("Scale");v.Scale=Vector3.One;return;}
        v.CenterPoint=new((float)e.ActualWidth/2,(float)e.ActualHeight/2,0);
        var c=v.Compositor;
        var a=c.CreateVector3KeyFrameAnimation();
        a.Duration=TimeSpan.FromMilliseconds(ms);
        a.InsertExpressionKeyFrame(0,"this.StartingValue");
        a.InsertKeyFrame(1,new(escala,escala,1),c.CreateCubicBezierEasingFunction(mola?new(.25f,1.45f):new(.2f,.78f),mola?new(.4f,1):new(.2f,1)));
        v.StartAnimation("Scale",a);
    }
    double progresso,origem,nomes,nomesDe,translacao,translacaoDe;
    long inicio;
    bool Mostrar=>Expandido||EmPrevia;
    void AtualizarApresentacao()
    {
        AjustarBotoes();
        CompositionTarget.Rendering-=Quadro;
        if(!Animar){Terminar();return;}
        origem=progresso;nomesDe=nomes;translacaoDe=translacao;
        inicio=Stopwatch.GetTimestamp();
        Vidro.Visibility=Visibility.Visible;
        foreach(var t in itens.Values)t.Rotulo.Visibility=Visibility.Visible;
        CompositionTarget.Rendering+=Quadro;
    }
    static double Curva(double t,double x1,double y1,double x2,double y2)
    {
        if(t<=0)return 0;if(t>=1)return 1;
        static double Cubo(double x,double a,double b)=>3*x*(1-x)*((1-x)*a+x*b)+x*x*x;
        double lo=0,hi=1;
        for(int i=0;i<13;i++){var mid=(lo+hi)/2;if(Cubo(mid,x1,x2)<t)lo=mid;else hi=mid;}
        return Cubo((lo+hi)/2,y1,y2);
    }
    void Quadro(object? sender,object e)
    {
        var t=Stopwatch.GetElapsedTime(inicio).TotalMilliseconds;
        double fim=Mostrar?1:0;
        var atraso=Mostrar?atrasoNomes:0;
        if(!Animar||t>=Math.Max(tempoBarra,tempoNomes)+atraso){Terminar();return;}
        progresso=origem+(fim-origem)*Curva(t/tempoBarra,.21,.85,.23,1);
        nomes=nomesDe+(fim-nomesDe)*Curva((t-atraso)/tempoNomes,.25,.1,.25,1);
        translacao=translacaoDe+(fim-translacaoDe)*Curva((t-atraso)/tempoBarra,.2,.78,.2,1);
        Dispor();
    }
    void Terminar()
    {
        CompositionTarget.Rendering-=Quadro;
        progresso=nomes=translacao=Mostrar?1:0;
        Vidro.Visibility=Mostrar?Visibility.Visible:Visibility.Collapsed;
        foreach(var t in itens.Values)t.Rotulo.Visibility=Mostrar?Visibility.Visible:Visibility.Collapsed;
        Dispor();
    }
    void Dispor()
    {
        Raiz.Width=larguraBase+(aberta-larguraBase)*progresso;
        Vidro.Opacity = Mostrar || progresso > 0 ? 1 : 0;
        foreach(var t in itens.Values)
        {
            t.Rotulo.Opacity=nomes;
            t.Rotulo.Translation=new((float)(-8*(1-translacao)),0,0);
            bool exibir=progresso>.75;
            Grid.SetColumn(t.Selo,exibir?2:0);
            t.Selo.HorizontalAlignment=HorizontalAlignment.Right;
            t.Selo.VerticalAlignment=exibir?VerticalAlignment.Center:VerticalAlignment.Top;
            t.Selo.Margin=exibir?new Thickness(6,0,12,0):new Thickness(0,-4,0,0);
            t.SeloTexto.FontSize=exibir?Tipografia.SeloAberto:Tipografia.SeloFechado;
        }
    }
    internal double SobraDeRolagem => Rolagem.ScrollableHeight;

    public event Action<Modulo>? ModuloEscolhido;

    /// <summary>Os módulos do trilho, na ordem dada (Ajustes vai para o pé).</summary>
    public IReadOnlyList<Modulo> Modulos => itens.Keys.ToList();

    /// <summary>O módulo marcado como ativo (fundo, glifo preenchido e "Selecionado" para o Narrador), ou null antes do primeiro <see cref="Marcar"/>.</summary>
    public Modulo? Ativo => atual;

    /// <summary>O botão do módulo (o roteiro foca e navega com as setas).</summary>
    internal Button? Botao(Modulo m) => itens.TryGetValue(m, out var i) ? i.Botao : null;

    static Style Estilo(string chave) => (Style)Application.Current.Resources[chave];

    public void Montar(IReadOnlyList<Modulo> modulos)
    {
        Baloes.Fechar(this);

        Cima.Children.Clear();
        Baixo.Children.Clear();
        itens.Clear();
        sob.Clear();
        pressionados.Clear();
        foreach (var m in modulos)
        {
            var icone = new IconeDeModulo { Modulo = m };
            icone.Height = icone.Width = 21;
            if(m==Modulo.Gemini) Movimento.MarcaGemini(icone);

            var rotulo = new TextBlock { Text = Pmvni.App.Modulos.Rotulo(m), Style = Estilo("PmvniTrilhoRotuloStyle"), Margin = new Thickness(4, 0, 0, 0) };
            var conteudo = new Grid
            {
                VerticalAlignment = VerticalAlignment.Center,
                ColumnDefinitions = { new() { Width = new GridLength(38) }, new(), new() { Width = GridLength.Auto } },
                Children = { icone, rotulo },
            };
            Grid.SetColumn(rotulo, 1);
            var seloTexto = new TextBlock { Style = (Style)Resources["PmvniSeloTextoStyle"] };
            var seloFundo = new Border { Style = (Style)Resources["PmvniSeloFundoStyle"], Child = seloTexto };
            var selo = new Border
            {
                Style = (Style)Resources["PmvniSeloContornoStyle"], Child = seloFundo,
            };
            AutomationProperties.SetAccessibilityView(selo, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            Canvas.SetZIndex(selo, 1);
            conteudo.Children.Add(selo);
            // O selo de não lidas fica acima da curva no modo compacto.
            var fundo = new Border { Style = Estilo("PmvniTrilhoFundoInativoStyle"), IsHitTestVisible = false };
            var botao = new Button
            {
                Content = new Grid { Children = { fundo, conteudo } },
                Style = Estilo("PmvniTrilhoItemStyle"),
                Tag = m,
                AccessKey = Pmvni.App.Modulos.Numero(m).ToString(System.Globalization.CultureInfo.InvariantCulture),
            };
            AutomationProperties.SetName(botao, Pmvni.App.Modulos.Rotulo(m));
            if (Pmvni.App.Modulos.TemAtalho(m))
                AutomationProperties.SetAcceleratorKey(botao, "Ctrl+" + Pmvni.App.Modulos.Numero(m));
            Dicas.AplicarComando(botao, Pmvni.App.Modulos.Comando(m), Pmvni.App.Modulos.Rotulo(m), m);
            PrepararBotao(botao);
            botao.Click += (_, _) =>
            {
                FecharPrevia();
                ModuloEscolhido?.Invoke(m);
            };
            botao.GotFocus += (_, _) => Pintar(m);
            botao.LostFocus += (_, _) => Pintar(m);
            botao.PointerEntered += (_, e) => { AguardarPrevia(e); sob.Add(m); Pintar(m); };
            botao.PointerExited += (_, _) => { sob.Remove(m); pressionados.Remove(m); Pintar(m); };
            botao.PointerCaptureLost += (_, _) => { pressionados.Remove(m); Pintar(m); };
            // O Button marca PointerPressed/Released como tratados: o trilho os ouve mesmo assim (handledEventsToo).
            botao.AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => { pressionados.Add(m); Pintar(m); }), true);
            botao.AddHandler(PointerReleasedEvent, new PointerEventHandler((_, _) => { pressionados.Remove(m); Pintar(m); }), true);
            (Pmvni.App.Modulos.Embaixo(m) ? Baixo : Cima).Children.Add(botao);
            itens[m] = new Item(botao, fundo, rotulo, icone, selo, seloTexto, conteudo);
            ConfigurarItem(m);
            PintarSelo(m);
        }
        AjustarBotoes();
        if (atual is { } a) Marcar(a);
    }

    /// <summary>Selo de pendentes ao lado do ícone do módulo: círculo vermelho com a quantidade ("99+" acima de 99). Zero ou
    /// desconhecido (null) esconde o selo. A <paramref name="descricao"/> ("3 não lidas") entra no nome lido pelo Narrador.</summary>
    public void DefinirSelo(Modulo m, int? quantidade, string? descricao)
    {
        (int, string?)? novo = quantidade is > 0 ? (quantidade.Value, descricao) : null;
        (int, string?)? atualDoSelo = selos.TryGetValue(m, out var antes) ? antes : null;
        if (novo == atualDoSelo) return;
        if (novo is { } n) selos[m] = n; else selos.Remove(m);
        PintarSelo(m);
    }

    internal bool SeloComEspaco(Modulo m) => itens.TryGetValue(m, out var i)
        && i.SeloTexto.ActualWidth > 0 && i.SeloTexto.ActualHeight > 0 && !i.SeloTexto.IsTextTrimmed
        && i.Selo.ActualWidth >= i.SeloTexto.ActualWidth && i.Selo.ActualHeight >= i.SeloTexto.ActualHeight;

    /// <summary>O que o selo do módulo mostra agora (null = escondido). Para o modo --captura e os roteiros.</summary>
    internal string? TextoDoSelo(Modulo m) => itens.TryGetValue(m, out var i) && i.Selo.Visibility == Visibility.Visible ? i.SeloTexto.Text : null;

    void PintarSelo(Modulo m)
    {
        if (!itens.TryGetValue(m, out var i)) return;
        (int Quantidade, string? Descricao)? s = selos.TryGetValue(m, out var v) ? v : null;
        var texto = SeloDePendentes.Texto(s?.Quantidade);
        i.SeloTexto.Text = texto ?? "";
        i.Selo.Visibility = texto is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(i.Botao, SeloDePendentes.NomeAcessivel(Pmvni.App.Modulos.Rotulo(m), s?.Quantidade, s?.Descricao));
    }

}
