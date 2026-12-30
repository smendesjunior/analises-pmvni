using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class AssinaturaCabecalhoTestes
{
    [Theory]
    [InlineData(132, true)]
    [InlineData(180, false)]
    public void Ajusta_somente_o_selo_que_invade_a_faixa_da_segunda_folha(double linha, bool invade)
    {
        AssinaturaPdf.PrepararFontes();
        using var doc = new PdfDocument();
        var fonte = new XFont("Verdana", 11);
        using (var g = XGraphics.FromPdfPage(doc.AddPage()))
            g.DrawString("Venda Nova do Imigrante/ES, 10 de março de 2099", fonte, XBrushes.Black, 100, 700);
        var pagina = doc.AddPage();
        const double fimDaFaixa = 80;
        using (var g = XGraphics.FromPdfPage(pagina))
        {
            g.DrawRectangle(XBrushes.DarkGreen, 0, 25, pagina.Width.Point, fimDaFaixa - 25);
            g.DrawString(AssinaturaFicticia.Tracos, fonte, XBrushes.Black, 175, linha);
        }
        var h = pagina.Height.Point;
        using var saida = new MemoryStream();
        doc.Save(saida);
        var pdf = saida.ToArray();
        var local = AssinaturaPdf.Localizar(pdf);
        Assert.Equal(1, local.Pagina);
        var normal = local.LarguraPt * AssinaturaPdf.AlturaPorLargura;
        Assert.Equal(invade, h - local.YPt - normal < fimDaFaixa);
        if (invade)
            Assert.Equal(fimDaFaixa + LayoutDespacho.FolgaCabecalhoPt, h - local.YPt - local.AlturaPt, tolerance: 0.01);
        else
            Assert.Equal(normal, local.AlturaPt);
        var comQr = QrDoDespacho.Aplicar(pdf, AutenticidadeProjeto.Base + "D-592F2A930297D6839AF4567303B5016D");
        Assert.Equal(local, AssinaturaPdf.Localizar(comQr));
    }
}
