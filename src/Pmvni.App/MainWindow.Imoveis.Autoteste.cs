using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
            await ConferirFichaDaZonaAsync();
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

    // 2026-12-17: a mensagem da tag da zona abre na ficha o que o PDM diz dela; sigla desconhecida avisa; nome nulo fecha a ficha.
    async Task ConferirFichaDaZonaAsync()
    {
        bool LinksDaZona(bool comConsulta)
        {
            var links = I.LinhasFichaVisor.Children.OfType<HyperlinkButton>().ToArray();
            return links.Length == (comConsulta ? 2 : 1)
                && links.Count(b => b.NavigateUri is { Scheme: "https", Host: "camaravni.camarasempapel.com.br" }) == 1
                && links.Count(b => b.NavigateUri is null && b.Content as string == "Consultar grupos e atividades"
                    && b.IsEnabled && b.Visibility == Visibility.Visible) == (comConsulta ? 1 : 0);
        }

        try
        {
            await AoReceberDoVisorAsync("""{"tipo":"zona","nome":"ZCC1"}""");
            var linhas = I.LinhasFichaVisor.Children;
            var textos = linhas.OfType<TextBlock>().Select(t => t.Text).ToList();
            if (I.PainelFichaVisor.Visibility != Visibility.Visible || I.TituloFichaVisor.Visibility != Visibility.Visible ||
                I.TituloFichaVisor.Text != "ZCC-1 · Zona Corredor Consolidado 1" || I.VazioFichaVisor.Visibility == Visibility.Visible ||
                I.AcoesFichaVisor.Visibility == Visibility.Visible || linhas.OfType<Grid>().Count() != 20 ||
                !textos.Any(t => t.StartsWith("Índices urbanísticos")) || !textos.Any(t => t.StartsWith("Usos do solo")) ||
                !textos.Any(t => t.StartsWith("Regras gerais")) || !textos.Any(t => t.StartsWith("Fonte")) ||
                !LinksDaZona(comConsulta: true))
                throw new InvalidOperationException("O relatório da zona não abriu completo na ficha do mapa.");
            await AoReceberDoVisorAsync("""{"tipo":"zona","nome":"ZN1"}""");
            var campos = linhas.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>()).Select(t => t.Text).ToList();
            if (!LinksDaZona(comConsulta: true) || linhas.OfType<Grid>().Count() != 20 || campos.Count(t => t == "Não consta") != 10 ||
                !campos.Contains("Altura máxima") || !campos.Contains("Gabarito máximo") ||
                !linhas.OfType<TextBlock>().Any(t => t.Text.Contains("preservada")))
                throw new InvalidOperationException("A ficha da ZN-1 deve exibir os dez campos sem valores numéricos e destacar a regra de preservação.");
            await AoReceberDoVisorAsync("""{"tipo":"zona","nome":"ZZZ"}""");
            if (!LinksDaZona(comConsulta: false) || I.TituloFichaVisor.Text != "ZZZ" || I.LinhasFichaVisor.Children.OfType<Grid>().Any() ||
                !I.LinhasFichaVisor.Children.OfType<TextBlock>().Any(t => t.Text.StartsWith("Zona sem correspondência")))
                throw new InvalidOperationException("A zona fora do quadro do PDM não avisou a falta de correspondência.");
            await AoReceberDoVisorAsync("""{"tipo":"zona","nome":null}""");
            if (I.PainelFichaVisor.Visibility == Visibility.Visible || I.LinhasFichaVisor.Children.Count != 0)
                throw new InvalidOperationException("Fechar o relatório da zona não ocultou a ficha.");
        }
        finally
        {
            MostrarFichaNativa(null);
            AtualizarVisibilidadeDaFicha(false);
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
                ConferirAlcaInterna(I.AlcaFichaVisor);
                var origem = new Windows.Foundation.Point();
                var topo = ficha.TransformToVisual(mapa).TransformPoint(origem).Y;
                if (Math.Abs(mapa.ActualHeight - altura) > 1 || Math.Abs(topo - DisposicaoVisor.Margem) > 1 ||
                    Math.Abs(mapa.ActualHeight - topo - ficha.ActualHeight - DisposicaoVisor.Margem) > 1 ||
                    !ReferenceEquals(I.AcoesFichaVisor.Parent, layout.RodapeFixo ? ficha : (FrameworkElement)I.ConteudoFichaVisor))
                    throw new InvalidOperationException($"Ficha fora da superfície {largura} × {altura}. Topo {topo}, altura {ficha.ActualHeight}.");
                double esquerda = DisposicaoVisor.Margem;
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
