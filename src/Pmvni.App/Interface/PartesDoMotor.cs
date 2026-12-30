using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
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
            if (dono is TextBox campo){
                campo.GotFocus += AoCarregar;
                campo.Loaded+=(_,_)=>{
                    if(campo.Header==null || VisualTreeHelper.GetChildrenCount(campo)==0)return;
                    if(VisualTreeHelper.GetChild(campo,0) is FrameworkElement baseCampo &&
                       baseCampo.FindName("BorderElement") is Border contorno){
                        contorno.MinHeight=0;contorno.MinWidth=0;
                        contorno.Margin=new Thickness(0,0,0,1);
                    }
                };
            }
            if (dono is CommandBar barra) barra.Opening += AoAbrirComandos;
            if (dono.IsLoaded) Aplicar(dono);
        }));

    public static bool GetIntegrar(DependencyObject alvo) => (bool)alvo.GetValue(IntegrarProperty);
    public static void SetIntegrar(DependencyObject alvo, bool valor) => alvo.SetValue(IntegrarProperty, valor);
    static void AoCarregar(object sender, RoutedEventArgs _) => Aplicar((FrameworkElement)sender);

    // O WinUI inclui uma BrushTransition de 83 ms no modelo dos botões, inclusive
    // no fundo interno da faixa. Interpolar do branco transparente até o verde
    // mostra cinza nos primeiros quadros. A escala tem sua própria animação.
    internal static void RealceImediato(ButtonBase botao)
    {
        // Ao passar da barra para Mais comandos, o WinUI pode recriar o modelo.
        bool montado = botao.IsLoaded;
        botao.Loaded -= PrepararRealce;
        botao.Loaded += PrepararRealce;
        if (montado) PrepararRealce(botao, null);
    }

    static void PrepararRealce(object sender, RoutedEventArgs? _)
    {
        var botao = (ButtonBase)sender;
        if (VisualTreeHelper.GetChildrenCount(botao) == 0) return;
        var raiz = VisualTreeHelper.GetChild(botao, 0);
        if (raiz is ContentPresenter conteudo) conteudo.BackgroundTransition = null;
        if (raiz is not Grid grade) return;
        grade.BackgroundTransition = null;
        if (botao is not (AppBarButton or AppBarToggleButton)) return;
        foreach (var filho in grade.Children)
            if (filho is Border { Name: "AppBarButtonInnerBorder" or "AppBarToggleButtonInnerBorder" } fundo)
                fundo.BackgroundTransition = null;
    }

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

    static void AjustarMaisComandos(Button mais)
    {
        Movimento.SetAmpliarAoApontar(mais, true);
        mais.Width = mais.Height = MotorInterface.Altura;
        mais.VerticalAlignment = VerticalAlignment.Center;
        mais.Padding = MotorInterface.SemRecuo;
        mais.HorizontalContentAlignment = HorizontalAlignment.Center;
        mais.VerticalContentAlignment = VerticalAlignment.Center;
        if (mais.Content is FontIcon elipse)
        {
            elipse.Style = (Style)Application.Current.Resources["PmvniIconeAcao"];
            elipse.Glyph = Glifos.MaisOpcoes;
            elipse.Height = elipse.FontSize = Tipografia.Glifo16;
            elipse.HorizontalAlignment = HorizontalAlignment.Center;
            elipse.VerticalAlignment = VerticalAlignment.Center;
        }
        AutomationProperties.SetName(mais, "Mais comandos");
        Dicas.Aplicar(mais, "Mais comandos", "Mostra os demais comandos da faixa.");

        // O realce e o foco nativos usam o mesmo apresentador. A margem assimétrica
        // do WinUI achataria o círculo, mesmo com o botão quadrado.
        if (VisualTreeHelper.GetChildrenCount(mais) == 0 ||
            VisualTreeHelper.GetChild(mais, 0) is not FrameworkElement modelo ||
            modelo.FindName("ContentPresenter") is not ContentPresenter fundo) return;
        var lado = mais.Height - 2 * GeometriaDoMotor.MargemDoRealce.Top;
        fundo.Margin = MotorInterface.SemRecuo;
        fundo.Width = fundo.Height = lado;
        fundo.HorizontalAlignment = HorizontalAlignment.Center;
        fundo.VerticalAlignment = VerticalAlignment.Center;
        fundo.CornerRadius = new(MedidasDaPilula.Raio(lado, lado, mais.CornerRadius.TopLeft));
    }

    static void AoTrocarTema(FrameworkElement dono, object _) =>
        dono.DispatcherQueue.TryEnqueue(() => { if (dono.IsLoaded) Aplicar(dono); });

    static void AoGanharArea(object sender, SizeChangedEventArgs e)
    {
        // Controles inicialmente recolhidos podem receber o modelo depois de Loaded.
        if ((e.PreviousSize.Width == 0 || e.PreviousSize.Height == 0) &&
            e.NewSize.Width > 0 && e.NewSize.Height > 0) Aplicar((FrameworkElement)sender);
    }

    // A janela externa do WinUI separa o menu do fundo que o pincel precisa desfocar.
    // O submenu acompanha o modo do pai. Configure antes da primeira abertura.
    internal static MenuFlyout CriarMenu(FlyoutPlacementMode? posicao = null) => posicao is { } p
        ? new() { ShouldConstrainToRootBounds = true, Placement = p }
        : new() { ShouldConstrainToRootBounds = true };

    internal static Flyout CriarFlyout(UIElement? conteudo = null, FlyoutPlacementMode? posicao = null)
    {
        var flyout = new Flyout { ShouldConstrainToRootBounds = true };
        if (conteudo is not null) flyout.Content = conteudo;
        if (posicao is { } p) flyout.Placement = p;
        return flyout;
    }

    internal static void ManterNaJanela(Popup popup)
    {
        if (popup.IsOpen || popup.ShouldConstrainToRootBounds) return;
        try { popup.ShouldConstrainToRootBounds = true; }
        catch (Exception erro) when (erro is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Uma parte reutilizada pode já ter aberto em janela própria. O WinUI
            // impede a troca nesse caso. Preserve a lista e a navegação do controle.
            System.Diagnostics.Debug.WriteLine(erro);
        }
    }

    static void Aplicar(FrameworkElement dono)
    {
        if (dono is Button { Name: "MoreButton" } mais)
        {
            AjustarMaisComandos(mais);
            return;
        }
        if (dono is Control campo && campo.CornerRadius.TopLeft > 0)
        {
            if (campo is TextBox {AcceptsReturn:true} or RichEditBox) campo.CornerRadius=new(12);
            else if (campo is TextBox or ComboBox or NumberBox or PasswordBox or AutoSuggestBox)
            {
                var temRotulo = campo is TextBox { Header:not null } or ComboBox { Header:not null }
                    or PasswordBox { Header:not null } or NumberBox { Header:not null } or AutoSuggestBox { Header:not null };
                if(!temRotulo) Pilulas.SetAdaptar(campo,true);
                else
                {
                    // A altura total inclui o rótulo. Só a caixa de entrada é uma pílula.
                    if (Pilulas.GetAdaptar(campo)) Pilulas.SetAdaptar(campo, false);
                    campo.CornerRadius = (CornerRadius)Application.Current.Resources["ControlCornerRadius"];
                }
            }
        }
        // Só na composição do modelo. Não atravessar o conteúdo do usuário ou percorrer itens de listas.
        void Visitar(DependencyObject pai)
        {
            int total = VisualTreeHelper.GetChildrenCount(pai);
            for (int i = 0; i < total; i++)
            {
                var filho = VisualTreeHelper.GetChild(pai, i);
                // O ComboBox liga a janela externa ao aplicar o template, inclusive
                // quando o XAML da parte não declara ShouldConstrainToRootBounds.
                if (filho is Popup popup && (dono is ComboBox or AutoSuggestBox or NumberBox ||
                    dono is CommandBar && popup.Name == "OverflowPopup"))
                    ManterNaJanela(popup);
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
                            case "PrimaryButton" or "SecondaryButton" when dono is SplitButton or ToggleSplitButton:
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
                                // A barra e o próprio botão podem ganhar o modelo em momentos
                                // diferentes, por exemplo ao reduzir a largura pela primeira vez.
                                if (dono is CommandBar && c is Button) SetIntegrar(c, true);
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
        if (dono is SelectorBar segmentos)
        {
            segmentos.SelectionChanged -= AtualizarSegmento;
            segmentos.SelectionChanged += AtualizarSegmento;
            PintarSegmentos(segmentos);
            return;
        }
        // A navegação permanece nativa. O mesmo painel e a mesma seleção
        // atendem ao Monitor e às categorias dos Ajustes, inclusive no modo compacto.
        if (dono is NavigationView menu && VisualTreeHelper.GetChildrenCount(menu) > 0 &&
            VisualTreeHelper.GetChild(menu, 0) is FrameworkElement raiz)
        {
            if (raiz.FindName("PaneContentGrid") is Grid lateral)
            {
                lateral.Style = (Style)Application.Current.Resources["PmvniPlacaNavegacao"];
                // Mantenha a borda inteira dentro do recorte nativo. O rodapé já
                // reserva 2 DIP na pílula e precisa de mais 2 para igualar as laterais.
                lateral.Margin = new Thickness(0);
                if (menu.FooterMenuItems.Count > 0) lateral.Padding = new Thickness(0, 0, 0, 2);
                NavegacaoUI.Vincular(menu,lateral);
            }
            menu.SelectionChanged -= RealcarDestino;
            menu.SelectionChanged += RealcarDestino;
        }
        Visitar(dono);
        if (dono is ContentDialog dialogo)
        {
            if (!dialogo.Resources.ContainsKey("OverlayCornerRadius")) VisualDialogos.Preparar(dialogo);
            VisualDialogos.AlinharRodape(dialogo);
            Movimento.AnimarDialogo(dialogo);
        }
    }

    static void AtualizarSegmento(SelectorBar barra, SelectorBarSelectionChangedEventArgs args) => PintarSegmentos(barra);

    static void PintarSegmentos(SelectorBar barra)
    {
        foreach (var item in barra.Items)
        {
            item.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioNavegacao"];
            if (item.IsSelected)
                item.Background = AparenciaDoMotor.Pincel(barra, "PmvniVidroCartao");
            else item.ClearValue(Control.BackgroundProperty);
        }
    }

    static void RealcarDestino(NavigationView menu, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer is not NavigationViewItem item || !item.IsLoaded) return;
        if (item.Icon is { } icone) Movimento.Revelar(icone, -4, 0, Ritmo.Aba);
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
