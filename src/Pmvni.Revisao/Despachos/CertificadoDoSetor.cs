using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Pmvni.Revisao;

/// <summary>2026-12-07, a pedido: o certificado genérico do Setor de Análise e Aprovação de Projetos. Quem não configurou um certificado
/// pessoal em Ajustes assina com ele o carimbo das pranchas e o PDF dos despachos. É autoassinado (fora da ICP-Brasil), criado pelo próprio
/// Editor na primeira vez que alguém precisa dele e guardado no kit da rede (<c>09 - CERTIFICADO DE EMISSAO\PMVNI-Setor-Analise.pfx</c>, com a
/// parte pública em <c>.cer</c> ao lado), protegido com a <b>mesma senha</b> do certificado de emissão das pranchas (<c>PMVNI-Emissao.pfx</c>).
/// Cada PC o instala no repositório pessoal do Windows (como o de emissão): sozinho quando a Engenharia deixou <c>PMVNI-Emissao.senha</c> ao
/// lado do pacote; senão, a senha é pedida uma vez. A senha nunca está no código, que é público.</summary>
public static class CertificadoDoSetor
{
    public const string Titular = "SETOR DE ANÁLISE E APROVAÇÃO DE PROJETOS";
    public const string Pasta = "09 - CERTIFICADO DE EMISSAO";
    public const string Arquivo = "PMVNI-Setor-Analise.pfx";
    public const string ArquivoPublico = "PMVNI-Setor-Analise.cer";
    const string PacoteEmissao = "PMVNI-Emissao.pfx";
    const string ArquivoSenha = "PMVNI-Emissao.senha";
    const int AnosDeValidade = 10;

    public const string Indisponivel =
        "Sem certificado pessoal configurado, o Editor assina com o certificado do Setor de Análise e Aprovação de Projetos, mas ele não foi "
        + "encontrado no kit e não pôde ser criado na rede (Z:). Conecte este computador à rede da Engenharia ou escolha o seu certificado em "
        + "Ajustes › Profissional e assinatura.";

    public const string SenhaErrada =
        "A senha não confere com a do certificado de aprovação (PMVNI-Emissao). O certificado do setor não foi instalado e nada foi assinado.";

    public static string Caminho(string kit) => Path.Combine(kit, Pasta, Arquivo);

    public static string CaminhoPublico(string kit) => Path.Combine(kit, Pasta, ArquivoPublico);

    /// <summary>Onde procurar (a cópia local do kit primeiro, depois as vias da rede) e onde criar (só a rede). Com
    /// <paramref name="somenteKitLocal"/> (roteiro e autoteste), só <paramref name="kitLocal"/>, nas duas listas.</summary>
    public static (IReadOnlyList<string> Leitura, IReadOnlyList<string> Criacao) Kits(string? kitLocal, bool somenteKitLocal)
    {
        if (somenteKitLocal) return string.IsNullOrWhiteSpace(kitLocal) ? ([], []) : ([kitLocal], [kitLocal]);
        var leitura = new List<string>();
        if (!string.IsNullOrWhiteSpace(kitLocal)) leitura.Add(kitLocal);
        leitura.AddRange(CertificacaoPrancha.KitsNaRede);
        return (leitura, CertificacaoPrancha.KitsNaRede);
    }

    /// <summary>O certificado do setor já instalado neste Windows (pela parte pública do kit), válido em <paramref name="agora"/>; ou null.</summary>
    public static CertificadoAberto? AbrirInstalado(IEnumerable<string> leitura, DateTimeOffset agora)
    {
        foreach (var kit in leitura)
        {
            X509Certificate2 publico;
            try
            {
                if (!File.Exists(CaminhoPublico(kit))) continue;
                publico = X509CertificateLoader.LoadCertificateFromFile(CaminhoPublico(kit));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { continue; }
            using (publico)
            {
                try
                {
                    var c = CertificadoDigital.AbrirDoWindows(publico.Thumbprint);
                    if (c.Certificado.RawData.AsSpan().SequenceEqual(publico.RawData) && CertificadoDigital.Problema(c.Certificado, agora) is null) return c;
                    c.Dispose();
                }
                catch (AssinaturaDigitalException) { }
            }
        }
        return null;
    }

    /// <summary>A senha que a Engenharia deixou em <c>PMVNI-Emissao.senha</c> ao lado do pacote de emissão (de qualquer kit); ou null.</summary>
    public static string? SenhaAutomatica(IEnumerable<string> leitura)
    {
        foreach (var kit in leitura)
            try
            {
                var arquivo = Path.Combine(kit, Pasta, ArquivoSenha);
                if (File.Exists(arquivo) && File.ReadAllText(arquivo).Trim() is { Length: > 0 } senha) return senha;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>Abre o certificado do setor do kit com <paramref name="senha"/> (só na memória); se não houver um válido, cria no primeiro kit
    /// de <paramref name="criacao"/> que responder, depois de conferir que a senha é a do pacote de emissão. Sem kit:
    /// <see cref="AssinaturaDigitalException"/> (<see cref="Indisponivel"/>); senha que não confere: <see cref="SenhaErrada"/>.</summary>
    public static CertificadoAberto AbrirDoKit(IEnumerable<string> leitura, IEnumerable<string> criacao, string senha, DateTimeOffset agora)
    {
        ArgumentNullException.ThrowIfNull(senha);
        var listaLeitura = leitura.ToList();
        foreach (var kit in listaLeitura)
            if (AbrirValido(Caminho(kit), senha, agora) is { } achado) return achado;
        if (!SenhaDaEmissao(listaLeitura.Concat(criacao), senha)) throw new AssinaturaDigitalException(SenhaErrada);
        foreach (var kit in criacao)
        {
            bool existe;
            try { existe = Directory.Exists(kit); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { existe = false; }
            if (!existe) continue;
            try { Criar(kit, senha, agora); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { }
            // Criado agora, ou por outra estação no mesmo instante (a troca não sobrescreve): vale o que ficou no kit.
            if (AbrirValido(Caminho(kit), senha, agora) is { } criado) return criado;
        }
        throw new AssinaturaDigitalException(Indisponivel);
    }

    /// <summary>Instala no repositório pessoal do Windows o certificado do setor do kit (criado antes, se preciso) e o devolve aberto de lá.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static CertificadoAberto Instalar(IEnumerable<string> leitura, IEnumerable<string> criacao, string senha, DateTimeOffset agora)
    {
        string? caminho;
        using (var aberto = AbrirDoKit(leitura, criacao, senha, agora))
            caminho = leitura.Concat(criacao).Select(Caminho).FirstOrDefault(c => AbrirValido(c, senha, agora) is { } v && Soltar(v, aberto.Certificado));
        if (caminho is null) throw new AssinaturaDigitalException(Indisponivel);
        using (var persistente = X509CertificateLoader.LoadPkcs12FromFile(caminho, senha, X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.UserKeySet))
        {
            using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadWrite);
            store.Add(persistente);
        }
        return AbrirInstalado(leitura.Concat(criacao), agora) ?? throw new AssinaturaDigitalException(Indisponivel);
    }

    /// <summary>Solta <paramref name="v"/> e diz se é o mesmo certificado de <paramref name="alvo"/>.</summary>
    static bool Soltar(CertificadoAberto v, X509Certificate2 alvo)
    {
        using (v) return v.Certificado.RawData.AsSpan().SequenceEqual(alvo.RawData);
    }

    /// <summary>A senha abre o pacote de emissão das pranchas de algum kit ("mesma senha do outro").</summary>
    static bool SenhaDaEmissao(IEnumerable<string> kits, string senha)
    {
        foreach (var kit in kits)
            try
            {
                var pacote = Path.Combine(kit, Pasta, PacoteEmissao);
                if (!File.Exists(pacote)) continue;
                using var c = X509CertificateLoader.LoadPkcs12FromFile(pacote, senha, X509KeyStorageFlags.EphemeralKeySet);
                return true;
            }
            catch (CryptographicException) { return false; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    }

    static CertificadoAberto? AbrirValido(string caminho, string senha, DateTimeOffset agora)
    {
        try
        {
            if (!File.Exists(caminho)) return null;
            var c = CertificadoDigital.AbrirArquivo(caminho, senha);
            if (CertificadoDigital.Problema(c.Certificado, agora) is null) return c;
            c.Dispose();
        }
        catch (Exception e) when (e is AssinaturaDigitalException or IOException or UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>Gera o par de chaves e grava o <c>.pfx</c> (com <paramref name="senha"/>) e o <c>.cer</c> por temporários movidos sem
    /// sobrescrever um certificado que ainda vale (um vencido ou ilegível é trocado).</summary>
    internal static void Criar(string kit, string senha, DateTimeOffset agora)
    {
        var caminho = Caminho(kit);
        var nome = new X500DistinguishedNameBuilder();
        nome.AddCommonName(Titular);
        nome.AddOrganizationName("Prefeitura Municipal de Venda Nova do Imigrante");
        using var rsa = RSA.Create(3072);
        var pedido = new CertificateRequest(nome.Build(), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        pedido.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, critical: true));
        using var certificado = pedido.CreateSelfSigned(agora.AddMinutes(-5), agora.AddYears(AnosDeValidade));
        var pfx = certificado.Export(X509ContentType.Pfx, senha);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        var sufixo = "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        string tmp = caminho + sufixo, tmpPublico = CaminhoPublico(kit) + sufixo;
        try
        {
            File.WriteAllBytes(ArquivoGerado.Caminho(tmp), pfx);
            File.WriteAllBytes(ArquivoGerado.Caminho(tmpPublico), certificado.Export(X509ContentType.Cert));
            if (File.Exists(caminho) && AbrirValido(caminho, senha, agora) is { } valido) { valido.Dispose(); return; }
            File.Move(tmp, ArquivoGerado.Caminho(caminho), overwrite: File.Exists(caminho));
            File.Move(tmpPublico, ArquivoGerado.Caminho(CaminhoPublico(kit)), overwrite: true);
        }
        finally
        {
            foreach (var t in new[] { tmp, tmpPublico })
                try { if (File.Exists(t)) File.Delete(t); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
