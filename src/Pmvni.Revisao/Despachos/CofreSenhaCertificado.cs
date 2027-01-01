using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pmvni.Revisao;

public enum ResultadoRevogacao { Concluida, LimpezaPendente, NaoConfirmada }
public sealed record ObservacaoCertificado(Guid Versao, string Identidade, bool Ativo);

/// <summary>O DPAPI protege a senha para o usuário local. O consentimento vale para os bytes
/// do arquivo e uma única revisão. Desativar invalida a revisão antes de tentar limpar a cifra.</summary>
public static class CofreSenhaCertificado
{
    sealed record Consentimento(Guid Versao, string? Identidade);

    static string Arquivo(string raiz) => Path.Combine(raiz, "segredos", "assinatura.dpapi");
    static string Registro(string raiz) => Path.Combine(raiz, "segredos", "assinatura.consentimento");

    static FileStream Travar(string raiz)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Arquivo(raiz))!);
        return new FileStream(Registro(raiz) + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
            FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    public static string Identificar(string certificado)
    {
        using var dados = File.OpenRead(certificado);
        return Convert.ToHexStringLower(SHA256.HashData(dados));
    }

    static byte[] Entropia(string identidade, Guid versao) =>
        Encoding.UTF8.GetBytes($"PMVNI-Editor-Assinatura-v2|{identidade}|{versao:N}");

    static void Substituir(string destino, byte[] conteudo)
    {
        var tmp = ArquivoGerado.Caminho(destino + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var fluxo = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fluxo.Write(conteudo);
                fluxo.Flush(true);
            }
            File.Move(tmp, ArquivoGerado.Caminho(destino), overwrite: true);
        }
        finally
        {
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    // O registro ausente inclui os perfis antigos. O caminho sozinho nunca autoriza a leitura.
    static ObservacaoCertificado Consultar(string raiz, string identidade)
    {
        Consentimento? estado;
        try { estado = JsonSerializer.Deserialize<Consentimento>(File.ReadAllBytes(Registro(raiz))); }
        catch (FileNotFoundException) { estado = null; }
        catch (JsonException) { estado = null; }
        return new(estado?.Versao ?? Guid.Empty, identidade, estado?.Identidade == identidade && estado.Versao != Guid.Empty);
    }

    public static ObservacaoCertificado Observar(string raizDados, string certificado)
    {
        var identidade = Identificar(certificado);
        using var trava = Travar(raizDados);
        return Consultar(raizDados, identidade);
    }

    public static void Guardar(string raizDados, string certificado, string senha, ObservacaoCertificado? esperado = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("DPAPI exige Windows.");
        if (string.IsNullOrEmpty(senha)) throw new ArgumentException("A senha não pode ser vazia.", nameof(senha));
        using var entrada = File.OpenRead(certificado);
        var identidade = Convert.ToHexStringLower(SHA256.HashData(entrada));
        using var trava = Travar(raizDados);
        if (esperado is not null && Consultar(raizDados, identidade) != esperado)
            throw new IOException("O certificado ou a preferência mudou. Confira a opção de lembrar a senha novamente.");
        var atual = new Consentimento(Guid.NewGuid(), identidade);
        var bytes = Encoding.UTF8.GetBytes(senha);
        try
        {
            var protegida = ProtectedData.Protect(bytes, Entropia(identidade, atual.Versao), DataProtectionScope.CurrentUser);
            Substituir(Arquivo(raizDados), protegida);
            Substituir(Registro(raizDados), JsonSerializer.SerializeToUtf8Bytes(atual));
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static bool Existe(string raizDados) => File.Exists(Arquivo(raizDados));

    public static ResultadoRevogacao Remover(string raizDados)
    {
        try
        {
            using var trava = Travar(raizDados);
            var revogado = new Consentimento(Guid.NewGuid(), null);
            Substituir(Registro(raizDados), JsonSerializer.SerializeToUtf8Bytes(revogado));
            try { File.Delete(Arquivo(raizDados)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ResultadoRevogacao.LimpezaPendente; }
            return ResultadoRevogacao.Concluida;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ResultadoRevogacao.NaoConfirmada; }
    }

    public static string? Ler(string raizDados, string certificado, ObservacaoCertificado? esperado = null)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("DPAPI exige Windows.");
        try
        {
            var identidade = Identificar(certificado);
            using var trava = Travar(raizDados);
            var estado = Consultar(raizDados, identidade);
            if (!estado.Ativo || esperado is not null && estado != esperado) return null;
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(Arquivo(raizDados)),
                Entropia(identidade, estado.Versao), DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }
}
