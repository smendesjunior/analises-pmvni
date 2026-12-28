using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

/// <summary>Página do módulo Relatórios. Só a parte visual: quem a dirige (abrir, recompor, zoom, exportar) é a janela, pelos
/// elementos <c>internal</c>. Trocar de módulo mantém as folhas até o fechamento do relatório.</summary>
public sealed partial class PaginaRelatorios : UserControl
{
    public PaginaRelatorios()
    {
        InitializeComponent();
        AlcaSecoes.Alvo = PainelNavegacao;
        // Tela inicial à vista: o painel de seções (vazio) fica escondido e o subtítulo do cabeçalho fala do que dá para fazer; enquanto
        // o relatório abre, a tela inicial permanece visível e a camada transparente intercepta os cliques.
        TextoVazio.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => AtualizarTelaInicial());
        Espera.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => AtualizarTelaInicial());
        AtualizarTelaInicial();
        ListaNavegacao.LayoutUpdated += (_, _) => AtualizarRodape();
        foreach (var aba in AbasPainel.Items) FaixaDeOpcoes.AjustarIndicador(aba);
    }

    // Close é definitivo. O substituto só ganha um controlador quando outro relatório for aberto.
    internal void FecharFolhas()
    {
        var anterior = Navegador;
        var novo = new WebView2 { DefaultBackgroundColor = anterior.DefaultBackgroundColor, Opacity = 0 };
        const string fundo = "BrushForThemeBackgroundColor";
        novo.Resources[fundo] = anterior.Resources[fundo];
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(novo, "Folhas do relatório");
        AreaCentral.Children[AreaCentral.Children.IndexOf(anterior)] = novo;
        Navegador = novo;
        AtualizarTelaInicial();
        anterior.Close();
    }

    void AtualizarTelaInicial()
    {
        var vazio = TextoVazio.Visibility == Visibility.Visible;
        var esperando = Espera.Visibility == Visibility.Visible;
        // Preserve a largura da folha durante a abertura, sem deixar focáveis os controles escondidos.
        ConteudoNavegacao.Visibility = vazio ? Visibility.Collapsed : Visibility.Visible;
        Navegador.IsTabStop = !vazio;
        Navegador.IsHitTestVisible = !vazio;
        TextoVazio.IsHitTestVisible = !esperando;
        SubtituloModulo.Text = vazio ? "Crie, importe ou abra relatórios de análise." : "Edite as seções e revise o relatório do processo.";
    }

    internal static Style EstiloDoTitulo(bool secao) =>
        (Style)Application.Current.Resources[secao ? "PmvniAjusteTitulo" : "PmvniTextoCorpo"];

    (int Inicial, int Final, int Total)? faixaDoRodape;

    internal int TotalItensFiltrados
    {
        get;
        set
        {
            // Dois filtros podem ter o mesmo total, mas incluir cabeçalhos diferentes.
            field = value;
            faixaDoRodape = null;
        }
    }

    void AoDimensionarSecoes(object sender, SizeChangedEventArgs e)
    {
        // A altura já exclui as abas e o rodapé. A lista conserva espaço para um item com etiqueta.
        // Em janelas muito baixas, filtros e resultados podem dividir o espaço restante.
        var altura = e.NewSize.Height;
        PainelFiltros.MaxHeight = altura - Math.Min(3 * MotorInterface.Altura, altura / 2);
    }

    void AtualizarRodape()
    {
        if (Visibility != Visibility.Visible || PainelNavegacao.Visibility != Visibility.Visible ||
            ConteudoNavegacao.Visibility != Visibility.Visible || ListaNavegacao.Visibility != Visibility.Visible ||
            ListaNavegacao.ItemsPanelRoot is not ItemsStackPanel painel) return;
        var total = ListaNavegacao.Items.Count;
        var primeiro = Math.Max(0, painel.FirstVisibleIndex);
        var ultimo = Math.Min(total, painel.LastVisibleIndex + 1);
        if (faixaDoRodape == (primeiro, ultimo, total)) return;
        faixaDoRodape = (primeiro, ultimo, total);
        int primeiroItem = 0, ultimoItem = 0;
        for (var i = primeiro; i < ultimo; i++)
        {
            if (ListaNavegacao.Items[i] is not ItemNavegacao { OrdemNoFiltro: > 0 } item) continue;
            if (primeiroItem == 0) primeiroItem = item.OrdemNoFiltro;
            ultimoItem = item.OrdemNoFiltro;
        }
        var texto = primeiroItem > 0 ? $"Itens {primeiroItem:00}–{ultimoItem:00} de {TotalItensFiltrados}" : "";
        if (ContagemNavegacao.Text != texto) ContagemNavegacao.Text = texto;
        MaisItens.IsEnabled = ultimo > 0 && ultimo < total;
        var motivo = MaisItens.IsEnabled ? null : total == 0 ? "Não há itens para mostrar." : "O fim da lista já está à vista.";
        if (Dicas.De(MaisItens) is not { } dica || dica.Motivo != motivo)
            Dicas.Aplicar(MaisItens, "Ver mais itens", "Rola a lista até os próximos itens.", motivo: motivo);
    }

    void AvancarNavegacao(object sender, RoutedEventArgs e)
    {
        if (ListaNavegacao.ItemsPanelRoot is ItemsStackPanel painel && painel.LastVisibleIndex + 1 < ListaNavegacao.Items.Count)
            ListaNavegacao.ScrollIntoView(ListaNavegacao.Items[painel.LastVisibleIndex + 1], ScrollIntoViewAlignment.Leading);
    }

    /// <summary>Clique na etiqueta de situação de um item da lista de seções: a janela abre o menu das situações junto dela.</summary>
    internal event Action<ItemNavegacao, FrameworkElement>? EtiquetaClicada;

    void AoClicarEtiqueta(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ItemNavegacao item } alvo) EtiquetaClicada?.Invoke(item, alvo);
    }

    /// <summary>Clique na seta de uma seção da lista: a janela recolhe ou expande os itens dela.</summary>
    internal event Action<ItemNavegacao>? SecaoAlternada;

    void AoClicarChevron(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ItemNavegacao item }) SecaoAlternada?.Invoke(item);
    }
}
