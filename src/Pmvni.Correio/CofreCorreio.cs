using System.Buffers.Binary;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using MimeKit;

namespace Pmvni.Correio;

/// <summary>Dados do usuário fora do perfil legado. Gravação atômica e DPAPI, inclusive para a
/// recuperação temporária. Cada bloco é vinculado ao arquivo, à geração e à posição.</summary>
public sealed class CofreCorreio
{
    readonly string raiz;
    internal string DiretorioPrivado => raiz;
    const int Bloco = 256 * 1024;
    public CofreCorreio(string raiz)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("O cofre requer uma conta do Windows.");
        this.raiz = PastaPrivada(raiz);
        AnexosMunicipais.LimparOrfas(AnexosMunicipais.RaizTemporaria);
    }

    [SupportedOSPlatform("windows")]
    internal static string PastaPrivada(string caminho)
    {
        var pasta = new DirectoryInfo(Path.GetFullPath(caminho));
        using var usuario = WindowsIdentity.GetCurrent();
        var sid = usuario.User ?? throw new UnauthorizedAccessException();
        var regras = new DirectorySecurity();
        regras.SetAccessRuleProtection(true, false);
        regras.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        if (!pasta.Exists) pasta.Create(regras);
        pasta.Refresh();
        if (pasta.LinkTarget != null) throw new IOException("O cofre não aceita um atalho.");
        pasta.SetAccessControl(regras);
        return pasta.FullName;
    }

    string Arquivo(string chave) => Path.Combine(raiz,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(chave))) + ".dpapi");
    public bool Existe(string chave) => File.Exists(Arquivo(chave));
    public void Apagar(string chave) => File.Delete(Arquivo(chave));

    public Task GravarAsync<T>(string chave, T dados, CancellationToken ct = default) =>
        GravarFluxoAsync(chave, (destino, token) => JsonSerializer.SerializeAsync(destino, dados, cancellationToken: token), ct);

    public Task<T?> LerAsync<T>(string chave, CancellationToken ct = default) =>
        LerFluxoAsync<T>(chave, (origem, token) => JsonSerializer.DeserializeAsync<T>(origem, cancellationToken: token).AsTask(), ct);

    internal Task GravarMimeAsync(string chave, MimeMessage mensagem, CancellationToken ct)
    {
        var opcoes = FormatOptions.Default.Clone();
        opcoes.EnsureNewLine = false;
        opcoes.HiddenHeaders.Clear();
        return GravarFluxoAsync(chave, (destino, token) => mensagem.WriteToAsync(opcoes, destino, token), ct);
    }
    internal Task<MimeMessage?> LerMimeAsync(string chave, CancellationToken ct) =>
        LerFluxoAsync<MimeMessage>(chave, async (origem, token) => await MimeMessage.LoadAsync(origem, token), ct);

    internal FileStream Temporario() => Temporario(65536);

    FileStream Temporario(int buffer) => new(Path.Combine(raiz, Path.GetRandomFileName()), FileMode.CreateNew,
        FileAccess.ReadWrite, FileShare.None, buffer, FileOptions.Asynchronous | FileOptions.DeleteOnClose | FileOptions.SequentialScan);

    // O fluxo intermediário é exclusivo, sem nome previsível, e o Windows o remove mesmo após quebra do processo.
    async Task GravarFluxoAsync(string chave, Func<Stream, CancellationToken, Task> escrever, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        ct.ThrowIfCancellationRequested();
        await using var origem = Temporario(4096);
        await escrever(origem, ct).ConfigureAwait(false);
        origem.Position = 0;
        var fim = Arquivo(chave);
        var pendente = fim + "." + Guid.NewGuid().ToString("N") + ".novo";
        try
        {
            await Task.Run(async () =>
            {
                if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
                await using var destino = new FileStream(pendente, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                var cabecalho = RandomNumberGenerator.GetBytes(24);
                BinaryPrimitives.WriteInt64LittleEndian(cabecalho, origem.Length);
                await destino.WriteAsync(cabecalho, ct);
                var dados = new byte[(int)Math.Min(Bloco, origem.Length)];
                do
                {
                    var pos = origem.Position;
                    int n = (int)Math.Min(dados.Length, origem.Length - pos);
                    var trecho = n == dados.Length ? dados : new byte[n];
                    byte[] protegido;
                    try
                    {
                        await origem.ReadExactlyAsync(trecho, ct);
                        protegido = ProtectedData.Protect(trecho, Contexto(chave, cabecalho, pos), DataProtectionScope.CurrentUser);
                    }
                    finally { CryptographicOperations.ZeroMemory(trecho); }
                    await destino.WriteAsync(BitConverter.GetBytes(protegido.Length), ct);
                    await destino.WriteAsync(protegido, ct);
                } while (origem.Position < origem.Length);
                destino.Flush(true);
            }, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            File.Move(pendente, fim, true);
        }
        finally { File.Delete(pendente); }
    }

    async Task<T?> LerFluxoAsync<T>(string chave, Func<Stream, CancellationToken, Task<T?>> ler, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        ct.ThrowIfCancellationRequested();
        FileStream origem;
        try { origem = new FileStream(Arquivo(chave), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); }
        catch (FileNotFoundException) { return default; }
        using (origem)
        {
            await using var destino = Temporario(4096);
            await Task.Run(async () =>
            {
                if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
                var cabecalho = new byte[24];
                await origem.ReadExactlyAsync(cabecalho, ct);
                long total = BinaryPrimitives.ReadInt64LittleEndian(cabecalho);
                if (total < 0 || total > origem.Length) throw new InvalidDataException();
                var tam = new byte[4];
                do
                {
                    await origem.ReadExactlyAsync(tam, ct);
                    int n = BinaryPrimitives.ReadInt32LittleEndian(tam);
                    if (n is <= 0 or > Bloco + 8192) throw new InvalidDataException();
                    var bytes = new byte[n];
                    await origem.ReadExactlyAsync(bytes, ct);
                    var trecho = ProtectedData.Unprotect(bytes, Contexto(chave, cabecalho, destino.Position), DataProtectionScope.CurrentUser);
                    try
                    {
                        if (trecho.Length != Math.Min(Bloco, total - destino.Position)) throw new InvalidDataException();
                        await destino.WriteAsync(trecho, ct);
                    }
                    finally { CryptographicOperations.ZeroMemory(trecho); }
                } while (destino.Position < total);
                if (origem.Position != origem.Length) throw new InvalidDataException();
            }, ct).ConfigureAwait(false);
            destino.Position = 0;
            return await ler(destino, ct).ConfigureAwait(false);
        }
    }

    static byte[] Contexto(string chave, byte[] cabecalho, long pos) =>
        SHA256.HashData((byte[])[.. Encoding.UTF8.GetBytes("PMVNI/correio/1/" + chave), .. cabecalho, .. BitConverter.GetBytes(pos)]);
}
