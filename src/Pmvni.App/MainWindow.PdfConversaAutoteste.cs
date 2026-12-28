using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    async Task AguardarListaPdfAsync(Func<bool> pronto, string erro)
    {
        for (int i = 0; i < 100; i++)
        {
            await Task.Delay(30);
            if (pronto()) return;
        }
        throw new InvalidOperationException($"{erro} Vista {VistaPdf.SelectedIndex}, " +
            $"{atualizarMarcasPdf.Count}/{CartoesConversaPdf.ItemsSourceView.Count} cartões, " +
            $"rolagem {RolagemPdf.VerticalOffset:0}/{RolagemPdf.ScrollableHeight:0}, " +
            $"altura {RolagemPdf.ViewportHeight:0}, painel {PainelPdf.Visibility}/{LateralPdf.Visibility}, " +
            $"alinhamento pendente {alinhamentoPdfPendente}, tentativas {tentativasAlinhamentoPdf}.");
    }

    async Task<Border> AguardarCartaoPdfAsync(int indice, bool alinharTopo = false)
    {
        // Não use GetOrCreateElement no teste. O próprio leitor deve materializar e posicionar a resposta.
        await AguardarListaPdfAsync(() =>
        {
            // A próxima rolagem manual só deve começar após o posicionamento automático.
            if (alinhamentoPdfPendente && VistaPdf.SelectedIndex == 0) return false;
            if (CartoesConversaPdf.TryGetElement(indice) is not Border { Child: not null, ActualHeight: > 0 } cartao) return false;
            double topo = cartao.TransformToVisual(RolagemPdf).TransformPoint(default).Y;
            return alinharTopo ? Math.Abs(topo) < 3 : topo < RolagemPdf.ViewportHeight && topo + cartao.ActualHeight > 0;
        }, $"O cartão {indice} da conversa PDF não entrou em vista.");
        return (Border)CartoesConversaPdf.TryGetElement(indice);
    }

    async Task ConferirVirtualizacaoConversaPdfAsync()
    {
        var anterior = historicoPdf;
        string filtro = filtroDoHistoricoPdf;
        const int total = 200;
        int preparados = 0;
        void Preparado(ItemsRepeater _, ItemsRepeaterElementPreparedEventArgs e) => preparados++;
        static Button Botao(FrameworkElement painel, string nome) =>
            NosDe(painel).OfType<Button>().Single(b => Equals(b.Content, nome));
        static void Acionar(FrameworkElement painel, string nome) => new ButtonAutomationPeer(Botao(painel, nome)).Invoke();
        void ConferirQuantidade(int esperado)
        {
            int realizados = Enumerable.Range(0, esperado).Count(i => CartoesConversaPdf.TryGetElement(i) != null);
            if (CartoesConversaPdf.ItemsSourceView.Count != esperado || realizados == 0 || realizados >= total / 4 ||
                preparados >= total || atualizarMarcasPdf.Count >= total / 4)
                throw new InvalidOperationException($"A conversa PDF realizou {realizados}/{esperado} cartões e preparou {preparados}.");
        }

        CartoesConversaPdf.ElementPrepared += Preparado;
        try
        {
            historicoPdf = new HistoricoPdf();
            for (int i = 0; i < total; i++)
                historicoPdf.Turnos.Add(new($"Pergunta {i}", string.Concat(Enumerable.Repeat("**Evidência:** linha da planta.\n\n",
                    i == total - 1 ? 120 : 1 + i % 4)), "Leitor", [], DateTimeOffset.Now, 0) { Consulta = true });
            ExibirConversaPdf();
            await AguardarCartaoPdfAsync(total - 1, alinharTopo: true);
            ConferirQuantidade(total);

            RolagemPdf.ChangeView(null, 0, null, true);
            var primeiro = await AguardarCartaoPdfAsync(0, alinharTopo: true);
            ConferirQuantidade(total);
            var conteudo = primeiro.Child;
            var marcar = Botao(primeiro, "Marcar");
            new ButtonAutomationPeer(marcar).Invoke();
            await AguardarListaPdfAsync(() => historicoPdf.Turnos[0].Estado == "Revisar", "Marcar atingiu a resposta errada.");
            if (conteudo != primeiro.Child || CartoesConversaPdf.TryGetElement(0) != primeiro ||
                Botao(primeiro, "Desmarcar") != marcar || historicoPdf.Turnos[^1].Estado != "")
                throw new InvalidOperationException("A marca recriou o texto ou afetou outro turno.");
            NosDe(primeiro).OfType<ComboBox>().Single().SelectedItem = "Corrigido";

            RolagemPdf.ChangeView(null, RolagemPdf.ScrollableHeight, null, true);
            var ultimo = await AguardarCartaoPdfAsync(total - 1);
            ConferirQuantidade(total);
            if (NosDe(ultimo).OfType<ComboBox>().Any() || historicoPdf.Turnos[0].Estado != "Corrigido")
                throw new InvalidOperationException("A reciclagem trocou o estado de acompanhamento.");
            var fonte = CartoesConversaPdf.ItemsSource;
            var textoAnterior = ultimo.Child;
            historicoPdf.Turnos.Add(CriarCalculoPdf("Áreas", [2.5, 4], [], null, 0));
            ExibirConversaPdf();
            if (!ReferenceEquals(fonte, CartoesConversaPdf.ItemsSource) || textoAnterior != ultimo.Child)
                throw new InvalidOperationException("Acrescentar uma resposta substituiu a conversa ou recriou o turno anterior.");
            var calculo = await AguardarCartaoPdfAsync(total);
            ConferirQuantidade(total + 1);
            Acionar(calculo, "Ajustar valores");
            await AguardarListaPdfAsync(() => RodapeCalculoPdf.Child is StackPanel &&
                Math.Abs(RolagemPdf.VerticalOffset - RolagemPdf.ScrollableHeight) < 3, "O formulário de cálculo ficou fora de vista.");
            VistaPdf.SelectedIndex = 1;
            var marcado = await AguardarCartaoPdfAsync(0);
            if (CartoesConversaPdf.ItemsSourceView.Count != 1 || RodapeCalculoPdf.Child != null ||
                !Equals(NosDe(marcado).OfType<ComboBox>().Single().SelectedItem, "Corrigido"))
                throw new InvalidOperationException("A lista de marcados perdeu a revisão após a rolagem.");
            BuscaConversaPdf.Text = "Corrigido";
            Acionar(AcoesFiltroConversaPdf, "Filtrar");
            await AguardarListaPdfAsync(() => filtroDoHistoricoPdf == "Corrigido", "O filtro não foi aplicado.");
            marcado = await AguardarCartaoPdfAsync(0);
            NosDe(marcado).OfType<ComboBox>().Single().SelectedItem = "Confirmar";
            await AguardarListaPdfAsync(() => CartoesConversaPdf.ItemsSourceView.Count == 0, "O filtro manteve uma marca antiga.");
            Acionar(AcoesFiltroConversaPdf, "Limpar");
            marcado = await AguardarCartaoPdfAsync(0);
            Acionar(marcado, "Desmarcar");
            await AguardarListaPdfAsync(() => CartoesConversaPdf.ItemsSourceView.Count == 0, "Desmarcar manteve o cartão.");
            VistaPdf.SelectedIndex = 2;
            var recente = await AguardarCartaoPdfAsync(0);
            Acionar(recente, "Excluir do histórico");
            await AguardarListaPdfAsync(() => CartoesConversaPdf.ItemsSourceView.Count == total, "Excluir não atualizou o histórico.");
            if (historicoPdf.Turnos[^1].Pergunta != $"Pergunta {total - 1}")
                throw new InvalidOperationException("O histórico não começou pela consulta mais recente.");
            MostrarLateralPdf(false);
            VistaPdf.SelectedIndex = 0;
            await Task.Yield();
            MostrarLateralPdf();
            await AguardarCartaoPdfAsync(total - 1, alinharTopo: true);
            ConferirQuantidade(total);
        }
        finally
        {
            CartoesConversaPdf.ElementPrepared -= Preparado;
            historicoPdf = anterior;
            filtroDoHistoricoPdf = filtro;
            VistaPdf.SelectedIndex = 0;
            ExibirConversaPdf();
        }
    }
}
