using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

/// <summary>Realce dos objetos que podem ser abertos ou editados. A geometria da
/// lista, o alvo de foco e a âncora de menus não mudam com a aproximação do mouse.</summary>
internal static class EstiloEmailMovimento
{
    // Um único efeito também nas ações criadas fora do XAML.
    internal static void Realcar(Button botao) => Movimento.SetPressao(botao, true);
}

public sealed partial class CartaoEmail
{
    long reposicionarAte;

    void PrepararRodape() => reposicionarAte = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 3;

    void AjustarCartao(object sender, SizeChangedEventArgs args)
    {
        RotuloResponder.Visibility = args.NewSize.Width < 420 ? Visibility.Collapsed : Visibility.Visible;
        if (Stopwatch.GetTimestamp() >= reposicionarAte) return;
        reposicionarAte = 0;
        float y = (float)Math.Clamp(args.PreviousSize.Height - args.NewSize.Height, -18, 18);
        if (Math.Abs(y) > 1) Movimento.Revelar(RodapeCartao, 0, y, Ritmo.Expandir, .44f);
    }
}
