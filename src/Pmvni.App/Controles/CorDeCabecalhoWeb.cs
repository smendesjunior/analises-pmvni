using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

/// <summary>Prolonga o fundo do site na área reservada aos comandos, sem alterar a página.</summary>
internal static class CorDeCabecalhoWeb
{
    // Só o RGB predominante chega ao Editor. A votação descarta ícones, botões e barras laterais.
    const string LerCor = """
        (() => {
            if (!document.body || !innerWidth || !innerHeight) return null;
            const votos = new Map();
            let pixel;
            function canais(cor) {
                if (cor.startsWith('rgb')) return cor.match(/[\d.]+/g).map(Number);
                // Cores CSS como oklch() e color(display-p3 ...) precisam de conversão para sRGB.
                // O único pixel é preenchido pela cor CSS e não contém nenhuma imagem do site.
                pixel ??= new OffscreenCanvas(1, 1).getContext('2d', {willReadFrequently:true});
                pixel.clearRect(0, 0, 1, 1);
                pixel.fillStyle = cor;
                pixel.fillRect(0, 0, 1, 1);
                const [r,g,b,a] = pixel.getImageData(0, 0, 1, 1).data;
                return [r,g,b,a / 255];
            }
            for (let i = 0; i < 9; ++i) {
                const x = innerWidth * (i + .5) / 9;
                let r = 0, g = 0, b = 0, livre = 1;
                const pilha = document.elementsFromPoint(x, Math.min(8, innerHeight / 2));
                // Se o topo é a margem do body, o navegador ainda pinta o fundo
                // do body no canvas quando o elemento html é transparente.
                if (!pilha.includes(document.body)) pilha.push(document.body);
                for (const elemento of pilha) {
                    const estilo = getComputedStyle(elemento);
                    const [vr, vg, vb, alfa = 1] = canais(estilo.backgroundColor);
                    const peso = livre * alfa * Number(estilo.opacity);
                    r += peso * vr; g += peso * vg; b += peso * vb;
                    livre -= peso;
                    if (livre < .001) break;
                }
                if (livre === 1) continue;
                const base = 255 * livre;
                const rgb = (Math.round(r + base) << 16) | (Math.round(g + base) << 8) | Math.round(b + base);
                votos.set(rgb, (votos.get(rgb) || 0) + 1);
            }
            return [...votos].sort((a, b) => b[1] - a[1])[0]?.[0] ?? null;
        })()
        """;

    internal static void Acompanhar(WebView2 site, Border fundo)
    {
        var acessibilidade = new AccessibilitySettings();
        var vigias = new List<(UIElement Elemento, long Token)>();
        SolidColorBrush? cor = null;
        int versao = 0;

        // A faixa é compartilhada. Uma página saindo não deve apagar a cor da que acabou de entrar.
        void Limpar()
        {
            if (cor != null && ReferenceEquals(fundo.Background, cor)) fundo.ClearValue(Border.BackgroundProperty);
        }

        bool Visivel() => vigias.Count > 0 && site.IsLoaded && !acessibilidade.HighContrast &&
            vigias.All(v => v.Elemento.Visibility == Visibility.Visible);

        async Task LerAsync(int pedido, int atraso)
        {
            try
            {
                await Task.Delay(atraso);
                if (pedido != versao || !Visivel() || site.CoreWebView2 is not { IsSuspended: false } core) return;
                var json = await core.ExecuteScriptAsync(LerCor);
                if (pedido != versao || !Visivel()) return;
                if (!int.TryParse(json, out int rgb) || rgb is < 0 or > 0xffffff)
                {
                    Limpar();
                    cor = null;
                    return;
                }
                var nova = Windows.UI.Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                if (cor == null || cor.Color != nova) fundo.Background = cor = new SolidColorBrush(nova);
            }
            catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException
                or NotImplementedException or OperationCanceledException)
            {
                // A navegação ou o fechamento do navegador pode interromper a leitura.
                System.Diagnostics.Debug.WriteLine("[cabeçalho web] " + e.Message);
            }
        }

        void Atualizar()
        {
            ++versao;
            if (!Visivel()) { Limpar(); return; }
            if (cor != null && !ReferenceEquals(fundo.Background, cor)) fundo.Background = cor;
            _ = LerAsync(versao, 45);
            // Aplicações de página única podem montar a barra depois de NavigationCompleted.
            _ = LerAsync(versao, 1400);
        }

        void Ligar()
        {
            if (vigias.Count > 0) return;
            // A troca de módulo pode recolher só um ancestral do WebView2.
            for (DependencyObject? p = site; p != null; p = VisualTreeHelper.GetParent(p))
                if (p is UIElement u)
                    vigias.Add((u, u.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Atualizar())));
            Atualizar();
        }

        site.Loaded += (_, _) => Ligar();
        site.Unloaded += (_, _) =>
        {
            ++versao;
            foreach (var (elemento, token) in vigias) elemento.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);
            vigias.Clear();
            Limpar();
        };
        site.NavigationStarting += (_, _) => ++versao;
        site.NavigationCompleted += (_, _) => Atualizar();
        site.RegisterPropertyChangedCallback(WebView2.SourceProperty, (_, _) => Atualizar());
        site.ActualThemeChanged += (_, _) => Atualizar();
        if (site.IsLoaded) Ligar();
    }
}
