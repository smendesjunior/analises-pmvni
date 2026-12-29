using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Windows.Graphics.Imaging;
using Windows.UI.ViewManagement;

namespace Pmvni.App;

/// <summary>Prolonga o topo do navegador na área reservada aos comandos, sem alterar a página.</summary>
internal static class CorDeCabecalhoWeb
{
    static readonly ConditionalWeakTable<WebView2, Action> atualizar = new();

    // A lista do WhatsApp pode ficar pronta muito depois de NavigationCompleted.
    internal static void Reamostrar(WebView2? site)
    {
        if (site != null && atualizar.TryGetValue(site, out var solicitar)) solicitar();
    }

    // Recorte no próprio navegador. Só uma linha do topo visível chega ao Editor, mesmo
    // depois de rolar a página. Preserva divisórias, imagens, gradientes e cabeçalhos fixos.
    static async Task<byte[]> LerLinhaAsync(CoreWebView2 core)
    {
        using var medidas = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}"));
        var vista = medidas.RootElement.GetProperty("cssVisualViewport");
        double x = vista.GetProperty("pageX").GetDouble(), y = vista.GetProperty("pageY").GetDouble();
        double width = vista.GetProperty("clientWidth").GetDouble();
        if (width < 1 || vista.GetProperty("clientHeight").GetDouble() < 3) return [];
        // Evite a borda horizontal de um pixel, sem descer até os ícones do cabeçalho.
        var parametros = JsonSerializer.Serialize(new
        {
            format = "png", fromSurface = true, captureBeyondViewport = false,
            clip = new { x, y = y + 2, width, height = 1, scale = 1 }
        });
        using var recorte = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", parametros));
        using var memoria = new MemoryStream(recorte.RootElement.GetProperty("data").GetBytesFromBase64(), writable: false);
        using var fluxo = memoria.AsRandomAccessStream();
        var png = await BitmapDecoder.CreateAsync(fluxo);
        var linha = new BitmapTransform { Bounds = new BitmapBounds { Width = png.PixelWidth, Height = 1 } };
        return (await png.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, linha,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
    }

    // Se o ambiente bloquear o recorte, mantenha as seções pelas cores de fundo CSS.
    // O canvas auxiliar é local ao script e não recebe conteúdo do documento.
    const string LerFundos = """
        (() => {
            if (!document.body || !innerWidth || !innerHeight) return null;
            const n = Math.min(512, innerWidth);
            const ctx = new OffscreenCanvas(n, 1).getContext('2d');
            ctx.fillStyle = 'white';
            ctx.fillRect(0, 0, n, 1);
            for (let i = 0; i < n; i++) {
                const pilha = document.elementsFromPoint(innerWidth * (i + .5) / n, 2);
                if (!pilha.includes(document.body)) pilha.push(document.body);
                for (const elemento of pilha.reverse()) {
                    const estilo = getComputedStyle(elemento);
                    ctx.globalAlpha = Number(estilo.opacity);
                    ctx.fillStyle = estilo.backgroundColor;
                    ctx.fillRect(i, 0, 1, 1);
                }
            }
            const p = ctx.getImageData(0, 0, n, 1).data;
            for (let i = 0; i < p.length; i += 4) [p[i], p[i+2]] = [p[i+2], p[i]];
            return btoa(String.fromCharCode(...p));
        })()
        """;

    static Brush Fundo(byte[] pixels)
    {
        int largura = pixels.Length / 4;
        if (pixels.AsSpan(4).SequenceEqual(pixels.AsSpan(0, pixels.Length - 4)))
            return new SolidColorBrush(Windows.UI.Color.FromArgb(255, pixels[2], pixels[1], pixels[0]));
        var linha = new WriteableBitmap(largura, 1);
        using (var destino = linha.PixelBuffer.AsStream()) destino.Write(pixels);
        linha.Invalidate();
        return new ImageBrush { ImageSource = linha, Stretch = Stretch.Fill };
    }

    internal static ElementTheme Tema(Brush? fundo)
    {
        if (fundo is SolidColorBrush { Color: var c })
            return 299 * c.R + 587 * c.G + 114 * c.B < 145000 ? ElementTheme.Dark : ElementTheme.Light;
        if (fundo is not ImageBrush { ImageSource: WriteableBitmap { PixelHeight: 1 } linha }) return ElementTheme.Default;
        using var fluxo = linha.PixelBuffer.AsStream();
        var pixels = new byte[linha.PixelWidth * 4];
        fluxo.ReadExactly(pixels);
        int escuros = 0;
        for (int i = 0; i < pixels.Length; i += 4)
            if (299 * pixels[i+2] + 587 * pixels[i+1] + 114 * pixels[i] < 145000) ++escuros;
        return escuros * 2 > linha.PixelWidth ? ElementTheme.Dark : ElementTheme.Light;
    }

    internal static void Acompanhar(WebView2 site, Border fundo)
    {
        var acessibilidade = new AccessibilitySettings();
        var vigias = new List<(UIElement Elemento, long Token)>();
        Brush? cor = null;
        byte[] anterior = [];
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
                byte[] pixels;
                try { pixels = await LerLinhaAsync(core); }
                catch (Exception e) when (e is InvalidOperationException or System.Runtime.InteropServices.COMException
                    or NotSupportedException or ArgumentException or JsonException or KeyNotFoundException or IOException)
                {
                    if (pedido != versao || !Visivel()) return;
                    var json = await core.ExecuteScriptAsync(LerFundos);
                    pixels = JsonSerializer.Deserialize<byte[]>(json) ?? [];
                }
                if (pedido != versao || !Visivel() || pixels.Length is < 4 or > 131072 ||
                    pixels.Length % 4 != 0 || pixels.AsSpan().SequenceEqual(anterior)) return;
                fundo.Background = cor = Fundo(pixels);
                anterior = pixels;
            }
            catch (Exception e)
            {
                // Não interrompa a navegação se o navegador estiver fechando ou indisponível.
                System.Diagnostics.Debug.WriteLine("[cabeçalho web] " + e.Message);
            }
        }

        void Atualizar(bool conferirCarga = false)
        {
            ++versao;
            if (!Visivel()) { Limpar(); return; }
            if (cor != null && !ReferenceEquals(fundo.Background, cor)) fundo.Background = cor;
            _ = LerAsync(versao, 100);
            if (conferirCarga) _ = LerAsync(versao, 1400);
        }

        void Ligar()
        {
            if (vigias.Count > 0) return;
            // A troca de módulo pode recolher só um ancestral do WebView2.
            for (DependencyObject? p = site; p != null; p = VisualTreeHelper.GetParent(p))
                if (p is UIElement u)
                    vigias.Add((u, u.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => Atualizar(true))));
            Atualizar(true);
        }

        atualizar.Add(site, () => Atualizar(true));
        site.Loaded += (_, _) => Ligar();
        site.Unloaded += (_, _) =>
        {
            ++versao;
            foreach (var (elemento, token) in vigias) elemento.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);
            vigias.Clear();
            Limpar();
        };
        site.NavigationStarting += (_, _) => ++versao;
        site.NavigationCompleted += (_, _) => Atualizar(true);
        site.RegisterPropertyChangedCallback(WebView2.SourceProperty, (_, _) => Atualizar(true));
        site.ActualThemeChanged += (_, _) => Atualizar(true);
        site.SizeChanged += (_, _) => Atualizar();
        if (site.IsLoaded) Ligar();
    }
}
