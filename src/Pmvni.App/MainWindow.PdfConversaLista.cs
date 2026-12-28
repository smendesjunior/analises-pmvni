using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    ObservableCollection<TurnoPdf> turnosExibidosPdf = [];
    (HistoricoPdf Documento, int Conversa, int Vista, string Filtro)? vistaExibidaPdf;
    readonly Dictionary<Border, Action> atualizarMarcasPdf = [];
    bool alinhamentoPdfPendente;
    bool alinhamentoPdfAgendado;

    void PrepararConversaPdf()
    {
        CartoesConversaPdf.ElementPrepared += (_, e) =>
        {
            var cartao = (Border)e.Element;
            atualizarMarcasPdf[cartao] = PrepararCartaoPdf(cartao, turnosExibidosPdf[e.Index], VistaPdf.SelectedIndex);
        };
        CartoesConversaPdf.ElementClearing += (_, e) =>
        {
            var cartao = (Border)e.Element;
            atualizarMarcasPdf.Remove(cartao);
            // O contêiner pode voltar para outro turno. Libere o texto rico e os comandos do anterior.
            cartao.Child = null;
        };
        void Filtrar(string texto)
        {
            filtroDoHistoricoPdf = texto.Trim();
            BuscaConversaPdf.Text = filtroDoHistoricoPdf;
            ExibirConversaPdf();
        }
        BuscaConversaPdf.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            Filtrar(BuscaConversaPdf.Text);
        };
        BotaoDaPrancha(AcoesFiltroConversaPdf, "Filtrar", () => Filtrar(BuscaConversaPdf.Text));
        BotaoDaPrancha(AcoesFiltroConversaPdf, "Limpar", () => Filtrar(""));

        // Uma consulta pode terminar quando o assistente está recolhido ou em outra página.
        PainelPdf.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => AgendarAlinhamentoPdf());
        LateralPdf.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => AgendarAlinhamentoPdf());
        RolagemPdf.SizeChanged += (_, _) => AgendarAlinhamentoPdf();
    }

    void AtualizarTurnosPdf(int vista, bool tinhaCalculo)
    {
        bool pesquisa = vista is 1 or 2;
        var destino = (historicoPdf, historicoPdf.Conversa, vista, pesquisa ? filtroDoHistoricoPdf : "");
        bool mudouVista = vistaExibidaPdf != destino;
        FiltroConversaPdf.Visibility = pesquisa ? Visibility.Visible : Visibility.Collapsed;
        if (pesquisa && mudouVista) BuscaConversaPdf.Text = filtroDoHistoricoPdf;

        // Só a apresentação do histórico é invertida. A faixa continua consultando a ordem cronológica.
        var lista = vista is 0 or 1 or 2 ? TurnosDaVistaPdf(vista).ToList() : [];
        if (pesquisa) lista.Reverse();
        bool novaResposta = lista.Count > 0 && !ReferenceEquals(lista[^1], turnosExibidosPdf.LastOrDefault());
        if (mudouVista)
        {
            vistaExibidaPdf = destino;
            turnosExibidosPdf = new(lista);
            CartoesConversaPdf.ItemsSource = turnosExibidosPdf;
            if (pesquisa) RolagemPdf.ChangeView(null, 0, null, true);
        }
        else
        {
            // Inserir uma ou duas respostas, excluir ou desmarcar não deve recriar os demais cartões.
            // Use identidade porque dois registros distintos podem ter o mesmo conteúdo.
            int inicio = 0, fim = 0;
            int limite = Math.Min(lista.Count, turnosExibidosPdf.Count);
            while (inicio < limite && ReferenceEquals(lista[inicio], turnosExibidosPdf[inicio])) inicio++;
            while (inicio + fim < limite && ReferenceEquals(lista[^(fim + 1)], turnosExibidosPdf[^(fim + 1)])) fim++;
            while (turnosExibidosPdf.Count > inicio + fim) turnosExibidosPdf.RemoveAt(turnosExibidosPdf.Count - fim - 1);
            for (int i = inicio; i < lista.Count - fim; i++) turnosExibidosPdf.Insert(i, lista[i]);
            // Estado é mutável. Só os cartões materializados precisam sincronizar seus comandos.
            foreach (var atualizar in atualizarMarcasPdf.Values) atualizar();
        }
        CartoesConversaPdf.Visibility = lista.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (vista != 0 || lista.Count == 0) alinhamentoPdfPendente = false;
        else if (mudouVista || novaResposta || tinhaCalculo) AlinharConversaPdf();
    }

    void AlinharConversaPdf()
    {
        alinhamentoPdfPendente = true;
        AgendarAlinhamentoPdf();
    }

    void AgendarAlinhamentoPdf()
    {
        if (!alinhamentoPdfPendente || alinhamentoPdfAgendado) return;
        alinhamentoPdfAgendado = DispatcherQueue.TryEnqueue(() =>
        {
            alinhamentoPdfAgendado = false;
            if (fechada || !alinhamentoPdfPendente || VistaPdf.SelectedIndex != 0 ||
                PainelPdf.Visibility != Visibility.Visible || LateralPdf.Visibility != Visibility.Visible ||
                RolagemPdf.ActualHeight <= 0) return;
            alinhamentoPdfPendente = false;
            // Resolva o destino atual, nunca um contêiner capturado antes da reciclagem.
            // O formulário vai ao fim. Uma resposta longa começa pela pergunta e pela conclusão.
            var alvo = RodapeCalculoPdf.Child ?? CartoesConversaPdf.GetOrCreateElement(turnosExibidosPdf.Count - 1);
            alvo.UpdateLayout();
            alvo.StartBringIntoView(new BringIntoViewOptions
            {
                VerticalAlignmentRatio = RodapeCalculoPdf.Child == null ? 0 : 1,
                AnimationDesired = false
            });
        });
    }
}
