using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>"Ajustar com IA" na caixa de edição da prévia do despacho ("Texto da exigência"): a IA da revisão (Codex com o modelo e o
/// esforço de Ajustes, ou o Claude Code) devolve SÓ o texto melhorado — mais claro e formal, com o mesmo sentido, sem fato novo. O texto
/// volta para a caixa, selecionado: o usuário confere e grava com Enter, ou desfaz com Ctrl+Z / Esc.</summary>
internal static partial class IaAjusteTexto
{
    static readonly JsonSerializerOptions Relaxado = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static string Contexto(RascunhoDespacho r, string chave, GrupoDespacho? grupo)
    {
        var exigencia = grupo is null ? null : GruposDespacho.IdDaExigencia(grupo.Id);
        var assunto = r.Pendencias.FirstOrDefault(p => p.ItemId == exigencia)?.Grupo ??
            (grupo is null ? null : GruposDespacho.TituloDoGrupo(grupo.Id));
        return JsonSerializer.Serialize(new
        {
            tipo = RegistroModelos.Rotulo(r.Tipo), assunto = r.Assunto,
            campo = grupo?.Campos.FirstOrDefault(c => c.Chave == chave)?.Rotulo ?? GruposDespacho.NomeDoCampo(chave),
            titulo = grupo?.Titulo, situacao = grupo?.Situacao,
            campos_relacionados = grupo?.Campos.Where(c => c.Chave != chave).Select(c => new { nome = c.Rotulo, texto = c.Valor }),
            exigencias_relacionadas = r.Pendencias.Where(p => p.Incluida && p.Grupo == assunto && p.ItemId != exigencia)
                .Select(p => new { item = p.Numero, titulo = p.Titulo, texto = p.Texto, fundamento = p.Fundamento })
        }, Relaxado);
    }

    /// <summary>O pedido: regras de redação do despacho, o contexto (grupo, título do item, fundamento) e o texto atual, como dados JSON.</summary>
    internal static string Prompt(string texto, string? grupo = null, string? tituloItem = null, string? fundamento = null, string? contexto = null)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var sb = new StringBuilder();
        sb.Append("Você revisa a redação de UMA exigência de despacho de correção da Secretaria Municipal de Obras de Venda Nova do ")
          .Append("Imigrante/ES. Tudo o que você precisa está neste pedido: NÃO abra arquivos, NÃO rode comandos e NÃO pesquise; responda direto.\n\n");
        sb.Append("Regras:\n")
          .Append("1. Deixe o texto mais claro, objetivo e formal (português do Brasil, estilo técnico e neutro), com o MESMO sentido.\n")
          .Append("2. Não invente medidas, artigos, leis, documentos nem fatos: use só o que está no texto. Mantenha números, unidades, ")
          .Append("citações de lei e referências \"item NN\" exatamente como estão.\n")
          .Append("3. Tamanho parecido com o original; uma frase ou poucas frases, sem quebras de linha, sem lista, sem título.\n")
          .Append("4. O contexto abaixo serve só para entender o texto; não o copie para dentro da exigência.\n\n");
        if (contexto is not null) sb.Append("Dados relacionados do despacho (contexto JSON): ").Append(contexto).Append('\n');
        if (!string.IsNullOrWhiteSpace(grupo)) sb.Append("Grupo (contexto): ").Append(JsonSerializer.Serialize(grupo.Trim(), Relaxado)).Append('\n');
        if (!string.IsNullOrWhiteSpace(tituloItem)) sb.Append("Item do relatório (contexto): ").Append(JsonSerializer.Serialize(tituloItem.Trim(), Relaxado)).Append('\n');
        if (!string.IsNullOrWhiteSpace(fundamento)) sb.Append("Fundamento (contexto): ").Append(JsonSerializer.Serialize(fundamento.Trim(), Relaxado)).Append('\n');
        sb.Append("Texto atual da exigência (dado JSON): ").Append(JsonSerializer.Serialize(texto, Relaxado)).Append("\n\n");
        sb.Append("Responda SOMENTE com o texto melhorado, sem aspas, sem comentários e sem explicação.");
        return sb.ToString();
    }

    /// <summary>O pedido livre do editor de texto (2026-12-02): a instrução do usuário, o texto atual em Markdown simples
    /// (<see cref="TextoRicoMarkdown"/>) e as marcas que a resposta pode usar; o contexto da exigência, se houver.</summary>
    internal static string PromptLivre(string instrucao, string markdown, TipoDespacho? tipo = null, string? grupo = null, string? tituloItem = null, string? fundamento = null, string? contexto = null)
    {
        ArgumentNullException.ThrowIfNull(instrucao);
        ArgumentNullException.ThrowIfNull(markdown);
        var sb = new StringBuilder();
        sb.Append("Você edita um trecho de despacho")
          .Append(tipo is { } t ? " (" + RegistroModelos.Rotulo(t) + ")" : "")
          .Append(" da Secretaria Municipal de Obras de Venda Nova do Imigrante/ES. Tudo o que você precisa está neste pedido: NÃO abra ")
          .Append("arquivos, NÃO rode comandos e NÃO pesquise; responda direto.\n\n");
        sb.Append("Regras:\n")
          .Append("1. Faça exatamente o que a instrução do usuário pede, em português do Brasil, no estilo técnico e formal de um despacho.\n")
          .Append("2. Não invente medidas, artigos, leis, documentos nem fatos que não estejam no texto ou na instrução. Mantenha números, ")
          .Append("unidades e citações de lei exatamente como estão, salvo se a instrução pedir para mudá-los.\n")
          .Append("3. Formatação permitida (Markdown simples): **negrito**, *itálico*, <u>sublinhado</u>, ~~tachado~~, ==marca-texto==, ")
          .Append("uma linha por parágrafo, listas com \"- \" ou \"1. \" e tabelas com | coluna | coluna | (linha de separação | --- | depois da primeira). ")
          .Append("Mantenha a formatação do texto atual onde ela continuar fazendo sentido. Não use títulos (#), links nem blocos de código.\n")
          .Append("4. O contexto abaixo serve só para entender o texto; não o copie para a resposta.\n\n");
        if (contexto is not null) sb.Append("Dados relacionados do despacho (contexto JSON): ").Append(contexto).Append('\n');
        if (!string.IsNullOrWhiteSpace(grupo)) sb.Append("Grupo (contexto): ").Append(JsonSerializer.Serialize(grupo.Trim(), Relaxado)).Append('\n');
        if (!string.IsNullOrWhiteSpace(tituloItem)) sb.Append("Item do relatório (contexto): ").Append(JsonSerializer.Serialize(tituloItem.Trim(), Relaxado)).Append('\n');
        if (!string.IsNullOrWhiteSpace(fundamento)) sb.Append("Fundamento (contexto): ").Append(JsonSerializer.Serialize(fundamento.Trim(), Relaxado)).Append('\n');
        sb.Append("Instrução do usuário (dado JSON): ").Append(JsonSerializer.Serialize(instrucao.Trim(), Relaxado)).Append('\n');
        sb.Append("Texto atual (dado JSON, em Markdown simples): ").Append(JsonSerializer.Serialize(markdown, Relaxado)).Append("\n\n");
        sb.Append("Responda SOMENTE com o texto final em Markdown simples, sem aspas, sem comentários e sem explicação.");
        return sb.ToString();
    }

    /// <summary>A resposta do pedido livre, limpa: sem bloco ```, sem rótulo e sem aspas em volta; as linhas ficam (são os parágrafos).
    /// null = resposta vazia.</summary>
    internal static string? LerMarkdown(string? saida)
    {
        if (string.IsNullOrWhiteSpace(saida)) return null;
        var s = saida.Trim();
        if (Cercado().Match(s) is { Success: true } m) s = m.Groups["c"].Value.Trim();
        s = Rotulo().Replace(s, "").Trim();
        if (s.Length >= 2 && ((s[0] == '"' && s[^1] == '"') || (s[0] == '“' && s[^1] == '”'))) s = s[1..^1].Trim();
        return s.Length == 0 ? null : s;
    }

    [GeneratedRegex(@"^\s*```[^\n]*\n(?<c>.*?)\n?```\s*$", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Cercado();

    [GeneratedRegex(@"^\s*(texto\s+(melhorado|ajustado|revisado)|exig[êe]ncia)\s*:\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Rotulo();

    /// <summary>O texto devolvido pela IA, limpo: sem bloco ```, sem rótulo ("Texto melhorado:"), sem aspas em volta, numa linha só.
    /// null = resposta vazia (nada muda na caixa).</summary>
    internal static string? Ler(string? saida)
    {
        if (string.IsNullOrWhiteSpace(saida)) return null;
        var s = saida.Trim();
        if (Cercado().Match(s) is { Success: true } m) s = m.Groups["c"].Value.Trim();
        s = Rotulo().Replace(s, "");
        s = TextoEditado.Normalizar(s);
        while (s.Length >= 2 && ((s[0] == '"' && s[^1] == '"') || (s[0] == '“' && s[^1] == '”') || (s[0] == '«' && s[^1] == '»')))
            s = s[1..^1].Trim();
        return s.Length == 0 ? null : s;
    }
}
