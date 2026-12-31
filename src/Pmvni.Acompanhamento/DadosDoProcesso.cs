using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Acompanhamento;

/// <summary>O que o app achou sobre um processo fora da planilha (2026-11-17), para preencher as colunas vazias: o local, o autor do
/// projeto e a inscrição imobiliária do lote (2026-12-06), com a fonte de cada um (o relatório analisado, a consulta QGIS, o BCI, a prancha…).</summary>
public sealed record Descoberta(string? Local, string? FonteLocal, string? Autor, string? FonteAutor, string? Inscricao = null, string? FonteInscricao = null)
{
    public static readonly Descoberta Nada = new(null, null, null, null);
    public string? Conflito { get; init; }
    public static Descoberta Conferir(string motivo) => Nada with { Conflito = motivo };
    public bool Vazia => string.IsNullOrWhiteSpace(Local) && string.IsNullOrWhiteSpace(Autor) && string.IsNullOrWhiteSpace(Inscricao);
    public bool Completa => !string.IsNullOrWhiteSpace(Local) && !string.IsNullOrWhiteSpace(Autor) && !string.IsNullOrWhiteSpace(Inscricao);

    /// <summary>Ao consultar fontes independentes, não associe dados de unidades diferentes.</summary>
    public Descoberta CombinarFontes(Descoberta outra)
    {
        if (Conflito is not null) return this;
        if (outra.Conflito is not null) return outra;
        if (!DadosDoProcesso.EnderecoCompativel(Inscricao, outra.Inscricao))
            return Conferir($"Inscrições divergentes entre {FonteInscricao} e {outra.FonteInscricao}. Confira a unidade do imóvel.");
        // Se uma fonte especificou a unidade, as seguintes precisam coincidir com ela, além do lote.
        var resultado = Completar(outra);
        if (Inscricao is not null && outra.Inscricao is not null &&
            DadosDoProcesso.ChaveImovel(Inscricao) is { Length: 11 } &&
            DadosDoProcesso.ChaveImovel(outra.Inscricao) is { Length: 14 })
            resultado = resultado with { Inscricao = outra.Inscricao, FonteInscricao = outra.FonteInscricao };
        return resultado;
    }

    /// <summary>Junta valores já conferidos conservando a prioridade da origem.</summary>
    public Descoberta Completar(Descoberta outra) => new(
        string.IsNullOrWhiteSpace(Local) ? outra.Local : Local, string.IsNullOrWhiteSpace(Local) ? outra.FonteLocal : FonteLocal,
        string.IsNullOrWhiteSpace(Autor) ? outra.Autor : Autor, string.IsNullOrWhiteSpace(Autor) ? outra.FonteAutor : FonteAutor,
        string.IsNullOrWhiteSpace(Inscricao) ? outra.Inscricao : Inscricao, string.IsNullOrWhiteSpace(Inscricao) ? outra.FonteInscricao : FonteInscricao);
}

/// <summary>Lê o local e o autor do projeto do dados.json de um relatório (a capa do modelo oficial tem os quadros "LOCALIZAÇÃO" e
/// "AUTORIA INDICADA"/"AUTOR DO PROJETO", com o valor em <c>destaque</c>; a inscrição vem da seção de localização) e a inscrição do lote de
/// uma consulta QGIS, do nome do PDF do BCI ou do carimbo da prancha.</summary>
public static class DadosDoProcesso
{
    static readonly Regex TituloAutor = new(@"\b(?:autor(?:a|ia|es|as)?|responsavel tecnico)\b", RegexOptions.CultureInvariant);

    /// <summary>Valores que não identificam nada ("a confirmar", "não informado"…): não entram na planilha.</summary>
    public static bool ValorIdentificado(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        var n = Planilha.Normal(s).TrimEnd('.', ':', ';');
        if (n is "a definir" or "a informar" or "sem informacao" or "sem informacoes" or "sem identificacao" or
            "a verificar" or "a preencher" or "pendente" or "nao se aplica") return false;
        return n.Length >= 3 && !n.StartsWith("nao ", StringComparison.Ordinal) && !n.Contains("a confirmar", StringComparison.Ordinal)
            && !n.Contains("nao informad", StringComparison.Ordinal) && !n.Contains("nao identificad", StringComparison.Ordinal) && n != "—" && n != "-";
    }

    public static Descoberta DaCapa(ReadOnlySpan<byte> json, string fonte, ProtocoloProcesso? esperado = null)
    {
        JsonObject? raiz;
        try { raiz = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false, AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject; }
        catch (JsonException) { return Descoberta.Nada; }
        if (raiz is null) return Descoberta.Nada;
        var capa = raiz["capa"] as JsonObject;
        if (esperado is { } chave)
        {
            // O campo protocolo da capa é uma data. O identificador é processo.
            var declarados = new[] { capa?["processo"], raiz["processo"], (raiz["campos"] as JsonObject)?["processo"] }
                .Where(n => n is not null).ToArray();
            if (declarados.Length == 0 || declarados.Any(n => ProtocoloProcesso.Ler(n!.ToString()) != chave))
                return Descoberta.Conferir($"O processo informado no {fonte} não corresponde a {chave}. Confira a capa e a pasta.");
        }
        var quadros = capa?["quadros"] as JsonArray;
        string? local = null, autor = null;
        foreach (var q in quadros?.OfType<JsonObject>() ?? [])
        {
            var titulo = Planilha.Normal(q["titulo"]?.GetValueKind() == JsonValueKind.String ? q["titulo"]!.GetValue<string>() : "");
            var destaque = q["destaque"]?.GetValueKind() == JsonValueKind.String ? q["destaque"]!.GetValue<string>().Trim() : null;
            if (!ValorIdentificado(destaque)) continue;
            if (local is null && (titulo.StartsWith("localiza", StringComparison.Ordinal) || titulo.StartsWith("endereco", StringComparison.Ordinal))) local = destaque;
            else if (autor is null && TituloAutor.IsMatch(titulo)) autor = destaque;
        }
        var (inscricao, conflito) = InscricaoUnica(InscricoesDoRelatorio(raiz, quadros));
        if (conflito) return Descoberta.Conferir($"Há inscrições divergentes no {fonte}. Confira a unidade do imóvel.");
        return new Descoberta(local, local is null ? null : fonte, autor, autor is null ? null : fonte, inscricao, inscricao is null ? null : fonte);
    }

    /// <summary>A inscrição na seção de localização do relatório (<c>localizacao.dados</c>, rótulo "Inscrição…"), num campo
    /// <c>inscricao_imobiliaria</c>/<c>inscricao</c> da raiz ou no apoio de um quadro da capa ("Inscrição 01.01.118.0077.001").</summary>
    static IEnumerable<string> InscricoesDoRelatorio(JsonObject raiz, JsonArray? quadros)
    {
        static string? Texto(JsonNode? n) => n is JsonValue v && v.GetValueKind() is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : null;
        if ((raiz["localizacao"] as JsonObject)?["dados"] is JsonArray dados)
            foreach (var d in dados.OfType<JsonObject>())
                if (Texto(d["rotulo"]) is { } rotulo && Planilha.Normal(rotulo).StartsWith("inscri", StringComparison.Ordinal)
                    && !OutraInscricao.IsMatch(rotulo) && Texto(d["valor"]) is { } valor)
                    foreach (var i in InscricoesDoCampo(valor)) yield return i;
        var campos = raiz["campos"] as JsonObject;
        foreach (var k in new[] { "inscricao_imobiliaria", "inscricao_municipal", "inscricao" })
            foreach (var texto in new[] { Texto(raiz[k]), Texto(campos?[k]) })
                if (texto is not null)
                    foreach (var i in InscricoesDoCampo(texto)) yield return i;
        if (quadros is not null)
            foreach (var q in quadros.OfType<JsonObject>())
                foreach (var t in new[] { Texto(q["destaque"]), Texto(q["apoio"]) })
                    if (t is not null)
                        foreach (var i in InscricoesNoTexto(t)) yield return i;
    }

    static IEnumerable<string> InscricoesDoCampo(string valor)
    {
        if (ChaveImovel(valor) is { } chave) yield return chave;
        else if (!OutraInscricao.IsMatch(valor) && NumeroInscricao.Matches(valor) is { Count: > 1 } numeros)
            foreach (Match m in numeros) yield return m.Value;
    }

    static (string? Chave, bool Conflito) InscricaoUnica(IEnumerable<string> candidatas)
    {
        string? escolhida = null;
        foreach (var candidata in candidatas)
        {
            if (ChaveImovel(candidata) is not { } chave) continue;
            if (escolhida is null || chave.StartsWith(escolhida, StringComparison.Ordinal)) escolhida = chave;
            else if (!escolhida.StartsWith(chave, StringComparison.Ordinal)) return (null, true);
        }
        return (escolhida, false);
    }

    const string PrefixoInscricao = @"[0-9]{2}[.\s-]?[0-9]{2}[.\s-]?[0-9]{3}[.\s-]?";
    static readonly Regex NumeroInscricao = new(@"(?<!\d)" + PrefixoInscricao + @"[0-9]{3,5}[.\s-]?[0-9]{3}(?!\d)", RegexOptions.CultureInvariant);
    static readonly Regex RotuloInscricao = new(@"\b(?:INSCRI[ÇC][ÃA]O\b|INSC\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex OutraInscricao = new(@"\b(?:ESTADUAL|ANTERIOR|ANTIGA|CANCELADA|BAIXADA|A\s+CONFIRMAR|CNPJ|CPF)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>O valor de um campo que é só a inscrição ("01.01.118.0077.001", "01011180077001"): os algarismos, de 13 a 15; null se não for.</summary>
    public static string? SoInscricao(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        var m = NumeroInscricao.Match(s);
        return m.Success && m.Length == s.Length ? string.Concat(s.Where(char.IsAsciiDigit)) : null;
    }

    /// <summary>A inscrição num texto corrido (carimbo da prancha, capa): o número de 13 a 15 algarismos (com ou sem pontos) que vem depois do
    /// rótulo "INSCRIÇÃO" (na mesma linha ou na de baixo). Sem rótulo, não vale: o carimbo tem outros números longos (CPF, ART, telefone).</summary>
    public static string? InscricaoNoTexto(string texto) => InscricaoUnica(InscricoesNoTexto(texto)).Chave;

    static IEnumerable<string> InscricoesNoTexto(string texto)
    {
        var linhas = texto.ReplaceLineEndings("\n").Split('\n');
        for (var i = 0; i < linhas.Length; i++)
        {
            var rot = RotuloInscricao.Match(linhas[i]);
            if (!rot.Success) continue;
            var resto = linhas[i][(rot.Index + rot.Length)..];
            if (OutraInscricao.IsMatch(resto)) continue;
            var numeros = NumeroInscricao.Matches(resto);
            foreach (Match m in numeros) yield return m.Value;
            if (numeros.Count == 0 && i + 1 < linhas.Length && SoInscricao(linhas[i + 1]) is { } b)
                yield return b;
        }
    }

    static readonly Regex NomeBci = new(@"^BCI\b.*?(?<!\d)(\d{14})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A inscrição do nome do PDF do boletim que o editor grava em DOCUMENTOS ("BCI - FULANO - 01011180077002.PDF"); null se não for um.</summary>
    public static string? InscricaoDoBci(string nomeArquivo)
    {
        var m = NomeBci.Match(Path.GetFileNameWithoutExtension(nomeArquivo));
        return m.Success ? m.Groups[1].Value : null;
    }

    // Admite a chave do terreno sem unidade e as variações documentadas em Pmvni.Imoveis.Inscricoes.
    // A consulta precisa identificar uma única chave, sem extrair números de uma frase ou lista.
    static readonly Regex ChaveConsulta = new(@"\A" + PrefixoInscricao + @"[0-9]{3,5}(?:[.\s-]?[0-9]{3}){0,2}(?:m|\(D\.A\))?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static string? ChaveDaConsulta(JsonNode? valor)
    {
        if (valor is not JsonValue v || v.GetValueKind() != JsonValueKind.String) return null;
        return ChaveImovel(v.GetValue<string>());
    }

    /// <summary>Não misturar o endereço detectado com outra inscrição que já estava digitada.</summary>
    public static bool EnderecoCompativel(string? digitada, string? detectada)
    {
        if (string.IsNullOrWhiteSpace(digitada) || string.IsNullOrWhiteSpace(detectada)) return true;
        if (ChaveImovel(digitada) is not { } a || ChaveImovel(detectada) is not { } b) return false;
        return a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal);
    }

    internal static string? ChaveImovel(string valor)
    {
        var s = valor.Trim();
        if (!ChaveConsulta.IsMatch(s)) return null;
        var d = string.Concat(s.Where(char.IsAsciiDigit));
        return d.Length switch
        {
            11 or 14 => d,
            13 => d[..7] + "0" + d[7..],
            15 when d[7] == '0' => d[..7] + d[8..],
            17 when d[11..14] == d[14..] => d[..14],
            _ => null,
        };
    }

    /// <summary>A inscrição do lote de uma evidência QGIS (<c>lote_candidato</c>, <c>inscricao</c>…); null se não houver.</summary>
    public static string? InscricaoDaConsulta(ReadOnlySpan<byte> json) => DaConsulta(json, null).Inscricao;

    public static Descoberta DaConsulta(ReadOnlySpan<byte> json, ProtocoloProcesso? esperado)
    {
        try
        {
            if (JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) is not JsonObject o)
                return Descoberta.Nada;
            if (esperado is { } chave && o["processo"] is { } declarado && ProtocoloProcesso.Ler(declarado.ToString()) != chave)
                return Descoberta.Conferir($"A consulta QGIS informa outro processo. Confira a pasta de {chave}.");
            var candidatas = new List<string>();
            foreach (var k in new[] { "inscricao", "inscricao_municipal", "lote_candidato", "inscricao_imobiliaria" })
                if (ChaveDaConsulta(o[k]) is { } i) candidatas.Add(i);
            if (o["candidate"] is JsonObject c)
                foreach (var k in new[] { "InscImob", "inscricao", "inscricao_municipal", "inscricao_imobiliaria" })
                    if (ChaveDaConsulta(c[k]) is { } i) candidatas.Add(i);
            var (inscricao, conflito) = InscricaoUnica(candidatas);
            if (conflito) return Descoberta.Conferir("Há inscrições divergentes na consulta QGIS. Confira a unidade do imóvel.");
            return inscricao is null ? Descoberta.Nada : new(null, null, null, null, inscricao, "consulta QGIS");
        }
        catch (JsonException) { return Descoberta.Nada; }
    }

    /// <summary>A inscrição para a planilha: 01.01.118.0077.001 (distrito.setor.quadra.lote.unidade) quando tem os 14 algarismos; senão como veio.</summary>
    public static string InscricaoParaPlanilha(string s)
    {
        return SoInscricao(s) is { Length: 14 } d ? $"{d[..2]}.{d[2..4]}.{d[4..7]}.{d[7..11]}.{d[11..]}" : s.Trim();
    }

    /// <summary>"Av. Prefeito Nicolau Falchetto, nº 1890, Bananeiras" → em maiúsculas, como a planilha usa.</summary>
    public static string ParaPlanilha(string s) => s.Trim().ToUpper(new System.Globalization.CultureInfo("pt-BR"));
}
