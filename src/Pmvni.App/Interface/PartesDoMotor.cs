using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>
/// Partes que o WinUI instancia com estilos privados. A família externa é responsável
/// pelas partes do próprio modelo, sem substituir o template, os eventos ou os comandos.
/// </summary>
public static class PartesDoMotor
{
    public static readonly DependencyProperty IntegrarProperty = DependencyProperty.RegisterAttached(
        "Integrar", typeof(bool), typeof(PartesDoMotor), new PropertyMetadata(false, (alvo, args) =>
        {
            if (alvo is not FrameworkElement dono) return;
            dono.Loaded -= AoCarregar;
            dono.SizeChanged -= AoGanharArea;
            dono.ActualThemeChanged -= AoTrocarTema;
            if (dono is TextBox texto) texto.GotFocus -= AoCarregar;
            if (dono is CommandBar comandos) comandos.Opening -= AoAbrirComandos;
            if (args.NewValue is not true) return;
            if (dono is TimePickerFlyoutPresenter relogio) PreservarModeloDoRelogio(relogio);
            dono.Loaded += AoCarregar;
            dono.SizeChanged += AoGanharArea;
            dono.ActualThemeChanged += AoTrocarTema;
            if (dono is TextBox campo) campo.GotFocus += AoCarregar;
            if (dono is CommandBar barra) barra.Opening += AoAbrirComandos;
            if (dono.IsLoaded) Aplicar(dono);
        }));

    public static bool GetIntegrar(DependencyObject alvo) => (bool)alvo.GetValue(IntegrarProperty);
    public static void SetIntegrar(DependencyObject alvo, bool valor) => alvo.SetValue(IntegrarProperty, valor);
    static void AoCarregar(object sender, RoutedEventArgs _) => Aplicar((FrameworkElement)sender);

    // O WinUI publica o estilo do relógio apenas por tipo. Um estilo implícito novo
    // cairia no modelo antigo, sem a máscara que contrasta os algarismos na seleção.
    static void PreservarModeloDoRelogio(TimePickerFlyoutPresenter relogio)
    {
        var controles = Application.Current.Resources.MergedDictionaries.OfType<XamlControlsResources>().FirstOrDefault();
        if (controles?.TryGetValue(typeof(TimePickerFlyoutPresenter), out var valor) != true || valor is not Style nativo)
            return;
        foreach (var setter in nativo.Setters.OfType<Setter>())
            if (setter.Property == Control.TemplateProperty && setter.Value is ControlTemplate modelo)
            {
                relogio.Template = modelo;
                return;
            }
    }

    // A barra hospeda um botão por comando. Preserve o modelo nativo que mede o ícone
    // e o rótulo. Aplicar o modelo compacto também fixaria sua largura e deslocaria o glifo.
    internal static void ComandoDaFaixa(AppBarButton b) => Ajustar(b, "PmvniRaioFaixa");

    // Inclui comandos criados depois de Loaded, sem observar as coleções entre aberturas.
    static void AoAbrirComandos(object? sender, object _)
    {
        if (sender is CommandBar barra) AjustarComandos(barra);
    }

    static void AjustarComandos(CommandBar barra)
    {
        foreach (var item in barra.PrimaryCommands.Concat(barra.SecondaryCommands))
            if (item is AppBarButton or AppBarToggleButton) Ajustar((Control)item);
    }

    static void AoTrocarTema(FrameworkElement dono, object _) =>
        dono.DispatcherQueue.TryEnqueue(() => { if (dono.IsLoaded) Aplicar(dono); });

    static void AoGanharArea(object sender, SizeChangedEventArgs e)
    {
        // Controles inicialmente recolhidos podem receber o modelo depois de Loaded.
        if ((e.PreviousSize.Width == 0 || e.PreviousSize.Height == 0) &&
            e.NewSize.Width > 0 && e.NewSize.Height > 0) Aplicar((FrameworkElement)sender);
    }

    static void Aplicar(FrameworkElement dono)
    {
        // Só na composição do modelo. Não atravessar o conteúdo do usuário ou percorrer itens de listas.
        void Visitar(DependencyObject pai)
        {
            int total = VisualTreeHelper.GetChildrenCount(pai);
            for (int i = 0; i < total; i++)
            {
                var filho = VisualTreeHelper.GetChild(pai, i);
                // O painel de seleção está em outra árvore visual. A raiz de Popup.Child
                // recebe Loaded a cada abertura, inclusive quando o WinUI intercala um Canvas.
                if (filho is Popup { Child: FrameworkElement painel } && dono is ComboBox or AutoSuggestBox)
                {
                    Movimento.SetMenu(painel, true);
                    continue;
                }
                // O calendário recebe um Flyout com estilo local. O motor fornece só a
                // moldura, preservando o calendário, sua âncora e a navegação nativa.
                if (dono is CalendarDatePicker && filho is Grid raiz &&
                    FlyoutBase.GetAttachedFlyout(raiz) is Flyout { Content: CalendarView } calendario)
                    calendario.FlyoutPresenterStyle = (Style)Application.Current.Resources["PmvniCalendarioMenu"];
                if (dono is NumberBox && filho is Popup { Child: FrameworkElement botoes })
                {
                    Movimento.SetMenu(botoes, true);
                    if (botoes is Grid painelNumerico)
                        painelNumerico.Padding = (Thickness)Application.Current.Resources["PmvniRecuoMenuNumerico"];
                    Visitar(botoes);
                    continue;
                }
                if (filho is Control c)
                {
                    if (c is AppBarButton or AppBarToggleButton)
                        Ajustar(c);
                    else if (c is ButtonBase)
                    {
                        switch (c.Name)
                        {
                            case "PrimaryButton" or "SecondaryButton" when dono is SplitButton:
                                Ajustar(c);
                                break;
                            case "PrimaryButton" or "SecondaryButton" or "CloseButton":
                                Ajustar(c, "PmvniRaioBotaoDialogo");
                                break;
                            case "HeaderButton" or "PreviousButton" or "NextButton":
                                Ajustar(c, "PmvniRaioBotaoCalendario");
                                break;
                            case "MoreButton":
                                Ajustar(c, "PmvniRaioBotaoMais");
                                break;
                            case "PopupUpSpinButton" or "PopupDownSpinButton":
                            case "UpButton" or "DownButton" when dono is TimePickerFlyoutPresenter or DatePickerFlyoutPresenter:
                                Ajustar(c, "PmvniRaioItemMenu");
                                break;
                            case "AcceptButton" or "DismissButton" when dono is TimePickerFlyoutPresenter or DatePickerFlyoutPresenter:
                                Ajustar(c, "PmvniRaioBotao");
                                break;
                            case "FlyoutButton" when dono is TimePicker or DatePicker:
                                Ajustar(c, "ControlCornerRadius");
                                break;
                            case "UpSpinButton" or "DownSpinButton":
                            case "FlyoutButton" or "TogglePaneButton" or "TopNavOverflowButton":
                            case "ExpanderHeader" or "DeleteButton" or "QueryButton" or "RevealButton":
                                Ajustar(c);
                                break;
                        }
                    }
                    else if (c is TextBox && c.Name is "TextBox" or "InputBox")
                    {
                        Ajustar(c);
                        Visitar(c);
                    }
                    else if (c is ScrollViewer && c.Name is "MonthViewScrollViewer" or "YearViewScrollViewer" or "DecadeViewScrollViewer")
                        Ajustar(c);
                    else if (c is LoopingSelector && dono is TimePickerFlyoutPresenter or DatePickerFlyoutPresenter)
                        Visitar(c);
                    else if (c is CalendarView)
                        Visitar(c);
                    continue;
                }
                if (filho is not (ItemsPresenter or ItemsRepeater or ContentPresenter)) Visitar(filho);
            }
        }
        // Quando aberto, o modelo filtra os cantos na junção com o painel. O par
        // externo precisa receber o mesmo raio também ao alternar o estado de expansão.
        if (dono is Expander exp && FormasDoMotor.RaioUnico is double raio)
            exp.CornerRadius = new(raio);
        if (dono is CommandBar barra) AjustarComandos(barra);
        if (dono is AppBarButton comando)
        {
            Ajustar(comando);
            return;
        }
        if (dono is ContentControl { Name: "JanelaProgresso" } progresso)
        {
            progresso.Padding = VisualDialogos.RecuoJanela;
            return;
        }
        Visitar(dono);
        if (dono is ContentDialog dialogo) VisualDialogos.AlinharRodape(dialogo);
    }

    static void Ajustar(Control c, string? raio = null)
    {
        // A barra substitui os estilos implícitos ao transferir comandos para o menu.
        // Preservar o modelo de largura livre e os eventos dos próprios comandos.
        if (c is AppBarButton or AppBarToggleButton)
        {
            Movimento.SetPressao(c, true);
            raio ??= "PmvniRaioFaixa";
        }
        else if (c is ButtonBase)
            Movimento.SetPressao(c, true);
        // O WinUI mantém o vínculo ao campo e ao expansor em repouso. O raio uniforme é uma opção explícita.
        if (FormasDoMotor.RaioUnico is double r && c is ButtonBase)
            c.CornerRadius = new(r);
        else if (raio is not null)
            c.CornerRadius = (CornerRadius)Application.Current.Resources[raio];
        if (MotorInterface.Opacidade != 1)
            c.Opacity = MotorInterface.Opacidade;
    }
}
