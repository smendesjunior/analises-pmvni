using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Pmvni.Imoveis;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>A lógica sem tela do seletor do terreno no mapa (2026-11-29). Quando a consulta automática não identificou o lote (sem feição,
/// resultado CANDIDATO ou situação A_CONFIRMAR, como no processo de Sebastião Lameira), a janela da localização oferece "Marcar o terreno
/// no mapa": o analista clica num lote da base ou desenha a região, e o mapa é refeito por esse caminho, como no "Atualizar do QGIS". A
/// escolha fica gravada com o mapa (<see cref="MapaDoRelatorio.Indicacao"/>) e sai no dados.json em <c>localizacao.terreno_indicado</c>.</summary>
public static class TerrenoNoMapa
{
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>O rótulo da linha da ficha que diz que o terreno foi indicado à mão.</summary>
    public const string RotuloDaFicha = "Identificação do terreno";

    /// <summary>A consulta automática não identificou o lote: sem feição registrada, resultado CANDIDATO na consulta, ou a situação da
    /// identificação A_CONFIRMAR. Também quando o terreno já foi indicado à mão (para poder mudar a indicação). Com o lote confirmado pela
    /// consulta, nada muda na janela.</summary>
    public static bool PrecisaIndicar(Projeto p)
    {
        if (p.Documento["localizacao"] is not JsonObject) return false;
        if (MapaDoRelatorio.Indicacao(p) is not null) return true;
        var consulta = p.Documento["_conferencia_chatgpt"]?["consulta_qgis"];
        return MapaDaJanela.Feicao(p.Documento) is null
            || string.Equals(consulta?["resultado"]?.ToString(), "CANDIDATO", StringComparison.OrdinalIgnoreCase)
            || TabelasRevisao.SituacaoEfetiva(p, MapaDoRelatorio.Linha) == "A_CONFIRMAR";
    }

    /// <summary>Por que o seletor não abre neste relatório (null = abre). Diferente do "Atualizar do QGIS", não precisa de feição nem de
    /// inscrição: é para quando elas faltam.</summary>
    public static string? SemSeletor(Projeto p, string? pastaQgis)
    {
        if (string.IsNullOrWhiteSpace(pastaQgis)) return "Configure a pasta QGIS em Ajustes (módulo Imóveis) para marcar o terreno no mapa.";
        if (p.Documento["localizacao"] is not JsonObject) return "O relatório não tem a seção de localização.";
        return null;
    }

    /// <summary>A feição que a análise apontou (mesmo só como candidata), para o seletor abrir nela.</summary>
    public static int? FeicaoInicial(Projeto p) =>
        MapaDoRelatorio.Indicacao(p) is { } ind && Ler(ind) is { Modo: ModoIndicacao.Lote, Feicao: { } f } ? f : MapaDaJanela.Feicao(p.Documento);

    internal static string Assinatura(Feicao lote) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(lote.Geometria!.AsBinary()));

    /// <summary>A posição salva nas versões antigas só serve se o lote ainda corresponder à inscrição registrada.
    /// Nas novas, conferir também o registro SHP e a geometria, inclusive para lotes sem inscrição.</summary>
    public static int? PosicaoGravada(BaseQgis b, JsonObject gravada)
    {
        if (Ler(gravada) is not { Modo: ModoIndicacao.Lote, Feicao: { } posicao }) return null;
        if (gravada["feicao_shp"] is JsonValue id)
        {
            if (!id.TryGetValue<int>(out var indice) || b.PosicaoDaFeicaoLote(indice) is not { } atual) return null;
            posicao = atual;
        }
        if (IndicacaoNoMapa.Lote(b, posicao) is not { } lote) return null;
        var inscricao = gravada["inscricao"]?.ToString()?.Trim() ?? "";
        var desenho = lote.Atributo("InscImob")?.Trim() ?? "";
        if ((Inscricoes.Normalizar(inscricao) ?? inscricao) != (Inscricoes.Normalizar(desenho) ?? desenho)) return null;
        if (gravada["geometria_sha256"] is { } hash)
            return string.Equals(hash.ToString(), Assinatura(lote), StringComparison.OrdinalIgnoreCase) ? posicao : null;
        return inscricao.Length > 0 && b.Vincular(inscricao) is (VinculoMapa.Confirmado, [var unico]) && ReferenceEquals(lote, unico)
            ? posicao : null;
    }

    public static MapaGerado GerarIndicacao(BaseQgis b, JsonObject gravada, OpcoesMapa opcoes, string? inscricao)
    {
        var terreno = Ler(gravada) ?? throw new InvalidDataException("Indicação inválida. Marque o terreno novamente no mapa.");
        if (terreno.Modo == ModoIndicacao.Lote)
            terreno = IndicacaoTerreno.DoLote(PosicaoGravada(b, gravada)
                ?? throw new InvalidDataException("O lote marcado não corresponde à base atual. Confira e marque o terreno novamente."));
        return IndicacaoNoMapa.Gerar(b, terreno, opcoes, inscricao);
    }

    // ---------- a indicação gravada ----------

    /// <summary>A indicação como fica gravada (<c>indicacao</c> do mapa e <c>localizacao.terreno_indicado</c>): a origem manual, o modo, a
    /// feição ou o polígono (UTM, com 2 casas), a inscrição, a área, os lotes da base que a região cobre, o sistema e a data.</summary>
    public static JsonObject Gravar(IndicacaoTerreno i, string? inscricao, double area, IReadOnlyList<int> lotesCobertos, DateTimeOffset data)
    {
        var o = new JsonObject
        {
            ["origem"] = MapaDoRelatorio.OrigemIndicacao,
            ["modo"] = i.Modo == ModoIndicacao.Lote ? "LOTE" : "REGIAO",
        };
        if (i.Modo == ModoIndicacao.Lote) o["feicao"] = i.Feicao;
        else
        {
            var pol = new JsonArray();
            foreach (var (x, y) in i.Vertices) pol.Add(new JsonArray(Math.Round(x, 2), Math.Round(y, 2)));
            o["poligono_utm"] = pol;
            if (lotesCobertos.Count > 0) o["lotes_cobertos"] = new JsonArray(lotesCobertos.Select(n => (JsonNode)n).ToArray());
        }
        if (!string.IsNullOrWhiteSpace(inscricao)) o["inscricao"] = inscricao.Trim();
        o["area_m2"] = Math.Round(area, 2);
        o["crs"] = MapaLocalizacao.Crs;
        o["data"] = data.ToString("yyyy-MM-dd'T'HH:mm:sszzz", Inv);
        return o;
    }

    /// <summary>A indicação gravada de volta (para refazer o mapa ou abrir o seletor nela); null se não é uma indicação válida.</summary>
    public static IndicacaoTerreno? Ler(JsonObject? o)
    {
        if (o is null || o["origem"]?.ToString() != MapaDoRelatorio.OrigemIndicacao) return null;
        switch (o["modo"]?.ToString())
        {
            case "LOTE":
                return o["feicao"] is JsonValue v && v.TryGetValue<int>(out var f) && f >= 0 ? IndicacaoTerreno.DoLote(f) : null;
            case "REGIAO":
                if (o["poligono_utm"] is not JsonArray pol) return null;
                var pts = new List<(double, double)>();
                foreach (var par in pol)
                {
                    if (par is not JsonArray { Count: 2 } xy || xy[0] is not JsonValue vx || !vx.TryGetValue<double>(out var x)
                        || xy[1] is not JsonValue vy || !vy.TryGetValue<double>(out var y)) return null;
                    pts.Add((x, y));
                }
                return IndicacaoNoMapa.Poligono(pts, out _) is null ? null : IndicacaoTerreno.DaRegiao(pts);
            default:
                return null;
        }
    }

    /// <summary>Os vértices da região que a página do seletor manda (<c>pontos: [[E, N], …]</c>, UTM em metros); null se a mensagem não traz.</summary>
    public static IReadOnlyList<(double X, double Y)>? VerticesDaPagina(JsonElement pontos)
    {
        if (pontos.ValueKind != JsonValueKind.Array) return null;
        var r = new List<(double, double)>();
        foreach (var p in pontos.EnumerateArray())
        {
            if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 2 || !p[0].TryGetDouble(out var x) || !p[1].TryGetDouble(out var y)) return null;
            r.Add((x, y));
            if (r.Count > IndicacaoNoMapa.VerticesMaximos) return null;
        }
        return r;
    }

    /// <summary>"lote 01.02.003.0004.001" ou "região de 340,98 m²": o que a versão do mapa e o histórico dizem.</summary>
    public static string Rotulo(JsonObject ind)
    {
        var area = ind["area_m2"] is JsonValue a && a.TryGetValue<double>(out var m2) ? m2.ToString("N2", Br) + " m²" : null;
        if (ind["modo"]?.ToString() == "REGIAO") return "região" + (area is null ? " desenhada" : " de " + area);
        var insc = ind["inscricao"]?.ToString();
        return string.IsNullOrWhiteSpace(insc) ? "lote da feição " + (ind["feicao_shp"] ?? ind["feicao"]) : "lote " + Inscricoes.Formatar(insc);
    }

    /// <summary>O rótulo da versão criada pelo seletor.</summary>
    public static string RotuloDaVersao(JsonObject ind) => "terreno marcado no mapa: " + Rotulo(ind);

    /// <summary>A ficha do mapa feito pela indicação: a linha "Identificação do terreno" (indicação manual, com o aviso "a") no começo e,
    /// numa região sem inscrição na base nem no relatório, a inscrição como "não identificada". Não muda a lista recebida.</summary>
    public static JsonArray ComIndicacao(JsonArray dados, JsonObject ind)
    {
        var r = new JsonArray();
        var regiao = ind["modo"]?.ToString() == "REGIAO";
        var valor = regiao
            ? "Região desenhada pelo analista no mapa da base municipal" + (ind["area_m2"] is JsonValue a && a.TryGetValue<double>(out var m2) ? $" ({m2.ToString("N2", Br)} m²)" : "")
            : "Lote da base municipal indicado pelo analista no mapa (feição " + (ind["feicao_shp"] ?? ind["feicao"]) + ")";
        r.Add(new JsonObject
        {
            ["grupo"] = MapaLocalizacao.GrupoId, ["rotulo"] = RotuloDaFicha, ["valor"] = valor + ".",
            ["chip"] = "INDICAÇÃO MANUAL", ["alerta"] = "a",
            ["nota"] = "A consulta automática à base não identificou o lote; confira com a matrícula e o projeto.",
        });
        foreach (var d in dados)
        {
            if (d is JsonObject o && o["rotulo"]?.ToString() == RotuloDaFicha) continue;
            var c = d?.DeepClone();
            if (c is JsonObject linha && linha["rotulo"]?.ToString() == "Inscrição" && string.IsNullOrWhiteSpace(linha["valor"]?.ToString()))
                linha["valor"] = "Não identificada na base (região indicada no mapa)";
            r.Add(c);
        }
        return r;
    }
}
