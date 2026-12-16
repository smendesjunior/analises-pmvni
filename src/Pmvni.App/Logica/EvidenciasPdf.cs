using System.Text.Json;

namespace Pmvni.App;

internal static class EvidenciasPdf
{
    internal static bool ExigeSelecao(string alcance) => alcance is "Somente seleção" or "Seleção e entorno";

    // O pedido e o histórico precisam distinguir anexos homônimos sem expor o caminho local.
    internal static (string Caminho, string Nome)[] RotularAnexos(IEnumerable<string> arquivos, IEnumerable<string> reservados)
    {
        var nomes = new HashSet<string>(reservados, StringComparer.OrdinalIgnoreCase);
        return arquivos.Distinct(StringComparer.OrdinalIgnoreCase).Select(caminho =>
        {
            var arquivo = Path.GetFileName(caminho);
            var nome = arquivo;
            for (int i = 2; !nomes.Add(nome); i++) nome = $"{arquivo} ({i})";
            return (caminho, nome);
        }).ToArray();
    }

    // A ponte já clonou a captura inteira. Outro Clone em cada região pode manter o mesmo
    // documento (incluindo os PNGs em base64) vivo em cada turno do histórico.
    internal static JsonElement[] RegioesDaCaptura(JsonElement captura) =>
        captura.GetProperty("refs").Deserialize<JsonElement[]>() ?? throw new JsonException("Captura sem regiões.");

    // Uma consulta só segue se cada região tiver sua própria imagem, na ordem da captura.
    internal static JsonElement[] Conferir(string alcance, JsonElement[] regioes, IReadOnlyList<string> imagens, bool comparar)
    {
        if (regioes.Length == 0 || imagens.Count != regioes.Length ||
            imagens.Any(i => string.IsNullOrEmpty(i) || !i.StartsWith("iVBORw0KGgo", StringComparison.Ordinal)) ||
            !regioes.All(RegiaoValida))
            throw new InvalidOperationException("A captura está incompleta. Selecione a região novamente antes de consultar a IA.");

        var selecoes = regioes.Where(r => r.GetProperty("kind").GetString() != "Página").ToArray();
        if (ExigeSelecao(alcance) && selecoes.Length != regioes.Length)
            throw new InvalidOperationException("Desenhe uma seleção na página antes de enviar.");
        if (comparar && (selecoes.Length < 2 || CalculoDaSelecaoPdf.MesmasRegioes([selecoes[0]], [selecoes[1]])))
            throw new InvalidOperationException("Escolha duas seleções diferentes para A e B. Confira IA › Contexto.");
        return selecoes;
    }

    static bool RegiaoValida(JsonElement r) =>
        r.ValueKind == JsonValueKind.Object &&
        r.TryGetProperty("kind", out var tipo) && tipo.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(tipo.GetString()) &&
        r.TryGetProperty("page", out var pagina) && pagina.ValueKind == JsonValueKind.Number && pagina.TryGetInt32(out var n) && n > 0 &&
        r.TryGetProperty("pts", out var pontos) && pontos.ValueKind == JsonValueKind.Array && pontos.GetArrayLength() >= 2 &&
        pontos.EnumerateArray().All(p => p.ValueKind == JsonValueKind.Array && p.GetArrayLength() == 2 &&
            p.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var x) && double.IsFinite(x)));
}
