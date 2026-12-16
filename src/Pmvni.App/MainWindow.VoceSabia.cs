using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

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
    static readonly Duration DuracaoDoFade = new(TimeSpan.FromMilliseconds(220));

    SequenciaDeDicas? sequenciaDeDicas;
    System.Threading.Timer? relogioDasDicas;
    Storyboard? fadeDaDica;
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
        sequenciaDeDicas = new SequenciaDeDicas(DicasDoEditor.Todas);
        MostrarDica(sequenciaDeDicas.Proxima());   // cada abertura começa por uma curiosidade sorteada

        // Fora da passada de layout, como as outras larguras do cabeçalho (ver Raiz.SizeChanged).
        GruposDoCabecalho.SizeChanged += (_, e) =>
        {
            var largura = e.NewSize.Width;
            DispatcherQueue.TryEnqueue(() => { if (!fechada && Math.Abs(FaixaVoceSabia.Width - largura) >= 0.5) FaixaVoceSabia.Width = largura; });
        };

        // 5.5.2: System.Threading.Timer (o DispatcherQueueTimer do WinUI não bate com a janela minimizada); cada batida vai para a
        // thread da interface pela fila do despachante, que continua atendendo com a janela minimizada.
        var fila = DispatcherQueue;
        relogioDasDicas = new System.Threading.Timer(_ => fila.TryEnqueue(AoBaterRelogioDasDicas), null, IntervaloDasDicas, IntervaloDasDicas);
        Closed += (_, _) => relogioDasDicas?.Dispose();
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
        ToolTipService.SetToolTip(FaixaVoceSabia, dica.Texto);   // o texto inteiro, quando a faixa estreita corta com reticências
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
        var sumir = Fade(1, 0);
        sumir.Completed += (_, _) =>
        {
            if (fechada) return;
            MostrarDica(proxima);
            var aparecer = Fade(0, 1);
            aparecer.Completed += (_, _) => trocandoDica = false;
            fadeDaDica = aparecer;
            aparecer.Begin();
        };
        fadeDaDica = sumir;
        sumir.Begin();
    }

    void EncerrarFade()
    {
        try { fadeDaDica?.Stop(); } catch (Exception) { }
        fadeDaDica = null;
        TextoVoceSabia.Opacity = 1;
        trocandoDica = false;
    }

    Storyboard Fade(double de, double para)
    {
        var animacao = new DoubleAnimation { From = de, To = para, Duration = DuracaoDoFade, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Storyboard.SetTarget(animacao, TextoVoceSabia);
        Storyboard.SetTargetProperty(animacao, "Opacity");
        var quadro = new Storyboard();
        quadro.Children.Add(animacao);
        return quadro;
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
