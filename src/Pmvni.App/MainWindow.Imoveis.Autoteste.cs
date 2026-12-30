using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pmvni.Composicao.Web;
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
            I.VistaPesquisa.Visibility = Visibility.Visible;
            I.VistaVisor.Visibility = Visibility.Collapsed;
            await ConferirBarraBuscaImoveisAsync();
            I.VistaPesquisa.Visibility = Visibility.Collapsed;
            I.VistaVisor.Visibility = Visibility.Visible;
            await ConferirDisposicaoDoVisorAsync();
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

    static Task CapturarImoveisAsync(FrameworkElement elemento, string nome)
    {
        var raiz = Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente);
        if (string.IsNullOrWhiteSpace(raiz)) return Task.CompletedTask;
        var pasta = Directory.CreateDirectory(Path.Combine(raiz, "visual")).FullName;
        return CapturaXaml.CapturarXamlAsync(elemento, Path.Combine(pasta, nome + ".png"));
    }

    async Task ConferirBarraBuscaImoveisAsync()
    {
        var barra = I.BarraBusca;
        var anterior = (barra.Width, I.TextoPasta.Text, I.PainelDeteccao.Visibility, I.TextoDeteccao.Text);
        try
        {
            I.TextoPasta.Text = "Fonte de dados: pasta QGIS configurada";
            I.TextoDeteccao.Text = "Pesquisa automática por inscrição imobiliária do cadastro municipal";
            foreach (var largura in new[] { 1080, 500 })
            {
                barra.Width = largura;
                I.PainelDeteccao.Visibility = largura == 500 ? Visibility.Visible : Visibility.Collapsed;
                Raiz.UpdateLayout();
                var fonte = I.TextoPasta;
                var inicio = fonte.TransformToVisual(barra).TransformPoint(default);
                if (fonte.ActualWidth <= 0 || fonte.IsTextTrimmed || inicio.X is < 16 or > 25 ||
                    barra.ActualHeight - inicio.Y - fonte.ActualHeight < 8)
                    throw new InvalidOperationException($"Legenda da pesquisa rente à borda em {largura}. Posição {inicio}.");
                if (I.PainelDeteccao.Visibility == Visibility.Visible &&
                    (I.TextoDeteccao.IsTextTrimmed || I.PainelDeteccao.TransformToVisual(barra).TransformPoint(default).Y < inicio.Y + fonte.ActualHeight))
                    throw new InvalidOperationException("A detecção não passou para outra linha na pesquisa estreita.");
                await CapturarImoveisAsync(barra, $"imoveis-pesquisa-{largura}");
            }
        }
        finally
        {
            (barra.Width, I.TextoPasta.Text, I.PainelDeteccao.Visibility, I.TextoDeteccao.Text) = anterior;
        }
    }

    // Mede o XAML já disposto pelo WinUI, inclusive a volta da janela baixa para a alta.
    async Task ConferirDisposicaoDoVisorAsync()
    {
        var mapa = I.SuperficieMapaVisor;
        var ficha = I.PainelFichaVisor;
        var anterior = (mapa.Width, mapa.Height, ficha.Visibility, visorPronto);
        try
        {
            visorPronto = true;
            ficha.Visibility = Visibility.Visible;
            MostrarFichaNativa(new FichaLote(1, "0101001001001", "01.01.001.001.001", true,
                [new("Endereço", "(QGis) Rua de exemplo, 120"), new("Bairro", "(QGis) Centro"),
                 new("Área do terreno", "(QGis) 320,00 m²"), new("Testada", "(QGis) 16,00 m")], 0, 0, 0, 0)
                { LoteSelecionado = new Feicao(1, null, new Dictionary<string, string?>()) });
            StatusDaFicha("Consultando GPI…", consultando: true);
            var contraste = new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
            foreach (var painel in new[] { ficha, I.PainelCamadasVisor })
            {
                var material = contraste ? painel.Background is Microsoft.UI.Xaml.Media.SolidColorBrush
                    : painel.Background is Microsoft.UI.Xaml.Media.AcrylicBrush;
                if (!material || painel.CornerRadius.TopLeft != ((CornerRadius)Application.Current.Resources["PmvniRaioJanelaFlutuante"]).TopLeft || painel.Shadow is null)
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
                var fechar = I.FecharFichaVisor;
                var canto = fechar.TransformToVisual(ficha).TransformPoint(default);
                var copiar = I.BotaoCopiarFicha;
                var fim = copiar.TransformToVisual(ficha).TransformPoint(default);
                if (fechar.ActualWidth <= 0 || canto.Y < 15 || ficha.ActualWidth - canto.X - fechar.ActualWidth < 15 ||
                    copiar.ActualWidth <= 0 || fim.X < 15 || ficha.ActualWidth - fim.X - copiar.ActualWidth < 15 ||
                    (layout.RodapeFixo && ficha.ActualHeight - fim.Y - copiar.ActualHeight < 15))
                    throw new InvalidOperationException($"Comandos rente à borda da ficha em {largura} × {altura}. Fechar {canto}, copiar {fim}.");
                if (altura == 820) await CapturarImoveisAsync(ficha, "imoveis-lote");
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
            MostrarFichaNativa(null);
            (mapa.Width, mapa.Height, ficha.Visibility, visorPronto) = anterior;
            Raiz.UpdateLayout();
            DisporPaineisDoVisor();
        }
    }
}
