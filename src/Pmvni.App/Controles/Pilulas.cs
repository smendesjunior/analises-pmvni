using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace Pmvni.App;

/// <summary>Pílulas de ligar e desligar como as do WinStatusBar (correções 2026-11-15): os estados nativos do ToggleButton/AppBarToggleButton,
/// cantos inteiramente arredondados e, quando ligado, o fundo na cor de destaque do Windows (o botão "acende"). Usadas onde o botão
/// mostra um estado: filtros do painel de seções, ferramentas do editor de figuras e os botões de alternar da faixa.</summary>
public static class Pilulas
{
    // O WinUI limita os dois eixos separadamente se o raio ultrapassa meia altura.
    // Apenas cápsulas de tamanho variável acompanham a medida efetiva do elemento.
    public static readonly DependencyProperty AdaptarProperty = DependencyProperty.RegisterAttached(
        "Adaptar", typeof(bool), typeof(Pilulas), new PropertyMetadata(false, (alvo, args) =>
        {
            if (alvo is not FrameworkElement elemento) return;
            if (args.NewValue is true)
            {
                elemento.SizeChanged += AoMedir;
                if (elemento.IsLoaded) Ajustar(elemento, elemento.ActualWidth, elemento.ActualHeight);
            }
            else
            {
                elemento.SizeChanged -= AoMedir;
                elemento.ClearValue(elemento is Border ? Border.CornerRadiusProperty : Control.CornerRadiusProperty);
            }
        }));

    public static bool GetAdaptar(DependencyObject alvo) => (bool)alvo.GetValue(AdaptarProperty);
    public static void SetAdaptar(DependencyObject alvo, bool valor) => alvo.SetValue(AdaptarProperty, valor);

    static void AoMedir(object sender, SizeChangedEventArgs e) =>
        Ajustar((FrameworkElement)sender, e.NewSize.Width, e.NewSize.Height);

    static void Ajustar(FrameworkElement elemento, double largura, double altura)
    {
        if (largura <= 0 || altura <= 0) return;
        var raio = MedidasDaPilula.Raio(largura, altura, elemento is Control ? FormasDoMotor.RaioUnico : null);
        if (elemento is Border borda && borda.CornerRadius.TopLeft != raio) borda.CornerRadius = new(raio);
        if (elemento is Control controle && controle.CornerRadius.TopLeft != raio) controle.CornerRadius = new(raio);
    }

    /// <summary>ToggleButton comum (filtros, ferramentas): altura e raio do motor, ligado = destaque do sistema (padrão do WinUI).</summary>
    public static void Estilizar(ToggleButton b)
    {
        b.ClearValue(Control.BackgroundProperty);
        b.ClearValue(Control.ForegroundProperty);
        b.ClearValue(Control.BorderBrushProperty);
        b.Height = MotorInterface.Altura;
        b.MinHeight = 0;
        b.MinWidth = 0;
        b.Padding = MotorInterface.RecuoFiltro;
        b.CornerRadius = MotorInterface.Raio;
        b.VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>O modo marcado usa os recursos de seleção do tema (ferramentas do editor de figuras).</summary>
    public static void Estilizar(AppBarToggleButton b)
    {
        b.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioFaixa"];
    }

    /// <summary>A chave do estilo único dos botões de alternar da faixa (o teste de padrão e o roteiro conferem por ela).</summary>
    internal const string EstiloNaFaixa = "PmvniAlternadorFaixa";

    /// <summary>Os botões de alternar da faixa (Painel lateral, Janela do grupo, Marcas…) têm o formato e o tamanho dos outros botões
    /// (28/11/2026): ligado não pinta o fundo; o estado aparece pelo visto no lugar do ícone (como "Original"), e o hover é o mesmo.
    /// 2026-11-29: a forma vem do estilo único <c>PmvniAlternadorFaixa</c> (Estilos.xaml), uma cópia do modelo do AppBarToggleButton
    /// com a margem da borda interna, a borda e os pincéis do AppBarButton. Antes os pincéis eram copiados para b.Resources, o que não
    /// mudava o tamanho do fundo (StaticResource 2,6,2,6 no modelo padrão) e deixava o ligado como uma pílula verde de 20 px.</summary>
    public static void EstilizarNaFaixa(AppBarToggleButton b)
    {
        b.Style = (Style)Application.Current.Resources[EstiloNaFaixa];
        b.ClearValue(Control.BackgroundProperty);
        b.ClearValue(Control.ForegroundProperty);
        b.ClearValue(Control.BorderBrushProperty);
        b.ClearValue(Control.BorderThicknessProperty);
        b.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioFaixa"];
        if (b.Icon is FontIcon icone)
        {
            IconeDeAcao.SetGlifo(b, icone.Glyph);
            b.Checked += static (origem, _) => IndicarNaFaixa((AppBarToggleButton)origem);
            b.Unchecked += static (origem, _) => IndicarNaFaixa((AppBarToggleButton)origem);
            IndicarNaFaixa(b);
        }
    }

    internal static void IndicarNaFaixa(AppBarToggleButton b)
    {
        // No menu, o modelo já tem uma coluna para o visto. Mantenha o ícone da ferramenta.
        if (b.Icon is FontIcon icone && IconeDeAcao.GetGlifo(b) is { } glifo)
            Movimento.TrocarGlifo(icone, b.IsChecked == true && !b.IsInOverflow ? Glifos.Marca : glifo);
    }
}
