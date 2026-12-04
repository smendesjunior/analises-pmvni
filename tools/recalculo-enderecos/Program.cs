using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Imoveis;

var (acervo, indice, relatorio) = (args[0], args[1], args[2]);
var banco = Path.GetDirectoryName(indice)!;
var revisoes = Path.Combine(acervo, ComplementoImovelAlfresco.NomeArquivo);
if (File.Exists(revisoes)) _ = JsonNode.Parse(File.ReadAllText(revisoes))!.AsArray();
var extrator = ComplementoImovelAlfresco.Carregar(acervo);
var original = File.ReadAllBytes(indice);
var raiz = JsonNode.Parse(original)!;
var documentos = raiz["Documentos"]!.AsArray();
var pendencias = new List<string> { "Documento;Motivo;Trecho do texto salvo" };
int alterados = 0;
string Celula(string valor) => "\"" + valor.Replace("\"", "\"\"") + "\"";
foreach (var item in documentos)
{
    string relativo = (string)item!["Relativo"]!;
    string cache = (string)item["JsonOCR"]!;
    if (!Regex.IsMatch(cache, @"^PDFS[/\\][0-9A-Fa-f]{64}\.json$")) throw new InvalidDataException(cache);
    using var arquivo = File.OpenRead(Path.Combine(banco, cache));
    using var json = JsonDocument.Parse(arquivo);
    var doc = json.RootElement;
    if (!string.Equals(doc.GetProperty("Relativo").GetString()?.Replace('\\','/'), relativo.Replace('\\','/'), StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException(relativo);
    string texto = doc.GetProperty("Texto").GetString() ?? "";
    var dados = extrator.Extrair(relativo, texto);
    var novos = JsonSerializer.SerializeToNode(dados);
    if (!JsonNode.DeepEquals(item["Dados"], novos)) { item["Dados"] = novos; alterados++; }
    if (dados.Enderecos.Count == 1) continue;
    var trecho = Regex.Match(texto, @"(?is)(?:[aô]ssunto|localizad[oa]|endere[çc]o da obra).{0,400}").Value;
    pendencias.Add(string.Join(";", Celula(relativo), Celula(dados.Enderecos.Count == 0 ? "Sem endereço" : "Divergente"), Celula(Regex.Replace(trecho, @"\s+", " "))));
}
Directory.CreateDirectory(Path.GetDirectoryName(relatorio)!);
var csv = relatorio + "." + Guid.NewGuid() + ".tmp";
File.WriteAllLines(csv, pendencias, new UTF8Encoding(true));
if (alterados > 0)
{
    if (!original.AsSpan().SequenceEqual(File.ReadAllBytes(indice))) throw new IOException("O índice mudou durante a leitura.");
    raiz["GeradoUtc"] = DateTimeOffset.UtcNow;
    var temp = indice + "." + Guid.NewGuid() + ".tmp";
    File.WriteAllText(temp, raiz.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    File.Move(temp, indice, true);
}
File.Move(csv, relatorio, true);
Console.WriteLine($"{documentos.Count} documentos, {alterados} alterados, {pendencias.Count-1} pendências. {relatorio}");
