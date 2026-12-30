using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Pmvni.App.Correio.Composicao;

public sealed partial class PainelDeEscrita
{
    bool integrado;
    (double Esquerda, double Direita) reservaTitulo;

    // Só a janela destacada registra áreas não cliente. A resposta dentro de uma
    // conversa conserva integralmente o título e as regiões da janela principal.
    internal void IntegrarTitulo(Window janela)
    {
        var app = janela.AppWindow;
        var barra = app.TitleBar;
        integrado = true;
        janela.ExtendsContentIntoTitleBar = true;
        janela.SetTitleBar(Cabecalho);
        if (AppWindowTitleBar.IsCustomizationSupported())
            barra.PreferredHeightOption = TitleBarHeightOption.Tall;
        var entrada = InputNonClientPointerSource.GetForWindowId(app.Id);
        RectInt32[] anteriores = [];
        bool fechado = false, pendente = false;
        XamlRoot? raizObservada = null;
        double dpi = 0;
        void Agendar(object? sender, object e)
        {
            if (fechado || encerrado || pendente) return;
            pendente = true;
            if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                pendente = false;
                Regioes();
            })) pendente = false;
        }

        void MudarJanela(AppWindow origem, AppWindowChangedEventArgs args)
        {
            if (args.DidSizeChange || args.DidPresenterChange) Agendar(origem, args);
        }

        void MudarEscala(XamlRoot raiz, XamlRootChangedEventArgs args)
        {
            if (dpi != raiz.RasterizationScale) Agendar(raiz, args);
        }

        void TemaTitulo(FrameworkElement origem, object? args)
        {
            if (fechado || !AppWindowTitleBar.IsCustomizationSupported()) return;
            bool contraste = new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
            barra.PreferredTheme = contraste ? TitleBarTheme.Legacy :
                ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
            barra.ButtonBackgroundColor = barra.ButtonInactiveBackgroundColor =
                contraste ? null : Microsoft.UI.Colors.Transparent;
        }

        void Regioes()
        {
            if (fechado || encerrado || !Cabecalho.IsLoaded || XamlRoot is not { } raiz) return;
            if (raizObservada == null)
            {
                raizObservada = raiz;
                raiz.Changed += MudarEscala;
            }
            var escala = dpi = raiz.RasterizationScale;
            if (LayoutDaJanela.MargensDoTitulo(barra.LeftInset, barra.RightInset, escala) is not { } margens) return;
            double altura = barra.Height / escala;
            if (altura > 0 && Math.Abs(Cabecalho.MinHeight - altura) > .1)
                Cabecalho.MinHeight = altura;
            if (reservaTitulo != margens)
            {
                reservaTitulo = margens;
                Dimensionar();
                Agendar(this, EventArgs.Empty);
                return;
            }
            // Só os comandos do rascunho atravessam a área de arraste do título.
            RectInt32 Area(FrameworkElement alvo)
            {
                if (alvo.ActualWidth <= 0 || alvo.ActualHeight <= 0) return default;
                var ponto = alvo.TransformToVisual(Raiz).TransformPoint(default);
                int x = Math.Max(barra.LeftInset, (int)Math.Floor(ponto.X * escala));
                int y = Math.Max(0, (int)Math.Floor(ponto.Y * escala));
                int fim = Math.Min((int)Math.Floor(Raiz.ActualWidth * escala) - barra.RightInset,
                    (int)Math.Ceiling((ponto.X + alvo.ActualWidth) * escala));
                int baseY = (int)Math.Ceiling((ponto.Y + alvo.ActualHeight) * escala);
                return fim > x && baseY > y ? new(x, y, fim - x, baseY - y) : default;
            }
            var acoes = Area(AcoesRascunho);
            if (acoes.Width == 0)
            {
                if (anteriores.Length == 0) return;
                anteriores = [];
                entrada.ClearRegionRects(NonClientRegionKind.Passthrough);
                return;
            }
            if (anteriores.Length == 1 && anteriores[0].Equals(acoes)) return;
            anteriores = [acoes];
            entrada.SetRegionRects(NonClientRegionKind.Passthrough, anteriores);
        }

        Dimensionar();
        TemaTitulo(this, null);
        ActualThemeChanged += TemaTitulo;
        Cabecalho.Loaded += Agendar;
        Cabecalho.SizeChanged += Agendar;
        AcoesRascunho.SizeChanged += Agendar;
        app.Changed += MudarJanela;
        Agendar(this, EventArgs.Empty);
        janela.Closed += (_, _) =>
        {
            fechado = true;
            ActualThemeChanged -= TemaTitulo;
            Cabecalho.Loaded -= Agendar;
            Cabecalho.SizeChanged -= Agendar;
            AcoesRascunho.SizeChanged -= Agendar;
            app.Changed -= MudarJanela;
            if (raizObservada != null) raizObservada.Changed -= MudarEscala;
        };
    }
}
