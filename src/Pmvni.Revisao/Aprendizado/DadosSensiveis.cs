using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Filtro dos textos do aprendizado (2026-12-21): a redação do analista e os títulos vão para o contexto de OUTRA análise e para o
/// arquivo de revisão, então não podem levar nome de pessoa, CPF/CNPJ, número de processo, matrícula, inscrição nem endereço. O texto que
/// tiver algo assim não é guardado (a contagem do item continua valendo). São dois crivos: os dados do próprio processo, tirados da capa do
/// relatório (<see cref="TermosDoProcesso"/>), e formatos reconhecíveis em qualquer texto. Na dúvida, o texto fica de fora.</summary>
public static partial class DadosSensiveis
{
    // CPF e CNPJ, com ou sem pontuação.
    [GeneratedRegex(@"(?<![0-9])(?:[0-9]{3}[.\s]?[0-9]{3}[.\s]?[0-9]{3}|[0-9]{2}[.\s]?[0-9]{3}[.\s]?[0-9]{3}\s?/?\s?[0-9]{4})\s?-?\s?[0-9]{2}(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex CpfOuCnpj();

    // N/AAAA: número de processo, a não ser que venha logo depois do nome de uma norma (LC nº 70/1990, Decreto 123/2020).
    [GeneratedRegex(@"(?<![0-9.,/])(?:[0-9]{1,3}(?:\.[0-9]{3})+|[0-9]{1,6})\s?/\s?(?:19|20)[0-9]{2}(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex NumeroBarraAno();

    [GeneratedRegex(@"(?:\blei|\blc|\bcomplementar|\bdecreto|\bdecreto-lei|\bresolu[cç][aã]o|\bportaria|\bnbr|\bnormativa|\bconama|\bmedida provis[oó]ria|\bemenda|\bs[uú]mula|\bfederal|\bestadual|\bmunicipal|\bordin[aá]ria|\bescala)[^;:()]{0,12}\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AntesDeNorma();

    // Palavra que anuncia um identificador, seguida de número: processo 123, matrícula nº 4.567, inscrição 01.02.003, CREA 12345, lote 7.
    [GeneratedRegex(@"\b(?:processo|proc|protocolo|matr[ií]cula|transcri[cç][aã]o|inscri[cç][aã]o|cadastro|iptu|ccir|nirf|crea|cau|rrt|cei|cno|rg|cep|lote|quadra|gleba)\b\.?(?:\s+(?:imobili[aá]ria|municipal|cadastral|administrativo|digital|n[uú]mero))?\s*(?:n[ºo°.]{1,2}\s*)?[:-]?\s*[0-9]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IdentificadorComNumero();

    // A sigla de responsabilidade técnica é distinta de "art. 102" ou "Art 102" em uma citação da lei.
    [GeneratedRegex(@"\b(?:(?:crea|cau|rrt)\b(?:\s*[-/]\s*[a-z]{2}\b)?|art\b(?=\s+n[ºo°.])|(?-i:ART)\b(?!\.))\s*(?:n[ºo°.]{1,2}\s*)?[:-]?\s*[a-z]?[0-9]", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RegistroProfissional();

    [GeneratedRegex(@"(?<![0-9])[0-9]{5}-[0-9]{3}(?![0-9])|(?<![0-9])[0-9]{2}\.[0-9]{3}-[0-9]{3}(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex Cep();

    // Logradouro com nome (Rua das Palmeiras, Av. Brasil, Rodovia BR-101, Rua 7) e bairro com nome; "a rua" ou "da avenida" sozinhos não contam.
    [GeneratedRegex(@"\b(?i:rua|r\.|avenida|av\.|travessa|tv\.|alameda|al\.|rodovia|rod\.|estrada|pra[cç]a|p[cç]a\.|largo|beco|servid[aã]o|viela|bairro|loteamento|condom[ií]nio|residencial|edif[ií]cio|ed\.)\s+(?:(?i:d[aeo]s?)\s+)?(?:[\p{Lu}0-9]|\p{L}+(?:\s+\p{L}+){0,5},\s*(?:[Nn][ºo°.]{1,2}\s*)?[0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex LugarComNome();

    // Tratamento ou papel seguido de nome próprio: Sr. Fulano, requerente Beltrano, eng. Sicrano.
    [GeneratedRegex(@"\b(?i:sr|sra|srta|senhor|senhora|dr|dra|eng|engº|engª|engenheir[oa]|arq|arquitet[oa]|requerente|propriet[aá]ri[oa]|interessad[oa]|respons[aá]vel t[eé]cnic[oa]|autor|autora|esp[oó]lio de|herdeir[oa]s? de)\b\.?:?\s+\p{Lu}\p{L}", RegexOptions.CultureInvariant)]
    private static partial Regex PapelComNome();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.-]+|\(?[0-9]{2}\)?\s?9?[0-9]{4}-?[0-9]{4}(?![0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex ContatoPessoal();

    /// <summary>Palavras comuns demais para identificar alguém (aparecem em nomes de empresas, endereços e também no texto técnico).</summary>
    static readonly HashSet<string> Comuns = new(StringComparer.Ordinal)
    {
        "ltda", "eireli", "sociedade", "empresa", "empreendimentos", "empreendimento", "construtora", "construcoes", "incorporadora", "incorporacoes",
        "imobiliaria", "engenharia", "arquitetura", "projetos", "servicos", "comercio", "industria", "participacoes", "administradora", "associacao",
        "igreja", "condominio", "residencial", "comercial", "edificio", "loteamento", "prefeitura", "municipal", "municipio", "estado", "federal",
        "bairro", "centro", "avenida", "travessa", "alameda", "rodovia", "estrada", "praca", "numero", "quadra", "gleba", "jardim", "parque",
        "santa", "santo", "nossa", "senhora", "senhor", "outros", "outro", "outra", "acesso", "esquina", "frente", "fundos", "lateral", "terreno",
        "imovel", "area", "unidade", "bloco", "torre", "casa", "sobrado", "galpao", "apartamento", "ficticio", "ficticia", "exemplo",
        "de", "da", "do", "dos", "das", "em", "na", "no", "me", "sa", "epp",
    };

    public static IReadOnlyList<string> IncluirCapaAtual(Projeto projeto, IReadOnlyList<string>? originais)
    {
        var documento = new JsonObject { ["capa"] = projeto.Documento["capa"]?.DeepClone() };
        TabelasRevisao.Aplicar(projeto, documento);
        return (originais ?? []).Union(TermosDoProcesso(JsonFiel.Escrever(documento)), StringComparer.Ordinal).ToArray();
    }

    /// <summary>Os dados do próprio processo que não podem aparecer nos textos do aprendizado, tirados da capa do <c>dados.json</c>: o
    /// requerente, o número do processo e o endereço (o quadro de localização). Já vêm normalizados (sem acentos, em minúsculas).</summary>
    public static IReadOnlyList<string> TermosDoProcesso(byte[] dadosJson)
    {
        ArgumentNullException.ThrowIfNull(dadosJson);
        var termos = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            if (JsonFiel.Ler(dadosJson)["capa"] is not JsonObject capa) return [];
            foreach (var campo in new[] { "requerente", "proprietario", "responsavel_tecnico", "autor_do_projeto", "endereco", "matricula", "inscricao" })
                Acrescentar(termos, Texto(capa[campo]), campo is "requerente" or "proprietario" or "responsavel_tecnico" or "autor_do_projeto");
            if (Texto(capa["processo"]) is { } processo && Normalizar(processo) is { Length: >= 3 } numero) termos.Add(numero);
            foreach (var quadro in (capa["quadros"] as JsonArray ?? []).OfType<JsonObject>())
            {
                var titulo = Normalizar(Texto(quadro["titulo"]) ?? "");
                if (titulo.Contains("localiza", StringComparison.Ordinal) || titulo.Contains("endere", StringComparison.Ordinal)
                    || titulo.Contains("requerente", StringComparison.Ordinal) || titulo.Contains("propriet", StringComparison.Ordinal)
                    || titulo.Contains("matricula", StringComparison.Ordinal) || titulo.Contains("inscri", StringComparison.Ordinal)
                    || titulo.Contains("imovel", StringComparison.Ordinal))
                    Acrescentar(termos, Texto(quadro["destaque"]), titulo.Contains("requerente") || titulo.Contains("propriet"));
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        return termos.ToList();
    }

    /// <summary>O texto traz dado pessoal ou do processo: um dos <paramref name="termosDoProcesso"/> ou um formato reconhecível (CPF, CNPJ,
    /// número de processo, matrícula, inscrição, CEP, logradouro com nome, tratamento com nome, e-mail ou telefone).</summary>
    public static bool Tem(string? texto, IReadOnlyList<string>? termosDoProcesso = null)
    {
        if (string.IsNullOrWhiteSpace(texto)) return false;
        if (CpfOuCnpj().IsMatch(texto) || Cep().IsMatch(texto) || IdentificadorComNumero().IsMatch(texto) || LugarComNome().IsMatch(texto)
            || RegistroProfissional().IsMatch(texto) || PapelComNome().IsMatch(texto) || ContatoPessoal().IsMatch(texto))
            return true;
        foreach (Match m in NumeroBarraAno().Matches(texto))
            if (!AntesDeNorma().IsMatch(texto[..m.Index])) return true;
        if (termosDoProcesso is not { Count: > 0 }) return false;
        var normalizado = " " + Normalizar(texto) + " ";
        return termosDoProcesso.Any(t => normalizado.Contains(" " + t + " ", StringComparison.Ordinal));
    }

    /// <summary>O texto como veio, ou null se <see cref="Tem"/> algo que não pode sair do processo.</summary>
    public static string? Publicavel(string? texto, IReadOnlyList<string>? termosDoProcesso = null) =>
        string.IsNullOrWhiteSpace(texto) || Tem(texto, termosDoProcesso) ? null : texto;

    /// <summary>Do texto de um campo da capa: o texto inteiro, cada palavra que identifica (inclusive nomes curtos) e cada número
    /// comprido (cinco algarismos ou mais).</summary>
    static void Acrescentar(HashSet<string> termos, string? texto, bool pessoa = false)
    {
        if (string.IsNullOrWhiteSpace(texto)) return;
        var normalizado = Normalizar(texto);
        var palavras = normalizado.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (palavras.Length >= 2) termos.Add(normalizado);
        foreach (var palavra in palavras)
        {
            if (palavra.All(char.IsAsciiDigit)) { if (palavra.Length >= 5) termos.Add(palavra); }
            else if (palavra.Length >= (pessoa ? 2 : 5) && !Comuns.Contains(palavra)) termos.Add(palavra);
        }
    }

    /// <summary>Sem acentos, em minúsculas, só letras e algarismos, separados por um espaço.</summary>
    internal static string Normalizar(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        var espaco = false;
        foreach (var ch in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (!char.IsLetterOrDigit(ch)) { espaco = sb.Length > 0; continue; }
            if (espaco) { sb.Append(' '); espaco = false; }
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    static string? Texto(JsonNode? no) => no is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
}
