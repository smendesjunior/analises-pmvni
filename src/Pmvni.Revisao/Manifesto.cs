using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Revisao;

/// <summary>Conteúdo do <c>manifesto.json</c> do pacote: versão do esquema, quem gerou, o modelo (revisão e sha256 do CSS) e o sha256 de cada parte
/// (<c>original/recebido.json</c>, <c>projeto.json</c>, <c>historico.jsonl</c>, <c>assets/…</c>).</summary>
public sealed record Manifesto(
    string VersaoEsquema,
    string AppVersao,
    int TemplateRevisao,
    string Sha256Css,
    DateTimeOffset CriadoEm,
    IReadOnlyDictionary<string, string> Partes)
{
    public const string VersaoEsquemaAtual = "1.0.0";

    internal const string FormatoData = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    /// <summary>Avisos internos da montagem (contrato C1). Os avisos gerais aparecem na abertura do pacote.
    /// As observações dos itens ficam em <c>conferir</c> (<see cref="ObsAConferir"/>). Vazio = sem avisos.</summary>
    public IReadOnlyList<AvisoDoManifesto> Avisos { get; init; } = [];

    public static Manifesto Ler(byte[] utf8)
    {
        var j = JsonFiel.Ler(utf8);
        try
        {
            var partes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (nome, valor) in j["partes"]!.AsObject()) partes[nome] = valor!.GetValue<string>();
            return new Manifesto(
                j["versao_esquema"]!.GetValue<string>(),
                j["app_versao"]!.GetValue<string>(),
                j["template_revisao"]!.GetValue<int>(),
                j["sha256_css"]!.GetValue<string>(),
                DataUtc(j["criado_em"]!.GetValue<string>()),
                partes) { Avisos = LerAvisos(j["avisos"]) };
        }
        catch (Exception e) when (e is NullReferenceException or InvalidOperationException or FormatException)
        {
            throw new JsonException("manifesto.json inválido: " + e.Message, e);
        }
    }

    public byte[] Escrever()
    {
        var partes = new JsonObject();
        foreach (var (nome, sha) in Partes) partes[nome] = sha;
        var j = new JsonObject
        {
            ["versao_esquema"] = VersaoEsquema,
            ["app_versao"] = AppVersao,
            ["template_revisao"] = TemplateRevisao,
            ["sha256_css"] = Sha256Css,
            ["criado_em"] = TextoUtc(CriadoEm),
            ["partes"] = partes,
        };
        if (Avisos.Count > 0)
            j["avisos"] = new JsonArray(Avisos.Select(EscreverAviso).ToArray());
        return JsonFiel.Escrever(j);
    }

    static JsonNode EscreverAviso(AvisoDoManifesto aviso)
    {
        var j = new JsonObject
        {
            ["mensagem"] = aviso.Mensagem,
            ["itens"] = new JsonArray(aviso.Itens.Select(i => (JsonNode?)JsonValue.Create(i)).ToArray()),
        };
        if (aviso.ConferenciaIndice) j["tipo"] = AvisoDoManifesto.TipoIndice;
        return j;
    }

    /// <summary>Lê <c>avisos</c> sem recusar o pacote: entrada que não é <c>{mensagem, itens}</c> legível é ignorada (o campo é só rastreio).</summary>
    static IReadOnlyList<AvisoDoManifesto> LerAvisos(JsonNode? no)
    {
        if (no is not JsonArray lista) return [];
        var saida = new List<AvisoDoManifesto>();
        foreach (var a in lista.OfType<JsonObject>())
        {
            if (a["mensagem"] is not JsonValue m || !m.TryGetValue<string>(out var mensagem) || string.IsNullOrWhiteSpace(mensagem)) continue;
            var itens = (a["itens"] as JsonArray)?.OfType<JsonValue>()
                .Select(v => v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToArray() ?? [];
            saida.Add(new AvisoDoManifesto(mensagem, itens)
            {
                ConferenciaIndice = a["tipo"] is JsonValue tipo && tipo.TryGetValue<string>(out var nomeTipo)
                    && nomeTipo == AvisoDoManifesto.TipoIndice,
            });
        }
        return saida;
    }

    /// <summary>Instante em UTC, com 7 casas de fração (sem perda) e o sufixo Z.</summary>
    internal static string TextoUtc(DateTimeOffset t) => t.UtcDateTime.ToString(FormatoData, CultureInfo.InvariantCulture);

    internal static DateTimeOffset DataUtc(string texto) =>
        DateTimeOffset.ParseExact(texto, FormatoData, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}

/// <summary>Um aviso do manifesto: a mensagem e os ids internos (<c>id</c> do item no dados.json) dos itens que receberam a Obs.</summary>
public sealed record AvisoDoManifesto(string Mensagem, IReadOnlyList<string> Itens)
{
    internal const string TipoIndice = "conferencia_indice";
    public bool ConferenciaIndice { get; init; }
}
