using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>As etiquetas ocupam o intervalo livre entre autor e hora no cartão recolhido.
/// A faixa inteira passa para baixo se faltar espaço, sem mover controles na árvore nem perder o foco.</summary>
public sealed class EstiloEmailCabecalho : Panel
{
    bool recolhido;
    bool naLinha;
    bool dataAbaixo;
    const double Intervalo = 12;
    // Um pixel em cada extremo absorve o arredondamento de Measure/Arrange em escalas fracionárias.
    double larguraDaFaixa;

    internal bool Recolhido
    {
        get => recolhido;
        set
        {
            if (recolhido == value) return;
            recolhido = value;
            InvalidateMeasure();
        }
    }

    protected override Size MeasureOverride(Size disponivel)
    {
        if (Children.Count != 3) return default;
        var remetente = Children[0];
        var hora = Children[1];
        var selos = Children[2];
        double largura = disponivel.Width;
        hora.Measure(new Size(largura, double.PositiveInfinity));
        double livre = Math.Max(0, largura - hora.DesiredSize.Width - Intervalo);
        // Em painéis estreitos ou com texto ampliado, preserve a identidade do
        // remetente e mantenha a data e o menu juntos na linha seguinte.
        dataAbaixo = livre < 128;
        naLinha = false;
        if (dataAbaixo) livre = largura;
        else if (recolhido && double.IsFinite(largura) && largura >= 610)
        {
            selos.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            larguraDaFaixa = selos.DesiredSize.Width + 2 / (XamlRoot?.RasterizationScale ?? 1);
            double restante = livre - larguraDaFaixa - Intervalo;
            if (restante >= Math.Max(250, largura * .4))
            {
                naLinha = true;
                livre = restante;
            }
        }
        remetente.Measure(new Size(livre, double.PositiveInfinity));
        if (!naLinha) selos.Measure(new Size(largura, double.PositiveInfinity));
        double altura = dataAbaixo ? remetente.DesiredSize.Height + 4 + hora.DesiredSize.Height
            : Math.Max(remetente.DesiredSize.Height, hora.DesiredSize.Height);
        double natural = dataAbaixo ? Math.Max(remetente.DesiredSize.Width, hora.DesiredSize.Width)
            : remetente.DesiredSize.Width + Intervalo + hora.DesiredSize.Width;
        var faixa = selos.DesiredSize;
        return naLinha
            ? new(natural + Intervalo + larguraDaFaixa, Math.Max(altura, faixa.Height))
            : new(Math.Max(natural, faixa.Width), altura + (faixa.Height > 0 ? 4 + faixa.Height : 0));
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (Children.Count != 3) return final;
        var remetente = Children[0];
        var hora = Children[1];
        var selos = Children[2];
        double x = Math.Max(0, final.Width - hora.DesiredSize.Width);
        if (dataAbaixo)
        {
            double y = remetente.DesiredSize.Height + 4;
            remetente.Arrange(new Rect(0, 0, final.Width, remetente.DesiredSize.Height));
            hora.Arrange(new Rect(x, y, hora.DesiredSize.Width, hora.DesiredSize.Height));
            selos.Arrange(new Rect(0, y + hora.DesiredSize.Height + 4, final.Width, selos.DesiredSize.Height));
            return final;
        }
        double altura = naLinha ? final.Height : Math.Max(remetente.DesiredSize.Height, hora.DesiredSize.Height);
        hora.Arrange(new Rect(x, 0, hora.DesiredSize.Width, altura));
        if (naLinha)
        {
            x = Math.Max(0, x - Intervalo - larguraDaFaixa);
            selos.Arrange(new Rect(x, 0, larguraDaFaixa, altura));
        }
        else selos.Arrange(new Rect(0, altura + 4, final.Width, selos.DesiredSize.Height));
        remetente.Arrange(new Rect(0, 0, Math.Max(0, x - Intervalo), altura));
        return final;
    }
}
