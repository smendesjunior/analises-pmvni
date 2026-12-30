using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Pmvni.App;

/// <summary>Um balão reutilizável por janela. O conteúdo nunca captura o ponteiro ou o foco.</summary>
internal sealed class Baloes
{
    static readonly ConditionalWeakTable<UIElement, Baloes> janelas = new();
    readonly Popup popup = new() { IsHitTestVisible = false, ShouldConstrainToRootBounds = true, IsLightDismissEnabled = false };
    readonly Popup popupFlutuante = new() { IsHitTestVisible = false, ShouldConstrainToRootBounds = false, IsLightDismissEnabled = false };
    readonly DispatcherTimer espera = new() { Interval = TimeSpan.FromMilliseconds(450) };
    readonly FlyoutPresenter cartao = (FlyoutPresenter)((DataTemplate)Application.Current.Resources["PmvniBalao"]).LoadContent();
    FrameworkElement? alvo;
    object? dicaNativa;
    Microsoft.UI.Xaml.Data.Binding? vinculoDaDica;
    TextoDica? dicaPendente;
    bool porTeclado;
    bool usandoFlutuante;
    nint janelaDona;
    nint hwndFlutuante;
    HashSet<nint>? visiveisAntesDeAbrir;
    Func<bool>? camadaNativaAtiva;
    Action? aoAbrirFlutuante;

    Popup PopupAtivo => usandoFlutuante ? popupFlutuante : popup;

    Baloes()
    {
        espera.Tick += (_, _) => Exibir();
        cartao.Margin = new Thickness(8);
        popupFlutuante.Opened += (_, _) => PrepararJanelaFlutuante();
    }

    internal static void ConfigurarCamadaNativa(Window janela, Func<bool> ativa, Action aoAbrir)
    {
        if (janela.Content is not UIElement raiz) return;
        var b = janelas.GetValue(raiz, _ => new Baloes());
        b.janelaDona = WinRT.Interop.WindowNative.GetWindowHandle(janela);
        b.camadaNativaAtiva = ativa;
        b.aoAbrirFlutuante = aoAbrir;
    }

    internal static bool EhBotao(FrameworkElement elemento) =>
        elemento is ButtonBase or SplitButton or ToggleSwitch or MenuFlyoutItemBase or SelectorBarItem or NavigationViewItem or CabecalhoMovel;

    internal static void Instalar(Window janela)
    {
        var raiz = (FrameworkElement)janela.Content;
        Acompanhar(raiz);
        janela.Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) Fechar(raiz);
        };
        raiz.SizeChanged += (_, _) => Fechar(raiz);
    }

    // PointerEntered e a delegação da janela usam a mesma espera cancelável por alvo.
    internal static void Preparar(FrameworkElement botao)
    {
        botao.PointerEntered += static (sender, e) =>
        {
            if (PodeMostrar(e)) Abrir((FrameworkElement)sender, teclado: false);
        };
    }

    // Delegação para controles criados pelos modelos do WinUI, listas virtualizadas e botões sem dica explícita.
    internal static void Acompanhar(FrameworkElement area)
    {
        // Uma área da janela sobrevive à página que estava sob o ponteiro.
        WeakReference<object>? origem = null;
        area.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler((_, e) =>
        {
            if (!PodeMostrar(e)) return;
            var atual = e.OriginalSource;
            if (origem != null && origem.TryGetTarget(out var antes) && ReferenceEquals(antes, atual)) return;
            if (origem == null) origem = new(atual);
            else origem.SetTarget(atual);
            if (Encontrar(atual) is { } botao) Abrir(botao, teclado: false);
            else FecharAoRolar(area);
        }), true);
        area.PointerExited += (_, _) => { origem = null; FecharAoRolar(area); };
        area.Unloaded += (_, _) => { origem = null; Fechar(area); };
        area.GotFocus += (_, e) =>
        {
            if (Encontrar(e.OriginalSource) is { FocusState: FocusState.Keyboard } botao) Abrir(botao, teclado: true);
        };
        area.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => CancelarClique(area)), true);
        area.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, _) => Fechar(area)), true);
        area.AddHandler(UIElement.PointerWheelChangedEvent, new PointerEventHandler((_, _) => FecharAoRolar(area)), true);
        area.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Escape or VirtualKey.Enter or VirtualKey.Space) Fechar(area);
        };
    }

    static bool PodeMostrar(PointerRoutedEventArgs e) =>
        e.Pointer is { PointerDeviceType: not PointerDeviceType.Touch, IsInContact: false };

    static FrameworkElement? Encontrar(object origem)
    {
        for (DependencyObject? o = origem as UIElement; o is not null; o = VisualTreeHelper.GetParent(o))
        {
            if (o is FrameworkElement elemento && (EhBotao(elemento) ||
                ToolTipService.GetToolTip(elemento) is string { Length: > 0 } or ToolTip { Tag: TextoDica })) return elemento;
            if (o is ScrollViewer or ListViewItem) break;
        }
        return null;
    }

    internal static TextoDica? Conteudo(FrameworkElement botao)
    {
        var nome = Dicas.NomeDe(botao)?.Trim() ?? "";
        var dica = Dicas.De(botao);
        if (dica is not null)
        {
            // O rótulo de um mesmo botão pode mudar, por exemplo de "Expandir" para "Recolher".
            if (nome.Length > 0 && Dicas.GetDescricao(botao) == dica.Descricao)
                dica = dica with { Titulo = DicasComandos.Titulo(nome, Dicas.GetAtalho(botao)) };
            if (dica.Titulo.Length > 0 && dica.Descricao.Length > 0) return dica;
        }
        var texto = Dicas.Texto(botao).Trim();
        if (nome.Length == 0) nome = texto;
        if (nome.Length == 0) return null;
        var descricao = texto.Length > 0 && texto != nome ? texto : AutomationProperties.GetHelpText(botao);
        if (string.IsNullOrWhiteSpace(descricao) || descricao == nome)
            descricao = DescricoesDeBotoes.Para(nome) ?? botao switch
            {
                RadioButton => "Seleciona esta opção no grupo.",
                CheckBox or ToggleSwitch => "Ativa ou desativa esta opção.",
                ToggleButton { Name: "ExpanderHeader" } => "Mostra ou recolhe as opções desta seção.",
                SelectorBarItem => $"Mostra o conteúdo da aba {nome}.",
                NavigationViewItem => $"Mostra as opções de {nome}.",
                DropDownButton or MenuFlyoutSubItem => $"Abre o menu de {nome}.",
                _ => null,
            };
        if (string.IsNullOrWhiteSpace(descricao)) return null;
        return DicasComandos.Livre(nome, descricao, AutomationProperties.GetAcceleratorKey(botao));
    }

    static void Abrir(FrameworkElement botao, bool teclado)
    {
        if (!botao.IsLoaded || botao.XamlRoot?.Content is not { } raiz) return;
        var baloes = janelas.GetValue(raiz, _ => new Baloes());
        // O WinUI abre a próxima coluna do menu no mesmo espaço da dica lateral.
        // Cancele também a dica pendente do item anterior, inclusive ao navegar por teclado.
        if (botao is MenuFlyoutSubItem)
        {
            baloes.Ocultar();
            return;
        }
        if (baloes.alvo == botao)
        {
            if (teclado && !baloes.porTeclado)
            {
                baloes.porTeclado = true;
                if (baloes.espera.IsEnabled) baloes.Exibir();
            }
            return;
        }
        baloes.Ocultar();
        baloes.Agendar(botao, teclado);
    }

    void Agendar(FrameworkElement botao, bool teclado)
    {
        if(botao is AnelDoMonitor || botao.Tag is "DicaDaTrilhaUI")return;
        // Só antecipar a leitura quando é preciso retirar a dica nativa. Nos demais
        // botões, passar pela faixa não percorre rótulos nem monta descrições.
        if (ToolTipService.GetToolTip(botao) is { } nativa)
        {
            // Dicas de texto (prévias, pastas, datas) usavam um HWND separado
            // sem acesso ao fundo. Mostre-as no mesmo cartão dos comandos.
            var dica = EhBotao(botao) || nativa is ToolTip ? Conteudo(botao) : null;
            if (dica is null && nativa is string texto && !string.IsNullOrWhiteSpace(texto))
                dica = new TextoDica("", texto);
            if (dica is null) return;
            dicaNativa = nativa;
            dicaPendente = dica;
            vinculoDaDica = botao.GetBindingExpression(ToolTipService.ToolTipProperty)?.ParentBinding;
            botao.DataContextChanged += AoReciclar;
            ToolTipService.SetToolTip(botao, null);
        }
        alvo = botao;
        porTeclado = teclado;
        botao.PointerExited += AoSair;
        botao.LostFocus += AoPerderFoco;
        botao.Unloaded += AoPerderFoco;
        if (teclado) Exibir();
        else espera.Start();
    }

    void Exibir()
    {
        espera.Stop();
        if (alvo is not { IsLoaded: true, Visibility: Visibility.Visible, XamlRoot: { } raiz } botao ||
            raiz.Content is not FrameworkElement { IsLoaded: true } conteudo ||
            !janelas.TryGetValue(conteudo, out var atual) || atual != this ||
            botao.ActualWidth <= 0 || botao.ActualHeight <= 0)
        {
            Ocultar();
            return;
        }
        // Uma aba pode ser recolhida durante a espera sem descarregar todos os seus controles.
        for (var pai = VisualTreeHelper.GetParent(botao); pai is not null; pai = VisualTreeHelper.GetParent(pai))
            if (pai is UIElement { Visibility: Visibility.Collapsed }) { Ocultar(); return; }
        // A dica nativa pode conter a única descrição do botão. Ela foi retirada durante a espera.
        var dica = dicaPendente ?? Conteudo(botao);
        if (dica is null) { Ocultar(); return; }
        var lateral = botao is MenuFlyoutItemBase || NoTrilho(botao) is not null;
        if (cartao.RequestedTheme != botao.ActualTheme) cartao.RequestedTheme = botao.ActualTheme;
        var titulo = (TextBlock)cartao.FindName("Titulo");
        titulo.Text = dica.Titulo;
        titulo.Visibility = dica.Titulo.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var descricao = (TextBlock)cartao.FindName("Descricao");
        descricao.Style = (Style)Application.Current.Resources[dica.Titulo.Length == 0
            ? "PmvniTextoLegenda" : "PmvniSecondaryTextStyle"];
        descricao.Text = dica.Descricao;
        var motivo = (TextBlock)cartao.FindName("Motivo");
        motivo.Text = dica.Motivo ?? "";
        motivo.Visibility = motivo.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Não criar uma janela nativa sobre os controles vizinhos. Só abrir quando houver um
        // lado livre na própria janela, inclusive em escalas maiores e em menus estreitos.
        var janela = raiz.Size;
        cartao.MaxWidth=Math.Min(300,Math.Max(1,janela.Width-24));
        cartao.Measure(new Windows.Foundation.Size(janela.Width, double.PositiveInfinity));
        var tam = cartao.DesiredSize;
        var caixa = botao.TransformToVisual(conteudo).TransformBounds(
            new Windows.Foundation.Rect(0, 0, botao.ActualWidth, botao.ActualHeight));
        var direita = janela.Width - caixa.Right >= tam.Width;
        var esquerda = caixa.Left >= tam.Width;
        var abaixo = janela.Height - caixa.Bottom >= tam.Height;
        var acima = caixa.Top >= tam.Height;
        if (tam.Height > janela.Height || tam.Width > janela.Width || caixa.Right <= 0 || caixa.Bottom <= 0 ||
            caixa.Left >= janela.Width || caixa.Top >= janela.Height || !(direita || esquerda || abaixo || acima))
        {
            Ocultar();
            return;
        }
        // O WinUI remove e reinsere o filho ao atribuir Child, até quando é o mesmo cartão.
        // Preserve a associação durante a transição de saída da dica anterior.
        if (alvo != botao) return;
        if (!botao.IsLoaded || botao.XamlRoot != raiz) { Ocultar(); return; }
        var flutuante = camadaNativaAtiva?.Invoke() == true && janelaDona != 0;
        usandoFlutuante = flutuante;
        var ativo = PopupAtivo;
        var outro = flutuante ? popup : popupFlutuante;
        if (outro.IsOpen) outro.IsOpen = false;
        if (outro.PlacementTarget is not null) outro.PlacementTarget = null;
        if (outro.Child is not null) outro.Child = null;
        if (ativo.XamlRoot != raiz) ativo.XamlRoot = raiz;
        ativo.Child ??= cartao;
        var deLado=(lateral && (direita || esquerda)) || !(abaixo || acima);
        var x=deLado ? (direita?caixa.Right:caixa.Left-tam.Width) : caixa.Left+(caixa.Width-tam.Width)/2;
        var y=deLado ? caixa.Top+(caixa.Height-tam.Height)/2 : (abaixo?caixa.Bottom:caixa.Top-tam.Height);
        ativo.PlacementTarget=null;
        ativo.HorizontalOffset=Math.Clamp(x,0,Math.Max(0,janela.Width-tam.Width));
        ativo.VerticalOffset=Math.Clamp(y,0,Math.Max(0,janela.Height-tam.Height));
        if (flutuante && (hwndFlutuante == 0 || !BalaoWin.IsWindow(hwndFlutuante)))
            visiveisAntesDeAbrir = BalaoWin.VisiveisDaThread(janelaDona);
        ativo.IsOpen = true;
        Movimento.AnimarSuperficieMenu(cartao);
        if (flutuante)
        {
            PrepararJanelaFlutuante();
            botao.DispatcherQueue?.TryEnqueue(PrepararJanelaFlutuante);
        }
    }

    void PrepararJanelaFlutuante()
    {
        if (!popupFlutuante.IsOpen || janelaDona == 0) return;
        if (hwndFlutuante == 0 || !BalaoWin.IsWindow(hwndFlutuante) || !BalaoWin.IsWindowVisible(hwndFlutuante))
        {
            hwndFlutuante = 0;
            var agora = BalaoWin.VisiveisDaThread(janelaDona);
            if (visiveisAntesDeAbrir is { } antes)
            {
                foreach (var h in agora)
                {
                    if (!antes.Contains(h)) { hwndFlutuante = h; break; }
                }
            }
            else if (agora.Count == 1)
                foreach (var h in agora) hwndFlutuante = h;
        }
        if (hwndFlutuante != 0 && BalaoWin.IsWindow(hwndFlutuante))
        {
            visiveisAntesDeAbrir = null;
            const int gwlExStyle = -20;
            const int wsExTransparent = 0x00000020;
            const int wsExNoActivate = 0x08000000;
            int estilo = BalaoWin.GetWindowLong(hwndFlutuante, gwlExStyle);
            if ((estilo & (wsExTransparent | wsExNoActivate)) != (wsExTransparent | wsExNoActivate))
                BalaoWin.SetWindowLong(hwndFlutuante, gwlExStyle, estilo | wsExTransparent | wsExNoActivate);
        }
        aoAbrirFlutuante?.Invoke();
    }

    static Trilho? NoTrilho(FrameworkElement botao)
    {
        for (DependencyObject? o = botao; o is not null; o = VisualTreeHelper.GetParent(o))
            if (o is Trilho trilho) return trilho;
        return null;
    }

    void AoSair(object sender, PointerRoutedEventArgs e) => Ocultar();
    void AoReciclar(FrameworkElement sender, DataContextChangedEventArgs e) => Ocultar();
    void AoPerderFoco(object sender, RoutedEventArgs e) => Ocultar();

    void Ocultar()
    {
        if (alvo is not { } botao) return;
        espera.Stop();
        dicaPendente = null;
        alvo = null;
        botao.PointerExited -= AoSair;
        botao.LostFocus -= AoPerderFoco;
        botao.Unloaded -= AoPerderFoco;
        // Na passagem rápida só havia uma espera. Não reposicionar nem fechar
        // janelas que não chegaram a ser apresentadas.
        var ativo = PopupAtivo;
        if (ativo.IsOpen) ativo.IsOpen = false;
        if (ativo.PlacementTarget is not null) ativo.PlacementTarget = null;
        visiveisAntesDeAbrir = null;
        usandoFlutuante = false;
        if (dicaNativa is not null)
        {
            botao.DataContextChanged -= AoReciclar;
            // Uma linha virtualizada pode representar outra mensagem na próxima
            // entrada. Restaure o vínculo da prévia, nunca uma cópia do texto antigo.
            if (ToolTipService.GetToolTip(botao) is null)
            {
                if (vinculoDaDica is not null) botao.SetBinding(ToolTipService.ToolTipProperty, vinculoDaDica);
                else ToolTipService.SetToolTip(botao, dicaNativa);
            }
            vinculoDaDica = null;
            dicaNativa = null;
        }
    }

    static void CancelarClique(FrameworkElement area)
    {
        if (area.XamlRoot?.Content is not { } raiz || !janelas.TryGetValue(raiz, out var b)) return;
        // Mantém o alvo até PointerExited para não reabrir ao mover do ícone ao texto durante o clique.
        // Não consumir o evento nem tocar no foco ou na captura do botão.
        b.espera.Stop();
        if (b.PopupAtivo.IsOpen) b.PopupAtivo.IsOpen = false;
        b.porTeclado = false;
    }

    static async Task AguardarAlvoDoTesteAsync(FrameworkElement botao)
    {
        for (var i = 0; i < 60 && (!botao.IsLoaded || botao.ActualWidth <= 0 || botao.ActualHeight <= 0); i++)
            await Task.Delay(25);
        if (!botao.IsLoaded || botao.ActualWidth <= 0 || botao.ActualHeight <= 0)
            throw new InvalidOperationException("O botão do teste de balões não foi exibido.");
    }

    // O cenário simula a entrada, sem mover o ponteiro do usuário. Uma saída real da janela ou a
    // desativação da janela anterior podem cancelar essa entrada enquanto o dispatcher está livre.
    // Valide o timer e execute o mesmo callback do Tick no turno da própria entrada simulada.
    void ConferirAgendamento(FrameworkElement botao, bool exibir)
    {
        Ocultar();
        Abrir(botao, teclado: false);
        if (alvo != botao || !espera.IsEnabled || espera.Interval != TimeSpan.FromMilliseconds(450) || popup.IsOpen)
            throw new InvalidOperationException("Dica de ponteiro sem a espera prevista.");
        if (!exibir) return;
        Exibir();
        var ativo = PopupAtivo;
        if (espera.IsEnabled || !ativo.IsOpen || ativo.Child != cartao || alvo != botao)
            throw new InvalidOperationException($"Dica ausente ou em outro alvo ({botao.Tag}). Botão carregado: {botao.IsLoaded}, " +
                $"espera ativa: {espera.IsEnabled}, alvo mantido: {alvo == botao}, aberta: {ativo.IsOpen}, " +
                $"visibilidade: {botao.Visibility}, posição: {botao.TransformToVisual(botao.XamlRoot.Content).TransformPoint(default)}, " +
                $"tamanho: {botao.ActualWidth}x{botao.ActualHeight}, dica: {Conteudo(botao)?.Titulo}.");
    }

    internal static async Task ConferirSobreCamadaNativaAsync(FrameworkElement botao, nint janelaNativa, Func<nint, nint, bool> estaAcima)
    {
        await AguardarAlvoDoTesteAsync(botao);
        var raiz = botao.XamlRoot.Content;
        var b = janelas.GetValue(raiz, _ => new Baloes());
        try
        {
            b.Ocultar();
            Abrir(botao, teclado: true);
            for (var i = 0; i < 20 && (b.hwndFlutuante == 0 || !BalaoWin.IsWindowVisible(b.hwndFlutuante)); i++)
                await Task.Delay(20);
            b.PrepararJanelaFlutuante();
            if (!b.usandoFlutuante || !b.popupFlutuante.IsOpen || b.popupFlutuante.ShouldConstrainToRootBounds)
                throw new InvalidOperationException("A dica sobre o E-mail não abriu em janela flutuante.");
            if (b.hwndFlutuante == 0 || !BalaoWin.IsWindowVisible(b.hwndFlutuante))
                throw new InvalidOperationException("O HWND flutuante da dica sobre o E-mail não foi encontrado.");
            const int wsExTransparent = 0x00000020;
            if ((BalaoWin.GetWindowLong(b.hwndFlutuante, -20) & wsExTransparent) == 0)
                throw new InvalidOperationException("A dica flutuante sobre o E-mail não está transparente a cliques.");
            if (!estaAcima(b.hwndFlutuante, janelaNativa))
                throw new InvalidOperationException("A dica flutuante ficou atrás da janela embutida do E-mail.");
        }
        finally { b.Ocultar(); }
    }

    internal static async Task ConferirAsync(Button botao)
    {
        await AguardarAlvoDoTesteAsync(botao);
        var raiz = botao.XamlRoot.Content;
        var b = janelas.GetValue(raiz, _ => new Baloes());
        try
        {
            b.ConferirAgendamento(botao, exibir: false);
            CancelarClique(botao);
            Abrir(botao, teclado: false);
            if (b.espera.IsEnabled || b.popup.IsOpen) throw new InvalidOperationException("Dica reabriu durante o clique.");
            b.ConferirAgendamento(botao, exibir: true);
            if (b.popup.IsHitTestVisible || b.cartao.IsHitTestVisible || b.popup.IsLightDismissEnabled)
                throw new InvalidOperationException("A dica do trilho interceptou o ponteiro ou ativou o fechamento por clique externo.");
            var centro = botao.TransformToVisual(raiz).TransformPoint(
                new Windows.Foundation.Point(botao.ActualWidth / 2, botao.ActualHeight / 2));
            if (!VisualTreeHelper.FindElementsInHostCoordinates(centro, raiz).Contains(botao))
                throw new InvalidOperationException("O botão não recebe o ponteiro com a dica aberta.");
            CancelarClique(botao);
            if (b.popup.IsOpen) throw new InvalidOperationException("Dica continuou aberta após o clique.");
            b.Ocultar();
            Abrir(botao, teclado: true);
            if (!b.popup.IsOpen || b.espera.IsEnabled) throw new InvalidOperationException("A ajuda por teclado não foi imediata.");
        }
        finally { b.Ocultar(); }
    }

    internal static void ConferirSubmenu(MenuFlyoutSubItem item)
    {
        if (!item.IsLoaded) throw new InvalidOperationException("O submenu não está visível.");
        var b = janelas.GetValue(item.XamlRoot.Content, _ => new Baloes());
        foreach (bool teclado in new[] { false, true })
        {
            Abrir(item, teclado);
            if (b.espera.IsEnabled || b.PopupAtivo.IsOpen || b.alvo != null)
                throw new InvalidOperationException("Balão sobreposto ao submenu " + item.Text);
        }
    }

    internal static async Task ConferirTrocaDeAbaAsync(FaixaDeOpcoes faixa)
    {
        var anterior = faixa.Definicao;
        var aba = faixa.AbaAtual;
        var b = janelas.GetValue(faixa.XamlRoot.Content, _ => new Baloes());
        try
        {
            faixa.Montar(Faixas.Para(Modulo.Relatorios), 0);
            var barra = (CommandBar)faixa.FindName("Barra");
            foreach (var exibir in new[] { false, true })
            {
                faixa.EscolherAba("Arquivo");
                // O comando anterior ainda pode ter tamanho válido, fora da
                // janela. Aguarde a posição do novo comando antes de apontar.
                faixa.UpdateLayout();
                await Task.Delay(75);
                var botao = barra.PrimaryCommands.OfType<AppBarButton>().Single(e => Equals(e.Tag, ComandosApp.ArquivoImportar));
                await AguardarAlvoDoTesteAsync(botao);
                for (var pai = VisualTreeHelper.GetParent(botao); pai is not null; pai = VisualTreeHelper.GetParent(pai))
                    if (pai is FrameworkElement { Visibility: Visibility.Collapsed } parte)
                        throw new InvalidOperationException($"O comando da aba Arquivo permaneceu em {parte.GetType().Name} oculto ({parte.Name}).");
                b.ConferirAgendamento(botao, exibir);
                faixa.EscolherAbaInicial();
                // O CommandBar mantém elementos carregados durante a animação mesmo após removê-los.
                // O alvo deve ser solto na troca, antes de Unloaded ou do próximo ciclo do timer.
                if (barra.PrimaryCommands.Contains(botao) || b.alvo == botao || b.popup.PlacementTarget == botao ||
                    (b.alvo is null && (b.popup.IsOpen || b.espera.IsEnabled)))
                    throw new InvalidOperationException($"Dica presa ao botão de Arquivo. Aba {faixa.AbaAtual}, comando {barra.PrimaryCommands.Contains(botao)}, alvo {b.alvo == botao}, posicionamento {b.popup.PlacementTarget == botao}, aberta {b.popup.IsOpen}.");
            }
        }
        finally
        {
            b.Ocultar();
            if (anterior is not null) faixa.Montar(anterior, Faixas.IndiceDaAba(anterior, aba));
        }
    }

    // A dica de teclado do próprio controle não recebe foco nem intercepta cliques.
    // Qualquer outra sobreposição, inclusive um menu junto com a dica, bloqueia a leitura.
    internal static bool LeituraSemSobreposicao(XamlRoot raiz, object? permitirDicaDe)
    {
        var abertos = VisualTreeHelper.GetOpenPopupsForXamlRoot(raiz);
        if (abertos.Count == 0) return true;
        return abertos.Count == 1 && permitirDicaDe is Button botao &&
            janelas.TryGetValue(raiz.Content, out var b) && b.porTeclado && b.alvo == botao &&
            abertos[0] == b.PopupAtivo && !b.PopupAtivo.IsHitTestVisible &&
            !b.PopupAtivo.IsLightDismissEnabled && !b.cartao.IsHitTestVisible;
    }

    internal static void Fechar(FrameworkElement area)
    {
        if (area.XamlRoot?.Content is { } raiz && janelas.TryGetValue(raiz, out var baloes)) baloes.Ocultar();
    }

    internal static void FecharAoRolar(FrameworkElement area)
    {
        if (area.XamlRoot?.Content is { } raiz && janelas.TryGetValue(raiz, out var baloes) && !baloes.porTeclado)
            baloes.Ocultar();
    }

    static class BalaoWin
    {
        delegate bool Enumerador(nint h, nint estado);
        [DllImport("kernel32")] static extern uint GetCurrentThreadId();
        [DllImport("user32")] static extern bool EnumThreadWindows(uint threadId, Enumerador callback, nint estado);
        [DllImport("user32")] internal static extern bool IsWindow(nint h);
        [DllImport("user32")] internal static extern bool IsWindowVisible(nint h);
        [DllImport("user32")] static extern nint GetWindow(nint h, uint cmd);
        [DllImport("user32")] internal static extern int GetWindowLong(nint h, int n);
        [DllImport("user32")] internal static extern int SetWindowLong(nint h, int n, int v);

        internal static HashSet<nint> VisiveisDaThread(nint dona)
        {
            var conjunto = new HashSet<nint>();
            EnumThreadWindows(GetCurrentThreadId(), (h, _) =>
            {
                if (h == dona || !IsWindowVisible(h)) return true;
                var atual = h;
                for (var i = 0; i < 4; i++)
                {
                    atual = GetWindow(atual, 4); // GW_OWNER
                    if (atual == 0) break;
                    if (atual == dona) { conjunto.Add(h); break; }
                }
                return true;
            }, 0);
            return conjunto;
        }
    }
}
