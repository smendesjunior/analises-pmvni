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
        if (!AtendimentoValido(dados)) throw new InvalidDataException("Confira o atendente e o modelo de assinatura.");
        var copia = new BackupAtendimento(FormatoBackupAtendimento, 2, dados);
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
        var documento = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 8 });
        if (documento is not JsonObject raiz || raiz["Versao"] is not JsonValue numero ||
            !numero.TryGetValue<int>(out var versao) || versao is not (1 or 2) || raiz["Configuracao"] is not JsonObject opcoes)
            throw new InvalidDataException("Escolha um backup de atendimento do Editor.");
        if (versao == 1)
        {
            // Na primeira versão era possível deixar a assinatura desativada ou espaçar os envios.
            foreach (var campo in new[] { "Assinar", "IntervaloMinutos", "Frequencia", "ReinicioMinutos" })
                opcoes.Remove(campo);
        }
        var copia = raiz.Deserialize<BackupAtendimento>(JsonBackupAtendimento);
        if (copia is not { Formato: FormatoBackupAtendimento, Configuracao: { } dados })
            throw new InvalidDataException("Escolha um backup de atendimento do Editor.");
        dados = dados with { Modelo = ModeloAtendimento(dados.Modelo) };
        if (!AtendimentoValido(dados, permitirPendente: versao == 1))
            throw new InvalidDataException("Confira a equipe e a assinatura do backup de atendimento.");
        return dados;
    }
}
