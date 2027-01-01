using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;

namespace Pmvni.App;

// O raio de AcrylicBrush é fixo. Suavizamos apenas o fundo das superfícies maiores,
// antes da tinta e da textura do Windows. O conteúdo e o foco ficam acima dos dois.
public sealed class DesfoqueDoFundo : XamlCompositionBrushBase
{
    // A tinta é aplicada depois do filtro. Menus deixam passar mais cor que o painel
    // do mapa e dispersam a amostra sobre uma área maior, para não revelar letras.
    internal int? RaioTrilho {get;set;}
    internal static int RaioMenu => AparenciaDoMotor.Raio;
    internal const int SaturacaoMenu = 114;
    // Mínimos compartilhados com os menus dos visores internos. A tinta do
    // tema escuro protege os rótulos claros quando há papel atrás do menu.
    internal const double TintaMenuClaro = .10, TintaMenuEscuro = .34;
    public Microsoft.UI.Xaml.ElementTheme TemaMenu { get; set; }
    public Windows.UI.Color BaseAmostra { get; set; }

    Windows.UI.Color CorMenu()
    {
        var escuro = TemaMenu == ElementTheme.Dark;
        byte alfa = (byte)Math.Round(255 * AparenciaDoMotor.Tinta(escuro ? TintaMenuEscuro : TintaMenuClaro));
        return escuro
            ? Windows.UI.Color.FromArgb(alfa, 22, 23, 27)
            : Windows.UI.Color.FromArgb(alfa, 252, 252, 255);
    }
    // No claro, letras escuras virariam manchas cinza. No escuro, a média em
    // sRGB apaga marcas claras. Misture a luz antes de aplicar a tinta da IA.
    static GammaTransferEffect Gama(Windows.Graphics.Effects.IGraphicsEffectSource entrada, float expoente) =>
        new() { Source = entrada, RedExponent = expoente, GreenExponent = expoente, BlueExponent = expoente, AlphaDisable = true };

    CompositionEffectFactory? fabrica;
    CompositionBrush? fundo;
    CompositionColorBrush? tinta;
    CompositionVisualSurface? recorte;
    FrameworkElement? painel;
    internal bool AmostraDaJanelaAtiva => recorte is { SourceVisual: not null, SourceSize.X: > 0, SourceSize.Y: > 0 };

    static (FrameworkElement Alvo, DependencyProperty Propriedade, DesfoqueDoFundo Modelo)? AlvoPopup(FrameworkElement elemento)
    {
        static (FrameworkElement, DependencyProperty, DesfoqueDoFundo)? Direto(FrameworkElement e) => e switch
        {
            Control c when c.Background is DesfoqueDoFundo d => (c, Control.BackgroundProperty, d),
            Border b when b.Background is DesfoqueDoFundo d => (b, Border.BackgroundProperty, d),
            Panel p when p.Background is DesfoqueDoFundo d => (p, Panel.BackgroundProperty, d),
            _ => null
        };
        if (Direto(elemento) is { } achado) return achado;
        // ComboBox e AutoSuggestBox podem envolver a borda do popup em um Canvas ou ContentPresenter.
        int filhos = VisualTreeHelper.GetChildrenCount(elemento);
        for (int i = 0; i < filhos; i++)
            if (VisualTreeHelper.GetChild(elemento, i) is FrameworkElement filho && Direto(filho) is { } interno)
                return interno;
        return null;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, FundoDePopup<Brush>> fundos = new();

    // Um popup pode estar em outra árvore de composição. O backdrop nativo
    // então devolve alfa zero em toda a área. Use o conteúdo da janela (que
    // exclui os popups) como fonte do mesmo efeito, sem copiar pixels para a CPU.
    internal static void AplicarNoPopup(FrameworkElement elemento)
    {
        // A regulagem pode religar o vidro com o próprio menu aberto. Vincule
        // a origem desde a abertura e crie a amostra só quando houver vidro.
        if (elemento.XamlRoot?.Content == null || AlvoPopup(elemento) is not var (menu, prop, modelo)) return;
        if (ReferenceEquals(modelo.painel, menu))
        {
            if (modelo.CompositionBrush != null) modelo.Atualizar();
            modelo.Posicionar(null, EventArgs.Empty);
            return;
        }
        if (modelo.painel != null) return;
        // Em controles com Style (MenuFlyoutPresenter, FlyoutPresenter), não sobrescrever Background local;
        // em Border (ComboBox, AutoSuggestBox, busca geral), o Background vem do próprio template/recurso.
        bool localAnterior = menu.ReadLocalValue(prop) != DependencyProperty.UnsetValue;
        if (menu is Control && localAnterior) return;
        Vincular(menu, prop, localAnterior);
    }

    // A placa conserva o AcrylicBrush do Windows. O filtro ajustável usa só a
    // área interna, sem alcançar a máscara, os controles ou os cantos externos.
    // Se o compositor recusar a amostra, o acrílico da placa permanece visível.
    internal static void AplicarNoDialogo(ContentDialog dialogo, Border placa)
    {
        if (placa.Background is not AcrylicBrush && AparenciaDoMotor.Pincel(dialogo, "PmvniAcrilicoMenu") is DesfoqueDoFundo ||
            placa.Child is not Grid { Name: "DialogSpace", Background: null } area ||
            dialogo.ReadLocalValue(Control.BackgroundProperty) != DependencyProperty.UnsetValue) return;
        Vincular(area, Panel.BackgroundProperty, false, dialogo);
    }

    static void Vincular(FrameworkElement area, DependencyProperty prop, bool local, ContentDialog? dialogo = null)
    {
        if (fundos.TryGetValue(area, out _)) return;
        var origem = (FrameworkElement?)dialogo ?? area;
        var fundo = new FundoDePopup<Brush>(local);
        fundos.Add(area, fundo);
        void AtualizarFundo(bool aberto)
        {
            if (fundo.Aplicado is { } anterior && !ReferenceEquals(area.GetValue(prop), anterior)) return;
            var recurso = AparenciaDoMotor.Pincel(origem, "PmvniAcrilicoMenu");
            var vidro = fundo.Aplicado as DesfoqueDoFundo;
            if (aberto && recurso is DesfoqueDoFundo modelo)
            {
                if (vidro?.TemaMenu == modelo.TemaMenu) return;
                vidro = new DesfoqueDoFundo
                {
                    TemaMenu = modelo.TemaMenu, BaseAmostra = modelo.BaseAmostra,
                    FallbackColor = dialogo is null ? modelo.FallbackColor : Microsoft.UI.Colors.Transparent,
                    painel = area, fabrica = modelo.fabrica
                };
            }
            else vidro = null;
            if (fundo.Aplicado is DesfoqueDoFundo antigo)
            {
                area.LayoutUpdated -= antigo.Posicionar;
                antigo.painel = null;
            }
            if (fundo.Resolver(recurso, vidro) is { } pincel) area.SetValue(prop, pincel);
            else area.ClearValue(prop);
        }
        void Preferencia() => AtualizarFundo(true);
        void Tema(FrameworkElement _, object args) => Preferencia();
        var temaSolicitado = origem.RegisterPropertyChangedCallback(FrameworkElement.RequestedThemeProperty, (_, _) => Preferencia());
        void FecharDialogo(ContentDialog _, ContentDialogClosedEventArgs args) => Fechar();
        void Descarregar(object _, RoutedEventArgs args) => Fechar();
        void Fechar()
        {
            origem.ActualThemeChanged -= Tema;
            origem.UnregisterPropertyChangedCallback(FrameworkElement.RequestedThemeProperty, temaSolicitado);
            AparenciaDoMotor.Mudou -= Preferencia;
            if (dialogo is not null) dialogo.Closed -= FecharDialogo;
            else area.Unloaded -= Descarregar;
            fundos.Remove(area);
            AtualizarFundo(false);
            // No template, SetValue substituiu a expressão ThemeResource. Na
            // reabertura o tema pode ter mudado, inclusive de alto contraste.
            if (local) area.Loaded += Reabrir;
        }
        void Reabrir(object _, RoutedEventArgs args)
        {
            area.Loaded -= Reabrir;
            if (ReferenceEquals(area.GetValue(prop), fundo.Aplicado)) Vincular(area, prop, true);
        }
        // DialogSpace descarrega durante a transferência para o popup.
        if (dialogo is not null) dialogo.Closed += FecharDialogo;
        else area.Unloaded += Descarregar;
        origem.ActualThemeChanged += Tema;
        AparenciaDoMotor.Mudou += Preferencia;
        Preferencia();
    }

    void Posicionar(object? sender, object args)
    {
        if (recorte == null || painel?.XamlRoot?.Content is not { } raiz ||
            painel.ActualWidth <= 0 || painel.ActualHeight <= 0) return;
        var ponto = painel.TransformToVisual(raiz).TransformPoint(default);
        var origem = new Vector2((float)ponto.X, (float)ponto.Y);
        var tamanho = new Vector2((float)painel.ActualWidth, (float)painel.ActualHeight);
        if (recorte.SourceOffset != origem) recorte.SourceOffset = origem;
        if (recorte.SourceSize != tamanho) recorte.SourceSize = tamanho;
    }

    CompositionBrush ObterFundo(Compositor compositor)
    {
        if (painel?.XamlRoot?.Content is { } raiz)
        {
            var visual = ElementCompositionPreview.GetElementVisual(raiz);
            if (visual.Compositor == compositor)
            {
                recorte = compositor.CreateVisualSurface();
                recorte.SourceVisual = visual;
                Posicionar(null, EventArgs.Empty);
                painel.LayoutUpdated -= Posicionar;
                painel.LayoutUpdated += Posicionar;
                var fonte = compositor.CreateSurfaceBrush(recorte);
                fonte.Stretch = CompositionStretch.Fill;
                return fonte;
            }
        }
        return compositor.CreateBackdropBrush();
    }

    internal bool OpacoUI=>CompositionBrush is CompositionColorBrush cor && cor.Color.A==255;
    protected override void OnConnected()
    {
        AparenciaDoMotor.Mudou += Atualizar;
        Atualizar();
    }

    void Atualizar()
    {
        if (!AparenciaDoMotor.VidroAtivo)
        {
            var cor=BaseAmostra.A!=0?BaseAmostra:FallbackColor;
            if(cor.A==0)cor=TemaMenu==Microsoft.UI.Xaml.ElementTheme.Dark?
                Windows.UI.Color.FromArgb(255,42,43,47):Windows.UI.Color.FromArgb(255,240,240,243);
            cor.A=255;
            if(CompositionBrush is CompositionColorBrush solido)solido.Color=cor;
            else{
                Liberar();
                CompositionBrush=CompositionTarget.GetCompositorForCurrentThread().CreateColorBrush(cor);
            }
            return;
        }
        if(CompositionBrush is CompositionColorBrush)Liberar();
        if (CompositionBrush is CompositionEffectBrush atual)
        {
            atual.Properties.InsertScalar("Vidro.BlurAmount", RaioTrilho ?? RaioMenu);
            if (tinta != null) tinta.Color = CorMenu();
            return;
        }
        if (CompositionBrush != null) return;
        try
        {
            var compositor = CompositionTarget.GetCompositorForCurrentThread();
            // O dicionário de estilos compartilha esta receita entre as janelas.
            // A abertura de outra superfície não precisa recompilar o efeito.
            if (fabrica == null || fabrica.Compositor != compositor)
            {
                bool menu = TemaMenu != Microsoft.UI.Xaml.ElementTheme.Default;
                var entrada = new CompositionEffectSourceParameter("Fundo");
                // Sobre Mica o backdrop do XAML pode ter alfa menor que 1. Se esse
                // alfa atravessa o desfoque, o compositor volta a mostrar as letras
                // originais por baixo do resultado. Complete só os pixels ausentes
                // ANTES do filtro, conservando todas as cores do conteúdo já opaco.
                using var baseTema = menu ? new ColorSourceEffect { Color = BaseAmostra } : null;
                using var preenchido = menu ? new CompositeEffect { Sources = { baseTema!, entrada } } : null;
                using var luz = menu ? Gama(preenchido!, 2.2f) : null;
                using var filtro = new GaussianBlurEffect
                {
                    Source = menu ? luz : entrada,
                    Name = "Vidro",
                    BlurAmount = RaioTrilho ?? RaioMenu,
                    BorderMode = EffectBorderMode.Hard,
                    Optimization = EffectOptimization.Balanced
                };
                if (RaioTrilho.HasValue) { using var saturacao = new SaturationEffect { Source=filtro, Saturation=.68f }; fabrica=compositor.CreateEffectFactory(saturacao,new[] { "Vidro.BlurAmount" }); } else if (!menu) fabrica = compositor.CreateEffectFactory(filtro, new[] { "Vidro.BlurAmount" });
                else
                {
                    using var srgb = Gama(filtro, 1 / 2.2f);
                    using var cores = new SaturationEffect { Source = srgb, Saturation = SaturacaoMenu / 100f };
                    var cor = new CompositionEffectSourceParameter("Tinta");
                    using var vidro = new CompositeEffect { Sources = { cores, cor } };
                    fabrica = compositor.CreateEffectFactory(vidro, new[] { "Vidro.BlurAmount" });
                }
            }
            fundo = ObterFundo(compositor);
            var pincel = fabrica.CreateBrush();
            pincel.SetSourceParameter("Fundo", fundo);
            pincel.Properties.InsertScalar("Vidro.BlurAmount", RaioTrilho ?? RaioMenu);
            if (TemaMenu != ElementTheme.Default)
            {
                tinta = compositor.CreateColorBrush(CorMenu());
                pincel.SetSourceParameter("Tinta", tinta);
            }
            CompositionBrush = pincel;
        }
        catch (Exception erro) when (erro is System.Runtime.InteropServices.COMException
            or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            // Se o driver não aceitar o filtro, permanece a cor de segurança.
            fabrica = null;
            Liberar();
        }
    }

    protected override void OnDisconnected()
    {
        AparenciaDoMotor.Mudou -= Atualizar;
        Liberar();
    }

    void Liberar()
    {
        var pincel = CompositionBrush;
        CompositionBrush = null;
        pincel?.Dispose();
        fundo?.Dispose();
        fundo = null;
        tinta?.Dispose();
        tinta = null;
        if (painel != null) painel.LayoutUpdated -= Posicionar;
        recorte?.Dispose();
        recorte = null;
    }
}
