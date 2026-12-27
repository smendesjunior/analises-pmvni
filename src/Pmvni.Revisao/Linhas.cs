using System.Globalization;
using System.Text.Json.Nodes;
using Pmvni.Composicao.Kit;

namespace Pmvni.Revisao;

/// <summary>O que o usuário revisou numa linha de tabela (ÍNDICES URBANÍSTICOS ou ILUMINAÇÃO E VENTILAÇÃO). O original fica no
/// <see cref="Projeto.Documento"/>, como veio; aqui só a revisão: <see cref="Situacao"/> revisada (null = sem revisão), a
/// <see cref="Justificativa"/> digitada e os textos revisados por caminho (<c>nome</c>, <c>detalhes/0</c>, <c>vaos/1/tipo</c>…).</summary>
public sealed class LinhaRevisao
{
    public string? Situacao { get; set; }
    public string? Justificativa { get; set; }
    /// <summary>Veredito dado à mão (Aceitar, Divergente, Não atende); null = o cálculo decide. Com ele, o recálculo não muda a situação.</summary>
    public Veredito? VereditoManual { get; set; }
    public string? MotivoManual { get; set; }
    public SortedDictionary<string, string> Campos { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Nada revisado nem digitado: a linha sai do projeto.</summary>
    public bool Vazia => Situacao is null && Justificativa is null && VereditoManual is null && MotivoManual is null && Campos.Count == 0;

    /// <summary>Situação ou algum texto revisado (a justificativa sozinha não conta).</summary>
    public bool Revisada => Situacao is not null || VereditoManual is not null || Campos.Count > 0;

    internal LinhaRevisao Clonar() => new()
    {
        Situacao = Situacao,
        Justificativa = Justificativa,
        VereditoManual = VereditoManual,
        MotivoManual = MotivoManual,
        Campos = new SortedDictionary<string, string>(Campos, StringComparer.Ordinal),
    };
}

/// <summary>As linhas das tabelas do relatório que se editam como os itens. Id estável de cada linha: o bloco e a posição no original
/// recebido (<c>indices/02</c>, <c>ambientes/03</c>). O original nunca muda e as linhas não se excluem nem se reordenam, então a posição
/// é estável como o id de um item; o mesmo número sai impresso na linha ("ÍNDICE 02", "AMBIENTE 03"). Um texto se endereça pelo caminho
/// dentro da linha: chave, e índice nas listas (<c>vaos/1/tipo</c>).</summary>
public static class TabelasRevisao
{
    public const string ProtocoloCapa = "capa/01";
    public const string Indices = "indices";
    public const string Ambientes = "ambientes";
    /// <summary>6.1.0: o DIAGRAMA DOS ÍNDICES saiu do relatório. Os blocos dele (as chamadas, a planta e a volumetria) ficam só como
    /// ids retirados: um .rpmvni antigo que os revisou abre normalmente e essas revisões são ignoradas (<see cref="EhIdRetirado"/>).</summary>
    public static IReadOnlyList<string> BlocosRetirados { get; } = new[] { "chamadas", "planta", "volumetria" };

    /// <summary>O id (de linha ou de acréscimo) pertence a um bloco retirado do relatório (o antigo diagrama).</summary>
    public static bool EhIdRetirado(string? id)
    {
        if (id is null) return false;
        var barra = id.IndexOf('/', StringComparison.Ordinal);
        return barra > 0 && BlocosRetirados.Contains(id[..barra]);
    }
    /// <summary>A LOCALIZAÇÃO NA BASE MUNICIPAL (janela do mapa, 28/11/2026): uma linha só (<see cref="MapaDoRelatorio.Linha"/>), com a
    /// situação da identificação e o texto da seção; o mapa refeito fica em <see cref="Projeto.Mapa"/>.</summary>
    public const string Localizacao = "localizacao";
    public const string Edificacoes = "edificacoes";

    public static IReadOnlyList<string> Blocos { get; } = new[] { Indices, Ambientes, "capa", Localizacao, Edificacoes };

    /// <summary>Chaves da linha que não são texto editável (o ícone e a situação, que tem comando próprio).</summary>
    private static readonly HashSet<string> NaoEditaveis = new(StringComparer.Ordinal) { "icone", "situacao" };

    /// <summary>Campo de texto que a tecla F2 edita quando nenhum foi clicado.</summary>
    public static string CampoPadrao(string id) => id == ProtocoloCapa ? "protocolo" : Bloco(id) switch
    {
        Ambientes => "nome",
        Localizacao or Edificacoes => "texto",
        _ => "calculo",
    };

    // ---------- ids ----------

    public static string Id(string bloco, int posicao) =>
        bloco + "/" + posicao.ToString("D2", CultureInfo.InvariantCulture);

    /// <summary>O id tem a forma de linha de tabela (não diz se ela existe; ver <see cref="Existe"/>).</summary>
    public static bool EhLinha(string? id) => id is not null && TentarLer(id, out _, out _);

    public static bool TentarLer(string id, out string bloco, out int posicao)
    {
        bloco = "";
        posicao = 0;
        var barra = id.IndexOf('/', StringComparison.Ordinal);
        if (barra <= 0) return false;
        var b = id[..barra];
        if (!Blocos.Contains(b)) return false;
        var n = id[(barra + 1)..];
        if (n.Length < 2 || !n.All(char.IsAsciiDigit) || !int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var p) || p < 1) return false;
        if (Id(b, p) != id || b == "capa" && id != ProtocoloCapa) return false; // uma só grafia por linha
        if (b == Edificacoes && p != 1) return false;
        bloco = b;
        posicao = p;
        return true;
    }

    private static string? Bloco(string id) => TentarLer(id, out var b, out _) ? b : null;

    /// <summary>A lista de linhas do bloco no documento (null se o relatório não tem a tabela).</summary>
    internal static JsonArray? Lista(JsonObject documento, string bloco) => bloco switch
    {
        Indices => (documento["indices"] as JsonObject)?["linhas"] as JsonArray,
        Ambientes => (documento["iluminacao"] as JsonObject)?["ambientes"] as JsonArray,
        _ => null,
    };

    /// <summary>Capa e localização: um objeto só (posição 01).</summary>
    static JsonObject? Unico(JsonObject documento, string bloco) =>
        bloco switch
        {
            "capa" => documento["capa"] as JsonObject,
            Localizacao => documento["localizacao"] as JsonObject,
            _ => null
        };

    /// <summary>A linha <paramref name="id"/> em <paramref name="documento"/>; null se não existe.</summary>
    internal static JsonObject? Linha(JsonObject documento, string id)
    {
        if (!TentarLer(id, out var bloco, out var posicao)) return null;
        if (bloco is "capa" or Localizacao) return posicao == 1 ? Unico(documento, bloco) : null;
        var lista = Lista(documento, bloco);
        return lista is not null && posicao <= lista.Count ? lista[posicao - 1] as JsonObject : null;
    }

    /// <summary>A linha como veio no original recebido — ou, numa linha que o usuário acrescentou (<see cref="Projeto.Acrescimos"/>),
    /// como foi criada —, já com as partes acrescentadas a ela (as esquadrias novas de um ambiente). É o "original" da revisão:
    /// os caminhos editáveis saem daqui.</summary>
    public static JsonObject? Original(Projeto p, string id)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(id);
        if (id == EdificacoesDoRelatorio.Linha) return EdificacoesDoRelatorio.Original(p);
        var l = Linha(p.Documento, id);
        if (id == ProtocoloCapa && l is not null) return OriginalDaCapa(l);
        if (id == MapaDoRelatorio.Linha && l is not null) return OriginalDaLocalizacao(l, p.Mapa);
        if (p.Acrescimos.Count == 0) return l;
        if (l is null && !p.Acrescimos.TryGetValue(id, out l)) return null;
        var partes = PartesDe(p, id);
        if (partes.Count == 0) return l;
        var c = (JsonObject)l.DeepClone();
        foreach (var (caminho, modelo) in partes) AcrescentarParte(c, caminho, modelo.DeepClone());
        return c;
    }

    // ---------- a capa (docs/esbocos-janela/7-capa.png) ----------

    /// <summary>Os textos de primeiro nível da capa, na ordem da janela (o protocolo existe sempre, mesmo vazio no original).</summary>
    static readonly string[] CamposDaCapa = ["rotulo_data", "data", "processo", "requerente", "protocolo"];
    /// <summary>Os textos de cada quadro da capa, na ordem da janela.</summary>
    static readonly string[] CamposDoQuadro = ["cor", "titulo", "destaque", "apoio"];
    /// <summary>Marca da linha da capa no original montado (chave de instrução: não é texto editável).</summary>
    const string MarcaDaCapa = "_capa";

    /// <summary>As cores dos quadros da capa: as classes que o modelo pinta (<c>.ic.g</c> verde e <c>.ic.y</c> amarelo, relatorio.css).</summary>
    public static IReadOnlyList<(string Codigo, string Nome)> CoresDosQuadros { get; } = [("g", "Verde"), ("y", "Amarelo")];

    /// <summary>O rótulo da data na capa (instrução do modelo: ANÁLISE na primeira, REANÁLISE nas seguintes).</summary>
    public static IReadOnlyList<string> TiposDaCapa { get; } = ["ANÁLISE", "REANÁLISE"];

    /// <summary>A data da capa no formato do kit (27/11/2026).</summary>
    public static string DataDaCapa(DateTime data) => data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>A data da capa lida no formato do kit; null se o texto não é uma data dd/mm/aaaa válida.</summary>
    public static DateTime? LerDataDaCapa(string? texto) =>
        DateTime.TryParseExact(texto?.Trim(), "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>A capa como linha: os textos de primeiro nível presentes (o protocolo sempre), os quatro quadros e os pontos a confirmar.</summary>
    static JsonObject OriginalDaCapa(JsonObject capa)
    {
        static bool Texto(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out _);
        var o = new JsonObject { [MarcaDaCapa] = true };
        foreach (var k in CamposDaCapa)
            if (Texto(capa[k])) o[k] = capa[k]!.DeepClone();
            else if (k == "protocolo") o[k] = "";
        if (capa["quadros"] is JsonArray quadros)
        {
            var lista = new JsonArray();
            foreach (var q in quadros)
            {
                var c = new JsonObject();
                if (q is JsonObject qo)
                    foreach (var k in CamposDoQuadro)
                        if (Texto(qo[k])) c[k] = qo[k]!.DeepClone();
                lista.Add(c);
            }
            o["quadros"] = lista;
        }
        if (Texto(capa["pontos_confirmar"])) o["pontos_confirmar"] = capa["pontos_confirmar"]!.DeepClone();
        return o;
    }

    /// <summary>Marca da linha da localização no original montado: a situação, o texto da seção e os valores da ficha ("Dados do imóvel",
    /// 6.1.0). O mapa e a legenda vêm do QGIS e não se editam como texto.</summary>
    const string MarcaDaLocalizacao = "_localizacao";

    /// <summary>A localização como linha. A ficha (<c>dados</c>) é a efetiva: a do mapa refeito na revisão (<paramref name="mapa"/>), senão
    /// a recebida; cada linha dela entra com o rótulo e o valor, para o valor ser editável em <c>dados/N/valor</c>
    /// (<see cref="MapaDoRelatorio.CampoDoValor"/>). O rótulo não se edita: é a chave da visibilidade da linha.</summary>
    static JsonObject OriginalDaLocalizacao(JsonObject loc, JsonObject? mapa)
    {
        var o = new JsonObject
        {
            [MarcaDaLocalizacao] = true,
            ["situacao"] = loc["situacao"]?.DeepClone(),
            ["texto"] = loc["texto"] is JsonValue v && v.TryGetValue<string>(out var t) ? t : "",
        };
        var dados = new JsonArray();
        foreach (var d in ((mapa is { } m && m["dados"] is JsonArray dm ? dm : loc["dados"] as JsonArray) ?? []))
        {
            var linha = new JsonObject();
            if (d is JsonObject dado)
            {
                if (dado["rotulo"] is JsonValue r && r.TryGetValue<string>(out var rotulo)) linha["rotulo"] = rotulo;
                if (dado["valor"] is JsonValue vv && vv.TryGetValue<string>(out var valor)) linha["valor"] = valor;
                else if (dado["valor"] is JsonValue outro) linha["valor"] = outro.ToString();
            }
            dados.Add(linha);
        }
        o["dados"] = dados;
        return o;
    }

    /// <summary>Os caminhos da localização: o texto da seção e o valor de cada linha da ficha que tem rótulo e valor.</summary>
    static List<string> CaminhosDaLocalizacao(JsonObject linha)
    {
        var lista = new List<string> { "texto" };
        if (linha["dados"] is JsonArray dados)
            for (var i = 0; i < dados.Count; i++)
                if (dados[i] is JsonObject d && d["rotulo"] is JsonValue && d["valor"] is JsonValue) lista.Add(MapaDoRelatorio.CampoDoValor(i));
        return lista;
    }

    /// <summary>Os caminhos da capa, inclusive os textos vazios (a capa tem lugar fixo para cada um).</summary>
    static List<string> CaminhosDaCapa(JsonObject linha)
    {
        var lista = CamposDaCapa.Where(linha.ContainsKey).ToList();
        if (linha["quadros"] is JsonArray quadros)
            for (var i = 0; i < quadros.Count; i++)
                foreach (var k in CamposDoQuadro)
                    if (quadros[i] is JsonObject q && q.ContainsKey(k)) lista.Add("quadros/" + i.ToString(CultureInfo.InvariantCulture) + "/" + k);
        if (linha.ContainsKey("pontos_confirmar")) lista.Add("pontos_confirmar");
        return lista;
    }

    /// <summary>O texto de um campo da capa que o kit e o modelo aceitam; a mensagem da recusa, ou null se aceito.</summary>
    internal static string? RecusaDaCapa(Projeto p, string campo, string texto)
    {
        if (campo.EndsWith("/cor", StringComparison.Ordinal) && !CoresDosQuadros.Any(c => c.Codigo == texto))
            return "A cor do quadro da capa tem de ser verde ou amarelo.";
        if (campo == "data" && LerDataDaCapa(texto) is null)
            return "A data da capa tem de estar no formato dd/mm/aaaa (ex.: 27/11/2026).";
        if (campo == "rotulo_data" && !TiposDaCapa.Contains(texto) && texto != TextoOriginal(p, ProtocoloCapa, campo))
            return "O tipo da capa tem de ser ANÁLISE ou REANÁLISE.";
        return null;
    }

    // ---------- acréscimos (esquadrias e ambientes criados pelo usuário) ----------

    /// <summary>A chave de um acréscimo: o id de uma linha nova (<c>ambientes/07</c>) ou o id da linha mais o caminho da parte nova
    /// (<c>ambientes/01/vaos/1</c>).</summary>
    public static string ChaveDeAcrescimo(string linha, string? caminho) => string.IsNullOrEmpty(caminho) ? linha : linha + "/" + caminho;

    /// <summary>Separa a chave: a linha e o caminho da parte ("" = a linha inteira). False se não tem a forma de chave.</summary>
    public static bool TentarLerAcrescimo(string chave, out string linha, out string caminho)
    {
        linha = caminho = "";
        if (chave is null) return false;
        var primeira = chave.IndexOf('/', StringComparison.Ordinal);
        if (primeira < 0) return false;
        var segunda = chave.IndexOf('/', primeira + 1);
        var id = segunda < 0 ? chave : chave[..segunda];
        if (!TentarLer(id, out var bloco, out _)) return false;
        if (segunda < 0)
        {
            if (bloco != Ambientes) return false;   // só ambientes se acrescentam como linha
            linha = id;
            return true;
        }
        var resto = chave[(segunda + 1)..];
        var partes = resto.Split('/');
        // Só uma lista de primeiro nível com o índice: "vaos/3".
        if (bloco != Ambientes || partes.Length != 2 || partes[0] != "vaos" || !int.TryParse(partes[1], NumberStyles.None, CultureInfo.InvariantCulture, out _)) return false;
        linha = id;
        caminho = resto;
        return true;
    }

    public static bool EhChaveDeAcrescimo(string chave) => TentarLerAcrescimo(chave, out _, out _);

    /// <summary>As partes acrescentadas à linha (caminho → modelo), na ordem do índice.</summary>
    static List<(string Caminho, JsonObject Modelo)> PartesDe(Projeto p, string id)
    {
        var lista = new List<(string, JsonObject)>();
        if (p.Acrescimos.Count == 0) return lista;
        var prefixo = id + "/";
        foreach (var (chave, modelo) in p.Acrescimos)
            if (chave.StartsWith(prefixo, StringComparison.Ordinal)) lista.Add((chave[prefixo.Length..], modelo));
        lista.Sort((a, b) => IndiceFinal(a.Item1).CompareTo(IndiceFinal(b.Item1)));
        return lista;
    }

    static int IndiceFinal(string caminho) =>
        int.TryParse(caminho[(caminho.LastIndexOf('/') + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : int.MaxValue;

    /// <summary>Põe a parte no fim da lista do caminho ("vaos/3" → a lista "vaos", criada se a linha não a tem).</summary>
    static void AcrescentarParte(JsonObject linha, string caminho, JsonNode modelo)
    {
        var lista = caminho[..caminho.LastIndexOf('/')];
        if (linha[lista] is not JsonArray a) linha[lista] = a = new JsonArray();
        a.Add(modelo);
    }

    /// <summary>A linha ou a parte foi criada pelo usuário (não veio no relatório recebido).</summary>
    public static bool Acrescentado(Projeto p, string linha, string? caminho = null) => p.Acrescimos.ContainsKey(ChaveDeAcrescimo(linha, caminho));

    /// <summary>A linha tem alguma parte acrescentada, ou é ela mesma um acréscimo.</summary>
    public static bool TemAcrescimo(Projeto p, string linha) =>
        p.Acrescimos.Count > 0 && (p.Acrescimos.ContainsKey(linha) || p.Acrescimos.Keys.Any(k => k.StartsWith(linha + "/", StringComparison.Ordinal)));

    /// <summary>O id do próximo ambiente da tabela de iluminação (o seguinte ao último, com os acrescentados); null se o relatório não
    /// tem a tabela.</summary>
    public static string? ProximoAmbiente(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (Lista(p.Documento, Ambientes) is not { } lista) return null;
        var n = lista.Count + 1;
        while (p.Acrescimos.ContainsKey(Id(Ambientes, n))) n++;
        return Id(Ambientes, n);
    }

    /// <summary>Quantos vãos (esquadrias) o ambiente tem agora, com os acrescentados.</summary>
    public static int Vaos(Projeto p, string ambiente) => (Original(p, ambiente)?["vaos"] as JsonArray)?.Count ?? 0;

    public static bool Existe(Projeto p, string? id) => id is not null && Original(p, id) is not null;

    /// <summary>Todas as linhas editáveis do relatório, na ordem em que saem (índices, depois ambientes).</summary>
    public static IReadOnlyList<string> Ids(Projeto p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var ids = new List<string>();
        foreach (var bloco in Blocos)
            if (bloco == Edificacoes)
            {
                if (EdificacoesDoRelatorio.Presente(p)) ids.Add(EdificacoesDoRelatorio.Linha);
            }
            else if (Unico(p.Documento, bloco) is not null) ids.Add(Id(bloco, 1));
            else if (Lista(p.Documento, bloco) is { } lista)
            {
                for (var i = 0; i < lista.Count; i++)
                    if (lista[i] is JsonObject) ids.Add(Id(bloco, i + 1));
                // As linhas acrescentadas pelo usuário vêm depois das recebidas, na sequência.
                for (var n = lista.Count + 1; p.Acrescimos.ContainsKey(Id(bloco, n)); n++) ids.Add(Id(bloco, n));
            }
        return ids;
    }

    // ---------- textos ----------

    /// <summary>Os caminhos dos textos editáveis da linha original, na ordem em que aparecem no dados.json: todo texto não vazio, menos o
    /// ícone, a situação e as chaves de instrução (<c>_…</c>). Números, verdadeiro/falso e listas vazias ficam de fora.</summary>
    public static IReadOnlyList<string> Caminhos(JsonObject linha)
    {
        ArgumentNullException.ThrowIfNull(linha);
        if (linha[MarcaDaCapa] is not null) return CaminhosDaCapa(linha);
        if (linha[MarcaDaLocalizacao] is not null) return CaminhosDaLocalizacao(linha);
        if (linha[EdificacoesDoRelatorio.Marca] is not null) return EdificacoesDoRelatorio.Caminhos(linha);
        var lista = new List<string>();
        foreach (var (chave, valor) in linha)
        {
            if (NaoEditaveis.Contains(chave) || chave.StartsWith('_')) continue;
            Juntar(valor, chave, lista);
        }
        return lista;
    }

    private static void Juntar(JsonNode? no, string caminho, List<string> lista)
    {
        switch (no)
        {
            case JsonValue v when v.TryGetValue<string>(out var s):
                if (s.Trim().Length > 0) lista.Add(caminho);
                break;
            case JsonArray a:
                for (var i = 0; i < a.Count; i++) Juntar(a[i], caminho + "/" + i.ToString(CultureInfo.InvariantCulture), lista);
                break;
            case JsonObject o:
                foreach (var (chave, valor) in o)
                    if (!chave.StartsWith('_')) Juntar(valor, caminho + "/" + chave, lista);
                break;
        }
    }

    /// <summary>O nó no caminho (chaves e índices separados por "/"); null se não existe.</summary>
    internal static JsonNode? No(JsonNode? raiz, string caminho)
    {
        var no = raiz;
        foreach (var parte in caminho.Split('/'))
        {
            no = no switch
            {
                JsonObject o => o[parte],
                JsonArray a when int.TryParse(parte, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < a.Count => a[i],
                _ => null,
            };
            if (no is null) return null;
        }
        return no;
    }

    /// <summary>Troca o texto no caminho (que já existe e é texto); false se não existe.</summary>
    internal static bool Trocar(JsonObject linha, string caminho, string texto)
    {
        var barra = caminho.LastIndexOf('/');
        var pai = barra < 0 ? linha : No(linha, caminho[..barra]);
        var ultima = barra < 0 ? caminho : caminho[(barra + 1)..];
        switch (pai)
        {
            case JsonObject o when o[ultima] is JsonValue:
                o[ultima] = texto;
                return true;
            case JsonArray a when int.TryParse(ultima, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < a.Count && a[i] is JsonValue:
                a[i] = texto;
                return true;
            default:
                return false;
        }
    }

    public static string? TextoOriginal(Projeto p, string id, string caminho) =>
        Original(p, id) is { } l && No(l, caminho) is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>O texto como sai no relatório: o revisado, senão o original; null se o caminho não é texto da linha.</summary>
    public static string? TextoEfetivo(Projeto p, string id, string caminho)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.Linhas.TryGetValue(id, out var r) && r.Campos.TryGetValue(caminho, out var revisado)) return revisado;
        if (id == MapaDoRelatorio.Linha && MapaDoRelatorio.ValorDeEdificacao(p, caminho) is { } calculado) return calculado;
        return TextoOriginal(p, id, caminho);
    }

    public static bool Editavel(Projeto p, string id, string caminho) =>
        Original(p, id) is { } l && Caminhos(l).Contains(caminho);

    // ---------- situação ----------

    public static string? SituacaoOriginal(Projeto p, string id)
    {
        var linha = Original(p, id);
        var situacao = (linha?["apresentacao"] as JsonObject)?["situacao"] ?? linha?["situacao"];
        return situacao is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    }

    public static string? SituacaoEfetiva(Projeto p, string id) =>
        p.Linhas.TryGetValue(id, out var r) && r.Situacao is not null ? r.Situacao : SituacaoOriginal(p, id);

    /// <summary>A situação que o veredito manual da linha dá (Aceitar → CONTA_CONFERE, Divergente → DIVERGENCIA, Não atende → NAO_ATENDE);
    /// null sem veredito manual. Vale para índices e ambientes, que usam as mesmas situações de linha.</summary>
    public static string? SituacaoDoVeredito(Projeto p, string linha) =>
        p.Linhas.TryGetValue(linha, out var r) && r.VereditoManual is { } v ? SituacaoDe(v) : null;

    /// <summary>A "Rever com a IA" da tabela só pode mudar a situação de linhas sem veredito manual.</summary>
    public static bool SituacaoLivreParaIa(Projeto p, string linha) => !VereditoEhManual(p, linha);

    /// <summary>A linha tem veredito dado à mão (o recálculo não mexe na situação dela).</summary>
    public static bool VereditoEhManual(Projeto p, string linha) => p.Linhas.TryGetValue(linha, out var r) && r.VereditoManual is not null;

    internal static string? SituacaoDe(Veredito v) => v switch
    {
        Veredito.Aceitar => "CONTA_CONFERE",
        Veredito.Divergente => "DIVERGENCIA",
        Veredito.NaoAtende => "NAO_ATENDE",
        _ => null,
    };

    public static string? Justificativa(Projeto p, string id) => p.Linhas.TryGetValue(id, out var r) ? r.Justificativa : null;

    /// <summary>A linha difere do relatório recebido: situação ou texto revisado, ou algo acrescentado a ela.</summary>
    public static bool Revisada(Projeto p, string id) => p.Linhas.TryGetValue(id, out var r) && r.Revisada || TemAcrescimo(p, id)
        || id == MapaDoRelatorio.Linha && p.Mapa is not null; // a localização com o mapa refeito na janela do mapa

    /// <summary>Situação mudada sem justificativa (erro da conferência final, como nos itens).</summary>

    /// <summary>As situações das linhas são as do kit para tabelas (<see cref="Situacoes.SitIndice"/>), impressas com os mesmos textos
    /// das situações de item: ATENDE, NÃO ATENDE, FALTA COMPROVAR, INFORMAÇÕES DIVERGENTES. Converte a de item (a da faixa) na de linha.</summary>
    public static string? SituacaoDeLinha(string codigoDeItem) => codigoDeItem switch
    {
        "ATENDE" or "CONTA_CONFERE" => "CONTA_CONFERE",
        "NAO_ATENDE" => "NAO_ATENDE",
        "NAO_COMPROVADO" or "PENDENTE" => "PENDENTE",
        "DIVERGENCIA_INTERNA" or "DIVERGENCIA" => "DIVERGENCIA",
        "DECISAO_DO_ANALISTA" => "DECISAO_DO_ANALISTA",
        _ => null,
    };

    /// <summary>O inverso de <see cref="SituacaoDeLinha"/>: a situação de item com o mesmo texto impresso.</summary>
    public static string? SituacaoDeItem(string? codigoDeLinha) => codigoDeLinha switch
    {
        "CONTA_CONFERE" => "ATENDE",
        "NAO_ATENDE" => "NAO_ATENDE",
        "PENDENTE" => "NAO_COMPROVADO",
        "DIVERGENCIA" => "DIVERGENCIA_INTERNA",
        "DECISAO_DO_ANALISTA" => "DECISAO_DO_ANALISTA",
        _ => null,
    };

    // ---------- nomes para a tela ----------

    /// <summary><c>ÍNDICE 02</c> ou <c>AMBIENTE 03</c> (como a tabela imprime).</summary>
    public static string Rotulo(string id) =>
        TentarLer(id, out var bloco, out var n) ? bloco switch
        {
            Indices => "ÍNDICE " + n.ToString("D2", CultureInfo.InvariantCulture),
            Ambientes => "AMBIENTE " + n.ToString("D2", CultureInfo.InvariantCulture),
            "capa" => "CAPA",
            Localizacao => "LOCALIZAÇÃO",
            Edificacoes => "EDIFICAÇÕES EXISTENTES",
            _ => id,
        } : id;

    /// <summary><c>Índice 02 (Taxa de ocupação (TO))</c>: o rótulo com o nome atual da linha, para listas e mensagens.</summary>
    public static string Descricao(Projeto p, string id)
    {
        var nome = TextoEfetivo(p, id, "nome");
        var r = Rotulo(id);
        r = r[..1] + r[1..].ToLower(CultureInfo.GetCultureInfo("pt-BR"));
        return string.IsNullOrWhiteSpace(nome) ? r : r + " (" + nome + ")";
    }

    /// <summary>O nome de um texto da linha, como a tela mostra: "Cálculo / descrição", "Vão 2 — medidas", "Detalhe 1"…</summary>
    public static string NomeDoCampo(string caminho)
    {
        var p = caminho.Split('/');
        string? numero = p.Length > 1 && int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var indice) && indice < int.MaxValue
            ? (indice + 1).ToString(CultureInfo.InvariantCulture) : null;
        return p[0] switch
        {
            "nome" when p.Length == 1 => "Nome",
            "descricao" when p.Length == 1 => "Descrição",
            "calculo" when p.Length == 1 => "Cálculo / descrição",
            "projeto" when p.Length == 1 => "No projeto",
            "limite" when p.Length == 1 => "Limite",
            "texto" when p.Length == 1 => "Texto da situação",
            "protocolo" when p.Length == 1 => "Protocolo",
            "rotulo_data" when p.Length == 1 => "Tipo",
            "data" when p.Length == 1 => "Data",
            "processo" when p.Length == 1 => "Processo",
            "requerente" when p.Length == 1 => "Requerente",
            "pontos_confirmar" when p.Length == 1 => "Pontos a confirmar",
            "dados" when p.Length == 3 && numero is not null && p[2] == "valor" => "Dado " + numero + " da ficha do imóvel",
            "linhas" when p.Length == 3 && numero is not null => "Linha " + numero + " — " + p[2] switch
            {
                "inscricao" => "inscrição do bloco",
                "cadastro" => "cadastro da inscrição",
                "area_unidade" => "área da unidade",
                "projecao" => "projeção no lote",
                _ => p[2],
            },
            "total" => "Descrição do total",
            "total_area_unidades" => "Área total das unidades",
            "total_projecao" => "Projeção total no lote",
            "bci" when p.Length == 3 && numero is not null => "Edificação no BCI — dado " + numero,
            "quadros" when p.Length == 3 && numero is not null => "Quadro " + numero + " — " + p[2] switch
            {
                "cor" => "cor",
                "titulo" => "título",
                "destaque" => "destaque",
                "apoio" => "apoio",
                _ => p[2],
            },
            "situacao_titulo" when p.Length == 1 => "Título da situação",
            "detalhes" when p.Length == 2 && numero is not null => "Detalhe " + numero,
            "textos" when p.Length == 2 && numero is not null => "Texto da situação " + numero,
            "minimo" when p.Length == 3 && numero is not null && p[2] == "texto" => "Mínimo exigido " + numero,
            "vaos" when p.Length == 2 && numero is not null => "Vão " + numero,
            "vaos" when p.Length == 3 && numero is not null => "Vão " + numero + " — " + p[2] switch
            {
                "codigo" => "código",
                "medidas" => "medidas",
                "tipo" => "tipo",
                "area" => "área",
                "sem_area" => "aviso sem área",
                _ => p[2],
            },
            "resultado" when p.Length == 2 => p[1] switch
            {
                "total" => "Vão total",
                "conta" => "Conta do vão total",
                "comparacao" => "Comparação do vão total",
                _ => "Vão total — " + p[1],
            },
            _ => caminho,
        };
    }

    // ---------- dados.json efetivo ----------

    /// <summary>Põe as revisões das linhas em <paramref name="documento"/> (uma cópia do documento do projeto): situação e textos
    /// revisados no lugar dos originais, sem mudar a ordem das chaves. Sem revisões, o documento não muda.</summary>
    internal static void Aplicar(Projeto p, JsonObject documento)
    {
        // Primeiro o que o usuário acrescentou (linhas novas no fim da lista; partes novas no fim da lista da linha): as revisões
        // de uma linha acrescentada se aplicam sobre ela.
        if (p.Acrescimos.Count > 0)
        {
            foreach (var id in Ids(p))
            {
                if (p.Acrescimos.TryGetValue(id, out var nova) && TentarLer(id, out var bloco, out _)) Lista(documento, bloco)?.Add(nova.DeepClone());
                if (Linha(documento, id) is not { } destino) continue;
                foreach (var (caminho, modelo) in PartesDe(p, id)) AcrescentarParte(destino, caminho, modelo.DeepClone());
            }
        }
        foreach (var (id, r) in p.Linhas)
        {
            if (Linha(documento, id) is not { } linha) continue;
            // A capa: um texto de primeiro nível que o original não tem (o protocolo) entra vazio para receber o revisado.
            if (id == ProtocoloCapa || id == MapaDoRelatorio.Linha)
                foreach (var caminho in r.Campos.Keys)
                    if (!caminho.Contains('/') && linha[caminho] is null) linha[caminho] = "";
            if (r.Situacao is not null && linha.ContainsKey("situacao"))
            {
                if (linha["apresentacao"] is JsonObject apresentacao)
                {
                    apresentacao["situacao"] = r.Situacao;
                    apresentacao["nota"] = r.Justificativa ?? "";
                    if (documento["ocorrencias_vaos"] is JsonArray ocorrencias)
                    {
                        var nomes = (linha["ambientes_incluidos"] as JsonArray)?.Select(n => n?.ToString()).ToHashSet()
                            ?? new HashSet<string?> { linha["nome"]?.ToString() };
                        foreach (var o in ocorrencias.OfType<JsonObject>().Where(o => nomes.Contains(o["ambiente"]?.ToString()) && o["nota"] is not null))
                        {
                            if (documento["deficits_vaos"] is JsonArray resumo)
                                for (var i = 0; i < resumo.Count; i++)
                                    if (resumo[i]?.ToString() == o["nota"]?.ToString())
                                        resumo[i] = o["ambiente"] + " — " + ConferenciaRevisao.TextoSituacao(r.Situacao) + ". " + r.Justificativa;
                            o.Remove("nota");
                            o["decisao_do_analista"] = r.Justificativa;
                        }
                    }
                }
                else linha["situacao"] = r.Situacao;
            }
            foreach (var (caminho, texto) in r.Campos)
            {
                // Os valores da ficha da localização entram em MapaDoRelatorio.Aplicar, sobre a ficha efetiva (a do mapa refeito).
                if (id == MapaDoRelatorio.Linha && MapaDoRelatorio.IndiceDoValor(caminho) is not null) continue;
                Trocar(linha, caminho, texto);
            }
        }
    }
}

/// <summary>Os comandos de revisão (<see cref="DefinirSituacao"/>, <see cref="DefinirJustificativa"/>, <see cref="DefinirCampo"/>,
/// <see cref="RestaurarCampo"/>, <see cref="RestaurarItemOriginal"/>) quando o alvo é uma linha de tabela (<see cref="TabelasRevisao"/>).
/// Formatos de <c>Antes</c>/<c>Depois</c>, os mesmos dos itens: situação = código efetivo; justificativa = texto ou null; campo =
/// <c>{texto}</c> com o texto efetivo; restaurar a linha = <c>{situacao, campos{caminho: revisado}}</c> com só o que está revisado.</summary>
internal static class MotorLinhas
{
    /// <summary>O tipo do registro de um acréscimo ou da remoção dele. <c>Antes</c>/<c>Depois</c>: null (não existe) ou
    /// <c>{modelo, revisao?{situacao, justificativa, veredito, motivo, campos}}</c> (o que foi criado e, na remoção, o que estava revisado nele).</summary>
    public const string TipoAcrescimo = "Acrescimo";

    public static Efeito? Calcular(Projeto p, Comando c)
    {
        switch (c)
        {
            case AcrescentarVao v: return CalcularVao(p, v);
            case AcrescentarAmbiente am: return CalcularAmbiente(p, am);
            case RemoverAcrescimo rm: return CalcularRemocao(p, rm);
            case TrocarMapa m: return MapaDoRelatorio.Calcular(p, m);
        }
        var original = TabelasRevisao.Original(p, c.Item) ?? throw new ComandoRecusadoException("A linha não existe na tabela do relatório.");
        if (c.Item == TabelasRevisao.ProtocoloCapa && c is not (DefinirCampo or RestaurarCampo or RestaurarItemOriginal))
            throw new ComandoRecusadoException("A capa não tem situação: só os textos dela podem ser alterados.");
        if (c.Item == EdificacoesDoRelatorio.Linha && c is not (DefinirCampo or RestaurarCampo or RestaurarItemOriginal))
            throw new ComandoRecusadoException("Em Edificações existentes, edite os dados da tabela ou o texto que a substitui.");
        if (c.Item == MapaDoRelatorio.Linha && c is not (DefinirSituacao or DefinirCampo or RestaurarCampo or RestaurarItemOriginal or DefinirJustificativa))
            throw new ComandoRecusadoException("Na localização mudam a situação da identificação, o texto da seção e o mapa.");
        p.Linhas.TryGetValue(c.Item, out var r);
        return c switch
        {
            DefinirSituacao d => CalcularSituacao(p, d),
            DefinirVeredito d => CalcularVeredito(p, d, r),
            LimparVeredito d => CalcularLimpar(d, r),
            DefinirJustificativa d => CalcularJustificativa(r, d),
            DefinirCampo d => CalcularCampo(p, original, d),
            RestaurarCampo d => CalcularRestaurarCampo(p, r, d),
            Excluir or Restaurar => throw new ComandoRecusadoException("As linhas das tabelas não podem ser excluídas: edite os textos ou a situação."),
            RestaurarItemOriginal => CalcularRestaurarLinha(c.Item, r),
            _ => throw new ComandoRecusadoException("Comando desconhecido: " + c.GetType().Name),
        };
    }

    public static void Definir(Projeto p, string tipo, string id, string? campo, JsonNode? valor)
    {
        if (tipo == TipoAcrescimo) { DefinirAcrescimo(p, id, campo, valor); return; }
        if (tipo == nameof(TrocarMapa)) { MapaDoRelatorio.Definir(p, valor); return; }
        if (TabelasRevisao.Original(p, id) is null) throw new InvalidOperationException("O registro cita uma linha de tabela que não existe: " + id);
        if (!p.Linhas.TryGetValue(id, out var r)) r = new LinhaRevisao();
        switch (tipo)
        {
            case nameof(DefinirSituacao):
                var sit = valor?.GetValue<string>();
                r.Situacao = sit is null || sit == TabelasRevisao.SituacaoOriginal(p, id) ? null : sit;
                break;
            case nameof(DefinirJustificativa):
                r.Justificativa = valor?.GetValue<string>();
                break;
            case nameof(DefinirVeredito):
                var ver = valor?["veredito"]?.GetValue<string>();
                r.VereditoManual = ver is null ? null : Enum.Parse<Veredito>(ver);
                r.MotivoManual = valor?["motivo"]?.GetValue<string>();
                r.Situacao = valor?["situacao"]?.GetValue<string>();
                break;
            case nameof(DefinirCampo):
            case nameof(RestaurarCampo):
                DefinirTexto(p, id, r, campo ?? throw new InvalidOperationException("O registro de campo não diz qual campo."), valor?["texto"]?.GetValue<string>());
                break;
            case nameof(RestaurarItemOriginal):
                r.Situacao = valor?["situacao"]?.GetValue<string>();
                r.VereditoManual = valor?["veredito"]?.GetValue<string>() is { } vr ? Enum.Parse<Veredito>(vr) : null;
                r.MotivoManual = valor?["motivo"]?.GetValue<string>();
                r.Campos.Clear();
                if (valor?["campos"] is JsonObject revisados)
                    foreach (var (caminho, texto) in revisados) DefinirTexto(p, id, r, caminho, texto?.GetValue<string>());
                break;
            default:
                throw new InvalidOperationException("Tipo de registro desconhecido para linha de tabela: " + tipo);
        }
        if (r.Vazia) p.Linhas.Remove(id);
        else p.Linhas[id] = r;
    }

    // ---------- acréscimos ----------

    private static string Limpo(string? t, string nome)
    {
        var s = TextoEditado.Normalizar(t ?? "");
        return s.Length > 0 ? s : throw new ComandoRecusadoException(nome + ": o texto não pode ficar vazio.");
    }

    private static Efeito CalcularVao(Projeto p, AcrescentarVao v)
    {
        if (!TabelasRevisao.TentarLer(v.Item, out var bloco, out _) || bloco != TabelasRevisao.Ambientes || TabelasRevisao.Original(p, v.Item) is null)
            throw new ComandoRecusadoException("A esquadria só pode ser acrescentada a um ambiente da tabela de iluminação e ventilação.");
        var modelo = new JsonObject
        {
            ["codigo"] = Limpo(v.Codigo, "Código da esquadria"),
            ["medidas"] = Limpo(v.Medidas, "Medidas da esquadria"),
            ["tipo"] = Limpo(v.Tipo, "Tipo da esquadria"),
            ["area"] = Limpo(v.Area, "Área da esquadria"),
            ["sem_area"] = "",
        };
        var caminho = "vaos/" + TabelasRevisao.Vaos(p, v.Item).ToString(CultureInfo.InvariantCulture);
        return new Efeito(TipoAcrescimo, v.Item, caminho, null, new JsonObject { ["modelo"] = modelo });
    }

    private static Efeito CalcularAmbiente(Projeto p, AcrescentarAmbiente a)
    {
        if (TabelasRevisao.ProximoAmbiente(p) is not { } proximo) throw new ComandoRecusadoException("O relatório não tem a tabela de iluminação e ventilação: não há onde pôr o ambiente.");
        if (a.Item != proximo) throw new ComandoRecusadoException("O ambiente novo tem de ser o " + TabelasRevisao.Rotulo(proximo) + ".");
        if (a.Piso <= 0) throw new ComandoRecusadoException("A área do piso tem de ser maior que zero.");
        if (a.Divisor <= 0) throw new ComandoRecusadoException("O divisor do mínimo tem de ser maior que zero.");
        var nome = Limpo(a.Nome, "Nome do ambiente");
        var detalhes = new JsonArray { "piso " + Esquadrias.TextoDoNumero(a.Piso) + " m²" };
        if (TextoEditado.Normalizar(a.Pavimento ?? "") is { Length: > 0 } pav) detalhes.Add(pav);
        var modelo = new JsonObject
        {
            ["icone"] = IconeDoAmbiente(nome),
            ["nome"] = nome,
            ["detalhes"] = detalhes,
            ["situacao"] = "PENDENTE",
            ["vaos"] = new JsonArray(),
            ["minimo"] = new JsonArray { new JsonObject { ["texto"] = Esquadrias.TextoDaContaDoMinimo(a.Piso, a.Divisor), ["destaque"] = true } },
            ["situacao_titulo"] = "Conferência por ambiente",
            ["textos"] = new JsonArray { "Ambiente acrescentado na revisão." },
            ["resultado"] = new JsonObject { ["total"] = "—", ["conta"] = "Sem esquadrias.", ["comparacao"] = "Acrescente as janelas e as portas." },
        };
        return new Efeito(TipoAcrescimo, a.Item, null, null, new JsonObject { ["modelo"] = modelo });
    }

    /// <summary>O ícone do kit pelo nome do ambiente (o mesmo vocabulário das linhas recebidas).</summary>
    private static string IconeDoAmbiente(string nome)
    {
        var n = new string(nome.Normalize(System.Text.NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        if (n.Contains("banh") || n.Contains("wc") || n.Contains("lavabo") || n.Contains("sanit")) return "wc";
        if (n.Contains("cozinha") || n.Contains("servico") || n.Contains("lavand") || n.Contains("copa")) return "wash";
        if (n.Contains("quarto") || n.Contains("dormit") || n.Contains("suite")) return "bed";
        return "sun";
    }

    /// <summary>Só o último acréscimo de uma lista se remove (os índices dos outros não mudam). O que estava revisado nele vai no
    /// registro, para o Desfazer devolver.</summary>
    private static Efeito CalcularRemocao(Projeto p, RemoverAcrescimo r)
    {
        var chave = TabelasRevisao.ChaveDeAcrescimo(r.Item, r.Campo);
        if (!p.Acrescimos.TryGetValue(chave, out var modelo)) throw new ComandoRecusadoException("Só o que você acrescentou pode ser removido.");
        p.Linhas.TryGetValue(r.Item, out var rev);
        var revisao = new JsonObject();
        if (string.IsNullOrEmpty(r.Campo))
        {
            var ambiente = TabelasRevisao.TentarLer(r.Item, out var blocoDoItem, out _) && blocoDoItem == TabelasRevisao.Ambientes;
            var proximaDoBloco = ambiente ? TabelasRevisao.ProximoAmbiente(p) : null;
            if (proximaDoBloco is not { } proxima || !TabelasRevisao.TentarLer(proxima, out var b, out var n) || r.Item != TabelasRevisao.Id(b, n - 1))
                throw new ComandoRecusadoException("Remova antes os ambientes acrescentados depois deste.");
            if (ambiente && TabelasRevisao.Vaos(p, r.Item) > 0)
                throw new ComandoRecusadoException("Remova antes as esquadrias deste ambiente.");
            if (rev is not null)
            {
                revisao["situacao"] = rev.Situacao;
                revisao["justificativa"] = rev.Justificativa;
                if (rev.VereditoManual is { } veredito)
                {
                    revisao["veredito"] = veredito.ToString();
                    revisao["motivo"] = rev.MotivoManual;
                }
                var campos = new JsonObject();
                foreach (var (caminho, texto) in rev.Campos) campos[caminho] = texto;
                revisao["campos"] = campos;
            }
        }
        else
        {
            if (r.Campo != "vaos/" + (TabelasRevisao.Vaos(p, r.Item) - 1).ToString(CultureInfo.InvariantCulture))
                throw new ComandoRecusadoException("Remova antes as esquadrias acrescentadas depois desta.");
            var campos = new JsonObject();
            if (rev is not null)
                foreach (var (caminho, texto) in rev.Campos)
                    if (caminho.StartsWith(r.Campo + "/", StringComparison.Ordinal)) campos[caminho] = texto;
            if (campos.Count > 0) revisao["campos"] = campos;
        }
        var antes = new JsonObject { ["modelo"] = modelo.DeepClone() };
        if (revisao.Count > 0) antes["revisao"] = revisao;
        return new Efeito(TipoAcrescimo, r.Item, string.IsNullOrEmpty(r.Campo) ? null : r.Campo, antes, null);
    }

    private static void DefinirAcrescimo(Projeto p, string id, string? campo, JsonNode? valor)
    {
        var chave = TabelasRevisao.ChaveDeAcrescimo(id, campo);
        if (!TabelasRevisao.EhChaveDeAcrescimo(chave)) throw new InvalidOperationException("O registro cita um acréscimo inválido: " + chave);
        p.Linhas.TryGetValue(id, out var r);
        if (valor is null)
        {
            p.Acrescimos.Remove(chave);
            if (campo is null) p.Linhas.Remove(id);
            else if (r is not null)
            {
                foreach (var caminho in r.Campos.Keys.Where(k => k.StartsWith(campo + "/", StringComparison.Ordinal)).ToList()) r.Campos.Remove(caminho);
                if (r.Vazia) p.Linhas.Remove(id);
            }
            return;
        }
        p.Acrescimos[chave] = (valor["modelo"] as JsonObject ?? throw new InvalidOperationException("O registro do acréscimo não tem o modelo.")).DeepClone().AsObject();
        if (valor["revisao"] is not JsonObject revisao) return;
        r ??= new LinhaRevisao();
        if (campo is null)
        {
            r.Situacao = revisao["situacao"]?.GetValue<string>();
            r.Justificativa = revisao["justificativa"]?.GetValue<string>();
            r.VereditoManual = revisao["veredito"]?.GetValue<string>() is { } v ? Enum.Parse<Veredito>(v) : null;
            r.MotivoManual = revisao["motivo"]?.GetValue<string>();
        }
        if (revisao["campos"] is JsonObject revisados)
            foreach (var (caminho, texto) in revisados)
                if (texto is not null) r.Campos[caminho] = texto.GetValue<string>();
        if (!r.Vazia) p.Linhas[id] = r;
    }

    private static void DefinirTexto(Projeto p, string id, LinhaRevisao r, string caminho, string? texto)
    {
        if (texto is null || texto == TabelasRevisao.TextoOriginal(p, id, caminho)) r.Campos.Remove(caminho);
        else r.Campos[caminho] = texto;
    }

    /// <summary>Motivo guardado quando o analista só escolheu a situação no menu (o motivo escrito é opcional nesse caminho).</summary>
    public const string MotivoAutomatico = "Situação escolhida à mão";

    private static Efeito? CalcularSituacao(Projeto p, DefinirSituacao d)
    {
        if (d.Item == MapaDoRelatorio.Linha ? !MapaDoRelatorio.SituacaoValida(d.Situacao) : !Situacoes.SitIndice.Contains(d.Situacao))
            throw new ComandoRecusadoException(d.Item == MapaDoRelatorio.Linha
                ? "Situação inválida para a localização: " + d.Situacao + " (Confirmado ou A confirmar)."
                : "Situação inválida para a linha da tabela: " + d.Situacao + ".");
        var atual = TabelasRevisao.SituacaoEfetiva(p, d.Item);
        p.Linhas.TryGetValue(d.Item, out var r);
        if (d.DaMao && TabelasRevisao.TentarLer(d.Item, out var bloco, out _) && bloco is TabelasRevisao.Indices or TabelasRevisao.Ambientes)
        {
            // Situação escolhida à mão (menu da etiqueta): vira veredito manual, no mesmo efeito (um Desfazer), sem exigir motivo.
            Veredito? v = d.Situacao switch
            {
                "CONTA_CONFERE" => Veredito.Aceitar,
                "DIVERGENCIA" => Veredito.Divergente,
                "NAO_ATENDE" => Veredito.NaoAtende,
                _ => null,
            };
            if (v is null && r?.VereditoManual is null) goto simples;   // PENDENTE/DECISAO sem manual anterior: regras de sempre
            if (atual == d.Situacao && r?.VereditoManual == v) return null;
            var motivo = v is null ? null : r?.VereditoManual == v && !string.IsNullOrWhiteSpace(r.MotivoManual) ? r.MotivoManual : MotivoAutomatico;
            var guardada = d.Situacao == TabelasRevisao.SituacaoOriginal(p, d.Item) ? null : d.Situacao;
            return new Efeito(nameof(DefinirVeredito), d.Item, null,
                EstadoDoVeredito(r?.VereditoManual, r?.MotivoManual, r?.Situacao), EstadoDoVeredito(v, motivo, guardada));
        }
    simples:
        if (atual == d.Situacao) return null;
        return new Efeito(nameof(DefinirSituacao), d.Item, null, atual is null ? null : JsonValue.Create(atual), JsonValue.Create(d.Situacao));
    }

    private static JsonObject EstadoDoVeredito(Veredito? v, string? motivo, string? situacao) =>
        new() { ["veredito"] = v?.ToString(), ["motivo"] = motivo, ["situacao"] = situacao };

    private static Efeito? CalcularVeredito(Projeto p, DefinirVeredito d, LinhaRevisao? r)
    {
        if (!TabelasRevisao.TentarLer(d.Item, out var bloco, out _) || bloco is not (TabelasRevisao.Indices or TabelasRevisao.Ambientes))
            throw new ComandoRecusadoException("Só os índices e os ambientes têm veredito.");
        if (d.Veredito == Veredito.Automatico) throw new InvalidOperationException("O veredito automático é calculado como lote.");
        var motivo = TextoEditado.Normalizar(d.Motivo ?? "");
        if (motivo.Length == 0) throw new ComandoRecusadoException("Escreva o motivo da decisão manual.");
        var situacao = TabelasRevisao.SituacaoDe(d.Veredito) ?? throw new ComandoRecusadoException("Veredito manual inválido.");
        // Igual à situação original: sem revisão de situação (o veredito fica registrado do mesmo jeito).
        var guardada = situacao == TabelasRevisao.SituacaoOriginal(p, d.Item) ? null : situacao;
        if (r?.VereditoManual == d.Veredito && r.MotivoManual == motivo && r.Situacao == guardada) return null;
        return new Efeito(nameof(DefinirVeredito), d.Item, null,
            EstadoDoVeredito(r?.VereditoManual, r?.MotivoManual, r?.Situacao), EstadoDoVeredito(d.Veredito, motivo, guardada));
    }

    private static Efeito? CalcularLimpar(LimparVeredito d, LinhaRevisao? r)
    {
        if (r?.VereditoManual is null) return null;
        return new Efeito(nameof(DefinirVeredito), d.Item, null, EstadoDoVeredito(r.VereditoManual, r.MotivoManual, r.Situacao), EstadoDoVeredito(null, null, null));
    }

    /// <summary>O Automático: limpa o veredito manual (a situação volta à original) e refaz a situação pelo cálculo da linha, tudo num lote.</summary>
    internal static Lote LoteAutomatico(Projeto p, DefinirVeredito d)
    {
        if (!TabelasRevisao.TentarLer(d.Item, out var bloco, out _) || bloco is not (TabelasRevisao.Indices or TabelasRevisao.Ambientes))
            throw new ComandoRecusadoException("Só os índices e os ambientes têm veredito.");
        var comandos = new List<Comando> { new LimparVeredito(d.Item) };
        var depois = p.Clonar();
        if (Calcular(depois, comandos[0]) is { } ef) Definir(depois, ef.Tipo, ef.Item, ef.Campo, ef.Depois);
        if (bloco == TabelasRevisao.Indices) comandos.AddRange(RecalculoLinha.Reavaliar(depois, d.Item));
        else comandos.AddRange(Esquadrias.Recalcular(depois, d.Item, [], "").Comandos);
        return new Lote(d.Item, comandos, "Veredito: automático");
    }

    private static Efeito? CalcularJustificativa(LinhaRevisao? r, DefinirJustificativa d)
    {
        var novo = d.Texto is null ? null : TextoEditado.Normalizar(d.Texto);
        if (novo is { Length: 0 }) novo = null;
        var atual = r?.Justificativa;
        if (atual is { Length: 0 }) atual = null;
        if (novo == atual) return null;
        return new Efeito(nameof(DefinirJustificativa), d.Item, null, JsonValue.Create(r?.Justificativa), JsonValue.Create(novo));
    }

    private static Efeito? CalcularCampo(Projeto p, JsonObject original, DefinirCampo d)
    {
        if (!TabelasRevisao.Caminhos(original).Contains(d.Campo))
            throw new ComandoRecusadoException("Este texto da tabela não pode ser editado (" + d.Campo + ").");
        var texto = TextoEditado.Normalizar(d.Texto ?? "");
        // Nos quadros da capa, apagar o apoio é uma revisão. Restaurar o original é um comando separado.
        var apoioDaCapa = d.Item == TabelasRevisao.ProtocoloCapa && d.Campo.EndsWith("/apoio", StringComparison.Ordinal);
        var voltarAoQuadro = d.Item == EdificacoesDoRelatorio.Linha && d.Campo == "texto";
        if (texto.Length == 0 && !apoioDaCapa && !voltarAoQuadro)
            throw new ComandoRecusadoException(TabelasRevisao.NomeDoCampo(d.Campo) + ": o texto não pode ficar vazio.");
        if (d.Item == TabelasRevisao.ProtocoloCapa && TabelasRevisao.RecusaDaCapa(p, d.Campo, texto) is { } recusa) throw new ComandoRecusadoException(recusa);
        var antes = TabelasRevisao.TextoEfetivo(p, d.Item, d.Campo);
        if (antes == texto) return null;
        // Desfazer deve voltar a acompanhar o quadro, sem transformar o valor calculado em edição manual da ficha.
        if (d.Item == MapaDoRelatorio.Linha && MapaDoRelatorio.ValorDeEdificacao(p, d.Campo) is not null
            && (!p.Linhas.TryGetValue(d.Item, out var ficha) || !ficha.Campos.ContainsKey(d.Campo)))
            antes = TabelasRevisao.TextoOriginal(p, d.Item, d.Campo);
        return new Efeito(nameof(DefinirCampo), d.Item, d.Campo, new JsonObject { ["texto"] = antes }, new JsonObject { ["texto"] = texto });
    }

    private static Efeito? CalcularRestaurarCampo(Projeto p, LinhaRevisao? r, RestaurarCampo d)
    {
        if (r is null || !r.Campos.TryGetValue(d.Campo, out var revisado)) return null;
        return new Efeito(nameof(RestaurarCampo), d.Item, d.Campo,
            new JsonObject { ["texto"] = revisado }, new JsonObject { ["texto"] = TabelasRevisao.TextoOriginal(p, d.Item, d.Campo) });
    }

    private static Efeito? CalcularRestaurarLinha(string id, LinhaRevisao? r)
    {
        if (r is null || !r.Revisada) return null;
        var campos = new JsonObject();
        foreach (var (caminho, texto) in r.Campos) campos[caminho] = texto;
        var antes = new JsonObject { ["situacao"] = r.Situacao, ["campos"] = campos, ["veredito"] = r.VereditoManual?.ToString(), ["motivo"] = r.MotivoManual };
        var depois = new JsonObject { ["situacao"] = null, ["campos"] = new JsonObject(), ["veredito"] = null, ["motivo"] = null };
        return new Efeito(nameof(RestaurarItemOriginal), id, null, antes, depois);
    }
}
