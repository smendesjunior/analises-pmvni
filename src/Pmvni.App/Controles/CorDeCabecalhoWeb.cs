using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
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

    // Consultar a pilha de fundos não muda o viewport nem solicita uma nova
    // composição da página. Leia dentro do cabeçalho (depois de fios/bordas)
    // e prolongue a última cor útil também por cima da barra de rolagem.
    const string LerFundos = """
        (() => {
            if (!document.body || !innerWidth || !innerHeight) return null;
            const largura = Math.min(innerWidth, document.documentElement.clientWidth || innerWidth);
            const n = Math.min(4096, innerWidth), y = Math.min(12, innerHeight - 1);
            const ctx = new OffscreenCanvas(n, 1).getContext('2d', {willReadFrequently:true});
            ctx.fillStyle = 'white';
            ctx.fillRect(0, 0, n, 1);
            const estilos = new Map(), fundos = new Map();
            function fundoDoPainel(e) {
                if (fundos.has(e)) return fundos.get(e);
                // Botões, avatares e selos também ocupam a linha de amostragem.
                // Remova só o primeiro plano e mantenha o painel logo atrás dele.
                let usar = !e.closest('button, a[href], input, textarea, select, img, svg, [role="button"], [role="img"], [role="tab"], [role="textbox"], [role="searchbox"], [contenteditable="true"]');
                if (usar && !e.matches('html, body, header, nav, aside, main, [role="banner"], [role="navigation"]')) {
                    // Alguns sites desenham os controles em divs sem papel acessível.
                    const caixa = e.getBoundingClientRect();
                    usar = caixa.width > 88 || caixa.height > 72 || caixa.height >= innerHeight - 1;
                }
                fundos.set(e, usar);
                return usar;
            }
            function pilha(i) {
                const x = Math.max(0, Math.min(largura - 3, Math.floor((i + .5) * innerWidth / n)));
                const elementos = document.elementsFromPoint(x, y).filter(fundoDoPainel);
                if (!elementos.includes(document.body)) elementos.push(document.body);
                return elementos;
            }
            function pintar(inicio, fim, elementos) {
                for (let j = elementos.length - 1; j >= 0; --j) {
                    const e = elementos[j];
                    if (!estilos.has(e)) {
                        const s = getComputedStyle(e);
                        estilos.set(e, [s.backgroundColor, Number(s.opacity)]);
                    }
                    const [cor, opacidade] = estilos.get(e);
                    if (!opacidade || cor === 'rgba(0, 0, 0, 0)') continue;
                    ctx.globalAlpha = opacidade;
                    ctx.fillStyle = cor;
                    ctx.fillRect(inicio, 0, fim - inicio, 1);
                }
            }
            // Refine até o pixel só nas transições entre painéis.
            function trecho(a, b, esquerda, direita) {
                if (b - a <= 1 || (esquerda.length === direita.length &&
                        esquerda.every((e, j) => direita[j] === e))) {
                    pintar(a, b, esquerda);
                    return;
                }
                const m = (a + b) >> 1, meio = pilha(m);
                trecho(a, m, esquerda, meio);
                trecho(m, b, meio, direita);
            }
            const passo = Math.max(1, Math.ceil(n / 128));
            let esquerda = pilha(0);
            for (let a = 0; a < n; a += passo) {
                const b = Math.min(n, a + passo), direita = pilha(Math.min(n - 1, b));
                trecho(a, b, esquerda, direita);
                esquerda = direita;
            }
            const p = ctx.getImageData(0, 0, n, 1).data;
            let uniforme = true;
            for (let i = 0; i < p.length; i += 4) {
                [p[i], p[i+2]] = [p[i+2], p[i]];
                if (p[i] !== p[0] || p[i+1] !== p[1] || p[i+2] !== p[2]) uniforme = false;
            }
            return btoa(String.fromCharCode(...(uniforme ? p.subarray(0, 4) : p)));
        })()
        """;

    static Brush Fundo(byte[] pixels)
    {
        int largura = pixels.Length / 4;
        if (largura == 1)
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

        var timer = new DispatcherTimer();
        int pendentes = 0;
        void Programar(int atraso)
        {
            timer.Interval = TimeSpan.FromMilliseconds(atraso);
            timer.Start();
        }
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            int pedido = versao;
            try
            {
                if (!Visivel() || site.CoreWebView2 is not { IsSuspended: false } core) return;
                var json = await core.ExecuteScriptAsync(LerFundos);
                if (pedido != versao || !Visivel() || json.Length > 24000) return;
                var pixels = JsonSerializer.Deserialize<byte[]>(json) ?? [];
                if (pixels.Length is < 4 or > 16384 || pixels.Length % 4 != 0 ||
                    pixels.AsSpan().SequenceEqual(anterior)) return;
                fundo.Background = cor = Fundo(pixels);
                anterior = pixels;
            }
            catch (Exception e)
            {
                // A página pode estar trocando de documento ou ter sido fechada.
                System.Diagnostics.Debug.WriteLine("[cabeçalho web] " + e.Message);
            }
            finally
            {
                // Alguns portais exibem uma tela provisória antes de montar o cabeçalho.
                if (pedido == versao && pendentes > 0)
                    Programar(--pendentes == 0 ? 2700 : 1200);
            }
        };

        void Atualizar(bool conferirCarga = false)
        {
            ++versao;
            timer.Stop();
            if (!Visivel()) { pendentes = 0; Limpar(); return; }
            if (cor != null && !ReferenceEquals(fundo.Background, cor)) fundo.Background = cor;
            if (conferirCarga) pendentes = 2;
            Programar(120);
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
            timer.Stop();
            foreach (var (elemento, token) in vigias) elemento.UnregisterPropertyChangedCallback(UIElement.VisibilityProperty, token);
            vigias.Clear();
            Limpar();
        };
        site.NavigationStarting += (_, _) => { ++versao; timer.Stop(); };
        site.NavigationCompleted += (_, _) => Atualizar(true);
        site.RegisterPropertyChangedCallback(WebView2.SourceProperty, (_, _) => Atualizar(true));
        site.ActualThemeChanged += (_, _) => Atualizar(true);
        site.SizeChanged += (_, _) => Atualizar();
        if (site.IsLoaded) Ligar();
    }
}
