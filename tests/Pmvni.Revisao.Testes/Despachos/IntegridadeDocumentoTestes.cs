using System.IO.Compression;
using System.Xml.Linq;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class IntegridadeDocumentoTestes
{
    static readonly XNamespace W = PreenchimentoDocx.W;
    const string Url = AutenticidadeProjeto.Base + "D-592F2A930297D6839AF4567303B5016D";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Reserva_unica_neutraliza_espacamento_do_modelo(int vazios)
    {
        XElement Paragrafo(string texto) => new(W + "p",
            new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", "Normal")),
                new XElement(W + "spacing", new XAttribute(W + "beforeLines", 200), new XAttribute(W + "afterLines", 300),
                    new XAttribute(W + "beforeAutospacing", 1), new XAttribute(W + "afterAutospacing", 1))),
            new XElement(W + "r", new XElement(W + "t", texto)));
        var data = Paragrafo("Data");
        var corpo = new XElement(W + "body", data, Enumerable.Range(0, vazios).Select(_ => Paragrafo(" ")),
            Paragrafo("  __________________  "), Paragrafo("Nome"));
        PreenchimentoDocx.ManterFechoJunto(data);
        PreenchimentoDocx.ManterFechoJunto(data);
        Assert.Equal(4, corpo.Elements().Count());
        var reserva = data.ElementsAfterSelf().First();
        Assert.Equal("1040", (string?)reserva.Descendants(W + "spacing").Single().Attribute(W + "line"));
        foreach (var p in new[] { data, reserva })
        {
            var espaco = p.Descendants(W + "spacing").Single();
            foreach (var lado in new[] { "before", "after" })
            {
                Assert.Null(espaco.Attribute(W + (lado + "Lines")));
                Assert.Equal("0", (string?)espaco.Attribute(W + (lado + "Autospacing")));
                Assert.Equal(p == data && lado == "before" ? "360" : "0", (string?)espaco.Attribute(W + lado));
            }
        }
    }

    [Theory]
    [InlineData("br")]
    [InlineData("drawing")]
    [InlineData("fldChar")]
    public void Reserva_preserva_objetos_e_quebras(string nome)
    {
        var data = new XElement(W + "p");
        var especial = new XElement(W + nome);
        var corpo = new XElement(W + "body", data, new XElement(W + "p", new XElement(W + "r", especial)),
            new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "________________"))));
        PreenchimentoDocx.ManterFechoJunto(data);
        Assert.Same(especial, corpo.Descendants(W + nome).Single());
        Assert.Equal("1040", (string?)corpo.Descendants(W + "spacing").Single(x => x.Attribute(W + "line") != null).Attribute(W + "line"));
    }

    static byte[] Modelo(byte[]? png)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("word/document.xml");
            if (png != null) { using var imagem = zip.CreateEntry(QrDoDespacho.Imagem).Open(); imagem.Write(png); }
        }
        return ms.ToArray();
    }

    [Fact]
    public void Documento_com_qr_recusa_outro_codigo_antes_de_converter()
    {
        using var cena = new EmissaoDespachoTestes.Cena("qr-confirmado");
        var preparo = EmissaoDespacho.Preparar(cena.Final, cena.Modelo, cena.Trabalho, new ConversorAusente(), default, Url);
        var entrega = cena.Gravar(preparo, null);
        var chamadas = 0;
        var conversor = new ConversorFalso(_ =>
        {
            chamadas++;
            return new ResultadoConversao(AssinaturaFicticia.Pdf(2).Bytes, null, null);
        });
        var recusa = EmissaoDespacho.PrepararPdf(entrega.Docx, cena.Trabalho, conversor, default, RegistroProjeto.NovaUrlDespacho());
        Assert.NotEmpty(recusa.Erros);
        Assert.Null(recusa.Pdf);
        Assert.Equal(0, chamadas);
        var resultado = EmissaoDespacho.PrepararPdf(entrega.Docx, cena.Trabalho, conversor, null, default, gerarQrSeAusente: true);
        Assert.Empty(resultado.Erros);
        Assert.Equal(1, chamadas);
        Assert.Equal(Url, resultado.UrlQr);
        Assert.Equal(Url, QrDoDespacho.LerUrlDoPdf(resultado.Pdf!));
    }

    [Fact]
    public void Imagem_referenciada_mas_ausente_nao_e_legado()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            zip.CreateEntry("word/document.xml");
            using var rel = zip.CreateEntry("word/_rels/header1.xml.rels").Open();
            rel.Write("<Relationships><Relationship Target='media/pmvni-qr.png'/></Relationships>"u8);
        }
        Assert.Throws<InvalidDataException>(() => QrDoDespacho.LerUrlDoDocx(ms.ToArray()));
    }

    [Fact]
    public void Distingue_legado_qr_e_falha_de_leitura()
    {
        Assert.Null(QrDoDespacho.LerUrlDoDocx(Modelo(null)));
        Assert.Null(QrDoDespacho.LerUrlDoDocx(Modelo(CarimboAprovado.GerarQr(AutenticidadeProjeto.Base))));
        Assert.Throws<InvalidDataException>(() => QrDoDespacho.LerUrlDoDocx(Modelo([1, 2, 3])));
        var docx = Modelo(CarimboAprovado.GerarQr(Url));
        using var temp = new PastaTeste(Directory.CreateTempSubdirectory().FullName);
        var caminho = Path.Combine(temp, "ficticio.docx");
        File.WriteAllBytes(caminho, docx);
        using (File.Open(caminho, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => QrDoDespacho.LerUrlDoDocx(caminho));
        Assert.Equal(Url, QrDoDespacho.LerUrlDoDocx(caminho));
    }

    [Theory]
    [InlineData("normal")]
    [InlineData("menor")]
    [InlineData("rotacao")]
    [InlineData("recorte")]
    public void Verifica_area_visivel_do_qr_em_cada_folha(string caso)
    {
        using var doc = new PdfDocument();
        doc.AddPage();
        var segunda = doc.AddPage();
        if (caso == "menor") segunda.Height = XUnit.FromPoint(320);
        if (caso == "rotacao") segunda.Rotate = 90;
        if (caso == "recorte") segunda.CropBox = new PdfRectangle(new XPoint(0, 0), new XPoint(450, 700));
        using var ms = new MemoryStream();
        doc.Save(ms);
        if (caso == "normal")
        {
            var marcado = QrDoDespacho.Aplicar(ms.ToArray(), Url);
            using var leitura = UglyToad.PdfPig.PdfDocument.Open(marcado);
            Assert.Equal(Url, QrDoDespacho.LerUrlDoPdf(marcado));
            foreach (var pagina in leitura.GetPages())
            {
                var caixa = Assert.Single(pagina.GetImages()).BoundingBox;
                Assert.True(caixa.Left >= 0 && caixa.Right <= pagina.Width && caixa.Bottom >= 0 && caixa.Top <= pagina.Height);
            }
            return;
        }
        var erro = Assert.Throws<InvalidDataException>(() => QrDoDespacho.Aplicar(ms.ToArray(), Url));
        Assert.Contains("folha 2", erro.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("normal")]
    [InlineData("separados")]
    [InlineData("ambiguo")]
    [InlineData("ausente")]
    public void Reconhece_somente_fecho_contiguo_inequivoco(string caso)
    {
        AssinaturaPdf.PrepararFontes();
        using var doc = new PdfDocument();
        doc.AddPage();
        var fonte = new XFont("Verdana", 11);
        using (var g = XGraphics.FromPdfPage(doc.AddPage()))
        {
            g.DrawString("Venda Nova do Imigrante/ES, 1 de janeiro de 2099", fonte, XBrushes.Black, 120, 130);
            if (caso == "separados")
            {
                g.DrawString("______", fonte, XBrushes.Black, 50, 250);
                g.DrawString("______", fonte, XBrushes.Black, 500, 250);
            }
            if (caso is "normal" or "ambiguo") g.DrawString(AssinaturaFicticia.Tracos, fonte, XBrushes.Black, 175, 250);
            if (caso == "ambiguo") g.DrawString(AssinaturaFicticia.Tracos, fonte, XBrushes.Black, 175, 280);
            g.DrawString("Nome fictício", fonte, XBrushes.Black, 230, 300);
        }
        using var ms = new MemoryStream();
        doc.Save(ms);
        if (caso == "normal") Assert.Equal(1, AssinaturaPdf.Localizar(ms.ToArray()).Pagina);
        else Assert.Throws<AssinaturaDigitalException>(() => AssinaturaPdf.Localizar(ms.ToArray()));
    }
}
