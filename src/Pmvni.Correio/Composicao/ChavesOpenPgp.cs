using System.Security.Cryptography;
using MimeKit;
using Org.BouncyCastle.Bcpg;
using Org.BouncyCastle.Bcpg.OpenPgp;
using Org.BouncyCastle.Crypto.Parameters;

namespace Pmvni.Correio.Composicao;

/// <summary>Um vínculo confirmado pelo usuário, nunca uma confiança deduzida do e-mail ou do ID curto.</summary>
internal sealed record ChaveOpenPgp(string Endereco, string Impressao, bool Privada, bool Assina, bool Cifra, long[] Cifradores)
{
    // Ausência da geração indica uma entrada criada pelo primeiro formato do índice.
    public string Geracao { get; init; } = "";
    internal string? Substitui { get; init; }
    internal string? ContaConfirmada { get; init; }
    internal byte[]? Conferencia { get; init; }
    internal string Exibir => string.Join(" ", Impressao.Chunk(4).Select(c => new string(c)));
    internal string Descricao => $"{Endereco}\n{Exibir}";
}

/// <summary>Somente chaves fornecidas em arquivo escolhido. Não usa chaveiros do sistema, perfis ou rede.</summary>
internal sealed class ChavesOpenPgp(CofreCorreio cofre, string conta)
{
    internal const int Limite = 1024 * 1024;
    static readonly SemaphoreSlim alteracoes = new(1, 1);
    static readonly StringComparer Igual = StringComparer.OrdinalIgnoreCase;
    string Indice => "openpgp/1/" + conta;
    string Arquivo(ChaveOpenPgp chave)
    {
        string nome = $"{Indice}/{chave.Impressao}/{(chave.Privada ? "pessoal" : "publica")}";
        return chave.Geracao.Length == 0 ? nome : nome + "/" + chave.Geracao;
    }

    static bool MesmoVinculo(ChaveOpenPgp a, ChaveOpenPgp b) =>
        a.Impressao == b.Impressao && Igual.Equals(a.Endereco, b.Endereco);

    static AvisoComposicao Desatualizada() => new("A chave ou a conta mudou. Revise a impressão digital antes de continuar.");

    internal async Task<ChaveOpenPgp[]> ListarAsync(CancellationToken ct) =>
        await cofre.LerAsync<ChaveOpenPgp[]>(Indice, ct).ConfigureAwait(false) ?? [];

    internal async Task<ChaveOpenPgp> ExaminarAsync(Stream origem, string endereco, bool pessoal, CancellationToken ct)
    {
        if (!MailboxAddress.TryParse(endereco, out var email) || !Igual.Equals(email.Address, endereco) ||
            !endereco.Contains('@') || endereco.Any(char.IsControl))
            throw new AvisoComposicao("Confira o endereço que será associado à chave OpenPGP.");
        if (!origem.CanSeek || origem.Length is <= 0 or > Limite)
            throw new AvisoComposicao("Escolha um arquivo de chave OpenPGP com até 1 MiB.");
        var bytes = new byte[origem.Length];
        origem.Position = 0;
        try
        {
            await origem.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
            var dados = await Task.Run(() => MaterialOpenPgp.Ler(bytes, endereco, pessoal).Dados, ct).ConfigureAwait(false);
            var lista = await ListarAsync(ct).ConfigureAwait(false);
            return dados with
            {
                Geracao = Guid.NewGuid().ToString("N"),
                Substitui = lista.SingleOrDefault(c => MesmoVinculo(c, dados))?.Geracao,
                ContaConfirmada = conta,
                Conferencia = SHA256.HashData(bytes)
            };
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal async Task ImportarAsync(Stream origem, ChaveOpenPgp confirmada, CancellationToken ct)
    {
        if (!origem.CanSeek || origem.Length is <= 0 or > Limite) throw new AvisoComposicao("Confira o arquivo da chave OpenPGP.");
        var bytes = new byte[origem.Length];
        origem.Position = 0;
        try
        {
            await origem.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
            if (confirmada.ContaConfirmada != conta || confirmada.Conferencia == null ||
                !CryptographicOperations.FixedTimeEquals(confirmada.Conferencia, SHA256.HashData(bytes)))
                throw Desatualizada();
            var material = await Task.Run(() => MaterialOpenPgp.Ler(bytes, confirmada.Endereco, confirmada.Privada), ct).ConfigureAwait(false);
            if (material.Dados.Impressao != confirmada.Impressao) throw Desatualizada();
            await alteracoes.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var lista = await ListarAsync(ct).ConfigureAwait(false);
                var atual = lista.SingleOrDefault(c => MesmoVinculo(c, confirmada));
                if (atual?.Geracao != confirmada.Substitui || confirmada.Geracao.Length == 0 || cofre.Existe(Arquivo(confirmada)))
                    throw Desatualizada();
                if (atual?.Privada == true) await ConferirSubchavesAsync(atual, material, ct).ConfigureAwait(false);
                var dados = material.Dados with { Geracao = confirmada.Geracao };
                var nova = lista.Where(c => c != atual).Append(dados).ToArray();
                // O índice ainda aponta para os bytes anteriores até terminar a gravação da nova geração.
                var copia = material.Exportar(dados.Privada, false);
                try
                {
                    await cofre.GravarAsync(Arquivo(dados), copia, ct).ConfigureAwait(false);
                    try { await cofre.GravarAsync(Indice, nova, ct).ConfigureAwait(false); }
                    catch
                    {
                        cofre.Apagar(Arquivo(dados));
                        throw;
                    }
                }
                finally { CryptographicOperations.ZeroMemory(copia); }
                if (atual != null) RemoverCopiaSemVinculos(atual, nova);
            }
            finally { alteracoes.Release(); }
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    async Task ConferirSubchavesAsync(ChaveOpenPgp anterior, MaterialOpenPgp nova, CancellationToken ct)
    {
        if (nova.Pessoal == null)
            throw new AvisoComposicao("Já há uma chave pessoal com essa impressão. Atualize pelo arquivo protegido.");
        var dados = await cofre.LerAsync<byte[]>(Arquivo(anterior), ct).ConfigureAwait(false) ?? throw Desatualizada();
        try
        {
            // O anel salvo pode ter subchaves antigas necessárias para abrir o acervo.
            // A conferência usa apenas os identificadores públicos, sem desbloquear o segredo.
            var antiga = new PgpSecretKeyRing(dados);
            if (antiga.GetSecretKeys().Any(c => !c.IsPrivateKeyEmpty &&
                nova.Pessoal.GetSecretKey(c.PublicKey.GetFingerprint()) is not { IsPrivateKeyEmpty: false }))
                throw new AvisoComposicao("A nova cópia não contém todas as subchaves pessoais anteriores. Importe um arquivo completo.");
        }
        finally { CryptographicOperations.ZeroMemory(dados); }
    }

    void RemoverCopiaSemVinculos(ChaveOpenPgp anterior, ChaveOpenPgp[] lista)
    {
        var arquivo = Arquivo(anterior);
        // No índice original, mais de um endereço podia compartilhar a mesma cópia.
        if (!lista.Any(c => Arquivo(c) == arquivo)) cofre.Apagar(arquivo);
    }

    internal async Task<byte[]> ExportarAsync(ChaveOpenPgp chave, bool privada, CancellationToken ct)
    {
        if (privada && !chave.Privada) throw new AvisoComposicao("Só há uma chave pública para este endereço.");
        return (await ObterAsync(chave, ct).ConfigureAwait(false)).Exportar(privada, true);
    }

    internal async Task<MaterialOpenPgp> ObterAsync(ChaveOpenPgp chave, CancellationToken ct)
    {
        var bytes = await cofre.LerAsync<byte[]>(Arquivo(chave), ct).ConfigureAwait(false)
            ?? throw new AvisoComposicao("Importe novamente a chave OpenPGP correspondente.");
        try
        {
            var material = await Task.Run(() => MaterialOpenPgp.Ler(bytes, chave.Endereco, chave.Privada), ct).ConfigureAwait(false);
            if (material.Dados.Impressao != chave.Impressao) throw new AvisoComposicao("A chave não corresponde à impressão confirmada.");
            return material;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    internal async Task RemoverAsync(ChaveOpenPgp chave, CancellationToken ct)
    {
        await alteracoes.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var lista = await ListarAsync(ct).ConfigureAwait(false);
            var atual = lista.SingleOrDefault(c => MesmoVinculo(c, chave));
            if (atual == null || Arquivo(atual) != Arquivo(chave)) throw Desatualizada();
            var nova = lista.Where(c => c != atual).ToArray();
            await cofre.GravarAsync(Indice, nova, ct).ConfigureAwait(false);
            RemoverCopiaSemVinculos(atual, nova);
        }
        finally { alteracoes.Release(); }
    }
}

internal sealed class MaterialOpenPgp
{
    internal ChaveOpenPgp Dados { get; }
    internal PgpPublicKeyRing Publica { get; }
    internal PgpSecretKeyRing? Pessoal { get; }
    internal PgpPublicKey? Cifrador { get; }
    internal PgpSecretKey? Assinador { get; }
    readonly HashSet<long> assinadores = [];

    MaterialOpenPgp(PgpPublicKeyRing publica, PgpSecretKeyRing? pessoal, string endereco)
    {
        Publica = publica;
        Pessoal = pessoal;
        var principal = publica.GetPublicKey();
        if (!principal.IsMasterKey || !Util(principal)) throw Invalida();
        var uids = principal.GetUserIds().Where(id => !id.Any(char.IsControl) &&
            MailboxAddress.TryParse(id, out var m) && m.Address.Equals(endereco, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (uids.Length == 0) throw new AvisoComposicao("A chave OpenPGP não corresponde ao endereço informado.");
        var certificacao = uids.Select(id => Certificacao(principal, id)).OfType<PgpSignature>()
            .OrderByDescending(s => s.CreationTime).FirstOrDefault() ?? throw Invalida();
        if (!Vigente(certificacao, principal)) throw Invalida();
        List<long> cifras = [];
        foreach (var chave in publica.GetPublicKeys().Where(Util).OrderByDescending(c => c.CreationTime))
        {
            var vinculo = chave.IsMasterKey ? certificacao : Vinculo(principal, chave);
            if (vinculo == null || !Vigente(vinculo, chave)) continue;
            var flags = vinculo.GetHashedSubPackets().GetKeyFlags();
            var segredo = pessoal?.GetSecretKey(chave.KeyId);
            if ((flags & PgpKeyFlags.CanSign) != 0 && (chave.IsMasterKey || ConfirmarSubchave(principal, chave, vinculo)))
            {
                assinadores.Add(chave.KeyId);
                if (segredo is { IsSigningKey: true, IsPrivateKeyEmpty: false }) Assinador ??= segredo;
            }
            if (chave.IsEncryptionKey && (flags & PgpKeyFlags.CanEncryptCommunications) != 0 &&
                (pessoal == null || segredo is { IsPrivateKeyEmpty: false }))
            {
                Cifrador ??= chave;
                cifras.Add(chave.KeyId);
            }
        }
        if (Cifrador == null && (pessoal == null ? assinadores.Count == 0 : Assinador == null)) throw Invalida();
        Dados = new(endereco, Convert.ToHexString(principal.GetFingerprint()), pessoal != null,
            pessoal == null ? assinadores.Count > 0 : Assinador != null, Cifrador != null, cifras.ToArray());
    }

    internal bool ConfereAssinador(PgpPublicKey chave) => assinadores.Contains(chave.KeyId) &&
        Publica.GetPublicKey(chave.GetFingerprint()) != null;

    static AvisoComposicao Invalida() => new("Chave OpenPGP inválida, revogada, vencida ou incompatível com o uso solicitado.");

    static bool Util(PgpPublicKey chave) => chave.Version >= 4 && chave.CreationTime <= DateTime.UtcNow &&
        !chave.HasRevocation() && chave.Algorithm switch
        {
            PublicKeyAlgorithmTag.RsaGeneral or PublicKeyAlgorithmTag.RsaSign or PublicKeyAlgorithmTag.RsaEncrypt =>
                chave.BitStrength >= 2048,
            // O formato ECDH legado do GnuPG indica BitStrength = -1 para cv25519.
            // A biblioteca fornece o tipo exato da curva depois de interpretar os parâmetros públicos.
            PublicKeyAlgorithmTag.ECDH or PublicKeyAlgorithmTag.X25519 or PublicKeyAlgorithmTag.X448 =>
                chave.GetKey() is X25519PublicKeyParameters or X448PublicKeyParameters ||
                chave.GetKey() is ECPublicKeyParameters && chave.BitStrength >= 256,
            PublicKeyAlgorithmTag.ECDsa => chave.BitStrength >= 256,
            PublicKeyAlgorithmTag.EdDsa_Legacy or PublicKeyAlgorithmTag.Ed25519 or PublicKeyAlgorithmTag.Ed448 =>
                chave.GetKey() is Ed25519PublicKeyParameters or Ed448PublicKeyParameters,
            _ => false
        };

    static bool Vigente(PgpSignature assinatura, PgpPublicKey chave)
    {
        if (assinatura.HashAlgorithm is not (HashAlgorithmTag.Sha256 or HashAlgorithmTag.Sha384 or HashAlgorithmTag.Sha512
            or HashAlgorithmTag.Sha3_256 or HashAlgorithmTag.Sha3_512)) return false;
        var dados = assinatura.GetHashedSubPackets();
        if (dados == null || assinatura.CreationTime > DateTime.UtcNow) return false;
        static bool Prazo(DateTime inicio, long segundos) => segundos == 0 || (DateTime.UtcNow - inicio).TotalSeconds < segundos;
        return Prazo(chave.CreationTime, dados.GetKeyExpirationTime()) && Prazo(assinatura.CreationTime, dados.GetSignatureExpirationTime());
    }

    static PgpSignature? Certificacao(PgpPublicKey principal, string id)
    {
        // A biblioteca faz a verificação criptográfica da certificação do e-mail.
        foreach (var s in principal.GetSignaturesForId(id).Where(s => s.KeyId == principal.KeyId)
            .OrderByDescending(s => s.CreationTime))
        {
            if (!s.IsCertification() && s.SignatureType != PgpSignature.CertificationRevocation) continue;
            s.InitVerify(principal);
            if (s.VerifyCertification(id, principal)) return s.IsCertification() ? s : null;
        }
        return null;
    }

    static PgpSignature? Vinculo(PgpPublicKey principal, PgpPublicKey subchave)
    {
        foreach (var s in subchave.GetSignaturesOfType(PgpSignature.SubkeyBinding)
            .Where(s => s.KeyId == principal.KeyId).OrderByDescending(s => s.CreationTime))
        {
            s.InitVerify(principal);
            if (s.VerifyCertification(principal, subchave)) return s;
        }
        return null;
    }

    static bool ConfirmarSubchave(PgpPublicKey principal, PgpPublicKey subchave, PgpSignature vinculo)
    {
        var assinaturas = vinculo.GetHashedSubPackets().GetEmbeddedSignatures();
        for (int i = 0; i < assinaturas.Count; i++)
        {
            var s = assinaturas[i];
            if (s.SignatureType != PgpSignature.PrimaryKeyBinding || !Vigente(s, subchave)) continue;
            s.InitVerify(subchave);
            if (s.VerifyCertification(principal, subchave)) return true;
        }
        return false;
    }

    internal static MaterialOpenPgp Ler(byte[] bytes, string endereco, bool pessoal)
    {
        try
        {
            using var entrada = new MemoryStream(bytes, writable: false);
            using var leitor = PgpUtilities.GetDecoderStream(entrada);
            var fabrica = new PgpObjectFactory(leitor).SetThrowForUnknownCriticalPackets(true);
            var primeiro = fabrica.NextPgpObject();
            if (fabrica.NextPgpObject() != null)
                throw new AvisoComposicao("Importe uma única chave por arquivo e confirme a impressão digital.");
            if (primeiro is PgpPublicKeyRing publica && !pessoal) return new(publica, null, endereco);
            if (primeiro is not PgpSecretKeyRing segredo || !pessoal)
                throw new AvisoComposicao(pessoal ? "Escolha a chave pessoal protegida por senha." : "Escolha somente a chave pública do contato.");
            if (segredo.GetSecretKeys().Any(k => !k.IsPrivateKeyEmpty && (k.S2kUsage == 0 || k.KeyEncryptionAlgorithm == SymmetricKeyAlgorithmTag.Null)))
                throw new AvisoComposicao("Proteja a chave pessoal com senha antes de importá-la.");
            using var copiaPublica = new MemoryStream();
            foreach (var k in segredo.GetPublicKeys()) k.Encode(copiaPublica);
            return new(new PgpPublicKeyRing(copiaPublica.ToArray()), segredo, endereco);
        }
        catch (Exception ex) when (ex is not (AvisoComposicao or OperationCanceledException or OutOfMemoryException)) { throw Invalida(); }
    }

    internal byte[] Exportar(bool privada, bool armadura)
    {
        if (privada && Pessoal == null) throw Invalida();
        using var memoria = new MemoryStream();
        void Gravar(Stream stream)
        {
            if (privada) Pessoal!.Encode(stream);
            else Publica.Encode(stream);
        }
        if (armadura) { using var texto = new ArmoredOutputStream(memoria, false); Gravar(texto); }
        else Gravar(memoria);
        return memoria.ToArray();
    }
}
