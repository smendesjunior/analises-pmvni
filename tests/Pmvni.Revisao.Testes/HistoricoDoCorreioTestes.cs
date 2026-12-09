using System.Text.Json;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Xunit;

namespace Pmvni.Revisao.Testes;

public sealed class HistoricoDoCorreioTestes : IDisposable
{
    readonly DirectoryInfo pasta = Directory.CreateTempSubdirectory("pmvni-historico-correio-");

    [Fact]
    public void junta_mensagens_e_preserva_a_arvore_inclusive_pastas_vazias()
    {
        CriarMensagem(0, "Primeira mensagem");
        CriarMensagem(1, "Segunda mensagem", "Continuação da segunda mensagem");
        CriarMensagem(2, "Terceira mensagem");
        using var pedido = JsonDocument.Parse("""
            [
              {"parent":null,"name":"Conta de teste","messages":[]},
              {"parent":0,"name":"Recebidos","messages":[0,1]},
              {"parent":1,"name":"Processos","messages":[2]},
              {"parent":0,"name":"Enviados","messages":[]}
            ]
            """);

        Assert.Equal(3, HistoricoDoCorreio.Mesclar(pasta.FullName, pedido.RootElement, () => false));
        var resultado = Path.Combine(pasta.FullName, "history.pdf");
        using var pdf = PdfReader.Open(resultado, PdfDocumentOpenMode.Modify);
        Assert.Equal(PdfPageMode.UseOutlines, pdf.PageMode);
        var conta = Assert.Single(pdf.Outlines.Cast<PdfOutline>());
        Assert.Equal("Conta de teste", conta.Title);
        Assert.Equal(new[] { "Recebidos", "Enviados" }, conta.Outlines.Cast<PdfOutline>().Select(x => x.Title));
        Assert.Equal("Processos", Assert.Single(conta.Outlines[0].Outlines.Cast<PdfOutline>()).Title);

        using var texto = UglyToad.PdfPig.PdfDocument.Open(resultado);
        Assert.Equal(8, texto.NumberOfPages);
        Assert.Contains("Primeira mensagem", texto.GetPage(3).Text);
        Assert.Contains("Segunda mensagem", texto.GetPage(4).Text);
        Assert.Contains("Continuação da segunda mensagem", texto.GetPage(5).Text);
        Assert.Contains("Terceira mensagem", texto.GetPage(7).Text);
        Assert.Contains("Enviados", texto.GetPage(8).Text);
    }

    [Fact]
    public void cancelamento_e_mensagem_ausente_nao_geram_um_pdf_parcial()
    {
        CriarMensagem(0, "Mensagem disponível");
        using var pedido = JsonDocument.Parse("""[{"parent":null,"name":"Conta","messages":[0,1]}]""");

        Assert.Throws<OperationCanceledException>(() => HistoricoDoCorreio.Mesclar(pasta.FullName, pedido.RootElement, () => true));
        Assert.Throws<FileNotFoundException>(() => HistoricoDoCorreio.Mesclar(pasta.FullName, pedido.RootElement, () => false));
        CriarMensagem(1, "Segunda mensagem disponível");
        var temporario = Path.Combine(pasta.FullName, "history.pdf.tmp");
        Assert.Throws<OperationCanceledException>(() => HistoricoDoCorreio.Mesclar(pasta.FullName, pedido.RootElement, () => File.Exists(temporario)));
        Assert.False(File.Exists(Path.Combine(pasta.FullName, "history.pdf")));
        Assert.False(File.Exists(temporario));
    }

    void CriarMensagem(int numero, params string[] textos)
    {
        AssinaturaPdf.PrepararFontes();
        using var pdf = new PdfDocument();
        foreach (var texto in textos)
        {
            using var desenho = XGraphics.FromPdfPage(pdf.AddPage());
            desenho.DrawString(texto, new XFont("Arial", 12), XBrushes.Black, new XPoint(36, 40));
        }
        pdf.Save(Path.Combine(pasta.FullName, $"{numero}.pdf"));
    }

    public void Dispose() => pasta.Delete(recursive: true);
}
