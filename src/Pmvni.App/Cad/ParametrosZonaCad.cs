using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Agentes;
using Pmvni.Composicao.Web;
using Pmvni.Revisao;

namespace Pmvni.App.Cad;

/// <summary>Um parâmetro urbanístico da zona. <see cref="Chave"/>: to_max, ca_max, tp_min, afast_frontal, afast_lateral, afast_fundos,
/// gabarito, altura_max, lote_min, testada_min. <see cref="Valor"/> null = a fonte não fixa número. <see cref="Texto"/> é a célula como
/// está na lei; <see cref="Dispositivo"/>, o artigo ou anexo citado no apontamento; <see cref="Condicao"/>, quando o parâmetro só vale em
/// certo caso (<c>abertura</c> = afastamento lateral exigido só com abertura na face).</summary>
internal sealed record ParametroZona(string Chave, string Rotulo, string Unidade, double? Valor, string Texto, string Dispositivo,
    string Observacao, string? Condicao = null)
{
    public double Maximo => ParametrosZonaCad.Definicoes.FirstOrDefault(d => d.Chave == Chave).Maximo;
}

/// <summary>Os parâmetros de uma zona e de onde vieram. <see cref="Origem"/>: <c>confirmado</c> (o analista conferiu e guardou),
/// <c>anexo-vi</c> (tabela do kit), <c>ia</c> (extraídos da lei anexada, ainda por confirmar) ou <c>nenhuma</c> (em branco).</summary>
internal sealed record ParametrosDaZona(string Zona, string Nome, string Origem, string Fonte, string? ConfirmadoEm, IReadOnlyList<ParametroZona> Itens)
{
    // A página devolve a revisão lida, para detectar se outra janela alterou esta mesma zona.
    public string Revisao => Origem != "confirmado" ? "" : Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new { Zona, Nome, Origem, Fonte, ConfirmadoEm, Itens })));
}

/// <summary>Uma regra geral da lei que vale para todas as zonas (lote de esquina, fundos em todos os pavimentos…), citada nos apontamentos.</summary>
internal sealed record RegraGeralDaZona(string Chave, string Texto, string Dispositivo);

/// <summary>De onde vêm os parâmetros urbanísticos usados em IA › Conferir com a zona do imóvel, nesta ordem:
/// 1) os valores que o analista já confirmou para a zona (<c>cad\parametros-zonas.json</c> na pasta de dados do app);
/// 2) a tabela do Anexo VI do PDM que acompanha o plugin de análise do kit (<c>references\anexo-vi-zonas.json</c>);
/// 3) a extração pela IA do texto das leis anexadas em Legislação (<see cref="DaIa"/>), só a pedido.
/// Em todos os casos a página mostra os valores numa caixa e só compara depois de o analista confirmar.</summary>
internal static class ParametrosZonaCad
{
    /// <summary>As chaves na ordem da caixa de confirmação, com o rótulo, a unidade e o maior valor plausível (acima dele é erro de leitura).</summary>
    internal static readonly (string Chave, string Rotulo, string Unidade, double Maximo)[] Definicoes =
    [
        ("to_max", "Taxa de ocupação máxima", "%", 100),
        ("ca_max", "Coeficiente de aproveitamento máximo", "", 30),
        ("tp_min", "Taxa de permeabilidade mínima", "%", 100),
        ("afast_frontal", "Afastamento frontal mínimo", "m", 100),
        ("afast_lateral", "Afastamento lateral mínimo", "m", 100),
        ("afast_fundos", "Afastamento de fundos mínimo", "m", 100),
        ("gabarito", "Gabarito máximo", "pavimentos", 200),
        ("altura_max", "Altura máxima da edificação", "m", 1000),
        ("lote_min", "Área mínima do lote", "m²", 10_000_000),
        ("testada_min", "Testada mínima do lote", "m", 10_000),
    ];

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, IgnoreReadOnlyProperties = true };

    static string ArquivoConfirmados => Path.Combine(PastaDados.Raiz, "cad", "parametros-zonas.json");

    /// <summary>A sigla sem espaços, hífens nem caixa ("zrc 1" = "ZRC-1"): a chave da zona no arquivo de confirmados.</summary>
    internal static string ChaveDaZona(string? zona) =>
        new((zona ?? "").ToUpperInvariant().Where(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9').ToArray());

    static string Curto(string? s, int maximo)
    {
        s = Regex.Replace(s ?? "", @"\s+", " ").Trim();
        return s.Length > maximo ? s[..(maximo - 1)] + "…" : s;
    }

    static string? Texto(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    // ───────────── 2) tabela do Anexo VI (kit) ─────────────

    /// <summary>A tabela do Anexo VI do plugin de análise achado neste computador; null = o kit não está instalado ou não traz a tabela.
    /// Só lê; arquivo ilegível vale como ausente.</summary>
    internal static JsonObject? LerAnexoVi(Pecas pecas)
    {
        foreach (var skill in new[] { pecas.AnaliseChatGpt, pecas.AnaliseClaude, pecas.AnaliseAntigravity })
        {
            if (string.IsNullOrWhiteSpace(skill)) continue;
            try
            {
                var arquivo = Path.Combine(skill, "references", "anexo-vi-zonas.json");
                var info = new FileInfo(arquivo);
                if (!info.Exists || info.Length > 4 * 1024 * 1024) continue;
                if (JsonNode.Parse(File.ReadAllBytes(arquivo)) is JsonObject anexo && anexo["zonas"] is JsonObject) return anexo;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { }
        }
        return null;
    }

    /// <summary>As siglas das zonas da tabela, para o analista escolher quando o lote não vem de Imóveis.</summary>
    internal static IReadOnlyList<string> ZonasDoAnexoVi(JsonObject? anexo) =>
        anexo?["zonas"] is JsonObject zonas ? zonas.Select(z => z.Key).ToList() : [];

    /// <summary>As regras gerais da tabela (artigos do PDM que valem para todas as zonas).</summary>
    internal static IReadOnlyList<RegraGeralDaZona> RegrasGerais(JsonObject? anexo)
    {
        var regras = new List<RegraGeralDaZona>();
        if (anexo?["regras_gerais"] is not JsonObject gerais) return regras;
        foreach (var (chave, no) in gerais)
            if (no is JsonObject regra && Texto(regra["texto"]) is { Length: > 0 } texto)
                regras.Add(new RegraGeralDaZona(chave, Curto(texto, 400), Curto(Texto(regra["dispositivo"]), 160)));
        return regras;
    }

    /// <summary>Os parâmetros da zona na tabela do Anexo VI; null = a zona não consta da tabela.</summary>
    internal static ParametrosDaZona? DoAnexoVi(JsonObject anexo, string zona)
    {
        string codigo;
        try { codigo = RecalculoIndices.ZonaCanonica(anexo, zona); }
        catch (ArgumentException) { return null; }
        if (anexo["zonas"] is not JsonObject zonas || zonas[codigo] is not JsonObject z) return null;
        var afastamentos = z["afastamentos"] as JsonObject;
        var loteMinimo = z["lote_min"] as JsonObject;
        var notas = anexo["notas"] as JsonObject;

        var itens = new List<ParametroZona>();
        foreach (var (chave, rotulo, unidade, maximo) in Definicoes)
        {
            var no = chave switch
            {
                "afast_frontal" => afastamentos?["frontal"],
                "afast_lateral" => afastamentos?["lateral"],
                "afast_fundos" => afastamentos?["fundos"],
                "lote_min" => loteMinimo?["area"],
                "testada_min" => loteMinimo?["testada"],
                _ => z[chave],
            } as JsonObject;
            if (no is null) { itens.Add(new ParametroZona(chave, rotulo, unidade, null, "", "", "")); continue; }
            var valor = ConferenciaAutomaticaCad.Numero(no["valor"]) is { } v && v >= 0 && v <= maximo ? v : (double?)null;
            var dispositivo = Curto(Texto(no["dispositivo"]), 200);
            if (ConferenciaAutomaticaCad.Numero(no["pagina"]) is { } pagina && dispositivo.Length > 0) dispositivo += ", p. " + ((int)pagina).ToString(CultureInfo.InvariantCulture);
            var observacoes = new List<string>();
            if (Texto(no["observacao"]) is { Length: > 0 } observacao) observacoes.Add(observacao);
            if (no["notas"] is JsonArray marcas)
                foreach (var marca in marcas.Select(Texto).OfType<string>())
                    if (notas?[marca] is JsonObject nota && Texto(nota["texto"]) is { Length: > 0 } textoDaNota)
                        observacoes.Add("Nota " + marca + ": " + Curto(textoDaNota, 320));
            itens.Add(new ParametroZona(chave, rotulo, unidade, valor, Curto(Texto(no["texto"]), 120), dispositivo,
                Curto(string.Join(" ", observacoes), 900), Texto(no["condicao"]) is { Length: > 0 and <= 30 } condicao ? condicao : null));
        }
        var fonte = anexo["fonte"] as JsonObject;
        var documento = Curto(Texto(fonte?["documento"]), 200);
        var anexoDaLei = Curto(Texto(fonte?["anexo"]), 120);
        return new ParametrosDaZona(codigo, Curto(Texto(z["nome"]), 120), "anexo-vi",
            documento.Length > 0 && anexoDaLei.Length > 0 ? documento + " — " + anexoDaLei : documento + anexoDaLei, null, itens);
    }

    /// <summary>A zona sem nenhum valor: o analista preenche a caixa à mão (ou pede a extração pela IA).</summary>
    internal static ParametrosDaZona EmBranco(string zona) =>
        new(Curto(zona, 40), "", "nenhuma", "", null, Definicoes.Select(d => new ParametroZona(d.Chave, d.Rotulo, d.Unidade, null, "", "", "")).ToList());

    // ───────────── 1) confirmados pelo analista ─────────────

    static Dictionary<string, ParametrosDaZona> LerConfirmados(string arquivo)
    {
        try
        {
            using var fluxo = new FileStream(arquivo, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var lidos = JsonSerializer.Deserialize<Dictionary<string, ParametrosDaZona>>(fluxo, Json);
            if (lidos is null || lidos.Any(p => p.Value?.Itens is null || p.Key.Length == 0 ||
                    ChaveDaZona(p.Value.Zona) != p.Key))
                throw new JsonException();
            return lidos;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return new(StringComparer.Ordinal); }
        catch (Exception e) when (e is JsonException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            throw new IOException("Não foi possível ler os parâmetros já confirmados. Confira o arquivo parametros-zonas.json. Os dados foram preservados.", e);
        }
    }

    /// <summary>Os parâmetros que o analista confirmou para a zona. A ausência da zona é distinta de uma falha de leitura.</summary>
    internal static ParametrosDaZona? Confirmados(string zona) =>
        LerConfirmados(ArquivoConfirmados).TryGetValue(ChaveDaZona(zona), out var p) ? Normalizar(p) : null;

    /// <summary>A releitura e a troca são uma operação só entre janelas. Uma alteração conflitante exige nova conferência.</summary>
    internal static ParametrosDaZona Guardar(ParametrosDaZona parametros, string revisaoEsperada = "")
    {
        var arquivo = Path.GetFullPath(ArquivoConfirmados);
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(arquivo.ToUpperInvariant()));
        using var mutex = new Mutex(false, "PMVNI-Zonas-" + Convert.ToHexStringLower(hash));
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(3))) throw new IOException("Outra janela está gravando os parâmetros. Tente novamente.");
        }
        catch (AbandonedMutexException) { /* A janela anterior fechou. Confira o arquivo dentro da trava. */ }
        try
        {
            var todos = LerConfirmados(arquivo);
            var chave = ChaveDaZona(parametros.Zona);
            var atual = todos.TryGetValue(chave, out var anterior) ? Normalizar(anterior).Revisao : "";
            if (atual != revisaoEsperada)
                throw new IOException("Os parâmetros desta zona mudaram em outra janela. Reabra a conferência da zona antes de guardar.");
            todos[chave] = parametros;
            Directory.CreateDirectory(Path.GetDirectoryName(arquivo)!);
            var temporario = arquivo + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var saida = new FileStream(temporario, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(saida, todos, Json);
                    saida.Flush(flushToDisk: true);
                }
                File.Move(temporario, arquivo, overwrite: true);
            }
            finally
            {
                try { File.Delete(temporario); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return parametros;
        }
        finally { mutex.ReleaseMutex(); }
    }

    /// <summary>Os itens na ordem e com os rótulos de <see cref="Definicoes"/>, sem chave desconhecida nem valor fora da faixa (o arquivo
    /// pode ter sido editado à mão).</summary>
    static ParametrosDaZona Normalizar(ParametrosDaZona p)
    {
        var itens = Definicoes.Select(d =>
        {
            var lido = p.Itens.FirstOrDefault(i => i is not null && i.Chave == d.Chave);
            var valor = lido?.Valor is { } v && double.IsFinite(v) && v >= 0 && v <= d.Maximo ? v : (double?)null;
            return new ParametroZona(d.Chave, d.Rotulo, d.Unidade, valor, Curto(lido?.Texto, 120), Curto(lido?.Dispositivo, 240),
                Curto(lido?.Observacao, 900), lido?.Condicao is { Length: > 0 and <= 30 } c ? c : null);
        }).ToList();
        return p with { Zona = Curto(p.Zona, 40), Nome = Curto(p.Nome, 120), Fonte = Curto(p.Fonte, 400), Itens = itens };
    }

    /// <summary>Os parâmetros que a página devolveu depois de o analista conferir a caixa: valores numéricos dentro da faixa (ou vazios),
    /// textos curtos. <paramref name="itens"/> é a lista <c>[{chave, valor, texto, dispositivo, observacao, condicao}]</c>.</summary>
    internal static ParametrosDaZona DaConfirmacao(string zona, string? nome, string? fonte, JsonElement itens)
    {
        if (ChaveDaZona(zona).Length == 0 || zona.Trim().Length > 40) throw new InvalidOperationException("Confira a sigla da zona antes de confirmar os parâmetros.");
        if (itens.ValueKind != JsonValueKind.Array || itens.GetArrayLength() is 0 or > 40)
            throw new InvalidOperationException("A lista de parâmetros está incompleta. Abra a conferência de novo.");
        var lidos = new List<ParametroZona>();
        foreach (var item in itens.EnumerateArray())
        {
            string? Campo(string campo) => item.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (item.ValueKind != JsonValueKind.Object || Campo("chave") is not { } chave ||
                lidos.Any(p => p.Chave == chave) || !item.TryGetProperty("valor", out var numero))
                throw new InvalidOperationException("Há um parâmetro incompleto ou repetido. Abra a conferência de novo.");
            var definicao = Definicoes.FirstOrDefault(d => d.Chave == chave);
            if (definicao.Chave is null) throw new InvalidOperationException("Parâmetro desconhecido. Abra a conferência de novo.");
            double? valor = null;
            if (numero.ValueKind != JsonValueKind.Null)
            {
                if (numero.ValueKind != JsonValueKind.Number || !numero.TryGetDouble(out var d) || !double.IsFinite(d) || d < 0 || d > definicao.Maximo)
                    throw new InvalidOperationException($"O campo {definicao.Rotulo} deve ficar entre 0 e {definicao.Maximo}.");
                valor = d;
            }
            lidos.Add(new ParametroZona(chave, "", "", valor, Campo("texto") ?? "", Campo("dispositivo") ?? "", Campo("observacao") ?? "", Campo("condicao")));
        }
        return Normalizar(new ParametrosDaZona(zona, nome ?? "", "confirmado", fonte ?? "", DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), lidos));
    }

    // ───────────── 3) extração pela IA das leis anexadas ─────────────

    static readonly Regex NumeroNoTexto = new(@"(?<![\d.,])(?:\d{1,3}(?:\.\d{3})+(?:,\d+)?|\d+(?:[.,]\d+)?)(?![\d])", RegexOptions.CultureInvariant);

    /// <summary>Os parâmetros que a IA extraiu dos trechos de lei (<see cref="ConferenciaAutomaticaCad.ContextoZona"/>), só o que confere:
    /// chave conhecida, valor dentro da faixa e escrito em algum dos trechos enviados. O que não confere fica em branco para o analista
    /// preencher. null = resposta sem nenhum valor aproveitável.</summary>
    internal static ParametrosDaZona? DaIa(string zona, string resposta, string ia, JsonNode enviado)
    {
        var o = IaCad.LerJson(resposta, x => x["parametros"] is JsonObject);
        if (o?["parametros"] is not JsonObject propostos) return null;

        var numerosDosTrechos = new HashSet<double>();
        var leis = new List<string>();
        if (ConferenciaAutomaticaCad.Filho(enviado, "trechos") is JsonArray trechos)
            foreach (var trecho in trechos.OfType<JsonObject>())
            {
                if (Texto(trecho["lei"]) is { Length: > 0 } lei && !leis.Contains(lei)) leis.Add(lei);
                foreach (Match m in NumeroNoTexto.Matches(Texto(trecho["texto"]) ?? ""))
                    if (ConferenciaAutomaticaCad.LerNumero(m.Value) is { } n) numerosDosTrechos.Add(Math.Round(n, 4));
            }

        var achou = false;
        var itens = new List<ParametroZona>();
        foreach (var (chave, rotulo, unidade, maximo) in Definicoes)
        {
            double? valor = null;
            string citacao = "", observacao = "";
            if (propostos[chave] is JsonObject proposto)
            {
                // Número devolvido como texto ("60%") não vale: a IA foi instruída a devolver número.
                if (proposto["valor"] is JsonValue bruto && !bruto.TryGetValue<string>(out _) && ConferenciaAutomaticaCad.Numero(bruto) is { } v
                    && v >= 0 && v <= maximo && numerosDosTrechos.Contains(Math.Round(v, 4)))
                {
                    valor = v;
                    achou = true;
                }
                citacao = Curto(Texto(proposto["citacao"]), 200);
                observacao = Curto(Texto(proposto["observacao"]), 300);
            }
            itens.Add(valor is null
                ? new ParametroZona(chave, rotulo, unidade, null, "", "", "")
                : new ParametroZona(chave, rotulo, unidade, valor, "", citacao, observacao));
        }
        if (!achou) return null;
        return new ParametrosDaZona(Curto(zona, 40), "", "ia", Curto("Extraído por " + ia + " de: " + string.Join("; ", leis), 400), null, itens);
    }
}
