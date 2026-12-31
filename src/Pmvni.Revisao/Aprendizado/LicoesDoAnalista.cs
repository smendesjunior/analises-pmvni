using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Pmvni.Revisao;

/// <summary>O que aconteceu com um id de item da IA nos relatórios revistos: <see cref="Mantidos"/> + <see cref="Editados"/> +
/// <see cref="Removidos"/> = <see cref="Relatorios"/>. <see cref="Titulo"/> é o título mais recente do item (só para a tela e para o arquivo
/// de revisão; não vai para as lições).</summary>
public sealed record LicaoDoItem(string Id, int? Grupo, int? Secao, int Relatorios, int Mantidos, int Editados, int Removidos, int Reclassificados,
    int NoDespacho, string? RedacaoDoAnalista, string Titulo);

/// <summary>Um item que o analista acrescentou, somado pelo título (sem acentos, minúsculas e espaços repetidos).</summary>
public sealed record LicaoAcrescentada(int? Grupo, int? Secao, string Titulo, string Providencia, int Relatorios);

/// <summary>O resumo do aprendizado: os totais contam todos os itens da IA (com ou sem id); <see cref="Itens"/> soma por id e
/// <see cref="SemIdentificacao"/> diz quantos itens ficaram fora dessa soma por não terem id estável.</summary>
public sealed record ResumoDoAprendizado(int Relatorios, int Gerados, int Mantidos, int Editados, int Removidos, int SemIdentificacao,
    IReadOnlyList<LicaoDoItem> Itens, IReadOnlyList<LicaoAcrescentada> Acrescentados)
{
    /// <summary>A parte dos itens gerados que o analista aproveitou (manteve ou editou), de 0 a 1; null sem itens.</summary>
    public double? Aproveitamento => Gerados == 0 ? null : (Mantidos + Editados) / (double)Gerados;
}

/// <summary>As lições do analista para as próximas análises (contrato com o kit, esquema <c>pmvni.licoes.v1</c>): o Editor só entrega
/// números e textos; os limiares e a redação das instruções ficam no script do kit.</summary>
public static class LicoesDoAnalista
{
    public const string Esquema = "pmvni.licoes.v1";
    public const string NomeDoArquivo = "licoes-do-analista.json";
    public const int MaximoDeItens = 200, MaximoDeAcrescentados = 60, MaximoDoTexto = 400, MaximoDoTitulo = 160;

    static readonly JsonSerializerOptions Legivel = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Soma os vereditos (um por relatório). Em <see cref="ResumoDoAprendizado.Itens"/>, na ordem do contrato: mais relatórios
    /// primeiro, depois o id. Dois itens do mesmo id no mesmo relatório (o kit separa com <c>-GNN</c>) contam uma vez: editado se algum foi
    /// editado, senão mantido se algum ficou, senão removido.</summary>
    public static ResumoDoAprendizado Resumir(IEnumerable<VereditoDoRelatorio> vereditos)
    {
        ArgumentNullException.ThrowIfNull(vereditos);
        var lista = vereditos.GroupBy(v => v.Relatorio, StringComparer.Ordinal).Select(g => g.OrderBy(v => v.Em).Last())
            .OrderBy(v => v.Em).ThenBy(v => v.Relatorio, StringComparer.Ordinal).ToList();
        int gerados = 0, mantidos = 0, editados = 0, removidos = 0, semId = 0;
        var porId = new Dictionary<string, Soma>(StringComparer.Ordinal);
        var porTitulo = new Dictionary<string, SomaAcrescentada>(StringComparer.Ordinal);
        foreach (var v in lista)
        {
            foreach (var i in v.Itens)
            {
                gerados++;
                if (i.Destino == ItemDoVeredito.Removido) removidos++;
                else if (i.Destino == ItemDoVeredito.Editado) editados++;
                else mantidos++;
                if (i.Id is null) semId++;
            }
            foreach (var g in v.Itens.Where(i => i.Id is not null && VereditoDoAnalista.IdNormalizado(i.Id) == i.Id)
                .GroupBy(i => i.Id!, StringComparer.Ordinal))
            {
                if (!porId.TryGetValue(g.Key, out var s)) porId[g.Key] = s = new Soma();
                s.Relatorios++;
                var editado = g.Any(i => i.Destino == ItemDoVeredito.Editado);
                if (editado) s.Editados++;
                else if (g.Any(i => i.Destino == ItemDoVeredito.Mantido)) s.Mantidos++;
                else s.Removidos++;
                if (editado && g.Any(i => i.Destino == ItemDoVeredito.Editado && i.Reclassificado)) s.Reclassificados++;
                if (g.Any(i => i.NoDespacho)) s.NoDespacho++;
                foreach (var i in g)
                {
                    // O grupo e a seção só de quem emitiu o item com o id sem sufixo: o que veio com -GNN é de um grupo que repetiu o id.
                    if (i.Grupo is { } grupo && i.IdOriginal == i.Id) s.Locais.Add((grupo, i.Secao));
                    if (i.Titulo.Length > 0 && !DadosSensiveis.Tem(i.Titulo)) s.Titulo = i.Titulo;
                    // A redação mais recente escrita à mão: os vereditos vêm do mais antigo para o mais recente.
                    if (i.Destino != ItemDoVeredito.Removido && i.Providencia == ItemDoVeredito.AMao && !string.IsNullOrWhiteSpace(i.TextoDaProvidencia)
                        && !DadosSensiveis.Tem(i.TextoDaProvidencia))
                        s.Redacao = i.TextoDaProvidencia;
                }
            }
            foreach (var g in v.Acrescentados.Where(a => !DadosSensiveis.Tem(a.Titulo)).GroupBy(a => TituloNormalizado(a.Titulo), StringComparer.Ordinal))
            {
                if (g.Key.Length == 0) continue;   // título não guardado (trazia dado do processo): não vira lição
                if (!porTitulo.TryGetValue(g.Key, out var s)) porTitulo[g.Key] = s = new SomaAcrescentada();
                s.Relatorios++;
                foreach (var a in g)
                {
                    if (a.Grupo is { } grupo) s.Locais.Add((grupo, a.Secao));
                    s.Titulo = a.Titulo;
                    if (a.Providencia.Length > 0 && !DadosSensiveis.Tem(a.Providencia)) s.Providencia = a.Providencia;
                }
            }
        }
        var itens = porId
            .Select(p =>
            {
                var (grupo, secao) = MaisFrequente(p.Value.Locais);
                return new LicaoDoItem(p.Key, grupo, secao, p.Value.Relatorios, p.Value.Mantidos, p.Value.Editados, p.Value.Removidos,
                    p.Value.Reclassificados, p.Value.NoDespacho,
                    p.Value.Redacao is { } r ? VereditoDoAnalista.Cortar(r, MaximoDoTexto) : null, p.Value.Titulo);
            })
            .OrderByDescending(i => i.Relatorios).ThenBy(i => i.Id, StringComparer.Ordinal).ToList();
        var acrescentados = porTitulo
            .Select(p =>
            {
                var (grupo, secao) = MaisFrequente(p.Value.Locais);
                return (Chave: p.Key, Licao: new LicaoAcrescentada(grupo, secao, VereditoDoAnalista.Cortar(p.Value.Titulo, MaximoDoTitulo),
                    VereditoDoAnalista.Cortar(p.Value.Providencia, MaximoDoTexto), p.Value.Relatorios));
            })
            .OrderByDescending(a => a.Licao.Relatorios).ThenBy(a => a.Chave, StringComparer.Ordinal).Select(a => a.Licao).ToList();
        return new ResumoDoAprendizado(lista.Count, gerados, mantidos, editados, removidos, semId, itens, acrescentados);
    }

    /// <summary>O <c>licoes-do-analista.json</c> do contrato (UTF-8 sem BOM), limitado a <see cref="MaximoDeItens"/> itens e
    /// <see cref="MaximoDeAcrescentados"/> acrescentados (bem abaixo de 1 MB, acima do qual o kit ignora o arquivo); null quando não há
    /// relatório com veredito (sem lições, o arquivo não é escrito). O <c>grupo</c> dos itens vai sempre <c>null</c>: o kit usa o grupo dono
    /// do catálogo, e o Editor só sabe qual grupo emitiu o item, que pode ser um que apenas citou a ocorrência.</summary>
    public static byte[]? Json(ResumoDoAprendizado r, DateTimeOffset agora) => Json(r, agora, []);

    static byte[]? Json(ResumoDoAprendizado r, DateTimeOffset agora, IReadOnlyList<OrientacaoDoAnalista> orientacoes)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (r.Relatorios == 0 && orientacoes.Count == 0) return null;
        static JsonNode? N(int? n) => n is { } v ? JsonValue.Create(v) : null;
        var itens = new JsonArray();
        foreach (var i in r.Itens.Where(i => VereditoDoAnalista.IdNormalizado(i.Id) == i.Id).Take(MaximoDeItens))
        {
            var o = new JsonObject
            {
                ["id"] = i.Id, ["grupo"] = null, ["secao"] = N(i.Secao),
                ["relatorios"] = i.Relatorios, ["mantidos"] = i.Mantidos, ["editados"] = i.Editados, ["removidos"] = i.Removidos,
                ["reclassificados"] = i.Reclassificados, ["no_despacho"] = i.NoDespacho,
            };
            if (i.RedacaoDoAnalista is { Length: > 0 } redacao) o["redacao_do_analista"] = redacao;
            itens.Add(o);
        }
        var acrescentados = new JsonArray();
        foreach (var a in r.Acrescentados.Take(MaximoDeAcrescentados))
            acrescentados.Add(new JsonObject
            {
                ["grupo"] = N(a.Grupo), ["secao"] = N(a.Secao), ["titulo"] = a.Titulo, ["providencia"] = a.Providencia, ["relatorios"] = a.Relatorios,
            });
        var raiz = new JsonObject
        {
            ["esquema"] = Esquema,
            ["gerado_em"] = VereditoDoRelatorio.Data(agora),
            ["relatorios"] = r.Relatorios,
            ["itens"] = itens,
            ["acrescentados"] = acrescentados,
        };
        if (orientacoes.Count > 0)
        {
            var aprovadas = new JsonArray();
            foreach (var o in orientacoes)
                aprovadas.Add(new JsonObject { ["tema"] = o.Tema, ["grupo"] = N(TemasDaAnalise.GrupoDoId(o.Tema)), ["texto"] = o.Texto });
            raiz["orientacoes"] = aprovadas;
        }
        return JsonSerializer.SerializeToUtf8Bytes(raiz, Legivel);
    }

    /// <summary>Entrega as lições à cópia do plugin de uma execução: grava o <see cref="NomeDoArquivo"/> em
    /// <paramref name="pastaReferences"/> (a pasta <c>references</c> da skill copiada). Não grava (e tira o que houver) quando «Usar as
    /// lições» está desligado ou faltam vereditos e orientações aprovadas. Devolve se o arquivo ficou lá.</summary>
    public static bool Entregar(string raizDados, string pastaReferences, DateTimeOffset agora)
    {
        ArgumentException.ThrowIfNullOrEmpty(raizDados);
        ArgumentException.ThrowIfNullOrEmpty(pastaReferences);
        var destino = Path.Combine(pastaReferences, NomeDoArquivo);
        byte[]? json = null;
        if (ArmazemDeVereditos.UsarLicoes(raizDados))
        {
            try
            {
                var aprovadas = CentralDeConhecimento.Ler(raizDados).Where(o => o.Ativa).OrderBy(o => o.Tema, StringComparer.Ordinal).ToList();
                // Vereditos de versões anteriores podem conter IDs livres. Só o catálogo pode sair da máquina.
                var resumo = Resumir(ArmazemDeVereditos.Ler(raizDados));
                json = Json(resumo with { Itens = resumo.Itens.Where(i => VereditoDoAnalista.TemaConhecido(i.Id)).ToArray() }, agora, aprovadas);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
            {
                // A Central exibe o problema ao analista. Esta execução segue sem lições, inclusive de cópias anteriores.
            }
        }
        if (json is null)
        {
            if (File.Exists(destino)) File.Delete(destino);
            return false;
        }
        Directory.CreateDirectory(pastaReferences);
        ArmazemDeVereditos.EscreverTrocando(destino, json);
        return true;
    }

    /// <summary>O título para somar itens acrescentados: sem acentos, em minúsculas, com os espaços repetidos reduzidos a um.</summary>
    public static string TituloNormalizado(string titulo)
    {
        ArgumentNullException.ThrowIfNull(titulo);
        var sb = new StringBuilder(titulo.Length);
        var espaco = false;
        foreach (var ch in titulo.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsWhiteSpace(ch)) { espaco = sb.Length > 0; continue; }
            if (espaco) { sb.Append(' '); espaco = false; }
            sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>O grupo mais visto (no empate, o mais recente) e, dentro dele, a seção mais vista.</summary>
    static (int? Grupo, int? Secao) MaisFrequente(List<(int Grupo, int? Secao)> locais)
    {
        if (locais.Count == 0) return (null, null);
        var grupo = locais.Select((l, n) => (l.Grupo, n)).GroupBy(x => x.Grupo)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(x => x.n)).First().Key;
        var secoes = locais.Select((l, n) => (l, n)).Where(x => x.l.Grupo == grupo && x.l.Secao is not null).ToList();
        int? secao = secoes.Count == 0 ? null
            : secoes.GroupBy(x => x.l.Secao!.Value).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(x => x.n)).First().Key;
        return (grupo, secao);
    }

    sealed class Soma
    {
        public int Relatorios, Mantidos, Editados, Removidos, Reclassificados, NoDespacho;
        public string? Redacao;
        public string Titulo = "";
        public readonly List<(int Grupo, int? Secao)> Locais = [];
    }

    sealed class SomaAcrescentada
    {
        public int Relatorios;
        public string Titulo = "", Providencia = "";
        public readonly List<(int Grupo, int? Secao)> Locais = [];
    }
}
