using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Imoveis;

namespace Pmvni.App;

public sealed record LinhaAtividadePdm(AtividadePdm Item, string Situacao, Style Estilo)
{
    // A ressalva sobre 55.1 não identifica uma célula no Anexo V. Não mude a situação do grupo.
    public string Descricao => Item.Cnae == "55.10-8"
        ? Item.Atividade + " · Confira com o Município a ressalva sobre o CNAE 55.1 na Lei 1.507/2022."
        : Item.Atividade;
}

public sealed partial class ConsultaUsosPdm : UserControl
{
    readonly Dictionary<string, (string Texto, Style Estilo)> situacoes = new();

    public ConsultaUsosPdm() => InitializeComponent();

    internal void Carregar(ZonaPdm zona)
    {
        DefinirColunas(Cabecalho);
        Filtro.Items.Add(new ComboBoxItem { Content = "Todos os grupos" });
        var porGrupo = UsosPdm.Consultar("").Select(a => a.Grupo).ToHashSet();
        foreach (var categoria in UsosPdm.Grupos.GroupBy(g => g.Categoria))
        {
            var faixa = new Grid { Style = VisualDialogos.Estilo("PmvniCabecalhoProcessos"),
                Padding = new Thickness(10, 6, 10, 6), CornerRadius = new CornerRadius(6) };
            faixa.Children.Add(VisualDialogos.Texto(categoria.Key, "BodyStrongTextBlockStyle"));
            Grupos.Children.Add(faixa);
            foreach (var grupo in categoria)
            {
                var uso = UsosPdm.Situacao(zona, grupo.Sigla);
                var estilo = VisualDialogos.Estilo(uso?.Tom switch
                {
                    "ok" => "PmvniUsoPermitido",
                    "erro" => "PmvniUsoProibido",
                    "alerta" => "PmvniUsoCondicionado",
                    _ => "PmvniPainelValorForte"
                });
                var texto = uso?.Valor ?? "A conferir";
                situacoes[grupo.Sigla] = (texto, estilo);
                var nome = $"{grupo.Sigla} · {grupo.Nome}";
                var titulo = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                if (porGrupo.Contains(grupo.Sigla))
                {
                    var opcao = new ComboBoxItem { Content = nome, Tag = grupo.Sigla };
                    Filtro.Items.Add(opcao);
                    // Mantenha o número junto da última palavra ao reduzir a janela.
                    var rotulo = char.IsAsciiDigit(nome[^1]) ? nome[..^2] + "\u00A0" + nome[^1] : nome;
                    var link = new HyperlinkButton
                    {
                        Content = VisualDialogos.Texto(rotulo, "BodyStrongTextBlockStyle"),
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Padding = new Thickness(0)
                    };
                    var acao = $"Consultar atividades de {nome}";
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(link, acao);
                    ToolTipService.SetToolTip(link, acao);
                    link.Click += (_, _) =>
                    {
                        Busca.Text = "";
                        Filtro.SelectedItem = opcao;
                        Abas.SelectedItem = AbaCnae;
                        Busca.Focus(FocusState.Programmatic);
                    };
                    titulo.Children.Add(link);
                }
                else titulo.Children.Add(VisualDialogos.Texto(nome, "BodyStrongTextBlockStyle"));
                titulo.Children.Add(VisualDialogos.Texto(grupo.Artigo, "PmvniSecondaryTextStyle"));
                var linha = new Grid { Style = VisualDialogos.Estilo("PmvniLinhaProcesso"),
                    Padding = new Thickness(10, 10, 10, 10) };
                DefinirColunas(linha);
                linha.Children.Add(titulo);
                void Celula(int coluna, TextBlock valor)
                {
                    Grid.SetColumn(valor, coluna);
                    linha.Children.Add(valor);
                }
                Celula(1, VisualDialogos.Texto(grupo.Descricao, "PmvniPainelValor"));
                Celula(2, VisualDialogos.Texto(grupo.Exemplos, "PmvniPainelValor"));
                Celula(3, new TextBlock { Text = texto, Style = estilo });
                Grupos.Children.Add(linha);
            }
        }
        Filtro.Items.Add(new ComboBoxItem { Content = "Sem grupo", Tag = "*" });
        Filtro.SelectedIndex = 0;
        Abas.SelectedItem = Abas.Items[0];
        Sugestao.Click += (_, _) =>
        {
            if (Sugestao.Tag is string cnae) Busca.Text = cnae;
            Busca.Focus(FocusState.Programmatic);
        };
        Filtro.SelectionChanged += (_, _) => Filtrar();
        Busca.TextChanged += (_, _) => Filtrar();
        Abas.SelectionChanged += (_, _) =>
        {
            var mostrarCnae = Abas.SelectedItem == AbaCnae;
            Resumo.Visibility = mostrarCnae ? Visibility.Collapsed : Visibility.Visible;
            Detalhes.Visibility = mostrarCnae ? Visibility.Visible : Visibility.Collapsed;
            if (mostrarCnae && Resultados.ItemsSource is null) Filtrar();
        };
    }

    static void DefinirColunas(Grid linha)
    {
        foreach (var peso in new[] { 1.95, 2.95, 2.3, 1.1 })
            linha.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(peso, GridUnitType.Star) });
    }

    void Filtrar()
    {
        var grupo = (Filtro.SelectedItem as ComboBoxItem)?.Tag as string;
        var itens = UsosPdm.Consultar(Busca.Text, grupo);
        var neutro = VisualDialogos.Estilo("PmvniPainelValor");
        Resultados.ItemsSource = itens.Select(a => situacoes.TryGetValue(a.Grupo, out var uso)
            ? new LinhaAtividadePdm(a, uso.Texto, uso.Estilo)
            : new LinhaAtividadePdm(a, a.Grupo == "*" ? "Lei específica" : "A conferir", neutro)).ToList();
        Vazio.Visibility = itens.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (itens.Count == 0)
        {
            var codigo = grupo is null ? UsosPdm.SugerirCodigoMaisAmplo(Busca.Text) : null;
            Mensagem.Text = codigo is null ? "Nenhuma atividade encontrada. Tente outro termo ou grupo."
                : "Este código não consta no Anexo III. Consulte a categoria mais ampla como referência.";
            Sugestao.Visibility = codigo is null ? Visibility.Collapsed : Visibility.Visible;
            Sugestao.Tag = codigo;
            Sugestao.Content = $"Consultar CNAE {codigo}";
        }
        Contagem.Text = (itens.Count == 1 ? "1 atividade" : $"{itens.Count} atividades")
            + (itens.Any(a => a.Grupo == "*") ? " · As duas subclasses sem grupo seguem legislação específica de telecomunicações." : "");
    }
}
