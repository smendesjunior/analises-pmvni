using System.IO.Compression;
using System.Text.Json;

namespace Pmvni.App;

internal sealed record AtendenteWhatsApp(string Id, string Nome);

public sealed partial class MainWindow
{
    // O mesmo cadastro que fornece os cartões de e-mail. Leia só o índice, sem
    // importar as imagens, abrir a conta do Correio ou bloquear a interface.
    async Task<(IReadOnlyList<AtendenteWhatsApp> Atendentes, string IdAtivo)> AtendentesWhatsAppAsync(bool somenteKit = false)
    {
        var profissional = ajustes.Profissional;
        var raiz = ajustes.PastaKitEfetiva;
        return await Task.Run(() => PrepararAtendentesWhatsApp(raiz, profissional.Nome, profissional.Profissao, somenteKit));
    }

    static (IReadOnlyList<AtendenteWhatsApp> Atendentes, string IdAtivo) PrepararAtendentesWhatsApp(
        string raiz, string? profissional, string? profissao, bool somenteKit = false)
    {
        static string Chave(string? nome) => FiltroNavegacao.Normalizar(nome);
        static AtendenteWhatsApp Perfil(string nome, string? cargo)
        {
            var titulo = Chave(cargo).Split(' ')[0] switch
            {
                "arquiteta" or "arquiteto" or "arq." => "Arq. ",
                "engenheira" or "engenheiro" or "eng." => "Eng. ",
                _ => ""
            };
            return new("pmvni-" + Chave(nome).Replace(' ', '-'), titulo + nome);
        }

        var equipe = new Dictionary<string, AtendenteWhatsApp>(StringComparer.Ordinal);
        try
        {
            var caminho = Path.Combine(raiz, "06 - COMPLEMENTOS", "Assinaturas", "assinaturas.zip");
            using var arquivo = File.OpenRead(caminho);
            if (arquivo.Length is <= 0 or > 32 * 1024 * 1024) throw new InvalidDataException();
            using var zip = new ZipArchive(arquivo, ZipArchiveMode.Read);
            if (zip.GetEntry("assinaturas.json") is not { Length: > 0 and <= 65536 } indice)
                throw new InvalidDataException();
            using var leitura = indice.Open();
            var dados = new byte[(int)indice.Length];
            leitura.ReadExactly(dados);
            using var json = JsonDocument.Parse(dados, new JsonDocumentOptions { MaxDepth = 5 });
            var cadastro = json.RootElement;
            if (!cadastro.TryGetProperty("versao", out var versao) || !versao.TryGetInt32(out int v) || v != 1 ||
                !cadastro.TryGetProperty("cartoes", out var cartoes) || cartoes.GetArrayLength() is < 1 or > 64)
                throw new InvalidDataException();
            foreach (var item in cartoes.EnumerateArray())
            {
                if (!item.TryGetProperty("nome", out var campo) || campo.GetString()?.Trim() is not { Length: > 0 and <= 256 } nome ||
                    nome.Any(char.IsControl)) throw new InvalidDataException();
                var cargo = item.TryGetProperty("cargo", out var funcao) ? funcao.GetString() : null;
                equipe.TryAdd(Chave(nome), Perfil(nome, cargo));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
            or JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // Com o kit indisponível ainda se pode atender com o perfil da estação.
            equipe.Clear();
            if (!somenteKit && !string.IsNullOrWhiteSpace(profissional)) equipe.Add(Chave(profissional), Perfil(profissional.Trim(), profissao));
        }

        var atual = Chave(profissional);
        if (equipe.TryGetValue(atual, out var exato)) return (equipe.Values.ToArray(), exato.Id);

        // O cartão pode usar o nome curto, omitindo sobrenomes intermediários
        // do cadastro profissional. Em caso de dúvida, aguarde a escolha manual.
        static bool MesmoNome(string a, string b)
        {
            var partes = a.Split(' ');
            var outras = b.Split(' ');
            if (partes.Length < 2 || outras.Length < 2 || partes[0] != outras[0] || partes[^1] != outras[^1]) return false;
            if (partes.Length > outras.Length) (partes, outras) = (outras, partes);
            int i = 0;
            foreach (var palavra in outras)
                if (partes[i] == palavra && ++i == partes.Length) return true;
            return false;
        }
        var compativeis = equipe.Where(p => MesmoNome(p.Key, atual)).Take(2).ToArray();
        return (equipe.Values.ToArray(), compativeis.Length == 1 ? compativeis[0].Value.Id : "");
    }
}
