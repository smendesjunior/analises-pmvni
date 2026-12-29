using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

/// <summary>Medidas das barras no mesmo sistema de coordenadas dos comandos, em DIP.</summary>
internal static partial class GeometriaDoMotor
{
    // A folga vertical define também as laterais. A altura da linha permanece a mesma.
    internal static CornerRadius RaioSite => new(RaioInterno(
        ((CornerRadius)Application.Current.Resources["PmvniRaioExternoJanela"]).TopLeft, 0, MotorInterface.Borda.Left));
    internal static Thickness RecuoFaixa => new(MotorInterface.RecuoPainelComandos.Bottom);
    internal static double LarguraComando => (double)Application.Current.Resources["PmvniLarguraComandoFaixa"];
    internal static CornerRadius RaioBarra => new(RaioExterno(
        Math.Min(MotorInterface.Raio.TopLeft, MotorInterface.Altura / 2),
        RecuoFaixa.Bottom, MotorInterface.Borda.Bottom));

    // O painel colorido encosta no lado interno da borda do cartão. Em cima há só a divisória.
    internal static CornerRadius RaioPainelComandos
    {
        get
        {
            var raio = RaioInterno(RaioBarra.BottomLeft, 0, MotorInterface.BordaSemTopo.Bottom);
            return new(0, 0, raio, raio);
        }
    }

    // O título livre e as abas ocupam os cantos de cima, inclusive se o cabeçalho
    // quebrar em duas linhas. Apenas a última linha de comandos toca os cantos de baixo.
    internal static CornerRadius RaioFaixa(bool comandosVisiveis)
    {
        var cartao = MotorInterface.RaioCartao;
        if (!comandosVisiveis) return cartao;
        var barra = RaioBarra;
        return new(cartao.TopLeft, cartao.TopRight, barra.BottomRight, barra.BottomLeft);
    }

    // O degradê acompanha o trecho reto superior sem ultrapassar as tangentes dos arcos.
    internal static Thickness MargemSombra(Border faixa, Border sombra)
    {
        var m = faixa.Margin;
        var raio = faixa.CornerRadius;
        return new(m.Left + raio.TopLeft, m.Top - sombra.Height, m.Right + raio.TopRight, 0);
    }

    // O WinUI fixa a margem do botão comum no estado LabelOnRight.
    // O alternador usa a mesma caixa, com a mesma compensação vertical.
    internal static Thickness MargemRotulo => new(8, 16, 12, 10);
    internal static Thickness MargemDoRealce => new(Ritmo.PicoBordas / 2, Math.Ceiling(MotorInterface.Altura * Ritmo.PicoMaximo / 2),
        Ritmo.PicoBordas / 2, Math.Ceiling(MotorInterface.Altura * Ritmo.PicoMaximo / 2));

    internal static Thickness MargemIcone(bool compacto)
    {
        var folga = Math.Max(0, (MotorInterface.Altura - Tipografia.Glifo16) / 2);
        return new Thickness(compacto ? 0 : 8, folga, 0, folga);
    }

    internal static void MedirComandos(CommandBar barra)
    {
        var altura = MotorInterface.Altura;
        var glifo = Tipografia.Glifo16;
        var recursos = barra.Resources;
        recursos["AppBarThemeCompactHeight"] = altura;
        // Só o fundo recua. O conteúdo, a área de clique e a capacidade da barra são os mesmos.
        recursos["AppBarButtonInnerBorderMargin"] = MargemDoRealce;
        recursos["AppBarButtonContentHeight"] = glifo;
        recursos["AppBarButtonContentViewboxCollapsedMargin"] = MargemIcone(true);
        recursos["AppBarButtonContentViewboxMargin"] = MargemIcone(false);
        recursos["AppBarToggleButtonTextLabelOnRightMargin"] = MargemRotulo;
    }
}
