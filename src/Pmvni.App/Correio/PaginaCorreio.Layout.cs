using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using Microsoft.UI.Input;
using Windows.System;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    double? larguraPastas, larguraLista;

    void Dimensoes(object sender, SizeChangedEventArgs e)
    {
        if (!Ativa) return;
        var anterior = (Lateral.Visibility, PainelLista.Visibility, Leitura.Visibility);
        Dispor();
        if (anterior != (Lateral.Visibility, PainelLista.Visibility, Leitura.Visibility)) faixa();
    }

    DisposicaoCorreio MedirPaineis(double largura) => DisposicaoCorreio.Calcular(largura, alvo != null,
        Opcoes.LeituraAmpla, Opcoes.PastasRecolhidas, exibirPastas,
        larguraPastas ?? Opcoes.LarguraPastas, larguraLista ?? Opcoes.LarguraLista,
        pesquisa: aba?.Tipo == TipoAbaEmail.Pesquisa);

    void Dispor()
    {
        if (!Ativa || Paineis.Visibility == Visibility.Collapsed) return;
        double largura = Paineis.ActualWidth;
        if (largura <= 0) return;
        var leitura = alvo != null;
        var paineis = MedirPaineis(largura);
        if (!paineis.PastasTemporarias) exibirPastas = false;
        bool dividirPastas = paineis.Pastas && !paineis.SomentePastas;
        bool dividirLista = paineis.Lista && paineis.Leitura;
        Lateral.Visibility = Ver(paineis.Pastas);
        VoltarDasPastas.Visibility = Ver(exibirPastas && !paineis.Lista);
        if (VoltarDasPastas.Visibility == Visibility.Visible)
        {
            AcaoDasPastas.Text = paineis.Leitura ? "Ocultar pastas" : leitura ? "Voltar à leitura" : "Voltar à lista";
            AutomationProperties.SetName(VoltarDasPastas, AcaoDasPastas.Text);
        }
        PainelLista.Visibility = Ver(paineis.Lista);
        Leitura.Visibility = Ver(paineis.Leitura);
        DivPastas.Visibility = Ver(dividirPastas);
        DivLista.Visibility = Ver(dividirLista);
        ColPastas.Width = paineis.SomentePastas ? new(1, GridUnitType.Star) : new(paineis.LarguraPastas);
        ColDivPastas.Width = new(dividirPastas ? DisposicaoCorreio.Divisor : 0);
        ColLista.Width = paineis.Lista && !paineis.Leitura ? new(1, GridUnitType.Star) : new(paineis.LarguraLista);
        ColDivLista.Width = new(dividirLista ? DisposicaoCorreio.Divisor : 0);
        ColLeitura.Width = paineis.Leitura ? new(1, GridUnitType.Star) : new(0);
        DisporPesquisa(paineis);
        CabConversa.Visibility = Ver(leitura);
        Nenhuma.Visibility = Ver(!leitura);
        RodapeResposta.MaxHeight = Math.Max(125, Math.Min(308, Paineis.ActualHeight * .48));
        compositor.LimitarResposta(RodapeResposta.MaxHeight);
        MenuConta.Visibility = Ver(paginaAuxiliar != 5);
    }

    void Divisor(Grid suporte, bool esquerda)
    {
        double Largura() => esquerda ? Lateral.ActualWidth : PainelLista.ActualWidth;
        var alca = new AlcaColuna(Largura) { Width = DisposicaoCorreio.Divisor, UseSystemFocusVisuals = true, IsTabStop = true };
        AutomationProperties.SetAccessibilityView(alca, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Content);
        AutomationProperties.SetName(alca, esquerda ? "Largura das pastas" : "Largura das conversas");
        ToolTipService.SetToolTip(alca, "Arraste ou use as setas para ajustar. Duplo clique restaura.");
        void Ajustar(double valor)
        {
            if (esquerda) larguraPastas = Math.Clamp(valor, 170, 390);
            else larguraLista = Math.Clamp(valor, 260, 580);
            Dispor();
        }
        async Task GuardarAsync(double valor)
        {
            Ajustar(valor);
            var p = larguraPastas;
            var l = larguraLista;
            await central.AlterarAsync(op => op with { LarguraPastas = p ?? op.LarguraPastas, LarguraLista = l ?? op.LarguraLista }, vida.Token);
        }
        alca.Mudando += Ajustar;
        alca.Mudou += x => Fazer(() => GuardarAsync(x));
        alca.Restaurar += () => Fazer(() => GuardarAsync(esquerda ? 188 : 308));
        alca.KeyDown += (_, e) =>
        {
            if (e.Key is not (VirtualKey.Left or VirtualKey.Right or VirtualKey.Home)) return;
            e.Handled = true;
            Fazer(() => GuardarAsync(e.Key == VirtualKey.Home ? esquerda ? 188 : 308 :
                Largura() + (e.Key == VirtualKey.Left ? -16 : 16)));
        };
        suporte.Children.Add(alca);
    }

    void TrocarPastas(object sender, RoutedEventArgs e) => Fazer(AlternarPastasAsync);
    async Task AlternarPastasAsync()
    {
        if (!MedirPaineis(Paineis.ActualWidth).AlternarTemporarias(ref exibirPastas))
            await central.AlterarAsync(p => p with { PastasRecolhidas = !p.PastasRecolhidas }, vida.Token);
        if (!Ativa) return;
        Dispor();
        faixa();
        if (Lateral.Visibility == Visibility.Visible) Pastas.Focus(FocusState.Programmatic);
        else if (alvo != null && Leitura.Visibility == Visibility.Visible) Historico.Focus(FocusState.Programmatic);
        else if (PainelLista.Visibility == Visibility.Visible) Lista.Focus(FocusState.Programmatic);
    }

    // O destino do gesto é o item sob o ponteiro. A seleção pode estar em
    // outra linha e o contêiner de uma linha fora de vista pode já ter sido reciclado.
    static ListViewItem? LinhaDoEvento(ListView lista, object origem)
    {
        for (var pai = origem as DependencyObject; pai != null && pai != lista; pai = VisualTreeHelper.GetParent(pai))
            if (pai is ListViewItem item)
                return lista.IndexFromContainer(item) >= 0 ? item : null;
        return null;
    }

    internal bool AbrirMenuDoFoco(DependencyObject origem)
    {
        if (!Ativa) return false;
        for (DependencyObject? pai = origem; pai != null && pai != RaizCorreio; pai = VisualTreeHelper.GetParent(pai))
        {
            switch (pai)
            {
                case ListViewItem { Content: LinhaPastaEmail pasta } linhaPasta:
                    MostrarMenuPasta(linhaPasta, pasta);
                    return true;
                case ListViewItem { Content: LinhaMensagemEmail linha } item:
                    MenuMensagem(item, linha.Alvo, grupo: linha.Conversa);
                    return true;
                case ListViewItem { Content: CartaoVisual visual } cartao:
                    MenuMensagem(cartao, visual.Cartao);
                    return true;
            }
        }
        return false;
    }

    void Teclar(object sender, KeyRoutedEventArgs e)
    {
        if (!Ativa || e.Handled || e.OriginalSource is not DependencyObject origem) return;
        bool nasPastas = false, outraMensagem = false;
        for (DependencyObject? pai = origem; pai != null && pai != RaizCorreio; pai = VisualTreeHelper.GetParent(pai))
        {
            if (pai is TextBox or RichEditBox or PasswordBox or WebView2 or AutoSuggestBox or NumberBox
                or Correio.Composicao.PainelDeEscrita) return;
            if (pai == Lateral) { nasPastas = true; break; }
            if (pai is ListViewItem { Content: CartaoVisual cartao })
                outraMensagem |= Lista.SelectionMode == ListViewSelectionMode.Multiple || cartao.Mensagem.Chave != alvo;
            if (pai is ListViewItem { Content: LinhaMensagemEmail, IsSelected: false }) outraMensagem = true;
        }
        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if ((e.Key == VirtualKey.Application || e.Key == VirtualKey.F10 && shift) && AbrirMenuDoFoco(origem))
        {
            e.Handled = true;
            return;
        }
        // As setas e Tab também chegam a controles de outro cartão ou de uma
        // linha fora da seleção. Delete e Responder precisam de alvo inequívoco.
        bool alvoVisivel = !nasPastas && !outraMensagem;
        Func<Task>? executar = e.Key switch
        {
            VirtualKey.Escape when exibirPastas => AlternarPastasAsync,
            VirtualKey.Escape when operacao != null || carregando => () => { CancelarOperacao(sender,e); return Task.CompletedTask; },
            VirtualKey.Escape when aba != null || paginaAuxiliar > 0 => VoltarAsync,
            VirtualKey.F5 => AtualizarAsync,
            VirtualKey.W when ctrl && aba != null => FecharAbaAtualAsync,
            VirtualKey.Delete when alvoVisivel && Habilitado(ComandosApp.CorreioExcluir) => () => ExecutarAsync(ComandosApp.CorreioExcluir),
            VirtualKey.R when ctrl && alvoVisivel && Habilitado(ComandosApp.CorreioResponder) => () => ExecutarAsync(ComandosApp.CorreioResponder),
            VirtualKey.N when ctrl && Habilitado(ComandosApp.CorreioNovo) => () => ExecutarAsync(ComandosApp.CorreioNovo),
            VirtualKey.Z when ctrl && !nasPastas && Habilitado("correio.desfazer") => () => ExecutarAsync("correio.desfazer"),
            VirtualKey.F when ctrl => () => { buscar(); return Task.CompletedTask; },
            _ => null
        };
        if (executar != null) { e.Handled = true; Fazer(executar); }
    }

    async void Fazer(Func<Task> executar)
    {
        if (!Ativa) return;
        try { await executar(); }
        catch (Exception e) { Falha(e); }
    }

    internal static TextBlock Legenda(string texto, bool titulo = false)
    {
        var campo = new TextBlock { Text = texto, TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources[titulo ? "BodyStrongTextBlockStyle" : "PmvniSecondaryTextStyle"] };
        return campo;
    }

    internal Button Botao(string titulo, string icone, Func<Task> executar, bool simples = false)
    {
        var b = new Button { Content = titulo, HorizontalContentAlignment = HorizontalAlignment.Left };
        if (simples) b.Style = (Style)Resources["BotaoSimples"];
        if (icone.Length > 0) IconeDeAcao.SetGlifo(b, icone);
        AutomationProperties.SetName(b, titulo);
        b.Click += (_, _) => Fazer(executar);
        return b;
    }

    internal MenuFlyoutItem Item(string titulo, string glifo, Func<Task> executar, bool habilitado = true)
    {
        var item = new MenuFlyoutItem { Text = titulo, IsEnabled = habilitado };
        if (glifo != "") item.Icon = new FontIcon { Glyph = glifo, FontSize = 16 };
        item.Click += (_, _) => Fazer(executar);
        return item;
    }

    internal static void MostrarMenu(MenuFlyout menu, FrameworkElement alvo, RightTappedRoutedEventArgs? e = null)
    {
        if (alvo.XamlRoot == null) return;
        if (e == null) menu.ShowAt(alvo);
        else
        {
            e.Handled = true;
            menu.ShowAt(alvo, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = e.GetPosition(alvo) });
        }
    }

    internal async Task<bool> PerguntarAsync(string titulo, UIElement corpo, string aplicar = "Aplicar",
        string fechar = "Cancelar", string glifo = Glifos.Despacho, ContentDialogButton padrao = ContentDialogButton.Close)
    {
        if (!Ativa || XamlRoot == null) return false;
        var d = new ContentDialog { XamlRoot = XamlRoot, Title = titulo, PrimaryButtonText = aplicar,
            CloseButtonText = fechar, DefaultButton = padrao,
            Content = new ScrollViewer { Content = corpo, MaxHeight = Math.Max(145, Math.Min(XamlRoot.Size.Height - 255, 540)),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new(1, 2, 14, 4) } };
        return await dialogos.MostrarAsync(d, glifo) == ContentDialogResult.Primary && Ativa;
    }

    internal Task<bool> ConfirmarAsync(string titulo, string aviso, string botao) =>
        PerguntarAsync(titulo, Legenda(aviso), botao, glifo: Glifos.Alerta);

    internal static StackPanel Campos(params UIElement[] elementos)
    {
        var painel = new StackPanel { Spacing = 10, MaxWidth = 540 };
        foreach (var filho in elementos) painel.Children.Add(filho);
        return painel;
    }

    internal static ComboBox Escolha(string titulo, IEnumerable<object> opcoes, int indice = 0)
    {
        var escolha = new ComboBox { Header = titulo, HorizontalAlignment = HorizontalAlignment.Stretch, MaxWidth = 520 };
        foreach (var item in opcoes) escolha.Items.Add(item);
        if (indice >= 0 && indice < escolha.Items.Count) escolha.SelectedIndex = indice;
        return escolha;
    }
}
