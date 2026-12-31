using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Peças comuns às linhas da janela do ambiente (docs/esbocos-janela/3-ambiente.png): a moldura (marca "aparece no relatório"
/// à esquerda, o meio, os botões de 32 px à direita), a marca "Não validado" e o ✓.</summary>
static class MolduraDoAmbiente
{
    public static Style Estilo(string chave) => (Style)Application.Current.Resources[chave];
    public static Brush Pincel(string chave) => (Brush)Application.Current.Resources[chave];

    public static Grid Grade(int botoes)
    {
        var grade = new Grid { ColumnSpacing = 12 };
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < botoes; i++) grade.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        return grade;
    }

    public static Border MarcaPendente() => new()
    {
        Style = Estilo("PmvniJanelaMarcaPendente"), Visibility = Visibility.Collapsed,
        Child = new TextBlock { Text = "Não validado", Style = Estilo("PmvniPainelMarcaTexto") },
    };

    public static Button Botao(string glifo, string nomeAcessivel, string nome, string descricao)
    {
        var b = new Button { Style = Estilo("PmvniJanelaBotaoIcone"), VerticalAlignment = VerticalAlignment.Top,
            Content = new FontIcon { Glyph = glifo, Style = Estilo("PmvniIconeAcao") } };
        AutomationProperties.SetName(b, nomeAcessivel);
        Dicas.Aplicar(b, nome, descricao);
        return b;
    }

    public static CheckBox Marca(string nome, string descricao, bool editavel)
    {
        var c = new CheckBox { MinWidth = 0, Padding = MotorInterface.SemRecuo, VerticalAlignment = VerticalAlignment.Top, IsEnabled = editavel };
        AutomationProperties.SetName(c, nome);
        Dicas.Aplicar(c, "Aparece no relatório", descricao);
        return c;
    }

    /// <summary>Um valor calculado só leitura num chip verde com a calculadora ("3,40 m²").</summary>
    public static Border Chip(TextBlock texto, string nome)
    {
        texto.TextWrapping = TextWrapping.Wrap;
        var conteudo = LinhaDeConta.ConteudoDoChip(new FontIcon { Glyph = Glifos.Calculadora, Style = Estilo("PmvniIconeAcaoSucesso") }, texto, null);
        var chip = new Border { Background = Pincel("SystemFillColorSuccessBackgroundBrush"), BorderBrush = Pincel("CardStrokeColorDefaultBrush"),
            BorderThickness = MotorInterface.Borda, CornerRadius = MotorInterface.RaioCampo, Padding = new Thickness(10, 5, 10, 6), MinHeight = MotorInterface.Altura, Child = conteudo,
            VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(chip, nome);
        ToolTipService.SetToolTip(chip, "Valor calculado: só leitura.");
        return chip;
    }

    public static bool Focado(UIElement dono, Control? c) =>
        c is not null && dono.XamlRoot is not null && ReferenceEquals(FocusManager.GetFocusedElement(dono.XamlRoot), c);

    public static TextBlock Sinal(string s) => new() { Text = s, VerticalAlignment = VerticalAlignment.Center, Foreground = Pincel("TextFillColorSecondaryBrush") };

    /// <summary>5.2.1: uma fileira que quebra para a linha de baixo quando a janela é estreita (no lugar do painel horizontal, que cortava).</summary>
    public static PainelQuebra Fileira(double espacoLinhas = 8) => new() { Espaco = 8, EspacoLinhas = espacoLinhas, CentrarNaLinha = true };
}

/// <summary>Um vão (esquadria) na janela do ambiente: o código num selo, largura × altura em caixas de número (em metros) = a área só
/// leitura, o tipo num menu (Janela, Porta, Outro) e a descrição; à direita o ✓ e a lixeira. Digitar não aplica: cada mudança entrega o
/// texto reescrito do campo (vaos/N/codigo, vaos/N/tipo, vaos/N/medidas) em <see cref="AoDigitar"/>; só o ✓ (ou Enter) valida o vão
/// inteiro. Medidas que não são "largura × altura" ficam numa caixa de texto.</summary>
public sealed partial class LinhaDoVao : UserControl
{
    public int Indice { get; }
    public string Caminho => "vaos/" + Indice.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string CampoCodigo => Caminho + "/codigo";
    public string CampoTipo => Caminho + "/tipo";
    public string CampoMedidas => Caminho + "/medidas";
    public IReadOnlyList<string> Campos => [CampoCodigo, CampoTipo, CampoMedidas];

    public CheckBox Visivel { get; }
    public Button Validar { get; }
    /// <summary>A lixeira (só numa esquadria acrescentada; null nas que vieram do relatório).</summary>
    public Button? Remover { get; }
    public TextBox Codigo { get; }
    public LinhaDeConta.CaixaDeValor? Largura { get; }
    public LinhaDeConta.CaixaDeValor? Altura { get; }
    /// <summary>As medidas em texto (quando o gravado não é "largura × altura").</summary>
    public TextBox? Medidas { get; }
    public DropDownButton MenuDoTipo { get; }
    public TextBox Descricao { get; }

    readonly TextBlock textoArea, textoNota;
    readonly FrameworkElement nota;
    readonly Border marcaPendente;
    readonly bool editavel;
    string codigoGravado = "", tipoGravado = "", medidasGravadas = "";
    CategoriaEsquadria categoria;

    public event Action<string, string>? AoDigitar;
    public event Action<string>? AoFicarIlegivel;
    public event Func<int, Task>? AoValidar;
    public event Func<int, Task>? AoRemover;
    public event Func<string, bool, Task>? AoMudarVisibilidade;

    public LinhaDoVao(int indice, bool medidasLegiveis, bool editavel, bool removivel, string orientacao)
    {
        Indice = indice;
        this.editavel = editavel;
        var ordinal = (indice + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var res = Application.Current.Resources;
        var grade = MolduraDoAmbiente.Grade(2);

        Visivel = MolduraDoAmbiente.Marca($"Mostrar a esquadria {ordinal} no relatório", "Desmarcada, esta esquadria sai do relatório; dá para desfazer.", editavel);
        Visivel.Click += async (_, _) => { if (AoMudarVisibilidade is { } f) await f(Caminho, Visivel.IsChecked == true); };
        grade.Children.Add(Visivel);

        var meio = new StackPanel { Spacing = 6 };
        var cabecalho = MolduraDoAmbiente.Fileira(4);
        Codigo = CartoesDePainel.Caixa("", $"Código da esquadria {ordinal}", editavel);
        Codigo.MinWidth = 64;
        Codigo.MinHeight = MotorInterface.Altura;
        Codigo.VerticalAlignment = VerticalAlignment.Center;
        Codigo.Padding = (Thickness)res["PmvniRecuoCampoCodigo"];
        Codigo.CornerRadius = (CornerRadius)res["PmvniRaioCampoCodigo"];
        Codigo.BorderThickness = MotorInterface.SemBorda;
        Codigo.Background = (Brush)res["ControlFillColorSecondaryBrush"];
        Codigo.FontWeight = Tipografia.PesoForte;
        Codigo.TextChanging += (_, _) => { if (!preenchendo) AoDigitar?.Invoke(CampoCodigo, Codigo.Text); };
        cabecalho.Children.Add(Codigo);
        marcaPendente = MolduraDoAmbiente.MarcaPendente();
        marcaPendente.VerticalAlignment = VerticalAlignment.Center;
        cabecalho.Children.Add(marcaPendente);
        GradeDoCampo.Montar(grade, cabecalho, 1, meio);

        var conta = MolduraDoAmbiente.Fileira();
        textoArea = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        if (medidasLegiveis)
        {
            Largura = new LinhaDeConta.CaixaDeValor($"Largura da esquadria {ordinal}, em metros", 92);
            Altura = new LinhaDeConta.CaixaDeValor($"Altura da esquadria {ordinal}, em metros", 92);
            foreach (var c in new[] { Largura, Altura })
            {
                c.DefinirUnidade("m");
                c.Caixa.IsReadOnly = !editavel;
                c.Digitado += EmitirMedidas;
            }
            conta.Children.Add(Largura.Raiz);
            conta.Children.Add(MolduraDoAmbiente.Sinal("×"));
            conta.Children.Add(Altura.Raiz);
        }
        else
        {
            Medidas = CartoesDePainel.Caixa("", $"Medidas da esquadria {ordinal}", editavel);
            Medidas.PlaceholderText = "Largura × altura";
            Medidas.MinWidth = 120;
            Medidas.TextChanging += (_, _) => { if (!preenchendo) AoDigitar?.Invoke(CampoMedidas, Medidas.Text); };
            conta.Children.Add(Medidas);
        }
        conta.Children.Add(MolduraDoAmbiente.Sinal("="));
        conta.Children.Add(MolduraDoAmbiente.Chip(textoArea, $"Área da esquadria {ordinal}"));
        meio.Children.Add(conta);

        var menu = PartesDoMotor.CriarMenu(FlyoutPlacementMode.BottomEdgeAlignedLeft);
        foreach (var c in new[] { CategoriaEsquadria.Janela, CategoriaEsquadria.Porta, CategoriaEsquadria.Outro })
        {
            var item = new ToggleMenuFlyoutItem { Text = AmbienteDaJanela.NomeDaCategoria(c), Tag = c };
            Dicas.Aplicar(item, item.Text, "Altera o tipo desta esquadria no ambiente.");
            item.Click += (_, _) => { MarcarCategoria(c); EmitirTipo(); };
            menu.Items.Add(item);
        }
        MenuDoTipo = new DropDownButton { Content = "Janela", Flyout = menu, MinWidth = 104, IsEnabled = editavel };
        AutomationProperties.SetName(MenuDoTipo, $"Tipo da esquadria {ordinal}");
        Dicas.Aplicar(MenuDoTipo, "Tipo", "Escolhe se o vão é janela, porta ou outro.");
        Descricao = CartoesDePainel.Caixa("", $"Descrição da esquadria {ordinal}", editavel);
        Descricao.PlaceholderText = "Abertura, folhas…";
        Descricao.TextChanging += (_, _) => { if (!preenchendo) EmitirTipo(); };
        // 5.2.1: estreita, a descrição desce para baixo do menu do tipo (antes ficava espremida ao lado).
        meio.Children.Add(Empilhamento.Linha(MenuDoTipo, Descricao, 260));

        textoNota = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = MolduraDoAmbiente.Estilo("PmvniJanelaOrientacao") };
        // Revisão 5.2.1 (M7): uma grade (ícone e texto no resto), para o aviso quebrar na largura da janela.
        var alerta = new Grid { ColumnSpacing = 6, Visibility = Visibility.Collapsed };
        alerta.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        alerta.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        alerta.Children.Add(new FontIcon { Glyph = Glifos.Avisos, Style = MolduraDoAmbiente.Estilo("PmvniIconeAtencaoStyle"), VerticalAlignment = VerticalAlignment.Top });
        Grid.SetColumn(textoNota, 1);
        alerta.Children.Add(textoNota);
        nota = alerta;
        meio.Children.Add(alerta);
        meio.Children.Add(LinhaDeCampo.Orientacao(orientacao));
        grade.Children.Add(meio);

        foreach (var caixa in new TextBox?[] { Codigo, Descricao, Medidas, Largura?.Caixa, Altura?.Caixa })
        {
            if (caixa is null) continue;
            caixa.KeyDown += async (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await ValidarAgoraAsync(); }
                else if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; Descartar(); }
            };
        }

        Validar = MolduraDoAmbiente.Botao(Glifos.Validar, $"Validar a esquadria {ordinal}", "Validar", "Aplica a esquadria ao relatório (também com Enter); a conta se refaz.");
        Validar.IsEnabled = editavel;
        Validar.Click += async (_, _) => await ValidarAgoraAsync();
        Grid.SetColumn(Validar, 2);
        grade.Children.Add(Validar);
        if (removivel)
        {
            Remover = MolduraDoAmbiente.Botao(Glifos.Excluir, $"Remover a esquadria {ordinal}", "Remover esquadria", "Tira esta esquadria que você acrescentou e refaz a conta.");
            Remover.IsEnabled = editavel;
            Remover.Click += async (_, _) => { if (AoRemover is { } f) await f(Indice); };
            Grid.SetColumn(Remover, 3);
            grade.Children.Add(Remover);
        }
        Content = new Border { Style = MolduraDoAmbiente.Estilo("PmvniJanelaLinha"), Child = grade };
    }

    void MarcarCategoria(CategoriaEsquadria c)
    {
        categoria = c;
        MenuDoTipo.Content = AmbienteDaJanela.NomeDaCategoria(c);
        foreach (var i in ((MenuFlyout)MenuDoTipo.Flyout).Items.OfType<ToggleMenuFlyoutItem>()) i.IsChecked = (CategoriaEsquadria)i.Tag == c;
    }

    void EmitirTipo() => AoDigitar?.Invoke(CampoTipo, AmbienteDaJanela.ComporTipo(tipoGravado, codigoGravado, categoria, Descricao.Text));

    /// <summary>O texto das medidas com o que está nas caixas; null se um número não se lê.</summary>
    public string? MedidasAtuais()
    {
        if (Medidas is not null) return Medidas.Text;
        if (Largura?.Ler() is not var (l, _) || Altura?.Ler() is not var (a, _) || l <= 0 || a <= 0) return null;
        try { _ = Esquadrias.Area(l, a); }
        catch (OverflowException) { return null; }
        return AmbienteDaJanela.TextoDasMedidas(medidasGravadas, l, a);
    }

    void EmitirMedidas()
    {
        if (MedidasAtuais() is { } texto) AoDigitar?.Invoke(CampoMedidas, texto);
        else AoFicarIlegivel?.Invoke(CampoMedidas);
        AtualizarValidavel();
    }

    bool? dicaLegivel;   // a dica do ✓ só é refeita quando muda (antes, um ToolTip novo a cada tecla)

    void AtualizarValidavel()
    {
        var legivel = MedidasAtuais() is not null;
        Validar.IsEnabled = editavel && legivel;
        if (dicaLegivel == legivel) return;
        dicaLegivel = legivel;
        Dicas.Aplicar(Validar, "Validar", "Aplica a esquadria ao relatório (também com Enter); a conta se refaz.",
            motivo: legivel ? null : "Número inválido: corrija a largura ou a altura.");
    }

    /// <summary>Os textos gravados do vão (código, tipo, medidas). Uma caixa com o cursor não é trocada; com <paramref name="pendente"/>
    /// de um campo (janela remontada com edição não validada), a caixa mostra o texto pendente.</summary>
    /// <param name="medidasIlegiveis">As caixas de medida têm um número que não se lê (não validado): ficam como estão.</param>
    public void Mostrar(string codigo, string tipo, string medidas, bool? visivel, Func<string, string?> pendente, bool algumPendente, bool medidasIlegiveis, DigitacaoNumerica? literal = null)
    {
        codigoGravado = codigo;
        tipoGravado = tipo;
        medidasGravadas = medidas;
        Preencher(pendente(CampoCodigo) ?? codigo, pendente(CampoTipo) ?? tipo, medidasIlegiveis ? null : pendente(CampoMedidas) ?? medidas, respeitarFoco: true);
        if (literal is not null && !MolduraDoAmbiente.Focado(this, Largura?.Caixa) && !MolduraDoAmbiente.Focado(this, Altura?.Caixa))
        {
            Largura?.Trocar(literal.Primeira);
            if (literal.Segunda is { } altura) Altura?.Trocar(altura);
        }
        if (visivel is { } v) Visivel.IsChecked = v;
        DefinirPendente(algumPendente);
        AtualizarValidavel();
    }

    bool preenchendo;
    void Preencher(string codigo, string tipo, string? medidas, bool respeitarFoco)
    {
        preenchendo = true;
        try { AtualizarCaixas(codigo, tipo, medidas, respeitarFoco); }
        finally { preenchendo = false; }
    }

    void AtualizarCaixas(string codigo, string tipo, string? medidas, bool respeitarFoco)
    {
        bool Livre(Control? c) => !respeitarFoco || !MolduraDoAmbiente.Focado(this, c);
        if (Livre(Codigo) && Codigo.Text != codigo) Codigo.Text = codigo;
        var (c, descricao) = AmbienteDaJanela.PartesDoTipo(codigo, tipo);
        MarcarCategoria(c);
        if (Livre(Descricao) && Descricao.Text != descricao) Descricao.Text = descricao;
        if (medidas is null) return;
        if (Medidas is not null) { if (Livre(Medidas) && Medidas.Text != medidas) Medidas.Text = medidas; }
        else if (Esquadrias.LerMedidas(medidas) is var (l, a) && Livre(Largura!.Caixa) && Livre(Altura!.Caixa))
        {
            Largura.Trocar(AmbienteDaJanela.Numero(l));
            Altura.Trocar(AmbienteDaJanela.Numero(a));
        }
    }

    /// <summary>A área (calculada com o que está nas caixas) e o alerta, quando há (por exemplo, sem campo de área no relatório).</summary>
    public void MostrarArea(string area, string? alerta)
    {
        textoArea.Text = area;
        textoNota.Text = alerta ?? "";
        nota.Visibility = alerta is null ? Visibility.Collapsed : Visibility.Visible;
    }

    public void DefinirPendente(bool pendente)
    {
        marcaPendente.Visibility = pendente ? Visibility.Visible : Visibility.Collapsed;
        Validar.Style = MolduraDoAmbiente.Estilo(pendente ? "PmvniJanelaBotaoIconeDestaque" : "PmvniJanelaBotaoIcone");
    }

    /// <summary>Esc ou "Descartar": as caixas voltam ao gravado, mesmo a que está com o cursor; os campos voltam a ser o gravado.</summary>
    public void Descartar()
    {
        Preencher(codigoGravado, tipoGravado, medidasGravadas, respeitarFoco: false);
        AoDigitar?.Invoke(CampoCodigo, codigoGravado);
        AoDigitar?.Invoke(CampoTipo, tipoGravado);
        AoDigitar?.Invoke(CampoMedidas, medidasGravadas);
        AtualizarValidavel();
    }

    /// <summary>O mesmo que clicar no ✓ (o roteiro usa).</summary>
    public Task ValidarAsync() => ValidarAgoraAsync();

    async Task ValidarAgoraAsync()
    {
        if (!Validar.IsEnabled || AoValidar is not { } f) return;
        await f(Indice);
    }
}

/// <summary>"Ambientes iguais e piso" na janela do ambiente: quantos ambientes iguais (quando o texto diz) e a área do piso de um deles,
/// em caixas de número; o texto do campo (detalhes/0) é reescrito no lugar (<see cref="AmbienteDaJanela.TextoDosIguais"/>) e só o ✓
/// (ou Enter) o aplica.</summary>
public sealed partial class LinhaDosIguais : UserControl
{
    public string Campo { get; }
    public CheckBox Visivel { get; }
    public Button Validar { get; }
    public LinhaDeConta.CaixaDeValor? Quantidade { get; }
    public LinhaDeConta.CaixaDeValor Piso { get; }

    readonly Border marcaPendente;
    readonly bool editavel;
    string gravado = "";

    public event Action<string, string>? AoDigitar;
    public event Action<string>? AoFicarIlegivel;
    public event Func<string, Task>? AoValidar;
    public event Func<string, bool, Task>? AoMudarVisibilidade;

    public LinhaDosIguais(string campo, bool comQuantidade, bool editavel, string orientacao)
    {
        Campo = campo;
        this.editavel = editavel;
        var grade = MolduraDoAmbiente.Grade(2);
        Visivel = MolduraDoAmbiente.Marca("Mostrar ambientes iguais e piso no relatório", "Desmarcado, este texto sai do relatório; dá para desfazer.", editavel);
        Visivel.Click += async (_, _) => { if (AoMudarVisibilidade is { } f) await f(Campo, Visivel.IsChecked == true); };
        grade.Children.Add(Visivel);

        var meio = new StackPanel { Spacing = 6 };
        var cabecalho = MolduraDoAmbiente.Fileira(4);
        cabecalho.MinHeight = 20;
        cabecalho.Children.Add(new TextBlock { Text = "Ambientes iguais e piso", Style = MolduraDoAmbiente.Estilo("PmvniJanelaRotulo") });
        marcaPendente = MolduraDoAmbiente.MarcaPendente();
        cabecalho.Children.Add(marcaPendente);
        GradeDoCampo.Montar(grade, cabecalho, 1, meio);

        var valores = MolduraDoAmbiente.Fileira();
        if (comQuantidade)
        {
            Quantidade = new LinhaDeConta.CaixaDeValor("Quantidade de ambientes iguais", 64);
            valores.Children.Add(Quantidade.Raiz);
            valores.Children.Add(MolduraDoAmbiente.Sinal("ambientes de"));
        }
        else valores.Children.Add(MolduraDoAmbiente.Sinal("piso de"));
        Piso = new LinhaDeConta.CaixaDeValor("Área do piso de um ambiente, em metros quadrados", 110);
        Piso.DefinirUnidade("m²");
        valores.Children.Add(Piso.Raiz);
        foreach (var c in new[] { Quantidade, Piso })
        {
            if (c is null) continue;
            c.Caixa.IsReadOnly = !editavel;
            c.Digitado += Emitir;
            c.Caixa.KeyDown += async (_, e) =>
            {
                if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; await ValidarAgoraAsync(); }
                else if (e.Key == Windows.System.VirtualKey.Escape) { e.Handled = true; Descartar(); }
            };
        }
        meio.Children.Add(valores);
        meio.Children.Add(LinhaDeCampo.Orientacao(orientacao));
        grade.Children.Add(meio);

        Validar = MolduraDoAmbiente.Botao(Glifos.Validar, "Validar ambientes iguais e piso", "Validar", "Aplica a quantidade e o piso ao relatório (também com Enter).");
        Validar.IsEnabled = editavel;
        Validar.Click += async (_, _) => await ValidarAgoraAsync();
        Grid.SetColumn(Validar, 2);
        grade.Children.Add(Validar);
        Content = new Border { Style = MolduraDoAmbiente.Estilo("PmvniJanelaLinha"), Child = grade };
    }

    /// <summary>O texto do campo com o que está nas caixas; null se um número não se lê (a quantidade é um inteiro de 1 em diante).</summary>
    public string? TextoAtual()
    {
        if (Piso.Ler() is not var (piso, _) || piso <= 0) return null;
        int? n = null;
        if (Quantidade is not null)
        {
            if (Quantidade.Ler() is not var (q, _) || q < 1 || q != decimal.Truncate(q) || q > 9999) return null;
            n = (int)q;
        }
        if (n is > 1 && piso > decimal.MaxValue / n.Value) return null;
        return AmbienteDaJanela.TextoDosIguais(gravado, n, piso);
    }

    void Emitir()
    {
        if (TextoAtual() is { } texto) AoDigitar?.Invoke(Campo, texto);
        else AoFicarIlegivel?.Invoke(Campo);
        AtualizarValidavel();
    }

    bool? dicaLegivel;   // a dica do ✓ só é refeita quando muda (antes, um ToolTip novo a cada tecla)

    void AtualizarValidavel()
    {
        var legivel = TextoAtual() is not null;
        Validar.IsEnabled = editavel && legivel;
        if (dicaLegivel == legivel) return;
        dicaLegivel = legivel;
        Dicas.Aplicar(Validar, "Validar", "Aplica a quantidade e o piso ao relatório (também com Enter).",
            motivo: legivel ? null : "Número inválido: corrija a caixa para validar.");
    }

    public void Mostrar(string textoGravado, bool? visivel, bool pendente, string? textoPendente, DigitacaoNumerica? literal = null)
    {
        gravado = textoGravado;
        var focado = MolduraDoAmbiente.Focado(this, Piso.Caixa) || MolduraDoAmbiente.Focado(this, Quantidade?.Caixa);
        if (!focado && (!pendente || textoPendente is not null)) Preencher(textoPendente ?? textoGravado);
        if (!focado && literal is not null)
        {
            Piso.Trocar(literal.Primeira);
            if (literal.Segunda is { } quantidade) Quantidade?.Trocar(quantidade);
        }
        if (visivel is { } v) Visivel.IsChecked = v;
        DefinirPendente(pendente);
        AtualizarValidavel();
    }

    void Preencher(string texto)
    {
        if (AmbienteDaJanela.LerIguais(texto) is not { } lido) return;
        if (lido.Piso is { } p) Piso.Trocar(AmbienteDaJanela.Numero(p));
        if (Quantidade is not null && lido.Quantidade is { } n) Quantidade.Trocar(n.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public void DefinirPendente(bool pendente)
    {
        marcaPendente.Visibility = pendente ? Visibility.Visible : Visibility.Collapsed;
        Validar.Style = MolduraDoAmbiente.Estilo(pendente ? "PmvniJanelaBotaoIconeDestaque" : "PmvniJanelaBotaoIcone");
    }

    /// <summary>Esc ou "Descartar": as caixas voltam ao gravado.</summary>
    public void Descartar()
    {
        Preencher(gravado);
        DefinirPendente(false);
        AtualizarValidavel();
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
