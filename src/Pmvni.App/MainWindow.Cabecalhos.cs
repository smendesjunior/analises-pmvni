using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>2026-12-02: medição dos cabeçalhos de módulo (estilo PmvniCabecalhoModulo) para o modo --captura: as bordas do cartão do
/// cabeçalho contra as da barra de botões (faixa de opções), o espaço acima (da barra ao cabeçalho) e abaixo (do cabeçalho ao primeiro
/// elemento visível da página), a altura, o ícone e os textos.</summary>
public sealed partial class MainWindow
{
    internal JsonObject MedirCabecalhoDoModulo()
    {
        var r = new JsonObject { ["modulo"] = moduloAtual.ToString() };
        Windows.Foundation.Rect Caixa(FrameworkElement e) => e.TransformToVisual(Raiz).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
        bool Visivel(FrameworkElement e)
        {
            for (DependencyObject? o = e; o is not null; o = VisualTreeHelper.GetParent(o))
                if (o is UIElement { Visibility: Visibility.Collapsed } or UIElement { Opacity: 0 }) return false;
            return e.ActualWidth > 0 && e.ActualHeight > 0;
        }
        IEnumerable<FrameworkElement> Todos(DependencyObject o)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
                if (VisualTreeHelper.GetChild(o, i) is FrameworkElement f) { yield return f; foreach (var x in Todos(f)) yield return x; }
        }
        // BCI, GED e selos inserem navegadores transparentes no início de AreaPaginas.
        var pagina = AreaPaginas.Children.OfType<FrameworkElement>().FirstOrDefault(p => p is not WebView2 && Visivel(p));
        if (pagina is null) { r["sem_cabecalho"] = true; return r; }
        var cab = Todos(pagina).OfType<Grid>().FirstOrDefault(g => g.Tag is "PmvniCabecalhoModulo" && Visivel(g));
        var barra = Todos(Faixa).OfType<Border>().FirstOrDefault(Visivel);
        var area = Caixa(AreaPaginas);
        r["area_x0"] = area.X; r["area_x1"] = area.X + area.Width;
        if (barra is not null) { var b = Caixa(barra); r["barra_x0"] = b.X; r["barra_x1"] = b.X + b.Width; r["barra_base"] = b.Y + b.Height; }
        if (cab is null) { r["sem_cabecalho"] = true; return r; }
        var c = Caixa(cab);
        r["cab_x0"] = c.X; r["cab_x1"] = c.X + c.Width; r["cab_topo"] = c.Y; r["cab_altura"] = c.Height;
        if (barra is not null) r["espaco_acima"] = c.Y - (Caixa(barra).Y + Caixa(barra).Height);
        // O primeiro elemento visível abaixo do cabeçalho (fora dele), com largura de conteúdo.
        var dentro = new HashSet<FrameworkElement>(Todos(cab)) { cab };
        var abaixo = Todos(pagina).Where(e => !dentro.Contains(e) && Visivel(e) && e.ActualWidth > 120 && e is Control or Panel or Border)
            .Select(Caixa).Where(b => b.Y >= c.Y + c.Height - 0.5 && b.Height > 8).Select(b => b.Y).DefaultIfEmpty(double.NaN).Min();
        r["espaco_abaixo"] = double.IsNaN(abaixo) ? null : abaixo - (c.Y + c.Height);
        var icone = Todos(cab).OfType<IconeDeModulo>().FirstOrDefault(Visivel);
        if (icone is not null) r["icone"] = $"{icone.ActualWidth}x{icone.ActualHeight}";
        var textos = Todos(cab).OfType<TextBlock>().Where(t => Visivel(t) && t.Text.Length > 0).Take(3)
            .Select(t => $"{t.FontSize}/{t.FontWeight.Weight}:{t.Text[..Math.Min(24, t.Text.Length)]}");
        r["textos"] = string.Join(" | ", textos);
        r["padding"] = cab.Padding.ToString();
        MedirBlocos(pagina, r, barra is null ? null : Caixa(barra));
        return r;
    }

    /// <summary>Os blocos-cartão da página (borda, cantos arredondados e fundo; os de fora, não os de dentro de outro cartão): a borda de
    /// cada um contra a barra de botões e os espaços entre vizinhos (vertical: um abaixo do outro; horizontal: lado a lado).</summary>
    void MedirBlocos(FrameworkElement pagina, JsonObject r, Windows.Foundation.Rect? barra)
    {
        Windows.Foundation.Rect Caixa(FrameworkElement e) => e.TransformToVisual(Raiz).TransformBounds(new Windows.Foundation.Rect(0, 0, e.ActualWidth, e.ActualHeight));
        bool Visivel(FrameworkElement e)
        {
            for (DependencyObject? o = e; o is not null; o = VisualTreeHelper.GetParent(o))
                if (o is UIElement { Visibility: Visibility.Collapsed } or UIElement { Opacity: 0 }) return false;
            return e.ActualWidth > 120 && e.ActualHeight > 20;
        }
        static bool Cartao(FrameworkElement e) => e switch
        {
            Grid g => g.BorderThickness.Left > 0 && g.CornerRadius.TopLeft > 0 && g.Background is not null,
            Border b => b.BorderThickness.Left > 0 && b.CornerRadius.TopLeft > 0 && b.Background is not null,
            _ => false,
        };
        var blocos = new List<Windows.Foundation.Rect>();
        void Visitar(DependencyObject o, bool dentroDeCartao)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            {
                if (VisualTreeHelper.GetChild(o, i) is not FrameworkElement f) continue;
                if (f is ListViewItem or ScrollContentPresenter && dentroDeCartao) continue;
                var cartao = !dentroDeCartao && Cartao(f) && Visivel(f);
                if (cartao) blocos.Add(Caixa(f));
                if (f is not ListView and not WebView2) Visitar(f, dentroDeCartao || cartao);
            }
        }
        Visitar(pagina, false);
        var lista = new JsonArray();
        foreach (var b in blocos.OrderBy(b => b.Y).ThenBy(b => b.X))
            lista.Add($"x {b.X - (barra?.X ?? 0):0.#}..{(barra is { } bb ? bb.X + bb.Width - (b.X + b.Width) : 0):0.#} y {b.Y:0.#} h {b.Height:0.#}");
        r["blocos"] = lista;
        var verticais = new SortedSet<double>();
        var horizontais = new SortedSet<double>();
        foreach (var a in blocos)
            foreach (var b in blocos)
            {
                if (a == b) continue;
                var sobrepoeX = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X) > 20;
                var sobrepoeY = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y) > 20;
                var gv = b.Y - (a.Y + a.Height);
                if (sobrepoeX && gv >= -0.5 && !blocos.Any(c => c != a && c != b && c.Y >= a.Y + a.Height - 0.5 && c.Y + c.Height <= b.Y + 0.5
                        && Math.Min(c.X + c.Width, a.X + a.Width) - Math.Max(c.X, a.X) > 20)) verticais.Add(Math.Round(gv, 1));
                var gh = b.X - (a.X + a.Width);
                if (sobrepoeY && gh >= -0.5 && !blocos.Any(c => c != a && c != b && c.X >= a.X + a.Width - 0.5 && c.X + c.Width <= b.X + 0.5
                        && Math.Min(c.Y + c.Height, a.Y + a.Height) - Math.Max(c.Y, a.Y) > 20)) horizontais.Add(Math.Round(gh, 1));
            }
        r["espacos_verticais"] = string.Join(" ", verticais);
        r["espacos_horizontais"] = string.Join(" ", horizontais);
        if (barra is { } br && blocos.Count > 0)
        {
            r["borda_esq_min"] = Math.Round(blocos.Min(b => b.X) - br.X, 1);
            r["borda_dir_min"] = Math.Round(blocos.Min(b => br.X + br.Width - (b.X + b.Width)), 1);
        }
    }
}
