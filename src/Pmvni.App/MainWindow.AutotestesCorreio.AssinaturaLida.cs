using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using MimeKit;
using Pmvni.Composicao.Web;
using Pmvni.Correio.Composicao;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // O laboratório exige loopback, certificado local e contas fictícias. APPEND cria
    // a mensagem de entrada diretamente no IMAP de ensaio, sem passar pelo SMTP.
    async Task ConferirAssinaturaLidaAsync()
    {
        var lab = LaboratorioEmail.CarregarSeAutoteste() ?? throw new InvalidOperationException("Laboratório ausente.");
        var ct = vidaCorreio.Token;
        var pasta = Directory.CreateDirectory(Path.Combine(Environment.GetEnvironmentVariable(PastaDados.VariavelAmbiente)!, "assinatura-lida")).FullName;
        await MudarModuloAsync(Modulo.Correio);
        var pagina = await AguardarPaginaAsync();
        var central = await CentralAsync();
        await using var prova = lab.Criar(central.Sessao("ana").Conta);
        var lista = (ListView)pagina.FindName("Historico");

        const string principal = "Segue a revisão solicitada.";
        const string descricao = "Beatriz Martins\nEquipe de projetos\nLaboratório de mensagens\nbia@laboratorio.invalid";
        const string anterior = "Trecho exclusivo do histórico.";
        const string citacao = "Em qua., 9 de dez. de 2026 às 15:35, Teste\n<teste@exemplo.invalid> escreveu:\n> " + anterior;
        var assinatura = new CartaoInstitucional("Beatriz Martins", descricao);
        // PNG em alta resolução para detectar se o leitor reaproveita a miniatura de 96 px.
        byte[] png;
        using (var tela = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(true), 384, 160, 288))
        {
            using (var desenho = tela.CreateDrawingSession())
            {
                desenho.Clear(Microsoft.UI.Colors.White);
                desenho.DrawText(descricao, 18, 12, Microsoft.UI.Colors.DarkGreen);
            }
            using var dados = new MemoryStream();
            using var destino = dados.AsRandomAccessStream();
            await tela.SaveAsync(destino, CanvasBitmapFileFormat.Png);
            png = dados.ToArray();
        }

        foreach (var caso in new[] { "texto", "imagem", "divergente", "citada", "ausente" })
        {
            bool mostrarImagem = caso == "imagem";
            var imagem = new AssinaturasDaIdentidade.Imagem(ArquivoDaMensagem.NovoCid(), "image/png", png);
            string cartao = assinatura.CorpoHtml(imagem.Cid);
            string atual = assinatura.Texto + (caso == "divergente" ? "\nRamal adicional 123" : "");
            // A imagem citada tem a mesma descrição da assinatura atual, mas pertence
            // apenas ao remetente anterior. A coincidência do texto não basta.
            string htmlAtual = caso == "citada" ? assinatura.Texto.ReplaceLineEndings("<br>") : cartao;
            string historico = $"<blockquote>{anterior}{(caso == "citada" ? cartao : "")}</blockquote>";
            var partes = new BodyBuilder
            {
                TextBody = $"{principal}\n\n{atual}\n\n{citacao}",
                HtmlBody = caso == "texto" ? null : $"<p>{principal}</p>{htmlAtual}{historico}"
            };
            if (caso is not ("texto" or "ausente")) partes.LinkedResources.Add(imagem.CriarParte());
            using var mensagem = new MimeMessage
            {
                Subject = $"Assinatura no leitor ({caso})", MessageId = $"{Guid.NewGuid():N}@laboratorio.invalid",
                Date = DateTimeOffset.UtcNow, Body = partes.ToMessageBody()
            };
            mensagem.From.Add(MailboxAddress.Parse(lab.Contas[1]));
            mensagem.To.Add(MailboxAddress.Parse(lab.Contas[0]));
            var chave = await prova.AnexarAsync("INBOX", mensagem, false, ct)
                ?? throw new InvalidOperationException($"O laboratório não atribuiu UID em {caso}.");
            await pagina.AbrirAlvoAsync(chave);
            CartaoEmail? lido = null;
            for (int i = 0; i < 200; i++)
            {
                lista.UpdateLayout();
                lido = NosDe(lista).OfType<CartaoEmail>().FirstOrDefault(c => c.IsLoaded && c.Visual.Mensagem.Chave == chave &&
                    c.Visual.Expandido && c.LeituraConcluida && c.ActualHeight > 50);
                if (lido != null) break;
                await Task.Delay(50, ct);
            }
            if (lido == null) throw new InvalidOperationException($"O leitor não concluiu o carregamento em {caso}.");

            if (lido.Visual.Mensagem.Anexos.Length != 0 || NosDe(lido).OfType<EstiloEmailAnexos>().Any())
                throw new InvalidOperationException($"Imagem incorporada exibida como anexo em {caso}.");
            var texto = (TextBlock)lido.FindName("Texto");
            string esperado = mostrarImagem ? "Atenciosamente," : atual;
            if (texto.Visibility != Visibility.Visible || texto.IsTextTrimmed ||
                texto.Text.ReplaceLineEndings("\n").Trim() != $"{principal}\n\n{esperado}")
                throw new InvalidOperationException($"Texto principal incompleto, repetido ou misturado à citação em {caso}. Obtido: {texto.Text}");
            var imagens = NosDe(lido).OfType<Image>().Where(i => AutomationProperties.GetAutomationId(i) == "EmailAssinaturaImagem").ToArray();
            if (imagens.Length != (mostrarImagem ? 1 : 0) || imagens.Any(i => i.Visibility != Visibility.Visible ||
                i.ActualWidth <= 0 || i.ActualHeight <= 0 || AutomationProperties.GetName(i).ReplaceLineEndings("\n") != descricao ||
                i.ActualHeight > CartaoInstitucional.AlturaCartao + 1 || i.Source is not BitmapSource fonte ||
                Math.Abs(fonte.PixelWidth - Math.Min(1152, i.ActualWidth * i.XamlRoot.RasterizationScale)) > 1 ||
                Math.Abs(fonte.PixelHeight - Math.Min(480, i.ActualHeight * i.XamlRoot.RasterizationScale)) > 1))
                throw new InvalidOperationException($"Imagem da assinatura ausente, inválida ou indevida em {caso}.");
            var complementos = (Panel)lido.FindName("Complementos");
            var expansores = complementos.Children.OfType<Expander>().ToArray();
            if (expansores is not [{ Header: "Mensagens citadas", IsExpanded: false }])
                throw new InvalidOperationException($"Só o histórico citado deve abrir recolhido em {caso}.");
            await Task.Delay(Ritmo.Revelar + 100, ct); // Só a captura aguarda a animação.
            // A lista virtualizada recorta a superfície individual da célula.
            // Capture a conversa como ela é composta na tela.
            await CapturaXaml.CapturarXamlAsync(lista, Path.Combine(pasta, caso + ".png"));
            expansores[0].IsExpanded = true;
            if (expansores[0].Content is not TextBlock trecho || !trecho.Text.Contains(anterior) || trecho.Text.Contains(principal))
                throw new InvalidOperationException($"A citação não preservou a mensagem anterior em {caso}.");
        }
    }
}
