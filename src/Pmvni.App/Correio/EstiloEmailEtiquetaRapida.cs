using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>A etiqueta fica junto à estrela, sem criar uma segunda linha de comandos.</summary>
public sealed partial class EstiloEmailEtiquetaRapida : Button
{
    ListViewItem? linha;
    bool apontada;

    public EstiloEmailEtiquetaRapida()
    {
        Opacity = 0;
        IsHitTestVisible = false;
        Loaded += Conectar;
        Unloaded += Desconectar;
    }

    protected override void OnGotFocus(RoutedEventArgs e)
    {
        base.OnGotFocus(e);
        Exibir();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        Exibir();
    }

    void Conectar(object sender, RoutedEventArgs e)
    {
        if (linha != null) return;
        for (var pai = VisualTreeHelper.GetParent(this); pai != null; pai = VisualTreeHelper.GetParent(pai))
        {
            if (pai is not ListViewItem item) continue;
            linha = item;
            item.PointerEntered += Aproximar;
            item.PointerExited += Afastar;
            item.PointerCanceled += Afastar;
            item.GotFocus += Atualizar;
            item.LostFocus += Atualizar;
            Atualizar(this, e);
            break;
        }
    }

    void Desconectar(object sender, RoutedEventArgs e)
    {
        if (linha == null) return;
        linha.PointerEntered -= Aproximar;
        linha.PointerExited -= Afastar;
        linha.PointerCanceled -= Afastar;
        linha.GotFocus -= Atualizar;
        linha.LostFocus -= Atualizar;
        linha = null;
        apontada = false;
        Opacity = 0;
        IsHitTestVisible = false;
    }

    void Aproximar(object sender, PointerRoutedEventArgs e) => Apontar(true);
    void Afastar(object sender, PointerRoutedEventArgs e) => Apontar(false);

    internal void Apontar(bool valor)
    {
        apontada = valor;
        Exibir();
    }

    void Atualizar(object sender, RoutedEventArgs e) => Exibir();

    void Exibir()
    {
        var visivel = apontada || FocusState != FocusState.Unfocused || linha?.FocusState == FocusState.Keyboard;
        if (visivel && Opacity == 0 && Content is FrameworkElement glifo)
            EstiloEmailMovimento.Revelar(glifo, 6, 0, 175, .4f);
        IsHitTestVisible = visivel;
        Opacity = visivel ? 1 : 0;
    }
}
