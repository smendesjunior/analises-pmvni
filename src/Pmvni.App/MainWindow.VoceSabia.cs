using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace Pmvni.App;

/// <summary>Faixa "Você sabia?" do cabeçalho (2026-12-02): mostra uma das 50 curiosidades de <see cref="DicasDoEditor"/>, troca a cada 30 s com
/// fade (só o texto anima; nada se desloca), não repete a mesma em seguida (<see cref="SequenciaDeDicas"/>), para enquanto o cursor
/// está sobre a faixa e enquanto a janela está inativa. A largura acompanha a dos grupos Navegação, Pesquisa global e Edição.</summary>
public sealed partial class MainWindow
{
    static readonly TimeSpan IntervaloDasDicas = TimeSpan.FromSeconds(30);
    static readonly Duration DuracaoDoFade = new(TimeSpan.FromMilliseconds(220));

    SequenciaDeDicas? sequenciaDeDicas;
    DispatcherQueueTimer? relogioDasDicas;
    bool cursorSobreAsDicas;
    bool trocandoDica;

    /// <summary>O texto da dica à vista (para o roteiro).</summary>
    internal string TextoDaDicaAtual => TextoVoceSabia.Text;
    /// <summary>As bordas esquerda e direita da faixa e dos botões Anterior e Refazer, em DIPs da raiz (para o roteiro).</summary>
    internal (double Faixa0, double Faixa1, double Anterior0, double Refazer1) BordasDaFaixaVoceSabia
    {
        get
        {
            double X(FrameworkElement e, double dx) => e.TransformToVisual(Raiz).TransformPoint(new Windows.Foundation.Point(dx, 0)).X;
            return (X(FaixaVoceSabia, 0), X(FaixaVoceSabia, FaixaVoceSabia.ActualWidth), X(GrupoOcorrencias, 0), X(GrupoHistorico, GrupoHistorico.ActualWidth));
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
        FaixaVoceSabia.PointerEntered += (_, _) => cursorSobreAsDicas = true;
        FaixaVoceSabia.PointerExited += (_, _) => cursorSobreAsDicas = false;
        FaixaVoceSabia.PointerCanceled += (_, _) => cursorSobreAsDicas = false;
        FaixaVoceSabia.PointerCaptureLost += (_, _) => cursorSobreAsDicas = false;

        relogioDasDicas = DispatcherQueue.GetForCurrentThread().CreateTimer();
        relogioDasDicas.Interval = IntervaloDasDicas;
        relogioDasDicas.IsRepeating = true;
        relogioDasDicas.Tick += (_, _) =>
        {
            // Pausada: com o cursor em cima (para ler até o fim) e com a janela em segundo plano.
            if (fechada || cursorSobreAsDicas || !janelaAtiva || trocandoDica) return;
            TrocarDica();
        };
        relogioDasDicas.Start();
        Closed += (_, _) => relogioDasDicas?.Stop();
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
        trocandoDica = true;
        var sumir = Fade(1, 0);
        sumir.Completed += (_, _) =>
        {
            if (fechada) return;
            MostrarDica(proxima);
            var aparecer = Fade(0, 1);
            aparecer.Completed += (_, _) => trocandoDica = false;
            aparecer.Begin();
        };
        sumir.Begin();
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
}
