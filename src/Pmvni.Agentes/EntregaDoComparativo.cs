using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pmvni.Agentes;

/// <summary>Somente a entrega ao Editor é repetível. O resultado validado fica na pasta da execução.</summary>
internal sealed record EntregaDoComparativo(string Destino, string? Protocolo, string HashDados, string? HashPacote,
    string Situacao, string Resultado, string? Mensagem)
{
    [JsonIgnore] internal string Pasta { get; init; } = "";
    [JsonIgnore] internal string Dados => Path.Combine(Pasta, "dados.json");
    string Recibo => Path.Combine(Pasta, "entrega-editor.json");

    static string Hash(string caminho)
    {
        using var arquivo = File.OpenRead(caminho);
        return Convert.ToHexString(SHA256.HashData(arquivo));
    }

    internal static EntregaDoComparativo Preparar(FimComparativo fim, string destino, string? protocolo) =>
        new EntregaDoComparativo(destino, protocolo, Hash(fim.Dados!), null, fim.Situacao, fim.Resultado, fim.Mensagem)
        { Pasta = fim.Pasta }.Gravar();

    EntregaDoComparativo Gravar()
    {
        var temporario = Recibo + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporario, JsonSerializer.SerializeToUtf8Bytes(this));
            File.Move(temporario, Recibo, overwrite: true);
            return this;
        }
        finally { File.Delete(temporario); }
    }

    internal static EntregaDoComparativo? Pendente(string raiz)
    {
        var pasta = Path.Combine(raiz, "comparativos");
        if (!Directory.Exists(pasta)) return null;
        foreach (var local in Directory.EnumerateDirectories(pasta, "*", new EnumerationOptions
            { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }).OrderDescending(StringComparer.Ordinal))
        {
            var recibo = Path.Combine(local, "entrega-editor.json");
            if (!File.Exists(recibo)) continue;
            try
            {
                var e = JsonSerializer.Deserialize<EntregaDoComparativo>(File.ReadAllBytes(recibo));
                if (e is not null && Path.IsPathFullyQualified(e.Destino) &&
                    string.Equals(Path.GetExtension(e.Destino), ".rpmvni", StringComparison.OrdinalIgnoreCase))
                    return e with { Pasta = local };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
        }
        return null;
    }

    internal bool PodeAbrir() => HashPacote is not null && File.Exists(Destino) && Hash(Destino) == HashPacote;
    internal bool DestinoOcupado => File.Exists(Destino) || Directory.Exists(Destino);
    internal void ConferirDados()
    {
        if (Hash(Dados) != HashDados) throw new IOException("O resultado do comparativo foi alterado após a análise. Confira a pasta " + Pasta + ".");
    }
    internal EntregaDoComparativo MudarDestino(string destino) =>
        (this with { Destino = destino, HashPacote = null }).Gravar();
    internal EntregaDoComparativo Publicado() => (this with { HashPacote = Hash(Destino) }).Gravar();
    internal void Concluir() => File.Delete(Recibo);
}
