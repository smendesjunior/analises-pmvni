using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Pmvni.App;

/// <summary>Painel que põe os filhos lado a lado e quebra para a linha de baixo quando não cabem (os botões do filtro rápido do painel de
/// seções, correções 2026-11-15: antes eram cortados na borda do painel).</summary>
public sealed partial class PainelQuebra : Panel
{
    public double Espaco { get; set; } = 6;
    public double EspacoLinhas { get; set; } = 6;

    public bool AlturaUniforme { get; set; }
    /// <summary>Cada filho ocupa a altura da linha dele (a maior da linha, não a do painel inteiro), e o alinhamento vertical do filho
    /// o centra nela (revisão 5.2.1, M8: um chip que quebra em duas linhas não estica as outras linhas da fileira).</summary>
    public bool CentrarNaLinha { get; set; }
    double alturaMaxima;

    protected override Size MeasureOverride(Size disponivel)
    {
        alturaMaxima = 0;
        foreach (var filho in Children)
        {
            // O WinUI precisa medir também o filho recolhido para invalidar a linha quando
            // ele voltar a aparecer, inclusive se for o único filho (pesquisa do e-mail).
            filho.Measure(new Size(disponivel.Width, double.PositiveInfinity));
            if (filho.Visibility == Visibility.Collapsed) continue;
            alturaMaxima = Math.Max(alturaMaxima, filho.DesiredSize.Height);
        }
        double x = 0, y = 0, alturaLinha = 0, larguraMax = 0;
        foreach (var filho in Children)
        {
            if (filho.Visibility == Visibility.Collapsed) continue;
            var d = filho.DesiredSize;
            if (x > 0 && x + d.Width > disponivel.Width + 0.5)
            {
                y += alturaLinha + EspacoLinhas;
                x = 0;
                alturaLinha = 0;
            }
            x += d.Width + Espaco;
            alturaLinha = AlturaUniforme ? alturaMaxima : Math.Max(alturaLinha, d.Height);
            larguraMax = Math.Max(larguraMax, x - Espaco);
        }
        var largura = Math.Min(Math.Ceiling(larguraMax), disponivel.Width);
        return new Size(largura, Children.Count == 0 ? 0 : y + alturaLinha);
    }

    protected override Size ArrangeOverride(Size final)
    {
        if (CentrarNaLinha && !AlturaUniforme) return ArrumarPorLinha(final);
        double x = 0, y = 0, alturaLinha = 0;
        foreach (var filho in Children)
        {
            if (filho.Visibility == Visibility.Collapsed) continue;
            var d = filho.DesiredSize;
            if (x > 0 && x + d.Width > final.Width + 0.5)
            {
                y += alturaLinha + EspacoLinhas;
                x = 0;
                alturaLinha = 0;
            }
            filho.Arrange(new Rect(x, y, d.Width, AlturaUniforme ? alturaMaxima : d.Height));
            x += d.Width + Espaco;
            alturaLinha = AlturaUniforme ? alturaMaxima : Math.Max(alturaLinha, d.Height);
        }
        return final;
    }

    Size ArrumarPorLinha(Size final)
    {
        var linhas = new List<(List<UIElement> Filhos, double Altura)>();
        var atual = new List<UIElement>();
        double x = 0, altura = 0;
        foreach (var filho in Children)
        {
            if (filho.Visibility == Visibility.Collapsed) continue;
            var d = filho.DesiredSize;
            if (x > 0 && x + d.Width > final.Width + 0.5)
            {
                linhas.Add((atual, altura));
                atual = [];
                x = altura = 0;
            }
            atual.Add(filho);
            x += d.Width + Espaco;
            altura = Math.Max(altura, d.Height);
        }
        if (atual.Count > 0) linhas.Add((atual, altura));
        double y = 0;
        foreach (var (filhos, alturaDaLinha) in linhas)
        {
            x = 0;
            foreach (var filho in filhos)
            {
                filho.Arrange(new Rect(x, y, filho.DesiredSize.Width, alturaDaLinha));
                x += filho.DesiredSize.Width + Espaco;
            }
            y += alturaDaLinha + EspacoLinhas;
        }
        return final;
    }
}

/// <summary>5.2.1 (a janela do grupo estreita até 320 px): uma linha de duas partes (a primeira na largura dela, a segunda no resto) que,
/// abaixo de <c>limite</c> px, põe a segunda embaixo da primeira, na largura toda, em vez de espremê-la ou cortá-la.</summary>
public static class Empilhamento
{
    public static Grid Linha(FrameworkElement primeira, FrameworkElement segunda, double limite, double espaco = 8)
    {
        var g = new Grid { ColumnSpacing = espaco };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.Children.Add(primeira);
        g.Children.Add(segunda);
        void Ajustar(double largura)
        {
            var estreita = largura > 0 && largura < limite;
            Grid.SetRow(segunda, estreita ? 1 : 0);
            Grid.SetColumn(segunda, estreita ? 0 : 1);
            Grid.SetColumnSpan(segunda, estreita ? 2 : 1);
            g.RowSpacing = estreita ? espaco : 0;
        }
        Ajustar(0);
        g.SizeChanged += (_, e) => Ajustar(e.NewSize.Width);
        return g;
    }
}
