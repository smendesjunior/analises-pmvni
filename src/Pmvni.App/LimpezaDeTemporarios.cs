using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading.Tasks;

namespace Pmvni.App;

internal static class LimpezaDeTemporarios
{
    static readonly TimeSpan Intervalo = TimeSpan.FromDays(7);
    static readonly TimeSpan Retencao = TimeSpan.FromDays(30);

    internal static async Task ExecutarPeriodicamenteAsync(Action<DateTime> limparExecucoes)
    {
        var dadosLocais = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(dadosLocais)) return;

        using var verificacao = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try
            {
                var agora = DateTime.UtcNow;
                limparExecucoes(agora);
                Executar(dadosLocais, agora);
            }
            catch (IOException) { /* Outra instância pode estar executando a limpeza. */ }
            catch (UnauthorizedAccessException) { /* Tenta novamente na próxima verificação. */ }
        } while (await verificacao.WaitForNextTickAsync().ConfigureAwait(false));
    }

    internal static void Executar(string dadosLocais, DateTime agoraUtc)
    {
        var pasta = new DirectoryInfo(Path.Combine(dadosLocais, "PMVNI", "Temporarios"));
        if (!pasta.Exists) return;
        for (DirectoryInfo? ancestral = pasta; ancestral is not null; ancestral = ancestral.Parent)
            if ((ancestral.Attributes & FileAttributes.ReparsePoint) != 0) return;

        var caminhoRegistro = Path.Combine(pasta.FullName, ".ultima-limpeza");
        try
        {
            if ((File.GetAttributes(caminhoRegistro) & FileAttributes.ReparsePoint) != 0) return;
        }
        catch (FileNotFoundException) { /* Primeira execução. */ }

        using var registro = new FileStream(caminhoRegistro, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Span<byte> dadosRegistro = stackalloc byte[sizeof(long)];
        if (registro.Length == dadosRegistro.Length)
        {
            registro.ReadExactly(dadosRegistro);
            var ultima = BinaryPrimitives.ReadInt64LittleEndian(dadosRegistro);
            if (ultima > agoraUtc.Subtract(Intervalo).Ticks && ultima <= agoraUtc.Ticks) return;
        }

        var limite = agoraUtc.Subtract(Retencao);
        var opcoes = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        foreach (var arquivo in pasta.EnumerateFiles("*", opcoes))
        {
            if (!arquivo.Extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase) &&
                !arquivo.Extension.Equals(".temp", StringComparison.OrdinalIgnoreCase)) continue;

            try
            {
                arquivo.Refresh();
                if (!arquivo.Exists || (arquivo.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    arquivo.LastWriteTimeUtc >= limite) continue;

                // A abertura exclusiva impede limpar um arquivo em uso.
                using var obsoleto = new FileStream(arquivo.FullName, FileMode.Open, FileAccess.Read,
                    FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException) { /* Arquivo em uso ou já removido. */ }
            catch (UnauthorizedAccessException) { /* Preserva arquivos sem permissão de exclusão. */ }
        }
        BinaryPrimitives.WriteInt64LittleEndian(dadosRegistro, agoraUtc.Ticks);
        registro.Position = 0;
        registro.Write(dadosRegistro);
        registro.SetLength(dadosRegistro.Length);
    }
}
