using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>Grade de cartões das telas iniciais: tantas colunas quantas couberem (até <see cref="MaxColunas"/>), cada uma com pelo menos
/// <see cref="LarguraMinima"/>, todas da mesma largura e separadas por <see cref="Espaco"/>; cada linha tem a altura do cartão mais alto.
/// Ao estreitar a janela as colunas diminuem sozinhas (3 → 2 → 1).</summary>
public sealed partial class GradeAdaptavel : Panel
{
    public static readonly DependencyProperty MaxColunasProperty = DependencyProperty.Register(nameof(MaxColunas), typeof(int), typeof(GradeAdaptavel),
        new PropertyMetadata(2, (d, _) => ((GradeAdaptavel)d).InvalidateMeasure()));
    public static readonly DependencyProperty LarguraMinimaProperty = DependencyProperty.Register(nameof(LarguraMinima), typeof(double), typeof(GradeAdaptavel),
        new PropertyMetadata(240d, (d, _) => ((GradeAdaptavel)d).InvalidateMeasure()));
    public static readonly DependencyProperty EspacoProperty = DependencyProperty.Register(nameof(Espaco), typeof(double), typeof(GradeAdaptavel),
        new PropertyMetadata(16d, (d, _) => ((GradeAdaptavel)d).InvalidateMeasure()));

    public int MaxColunas { get => (int)GetValue(MaxColunasProperty); set => SetValue(MaxColunasProperty, value); }
    public double LarguraMinima { get => (double)GetValue(LarguraMinimaProperty); set => SetValue(LarguraMinimaProperty, value); }
    public double Espaco { get => (double)GetValue(EspacoProperty); set => SetValue(EspacoProperty, value); }

    /// <summary>Quantas colunas a última medida usou (roteiro e captura).</summary>
    public int ColunasAtuais { get; private set; } = 1;

    int Colunas(double largura)
    {
        var max = Math.Max(1, MaxColunas);
        if (double.IsInfinity(largura) || double.IsNaN(largura)) return max;
        var cabem = (int)Math.Floor((largura + Espaco) / (LarguraMinima + Espaco));
        return Math.Clamp(cabem, 1, max);
    }

    protected override Size MeasureOverride(Size disponivel)
    {
        var visiveis = Children.Where(c => c.Visibility == Visibility.Visible).ToList();
        var colunas = ColunasAtuais = Colunas(disponivel.Width);
        var largura = double.IsInfinity(disponivel.Width) ? LarguraMinima : Math.Max(0, (disponivel.Width - (colunas - 1) * Espaco) / colunas);
        double altura = 0;
        for (var i = 0; i < visiveis.Count; i += colunas)
        {
            double linha = 0;
            foreach (var filho in visiveis.Skip(i).Take(colunas))
            {
                filho.Measure(new Size(largura, double.PositiveInfinity));
                linha = Math.Max(linha, filho.DesiredSize.Height);
            }
            altura += linha + (i > 0 ? Espaco : 0);
        }
        var total = double.IsInfinity(disponivel.Width) ? colunas * largura + (colunas - 1) * Espaco : disponivel.Width;
        return new Size(total, altura);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var visiveis = Children.Where(c => c.Visibility == Visibility.Visible).ToList();
        var colunas = Colunas(final.Width);
        var largura = Math.Max(0, (final.Width - (colunas - 1) * Espaco) / colunas);
        double y = 0;
        for (var i = 0; i < visiveis.Count; i += colunas)
        {
            var linhaItens = visiveis.Skip(i).Take(colunas).ToList();
            var linha = linhaItens.Max(f => f.DesiredSize.Height);
            for (var c = 0; c < linhaItens.Count; c++)
                linhaItens[c].Arrange(new Rect(c * (largura + Espaco), y, largura, linha));
            y += linha + Espaco;
        }
        foreach (var oculto in Children.Where(c => c.Visibility != Visibility.Visible)) oculto.Arrange(new Rect(0, 0, 0, 0));
        return final;
    }
}
