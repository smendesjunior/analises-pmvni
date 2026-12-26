using MimeKit;
using MimeKit.Cryptography;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;

namespace Pmvni.Correio.Composicao;

internal sealed record RevisaoOpenPgp(ChaveOpenPgp Minha, ChaveOpenPgp[] Destinatarios, bool Assinar, bool Cifrar, bool Abrir)
{
    internal string[] Enderecos { get; init; } = [];
}
internal delegate Task<string?> AutorizarOpenPgp(RevisaoOpenPgp revisao, CancellationToken ct);

/// <summary>PGP/MIME em memória. A chave pessoal só é aberta para uma operação autorizada na janela.</summary>
internal static class OpenPgpMime
{
    const int Limite = 24 * 1024 * 1024;
    static readonly StringComparer Igual = StringComparer.OrdinalIgnoreCase;

    internal static async Task PrepararAsync(CofreCorreio cofre, SegurancaIdentidade preferencias, MimeMessage mensagem,
        bool assinar, bool criptografar, bool rascunho, AutorizarOpenPgp? autorizar, CancellationToken ct)
    {
        assinar &= !rascunho;
        if (!assinar && !criptografar) return;
        if (!rascunho && criptografar && mensagem.Bcc.Count != 0)
            throw new AvisoComposicao("Separe os envios criptografados para preservar o sigilo de Cco.");
        if (mensagem.From.Count != 1 || mensagem.From[0] is not MailboxAddress de || !Igual.Equals(de.Address, preferencias.Endereco))
            throw new AvisoComposicao("Confira o remetente e a identidade OpenPGP antes de enviar.");
        var cofrePgp = new ChavesOpenPgp(cofre, preferencias.ContaId);
        var chaves = await cofrePgp.ListarAsync(ct);
        var propria = chaves.SingleOrDefault(c => c.Privada && Igual.Equals(c.Endereco, de.Address) &&
            c.Impressao == preferencias.ImpressaoOpenPgp) ?? throw new AvisoComposicao(
                "Importe a chave pessoal e confirme a impressão digital em Identidades antes de usar o OpenPGP.");
        var autor = await cofrePgp.ObterAsync(propria, ct);
        if (assinar && autor.Assinador == null || criptografar && autor.Cifrador == null)
            throw new AvisoComposicao("A chave pessoal OpenPGP não permite a operação solicitada.");
        List<ChaveOpenPgp> revisao = [];
        List<PgpPublicKey> cifras = [];
        if (criptografar) cifras.Add(autor.Cifrador!);
        if (!rascunho)
        {
            if (autorizar == null) throw new AvisoComposicao("Confirme o uso da chave OpenPGP antes de enviar.");
            if (criptografar)
            {
                foreach (var endereco in mensagem.To.Mailboxes.Concat(mensagem.Cc.Mailboxes)
                    .Select(m => m.Address).Distinct(Igual).Where(e => !Igual.Equals(e, de.Address)))
                {
                    ct.ThrowIfCancellationRequested();
                    var candidatas = chaves.Where(c => c.Cifra && Igual.Equals(c.Endereco, endereco)).Take(2).ToArray();
                    if (candidatas.Length != 1) throw new AvisoComposicao(candidatas.Length == 0 ?
                        $"Importe e confirme a chave pública de {endereco} antes de criptografar." :
                        $"Há mais de uma chave de {endereco}. Revise as chaves OpenPGP da conta.");
                    var contato = await cofrePgp.ObterAsync(candidatas[0], ct);
                    cifras.Add(contato.Cifrador ?? throw new AvisoComposicao($"Confira a chave de criptografia de {endereco}."));
                    revisao.Add(contato.Dados);
                }
            }
        }
        string? senha = rascunho ? "" : await autorizar!(new(autor.Dados, revisao.ToArray(), assinar, criptografar, false)
        {
            Enderecos = mensagem.To.Mailboxes.Concat(mensagem.Cc.Mailboxes).Concat(mensagem.Bcc.Mailboxes)
                .Select(m => m.Address).Distinct(Igual).ToArray()
        }, ct);
        if (senha == null) throw new AvisoComposicao("Envio cancelado. O rascunho foi mantido.");
        if (assinar && senha.Length == 0) throw new AvisoComposicao("Informe a senha da chave pessoal OpenPGP.");
        using var contexto = new ContextoOpenPgp(autor, null, senha);
        senha = null;
        await Task.Run(() =>
        {
            var corpo = mensagem.Body ?? throw new AvisoComposicao("O conteúdo MIME não está disponível.");
            using (var medidor = new Medidor()) corpo.WriteTo(medidor, ct);
            try
            {
                var destinatarios = cifras.DistinctBy(c => Convert.ToHexString(c.GetFingerprint()));
                MimeEntity protegido = (assinar, criptografar) switch
                {
                    (true, true) => MultipartEncrypted.SignAndEncrypt(contexto, autor.Assinador!, DigestAlgorithm.Sha256,
                        EncryptionAlgorithm.Aes256, destinatarios, corpo, ct),
                    (false, true) => MultipartEncrypted.Encrypt(contexto, EncryptionAlgorithm.Aes256, destinatarios, corpo, ct),
                    _ => MultipartSigned.Create(contexto, autor.Assinador!, DigestAlgorithm.Sha256, corpo, ct)
                };
                // A armadura pode ser maior que o original. Só emitir um envelope que também
                // possa ser aberto localmente, inclusive na próxima edição do rascunho.
                try
                {
                    using var medidor = new Medidor();
                    protegido.WriteTo(medidor, ct);
                }
                catch
                {
                    if (protegido is MultipartSigned grupo && ReferenceEquals(grupo[0], corpo)) grupo.RemoveAt(0);
                    protegido.Dispose();
                    throw;
                }
                mensagem.Body = protegido;
                if (protegido is not MultipartSigned assinado || !ReferenceEquals(assinado[0], corpo)) corpo.Dispose();
            }
            catch (Exception erro) when (Traduzir(erro))
            {
                throw new AvisoComposicao("O OpenPGP não conseguiu proteger a mensagem. Confira as chaves e a senha.");
            }
        }, ct);
    }

    internal static async Task<string> AbrirAsync(CofreCorreio cofre, string conta, MimeMessage mensagem,
        AutorizarOpenPgp autorizar, CancellationToken ct)
    {
        var original = mensagem.Body ?? throw new AvisoComposicao("Conteúdo protegido indisponível.");
        var cofrePgp = new ChavesOpenPgp(cofre, conta);
        var chaves = await cofrePgp.ListarAsync(ct);
        bool cifrada = original.ContentType.IsMimeType("multipart", "encrypted");
        var email = mensagem.From.Count == 1 && mensagem.From[0] is MailboxAddress de ? de.Address : null;
        var publicas = chaves.Where(c => c.Assina && Igual.Equals(c.Endereco, email)).Take(2).ToArray();
        var remetente = publicas.Length == 1 ? await cofrePgp.ObterAsync(publicas[0], ct) : null;
        MimeEntity? aberto = null;
        try
        {
            string? assinatura = null;
            if (cifrada)
            {
                using var dados = await Task.Run(() => LerCifra(original, ct), ct);
                var ids = await Task.Run(() => Destinos(dados, ct), ct);
                var chave = chaves.FirstOrDefault(c => c.Privada && c.Cifradores.Any(ids.Contains))
                    ?? throw new AvisoComposicao("Importe a chave pessoal do destinatário nesta conta para abrir o conteúdo OpenPGP.");
                var pessoal = await cofrePgp.ObterAsync(chave, ct);
                var senha = await autorizar(new(chave, [], false, false, true), ct);
                if (string.IsNullOrEmpty(senha)) throw new AvisoComposicao("A abertura da mensagem foi cancelada.");
                using var contexto = new ContextoOpenPgp(pessoal, remetente, senha);
                senha = null;
                aberto = await Task.Run(() =>
                {
                    using var claro = new MemoriaLimitada();
                    dados.Position = 0;
                    var assinaturas = contexto.DecryptTo(dados, claro, ct);
                    if (assinaturas?.Count > 0) assinatura = Validar(assinaturas, remetente);
                    claro.Position = 0;
                    return MimeEntity.Load(claro, ct);
                }, ct);
            }
            if ((aberto ?? original).ContentType.IsMimeType("multipart", "signed"))
            {
                var assinado = aberto ?? original;
                var resultado = await Task.Run(() => Verificar(assinado, remetente, ct), ct);
                assinatura = resultado.Autor;
                aberto?.Dispose();
                aberto = resultado.Corpo;
            }
            if (aberto == null || aberto.ContentType.IsMimeType("multipart", "signed") ||
                aberto.ContentType.IsMimeType("multipart", "encrypted"))
                throw new AvisoComposicao("Formato ou número de camadas de proteção OpenPGP incompatível.");
            ct.ThrowIfCancellationRequested();
            mensagem.Body = aberto;
            aberto = null;
            original.Dispose();
            return (cifrada ? "Conteúdo OpenPGP descriptografado. " : "") + (assinatura == null ?
                "Sem assinatura digital." : $"Assinatura OpenPGP confirmada.\n{assinatura}");
        }
        catch (Exception erro) when (Traduzir(erro))
        {
            throw new AvisoComposicao(cifrada ?
                "O OpenPGP não confirmou a senha, a assinatura ou a integridade da mensagem. O conteúdo permanece protegido." :
                "Assinatura OpenPGP inválida ou chave do remetente não confirmada. O original foi preservado.");
        }
        finally { aberto?.Dispose(); }
    }

    static bool Traduzir(Exception ex) => ex is not (AvisoComposicao or OperationCanceledException or OutOfMemoryException);

    static MemoriaLimitada LerCifra(MimeEntity original, CancellationToken ct)
    {
        if (original is not Multipart { Count: 2 } partes ||
            !Igual.Equals(original.ContentType.Parameters["protocol"], "application/pgp-encrypted") ||
            partes[0] is not MimePart { Content: not null } controle || !controle.ContentType.IsMimeType("application", "pgp-encrypted") ||
            partes[1] is not MimePart { Content: not null } parte || !parte.ContentType.IsMimeType("application", "octet-stream"))
            throw new AvisoComposicao("A estrutura PGP/MIME está incompleta.");
        using var versao = new MemoriaLimitada();
        controle.Content.DecodeTo(versao, ct);
        if (versao.Length > 256 || !Igual.Equals(System.Text.Encoding.ASCII.GetString(versao.GetBuffer(), 0, (int)versao.Length).Trim(), "Version: 1"))
            throw new AvisoComposicao("Versão da mensagem OpenPGP incompatível.");
        var dados = new MemoriaLimitada();
        try { parte.Content.DecodeTo(dados, ct); return dados; }
        catch { dados.Dispose(); throw; }
    }

    static HashSet<long> Destinos(MemoryStream dados, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var entrada = new MemoryStream(dados.GetBuffer(), 0, (int)dados.Length, false);
        using var decodificado = PgpUtilities.GetDecoderStream(entrada);
        var leitor = new PgpObjectFactory(decodificado).SetThrowForUnknownCriticalPackets(true);
        var item = leitor.NextPgpObject();
        if (item is PgpMarker) item = leitor.NextPgpObject();
        if (item is not PgpEncryptedDataList lista || lista.Count == 0 ||
            lista.GetEncryptedDataObjects().Any(d => !d.IsIntegrityProtected()))
            throw new AvisoComposicao("A mensagem OpenPGP não oferece a verificação de integridade exigida.");
        return lista.GetEncryptedDataObjects().OfType<PgpPublicKeyEncryptedData>().Select(d => d.KeyId).ToHashSet();
    }

    static (MimeEntity Corpo, string Autor) Verificar(MimeEntity corpo, MaterialOpenPgp? remetente, CancellationToken ct)
    {
        using var contexto = new ContextoOpenPgp(null, remetente, null);
        // Um MIME pode ter sido carregado antes da primeira operação OpenPGP. Releitura isolada,
        // preservando CRLF e o original até que a verificação da assinatura seja bem-sucedida.
        using var dados = new MemoriaLimitada();
        var formato = FormatOptions.Default.Clone();
        formato.NewLineFormat = NewLineFormat.Dos;
        corpo.WriteTo(formato, dados, ct);
        dados.Position = 0;
        using var copia = MimeEntity.Load(dados, ct);
        if (copia is not MultipartSigned { Count: 2 } partes ||
            !Igual.Equals(partes.ContentType.Parameters["protocol"], "application/pgp-signature") ||
            !partes[1].ContentType.IsMimeType("application", "pgp-signature"))
            throw new AvisoComposicao("A estrutura da assinatura PGP/MIME está incompleta.");
        var autor = Validar(partes.Verify(contexto, ct), remetente);
        var conteudo = partes[0];
        partes.RemoveAt(0);
        return (conteudo, autor);
    }

    static string Validar(DigitalSignatureCollection assinaturas, MaterialOpenPgp? remetente)
    {
        if (remetente == null || assinaturas.Count == 0)
            throw new AvisoComposicao("Confirme uma única chave pública para o remetente antes de verificar a assinatura OpenPGP.");
        foreach (var item in assinaturas)
        {
            if (item is not OpenPgpDigitalSignature assinatura ||
                assinatura.SignerCertificate is not OpenPgpDigitalCertificate certificado ||
                !remetente.ConfereAssinador(certificado.PublicKey) ||
                assinatura.DigestAlgorithm is not (DigestAlgorithm.Sha256 or DigestAlgorithm.Sha384 or DigestAlgorithm.Sha512) ||
                assinatura.SignatureType is not (PgpSignature.BinaryDocument or PgpSignature.CanonicalTextDocument) ||
                assinatura.CreationDate > DateTime.UtcNow.AddMinutes(5) || assinatura.CreationDate < certificado.PublicKey.CreationTime ||
                assinatura.SignatureExpirationTime is > 0 && (DateTime.UtcNow - assinatura.CreationDate).TotalSeconds > assinatura.SignatureExpirationTime ||
                assinatura.CriticalHashedSubpacketTags.Any(tag => tag is not (SignatureSubpacketTag.CreationTime or
                    SignatureSubpacketTag.ExpireTime or SignatureSubpacketTag.IssuerFingerprint or SignatureSubpacketTag.IssuerKeyId)) ||
                !assinatura.Verify())
                throw new AvisoComposicao("Assinatura OpenPGP inválida, vencida ou incompatível com o remetente.");
        }
        return remetente.Dados.Descricao;
    }

    static void Limitar(long tamanho)
    {
        if (tamanho > Limite) throw new AvisoComposicao("O conteúdo OpenPGP excede o limite de 24 MiB.");
    }

    sealed class Medidor : Stream
    {
        long tamanho;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => tamanho;
        public override long Position { get => tamanho; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => Limitar(tamanho += count);
        public override void Write(ReadOnlySpan<byte> buffer) => Limitar(tamanho += buffer.Length);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    sealed class MemoriaLimitada : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) { Limitar(Position + count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Limitar(Position + buffer.Length); base.Write(buffer); }
        public override void WriteByte(byte value) { Limitar(Position + 1); base.WriteByte(value); }
        protected override void Dispose(bool disposing)
        {
            if (disposing && TryGetBuffer(out var dados)) System.Security.Cryptography.CryptographicOperations.ZeroMemory(dados.AsSpan());
            base.Dispose(disposing);
        }
    }
}
