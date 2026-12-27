using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Pmvni.App;

/// <summary>O recorte e a sombra usam o mesmo arco em pixels físicos. O Windows
/// continua a fazer a medição da legenda, o encaixe e o redimensionamento.</summary>
internal static class MolduraFlutuante
{
    internal static Action Acompanhar(Window janela, FrameworkElement painel)
    {
        var app = janela.AppWindow;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(janela);
        var entrada = InputNonClientPointerSource.GetForWindowId(app.Id);
        var sombra = new SombraDeJanela(hwnd);
        var raio = ((CornerRadius)Application.Current.Resources["PmvniRaioExternoJanela"]).TopLeft;
        (int L, int A, int R, int X, int Y, int Ltotal, int Atotal)? anterior = null;
        bool encerrada = false, aplicando = false;

        void Original()
        {
            sombra.Ocultar();
            if (anterior == null || SetWindowRgn(hwnd, 0, true) == 0) return;
            anterior = null;
            entrada.ClearRegionRects(NonClientRegionKind.LeftBorder);
            entrada.ClearRegionRects(NonClientRegionKind.RightBorder);
            entrada.ClearRegionRects(NonClientRegionKind.BottomBorder);
            entrada.ClearRegionRects(NonClientRegionKind.TopBorder);
        }

        bool bordasPendentes = false;
        void AtualizarBordas()
        {
            bordasPendentes = false;
            if (encerrada || anterior is not { } forma) return;
            int w = forma.L, h = forma.A;
            double escala = painel.XamlRoot?.RasterizationScale ?? 1;
            // As faixas se cruzam nos cantos. Sem alargar a extremidade de cada uma,
            // o arco recortaria a interseção que o Windows usa para o arraste diagonal.
            int c = Math.Min(forma.R / 2, (int)Math.Ceiling(12 * escala));
            int b = Math.Min(c, (int)Math.Ceiling(5 * escala));
            entrada.SetRegionRects(NonClientRegionKind.LeftBorder,
                [new(0, 0, c, c), new(0, c, b, h - 2 * c), new(0, h - c, c, c)]);
            entrada.SetRegionRects(NonClientRegionKind.RightBorder,
                [new(w - c, 0, c, c), new(w - b, c, b, h - 2 * c), new(w - c, h - c, c, c)]);
            entrada.SetRegionRects(NonClientRegionKind.TopBorder,
                [new(0, 0, c, c), new(c, 0, w - 2 * c, b), new(w - c, 0, c, c)]);
            entrada.SetRegionRects(NonClientRegionKind.BottomBorder,
                [new(0, h - c, c, c), new(c, h - b, w - 2 * c, b), new(w - c, h - c, c, c)]);
        }

        void Atualizar()
        {
            if (encerrada || aplicando) return;
            aplicando = true;
            try
            {
                if (!app.IsVisible || !painel.IsLoaded || IsIconic(hwnd))
                {
                    sombra.Ocultar();
                    return;
                }
                Ponto origem = default;
                if (app.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Restored } ||
                    !Movimento.TransparenciaPermitida || !GetWindowRect(hwnd, out var total) ||
                    !GetClientRect(hwnd, out var quadro) || !ClientToScreen(hwnd, ref origem))
                {
                    Original();
                    return;
                }
                // O DWM muda os limites da moldura depois do recorte. A área cliente
                // é estável e não inclui a faixa cinza de redimensionamento do HWND.
                int w = quadro.D, h = quadro.B;
                int x = origem.X - total.E, y = origem.Y - total.T;
                int largura = total.D - total.E, altura = total.B - total.T;
                double escala = painel.XamlRoot?.RasterizationScale ?? 1;
                int r = Math.Min(Math.Min(w, h) / 2, (int)Math.Round(raio * escala));
                if (r < 2 || x < 0 || y < 0 || x + w > largura || y + h > altura ||
                    !sombra.Posicionar(origem.X, origem.Y, w, h, r, escala, painel.ActualTheme == ElementTheme.Dark))
                {
                    Original();
                    return;
                }
                var forma = (w, h, r, x, y, largura, altura);
                if (forma == anterior) return;
                var area = Recorte(w, h, r, x, y);
                if (area != 0 && SetWindowRgn(hwnd, area, true) != 0)
                {
                    anterior = forma; // Windows passa a ser dono do HRGN.
                    // O WinUI recria as bordas laterais durante o layout da legenda.
                    // Espere esse ajuste e aplique apenas a última geometria da fila.
                    if (!bordasPendentes)
                        bordasPendentes = painel.DispatcherQueue.TryEnqueue(
                            Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, AtualizarBordas);
                }
                else
                {
                    if (area != 0) DeleteObject(area);
                    Original();
                }
            }
            finally { aplicando = false; }
        }

        void Mover(AppWindow _, AppWindowChangedEventArgs e)
        {
            if (e.DidSizeChange || e.DidPositionChange || e.DidPresenterChange || e.DidVisibilityChange) Atualizar();
        }
        void AoCarregar(object _, RoutedEventArgs e) => Atualizar();
        void AoAtivar(object _, WindowActivatedEventArgs e) => Atualizar();
        painel.Loaded += AoCarregar;
        app.Changed += Mover;
        janela.Activated += AoAtivar;
        janela.Closed += (_, _) =>
        {
            encerrada = true;
            painel.Loaded -= AoCarregar;
            app.Changed -= Mover;
            janela.Activated -= AoAtivar;
            sombra.Dispose();
        };
        return Atualizar;
    }

    static nint Recorte(int w, int h, int raio, int x, int y)
    {
        // RGNDATA contém as extremidades do arco e uma faixa central.
        var dados = new int[8 + (2 * raio + 1) * 4];
        int i = 8;
        void Faixa(int esquerda, int a, int direita, int b)
        {
            if (b <= a || direita <= esquerda) return;
            dados[i++] = esquerda; dados[i++] = a;
            dados[i++] = direita; dados[i++] = b;
        }
        int Recuo(int linha) =>
            (int)Math.Ceiling(raio - .5 - Math.Sqrt(linha * (2d * raio - 1 - linha)));
        for (int k = 0; k < raio; k++)
        {
            int d = Recuo(k);
            Faixa(x + d, y + k, x + w - d, y + k + 1);
        }
        Faixa(x, y + raio, x + w, y + h - raio);
        for (int k = raio - 1; k >= 0; k--)
        {
            int d = Recuo(k);
            Faixa(x + d, y + h - k - 1, x + w - d, y + h - k);
        }
        dados[0] = 32; dados[1] = 1;
        dados[2] = (i - 8) / 4; dados[3] = (i - 8) * sizeof(int);
        dados[4] = x; dados[5] = y;
        dados[6] = x + w; dados[7] = y + h;
        return ExtCreateRegion(0, (uint)(i * sizeof(int)), dados);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Retangulo { public int E, T, D, B; }
    [StructLayout(LayoutKind.Sequential)]
    struct Ponto { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetClientRect(nint janela, out Retangulo area);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint janela, ref Ponto ponto);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint janela, out Retangulo area);
    [DllImport("user32.dll")] static extern bool IsIconic(nint janela);
    [DllImport("user32.dll")] static extern int SetWindowRgn(nint janela, nint regiao, bool redesenhar);
    [DllImport("gdi32.dll")] static extern nint ExtCreateRegion(nint matriz, uint tamanho, [In] int[] dados);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint objeto);
}
