using System.Globalization;
using System.Text.Json.Nodes;

namespace Pmvni.Revisao;

/// <summary>O que o analista fez com um item que a IA gerou. <see cref="Item"/> é o id interno do relatório (<c>it_…</c>); <see cref="Id"/> é
/// o id da IA já sem o sufixo de grupo (<c>-GNN</c>), null quando o item não tem id estável (sem id, ou id posicional <c>GNN-n</c> do kit).
/// <see cref="Destino"/>: <see cref="Mantido"/> (incluído sem mudança), <see cref="Editado"/> (incluído com texto ou situação alterados) ou
/// <see cref="Removido"/>. <see cref="Providencia"/> diz de onde veio a providência final (<see cref="Original"/>, <see cref="AMao"/>,
/// <see cref="ComIa"/> ou <see cref="DaReauditoria"/>); <see cref="TextoDaProvidencia"/> só vem quando ela foi escrita à mão.</summary>
public sealed record ItemDoVeredito
{
    public const string Mantido = "mantido", Editado = "editado", Removido = "removido";
    public const string Original = "original", AMao = "mao", ComIa = "ia", DaReauditoria = "reauditoria";

    public string Item { get; init; } = "";
    public string? Id { get; init; }
    public string? IdOriginal { get; init; }
    public string Titulo { get; init; } = "";
    public int? Grupo { get; init; }
    public int? Secao { get; init; }
    public string SituacaoOriginal { get; init; } = "";
    public string SituacaoFinal { get; init; } = "";
    public string Destino { get; init; } = Mantido;
    public IReadOnlyList<string> CamposAlterados { get; init; } = [];
    public bool Reclassificado { get; init; }
    public string Providencia { get; init; } = Original;
    public string? TextoDaProvidencia { get; init; }
    public bool NoDespacho { get; init; }
}

/// <summary>Um item que o analista criou no relatório. <see cref="Origem"/>: <see cref="DoAnalista"/> («Novo item») ou <see cref="DoCad"/>
/// (apontamento do assistente do CAD que o analista incluiu). <see cref="Titulo"/> vazio: o título trazia dado do processo e não foi
/// guardado (o item conta, mas não vira lição).</summary>
public sealed record ItemAcrescentado(string Titulo, string Providencia, string Situacao, int? Grupo, int? Secao, string Origem)
{
    public const string DoAnalista = "analista", DoCad = "cad";
}

/// <summary>O despacho emitido a partir do relatório.</summary>
public sealed record DespachoDoVeredito(string Tipo, DateTimeOffset Em);

/// <summary>Os itens do relatório que viraram exigência no despacho emitido (ids internos).</summary>
public sealed record ExigenciasDoDespacho(string Tipo, IReadOnlySet<string> Itens);

/// <summary>O que se sabe da análise que gerou o relatório: o grupo e a seção de cada item (pelo id da IA como veio no
/// <c>dados.json</c>), o provedor e a versão do plugin. Sem execução local, fica tudo vazio.</summary>
public sealed record ContextoDaAnalise(
    IReadOnlyDictionary<string, (int? Grupo, int? Secao)> Locais, string? Provedor = null, string? Plugin = null, string? VersaoDoPlugin = null,
    string? Inicio = null)
{
    public static ContextoDaAnalise Vazio { get; } = new(new Dictionary<string, (int?, int?)>(StringComparer.Ordinal));
}

/// <summary>O veredito do analista sobre um relatório (esquema <c>pmvni.veredito.v1</c>): um por relatório, pela chave
/// <see cref="Relatorio"/> (sha256 do <c>original/recebido.json</c>); o mais recente substitui o anterior. <see cref="Processo"/> é o resumo
/// (hash) do número do processo, só para casar a reanálise do mesmo processo; nenhum dado do processo fica em claro.</summary>
public sealed record VereditoDoRelatorio
{
    public const string Esquema = "pmvni.veredito.v1";
    public const string DoDespacho = "despacho", DoRelatorio = "relatorio";

    public string Relatorio { get; init; } = "";
    public string? Processo { get; init; }
    public DateTimeOffset Em { get; init; }
    public string Origem { get; init; } = DoRelatorio;
    public DespachoDoVeredito? Despacho { get; init; }
    public string? Provedor { get; init; }
    public string? Plugin { get; init; }
    public string? VersaoDoPlugin { get; init; }
    public string? InicioDaAnalise { get; init; }
    public string? Editor { get; init; }
    public IReadOnlyList<ItemDoVeredito> Itens { get; init; } = [];
    public IReadOnlyList<ItemAcrescentado> Acrescentados { get; init; } = [];

    /// <summary>O analista mudou alguma coisa: editou, reclassificou ou retirou um item, ou acrescentou um.</summary>
    public bool TemEdicao => Acrescentados.Count > 0 || Itens.Any(i => i.Destino != ItemDoVeredito.Mantido);

    internal static string Data(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);

    public JsonObject ParaJson()
    {
        static JsonNode? N(int? n) => n is { } v ? JsonValue.Create(v) : null;
        var itens = new JsonArray();
        foreach (var i in Itens)
        {
            var o = new JsonObject
            {
                ["item"] = i.Item, ["id"] = i.Id, ["id_original"] = i.IdOriginal, ["titulo"] = i.Titulo, ["grupo"] = N(i.Grupo), ["secao"] = N(i.Secao),
                ["situacao_original"] = i.SituacaoOriginal, ["situacao_final"] = i.SituacaoFinal, ["destino"] = i.Destino,
                ["campos_alterados"] = new JsonArray(i.CamposAlterados.Select(c => (JsonNode?)JsonValue.Create(c)).ToArray()),
                ["reclassificado"] = i.Reclassificado, ["providencia"] = i.Providencia, ["no_despacho"] = i.NoDespacho,
            };
            if (i.TextoDaProvidencia is { } texto) o["texto_da_providencia"] = texto;
            itens.Add(o);
        }
        var acrescentados = new JsonArray();
        foreach (var a in Acrescentados)
            acrescentados.Add(new JsonObject
            {
                ["titulo"] = a.Titulo, ["providencia"] = a.Providencia, ["situacao"] = a.Situacao, ["grupo"] = N(a.Grupo), ["secao"] = N(a.Secao),
                ["origem"] = a.Origem,
            });
        return new JsonObject
        {
            ["esquema"] = Esquema,
            ["relatorio"] = Relatorio,
            ["processo"] = Processo,
            ["registrado_em"] = Data(Em),
            ["origem"] = Origem,
            ["despacho"] = Despacho is { } d ? new JsonObject { ["tipo"] = d.Tipo, ["em"] = Data(d.Em) } : null,
            ["analise"] = new JsonObject { ["provedor"] = Provedor, ["plugin"] = Plugin, ["versao_do_plugin"] = VersaoDoPlugin, ["inicio"] = InicioDaAnalise },
            ["editor"] = Editor,
            ["itens"] = itens,
            ["acrescentados"] = acrescentados,
        };
    }

    /// <summary>Lê o que <see cref="ParaJson"/> gravou; null se o esquema é outro ou falta a chave do relatório.</summary>
    public static VereditoDoRelatorio? DeJson(JsonObject o)
    {
        ArgumentNullException.ThrowIfNull(o);
        if (S(o["esquema"]) != Esquema || S(o["relatorio"]) is not { Length: > 0 } relatorio) return null;
        var analise = o["analise"] as JsonObject;
        var itens = new List<ItemDoVeredito>();
        foreach (var i in (o["itens"] as JsonArray ?? []).OfType<JsonObject>())
            itens.Add(new ItemDoVeredito
            {
                Item = S(i["item"]) ?? "", Id = S(i["id"]), IdOriginal = S(i["id_original"]), Titulo = S(i["titulo"]) ?? "",
                Grupo = I(i["grupo"]), Secao = I(i["secao"]),
                SituacaoOriginal = S(i["situacao_original"]) ?? "", SituacaoFinal = S(i["situacao_final"]) ?? "",
                Destino = S(i["destino"]) is ItemDoVeredito.Editado or ItemDoVeredito.Removido ? S(i["destino"])! : ItemDoVeredito.Mantido,
                CamposAlterados = (i["campos_alterados"] as JsonArray ?? []).Select(S).OfType<string>().ToList(),
                Reclassificado = B(i["reclassificado"]), Providencia = S(i["providencia"]) ?? ItemDoVeredito.Original,
                TextoDaProvidencia = S(i["texto_da_providencia"]), NoDespacho = B(i["no_despacho"]),
            });
        var acrescentados = new List<ItemAcrescentado>();
        foreach (var a in (o["acrescentados"] as JsonArray ?? []).OfType<JsonObject>())
            acrescentados.Add(new ItemAcrescentado(S(a["titulo"]) ?? "", S(a["providencia"]) ?? "", S(a["situacao"]) ?? "", I(a["grupo"]), I(a["secao"]),
                S(a["origem"]) ?? ItemAcrescentado.DoAnalista));
        return new VereditoDoRelatorio
        {
            Relatorio = relatorio, Processo = S(o["processo"]), Em = D(o["registrado_em"]) ?? default, Origem = S(o["origem"]) ?? DoRelatorio,
            Despacho = o["despacho"] is JsonObject d && S(d["tipo"]) is { } tipo ? new DespachoDoVeredito(tipo, D(d["em"]) ?? default) : null,
            Provedor = S(analise?["provedor"]), Plugin = S(analise?["plugin"]), VersaoDoPlugin = S(analise?["versao_do_plugin"]),
            InicioDaAnalise = S(analise?["inicio"]), Editor = S(o["editor"]), Itens = itens, Acrescentados = acrescentados,
        };
    }

    static string? S(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static int? I(JsonNode? n) => n is JsonValue v && v.TryGetValue<int>(out var i) ? i : null;
    static bool B(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    static DateTimeOffset? D(JsonNode? n) =>
        S(n) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : null;
}
