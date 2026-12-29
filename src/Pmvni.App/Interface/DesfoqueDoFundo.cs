using Microsoft.Graphics.Canvas.Effects;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

// O raio de AcrylicBrush é fixo. Suavizamos apenas o fundo das superfícies maiores,
// antes da tinta e da textura do Windows. O conteúdo e o foco ficam acima dos dois.
public sealed class DesfoqueDoFundo : XamlCompositionBrushBase
{
    // A tinta é aplicada depois do filtro. Menus deixam passar mais cor que o painel
    // do mapa e dispersam a amostra sobre uma área maior, para não revelar letras.
    internal const int RaioMenu = 29;
    internal const int SaturacaoMenu = 145;
    // RGBA compartilhado com os menus HTML do motor.
    internal const string MenuClaro = "ffffff1a";
    internal const string MenuEscuro = "10101073";
    public Microsoft.UI.Xaml.ElementTheme TemaMenu { get; set; }
    public Windows.UI.Color BaseAmostra { get; set; }

    Windows.UI.Color CorMenu()
    {
        var rgba = Convert.ToUInt32(TemaMenu == Microsoft.UI.Xaml.ElementTheme.Dark ? MenuEscuro : MenuClaro, 16);
        return Windows.UI.Color.FromArgb((byte)rgba, (byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8));
    }
    // No claro, letras escuras virariam manchas cinza. No escuro, a média em
    // sRGB apaga marcas claras. Misture a luz antes de aplicar a tinta da IA.
    static GammaTransferEffect Gama(Windows.Graphics.Effects.IGraphicsEffectSource entrada, float expoente) =>
        new() { Source = entrada, RedExponent = expoente, GreenExponent = expoente, BlueExponent = expoente, AlphaDisable = true };

    CompositionEffectFactory? fabrica;
    CompositionBackdropBrush? fundo;

    protected override void OnConnected()
    {
        if (CompositionBrush != null || !Movimento.TransparenciaPermitida) return;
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
                    BlurAmount = menu ? RaioMenu : 18,
                    BorderMode = EffectBorderMode.Hard,
                    Optimization = EffectOptimization.Speed
                };
                if (!menu) fabrica = compositor.CreateEffectFactory(filtro);
                else
                {
                    using var srgb = Gama(filtro, 1 / 2.2f);
                    using var cores = new SaturationEffect { Source = srgb, Saturation = SaturacaoMenu / 100f };
                    using var tinta = new ColorSourceEffect { Color = CorMenu() };
                    using var vidro = new CompositeEffect { Sources = { cores, tinta } };
                    fabrica = compositor.CreateEffectFactory(vidro);
                }
            }
            fundo = compositor.CreateBackdropBrush();
            var pincel = fabrica.CreateBrush();
            pincel.SetSourceParameter("Fundo", fundo);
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

    protected override void OnDisconnected() => Liberar();

    void Liberar()
    {
        var pincel = CompositionBrush;
        CompositionBrush = null;
        pincel?.Dispose();
        fundo?.Dispose();
        fundo = null;
    }
}
