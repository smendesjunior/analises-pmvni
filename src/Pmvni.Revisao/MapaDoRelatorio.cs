using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>Troca o mapa da LOCALIZAÇÃO NA BASE MUNICIPAL (janela do mapa, 28/11/2026, docs/esbocos-janela/10-mapa.png) pelo que o QGIS
/// gerou de novo: <c>{imagem, legenda, dados, opcoes?, fonte?}</c> (a imagem já entre os assets do pacote). <see cref="Item"/> é
/// <see cref="MapaDoRelatorio.Linha"/>. <see cref="Mapa"/> null volta ao mapa recebido.</summary>
public sealed record TrocarMapa(string Item, JsonObject? Mapa) : Comando(Item)
{
    /// <summary>Na validação da janela, manter as posições dos valores já revisados e dos campos ainda em edição.</summary>
    public IReadOnlyList<string>? CamposDaJanela { get; init; }
}

/// <summary>A camada de revisão do mapa da localização. O <see cref="Projeto.Documento"/> nunca muda: o mapa novo fica em
/// <see cref="Projeto.Mapa"/> (null = o recebido) e entra só no dados.json efetivo, com as linhas da ficha que o usuário tirou do relatório
/// (visibilidade do campo <c>dados/&lt;rótulo&gt;</c> da linha <see cref="Linha"/>). A situação da identificação e o texto da seção são a
/// revisão de sempre da linha <see cref="Linha"/>.</summary>
public static class MapaDoRelatorio
{
    public const string Linha = "localizacao/01";
    // Guarda apenas as notas documentais. As incidências espaciais são recalculadas a cada desenho.
    const string NotasDoMapa = "_observacoes_mapa_analise";

    public static IReadOnlyList<string> ObservacoesDaAnalise(JsonObject loc)
    {
        var linhas = (loc["obs_mapa"] as JsonObject)?["linhas"] as JsonArray;
        if (linhas is null) return (loc[NotasDoMapa] as JsonArray ?? []).OfType<JsonValue>()
            .Select(v => v.ToString()).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        return linhas.OfType<JsonObject>()
            .Select(l => (Texto: l["texto"]?.ToString()?.Trim().TrimEnd('.', ';', ' ') ?? "", Fonte: l["fonte"]?.ToString()?.Trim().TrimEnd('.', ';', ' ') ?? ""))
            .Where(l => l.Texto.Length > 0)
            .Select(l => l.Fonte.Length > 0 ? $"{l.Texto} ({l.Fonte})." : l.Texto + ".")
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static void GuardarObservacoes(JsonObject loc)
    {
        if (loc["obs_mapa"] is not JsonObject) return;
        var notas = ObservacoesDaAnalise(loc);
        if (notas.Count > 0) loc[NotasDoMapa] = new JsonArray(notas.Select(t => (JsonNode)t).ToArray());
    }

    public static bool NotaGerada(JsonObject linha) =>
        Regex.IsMatch(Rotulo(linha), @"^Observação do mapa [0-9]+$", RegexOptions.CultureInvariant);

    const string PrefixoDado = "dados/";
    static readonly Regex NomeAsset = new(@"^assets/[0-9a-f]{64}\.png$", RegexOptions.CultureInvariant);

    /// <summary>As situações da identificação do lote, na ordem do menu da janela: as do kit (<c>SIT_LOCAL</c>). O modelo do relatório
    /// não tem "divergente" para a localização: o menu mostra a opção desligada com <see cref="MotivoSemDivergente"/>.</summary>
    public static IReadOnlyList<(string Codigo, string Nome)> Situacoes { get; } = [("CONFIRMADO", "Confirmado"), ("A_CONFIRMAR", "A confirmar")];

    /// <summary>Por que "Divergente" fica desligado no menu da situação da identificação.</summary>
    public const string MotivoSemDivergente = "O relatório só aceita Confirmado ou A confirmar. Use A confirmar e explique a divergência no texto.";

    /// <summary>O campo de visibilidade de uma linha da ficha (pelo rótulo: segue a linha quando o mapa é refeito).</summary>
    public static string CampoDoDado(string rotulo) => PrefixoDado + rotulo;

    /// <summary>O campo editável do valor da linha <paramref name="indice"/> da ficha ("Dados do imóvel", 6.1.0): <c>dados/N/valor</c>.
    /// Pela posição, porque o rótulo pode trazer "/" ("Lote / quadra") e não serve de caminho.</summary>
    public static string CampoDoValor(int indice) => PrefixoDado + indice.ToString(CultureInfo.InvariantCulture) + "/valor";

    /// <summary>A posição na ficha de um campo <c>dados/N/valor</c>; null se o campo não é um valor da ficha.</summary>
    public static int? IndiceDoValor(string? campo)
    {
        const string sufixo = "/valor";
        if (campo is null || campo.Length <= PrefixoDado.Length + sufixo.Length
            || !campo.StartsWith(PrefixoDado, StringComparison.Ordinal) || !campo.EndsWith(sufixo, StringComparison.Ordinal)) return null;
        var meio = campo.AsSpan(PrefixoDado.Length, campo.Length - PrefixoDado.Length - sufixo.Length);
        return !meio.ContainsAnyExceptInRange('0', '9') && int.TryParse(meio, NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : null;
    }

    // A janela consulta cada campo várias vezes. Leia a linha sem clonar toda a ficha a cada consulta.
    static JsonObject? LinhaDoValor(Projeto p, string campo) =>
        IndiceDoValor(campo) is { } i && Efetivo(p, "dados") is JsonArray dados && i < dados.Count ? dados[i] as JsonObject : null;

    /// <summary>O rótulo da linha da ficha a que o campo <c>dados/N/valor</c> pertence (a chave da visibilidade); null fora da ficha.</summary>
    public static string? RotuloDoValor(Projeto p, string campo) =>
        LinhaDoValor(p, campo) is { } linha ? Rotulo(linha) : null;

    /// <summary>O grupo da ficha ("Identificação", "Zona e condicionantes"…) da linha do campo <c>dados/N/valor</c>; "" sem grupo.</summary>
    public static string GrupoDoValor(Projeto p, string campo) =>
        LinhaDoValor(p, campo)?["grupo"] is JsonValue v && v.TryGetValue<string>(out var g) ? g : "";

    static JsonObject? Recebida(Projeto p) => p.Documento["localizacao"] as JsonObject;

    /// <summary>O relatório tem a seção de localização (com o mapa).</summary>
    public static bool Existe(Projeto p) => Recebida(p) is not null;

    static JsonNode? Efetivo(Projeto p, string chave) => p.Mapa is { } m && m.ContainsKey(chave) ? m[chave] : Recebida(p)?[chave];

    /// <summary>A imagem do mapa que sai no relatório (<c>assets/…</c>).</summary>
    public static string? Imagem(Projeto p) => Efetivo(p, "imagem") is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>A legenda que sai no relatório (cópia).</summary>
    public static JsonArray Legenda(Projeto p) => Efetivo(p, "legenda")?.DeepClone() as JsonArray ?? [];

    /// <summary>Todas as linhas da ficha (cópia), inclusive as tiradas do relatório.</summary>
    public static JsonArray Dados(Projeto p) => Efetivo(p, "dados")?.DeepClone() as JsonArray ?? [];

    /// <summary>A fonte que sai no relatório.</summary>
    public static string? Fonte(Projeto p) => Efetivo(p, "fonte") is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>As escolhas com que o mapa atual foi gerado na janela (quadro, aproximação…); null = o mapa recebido.</summary>
    public static JsonObject? Opcoes(Projeto p) => p.Mapa?["opcoes"] as JsonObject;

    /// <summary>Os rótulos das linhas da ficha tiradas do relatório.</summary>
    public static IReadOnlySet<string> Ocultos(Projeto p) =>
        TextosRevisados.CamposOcultos(p).Where(c => c.Alvo == Linha && c.Campo.StartsWith(PrefixoDado, StringComparison.Ordinal))
            .Select(c => c.Campo[PrefixoDado.Length..]).ToHashSet(StringComparer.Ordinal);

    /// <summary>O valor de <see cref="TrocarMapa.Mapa"/>. <paramref name="indicacao"/> (2026-11-29) é o terreno indicado à mão no seletor do
    /// mapa (veja <see cref="Indicacao"/>).</summary>
    public static JsonObject Novo(string imagem, JsonNode legenda, JsonNode dados, JsonObject? opcoes, string? fonte, JsonObject? indicacao = null)
    {
        var m = new JsonObject { ["imagem"] = imagem, ["legenda"] = legenda.DeepClone(), ["dados"] = dados.DeepClone() };
        if (opcoes is not null) m["opcoes"] = opcoes.DeepClone();
        if (!string.IsNullOrWhiteSpace(fonte)) m["fonte"] = fonte;
        if (indicacao is not null) m["indicacao"] = indicacao.DeepClone();
        return m;
    }

    /// <summary>A chave, em <c>localizacao</c> do dados.json efetivo, do terreno indicado pelo analista no seletor do mapa (2026-11-29): a
    /// próxima análise ou reanálise lê dali qual é o lote (feição ou região), em vez de repetir a consulta que não o identificou.</summary>
    public const string ChaveIndicacao = "terreno_indicado";

    /// <summary>A origem gravada na indicação manual (<c>origem</c>).</summary>
    public const string OrigemIndicacao = "INDICACAO_MANUAL_ANALISTA";

    /// <summary>O terreno indicado à mão no seletor do mapa (2026-11-29): <c>{origem, modo: LOTE | REGIAO, feicao?, inscricao?, area_m2,
    /// poligono_utm?, crs, data}</c> do mapa refeito na revisão; sem mapa refeito, o que o relatório recebido já trazia (de uma revisão
    /// anterior); null = o lote é o da consulta automática.</summary>
    public static JsonObject? Indicacao(Projeto p) =>
        (p.Mapa is { } m ? m["indicacao"] : Recebida(p)?[ChaveIndicacao]) is JsonObject o && o["origem"]?.ToString() == OrigemIndicacao
            ? (JsonObject)o.DeepClone() : null;

    /// <summary>A ficha do mapa novo: as linhas da base e, depois, as do relatório cujo rótulo a base não tem (as que vieram das peças:
    /// matrícula, endereço do processo…). Uma linha da base com o mesmo rótulo substitui a antiga. Não muda as listas recebidas.</summary>
    public static JsonArray Mesclar(JsonArray novos, JsonArray? anteriores)
    {
        var r = (JsonArray)novos.DeepClone();
        var rotulos = novos.Select(Rotulo).ToHashSet(StringComparer.Ordinal);
        foreach (var linha in (anteriores ?? []).OfType<JsonObject>())
            if (!NotaGerada(linha) && !rotulos.Contains(Rotulo(linha))) r.Add(linha.DeepClone());
        return r;
    }

    /// <summary>A fonte do mapa novo: a do relatório com as camadas da base no fim (como a importação), sem repetir.</summary>
    public static string FonteCom(string? anterior, string daBase)
    {
        var a = anterior ?? "";
        return a.Contains(daBase, StringComparison.Ordinal) ? a : (a + " " + daBase).Trim();
    }

    static string Rotulo(JsonNode? d) => d is JsonObject o && o["rotulo"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    /// <summary>"Restaurar original" da janela: o mapa recebido, a situação e o texto originais e as linhas da ficha de volta, num Lote.</summary>
    public static Lote Restaurar(Projeto p)
    {
        var comandos = new List<Comando> { new TrocarMapa(Linha, null), new RestaurarItemOriginal(Linha) };
        foreach (var rotulo in Ocultos(p)) comandos.Add(new DefinirVisibilidadeDoCampo(Linha, CampoDoDado(rotulo), true));
        return new Lote(Linha, comandos, "Localização restaurada ao original");
    }

    // ---------- motor ----------

    internal static Efeito? Calcular(Projeto p, TrocarMapa c)
    {
        if (c.Item != Linha || !Existe(p)) throw new ComandoRecusadoException("O relatório não tem a seção de localização para receber o mapa.");
        if (c.Mapa is { } m)
        {
            if (m["imagem"] is not JsonValue vi || !vi.TryGetValue<string>(out var imagem) || !NomeAsset.IsMatch(imagem))
                throw new ComandoRecusadoException("O mapa novo não é uma imagem do pacote.");
            if (m["legenda"] is not JsonArray legenda || legenda.Any(i => i is not JsonObject))
                throw new ComandoRecusadoException("A legenda do mapa novo é inválida.");
            if (m["dados"] is not JsonArray dados || dados.Count < 3 || dados.Any(d => d is not JsonObject o || Rotulo(o).Length == 0 || o["valor"] is not JsonValue))
                throw new ComandoRecusadoException("A ficha do mapa novo precisa de ao menos 3 dados com rótulo e valor.");
            if (m.ContainsKey("opcoes") && m["opcoes"] is not JsonObject || m.ContainsKey("fonte") && m["fonte"] is not JsonValue)
                throw new ComandoRecusadoException("As escolhas do mapa novo são inválidas.");
            if (m.ContainsKey("indicacao") && (m["indicacao"] is not JsonObject ind || ind["origem"]?.ToString() != OrigemIndicacao
                || ind["modo"]?.ToString() is not ("LOTE" or "REGIAO")))
                throw new ComandoRecusadoException("A indicação do terreno no mapa é inválida.");
        }
        var novo = c.Mapa?.DeepClone().AsObject();
        if (c.CamposDaJanela is { } campos && novo?["dados"] is JsonArray ficha)
            PreservarPosicoes(p, ficha, campos);
        return JsonNode.DeepEquals(p.Mapa, novo) ? null
            : new Efeito(nameof(TrocarMapa), Linha, null, p.Mapa?.DeepClone(), novo);
    }

    // As correções usam dados/N/valor. Se o QGIS acrescentar linhas antes da área, por exemplo,
    // o valor corrigido deve continuar na área. Só reordenamos as linhas que têm edição.
    static void PreservarPosicoes(Projeto p, JsonArray ficha, IReadOnlyList<string> pendentes)
    {
        var campos = p.Linhas.TryGetValue(Linha, out var revisao) ? pendentes.Concat(revisao.Campos.Keys) : pendentes;
        var posicoes = campos.Select(IndiceDoValor).OfType<int>().Distinct().Order();
        var reservadas = new List<(int Posicao, JsonObject Dado)>();
        foreach (var i in posicoes)
        {
            var original = LinhaDoValor(p, CampoDoValor(i));
            var rotulo = Rotulo(original);
            var candidatas = ficha.OfType<JsonObject>().Where(d => Rotulo(d) == rotulo).ToList();
            if (candidatas.Count > 1)
                candidatas.RemoveAll(d => !JsonNode.DeepEquals(d["valor"], original?["valor"]));
            if (i >= ficha.Count + reservadas.Count || candidatas.Count != 1)
                throw new ComandoRecusadoException($"A nova ficha não permite identificar o campo editado «{rotulo}». Confira a edição antes de atualizar o mapa.");
            ficha.Remove(candidatas[0]);
            reservadas.Add((i, candidatas[0]));
        }
        foreach (var (i, dado) in reservadas) ficha.Insert(i, dado);
    }

    internal static void Definir(Projeto p, JsonNode? valor) => p.Mapa = valor?.DeepClone().AsObject();

    /// <summary>Atualiza as edificações da base sem substituir o BCI registrado pela análise.</summary>
    public static void AplicarEdificacoes(JsonObject loc, JsonObject? quadro)
    {
        var bci = (loc["edificacoes"] as JsonObject)?["bci"]?.DeepClone();
        if (quadro is null && bci is null)
        {
            loc.Remove("edificacoes");
            return;
        }
        var atualizado = quadro?.DeepClone().AsObject() ?? new JsonObject();
        atualizado["bci"] = bci;
        loc["edificacoes"] = atualizado;
    }

    /// <summary>Põe o mapa revisado e tira as linhas ocultas no documento efetivo; "No relatório" desligado tira a seção.</summary>
    internal static void Aplicar(Projeto p, JsonObject documento)
    {
        if (documento["localizacao"] is not JsonObject loc) return;
        loc.Remove(NotasDoMapa);
        if (!TextosRevisados.CampoVisivel(p, Linha, ""))
        {
            documento.Remove("localizacao");
            return;
        }
        if (p.Mapa is { } m)
        {
            foreach (var chave in new[] { "imagem", "legenda", "dados", "fonte" })
                if (m[chave] is { } valor) loc[chave] = valor.DeepClone();
            // A ausência da chave identifica versões antigas. Null explícito significa que a base não trouxe blocos.
            if (m.TryGetPropertyValue("edificacoes", out var quadro) && quadro is null or JsonObject)
                AplicarEdificacoes(loc, quadro as JsonObject);
            // O quadro de observações posto sobre a imagem recebida (em % dela) e a marca de legenda dentro da imagem não valem para o
            // mapa novo: o QGIS põe as observações no quadro do terreno e a legenda sai da lista.
            loc.Remove("obs_mapa");
            loc.Remove("legenda_na_imagem");
            loc["origem_grafica"] = "mapa_nativo";
            loc.Remove("sem_mapa");
            // 2026-11-29: o terreno indicado pelo analista vai junto (para a próxima análise); um mapa refeito sem indicação a tira. Com o
            // mapa feito a partir da indicação, o registro de "não há mapa para este lote" deixa de valer.
            if (m["indicacao"] is JsonObject ind)
            {
                loc[ChaveIndicacao] = ind.DeepClone();
            }
            else loc.Remove(ChaveIndicacao);
        }
        // Os valores da ficha editados na janela ("Dados do imóvel", 6.1.0): pela posição, sobre a ficha efetiva (a do mapa refeito, se
        // houver). Uma posição que a ficha atual não tem (o mapa foi refeito com menos linhas) é ignorada.
        if (loc["dados"] is JsonArray ficha && p.Linhas.TryGetValue(Linha, out var r))
            foreach (var (campo, texto) in r.Campos)
                if (IndiceDoValor(campo) is { } i && i < ficha.Count && ficha[i] is JsonObject d && d["valor"] is JsonValue) d["valor"] = texto;
        var ocultos = Ocultos(p);
        if (ocultos.Count > 0 && loc["dados"] is JsonArray dados)
            for (var i = dados.Count - 1; i >= 0; i--)
                if (ocultos.Contains(Rotulo(dados[i]))) dados.RemoveAt(i);
    }

    /// <summary>A situação aceita para a identificação (as do kit).</summary>
    internal static bool SituacaoValida(string s) => Composicao.Kit.Situacoes.SitLocal.Contains(s);
}
