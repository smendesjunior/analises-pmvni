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
    readonly DispatcherTimer alinharPdf = new() { Interval = TimeSpan.FromMilliseconds(25) };
    int tentativasAlinhamentoPdf;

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
        alinharPdf.Tick += (_, _) => PosicionarConversaPdf();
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
        tentativasAlinhamentoPdf = 0;
        alinhamentoPdfPendente = true;
        AgendarAlinhamentoPdf();
    }

    void AgendarAlinhamentoPdf()
    {
        if (alinhamentoPdfPendente && !alinharPdf.IsEnabled) alinharPdf.Start();
    }

    void PosicionarConversaPdf()
    {
        if (fechada || !alinhamentoPdfPendente || VistaPdf.SelectedIndex != 0 ||
            PainelPdf.Visibility != Visibility.Visible || LateralPdf.Visibility != Visibility.Visible ||
            RolagemPdf.ActualHeight <= 0)
        {
            alinharPdf.Stop();
            return;
        }

        // O StackLayout ainda estima a altura dos cartões fora da tela. Depois de inserir
        // várias respostas ele pode reciclar o alvo antes de concluir o BringIntoView.
        RolagemPdf.UpdateLayout();
        int ultimo = turnosExibidosPdf.Count - 1;
        bool formulario = RodapeCalculoPdf.Child != null;
        if (!formulario && ultimo >= 0 && tentativasAlinhamentoPdf == 0 &&
            CartoesConversaPdf.TryGetElement(ultimo) == null)
        {
            tentativasAlinhamentoPdf++;
            var cartao = CartoesConversaPdf.GetOrCreateElement(ultimo);
            cartao.UpdateLayout();
            cartao.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
            return;
        }

        // Confira a posição medida no quadro seguinte, sem reter um cartão reciclado.
        // Vá ao fim para o formulário ou para materializar o último cartão, e ao início
        // da pergunta quando a resposta for maior que a área de leitura.
        double destino = RolagemPdf.ScrollableHeight;
        bool medido = formulario || ultimo < 0;
        if (!medido && CartoesConversaPdf.TryGetElement(ultimo) is Border { Child: not null, ActualHeight: > 0 } alvo)
        {
            double topo = alvo.TransformToVisual(RolagemPdf).TransformPoint(default).Y;
            destino = Math.Clamp(RolagemPdf.VerticalOffset + topo, 0, destino);
            medido = topo < RolagemPdf.ViewportHeight && topo + alvo.ActualHeight > 0;
        }
        if (!medido || Math.Abs(destino - RolagemPdf.VerticalOffset) >= 2)
        {
            if (++tentativasAlinhamentoPdf <= 8)
            {
                RolagemPdf.ChangeView(null, destino, null, true);
                return;
            }
        }
        alinhamentoPdfPendente = false;
        alinharPdf.Stop();
    }
}
