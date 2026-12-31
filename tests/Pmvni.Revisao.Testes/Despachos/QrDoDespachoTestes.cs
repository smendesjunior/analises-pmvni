using PdfSharp.Pdf.IO;
using Xunit;
using ZXing;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class QrDoDespachoTestes
{
    const string Url = AutenticidadeProjeto.Base + "D-592F2A930297D6839AF4567303B5016D";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Qr_da_via_conferida_esta_na_assinatura_no_arquivo_e_no_recibo(bool gerarDepois)
    {
        using var c = new EmissaoDespachoTestes.Cena("qr-emissao");
        using var certificado = CertificadoDigital.AbrirArquivo(
            AssinaturaFicticia.GravarPfx(c.Pasta, AssinaturaFicticia.Pfx()), AssinaturaFicticia.Senha);
        var assinador = new AssinadorComCertificado(certificado, () => DateTimeOffset.Now);
        var original = AssinaturaFicticia.Pdf(2).Bytes;
        var conv = ConversorFalso.Com(original);
        var docx = gerarDepois ? c.Gravar(c.Preparar(new ConversorAusente()), null).Docx : null;
        var p = docx is null
            ? EmissaoDespacho.Preparar(c.Final, c.Modelo, c.Trabalho, conv, assinador, CancellationToken.None, Url)
            : EmissaoDespacho.PrepararPdf(docx, c.Trabalho, conv, assinador, CancellationToken.None, Url);
        Assert.Empty(p.Erros);
        Assert.NotNull(p.Pdf);
        Assert.Equal(2, p.Paginas);
        Assert.Equal(AssinaturaPdf.Localizar(original), p.Assinatura!.Local);
        Assert.Equal(new[] { p.Pdf.Length }, AutenticidadeProjeto.VerificarAssinaturas(p.Pdf));
        using (var d = PdfReader.Open(new MemoryStream(p.Pdf), PdfDocumentOpenMode.Import))
            Assert.Equal(Url, d.Info.Elements.GetString("/PMVNIDespachoQR"));
        using (var d = UglyToad.PdfPig.PdfDocument.Open(p.Pdf))
            foreach (var folha in d.GetPages())
            {
                var qr = Assert.Single(folha.GetImages(), i => i.BitsPerComponent == 1 && i.WidthInSamples == i.HeightInSamples);
                Assert.False(qr.Interpolate);
                Assert.True(qr.TryGetBytesAsMemory(out var dados));
                Assert.Equal(Url, Decodificar(dados.Span, qr.WidthInSamples));
            }
        var e = docx is null ? c.Gravar(p, [1, 2])
            : EmissaoDespacho.GravarPdf(p, docx, [1, 2], "Conversor de teste", Ambiente.Contexto());
        Assert.Equal(p.Pdf, File.ReadAllBytes(e.Pdf!));
        Assert.Equal(DocxFicticio.Sha(p.Pdf), (string?)ReciboDespacho.Ler(e.Recibo)["pdf"]!["sha256"]);
        Assert.Throws<InvalidDataException>(() => QrDoDespacho.Aplicar(p.Pdf, Url));
    }

    static string? Decodificar(ReadOnlySpan<byte> dados, int n)
    {
        var passo = (n + 7) / 8;
        Assert.Equal(passo * n, dados.Length);
        var cinza = new byte[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                cinza[y * n + x] = (dados[y * passo + x / 8] & (128 >> (x % 8))) == 0 ? (byte)0 : (byte)255;
        var leitor = new BarcodeReaderGeneric();
        leitor.Options.PureBarcode = true;
        leitor.Options.PossibleFormats = [BarcodeFormat.QR_CODE];
        return leitor.Decode(cinza, n, n, RGBLuminanceSource.BitmapFormat.Gray8)?.Text;
    }

    [Fact]
    public void Qr_fica_na_margem_direita_livre_dos_cinco_modelos()
    {
        var kit = Ambiente.ExigirKit();
        var registro = FormularioDespacho.IncluirModelos(RegistroModelos.Ler(kit), kit);
        Assert.Equal(5, registro.Modelos.Count);
        var original = AssinaturaFicticia.Pdf(1).Bytes;
        foreach (var modelo in registro.Modelos)
        {
            var l = LayoutDespacho.Ler(File.ReadAllBytes(modelo.Caminho));
            var pdf = QrDoDespacho.Aplicar(original, Url, modelo: l);
            using var leitura = UglyToad.PdfPig.PdfDocument.Open(pdf);
            var folha = leitura.GetPage(1);
            var caixa = Assert.Single(folha.GetImages()).BoundingBox;
            Assert.Equal(14 * 72 / 25.4, caixa.Width, tolerance: 0.05);
            Assert.Equal(caixa.Width, caixa.Height, tolerance: 0.01);
            Assert.True(caixa.Left > l.LarguraPt - l.MargemDireitaPt);
            // A caixa inclui a zona de silêncio. Medir o eixo dos módulos pelo centro do quadrado.
            Assert.Equal(10.48 * 72 / 25.4, folha.Width - caixa.Centroid.X, tolerance: 0.05 * 72 / 25.4);
            Assert.True(caixa.Right < folha.Width - 3.4 * 72 / 25.4);
            Assert.True(folha.Height - caixa.Top > l.FimDoCabecalhoPt);
            var selo = Assert.Single(l.Imagens, i => i.SeloLateral);
            Assert.Equal(l.LarguraPt - (selo.XPt + selo.LarguraPt / 2),
                folha.Width - caixa.Centroid.X, tolerance: 0.05);
            Assert.Equal(selo.YPt, folha.Height - caixa.Top, tolerance: 0.05);
            Assert.Equal(2, l.Inscricoes.Count);
            Assert.All(l.Inscricoes, lateral => Assert.True(folha.Height - caixa.Top > lateral.YPt + lateral.AlturaPt));

            var baseDocx = File.ReadAllBytes(modelo.Caminho);
            var personalizado = QrDoDespacho.PreencherModelo(baseDocx, Url);
            var modeloComQr = LayoutDespacho.Ler(personalizado);
            Assert.Equal(CarimboAprovado.GerarQr(Url), Assert.Single(modeloComQr.Imagens, i => i.SeloLateral).Bytes);
            var semSelo = LayoutDespacho.Ler(QrDoDespacho.ParaConversao(personalizado));
            Assert.Single(semSelo.Imagens);
            Assert.Equal(l.Inscricoes.SelectMany(i => i.Linhas), semSelo.Inscricoes.SelectMany(i => i.Linhas));
            Assert.DoesNotContain(semSelo.Imagens, i => i.SeloLateral);
            foreach (var imagem in l.Imagens.Where(i => !i.SeloLateral))
                Assert.Contains(semSelo.Imagens, i => i.XPt == imagem.XPt && i.YPt == imagem.YPt &&
                    i.Bytes.SequenceEqual(imagem.Bytes));
        }
    }

    [Fact]
    public void Docx_antigo_com_brasao_girado_tambem_alinha_o_qr_com_a_inscricao()
    {
        var kit = Ambiente.ExigirKit();
        var modelo = RegistroModelos.Ler(kit).Modelos.First();
        var layout = LayoutDespacho.Ler(File.ReadAllBytes(modelo.Caminho));
        var selo = layout.Imagens.Single(i => i.SeloLateral);
        // Geometria do desenho girado nos modelos legados, deslocado 58.000 EMU para a esquerda.
        var antigo = selo with
        {
            XPt = layout.MargemEsquerdaPt + 5696756 / 12700d,
            YPt = selo.YPt - (570742 - 504000) / (2 * 12700d),
            LarguraPt = 695958 / 12700d,
            AlturaPt = 570742 / 12700d,
            RotacaoGraus = 270
        };
        var legado = layout with { Inscricoes = [], Imagens = layout.Imagens.Select(i => i.SeloLateral ? antigo : i).ToArray() };
        var pdf = QrDoDespacho.Aplicar(AssinaturaFicticia.Pdf(1).Bytes, Url, modelo: legado);
        using var leitura = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var folha = leitura.GetPage(1);
        var caixa = Assert.Single(folha.GetImages()).BoundingBox;
        Assert.Equal(10.48 * 72 / 25.4, folha.Width - caixa.Centroid.X, tolerance: 0.05 * 72 / 25.4);
        Assert.Equal(selo.YPt, folha.Height - caixa.Top, tolerance: 0.05);
    }

    [Fact]
    public void Sem_certificado_aplica_o_codigo_da_via_e_preserva_o_original()
    {
        using var c = new EmissaoDespachoTestes.Cena("qr-sem-certificado", TipoDespacho.Aprovacao);
        var original = AssinaturaFicticia.Pdf(1).Bytes;
        var semQr = c.Preparar(ConversorFalso.Com(original));
        Assert.Equal(original, semQr.Pdf);
        var comQr = EmissaoDespacho.Preparar(c.Final, c.Modelo, Path.Combine(c.Pasta, "outra-via"),
            ConversorFalso.Com(original), CancellationToken.None, Url);
        Assert.Empty(comQr.Erros);
        Assert.Null(comQr.Assinatura);
        Assert.Equal(comQr.Docx, File.ReadAllBytes(Path.Combine(comQr.PastaTrabalho, "despacho.docx")));
        using var leitura = UglyToad.PdfPig.PdfDocument.Open(comQr.Pdf!);
        var qr = Assert.Single(leitura.GetPage(1).GetImages());
        Assert.True(qr.TryGetBytesAsMemory(out var dados));
        Assert.Equal(Url, Decodificar(dados.Span, qr.WidthInSamples));
    }

    [Fact]
    public void Recusa_reaplicar_em_assinado_e_em_via_com_qr_e_nao_admite_url_invalida()
    {
        using var c = new EmissaoDespachoTestes.Cena("qr-recusado", TipoDespacho.Aprovacao);
        var original = AssinaturaFicticia.Pdf(1).Bytes;
        using var certificado = CertificadoDigital.AbrirArquivo(
            AssinaturaFicticia.GravarPfx(c.Pasta, AssinaturaFicticia.Pfx()), AssinaturaFicticia.Senha);
        var assinado = AssinaturaPdf.Assinar(original, certificado, DateTimeOffset.Now, null).Pdf;
        Assert.Throws<InvalidDataException>(() => QrDoDespacho.Aplicar(assinado, Url));
        var comQr = QrDoDespacho.Aplicar(original, Url);
        Assert.Throws<InvalidDataException>(() => QrDoDespacho.Aplicar(comQr, Url));
        Assert.Throws<InvalidDataException>(() => QrDoDespacho.Aplicar(original, Url.ToLowerInvariant()));
        var falha = EmissaoDespacho.Preparar(c.Final, c.Modelo, c.Trabalho, ConversorFalso.Com(original), CancellationToken.None, "invalida");
        Assert.Null(falha.Pdf);
        Assert.NotEmpty(falha.Erros);
    }

    [Fact]
    public void Le_url_do_qr_gravado_no_docx_e_identifica_pdf_de_despacho()
    {
        var kit = Ambiente.ExigirKit();
        var modelo = RegistroModelos.Ler(kit).Modelos.First();
        var baseDocx = File.ReadAllBytes(modelo.Caminho);
        Assert.Null(QrDoDespacho.LerUrlDoDocx(baseDocx));
        var personalizado = QrDoDespacho.PreencherModelo(baseDocx, Url);
        Assert.Equal(Url, QrDoDespacho.LerUrlDoDocx(personalizado));

        var pdfSemQr = AssinaturaFicticia.Pdf(1).Bytes;
        Assert.False(QrDoDespacho.TemQrDespacho(pdfSemQr));
        var pdfComQr = QrDoDespacho.Aplicar(pdfSemQr, Url);
        Assert.True(QrDoDespacho.TemQrDespacho(pdfComQr));
    }
}
