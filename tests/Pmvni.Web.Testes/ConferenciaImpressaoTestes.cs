using System.Text;
using PdfSharp.Pdf;
using Pmvni.Composicao.Web;
using Pmvni.Legislacao.Testes.Ficticios;
using Xunit;

namespace Pmvni.Web.Testes;

public sealed class ConferenciaImpressaoTestes
{
    const string Fundo = "1 0 0 -1 0 842 cm q 1 0 0 1 0 0 cm 1 1 1 RG 1 1 1 rg /G3 gs 0 0 595 842 re f Q";

    static byte[] PaginaExtra(string comandos, bool comAnotacao = false)
    {
        using var doc = new PdfDocument();
        doc.AddPage();
        var extra = doc.AddPage();
        if (comAnotacao)
            extra.Annotations.Add(new PdfSharp.Pdf.Annotations.PdfTextAnnotation
            {
                Rectangle = new PdfRectangle(new PdfSharp.Drawing.XPoint(20, 20), new PdfSharp.Drawing.XPoint(100, 100)),
                Contents = "Observação do analista"
            });
        extra.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes(comandos));
        using var saida = new MemoryStream();
        doc.Save(saida);
        return saida.ToArray();
    }

    [Fact]
    public void Apenas_fundo_branco_do_chromium_sem_outros_tracados_e_descartavel()
    {
        var pdf = PaginaExtra(Fundo);
        Assert.True(ConferenciaImpressao.SobraFundoBranco(pdf, 1));
        Assert.False(ConferenciaImpressao.SobraFundoBranco(pdf, 0));
        Assert.False(ConferenciaImpressao.SobraFundoBranco(pdf, 2));
        Assert.False(ConferenciaImpressao.SobraFundoBranco(PaginaExtra(Fundo + " 0 0 2 2 re S"), 1));
        Assert.False(ConferenciaImpressao.SobraFundoBranco(PaginaExtra(Fundo.Replace("1 1 1 rg", "0 0 0 rg")), 1));
        Assert.False(ConferenciaImpressao.SobraFundoBranco(PaginaExtra(Fundo, comAnotacao: true), 1));
    }

    [Fact]
    public void Contagem_conteudo_e_posicao_sao_conferidos_antes_da_substituicao_do_pdf()
    {
        var pdf = PdfLegislacaoFicticio.Gerar([["Relatorio 12-34"]]);
        var trecho = new TrechoImpresso("relatorio 12−34", "protocolo", 0, 0, 1, 1);
        ConferenciaImpressao.Conferir(pdf, [[trecho]]);
        Assert.Throws<InvalidDataException>(() => ConferenciaImpressao.Conferir(pdf, []));
        Assert.Throws<InvalidDataException>(() => ConferenciaImpressao.Conferir(pdf, [[]]));
        var erro = Assert.Throws<InvalidDataException>(() => ConferenciaImpressao.Conferir(pdf, [[trecho with { Y = .8 }]]));
        Assert.Contains("protocolo, folha 1", erro.Message);
        Assert.Contains("lido “”", erro.Message);
    }
}
