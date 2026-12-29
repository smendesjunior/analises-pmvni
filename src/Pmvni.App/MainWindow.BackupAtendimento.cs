using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Pmvni.App;

public sealed partial class MainWindow
{
    // Apenas os dados do formulário. O perfil do navegador e a sessão do WhatsApp ficam de fora.
    sealed record BackupAtendimento(string Formato, int Versao, ConfiguracaoAtendimento Configuracao);
    const string FormatoBackupAtendimento = "pmvni.editor.atendimento";
    const int LimiteBackupAtendimento = 4 * 1024 * 1024;
    static readonly JsonSerializerOptions JsonBackupAtendimento = new()
    {
        WriteIndented = true, MaxDepth = 8, AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    static void GravarBackupAtendimento(string destino, ConfiguracaoAtendimento dados)
    {
        var copia = new BackupAtendimento(FormatoBackupAtendimento, 1, dados);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(copia, JsonBackupAtendimento);
        if (bytes.Length > LimiteBackupAtendimento) throw new InvalidDataException("O backup excede 4 MB.");
        Ajustes.GravarPreferencias(destino, JsonNode.Parse(bytes)!.AsObject());
    }

    static ConfiguracaoAtendimento LerBackupAtendimento(string caminho)
    {
        using var arquivo = File.OpenRead(caminho);
        if (arquivo.Length > LimiteBackupAtendimento) throw new InvalidDataException("O backup excede 4 MB.");
        var bytes = new byte[(int)arquivo.Length];
        arquivo.ReadExactly(bytes);
        ReadOnlySpan<byte> json = bytes;
        if (json.StartsWith(Encoding.UTF8.Preamble)) json = json[Encoding.UTF8.Preamble.Length..];
        var copia = JsonSerializer.Deserialize<BackupAtendimento>(json, JsonBackupAtendimento);
        if (copia is not { Formato: FormatoBackupAtendimento, Versao: 1 } || !AtendimentoValido(copia.Configuracao))
            throw new InvalidDataException("Escolha um backup de atendimento do Editor.");
        return copia.Configuracao;
    }
}
