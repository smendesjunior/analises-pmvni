using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pmvni.Imoveis;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Uma versão do mapa na janela da localização: a 1 é o mapa do relatório (sem troca); as outras, um mapa refeito pelo QGIS
/// (<see cref="Mapa"/> = o valor de <see cref="TrocarMapa"/>, já com a imagem entre os assets da sessão; <see cref="Png"/> = a imagem).</summary>
public sealed record VersaoDoMapa(int Numero, string Rotulo, JsonObject? Mapa, byte[]? Png)
{
    public bool Original => Mapa is null;
    public string Nome => "Versão " + Numero.ToString(CultureInfo.InvariantCulture) + " · " + Rotulo;
}

/// <summary>As versões do mapa na janela da localização (28/11/2026, docs/esbocos-janela/10-mapa.png): "Atualizar do QGIS" e "Ajustar o
/// mapa com a IA" criam uma versão (nada muda no relatório); a escolhida que não é a original é uma edição não validada; o ✓ aplica
/// num Lote (um Desfazer).</summary>
public sealed class VersoesDoMapa
{
    /// <summary>A chave da pendência da versão escolhida (em <see cref="EdicoesPendentes"/>).</summary>
    public const string Campo = "versao-do-mapa";

    readonly List<VersaoDoMapa> todas = [new(1, "mapa do relatório", null, null)];

    public VersaoDoMapa Original => todas[0];
    public IReadOnlyList<VersaoDoMapa> Todas => todas;
    public VersaoDoMapa Escolhida { get; private set; }
    public bool Pendente => !Escolhida.Original;
    public string? Rodape => Pendente ? "Versão " + Escolhida.Numero.ToString(CultureInfo.InvariantCulture) + " do mapa ainda não validada" : null;

    public VersoesDoMapa() => Escolhida = todas[0];

    /// <summary>Uma versão nova (escolhida). Sem mapa não há versão.</summary>
    public VersaoDoMapa Adicionar(string rotulo, JsonObject mapa, byte[] png)
    {
        ArgumentNullException.ThrowIfNull(mapa);
        ArgumentNullException.ThrowIfNull(png);
        var v = new VersaoDoMapa(todas.Count + 1, rotulo, (JsonObject)mapa.DeepClone(), png);
        todas.Add(v);
        Escolhida = v;
        return v;
    }

    public void Escolher(int numero)
    {
        if (numero >= 1 && numero <= todas.Count) Escolhida = todas[numero - 1];
    }

    /// <summary>Validada (ou descartada a janela): volta a só ter o original.</summary>
    public void Limpar()
    {
        todas.RemoveRange(1, todas.Count - 1);
        Escolhida = todas[0];
    }

    /// <summary>O Lote que aplica a versão escolhida (só a troca do mapa; a situação tem menu próprio); null sem versão pendente.</summary>
    public Lote? Lote(string rotulo) => Pendente ? new Lote(MapaDoRelatorio.Linha, [new TrocarMapa(MapaDoRelatorio.Linha, Escolhida.Mapa)], "Mapa · " + rotulo) : null;

    /// <summary>As imagens que alguma versão guarda (as sessões não gravam as das versões descartadas).</summary>
    public IEnumerable<string> Imagens => todas.Select(v => v.Mapa?["imagem"]?.GetValue<string>()).OfType<string>();
}

/// <summary>A lógica sem tela da janela do mapa: as escolhas (<see cref="OpcoesMapa"/>) guardadas com o mapa, o lote do relatório na base
/// (feição ou inscrição), o mapa novo como valor de <see cref="TrocarMapa"/>, o resumo dos dados e o pedido à IA (que só traduz o pedido
/// em escolhas do mapa: nunca muda dados).</summary>
public static class MapaDaJanela
{
    static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    /// <summary>As escolhas do quadro do terreno quando o mapa ainda não foi refeito na janela (o quadro da importação).</summary>
    public const CamposDoQuadro QuadroPadrao = CamposDoQuadro.Todos & ~CamposDoQuadro.Proprietario;

    /// <summary>As escolhas do mapa: as gravadas com o mapa refeito, senão as da importação (cotas, sem nomes do cadastro).</summary>
    public static OpcoesMapa Opcoes(JsonObject? gravadas)
    {
        var o = MapaParaAnalise.OpcoesPadrao with { Quadro = QuadroPadrao };
        if (gravadas is null) return o;
        if (gravadas["quadro"] is JsonArray quadro && LerQuadro(quadro) is { } q) o = o with { Quadro = q };
        if (gravadas["aproximacao"] is JsonValue a && a.TryGetValue<double>(out var ap)) o = o with { Aproximacao = ap };
        if (gravadas["nomes_vizinhos"] is JsonValue n && n.TryGetValue<bool>(out var nv)) o = o with { NomesDosVizinhos = nv };
        if (gravadas["cotas"] is JsonValue c && c.TryGetValue<bool>(out var ct)) o = o with { Cotas = ct };
        return o;
    }

    /// <summary>As escolhas como ficam gravadas com o mapa (<c>opcoes</c> de <see cref="TrocarMapa"/>).</summary>
    public static JsonObject Gravar(OpcoesMapa o)
    {
        var quadro = new JsonArray();
        foreach (var (campo, _) in MapaLocalizacao.NomesDoQuadro)
            if ((o.Quadro ?? QuadroPadrao).HasFlag(campo)) quadro.Add(campo.ToString());
        return new JsonObject { ["quadro"] = quadro, ["aproximacao"] = o.AproximacaoEfetiva, ["nomes_vizinhos"] = o.NomesDosVizinhos, ["cotas"] = o.Cotas };
    }

    static CamposDoQuadro? LerQuadro(JsonArray lista)
    {
        var r = CamposDoQuadro.Nenhum;
        foreach (var x in lista)
        {
            if (x is not JsonValue v || !v.TryGetValue<string>(out var s) || !Enum.TryParse<CamposDoQuadro>(s, out var c)
                || !MapaLocalizacao.NomesDoQuadro.Any(n => n.Campo == c)) return null;
            r |= c;
        }
        return r;
    }

    // ---------- o lote do relatório na base ----------

    /// <summary>A feição da camada Lotes que a análise conferiu (<c>_conferencia_chatgpt.consulta_qgis.feicao</c>); null se o relatório
    /// não a registra.</summary>
    public static int? Feicao(JsonObject documento) =>
        documento["_conferencia_chatgpt"]?["consulta_qgis"]?["feicao"] is JsonValue v && v.TryGetValue<int>(out var i) && i >= 0 ? i : null;

    static string? ValorDaFicha(JsonArray dados, string rotulo) =>
        dados.OfType<JsonObject>().FirstOrDefault(d => d["rotulo"]?.ToString() == rotulo)?["valor"] is JsonValue v && v.TryGetValue<string>(out var s)
            && s.Trim().Length > 0 ? s.Trim() : null;

    /// <summary>A inscrição da ficha (só os dígitos e pontos), para achar o lote quando a feição não foi registrada.</summary>
    public static string? Inscricao(JsonArray dados) => ValorDaFicha(dados, "Inscrição") is { } s && s.Any(char.IsAsciiDigit) ? s : null;

    /// <summary>A área declarada da ficha ("471,00 m² (matrícula)") e a fonte entre parênteses, para o quadro e a ficha do mapa novo.</summary>
    public static (double? Area, string Fonte) AreaDeclarada(JsonArray dados)
        => LerAreaDeclarada(ValorDaFicha(dados, "Área declarada"));

    static (double? Area, string Fonte) LerAreaDeclarada(string? texto)
    {
        if (texto is not { } s) return (null, "");
        var m = Regex.Match(s, @"^\s*([\d.]+(?:,\d+)?)\s*m²(?:\s*\(([^)]*)\))?");
        var numero = m.Success ? m.Groups[1].Value : "";
        // "471.00" (ponto decimal, sem vírgula e sem grupo de milhar de 3 dígitos) não é 47100: lê-se com ponto decimal.
        var ponto = numero.LastIndexOf('.');
        var cultura = !numero.Contains(',') && ponto >= 0 && numero.Length - ponto - 1 != 3 ? CultureInfo.InvariantCulture : Br;
        if (!m.Success || !double.TryParse(numero, NumberStyles.Number, cultura, out var area) || area <= 0) return (null, "");
        return (area, m.Groups[2].Value.Trim());
    }

    /// <summary>Por que o mapa não se refaz pelo QGIS neste relatório (null = pode). <paramref name="pastaQgis"/> é a dos Ajustes.</summary>
    public static string? SemQgis(Projeto p, string? pastaQgis)
    {
        if (string.IsNullOrWhiteSpace(pastaQgis)) return "Configure a pasta QGIS em Ajustes (módulo Imóveis) para refazer o mapa.";
        if (p.Documento["localizacao"] is not JsonObject loc) return "O relatório não tem a seção de localização.";
        if (loc["origem_grafica"]?.ToString() == "relatorio_pdf") return "O mapa veio do relatório territorial em PDF: ele não se refaz pelo QGIS.";
        if (loc["sem_mapa"] is not null && MapaDoRelatorio.Indicacao(p) is null) return "A análise registrou que não há mapa para este lote. Use Marcar o terreno no mapa.";
        // 2026-11-29: o terreno indicado à mão no seletor do mapa também diz qual é o lote.
        if (Feicao(p.Documento) is null && Inscricao(MapaDoRelatorio.Dados(p)) is null && MapaDoRelatorio.Indicacao(p) is null)
            return "O relatório não diz qual é o lote na base (feição ou inscrição). Use Marcar o terreno no mapa.";
        return null;
    }

    /// <summary>O mapa gerado é de outro lote? Como na importação (a inscrição da feição na base atual tem de ser a do relatório): com a
    /// inscrição na ficha, a do lote gerado tem de ser a mesma (só os dígitos, pela forma normalizada); null = pode seguir. Sem inscrição
    /// na ficha, segue a feição registrada.</summary>
    public static string? RecusaDeInscricao(string? doRelatorio, string? doMapa)
    {
        if (string.IsNullOrWhiteSpace(doRelatorio)) return null;
        static string Chave(string? s) => Inscricoes.Normalizar(s) ?? new string((s ?? "").Where(char.IsAsciiDigit).ToArray());
        if (Chave(doRelatorio) is { Length: > 0 } a && a == Chave(doMapa)) return null;
        var gerada = string.IsNullOrWhiteSpace(doMapa) ? "sem inscrição" : doMapa.Trim();
        return "O lote gerado pela base QGIS (inscrição " + gerada + ") não é o do relatório (inscrição " + doRelatorio.Trim()
            + "). Confira a base em Ajustes. Nada mudou no relatório.";
    }

    /// <summary>O aviso de uma falha na geração do mapa (qualquer exceção: base, geometria, imagem); null para o cancelamento, que não avisa.</summary>
    public static string? AvisoDeFalha(Exception e) =>
        e is OperationCanceledException ? null : "O mapa não pôde ser refeito pelo QGIS: " + e.Message.Trim() + " Nada mudou no relatório.";

    /// <summary>As opções do mapa novo para este relatório: as escolhas e a área declarada da ficha.</summary>
    public static OpcoesMapa ParaGerar(Projeto p, OpcoesMapa escolhas)
    {
        var (area, fonte) = AreaDeclarada(MapaDoRelatorio.Dados(p));
        if (area is null)
        {
            foreach (var id in TabelasRevisao.Ids(p))
            {
                if (!TabelasRevisao.TentarLer(id, out var bloco, out _) || bloco != TabelasRevisao.Indices) continue;
                var linha = TabelasRevisao.Original(p, id);
                if (linha?["icone"]?.ToString() != "plot" && linha?["nome"]?.ToString() is not ("Área do terreno" or "Área do lote")) continue;
                (area, fonte) = LerAreaDeclarada(TabelasRevisao.TextoEfetivo(p, id, "projeto"));
                if (area is not null)
                {
                    if (fonte.Length == 0) fonte = "Quadro de índices do relatório";
                    break;
                }
            }
        }
        var inscricaoCadastro = p.Documento["localizacao"]?["dados"] is JsonArray ficha ? Inscricao(ficha) : null;
        return escolhas with { AreaDeclarada = area, AreaFonte = fonte, InscricaoCadastro = inscricaoCadastro ?? Inscricao(MapaDoRelatorio.Dados(p)) };
    }

    /// <summary>O mapa gerado como valor de <see cref="TrocarMapa"/>: a imagem (já guardada na sessão como <paramref name="imagem"/>), a
    /// legenda, a ficha da base com as linhas das peças que a base não tem, as escolhas e a fonte com as camadas.</summary>
    /// <param name="indicacao">2026-11-29: o terreno indicado à mão no seletor do mapa (<see cref="TerrenoNoMapa.Gravar"/>): vai junto com o
    /// mapa e põe na ficha a linha da indicação manual (<see cref="TerrenoNoMapa.ComIndicacao"/>).</param>
    public static JsonObject Valor(Projeto p, MapaGerado mapa, string imagem, OpcoesMapa escolhas, JsonObject? indicacao = null)
    {
        var legenda = new JsonArray();
        foreach (var i in mapa.Legenda) legenda.Add(new JsonObject { ["tipo"] = i.Tipo, ["texto"] = i.Texto });
        var dados = new JsonArray();
        foreach (var d in mapa.Dados)
        {
            var o = new JsonObject { ["grupo"] = d.Grupo, ["rotulo"] = d.Rotulo, ["valor"] = d.Valor };
            if (d.Chip is not null) o["chip"] = d.Chip;
            if (d.Alerta is not null) o["alerta"] = d.Alerta;
            if (d.Nota is not null) o["nota"] = d.Nota;
            dados.Add(o);
        }
        var fonte = MapaDoRelatorio.FonteCom(MapaDoRelatorio.Fonte(p), $"Base municipal: {string.Join(", ", mapa.Camadas)}. {MapaLocalizacao.Crs}.");
        var ficha = MapaDoRelatorio.Mesclar(dados, MapaDoRelatorio.Dados(p));
        if (indicacao is not null) ficha = TerrenoNoMapa.ComIndicacao(ficha, indicacao);
        else ficha = new JsonArray(ficha.Where(d => d?["rotulo"]?.ToString() != TerrenoNoMapa.RotuloDaFicha).Select(d => d?.DeepClone()).ToArray());
        return MapaDoRelatorio.Novo(imagem, legenda, ficha, Gravar(escolhas), fonte, indicacao);
    }

    /// <summary>"13 dados do QGIS" e os rótulos que saem no relatório (para a linha recolhida da lista).</summary>
    public static (string Titulo, string Rotulos) Resumo(JsonArray dados, IReadOnlySet<string> ocultos)
    {
        var rotulos = dados.OfType<JsonObject>().Select(d => d["rotulo"]?.ToString() ?? "").Where(r => r.Length > 0).ToList();
        var visiveis = rotulos.Where(r => !ocultos.Contains(r)).ToList();
        var titulo = visiveis.Count.ToString(CultureInfo.InvariantCulture) + (visiveis.Count == 1 ? " dado" : " dados") + " no relatório"
            + (visiveis.Count < rotulos.Count ? " de " + rotulos.Count.ToString(CultureInfo.InvariantCulture) : "");
        return (titulo, string.Join(" · ", visiveis));
    }

    /// <summary>O nome da situação da identificação no menu (Confirmado, A confirmar, Divergente).</summary>
    public static string NomeDaSituacao(string? codigo) =>
        MapaDoRelatorio.Situacoes.FirstOrDefault(s => s.Codigo == codigo).Nome ?? codigo ?? "Sem situação";

    // ---------- a IA ----------

    /// <summary>Sugestões que só preenchem o pedido.</summary>
    public static IReadOnlyList<string> Sugestoes { get; } =
        ["Aproxime o lote", "Mostre os nomes dos vizinhos", "Afaste para ver a rua e o rio", "Tire as cotas"];

    /// <summary>O pedido à IA: traduzir o pedido em escolhas do mapa (só as que o gerador entende), em JSON.</summary>
    public static string Prompt(string pedido, OpcoesMapa atual) =>
        "Traduza o pedido do analista em escolhas do mapa de localização gerado pelo QGIS. Você não desenha nem muda dados: " +
        "só escolhe estas opções. Devolva apenas um JSON com as chaves que mudam: " +
        "\"aproximacao\" (número de 0,5 a 3; 1 = enquadramento normal, maior aproxima o lote, menor afasta), " +
        "\"nomes_vizinhos\" (true/false: nomes do cadastro sobre os lotes vizinhos), \"cotas\" (true/false: medidas do lote, da rua, da rodovia e do rio), " +
        "\"quadro\" (lista com o que aparece no quadro do terreno: " + string.Join(", ", MapaLocalizacao.NomesDoQuadro.Select(n => n.Campo.ToString())) + "). " +
        "Use {} se o pedido não muda nenhuma dessas opções (APP, cores e camadas seguem a base e não mudam).\n" +
        JsonSerializer.Serialize(new { pedido, atual = Gravar(atual) });

    static readonly HashSet<string> ChavesDaResposta = new(StringComparer.Ordinal) { "aproximacao", "nomes_vizinhos", "cotas", "quadro" };

    /// <summary>A resposta da IA como escolhas novas sobre <paramref name="atual"/>; null se a resposta não é um JSON só com essas chaves e
    /// valores válidos (nada muda). Uma resposta sem mudança devolve escolhas iguais às atuais.</summary>
    public static OpcoesMapa? LerResposta(string saida, OpcoesMapa atual)
    {
        if (RespostaJson.Objeto(saida ?? "", o => o.All(k => ChavesDaResposta.Contains(k.Key))) is not { } r) return null;
        var o = atual;
        foreach (var (chave, valor) in r)
            switch (chave)
            {
                case "aproximacao":
                    if (valor is not JsonValue a || !a.TryGetValue<double>(out var ap) || !double.IsFinite(ap)
                        || ap < OpcoesMapa.AproximacaoMinima || ap > OpcoesMapa.AproximacaoMaxima) return null;
                    o = o with { Aproximacao = ap };
                    break;
                case "nomes_vizinhos":
                    if (valor is not JsonValue n || !n.TryGetValue<bool>(out var nv)) return null;
                    o = o with { NomesDosVizinhos = nv };
                    break;
                case "cotas":
                    if (valor is not JsonValue c || !c.TryGetValue<bool>(out var ct)) return null;
                    o = o with { Cotas = ct };
                    break;
                case "quadro":
                    if (valor is not JsonArray lista || LerQuadro(lista) is not { } q) return null;
                    o = o with { Quadro = q };
                    break;
            }
        return o;
    }

    /// <summary>O rótulo da versão criada pelo pedido (curto, sem quebra de linha).</summary>
    public static string RotuloDoPedido(string pedido)
    {
        var t = Regex.Replace(pedido ?? "", @"\s+", " ").Trim();
        if (t.Length == 0) return "ajuste";
        t = char.ToLower(t[0], Br) + t[1..];
        return t.Length <= 40 ? t : t[..39].TrimEnd() + "…";
    }
}
