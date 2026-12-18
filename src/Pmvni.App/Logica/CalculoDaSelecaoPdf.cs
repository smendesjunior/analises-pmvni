using System.Text.Json;

namespace Pmvni.App;

/// <summary>Valores válidos só para as evidências capturadas no momento do comando.</summary>
internal sealed record CalculoDaSelecaoPdf(double?[] Valores, string[] Origens)
{
    static string Valor(JsonElement item, string chave) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(chave, out var v) ? v.ToString() : "";

    internal static bool Sinalizada(JsonElement item, string chave) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(chave, out var v) && v.ValueKind == JsonValueKind.True;

    internal static bool MesmasRegioes(JsonElement[] a, JsonElement[] b) =>
        a.Length == b.Length && a.Zip(b).All(par =>
            new[] { "reference", "page", "pts", "kind", "scale", "template", "rotation" }.All(k =>
                Valor(par.First, k) == Valor(par.Second, k)));

    internal static CalculoDaSelecaoPdf Ler(string nome, JsonElement[] regioes)
    {
        // A/B pode ser uma comparação entre versões. Não use o lote de uma na conta da outra.
        var mesmaVista = regioes.Select(r => (Valor(r,"page"), Valor(r,"reference"))).Distinct().Count() == 1;
        // Uma palavra que ficou na borda pode ser justamente a negação ou a unidade.
        var completo = regioes.All(r => r.ValueKind == JsonValueKind.Object &&
            !Sinalizada(r,"textTruncated") && !Sinalizada(r,"textUnavailable") && !Sinalizada(r,"textCut"));
        var texto = mesmaVista && completo
            ? string.Join("\n\n", regioes.Where(r => !r.TryGetProperty("template", out _)).Select(r => Valor(r,"text")))
            : "";
        if (regioes is [var item] && item.ValueKind == JsonValueKind.Object &&
            !item.TryGetProperty("template",out _) && item.TryGetProperty("scale",out var escala) &&
            escala.ValueKind == JsonValueKind.Object && escala.TryGetProperty("k",out var k) && Positivo(k))
        {
            if (nome == "Áreas" && Valor(item,"kind")=="Medir retângulo" &&
                item.TryGetProperty("sidesM", out var lados) && lados.ValueKind == JsonValueKind.Array &&
                lados.GetArrayLength()==2 && lados.EnumerateArray().All(Positivo))
                return new([lados[0].GetDouble(), lados[1].GetDouble()], ["Largura medida", "Comprimento medido"]);
            if (nome == "Unidades" && Valor(item,"kind") is "Distância" or "Perímetro" &&
                item.TryGetProperty("lengthM",out var comprimento) && Positivo(comprimento))
                return new([comprimento.GetDouble()], [Valor(item,"kind")+" em metros, com escala calibrada"]);
            if (nome == "Unidades" && Valor(item,"kind")=="Círculo" &&
                item.TryGetProperty("diameterM",out var diametro) && Positivo(diametro))
                return new([diametro.GetDouble()], ["Diâmetro medido"]);
        }
        var valores = CalculadoraPdf.Detectar(nome, texto, out var origens);
        return new(valores, origens);
    }

    static bool Positivo(JsonElement n) => n.ValueKind == JsonValueKind.Number &&
        n.TryGetDouble(out double x) && double.IsFinite(x) && x>0;

    // Os comandos de conferência pedem também interpretação, comparação e localização.
    // Entregue a conta local como apoio, sem reduzir a conferência a uma fórmula.
    internal static string? Operacao(AcaoPdf? acao) => (acao?.Grupo, acao?.Nome) switch
    {
        ("Rampas","Calcular inclinação") or ("Cotas e níveis","Inclinação em graus e percentual") => "Rampa",
        ("Rampas","Desnível") or ("Cotas e níveis","Diferença de nível") => "Desnível",
        ("Escadas","Pisos e espelhos") => "Escada",
        ("Índices","Taxa de ocupação") => "Ocupação",
        ("Índices","Coeficiente de aproveitamento") => "Aproveitamento",
        ("Índices","Permeabilidade") => "Permeabilidade",
        ("Aberturas","Iluminação") => "Iluminação",
        ("Aberturas","Ventilação efetiva") => "Ventilação",
        ("Estacionamento","Quantidade exigida") => "Vagas",
        _ => null
    };
}
