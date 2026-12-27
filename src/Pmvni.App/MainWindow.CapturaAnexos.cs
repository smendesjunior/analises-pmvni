using System.IO.Compression;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Pmvni.Revisao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // --captura com PMVNI_CAPTURA_APENAS=anexos. Não aciona provedores nem arquiva em uma pasta de processo.
    async Task ConferirAnexosAsync(string pasta)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PMVNI_DADOS_DIR")))
            throw new InvalidOperationException("Use uma pasta de dados de teste.");
        const int quantidade = 200;
        var arquivo = Path.Combine(pasta, "anexos-ficticios.zip");
        using (var zip = ZipFile.Open(arquivo, ZipArchiveMode.Create))
            for (int i = 1; i <= quantidade; i++)
            {
                using var texto = new StreamWriter(zip.CreateEntry($"Folhas/Projeto-{i:D3}.txt").Open());
                texto.Write($"Amostra de projeto {i}");
            }
        if (!await NovoRelatorioAsync()) throw new InvalidOperationException("O formulário não abriu.");
        await AguardarNovoRelatorioAsync();
        var destino = linhasDeAnexos[DestinoAnexo.ProjetoInicial];
        await Task.Delay(250);
        static void ConferirArea(LinhaCategoriaAnexos categoria)
        {
            var cabecalho = (FrameworkElement)categoria.FindName("Cabecalho");
            var area = (FrameworkElement)categoria.FindName("AreaSoltura");
            var origem = area.TransformToVisual(categoria).TransformPoint(default);
            if (area.ActualHeight < 100 || Math.Abs(area.ActualWidth - categoria.ActualWidth) > 2 ||
                origem.Y < cabecalho.TransformToVisual(categoria).TransformPoint(default).Y + cabecalho.ActualHeight)
                throw new InvalidOperationException("A área de soltura deve ocupar a largura da categoria abaixo do título.");
        }
        foreach (var categoria in linhasDeAnexos.Values) ConferirArea(categoria);
        foreach (var (cartao, botao) in new[] { (NR.CartaoPluginChatGpt, NR.BotaoChatGpt), (NR.CartaoClaude, NR.BotaoClaude),
            (NR.CartaoAntigravity, NR.BotaoAntigravity), (NR.CartaoGeminiWeb, NR.BotaoGeminiWeb) })
        {
            var logo = NosDe(cartao).OfType<Border>().Single(b => b.Child is Image);
            var inicio = logo.TransformToVisual(cartao).TransformPoint(default);
            var fim = botao.TransformToVisual(cartao).TransformPoint(default);
            var superior = cartao.CornerRadius.TopLeft - logo.CornerRadius.TopLeft;
            var inferior = cartao.CornerRadius.BottomRight - botao.CornerRadius.BottomRight;
            if (Math.Abs(inicio.X - superior) > 1.5 || Math.Abs(inicio.Y - superior) > 1.5 ||
                Math.Abs(fim.X - inferior) > 1.5 || Math.Abs(cartao.ActualWidth - fim.X - botao.ActualWidth - inferior) > 1.5 ||
                Math.Abs(cartao.ActualHeight - fim.Y - botao.ActualHeight - inferior) > 1.5 || botao.ActualHeight < MotorInterface.Altura - 1)
                throw new InvalidOperationException($"Recuos de {cartao.Name}. Logo em {inicio}, botão em {fim}, altura {botao.ActualHeight}.");
        }
        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, "formulario.png"));
        await CapturaXaml.CapturarXamlAsync(destino, Path.Combine(pasta, "destino-vazio.png"));
        destino.RealcarDestino(true);
        try
        {
            await Task.Delay(180);
            await CapturaXaml.CapturarXamlAsync(destino, Path.Combine(pasta, "destino-ativo.png"));
            await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, "soltura.png"));
        }
        finally { destino.RealcarDestino(false); }
        await SoltarArquivosAsync([arquivo], DestinoAnexo.ProjetoInicial);
        if (anexosNR.Count != quantidade || recusasNR.Count != 0 || sessaoCompactadosNR is null)
            throw new InvalidOperationException($"Anexos {anexosNR.Count}, recusas {recusasNR.Count}.");
        if (!NR.AvisoMensagem.IsOpen || NR.AvisoMensagem.Title != "Compactado aberto")
            throw new InvalidOperationException("Faltou o resultado da abertura do compactado.");
        var avulso = Path.Combine(pasta, "comprovante-ficticio.txt");
        await File.WriteAllTextAsync(avulso, "Comprovante de exemplo");
        await SoltarArquivosAsync([avulso], DestinoAnexo.Bci);
        if (anexosNR.Count != quantidade + 1 || anexosNR[^1].Destino != DestinoAnexo.Bci || NR.AvisoMensagem.IsOpen)
            throw new InvalidOperationException("O anexo avulso deve limpar o aviso da abertura anterior.");
        RemoverAnexo(anexosNR.Count - 1);
        var linha = linhasDeAnexos[DestinoAnexo.ProjetoInicial];
        await Task.Delay(500);
        static IEnumerable<Button> Botoes(DependencyObject raiz)
        {
            var total = VisualTreeHelper.GetChildrenCount(raiz);
            for (int i = 0; i < total; i++)
            {
                var filho = VisualTreeHelper.GetChild(raiz, i);
                if (filho is Button botao) yield return botao;
                else foreach (var b in Botoes(filho)) yield return b;
            }
        }
        string Rotulo(Button b) => AutomationProperties.GetName(b) ?? "";
        ConferirArea(linha);
        var criados = Botoes(linha).Count(b => Rotulo(b).StartsWith("Remover ", StringComparison.Ordinal));
        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, "anexos.png"));
        if (criados >= quantidade) throw new InvalidOperationException("O formulário montou todos os anexos fora da tela.");
        var rolagem = (ScrollViewer)NR.FindName("RolagemAnexos");
        var alvo = anexosNR[^1];
        Button? remover = null;
        // No modo estreito o formulário inteiro rola e há outros cartões abaixo dos anexos.
        // Traga o fim da categoria para a área visível, mesmo com linhas de altura variável.
        for (int i = 0; i < 15 && remover is null; i++)
        {
            var painel = rolagem.ScrollableHeight > 0 ? rolagem : NR.PainelFormulario;
            var topo = linha.TransformToVisual(painel).TransformPoint(default).Y;
            var posicao = painel.VerticalOffset + topo + linha.ActualHeight - painel.ViewportHeight * 0.8;
            painel.ChangeView(null, Math.Clamp(posicao, 0, painel.ScrollableHeight), null, true);
            await Task.Delay(150);
            remover = Botoes(linha).FirstOrDefault(b =>
            {
                if (Rotulo(b) != $"Remover {alvo.Nome} da lista" || b.ActualHeight <= 0) return false;
                var y = b.TransformToVisual(painel).TransformPoint(default).Y;
                return y >= 0 && y + b.ActualHeight <= painel.ViewportHeight;
            });
        }
        if (remover is null) throw new InvalidOperationException("Faltou o botão de remover o último arquivo.");
        ((IInvokeProvider)new ButtonAutomationPeer(remover)).Invoke();
        await Task.Delay(300);
        if (anexosNR.Count != quantidade - 1 || anexosNR.Contains(alvo) || anexosNR.Any(a => !File.Exists(a.Origem)))
            throw new InvalidOperationException("A remoção não preservou os outros anexos.");
        await SoltarArquivosAsync([arquivo], DestinoAnexo.ProjetoInicial);
        if (anexosNR.Count != quantidade || recusasNR.Count != quantidade - 1 ||
            anexosNR.Count(a => a.Nome == alvo.Nome) != 1 || !File.Exists(arquivo))
            throw new InvalidOperationException("A segunda abertura perdeu ou duplicou arquivos.");
        var copias = Directory.GetFiles(sessaoCompactadosNR.Caminho, "*.txt", SearchOption.AllDirectories);
        if (copias.Length != quantidade || anexosNR.Any(a => !File.Exists(a.Origem)))
            throw new InvalidOperationException($"A repetição deixou {copias.Length} cópias para {anexosNR.Count} anexos.");
        await Task.Delay(350);
        if (NR.PainelFormulario.ActualHeight <= 0 || NR.AvisoMensagem.ActualHeight >= NR.ActualHeight ||
            NR.AvisoMensagem.ActionButton is not Button detalhes || NR.DetalhesAnexos.IsExpanded ||
            NR.TextoRecusas.Text != string.Join(Environment.NewLine, recusasNR))
            throw new InvalidOperationException("Os avisos devem manter o formulário e todos os detalhes disponíveis.");
        ((IInvokeProvider)new ButtonAutomationPeer(detalhes)).Invoke();
        await Task.Delay(600);
        if (!NR.DetalhesAnexos.IsExpanded || NR.PainelFormulario.ActualHeight <= 0)
            throw new InvalidOperationException("Os avisos de anexos não abriram.");
        await CapturaXaml.CapturarXamlAsync(Raiz, Path.Combine(pasta, "avisos-anexos.png"));
        await SoltarArquivosAsync([avulso], DestinoAnexo.Bci);
        if (anexosNR.Count != quantidade + 1 || NR.DetalhesAnexos.Visibility != Visibility.Collapsed ||
            NR.AvisoMensagem.IsOpen || anexosNR[^1].Destino != DestinoAnexo.Bci)
            throw new InvalidOperationException("Os avisos da tentativa anterior permaneceram na nova seleção.");
        RemoverAnexo(anexosNR.Count - 1);
        if (!File.Exists(avulso) || anexosNR.Count != quantidade)
            throw new InvalidOperationException("Remover o anexo avulso deve preservar o arquivo de origem.");
        var caminho = sessaoCompactadosNR.Caminho;
        sessaoCompactadosNR.Dispose();
        sessaoCompactadosNR = null;
        if (Directory.Exists(caminho) || !File.Exists(arquivo))
            throw new InvalidOperationException("A sessão não liberou os temporários ou alterou o original.");
        await File.WriteAllTextAsync(Path.Combine(pasta, "anexos.ok"), "Rolagem, remoção, repetição e fechamento conferidos.");
    }
}
