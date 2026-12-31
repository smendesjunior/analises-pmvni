using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Uma linha da seção Valores da janela do índice (docs/esbocos-janela/2-indice.png): caixas de número com a unidade dentro,
/// menus de operador e de comparação (nenhum símbolo é digitado), o resultado da conta só leitura e o chip do veredito com menu, a
/// etiqueta "Manual" e a caixa do motivo. Digitar não aplica: cada mudança reescreve o texto do campo (<see cref="ContaEditavel"/>,
/// <see cref="LimiteEditavel"/>, <see cref="VereditoDaLinha.TrocarValor"/>) e o entrega em <see cref="AoDigitar"/>; só o ✓ (ou Enter)
/// valida, pela rota da edição de sempre. Quem decide o que é pendente é a janela (<see cref="EdicoesPendentes"/>).</summary>
public sealed partial class LinhaDeConta : UserControl
{
    /// <summary>Calculo: a ÷ b = resultado. Projeto: o valor declarado e o chip. Limite: menu ≥/≤, o limite e o chip. Resultado (janela do
    /// ambiente): o vão total só leitura, "≥" e o chip do veredito (nenhum número a digitar; o ✓ aplica a escolha de veredito).</summary>
    public enum Tipo { Calculo, Projeto, Limite, Resultado }

    static Style Estilo(string chave) => (Style)Application.Current.Resources[chave];
    static Brush Pincel(string chave) => (Brush)Application.Current.Resources[chave];

    /// <summary>Uma caixa de número com a unidade em cinza dentro, à direita. O texto posto pela janela não conta como digitação.</summary>
    public sealed class CaixaDeValor
    {
        public TextBox Caixa { get; }
        public Grid Raiz { get; }
        readonly TextBlock unidade;
        bool trocando;
        public event Action? Digitado;

        public CaixaDeValor(string nome, double largura)
        {
            Caixa = new TextBox { Width = largura, TextAlignment = TextAlignment.Right, IsSpellCheckEnabled = false, InputScope = Escopo() };
            AutomationProperties.SetName(Caixa, nome);
            unidade = new TextBlock { Style = Estilo("PmvniSecondaryTextStyle"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0), IsHitTestVisible = false };
            Raiz = new Grid { Width = largura, VerticalAlignment = VerticalAlignment.Center };
            Raiz.Children.Add(Caixa);
            Raiz.Children.Add(unidade);
            Caixa.TextChanging += (_, _) =>
            {
                if (!trocando && !Caixa.IsReadOnly) Digitado?.Invoke();
            };
        }

        static InputScope Escopo()
        {
            var e = new InputScope();
            e.Names.Add(new InputScopeName(InputScopeNameValue.Number));
            return e;
        }

        public void DefinirUnidade(string u)
        {
            unidade.Text = u;
            Caixa.Padding = MotorInterface.RecuoUnidade(u.Length);
        }

        public void Trocar(string texto)
        {
            if (Caixa.Text == texto) return;
            trocando = true;
            try { Caixa.Text = texto; }
            finally { trocando = false; }
        }

        public (decimal Valor, int Casas)? Ler() => RecalculoLinha.LerNumero(Caixa.Text.Trim());
    }

    public string Campo { get; }
    public Tipo Modo { get; }
    public CheckBox? Visivel { get; }
    public Button Validar { get; }
    public Button Restaurar { get; }
    /// <summary>A caixa do primeiro número (o dividendo no cálculo; o valor no projeto e no limite).</summary>
    public CaixaDeValor CaixaA { get; }
    /// <summary>A caixa do divisor (só no cálculo).</summary>
    public CaixaDeValor? CaixaB { get; }
    public DropDownButton? MenuDoOperador { get; }
    public DropDownButton? MenuDaComparacao { get; }
    public DropDownButton? Chip { get; }
    public TextBox? Motivo { get; }

    readonly Border marcaPendente, marcaAlterado;
    readonly TextBlock textoChip;
    readonly FontIcon? iconeChip;
    readonly Border? etiquetaManual;
    readonly Border? chipResultado;
    readonly TextBlock? textoVezesCem;
    readonly TextBlock? textoTotal;
    readonly Border? chipTotal;
    readonly string unidadeDoResultado, unidadeDoPrimeiro;
    string gravado = "";
    readonly bool editavel;
    bool legivel = true;
    ContaEditavel? conta;
    OperadorConta operador;
    SentidoDoLimite sentido;
    string unidadeDoValor = "";
    Veredito vereditoAtual = Veredito.Automatico;
    string? motivoTrocado;

    /// <summary>Um número ou um menu mudou: campo e o texto do campo reescrito.</summary>
    public event Action<string, string>? AoDigitar;
    /// <summary>Um número da linha deixou de se ler (caixa vazia ou com letras): campo. O ✓ e o Enter ficam desligados.</summary>
    public event Action<string>? AoFicarIlegivel;
    /// <summary>✓ ou Enter: campo.</summary>
    public event Func<string, Task>? AoValidar;
    /// <summary>Uma escolha no menu do chip do veredito.</summary>
    public event Func<Veredito, Task>? AoEscolherVeredito;
    /// <summary>O motivo mudou por digitação.</summary>
    public event Action<string>? AoDigitarMotivo;
    public event Func<string, bool, Task>? AoMudarVisibilidade;
    public event Func<string, Task>? AoRestaurar;

    /// <param name="soDivisao">O menu do operador só oferece ÷ (o mínimo do ambiente é sempre piso ÷ fração).</param>
    /// <param name="unidadeDoResultado">A unidade mostrada no resultado só leitura quando não é porcentagem ("m²" no mínimo).</param>
    /// <param name="unidadeDoPrimeiro">A unidade mostrada no primeiro número quando o texto não a escreve ("m²" no piso).</param>
    public LinhaDeConta(string campo, Tipo modo, string rotulo, string orientacao, bool editavel, bool podeOcultar, bool soDivisao = false,
        string unidadeDoResultado = "", string unidadeDoPrimeiro = "")
    {
        Campo = campo;
        Modo = modo;
        this.editavel = editavel;
        this.unidadeDoResultado = unidadeDoResultado;
        this.unidadeDoPrimeiro = unidadeDoPrimeiro;

        var grade = new Grid { ColumnSpacing = 12 };
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });

        if (podeOcultar)
        {
            Visivel = new CheckBox { MinWidth = 0, Padding = MotorInterface.SemRecuo, VerticalAlignment = VerticalAlignment.Top, IsEnabled = editavel };
            AutomationProperties.SetName(Visivel, "Mostrar " + rotulo + " no relatório");
            Dicas.Aplicar(Visivel, "Aparece no relatório", "Desmarcado, este valor sai do relatório; dá para desfazer.");
            Visivel.Click += async (_, _) => { if (AoMudarVisibilidade is { } f) await f(Campo, Visivel.IsChecked == true); };
            grade.Children.Add(Visivel);
        }

        var meio = new StackPanel { Spacing = 6 };
        var cabecalho = new PainelQuebra { Espaco = 8, EspacoLinhas = 4, CentrarNaLinha = true, MinHeight = 20 };
        cabecalho.Children.Add(new TextBlock { Text = rotulo, Style = Estilo("PmvniJanelaRotulo") });
        marcaPendente = new Border { Style = Estilo("PmvniJanelaMarcaPendente"), Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "Não validado", Style = Estilo("PmvniPainelMarcaTexto") } };
        marcaAlterado = new Border { Style = Estilo("PmvniPainelMarca"), Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "Alterado", Style = Estilo("PmvniPainelMarcaTexto") } };
        cabecalho.Children.Add(marcaPendente);
        cabecalho.Children.Add(marcaAlterado);
        Restaurar = CartoesDePainel.BotaoPequeno(Glifos.Restaurar, "Restaurar", "Restaurar " + rotulo, "Volta este valor ao original recebido.");
        Restaurar.Visibility = Visibility.Collapsed;
        Restaurar.Click += async (_, _) => { if (AoRestaurar is { } f) await f(Campo); };
        cabecalho.Children.Add(Restaurar);
        GradeDoCampo.Montar(grade, cabecalho, 1, meio);

        // 5.2.1: números, menus e chips quebram para a linha de baixo quando a janela é estreita (nada é cortado); o texto do chip quebra.
        var valores = new PainelQuebra { Espaco = 8, EspacoLinhas = 8, CentrarNaLinha = true };
        textoChip = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        switch (modo)
        {
            case Tipo.Calculo:
            {
                CaixaA = new CaixaDeValor("Primeiro número da conta", 130);
                CaixaB = new CaixaDeValor("Segundo número da conta", 130);
                MenuDoOperador = Menu("Operador da conta", "Escolhe a operação entre os dois números.", soDivisao
                    ? [("÷", "dividido por", () => MudarOperador(OperadorConta.Divisao))]
                    : [("÷", "dividido por", () => MudarOperador(OperadorConta.Divisao)), ("×", "vezes", () => MudarOperador(OperadorConta.Multiplicacao))]);
                valores.Children.Add(CaixaA.Raiz);
                valores.Children.Add(MenuDoOperador);
                valores.Children.Add(CaixaB.Raiz);
                var resultado = new PainelQuebra { Espaco = 8, EspacoLinhas = 8, CentrarNaLinha = true };
                textoVezesCem = new TextBlock { Text = "× 100", VerticalAlignment = VerticalAlignment.Center };
                resultado.Children.Add(textoVezesCem);
                resultado.Children.Add(new TextBlock { Text = "=", VerticalAlignment = VerticalAlignment.Center });
                var conteudo = ConteudoDoChip(new FontIcon { Glyph = Glifos.Calculadora, Style = Estilo("PmvniIconeAcaoSucesso") }, textoChip, null);
                chipResultado = new Border { Background = Pincel("SystemFillColorSuccessBackgroundBrush"), BorderBrush = Pincel("CardStrokeColorDefaultBrush"),
                    BorderThickness = MotorInterface.Borda, CornerRadius = MotorInterface.RaioCampo, Padding = new Thickness(10, 5, 10, 6), MinHeight = MotorInterface.Altura, Child = conteudo,
                    VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(chipResultado, "Resultado calculado");
                ToolTipService.SetToolTip(chipResultado, "Valor calculado: só leitura.");
                resultado.Children.Add(chipResultado);
                meio.Children.Add(valores);
                meio.Children.Add(resultado);
                break;
            }
            case Tipo.Projeto:
                CaixaA = new CaixaDeValor("Valor no projeto", 120);
                valores.Children.Add(CaixaA.Raiz);
                (Chip, iconeChip, etiquetaManual) = ChipDoVeredito(textoChip);
                valores.Children.Add(Chip);
                meio.Children.Add(valores);
                break;
            case Tipo.Resultado:
            {
                // Nenhum número a digitar: a caixa existe só para a API comum (não entra na tela).
                CaixaA = new CaixaDeValor("Vão total", 100);
                textoTotal = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                var total = ConteudoDoChip(new FontIcon { Glyph = Glifos.Calculadora, Style = Estilo("PmvniIconeAcaoSucesso") }, textoTotal, null);
                chipTotal = new Border { Background = Pincel("SystemFillColorSuccessBackgroundBrush"), BorderBrush = Pincel("CardStrokeColorDefaultBrush"),
                    BorderThickness = MotorInterface.Borda, CornerRadius = MotorInterface.RaioCampo, Padding = new Thickness(10, 5, 10, 6), MinHeight = MotorInterface.Altura, Child = total,
                    VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(chipTotal, "Vão total calculado");
                ToolTipService.SetToolTip(chipTotal, "Valor calculado: só leitura.");
                valores.Children.Add(chipTotal);
                valores.Children.Add(new TextBlock { Text = "≥", VerticalAlignment = VerticalAlignment.Center });
                (Chip, iconeChip, etiquetaManual) = ChipDoVeredito(textoChip);
                valores.Children.Add(Chip);
                meio.Children.Add(valores);
                break;
            }
            default:
                CaixaA = new CaixaDeValor("Limite da zona", 110);
                MenuDaComparacao = Menu("Comparação do limite", "Escolhe se o limite é um mínimo ou um máximo.",
                    [("≥", "no mínimo (maior ou igual)", () => MudarSentido(SentidoDoLimite.NoMinimo)),
                     ("≤", "no máximo (menor ou igual)", () => MudarSentido(SentidoDoLimite.NoMaximo))]);
                valores.Children.Add(MenuDaComparacao);
                valores.Children.Add(CaixaA.Raiz);
                (Chip, iconeChip, etiquetaManual) = ChipDoVeredito(textoChip);
                valores.Children.Add(Chip);
                meio.Children.Add(valores);
                break;
        }
        foreach (var caixa in new[] { CaixaA, CaixaB })
        {
            if (caixa is null) continue;
            caixa.Caixa.IsReadOnly = !editavel;
            caixa.Digitado += Recompor;
            caixa.Caixa.KeyDown += async (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await ValidarAgoraAsync(); }
                else if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; Descartar(); }
            };
        }

        if (Chip is not null)
        {
            Motivo = new TextBox { PlaceholderText = "Motivo da decisão (obrigatório)", TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, IsReadOnly = !editavel };
            AutomationProperties.SetName(Motivo, "Motivo do veredito mudado à mão");
            Motivo.TextChanging += (_, _) =>
            {
                if (motivoTrocado is not null && Motivo.Text == motivoTrocado) { motivoTrocado = null; return; }
                motivoTrocado = null;
                AoDigitarMotivo?.Invoke(Motivo.Text);
            };
            Motivo.KeyDown += async (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await ValidarAgoraAsync(); }
            };
            meio.Children.Add(Motivo);
        }
        if (MenuDoOperador is not null) MenuDoOperador.IsEnabled = editavel;
        if (MenuDaComparacao is not null) MenuDaComparacao.IsEnabled = editavel;
        if (Chip is not null) Chip.IsEnabled = editavel;

        meio.Children.Add(LinhaDeCampo.Orientacao(orientacao));
        grade.Children.Add(meio);

        Validar = new Button { Style = Estilo("PmvniJanelaBotaoIcone"),
            Content = new FontIcon { Glyph = Glifos.Validar, Style = Estilo("PmvniIconeAcao") }, IsEnabled = editavel };
        AutomationProperties.SetName(Validar, "Validar " + rotulo);
        Dicas.Aplicar(Validar, "Validar", "Aplica o valor ao relatório (também com Enter); a conta se refaz sozinha.");
        Validar.Click += async (_, _) => await ValidarAgoraAsync();
        Grid.SetColumn(Validar, 2);
        grade.Children.Add(Validar);
        Content = new Border { Style = Estilo("PmvniJanelaLinha"), Child = grade };
    }

    /// <summary>O conteúdo de um chip: o ícone, o texto (que quebra quando a janela é estreita) e, se houver, a etiqueta do fim.</summary>
    internal static Grid ConteudoDoChip(FrameworkElement icone, TextBlock texto, FrameworkElement? fim)
    {
        var g = new Grid { ColumnSpacing = 8 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        icone.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(icone);
        Grid.SetColumn(texto, 1);
        g.Children.Add(texto);
        if (fim is not null)
        {
            Grid.SetColumn(fim, 2);
            g.Children.Add(fim);
        }
        return g;
    }

    static DropDownButton Menu(string nome, string descricao, (string Simbolo, string Texto, Action Acao)[] opcoes)
    {
        var menu = PartesDoMotor.CriarMenu(FlyoutPlacementMode.BottomEdgeAlignedLeft);
        foreach (var (simbolo, texto, acao) in opcoes)
        {
            var item = new ToggleMenuFlyoutItem { Text = simbolo + "   " + texto, Tag = simbolo };
            Dicas.Aplicar(item, item.Text, descricao);
            item.Click += (_, _) => acao();
            menu.Items.Add(item);
        }
        var b = new DropDownButton { Content = opcoes[0].Simbolo, Flyout = menu, MinWidth = 56, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(b, nome);
        Dicas.Aplicar(b, nome, descricao);
        return b;
    }

    static void MarcarNoMenu(DropDownButton b, string simbolo)
    {
        b.Content = simbolo;
        foreach (var i in ((MenuFlyout)b.Flyout).Items.OfType<ToggleMenuFlyoutItem>()) i.IsChecked = (string)i.Tag == simbolo;
    }

    (DropDownButton, FontIcon, Border) ChipDoVeredito(TextBlock texto)
    {
        var icone = new FontIcon { Glyph = Glifos.Marca, Style = Estilo("PmvniIconeAcao") };
        var manual = new Border { BorderBrush = Pincel("SystemFillColorSuccessBrush"), BorderThickness = MotorInterface.Borda, CornerRadius = MotorInterface.RaioDetalhe,
            Padding = new Thickness(6, 0, 6, 1), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "Manual", Style = Estilo("PmvniPainelMarcaTexto") } };
        var conteudo = ConteudoDoChip(icone, texto, manual);
        var menu = PartesDoMotor.CriarMenu(FlyoutPlacementMode.BottomEdgeAlignedLeft);
        foreach (var v in VereditoDaLinha.Opcoes)
        {
            var item = new ToggleMenuFlyoutItem { Text = VereditoDaLinha.RotuloDoMenu(v), Tag = v,
                Icon = new FontIcon { Glyph = v switch { Veredito.Aceitar => Glifos.Marca, Veredito.Divergente => Glifos.Avisos, Veredito.NaoAtende => Glifos.Fechar, _ => Glifos.Calculadora } } };
            Dicas.Aplicar(item, item.Text, v == Veredito.Automatico ? "Usa o resultado do cálculo." : "Define o veredito manualmente e pede uma justificativa.");
            item.Click += async (_, _) =>
            {
                MarcarVeredito(vereditoAtual);   // o menu só marca a escolha quando a janela a registra
                if (AoEscolherVeredito is { } f) await f(v);
            };
            menu.Items.Add(item);
        }
        var b = new DropDownButton { Content = conteudo, Flyout = menu, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(b, "Veredito de " + Modo switch { Tipo.Projeto => "no projeto", Tipo.Resultado => "resultado", _ => "limite da zona" });
        Dicas.Aplicar(b, "Veredito", "Automático pelo cálculo, ou mudado à mão com um motivo.");
        return (b, icone, manual);
    }

    void MarcarVeredito(Veredito v)
    {
        vereditoAtual = v;
        if (Chip?.Flyout is MenuFlyout m)
            foreach (var i in m.Items.OfType<ToggleMenuFlyoutItem>()) i.IsChecked = (Veredito)i.Tag == v;
    }

    void MudarOperador(OperadorConta op)
    {
        MostrarOperador(op);
        Recompor();
    }

    void MostrarOperador(OperadorConta op)
    {
        operador = op;
        MarcarNoMenu(MenuDoOperador!, op == OperadorConta.Divisao ? "÷" : "×");
        // "× 100" só vale na divisão de uma taxa (a multiplicação não tem a porcentagem).
        textoVezesCem!.Visibility = op == OperadorConta.Divisao && conta?.VezesCem == true ? Visibility.Visible : Visibility.Collapsed;
    }

    void MudarSentido(SentidoDoLimite s)
    {
        MostrarSentido(s);
        Recompor();
    }

    void MostrarSentido(SentidoDoLimite s)
    {
        sentido = s;
        MarcarNoMenu(MenuDaComparacao!, s == SentidoDoLimite.NoMinimo ? "≥" : "≤");
    }

    bool TemFoco => XamlRoot is not null && FocusManager.GetFocusedElement(XamlRoot) is DependencyObject f
        && (ReferenceEquals(f, CaixaA.Caixa) || ReferenceEquals(f, CaixaB?.Caixa));

    /// <summary>O texto do campo que as caixas e os menus dizem agora; null se um número não se lê.</summary>
    ContaEditavel? CalculoAtual()
    {
        if (conta is null || CaixaA.Ler() is not var (a, _) || CaixaB!.Ler() is not var (b, _) ||
            operador == OperadorConta.Divisao && b == 0) return null;
        var calculo = conta with { A = a, B = b, Operador = operador, VezesCem = operador == OperadorConta.Divisao && conta.VezesCem };
        try { _ = calculo.Resultado; return calculo; }
        catch (OverflowException) { return null; }
    }

    public string? TextoAtual()
    {
        if (Modo == Tipo.Resultado) return gravado;
        if (CaixaA.Ler() is not var (a, casasA)) return null;
        switch (Modo)
        {
            case Tipo.Calculo:
                return CalculoAtual()?.Texto(gravado);
            case Tipo.Projeto:
                return VereditoDaLinha.TrocarValor(gravado, a, casasA);
            default:
                _ = casasA;
                return VereditoDaLinha.TextoDoLimite(gravado, new LimiteEditavel(sentido, a, unidadeDoValor));
        }
    }

    void Recompor()
    {
        if (Modo == Tipo.Calculo) MostrarResultado();
        if (TextoAtual() is { } texto) AoDigitar?.Invoke(Campo, texto);
        else AoFicarIlegivel?.Invoke(Campo);
        AtualizarValidavel();
    }

    /// <summary>Com um número ilegível o ✓ (e o Enter) desliga, e a dica diz por quê; legível de novo, volta.</summary>
    void AtualizarValidavel()
    {
        var agora = TextoAtual() is not null;
        Validar.IsEnabled = editavel && agora;
        if (agora == legivel) return;
        legivel = agora;
        Dicas.Aplicar(Validar, "Validar", "Aplica o valor ao relatório (também com Enter); a conta se refaz sozinha.",
            motivo: agora ? null : "Número inválido: corrija a caixa para validar.");
    }

    void MostrarResultado()
    {
        if (conta is null) return;
        var nova = CalculoAtual();
        textoChip.Text = nova is not null ? RecalculoLinha.Formatar(nova.Resultado, nova.Casas, nova.Percentual ? "%" : unidadeDoResultado)
            : operador == OperadorConta.Divisao && CaixaB?.Ler()?.Valor == 0 ? "Divisor zero" : "Número inválido";
    }

    /// <summary>As caixas e os menus a partir de um texto do campo (o gravado, ou o pendente de uma janela remontada).</summary>
    void Preencher(string texto)
    {
        switch (Modo)
        {
            case Tipo.Calculo when ContaEditavel.De(texto) is { } c:
                CaixaA.Trocar(Numero(c.A, c.UnidadeA));
                CaixaB!.Trocar(Numero(c.B, c.UnidadeB));
                CaixaA.DefinirUnidade(c.UnidadeA.Length > 0 ? c.UnidadeA : unidadeDoPrimeiro);
                CaixaB.DefinirUnidade(c.UnidadeB);
                operador = c.Operador;
                MarcarNoMenu(MenuDoOperador!, c.Operador == OperadorConta.Divisao ? "÷" : "×");
                textoVezesCem!.Visibility = c.VezesCem ? Visibility.Visible : Visibility.Collapsed;
                MostrarResultado();
                break;
            case Tipo.Projeto when RecalculoLinha.LerMedida(texto) is { } m:
                CaixaA.Trocar(RecalculoLinha.Formatar(m.Valor, m.Casas, ""));
                CaixaA.DefinirUnidade(m.Unidade);
                break;
            case Tipo.Limite when LimiteEditavel.De(texto) is { } l:
                CaixaA.Trocar(RecalculoLinha.Formatar(l.Valor, l.Valor.Scale, ""));
                CaixaA.DefinirUnidade(l.Unidade);
                unidadeDoValor = l.Unidade;
                MostrarSentido(l.Comparacao);
                break;
        }
        AtualizarValidavel();
    }

    static string Numero(decimal v, string unidade) => RecalculoLinha.Formatar(v, Math.Max(v.Scale, unidade == "m²" ? ContaIndice.CasasDeArea : 0), "");

    public DigitacaoNumerica Digitacao() => new(CaixaA.Caixa.Text, CaixaB?.Caixa.Text, operador, sentido);

    /// <summary>O texto gravado do campo: as caixas só são trocadas se o usuário não estiver nelas e sem pendência. Com
    /// <paramref name="textoPendente"/> (janela remontada com edição não validada), as caixas mostram o texto pendente.</summary>
    public void Mostrar(string textoGravado, bool alterado, bool? visivel, bool pendente, string? textoPendente, DigitacaoNumerica? literal = null)
    {
        gravado = textoGravado;
        if (Modo == Tipo.Calculo) conta = ContaEditavel.De(textoGravado);
        if (Modo == Tipo.Limite && LimiteEditavel.De(textoGravado) is { } l) unidadeDoValor = l.Unidade;
        if (literal != null && !TemFoco)
        {
            Preencher(textoGravado);
            CaixaA.Trocar(literal.Primeira);
            if (literal.Segunda != null) CaixaB?.Trocar(literal.Segunda);
            if (Modo == Tipo.Calculo && literal.Operador is { } op) MostrarOperador(op);
            if (Modo == Tipo.Limite && literal.Sentido is { } s) MostrarSentido(s);
        }
        else if (!pendente && (!TemFoco || TextoAtual() != textoGravado)) Preencher(textoGravado);
        else if (pendente && textoPendente is not null && !TemFoco && TextoAtual() != textoPendente) Preencher(textoPendente);
        if (Modo == Tipo.Calculo) MostrarResultado();
        marcaAlterado.Visibility = Restaurar.Visibility = alterado ? Visibility.Visible : Visibility.Collapsed;
        if (Visivel is not null && visivel is { } v) Visivel.IsChecked = v;
        AtualizarValidavel();
    }

    /// <summary>O chip do veredito (null = some), o veredito atual (marcado no menu) e a caixa do motivo (visível com veredito manual
    /// nesta linha ou escolha ainda não validada).</summary>
    public void MostrarVeredito(ChipDeVeredito? chip, Veredito atual, bool motivoVisivel, string motivo)
    {
        if (Chip is null) return;
        MarcarVeredito(atual);
        Chip.Visibility = chip is null ? Visibility.Collapsed : Visibility.Visible;
        if (chip is not null)
        {
            textoChip.Text = chip.Texto;
            var (fundo, frente, glifo) = chip.Tom switch
            {
                TomDoChip.Atende => ("SystemFillColorSuccessBackgroundBrush", "SystemFillColorSuccessBrush", Glifos.Marca),
                TomDoChip.Difere => ("SystemFillColorCautionBackgroundBrush", "SystemFillColorCautionBrush", Glifos.Avisos),
                _ => ("SystemFillColorCriticalBackgroundBrush", "SystemFillColorCriticalBrush", Glifos.Fechar),
            };
            Chip.Background = Pincel(fundo);
            iconeChip!.Glyph = glifo;
            iconeChip.Foreground = Pincel(frente);
            etiquetaManual!.Visibility = chip.Manual ? Visibility.Visible : Visibility.Collapsed;
        }
        Motivo!.Visibility = motivoVisivel ? Visibility.Visible : Visibility.Collapsed;
        if (Motivo.Text != motivo && !(XamlRoot is not null && ReferenceEquals(FocusManager.GetFocusedElement(XamlRoot), Motivo)))
        {
            motivoTrocado = motivo;
            Motivo.Text = motivo;
        }
    }

    /// <summary>O vão total (só leitura) da linha do resultado e a conta dele na dica ("J1 1,80 + P1 1,68 = 3,48 m²").</summary>
    public void MostrarTotal(string texto, string? conta)
    {
        if (textoTotal is null || chipTotal is null) return;
        textoTotal.Text = texto;
        ToolTipService.SetToolTip(chipTotal, conta is null ? "Valor calculado: só leitura." : "Valor calculado: " + conta);
    }

    public void DefinirPendente(bool pendente)
    {
        marcaPendente.Visibility = pendente ? Visibility.Visible : Visibility.Collapsed;
        Validar.Style = Estilo(pendente ? "PmvniJanelaBotaoIconeDestaque" : "PmvniJanelaBotaoIcone");
    }

    /// <summary>"Descartar" na pergunta do fechamento: as caixas voltam ao texto gravado, mesmo a que está com o cursor.</summary>
    public void Descartar()
    {
        Preencher(gravado);
        DefinirPendente(false);
        AoDigitar?.Invoke(Campo, gravado);
    }

    /// <summary>O mesmo que clicar no ✓ (o roteiro usa).</summary>
    public Task ValidarAsync() => ValidarAgoraAsync();

    async Task ValidarAgoraAsync()
    {
        if (!Validar.IsEnabled || AoValidar is not { } f) return;
        await f(Campo);
    }
}
