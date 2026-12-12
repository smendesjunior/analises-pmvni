using System.Globalization;
using System.Text;

namespace Pmvni.Agentes;

/// <summary>A trava "análise em curso" que o instalador do kit respeita (contrato C4, 29/11/2026): o arquivo
/// <c>%USERPROFILE%\.pmvni-kit-execucao.lock</c> fica aberto (<c>FileShare.ReadWrite | FileShare.Delete</c>) enquanto alguma análise
/// roda neste Editor; quando a última termina (bem, com falha ou cancelada), ele é fechado e apagado. O instalador considera a análise em
/// curso se não consegue abrir o arquivo em modo exclusivo. Várias análises ao mesmo tempo (processos diferentes) dividem o mesmo arquivo:
/// só a última a terminar o apaga.</summary>
public sealed class TravaDoKit : IDisposable
{
    public const string NomeDoArquivo = ".pmvni-kit-execucao.lock";

    /// <summary>O caminho padrão: na pasta do usuário (não em AppData, que o pacote do app virtualiza).</summary>
    public static string CaminhoPadrao => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), NomeDoArquivo);

    static readonly object Guarda = new();
    static readonly Dictionary<string, (FileStream Arquivo, int Contagem)> Abertas = new(StringComparer.OrdinalIgnoreCase);

    readonly string caminho;
    int solta;

    TravaDoKit(string caminho) => this.caminho = caminho;

    /// <summary>Abre (ou reaproveita) a trava. Nunca impede a análise: sem como gravar o arquivo, devolve null e a análise segue.</summary>
    public static TravaDoKit? Pegar(string? caminho = null)
    {
        caminho = Path.GetFullPath(caminho ?? CaminhoPadrao);
        lock (Guarda)
        {
            if (Abertas.TryGetValue(caminho, out var aberta))
            {
                Abertas[caminho] = (aberta.Arquivo, aberta.Contagem + 1);
                return new TravaDoKit(caminho);
            }
            FileStream? fs = null;
            try
            {
                fs = new FileStream(caminho, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                // O instalador lê "pid=<pid>" quando o arquivo não está em uso (a trava não é apagada como órfã enquanto o Editor vive).
                var conteudo = new UTF8Encoding(false).GetBytes(
                    "pid=" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "\r\n"
                    + "inicio=" + DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture) + "\r\n"
                    + "programa=Editor de Relatorios PMVNI\r\n");
                fs.SetLength(0);
                fs.Write(conteudo);
                fs.Flush(true);
                Abertas[caminho] = (fs, 1);
                return new TravaDoKit(caminho);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                try { fs?.Dispose(); } catch (IOException) { }
                return null;
            }
        }
    }

    /// <summary>Há uma trava aberta por este processo no caminho (os testes conferem).</summary>
    internal static bool Aberta(string caminho)
    {
        lock (Guarda) return Abertas.ContainsKey(Path.GetFullPath(caminho));
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref solta, 1) == 1) return;
        lock (Guarda)
        {
            if (!Abertas.TryGetValue(caminho, out var aberta)) return;
            if (aberta.Contagem > 1) { Abertas[caminho] = (aberta.Arquivo, aberta.Contagem - 1); return; }
            Abertas.Remove(caminho);
            aberta.Arquivo.Dispose();
            try
            {
                // Outro Editor pode estar com a mesma trava aberta. A exclusão ao fechar exige posse exclusiva
                // e evita a corrida entre a conferência da última instância e a remoção do arquivo.
                using var ultima = File.OpenHandle(caminho, FileMode.Open, FileAccess.ReadWrite, FileShare.None, FileOptions.DeleteOnClose);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* o instalador apaga o órfão abrível */ }
        }
    }
}
