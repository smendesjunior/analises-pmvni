using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    static void ConferirAlcaInterna(AlcaDeLargura alca)
    {
        var painel = (Microsoft.UI.Xaml.Controls.Grid)alca.Parent;
        var indicador = (FrameworkElement)alca.Children[0];
        var canto = indicador.TransformToVisual(painel).TransformPoint(default);
        var distancia = alca.Borda == HorizontalAlignment.Left
            ? canto.X - painel.BorderThickness.Left
            : painel.ActualWidth - canto.X - indicador.ActualWidth - painel.BorderThickness.Right;
        if (indicador.ActualWidth <= 0 || Math.Abs(distancia - 2) > 1 ||
            Math.Abs(canto.Y + indicador.ActualHeight / 2 - painel.ActualHeight / 2) > 1.5)
            throw new InvalidOperationException($"Alça de {painel.Name} fora do lugar. Distância {distancia}, topo {canto.Y}, altura {painel.ActualHeight}.");
    }

    static void ConferirFaixaRolagem(ScrollViewer visor, FrameworkElement conteudo)
    {
        var barra = NosDe(visor).OfType<ScrollBar>().First(b => b.Name == "VerticalScrollBar");
        var fim = conteudo.TransformToVisual(visor).TransformPoint(default).X + conteudo.ActualWidth;
        var inicio = barra.TransformToVisual(visor).TransformPoint(default).X;
        if (visor.ScrollableHeight <= 0 || barra.ActualWidth <= 0 || inicio - fim < 1 ||
            inicio + barra.ActualWidth > visor.ActualWidth + 1)
            throw new InvalidOperationException($"Rolagem de {visor.Name}: fim do conteúdo {fim}, início da barra {inicio}, largura {barra.ActualWidth}.");
    }

    // Usa os painéis e a disposição do próprio Editor, com a ficha local do PDM e sem carregar o QGIS.
    async Task CapturarPaineisAsync(string dir)
    {
        var pdf = (PainelPdf.Visibility, LateralPdf.Visibility, NomeModeloPdf.Text, larguraPdf);
        var (camadas, nota) = (I.PainelCamadasVisor.Visibility, I.NotaCamadasVisor.Text);
        var mapa = (I.Visibility, I.VistaPesquisa.Visibility, I.VistaVisor.Visibility);
        static Brush ParaCaptura(Brush tinta) => tinta is AcrylicBrush vidro
            ? new SolidColorBrush(vidro.FallbackColor) : tinta;
        try
        {
            PainelPdf.Visibility = Visibility.Visible;
            NomeModeloPdf.Text = "Assistente da prancha";
            LateralPdf.Background = ParaCaptura(LateralPdf.Background);
            foreach (var (nome, mostrar, largura) in new[] {
                ("50-pdf-inicio", true, 390), ("51-pdf-largo", true, 520), ("52-pdf-recolhido", false, 390) })
            {
                larguraPdf = largura;
                LateralPdf.Visibility = mostrar ? Visibility.Visible : Visibility.Collapsed;
                Raiz.UpdateLayout();
                AjustarPainelPdf();
                await Task.Delay(160);
                Raiz.UpdateLayout();
                if (mostrar) ConferirAlcaInterna(DivisorPdf);
                var fim = mostrar ? LateralPdf.TransformToVisual(CorpoPdf).TransformPoint(default).X - DisposicaoVisor.Margem
                    : CorpoPdf.ActualWidth;
                var centro = VazioPdf.TransformToVisual(CorpoPdf).TransformPoint(default).X + VazioPdf.ActualWidth / 2;
                if (CorpoPdf.ActualWidth >= 700 && Math.Abs(centro - fim / 2) > 1.5)
                    throw new InvalidOperationException($"PDF fora do centro em {nome}. Centro {centro}, espaço {fim}.");
                await CapturaXaml.CapturarXamlAsync(CorpoPdf, Path.Combine(dir, nome + ".png"));
            }
            PainelPdf.Visibility = Visibility.Collapsed;
            I.Visibility = Visibility.Visible;
            I.VistaPesquisa.Visibility = Visibility.Collapsed;
            I.VistaVisor.Visibility = Visibility.Visible;
            I.PainelFichaVisor.Background = ParaCaptura(I.PainelFichaVisor.Background);
            Raiz.UpdateLayout();
            I.PainelCamadasVisor.Background = ParaCaptura(I.PainelCamadasVisor.Background);
            MontarCamadasDoVisor(System.Text.Json.JsonSerializer.SerializeToElement(new[]
            {
                new { id = "lotes", nome = "Divisas dos lotes", traco = "#99693d", tipo = "linha", visivel = true, reordenavel = true },
                new { id = "edificacoes", nome = "Edificações", traco = "#597880", tipo = "poligono", visivel = true, reordenavel = true },
                new { id = "bairros", nome = "Nomes de bairros", traco = "#444444", tipo = "texto", visivel = false, reordenavel = false }
            }));
            I.PainelCamadasVisor.Visibility = Visibility.Visible;
            Raiz.UpdateLayout();
            await Task.Delay(180);
            ConferirAlcaInterna(I.AlcaCamadasVisor);
            await CapturaXaml.CapturarXamlAsync(I.PainelCamadasVisor, Path.Combine(dir, "49-camadas.png"));
            I.PainelCamadasVisor.Visibility = Visibility.Collapsed;
            foreach (var (sigla, nome) in new[] { ("ZN1", "53-zn1"), ("ZN2", "54-zn2"), ("ZCC1", "55-zcc1"), ("ZRC1", "56-zrc1") })
            {
                await AoReceberDoVisorAsync(System.Text.Json.JsonSerializer.Serialize(new { tipo = "zona", nome = sigla }));
                await Task.Delay(180);
                I.RolagemFichaVisor.ChangeView(null, 0, null, true);
                Raiz.UpdateLayout();
                if (I.PainelFichaVisor.Visibility != Visibility.Visible || I.AlcaFichaVisor.Visibility != Visibility.Visible)
                    throw new InvalidOperationException("Ficha sem alça para " + sigla);
                ConferirAlcaInterna(I.AlcaFichaVisor);
                await CapturaXaml.CapturarXamlAsync(I.PainelFichaVisor, Path.Combine(dir, nome + ".png"));
            }
            await AoReceberDoVisorAsync(System.Text.Json.JsonSerializer.Serialize(new { tipo = "zona", nome = "ZRN1" }));
            foreach (var largura in new[] { 264, 300, 460 })
            {
                I.PainelFichaVisor.Width = largura;
                Raiz.UpdateLayout();
                var visor = I.RolagemFichaVisor;
                var consulta = NosDe(I.LinhasFichaVisor).OfType<HyperlinkButton>()
                    .Single(b => b.Content as string == "Consultar grupos e atividades");
                if (consulta.ActualWidth <= 0 || NosDe(consulta).OfType<TextBlock>().Any(t => t.IsTextTrimmed))
                    throw new InvalidOperationException("Atalho de uso do solo cortado na ficha da zona.");
                var testada = NosDe(I.LinhasFichaVisor).OfType<TextBlock>().First(t => t.Text == "Testada mínima");
                var y = testada.TransformToVisual(I.ConteudoFichaVisor).TransformPoint(default).Y;
                visor.ChangeView(null, Math.Max(0, y - 80), null, true);
                await Task.Delay(160);
                Raiz.UpdateLayout();
                ConferirFaixaRolagem(visor, I.ConteudoFichaVisor);
                ConferirAlcaInterna(I.AlcaFichaVisor);
                await CapturaXaml.CapturarXamlAsync(I.PainelFichaVisor, Path.Combine(dir, $"97-zrn1-{largura}.png"));
            }
        }
        finally
        {
            MostrarFichaNativa(null);
            AtualizarVisibilidadeDaFicha(false);
            (I.Visibility, I.VistaPesquisa.Visibility, I.VistaVisor.Visibility) = mapa;
            LateralPdf.ClearValue(Microsoft.UI.Xaml.Controls.Panel.BackgroundProperty);
            I.PainelFichaVisor.ClearValue(Microsoft.UI.Xaml.Controls.Panel.BackgroundProperty);
            I.PainelCamadasVisor.ClearValue(Microsoft.UI.Xaml.Controls.Panel.BackgroundProperty);
            I.PainelCamadasVisor.Visibility = camadas;
            I.NotaCamadasVisor.Text = nota;
            (PainelPdf.Visibility, LateralPdf.Visibility, NomeModeloPdf.Text, larguraPdf) = pdf;
            AjustarPainelPdf();
        }
    }
}
