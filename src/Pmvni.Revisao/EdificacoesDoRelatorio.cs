using System.Text.Json.Nodes;

namespace Pmvni.Revisao;

/// <summary>Um grupo para o quadro inteiro. As revisões ficam separadas da consulta do mapa e do BCI.
/// O texto substitui o quadro na impressão. Ao limpar o texto, as células voltam com suas revisões.</summary>
public static class EdificacoesDoRelatorio
{
    public const string Linha = "edificacoes/01";
    public const string SemEdificacao = "Não há edificação no lote.";
    internal const string Marca = "_edificacoes";

    // Uma versão antiga do mapa não tem a chave. Null explícito indica que o QGIS não trouxe blocos.
    static JsonObject? Quadro(Projeto p, JsonObject? mapa)
    {
        var recebido = (p.Documento["localizacao"] as JsonObject)?["edificacoes"] as JsonObject;
        return mapa is not null && mapa.TryGetPropertyValue("edificacoes", out var q) && q is null or JsonObject
            ? MapaDoRelatorio.MesclarEdificacoes(recebido, q as JsonObject)
            : recebido?.DeepClone().AsObject();
    }

    internal static bool Presente(Projeto p) =>
        MapaDoRelatorio.Existe(p) && (p.Linhas.ContainsKey(Linha) || Quadro(p, p.Mapa) is not null);

    internal static JsonObject? Original(Projeto p)
    {
        if (!MapaDoRelatorio.Existe(p)) return null;
        // A posição do texto continua válida para desfazer/refazer mesmo depois que o último bloco saiu do mapa.
        var o = Quadro(p, p.Mapa) ?? new JsonObject();
        o[Marca] = true;
        o["texto"] ??= "";
        return o;
    }

    internal static List<string> Caminhos(JsonObject quadro)
    {
        var lista = new List<string> { "texto" };
        void Campo(string caminho)
        {
            if (TabelasRevisao.No(quadro, caminho) is JsonValue v && v.TryGetValue<string>(out _)) lista.Add(caminho);
        }
        if (quadro["linhas"] is JsonArray { Count: > 0 } linhas)
        {
            for (var i = 0; i < linhas.Count; i++)
                foreach (var nome in new[] { "inscricao", "cadastro", "area_unidade", "projecao" })
                    Campo($"linhas/{i}/{nome}");
            Campo("total");
            Campo("total_area_unidades");
            Campo("total_projecao");
        }
        if (quadro["bci"] is JsonArray bci)
            for (var i = 0; i < bci.Count; i++) Campo($"bci/{i}/valor");
        return lista;
    }

    // As células são endereçadas pela posição. Uma revisão de cadastro não pode acabar em outra inscrição.
    internal static bool TemEdicaoDaTabela(Projeto p) =>
        p.Linhas.TryGetValue(Linha, out var r) && r.Campos.Keys.Any(c => c != "texto");

    internal static void ConferirTroca(Projeto p, JsonObject? mapa)
    {
        if (p.Linhas.ContainsKey(Linha)) ConferirTerreno(p, mapa);
        if (TemEdicaoDaTabela(p)) ConferirLinhas(Quadro(p, p.Mapa), Quadro(p, mapa));
    }

    public static void ConferirPendencias(Projeto p, Projeto candidato, IReadOnlyList<string> campos)
    {
        if (campos.Count > 0) ConferirTerreno(p, candidato.Mapa);
        if (campos.Any(c => c != "texto")) ConferirLinhas(Quadro(p, p.Mapa), Quadro(candidato, candidato.Mapa));
    }

    // Uma declaração sobre o lote independe dos blocos desenhados, mas não pode seguir para outro terreno.
    static void ConferirTerreno(Projeto p, JsonObject? novo)
    {
        var loc = p.Documento["localizacao"] as JsonObject;
        JsonObject? Indicacao(JsonObject? m) =>
            (m is null ? loc?[MapaDoRelatorio.ChaveIndicacao] : m["indicacao"]) as JsonObject;
        string Inscricao(JsonObject? m)
        {
            var ficha = (m?["dados"] ?? loc?["dados"]) as JsonArray;
            var valor = Indicacao(m)?["inscricao"] ?? ficha?.OfType<JsonObject>()
                .FirstOrDefault(d => d["rotulo"]?.ToString() == "Inscrição" && !MapaDoRelatorio.DasPecas(d))?["valor"];
            return new string((valor?.ToString() ?? "").Where(char.IsAsciiDigit).ToArray());
        }
        var antes = Indicacao(p.Mapa);
        var depois = Indicacao(novo);
        var atual = Inscricao(p.Mapa);
        var destino = Inscricao(novo);
        if (!JsonNode.DeepEquals(antes?["poligono_utm"], depois?["poligono_utm"])
            || (atual.Length > 0 && destino.Length > 0 ? atual != destino
                : !JsonNode.DeepEquals(antes?["feicao"], depois?["feicao"])))
            throw new ComandoRecusadoException("O mapa indica outro terreno. Restaure o grupo Edificações existentes ou descarte a edição pendente antes de trocar o lote.");
    }

    static void ConferirLinhas(JsonObject? antes, JsonObject? depois)
    {
        if (!JsonNode.DeepEquals(antes?["linhas"], depois?["linhas"]) || !JsonNode.DeepEquals(antes?["bci"], depois?["bci"]))
            throw new ComandoRecusadoException("A atualização mudou os dados das edificações. Confira ou restaure as células editadas em Edificações existentes antes de trocar o mapa.");
    }

    /// <summary>Aplica na cópia já atualizada pelo mapa, antes de retirar da ficha as marcas da origem dos dados.</summary>
    internal static void Aplicar(Projeto p, JsonObject loc)
    {
        var visivel = TextosRevisados.CampoVisivel(p, Linha, "");
        if (p.Linhas.TryGetValue(Linha, out var r))
        {
            if (r.Campos.TryGetValue("texto", out var texto) && !string.IsNullOrWhiteSpace(texto))
            {
                loc["edificacoes"] = new JsonObject { ["texto"] = texto };
                // Mantenha a geometria como evidência da base, sem atribuir o bloco ao imóvel.
                if (loc["legenda"] is JsonArray legenda)
                    foreach (var item in legenda.OfType<JsonObject>().Where(i => i["tipo"]?.ToString() == "edif"))
                        item["texto"] = "Projeção da base municipal";
            }
            else if (loc["edificacoes"] is JsonObject quadro)
            {
                foreach (var (campo, valor) in r.Campos) TabelasRevisao.Trocar(quadro, campo, valor);
            }
            if (ValorDaFicha(p) is { } valorFicha) AtualizarFicha(p, loc, valorFicha);
        }
        if (!visivel) loc.Remove("edificacoes");
    }

    internal static string? ValorDaFicha(Projeto p)
    {
        if (!p.Linhas.TryGetValue(Linha, out var r)) return null;
        if (r.Campos.TryGetValue("texto", out var texto) && !string.IsNullOrWhiteSpace(texto))
            return texto == SemEdificacao || !TextosRevisados.CampoVisivel(p, Linha, "") ? texto : "Ver Edificações existentes.";
        return r.Campos.GetValueOrDefault("total_projecao");
    }

    internal static bool DadoDaBase(JsonObject d) =>
        d["rotulo"]?.ToString() == "Edificação" && !MapaDoRelatorio.DasPecas(d);

    static void AtualizarFicha(Projeto p, JsonObject loc, string valor)
    {
        if (loc["dados"] is not JsonArray dados) return;
        p.Linhas.TryGetValue(MapaDoRelatorio.Linha, out var ficha);
        for (var i = 0; i < dados.Count; i++)
            if (dados[i] is JsonObject d && DadoDaBase(d)
                && ficha?.Campos.ContainsKey(MapaDoRelatorio.CampoDoValor(i)) != true)
                d["valor"] = valor;
    }
}
