using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Correio;

namespace Pmvni.App;

public sealed partial class PaginaCorreio
{
    readonly FimDaLista fimDaLista = new();
    ScrollViewer? visorDaLista;
    CancellationTokenSource? navegacaoDaRolagem;
    internal bool PaginacaoPreparada => !carregando && navegacaoDaRolagem != null && navegacaoDaRolagem == transicao;

    void ObservarFimDaLista(object sender, RoutedEventArgs e)
    {
        if (visorDaLista != null) visorDaLista.ViewChanged -= AoRolarMensagens;
        visorDaLista = Rolagem(Lista);
        if (visorDaLista == null) return;
        // Mantenha a primeira linha visível mesmo se surgirem não lidos acima dela.
        visorDaLista.VerticalAnchorRatio = 0;
        visorDaLista.ViewChanged += AoRolarMensagens;
        PrepararPaginacao();
    }

    void SoltarPaginacao()
    {
        Lista.Loaded -= ObservarFimDaLista;
        if (visorDaLista != null) visorDaLista.ViewChanged -= AoRolarMensagens;
        visorDaLista = null;
        navegacaoDaRolagem = null;
    }

    void PrepararPaginacao()
    {
        navegacaoDaRolagem = null;
        if (visorDaLista == null || transicao == null || carregando) return;
        var atual = transicao;
        // Use a mesma fila de RestaurarLista, logo após a restauração. A fila
        // de baixa prioridade podia perder a primeira descida com a janela ocupada.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!Ativa || carregando || transicao != atual || visorDaLista == null) return;
            fimDaLista.Reiniciar(visorDaLista.VerticalOffset, visorDaLista.ScrollableHeight);
            navegacaoDaRolagem = atual;
        });
    }

    void AoRolarMensagens(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (sender is not ScrollViewer visor || visorDaLista != visor || !PaginacaoPreparada || !Ativa) return;
        if (atualizandoLista || operacao != null || paginaAuxiliar != 0 || !Lista.IsLoaded || linhas.Count == 0 ||
            Mais.Visibility != Visibility.Visible || Paineis.Visibility != Visibility.Visible ||
            PainelLista.Visibility != Visibility.Visible)
        {
            fimDaLista.Reiniciar(visor.VerticalOffset, visor.ScrollableHeight);
            return;
        }
        // Mesmo caminho do botão: um único lote por vez. Uma troca de aba, pasta
        // ou módulo cancela o carregamento pelo token de NavegarAsync.
        if (fimDaLista.Chegou(visor.VerticalOffset, visor.ScrollableHeight, e.IsIntermediate))
            CarregarMais();
    }
}
