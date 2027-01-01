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

    // Duas origens podem usar o mesmo rótulo na mesma ficha. A chave acompanha a linha
    // ao reordenar a base e independe do texto revisado.
    public static string IdDoDado(JsonArray ficha, int indice)
    {
        if (ficha[indice] is not JsonObject dado) return "";
        var chave = Chave(dado);
        var id = chave.Rotulo + " · " + (chave.Pecas ? "peças" : "base") + " · " + chave.Grupo;
        var iguais = ficha.OfType<JsonObject>().Where(d => Chave(d) == chave).ToList();
        if (iguais.Count > 1)
        {
            var valor = dado["valor"]?.ToString() ?? "";
            var ordem = iguais.TakeWhile(d => !ReferenceEquals(d, dado)).Count(d => d["valor"]?.ToString() == valor);
            id += " · " + ResumoId(valor) + "-" + ordem.ToString(CultureInfo.InvariantCulture);
        }
        return id.Length <= 120 ? id : id[..85] + " · " + ResumoId(id);

        static string ResumoId(string valor) => Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(valor)).AsSpan(0, 12));
    }

    public static string VisibilidadeDoValor(Projeto p, string campo) =>
        IndiceDoValor(campo) is { } i && Efetivo(p, "dados") is JsonArray ficha && i < ficha.Count
            ? CampoDoDado(IdDoDado(ficha, i)) : campo;

    internal static void MigrarVisibilidade(Projeto p)
    {
        if (Efetivo(p, "dados") is not JsonArray ficha) return;
        foreach (var rotulo in Ocultos(p))
        {
            var linhas = Enumerable.Range(0, ficha.Count).Where(i => Rotulo(ficha[i]) == rotulo).ToList();
            if (linhas.Count == 0) continue;
            p.TextosDoModelo.Remove(TextosRevisados.ChaveCampo(Linha, CampoDoDado(rotulo)));
            foreach (var i in linhas)
                p.TextosDoModelo[TextosRevisados.ChaveCampo(Linha, CampoDoDado(IdDoDado(ficha, i)))] = false;
        }
    }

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

    internal static string? ValorDeEdificacao(Projeto p, string campo) =>
        LinhaDoValor(p, campo) is { } dado && EdificacoesDoRelatorio.DadoDaBase(dado) ? EdificacoesDoRelatorio.ValorDaFicha(p) : null;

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

    /// <summary>A cópia da ficha com as correções validadas, ainda com a origem e as linhas ocultas.</summary>
    public static JsonArray DadosRevisados(Projeto p)
    {
        var ficha = Dados(p);
        AplicarValores(p, ficha);
        return ficha;
    }

    static void AplicarValores(Projeto p, JsonArray ficha)
    {
        if (!p.Linhas.TryGetValue(Linha, out var r)) return;
        foreach (var (campo, texto) in r.Campos)
            if (IndiceDoValor(campo) is { } i && i < ficha.Count && ficha[i] is JsonObject d && d["valor"] is JsonValue) d["valor"] = texto;
    }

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

    // Na importação, só a origem distingue uma linha documental de outra da base com o mesmo grupo e rótulo.
    // A marca acompanha a linha mesmo após reposicionamento e não sai no dados.json efetivo.
    const string DadoDasPecas = "_dado_das_pecas";
    const string DadoDaBase = "_dado_da_base";
    internal static bool DasPecas(JsonObject dado) => dado[DadoDasPecas] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    static (string Grupo, string Rotulo, bool Pecas) Chave(JsonObject dado) =>
        (dado["grupo"]?.ToString() ?? "", Rotulo(dado), DasPecas(dado));

    /// <summary>Na importação, guarde as divergências das peças. Na atualização, a base pode substituir um valor único
    /// do mesmo grupo e rótulo. Recuse a troca se faltarem dados para distinguir as origens.</summary>
    public static JsonArray Mesclar(JsonArray novos, JsonArray? anteriores, bool importacao = false)
    {
        var r = (JsonArray)novos.DeepClone();
        foreach (var d in r.OfType<JsonObject>()) d[DadoDaBase] = true;
        var baseNova = novos.OfType<JsonObject>().ToLookup(Chave);
        var antigas = (anteriores ?? []).OfType<JsonObject>().Where(d => !NotaGerada(d)).ToList();
        var porChave = antigas.ToLookup(Chave);
        var usadas = new HashSet<JsonObject>();
        foreach (var linha in antigas)
        {
            var chave = Chave(linha);
            var candidatas = baseNova[chave];
            // As camadas podem deixar de incidir sobre o lote. Nas fichas antigas, sem marca de
            // origem, reconheça somente as linhas condicionais próprias da base municipal.
            var veioDaBase = linha[DadoDaBase] is JsonValue origem && origem.TryGetValue<bool>(out var daBase) && daBase;
            var condicional = chave.Grupo == "Zona e condicionantes" &&
                (chave.Rotulo is "Faixa do DER" or "Área verde / APP" or "BR-262" or "Cobertura incompleta" ||
                 Regex.IsMatch(chave.Rotulo, @"^Zona( \([0-9]{4}\))?$", RegexOptions.CultureInvariant));
            if (!chave.Pecas && !candidatas.Any() && (veioDaBase || !importacao && condicional)) continue;
            var atualizando = !importacao || porChave.Contains((chave.Grupo, chave.Rotulo, true));
            var igual = candidatas.FirstOrDefault(d => !usadas.Contains(d) && JsonNode.DeepEquals(d["valor"], linha["valor"]));
            if (atualizando && candidatas.Any())
            {
                if (porChave[chave].Count() == 1 && candidatas.Count() == 1) continue;
                // Em pacotes antigos, um valor novo pode até coincidir com o da peça. A posição também
                // não indica a origem, pois edições anteriores podem ter reordenado as linhas.
                if (porChave[chave].Count() != candidatas.Count() || igual is null)
                    throw new ComandoRecusadoException($"O campo «{chave.Rotulo}» aparece mais de uma vez no grupo «{chave.Grupo}». Não foi possível distinguir os dados da base dos dados das peças. Confira a origem dos valores antes de atualizar o mapa.");
            }
            if (igual is not null) { usadas.Add(igual); continue; }
            var mantida = linha.DeepClone().AsObject();
            if (importacao) mantida[DadoDasPecas] = true;
            r.Add(mantida);
        }
        return r;
    }

    /// <summary>Substitui só as referências geradas pelo Editor. Preserve o texto das demais fontes.</summary>
    public static string FonteCom(string? anterior, string daBase)
    {
        var manual = Regex.Replace(anterior ?? "",
            @"(?:^| )Base municipal: [^\r\n]*?\. EPSG:31984 — SIRGAS 2000 / UTM 24S\.",
            "", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        return (manual.Trim() + " " + daBase).Trim();
    }

    public static void RetirarFonteDoMapa(JsonObject local)
    {
        local.Remove("identidade_base_mapa");
        if (local["fonte"] is JsonValue v && v.TryGetValue<string>(out var texto))
            local["fonte"] = FonteCom(texto, "");
    }

    static string Rotulo(JsonNode? d) => d is JsonObject o && o["rotulo"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    /// <summary>"Restaurar original" da janela: o mapa recebido, a situação e o texto originais e as linhas da ficha de volta, num Lote.</summary>
    public static Lote Restaurar(Projeto p)
    {
        // Desfaça as revisões antes de trocar a ficha. No Desfazer, a ficha volta antes dos valores revisados.
        var comandos = new List<Comando> { new RestaurarItemOriginal(Linha), new TrocarMapa(Linha, null) };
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
        EdificacoesDoRelatorio.ConferirTroca(p, novo);
        IEnumerable<string> campos = c.CamposDaJanela ?? [];
        if (p.Linhas.TryGetValue(Linha, out var revisao)) campos = campos.Concat(revisao.Campos.Keys);
        if (novo?["dados"] is JsonArray ficha) PreservarPosicoes(p, ficha, campos);
        else if (p.Mapa is not null) ConferirPosicoes(p, Recebida(p)?["dados"] as JsonArray ?? [], campos);
        return JsonNode.DeepEquals(p.Mapa, novo) ? null
            : new Efeito(nameof(TrocarMapa), Linha, null, p.Mapa?.DeepClone(), novo);
    }

    // Compare as duas fichas completas. Retirar uma linha já associada antes dessa comparação
    // faria a última candidata parecer única, mesmo quando não corresponde ao dado editado.
    static JsonObject? Correspondente(Projeto p, JsonArray ficha, int i)
    {
        var original = LinhaDoValor(p, CampoDoValor(i));
        if (original is not null && i < ficha.Count && Efetivo(p, "dados") is JsonArray atual)
        {
            var chave = Chave(original);
            var anteriores = atual.OfType<JsonObject>().Where(d => Chave(d) == chave).ToList();
            var candidatas = ficha.OfType<JsonObject>().Where(d => Chave(d) == chave).ToList();
            if (anteriores.Count > 1 || candidatas.Count > 1)
            {
                bool OutroValor(JsonObject d) => !JsonNode.DeepEquals(d["valor"], original["valor"]);
                anteriores.RemoveAll(OutroValor);
                candidatas.RemoveAll(OutroValor);
            }
            if (anteriores.Count == 1 && candidatas.Count == 1) return candidatas[0];
        }
        return null;
    }

    // As correções usam dados/N/valor. Reordene a cópia da ficha nova para manter cada uma na posição editada.
    static void PreservarPosicoes(Projeto p, JsonArray ficha, IEnumerable<string> campos)
    {
        var reservadas = new List<(int Posicao, JsonObject Dado)>();
        foreach (var i in campos.Select(IndiceDoValor).OfType<int>().Distinct().Order())
        {
            var dado = Correspondente(p, ficha, i) ?? throw new ComandoRecusadoException(
                $"A nova ficha não permite identificar o campo editado «{RotuloDoValor(p, CampoDoValor(i))}». Confira a edição antes de atualizar o mapa.");
            reservadas.Add((i, dado));
        }
        foreach (var (_, dado) in reservadas) ficha.Remove(dado);
        foreach (var (i, dado) in reservadas) ficha.Insert(i, dado);
    }

    // O histórico e a ficha recebida têm ordem fixa. Confira antes de mudar o projeto ou consumir o histórico.
    static void ConferirPosicoes(Projeto p, JsonArray ficha, IEnumerable<string> campos)
    {
        foreach (var i in campos.Select(IndiceDoValor).OfType<int>())
            if (Correspondente(p, ficha, i) is not { } dado || !ReferenceEquals(dado, ficha[i]))
                throw new ComandoRecusadoException($"A troca do mapa deslocaria ou removeria o campo «{RotuloDoValor(p, CampoDoValor(i))}». Valide ou descarte a edição nos dados do imóvel antes de continuar.");
    }

    public static void ConferirPendencias(Projeto p, Projeto candidato, IReadOnlyList<string> campos)
    {
        if (campos.Count == 0 || JsonNode.DeepEquals(Efetivo(p, "dados"), Efetivo(candidato, "dados"))) return;
        ConferirPosicoes(p, Efetivo(candidato, "dados") as JsonArray ?? [], campos);
    }

    internal static void Definir(Projeto p, JsonNode? valor) => p.Mapa = valor?.DeepClone().AsObject();

    /// <summary>Atualiza as edificações da base sem substituir o BCI registrado pela análise.</summary>
    public static void AplicarEdificacoes(JsonObject loc, JsonObject? quadro)
    {
        var mesclado = MesclarEdificacoes(loc["edificacoes"] as JsonObject, quadro);
        if (mesclado is null) loc.Remove("edificacoes");
        else loc["edificacoes"] = mesclado;
    }

    internal static JsonObject? MesclarEdificacoes(JsonObject? recebido, JsonObject? quadro)
    {
        var bci = recebido?["bci"]?.DeepClone();
        if (quadro is null && bci is null) return null;
        var atualizado = quadro?.DeepClone().AsObject() ?? new JsonObject();
        atualizado["bci"] = bci;
        return atualizado;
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
            RetirarFonteDoMapa(loc);
            if (m["identidade_base_mapa"] is JsonValue identidade)
                loc["identidade_base_mapa"] = identidade.DeepClone();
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
        if (loc["dados"] is JsonArray ficha) AplicarValores(p, ficha);
        EdificacoesDoRelatorio.Aplicar(p, loc);
        var ocultos = Ocultos(p);
        if (ocultos.Count > 0 && loc["dados"] is JsonArray dados && Efetivo(p, "dados") is JsonArray original)
            for (var i = dados.Count - 1; i >= 0; i--)
                if (ocultos.Contains(Rotulo(dados[i])) || i < original.Count && ocultos.Contains(IdDoDado(original, i))) dados.RemoveAt(i);
        if (loc["dados"] is JsonArray publicadas)
            foreach (var dado in publicadas.OfType<JsonObject>())
            {
                dado.Remove(DadoDasPecas);
                dado.Remove(DadoDaBase);
            }
    }

    /// <summary>A situação aceita para a identificação (as do kit).</summary>
    internal static bool SituacaoValida(string s) => Composicao.Kit.Situacoes.SitLocal.Contains(s);
}
