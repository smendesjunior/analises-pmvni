using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;

namespace Pmvni.Agentes;

/// <summary>Um arquivo de um dos projetos comparados.</summary>
public sealed record PecaComparada(string Caminho, string Nome, string Sha256, long Tamanho);

/// <summary>Um lado da comparação (projeto A ou B): o rótulo que o analista deu e os arquivos.</summary>
public sealed record LadoComparado(string Rotulo, IReadOnlyList<PecaComparada> Pecas);

/// <summary>O que o tipo de comparação quer dizer (a escolha do formulário).</summary>
public static class TiposDeComparacao
{
    public const string Revisoes = "revisoes";
    public const string Disciplinas = "disciplinas";
    public const string Livre = "livre";

    public static IReadOnlyList<(string Id, string Nome)> Todos { get; } =
    [
        (Revisoes, "Revisão anterior × nova revisão"),
        (Disciplinas, "Projetos de disciplinas diferentes (ex.: arquitetura × bombeiros)"),
        (Livre, "Outra comparação"),
    ];

    public static string Nome(string? tipo) => Todos.FirstOrDefault(t => t.Id == tipo).Nome ?? "Outra comparação";

    /// <summary>O objetivo padrão do comparativo, pelo tipo.</summary>
    public static string Objetivo(string? tipo, string rotuloA, string rotuloB) => tipo switch
    {
        Revisoes => $"Conferir se a nova revisão ({rotuloB}) é igual à revisão anterior ({rotuloA}) e apontar tudo o que mudou: desenho, textos e cotas.",
        Disciplinas => $"Conferir se os projetos {rotuloA} e {rotuloB} representam a mesma edificação, com o mesmo desenho, os mesmos textos e as mesmas cotas.",
        _ => $"Conferir se os projetos {rotuloA} e {rotuloB} são iguais e apontar as diferenças visuais, de texto e de cotas.",
    };
}

/// <summary>Os dados do pedido que entram no relatório.</summary>
public sealed record DadosDoComparativo(string? Processo, string? Requerente, string Tipo, string? Pedido, LadoComparado A, LadoComparado B,
    string? NomeProfissional, string? CargoProfissional, DateOnly Data)
{
    /// <summary>O plugin e a versão que fizeram a comparação (vão nas fontes).</summary>
    public string? Plugin { get; init; }
    public string? Modelo { get; init; }
}

/// <summary>2026-12-06 (Relatórios › Comparar projetos): monta o <c>dados.json</c> do relatório comparativo a partir do <c>comparacao.json</c> que
/// o plugin (comparativo-chatgpt, comparativo-claude ou comparativo-antigravity) grava. A IA só compara; o Editor monta o relatório, com o modelo oficial na variante
/// <c>config.tipo = "comparativo"</c>. Nada impede o relatório: sem resultado da IA (ou com ele incompleto), o relatório sai inconclusivo e o
/// motivo vai no item e no campo conferir.</summary>
public static class ModeloComparativo
{
    public const string Iguais = "IGUAIS";
    public const string Diferentes = "DIFERENTES";
    public const string Inconclusivo = "INCONCLUSIVO";

    /// <summary>O conteúdo do relatório. <paramref name="comparacao"/> é o <c>comparacao.json</c> lido (null = a IA não entregou);
    /// <paramref name="motivo"/> diz por que não há resultado (vai no relatório quando a comparação não veio).</summary>
    public static JsonObject Montar(DadosDoComparativo d, JsonNode? comparacao, string? motivo = null)
    {
        var c = comparacao as JsonObject;
        var avisos = new List<string>();
        if (c is null)
            avisos.Add(string.IsNullOrWhiteSpace(motivo) ? "a IA não entregou o resultado da comparação" : motivo.Trim().TrimEnd('.'));

        // Conserve também uma posição ilegível: ignorá-la poderia transformar uma comparação
        // incompleta em "IGUAIS" apenas com base nas outras pranchas.
        var pares = (c?["pares"] as JsonArray)?.Select(p => p as JsonObject ?? new JsonObject()).ToList() ?? [];
        var diferencas = new List<JsonObject>();
        var ilegiveis = 0;
        if (c?["diferencas"] is JsonArray registros)
        {
            foreach (var registro in registros)
            {
                if (registro is JsonObject dif && (Texto(dif["titulo"]) is not null || Texto(dif["descricao"]) is not null))
                    diferencas.Add(dif);
                else ilegiveis++;
            }
        }
        else if (c?.ContainsKey("diferencas") == true) ilegiveis++;
        if (c is not null && c["pares"] is not JsonArray) avisos.Add("a IA não listou os pares comparados");

        // Os pares: ids estáveis (P01…), a situação normalizada.
        var paresSaida = new JsonArray();
        var situacaoDoPar = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var citadosA = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var citadosB = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = pares.Select((p, i) => Texto(p["id"]) ?? "P" + (i + 1).ToString("00", CultureInfo.InvariantCulture)).ToArray();
        var repetidos = ids.GroupBy(id => id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        static bool Descrita(JsonObject dif) => dif["descricao"] is JsonValue v && v.TryGetValue<string>(out _) && Texto(v) is not null;
        var comDiferenca = diferencas.Where(Descrita).Select(dif => Texto(dif["par"])).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var semProva = diferencas.Where(dif => !Descrita(dif)).Select(dif => Texto(dif["par"])).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < pares.Count; i++)
        {
            var p = pares[i];
            var id = ids[i];
            var sit = SituacaoDoPar(Texto(p["situacao"]));
            var a = Folha(p["a"], d.A, citadosA);
            var b = Folha(p["b"], d.B, citadosB);
            var folhasValidas = sit == "SEM_CORRESPONDENTE"
                ? (p["a"] is null && b is not null) || (p["b"] is null && a is not null)
                : a is not null && b is not null;
            var problema = repetidos.Contains(id) ? $"Identificador de par repetido ({id}). Confira a correspondência das folhas."
                : !folhasValidas ? "As folhas informadas não correspondem à situação do par. Confira a identificação dos dois lados."
                : sit != "SEM_CORRESPONDENTE" && !comDiferenca.Contains(id) &&
                    (semProva.Contains(id) || sit == "DIFERENTE" && Texto(p["resumo"]) is null)
                    ? "A diferença indicada para o par não foi descrita. Confira as folhas antes de concluir." : null;
            if (problema is not null) sit = "NAO_VERIFICADO";
            else if (sit == "IGUAL" && comDiferenca.Contains(id))
            {
                avisos.Add($"a IA marcou o par {id} como igual e registrou diferença no mesmo par");
                sit = "DIFERENTE";
            }
            situacaoDoPar[id] = sit;
            paresSaida.Add(new JsonObject
            {
                ["id"] = id,
                ["a"] = a ?? "Sem correspondente",
                ["b"] = b ?? "Sem correspondente",
                ["visual"] = Texto(p["visual"]) ?? "—",
                ["texto"] = Texto(p["texto"]) ?? "—",
                ["cotas"] = Texto(p["cotas"]) ?? "—",
                ["situacao"] = Situacao(sit),
                ["resumo"] = problema ?? Texto(p["resumo"]) ?? (sit == "SEM_CORRESPONDENTE" ? "Folha sem correspondente no outro projeto." : null),
            });
        }

        // Os itens: primeiro as diferenças, depois os pares que ficaram sem conferência ou sem correspondente, por fim os iguais (um item só).
        var itens = new JsonArray();
        var paresComDiferenca = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var contagem = new Dictionary<string, int>(StringComparer.Ordinal) { ["visual"] = 0, ["texto"] = 0, ["cota"] = 0, ["documento"] = 0 };
        foreach (var dif in diferencas)
        {
            var categoria = Categoria(Texto(dif["categoria"]));
            var par = Texto(dif["par"]);
            var vinculoIncerto = par is null || !situacaoDoPar.TryGetValue(par, out var sit) || sit == "NAO_VERIFICADO";
            var comprovada = !vinculoIncerto && Descrita(dif);
            if (comprovada) { paresComDiferenca.Add(par!); contagem[categoria]++; }
            var titulo = Texto(dif["titulo"]) ?? "Diferença sem título";
            var conferir = new List<string>();
            if (vinculoIncerto) conferir.Add($"a diferença indica um par ausente, repetido ou não verificado ({par ?? "sem identificação"}). Confira as folhas antes de concluir");
            if (Texto(dif["conferir"]) is { } cf) conferir.Add(cf);
            var descricao = Descrita(dif) ? Texto(dif["descricao"]) : null;
            if (descricao is null) conferir.Add("a IA não descreveu a diferença");
            var item = new JsonObject
            {
                ["titulo"] = NomeCategoria(categoria) + ": " + titulo,
                ["situacao"] = comprovada ? "DIVERGENCIA_INTERNA" : "NAO_COMPROVADO",
                ["verificacao"] = Juntar(descricao ?? "Diferença apontada pela IA, sem descrição.", par is null || vinculoIncerto ? null : "Par " + par + DescricaoDoPar(pares, par) + "."),
                ["providencia"] = Texto(dif["providencia"]) ?? ProvidenciaPadrao(d.Tipo),
                ["base_legal"] = Texto(dif["no_projeto_a"]) ?? "Não informado.",
                ["referencia"] = Texto(dif["no_projeto_b"]) ?? "Não informado.",
                ["categoria"] = categoria,
            };
            if (par is not null && !vinculoIncerto) item["par"] = par;
            if (conferir.Count > 0) item["conferir"] = Obs(conferir);
            itens.Add(item);
        }
        if (ilegiveis > 0)
        {
            itens.Add(new JsonObject
            {
                ["titulo"] = "Diferenças a conferir",
                ["situacao"] = "NAO_COMPROVADO",
                ["verificacao"] = $"A lista de diferenças contém {Contar(ilegiveis, "registro ilegível ou sem conteúdo", "registros ilegíveis ou sem conteúdo")}.",
                ["providencia"] = "Repetir a comparação ou comparar as pranchas manualmente.",
                ["base_legal"] = Lista(d.A),
                ["referencia"] = Lista(d.B),
                ["conferir"] = Obs(["não foi possível verificar todas as diferenças informadas pela IA"]),
            });
        }
        foreach (var p in paresSaida.OfType<JsonObject>())
        {
            var id = p["id"]!.ToString();
            var sit = situacaoDoPar[id];
            if (paresComDiferenca.Contains(id) || sit == "IGUAL") continue;
            var (titulo, situacao, verificacao) = sit switch
            {
                "SEM_CORRESPONDENTE" => ($"Folha sem correspondente: {id}", "DIVERGENCIA_INTERNA",
                    $"A folha {Texto(p["a"]) ?? ""} | {Texto(p["b"]) ?? ""} existe em um só dos projetos."),
                "DIFERENTE" => ($"Par {id} diferente", "DIVERGENCIA_INTERNA", Texto(p["resumo"]) ?? "A IA marcou o par como diferente sem detalhar a diferença."),
                _ => ($"Par {id} não verificado", "NAO_COMPROVADO", Texto(p["resumo"]) ?? "A IA não conseguiu conferir este par."),
            };
            if (sit == "SEM_CORRESPONDENTE") contagem["documento"]++;
            var item = new JsonObject
            {
                ["titulo"] = titulo,
                ["situacao"] = situacao,
                ["verificacao"] = verificacao,
                ["providencia"] = situacao == "NAO_COMPROVADO" ? "Conferir este par manualmente." : ProvidenciaPadrao(d.Tipo),
                ["base_legal"] = Texto(p["a"]) ?? "—",
                ["referencia"] = Texto(p["b"]) ?? "—",
                ["par"] = id,
            };
            if (sit is "DIFERENTE" or "NAO_VERIFICADO") item["conferir"] = Obs([sit == "DIFERENTE" ? "a diferença deste par não foi detalhada pela IA" : "par não conferido pela IA"]);
            itens.Add(item);
        }
        var iguais = paresSaida.OfType<JsonObject>().Where(p => situacaoDoPar[p["id"]!.ToString()] == "IGUAL" && !paresComDiferenca.Contains(p["id"]!.ToString())).ToList();
        if (iguais.Count > 0)
        {
            itens.Add(new JsonObject
            {
                ["titulo"] = iguais.Count == 1 ? "Par sem diferença" : $"Pares sem diferença ({iguais.Count})",
                ["pares"] = new JsonArray(iguais.Select(p => p["id"]!.DeepClone()).ToArray()),
                ["situacao"] = "ATENDE",
                ["verificacao"] = "Desenho, textos e cotas conferidos sem diferença nos pares " + string.Join(", ", iguais.Select(p => p["id"]!.ToString())) + ".",
                ["providencia"] = "Nenhuma.",
                ["base_legal"] = string.Join("; ", iguais.Select(p => p["a"]!.ToString())),
                ["referencia"] = string.Join("; ", iguais.Select(p => p["b"]!.ToString())),
            });
        }

        // Versões anteriores ao comprovante podiam devolver todos os pares como iguais e omitir uma peça inteira.
        if (paresSaida.Count > 0 && !situacaoDoPar.ContainsValue("NAO_VERIFICADO"))
        {
            var faltam = d.A.Pecas.Where(p => !citadosA.Contains(p.Nome)).Select(p => "A: " + p.Nome)
                .Concat(d.B.Pecas.Where(p => !citadosB.Contains(p.Nome)).Select(p => "B: " + p.Nome)).ToList();
            if (faltam.Count > 0)
                itens.Add(new JsonObject
                {
                    ["titulo"] = "Arquivos sem conferência",
                    ["situacao"] = "NAO_COMPROVADO",
                    ["verificacao"] = "Arquivos ausentes dos pares comparados: " + string.Join("; ", faltam) + ".",
                    ["providencia"] = "Repetir a comparação ou comparar os arquivos manualmente.",
                    ["base_legal"] = Lista(d.A),
                    ["referencia"] = Lista(d.B),
                    ["conferir"] = Obs(["nem todos os arquivos selecionados foram comparados"]),
                });
        }
        var nDif = itens.OfType<JsonObject>().Count(i => i["situacao"]?.ToString() == "DIVERGENCIA_INTERNA");
        var nNao = itens.OfType<JsonObject>().Count(i => i["situacao"]?.ToString() == "NAO_COMPROVADO");
        if (itens.Count == 0 || c is null)
        {
            itens.Add(new JsonObject
            {
                ["titulo"] = "Comparação não concluída",
                ["situacao"] = "NAO_COMPROVADO",
                ["verificacao"] = "A comparação dos projetos não foi concluída: " + string.Join("; ", avisos.DefaultIfEmpty("a IA não listou pares nem diferenças")) + ".",
                ["providencia"] = "Repetir a comparação ou comparar as pranchas manualmente.",
                ["base_legal"] = Lista(d.A),
                ["referencia"] = Lista(d.B),
                ["conferir"] = Obs(avisos.DefaultIfEmpty("a IA não listou pares nem diferenças")),
            });
            nNao++;
        }
        var resultado = nDif > 0 ? Diferentes : nNao > 0 || paresSaida.Count == 0 ? Inconclusivo : Iguais;
        var resultadoDaIa = Texto(c?["resultado"])?.ToUpperInvariant();
        if (resultadoDaIa is not null && resultadoDaIa != resultado)
            avisos.Add($"a IA concluiu {resultadoDaIa}, mas os pares e as diferenças entregues indicam {resultado}");

        var nIguais = situacaoDoPar.Values.Count(s => s == "IGUAL");
        var nParesDif = situacaoDoPar.Values.Count(s => s is "DIFERENTE" or "SEM_CORRESPONDENTE");
        var nParesNao = paresSaida.Count - nIguais - nParesDif;
        var resumoPares = $"{Contar(paresSaida.Count, "par", "pares")} • {nIguais} {(nIguais == 1 ? "igual" : "iguais")} • {nParesDif} {(nParesDif == 1 ? "diferente" : "diferentes")}"
            + (nParesNao > 0 ? $" • {nParesNao} não {(nParesNao == 1 ? "verificado" : "verificados")}" : "");
        var textoResultado = resultado switch { Iguais => "PROJETOS IGUAIS", Diferentes => "PROJETOS DIFERENTES", _ => "COMPARAÇÃO INCONCLUSIVA" };

        var principais = itens.OfType<JsonObject>().Where(i => i["situacao"]?.ToString() != "ATENDE").Select(i => i["titulo"]!.ToString()).Take(3).ToList();
        var capa = new JsonObject
        {
            ["protocolo"] = "Não se aplica",
            ["rotulo_data"] = "COMPARAÇÃO",
            ["data"] = d.Data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            ["processo"] = string.IsNullOrWhiteSpace(d.Processo) ? "Sem processo" : d.Processo.Trim(),
            ["requerente"] = string.IsNullOrWhiteSpace(d.Requerente) ? "Não informado" : d.Requerente.Trim(),
            ["quadros"] = new JsonArray(
                Quadro("PROJETO A", "g", d.A.Rotulo, Contar(d.A.Pecas.Count, "arquivo", "arquivos")),
                Quadro("PROJETO B", "g", d.B.Rotulo, Contar(d.B.Pecas.Count, "arquivo", "arquivos")),
                Quadro("PARES COMPARADOS", nParesDif > 0 ? "a" : nParesNao > 0 || paresSaida.Count == 0 ? "a" : "g", Contar(paresSaida.Count, "par", "pares"), resumoPares),
                Quadro("RESULTADO", resultado == Iguais ? "g" : resultado == Diferentes ? "r" : "a", textoResultado,
                    Contar(nDif, "diferença", "diferenças") + (nNao > 0 ? " • " + Contar(nNao, "ponto não verificado", "pontos não verificados") : ""))),
            ["pontos_confirmar"] = principais.Count > 0 ? string.Join(" • ", principais) : "Nenhuma diferença encontrada",
        };

        var objetivo = TiposDeComparacao.Objetivo(d.Tipo, d.A.Rotulo, d.B.Rotulo);
        var bloco = new JsonObject
        {
            ["tipo"] = d.Tipo,
            ["objetivo"] = string.IsNullOrWhiteSpace(d.Pedido) ? objetivo : objetivo + " Pedido do analista: " + d.Pedido.Trim(),
            ["resultado"] = textoResultado,
            ["projeto_a"] = Lado(d.A, Texto((c?["projeto_a"] as JsonObject)?["descricao"])),
            ["projeto_b"] = Lado(d.B, Texto((c?["projeto_b"] as JsonObject)?["descricao"])),
            ["pares"] = paresSaida,
            ["resumo_pares"] = resumoPares,
        };

        var fontes = new JsonArray(
            Fonte("Projeto A — " + d.A.Rotulo, Lista(d.A, comHash: true)),
            Fonte("Projeto B — " + d.B.Rotulo, Lista(d.B, comHash: true)));
        var ferramentas = (c?["ferramentas"] as JsonArray)?.Select(Texto).OfType<string>().ToList() ?? [];
        if (ferramentas.Count > 0) fontes.Add(Fonte("Ferramentas", string.Join("; ", ferramentas) + "."));
        var limitacoes = (c?["limitacoes"] as JsonArray)?.Select(Texto).OfType<string>().ToList() ?? [];
        if (limitacoes.Count > 0) fontes.Add(Fonte("Limitações", string.Join("; ", limitacoes.Select(l => l.TrimEnd('.'))) + "."));
        if (avisos.Count > 0) fontes.Add(Fonte("Observações do Editor", Maiuscula(string.Join("; ", avisos)) + "."));
        if (d.Plugin is not null)
            fontes.Add(Fonte("Comparação", "Feita pela IA com o plugin " + d.Plugin + (d.Modelo is null ? "" : " (modelo " + d.Modelo + ")") + ", a pedido do Editor PMVNI."));

        var contas = new List<string>();
        if (contagem["visual"] > 0) contas.Add(Contar(contagem["visual"], "visual", "visuais"));
        if (contagem["texto"] > 0) contas.Add(contagem["texto"] + " de texto");
        if (contagem["cota"] > 0) contas.Add(contagem["cota"] + (contagem["cota"] == 1 ? " de cota" : " de cotas"));
        if (contagem["documento"] > 0) contas.Add(contagem["documento"] + " de documento");
        var conclusao = resultado switch
        {
            Iguais => $"Os projetos {d.A.Rotulo} e {d.B.Rotulo} estão IGUAIS. Não foi encontrada diferença de desenho, texto ou cota "
                + (paresSaida.Count == 1 ? "no par comparado." : $"nos {paresSaida.Count} pares comparados."),
            Diferentes => $"Os projetos {d.A.Rotulo} e {d.B.Rotulo} estão DIFERENTES: {Contar(nDif, "diferença encontrada", "diferenças encontradas")}"
                + (contas.Count > 0 ? " (" + string.Join(", ", contas) + ")" : "") + $" em {resumoPares}.",
            _ => $"A comparação entre {d.A.Rotulo} e {d.B.Rotulo} ficou INCONCLUSIVA: há pontos não verificados e nenhuma diferença confirmada.",
        };
        if (resultadoDaIa == resultado && Texto(c?["resumo"]) is { } resumoIa) conclusao += " " + resumoIa;

        return new JsonObject
        {
            ["config"] = new JsonObject { ["orgao"] = "SECRETARIA MUNICIPAL DE OBRAS", ["tipo"] = Pmvni.Composicao.Kit.Comparativo.Tipo },
            ["capa"] = capa,
            ["comparativo"] = bloco,
            ["itens"] = itens,
            ["fontes"] = fontes,
            ["conclusao"] = conclusao,
            ["assinatura"] = new JsonObject
            {
                ["nome"] = string.IsNullOrWhiteSpace(d.NomeProfissional) ? "Responsável a confirmar na revisão" : d.NomeProfissional.Trim(),
                ["cargo"] = string.IsNullOrWhiteSpace(d.CargoProfissional) ? "Cargo a confirmar na revisão" : d.CargoProfissional.Trim(),
            },
        };
    }

    /// <summary>O resultado (IGUAIS, DIFERENTES ou INCONCLUSIVO) gravado no relatório montado.</summary>
    public static string ResultadoDe(JsonObject dados) => dados["comparativo"]?["resultado"]?.ToString() switch
    {
        "PROJETOS IGUAIS" => Iguais,
        "PROJETOS DIFERENTES" => Diferentes,
        _ => Inconclusivo,
    };

    static string SituacaoDoPar(string? s) => s?.ToUpperInvariant().Replace(' ', '_').Replace("Ã", "A", StringComparison.Ordinal) switch
    {
        "IGUAL" or "IGUAIS" => "IGUAL",
        "DIFERENTE" or "DIFERENTES" => "DIFERENTE",
        "SEM_CORRESPONDENTE" => "SEM_CORRESPONDENTE",
        _ => "NAO_VERIFICADO",
    };

    static string Situacao(string par) => par switch
    {
        "IGUAL" => "ATENDE",
        "DIFERENTE" or "SEM_CORRESPONDENTE" => "DIVERGENCIA_INTERNA",
        _ => "NAO_COMPROVADO",
    };

    static string Categoria(string? c) => c?.ToLowerInvariant() switch
    {
        "visual" or "desenho" => "visual",
        "texto" or "textual" => "texto",
        "cota" or "cotas" or "medida" => "cota",
        _ => "documento",
    };

    static string NomeCategoria(string c) => c switch { "visual" => "Visual", "texto" => "Texto", "cota" => "Cota", _ => "Documento" };

    static string ProvidenciaPadrao(string tipo) => tipo == TiposDeComparacao.Revisoes
        ? "Confirmar se a mudança foi intencional e se está indicada na nova revisão."
        : "Compatibilizar os projetos: confirmar com o responsável técnico qual informação prevalece.";

    static string DescricaoDoPar(List<JsonObject> pares, string id)
    {
        var p = pares.FirstOrDefault(x => string.Equals(Texto(x["id"]), id, StringComparison.OrdinalIgnoreCase));
        return p is null ? "" : $" ({Folha(p["a"]) ?? "sem correspondente"} × {Folha(p["b"]) ?? "sem correspondente"})";
    }

    /// <summary>"ARQ-01.pdf, p. 2 — Planta baixa (ARQ 01/05)".</summary>
    static string? Folha(JsonNode? no, LadoComparado? lado = null, HashSet<string>? citados = null)
    {
        // Entregas antigas também descrevem a folha por extenso. Um valor numérico não identifica uma folha.
        if (no is JsonValue valor && valor.TryGetValue<string>(out _) && Texto(no) is { } descricao)
        {
            if (lado is null) return descricao;
            // O formato por extenso também precisa identificar o PDF daquele lado e uma página.
            var folha = Regex.Match(descricao, @"\A(?<arquivo>.+?)\s*,?\s+p(?:[áa]g(?:ina)?)?\.?\s*(?<pagina>[0-9]+)(?:\s+[-–—].*)?\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!folha.Success || !int.TryParse(folha.Groups["pagina"].Value, NumberStyles.None,
                    CultureInfo.InvariantCulture, out var pagina) || pagina < 1) return null;
            var identificacao = folha.Groups["arquivo"].Value.TrimEnd(' ', ',');
            var correspondentes = lado.Pecas.Where(p => p.Nome.Equals(identificacao, StringComparison.OrdinalIgnoreCase) ||
                p.Caminho.Equals(identificacao, StringComparison.OrdinalIgnoreCase)).ToList();
            if (correspondentes.Count != 1) return null;
            citados?.Add(correspondentes[0].Nome);
            return descricao;
        }
        if (no is not JsonObject f || f["arquivo"] is not JsonValue nome || !nome.TryGetValue<string>(out _)) return null;
        var arquivo = Texto(f["arquivo"]);
        if (arquivo is null) return null;
        var texto = Path.GetFileName(arquivo);
        if (string.IsNullOrWhiteSpace(texto)) return null;
        if (lado is not null && !lado.Pecas.Any(p => string.Equals(p.Nome, arquivo, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Caminho, arquivo, StringComparison.OrdinalIgnoreCase))) return null;
        if (!int.TryParse(Texto(f["pagina"]), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pg) || pg <= 0) return null;
        citados?.Add(texto);
        texto += ", p. " + pg.ToString(CultureInfo.InvariantCulture);
        var detalhe = string.Join(" ", new[] { Texto(f["titulo"]), Texto(f["prancha"]) is { } pr ? "(" + pr + ")" : null }.OfType<string>());
        return detalhe.Length > 0 ? texto + " — " + detalhe : texto;
    }

    static JsonObject Lado(LadoComparado l, string? descricao) => new()
    {
        ["rotulo"] = l.Rotulo,
        ["descricao"] = descricao,
        ["pecas"] = new JsonArray(l.Pecas.Select(p => (JsonNode?)JsonValue.Create(p.Nome)).ToArray()),
    };

    static string Lista(LadoComparado l, bool comHash = false) => l.Pecas.Count == 0 ? "Nenhum arquivo."
        : string.Join("; ", l.Pecas.Select(p => comHash && p.Sha256.Length >= 12 ? $"{p.Nome} (sha256 {p.Sha256[..12]})" : p.Nome)) + ".";

    static JsonObject Quadro(string titulo, string cor, string destaque, string apoio) =>
        new() { ["titulo"] = titulo, ["cor"] = cor, ["destaque"] = destaque, ["apoio"] = apoio };

    static JsonObject Fonte(string rotulo, string texto) => new() { ["rotulo"] = rotulo, ["texto"] = texto };

    static string Obs(IEnumerable<string> motivos) => "Obs.: resultado a conferir pelo analista — " + string.Join("; ", motivos.Select(m => m.Trim().TrimEnd('.'))) + ".";

    static string Contar(int n, string um, string varios) => n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? um : varios);

    static string Juntar(string a, string? b) => b is null ? a : a.TrimEnd() + (a.TrimEnd().EndsWith('.') ? " " : ". ") + b;

    static string Maiuscula(string s) => s.Length == 0 ? s : char.ToUpper(s[0], CultureInfo.GetCultureInfo("pt-BR")) + s[1..];

    /// <summary>O texto não vazio do nó (string ou número); null para o resto.</summary>
    static string? Texto(JsonNode? no)
    {
        if (no is not JsonValue v || v.TryGetValue<bool>(out _)) return null;
        var s = v.TryGetValue<string>(out var t) ? t : v.ToJsonString();
        s = s.Trim();
        return s.Length == 0 || s == "null" ? null : s;
    }
}
