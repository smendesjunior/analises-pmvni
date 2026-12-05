using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pmvni.Revisao;

/// <summary>2026-11-30 (Refazer as vistas): troca a imagem de uma vista do Diagrama dos índices (<c>planta</c> ou <c>volumetria</c>) pela que a
/// IA refez (a imagem já entre os assets do pacote). <see cref="Imagem"/> null volta à recebida. O <see cref="Projeto.Documento"/> não muda:
/// a troca fica em <see cref="Projeto.Vistas"/> e entra só no dados.json efetivo (<see cref="VistasDoDiagrama"/>).</summary>
public sealed record TrocarVista(string Item, string? Imagem) : Comando(Item);

/// <summary>2026-11-30 (Reauditar): o texto da "Obs. a conferir" do item (<see cref="ObsAConferir.Campo"/>) que a reauditoria deixou; null tira o
/// campo. Vai para o histórico como os outros comandos de item (Desfazer devolve a Obs. anterior).</summary>
public sealed record DefinirObsAConferir(string Item, string? Texto) : Comando(Item);

/// <summary>A camada das vistas refeitas: <c>{planta?: "assets/….png", volumetria?: "assets/….png"}</c>.</summary>
public static class VistasDoDiagrama
{
    public const string Planta = "planta";
    public const string Volumetria = "volumetria";
    static readonly Regex NomeAsset = new(@"^assets/[0-9a-f]{64}\.png$", RegexOptions.CultureInvariant);

    public static bool EhVista(string? item) => item is Planta or Volumetria;

    /// <summary>A imagem da vista que sai no relatório (a refeita ou a recebida); null = sem imagem (o Editor desenha o esquema).</summary>
    public static string? Imagem(Projeto p, string vista) =>
        p.Vistas?[vista] is JsonValue v && v.TryGetValue<string>(out var s) ? s
        : (p.Documento["diagrama"] as JsonObject)?[vista]?["imagem"] is JsonValue r && r.TryGetValue<string>(out var recebida) ? recebida : null;

    static string? Recebida(Projeto p, string vista) =>
        (p.Documento["diagrama"] as JsonObject)?[vista]?["imagem"] is JsonValue r && r.TryGetValue<string>(out var s) ? s : null;

    internal static Efeito? Calcular(Projeto p, TrocarVista c)
    {
        if (!EhVista(c.Item) || (p.Documento["diagrama"] as JsonObject)?[c.Item] is not JsonObject)
            throw new ComandoRecusadoException("O relatório não tem essa vista no Diagrama dos índices.");
        if (c.Imagem is { } imagem && !NomeAsset.IsMatch(imagem))
            throw new ComandoRecusadoException("A vista nova não é uma imagem PNG do pacote.");
        var atual = p.Vistas?[c.Item] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        var nova = c.Imagem == Recebida(p, c.Item) ? null : c.Imagem;
        return atual == nova ? null
            : new Efeito(nameof(TrocarVista), c.Item, null, atual is null ? null : JsonValue.Create(atual), nova is null ? null : JsonValue.Create(nova));
    }

    internal static void Definir(Projeto p, string vista, JsonNode? valor)
    {
        var imagem = valor is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        if (imagem is null)
        {
            p.Vistas?.Remove(vista);
            if (p.Vistas is { Count: 0 }) p.Vistas = null;
            return;
        }
        p.Vistas ??= new JsonObject();
        p.Vistas[vista] = imagem;
    }

    /// <summary>Põe as imagens refeitas no documento efetivo.</summary>
    internal static void Aplicar(Projeto p, JsonObject documento)
    {
        if (p.Vistas is not { Count: > 0 } vistas || documento["diagrama"] is not JsonObject diagrama) return;
        foreach (var (vista, valor) in vistas)
            if (diagrama[vista] is JsonObject alvo && valor is JsonValue v && v.TryGetValue<string>(out var imagem)) alvo["imagem"] = imagem;
    }

    internal static string Descrever(TrocarVista c) => c.Item == Planta ? "Vista de implantação" : "Vista de volumetria";
}

/// <summary>2026-11-30: o resultado de uma reauditoria ou das vistas refeitas pela IA entra no relatório ABERTO como alterações com histórico
/// (um Lote, um Desfazer), sem desfazer as edições do analista. Os itens se casam pelo <c>id</c> interno da IA
/// (<see cref="ItemRevisao.Outros"/>). Campo ou situação que o analista já revisou fica como ele deixou (vai para <see cref="Mescla.Preservados"/>).</summary>
public static class ResultadoDaIa
{
    public sealed record Mescla(Lote? Lote, int Alterados, IReadOnlyList<string> Preservados, int SemCorrespondencia);

    static string? IdDaIa(ItemRevisao it) => it.Outros["id"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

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
        var abertos = aberto.Itens.Where(i => IdDaIa(i) is not null).GroupBy(i => IdDaIa(i)!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        // As citações do pacote novo apontam para os ids do editor dele: passam para os do relatório aberto.
        var ids = novo.Itens.Where(i => IdDaIa(i) is { } x && abertos.ContainsKey(x))
            .ToDictionary(i => i.Id, i => abertos[IdDaIa(i)!].Id, StringComparer.Ordinal);
        string Religar(string texto) => Ref.Replace(texto, m => ids.TryGetValue(m.Groups[1].Value, out var antigo) ? "{{ref:" + antigo + ":" + m.Groups[2].Value + "}}" : m.Value);
        string Imprimir(string texto) => Citacoes.Imprimir(texto, aberto.NumeroAtual, id => aberto.Item(id)?.NumeroOriginal);

        var comandos = new List<Comando>();
        var preservados = new List<string>();
        var semCorrespondencia = 0;
        var alterados = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in novo.Itens.Where(i => i.Incluido))
        {
            if (IdDaIa(n) is not { } idIa || filtro is not null && !filtro.Contains(idIa)) continue;
            if (!abertos.TryGetValue(idIa, out var a)) { semCorrespondencia++; continue; }
            var rotulo = "item " + (aberto.NumeroAtual(a.Id) ?? a.NumeroOriginal).ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
            var sitNova = Texto(n.Situacao.Original);
            if (sitNova is not null && sitNova != Texto(a.Situacao.Original))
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
                if (textoNovo == Texto(ca?.Original)) continue;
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

    /// <summary>2026-12-02 (Reauditar com instrução): as tabelas que o resultado também atualiza: índices urbanísticos, iluminação e
    /// ventilação (ambientes) e as chamadas do diagrama.</summary>
    public static IReadOnlyList<string> BlocosDaInstrucao { get; } = [TabelasRevisao.Indices, TabelasRevisao.Ambientes, TabelasRevisao.Chamadas];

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
        var doNovo = TabelasRevisao.Ids(novo).Where(id => !novo.Acrescimos.ContainsKey(id)
            && TabelasRevisao.TentarLer(id, out var b, out _) && blocos.Contains(b)).ToList();
        foreach (var id in doNovo)
        {
            if (!TabelasRevisao.Existe(aberto, id) || aberto.Acrescimos.ContainsKey(id) || TabelasRevisao.Original(novo, id) is not { } linhaNova)
            { semCorrespondencia++; continue; }
            aberto.Linhas.TryGetValue(id, out var rev);
            var rotulo = TabelasRevisao.Rotulo(id);
            foreach (var campo in TabelasRevisao.Caminhos(linhaNova))
            {
                if (!TabelasRevisao.Editavel(aberto, id, campo)) continue;
                var textoNovo = TabelasRevisao.TextoOriginal(novo, id, campo);
                if (textoNovo is null || TextoEditado.Normalizar(textoNovo).Length == 0) continue;
                if (textoNovo == TabelasRevisao.TextoOriginal(aberto, id, campo)) continue;
                var revisado = rev is not null && rev.Campos.TryGetValue(campo, out var rv) ? rv : null;
                if (revisado == textoNovo) continue;
                if (revisado is not null && !DaIa(id, campo, revisado)) { preservados.Add(rotulo + " (" + TabelasRevisao.NomeDoCampo(campo) + ")"); continue; }
                comandos.Add(new DefinirCampo(id, campo, textoNovo));
                alterados.Add(id);
            }
            var sitNova = TabelasRevisao.SituacaoOriginal(novo, id);
            if (sitNova is not null && Pmvni.Composicao.Kit.Situacoes.SitIndice.Contains(sitNova) && sitNova != TabelasRevisao.SituacaoOriginal(aberto, id)
                && sitNova != TabelasRevisao.SituacaoEfetiva(aberto, id))
            {
                if (TabelasRevisao.SituacaoLivreParaIa(aberto, id) && (rev?.Situacao is null || DaIa(id, "situacao", rev.Situacao)))
                { comandos.Add(new DefinirSituacao(id, sitNova)); alterados.Add(id); }
                else preservados.Add(rotulo + " (situação)");
            }
        }
        if (TabelasRevisao.Ids(aberto).Count(id => !aberto.Acrescimos.ContainsKey(id) && TabelasRevisao.TentarLer(id, out var b, out _) && blocos.Contains(b)) > doNovo.Count)
            semCorrespondencia++;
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

    /// <summary>As vistas refeitas: a imagem nova de <c>diagrama.planta</c>/<c>diagrama.volumetria</c> do pacote, guardada no relatório aberto
    /// por <paramref name="guardarImagem"/> (bytes → <c>assets/…</c>). Só as imagens mudam. Vista sem imagem nova fica como está.</summary>
    public static (Lote? Lote, IReadOnlyList<string> Trocadas) Vistas(Projeto aberto, ConteudoPacote novo, Func<byte[], string> guardarImagem, string? vistaEscolhida = null)
    {
        ArgumentNullException.ThrowIfNull(aberto);
        ArgumentNullException.ThrowIfNull(novo);
        ArgumentNullException.ThrowIfNull(guardarImagem);
        var comandos = new List<Comando>();
        var trocadas = new List<string>();
        foreach (var vista in new[] { VistasDoDiagrama.Planta, VistasDoDiagrama.Volumetria })
        {
            if (vistaEscolhida is not null && vista != vistaEscolhida) continue;
            if ((aberto.Documento["diagrama"] as JsonObject)?[vista] is not JsonObject) continue;
            if (Texto((novo.Projeto.Documento["diagrama"] as JsonObject)?[vista]?["imagem"]) is not { } imagem || !novo.Assets.TryGetValue(imagem, out var bytes)) continue;
            var chave = guardarImagem(bytes);
            if (chave == VistasDoDiagrama.Imagem(aberto, vista)) continue;
            comandos.Add(new TrocarVista(vista, chave));
            trocadas.Add(vista);
        }
        // O lote leva o id da linha da vista ("planta/01"), para o histórico dizer "Planta · Vistas refeitas pela IA".
        return (comandos.Count == 0 ? null : new Lote(TabelasRevisao.Id(comandos[0].Item, 1), comandos, "Vistas refeitas pela IA"), trocadas);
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
