using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    const string NotaDasVersoes = "As médias exigem três medições válidas em entregas de tentativa única com 15 grupos e revisão integral confirmados. " +
        "Os tokens incluem entrada e saída registradas. A variação da cota pode incluir outros usos da mesma conta. " +
        "As revisões têm amostra própria. Compare projetos de complexidade semelhante.";

    static (ContentDialog Dialogo, ComboBox? Selecao) DialogoDeIndicadores(PainelDoConhecimento painel, bool previa,
        IReadOnlyList<IndicadoresPorVersao>? versoes = null)
    {
        var r = painel.Revisoes;
        var a = painel.Acervo;
        var corpo = new StackPanel { Spacing = 10 };
        void Info(string texto, bool forte = false) => corpo.Children.Add(NotaDaCentral(texto, forte));
        if (previa) Info("Confira o resultado antes de substituir o histórico importado desta estação. Os relatórios, os despachos e as orientações não mudam.");
        Info(painel.Destinos, true);
        Info("Cada original conta uma vez. Uma retirada pode ser uma escolha de apresentação. A mudança de situação indica onde investigar a revisão.");
        Info("Mudanças de situação", true);
        Info(painel.Mudancas);
        if (r.Transicoes.Count > 0) Info(string.Join(Environment.NewLine, painel.Transicoes));
        Info("Edição dos itens mantidos", true);
        Info(painel.Edicoes);
        Info("Despachos de correção conferidos", true);
        Info(painel.Historico);
        if (a.ImportadoEm is not null)
        {
            Info(painel.Leitura);
            Info("O histórico guarda contagens e códigos sem textos dos processos. As estatísticas importadas não ativam lições na IA.");
        }
        ComboBox? recorrentes = null;
        if (r.Reincidencias.Count > 0)
        {
            Info("Assuntos reclassificados em mais de um relatório", true);
            Info(string.Join(Environment.NewLine, painel.Temas));
            if (!previa)
            {
                recorrentes = EscolhaDaCentral("Assunto para uma nova orientação");
                foreach (var tema in r.Reincidencias)
                    recorrentes.Items.Add(new ComboBoxItem { Content = TemasDaAnalise.Todos.Single(t => t.Id == tema.Id).ToString(), Tag = tema.Id });
                corpo.Children.Add(recorrentes);
            }
        }
        if (!previa)
        {
            var serie = new StackPanel { Spacing = 12 };
            if (versoes is { Count: > 0 })
            {
                serie.Children.Add(NotaDaCentral(NotaDasVersoes));
                foreach (var v in versoes) serie.Children.Add(NotaDaCentral(v.Texto));
            }
            else serie.Children.Add(NotaDaCentral("Aguardando entregas ou revisões com a versão do plugin identificada."));
            corpo.Children.Add(new Expander { Header = "Consumo e revisões por versão", Content = serie,
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch });
        }
        var d = DialogoDaCentral(previa ? "Prévia da importação" : "Indicadores de revisão", corpo,
            previa ? "Guardar histórico" : painel.FalhaNasOrientacoes ? "" : "Propor orientação", previa ? "Cancelar" : "Fechar");
        return (d, recorrentes);
    }

    async Task IndicadoresDasRevisoesAsync()
    {
        var raiz = PastaDados.Raiz;
        var (painel, versoes) = await Task.Run(() =>
        {
            var atuais = ArmazemDeVereditos.Ler(raiz);
            return (PainelDoConhecimento.Ler(raiz, atuais), IndicadoresPorVersao.Ler(raiz, atuais));
        });
        var (d, selecao) = DialogoDeIndicadores(painel, false, versoes);
        if (await filaDialogos.MostrarAsync(d, Glifos.Painel) == ContentDialogResult.Primary)
            await ProporOrientacaoAsync((selecao?.SelectedItem as ComboBoxItem)?.Tag as string);
    }

    async Task ImportarRevisoesAsync()
    {
        var raiz = PastaDados.Raiz;
        var processos = ajustes.PastaProcessosEfetiva;
        var p = PaginaDeAjustes;
        if (string.IsNullOrWhiteSpace(processos) || !Directory.Exists(processos))
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Pasta de processos indisponível", "Confira a pasta em Ajustes antes de importar.");
            return;
        }
        using var leitura = new CancellationTokenSource();
        leituraDoHistorico = leitura;
        p.ProgressoImportarRevisoes.Visibility = Visibility.Visible;
        p.ProgressoImportarRevisoes.IsIndeterminate = true;
        p.BotaoImportarRevisoes.Content = "Cancelar leitura";
        IconeDeAcao.SetGlifo(p.BotaoImportarRevisoes, Glifos.Fechar);
        AutomationProperties.SetName(p.BotaoImportarRevisoes, "Cancelar leitura do histórico");
        AcervoDeRevisoes acervo;
        try
        {
            acervo = await Task.Run(() => HistoricoDasRevisoes.LerAcervo(processos, leitura.Token), leitura.Token);
            if (leitura.IsCancellationRequested || fechada) return;
        }
        catch (OperationCanceledException) when (leitura.IsCancellationRequested) { return; }
        finally
        {
            leituraDoHistorico = null;
            p.ProgressoImportarRevisoes.IsIndeterminate = false;
            p.ProgressoImportarRevisoes.Visibility = Visibility.Collapsed;
            p.BotaoImportarRevisoes.Content = "Importar histórico";
            IconeDeAcao.SetGlifo(p.BotaoImportarRevisoes, Glifos.Importar);
            AutomationProperties.SetName(p.BotaoImportarRevisoes, "Importar histórico de revisões dos processos");
        }
        if (acervo.Falhas != 0 || acervo.Relatorios.Count == 0)
        {
            MostrarMensagem(InfoBarSeverity.Warning, "Histórico anterior preservado",
                $"Pacotes · {acervo.Pacotes} · Recibos · {acervo.Recibos} · Vínculos · {acervo.Relatorios.Count}\n" +
                $"Ignorados · {acervo.Ignorados} · Falhas · {acervo.Falhas}\n" +
                "Confira a disponibilidade da pasta e dos arquivos antes de tentar novamente.");
            return;
        }
        var previa = new PainelDoConhecimento(acervo, HistoricoDasRevisoes.Resumir(acervo, []), [], false);
        var (d, _) = DialogoDeIndicadores(previa, true);
        if (await filaDialogos.MostrarAsync(d, Glifos.Importar) != ContentDialogResult.Primary || fechada) return;
        await Task.Run(() => HistoricoDasRevisoes.Gravar(raiz, acervo));
        await MostrarAprendizadoAsync();
        MostrarMensagem(InfoBarSeverity.Success, "Histórico importado",
            $"{RevisaoDoAprendizado.Vezes(acervo.Relatorios.Count)} com despacho conferido. Consulte as mudanças em Ver indicadores.");
    }
}
