using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MimeKit;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public class SegurancaMimeTestes
{
    static X509Certificate2 Certificado(RSA chave, string email)
    {
        var pedida = new CertificateRequest("CN=Laboratorio de Composicao", chave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var alt = new SubjectAlternativeNameBuilder();
        alt.AddEmailAddress(email);
        pedida.CertificateExtensions.Add(alt.Build());
        pedida.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.4") }, critical: true));
        pedida.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        return pedida.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    [Fact]
    public void CertificadoEscolhidoNaoCaiNoAutomaticoSeOutraChaveDoMesmoEmailEstiverDisponivel()
    {
        string email = LaboratorioComposicao.Conta.Endereco;
        using var chave = RSA.Create(2048);
        using var outra = RSA.Create(2048);
        using var cert = Certificado(chave, email);
        using var segundo = Certificado(outra, email);
        var thumbprint = "\u200e" + string.Join(" ", cert.Thumbprint.Chunk(2).Select(x => new string(x))).ToLowerInvariant();
        var sha256 = cert.GetCertHashString(HashAlgorithmName.SHA256);
        Assert.True(SegurancaMime.Corresponde(cert, email, true, thumbprint));
        Assert.True(SegurancaMime.Corresponde(cert, email, false, sha256));
        Assert.True(SegurancaMime.Corresponde(cert, email, false, cert.Subject));
        Assert.True(SegurancaMime.Corresponde(cert, email, true, "Laboratorio de Composicao"));
        Assert.False(SegurancaMime.Corresponde(cert, email, true, "Laboratorio"));
        Assert.False(SegurancaMime.Corresponde(cert, "outra@teste.invalid", false, sha256));
        Assert.False(SegurancaMime.Corresponde(segundo, email, true, thumbprint));
        Assert.False(SegurancaMime.Corresponde(segundo, email, false, sha256));
        Assert.True(SegurancaMime.Corresponde(segundo, email, false, ""));
    }

    [Fact]
    public async Task RetomarMantemEscolhaDosCertificadosSemAplicarPreferenciasDeOutraIdentidade()
    {
        using var edicao = new MensagemEmEdicao(LaboratorioComposicao.Conta) { Para = "destino@teste.invalid" };
        var propria = new SegurancaIdentidade(edicao.Conta.Id, edicao.Identidade.Endereco, true, false,
            "Assinatura", "Cifra", "", false, false);
        edicao.AplicarSeguranca(propria, aplicarPadroes: false);
        Assert.False(edicao.Assinar);
        Assert.Equal(propria, edicao.Seguranca);
        edicao.AplicarSeguranca(propria with { ContaId = "outra" });
        Assert.Null(edicao.Seguranca);
        var outra = propria with { Endereco = "outra@teste.invalid" };
        edicao.AplicarSeguranca(outra);
        Assert.Null(edicao.Seguranca);
        using var mime = edicao.Montar(false);
        await Assert.ThrowsAsync<AvisoComposicao>(() => SegurancaMime.PrepararAsync(mime, true, false, false, default, outra));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void SmimeAssinaECifraSemUsarCertificadoDaEstacao(bool assinar, bool cifrar)
    {
        using var chave = RSA.Create(2048);
        using var cert = Certificado(chave, LaboratorioComposicao.Conta.Endereco);
        Assert.True(SegurancaMime.Corresponde(cert, LaboratorioComposicao.Conta.Endereco, assinar));
        Assert.False(SegurancaMime.Corresponde(cert, "outro@teste.invalid", assinar));
        using var edicao = new MensagemEmEdicao(LaboratorioComposicao.Conta)
        {
            Para = "pessoa@destino.invalid", Corpo = new("Conteúdo fictício", "<b>Conteúdo fictício</b>")
        };
        using var mime = edicao.Montar(false);
        SegurancaMime.Proteger(mime, assinar ? cert : null, cifrar ? [cert] : [], default);
        Assert.True(SegurancaMime.Protegida(mime));
        Assert.Null(mime.TextBody);
        using var transporte = new MemoryStream();
        mime.WriteTo(transporte);
        transporte.Position = 0;
        using var recebido = MimeMessage.Load(transporte);
        string estado = SegurancaMime.Abrir(recebido, new X509Certificate2Collection(cert), default);
        if (assinar) Assert.Contains("assinatura digital confirmada", estado, StringComparison.OrdinalIgnoreCase);
        if (cifrar) Assert.Contains("descriptografado", estado);
        Assert.Contains("Conteúdo fictício", recebido.TextBody);
        Assert.Contains("<b>Conteúdo fictício</b>", recebido.HtmlBody);
    }

    [Theory]
    [InlineData("Resposta", true)]
    [InlineData("Todos", true)]
    [InlineData("Encaminhar", true)]
    [InlineData("Rascunho", true)]
    [InlineData("Modelo", true)]
    [InlineData("Resposta", false)]
    public async Task ComporComOriginalSmimeMantemSigiloSomenteSeHaviaCriptografia(string acao, bool cifrar)
    {
        using var lab = new LaboratorioComposicao();
        var conta = LaboratorioComposicao.Conta;
        using var chave = RSA.Create(2048);
        using var cert = Certificado(chave, conta.Endereco);
        using var exemplo = new MensagemEmEdicao(conta)
        {
            Para = "outra@exemplo.invalid", Corpo = new("Conteúdo sintético")
        };
        using var mime = exemplo.Montar(rascunho: false);
        SegurancaMime.Proteger(mime, cert, cifrar ? [cert] : [], default);
        SegurancaMime.Abrir(mime, new X509Certificate2Collection(cert), default, out bool cifradaSmime);
        Assert.Equal(cifrar, cifradaSmime);
        var modo = Enum.Parse<ModoEscrita>(acao);
        using var edicao = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, null, mime, modo, default, cifradaSmime);
        edicao.AplicarSeguranca(null, aplicarPadroes: modo != ModoEscrita.Rascunho);
        Assert.Equal(cifrar, edicao.Criptografar);
        Assert.Equal(cifrar, edicao.ManterCriptografia);
        Assert.Equal("S/MIME", edicao.Protocolo);
        edicao.Criptografar = false;
        Assert.Equal(cifrar, edicao.Criptografar);
        edicao.EscolherIdentidade(conta.Identidades[1]);
        edicao.AplicarSeguranca(null);
        Assert.Equal(cifrar, edicao.Criptografar);
        using var protegido = edicao.Montar(rascunho: true);
        using var retomada = await MensagemEmEdicao.CarregarAsync(lab.Cofre, conta, null, protegido, ModoEscrita.Rascunho, default);
        retomada.AplicarSeguranca(null, aplicarPadroes: false);
        Assert.Equal(cifrar, retomada.ManterCriptografia);
        Assert.Equal(cifrar, retomada.Criptografar);
        Assert.False(retomada.ExigeOpenPgp);
    }

    [Fact]
    public void AssinaturaDeOutroRemetenteNaoEhAceita()
    {
        using var chave = RSA.Create(2048);
        using var cert = Certificado(chave, "outra@teste.invalid");
        using var edicao = new MensagemEmEdicao(LaboratorioComposicao.Conta) { Para = "destino@teste.invalid", Corpo = new("Simulado") };
        using var mime = edicao.Montar(false);
        SegurancaMime.Proteger(mime, cert, [], default);
        Assert.Throws<AvisoComposicao>(() => SegurancaMime.Abrir(mime, new X509Certificate2Collection(cert), default));
    }

    [Fact]
    public void CcoEmCriptografiaExigeMensagensSeparadas()
    {
        using var edicao = new MensagemEmEdicao(LaboratorioComposicao.Conta)
        {
            Para = "pessoa@destino.invalid", Cco = "restrito@teste.invalid", Criptografar = true
        };
        Assert.Throws<AvisoComposicao>(() => edicao.Montar(false));
    }
}
