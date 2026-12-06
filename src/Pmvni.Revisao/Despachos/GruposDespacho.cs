using System.Globalization;

namespace Pmvni.Revisao;

/// <summary>Como um campo aparece na janela do grupo: caixa de uma linha, editor de texto completo ou as caixas do tipo de obra.</summary>
public enum TipoCampoGrupo { Linha, Rico, Intervencao }

/// <summary>Um campo da janela do grupo: a chave do trecho (a mesma da edição na folha, <see cref="ConteudoDespacho.AplicarEdicao"/>), o
/// rótulo, o valor gravado (texto puro e, se houver, a formatação), o original do relatório (só nas exigências) e se difere do original.</summary>
public sealed record CampoGrupo(string Chave, string Rotulo, TipoCampoGrupo Tipo, string Valor, TextoRico? Rico, string? Original, bool Alterado);

/// <summary>O que a janela flutuante de um grupo do despacho mostra: o tipo e o título no cabeçalho, se o grupo aparece no despacho, a
/// situação do item do relatório (exigências) e os campos.</summary>
public sealed record GrupoDespacho(string Id, string Tipo, string Titulo, bool Visivel, string? Situacao, IReadOnlyList<CampoGrupo> Campos);

/// <summary>O sistema de grupos dos despachos (2026-12-06, pedido do usuário: "o mesmo sistema de grupos dos relatórios em todos os tipos
/// de despacho"). Cada bloco da folha pertence a um grupo; clicar nele abre a janela flutuante do grupo, com "No despacho: Aparece/Fora",
/// as ferramentas de edição e os campos. Os ids:
/// <list type="bullet">
/// <item><c>cabecalho</c>: o título "INFORMAÇÕES GERAIS", protocolo, requerente e assunto (todos os tipos);</item>
/// <item><c>exigencia:&lt;id&gt;</c>: uma exigência da correção (grupo, texto e fundamento);</item>
/// <item><c>titulo:&lt;título&gt;</c>: o título de um grupo de exigências (as exigências dele entram ou saem juntas);</item>
/// <item><c>paragrafo:&lt;id&gt;</c>: um parágrafo fixo do corpo (fechamento da correção, parágrafos da aprovação);</item>
/// <item><c>bloco:&lt;n&gt;</c>: um parágrafo do corpo da retirada, da devolução e do uso geral (o índice no modelo, com o fecho);</item>
/// <item><c>destinatario</c>: o "AO PROFISSIONAL RESPONSÁVEL:" da correção e da aprovação.</item>
/// </list>
/// Todo texto de um grupo se edita no editor completo (2026-12-06): os valores, os campos de uma linha (<see cref="ConteudoDespacho.EmUmaLinha"/>)
/// e o texto fixo do modelo (<see cref="ConteudoDespacho.ChaveTexto"/>). A data e a assinatura ficam fora dos grupos.</summary>
public static class GruposDespacho
{
    public const string Cabecalho = "cabecalho";
    public const string Destinatario = "destinatario";

    public static string Exigencia(string itemId) => "exigencia:" + itemId;
    public static string Titulo(string titulo) => "titulo:" + titulo;
    public static string Paragrafo(string idFixo) => "paragrafo:" + idFixo;
    public static string Bloco(int indice) => "bloco:" + indice.ToString(CultureInfo.InvariantCulture);

    public static string? IdDaExigencia(string grupo) =>
        grupo.StartsWith("exigencia:", StringComparison.Ordinal) ? grupo["exigencia:".Length..] : null;

    public static string? TituloDoGrupo(string grupo) =>
        grupo.StartsWith("titulo:", StringComparison.Ordinal) ? grupo["titulo:".Length..] : null;

    public static int? IndiceDoBloco(string grupo) =>
        grupo.StartsWith("bloco:", StringComparison.Ordinal) && int.TryParse(grupo.AsSpan("bloco:".Length), NumberStyles.None, CultureInfo.InvariantCulture, out var i) ? i : null;

    /// <summary>Um parágrafo do corpo (fixo ou do formulário): só ele usa a lista de ocultos do rascunho.</summary>
    public static bool EhParagrafo(string grupo) =>
        grupo == Destinatario || grupo.StartsWith("paragrafo:", StringComparison.Ordinal) || IndiceDoBloco(grupo) is not null;

    /// <summary>O nome de um campo editável (rótulo da caixa e da dica na folha).</summary>
    public static string NomeDoCampo(string chave) => chave switch
    {
        "cabecalho:protocolo" => "Protocolo nº",
        "cabecalho:requerente" => "Requerente",
        "cabecalho:assunto" => "Assunto",
        "cabecalho:destinatario" => "Destinatário",
        "cabecalho:data" => "Data (por extenso)",
        ConteudoDespacho.ChaveIntervencao => "Tipo de obra",
        ConteudoDespacho.ChaveArea => "Área total a construir (m², ex.: 210,52)",
        _ when chave.StartsWith("formulario:", StringComparison.Ordinal) => chave["formulario:".Length..],
        _ when chave.StartsWith("corpo:", StringComparison.Ordinal) => "Texto do despacho",
        _ when chave.StartsWith("grupo:", StringComparison.Ordinal) => "Título do grupo",
        _ when ConteudoDespacho.IndiceDoTexto(chave) is not null => "Texto do modelo",
        _ when chave.EndsWith(":fundamento", StringComparison.Ordinal) => "Fundamento",
        _ when chave.EndsWith(":grupo", StringComparison.Ordinal) => "Grupo",
        _ => "Texto da exigência",
    };

    /// <summary>A descrição da janela do grupo <paramref name="grupo"/> a partir da prévia (com os ocultos) e do rascunho; null = o grupo
    /// não existe mais (a exigência foi apagada pela IA, o título mudou).</summary>
    public static GrupoDespacho? Descrever(IReadOnlyList<ParagrafoPrevia> previa, RascunhoDespacho r, string grupo)
    {
        ArgumentNullException.ThrowIfNull(previa);
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(grupo);
        CampoGrupo Linha(string chave, string valor, string? rotulo = null) =>
            new(chave, rotulo ?? NomeDoCampo(chave), TipoCampoGrupo.Linha, valor, null, null, r.CampoAlterado(chave));

        if (grupo == Cabecalho)
        {
            var doCabecalho = previa.Where(p => p.Grupo == Cabecalho).ToList();
            var titulo = doCabecalho.FirstOrDefault(p => p.Estilo == EstiloPrevia.Titulo || p.Chave is { } c && ConteudoDespacho.IndiceDoTexto(c) is not null)?.Texto.Trim();
            return new GrupoDespacho(grupo, "Cabeçalho", string.IsNullOrEmpty(titulo) ? "Informações gerais" : Capitalizar(titulo), r.CabecalhoVisivel, null,
                Campos(doCabecalho, r));
        }
        if (grupo == Destinatario)
        {
            var paragrafos = previa.Where(p => p.Grupo == Destinatario).ToList();
            if (paragrafos.Count == 0) return null;
            return new GrupoDespacho(grupo, "Destinatário", Capitalizar(paragrafos[0].Texto.Trim().TrimEnd(':')), r.GrupoVisivel(grupo), null, Campos(paragrafos, r));
        }
        if (IdDaExigencia(grupo) is { } id)
        {
            if (r.Pendencias.FirstOrDefault(p => p.ItemId == id) is not { } p) return null;
            var chave = "exigencia:" + id;
            var manual = id.StartsWith("manual-", StringComparison.Ordinal);
            var tipo = manual ? "Exigência escrita no despacho" : "Exigência · Item " + p.Numero.ToString("D2", CultureInfo.InvariantCulture);
            var titulo = p.Titulo.Length > 0 ? p.Titulo : Resumo(p.Texto, "Exigência nova");
            // A exigência escrita no despacho não tem original (do relatório) a restaurar: nunca sai como "Alterado".
            return new GrupoDespacho(grupo, tipo, titulo, p.Incluida, manual ? null : p.Situacao,
            [
                Linha(chave + ":grupo", p.Grupo) with { Alterado = !manual && r.CampoAlterado(chave + ":grupo") },
                new(chave + ":texto", "Texto da exigência", TipoCampoGrupo.Rico, p.Texto, r.Rico(chave + ":texto", p.Texto),
                    manual || p.TextoOriginal.Length == 0 ? null : p.TextoOriginal, !manual && r.CampoAlterado(chave + ":texto")),
                Linha(chave + ":fundamento", p.Fundamento) with
                {
                    Original = manual || p.FundamentoOriginal.Length == 0 ? null : p.FundamentoOriginal,
                    Alterado = !manual && r.CampoAlterado(chave + ":fundamento"),
                },
            ]);
        }
        if (TituloDoGrupo(grupo) is { } t)
        {
            if (!r.Pendencias.Any(p => p.Grupo == t)) return null;
            return new GrupoDespacho(grupo, "Grupo de exigências", t.Length > 0 ? t : "Grupo sem título", r.GrupoVisivel(grupo), null,
                [new CampoGrupo("grupo:" + t, NomeDoCampo("grupo:" + t), TipoCampoGrupo.Rico, t, r.Rico("grupo:" + t, t), null, r.CampoAlterado("grupo:" + t))]);
        }
        var doGrupo = previa.Where(p => p.Grupo == grupo).ToList();
        if (doGrupo.Count == 0) return null;
        var campos = Campos(doGrupo, r);
        // Vários trechos do mesmo tipo no parágrafo (o texto da aprovação partido pelo tipo de obra e pela área): numerados.
        foreach (var repetidos in campos.GroupBy(x => x.Rotulo).Where(g => g.Count() > 1).ToList())
        {
            var n = 0;
            foreach (var x in repetidos.ToList()) campos[campos.IndexOf(x)] = x with { Rotulo = x.Rotulo + " (" + (++n).ToString(CultureInfo.InvariantCulture) + ")" };
        }
        var texto = string.Join(" ", doGrupo.Select(p => p.Texto.Trim())).Trim();
        return new GrupoDespacho(grupo, "Parágrafo do despacho", Resumo(texto, "Parágrafo"), r.GrupoVisivel(grupo), null, campos);
    }

    /// <summary>Os campos dos parágrafos de um grupo, na ordem da folha: cada trecho editável uma vez. O tipo de obra é das caixas; o resto
    /// se edita no editor completo (o que aceita formatação) ou numa caixa de uma linha. O texto fixo do modelo é rotulado "Título" quando
    /// é um título (maiúsculas, curto).</summary>
    static List<CampoGrupo> Campos(IEnumerable<ParagrafoPrevia> paragrafos, RascunhoDespacho r)
    {
        var campos = new List<CampoGrupo>();
        foreach (var trecho in paragrafos.SelectMany(p => p.TrechosOuTexto).Where(x => x.Chave is not null))
        {
            var c = trecho.Chave!;
            if (campos.Any(x => x.Chave == c)) continue;
            var valor = trecho.Valor ?? "";
            var rotulo = ConteudoDespacho.IndiceDoTexto(c) is not null && EhTitulo(valor) ? "Título" : NomeDoCampo(c);
            campos.Add(c == ConteudoDespacho.ChaveIntervencao ? new CampoGrupo(c, rotulo, TipoCampoGrupo.Intervencao, r.TextoIntervencao, null, null, false)
                : ConteudoDespacho.AceitaFormatacao(c) ? new CampoGrupo(c, rotulo, TipoCampoGrupo.Rico, valor, trecho.Rico, trecho.Original, r.CampoAlterado(c))
                : new CampoGrupo(c, rotulo, TipoCampoGrupo.Linha, valor, null, null, r.CampoAlterado(c)));
        }
        return campos;
    }

    static bool EhTitulo(string texto) =>
        texto.Length is > 0 and <= 80 && !texto.Contains('\n') && texto.Any(char.IsLetter) && texto == texto.ToUpper(CultureInfo.GetCultureInfo("pt-BR"));

    /// <summary>As primeiras palavras do texto (até ~70 caracteres), para o título da janela.</summary>
    internal static string Resumo(string texto, string vazio)
    {
        var t = TextoEditado.Normalizar(texto ?? "");
        if (t.Length == 0) return vazio;
        if (t.Length <= 70) return t;
        var corte = t.LastIndexOf(' ', 70);
        return t[..(corte > 30 ? corte : 70)].TrimEnd(',', ';', ':', '.') + "…";
    }

    /// <summary>"INFORMAÇÕES GERAIS" → "Informações gerais".</summary>
    static string Capitalizar(string texto)
    {
        var t = texto.ToLower(CultureInfo.GetCultureInfo("pt-BR"));
        return t.Length == 0 ? t : char.ToUpper(t[0], CultureInfo.GetCultureInfo("pt-BR")) + t[1..];
    }
}
