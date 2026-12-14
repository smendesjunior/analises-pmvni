using Microsoft.UI.Xaml;
using Pmvni.Imoveis;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Estado fictício do mapa e HTML local. Não entra no módulo, não lê a base municipal nem conecta ao GPI.
    async Task ConferirRelatorioImoveisAsync()
    {
        var visibilidade = I.Visibility;
        var mapa = I.VistaVisor.Visibility;
        var pesquisa = I.VistaPesquisa.Visibility;
        try
        {
            I.Visibility = Visibility.Visible;
            I.VistaPesquisa.Visibility = Visibility.Collapsed;
            I.VistaVisor.Visibility = Visibility.Visible;
            relatorioAberto = "Ensaio";
            registroAberto = new RegistroCadastro(1, new Dictionary<string, string?>());
            MostrarVistaDoRelatorioDeImoveis();
            EsperarRelatorioImoveis("Lendo a ficha no GPI…");
            if (!I.ProgressoRelatorio.IsActive) throw new InvalidOperationException("O estado de leitura não foi exibido.");
            FalhaDoRelatorioImoveis(new BciIncompletoException("Ficha fictícia incompleta."), permiteTerritorial: true);
            if (I.VistaVisor.Visibility == Visibility.Visible || I.VistaRelatorio.Visibility != Visibility.Visible ||
                I.EstadoRelatorio.Visibility != Visibility.Visible || I.ProgressoRelatorio.IsActive ||
                I.TentarRelatorio.Visibility != Visibility.Visible || I.SomenteTerritorial.Visibility != Visibility.Visible ||
                !I.MotivoRelatorio.Text.Contains("fictícia") || PodeExportarRelatorioImovel)
                throw new InvalidOperationException("A falha do boletim não ficou visível na tela do relatório.");
            EsperarRelatorioImoveis("Abrindo relatório territorial…");
            var leitor = await GarantirLeitorImoveisAsync();
            NavegarRelatorioImoveis(leitor, "<!doctype html><html><body>Relatório territorial de teste</body></html>");
            for (var i = 0; i < 100 && !relatorioImoveisPronto; i++) await Task.Delay(50);
            if (!PodeExportarRelatorioImovel || I.EstadoRelatorio.Visibility == Visibility.Visible ||
                !I.BotaoPdf.IsEnabled || !I.BotaoImprimir.IsEnabled)
                throw new InvalidOperationException("O leitor não abriu a nova página ou não habilitou a exportação.");
        }
        finally
        {
            VoltarAPesquisaDeImoveis();
            I.VistaVisor.Visibility = mapa;
            I.VistaPesquisa.Visibility = pesquisa;
            I.Visibility = visibilidade;
        }
    }
}
