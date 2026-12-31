using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Pmvni.Revisao;

/// <summary>Validação do DOCX gerado contra o modelo do kit (desenho §10.6), antes de qualquer gravação.</summary>
public static class ValidacaoDespacho
{
    static readonly XNamespace W = PreenchimentoDocx.W;

    /// <summary>Porta de <c>validate()</c> do <c>validate_template_fidelity.py</c> do kit, com as mesmas mensagens: partes fixas idênticas,
    /// seções preservadas, fontes e tamanhos diretos só com valores que o modelo já tem, tabelas iguais.</summary>
    public static IReadOnlyList<string> Comparar(byte[] modelo, byte[] documento) => Comparar(modelo, documento, null);

    /// <param name="tamanhosDoEditor">Os tamanhos de letra (pt) escolhidos no editor de texto do despacho (<see cref="DespachoFinal.TamanhosDoEditor"/>):
    /// o <c>w:sz</c>/<c>w:szCs</c> deles é aceito além dos que o modelo já tem.</param>
    public static IReadOnlyList<string> Comparar(byte[] modelo, byte[] documento, IEnumerable<double>? tamanhosDoEditor, IEnumerable<string>? fontesDoEditor = null)
    {
        ArgumentNullException.ThrowIfNull(modelo);
        ArgumentNullException.ThrowIfNull(documento);
        var erros = new List<string>();
        try
        {
            var fonte = Entradas(modelo);
            // O rodapé pode vir também com o único ajuste que o preenchimento faz nele (2026-12-06): cada parágrafo numa linha
            // (PreenchimentoDocx.AjustarRodapes, determinístico). Qualquer outra mudança no rodapé continua sendo erro.
            var ajustadas = Entradas(PreenchimentoDocx.AjustarRodapes(modelo));
            var saida = Entradas(documento);
            var xmlFonte = Xml(fonte[PreenchimentoDocx.Documento]);
            var xmlSaida = Xml(saida[PreenchimentoDocx.Documento]);

            foreach (var (nome, bytes) in fonte)
            {
                var fixa = nome is "word/styles.xml" or "word/fontTable.xml" or "word/numbering.xml"
                           || nome.StartsWith("word/theme/", StringComparison.Ordinal) || nome.StartsWith("word/media/", StringComparison.Ordinal)
                           || (CabecalhoOuRodape(nome) && nome.EndsWith(".xml", StringComparison.Ordinal));
                if (fixa && !MesmaParte(saida, nome, bytes, ajustadas))
                    erros.Add("Componente original alterado/ausente: " + nome);
            }

            var secoesFonte = xmlFonte.Descendants(W + "sectPr").Select(Serializar).ToList();
            var secoesSaida = xmlSaida.Descendants(W + "sectPr").Select(Serializar).ToList();
            // Única diferença aceita (correção de 2026-11-16): a margem de cima que o editor corrige quando a do modelo deixa o corpo por
            // cima da faixa do cabeçalho; qualquer outro valor, ou outra mudança na seção, continua sendo erro.
            var secoesCorrigidas = SecoesComMargemCorrigida(modelo, xmlFonte);
            if (secoesSaida.Count < secoesFonte.Count || secoesSaida.Any(s => !secoesFonte.Contains(s) && !secoesCorrigidas.Contains(s)))
                erros.Add("Seções, margens, formato, orientação ou vínculos de cabeçalho/rodapé alterados.");

            var tags = new[] { "rFonts", "sz", "szCs" };
            var permitidos = tags.ToDictionary(t => t, _ => new HashSet<string>(StringComparer.Ordinal));
            foreach (var (nome, bytes) in fonte.Concat(ajustadas.Where(a => CabecalhoOuRodape(a.Key))))
            {
                if (!(nome == "word/styles.xml" || nome == PreenchimentoDocx.Documento || (CabecalhoOuRodape(nome) && nome.EndsWith(".xml", StringComparison.Ordinal))))
                    continue;
                var x = nome == PreenchimentoDocx.Documento ? xmlFonte : Xml(bytes);
                foreach (var t in tags)
                    foreach (var e in x.Descendants(W + t)) permitidos[t].Add(Atributos(e));
            }
            foreach (var nome in fontesDoEditor ?? []) permitidos["rFonts"].Add(Atributos(TextoRicoDocx.FonteDoEditor(nome)));
            foreach (var pt in tamanhosDoEditor ?? [])
                foreach (var t in new[] { "sz", "szCs" })
                    permitidos[t].Add(Atributos(new XElement(W + t, new XAttribute(W + "val", TextoRicoDocx.MeiosPontos(pt)))));
            foreach (var t in tags)
                if (xmlSaida.Descendants(W + t).Any(e => !permitidos[t].Contains(Atributos(e))))
                    erros.Add("Fonte ou tamanho direto não existente no template: " + t);

            if (!TabelasPreservadas(xmlFonte, xmlSaida))
                erros.Add("Estrutura, propriedades ou colunas das tabelas originais alteradas.");
        }
        catch (Exception e) when (e is InvalidDataException or IOException or KeyNotFoundException or XmlException)
        {
            erros.Add("Não foi possível comparar os DOCX: " + e.Message);
        }
        return erros;
    }

    // Captura lacunas do modelo (XX/XXXX, XX,XX, XX.XX, XXXX) sem bloquear numerais romanos (XX, XXI, XXII, XXIV, XXX).
    static readonly Regex LacunaXx = new(@"(?<![A-Za-zÀ-ÿ])(?:XXXX+|XX(?:[/.,:\-]XX+)+)(?![A-Za-zÀ-ÿ])", RegexOptions.Compiled);

    /// <summary>Conferência do conteúdo: nenhum resto do modelo, os valores congelados presentes (na ordem), a linha em branco antes da
    /// assinatura e toda parte ≠ <c>word/document.xml</c> igual à do modelo.</summary>
    public static IReadOnlyList<string> Conteudo(byte[] modelo, byte[] documento, DespachoFinal d)
    {
        ArgumentNullException.ThrowIfNull(modelo);
        ArgumentNullException.ThrowIfNull(documento);
        ArgumentNullException.ThrowIfNull(d);
        var erros = new List<string>();
        try
        {
            var fonte = Entradas(modelo);
            // O rodapé pode vir também com o único ajuste que o preenchimento faz nele (2026-12-06): cada parágrafo numa linha
            // (PreenchimentoDocx.AjustarRodapes, determinístico). Qualquer outra mudança no rodapé continua sendo erro.
            var ajustadas = Entradas(PreenchimentoDocx.AjustarRodapes(modelo));
            var saida = Entradas(documento);
            if (d.ValoresFormulario is { } campos)
            {
                var formulario = new FormularioDespacho(modelo);
                var esperado = formulario.Preencher(campos, d.FormularioRico, d.ParagrafosOcultos, d.TextosDoModelo);
                var gerado = PreenchimentoDocx.LerDocumento(documento);
                if (!XNode.DeepEquals(PreenchimentoDocx.LerDocumento(esperado), gerado))
                    erros.Add("Os campos do despacho diferem da prévia conferida.");
                if (!BlocosNaOrdem(gerado, formulario.BlocosFormatados(d)))
                    erros.Add("A ordem dos parágrafos ou das tabelas do formulário difere da prévia conferida.");
            }
            else
            {
                var textos = Xml(saida[PreenchimentoDocx.Documento]).Root!.Element(W + "body")!.Elements()
                    .Where(e => e.Name == W + "p" || e.Name == W + "tbl").Select(TextoRicoDocx.TextoBloco).ToList();

                foreach (var resto in new[] { PreenchimentoDocx.MarcaData, "[ ]", "{{", TextosFixos.LacunaIntervencao, TextosFixos.LacunaArea })
                    if (textos.Any(t => t.Contains(resto, StringComparison.Ordinal)))
                        erros.Add("Texto do modelo não preenchido: " + resto);
                if (textos.Any(t => LacunaXx.IsMatch(t)))
                    erros.Add("Texto do modelo não preenchido: XX");

                void Valor(string rotulo, string nome, string valor, string chave)
                {
                    var p = textos.FirstOrDefault(t => t.TrimStart().StartsWith(rotulo, StringComparison.Ordinal));
                    if (d.CamposCabecalhoOcultos.Contains(chave))
                    {
                        if (p is not null) erros.Add("O campo excluído continua no despacho: " + nome + ".");
                        return;
                    }
                    if (valor.Length == 0 || p is null || !p.Contains(valor, StringComparison.Ordinal)) erros.Add("O despacho não traz o valor de " + nome + ".");
                }
                // O cabeçalho fora do despacho (2026-12-06): os rótulos não podem estar lá; dentro, cada um com o valor.
                if (d.CabecalhoOculto)
                {
                    if (textos.Any(t => t.TrimStart().StartsWith(PreenchimentoDocx.RotuloProtocolo, StringComparison.Ordinal)))
                        erros.Add("O cabeçalho foi tirado do despacho, mas o protocolo continua nele.");
                }
                else
                {
                    Valor(PreenchimentoDocx.RotuloProtocolo, "Protocolo nº", d.Protocolo, "cabecalho:protocolo");
                    Valor(PreenchimentoDocx.RotuloRequerente, "Requerente", d.Requerente, "cabecalho:requerente");
                    Valor(PreenchimentoDocx.RotuloAssunto, "Assunto", d.Assunto, "cabecalho:assunto");
                }
                if (!d.DestinatarioOculto)
                {
                    var destinatario = d.Destinatario ?? PreenchimentoDocx.LerModelo(modelo, d.Tipo).Paragrafos
                        .Single(p => p.Papel == PapelParagrafo.Destinatario).Texto;
                    if (!textos.Contains(destinatario)) erros.Add("O despacho não traz o valor de Destinatário.");
                }
                if (!textos.Any(t => t.Contains(d.DataPorExtenso, StringComparison.Ordinal))) erros.Add("O despacho não traz o valor de data.");

                var cursor = 0;
                var numero = 0;
                int Achar(string texto)
                {
                    for (var i = cursor; i < textos.Count; i++)
                        if (textos[i] == texto) return i;
                    return -1;
                }
                // Texto formatado: os parágrafos dele em seguida, a partir do primeiro (o último devolvido).
                int AcharSequencia(IReadOnlyList<string> esperados)
                {
                    if (esperados.Count == 0) return -1;
                    for (var i = cursor; i <= textos.Count - esperados.Count; i++)
                        if (textos[i] == esperados[0] && textos.Skip(i).Take(esperados.Count).SequenceEqual(esperados))
                            return i + esperados.Count - 1;
                    return -1;
                }
                foreach (var g in d.Grupos)
                {
                    var titulo = Achar(g.Titulo);
                    if (titulo >= 0) cursor = titulo + 1;
                    for (var n = 0; n < g.Exigencias.Count; n++)
                    {
                        var e = g.Exigencias[n];
                        var num = ConteudoDespacho.MarcadorExigencia(++numero, d.ExigenciasComBolinhas);
                        var i = titulo < 0 ? -1
                            : e.Rico is { } rico ? AcharSequencia(TextoRicoDocx.Textos(rico, num, e.Fundamento))
                            : Achar(num + e.Texto + e.Fundamento);
                        if (i < 0) erros.Add("O despacho não traz a exigência " + (n + 1) + " do grupo " + g.Titulo + ".");
                        else cursor = i + 1;
                    }
                }
                for (var n = 0; n < d.Corpo.Count; n++)
                {
                    var i = d.CorpoRico?[n] is { } rico ? AcharSequencia(TextoRicoDocx.Textos(rico)) : Achar(d.Corpo[n]);
                    if (i < 0) erros.Add("O despacho não traz o parágrafo " + (n + 1) + " do corpo.");
                    else cursor = i + 1;
                }

                var linha = textos.FindIndex(t => t.Trim().Length >= 10 && t.Trim().All(c => c == '_'));
                if (linha <= 0 || textos[linha - 1].Trim().Length != 0) erros.Add("Falta a linha em branco antes da assinatura.");

            }

            foreach (var (nome, bytes) in fonte)
                if (nome != PreenchimentoDocx.Documento && !MesmaParte(saida, nome, bytes, ajustadas))
                    erros.Add("Parte do modelo alterada: " + nome);
            foreach (var nome in saida.Keys.Where(n => !fonte.ContainsKey(n)))
                erros.Add("Parte do modelo alterada: " + nome);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or KeyNotFoundException or XmlException or NullReferenceException)
        {
            erros.Add("Não foi possível comparar os DOCX: " + e.Message);
        }
        return erros;
    }

    /// <summary>As seções do modelo como ficam com a margem de cima corrigida (<see cref="PreenchimentoDocx.MargemDeCimaCorrigida"/>);
    /// vazio quando o modelo não precisa de correção.</summary>
    static List<string> SecoesComMargemCorrigida(byte[] modelo, XDocument xmlFonte)
    {
        LayoutDespacho l;
        try { l = LayoutDespacho.Ler(modelo); }
        catch (ModeloForaDoPadraoException) { return []; }
        if (PreenchimentoDocx.MargemDeCimaCorrigida(l) is not { } topo) return [];
        var original = PreenchimentoDocx.MargemDeCimaDoModelo(l);
        var lista = new List<string>();
        foreach (var mar in xmlFonte.Descendants(W + "sectPr").Select(s => s.Element(W + "pgMar")).Where(m => (string?)m?.Attribute(W + "top") == original).ToList())
        {
            // Serializada no próprio documento (mesmas declarações de namespace da seção de saída) e desfeita em seguida.
            mar!.SetAttributeValue(W + "top", topo);
            lista.Add(Serializar(mar.Parent));
            mar.SetAttributeValue(W + "top", original);
        }
        return lista;
    }

    static bool CabecalhoOuRodape(string nome) =>
        nome.StartsWith("word/header", StringComparison.Ordinal) || nome.StartsWith("word/footer", StringComparison.Ordinal);

    /// <summary>Entradas do ZIP (nome → conteúdo descomprimido), na ordem; nome repetido: a última vence (como o <c>zipfile</c>).</summary>
    /// <summary>A parte do documento igual à do modelo; no rodapé vale também a do modelo com o ajuste de uma linha
    /// (<see cref="PreenchimentoDocx.AjustarRodapes"/>, 2026-12-06).</summary>
    static bool MesmaParte(Dictionary<string, byte[]> saida, string nome, byte[] doModelo, Dictionary<string, byte[]> ajustadas) =>
        saida.TryGetValue(nome, out var b)
        && (b.AsSpan().SequenceEqual(doModelo) || (ajustadas.TryGetValue(nome, out var a) && b.AsSpan().SequenceEqual(a)));

    static Dictionary<string, byte[]> Entradas(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        var d = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var e in zip.Entries)
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            d[e.FullName] = ms.ToArray();
        }
        return d;
    }

    static XDocument Xml(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return XDocument.Load(ms, LoadOptions.None);
    }

    static string Serializar(XElement? e) => e is null ? "" : e.ToString(SaveOptions.DisableFormatting);

    /// <summary>Os atributos (sem as declarações de namespace) ordenados, como <c>tuple(sorted(e.attrib.items()))</c>.</summary>
    static string Atributos(XElement e) =>
        string.Join("\u0001", e.Attributes().Where(a => !a.IsNamespaceDeclaration).Select(a => a.Name + "=" + a.Value).Order(StringComparer.Ordinal));

    // Tabelas fixas são copiadas integralmente, inclusive células e tabelas aninhadas.
    // Pode haver tabelas do editor antes ou entre elas, sem trocar a ordem das originais.
    static bool TabelasPreservadas(XDocument fonte, XDocument saida)
    {
        static IEnumerable<XElement> Originais(XDocument doc) =>
            doc.Descendants(W + "tbl").Where(t => !t.Ancestors(W + "tbl").Any());
        using var geradas = Originais(saida).GetEnumerator();
        foreach (var tabela in Originais(fonte))
        {
            do { if (!geradas.MoveNext()) return false; }
            while (!XNode.DeepEquals(tabela, geradas.Current));
        }
        return true;
    }

    // Confira diretamente contra os blocos congelados, sem depender da expansão dos runs
    // do modelo. Só o primeiro e o último parágrafo podem compartilhar texto com o modelo.
    static bool BlocosNaOrdem(XDocument doc, IEnumerable<TextoRico> campos)
    {
        var textos = doc.Root!.Element(W + "body")!.Elements().Where(e => e.Name == W + "p" || e.Name == W + "tbl")
            .Select(TextoRicoDocx.TextoBloco).ToList();
        var cursor = 0;
        foreach (var rico in campos)
        {
            if (rico.Paragrafos.Count == 1 && rico.Paragrafos[0].Tabela is null) continue;
            var blocos = TextoRicoDocx.Textos(rico);
            bool Confere(int i)
            {
                var atual = textos[cursor + i];
                if (rico.Paragrafos[i].Tabela is not null) return atual == blocos[i];
                if (i == 0) return atual.EndsWith(blocos[i], StringComparison.Ordinal);
                if (i == blocos.Count - 1) return atual.StartsWith(blocos[i], StringComparison.Ordinal);
                return atual == blocos[i];
            }
            while (cursor + blocos.Count <= textos.Count && !Enumerable.Range(0, blocos.Count).All(Confere)) cursor++;
            if (cursor + blocos.Count > textos.Count) return false;
            cursor += blocos.Count - (rico.Paragrafos[^1].Tabela is null ? 1 : 0);
        }
        return true;
    }
}
