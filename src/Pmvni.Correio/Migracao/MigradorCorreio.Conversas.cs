using System.Security.Cryptography;
using System.Text.Json;

namespace Pmvni.Correio.Migracao;

internal sealed record RegistroAnterior(string Conversa, string Autor, string Texto, DateTimeOffset Quando);

public sealed partial class MigradorCorreio
{
    // Os logs anteriores são apenas consultados, fora das sessões ativas e nunca usados para endereçar envios.
    internal async Task<RegistroAnterior[]> ConversasAnterioresAsync(CentralCorreio central, string pesquisa,
        CancellationToken ct)
    {
        if (central.Opcoes.ImportacaoCorreio is not { } nome) return [];
        var pasta = PastaBackup(nome);
        if (!Directory.Exists(pasta)) throw new InvalidDataException("Cópia de segurança indisponível.");
        var inventario = await new CofreCorreio(pasta).LerAsync<EntradaPerfil[]>(ChaveInventario, ct).ConfigureAwait(false)
            ?? throw new InvalidDataException("Inventário indisponível.");
        var resultado = new List<RegistroAnterior>();
        foreach (var entrada in inventario.Where(a => !a.Pasta && a.Relativo.StartsWith(@"logs\", StringComparison.OrdinalIgnoreCase) &&
            a.Relativo.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).OrderByDescending(a => a.Modificado))
        {
            ct.ThrowIfCancellationRequested();
            var arquivo = Resolver(Resolver(pasta, "Perfil"), entrada.Relativo);
            await using var leitura = File.OpenRead(arquivo);
            if (leitura.Length != entrada.Tamanho ||
                Convert.ToHexString(await SHA256.HashDataAsync(leitura, ct).ConfigureAwait(false)) != entrada.Sha256)
                throw new InvalidDataException("O histórico preservado não passou na verificação de integridade.");
            if (leitura.Length > Intercambio.Limite) continue;
            leitura.Position = 0;
            using var leitor = new StreamReader(leitura);
            var conversa = "";
            var mensagens = new Dictionary<string, RegistroAnterior>();
            try
            {
                while (await leitor.ReadLineAsync(ct).ConfigureAwait(false) is { } linha)
                {
                    if (string.IsNullOrWhiteSpace(linha)) continue;
                    using var json = JsonDocument.Parse(linha, new JsonDocumentOptions { MaxDepth = 12 });
                    var r = json.RootElement;
                    if (r.ValueKind != JsonValueKind.Object) continue;
                    string Campo(string k) => r.TryGetProperty(k, out var valor) && valor.ValueKind == JsonValueKind.String
                        ? valor.GetString() ?? "" : "";
                    if (conversa.Length == 0)
                    {
                        if (Campo("account").Length == 0 || Campo("name").Length == 0) break;
                        conversa = Campo("account") + " · " + Campo("name");
                        continue;
                    }
                    var id = Campo("remoteId");
                    if (id.Length == 0) id = Guid.NewGuid().ToString("N");
                    if (r.TryGetProperty("flags", out var flags) && flags.ValueKind == JsonValueKind.Array &&
                        flags.EnumerateArray().Any(f => f.ValueKind == JsonValueKind.String && f.GetString() == "deleted"))
                    {
                        mensagens.Remove(id);
                        continue;
                    }
                    if (!DateTimeOffset.TryParse(Campo("date"), out var data)) continue;
                    var texto = HtmlSeguro.Texto(Campo("text"));
                    if (texto.Length > 0)
                        mensagens[id] = new(conversa, Campo("who"), texto[..Math.Min(texto.Length, 4096)], data);
                }
            }
            catch (JsonException) { continue; }
            resultado.AddRange(mensagens.Values.Where(m => pesquisa.Length == 0 ||
                Pesquisa.Contem(m.Conversa + " " + m.Autor + " " + m.Texto, pesquisa)).OrderByDescending(m => m.Quando)
                .Take(200 - resultado.Count));
            if (resultado.Count == 200) break;
        }
        return resultado.OrderByDescending(m => m.Quando).ToArray();
    }
}
