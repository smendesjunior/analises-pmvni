using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

/// <summary>Faixa de opções montada de uma <see cref="DefinicaoFaixa"/> (desenho §9.1): troca inteira com o módulo. Cada aba vira um
/// item do <see cref="SelectorBar"/>; os comandos da aba escolhida viram botões do <see cref="CommandBar"/>. Habilitado e ligado ficam
/// guardados por id e valem também para as abas que não estão à vista. Clicar avisa por <see cref="ComandoInvocado"/>.</summary>
public sealed partial class FaixaDeOpcoes : UserControl
{
    readonly Dictionary<string, bool> habilitado = new(StringComparer.Ordinal);
    readonly Dictionary<string, bool> ligado = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> dicas = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> rotulos = new(StringComparer.Ordinal);
    readonly Dictionary<string, MenuFlyoutItem> itensMenu = new(StringComparer.Ordinal);
    readonly Dictionary<string, AppBarButton> visiveis = new(StringComparer.Ordinal);
    readonly Dictionary<string, AppBarToggleButton> alternaveis = new(StringComparer.Ordinal);
    readonly Dictionary<string, ComandoFaixa> comandos = new(StringComparer.Ordinal);
    readonly HashSet<string> marcados = new(StringComparer.Ordinal);
    DefinicaoFaixa? definicao;
    Button? botaoEmissao;
    Button? primario;
    Button? secundario;
    bool montando;
    int indiceAba;
    bool primarioEmDestaque = true;

    public FaixaDeOpcoes()
    {
        InitializeComponent();
        PainelComandos.Padding = GeometriaDoMotor.RecuoFaixa;
        PainelComandos.CornerRadius = GeometriaDoMotor.RaioPainelComandos;
        CartaoFaixa.CornerRadius = GeometriaDoMotor.RaioFaixa(true);
        SombraFaixa.Margin = GeometriaDoMotor.MargemSombra(CartaoFaixa, SombraFaixa);
        PrepararAtendimento();
        SizeChanged += (_, e) => DimensionarTopo(e.NewSize.Width);
        PrepararMaisComandos(Barra, () => AoAbrirPopup?.Invoke(), () => AoFecharPopup?.Invoke());
    }

    internal event Action? AoAbrirPopup;
    internal event Action? AoFecharPopup;

    internal static void PrepararMaisComandos(CommandBar barra, Action? aoAbrirPopup = null, Action? aoFecharPopup = null)
    {
        GeometriaDoMotor.MedirComandos(barra);
        // O WinUI move o alternador para o menu ainda fechado. A notificação da
        // propriedade do botão pode anteceder a troca e manter a leitura anterior.
        // Releia o conjunto ao fim do layout, mesmo se o botão já saiu da árvore.
        bool pendente = false;
        void SincronizarAlternadores()
        {
            if (pendente) return;
            pendente = barra.DispatcherQueue.TryEnqueue(() =>
            {
                pendente = false;
                if (!barra.IsLoaded) return;
                var compacta = barra.DefaultLabelPosition == CommandBarDefaultLabelPosition.Collapsed;
                foreach (var alternador in barra.PrimaryCommands.OfType<AppBarToggleButton>())
                    DimensionarComando(alternador, compacta);
            });
        }
        barra.DynamicOverflowItemsChanging += (_, _) => SincronizarAlternadores();
        barra.SizeChanged += (_, _) => SincronizarAlternadores();
        void AoAbrir(object? sender, object e) => aoAbrirPopup?.Invoke();
        void AoFechar(object? sender, object e) => aoFecharPopup?.Invoke();
        barra.Loaded += (sender, _) =>
        {
            var presente = (CommandBar)sender;
            if (Descendente(presente, "OverflowPopup") is Microsoft.UI.Xaml.Controls.Primitives.Popup overflow)
            {
                PartesDoMotor.ManterNaJanela(overflow);
                if (aoAbrirPopup is not null) { overflow.Opened -= AoAbrir; overflow.Opened += AoAbrir; }
                if (aoFecharPopup is not null) { overflow.Closed -= AoFechar; overflow.Closed += AoFechar; }
            }
            if (Descendente(presente, "MoreButton") is not Button mais) return;
            PrepararRealceNaBarra(mais);
            mais.Height = MotorInterface.Altura;
            mais.Width = GeometriaDoMotor.LarguraComando;
            mais.CornerRadius = MotorInterface.Raio;
            mais.VerticalAlignment = VerticalAlignment.Center;
            mais.Padding = MotorInterface.SemRecuo;
            mais.HorizontalContentAlignment = HorizontalAlignment.Center;
            mais.VerticalContentAlignment = VerticalAlignment.Center;
            // O botão mantém a área de clique da faixa. O realce das reticências
            // é quadrado e centralizado, independente da largura reservada pelo WinUI.
            if (Descendente(mais, "ContentPresenter") is ContentPresenter fundo)
            {
                var lado = mais.Height - 2 * GeometriaDoMotor.MargemDoRealce.Top;
                fundo.Margin = MotorInterface.SemRecuo;
                fundo.Width = fundo.Height = lado;
                fundo.HorizontalAlignment = HorizontalAlignment.Center;
                fundo.VerticalAlignment = VerticalAlignment.Center;
                fundo.CornerRadius = new(MedidasDaPilula.Raio(lado, lado, mais.CornerRadius.TopLeft));
            }
            if (Descendente(mais, "EllipsisIcon") is FontIcon elipse)
            {
                elipse.Style = (Style)Application.Current.Resources["PmvniIconeAcao"];
                elipse.Glyph = Glifos.MaisOpcoes;
                elipse.Height = elipse.FontSize = Tipografia.Glifo16;
                elipse.VerticalAlignment = VerticalAlignment.Center;
            }
            AutomationProperties.SetName(mais, "Mais comandos");
            Dicas.Aplicar(mais, "Mais comandos", "Mostra os demais comandos da faixa.");
        };
    }

    // Os próprios elementos da página são transferidos uma vez, mantendo eventos, estado,
    // acessibilidade e referências x:Name. Navegar só muda a visibilidade das partes.
    sealed record Partes(Modulo Modulo, Border Titulo, Border Contexto, Border Acoes)
    {
        public void Mostrar(Visibility estado) => Titulo.Visibility = Contexto.Visibility = Acoes.Visibility = estado;
    }
    readonly Dictionary<Grid, Partes> partes = [];
    Grid? topoAtual;
    internal bool TemTitulo => topoAtual is not null;

    // A área das páginas também abriga controles WebView2. Só o cabeçalho
    // acompanha a seleção, sem expor o fundo da página durante a troca.
    internal void AnimarTrocaDeModulo() => Movimento.Faixa(definicao?.SomenteComandos == true ? Barra : TemTitulo ? Identidade : Abas);

    internal void Integrar(Grid origem, Modulo modulo)
    {
        if (origem.Children.Count < 2 || origem.Children[0] is not TextBlock titulo || origem.Children[1] is not TextBlock contexto)
            throw new InvalidOperationException($"Cabeçalho incompleto em {modulo}.");
        var ferramentas = origem.Children.Skip(2).ToArray();
        origem.Children.Clear();
        var acoes = new PainelQuebra { Espaco = 8, EspacoLinhas = 4, CentrarNaLinha = true };
        foreach (var item in ferramentas) acoes.Children.Add(item);
        titulo.TextWrapping = contexto.TextWrapping = TextWrapping.NoWrap;
        titulo.TextTrimming = contexto.TextTrimming = TextTrimming.CharacterEllipsis;
        titulo.FontSize = Tipografia.TituloFaixa;
        titulo.MaxLines = 1;
        contexto.FontSize = modulo == Modulo.Correio ? Tipografia.Corpo : Tipografia.Legenda;
        contexto.VerticalAlignment = VerticalAlignment.Center;
        void Descrever() => ToolTipService.SetToolTip(titulo, string.IsNullOrEmpty(contexto.Text)
            ? titulo.Text : titulo.Text + Environment.NewLine + contexto.Text);
        Descrever();
        titulo.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => Descrever());
        contexto.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => Descrever());
        // Os recipientes controlam apenas a seleção de página. A visibilidade local continua
        // sob controle da própria ferramenta (ex.: pesquisa do e-mail e filtros da planilha).
        static Border IntegrarParte(Grid destino, FrameworkElement elemento)
        {
            var borda = new Border { Child = elemento, Visibility = Visibility.Collapsed };
            destino.Children.Add(borda);
            return borda;
        }
        partes.Add(origem, new(modulo, IntegrarParte(Titulos, titulo),
            IntegrarParte(Contextos, contexto), IntegrarParte(FerramentasPagina, acoes)));
    }

    Action<double>? posicionarBuscaUI;
    internal void IntegrarBuscaUI(Grid origem, StackPanel painel, Grid barra)
    {
        var destino=partes[origem].Contexto;
        var info=(TextBlock)destino.Child;
        destino.Child=null;
        var grupo=new Grid();
        grupo.ColumnDefinitions.Add(new ColumnDefinition());
        grupo.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        Grid.SetColumn(info,1);
        grupo.Children.Add(info);
        destino.Child=grupo;
        bool naFaixa=false;
        posicionarBuscaUI=largura=>{
            var cabe=largura>=1120;
            if (cabe!=naFaixa){

                if (cabe){
                    painel.Children.Remove(barra);
                    barra.Margin=new(0);
                    grupo.Children.Insert(0,barra);
                } else {
                    grupo.Children.Remove(barra);
                    barra.Margin=new(0,0,0,7);
                    painel.Children.Insert(0,barra);
                }
                naFaixa=cabe;

            }
            var detalhe=cabe && largura>=1630;
            info.Visibility=!cabe||detalhe?Visibility.Visible:Visibility.Collapsed;
            info.MaxWidth=detalhe?120:245;
            info.Margin=new(detalhe?12:0,0,0,0);
            grupo.Width=cabe?Math.Clamp(largura-835,620,960):double.NaN;
            if(cabe)Contextos.MaxWidth=grupo.Width;
        };
    }

    internal void ApresentarTopo(Grid? origem)
    {
        if (topoAtual == origem) return;
        if (topoAtual != null) partes[topoAtual].Mostrar(Visibility.Collapsed);
        topoAtual = origem;
        var ativo = origem == null ? null : partes[origem];
        ativo?.Mostrar(Visibility.Visible);
        Identidade.Visibility = ativo == null ? Visibility.Collapsed : Visibility.Visible;
        if (ativo != null) IconePagina.Modulo = ativo.Modulo;
        // Preserve inclusive a última aba do PDF. Módulos com poucas abas admitem mais ações.
        LinhaTopo.LarguraMinimaDoTexto = ativo?.Modulo switch
        {
            Modulo.Pdf => 800,
            Modulo.Correio => 590,
            Modulo.Relatorios when Abas.Items.Count <= 2 => 395,
            Modulo.Relatorios => 625,
            Modulo.Imoveis => 385,
            _ => 485
        };
        LinhaTopo.InvalidateMeasure();
        DimensionarTopo(ActualWidth);
    }

    void DimensionarTopo(double largura)
    {
        DimensionarAtendimento(largura);
        DimensionarIdentidade(largura);
        DimensionarSite(largura);
        // Reserve espaço para o título de 24 DIP mesmo quando as ações passam à linha de baixo.
        Identidade.MaxWidth = Math.Clamp(largura * .42, 115, 315);
        // Só dados que mudam durante o trabalho ocupam a segunda linha. A ajuda fica no título.
        var mostrar = topoAtual != null && partes[topoAtual].Modulo is Modulo.Acompanhamento or Modulo.Pdf or Modulo.Correio;
        Contextos.Visibility = mostrar && largura >= 1060 ? Visibility.Visible : Visibility.Collapsed;
        Contextos.MaxWidth = topoAtual != null && partes[topoAtual].Modulo == Modulo.Correio
            ? Math.Clamp(largura * .28, 260, 460) : Math.Clamp(largura * .16, 140, 330);
        if(topoAtual!=null && partes[topoAtual].Modulo==Modulo.Acompanhamento) posicionarBuscaUI?.Invoke(largura);
    }

    void DimensionarSite(double largura)
    {
        IdentidadeSite.Visibility = definicao?.SomenteComandos == true && largura >= 800 ? Visibility.Visible : Visibility.Collapsed;
        NomeSite.Visibility = largura >= 1100 ? Visibility.Visible : Visibility.Collapsed;
    }

    void DimensionarIdentidade(double largura)
    {
        // Na janela de 600 DIPs o trilho já identifica o módulo. Libere espaço
        // para a última guia sem encurtar os nomes nem reduzir a área de clique.
        bool estreita = largura is > 0 and < 550 && Abas.Items.Count >= 5;
        IconePagina.Visibility = estreita ? Visibility.Collapsed : Visibility.Visible;
        Identidade.ColumnSpacing = estreita ? 5 : 10;
    }

    // O menu compacto da folha usa os mesmos comandos, permissões e recentes da faixa do módulo.
    internal void AbrirMenuDespacho(FrameworkElement ancora, Windows.Foundation.Point posicao)
    {
        if (definicao is not { Modulo: Modulo.Despachos } f) return;
        var menu = PartesDoMotor.CriarMenu();
        void Adicionar(IList<MenuFlyoutItemBase> destino, ComandoFaixa c)
        {
            // O menu compacto é temporário. Não substitua as referências que Habilitar usa na faixa.
            if (c.Tipo != TipoComando.Menu) { destino.Add(CriarItemMenu(c, c, registrarNaFaixa: false)); return; }
            var sub = new MenuFlyoutSubItem { Text = c.Rotulo, IsEnabled = Habilitado(c.Id) };
            Dicas.Aplicar(sub, sub.Text, $"Mostra as opções de {c.Rotulo}.");
            if (c.Itens is { Count: > 0 } filhos)
                foreach (var filho in filhos) Adicionar(sub.Items, filho);
            else
            {
                var recentes = ItensDinamicos?.Invoke(c.Id) ?? [];
                foreach (var (texto, valor, dica) in recentes)
                {
                    var item = new MenuFlyoutItem { Text = texto };
                    Dicas.Aplicar(item, item.Text, dica);
                    item.Click += (_, _) => ItemDinamicoEscolhido?.Invoke(c.Id, valor);
                    sub.Items.Add(item);
                }
                sub.IsEnabled &= recentes.Count > 0;
            }
            destino.Add(sub);
        }
        if (f.Primario is { } primario) Adicionar(menu.Items, primario);
        foreach (var comando in f.Abas[0].Comandos) Adicionar(menu.Items, comando);
        foreach (var aba in f.Abas.Skip(1))
        {
            var sub = new MenuFlyoutSubItem { Text = aba.Nome };
            Dicas.Aplicar(sub, sub.Text, $"Mostra os comandos da aba {aba.Nome}.");
            foreach (var comando in aba.Comandos) Adicionar(sub.Items, comando);
            menu.Items.Add(sub);
        }
        menu.ShowAt(ancora, posicao);
    }

    public event Action<string>? ComandoInvocado;

    void LigarClique(Microsoft.UI.Xaml.Controls.Primitives.ButtonBase botao, string id) =>
        botao.Click += (_, _) => ComandoInvocado?.Invoke(id);

    /// <summary>Os itens de um menu que a definição deixa vazio (ex.: Recentes), pedidos a quem monta a faixa cada vez que o menu abre:
    /// texto, valor (o caminho) e dica. Sem este provedor ou sem itens, o menu mostra "Nenhum item".</summary>
    public Func<string, IReadOnlyList<(string Texto, string Valor, string Dica)>>? ItensDinamicos { get; set; }

    /// <summary>Um item de menu dinâmico foi escolhido: id do menu e valor do item.</summary>
    public event Action<string, string>? ItemDinamicoEscolhido;

    public DefinicaoFaixa? Definicao => definicao;

    public string? AbaAtual => definicao is null || Abas.SelectedItem is not SelectorBarItem i ? null : (string)i.Tag;

    /// <summary>O botão primário (o roteiro confere rótulo, estado e dica).</summary>
    internal Button? BotaoPrimario => primario;

    /// <summary>Rótulos compactos (só ícones) quando a janela é estreita.</summary>
    public bool Compacta
    {
        get => Barra.DefaultLabelPosition == CommandBarDefaultLabelPosition.Collapsed;
        set
        {
            if (value == Compacta) return;
            Barra.DefaultLabelPosition = value ? CommandBarDefaultLabelPosition.Collapsed : CommandBarDefaultLabelPosition.Right;
            foreach (var botao in visiveis.Values) DimensionarComando(botao, value);
            foreach (var botao in alternaveis.Values) DimensionarComando(botao, value);
        }
    }

    // A CommandBar nativa pode ignorar o estilo implícito dos botões dinâmicos.
    // Só o ícone compacto usa largura fixa. O rótulo e o menu medem o próprio texto.
    internal static void DimensionarComando(Control botao, bool compacto)
    {
        // ClearValue voltaria à largura de 68 do estilo nativo ao reabrir a faixa.
        // Ao retornar do menu o modelo nativo pode conservar o rótulo embaixo
        // do ícone. Reaplique o estado do comando, inclusive na troca de largura.
        var soIcone = compacto && botao is ICommandBarElement { IsInOverflow: false };
        var posicao = soIcone ? CommandBarLabelPosition.Collapsed : CommandBarLabelPosition.Default;
        if (botao is AppBarButton comum) comum.LabelPosition = posicao;
        else if (botao is AppBarToggleButton alternador)
        {
            alternador.LabelPosition = posicao;
            Pilulas.IndicarNaFaixa(alternador);
        }
        else return;
        botao.Width = soIcone ? GeometriaDoMotor.LarguraComando : double.NaN;
        if (botao.IsLoaded) ReaplicarPosicao(botao);
    }

    static bool SemRotulo(Control botao) => botao is AppBarButton { LabelPosition: CommandBarLabelPosition.Collapsed }
        or AppBarToggleButton { LabelPosition: CommandBarLabelPosition.Collapsed };

    [ThreadStatic] static HashSet<Control>? posicoesPendentes;

    static void ReaplicarPosicao(Control botao)
    {
        // Loaded, SizeChanged e as trocas de overflow podem pedir o mesmo acerto
        // várias vezes na montagem da faixa. Leia o modelo final uma vez por botão.
        if (posicoesPendentes is { } lote)
        {
            lote.Add(botao);
            return;
        }
        posicoesPendentes = [botao];
        if (!botao.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, AlinharComandosPendentes))
            posicoesPendentes = null;
    }

    static void AlinharComandosPendentes()
    {
        var lote = posicoesPendentes;
        posicoesPendentes = null;
        if (lote is null) return;
        foreach (var botao in lote)
        {
            if (!botao.IsLoaded || botao is ICommandBarElement { IsInOverflow: true }) continue;
            var compacto = SemRotulo(botao);
            VisualStateManager.GoToState(botao, compacto ? "LabelCollapsed" : "LabelOnRight", false);
            // Sem o recuo local o último glifo mantém a margem zero do menu.
            if (Descendente(botao, "ContentViewbox") is FrameworkElement icone)
                icone.Margin = GeometriaDoMotor.MargemIcone(compacto);
            if (Descendente(botao, "ContentRoot") is FrameworkElement { RenderTransform: TranslateTransform ajuste } raiz)
                ajuste.Y = compacto ? 0 : Math.Min(0, (botao.ActualHeight - raiz.ActualHeight) / 2);
        }
    }

    internal static void DimensionarAlternador(AppBarToggleButton botao, CommandBar barra)
    {
        void Ajustar(AppBarToggleButton alvo) => DimensionarComando(alvo,
            barra.DefaultLabelPosition == CommandBarDefaultLabelPosition.Collapsed);
        Ajustar(botao);
        botao.Loaded += (origem, _) => Ajustar((AppBarToggleButton)origem);
    }

    public void Montar(DefinicaoFaixa f, int aba)
    {
        montando = true;
        try
        {
            Baloes.Fechar(this);
            DefinirFaixa(f);
            if (f.SomenteComandos)
            {
                NomeSite.Text = Modulos.Rotulo(f.Modulo);
                IconeSite.Modulo = f.Modulo;
            }
            DimensionarSite(ActualWidth);
            LinhaTopo.Visibility = f.SomenteComandos ? Visibility.Collapsed : Visibility.Visible;
            SombraFaixa.Visibility = f.SomenteComandos ? Visibility.Collapsed : Visibility.Visible;
            CartaoFaixa.Style = (Style)Application.Current.Resources[f.SomenteComandos ? "PmvniFaixaWeb" : "PmvniCartaoFaixa"];
            CartaoFaixa.BorderThickness = MotorInterface.Borda;
            CartaoFaixa.Margin = new Thickness(0, 8, 0, f.SomenteComandos ? 8 : 7);
            if (f.SomenteComandos)
            {
                PainelComandos.BorderThickness = MotorInterface.SemBorda;
                PainelComandos.Background = null;
            }
            else
            {
                PainelComandos.ClearValue(Border.BorderThicknessProperty);
                PainelComandos.ClearValue(Border.BackgroundProperty);
            }
            // A aba carrega apenas nome, dica e indicador. Reutilize os lugares já
            // medidos e escolha explicitamente a aba pedida para o novo módulo.
            // Nos sites a navegação permanece ativa mesmo ao restaurar a antiga aba de Ajuda.
            int quantidade = f.SomenteComandos ? 1 : f.Abas.Count;
            var itens = Abas.Items;
            while (itens.Count > quantidade) itens.RemoveAt(itens.Count - 1);
            for (int i = 0; i < quantidade; i++)
            {
                var nome = f.Abas[i].Nome;
                bool nova = i == itens.Count;
                var item = nova ? new SelectorBarItem() : itens[i];
                if (!nova && item.Text == nome) continue;
                item.Text = nome;
                item.Tag = nome;
                AutomationProperties.SetName(item, nome);
                Dicas.Aplicar(item, nome, $"Mostra os comandos da aba {nome}.");
                if (!nova) continue;
                AjustarIndicador(item);
                itens.Add(item);
            }
            indiceAba = Math.Clamp(aba, 0, quantidade - 1);
            Abas.SelectedItem = itens[indiceAba];
            DimensionarIdentidade(ActualWidth);
            MontarBotoes();
            MontarPrimario();
        }
        finally { montando = false; }
    }

    // As dicas de cada botão e item de menu consultam o catálogo. Indexe uma vez por definição
    // e mantenha a primeira ocorrência quando um comando aparece em mais de uma aba.
    void DefinirFaixa(DefinicaoFaixa f)
    {
        definicao = f;
        comandos.Clear();
        foreach (var comando in Faixas.Comandos(f)) comandos.TryAdd(comando.Id, comando);
    }

    // Conserva a aba aberta, o overflow e o foco quando somente a seleção da mensagem muda.
    internal void AtualizarAbasDoCorreio(DefinicaoFaixa nova)
    {
        if (definicao?.Modulo != Modulo.Correio || ReferenceEquals(definicao, nova)) return;
        string? aba = AbaAtual;
        var anterior = definicao.Abas.FirstOrDefault(a => a.Nome == aba);
        var atual = nova.Abas.FirstOrDefault(a => a.Nome == aba);
        var focado = XamlRoot != null ? FocusManager.GetFocusedElement(XamlRoot) as Control : null;
        string? idFocado = focado?.Tag as string;
        if (definicao.Primario != nova.Primario || definicao.Secundario != nova.Secundario ||
            !definicao.Abas.Select(a => a.Nome).SequenceEqual(nova.Abas.Select(a => a.Nome)))
            Montar(nova, Faixas.IndiceDaAba(nova, aba));
        else
        {
            DefinirFaixa(nova);
            if (atual == null || anterior?.Comandos.SequenceEqual(atual.Comandos) == true) return;
            MontarBotoes();
        }
        if (idFocado != null && visiveis.TryGetValue(idFocado, out var botao) && botao.IsEnabled)
            botao.Focus(FocusState.Programmatic);
        else if (idFocado != null && alternaveis.TryGetValue(idFocado, out var alternador) && alternador.IsEnabled)
            alternador.Focus(FocusState.Programmatic);
    }

    /// <summary>Um só verde à vista: com um fluxo aberto (Novo relatório, Novo despacho) o verde é o botão do fluxo, e o primário da faixa
    /// fica no mesmo lugar com o visual comum. Vale também depois de <see cref="Montar"/>.</summary>
    public void DestacarPrimario(bool sim)
    {
        if (primarioEmDestaque == sim) return;
        primarioEmDestaque = sim;
        if (primario is not null) EstilizarPrimario(primario);
        // 2026-11-28 (UI-04): o "Emitir processo aprovado…" (verde da aba Arquivo de Relatórios) segue a mesma regra; antes ficava verde
        // mesmo com um fluxo aberto.
        if (botaoEmissao is not null) AplicarEstiloDaVaga(botaoEmissao, sim);
    }

    /// <summary>Seleciona a aba padrão quando uma página do mesmo módulo é aberta.</summary>
    internal void EscolherAbaInicial()
    {
        if (definicao is { } f) Abas.SelectedItem = Abas.Items[f.AbaPadrao];
    }

    /// <summary>Escolhe a aba pelo nome (o roteiro usa).</summary>
    public void EscolherAba(string nome)
    {
        var item = Abas.Items.FirstOrDefault(i => (string)i.Tag == nome);
        if (item is not null) Abas.SelectedItem = item;
    }

    // Revela o comando da pesquisa sem invocá-lo, inclusive no menu de uma janela estreita.
    internal string? LocalizarComandoNaAba(string id)
    {
        var aba = definicao?.Abas.FirstOrDefault(a => a.Comandos.Any(c => c.Id == id));
        if (aba is null) return null;
        EscolherAba(aba.Nome);
        Barra.UpdateLayout();
        Control? botao = visiveis.TryGetValue(id, out var comum) ? comum : alternaveis.GetValueOrDefault(id);
        if (botao is ICommandBarElement { IsInOverflow: true }) Barra.IsOpen = true;
        if (botao is { IsEnabled: true }) botao.Focus(FocusState.Keyboard);
        return aba.Nome;
    }

    public void Habilitar(string id, bool sim)
    {
        // Ao montar um botão, seu estado inicial já vem deste mapa.
        if (Habilitado(id) == sim) return;
        habilitado[id] = sim;
        if (primario is not null && definicao?.Primario?.Id == id) primario.IsEnabled = sim;
        if (secundario is not null && definicao?.Secundario?.Id == id) secundario.IsEnabled = sim;
        if (botaoEmissao is not null && id == ComandosApp.EmitirProcessoAprovado) botaoEmissao.IsEnabled = sim;
        if (visiveis.TryGetValue(id, out var b)) b.IsEnabled = sim;
        if (alternaveis.TryGetValue(id, out var t)) t.IsEnabled = sim;
        if (itensMenu.TryGetValue(id, out var i)) i.IsEnabled = sim;
        // O motivo (terceira linha da dica) só aparece com o botão desabilitado.
        AtualizarDicas(id);
    }

    /// <summary>Troca o rótulo do botão (ex.: "Excluir item" ⇄ "Restaurar item"); vale também quando a aba voltar à vista.</summary>
    public void DefinirRotulo(string id, string texto)
    {
        if (rotulos.TryGetValue(id, out var r) && r == texto) return;
        rotulos[id] = texto;
        if (visiveis.TryGetValue(id, out var b))
        {
            b.Label = texto;
            AutomationProperties.SetName(b, texto);
            if (id == ComandosApp.InicioExcluirRestaurar && b.Icon is FontIcon icone)
                icone.Glyph = texto == "Restaurar item" ? Glifos.Restaurar : Glifos.Excluir;
        }
        if (alternaveis.TryGetValue(id, out var t)) { t.Label = texto; AutomationProperties.SetName(t, texto); }
        if (itensMenu.TryGetValue(id, out var item)) { item.Text = texto; AutomationProperties.SetName(item, texto); }
        AtualizarDicas(id);
    }

    /// <summary>O rótulo atual do comando (o da definição, se nunca foi trocado).</summary>
    public string Rotulo(string id) =>
        rotulos.TryGetValue(id, out var r) ? r : comandos.GetValueOrDefault(id)?.Rotulo ?? "";

    /// <summary>Marca (✓) ou desmarca um item de menu (ex.: o tema em uso); vale também quando o menu for montado de novo.</summary>
    public void MarcarItem(string id, bool sim)
    {
        if (sim) marcados.Add(id); else marcados.Remove(id);
        if (itensMenu.TryGetValue(id, out var i) && i is ToggleMenuFlyoutItem opcao) opcao.IsChecked = sim;
    }

    public bool Marcado(string id) => marcados.Contains(id);

    static FontIcon Icone(string glifo) => new()
    {
        Glyph = glifo,
        Style = (Style)Application.Current.Resources["PmvniIconeAcao"],
    };

    internal static string GlifoDoComando(string id, string glifo) => id switch
    {
        ComandosApp.ProcessosAbrirPasta => Glifos.AbrirPasta,
        ComandosApp.FigurasInserirRegiao => Glifos.Recortar,
        ComandosApp.RevisaoComparar => Glifos.Comparar,
        ComandosApp.RevisaoReauditar => Glifos.Reauditar,
        ComandosApp.EmitirProcessoAprovado => Glifos.EmitirProcessoAprovado,
        ComandosApp.DespachosAbrirPdf => Glifos.AbrirEmOutraJanela,
        ComandosApp.DespachosNovo => Glifos.Adicionar,   // 2026-12-02: o "+" dos outros "Novo …"
        _ => glifo,
    };

    static string RotuloDoBotao(ComandoFaixa c) => c.Id switch
    {
        ComandosApp.ArquivoAbrir or ComandosApp.DespachosAbrir => "Abrir…",
        ComandosApp.DespachosAdicionarExigencia => "Adicionar exigência…",
        ComandosApp.ArquivoSalvarComo => "Salvar como…",
        _ => c.Rotulo,
    };

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<MenuFlyout, (string Texto, string Valor, string Dica)[]> opcoesExibidas = new();

    void PreencherMenuDinamico(string menu, MenuFlyout m)
    {
        var itens = ItensDinamicos?.Invoke(menu) ?? [];
        if (opcoesExibidas.TryGetValue(m, out var anteriores) && anteriores.SequenceEqual(itens)) return;
        m.Items.Clear();
        foreach (var (texto, valor, dica) in itens)
        {
            var mi = new MenuFlyoutItem { Text = texto, Tag = valor };
            AutomationProperties.SetName(mi, texto);
            Dicas.Aplicar(mi, new TextoDica(texto, dica));
            mi.Click += (_, _) => ItemDinamicoEscolhido?.Invoke(menu, valor);
            m.Items.Add(mi);
        }
        if (itens.Count == 0)
        {
            var vazio = new MenuFlyoutItem { Text = "Nenhum item", IsEnabled = false };
            AutomationProperties.SetName(vazio, vazio.Text);
            Dicas.Aplicar(vazio, vazio.Text, "Não há opções para mostrar neste menu.");
            m.Items.Add(vazio);
        }
        // Nunca guardar a lista do provedor, que pode ser atualizada no lugar.
        opcoesExibidas.AddOrUpdate(m, itens.ToArray());
    }

    public bool Ligado(string id) => ligado.TryGetValue(id, out var l) && l;

    public bool Habilitado(string id) => !habilitado.TryGetValue(id, out var h) || h;

    public void Ligar(string id, bool sim)
    {
        ligado[id] = sim;
        if (alternaveis.TryGetValue(id, out var t)) t.IsChecked = sim;
        if (id == ComandosApp.InicioOriginal && visiveis.TryGetValue(id, out var original)) IndicarOriginal(original, sim);
    }

    /// <summary>O texto dinâmico do comando (ex.: por que ele está desabilitado). A dica mostra sempre nome, atalho e a descrição de
    /// <see cref="DicasComandos"/>; este texto entra como terceira linha enquanto o botão está desabilitado.</summary>
    public void DefinirDica(string id, string texto)
    {
        if (dicas.TryGetValue(id, out var d) && d == texto) return;
        dicas[id] = texto;
        AtualizarDicas(id);
    }

    public string Dica(string id) => dicas.TryGetValue(id, out var d) ? d : "";

    /// <summary>A dica do comando no formato do app: o nome à vista (o texto completo), o atalho do módulo, a descrição e, com o
    /// botão desabilitado, o motivo guardado por <see cref="DefinirDica"/>.</summary>
    internal TextoDica TextoDaDica(string id, string? nome = null)
    {
        var c = comandos.GetValueOrDefault(id);
        nome ??= rotulos.TryGetValue(id, out var r) ? r : c?.TextoCompleto ?? id;
        var motivo = Habilitado(id) ? null : Dica(id) is { Length: > 0 } detalhe ? detalhe : "Indisponível no contexto atual.";
        return DicasComandos.DoComando(id, nome, definicao?.Modulo ?? Modulo.Relatorios, motivo);
    }

    /// <summary>Refaz a dica do comando onde ele está à vista (primário, botão da aba, item de menu).</summary>
    void AtualizarDicas(string id)
    {
        if (primario is not null && definicao?.Primario?.Id == id) Dicas.Aplicar(primario, TextoDaDica(id));
        if (secundario is not null && definicao?.Secundario?.Id == id) Dicas.Aplicar(secundario, TextoDaDica(id));
        if (botaoEmissao is not null && id == ComandosApp.EmitirProcessoAprovado) Dicas.Aplicar(botaoEmissao, TextoDaDica(id));
        if (visiveis.TryGetValue(id, out var b)) Dicas.Aplicar(b, TextoDaDica(id));
        if (alternaveis.TryGetValue(id, out var t)) Dicas.Aplicar(t, TextoDaDica(id));
        if (itensMenu.TryGetValue(id, out var i)) Dicas.Aplicar(i, TextoDaDica(id, i.Text));
    }

    void AoMudarAba(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (montando || definicao is null) return;
        var anterior = indiceAba;
        indiceAba = sender.SelectedItem is { } aba ? sender.Items.IndexOf(aba) : -1;
        MontarBotoes();
        if (indiceAba >= 0 && indiceAba != anterior) Movimento.Aba(Barra, indiceAba - anterior);
    }

    (DefinicaoFaixa? Faixa, AbaFaixa? Aba) comandosMontados;

    void MontarBotoes()
    {
        // A CommandBar pode reter o botão durante a transição. Solte o alvo antes de remover os comandos.
        Baloes.Fechar(this);
        ExibirAtendimento();
        var aba = definicao != null && AbaAtual is { } nome ? definicao.Abas.First(a => a.Nome == nome) : null;
        var exibir = definicao != null && aba != null &&
            (definicao.Primario != null || aba.Comandos.Count > 0 || definicao.AcoesDaPagina);
        var estavaVisivel = PainelComandos.Visibility == Visibility.Visible;
        if (exibir != estavaVisivel)
        {
            PainelComandos.Visibility = exibir ? Visibility.Visible : Visibility.Collapsed;
        }
        CartaoFaixa.CornerRadius = definicao?.SomenteComandos == true
            ? MotorInterface.RaioCartao : GeometriaDoMotor.RaioFaixa(exibir);
        if(Vidro.Pronto)CartaoFaixa.CornerRadius=new(Vidro.N("RaioFaixa",17));
        // A página inicial de Ajustes não usa a barra. Preserve no máximo a última
        // aba já medida, dentro do painel recolhido, sem remover e reinserir controles.
        if (!exibir && definicao?.Modulo == Modulo.Ajustes)
        {
            Barra.IsOpen = false;
            return;
        }
        if (!estavaVisivel && aba != null && ReferenceEquals(comandosMontados.Faixa, definicao) &&
            ReferenceEquals(comandosMontados.Aba, aba))
        {
            // Estados e rótulos continuaram recebendo atualizações. As dicas
            // dependem também do catálogo do módulo que acaba de voltar.
            foreach (var id in visiveis.Keys) AtualizarDicas(id);
            foreach (var id in alternaveis.Keys) AtualizarDicas(id);
            foreach (var id in itensMenu.Keys) AtualizarDicas(id);
            return;
        }
        comandosMontados = (definicao, aba);
        botaoEmissao = null;
        Barra.PrimaryCommands.Clear();
        Barra.SecondaryCommands.Clear();
        visiveis.Clear();
        alternaveis.Clear();
        itensMenu.Clear();
        // Os itens do menu do primário (Novo despacho ▾) ficam valendo em qualquer aba: Habilitar e DefinirDica os acham por id.
        foreach (var (id, mi) in itensDoPrimario) itensMenu[id] = mi;
        if (aba is null) return;
        string? grupoAnterior = null;
        foreach (var c in aba.Comandos.OrderBy(c => AcaoPerigosa(c.Id)))
        {
            if (grupoAnterior != null && c.Grupo != null && grupoAnterior != c.Grupo)
                Barra.PrimaryCommands.Add(new AppBarSeparator());
            var botao = Botao(c);
            if (c.Grupo != null && botao is FrameworkElement elemento)
                AutomationProperties.SetItemType(elemento, c.Grupo);
            Barra.PrimaryCommands.Add(botao);
            grupoAnterior = c.Grupo;
        }
        if (definicao is { SomenteComandos: true } faixa)
            foreach (var extra in faixa.Abas.Skip(1))
                foreach (var comando in extra.Comandos)
                    Barra.SecondaryCommands.Add(Botao(comando));
    }

    static bool AcaoPerigosa(string id) => id is ComandosApp.InicioExcluirRestaurar or ComandosApp.FigurasExcluir or ComandosApp.AcompanhamentoExcluir;

    readonly List<(string Id, MenuFlyoutItem Item)> itensDoPrimario = [];

    /// <summary>O botão primário do módulo (à esquerda dos comandos, em todas as abas): Button, ou DropDownButton com os itens do
    /// menu (Novo despacho ▾). Habilitado, dica e rótulo guardados por id valem para ele como para os da barra.</summary>
    /// <summary>Correções 2026-11-15: o traço da aba selecionada ocupa a largura do texto (o modelo do WinUI tem um traço de 4 px que a
    /// seleção estica 4 vezes, ScaleX = 4, a partir do centro): a largura do traço passa a ser 1/4 da largura do texto da aba.</summary>
    internal static void AjustarIndicador(SelectorBarItem aba)
    {
        aba.Loaded += static (sender, _) => PilulaNaLarguraDoTexto((SelectorBarItem)sender);
        aba.SizeChanged += static (sender, _) => PilulaNaLarguraDoTexto((SelectorBarItem)sender);
    }

    static void PilulaNaLarguraDoTexto(SelectorBarItem aba)
    {
        if (Descendente(aba, "PART_SelectionVisual") is not FrameworkElement pilula || Descendente(aba, "PART_TextVisual") is not FrameworkElement texto) return;
        if (texto.ActualWidth <= 0) return;
        // Só com diferença visível (2026-11-16): frações de pixel ao mudar de monitor não realimentam o layout.
        var nova = Math.Max(4, Math.Round(texto.ActualWidth / 4));
        if (double.IsNaN(pilula.Width) || Math.Abs(pilula.Width - nova) >= 1) pilula.Width = nova;
    }

    static DependencyObject? Descendente(DependencyObject raiz, string nome)
    {
        // O namescope do modelo já indexa os elementos. Evite projetar em C# cada
        // filho intermediário ao alinhar abas e botões, inclusive os do overflow.
        if (VisualTreeHelper.GetChildrenCount(raiz) > 0 &&
            VisualTreeHelper.GetChild(raiz, 0) is FrameworkElement modelo &&
            modelo.FindName(nome) is FrameworkElement parte) return parte;
        return Percorrer(raiz);

        DependencyObject? Percorrer(DependencyObject pai)
        {
            int total = VisualTreeHelper.GetChildrenCount(pai);
            for (int i = 0; i < total; i++)
            {
                var filho = VisualTreeHelper.GetChild(pai, i);
                if (filho is FrameworkElement e && e.Name == nome) return e;
                if (Percorrer(filho) is { } achado) return achado;
            }
            return null;
        }
    }
    void MontarPrimario()
    {
        // Só sai o registro que ainda aponta para o item do primário antigo: o mesmo id pode já ser de um item do menu da aba
        // (Novo despacho ▾ na Página Inicial de Processos/Relatórios depois de passar por Despachos), que precisa continuar recebendo Habilitar e dica.
        foreach (var (id, mi) in itensDoPrimario)
            if (itensMenu.TryGetValue(id, out var atual) && ReferenceEquals(atual, mi)) itensMenu.Remove(id);
        itensDoPrimario.Clear();
        primario = secundario = null;
        VagaSecundario.Content = null;
        VagaSecundario.Visibility = Visibility.Collapsed;
        VagaPrimario.Content = null;
        if (definicao?.Primario is not { } c) { VagaPrimario.Visibility = Visibility.Collapsed; return; }
        VagaPrimario.Visibility = Visibility.Visible;
        primario = BotaoDaVaga(c, destaque: true);
        VagaPrimario.Content = RelevoUI.Envolver(primario,()=>primarioEmDestaque && definicao?.DestaquePrimario!=false);
        if (definicao.Secundario is { } s2)
        {
            secundario = BotaoDaVaga(s2, destaque: false);
            VagaSecundario.Visibility = Visibility.Visible;
            VagaSecundario.Content = secundario;
        }

    }

    Button BotaoDaVaga(ComandoFaixa c, bool destaque)
    {
        var rotulo = rotulos.TryGetValue(c.Id, out var r) ? r : RotuloDoBotao(c);
        var conteudo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        conteudo.Children.Add(Icone(GlifoDoComando(c.Id, c.Glifo)));
        // 12 px no próprio TextBlock: o estilo implícito de TextBlock fixa 14 e não herda o FontSize do botão.
        conteudo.Children.Add(new TextBlock { Text = rotulo, Style = (Style)Application.Current.Resources["PmvniRotuloFaixa"] });
        Button b;
        if (c.Tipo == TipoComando.Menu && c.Itens is { Count: > 0 } itens)
        {
            var menu = PartesDoMotor.CriarMenu(Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft);
            menu.Opened += (_, _) => AoAbrirPopup?.Invoke();
            menu.Closed += (_, _) => AoFecharPopup?.Invoke();
            foreach (var i in itens)
            {
                var mi = CriarItemMenu(c, i);
                menu.Items.Add(mi);
                itensDoPrimario.Add((i.Id, mi));
            }
            b = new DropDownButton { Content = conteudo, Flyout = menu };
        }
        else
        {
            b = new Button { Content = conteudo };
            b.Click += (_, _) => ComandoInvocado?.Invoke(c.Id);
        }
        b.Tag = c.Id;
        Brilho.SetAtivo(b, false);
        if (destaque && ReferenceEquals(c, definicao?.Primario)) EstilizarPrimario(b);
        else AplicarEstiloDaVaga(b, destaque);
        // Rótulo de 12 px, o mesmo dos AppBarButton com rótulo à direita: todos os comandos da faixa com o mesmo tamanho de texto.
        b.FontSize = (double)Application.Current.Resources["PmvniTamanhoRotuloFaixa"];
        b.MinHeight = b.Height = MotorInterface.Altura;
        b.Padding = MotorInterface.RecuoFaixa;
        b.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioFaixa"];
        b.VerticalAlignment = VerticalAlignment.Center;
        b.VerticalContentAlignment = VerticalAlignment.Center;
        b.IsEnabled = Habilitado(c.Id);
        AutomationProperties.SetName(b, c.Descricao ?? c.Rotulo);
        Dicas.Aplicar(b, TextoDaDica(c.Id));
        return b;
    }

    /// <summary>Um botão que a página põe na faixa (na <c>VagaExtra</c>) com a forma e o visual comum dos comandos dela: 32 px, recuo 10,
    /// raio da faixa, texto de 12 px e ícone à esquerda.</summary>
    internal static void ComoComandoDaFaixa(Button b, bool destaque = false)
    {
        AplicarEstiloDaVaga(b, destaque);
        b.ContentTemplate = (DataTemplate)Application.Current.Resources["PmvniRotuloComIconeFaixa"];
        b.MinHeight = b.Height = MotorInterface.Altura;
        b.Padding = MotorInterface.RecuoFaixa;
        b.CornerRadius = (CornerRadius)Application.Current.Resources["PmvniRaioFaixa"];
        b.VerticalAlignment = VerticalAlignment.Center;
        b.VerticalContentAlignment = VerticalAlignment.Center;
    }

    /// <summary>O primário fica verde se o módulo o destaca e nenhum fluxo está aberto; senão, o visual comum da faixa.</summary>
    void EstilizarPrimario(Button b) => AplicarEstiloDaVaga(b, primarioEmDestaque && definicao?.DestaquePrimario != false);

    /// <summary>Verde (destaque) ou o visual comum dos comandos da faixa. O tamanho, o raio e o recuo são valores locais do botão
    /// (<see cref="BotaoDaVaga"/>), então trocar o estilo não mexe na forma nem no alinhamento.</summary>
    static void AplicarEstiloDaVaga(Button b, bool destaque)
    {
        var chave = b is DropDownButton
            ? destaque ? "PmvniFaixaMenuPrimarioStyle" : "PmvniFaixaMenuComumStyle"
            : destaque ? "PmvniBotaoPrimarioStyle" : "PmvniComandoFaixa";
        b.Style = (Style)Application.Current.Resources[chave];
    }

    /// <summary>O atalho do comando no módulo da faixa (o mapa do leitor na Legislação, auditoria M1).</summary>
    string? AtalhoLegivel(string id) =>
        Atalhos.Tecla(id, definicao?.Modulo ?? Modulo.Relatorios) is { } tecla ? Atalhos.Legivel(tecla) : null;

    MenuFlyoutItem CriarItemMenu(ComandoFaixa pai, ComandoFaixa comando, bool registrarNaFaixa = true)
    {
        var escolha = pai.Id is ComandosApp.ExibirTema or ComandosApp.DespachosFiltro or ComandosApp.DespachosAgrupar
            or ComandosApp.DespachosOrdenar or ComandosApp.ProcessosOrdenar or ComandosApp.LegislacaoEscopo;
        MenuFlyoutItem item = escolha
            ? new ToggleMenuFlyoutItem { IsChecked = Marcado(comando.Id) }
            : new MenuFlyoutItem();
        item.Text = rotulos.GetValueOrDefault(comando.Id, comando.Rotulo);
        item.Tag = comando.Id;
        item.IsEnabled = Habilitado(comando.Id);
        if (comando.Glifo.Length > 0) item.Icon = Icone(GlifoDoComando(comando.Id, comando.Glifo));
        if (AtalhoLegivel(comando.Id) is { } atalho) item.KeyboardAcceleratorTextOverride = atalho;
        AutomationProperties.SetName(item, item.Text);
        Dicas.Aplicar(item, TextoDaDica(comando.Id, item.Text));
        item.Click += (_, _) =>
        {
            // A escolha é atualizada pelo módulo quando ele aceita o comando.
            if (item is ToggleMenuFlyoutItem opcao) opcao.IsChecked = Marcado(comando.Id);
            ComandoInvocado?.Invoke(comando.Id);
        };
        if (registrarNaFaixa) itensMenu[comando.Id] = item;
        return item;
    }

    static void IndicarOriginal(AppBarButton botao, bool ativo)
    {
        // O visto sinaliza a seleção atual, assim como nos menus de opções.
        if (botao.Icon is FontIcon icone) Movimento.TrocarGlifo(icone, ativo ? Glifos.Marca : Glifos.Original);
        AutomationProperties.SetItemStatus(botao, ativo ? "Exibindo o original" : "Exibindo a revisão");
    }

    static void PrepararRealceNaBarra(Control botao)
    {
        Movimento.SetAmpliarAoApontar(botao, true);
        Movimento.SetPressao(botao, true);
    }

    internal static void AlinharRotulo(Control controle)
    {
        PrepararRealceNaBarra(controle);
        controle.Loaded += static (origem, _) =>
        {
            var botao = (Control)origem;
            // Em LabelOnRight o modelo pode medir 42 DIPs dentro de um comando de 32.
            // Centraliza só o conteúdo excedente. O fundo e a área clicável continuam no botão.
            if (Descendente(botao, "ContentRoot") is FrameworkElement raiz)
            {
                var ajuste = new Microsoft.UI.Xaml.Media.TranslateTransform();
                raiz.RenderTransform = ajuste;
                void Centralizar() => ajuste.Y = SemRotulo(botao)
                    ? 0 : Math.Min(0, (botao.ActualHeight - raiz.ActualHeight) / 2);
                void AoRedimensionar(object sender, SizeChangedEventArgs args) => Centralizar();
                void AoDescarregar(object sender, RoutedEventArgs args)
                {
                    raiz.SizeChanged -= AoRedimensionar;
                    botao.SizeChanged -= AoRedimensionar;
                    botao.Unloaded -= AoDescarregar;
                }
                raiz.SizeChanged += AoRedimensionar;
                botao.SizeChanged += AoRedimensionar;
                botao.Unloaded += AoDescarregar;
                Centralizar();
            }
            if (Descendente(botao, "TextLabel") is TextBlock texto)
            {
                texto.FontSize = (double)Application.Current.Resources["PmvniTamanhoRotuloFaixa"];
                var margem = GeometriaDoMotor.MargemRotulo;
                texto.RenderTransform = new TranslateTransform { Y = (margem.Bottom - margem.Top) / 2 };
            }
        };
    }

    partial void PrepararEtiquetasEmail(AppBarButton botao);

    ICommandBarElement Botao(ComandoFaixa c)
    {
        if (c.Id == ComandosApp.EmitirProcessoAprovado)
        {
            botaoEmissao = BotaoDaVaga(c, destaque: primarioEmDestaque);
            PrepararRealceNaBarra(botaoEmissao);
            botaoEmissao.Margin = GeometriaDoMotor.MargemDoRealce;
            return new AppBarElementContainer { Content = botaoEmissao, Tag = c.Id,
                VerticalContentAlignment = VerticalAlignment.Center, IsTabStop = false };
        }
        var icone = Icone(GlifoDoComando(c.Id, c.Glifo));
        if (c.Id == ComandosApp.InicioExcluirRestaurar && rotulos.TryGetValue(c.Id, out var acao) && acao == "Restaurar item")
            icone.Glyph = Glifos.Restaurar;
        var rotulo = rotulos.TryGetValue(c.Id, out var r) ? r : RotuloDoBotao(c);
        var atalho = AtalhoLegivel(c.Id);
        var dica = TextoDaDica(c.Id);
        // O nome acessível é o texto completo (o rótulo pode ter sido encurtado para caber na faixa).
        var nome = rotulos.ContainsKey(c.Id) ? rotulo : c.Descricao ?? c.Rotulo;
        if (c.Tipo == TipoComando.Alternar && c.Id != ComandosApp.InicioOriginal)
        {
            var t = new AppBarToggleButton { Label = rotulo, Icon = icone, Tag = c.Id, IsEnabled = Habilitado(c.Id), IsChecked = ligado.TryGetValue(c.Id, out var l) && l, Height = MotorInterface.Altura, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(t, nome);
            if (atalho is not null) t.KeyboardAcceleratorTextOverride = atalho;
            t.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
            Pilulas.EstilizarNaFaixa(t);
            DimensionarAlternador(t, Barra);
            AlinharRotulo(t);
            Dicas.Aplicar(t, dica);
            LigarClique(t, c.Id);
            alternaveis[c.Id] = t;
            return t;
        }
        // 3.2.2: 32 px de altura, a mesma dos botões do início da faixa: o hover de todos os comandos tem o mesmo tamanho.
        var b = new AppBarButton { Label = rotulo, Icon = icone, Tag = c.Id, IsEnabled = Habilitado(c.Id), Height = MotorInterface.Altura, VerticalAlignment = VerticalAlignment.Center };
        PartesDoMotor.ComandoDaFaixa(b);
        DimensionarComando(b, Compacta);
        b.RegisterPropertyChangedCallback(AppBarButton.IsInOverflowProperty,
            (alvo, _) => DimensionarComando((AppBarButton)alvo, Compacta));
        AlinharRotulo(b);
        b.Loaded += static (origem, _) => ReaplicarPosicao((AppBarButton)origem);
        if (atalho is not null) b.KeyboardAcceleratorTextOverride = atalho;
        // A dica automática do atalho (só "Ctrl+O") não pode tomar o lugar da dica do app, que já traz o atalho no título.
        b.KeyboardAcceleratorPlacementMode = Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;
        AutomationProperties.SetName(b, nome);
        Dicas.Aplicar(b, dica);
        if (c.Tipo == TipoComando.Menu && c.Itens is { } itens)
        {
            var menu = PartesDoMotor.CriarMenu();
            menu.Opened += (_, _) => AoAbrirPopup?.Invoke();
            menu.Closed += (_, _) => AoFecharPopup?.Invoke();
            if (itens.Count == 0)
            {
                // O botão precisa de um item para abrir. Não percorrer históricos,
                // processos ou figuras para cada troca de aba sem abrir o menu.
                menu.Items.Add(new MenuFlyoutItem { Text = "Nenhum item", IsEnabled = false });
                menu.Opening += (_, _) => PreencherMenuDinamico(c.Id, menu);
            }
            foreach (var i in itens) menu.Items.Add(CriarItemMenu(c, i));
            b.Flyout = menu;
        }
        else LigarClique(b, c.Id);
        if (c.Id == ComandosApp.InicioOriginal) IndicarOriginal(b, Ligado(c.Id));
        visiveis[c.Id] = b;
        if (c.Id == "correio.etiquetas") PrepararEtiquetasEmail(b);
        return b;
    }
}
