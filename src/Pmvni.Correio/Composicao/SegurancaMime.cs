using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using MimeKit;

namespace Pmvni.Correio.Composicao;

/// <summary>
/// S/MIME em CMS com os certificados já instalados no Windows. Não importa chaves do correio
/// anterior nem usa o certificado dos despachos. Os rascunhos confidenciais são cifrados só para o autor.
/// </summary>
public static class SegurancaMime
{
    const string ProtecaoDeEmail = "1.3.6.1.5.5.7.3.4";
    const string Aes256Cbc = "2.16.840.1.101.3.4.1.42";
    const int MaximoCms = 24 * 1024 * 1024;

    internal static bool OpenPgp(MimeMessage mensagem) => mensagem.Body?.ContentType is { } tipo &&
        (tipo.IsMimeType("multipart", "encrypted") && string.Equals(tipo.Parameters["protocol"], "application/pgp-encrypted", StringComparison.OrdinalIgnoreCase) ||
         tipo.IsMimeType("multipart", "signed") && string.Equals(tipo.Parameters["protocol"], "application/pgp-signature", StringComparison.OrdinalIgnoreCase));

    public static bool Protegida(MimeMessage mensagem) => !OpenPgp(mensagem) && mensagem.Body?.ContentType is { } tipo &&
        (tipo.IsMimeType("application", "pkcs7-mime") || tipo.IsMimeType("application", "x-pkcs7-mime") ||
         tipo.IsMimeType("multipart", "signed"));

    internal static Task PrepararAsync(MimeMessage mensagem, bool assinar, bool criptografar,
        bool rascunho, CancellationToken ct, SegurancaIdentidade? preferencias = null)
    {
        if ((!assinar || rascunho) && !criptografar) return Task.CompletedTask;
        if (!rascunho && criptografar && mensagem.Bcc.Count != 0)
            throw new AvisoComposicao("Separe os envios criptografados em Cco.");
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var autor = mensagem.From.Mailboxes.Single().Address;
            if (preferencias != null && !autor.Equals(preferencias.Endereco, StringComparison.OrdinalIgnoreCase))
                throw new AvisoComposicao("A configuração S/MIME é de outra identidade. Confirme o remetente.");
            var certificados = new List<X509Certificate2>();
            try
            {
                X509Certificate2? assinatura = assinar && !rascunho
                    ? Encontrar(autor, assinar: true, proprio: true, preferencias?.CertificadoAssinatura) : null;
                if (assinatura != null) certificados.Add(assinatura);
                List<X509Certificate2> destinatarios = [];
                if (criptografar)
                {
                    IEnumerable<string> enderecos = rascunho ? [] :
                        mensagem.To.Mailboxes.Concat(mensagem.Cc.Mailboxes).Select(e => e.Address);
                    foreach (var endereco in enderecos.Prepend(autor).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        ct.ThrowIfCancellationRequested();
                        var certificado = Encontrar(endereco, assinar: false, proprio: endereco == autor,
                            endereco == autor ? preferencias?.CertificadoCifra : null);
                        certificados.Add(certificado);
                        destinatarios.Add(certificado);
                    }
                }
                Proteger(mensagem, assinatura, destinatarios, ct);
            }
            finally { foreach (var certificado in certificados) certificado.Dispose(); }
        }, ct);
    }

    static X509Certificate2 Encontrar(string endereco, bool assinar, bool proprio, string? escolhido)
    {
        // Os destinatários precisam de certificado público. O autor deve ter a chave para
        // assinar e abrir a própria cópia em Enviados. Nunca aceita um certificado não confiável.
        foreach (var local in proprio ? new[] { StoreName.My } : [StoreName.AddressBook, StoreName.My])
        {
            using var loja = new X509Store(local, StoreLocation.CurrentUser);
            try { loja.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly); }
            catch (CryptographicException) { continue; }
            var todos = loja.Certificates;
            try
            {
                foreach (var cert in todos.OrderByDescending(c => c.NotAfter))
                {
                    if (proprio && !cert.HasPrivateKey || !Corresponde(cert, endereco, assinar, escolhido)) continue;
                    using var cadeia = new X509Chain();
                    cadeia.ChainPolicy.ApplicationPolicy.Add(new Oid(ProtecaoDeEmail));
                    cadeia.ChainPolicy.UrlRetrievalTimeout = TimeSpan.FromSeconds(8);
                    if (cadeia.Build(cert)) return new X509Certificate2(cert);
                }
            }
            finally { foreach (var cert in todos) cert.Dispose(); }
        }
        if (proprio && !string.IsNullOrWhiteSpace(escolhido))
            throw new AvisoComposicao(assinar
                ? "O certificado de assinatura configurado não está disponível ou válido. Revise a identidade da conta."
                : "O certificado de criptografia configurado não está disponível ou válido. Revise a identidade da conta.");
        throw new AvisoComposicao(proprio
            ? "Não há certificado S/MIME válido com chave privada para esta identidade no Windows."
            : "Um destinatário não tem certificado S/MIME confiável no Windows. Revise os contatos antes de criptografar.");
    }

    internal static bool Corresponde(X509Certificate2 cert, string endereco, bool assinar, string? escolhido = null)
    {
        if (!string.Equals(cert.GetNameInfo(X509NameType.EmailName, false), endereco, StringComparison.OrdinalIgnoreCase)) return false;
        if (cert.NotBefore > DateTime.Now || cert.NotAfter < DateTime.Now) return false;
        var usos = cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault();
        if (usos != null && !usos.EnhancedKeyUsages.Cast<Oid>().Any(oid => oid.Value == ProtecaoDeEmail)) return false;
        var chave = cert.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
        var permissao = assinar ? X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation :
            X509KeyUsageFlags.KeyEncipherment | X509KeyUsageFlags.KeyAgreement;
        if (chave != null && (chave.KeyUsages & permissao) == 0) return false;
        if (string.IsNullOrWhiteSpace(escolhido)) return true;

        // A impressão digital copiada do Windows pode vir com espaços e marcas de direção.
        // Um identificador explícito nunca é substituído por outro certificado do mesmo e-mail.
        var nome = escolhido.Trim();
        var digitos = string.Concat(nome.Where(c => !char.IsWhiteSpace(c) && c is not (':' or '-' or '\u200E' or '\u200F')));
        if (digitos.Length is 40 or 64 && digitos.All(char.IsAsciiHexDigit))
            return digitos.Equals(digitos.Length == 40 ? cert.Thumbprint : cert.GetCertHashString(HashAlgorithmName.SHA256),
                StringComparison.OrdinalIgnoreCase);
        return nome.Equals(cert.Subject, StringComparison.OrdinalIgnoreCase) ||
               nome.Equals(cert.GetNameInfo(X509NameType.SimpleName, false), StringComparison.OrdinalIgnoreCase) ||
               nome.Equals(cert.FriendlyName, StringComparison.OrdinalIgnoreCase);
    }

    internal static void Proteger(MimeMessage mensagem, X509Certificate2? assinatura,
        IReadOnlyList<X509Certificate2> destinatarios, CancellationToken ct)
    {
        if (assinatura != null)
        {
            ct.ThrowIfCancellationRequested();
            var assinado = new SignedCms(new ContentInfo(Canonico(mensagem.Body!, ct)), detached: false);
            var signatario = new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber, assinatura)
            {
                IncludeOption = X509IncludeOption.ExcludeRoot,
                DigestAlgorithm = new Oid("2.16.840.1.101.3.4.2.1")
            };
            signatario.SignedAttributes.Add(new Pkcs9SigningTime(DateTime.UtcNow));
            assinado.ComputeSignature(signatario, silent: false);
            Encapsular(mensagem, assinado.Encode(), "signed-data");
        }
        if (destinatarios.Count == 0) return;
        ct.ThrowIfCancellationRequested();
        var envelope = new EnvelopedCms(new ContentInfo(Canonico(mensagem.Body!, ct)), new AlgorithmIdentifier(new Oid(Aes256Cbc)));
        var lista = new CmsRecipientCollection();
        foreach (var cert in destinatarios)
            lista.Add(new CmsRecipient(SubjectIdentifierType.IssuerAndSerialNumber, cert));
        envelope.Encrypt(lista);
        Encapsular(mensagem, envelope.Encode(), "enveloped-data");
    }

    static byte[] Canonico(MimeEntity conteudo, CancellationToken ct)
    {
        var opcoes = FormatOptions.Default.Clone();
        opcoes.NewLineFormat = NewLineFormat.Dos;
        using var memoria = new MemoriaLimitada();
        conteudo.WriteTo(opcoes, memoria, ct);
        return memoria.ToArray();
    }

    static void Encapsular(MimeMessage mensagem, byte[] conteudo, string tipo)
    {
        var parte = new MimePart("application", "pkcs7-mime")
        {
            ContentDisposition = new ContentDisposition(ContentDisposition.Attachment),
            FileName = "smime.p7m",
            ContentTransferEncoding = ContentEncoding.Base64,
            Content = new MimeContent(new MemoryStream(conteudo, writable: false), ContentEncoding.Unspecified)
        };
        parte.ContentType.Parameters["smime-type"] = tipo;
        var original = mensagem.Body;
        mensagem.Body = parte;
        original?.Dispose();
    }

    /// <summary>
    /// Usar numa cópia em memória depois do comando explícito de abrir o conteúdo protegido.
    /// O MIME original permanece intacto no servidor e deve ser usado para exportar o EML.
    /// </summary>
    public static Task<string> AbrirAsync(MimeMessage mensagem, CancellationToken ct = default) =>
        Task.Run(() => Abrir(mensagem, null, ct), ct);

    internal static Task<bool> AbrirParaEdicaoAsync(MimeMessage mensagem, CancellationToken ct) =>
        Task.Run(() =>
        {
            Abrir(mensagem, null, ct, out bool cifrada);
            return cifrada;
        }, ct);

    internal static string Abrir(MimeMessage mensagem, X509Certificate2Collection? certificados, CancellationToken ct) =>
        Abrir(mensagem, certificados, ct, out _);

    internal static string Abrir(MimeMessage mensagem, X509Certificate2Collection? certificados, CancellationToken ct,
        out bool cifrada)
    {
        cifrada = false;
        bool assinada = false;
        for (int nivel = 0; nivel < 4 && Protegida(mensagem); nivel++)
        {
            ct.ThrowIfCancellationRequested();
            byte[] dados;
            SignedCms? assinatura = null;
            if (mensagem.Body is Multipart { Count: 2 } multi && multi[1] is MimePart assinaturaExterna &&
                (assinaturaExterna.ContentType.IsMimeType("application", "pkcs7-signature") ||
                 assinaturaExterna.ContentType.IsMimeType("application", "x-pkcs7-signature")))
            {
                dados = Canonico(multi[0], ct);
                assinatura = new SignedCms(new ContentInfo(dados), detached: true);
                assinatura.Decode(Decodificar(assinaturaExterna, ct));
            }
            else if (mensagem.Body is MimePart parte)
            {
                var conteudo = Decodificar(parte, ct);
                if (string.Equals(parte.ContentType.Parameters["smime-type"], "signed-data", StringComparison.OrdinalIgnoreCase))
                {
                    assinatura = new SignedCms();
                    assinatura.Decode(conteudo);
                    dados = assinatura.ContentInfo.Content;
                }
                else
                {
                    var envelope = new EnvelopedCms();
                    envelope.Decode(conteudo);
                    if (certificados is null) envelope.Decrypt();
                    else envelope.Decrypt(certificados);
                    cifrada = true;
                    dados = envelope.ContentInfo.Content;
                }
            }
            else throw new AvisoComposicao("Este formato de assinatura não é compatível com S/MIME.");
            if (assinatura != null)
            {
                if (assinatura.SignerInfos.Count == 0 || mensagem.From.Mailboxes.Count() != 1)
                    throw new AvisoComposicao("Não foi possível confirmar a identidade do remetente.");
                assinatura.CheckSignature(verifySignatureOnly: true);
                var autor = mensagem.From.Mailboxes.Single().Address;
                foreach (SignerInfo signatario in assinatura.SignerInfos)
                {
                    if (signatario.Certificate is not { } cert || !Corresponde(cert, autor, assinar: true))
                        throw new AvisoComposicao("A assinatura digital não corresponde ao remetente.");
                    if (certificados is null)
                    {
                        using var cadeia = new X509Chain();
                        cadeia.ChainPolicy.ExtraStore.AddRange(assinatura.Certificates);
                        cadeia.ChainPolicy.ApplicationPolicy.Add(new Oid(ProtecaoDeEmail));
                        cadeia.ChainPolicy.DisableCertificateDownloads = true;
                        cadeia.ChainPolicy.RevocationMode = X509RevocationMode.Offline;
                        if (!cadeia.Build(cert)) throw new AvisoComposicao("O Windows não confirmou a confiança no certificado do remetente.");
                    }
                    else if (!certificados.Contains(cert)) throw new CryptographicException();
                }
                assinada = true;
            }
            using var entrada = new MemoryStream(dados, writable: false);
            var original = mensagem.Body;
            mensagem.Body = MimeEntity.Load(entrada, ct);
            original.Dispose();
        }
        if (Protegida(mensagem)) throw new AvisoComposicao("Há camadas S/MIME em excesso.");
        return (cifrada, assinada) switch
        {
            (true, true) => "Conteúdo descriptografado e assinatura digital confirmada.",
            (true, false) => "Conteúdo descriptografado, sem assinatura digital.",
            (false, true) => "Assinatura digital confirmada.",
            _ => ""
        };
    }

    static byte[] Decodificar(MimePart parte, CancellationToken ct)
    {
        using var memoria = new MemoriaLimitada();
        parte.Content!.DecodeTo(memoria, ct);
        return memoria.ToArray();
    }

    // A API CMS do Windows exige o conteúdo contíguo. Limite exclusivo deste recurso.
    sealed class MemoriaLimitada : MemoryStream
    {
        void Validar(int tamanho)
        {
            if (Position + tamanho > MaximoCms)
                throw new AvisoComposicao("O conteúdo S/MIME excede o limite de 24 MiB. Reduza os anexos antes de continuar.");
        }
        public override void Write(byte[] buffer, int offset, int count) { Validar(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Validar(buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Validar(1); base.WriteByte(value); }
    }
}
