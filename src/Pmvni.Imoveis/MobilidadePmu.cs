using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace Pmvni.Imoveis;

public sealed partial class MobilidadePmu
{
    public sealed record Registro(string Tabela, string Id, Dictionary<string, string> Atributos)
    {
        public string Resumo => (Id.Length>0 ? $"{Tabela} · ID {Id} · " : $"{Tabela} · ") + string.Join(" · ", Atributos.Select(p => $"{p.Key}: {p.Value}"));
    }

    readonly Dictionary<string, List<Registro>> vias = new();
    public Dictionary<string, int> Totais { get; } = new();
    public const string Granularidade = "Vínculo pelo nome da via no cadastro. Cada ID representa um registro do SQLink; a posição do trecho na rua e o atendimento ao lote não estão confirmados.";

    static string Chave(string nome)
    {
        var texto = string.Concat(nome.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToUpperInvariant();
        texto = Regex.Replace(texto, @"[^A-Z0-9]+", " ").Trim();
        if (texto.Contains("SEM NOME") || texto.Contains("SEM DENOMINACAO")) return "";
        var partes = texto.Split(' ',2);
        if (partes.Length < 2) return texto;
        var tipo = partes[0] switch
        {
            "R" => "RUA", "AV" or "AVN" => "AVENIDA", "EST" or "ESTR" => "ESTRADA",
            "ROD" => "RODOVIA", "TV" or "TRAV" => "TRAVESSA", "PCA" => "PRACA",
            "AL" => "ALAMEDA", _ => partes[0]
        };
        return tipo + " " + partes[1];
    }

    static string SemTipo(string chave) =>
        Regex.Replace(chave, @"^(?:RUA|AVENIDA|ESTRADA|RODOVIA|TRAVESSA|PRACA|ALAMEDA|LARGO|VIELA|BECO)(?: |$)", "");

    // As chaves guardam o tipo original para detectar homônimos mesmo após retirar o prefixo.
    internal static string? ResolverNome(string nome,IEnumerable<string> alternativas)
    {
        var alvo=SemTipo(Chave(nome));
        if(alvo.Length==0) return null;
        var opcoes=alternativas.Select(Chave).Where(c=>c.Length>0).Distinct().ToArray();
        if (alvo != Chave(nome) && opcoes.Contains(Chave(nome))) return Chave(nome);
        var exatos=opcoes.Where(c=>SemTipo(c)==alvo).ToArray();
        if(exatos.Length>0) return exatos.Length==1 ? exatos[0] : null;
        var proximos=opcoes.Where(c=>GrafiaCompativel(alvo,SemTipo(c))).Take(2).ToArray();
        return proximos.Length==1 ? proximos[0] : null;
    }

    static bool GrafiaCompativel(string alvo,string opcao)
    {
        // Uma única substituição da vogal final de uma palavra longa, ancorada por outra
        // palavra idêntica. Números, pontos cardeais e abreviações permanecem literais.
        var a=alvo.Split(' '); var b=opcao.Split(' ');
        if(a.Length!=b.Length || a.Length<2) return false;
        var diferencas=0;
        var ancora=false;
        for(int i=0;i<a.Length;i++)
        {
            if(a[i]==b[i])
            {
                if(a[i].Length>=4 && a[i].All(char.IsAsciiLetter) && !Direcao(a[i])) ancora=true;
                continue;
            }
            if(++diferencas>1 || a[i].Length<6 || a[i].Length!=b[i].Length ||
                !a[i].All(char.IsAsciiLetter) || Direcao(a[i]) || Direcao(b[i]) ||
                a[i][..^1]!=b[i][..^1] || !"AEIOU".Contains(a[i][^1]) || !"AEIOU".Contains(b[i][^1])) return false;
        }
        return ancora && diferencas==1;
    }

    static bool Direcao(string palavra) =>
        palavra is "NORTE" or "SUL" or "LESTE" or "OESTE" or "NORDESTE" or "NOROESTE" or "SUDESTE" or "SUDOESTE";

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
                var via = Array.FindIndex(campos, campo => Chave(campo) == (nome == "Pontos de onibus" ? "LOCALIZACAO" : "NOME DA VIA"));
                var id = Array.FindIndex(campos, campo => Chave(campo) == "ID");
                var contagem = 0;
                while (!csv.EndOfData)
                {
                    ct.ThrowIfCancellationRequested();
                    string[] valores;
                    try { valores = csv.ReadFields() ?? []; }
                    catch (MalformedLineException) { avisos.Add($"Linha SQLink inválida: {csv.ErrorLineNumber}."); continue; }
                    
                    if (nome == "Pontos de onibus" && valores.Length > campos.Length)
                        valores = [.. valores.Take(campos.Length - 1), string.Join("; ", valores.Skip(campos.Length - 1))];
                    if (valores.Length != campos.Length) continue;
                    contagem++;
                    if (nome is not ("Calcadas" or "Infraestrutura viaria" or "Pontos de onibus") || via < 0) continue;
                    var chave = Chave(valores[via]);
                    if (chave.Length == 0) continue;
                    if (!resultado.vias.TryGetValue(chave, out var linhas)) resultado.vias[chave] = linhas = [];
                    var atributos = new Dictionary<string, string>();
                    for (var i = 0; i < campos.Length; i++)
                        if (i != id && i != via && valores[i].Length > 0) atributos[campos[i]] = valores[i];
                    linhas.Add(new(nome, id >= 0 ? valores[id].Trim() : "", atributos));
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

    public IReadOnlyList<Registro> Detalhes(string nome) => ResolverNome(nome,vias.Keys) is {} chave ? vias[chave] : [];

    public IReadOnlyList<Registro> RegistrosDoLogradouro(string nome)
    {
        var chave = ResolverNome(nome, vias.Keys.Concat(feicoes.Select(f => f.Via)));
        if (chave is null) return [];
        var registros = feicoes.Where(f => Chave(f.Via) == chave).Select(f => f.Registro).ToList();
        foreach (var linha in vias.GetValueOrDefault(chave) ?? [])
        {
            var tema = linha.Tabela switch { "Infraestrutura viaria" => "Via", "Calcadas" => "Calçada", _ => "Ponto de ônibus" };
            if (linha.Id.Length > 0 && registros.Any(r => r.Tabela == tema && r.Id == linha.Id)) continue;
            var atributos = new Dictionary<string, string>();
            foreach (var (campo, bruto) in linha.Atributos)
            {
                var valor = Regex.Replace(bruto.Trim(), @"^(?:\d+|sim|n[aã]o)\s*:\s*", "", RegexOptions.IgnoreCase);
                if ((campo.StartsWith("Comprimento") || campo.StartsWith("Largura")) &&
                    decimal.TryParse(valor.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var medida))
                    valor = medida.ToString("N2", CultureInfo.GetCultureInfo("pt-BR")) + " m";
                atributos[campo] = valor;
            }
            registros.Add(new(tema, linha.Id, atributos));
        }
        return registros;
    }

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
