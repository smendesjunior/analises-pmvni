using Microsoft.UI.Xaml;
using System.Security.Cryptography;
using System.Text.Json;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Exercita a ponte, o PDF.js, o recorte e todas as abas no executável empacotado.
    // Só usa o recurso institucional já embutido. Nunca consulta o provedor nem grava histórico.
    async Task ConferirPaginaPdfAsync()
    {
        if (!Autoteste.Ativo) return;
        await ConferirJanelasDeEdicaoAsync();
        foreach (var largura in new[] { 280, 320, 480, 699, 700, 1024, 1366, 1920, 3840 })
        foreach (var preferencia in new[] { 0, 300, 390, 820, 4096 })
        {
            var (compacto, painel) = DimensoesPainelPdf(largura, preferencia);
            if (painel <= 0 || painel > largura || painel > 820 || compacto != (largura < 700) ||
                !compacto && largura - painel - DivisorPdf.Width < 340)
                throw new InvalidOperationException("Largura do painel PDF inválida em " + largura);
        }
        // Exercita o cabeçalho nativo sem abrir uma caixa postal ou o Thunderbird.
        foreach (var largura in new[] { 320, 480, 559, 560, 768, 1280, 1920 })
        {
            AjustarBuscaDoCorreio(largura);
            var compacto = largura < 560;
            if (double.IsNaN(PesquisaCorreio.Width) != compacto ||
                (DadosPastaCorreio.Visibility == Visibility.Collapsed) != compacto ||
                (!compacto && (PesquisaCorreio.Width < 240 || PesquisaCorreio.Width > 400)))
                throw new InvalidOperationException("Busca de e-mail com largura inconsistente.");
        }
        FecharBuscaDoCorreio();
        using var historico = JsonDocument.Parse("""
            {"historico":[{"modelo":"a","pergunta":"x","resposta":"y"},{"modelo":"b"},{"pergunta":"sem modelo"}]}
            """);
        if (HistoricoDaConversaCad(historico.RootElement, "a").Length != 1 ||
            HistoricoDaConversaCad(historico.RootElement, "c").Length != 0)
            throw new InvalidOperationException("Histórico CAD misturou modelos.");
        var faltantes = Faixas.Disponiveis.SelectMany(m => Faixas.Comandos(Faixas.Para(m)).Concat(Faixas.CartoesDaTelaInicial(m)))
            .Where(c => c.Tipo != TipoComando.Menu && !manipuladores.ContainsKey(c.Id)).Select(c => c.Id).Distinct().ToList();
        if (faltantes.Count > 0) throw new InvalidOperationException("Comandos sem ação: " + string.Join(", ", faltantes));
        PainelPdf.Visibility = Visibility.Visible;
        VazioPdf.Visibility = Visibility.Collapsed;
        Faixa.Montar(CatalogoPdf.Faixa, 0);
        foreach (var aba in CatalogoPdf.Faixa.Abas)
        {
            Faixa.EscolherAba(aba.Nome);
            foreach (var comando in aba.Comandos.SelectMany(c => c.Itens ?? [c]))
                if (!manipuladores.ContainsKey(comando.Id))
                    throw new InvalidOperationException("Comando PDF sem vínculo: " + comando.Id);
        }
        await PrepararPdfAsync();
        using var entrada = typeof(Pmvni.Revisao.CarimboAprovado).Assembly.GetManifestResourceStream("Pmvni.CarimboAprovado.pdf")
            ?? throw new InvalidOperationException("PDF de teste não encontrado.");
        using var memoria = new MemoryStream();
        await entrada.CopyToAsync(memoria);
        bytesPdf = memoria.ToArray();
        chavePdf = Convert.ToHexString(SHA256.HashData(bytesPdf));
        PostPdf(new { type = "open", key = chavePdf, filename = "Teste.pdf" });
        for (int i = 0; i < 160 && !prontoPdf; i++) await Task.Delay(100);
        if (!prontoPdf) throw new InvalidOperationException("Abrir PDF no autoteste. " + StatusPdf.Text);
        requisicaoPdf = Guid.NewGuid().ToString("N");
        capturaPdf = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PostPdf(new { type = "capture", key = chavePdf, request = requisicaoPdf, scope = "Prancha atual" });
        var m = await capturaPdf.Task.WaitAsync(TimeSpan.FromSeconds(25));
        if (m.GetProperty("refs").GetArrayLength()!=1 || m.GetProperty("data")[0].GetString() is not { } png ||
            !png.StartsWith("iVBOR",StringComparison.Ordinal))
            throw new InvalidDataException("O leitor não gerou uma imagem PNG.");
        var regiao = new { page=1, pts=new[]{new[]{10,10},new[]{80,10},new[]{80,80},new[]{10,80}}, measure="", kind="Retângulo", closed=true };
        PostPdf(new { type="goto", key=chavePdf, item=regiao });
        for(int i=0; i<50 && regioesPdf.Length==0; i++) await Task.Delay(100);
        if (regioesPdf.Length!=1) throw new InvalidOperationException("O leitor não recuperou a região selecionada. "+StatusPdf.Text);
        requisicaoPdf=Guid.NewGuid().ToString("N");
        capturaPdf = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PostPdf(new { type="capture", key=chavePdf, request=requisicaoPdf, scope="Somente seleção" });
        var recorte = await capturaPdf.Task.WaitAsync(TimeSpan.FromSeconds(15));
        if (recorte.GetProperty("data")[0].GetString() == png) throw new InvalidOperationException("O recorte contém a prancha inteira.");
        VistaPdf.SelectedIndex = 2;
        PostPdf(new { type = "search", key = chavePdf, text = "PMVNI-AUTOTESTE-SEM-OCORRENCIA" });
        for (int i = 0; i < 120 && VistaPdf.SelectedIndex != 4; i++) await Task.Delay(100);
        if (VistaPdf.SelectedIndex != 4 || resultadosBuscaPdf.Length != 0 || MensagensPdf.Children.Count < 2)
            throw new InvalidOperationException("Vista de busca vazia não foi exibida. " + StatusPdf.Text);
        PreencherPdf("Teste de retorno à conversa");
        if (VistaPdf.SelectedIndex != 0 || !PedidoPdf.Text.Contains("Teste de retorno à conversa"))
            throw new InvalidOperationException("Retorno da busca à conversa não funcionou.");
        if (!manipuladores.ContainsKey(ComandosApp.PdfAbrir))
            throw new InvalidOperationException("Comando de abertura de PDF indisponível.");
    }
}
