using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Pmvni.Correio;
using System.Globalization;

namespace Pmvni.App;

public sealed partial class EstiloEmailRecursos : ResourceDictionary
{
    public EstiloEmailRecursos() => InitializeComponent();

    [ThreadStatic] static EstiloEmailRecursos? recursos;
    static EstiloEmailRecursos Atual => recursos ??= new EstiloEmailRecursos();
    internal static Style Obter(string chave) => (Style)Atual[chave];
    internal static DataTemplate Modelo(string chave) => (DataTemplate)Atual[chave];
}

/// <summary>Proposta local. A seleção guarda apenas chaves explícitas, inclusive ao filtrar
/// ou ao reciclar as linhas. Uma marca herdada é informação sobre a conversa.</summary>
internal sealed partial class SeletorEtiquetasEmail : StackPanel
{
    sealed class Opcao(Etiqueta etiqueta, int indice, int presentes, int total, bool herdada)
    {
        internal Etiqueta Etiqueta => etiqueta;
        internal int Indice => indice;
        internal bool Homonima { get; set; }
        internal bool InicioDeGrupo { get; set; }
        internal bool Herdada => herdada && presentes == 0;
        internal bool Parcial => presentes > 0 && presentes < total;
        internal bool? Marcada { get; set; } = presentes == 0 ? false : presentes == total ? true : null;
        internal bool Adicionar => Marcada == true && presentes < total;
        internal bool Remover => Marcada == false && presentes > 0;
        internal string Estado => total == 1
            ? Adicionar ? "Aplicar aqui" : Remover ? "Remover" : Herdada ? "Herdada" : presentes == 1 ? "Direta" : ""
            : Adicionar ? $"Aplicar a {total}" : Remover ? $"Remover de {total}" : $"{presentes} de {total}";
    }

    readonly ListView lista = new() { SelectionMode = ListViewSelectionMode.None, MaxHeight = 312 };
    readonly TextBox busca = new() { PlaceholderText = "Pesquisar por nome ou chave", Style = (Style)Application.Current.Resources["PmvniCampoPesquisa"] };
    readonly TextBlock vazio = Legenda();
    readonly TextBlock orientacao = Legenda();
    readonly int total;
    readonly Opcao[] opcoes;

    internal string[] Adicionar => opcoes.Where(o => o.Adicionar).Select(o => o.Etiqueta.Chave).ToArray();
    internal string[] Remover => opcoes.Where(o => o.Remover).Select(o => o.Etiqueta.Chave).ToArray();
    internal sealed record Proposta(string Busca, string[] Incluir, string[] Retirar, string? Focar = null);
    internal Proposta EstadoAtual => new(busca.Text, Adicionar, Remover);
    internal event Action<Etiqueta?>? Editar;

    internal SeletorEtiquetasEmail(IReadOnlyList<Etiqueta> etiquetas, IReadOnlyList<Resumo> mensagens, IReadOnlyList<Marca> marcas,
        Proposta? proposta = null)
    {
        total = mensagens.Count;
        if (total == 0 || mensagens.Any(m => m.Chave.ContaId != mensagens[0].Chave.ContaId))
            throw new InvalidOperationException("Selecione mensagens de uma única conta para editar as etiquetas.");

        string conta = mensagens[0].Chave.ContaId;
        var comparador = mensagens[0].ComparadorEtiquetas;
        var presentes = mensagens.SelectMany(m => m.Etiquetas.Distinct(comparador))
            .CountBy(chave => chave, comparador).ToDictionary(comparador);
        var herdadas = marcas.Where(m => total == 1 && m.Herdada && m.Etiqueta.ContaId == conta)
            .Select(m => m.Etiqueta.Chave).ToHashSet(comparador);
        opcoes = etiquetas.Concat(marcas.Select(m => m.Etiqueta))
            .Where(e => e.ContaId == conta && !string.IsNullOrWhiteSpace(e.Chave) && !e.Chave.StartsWith('\\'))
            .DistinctBy(e => e.Chave, comparador).OrderByDescending(e => e.Tipo).ThenBy(e => e.Ordem)
            .ThenBy(e => e.Nome, StringComparer.CurrentCultureIgnoreCase)
            .Select((e, i) => new Opcao(e, i, presentes.GetValueOrDefault(e.Chave), total, herdadas.Contains(e.Chave)))
            .ToArray();
        if (proposta != null)
        {
            busca.Text = proposta.Busca;
            var incluir = proposta.Incluir.ToHashSet(comparador);
            var retirar = proposta.Retirar.ToHashSet(comparador);
            foreach (var opcao in opcoes)
                if (incluir.Contains(opcao.Etiqueta.Chave)) opcao.Marcada = true;
                else if (retirar.Contains(opcao.Etiqueta.Chave)) opcao.Marcada = false;
            if (proposta.Focar != null)
                lista.Loaded += (_, _) =>
                {
                    var alvo = lista.Items.OfType<Opcao>().FirstOrDefault(o => comparador.Equals(o.Etiqueta.Chave, proposta.Focar));
                    if (alvo != null) lista.ScrollIntoView(alvo);
                };
        }
        // Resolver a ambiguidade antes da pesquisa. A chave continua visível
        // mesmo quando o filtro deixa apenas uma das opções homônimas.
        var nomes = new Dictionary<string, Opcao>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var opcao in opcoes)
            if (!nomes.TryAdd(opcao.Etiqueta.Nome, opcao))
                nomes[opcao.Etiqueta.Nome].Homonima = opcao.Homonima = true;

        Spacing = 8;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(busca, "Pesquisar etiquetas por nome ou chave");
        AutomationProperties.SetAutomationId(busca, "EmailPesquisarEtiquetas");
        var pesquisar = new Grid();
        pesquisar.Children.Add(busca);
        pesquisar.Children.Add(new FontIcon { Glyph = Glifos.Pesquisar, Style = (Style)Application.Current.Resources["PmvniLupaPesquisa"] });
        var nova = new Button { Content = "Nova etiqueta", Style = (Style)Application.Current.Resources["PmvniBotaoTonalStyle"] };
        IconeDeAcao.SetGlifo(nova, Glifos.Adicionar);
        AutomationProperties.SetName(nova, "Nova etiqueta");
        AutomationProperties.SetAutomationId(nova, "EmailNovaEtiqueta");
        nova.Click += (_, _) => Editar?.Invoke(null);
        var topo = new Grid { ColumnSpacing = 8 };
        topo.ColumnDefinitions.Add(new());
        topo.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(nova, 1);
        topo.Children.Add(nova);
        topo.Children.Add(pesquisar);
        Children.Add(topo);

        AutomationProperties.SetName(lista, "Responsáveis e categorias");
        AutomationProperties.SetAutomationId(lista, "EmailOpcoesEtiquetas");
        lista.Style = EstiloEmailRecursos.Obter("PainelSeletorEmail");
        lista.ItemTemplate = EstiloEmailRecursos.Modelo("LinhaSeletorEmail");
        lista.Loaded += (_, _) => Movimento.Suspenso(lista);
        lista.ContainerContentChanging += Preparar;
        Children.Add(lista);
        vazio.Margin = new(4, 12, 4, 12);
        AutomationProperties.SetLiveSetting(vazio, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        Children.Add(vazio);
        orientacao.Text = total > 1
            ? $"Em {total} mensagens, marque para aplicar a todas e desmarque para remover de todas. O traço mantém cada mensagem como está."
            : opcoes.Any(o => o.Herdada)
                ? "Etiquetas herdadas vêm da conversa. Marque uma delas para atribuí-la diretamente a esta mensagem."
                : "Marque ou desmarque para alterar apenas esta mensagem.";
        orientacao.Margin = new(4, 2, 4, 0);
        Children.Add(orientacao);
        busca.TextChanged += (_, _) =>
        {
            Filtrar();
            Movimento.Faixa(lista);
        };
        Filtrar();
    }

    static TextBlock Legenda() => new()
    {
        Style = (Style)Application.Current.Resources["PmvniSecondaryTextStyle"],
        TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
    };

    void Filtrar()
    {
        var termo = busca.Text.Trim();
        // O diálogo é centralizado pelo conteúdo. Reaproveitar só a altura que
        // o catálogo ocupava antes da busca mantém o campo no lugar ao digitar.
        if (termo.Length == 0) lista.MinHeight = 0;
        else if (lista.MinHeight == 0)
            lista.MinHeight = Math.Min(lista.ActualHeight, lista.MaxHeight);
        vazio.MinHeight = Math.Max(0, lista.MinHeight - vazio.Margin.Top - vazio.Margin.Bottom);
        bool Inclui(string texto) => CultureInfo.CurrentCulture.CompareInfo.IndexOf(texto, termo,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        var linhas = opcoes.Where(o => Inclui(o.Etiqueta.Nome) || Inclui(o.Etiqueta.Chave)).ToList();
        for (int i = 0; i < linhas.Count; i++)
            linhas[i].InicioDeGrupo = i == 0 || linhas[i - 1].Etiqueta.Tipo != linhas[i].Etiqueta.Tipo;
        lista.ItemsSource = linhas;
        lista.Visibility = linhas.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        vazio.Visibility = linhas.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        vazio.Text = opcoes.Length == 0 ? "Esta conta ainda não tem etiquetas." : "Nenhuma etiqueta encontrada. Tente outro nome ou chave.";
        orientacao.Visibility = opcoes.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void Preparar(ListViewBase sender, ContainerContentChangingEventArgs e)
    {
        var item = e.ItemContainer;
        if (item.ContentTemplateRoot is not Border suporte) return;
        if (e.InRecycleQueue)
        {
            suporte.Tag = null;
            suporte.Child = null;
            return;
        }
        item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        item.Padding = new(4, 0, 8, 0);
        item.MinHeight = 34;
        item.IsTabStop = false;
        if (e.Item is not Opcao opcao) return;
        var escolha = CriarOpcao(opcao);
        AutomationProperties.SetName(item, AutomationProperties.GetName(escolha));
        escolha.Tag = e.ItemIndex;
        escolha.LosingFocus += NavegarComSetas;
        suporte.Tag = escolha;
        var amostra = new Border
        {
            Width = Tipografia.Glifo13, Height = Tipografia.Glifo13, CornerRadius = MotorInterface.RaioMarcador,
            Background = new SolidColorBrush(CoresEmail.CorEtiqueta(opcao.Etiqueta)),
            BorderThickness = MotorInterface.Borda, BorderBrush = (Brush)Application.Current.Resources["ControlStrokeColorDefaultBrush"]
        };
        var rotulo = Legenda();
        rotulo.Text = "Cor";
        var cor = new Button
        {
            Style = (Style)Application.Current.Resources["PmvniBarraButtonStyle"],
            Padding = MotorInterface.RecuoBotaoCompacto,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { amostra, rotulo } }
        };
        string dica = $"Alterar cor · {opcao.Etiqueta.Nome}" + (opcao.Homonima ? $" · {opcao.Etiqueta.Chave}" : "");
        AutomationProperties.SetAutomationId(cor, $"EmailCorEtiqueta{opcao.Indice}");
        AutomationProperties.SetName(cor, dica);
        ToolTipService.SetToolTip(cor, dica);
        cor.Click += (_, _) => Editar?.Invoke(opcao.Etiqueta);
        var linha = new Grid { ColumnSpacing = 4 };
        linha.ColumnDefinitions.Add(new());
        linha.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        Grid.SetColumn(cor, 1);
        linha.Children.Add(escolha);
        linha.Children.Add(cor);
        if (!opcao.InicioDeGrupo)
        {
            suporte.Child = linha;
            return;
        }

        // O título acompanha a primeira opção. Ele não ocupa uma parada de foco
        // própria quando o usuário passa de um grupo ao outro com as setas.
        var titulo = new TextBlock
        {
            Text = opcao.Etiqueta.Tipo == TipoEtiqueta.Responsavel ? "Responsáveis" : "Categorias",
            TextAlignment = TextAlignment.Left, FontWeight = Tipografia.PesoForte, FontSize = Tipografia.Corpo, Margin = new(0, 8, 0, 3)
        };
        suporte.Child = new StackPanel { Children = { titulo, linha } };
    }

    void NavegarComSetas(UIElement sender, LosingFocusEventArgs args)
    {
        // Entre dois grupos, a distância até outro botão visível atrás do diálogo
        // pode ser menor que até a caixa seguinte. Mantenha as setas na lista.
        if (sender is not CheckBox { Tag: int indice } ||
            args.Direction is not (FocusNavigationDirection.Up or FocusNavigationDirection.Down)) return;
        int proximo = indice + (args.Direction == FocusNavigationDirection.Up ? -1 : 1);
        if (proximo < 0) args.TrySetNewFocusedElement(busca);
        else if (proximo < lista.Items.Count && lista.ContainerFromIndex(proximo) is ListViewItem
            { ContentTemplateRoot: Border { Tag: CheckBox vizinha } } && !ReferenceEquals(vizinha, args.NewFocusedElement))
            args.TrySetNewFocusedElement(vizinha);
    }

    CheckBox CriarOpcao(Opcao opcao)
    {
        var etiqueta = opcao.Etiqueta;
        var linha = new Grid { ColumnSpacing = 8 };
        linha.ColumnDefinitions.Add(new());
        linha.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        string descricao = $"{(etiqueta.Tipo == TipoEtiqueta.Responsavel ? "Responsável" : "Categoria")} · {etiqueta.Nome}";
        var selo = CoresEmail.Amostra(etiqueta);
        if (opcao.Homonima)
        {
            descricao += $" · {etiqueta.Chave}";
            var chave = Legenda();
            chave.Text = etiqueta.Chave;
            chave.Margin = new(2, 0, 0, 0);
            linha.Children.Add(new StackPanel { Spacing = 1, Margin = new(0, 3, 0, 3), Children = { selo, chave } });
        }
        else linha.Children.Add(selo);
        var estado = Legenda();
        var simbolo = new FontIcon { FontSize = Tipografia.Glifo13 };
        var identificacao = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Spacing = 6, Children = { simbolo, estado }
        };
        Grid.SetColumn(identificacao, 1);
        linha.Children.Add(identificacao);
        var escolha = new CheckBox
        {
            // Apenas a seleção originalmente mista precisa da opção de voltar ao traço.
            Content = linha, IsThreeState = opcao.Parcial, IsChecked = opcao.Marcada,
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(escolha, descricao);
        AutomationProperties.SetAutomationId(escolha, $"EmailEtiquetaOpcao{opcao.Indice}");
        void Atualizar(object? sender, RoutedEventArgs? args)
        {
            opcao.Marcada = escolha.IsChecked;
            estado.Text = opcao.Estado;
            if (args != null) Movimento.Suspenso(identificacao);
            simbolo.Glyph = opcao.Adicionar ? Glifos.Adicionar : opcao.Remover ? Glifos.Fechar :
                opcao.Herdada ? Glifos.Vinculo : "";
            simbolo.Visibility = string.IsNullOrEmpty(simbolo.Glyph) ? Visibility.Collapsed : Visibility.Visible;
            AutomationProperties.SetHelpText(escolha, opcao.Herdada ? "Herdada da conversa. " + estado.Text : estado.Text);
        }
        escolha.Checked += Atualizar;
        escolha.Unchecked += Atualizar;
        escolha.Indeterminate += Atualizar;
        Atualizar(null, null);
        return escolha;
    }
}
