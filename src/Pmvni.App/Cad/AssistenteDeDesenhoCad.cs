using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.App.Cad;

// Assistente de IA do CAD (2026-12-11): o que se pede à IA em cada uma das quatro funções e a leitura conferida do que ela devolve.
// (AssistenteCad.cs é a consulta ao ChatGPT Terra do módulo original, cad.terra; este arquivo é das funções novas.) A chamada à IA é
// sempre IaCad.PerguntarAsync, feita por MainWindow.CadIaAssistente.cs; aqui não há rede nem estado.
//   5. Enviar apontamento ao relatório ou ao despacho: a redação da exigência a partir dos dados do apontamento.
//   6. Perguntar ao desenho: resposta curta com as entidades usadas, ou o pedido de uma medição ao app.
//   7. Resumo das alterações entre revisões: texto corrido por região, com os itens citados.
//   8. Comando por frase: o plano em JSON (as operações são conferidas em PlanoCad).

/// <summary>A exigência redigida pela IA, já conferida; <see cref="Aviso"/> diz se ela citou valores que não estão no apontamento.</summary>
internal sealed record RedacaoCad(string Titulo, string Verificacao, string Exigencia, string? Aviso);

/// <summary>Um passo da conversa de "Perguntar ao desenho": a resposta final (com as entidades citadas) ou o pedido de uma medição.</summary>
internal sealed record PassoDaPerguntaCad(string? Resposta, IReadOnlyList<string> Entidades, string? Ferramenta, JsonObject? Args);

/// <summary>O resumo das alterações entre revisões redigido pela IA: o panorama e os grupos <c>{regiao, texto, itens}</c>.</summary>
internal sealed record ResumoDeRevisoesCad(string Resumo, JsonArray Grupos, string? Aviso);

internal static class AssistenteDeDesenhoCad
{
    /// <summary>Quantas medições a IA pode pedir ao app numa pergunta (o limite de passos do ciclo de ferramentas).</summary>
    internal const int MaxMedicoes = 4;

    // ---------- 5. redação do apontamento ----------

    internal static string InstrucoesDaRedacao(bool despacho) =>
        "Você redige apontamentos de análise de projetos de edificação para um analista da Prefeitura. " +
        "A partir do apontamento de conferência do desenho em `apontamento` (o valor medido no desenho e o valor declarado ou exigido), redija em linguagem técnica formal, impessoal e curta: " +
        "`titulo` (até 90 caracteres, sem ponto final: o assunto do apontamento); " +
        "`verificacao` (1 a 3 frases: o que foi conferido, onde, e o resultado, citando o valor medido e o de referência com a unidade); " +
        "`exigencia` (1 ou 2 frases: o que o requerente deve corrigir, compatibilizar ou comprovar, começando por verbo no infinitivo). " +
        "Use somente os valores de `apontamento`, com vírgula decimal, sem arredondar além do que está nos dados. " +
        "Não cite lei, artigo, norma, prazo nem valor que não esteja nos dados; não mencione IA, o aplicativo nem identificadores de entidades. " +
        "Se `apontamento.situacao` for `review`, peça a comprovação ou o esclarecimento, sem afirmar irregularidade. " +
        (despacho ? "A `exigencia` vai para um despacho de correção dirigido ao requerente: ela sozinha deve dizer o que diverge e o que fazer. " : "") +
        "Responda com o objeto JSON {\"titulo\": \"…\", \"verificacao\": \"…\", \"exigencia\": \"…\"}.";

    /// <summary>A redação da IA, ou null se a resposta não traz a exigência. Os valores citados são conferidos contra o contexto enviado.</summary>
    internal static RedacaoCad? LerRedacao(string resposta, string contextoJson)
    {
        var o = IaCad.LerJson(resposta, x => GeometriaDaIaCad.Texto(x["exigencia"]) is not null);
        if (o is null) return null;
        var titulo = GeometriaDaIaCad.Limpo(GeometriaDaIaCad.Texto(o["titulo"]) ?? "", 160).TrimEnd('.', ' ');
        var verificacao = GeometriaDaIaCad.Limpo(GeometriaDaIaCad.Texto(o["verificacao"]) ?? "", 2000);
        var exigencia = GeometriaDaIaCad.Limpo(GeometriaDaIaCad.Texto(o["exigencia"])!, 2000);
        var estranhos = NumerosEstranhos(titulo + " " + verificacao + " " + exigencia, contextoJson);
        return new(titulo, verificacao, exigencia,
            estranhos.Count == 0 ? null : "A IA citou valores que não estão no apontamento (" + string.Join("; ", estranhos) + "): confira antes de enviar.");
    }

    // ---------- 6. perguntar ao desenho ----------

    internal static string InstrucoesDaPergunta(int medicoesRestantes) =>
        "Você responde a perguntas de um analista de projetos sobre um desenho CAD, usando só o resumo calculado pelo aplicativo em `desenho` e os resultados em `medicoes`. " +
        "Respeite o layout e o escopo de `desenho`. Se for somente a seleção, não extrapole para todo o desenho. Cite apenas IDs desse escopo. " +
        "Não trate um recorte de lista como uma contagem total. Não use os números da pergunta ou do histórico como medição. " +
        "Todo número da resposta tem de estar nesses dados: não some, não converta e não estime por conta própria. " +
        "Se faltar uma medida, peça-a ao aplicativo em vez de responder, com {\"ferramenta\": \"nome\", \"args\": {…}}. Ferramentas: " +
        "area {ids: [id, …]} (área de contornos fechados e a soma); comprimento {ids: [id, …]} (comprimento ou perímetro e a soma); " +
        "distancia {a, b} (menor distância entre duas entidades, pelo id, ou pontos [x, y]); " +
        "contar {tipo, camada, texto} ou contar {bloco} (quantidade por tipo de entidade, camada, trecho de texto ou nome de bloco; os filtros são opcionais e aceitam * e ? como curingas); " +
        "textos {padrao, camada} (lista os textos e as cotas que contêm o trecho); entidades {ids: [id, …]} (dados de até 30 entidades); camada {nome} (totais de uma camada). " +
        (medicoesRestantes > 0
            ? $"Você ainda pode pedir {medicoesRestantes} medição(ões), uma por vez. "
            : "Você não pode mais pedir medições: responda agora com o que há e diga o que não foi possível determinar. ") +
        "Quando puder responder: {\"resposta\": \"1 a 4 frases, com os valores e as unidades\", \"entidades\": [ids das entidades usadas na resposta]}. " +
        "No Model, comprimentos e áreas estão nas unidades do desenho (`unidade`, `metrosPorUnidade`); os campos terminados em M e M2 já estão em metros e metros quadrados. " +
        "Na folha, as coordenadas estão no espaço do papel. Não deduza dimensões reais pela unidade do Model ou pela escala de uma janela. " +
        "Se os dados não permitem responder, diga isso e o que o analista pode selecionar ou conferir. `historico` traz as perguntas anteriores desta conversa.";

    /// <summary>O passo devolvido pela IA: a resposta final ou o pedido de uma medição; null se a resposta não é nenhum dos dois.</summary>
    internal static PassoDaPerguntaCad? LerPasso(string resposta)
    {
        var o = IaCad.LerJson(resposta, x => GeometriaDaIaCad.Texto(x["resposta"]) is not null || GeometriaDaIaCad.Texto(x["ferramenta"]) is not null);
        if (o is null) return null;
        if (GeometriaDaIaCad.Texto(o["resposta"]) is not { } texto)
            return new(null, [], GeometriaDaIaCad.Texto(o["ferramenta"]), o["args"] as JsonObject);
        var entidades = (o["entidades"] as JsonArray)?.Select(GeometriaDaIaCad.Texto).Where(s => s is not null).Select(s => s!)
            .Distinct(StringComparer.Ordinal).Take(60).ToArray() ?? [];
        return new(texto.Length > 3000 ? texto[..2999] + "…" : texto, entidades, null, null);
    }

    // ---------- 7. resumo das alterações entre revisões ----------

    internal const string InstrucoesDoResumo =
        "Você resume, para um analista de projetos, as alterações entre duas revisões de um desenho CAD, a partir da lista já calculada pelo aplicativo em `alteracoes` " +
        "(grupos por região do desenho; cada item tem o número `n` e a descrição). " +
        "Escreva texto corrido, formal e curto: `resumo` (1 a 3 frases com o panorama: quantas alterações e onde se concentram) e, em `grupos`, para cada região dos dados, " +
        "`regiao` (o mesmo nome dos dados), `texto` (1 ou 2 frases dizendo o que foi acrescentado, removido ou deslocado e que cotas ou textos mudaram, com os valores dos dados) " +
        "e `itens` (os números `n` dos itens citados nesse texto). " +
        "Não invente alterações nem valores, não junte regiões diferentes e não avalie se a mudança está correta. " +
        "Responda com o objeto JSON {\"resumo\": \"…\", \"grupos\": [{\"regiao\": \"…\", \"texto\": \"…\", \"itens\": [1, 2]}]}.";

    /// <summary>O resumo da IA, ou null se a resposta não o traz. Os grupos saem só com região, texto e números de item (a página
    /// confere os números contra os itens que ela mesma enviou).</summary>
    internal static ResumoDeRevisoesCad? LerResumo(string resposta, string contextoJson)
    {
        var o = IaCad.LerJson(resposta, x => GeometriaDaIaCad.Texto(x["resumo"]) is not null);
        if (o is null) return null;
        var resumo = GeometriaDaIaCad.Limpo(GeometriaDaIaCad.Texto(o["resumo"])!, 1500);
        var grupos = new JsonArray();
        var tudo = new List<string> { resumo };
        foreach (var no in (o["grupos"] as JsonArray ?? new JsonArray()).Take(40))
        {
            if (no is not JsonObject g || GeometriaDaIaCad.Texto(g["regiao"]) is not { } regiao) continue;
            var texto = GeometriaDaIaCad.Limpo(GeometriaDaIaCad.Texto(g["texto"]) ?? "", 800);
            var itens = new JsonArray();
            foreach (var n in (g["itens"] as JsonArray ?? new JsonArray()).Take(200))
            {
                if (n is JsonValue v && v.TryGetValue<int>(out var numero)) itens.Add((JsonNode)numero);
                else if (GeometriaDaIaCad.Texto(n) is { } escrito && int.TryParse(escrito, NumberStyles.None, CultureInfo.InvariantCulture, out var lido)) itens.Add((JsonNode)lido);
            }
            if (texto.Length == 0 && itens.Count == 0) continue;
            grupos.Add((JsonNode)new JsonObject { ["regiao"] = GeometriaDaIaCad.Limpo(regiao, 120), ["texto"] = texto, ["itens"] = itens });
            tudo.Add(texto);
        }
        var estranhos = NumerosEstranhos(string.Join(" ", tudo), contextoJson);
        return new(resumo, grupos,
            estranhos.Count == 0 ? null : "A IA citou valores que não estão na comparação (" + string.Join("; ", estranhos) + "): confira nos itens.");
    }

    // ---------- 8. comando por frase ----------

    internal static readonly string InstrucoesDoPlano =
        "Você transforma o pedido de um analista (`frase`) num PLANO de edição de um desenho CAD 2D. O plano é só uma proposta: o aplicativo o confere e o analista decide se aplica. " +
        "Use apenas estas operações (campo `op`): " +
        "linha {pontos: [[x, y], [x, y]]}; " +
        "polilinha {pontos: [[x, y], …], fechada: true ou false} (retângulos e polígonos são polilinhas fechadas; não repita o primeiro ponto no fim); " +
        "cota {tipo: \"alinhada\" ou \"linear\", pontos: [[x1, y1], [x2, y2], [x, y por onde passa a linha de cota]]}; " +
        "texto {ponto: [x, y], texto: \"…\", altura: número opcional}; " +
        "mover {ids: [id, …], dx, dy} e copiar {ids: [id, …], dx, dy} (só entidades com podeMover); " +
        "girar {ids: [id, …], centro: [x, y], angulo} (em graus, positivo no sentido anti-horário; só entidades com podeGirar); " +
        "excluir {ids: [id, …]} (só entidades com podeExcluir); " +
        "editarTexto {id, texto} (só entidades com podeEditarTexto; numa cota, <> é o valor medido). " +
        "Coordenadas e distâncias nas unidades do desenho: converta os metros do pedido dividindo por `desenho.metrosPorUnidade` (se for 1 ou nulo, não converta). " +
        "+x é para a direita e +y é para cima. \"Aqui\" é o ponto `aqui`; sem ele, use o centro de `vista` para o que for criado. " +
        "Só altere entidades de `desenho.selecionadas`, pelos ids de lá: \"isto\", \"a seleção\" e \"o selecionado\" referem-se a elas. " +
        "Não invente entidades nem medidas que o pedido não deu; se o pedido for ambíguo ou impossível com essas operações, devolva `operacoes` vazia e diga em `explicacao` o que falta. " +
        $"No máximo {PlanoCad.MaxOperacoes} operações. " +
        "Responda com o objeto JSON {\"explicacao\": \"uma frase dizendo o que o plano faz\", \"operacoes\": [{\"op\": \"…\"}]}.";

    /// <summary>As operações propostas (ainda por conferir em <see cref="PlanoCad.Validar"/>) e a explicação; null se a resposta não
    /// traz a lista de operações.</summary>
    internal static (JsonArray Operacoes, string Explicacao)? LerPlano(string resposta)
    {
        var o = IaCad.LerJson(resposta, x => x["operacoes"] is JsonArray);
        if (o?["operacoes"] is not JsonArray operacoes) return null;
        return (operacoes, GeometriaDaIaCad.Limpo(GeometriaDaIaCad.Texto(o["explicacao"]) ?? "", 600));
    }

    // ---------- os números da resposta vêm do cálculo ----------

    // Um número isolado no texto: «12,5», «1.234,56», «3,50 m», «0.15». Fica de fora o que é parte de um código (#1A2F, P-12, A3).
    static readonly Regex NumeroNoTexto = new(
        @"(?<![\p{L}\d#_/.,])(?<![\p{L}\d]-)(\d{1,3}(?:\.\d{3})+(?:,\d+)?|\d+(?:[.,]\d+)?)(?!(?!(?:cm|mm|km|m)(?![\p{L}\d]))[\p{L}\d])(?![.,]\d)",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    static readonly Regex ComMilhar = new(@"^\d{1,3}(?:\.\d{3})+(?:,\d+)?$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Os valores citados em <paramref name="texto"/> que não aparecem em nenhuma das <paramref name="fontes"/> (o contexto
    /// enviado à IA e os resultados das medições, em JSON ou texto), na precisão em que foram escritos. Inteiros até 10 não contam
    /// (enumerações). Serve para avisar o analista: a resposta continua na tela, com a lista do que conferir. No máximo 6 valores.</summary>
    internal static IReadOnlyList<string> NumerosEstranhos(string texto, params string[] fontes)
    {
        var conhecidos = new List<double>();
        foreach (var fonte in fontes)
        {
            JsonNode? no = null;
            try { no = JsonNode.Parse(fonte); }
            catch (JsonException) { }
            if (no is null) ColetarDoTexto(fonte, conhecidos);
            else Coletar(no, conhecidos);
        }
        var estranhos = new List<string>();
        try
        {
            foreach (Match achado in NumeroNoTexto.Matches(texto))
            {
                var leituras = Leituras(achado.Value);
                if (leituras.All(l => l.Casas == 0 && l.Valor <= 10)) continue;
                if (leituras.Any(l => conhecidos.Any(k => Math.Abs(Math.Abs(k) - l.Valor) <= Math.Pow(10, -l.Casas) + 1e-9 * Math.Max(1, Math.Abs(k))))) continue;
                if (!estranhos.Contains(achado.Value)) estranhos.Add(achado.Value);
                if (estranhos.Count == 6) break;
            }
        }
        catch (RegexMatchTimeoutException) { }
        return estranhos;
    }

    /// <summary>As leituras possíveis de um número escrito: «1.234» pode ser mil duzentos e trinta e quatro ou 1,234.</summary>
    static List<(double Valor, int Casas)> Leituras(string escrito)
    {
        var saida = new List<(double Valor, int Casas)>();
        void Somar(string s)
        {
            int ponto = s.IndexOf('.');
            if (double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v))
                saida.Add((v, ponto < 0 ? 0 : s.Length - ponto - 1));
        }
        if (ComMilhar.IsMatch(escrito)) Somar(escrito.Replace(".", "", StringComparison.Ordinal).Replace(',', '.'));
        if (escrito.Count(c => c is '.' or ',') <= 1) Somar(escrito.Replace(',', '.'));
        return saida;
    }

    static void ColetarDoTexto(string texto, List<double> saida)
    {
        try
        {
            foreach (Match achado in NumeroNoTexto.Matches(texto))
                foreach (var (valor, _) in Leituras(achado.Value)) saida.Add(valor);
        }
        catch (RegexMatchTimeoutException) { }
    }

    static void Coletar(JsonNode? no, List<double> saida)
    {
        switch (no)
        {
            case JsonObject objeto:
                foreach (var par in objeto) Coletar(par.Value, saida);
                break;
            case JsonArray lista:
                foreach (var item in lista) Coletar(item, saida);
                break;
            case JsonValue valor:
                if (valor.TryGetValue<double>(out var numero)) saida.Add(numero);
                else if (valor.TryGetValue<string>(out var escrito) && escrito is not null) ColetarDoTexto(escrito, saida);
                break;
        }
    }
}
