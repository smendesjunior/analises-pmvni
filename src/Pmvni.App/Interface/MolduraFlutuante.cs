using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Pmvni.App;

/// <summary>O recorte e a sombra usam o mesmo arco em pixels físicos. O Windows
/// continua a fazer a medição da legenda, o encaixe e o redimensionamento.</summary>
internal static class MolduraFlutuante
{
    internal static Action Acompanhar(Window janela, FrameworkElement painel, Func<double> raioDaBase)
    {
        var app = janela.AppWindow;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(janela);
        var entrada = InputNonClientPointerSource.GetForWindowId(app.Id);
        var sombra = new SombraDeJanela(hwnd);
        var raio = ((CornerRadius)Application.Current.Resources["PmvniRaioExternoJanela"]).TopLeft;
        (int L, int A, int R, int Base, int X, int Y, int Ltotal, int Atotal, double Escala)? anterior = null;
        bool encerrada = false, aplicando = false, medidaPendente = false, arrastando = false;
        XamlRoot? raizObservada = null;
        double escalaObservada = 1;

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
            double escala = forma.Escala;
            // As faixas se cruzam nos cantos. Sem alargar a extremidade de cada uma,
            // o arco recortaria a interseção que o Windows usa para o arraste diagonal.
            int c = Math.Min(forma.R / 2, (int)Math.Ceiling(12 * escala));
            // O arco inferior acompanha a folha e é maior que o do título.
            // Prolongue a faixa diagonal até a metade de cada raio.
            int inferior = Math.Min(forma.Base / 2, (int)Math.Ceiling(20 * escala));
            int b = Math.Min(c, (int)Math.Ceiling(5 * escala));
            entrada.SetRegionRects(NonClientRegionKind.LeftBorder,
                [new(0, 0, c, c), new(0, c, b, h - c - inferior), new(0, h - inferior, inferior, inferior)]);
            entrada.SetRegionRects(NonClientRegionKind.RightBorder,
                [new(w - c, 0, c, c), new(w - b, c, b, h - c - inferior), new(w - inferior, h - inferior, inferior, inferior)]);
            entrada.SetRegionRects(NonClientRegionKind.TopBorder,
                [new(0, 0, c, c), new(c, 0, w - 2 * c, b), new(w - c, 0, c, c)]);
            entrada.SetRegionRects(NonClientRegionKind.BottomBorder,
                [new(0, h - inferior, inferior, inferior), new(inferior, h - b, w - 2 * inferior, b),
                 new(w - inferior, h - inferior, inferior, inferior)]);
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
                // A legenda estendida deixa um pixel físico nativo antes do XAML.
                // Recorte e sombra começam na primeira linha do acrílico. As áreas
                // de entrada permanecem no referencial original da área cliente.
                int topo = janela.ExtendsContentIntoTitleBar && y == 0 ? 1 : 0;
                int limite = Math.Min(w, h - topo) / 2;
                int r = Math.Min(limite, (int)Math.Round(raio * escala));
                int inferior = Math.Min(limite, (int)Math.Round(raioDaBase() * escala));
                if (r < 2 || inferior < 2 || x < 0 || y < 0 || x + w > largura || y + h > altura ||
                    (!arrastando && !sombra.Posicionar(origem.X, origem.Y + topo, w, h - topo, r, inferior, escala, painel.ActualTheme == ElementTheme.Dark)))
                {
                    Original();
                    return;
                }
                var forma = (w, h, r, inferior, x, y, largura, altura, escala);
                if (forma == anterior) return;
                var area = Recorte(w, h - topo, r, inferior, x, y + topo);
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

        // O HWND e o XAML avisam da mesma mudança de tamanho, às vezes ainda com a escala
        // do monitor anterior. Leia as medidas juntas e desenhe uma única DIB ao sair do layout.
        void AgendarMedida()
        {
            if (encerrada || medidaPendente) return;
            medidaPendente = painel.DispatcherQueue.TryEnqueue(() =>
            {
                medidaPendente = false;
                Atualizar();
            });
        }

        // O acrílico acompanha o HWND principal pelo DWM. Durante o arraste nativo,
        // poupe o segundo HWND e sua DIB. O recorte continua seguindo tamanho e DPI.
        void AoIniciarArraste(InputNonClientPointerSource _, EnteredMoveSizeEventArgs e)
        {
            if (encerrada || e.MoveSizeOperation != MoveSizeOperation.Move) return;
            arrastando = true;
            sombra.Ocultar();
        }
        void AoTerminarArraste(InputNonClientPointerSource _, ExitedMoveSizeEventArgs e)
        {
            if (!arrastando) return;
            arrastando = false;
            AgendarMedida();
        }
        void Mover(AppWindow _, AppWindowChangedEventArgs e)
        {
            if (encerrada || aplicando) return;
            if (arrastando && !e.DidSizeChange && !e.DidVisibilityChange && !e.DidPresenterChange) return;
            if (e.DidVisibilityChange || e.DidPresenterChange || ((e.DidSizeChange || e.DidPositionChange) && IsIconic(hwnd)))
            {
                Atualizar();
                return;
            }
            if (e.DidSizeChange) AgendarMedida();
            else if (e.DidPositionChange)
            {
                // Fora do arraste (encaixe, atalho, reposicionamento), reuse a sombra já desenhada.
                Ponto origem = default;
                if (anterior is not { } forma || !ClientToScreen(hwnd, ref origem) ||
                    !sombra.Mover(origem.X, origem.Y + (janela.ExtendsContentIntoTitleBar && forma.Y == 0 ? 1 : 0)))
                    AgendarMedida();
            }
        }
        void AoMudarRaiz(XamlRoot raiz, XamlRootChangedEventArgs args)
        {
            double escala = raiz.RasterizationScale;
            if (escalaObservada.Equals(escala)) return;
            escalaObservada = escala;
            AgendarMedida();
        }
        void Observar(XamlRoot? raiz)
        {
            if (raizObservada == raiz) return;
            if (raizObservada is not null) raizObservada.Changed -= AoMudarRaiz;
            raizObservada = raiz;
            escalaObservada = raiz?.RasterizationScale ?? 1;
            if (raizObservada is not null) raizObservada.Changed += AoMudarRaiz;
        }
        void AoCarregar(object _, RoutedEventArgs e)
        {
            Observar(painel.XamlRoot);
            AgendarMedida();
        }
        void AoDescarregar(object _, RoutedEventArgs e)
        {
            arrastando = false;
            Observar(null);
            sombra.Ocultar();
        }
        void AoAtivar(object _, WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) arrastando = false;
            Atualizar();
        }
        void AoMedir(object _, SizeChangedEventArgs e) => AgendarMedida();
        painel.SizeChanged += AoMedir;
        painel.Loaded += AoCarregar;
        painel.Unloaded += AoDescarregar;
        Observar(painel.XamlRoot);
        entrada.EnteredMoveSize += AoIniciarArraste;
        entrada.ExitedMoveSize += AoTerminarArraste;
        app.Changed += Mover;
        janela.Activated += AoAtivar;
        janela.Closed += (_, _) =>
        {
            encerrada = true;
            Observar(null);
            painel.SizeChanged -= AoMedir;
            painel.Loaded -= AoCarregar;
            painel.Unloaded -= AoDescarregar;
            entrada.EnteredMoveSize -= AoIniciarArraste;
            entrada.ExitedMoveSize -= AoTerminarArraste;
            app.Changed -= Mover;
            janela.Activated -= AoAtivar;
            sombra.Dispose();
        };
        return Atualizar;
    }

    static nint Recorte(int w, int h, int raio, int inferior, int x, int y)
    {
        // RGNDATA contém as extremidades do arco e uma faixa central.
        var dados = new int[8 + (raio + inferior + 1) * 4];
        int i = 8;
        void Faixa(int esquerda, int a, int direita, int b)
        {
            if (b <= a || direita <= esquerda) return;
            dados[i++] = esquerda; dados[i++] = a;
            dados[i++] = direita; dados[i++] = b;
        }
        for (int k = 0; k < raio; k++)
        {
            int d = ContornoDaJanela.RecuoDaLinha(k, raio);
            Faixa(x + d, y + k, x + w - d, y + k + 1);
        }
        Faixa(x, y + raio, x + w, y + h - inferior);
        for (int k = inferior - 1; k >= 0; k--)
        {
            int d = ContornoDaJanela.RecuoDaLinha(k, inferior);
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
