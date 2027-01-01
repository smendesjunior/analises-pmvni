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

        if(glifo!=Glifos.Avisos)return;
        icone.Glyph = glifo;
        if (glifo == Glifos.Avisos)
        {
            icone.Foreground = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"];
            fundo.Background = (Brush)Application.Current.Resources["SystemFillColorCautionBackgroundBrush"];
        }
        fundo.Visibility = Visibility.Visible;
    };
}

// Repete a ação de fechar do rodapé, inclusive validações e pedidos de confirmação.
// Nunca oferece uma saída implícita quando o fluxo exige uma decisão do usuário.
public sealed partial class FecharDialogo : Button
{
    public FecharDialogo()
    {
        Loaded += (_, _) =>
        {
            if (Content is FontIcon icone) icone.Glyph = Glifos.Fechar;
            var fechar = BotaoNativo();
            Visibility = fechar != null ? Visibility.Visible : Visibility.Collapsed;
        };
        Click += (_, _) =>
        {
            if (BotaoNativo() is not { IsEnabled: true } fechar) return;
            var peer = new Microsoft.UI.Xaml.Automation.Peers.ButtonAutomationPeer(fechar);
            if (peer.GetPattern(Microsoft.UI.Xaml.Automation.Peers.PatternInterface.Invoke) is
                Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider acao) acao.Invoke();
        };
    }

    Button? BotaoNativo()
    {
        DependencyObject? pai = this;
        while (pai != null && pai is not ContentDialog) pai = VisualTreeHelper.GetParent(pai);
        if (pai is not ContentDialog caixa || string.IsNullOrWhiteSpace(caixa.CloseButtonText) ||
            VisualTreeHelper.GetChildrenCount(caixa) == 0) return null;
        return (VisualTreeHelper.GetChild(caixa, 0) as FrameworkElement)?.FindName("CloseButton") as Button;
    }
}

/// <summary>O modelo nativo conserva os comandos, foco, teclado, leitura do título e limites do XamlRoot.</summary>
internal static class VisualDialogos
{
    internal static Task<ContentDialogResult> ExibirAsync(ContentDialog dialogo, CancellationToken ct = default,
        Func<XamlRoot?>? raiz = null, string? glifo = null) =>
        FilaModal.ExecutarAsync(async () =>
        {
            var atual = raiz is null ? dialogo.XamlRoot : raiz();
            if (atual?.Content is not FrameworkElement { IsLoaded: true } conteudo) return ContentDialogResult.None;
            if (raiz is not null) dialogo.XamlRoot = atual;
            if (dialogo.RequestedTheme == ElementTheme.Default) dialogo.RequestedTheme = conteudo.ActualTheme;
            if (glifo is not null) Preparar(dialogo, glifo);
            var fila = dialogo.DispatcherQueue;
            // O callback precisa ser um delegado gerenciado, não o próprio método WinRT.
            using var cancelar = ct.Register(() => fila.TryEnqueue(() => dialogo.Hide()));
            void Cores()
            {
                if (VisualTreeHelper.GetChildrenCount(dialogo) > 0 &&
                    VisualTreeHelper.GetChild(dialogo, 0) is FrameworkElement modelo &&
                    modelo.FindName("CommandSpace") is Grid rodape)
                    AplicarCores(dialogo, modelo, rodape);
            }
            void Tema(FrameworkElement _, object args) => Cores();
            void TemaDaJanela(FrameworkElement origem, object args) => dialogo.RequestedTheme = origem.ActualTheme;
            var temaSolicitado = dialogo.RegisterPropertyChangedCallback(FrameworkElement.RequestedThemeProperty, (_, _) => Cores());
            conteudo.ActualThemeChanged += TemaDaJanela;
            dialogo.ActualThemeChanged += Tema;
            AparenciaDoMotor.Mudou += Cores;
            try { return await dialogo.ShowAsync(); }
            finally
            {
                conteudo.ActualThemeChanged -= TemaDaJanela;
                dialogo.UnregisterPropertyChangedCallback(FrameworkElement.RequestedThemeProperty, temaSolicitado);
                dialogo.ActualThemeChanged -= Tema;
                AparenciaDoMotor.Mudou -= Cores;
            }
        }, ct);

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

        if (raiz.FindName("Title") is ContentControl titulo && dialogo.Title is string)
        {
            titulo.HorizontalAlignment = HorizontalAlignment.Stretch;
            titulo.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        }
        AplicarCores(dialogo, raiz, rodape);
        if (AcaoDoDialogo(dialogo, raiz) is { } acao)
        {
            acao.Style=(Style)Application.Current.Resources["PmvniBotaoPrimarioStyle"];
            acao.Template=(ControlTemplate)Application.Current.Resources["PmvniModeloDestaque"];
            acao.BorderThickness=new(1);
            acao.FontWeight=Microsoft.UI.Text.FontWeights.SemiBold;
            acao.CornerRadius = RaioAcao;
            acao.MinHeight = MotorInterface.Altura;
        }
        DesfoqueDoFundo.AplicarNoDialogo(dialogo, fundo);
        // Um único comando termina na borda direita. Para formulários com várias
        // ações, manter as colunas adaptáveis definidas pelo WinUI.
        if (!string.IsNullOrEmpty(dialogo.CloseButtonText) &&
            string.IsNullOrEmpty(dialogo.PrimaryButtonText) && string.IsNullOrEmpty(dialogo.SecondaryButtonText) &&
            raiz.FindName("CloseButton") is Button fechar)
        {
            fechar.HorizontalAlignment = HorizontalAlignment.Right;
            fechar.MinWidth = 96;
        }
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

    static Button? AcaoDoDialogo(ContentDialog dialogo, FrameworkElement raiz) =>
        dialogo.DefaultButton == ContentDialogButton.None &&
            (!string.IsNullOrEmpty(dialogo.PrimaryButtonText) || !string.IsNullOrEmpty(dialogo.SecondaryButtonText))
            ? null : raiz.FindName(dialogo.DefaultButton switch
            {
                ContentDialogButton.Primary => "PrimaryButton", ContentDialogButton.Secondary => "SecondaryButton", _ => "CloseButton"
            }) as Button;

    static void AplicarCores(ContentDialog dialogo, FrameworkElement raiz, Grid rodape)
    {
        rodape.Background = AparenciaDoMotor.Pincel(dialogo, "PmvniVidroPainel");
        if (AcaoDoDialogo(dialogo, raiz) is not { } acao) return;
        acao.Background = AparenciaDoMotor.Pincel(dialogo, "PmvniAcaoUI");
        acao.BorderBrush = AparenciaDoMotor.Pincel(dialogo, "PmvniBordaAcaoUI");
        if (Vidro.Pronto && !new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast) acao.Foreground = Vidro.C("TintaAtiva");
        else acao.ClearValue(Control.ForegroundProperty);
    }

    internal static void Preparar(ContentDialog dialogo, string glifo = Glifos.Sobre)
    {
        var recursos = dialogo.Resources;
        // O WinUI recorta o corpo e o rodapé separadamente. O painel superior opaco escondia o acrílico.
        recursos["OverlayCornerRadius"] = Application.Current.Resources["PmvniRaioJanelaFlutuante"];
        recursos["ContentDialogTopOverlay"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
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

    static void InserirNota(TextBlock texto, string linha)
    {
        foreach (var (parte, negrito) in NotasAtualizacao.Trechos(linha))
        {
            var trecho = new Run { Text = parte };
            if (negrito) trecho.FontWeight = Tipografia.PesoNegrito;
            texto.Inlines.Add(trecho);
        }
    }

    internal static void MostrarNovidades(TextBlock texto, string? notas)
    {
        // O download publica progresso várias vezes com as mesmas notas.
        if (texto.Tag is string ultima && ultima == notas) return;
        texto.Inlines.Clear();
        texto.Tag = notas;
        if (string.IsNullOrWhiteSpace(notas))
        {
            texto.Inlines.Add(new Run { Text = "As notas aparecem aqui depois da primeira verificação." });
            return;
        }
        foreach (var linha in NotasAtualizacao.Linhas(notas))
        {
            if (texto.Inlines.Count != 0) texto.Inlines.Add(new LineBreak());
            texto.Inlines.Add(new Run { Text = "• " });
            InserirNota(texto, linha);
        }
    }

    internal static ContentDialog Atualizacao(EstadoAtualizacao estado)
    {
        var painel = new StackPanel { Spacing = 16, MaxWidth = 490 };
        var mensagem = estado.Texto.Replace("Clique em Reiniciar agora para usar a nova versão.",
            "Reinicie o Editor para usar a nova versão.", StringComparison.Ordinal);
        painel.Children.Add(Texto(mensagem, "PmvniTextoCorpo"));
        if (!string.IsNullOrWhiteSpace(estado.Notas))
        {
            var itens = new StackPanel { Spacing = 10 };
            foreach (var linha in NotasAtualizacao.Linhas(estado.Notas))
            {
                var texto = Texto("", "PmvniTextoCorpo");
                texto.IsTextSelectionEnabled = true;
                InserirNota(texto, linha);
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
