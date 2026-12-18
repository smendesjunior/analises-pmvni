using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>2026-11-30 (Reauditar): o texto da "Obs. a conferir" do item (<see cref="ObsAConferir.Campo"/>) que a reauditoria deixou; null tira o
/// campo. Vai para o histórico como os outros comandos de item (Desfazer devolve a Obs. anterior).</summary>
public sealed record DefinirObsAConferir(string Item, string? Texto) : Comando(Item);

/// <summary>2026-11-30: o resultado de uma reauditoria ou das vistas refeitas pela IA entra no relatório ABERTO como alterações com histórico
/// (um Lote, um Desfazer), sem desfazer as edições do analista. Os itens se casam pelo <c>id</c> interno da IA
/// (<see cref="ItemRevisao.Outros"/>). Campo ou situação que o analista já revisou fica como ele deixou (vai para <see cref="Mescla.Preservados"/>).</summary>
public static class ResultadoDaIa
{
    public sealed record Mescla(Lote? Lote, int Alterados, IReadOnlyList<string> Preservados, int SemCorrespondencia);

    static string? IdDaIa(ItemRevisao it) => it.Outros["id"] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    // A importação preserva os itens de origem repetida. Só uma correspondência única nos dois
    // relatórios permite aplicar uma alteração ou religar uma citação sem escolher o item errado.
    static Dictionary<string, ItemRevisao> ItensUnicos(Projeto projeto) =>
        projeto.Itens.Where(i => IdDaIa(i) is not null).GroupBy(i => IdDaIa(i)!, StringComparer.Ordinal)
            .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.Single(), StringComparer.Ordinal);

    static string? Texto(JsonNode? no) => no is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static readonly Regex Ref = new(@"\{\{ref:([^:{}]+):([0-9]+)\}\}", RegexOptions.CultureInvariant);

    /// <summary>Os itens auditados de novo (<paramref name="idsDaIa"/>; vazio = todos) do <paramref name="novo"/> sobre o <paramref name="aberto"/>:
    /// situação, os textos editáveis e a Obs. a conferir. Só muda o que a IA mudou e o analista não revisou.</summary>
    /// <summary>A descrição do lote que a reauditoria aplica (e pela qual o histórico mostra o que veio da IA).</summary>
    public const string DescricaoDoLote = "Resultado da reauditoria pela IA";

    /// <summary>2026-11-30: o que as reauditorias anteriores gravaram e ainda vale (desfeitos saem, refeitos voltam): (item, campo) → texto;
    /// a situação vem com o campo "situacao". Uma segunda reauditoria do mesmo item compara com isto: revisão igual ao que a IA gravou não é
    /// edição do analista e pode ser atualizada.</summary>
    public static IReadOnlyDictionary<(string Item, string Campo), string> ValoresDaIa(IReadOnlyList<RegistroHistorico> historico)
    {
        ArgumentNullException.ThrowIfNull(historico);
        var ativos = new SortedDictionary<int, RegistroHistorico>();
        var porN = new Dictionary<int, RegistroHistorico>();   // o primeiro registro de cada N (o refeito volta a ele)
        foreach (var r in historico) porN.TryAdd(r.N, r);
        foreach (var r in historico)
        {
            if (r.Tipo == "desfeito" && r.Ref is { } d) ativos.Remove(d);
            else if (r.Tipo == "refeito" && r.Ref is { } f) { if (porN.TryGetValue(f, out var o)) ativos[f] = o; }
            else ativos[r.N] = r;
        }
        var valores = new Dictionary<(string, string), string>();
        foreach (var r in ativos.Values)
        {
            // Qualquer alteração posterior do mesmo campo (do analista) tira o valor da IA.
            if (r.Tipo == nameof(Lote) && r.Depois?["descricao"]?.ToString() == DescricaoDoLote && r.Depois["passos"] is JsonArray passos)
                foreach (var p in passos.OfType<JsonObject>())
                {
                    var item = p["item"]?.ToString();
                    if (item is null) continue;
                    if (p["tipo"]?.ToString() == nameof(DefinirSituacao) && p["valor"] is JsonValue v && v.TryGetValue<string>(out var sit)) valores[(item, "situacao")] = sit;
                    else if (p["tipo"]?.ToString() == nameof(DefinirCampo) && p["campo"]?.ToString() is { } campo && p["valor"]?["texto"]?.ToString() is { } texto)
                        valores[(item, campo)] = texto;
                }
            else if (r.Item is { } outro)
            {
                if (r.Tipo == nameof(DefinirSituacao)) valores.Remove((outro, "situacao"));
                else if (r.Campo is { } c) valores.Remove((outro, c));
                else if (r.Tipo == nameof(Lote) && r.Depois?["passos"] is JsonArray ps)
                    foreach (var p in ps.OfType<JsonObject>())
                        if (p["item"]?.ToString() is { } i) valores.Remove((i, p["tipo"]?.ToString() == nameof(DefinirSituacao) ? "situacao" : p["campo"]?.ToString() ?? ""));
            }
        }
        return valores;
    }

    public static Mescla Mesclar(Projeto aberto, Projeto novo, IReadOnlyCollection<string>? idsDaIa = null,
        IReadOnlyDictionary<(string Item, string Campo), string>? valoresDaIa = null)
    {
        bool DaIa(string item, string campo, string? revisado) => revisado is not null && valoresDaIa is not null
            && valoresDaIa.TryGetValue((item, campo), out var v) && v == revisado;
        ArgumentNullException.ThrowIfNull(aberto);
        ArgumentNullException.ThrowIfNull(novo);
        var filtro = idsDaIa is { Count: > 0 } ? idsDaIa.ToHashSet(StringComparer.Ordinal) : null;
        var abertos = ItensUnicos(aberto);
        var novos = ItensUnicos(novo);
        // As citações do pacote novo apontam para os ids do editor dele: passam para os do relatório aberto.
        var ids = novos.Where(par => abertos.ContainsKey(par.Key))
            .ToDictionary(par => par.Value.Id, par => abertos[par.Key].Id, StringComparer.Ordinal);
        string Religar(string texto) => Ref.Replace(texto, m => "{{ref:" + ids[m.Groups[1].Value] + ":" + m.Groups[2].Value + "}}");
        string Imprimir(string texto) => Citacoes.Imprimir(texto, aberto.NumeroAtual, id => aberto.Item(id)?.NumeroOriginal);

        var comandos = new List<Comando>();
        var preservados = new List<string>();
        var semCorrespondencia = 0;
        var alterados = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in novo.Itens.Where(i => i.Incluido))
        {
            if (IdDaIa(n) is not { } idIa || filtro is not null && !filtro.Contains(idIa)) continue;
            if (!novos.ContainsKey(idIa) || !abertos.TryGetValue(idIa, out var a) ||
                n.Campos.Any(c => Campos.Editaveis.Contains(c.Key) && Texto(c.Value.Original) is { } texto &&
                    Ref.Matches(texto).Any(m => !ids.ContainsKey(m.Groups[1].Value))))
            {
                semCorrespondencia++;
                continue;
            }
            var rotulo = "item " + (aberto.NumeroAtual(a.Id) ?? a.NumeroOriginal).ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
            var sitNova = Texto(n.Situacao.Original);
            if (sitNova is not null && sitNova != (DaIa(a.Id, "situacao", a.Situacao.Revisada) ? a.Situacao.Revisada : Texto(a.Situacao.Original)))
            {
                if (a.Situacao.Revisada is null || DaIa(a.Id, "situacao", a.Situacao.Revisada)) { comandos.Add(new DefinirSituacao(a.Id, sitNova)); alterados.Add(a.Id); }
                else if (a.Situacao.Revisada != sitNova) preservados.Add(rotulo + " (situação)");
            }
            foreach (var campo in Campos.Editaveis)
            {
                var textoNovo = n.Campos.TryGetValue(campo, out var cn) ? Texto(cn.Original) : null;
                if (textoNovo is null) continue;
                textoNovo = Religar(textoNovo);
                a.Campos.TryGetValue(campo, out var ca);
                if (textoNovo == (DaIa(a.Id, campo, ca?.Revisado) ? ca?.Revisado : Texto(ca?.Original))) continue;
                if (ca?.Revisado is not null && !DaIa(a.Id, campo, ca.Revisado)) { preservados.Add(rotulo + " (" + campo.Replace('_', ' ') + ")"); continue; }
                var impresso = Imprimir(textoNovo);
                if (impresso.Trim().Length == 0) continue;
                comandos.Add(new DefinirCampo(a.Id, campo, impresso));
                alterados.Add(a.Id);
            }
            var obsNova = ObsAConferir.Texto(n);
            if (obsNova != ObsAConferir.Texto(a)) { comandos.Add(new DefinirObsAConferir(a.Id, obsNova)); alterados.Add(a.Id); }
        }
        var lote = comandos.Count == 0 ? null : new Lote(comandos[0].Item, comandos, DescricaoDoLote);
        return new Mescla(lote, alterados.Count, preservados, semCorrespondencia);
    }

    /// <summary>2026-12-02 (Reauditar com instrução): as tabelas que o resultado também atualiza: índices urbanísticos e iluminação e
    /// ventilação (ambientes).</summary>
    public static IReadOnlyList<string> BlocosDaInstrucao { get; } = [TabelasRevisao.Indices, TabelasRevisao.Ambientes];

    // A posição só identifica a linha enquanto o índice ou ambiente e seus vãos ainda correspondem.
    // Compare as fontes recebidas, sem incluir os vãos acrescentados pelo analista. Campos vazios
    // não admitem DefinirCampo. Se a área substituir o aviso sem área, por exemplo, não traga
    // o novo total e a situação sem trazer também a medida que os justifica.
    static bool LinhasCompativeis(JsonObject original, JsonObject nova, IReadOnlyList<string> caminhosNovos)
    {
        static IEnumerable<string?> Codigos(JsonObject linha) =>
            (linha["vaos"] as JsonArray ?? []).Select(v => Texto((v as JsonObject)?["codigo"]));
        return Texto(original["nome"]) == Texto(nova["nome"]) && Texto(original["icone"]) == Texto(nova["icone"])
            && Codigos(original).SequenceEqual(Codigos(nova))
            && TabelasRevisao.Caminhos(original).ToHashSet(StringComparer.Ordinal).SetEquals(caminhosNovos);
    }

    /// <summary>2026-12-02: o resultado nas linhas das tabelas (<paramref name="blocos"/>), casadas pela posição (a IA mantém a ordem e a
    /// quantidade). Como nos itens: muda só o que o analista não revisou (ou o que a IA revisou antes); o resto fica em
    /// <see cref="Mescla.Preservados"/>. Linhas que só existem de um lado contam em <see cref="Mescla.SemCorrespondencia"/>.</summary>
    public static Mescla MesclarTabelas(Projeto aberto, Projeto novo, IReadOnlyCollection<string> blocos,
        IReadOnlyDictionary<(string Item, string Campo), string>? valoresDaIa = null)
    {
        ArgumentNullException.ThrowIfNull(aberto);
        ArgumentNullException.ThrowIfNull(novo);
        ArgumentNullException.ThrowIfNull(blocos);
        bool DaIa(string item, string campo, string? revisado) => revisado is not null && valoresDaIa is not null
            && valoresDaIa.TryGetValue((item, campo), out var v) && v == revisado;
        var comandos = new List<Comando>();
        var preservados = new List<string>();
        var alterados = new HashSet<string>(StringComparer.Ordinal);
        var semCorrespondencia = 0;
        IEnumerable<string> Recebidas(Projeto p) => TabelasRevisao.Ids(p).Where(id => !p.Acrescimos.ContainsKey(id)
            && TabelasRevisao.TentarLer(id, out var b, out _) && blocos.Contains(b));
        var semParNoAberto = Recebidas(aberto).ToHashSet(StringComparer.Ordinal);
        foreach (var id in Recebidas(novo))
        {
            if (!semParNoAberto.Remove(id) || TabelasRevisao.Linha(aberto.Documento, id) is not { } original
                || TabelasRevisao.Linha(novo.Documento, id) is not { } linhaNova)
            { semCorrespondencia++; continue; }
            var caminhos = TabelasRevisao.Caminhos(linhaNova);
            if (!LinhasCompativeis(original, linhaNova, caminhos))
            { semCorrespondencia++; continue; }
            aberto.Linhas.TryGetValue(id, out var rev);
            var rotulo = TabelasRevisao.Rotulo(id);
            foreach (var campo in caminhos)
            {
                var textoNovo = TabelasRevisao.TextoOriginal(novo, id, campo);
                if (textoNovo is null || TextoEditado.Normalizar(textoNovo).Length == 0) continue;
                var revisado = rev is not null && rev.Campos.TryGetValue(campo, out var rv) ? rv : null;
                if (textoNovo == revisado || textoNovo == (DaIa(id, campo, revisado) ? revisado : TabelasRevisao.TextoOriginal(aberto, id, campo))) continue;
                if (revisado is not null && !DaIa(id, campo, revisado)) { preservados.Add(rotulo + " (" + TabelasRevisao.NomeDoCampo(campo) + ")"); continue; }
                comandos.Add(new DefinirCampo(id, campo, textoNovo));
                alterados.Add(id);
            }
            var sitNova = TabelasRevisao.SituacaoOriginal(novo, id);
            if (sitNova is not null && Pmvni.Composicao.Kit.Situacoes.SitIndice.Contains(sitNova) && (sitNova != TabelasRevisao.SituacaoOriginal(aberto, id) || DaIa(id, "situacao", rev?.Situacao))
                && sitNova != TabelasRevisao.SituacaoEfetiva(aberto, id))
            {
                if (TabelasRevisao.SituacaoLivreParaIa(aberto, id) && (rev?.Situacao is null || DaIa(id, "situacao", rev.Situacao)))
                { comandos.Add(new DefinirSituacao(id, sitNova)); alterados.Add(id); }
                else preservados.Add(rotulo + " (situação)");
            }
        }
        semCorrespondencia += semParNoAberto.Count;
        var lote = comandos.Count == 0 ? null : new Lote(comandos[0].Item, comandos, DescricaoDoLote);
        return new Mescla(lote, alterados.Count, preservados, semCorrespondencia);
    }

    /// <summary>Junta a mescla dos itens e a das tabelas num lote só (um Desfazer volta tudo).</summary>
    public static Mescla Juntar(Mescla itens, Mescla tabelas)
    {
        ArgumentNullException.ThrowIfNull(itens);
        ArgumentNullException.ThrowIfNull(tabelas);
        var comandos = (itens.Lote?.Comandos ?? []).Concat(tabelas.Lote?.Comandos ?? []).ToList();
        var lote = comandos.Count == 0 ? null : new Lote(comandos[0].Item, comandos, DescricaoDoLote);
        return new Mescla(lote, itens.Alterados + tabelas.Alterados, itens.Preservados.Concat(tabelas.Preservados).ToList(),
            itens.SemCorrespondencia + tabelas.SemCorrespondencia);
    }

    internal static Efeito? CalcularObs(Projeto p, DefinirObsAConferir c)
    {
        var it = p.Item(c.Item) ?? throw new ComandoRecusadoException("O item não existe no relatório.");
        var novo = string.IsNullOrWhiteSpace(c.Texto) ? null : c.Texto.Trim();
        var atual = ObsAConferir.Texto(it);
        return atual == novo ? null
            : new Efeito(nameof(DefinirObsAConferir), it.Id, ObsAConferir.Campo, atual is null ? null : JsonValue.Create(atual), novo is null ? null : JsonValue.Create(novo));
    }

    internal static void DefinirObs(Projeto p, string item, JsonNode? valor)
    {
        var it = p.Item(item) ?? throw new InvalidOperationException("O registro cita um item que não existe: " + item);
        if (Texto(valor) is { } texto)
        {
            it.Outros[ObsAConferir.Campo] = texto;
            if (!it.Chaves.Contains(ObsAConferir.Campo)) it.Chaves.Add(ObsAConferir.Campo);
        }
        else
        {
            it.Outros.Remove(ObsAConferir.Campo);
            it.Chaves.Remove(ObsAConferir.Campo);
        }
    }
}
