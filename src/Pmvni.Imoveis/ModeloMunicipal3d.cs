using System.Text.Json;

namespace Pmvni.Imoveis;

/// <summary>Contrato do pacote 5.4 consumido pela cena e pelo índice de fachadas.</summary>
internal static class ModeloMunicipal3d
{
    internal static async Task<byte[]> LerLimitadoAsync(string caminho, int limite)
    {
        await using var arquivo = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
        var tamanho = arquivo.Length;
        if (tamanho <= 0 || tamanho > limite) throw new InvalidDataException("Tamanho inválido do arquivo do visor 3D.");
        var dados = new byte[(int)tamanho];
        await arquivo.ReadExactlyAsync(dados);
        return dados;
    }

    static bool Lista(JsonElement e, int minimo = 0, int maximo = 250_000) =>
        e.ValueKind == JsonValueKind.Array && e.GetArrayLength() >= minimo && e.GetArrayLength() <= maximo;
    static bool Numero(JsonElement e) =>
        e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out var n) && Math.Abs(n) <= 100_000_000;
    static bool Id(JsonElement e) => e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out _);
    static bool Texto(JsonElement e) => e.ValueKind == JsonValueKind.String;
    static bool Vetor(JsonElement e, int tamanho) => Lista(e, tamanho, 16) && e.EnumerateArray().Take(tamanho).All(Numero);
    static bool Ponto(JsonElement e) => Vetor(e, 2) && Math.Abs(e[0].GetDouble()) <= 200_000 && Math.Abs(e[1].GetDouble()) <= 200_000;
    static bool Aneis(JsonElement e) => Lista(e, 1, 4096) &&
        e.EnumerateArray().All(a => Lista(a, 3, 32768) && a.EnumerateArray().All(Ponto));
    static bool Opcional(JsonElement raiz, string chave, Func<JsonElement, bool> validar) =>
        !raiz.TryGetProperty(chave, out var e) || e.ValueKind == JsonValueKind.Null || validar(e);
    static bool Elementos(JsonElement raiz, string chave, Func<JsonElement, bool> validar) =>
        Opcional(raiz, chave, e => Lista(e, 0, 1_000_000) && e.EnumerateArray().All(validar));
    static bool Perfil(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("axis", out var eixo) && Vetor(eixo, 2) &&
        e.TryGetProperty("mid", out var meio) && Numero(meio) && e.TryGetProperty("slope", out var declive) && Numero(declive) &&
        e.TryGetProperty("anchor", out var ancora) && Numero(ancora) && e.TryGetProperty("tri", out var tri) &&
        Lista(tri, 9) && tri.GetArrayLength() % 9 == 0 && tri.EnumerateArray().All(Numero);
    static bool Edificacao(JsonElement e) => Lista(e, 4, 16) && Id(e[0]) &&
        (e[1].ValueKind == JsonValueKind.Null || Numero(e[1]) && e[1].GetDouble() is >= 0 and <= 2_000) &&
        Texto(e[2]) && Aneis(e[3]) && (e.GetArrayLength() == 4 || e[4].ValueKind == JsonValueKind.Null || Perfil(e[4]));
    static bool Lote(JsonElement e) => Lista(e, 4, 16) && Texto(e[0]) && Numero(e[1]) && Numero(e[2]) &&
        Lista(e[3]) && e[3].EnumerateArray().All(Id) && (e.GetArrayLength() < 5 || e[4].ValueKind == JsonValueKind.Null ||
            Vetor(e[4], 3) && Math.Abs(e[4][0].GetDouble()) <= 90 && Math.Abs(e[4][1].GetDouble()) <= 180 &&
            e[4][2].GetDouble() is >= -180 and <= 360);

    static bool Grade(JsonElement raiz, string largura, string altura, out int w, out int h)
    {
        w = h = 0;
        return raiz.ValueKind == JsonValueKind.Object && raiz.TryGetProperty(largura, out var x) &&
            raiz.TryGetProperty(altura, out var y) && Id(x) && Id(y) && x.TryGetInt32(out w) && y.TryGetInt32(out h) &&
            w is >= 2 and <= 16384 && h is >= 2 and <= 16384;
    }

    static bool Binario(JsonElement raiz, string campo, int tamanho, int colunasRelevo = 0)
    {
        if (!raiz.TryGetProperty(campo, out var dados) || !Texto(dados)) return false;
        var base64 = dados.GetString()!;
        if (base64.Length != 4 * ((tamanho + 2) / 3)) return false;
        var bytes = new byte[tamanho];
        if (!Convert.TryFromBase64String(base64, bytes, out var lidos) || lidos != tamanho) return false;
        if (colunasRelevo == 0) return true;
        // A cena rejeita uma célula com qualquer cota ausente. Exija ao menos uma face utilizável.
        bool Cota(int i) => bytes[i * 2] != 0 || bytes[i * 2 + 1] != 0;
        for (var k = colunasRelevo + 1; k < tamanho / 2; k++)
            if (k % colunasRelevo != 0 && Cota(k) && Cota(k - 1) && Cota(k - colunasRelevo) && Cota(k - colunasRelevo - 1))
                return true;
        return false;
    }

    static bool Marcos(JsonElement e) => e.ValueKind == JsonValueKind.Object && e.EnumerateObject().All(m =>
        m.Value.ValueKind == JsonValueKind.Object && m.Value.TryGetProperty("parts", out var partes) && Lista(partes) &&
        partes.EnumerateArray().All(p => p.ValueKind == JsonValueKind.Object && Opcional(p, "nome", Texto) &&
            p.TryGetProperty("color", out var cor) && (Texto(cor) || Numero(cor)) &&
            p.TryGetProperty("tri", out var tri) && Lista(tri, 0, 1_000_000) &&
            tri.GetArrayLength() % 9 == 0 && tri.EnumerateArray().All(Numero)));

    static bool Jardins(JsonElement e) => e.ValueKind == JsonValueKind.Object &&
        Elementos(e, "jardins", Aneis) && Elementos(e, "sebes", Aneis) &&
        Elementos(e, "miolos", linha => Lista(linha, 2) && Texto(linha[0]) && Aneis(linha[1]));

    internal static bool Valido(byte[] dados)
    {
        using var doc = JsonDocument.Parse(dados, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
        var raiz = doc.RootElement;
        if (!Grade(raiz, "nx", "ny", out var nx, out var ny) || (long)nx * ny > 4_194_304 ||
            !raiz.TryGetProperty("ox", out var ox) || !Numero(ox) || !raiz.TryGetProperty("oy", out var oy) || !Numero(oy) ||
            !raiz.TryGetProperty("dx", out var dx) || !Numero(dx) || dx.GetDouble() < .1 || dx.GetDouble() * nx > 200_000 ||
            !raiz.TryGetProperty("dy", out var dy) || !Numero(dy) || dy.GetDouble() < .1 || dy.GetDouble() * ny > 200_000 ||
            !Binario(raiz, "terrain", 2 * nx * ny, nx) || !raiz.TryGetProperty("buildings", out var blocos) ||
            !Lista(blocos) || !blocos.EnumerateArray().All(Edificacao)) return false;

        return Opcional(raiz, "landmarks", Marcos) && Elementos(raiz, "lotBuildings", Lote) && Elementos(raiz, "unassignedBuildingIds", Id) &&
            Elementos(raiz, "roads", e => Lista(e, 3) && Texto(e[1]) && Lista(e[2], 2) && e[2].EnumerateArray().All(Ponto)) &&
            Elementos(raiz, "districts", e => Lista(e, 3) && Texto(e[0]) && Numero(e[1]) && Numero(e[2])) &&
            Elementos(raiz, "trees", e => Vetor(e, 3)) && Elementos(raiz, "palms", e => Vetor(e, 3)) &&
            Elementos(raiz, "avenueTrees", e => Vetor(e, 3)) && Elementos(raiz, "campusPavement", Aneis) &&
            Elementos(raiz, "jardins", Aneis) && Elementos(raiz, "sebes", Aneis) &&
            Elementos(raiz, "jardimMiolos", e => Lista(e, 2) && Texto(e[0]) && Aneis(e[1])) &&
            Opcional(raiz, "plantiosVias", Jardins) &&
            Opcional(raiz, "water", e => Lista(e, 0, 1_000_000) && e.GetArrayLength() % 3 == 0 && e.EnumerateArray().All(Ponto)) &&
            Opcional(raiz, "landcover", e => Texto(e) && e.GetString()!.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)) &&
            Opcional(raiz, "br262Perfil", e => e.ValueKind == JsonValueKind.Object && Elementos(e, "cotas", Numero)) &&
            Opcional(raiz, "forest", e => Grade(e, "w", "h", out var w, out var h) && Binario(e, "bits", (w * h + 7) / 8)) &&
            Opcional(raiz, "roadTreeMask", e => Grade(e, "w", "h", out _, out var h) &&
                e.TryGetProperty("step", out var passo) && Numero(passo) && passo.GetDouble() > 0 &&
                e.TryGetProperty("rows", out var linhas) && Lista(linhas, h, h) &&
                linhas.EnumerateArray().All(l => Lista(l) && l.EnumerateArray().All(Numero)));
    }
}
