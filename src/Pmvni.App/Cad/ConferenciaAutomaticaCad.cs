using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Acompanhamento;

namespace Pmvni.App.Cad;

/// <summary>Um texto do desenho, como a página o envia para a leitura do carimbo (coordenadas nas unidades do layout).</summary>
internal sealed record TextoDaPrancha(string Id, string Layout, string Texto, double X, double Y, double Altura);

/// <summary>Um dado do carimbo (autor, proprietário, endereço…): o valor, os textos de onde saiu (para Localizar) e quem o achou
/// (<c>regra</c> = leitura por regras; <c>ia</c> = completado pela IA e conferido contra a linha da prancha).</summary>
internal sealed record DadoDoCarimbo(string Chave, string Rotulo, string Valor, IReadOnlyList<string> Ids, string Origem);

/// <summary>Uma área ou índice declarado no quadro de áreas. <see cref="Chave"/>: terreno, construida, projecao, permeavel, computavel,
/// pavimento, outra, to, ca, tp.</summary>
internal sealed record AreaDeclarada(string Chave, string Rotulo, double Valor, string Unidade, string Texto, IReadOnlyList<string> Ids, string Origem);

/// <summary>Uma linha de texto da prancha (textos vizinhos na mesma altura, juntados da esquerda para a direita).</summary>
internal sealed record LinhaDaPrancha(int Numero, string Layout, string Texto, IReadOnlyList<string> Ids, double X, double Y, double Altura);

/// <summary>O que se leu do carimbo e do quadro de áreas, e as linhas que servem de contexto para a IA completar.</summary>
internal sealed record LeituraDoCarimbo(IReadOnlyList<DadoDoCarimbo> Campos, IReadOnlyList<AreaDeclarada> Areas, IReadOnlyList<LinhaDaPrancha> Linhas);

/// <summary>As quatro funções de IA da conferência do CAD (2026-12-11), na parte que não depende da janela: as instruções de cada pedido,
/// o enxugamento do contexto que a página monta, a leitura do carimbo e do quadro de áreas por regras e a validação das respostas da IA
/// antes do uso. Regra de todas: a geometria e os números vêm do cálculo (cad-checks.js); a IA só classifica, associa e redige, e o que
/// ela devolve só vale se apontar para ids, linhas e valores que estavam no pedido.</summary>
internal static class ConferenciaAutomaticaCad
{
    // ───────────── contexto ─────────────

    /// <summary>Copia o contexto que a página montou, cortando textos longos e listas compridas, até caber em
    /// <see cref="IaCad.LimiteContexto"/>. Devolve o JSON enviado e o mesmo conteúdo em nós (a validação confere a resposta contra o que
    /// a IA de fato recebeu).</summary>
    internal static (string Json, JsonNode Nos) Enxugar(JsonElement contexto)
    {
        foreach (var (itens, texto) in new[] { (120, 200), (60, 160), (30, 120), (15, 80), (8, 60) })
        {
            var nos = Copiar(contexto, itens, texto, 0) ?? new JsonObject();
            var json = nos.ToJsonString(IaCad.OpcoesJson);
            if (json.Length <= IaCad.LimiteContexto) return (json, nos);
        }
        throw new InvalidOperationException("O resumo do desenho ficou grande demais para a IA. Restrinja o pedido a um layout ou a uma seleção menor.");
    }

    static JsonNode? Copiar(JsonElement e, int maxItens, int maxTexto, int nivel)
    {
        if (nivel > 8) return null;
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                var o = new JsonObject();
                foreach (var p in e.EnumerateObject().Take(60))
                    if (p.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) && Copiar(p.Value, maxItens, maxTexto, nivel + 1) is { } filho)
                        o[p.Name.Length > 40 ? p.Name[..40] : p.Name] = filho;
                return o;
            case JsonValueKind.Array:
                var a = new JsonArray();
                foreach (var item in e.EnumerateArray().Take(maxItens))
                    if (Copiar(item, maxItens, maxTexto, nivel + 1) is { } filho) a.Add(filho);
                return a;
            case JsonValueKind.String:
                var s = Limpo(e.GetString() ?? "");
                return JsonValue.Create(s.Length > maxTexto ? s[..maxTexto] + "…" : s);
            case JsonValueKind.Number:
                return e.TryGetInt64(out var inteiro) ? JsonValue.Create(inteiro)
                    : e.TryGetDouble(out var d) && double.IsFinite(d) ? JsonValue.Create(Math.Round(d, 4)) : null;
            case JsonValueKind.True: return JsonValue.Create(true);
            case JsonValueKind.False: return JsonValue.Create(false);
            default: return null;
        }
    }

    /// <summary>Texto de prancha em uma linha: sem quebras, tabulações nem espaços repetidos.</summary>
    static string Limpo(string s) => Regex.Replace(s.Replace("\\P", " ", StringComparison.Ordinal), @"\s+", " ").Trim();

    static string? Texto(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>O número de um valor JSON, venha ele de um texto lido (JsonElement) ou de um nó criado aqui (int, double): lê a forma
    /// escrita, que é igual nos dois casos. Um texto ("85,30") é lido como número de prancha.</summary>
    internal static double? Numero(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<string>(out var s)) return LerNumero(s);
        return double.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;
    }

    /// <summary>O campo de um objeto; null se o nó não é objeto (a IA pode devolver uma lista onde se esperava um objeto).</summary>
    internal static JsonNode? Filho(JsonNode? n, string chave) => n is JsonObject o ? o[chave] : null;

    static IEnumerable<JsonNode?> Itens(JsonNode? lista) => lista is JsonArray a ? a : Enumerable.Empty<JsonNode?>();

    static IEnumerable<JsonObject> Objetos(JsonNode? lista) => Itens(lista).OfType<JsonObject>();

    // ───────────── 1. Conferir prancha inteira ─────────────

    internal const string InstrucoesPrancha =
        "Você auxilia um analista de projetos de obras de uma prefeitura na conferência de uma prancha CAD. Os dados trazem o resumo do desenho, " +
        "os apontamentos que o aplicativo já calculou e as dúvidas de associação. Tarefas: " +
        "(1) em ambiguidades.areas, escolha para cada texto de área o contorno candidato que ele declara, pelo nome da camada, pela posição e pela coerência com a área calculada; " +
        "(2) em ambiguidades.escalas, escolha para cada janela (viewport) o título que traz a escala dela; " +
        "(3) escreva em resumo até 4 frases curtas com o que merece a atenção do analista, citando só números que estejam nos apontamentos; " +
        "(4) liste em prioridades os números (n) dos apontamentos mais importantes, do mais grave para o menos grave, no máximo 8. " +
        "Sem evidência para uma associação, deixe-a de fora. Use apenas ids presentes nos dados. " +
        "Formato: {\"associacoes\":{\"areas\":[{\"texto\":\"id\",\"contorno\":\"id\"}],\"escalas\":[{\"viewport\":\"id\",\"titulo\":\"id\"}]},\"resumo\":\"…\",\"prioridades\":[1,2]}";

    /// <summary>A resposta do pedido da prancha, só com o que confere com o contexto enviado: associações entre ids que estavam como
    /// candidatos um do outro, o resumo (texto curto) e as prioridades (números de apontamentos enviados). null = resposta sem serventia.</summary>
    internal static JsonObject? LerRespostaPrancha(string resposta, JsonNode enviado)
    {
        var o = IaCad.LerJson(resposta, x => x.ContainsKey("resumo") || x.ContainsKey("associacoes") || x.ContainsKey("prioridades"));
        if (o is null) return null;

        // Para cada id de um lado (texto de área, janela), os ids que o pedido ofereceu como candidatos do outro lado.
        static Dictionary<string, HashSet<string>> Candidatos(JsonNode? lista, string dono, string candidatos)
        {
            var mapa = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var duvida in Objetos(lista))
            {
                if (Texto(Filho(duvida[dono], "id")) is not { } id) continue;
                if (!mapa.TryGetValue(id, out var validos)) mapa[id] = validos = new HashSet<string>(StringComparer.Ordinal);
                foreach (var candidato in Objetos(duvida[candidatos]))
                    if (Texto(candidato["id"]) is { } idCandidato) validos.Add(idCandidato);
            }
            return mapa;
        }
        var ambiguidades = Filho(enviado, "ambiguidades");
        var candidatosDeArea = Candidatos(Filho(ambiguidades, "areas"), "texto", "candidatos");
        var titulosDaJanela = Candidatos(Filho(ambiguidades, "escalas"), "viewport", "titulos");
        var numeros = new HashSet<int>();
        foreach (var apontamento in Objetos(Filho(enviado, "apontamentos")))
            if (Numero(apontamento["n"]) is { } numero) numeros.Add((int)numero);

        var associacoes = Filho(o, "associacoes");
        var areas = new JsonArray();
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var par in Objetos(Filho(associacoes, "areas")))
        {
            if (Texto(par["texto"]) is not { } texto || Texto(par["contorno"]) is not { } contorno) continue;
            if (candidatosDeArea.TryGetValue(texto, out var validos) && validos.Contains(contorno) && vistos.Add(texto))
                areas.Add(new JsonObject { ["texto"] = texto, ["contorno"] = contorno });
        }
        var escalas = new JsonArray();
        vistos.Clear();
        foreach (var par in Objetos(Filho(associacoes, "escalas")))
        {
            if (Texto(par["viewport"]) is not { } janela || Texto(par["titulo"]) is not { } titulo) continue;
            if (titulosDaJanela.TryGetValue(janela, out var validos) && validos.Contains(titulo) && vistos.Add(janela))
                escalas.Add(new JsonObject { ["viewport"] = janela, ["titulo"] = titulo });
        }

        var prioridades = new JsonArray();
        var jaListados = new HashSet<int>();
        foreach (var item in Itens(o["prioridades"]))
        {
            if (Numero(item) is not { } valor || !numeros.Contains((int)valor) || !jaListados.Add((int)valor)) continue;
            prioridades.Add(JsonValue.Create((int)valor));
            if (prioridades.Count == 8) break;
        }
        var resumo = Limpo(Texto(o["resumo"]) ?? "");
        if (resumo.Length > 900) resumo = resumo[..900] + "…";
        if (resumo.Length == 0 && areas.Count == 0 && escalas.Count == 0 && prioridades.Count == 0) return null;
        return new JsonObject
        {
            ["associacoes"] = new JsonObject { ["areas"] = areas, ["escalas"] = escalas },
            ["resumo"] = resumo,
            ["prioridades"] = prioridades,
        };
    }

    // ───────────── 2. Reconhecer lote, divisas e construção ─────────────

    /// <summary>As classes que a página usa para os contornos (as mesmas chaves de cad-ia-conferencia.js).</summary>
    internal static readonly IReadOnlySet<string> Classes = new HashSet<string>(StringComparer.Ordinal) { "lote", "construcao", "permeavel", "pavimento", "outro" };

    internal const string InstrucoesReconhecer =
        "Você auxilia um analista de projetos de obras de uma prefeitura a reconhecer, numa planta de implantação em CAD, o lote, a construção e as áreas permeáveis. " +
        "As regras do aplicativo já classificaram os contornos de \"definidos\"; os de \"duvidas\" ficaram empatados. Classifique cada contorno de \"duvidas\" em uma classe: " +
        "lote (contorno do terreno), construcao (projeção da edificação sobre o terreno), permeavel (área permeável), pavimento (área computável de um pavimento) ou outro (nenhuma delas). " +
        "Considere o nome da camada, a área, os textos próximos, se o contorno contém ou está contido em outros e os contornos já definidos. Só há um lote por planta. " +
        "Formato: {\"classes\":[{\"id\":\"id\",\"classe\":\"lote|construcao|permeavel|pavimento|outro\",\"motivo\":\"até 12 palavras\"}]}";

    /// <summary>A resposta do desempate: só ids que estavam em <c>duvidas</c> e classes conhecidas. null = resposta sem serventia.</summary>
    internal static JsonObject? LerRespostaReconhecer(string resposta, JsonNode enviado)
    {
        var o = IaCad.LerJson(resposta, x => x["classes"] is JsonArray);
        if (o is null) return null;
        var duvidas = Objetos(Filho(enviado, "duvidas")).Select(x => Texto(x["id"])).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var classes = new JsonArray();
        var vistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Objetos(o["classes"]))
        {
            if (Texto(item["id"]) is not { } id || !duvidas.Contains(id) || !vistos.Add(id)) continue;
            if (Texto(item["classe"])?.Trim().ToLowerInvariant() is not { } classe || !Classes.Contains(classe)) continue;
            var motivo = Limpo(Texto(item["motivo"]) ?? "");
            classes.Add(new JsonObject { ["id"] = id, ["classe"] = classe, ["motivo"] = motivo.Length > 140 ? motivo[..140] + "…" : motivo });
        }
        return classes.Count == 0 ? null : new JsonObject { ["classes"] = classes };
    }

    // ───────────── 3. Ler carimbo e quadro de áreas ─────────────

    static readonly (string Chave, string Rotulo, string Padrao)[] CamposDoCarimbo =
    [
        ("autor", "Autor do projeto / responsável técnico",
            @"AUTOR(?:IA)?(?:\s+D[OE]\s+PROJETO)?(?:\s+ARQUITETONICO)?|RESPONSAVEL\s+TECNICO(?:\s+(?:PELO|DO)\s+PROJETO)?|RESP\.?\s*TECN?(?:ICO)?\.?|PROJETISTA|PROFISSIONAL\s+RESPONSAVEL|ARQUITET[OA](?:\s+E\s+URBANISTA)?|ENGENHEIR[OA](?:\s+CIVIL)?"),
        ("proprietario", "Proprietário", @"PROPRIETARI[OA]S?(?:\s*\(A\))?|REQUERENTE|CONTRATANTE|CLIENTE|INTERESSAD[OA]"),
        ("endereco", "Endereço", @"ENDERECO(?:\s+DA\s+OBRA)?|LOCALIZACAO|LOCAL(?:\s+DA\s+OBRA)?|LOGRADOURO"),
        ("lote", "Lote", @"LOTE(?:\s+N[Oº°.]{0,2})?"),
        ("quadra", "Quadra", @"QUADRA"),
        ("bairro", "Bairro", @"BAIRRO"),
        ("inscricao", "Inscrição imobiliária", @"INSCRICAO(?:\s+(?:IMOBILIARIA|MUNICIPAL|CADASTRAL))?|INSC\.?\s*(?:IMOB|MUN)[A-Z]*\.?"),
        ("escala", "Escala", @"ESCALAS?|ESC\."),
    ];

    static readonly Dictionary<string, Regex> RotulosDoCarimbo = CamposDoCarimbo.ToDictionary(c => c.Chave,
        c => new Regex(@"^(?:" + c.Padrao + @")(?![A-Z0-9])\s*[:=\-–.]*\s*", RegexOptions.CultureInvariant), StringComparer.Ordinal);

    static readonly Regex Registro = new(@"\s*[-–,/]?\s*\b(?:CAU|CREA|RRT|ART|REGISTRO|CPF|CNPJ)\b.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex NumeroNaLinha = new(@"(?<![\d.,])(?<n>\d{1,3}(?:\.\d{3})+(?:,\d+)?|\d+(?:[.,]\d+)?)(?![\d])\s*(?<u>M²|M2|M\^2|%)?", RegexOptions.CultureInvariant);
    static readonly Regex PalavrasDoCarimbo = new(
        @"PROPRIET|REQUERENTE|AUTOR|RESP|PROJETISTA|ARQUITET|ENGENHEIR|ENDERE|LOCAL|LOGRADOURO|LOTE|QUADRA|BAIRRO|AREA|ESCALA|INSCRI|TAXA|COEF|PAVIMENTO|PAV\.|TERREO|CREA|CAU|OBRA|PERMEAV|M2|M²",
        RegexOptions.CultureInvariant);

    /// <summary>O texto para comparar com os rótulos: maiúsculas e sem acentos, com o MESMO comprimento do original (cada letra acentuada
    /// vira a letra-base), para os índices de um valerem no outro.</summary>
    internal static string Normal(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            // Metade de um par substituto (emoji, símbolo raro) não se normaliza sozinha: passa como está.
            if (char.IsSurrogate(c)) { sb.Append(c); continue; }
            var decomposto = c.ToString().Normalize(NormalizationForm.FormD);
            var letra = decomposto.FirstOrDefault(x => CharUnicodeInfo.GetUnicodeCategory(x) != UnicodeCategory.NonSpacingMark);
            sb.Append(letra == default ? c : char.ToUpperInvariant(letra));
        }
        return sb.ToString();
    }

    /// <summary>O texto com os acentos compostos (um caractere por letra acentuada). Texto com caractere inválido fica como veio.</summary>
    static string Composto(string s)
    {
        try { return s.Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { return s; }
    }

    /// <summary>"1.234,56" → 1234.56; "360,00" → 360; "12.5" → 12.5. null se não for número.</summary>
    internal static double? LerNumero(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        s = Regex.IsMatch(s, @"^\d{1,3}(\.\d{3})+(,\d+)?$") ? s.Replace(".", "", StringComparison.Ordinal).Replace(',', '.') : s.Replace(',', '.');
        return double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) && v >= 0 ? v : null;
    }

    /// <summary>Junta os textos do desenho em linhas: mesma altura (dentro de 60% da altura do texto) e vizinhos na horizontal; um vão
    /// largo separa colunas (o carimbo não se mistura com o desenho ao lado). Os layouts de papel vêm antes do Model.</summary>
    internal static IReadOnlyList<LinhaDaPrancha> MontarLinhas(IReadOnlyList<TextoDaPrancha> textos)
    {
        var pedacos = new List<TextoDaPrancha>();
        foreach (var t in textos)
        {
            var partes = t.Texto.Replace("\\P", "\n", StringComparison.Ordinal).Replace("\r", "", StringComparison.Ordinal).Split('\n');
            var altura = t.Altura > 0 && double.IsFinite(t.Altura) ? t.Altura : 1;
            for (var i = 0; i < partes.Length; i++)
            {
                var texto = Limpo(Composto(partes[i]));
                if (texto.Length > 0) pedacos.Add(t with { Texto = texto.Length > 200 ? texto[..200] : texto, Y = t.Y - i * altura * 1.6, Altura = altura });
            }
        }

        var linhas = new List<LinhaDaPrancha>();
        foreach (var grupo in pedacos.GroupBy(p => p.Layout, StringComparer.Ordinal)
                     .OrderBy(g => g.Key.Equals("Model", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
        {
            var ordenados = grupo.OrderByDescending(p => p.Y).ThenBy(p => p.X).ToList();
            var fileira = new List<TextoDaPrancha>();
            void Fechar()
            {
                if (fileira.Count == 0) return;
                var daEsquerda = fileira.OrderBy(p => p.X).ToList();
                var trecho = new List<TextoDaPrancha> { daEsquerda[0] };
                void FecharTrecho()
                {
                    var texto = string.Join(" ", trecho.Select(p => p.Texto));
                    linhas.Add(new LinhaDaPrancha(linhas.Count + 1, grupo.Key, texto.Length > 240 ? texto[..240] : texto,
                        trecho.Select(p => p.Id).Distinct(StringComparer.Ordinal).ToList(), trecho[0].X, trecho[0].Y, trecho.Max(p => p.Altura)));
                }
                for (var i = 1; i < daEsquerda.Count; i++)
                {
                    var anterior = trecho[^1];
                    // Largura estimada do texto anterior (sem a fonte): 0,6 da altura por caractere.
                    var vao = daEsquerda[i].X - (anterior.X + anterior.Texto.Length * anterior.Altura * 0.6);
                    if (vao > 8 * Math.Max(anterior.Altura, daEsquerda[i].Altura)) { FecharTrecho(); trecho = []; }
                    trecho.Add(daEsquerda[i]);
                }
                FecharTrecho();
                fileira.Clear();
            }
            foreach (var p in ordenados)
            {
                if (fileira.Count > 0 && Math.Abs(fileira[0].Y - p.Y) > 0.6 * Math.Max(fileira[0].Altura, p.Altura)) Fechar();
                fileira.Add(p);
            }
            Fechar();
        }
        return linhas;
    }

    /// <summary>Lê o carimbo e o quadro de áreas por regras, sem IA: rótulo e valor na mesma linha ("PROPRIETÁRIO: FULANO"), ou o valor
    /// no texto à direita ou logo abaixo do rótulo. O que as regras não acham fica para a IA completar (<see cref="ContextoCarimbo"/>).</summary>
    internal static LeituraDoCarimbo LerCarimbo(IReadOnlyList<TextoDaPrancha> textos)
    {
        var linhas = MontarLinhas(textos);
        var normais = linhas.Select(l => Normal(l.Texto)).ToList();
        var campos = new Dictionary<string, DadoDoCarimbo>(StringComparer.Ordinal);
        var areas = new List<AreaDeclarada>();

        bool EhRotulo(int i) => RotulosDoCarimbo.Values.Any(r => r.IsMatch(normais[i])) || RotuloDeArea(normais[i]) is not null;

        // O valor de um rótulo sozinho na linha: o trecho seguinte da mesma fileira ou, senão, o trecho logo abaixo, perto na horizontal.
        int? Vizinho(int i)
        {
            var l = linhas[i];
            if (i + 1 < linhas.Count && linhas[i + 1] is var direita && direita.Layout == l.Layout
                && Math.Abs(direita.Y - l.Y) <= 0.6 * Math.Max(direita.Altura, l.Altura) && direita.X > l.X) return i + 1;
            int? melhor = null;
            var distancia = double.MaxValue;
            for (var j = i + 1; j < linhas.Count && j <= i + 12; j++)
            {
                var b = linhas[j];
                if (b.Layout != l.Layout) break;
                var dy = l.Y - b.Y;
                if (dy <= 0.6 * Math.Max(b.Altura, l.Altura)) continue;
                if (dy > 4 * Math.Max(b.Altura, l.Altura)) break;
                var dx = Math.Abs(b.X - l.X);
                if (dx <= 8 * Math.Max(b.Altura, l.Altura) && dx + dy < distancia) { distancia = dx + dy; melhor = j; }
            }
            return melhor;
        }

        for (var i = 0; i < linhas.Count; i++)
        {
            foreach (var (chave, rotulo, _) in CamposDoCarimbo)
            {
                if (campos.ContainsKey(chave)) continue;
                var m = RotulosDoCarimbo[chave].Match(normais[i]);
                if (!m.Success) continue;
                var valor = linhas[i].Texto[m.Length..].Trim();
                var ids = linhas[i].Ids.ToList();
                if (valor.Length == 0 && Vizinho(i) is { } j && !EhRotulo(j))
                {
                    valor = linhas[j].Texto;
                    ids.AddRange(linhas[j].Ids);
                }
                if (ValorDoCampo(chave, valor) is { } limpo)
                    campos[chave] = new DadoDoCarimbo(chave, rotulo, limpo, ids.Distinct(StringComparer.Ordinal).ToList(), "regra");
            }

            if (RotuloDeArea(normais[i]) is { } tipo)
            {
                var numero = NumeroDaArea(normais[i], tipo.Indice);
                var ids = linhas[i].Ids.ToList();
                var texto = linhas[i].Texto;
                if (numero is null && Vizinho(i) is { } j && !EhRotulo(j) && NumeroDaArea(normais[j], tipo.Indice) is { } abaixo)
                {
                    numero = abaixo;
                    ids.AddRange(linhas[j].Ids);
                    texto += " " + linhas[j].Texto;
                }
                if (numero is { } n && !areas.Any(a => a.Chave == tipo.Chave && Math.Abs(a.Valor - n) < 1e-9 && a.Rotulo == tipo.Rotulo(linhas[i].Texto)))
                    areas.Add(new AreaDeclarada(tipo.Chave, tipo.Rotulo(linhas[i].Texto), n, tipo.Indice ? (tipo.Chave == "ca" ? "" : "%") : "m²",
                        texto.Length > 200 ? texto[..200] : texto, ids.Distinct(StringComparer.Ordinal).ToList(), "regra"));
            }
        }

        // Quadro em tabela: depois do título "QUADRO DE ÁREAS", as linhas "TÉRREO 85,30" valem sem a palavra ÁREA.
        for (var i = 0; i < linhas.Count; i++)
        {
            if (!normais[i].Contains("QUADRO DE AREAS", StringComparison.Ordinal)) continue;
            for (var j = i + 1; j < linhas.Count && j <= i + 30 && linhas[j].Layout == linhas[i].Layout; j++)
            {
                if (RotuloDeArea("AREA " + normais[j]) is not { Indice: false } tipo || tipo.Chave == "outra" || RotuloDeArea(normais[j]) is not null) continue;
                if (NumeroDaArea(normais[j], false) is not { } n || areas.Any(a => a.Ids.Intersect(linhas[j].Ids, StringComparer.Ordinal).Any())) continue;
                areas.Add(new AreaDeclarada(tipo.Chave, tipo.Rotulo(linhas[j].Texto), n, "m²", linhas[j].Texto, linhas[j].Ids, "regra"));
            }
        }

        // O detector do Acompanhamento (carimbo em PDF) lê o mesmo texto corrido: completa autor, endereço e inscrição.
        var corrido = string.Join("\n", linhas.Select(l => l.Texto));
        var detectado = DetectorProcesso.DoTexto(corrido, "prancha CAD");
        void Completar(string chave, string? valor)
        {
            if (campos.ContainsKey(chave) || string.IsNullOrWhiteSpace(valor)) return;
            var alvo = Normal(valor.Trim());
            var indice = normais.FindIndex(texto => texto.Contains(alvo, StringComparison.Ordinal));
            campos[chave] = new DadoDoCarimbo(chave, CamposDoCarimbo.First(c => c.Chave == chave).Rotulo, valor.Trim(),
                indice >= 0 ? linhas[indice].Ids : Array.Empty<string>(), "regra");
        }
        Completar("autor", detectado.Autor);
        Completar("endereco", detectado.Local);
        Completar("inscricao", detectado.Inscricao ?? DadosDoProcesso.InscricaoNoTexto(corrido));

        // Lote e quadra escritos no meio do endereço ("… LOTE 12, QUADRA B …").
        foreach (var (chave, padrao) in new[] { ("lote", @"\bLOTE\s*(?:N[Oº°.]{0,2}\s*)?(?<v>\d{1,5}[A-Z]?)\b"), ("quadra", @"\bQUADRA\s*(?<v>[A-Z0-9]{1,5})\b") })
        {
            if (campos.ContainsKey(chave)) continue;
            for (var i = 0; i < linhas.Count; i++)
                if (Regex.Match(normais[i], padrao, RegexOptions.CultureInvariant) is { Success: true } m)
                {
                    campos[chave] = new DadoDoCarimbo(chave, CamposDoCarimbo.First(c => c.Chave == chave).Rotulo, m.Groups["v"].Value, linhas[i].Ids, "regra");
                    break;
                }
        }

        return new LeituraDoCarimbo(CamposDoCarimbo.Where(c => campos.ContainsKey(c.Chave)).Select(c => campos[c.Chave]).ToList(), areas, linhas);
    }

    /// <summary>O valor de um campo, limpo e plausível; null se não serve (vazio, longo demais, sem letras, outro rótulo…).</summary>
    static string? ValorDoCampo(string chave, string valor)
    {
        valor = Limpo(valor).Trim(' ', ':', '-', '–', '=', '.');
        if (chave == "autor" || chave == "proprietario") valor = Registro.Replace(valor, "").Trim(' ', ':', '-', '–', ',', '/');
        if (valor.Length == 0 || valor.Length > 160) return null;
        var normal = Normal(valor);
        return chave switch
        {
            "autor" or "proprietario" => valor.Count(char.IsLetter) >= 5 && !valor.Contains(':') && valor.Count(char.IsDigit) <= 2 ? valor : null,
            "endereco" => valor.Length >= 6 && valor.Any(char.IsLetter) ? valor : null,
            "bairro" => valor.Count(char.IsLetter) >= 3 && valor.Length <= 60 ? valor : null,
            "lote" or "quadra" => Regex.Match(normal, @"^[A-Z0-9]{1,6}(?:\s*[-/E,]\s*[A-Z0-9]{1,6}){0,4}(?![A-Z0-9])") is { Success: true } m ? valor[..m.Length].Trim() : null,
            "inscricao" => valor.Count(char.IsAsciiDigit) is >= 11 and <= 16 ? valor : null,
            "escala" => Regex.Match(normal, @"1\s*[:/]\s*\d+(?:[.,]\d+)?") is { Success: true } e ? Regex.Replace(e.Value, @"\s+", "").Replace('/', ':')
                : normal.Contains("INDICAD", StringComparison.Ordinal) ? "Indicada" : null,
            _ => valor,
        };
    }

    sealed record TipoDeArea(string Chave, bool Indice, Func<string, string> Rotulo);

    /// <summary>O que a linha declara, pelo rótulo (texto já em <see cref="Normal"/>): uma área (terreno, construída, projeção,
    /// permeável, computável, pavimento…) ou um índice (TO, CA, TP). null = não é linha de quadro de áreas.</summary>
    static TipoDeArea? RotuloDeArea(string normal)
    {
        static string DaPrancha(string original)
        {
            // O rótulo como está na prancha: o texto antes do número, sem pontuação no fim.
            var m = Regex.Match(original, @"[:=]|\d");
            var r = (m.Success && m.Index > 2 ? original[..m.Index] : original).Trim(' ', ':', '=', '-', '–', '.', '(');
            return r.Length > 60 ? r[..60] : r;
        }
        if (Regex.IsMatch(normal, @"^(?:TAXA\s+DE\s+OCUPACAO|T\.?\s?O\.?(?![A-Z0-9]))")) return new("to", true, _ => "Taxa de ocupação");
        if (Regex.IsMatch(normal, @"^(?:TAXA\s+DE\s+PERMEABILIDADE|T\.?\s?P\.?(?![A-Z0-9]))")) return new("tp", true, _ => "Taxa de permeabilidade");
        if (Regex.IsMatch(normal, @"^(?:COEFICIENTE\s+DE\s+APROVEITAMENTO|C\.?\s?A\.?(?![A-Z0-9]))")) return new("ca", true, _ => "Coeficiente de aproveitamento");
        if (!Regex.IsMatch(normal, @"^AREA(?![A-Z0-9])")) return null;
        if (Regex.IsMatch(normal, @"\b(?:TERRENO|LOTE)\b")) return new("terreno", false, _ => "Área do terreno");
        if (normal.Contains("PERMEAVEL", StringComparison.Ordinal)) return new("permeavel", false, _ => "Área permeável");
        if (normal.Contains("PROJECAO", StringComparison.Ordinal)) return new("projecao", false, _ => "Área de projeção");
        if (normal.Contains("COMPUTAVEL", StringComparison.Ordinal)) return new("computavel", false, _ => "Área computável");
        if (Regex.IsMatch(normal, @"PAVIMENTO|\bPAV\b|TERREO|SUPERIOR|SUBSOLO|COBERTURA|MEZANINO|PILOTIS|\bTIPO\b")) return new("pavimento", false, DaPrancha);
        if (Regex.IsMatch(normal, @"CONSTRUIDA|CONSTRUCAO|CONSTRUIR|EDIFICADA|\bTOTAL\b")) return new("construida", false, DaPrancha);
        return new("outra", false, DaPrancha);
    }

    /// <summary>O número que a linha declara: o que traz a unidade (m², %), senão o último número da linha (o primeiro costuma ser o
    /// ordinal do pavimento).</summary>
    static double? NumeroDaArea(string normal, bool indice)
    {
        // "2º PAVIMENTO", "2O PAV." e "BLOCO 3A" não declaram área: número sem unidade colado a uma letra ou a um ordinal não vale.
        bool Ordinal(Match m)
        {
            if (m.Groups["u"].Length > 0 || m.Groups["n"].Length > 2 || !m.Groups["n"].Value.All(char.IsAsciiDigit)) return false;
            var fim = m.Groups["n"].Index + m.Groups["n"].Length;
            return fim < normal.Length && (char.IsLetter(normal[fim]) || normal[fim] is 'º' or '°' or 'ª');
        }
        var achados = NumeroNaLinha.Matches(normal).Where(m => LerNumero(m.Groups["n"].Value) is not null && !Ordinal(m)).ToList();
        if (achados.Count == 0) return null;
        var comUnidade = achados.LastOrDefault(m => indice ? m.Groups["u"].Value == "%" : m.Groups["u"].Value is "M²" or "M2" or "M^2");
        var escolhido = comUnidade ?? (indice ? achados[^1] : achados.LastOrDefault(m => m.Groups["u"].Value != "%"));
        return escolhido is null ? null : LerNumero(escolhido.Groups["n"].Value);
    }

    internal const string InstrucoesCarimbo =
        "Você auxilia um analista de projetos de obras de uma prefeitura a ler o carimbo e o quadro de áreas de uma prancha CAD. " +
        "Os dados trazem linhas de texto da prancha (numero, texto), os campos que as regras do aplicativo não acharam (faltam) e o que já foi achado. " +
        "Para cada campo de \"faltam\", informe o valor copiado literalmente de uma linha e o número dessa linha; se não constar, use null. " +
        "Campos: autor (autor do projeto ou responsável técnico; só o nome), proprietario, endereco, lote, quadra, bairro, inscricao (inscrição imobiliária), escala. " +
        "Em \"areas\", liste as áreas declaradas que ainda não estão em areasAchadas: chave terreno, construida, projecao, permeavel, computavel, pavimento ou outra; " +
        "rótulo como está na prancha; valor numérico em m² copiado da linha; número da linha. Não calcule, não some e não converta valores. " +
        "Formato: {\"campos\":{\"autor\":{\"valor\":\"…\",\"linha\":3}},\"areas\":[{\"chave\":\"pavimento\",\"rotulo\":\"Pavimento térreo\",\"valor\":85.3,\"linha\":9}]}";

    static readonly string[] ChavesDeArea = ["terreno", "construida", "projecao", "permeavel", "computavel", "pavimento", "outra"];

    /// <summary>O contexto para a IA completar o carimbo: só as linhas com cara de carimbo ou de quadro de áreas (e a seguinte de cada
    /// uma), os campos que faltam e o que as regras já acharam. null = nada falta ou não há linha útil (a IA não é chamada).</summary>
    internal static JsonObject? ContextoCarimbo(LeituraDoCarimbo leitura)
    {
        var faltam = CamposDoCarimbo.Select(c => c.Chave).Where(c => leitura.Campos.All(x => x.Chave != c)).ToList();
        var semAreas = !leitura.Areas.Any(a => a.Chave == "terreno") || !leitura.Areas.Any(a => a.Chave is "construida" or "pavimento" or "projecao");
        if (faltam.Count == 0 && !semAreas) return null;
        var escolhidas = new SortedSet<int>();
        for (var i = 0; i < leitura.Linhas.Count; i++)
            if (PalavrasDoCarimbo.IsMatch(Normal(leitura.Linhas[i].Texto)))
            {
                escolhidas.Add(i);
                if (i + 1 < leitura.Linhas.Count) escolhidas.Add(i + 1);
            }
        if (escolhidas.Count == 0) return null;
        var linhas = new JsonArray();
        foreach (var i in escolhidas.Take(140))
        {
            var texto = leitura.Linhas[i].Texto;
            linhas.Add(new JsonObject { ["numero"] = leitura.Linhas[i].Numero, ["texto"] = texto.Length > 160 ? texto[..160] : texto });
        }
        var achados = new JsonObject();
        foreach (var c in leitura.Campos) achados[c.Chave] = c.Valor;
        var areas = new JsonArray();
        foreach (var a in leitura.Areas.Take(30)) areas.Add(new JsonObject { ["chave"] = a.Chave, ["rotulo"] = a.Rotulo, ["valor"] = a.Valor });
        var listaDeFaltas = new JsonArray();
        foreach (var f in faltam) listaDeFaltas.Add(f);
        return new JsonObject { ["faltam"] = listaDeFaltas, ["achados"] = achados, ["areasAchadas"] = areas, ["linhas"] = linhas };
    }

    /// <summary>Junta à leitura por regras o que a IA completou, só o que confere com a prancha: a linha citada existe no pedido, o valor
    /// está escrito nela (sem diferenciar maiúsculas e acentos) e o número da área é um dos números da linha. O que as regras acharam
    /// nunca é trocado.</summary>
    internal static LeituraDoCarimbo CompletarCarimbo(LeituraDoCarimbo leitura, string resposta, JsonNode enviado)
    {
        var o = IaCad.LerJson(resposta, x => x["campos"] is JsonObject || x["areas"] is JsonArray);
        if (o is null) return leitura;
        var enviadas = Objetos(Filho(enviado, "linhas")).Select(x => Numero(x["numero"])).OfType<double>().Select(numero => (int)numero).ToHashSet();
        LinhaDaPrancha? Linha(JsonNode? n) =>
            Numero(n) is { } d && enviadas.Contains((int)d) ? leitura.Linhas.FirstOrDefault(l => l.Numero == (int)d) : null;

        var campos = leitura.Campos.ToList();
        if (o["campos"] is JsonObject propostos)
            foreach (var (chave, rotulo, _) in CamposDoCarimbo)
            {
                if (campos.Any(c => c.Chave == chave) || propostos[chave] is not JsonObject proposto) continue;
                if (Texto(proposto["valor"]) is not { } bruto || Linha(proposto["linha"]) is not { } linha) continue;
                if (ValorDoCampo(chave, bruto) is not { } valor) continue;
                // A escala volta normalizada ("1:50"); os outros campos têm de estar escritos na linha.
                var naLinha = Regex.Replace(Normal(linha.Texto), @"\s+", "");
                var procurado = Regex.Replace(Normal(chave == "escala" ? bruto : valor), @"\s+", "");
                if (procurado.Length == 0 || !naLinha.Contains(procurado, StringComparison.Ordinal)) continue;
                campos.Add(new DadoDoCarimbo(chave, rotulo, valor, linha.Ids, "ia"));
            }

        var areas = leitura.Areas.ToList();
        foreach (var item in Objetos(o["areas"]).Take(40))
        {
            if (Texto(item["chave"])?.Trim().ToLowerInvariant() is not { } chave || !ChavesDeArea.Contains(chave)) continue;
            if (Numero(item["valor"]) is not { } valor || valor <= 0 || Linha(item["linha"]) is not { } linha) continue;
            var numeros = NumeroNaLinha.Matches(Normal(linha.Texto)).Select(m => LerNumero(m.Groups["n"].Value)).OfType<double>();
            if (!numeros.Any(n => Math.Abs(n - valor) <= 0.005)) continue;
            if (areas.Any(a => Math.Abs(a.Valor - valor) <= 0.005 && a.Ids.Intersect(linha.Ids, StringComparer.Ordinal).Any())) continue;
            var rotulo = Limpo(Texto(item["rotulo"]) ?? "");
            if (rotulo.Length == 0 || rotulo.Length > 60) rotulo = chave switch
            {
                "terreno" => "Área do terreno", "permeavel" => "Área permeável", "projecao" => "Área de projeção",
                "computavel" => "Área computável", "construida" => "Área construída", "pavimento" => "Pavimento", _ => "Área",
            };
            areas.Add(new AreaDeclarada(chave, rotulo, valor, "m²", linha.Texto, linha.Ids, "ia"));
        }
        return leitura with { Campos = CamposDoCarimbo.SelectMany(c => campos.Where(x => x.Chave == c.Chave)).ToList(), Areas = areas };
    }

    // ───────────── 4. Conferir com a zona do imóvel (extração da lei, quando não há tabela) ─────────────

    internal const string InstrucoesZona =
        "Você auxilia um analista de projetos de obras de uma prefeitura. Os dados trazem a sigla de uma zona urbana e trechos de leis municipais anexadas ao aplicativo. " +
        "Extraia os parâmetros urbanísticos dessa zona exatamente como constam nos trechos: to_max (taxa de ocupação máxima, em %), ca_max (coeficiente de aproveitamento máximo), " +
        "tp_min (taxa de permeabilidade mínima, em %), afast_frontal, afast_lateral e afast_fundos (afastamentos mínimos, em metros), gabarito (número máximo de pavimentos), " +
        "altura_max (altura máxima, em metros), lote_min (área mínima do lote, em m²) e testada_min (testada mínima, em metros). " +
        "Para cada um informe valor (número, ou null se o trecho não fixa número), citacao (lei, artigo ou anexo, e a página do trecho) e observacao (condição ou nota; senão \"\"). " +
        "Não use conhecimento próprio: parâmetro que não estiver nos trechos fica null. " +
        "Formato: {\"parametros\":{\"to_max\":{\"valor\":60,\"citacao\":\"…\",\"observacao\":\"\"}}}";

    /// <summary>As variantes da sigla nos textos de lei: "ZRC-1", "ZRC 1", "ZRC1".</summary>
    static Regex SiglaDaZona(string zona)
    {
        var partes = Regex.Matches(Normal(zona), @"[A-Z]+|\d+").Select(m => Regex.Escape(m.Value));
        return new Regex(@"(?<![A-Z0-9])" + string.Join(@"[\s\-–.]*", partes) + @"(?![A-Z0-9])", RegexOptions.CultureInvariant);
    }

    /// <summary>Os trechos das leis anexadas que falam da zona e dos parâmetros (as páginas com mais palavras-chave primeiro), para a
    /// IA extrair os valores quando o kit não traz a tabela. null = nenhuma lei anexada cita a zona junto com os parâmetros.</summary>
    internal static JsonObject? ContextoZona(string zona, IEnumerable<(string Lei, IReadOnlyList<string> Paginas)> leis)
    {
        if (!Regex.IsMatch(Normal(zona), @"[A-Z]")) return null;
        var sigla = SiglaDaZona(zona);
        string[] palavras = ["OCUPACAO", "APROVEITAMENTO", "AFASTAMENTO", "PERMEABILIDADE", "GABARITO", "TESTADA", "ALTURA MAXIMA"];
        var candidatas = new List<(int Pontos, string Lei, int Pagina, string Texto)>();
        foreach (var (lei, paginas) in leis)
            for (var i = 0; i < paginas.Count; i++)
            {
                var normal = Normal(paginas[i]);
                var m = sigla.Match(normal);
                if (!m.Success) continue;
                var pontos = palavras.Count(p => normal.Contains(p, StringComparison.Ordinal));
                if (pontos < 2) continue;
                // A página inteira se couber; senão, a janela em volta da primeira citação da zona.
                var texto = paginas[i];
                if (texto.Length > 7000)
                {
                    var inicio = Math.Max(0, Math.Min(m.Index - 2500, texto.Length - 7000));
                    texto = texto.Substring(inicio, Math.Min(7000, texto.Length - inicio));
                }
                candidatas.Add((pontos, lei, i + 1, Regex.Replace(texto, @"[ \t]+", " ").Trim()));
            }
        if (candidatas.Count == 0) return null;
        var trechos = new JsonArray();
        foreach (var c in candidatas.OrderByDescending(c => c.Pontos).ThenBy(c => c.Pagina).Take(4))
            trechos.Add(new JsonObject { ["lei"] = c.Lei.Length > 120 ? c.Lei[..120] : c.Lei, ["pagina"] = c.Pagina, ["texto"] = c.Texto });
        return new JsonObject { ["zona"] = zona, ["trechos"] = trechos };
    }
}
