using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

/// <summary>Módulo Acompanhamento de processos: só a casca; a janela preenche e reage (MainWindow.Acompanhamento.cs).</summary>
public sealed partial class PaginaAcompanhamento : UserControl
{
    // Uma aba pode ter muitas opções de status e de aprovação. Mesmo ao reabrir o resumo
    // em tela baixa, só ele rola se passar do espaço que sobra entre a busca e a tabela.
    void AoDimensionarPagina(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e)
    {
        var recuo = RaizPagina.Padding;
        var margem = RolagemResumo.Margin;
        var disponivel = RaizPagina.ActualHeight - recuo.Top - recuo.Bottom - margem.Top - margem.Bottom
            - BuscaEAvisos.ActualHeight - LinhaTabela.MinHeight;
        RolagemResumo.MaxHeight = Math.Max(0, disponivel);
    }

    // Em telas baixas, reserva espaço para pelo menos duas linhas de processo e mantém a contagem à vista.
    void AoDimensionarTabela(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e)
    {
        var compacta = e.NewSize.Height < 242;
        TituloLista.Visibility = compacta ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;
        ContagemCompacta.Visibility = compacta ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;
    }

    void AoDimensionarCartoes(object sender, Microsoft.UI.Xaml.SizeChangedEventArgs e) => DistribuirCartoes();

    internal void DistribuirCartoes()
    {
        int quantidade = CartoesStatus.Children.Count;
        if (quantidade == 0) return;
        int limite = BarraAndamento.Visibility==Microsoft.UI.Xaml.Visibility.Collapsed?quantidade:Math.Max(3,(quantidade+1)/2);
        int colunas = Math.Clamp((int)((CartoesStatus.ActualWidth + 9) / 225), 1, Math.Min(limite,quantidade));
        while (CartoesStatus.ColumnDefinitions.Count < colunas) CartoesStatus.ColumnDefinitions.Add(new ColumnDefinition());
        while (CartoesStatus.ColumnDefinitions.Count > colunas) CartoesStatus.ColumnDefinitions.RemoveAt(colunas);
        int linhas = (quantidade + colunas - 1) / colunas;
        while (CartoesStatus.RowDefinitions.Count < linhas) CartoesStatus.RowDefinitions.Add(new RowDefinition { Height = Microsoft.UI.Xaml.GridLength.Auto });
        while (CartoesStatus.RowDefinitions.Count > linhas) CartoesStatus.RowDefinitions.RemoveAt(linhas);
        for (int i = 0; i < quantidade; i++)
        {
            var cartao = (Microsoft.UI.Xaml.FrameworkElement)CartoesStatus.Children[i];
            Grid.SetRow(cartao, i / colunas);
            Grid.SetColumn(cartao, i % colunas);
        }
    }

    public PaginaAcompanhamento()
    {
        InitializeComponent();
        BarraBusca.Padding = new(0);
        BarraBusca.CornerRadius = new(17);
    }
}
