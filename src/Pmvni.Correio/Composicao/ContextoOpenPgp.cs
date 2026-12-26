using MimeKit;
using MimeKit.Cryptography;
using Org.BouncyCastle.Bcpg.OpenPgp;

namespace Pmvni.Correio.Composicao;

/// <summary>Contexto efêmero, restrito às chaves confirmadas para esta operação. Sem registro global ou rede.</summary>
internal sealed class ContextoOpenPgp : OpenPgpContext
{
    readonly MaterialOpenPgp? pessoal;
    readonly MaterialOpenPgp? remetente;
    string? senha;

    internal ContextoOpenPgp(MaterialOpenPgp? pessoal, MaterialOpenPgp? remetente, string? senha)
    {
        this.pessoal = pessoal;
        this.remetente = remetente;
        this.senha = senha;
        AutoKeyRetrieve = false;
        AllowUnauthenticatedDecryption = false;
        DefaultEncryptionAlgorithm = EncryptionAlgorithm.Aes256;
    }

    protected override string GetPasswordForKey(PgpSecretKey key)
    {
        if (pessoal?.Pessoal?.GetSecretKey(key.PublicKey.GetFingerprint()) == null)
            throw new AvisoComposicao("A chave solicitada não é a confirmada.");
        if (string.IsNullOrEmpty(senha))
            throw new AvisoComposicao("O OpenPGP não conseguiu desbloquear esta chave. Confira a senha.");
        var fornecida = senha;
        senha = null;
        return fornecida;
    }

    protected override PgpPublicKeyRing? GetPublicKeyRing(long keyId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return remetente?.Publica.GetPublicKey(keyId) != null ? remetente.Publica : null;
    }

    protected override Task<PgpPublicKeyRing?> GetPublicKeyRingAsync(long keyId, CancellationToken cancellationToken) =>
        Task.FromResult(GetPublicKeyRing(keyId, cancellationToken));

    protected override PgpSecretKey GetSecretKey(long keyId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (pessoal?.Dados.Cifradores.Contains(keyId) == true && pessoal.Pessoal?.GetSecretKey(keyId) is { } chave) return chave;
        throw new PrivateKeyNotFoundException(keyId, "Não há chave pessoal confirmada para este destinatário.");
    }

    // A busca implícita, a gravação em chaveiros e a importação automática ficam desabilitadas.
    // O chamador passa os objetos PGP já verificados aos métodos de assinatura e de criptografia.
    public override bool CanSign(MailboxAddress signer, CancellationToken cancellationToken) => false;
    public override bool CanEncrypt(MailboxAddress mailbox, CancellationToken cancellationToken) => false;
    public override MimePart Export(IEnumerable<MailboxAddress> mailboxes, CancellationToken cancellationToken) => throw new NotSupportedException();
    public override Task<MimePart> ExportAsync(IEnumerable<MailboxAddress> mailboxes, CancellationToken cancellationToken) => throw new NotSupportedException();
    public override IList<PgpPublicKey> GetPublicKeys(IEnumerable<MailboxAddress> mailboxes, CancellationToken cancellationToken) => throw new NotSupportedException();
    public override PgpSecretKey GetSigningKey(MailboxAddress mailbox, CancellationToken cancellationToken) => throw new NotSupportedException();
    public override void Import(PgpPublicKeyRing keyring, CancellationToken cancellationToken) => throw new NotSupportedException();
    public override void Import(PgpPublicKeyRingBundle bundle, CancellationToken cancellationToken) => throw new NotSupportedException();
    public override void Import(PgpSecretKeyRing keyring, CancellationToken cancellationToken) => throw new NotSupportedException();
    public override void Import(PgpSecretKeyRingBundle bundle, CancellationToken cancellationToken) => throw new NotSupportedException();
    public override void Export(IEnumerable<MailboxAddress> mailboxes, Stream stream, bool armor, CancellationToken cancellationToken) => throw new NotSupportedException();
    public override Task ExportAsync(IEnumerable<MailboxAddress> mailboxes, Stream stream, bool armor, CancellationToken cancellationToken) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        senha = null;
        base.Dispose(disposing);
    }
}
