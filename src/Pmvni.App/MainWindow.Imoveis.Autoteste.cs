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
            ConferirDisposicaoDoVisor();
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

    // Mede o XAML já disposto pelo WinUI, inclusive a volta da janela baixa para a alta.
    void ConferirDisposicaoDoVisor()
    {
        var mapa = I.SuperficieMapaVisor;
        var ficha = I.PainelFichaVisor;
        var anterior = (mapa.Width, mapa.Height, ficha.Visibility, visorPronto);
        try
        {
            visorPronto = true;
            ficha.Visibility = Visibility.Visible;
            var contraste = new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
            foreach (var painel in new[] { ficha, I.PainelCamadasVisor })
            {
                var material = contraste ? painel.Background is Microsoft.UI.Xaml.Media.SolidColorBrush
                    : painel.Background is Microsoft.UI.Xaml.Media.AcrylicBrush;
                if (!material || painel.CornerRadius.TopLeft < 20 || painel.Shadow is null)
                    throw new InvalidOperationException($"O painel {painel.Name} perdeu o acabamento flutuante.");
            }
            foreach (var (largura, altura) in new[] { (1120, 820), (740, 320), (560, 475), (1320, 940) })
            {
                mapa.Width = largura;
                mapa.Height = altura;
                Raiz.UpdateLayout();
                DisporPaineisDoVisor();
                Raiz.UpdateLayout();
                var layout = new DisposicaoVisor(mapa.ActualWidth, mapa.ActualHeight, true);
                var origem = new Windows.Foundation.Point();
                var topo = ficha.TransformToVisual(mapa).TransformPoint(origem).Y;
                if (Math.Abs(mapa.ActualHeight - altura) > 1 || Math.Abs(topo - 10) > 1 ||
                    Math.Abs(mapa.ActualHeight - topo - ficha.ActualHeight - 10) > 1 ||
                    !ReferenceEquals(I.AcoesFichaVisor.Parent, layout.RodapeFixo ? ficha : (FrameworkElement)I.ConteudoFichaVisor))
                    throw new InvalidOperationException($"Ficha fora da superfície {largura} × {altura}. Topo {topo}, altura {ficha.ActualHeight}.");
                double esquerda = 10;
                foreach (var botao in new FrameworkElement[] { I.AlternarCamadasVisor, I.AlternarSateliteVisor, I.AbrirStreetViewVisor })
                {
                    var p = botao.TransformToVisual(mapa).TransformPoint(origem);
                    if (Math.Abs(botao.ActualHeight - 32) > 1 || Math.Abs(p.Y - layout.Topo) > 1 || Math.Abs(p.X - esquerda) > 1)
                        throw new InvalidOperationException($"Botão {botao.Name} fora da faixa em {largura} × {altura}. Posição {p}, altura {botao.ActualHeight}.");
                    esquerda = p.X + botao.ActualWidth + 8;
                }
                if (Math.Abs(esquerda - layout.RecuoBusca - DisposicaoVisor.Borda) > 1)
                    throw new InvalidOperationException("A busca do visor não acompanha o último botão.");
            }
        }
        finally
        {
            (mapa.Width, mapa.Height, ficha.Visibility, visorPronto) = anterior;
            Raiz.UpdateLayout();
            DisporPaineisDoVisor();
        }
    }
}
