using Xunit;
namespace Pmvni.Revisao.Testes.DespachosTestes;

public class AutenticidadeTestes
{
    [Theory]
    [InlineData(0.5, 0)]
    [InlineData(0.5, 90)]
    [InlineData(0.5, 180)]
    [InlineData(0.5, 270)]
    [InlineData(1.0, 0)]
    [InlineData(1.0, 90)]
    [InlineData(1.0, 180)]
    [InlineData(1.0, 270)]
    public void Qr_preserva_posicao_e_leitura_sem_peticao_nem_data_do_alvara(double escala, int giro)
    {
        using var pasta = Ambiente.PastaDeTeste("qr-giro");
        using var certificado = CertificadoDigital.AbrirArquivo(
            AssinaturaFicticia.GravarPfx(pasta, AssinaturaFicticia.Pfx()), AssinaturaFicticia.Senha);
        const string id = "pranchaFicticia";
        var chave = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        var url = AutenticidadeProjeto.Url(chave, id);
        var quando = DateTimeOffset.Now;
        var original = AssinaturaFicticia.Pdf(1, comLinha: false).Bytes;
        var marca = new MarcacaoAprovacao(0, true, 200, 350, null, [], CarimboAprovado.LarguraPt * escala, giro);
        var previa = CarimboAprovado.DesenharLote(original, [marca], "", certificado, quando,
            alvara: null, url: url, idDrive: id);
        var pdf = CarimboAprovado.Assinar(previa, 0, certificado, quando).Pdf;
        var via = AutenticidadeProjeto.Conferir(pdf, chave);
        Assert.Equal(id, via.Id);
        Assert.Equal(url, via.Url);
        Assert.Equal(1, via.Assinaturas);

        using var leitura = UglyToad.PdfPig.PdfDocument.Open(pdf);
        var folha = leitura.GetPage(1);
        var qr = Assert.Single(folha.GetImages(), i => i.BitsPerComponent == 1 && i.WidthInSamples == i.HeightInSamples);
        Assert.False(qr.Interpolate);
        // Os 33 módulos de dados e quatro de margem de cada lado usam pixels inteiros.
        Assert.Equal(0, qr.WidthInSamples % 41);
        var caixa = qr.BoundingBox;
        var unidade = marca.LarguraCarimbo / CarimboAprovado.LarguraArte;
        var lado = caixa.Width / unidade;
        Assert.Equal(174.25, lado, tolerance: 0.05);
        Assert.Equal(caixa.Width, caixa.Height, tolerance: 0.01);

        // Desfaça o giro para comparar a borda preta com a extremidade da faixa APROVADO.
        var x = (caixa.Centroid.X - marca.X) / unidade;
        var y = (folha.Height - caixa.Centroid.Y - marca.Y) / unidade;
        var (cx, cy) = giro switch
        {
            0 => (x, y),
            90 => (y, CarimboAprovado.AlturaArte - x),
            180 => (CarimboAprovado.LarguraArte - x, CarimboAprovado.AlturaArte - y),
            _ => (CarimboAprovado.LarguraArte - y, x)
        };
        var margemBranca = lado * 4 / 41;
        Assert.Equal(960, cx + lado / 2 - margemBranca, tolerance: 0.1);
        Assert.True(cx - lado / 2 > 778);
        Assert.InRange(cy - lado / 2, 327.5, 329);
        Assert.InRange(cy + lado / 2, 502, 503.5);
    }

    [Theory]
    [InlineData("")]
    [InlineData("TESTE-123")]
    public void Cada_pdf_tem_qr_proprio_que_permanece_apos_coassinatura(string peticao)
    {
        using var pasta = Ambiente.PastaDeTeste("qr-por-pdf");
        using var certificado = CertificadoDigital.AbrirArquivo(
            AssinaturaFicticia.GravarPfx(pasta, AssinaturaFicticia.Pfx()), AssinaturaFicticia.Senha);
        var chave = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        var quando = DateTimeOffset.Now;
        var primeiro = AssinaturaFicticia.Pdf(1, comLinha: false).Bytes;
        var segundo = AssinaturaFicticia.Pdf(2, comLinha: false).Bytes;
        const string idA = "reservaTesteA", idB = "reservaTesteB";

        byte[] Emitir(byte[] original, string id, string url)
        {
            var previa = CarimboAprovado.DesenharLote(original, [new(0, true, 200, 350, null, [])],
                peticao, certificado, quando, url: url, idDrive: id);
            return CarimboAprovado.Assinar(previa, 0, certificado, quando).Pdf;
        }

        ViaConferida ConferirVias(byte[] original, string id)
        {
            var url = AutenticidadeProjeto.Url(chave, id);
            var pdf = Emitir(original, id, url);
            var via = AutenticidadeProjeto.Conferir(pdf, chave);
            Assert.Equal(id, via.Id);
            Assert.Equal(url, via.Url);
            var final = AutenticidadeProjeto.Conferir(CoassinaturaFicticia.Acrescentar(pdf), chave);
            Assert.Equal(2, final.Assinaturas);
            Assert.Equal(via.Id, final.Id);
            Assert.Equal(via.Url, final.Url);
            Assert.Equal(via.Hash, final.PrimeiroHash);
            return final;
        }

        var a = ConferirVias(primeiro, idA);
        var b = ConferirVias(segundo, idB);
        Assert.NotEqual(a.Url, b.Url);
        Assert.NotEqual(a.PrimeiroHash, b.PrimeiroHash);
        // Mesmo assinado, o segundo documento não pode usar o QR da primeira reserva.
        var trocado = Emitir(segundo, idB, a.Url);
        Assert.Throws<InvalidDataException>(() => AutenticidadeProjeto.Conferir(trocado, chave));
    }

    [Fact]
    public void CarimboComQrAntesDaAssinatura()
    {
        using var pasta = Ambiente.PastaDeTeste("qr-autenticidade");
        using var certificado = CertificadoDigital.AbrirArquivo(
            AssinaturaFicticia.GravarPfx(pasta, AssinaturaFicticia.Pfx()), AssinaturaFicticia.Senha);
        var chave = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        var url = AutenticidadeProjeto.Url(chave, "projetoTeste123");
        var original = AssinaturaFicticia.Pdf(1, comLinha: false).Bytes;
        var previa = CarimboAprovado.DesenharLote(original, [new(0, true, 200, 350, null, [])],
            "TESTE • SEM VALOR", certificado, DateTimeOffset.Now, alvara: new(2026,12,30), url: url, idDrive: "projetoTeste123");
        var pdf = CarimboAprovado.Assinar(previa, 0, certificado, DateTimeOffset.Now).Pdf;
        var via = AutenticidadeProjeto.Conferir(pdf, chave);
        Assert.Equal(url, via.Url);
        Assert.Equal(1, via.Assinaturas);
        Assert.Equal(via.Hash, via.PrimeiroHash);
        Assert.Throws<InvalidDataException>(() => AutenticidadeProjeto.Conferir(pdf, new byte[32]));
        Assert.Throws<InvalidDataException>(() => AutenticidadeProjeto.Conferir([..pdf, 32], chave));
        Assert.Throws<InvalidDataException>(() => AutenticidadeProjeto.Conferir(previa, chave));
        var duas = CoassinaturaFicticia.Acrescentar(pdf);
        var final = AutenticidadeProjeto.Conferir(duas, chave);
        Assert.Equal(2, final.Assinaturas);
        Assert.Equal(via.Url, final.Url);
        Assert.Equal(via.Hash, final.PrimeiroHash);
        Assert.NotEqual(via.Hash, final.Hash);
        pdf[10] ^= 1;
        Assert.Throws<InvalidDataException>(() => AutenticidadeProjeto.Conferir(pdf, chave));
    }
}
