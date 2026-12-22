using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Agentes;

public sealed partial class OrquestradorAnalise
{
    internal sealed record CelulaExtensa(int Linha, string Campo)
    {
        internal string Chave => $"linha_{Linha}_{Campo}";
    }

    internal static CelulaExtensa[] CelulasExtensas(JsonArray tabela) =>
        tabela.SelectMany((linha, i) => new[] { "calculo", "projeto", "limite", "texto" }
            .Where(k => linha is JsonObject o && o[k] is JsonValue v && v.TryGetValue<string>(out var t) &&
                t.EnumerateRunes().Take(101).Count() > 100)
            .Select(k => new CelulaExtensa(i+1,k))).ToArray();

    // A IA propõe a redação. Os quatro campos são os únicos editáveis nesta
    // operação. A auditoria da versão remontada decide sobre o sentido do texto.
    internal static bool AplicarCelulas(JsonArray tabela, JsonObject resposta, JsonObject campos)
    {
        var alvos = CelulasExtensas(tabela);
        if (alvos.Length == 0 || resposta.Count != alvos.Length || campos["indices"] is not (null or JsonObject)) return false;
        var linhas = tabela.DeepClone().AsArray();
        var mudou = false;
        static string[] Numeros(string s) => Regex.Matches(s,@"(?<!\d)[+−-]?\d+(?:[.,]\d+)?%?")
            .Select(m=>m.Value).ToArray();
        foreach (var alvo in alvos)
        {
            if (resposta[alvo.Chave] is not JsonValue v || !v.TryGetValue<string>(out var conteudo)) return false;
            var texto = conteudo.Trim();
            if (texto.Length == 0) continue;
            if (texto.EnumerateRunes().Take(101).Count() > 100 || texto.Any(char.IsControl) || texto.Contains("[[") ||
                texto.EndsWith('…') || texto.EndsWith("...",StringComparison.Ordinal)) continue;
            var linha = linhas[alvo.Linha-1]!.AsObject();
            var anterior = linha[alvo.Campo]!.ToString();
            var numeros = Numeros(anterior);
            var proposta = Numeros(texto);
            // Deixe intacta só a célula cuja proposta não é admissível. Uma
            // abreviação equivocada não cancela as demais verificações de G6.
            if (alvo.Campo == "texto" && proposta.Except(numeros, StringComparer.Ordinal).Any()) continue;
            if (alvo.Campo != "texto" && !numeros.SequenceEqual(proposta,StringComparer.Ordinal)) continue;
            var ressalvas = new[] { @"arredond|trunc", @"pend|a confirmar|não comprov|depende|falta|a verificar|condicionad" };
            if (ressalvas.Any(p => Regex.IsMatch(anterior,p,RegexOptions.IgnoreCase) &&
                !Regex.IsMatch(texto,p,RegexOptions.IgnoreCase))) continue;
            if (alvo.Campo == "calculo" && !Regex.Matches(anterior,@"[+÷×=≤≥]").Select(m=>m.Value)
                .SequenceEqual(Regex.Matches(texto,@"[+÷×=≤≥]").Select(m=>m.Value))) continue;
            linha[alvo.Campo] = texto;
            mudou = true;
        }
        if (!mudou) return false;
        campos["indices"] ??= new JsonObject();
        campos["indices"]!["linhas"] = linhas;
        return true;
    }
}
