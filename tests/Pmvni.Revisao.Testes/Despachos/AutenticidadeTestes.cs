using Xunit;
namespace Pmvni.Revisao.Testes.DespachosTestes;

public class AutenticidadeTestes
{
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
