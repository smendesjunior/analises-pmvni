using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace Pmvni.Imoveis;

public sealed class MobilidadePmu
{
    readonly Dictionary<string, List<string>> vias = new();
    public Dictionary<string, int> Totais { get; } = new();
    public const string Granularidade = "Vínculo pelo nome da via no cadastro. Cada ID representa um registro do SQLink; a posição do trecho na rua e o atendimento ao lote não estão confirmados.";

    static string Chave(string nome)
    {
        var texto = string.Concat(nome.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToUpperInvariant();
        texto = Regex.Replace(texto, @"[^A-Z0-9]+", " ").Trim();
        texto = Regex.Replace(texto, @"^R ", "RUA ");
        texto = Regex.Replace(texto, @"^AV ", "AVENIDA ");
        texto = Regex.Replace(texto, @"^ESTR ", "ESTRADA ");
        texto = Regex.Replace(texto, @"^ROD ", "RODOVIA ");
        return texto.Contains("SEM NOME") || texto.Contains("SEM DENOMINACAO") ? "" : texto;
    }

    public static MobilidadePmu Carregar(string pasta, List<string> avisos, CancellationToken ct)
    {
        var resultado = new MobilidadePmu();
        foreach (var nome in new[] { "Calcadas", "Infraestrutura viaria", "Pontos de onibus", "Sinalizacao", "Contagem de veiculos", "Documentacao", "Pesquisa ciclistas", "Pesquisa logistica urbana", "Pesquisa OD" })
        {
            var arquivo = Path.Combine(pasta, "SQLink PMU", nome + ".csv");
            if (!File.Exists(arquivo)) continue;
            try
            {
                using var csv = new TextFieldParser(arquivo, Encoding.UTF8, true);
                csv.SetDelimiters(";");
                var campos = csv.ReadFields() ?? [];
                var via = Array.IndexOf(campos, nome == "Pontos de onibus" ? "Localização" : "Nome da Via");
                var id = Array.IndexOf(campos, "ID");
                var contagem = 0;
                while (!csv.EndOfData)
                {
                    ct.ThrowIfCancellationRequested();
                    var valores = csv.ReadFields();
                    if (valores is null) continue;
                    if (nome == "Pontos de onibus" && valores.Length > campos.Length)
                        valores = [.. valores.Take(campos.Length - 1), string.Join("; ", valores.Skip(campos.Length - 1))];
                    if (valores.Length != campos.Length) continue;
                    contagem++;
                    if (nome is not ("Calcadas" or "Infraestrutura viaria" or "Pontos de onibus") || via < 0 || id < 0) continue;
                    var chave = Chave(valores[via]);
                    if (chave.Length == 0) continue;
                    if (!resultado.vias.TryGetValue(chave, out var linhas)) resultado.vias[chave] = linhas = [];
                    var atributos = campos.Select((campo, i) => i != id && i != via && valores[i].Length > 0 ? campo + ": " + valores[i] : null).Where(x => x is not null);
                    linhas.Add($"{nome} · ID {valores[id]} · {string.Join(" · ", atributos)}");
                }
                resultado.Totais[nome] = contagem;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MalformedLineException)
            { avisos.Add($"Leitura incompleta de SQLink PMU/{nome}.csv."); }
        }
        foreach (var nome in new[] { "Pesquisa ciclistas", "Pesquisa logistica urbana" })
        {
            var caminho = Path.Combine(pasta, "SQLink PMU", nome + ".geojson");
            if (!File.Exists(caminho)) continue;
            try
            {
                using var arquivo = File.OpenRead(caminho);
                using var doc = System.Text.Json.JsonDocument.Parse(arquivo);
                if (doc.RootElement.TryGetProperty("features", out var itens) && itens.ValueKind == System.Text.Json.JsonValueKind.Array)
                    resultado.Totais[nome + " (pontos no GeoJSON)"] = itens.GetArrayLength();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            { avisos.Add($"Inventário indisponível para {nome}.geojson."); }
        }
        return resultado;
    }

    public IReadOnlyList<string> Registros(string nome) => vias.TryGetValue(Chave(nome), out var registros) ? registros : [];

    public IEnumerable<LinhaFicha> DoImovel(AnaliseImovel analise)
    {
        var r = analise.Registro;
        var endereco = string.Join(" ", new[] {r.Campo("tipo_do_logradouro"), r.Campo("logradouro")}.Where(s => !string.IsNullOrWhiteSpace(s)));
        foreach (var nome in analise.Frentes.Select(f => f.Logradouro).Prepend(endereco).DistinctBy(Chave))
            foreach (var registro in Registros(nome)) yield return new(nome, registro);
    }
}
