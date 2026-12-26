using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MimeKit;
using Pmvni.Correio.Composicao;

namespace Pmvni.Correio.Testes.Composicao;

public sealed class InteroperabilidadeSmimeTestes
{
    static readonly string OpenSsl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "Git", "usr", "bin", "openssl.exe");

    sealed class ComOpenSslAttribute : FactAttribute
    {
        public ComOpenSslAttribute()
        {
            if (!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(OpenSsl) || !File.Exists(OpenSsl))
                Skip = "O ensaio de interoperabilidade externa requer OpenSSL do Git para Windows.";
        }
    }

    [ComOpenSsl]
    public async Task OpenSslAbreOCmsDoEditorEOEditorConfereAssinaturaExterna()
    {
        using var lab = new LaboratorioComposicao();
        using var chave = RSA.Create(2048);
        var pedido = new CertificateRequest("CN=Interoperabilidade PMVNI", chave, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var alt = new SubjectAlternativeNameBuilder();
        alt.AddEmailAddress(LaboratorioComposicao.Conta.Endereco);
        pedido.CertificateExtensions.Add(alt.Build());
        using var certificado = pedido.CreateSelfSigned(DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(2));

        string Arquivo(string nome) => Path.Combine(lab.Pasta, nome);
        await File.WriteAllTextAsync(Arquivo("publico.pem"), certificado.ExportCertificatePem());
        // O OpenSSL do Git para Windows requer um arquivo para a chave. A única cópia
        // temporária é cifrada e a senha de uso único chega pela entrada padrão.
        string senha = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var parametros = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 100000);
        await File.WriteAllTextAsync(Arquivo("privada.pem"), chave.ExportEncryptedPkcs8PrivateKeyPem(senha, parametros));
        using var edicao = new MensagemEmEdicao(LaboratorioComposicao.Conta)
        {
            Para = "destino@laboratorio.invalid", Corpo = new("Parecer fictício em S/MIME")
        };
        using var mime = edicao.Montar(false);
        SegurancaMime.Proteger(mime, certificado, [certificado], default);
        await mime.WriteToAsync(Arquivo("editor.eml"));
        await ProcessarAsync("-decrypt -inform SMIME -in editor.eml -inkey privada.pem -passin stdin -recip publico.pem -out assinado.eml", true);
        await ProcessarAsync("-verify -inform SMIME -in assinado.eml -CAfile publico.pem -no-CApath -out conteudo.mime", false);
        using var verificado = await MimeEntity.LoadAsync(Arquivo("conteudo.mime"));
        Assert.Contains("Parecer fictício em S/MIME", Assert.IsType<TextPart>(Assert.IsAssignableFrom<Multipart>(verificado)[0]).Text);

        // Conteúdo assinado destacado, distinto da representação opaca emitida pelo Editor.
        await ProcessarAsync("-sign -in conteudo.mime -binary -crlfeol -from editor@editor.invalid -outform SMIME " +
            "-signer publico.pem -inkey privada.pem -passin stdin -md sha256 -out externo.eml", true);
        using var recebido = await MimeMessage.LoadAsync(Arquivo("externo.eml"));
        Assert.True(recebido.Body!.ContentType.IsMimeType("multipart", "signed"));
        var estado = SegurancaMime.Abrir(recebido, new X509Certificate2Collection(certificado), default);
        Assert.Contains("assinatura digital confirmada", estado, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Parecer fictício em S/MIME", recebido.TextBody);

        async Task ProcessarAsync(string argumentos, bool usarChave)
        {
            var info = new ProcessStartInfo(OpenSsl, "cms " + argumentos)
            {
                WorkingDirectory = lab.Pasta, CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardInput = true, RedirectStandardError = true, StandardInputEncoding = Encoding.ASCII
            };
            using var processo = Process.Start(info)!;
            using var tempo = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                var erro = processo.StandardError.ReadToEndAsync(tempo.Token);
                if (usarChave) await processo.StandardInput.WriteAsync(senha.AsMemory(), tempo.Token);
                processo.StandardInput.Close();
                await processo.WaitForExitAsync(tempo.Token);
                Assert.True(processo.ExitCode == 0, await erro);
            }
            finally { if (!processo.HasExited) processo.Kill(); }
        }
    }
}
