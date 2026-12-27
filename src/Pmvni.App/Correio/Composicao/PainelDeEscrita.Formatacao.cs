using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;

namespace Pmvni.App.Correio.Composicao;

public sealed partial class PainelDeEscrita
{
    // Cada comando conserva o mesmo objeto ao redimensionar a janela. O menu recebe
    // apenas as ações que não couberam, na mesma ordem que a faixa completa.
    sealed record Ferramenta(string Titulo, FrameworkElement Elemento, int Prioridade, int Grupo,
        Func<MenuFlyoutItemBase> CriarMenu, Action? Atualizar = null);

    readonly List<Ferramenta> ferramentas = [];
    readonly List<(int Grupo, Border Linha)> divisores = [];
    Ferramenta[] porPrioridade = [];
    double escalaDaFaixa;
    double larguraDaFaixa;
    double larguraDivisoria;
    bool sincronizando;
    double larguraAnterior = -1;
    static readonly string[] estilos = ["Normal", "Título", "Subtítulo", "Seção", "Citação", "Código"];
    static readonly int[] tamanhos = [8, 9, 10, 11, 12, 13, 14, 16, 18, 20, 22, 24, 26, 28, 32, 36, 40, 44, 48, 49];

    void MontarFormatacao()
    {
        ITextSelection Selecao() => Corpo.Document.Selection;
        ITextCharacterFormat TextoAtual() => Selecao().CharacterFormat;
        ITextParagraphFormat Paragrafo() => Selecao().ParagraphFormat;
        void Adicionar(Ferramenta acao)
        {
            if (ferramentas.Count > 0 && ferramentas[^1].Grupo != acao.Grupo)
            {
                var divisor = new Border { Style = VisualDialogos.Estilo("PmvniDivisoriaVerticalStyle"),
                    Width = 1, Height = 18, Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
                divisores.Add((acao.Grupo, divisor));
                Ferramentas.Children.Add(divisor);
            }
            ferramentas.Add(acao);
            AutomationProperties.SetName(acao.Elemento, acao.Titulo);
            ToolTipService.SetToolTip(acao.Elemento, acao.Titulo);
            Ferramentas.Children.Add(acao.Elemento);
        }

        void Escolha(string nome, int grupo, int ordem, int largura, IReadOnlyList<string> opcoes,
            Func<int> atual, Action<int> alterar)
        {
            var caixa = new ComboBox { Width = largura, MinWidth = 0, Style = (Style)Resources["EscolhaDeTexto"],
                ItemsSource = opcoes.ToArray(), PlaceholderText = nome };
            caixa.SelectionChanged += async (_, _) =>
            {
                int indice = caixa.SelectedIndex;
                ToolTipService.SetToolTip(caixa, indice >= 0 ? $"{nome} · {opcoes[indice]}" : nome);
                if (sincronizando || indice < 0) return;
                await ExecutarAsync(() => Formatar(() => alterar(indice)));
            };
            MenuFlyoutItemBase Menu()
            {
                var submenu = new MenuFlyoutSubItem { Text = nome };
                var selecionado = atual();
                foreach (var (rotulo, indice) in opcoes.Select((valor, i) => (valor, i)))
                {
                    var opcao = new ToggleMenuFlyoutItem { Text = rotulo, IsChecked = indice == selecionado };
                    opcao.Click += async (_, _) => await ExecutarAsync(() => Formatar(() => alterar(indice)));
                    submenu.Items.Add(opcao);
                }
                return submenu;
            }
            Adicionar(new(nome, caixa, ordem, grupo, Menu, () =>
            {
                var indice = atual();
                if (caixa.SelectedIndex == indice) return;
                caixa.SelectedIndex = indice;
            }));
        }

        void Comando(string nome, int grupo, int ordem, string? glifo, Func<Task> fazer,
            Func<bool>? marcado = null, UIElement? icone = null, Func<bool>? habilitado = null)
        {
            ButtonBase botao = marcado == null
                ? new Button { Style = (Style)Resources["AcaoDeFormato"] }
                : new ToggleButton { Style = (Style)Resources["EfeitoDeTexto"] };
            botao.Width = 30;
            botao.Height = MotorInterface.Altura;
            botao.MinWidth = botao.MinHeight = 0;
            botao.Padding = new Thickness(0);
            botao.AllowFocusOnInteraction = false;
            botao.Content = icone ?? Icone(glifo!);
            botao.Click += async (_, _) => await ExecutarAsync(fazer);
            Movimento.SetPressao(botao, true);
            MenuFlyoutItemBase Menu()
            {
                if (marcado != null)
                {
                    var alternador = new ToggleMenuFlyoutItem { Text = nome, IsChecked = marcado() };
                    alternador.Click += async (_, _) => await ExecutarAsync(fazer);
                    return alternador;
                }
                var acao = new MenuFlyoutItem { Text = nome, IsEnabled = habilitado?.Invoke() ?? true };
                if (glifo != null) acao.Icon = Icone(glifo);
                acao.Click += async (_, _) => await ExecutarAsync(fazer);
                return acao;
            }
            void Atualizar()
            {
                if (botao is ToggleButton alternador) alternador.IsChecked = marcado!();
                if (habilitado != null) botao.IsEnabled = habilitado();
            }
            Adicionar(new(nome, botao, ordem, grupo, Menu, Atualizar));
        }

        Comando("Desfazer (Ctrl+Z)", 0, 12, Glifos.Desfazer, () => Formatar(() =>
            { if (Corpo.Document.CanUndo()) Corpo.Document.Undo(); }), habilitado: () => Corpo.Document.CanUndo());
        Comando("Refazer (Ctrl+Y)", 0, 13, Glifos.Refazer, () => Formatar(() =>
            { if (Corpo.Document.CanRedo()) Corpo.Document.Redo(); }), habilitado: () => Corpo.Document.CanRedo());

        Escolha("Estilo", 1, 17, 112, estilos, EstiloAtual, AplicarEstilo);
        Escolha("Fonte", 1, 4, 134, HtmlSeguro.Familias,
            () => IndiceDaFonte(TextoAtual().Name),
            i => TextoAtual().Name = HtmlSeguro.Familias[i]);
        Escolha("Tamanho", 1, 5, 68, tamanhos.Select(n => n.ToString()).ToArray(),
            () => Array.IndexOf(tamanhos, (int)Math.Round(TextoAtual().Size, MidpointRounding.AwayFromZero)),
            i => TextoAtual().Size = tamanhos[i]);

        Comando("Negrito (Ctrl+B)", 2, 1, Glifos.Negrito, () => Formatar(() => TextoAtual().Bold = FormatEffect.Toggle),
            () => TextoAtual().Bold == FormatEffect.On);
        Comando("Itálico (Ctrl+I)", 2, 2, Glifos.Italico, () => Formatar(() => TextoAtual().Italic = FormatEffect.Toggle),
            () => TextoAtual().Italic == FormatEffect.On);
        Comando("Sublinhado (Ctrl+U)", 2, 3, Glifos.Sublinhado, () => Formatar(() => TextoAtual().Underline =
            TextoAtual().Underline == UnderlineType.Single ? UnderlineType.None : UnderlineType.Single),
            () => TextoAtual().Underline is not (UnderlineType.None or UnderlineType.Undefined));
        Comando("Tachado", 2, 16, Glifos.Tachado, () => Formatar(() => TextoAtual().Strikethrough = FormatEffect.Toggle),
            () => TextoAtual().Strikethrough == FormatEffect.On);
        Adicionar(EscolherCor(false));
        Adicionar(EscolherCor(true));
        Comando("Limpar formatação", 2, 22, Glifos.LimparFormatacao, () => Formatar(editor.Limpar));

        Comando("Lista com marcadores", 3, 8, Glifos.Marcadores, () => Formatar(() => editor.Lista(MarkerType.Bullet)),
            () => Paragrafo().ListType == MarkerType.Bullet);
        Comando("Lista numerada", 3, 9, Glifos.Lista, () => Formatar(() => editor.Lista(MarkerType.Arabic)),
            () => Paragrafo().ListType == MarkerType.Arabic);
        Comando("Diminuir recuo", 3, 20, null, () => Formatar(() => editor.Recuar(-1)), icone: Linhas(-1));
        Comando("Aumentar recuo", 3, 21, null, () => Formatar(() => editor.Recuar(1)), icone: Linhas(1));

        void Alinhar(string nome, int ordem, string? glifo, ParagraphAlignment valor) =>
            Comando(nome, 4, ordem, glifo, () => Formatar(() => Paragrafo().Alignment = valor),
                () => Paragrafo().Alignment == valor, glifo == null ? Linhas(0) : null);
        Alinhar("Alinhar à esquerda", 14, Glifos.AlinharEsquerda, ParagraphAlignment.Left);
        Alinhar("Centralizar", 15, Glifos.Centralizar, ParagraphAlignment.Center);
        Alinhar("Alinhar à direita", 18, Glifos.AlinharDireita, ParagraphAlignment.Right);
        Alinhar("Justificar", 19, null, ParagraphAlignment.Justify);

        Comando("Inserir link (Ctrl+Shift+K)", 5, 10, Glifos.Vinculo, LinkAsync);
        Comando("Inserir tabela", 5, 11, Glifos.Tabela, TabelaAsync);
        Comando("Inserir imagem", 5, 23, Glifos.Figuras, () => EscolherArquivosAsync(true));
        Comando("Sobrescrito", 6, 24, null, () => Formatar(() => TextoAtual().Superscript = FormatEffect.Toggle),
            () => TextoAtual().Superscript == FormatEffect.On, Texto("x²"));
        Comando("Subscrito", 6, 25, null, () => Formatar(() => TextoAtual().Subscript = FormatEffect.Toggle),
            () => TextoAtual().Subscript == FormatEffect.On, Texto("x₂"));

        porPrioridade = ferramentas.OrderBy(f => f.Prioridade).ToArray();
        MenuDeFormato.Opening += (_, _) => OrganizarMenuDeFormato();
        Formatacao.SizeChanged += (_, _) => DimensionarFormato(Formatacao.ActualWidth);
        Corpo.TextChanged += (_, _) => EstadoDaFormatacao();
    }

    void OrganizarMenuDeFormato()
    {
        MenuDeFormato.Items.Clear();
        var ocultas = ferramentas.Where(f => f.Elemento.Visibility == Visibility.Collapsed).ToArray();
        // Em largura pequena a lista única pode superar a altura da janela. Agrupar só
        // os blocos com várias ações mantém as escolhas de fonte no primeiro nível.
        foreach (var grupo in ocultas.GroupBy(f => f.Grupo))
        {
            var destino = MenuDeFormato.Items;
            if (ocultas.Length > 9 && grupo.Key >= 2 && grupo.Count() > 1)
            {
                var (nome, glifo) = grupo.Key switch
                {
                    2 => ("Efeitos de texto", Glifos.MarcaTexto),
                    3 => ("Listas e recuos", Glifos.Marcadores),
                    4 => ("Alinhamento", Glifos.AlinharEsquerda),
                    5 => ("Inserir", Glifos.Adicionar),
                    _ => ("Índices", Glifos.Texto)
                };
                var submenu = new MenuFlyoutSubItem { Text = nome, Icon = Icone(glifo) };
                destino.Add(submenu);
                destino = submenu.Items;
            }
            foreach (var item in grupo) destino.Add(item.CriarMenu());
        }
    }

    static int IndiceDaFonte(string? nome)
    {
        for (int i = 0; i < HtmlSeguro.Familias.Count; i++)
            if (HtmlSeguro.Familias[i].Equals(nome, StringComparison.OrdinalIgnoreCase)) return i;
        return string.IsNullOrEmpty(nome) ? -1 : 0;
    }

    Grid Linhas(int direcao)
    {
        var painel = new Grid { Width = 16, Height = 16 };
        for (int i = 0; i < 4; i++)
        {
            bool curta = direcao != 0 && i is 1 or 2;
            var linha = new Border { Width = curta ? 8 : 16, Height = 1, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1 + i * 4, 0, 0) };
            linha.Style = (Style)Resources["LinhaDoParagrafo"];
            painel.Children.Add(linha);
        }
        if (direcao != 0)
        {
            var seta = Icone(direcao < 0 ? Glifos.Voltar : Glifos.Avancar);
            seta.FontSize = Tipografia.Glifo8;
            seta.HorizontalAlignment = HorizontalAlignment.Left;
            painel.Children.Add(seta);
        }
        return painel;
    }

    void DimensionarFormato(double largura)
    {
        if (ferramentas.Count == 0 || largura <= 0) return;
        var escala = XamlRoot?.RasterizationScale ?? 1;
        if (escalaDaFaixa == escala && larguraAnterior == largura) return;
        bool atualizar = larguraAnterior < 0;
        larguraAnterior = largura;
        // A 125% o WinUI arredonda cada botão de 30 DIPs para 38 px. Somar as
        // larguras nominais deixaria o último botão cortado em até oito DIPs.
        double Medir(double dip) => Math.Round(dip * escala, MidpointRounding.AwayFromZero) / escala;
        double espaco = Math.Floor(2 * escala) / escala;
        if (escalaDaFaixa != escala)
        {
            escalaDaFaixa = escala;
            Ferramentas.Spacing = espaco;
            larguraDivisoria = 2 * Medir(4) + Medir(1) + espaco;
            larguraDaFaixa = divisores.Count * larguraDivisoria;
            foreach (var f in ferramentas) larguraDaFaixa += Medir(f.Elemento.Width) + espaco;
        }
        double disponivel = larguraDaFaixa > largura ? largura - Medir(MaisFormato.Width) : largura;
        Span<bool> grupos = stackalloc bool[divisores.Count + 1];
        grupos.Clear();
        bool temGrupo = false, temMenu = false;
        foreach (var f in porPrioridade)
        {
            double necessario = Medir(f.Elemento.Width) + espaco + (temGrupo && !grupos[f.Grupo] ? larguraDivisoria : 0);
            bool cabe = necessario <= disponivel;
            if (f.Elemento.Visibility != Visivel(cabe))
            {
                f.Elemento.Visibility = Visivel(cabe);
                atualizar |= cabe;
            }
            if (!cabe) { temMenu = true; continue; }
            disponivel -= necessario;
            grupos[f.Grupo] = true;
            temGrupo = true;
        }
        bool primeiro = grupos[0];
        foreach (var (grupo, linha) in divisores)
        {
            linha.Visibility = Visivel(primeiro && grupos[grupo]);
            primeiro |= grupos[grupo];
        }
        MaisFormato.Visibility = Visivel(temMenu);
        // Um comando pode substituir outro de mesma largura sem alterar o tamanho da faixa.
        if (atualizar) EstadoDaFormatacao();
    }

    void EstadoDaFormatacao()
    {
        if (preenchendo || encerrado || sincronizando || !formatacaoVisivel || Edicao.Simples) return;
        sincronizando = true;
        try
        {
            foreach (var f in ferramentas)
                if (f.Elemento.Visibility == Visibility.Visible) f.Atualizar?.Invoke();
        }
        finally { sincronizando = false; }
    }

    int EstiloAtual()
    {
        var atual = Corpo.Document.Selection;
        if (atual.CharacterFormat.Name == "Consolas") return 5;
        if (atual.ParagraphFormat.LeftIndent >= 18 && atual.CharacterFormat.Italic == FormatEffect.On) return 4;
        if (atual.CharacterFormat.Bold != FormatEffect.On) return 0;
        return atual.CharacterFormat.Size switch { >= 20 => 1, >= 16 => 2, >= 13 => 3, _ => 0 };
    }

    void AplicarEstilo(int indice)
    {
        var doc = Corpo.Document;
        doc.BeginUndoGroup();
        try
        {
            editor.Limpar();
            var letras = doc.Selection.CharacterFormat;
            if (indice is >= 1 and <= 3)
            {
                letras.Bold = FormatEffect.On;
                letras.Size = indice == 1 ? 20 : indice == 2 ? 16 : 13;
            }
            if (indice == 4)
            {
                letras.Italic = FormatEffect.On;
                editor.Recuar(1);
            }
            if (indice == 5) letras.Name = "Consolas";
        }
        finally { doc.EndUndoGroup(); }
    }
}
