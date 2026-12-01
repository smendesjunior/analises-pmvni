using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace Pmvni.Imoveis;

public sealed partial class MobilidadePmu
{
    public sealed record Registro(string Tabela, string Id, Dictionary<string, string> Atributos)
    {
        public string Resumo => $"{Tabela} · ID {Id} · " + string.Join(" · ", Atributos.Select(p => $"{p.Key}: {p.Value}"));
    }

    readonly Dictionary<string, List<Registro>> vias = new();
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
                    var atributos = new Dictionary<string, string>();
                    for (var i = 0; i < campos.Length; i++)
                        if (i != id && i != via && valores[i].Length > 0) atributos[campos[i]] = valores[i];
                    linhas.Add(new(nome, valores[id], atributos));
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
        resultado.CarregarGeometrias(Path.Combine(pasta, "SQLink PMU"), avisos, ct);
        return resultado;
    }

    public IReadOnlyList<string> Registros(string nome) => Detalhes(nome).Select(r => r.Resumo).ToList();

    public IReadOnlyList<Registro> Detalhes(string nome) => vias.TryGetValue(Chave(nome), out var registros) ? registros : [];

    public static IEnumerable<string> ViasDoImovel(AnaliseImovel analise)
    {
        var r = analise.Registro;
        var endereco = string.Join(" ", new[] {r.Campo("tipo_do_logradouro"), r.Campo("logradouro")}.Where(s => !string.IsNullOrWhiteSpace(s)));
        return analise.Frentes.Select(f => f.Logradouro).Prepend(endereco).Where(n => !string.IsNullOrWhiteSpace(n)).DistinctBy(Chave);
    }

    public IEnumerable<LinhaFicha> ResumoDaVia(string via)
    {
        foreach (var grupo in Detalhes(via).GroupBy(r => r.Tabela))
        {
            var linhas = grupo.ToList();
            var tema = grupo.Key switch { "Calcadas" => "Calçadas", "Infraestrutura viaria" => "Via", _ => "Pontos de ônibus" };
            foreach (var campo in linhas.SelectMany(r => r.Atributos.Keys).Distinct())
            {
                // O CSV identifica a via, mas não localiza a seção de medição na testada.
                if (campo.StartsWith("Largura", StringComparison.OrdinalIgnoreCase))
                {
                    yield return new(tema == "Calçadas" ? "Largura da calçada em frente ao imóvel" : "Largura da via em frente ao imóvel",
                        "Sem medição identificada para esta testada");
                    continue;
                }
                var valores = linhas.Select(r => r.Atributos.GetValueOrDefault(campo, "")).Select(v =>
                    Regex.Replace(v.Trim(), @"^(?:\d+|sim|n[aã]o)\s*:\s*", "", RegexOptions.IgnoreCase)).Where(v => v.Length > 0).ToList();
                if (valores.Count == 0) continue;
                var distintos = valores.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                string valor;
                if (campo.StartsWith("Comprimento") &&
                    distintos.All(v => decimal.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                {
                    var numeros = distintos.Select(v => decimal.Parse(v.Replace(',', '.'), CultureInfo.InvariantCulture)).ToList();
                    string Medida(decimal n) => n.ToString("N2", CultureInfo.GetCultureInfo("pt-BR")) + " m";
                    valor = numeros.Min() == numeros.Max() ? Medida(numeros[0]) : Medida(numeros.Min()) + " a " + Medida(numeros.Max());
                }
                else if (distintos.Count > 1 && distintos.All(v => v is "Sim" or "Não"))
                    valor = $"{valores.Count(v => v == "Sim")} sim · {valores.Count(v => v == "Não")} não";
                else valor = string.Join(" / ", distintos);
                yield return new(tema + " · " + campo.TrimEnd('?'), valor);
            }
        }
    }

    public LinhaFicha TrechoDoImovel(AnaliseImovel analise)
    {
        var nomes = ViasDoImovel(analise).ToList();
        var valor = Totais.Count == 0 ? "Levantamento SQLink indisponível."
            : nomes.Any(nome => Detalhes(nome).Count > 0)
                ? "O SQLink tem registros para esta via. A tabela de calçadas não indica qual registro fica em frente a este número; a largura, o pavimento e as rampas desse ponto ainda estão sem confirmação."
                : "Trecho não identificado no levantamento disponível para a frente deste lote.";
        return new("Trecho em frente ao lote", valor);
    }
}
