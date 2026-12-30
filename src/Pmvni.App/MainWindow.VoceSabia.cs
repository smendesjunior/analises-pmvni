using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

/// <summary>Faixa "Você sabia?" do cabeçalho (2026-12-02): mostra uma das 50 curiosidades de <see cref="DicasDoEditor"/>, troca
/// a cada 30 s com fade (só o texto anima; nada se desloca), não repete a mesma em seguida (<see cref="SequenciaDeDicas"/>) e para
/// só enquanto o cursor está sobre a faixa. A largura acompanha a dos grupos Navegação, Pesquisa global e Edição.
/// <para>5.5.2: a troca é contínua, também com a janela em segundo plano ou minimizada (antes parava com a janela inativa, o
/// DispatcherQueueTimer não batia com a janela minimizada e a animação, que não roda minimizada, podia prender a troca). O cursor é conferido pela posição real a cada troca (a saída
/// da faixa para a área de arrastar a janela nem sempre gera PointerExited), e uma troca presa se solta sozinha.</para></summary>
public sealed partial class MainWindow
{
    static readonly TimeSpan IntervaloDasDicas = TimeSpan.FromSeconds(30);

    SequenciaDeDicas? sequenciaDeDicas;
    System.Threading.Timer? relogioDasDicas;
    DispatcherQueueTimer? rolagemAutomatica;
    long ultimoQuadro;
    double posicaoDica;
    DateTime inicioDaTroca;
    bool trocandoDica;

    /// <summary>O texto da dica à vista (para o roteiro).</summary>
    internal string TextoDaDicaAtual => TextoVoceSabia.Text;
    /// <summary>As bordas esquerda e direita da faixa e dos controles visíveis, em DIPs da raiz (para o roteiro).</summary>
    internal (double Faixa0, double Faixa1, double Anterior0, double Refazer1) BordasDaFaixaVoceSabia
    {
        get
        {
            double X(FrameworkElement e, double dx) => e.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point(dx, 0)).X;
            FrameworkElement ultimo = GrupoHistorico.Visibility == Visibility.Visible ? GrupoHistorico : MolduraPesquisa;
            return (X(FaixaVoceSabia, 0), X(FaixaVoceSabia, FaixaVoceSabia.ActualWidth), X(GrupoOcorrencias, 0), X(ultimo, ultimo.ActualWidth));
        }
    }

    void IniciarVoceSabia()
    {
        rolagemAutomatica = DispatcherQueue.CreateTimer();
        rolagemAutomatica.Interval = TimeSpan.FromMilliseconds(32);
        rolagemAutomatica.Tick += (_, _) => RolarDica();
        RolagemDaDica.SizeChanged += (_, _) => ReiniciarRolagem();
        TextoVoceSabia.SizeChanged += (_, _) => ReiniciarRolagem();
        RolagemDaDica.PointerWheelChanged += (_, e) =>
        {
            if (RolagemDaDica.ScrollableWidth <= 0) return;
            var ponto = e.GetCurrentPoint(RolagemDaDica).Properties;
            var sentido = ponto.IsHorizontalMouseWheel ? 1 : -1;
            MoverDica(sentido * ponto.MouseWheelDelta * 0.6);
            e.Handled = true;
        };
        RolagemDaDica.PreviewKeyDown += (_, e) =>
        {
            if (RolagemDaDica.ScrollableWidth <= 0 ||
                e.Key is not (Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right)) return;
            MoverDica(e.Key == Windows.System.VirtualKey.Left ? -56 : 56);
            e.Handled = true;
        };
        RolagemDaDica.DirectManipulationStarted += (_, _) => rolagemAutomatica.Stop();
        sequenciaDeDicas = new SequenciaDeDicas(DicasDoEditor.Todas);
        MostrarDica(sequenciaDeDicas.Proxima());   // cada abertura começa por uma curiosidade sorteada

        GruposDoCabecalho.SizeChanged += (_, _) => filaDeLayout.Solicitar(AjusteDeLayout.Dica | AjusteDeLayout.Regioes);

        // 5.5.2: System.Threading.Timer (o DispatcherQueueTimer do WinUI não bate com a janela minimizada); cada batida vai para a
        // thread da interface pela fila do despachante, que continua atendendo com a janela minimizada.
        var fila = DispatcherQueue;
        relogioDasDicas = new System.Threading.Timer(_ => fila.TryEnqueue(AoBaterRelogioDasDicas), null, IntervaloDasDicas, IntervaloDasDicas);
        Closed += (_, _) => { relogioDasDicas?.Dispose(); rolagemAutomatica.Stop(); };
    }

    void AjustarLarguraDaDica()
    {
        var largura = GruposDoCabecalho.ActualWidth;
        if (largura <= 0) return;
        RotuloVoceSabia.Visibility = largura < 420 ? Visibility.Collapsed : Visibility.Visible;
        SeloVoceSabia.Padding = largura < 420 ? new Thickness(6, 0, 6, 0) : new Thickness(11, 0, 13, 0);
    }

    void AoAvancarDica(object sender, RoutedEventArgs e)
    {
        if (fechada || sequenciaDeDicas is null) return;
        EncerrarFade();
        MostrarDica(sequenciaDeDicas.Proxima());
        AnimarDica();
        relogioDasDicas?.Change(IntervaloDasDicas, IntervaloDasDicas);
    }

    // Roteiro de captura para conferir a largura real, inclusive a área reservada pelo Windows.
    async Task ConferirCabecalhoAsync(string pasta)
    {
        if (AppWindow.Presenter is OverlappedPresenter janela) janela.Restore();
        var telas = DisplayArea.FindAll();
        var monitores = Enumerable.Range(0, telas.Count).Select(i => telas[i]).ToArray();
        AppWindow.MoveInZOrderAtBottom();
        var medidas = new List<string>();
        var falhas = new List<string>();
        var roteiro = monitores.Concat(monitores.Take(1)).ToArray();
        for (var n = 0; n < roteiro.Length; n++)
        {
            var limites = roteiro[n].OuterBounds;
            // O gerenciador de janelas só troca o DPI quando a janela toca o monitor.
            // Use dois pixels no extremo inferior, atrás das outras janelas, sem ativá-la.
            var x = limites.X + 20;
            AppWindow.MoveAndResize(new(x, limites.Y + limites.Height - 2, 900, 600));
            await Task.Delay(400);
            var escala = Raiz.XamlRoot.RasterizationScale;
            if (n == 1) await MudarModuloAsync(Modulo.Correio);
            if (n == 2) await MudarModuloAsync(Modulo.Relatorios);
            foreach (var largura in new[] { 1600, 1048, 850, 760, 600, 562, 850, 1111, 1301, 1280, 1452 })
            {
                Raiz.RequestedTheme = largura is 600 or 1280 ? ElementTheme.Dark : ElementTheme.Light;
                AppWindow.Resize(new((int)(largura * escala), (int)(662 * escala)));
                await Task.Delay(270);
                var dpi = Raiz.XamlRoot.RasterizationScale;
                double X(FrameworkElement c) => c.TransformToVisual(Raiz).TransformPoint(new(0,0)).X;
                double Y(FrameworkElement c) => c.TransformToVisual(Raiz).TransformPoint(new(0,0)).Y;
                var erroW = Math.Abs(Raiz.ActualWidth * dpi - AppWindow.ClientSize.Width);
                var erroH = Math.Abs(Raiz.ActualHeight * dpi - AppWindow.ClientSize.Height);
                var folga = X(GrupoAparencia) - X(GruposDoCabecalho) - GruposDoCabecalho.ActualWidth;
                string medida = $"{n} · escala {dpi:F2} · largura {Raiz.ActualWidth:F1} · diferença física {erroW:F1} × {erroH:F1} · topo {Y(BarraTitulo):F1} · folga {folga:F1} · pesquisa {MolduraPesquisa.ActualWidth:F1} · botão {Y(GrupoAparencia):F1}";
                medidas.Add(medida);
                File.WriteAllLines(Path.Combine(pasta, "medidas.txt"), medidas);
                var bordas = BordasDaFaixaVoceSabia;
                if (erroW > 1.5 || erroH > 1.5 || folga < 3 || Y(BarraTitulo) > 1 || MolduraPesquisa.ActualWidth < 95 ||
                    (FaixaVoceSabia.Visibility == Visibility.Visible &&
                        (Math.Abs(bordas.Faixa0 - bordas.Anterior0) > 1 || Math.Abs(bordas.Faixa1 - bordas.Refazer1) > 1)))
                    falhas.Add(medida);
                if (largura is 562 or 1048 or 1452 or 1280)
                    await CapturaXaml.CapturarXamlAsync(BarraTitulo, Path.Combine(pasta, $"cabecalho-{n}-{largura}.png"));
            }
        }
        if (falhas.Count != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, falhas));
        {
            MostrarDica(DicasDoEditor.Todas.MaxBy(d => d.Texto.Length)!);
            await Task.Delay(250);
            if (RolagemDaDica.ScrollableWidth <= 0) throw new InvalidOperationException("A dica extensa ficou sem rolagem.");
            await Task.Delay(3300);
            await CapturaXaml.CapturarXamlAsync(BarraTitulo, Path.Combine(pasta, "cabecalho-rolagem.png"));
            MoverDica(RolagemDaDica.ScrollableWidth);
            await Task.Delay(200);
            if (RolagemDaDica.HorizontalOffset < RolagemDaDica.ScrollableWidth - 1)
                throw new InvalidOperationException("Fim da dica inacessível.");
            await CapturaXaml.CapturarXamlAsync(BarraTitulo, Path.Combine(pasta, "cabecalho-fim.png"));
            var anterior = sequenciaDeDicas!.Atual;
            AoAvancarDica(ProximaDica, new RoutedEventArgs());
            await Task.Delay(200);
            if (sequenciaDeDicas.Atual == anterior || RolagemDaDica.HorizontalOffset > 1)
                throw new InvalidOperationException("A próxima dica não começou na posição inicial.");
        }
    }

    void ReiniciarRolagem()
    {
        rolagemAutomatica?.Stop();
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (fechada) return;
            posicaoDica = 0;
            RolagemDaDica.ChangeView(0, null, null, true);
            if (RolagemDaDica.ScrollableWidth <= 0 || !Movimento.Permitido) return;
            ultimoQuadro = Environment.TickCount64 + 1800;
            rolagemAutomatica?.Start();
        });
    }

    void MoverDica(double delta)
    {
        rolagemAutomatica?.Stop();
        RolagemDaDica.ChangeView(Math.Clamp(RolagemDaDica.HorizontalOffset + delta, 0, RolagemDaDica.ScrollableWidth), null, null, true);
    }

    void RolarDica()
    {
        var agora = Environment.TickCount64;
        if (agora <= ultimoQuadro || fechada) return;
        var segundos = Math.Min(agora - ultimoQuadro, 100) / 1000d;
        ultimoQuadro = agora;
        if (!JanelaDesenhada() || trocandoDica || CursorSobreAFaixa()) return;
        var fim = RolagemDaDica.ScrollableWidth;
        // Reservar tempo para ler o começo e o fim, mesmo na largura mínima.
        posicaoDica = Math.Min(fim, posicaoDica + segundos * Math.Max(32, fim / 24));
        RolagemDaDica.ChangeView(posicaoDica, null, null, true);
        if (posicaoDica >= fim) rolagemAutomatica?.Stop();
    }

    /// <summary>Desenvolvimento (modo --captura): encurta o intervalo para conferir a troca em segundo plano e minimizada.</summary>
    internal void MudarIntervaloDasDicas(TimeSpan intervalo) => relogioDasDicas?.Change(intervalo, intervalo);

    /// <summary>Contadores do relógio (para o modo --captura): batidas, puladas por troca em curso e pelo cursor, trocas diretas.</summary>
    internal (int Batidas, int PuladasTroca, int PuladasCursor, int Diretas) ContadoresDasDicas => (batidas, puladasTroca, puladasCursor, diretas);
    int batidas, puladasTroca, puladasCursor, diretas;

    void AoBaterRelogioDasDicas()
    {
        if (fechada) return;
        batidas++;
        try
        {
            // Uma troca que não terminou (fade parado) em 3 s é solta aqui: a faixa nunca fica presa numa dica.
            if (trocandoDica && DateTime.UtcNow - inicioDaTroca > TimeSpan.FromSeconds(3)) EncerrarFade();
            if (trocandoDica) { puladasTroca++; return; }
            if (CursorSobreAFaixa()) { puladasCursor++; return; }   // com o cursor em cima, espera a próxima batida
            TrocarDica();
        }
        catch (Exception e) { RegistroErros.Gravar("voce-sabia", e); EncerrarFade(); }
    }

    void MostrarDica(DicaDoEditor dica)
    {
        TextoVoceSabia.Text = dica.Texto;
        ToolTipService.SetToolTip(RolagemDaDica, dica.Texto);
        ReiniciarRolagem();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(TextoVoceSabia, dica.Texto);
    }

    void TrocarDica()
    {
        if (sequenciaDeDicas is null) return;
        var proxima = sequenciaDeDicas.Proxima();
        // Janela minimizada ou oculta: a animação não roda (nada é desenhado), então a troca é direta.
        if (!JanelaDesenhada() || !Movimento.Permitido)
        {
            MostrarDica(proxima);
            TextoVoceSabia.Opacity = 1;
            diretas++;
            return;
        }
        trocandoDica = true;
        inicioDaTroca = DateTime.UtcNow;
        Movimento.TrocarConteudo(TextoVoceSabia,
            () => { if (!fechada) MostrarDica(proxima); },
            () => trocandoDica = false);
    }

    void EncerrarFade()
    {
        TextoVoceSabia.Opacity = 1;
        trocandoDica = false;
    }

    bool JanelaDesenhada() =>
        AppWindow.IsVisible && AppWindow.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };

    /// <summary>O cursor está agora sobre a faixa? Pela posição real do cursor (não por PointerEntered/Exited).</summary>
    bool CursorSobreAFaixa()
    {
        if (!JanelaDesenhada() || FaixaVoceSabia.XamlRoot is not { } raiz || FaixaVoceSabia.ActualWidth <= 0) return false;
        if (!GetCursorPos(out var p)) return false;
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (WindowFromPoint(p) is var sob && sob != hwnd && GetAncestor(sob, 2 /* GA_ROOT */) != hwnd) return false;   // outra janela por cima
        if (!ScreenToClient(hwnd, ref p)) return false;
        var escala = raiz.RasterizationScale;
        var origem = FaixaVoceSabia.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point());
        double x = p.X / escala, y = p.Y / escala;
        return x >= origem.X && x <= origem.X + FaixaVoceSabia.ActualWidth && y >= origem.Y && y <= origem.Y + FaixaVoceSabia.ActualHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PontoTela { public int X; public int Y; }

    [DllImport("user32.dll")] static extern bool GetCursorPos(out PontoTela p);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr hwnd, ref PontoTela p);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PontoTela p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
}
