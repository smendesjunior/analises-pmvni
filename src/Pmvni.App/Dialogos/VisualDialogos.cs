using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

// O WinUI pode recriar o TitleTemplate durante a abertura. Cada instância resolve seu
// próprio glifo, sem depender de a árvore já estar pronta no evento Opened do diálogo.
public sealed partial class EmblemaDialogo : Grid
{
    internal const string Chave = "PmvniGlifoDoDialogo";

    public EmblemaDialogo() => Loaded += (_, _) =>
    {
        if (Children.FirstOrDefault() is not Border { Child: FontIcon icone } fundo) return;
        fundo.Visibility = Visibility.Collapsed;
        DependencyObject? pai = this;
        while (pai is not null && pai is not ContentDialog) pai = VisualTreeHelper.GetParent(pai);
        if (pai is not ContentDialog dialogo || !dialogo.Resources.TryGetValue(Chave, out var valor) ||
            valor is not string glifo || string.IsNullOrWhiteSpace(glifo)) return;

        icone.Glyph = glifo;
        if (glifo == Glifos.Avisos)
        {
            icone.Foreground = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"];
            fundo.Background = (Brush)Application.Current.Resources["SystemFillColorCautionBackgroundBrush"];
        }
        fundo.Visibility = Visibility.Visible;
    };
}

/// <summary>O modelo nativo conserva os comandos, foco, teclado, leitura do título e limites do XamlRoot.</summary>
internal static class VisualDialogos
{
    internal static Style Estilo(string nome) => (Style)Application.Current.Resources[nome];

    static CornerRadius RaioAcao => (CornerRadius)Application.Current.Resources["PmvniRaioBotaoDialogo"];
    internal static Thickness RecuoJanela => new(GeometriaDoMotor.Recuo(
        ((CornerRadius)Application.Current.Resources["PmvniRaioJanelaFlutuante"]).TopLeft,
        RaioAcao.TopLeft, MotorInterface.Borda.Top));

    // O WinUI separa o rodapé do corpo. Descontar a borda do cartão e a da própria grade
    // mantém os arcos alinhados sem substituir os botões, as teclas ou o template nativo.
    internal static void AlinharRodape(ContentDialog dialogo)
    {
        if (VisualTreeHelper.GetChildrenCount(dialogo) == 0 ||
            VisualTreeHelper.GetChild(dialogo, 0) is not FrameworkElement raiz ||
            raiz.FindName("BackgroundElement") is not Border fundo ||
            raiz.FindName("CommandSpace") is not Grid rodape) return;

        var externo = fundo.CornerRadius;
        var interno = RaioAcao;
        var borda = fundo.BorderThickness;
        var grade = rodape.BorderThickness;
        var margem = rodape.Margin;
        var esquerda = GeometriaDoMotor.Recuo(externo.BottomLeft, interno.BottomLeft, borda.Left + grade.Left + margem.Left);
        var direita = GeometriaDoMotor.Recuo(externo.BottomRight, interno.BottomRight, borda.Right + grade.Right + margem.Right);
        var inferior = GeometriaDoMotor.Recuo(externo.BottomRight, interno.BottomRight, borda.Bottom + grade.Bottom + margem.Bottom);
        rodape.Padding = new Thickness(esquerda, inferior, direita, inferior);
    }

    internal static void Preparar(ContentDialog dialogo, string glifo = Glifos.Sobre)
    {
        var recursos = dialogo.Resources;
        // O WinUI recorta o corpo e o rodapé separadamente. O painel superior opaco escondia o acrílico.
        recursos["OverlayCornerRadius"] = Application.Current.Resources["PmvniRaioJanelaFlutuante"];
        recursos["ContentDialogTopOverlay"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        if (!new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast)
            recursos["ContentDialogSmokeFill"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        if (dialogo.Title is string && dialogo.TitleTemplate is null)
        {
            // O título permanece uma string para que o WinUI anuncie o nome completo.
            recursos[EmblemaDialogo.Chave] = glifo;
            dialogo.TitleTemplate = (DataTemplate)Application.Current.Resources["PmvniCabecalhoDialogo"];
        }
        if (!recursos.ContainsKey("ContentDialogPadding"))
            recursos["ContentDialogPadding"] = RecuoJanela;
        // Apenas o corpo de texto sem recuo próprio. Preserve visores com zoom e formulários personalizados.
        if (dialogo.Content is ScrollViewer { Style: null, ZoomMode: ZoomMode.Disabled,
                HorizontalScrollBarVisibility: ScrollBarVisibility.Disabled, Padding.Right: 0, Margin.Right: 0 } corpo)
            corpo.Style = Estilo("PmvniRolagemFlutuante");
        if (!recursos.ContainsKey("ContentDialogMaxWidth") && !string.IsNullOrEmpty(dialogo.SecondaryButtonText))
            recursos["ContentDialogMaxWidth"] = 620d;
    }

    internal static TextBlock Texto(string texto, string estilo = "PmvniCorpoFlutuante") => new()
    {
        Text = texto, TextAlignment = TextAlignment.Left, TextWrapping = TextWrapping.Wrap, Style = Estilo(estilo)
    };

    // As notas são texto do manifesto. Interpretar só a ênfase delimitada, nunca XAML, HTML ou links.
    internal static ContentDialog Atualizacao(EstadoAtualizacao estado)
    {
        var painel = new StackPanel { Spacing = 16, MaxWidth = 490 };
        var mensagem = estado.Texto.Replace("Clique em Reiniciar agora para usar a nova versão.",
            "Reinicie o Editor para usar a nova versão.", StringComparison.Ordinal);
        painel.Children.Add(Texto(mensagem, "PmvniTextoCorpo"));
        if (!string.IsNullOrWhiteSpace(estado.Notas))
        {
            var itens = new StackPanel { Spacing = 10 };
            foreach (var item in estado.Notas.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var linha = item.StartsWith("- ") || item.StartsWith("* ") ? item[2..] : item;
                var texto = Texto("", "PmvniTextoCorpo");
                texto.IsTextSelectionEnabled = true;
                var pos = 0;
                while (linha.IndexOf("**", pos, StringComparison.Ordinal) is int inicio && inicio >= 0)
                {
                    var fim = linha.IndexOf("**", inicio + 2, StringComparison.Ordinal);
                    if (fim < 0) break;
                    if (inicio > pos) texto.Inlines.Add(new Run { Text = linha[pos..inicio] });
                    texto.Inlines.Add(new Run { Text = linha[(inicio + 2)..fim], FontWeight = Tipografia.PesoForte });
                    pos = fim + 2;
                }
                if (pos < linha.Length) texto.Inlines.Add(new Run { Text = linha[pos..] });
                itens.Children.Add(texto);
            }
            var grupo = new StackPanel { Spacing = 8 };
            grupo.Children.Add(Texto("Novidades desta versão", "PmvniAjusteTitulo"));
            grupo.Children.Add(new ScrollViewer { MaxHeight = 232, Content = itens,
                Style = Estilo("PmvniRolagemFlutuante"), Margin = new Thickness(0, 0, -8, 0) });
            painel.Children.Add(new Border { Style = Estilo("PmvniResumoFlutuante"), Child = grupo });
        }
        var dialogo = new ContentDialog
        {
            Title = "Atualização disponível", Content = painel,
            PrimaryButtonText = "Reiniciar agora", CloseButtonText = "Lembrar em 10 minutos",
            DefaultButton = ContentDialogButton.Primary
        };
        dialogo.Resources["ContentDialogMaxWidth"] = 540d;
        return dialogo;
    }
}
