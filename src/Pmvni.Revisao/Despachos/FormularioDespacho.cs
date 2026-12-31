using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Pmvni.Revisao;

public sealed class FormularioDespacho
{
    static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    static readonly Regex Campo = new(@"\[([^\[\]\r\n]+)\]|^(?:USO GERAL|INSIRA AQUI O TEXTO DO DESPACHO)$");
    static string NomeCampo(Match marca) => marca.Value switch
    {
        "USO GERAL" => "Título",
        "INSIRA AQUI O TEXTO DO DESPACHO" => "Texto",
        _ => marca.Groups[1].Value
    };
    const string Parte = "word/document.xml";
    readonly byte[] modelo;
    public IReadOnlyList<string> Campos { get; }

    /// <summary>O texto de cada parágrafo do corpo do modelo (com o fecho), na ordem: o índice é o do grupo <c>bloco:&lt;n&gt;</c>.</summary>
    public IReadOnlyList<string> Paragrafos { get; }

    /// <summary>Os parágrafos do grupo do cabeçalho: os com [Protocolo], [Requerente] ou [Assunto] e o título logo antes deles
    /// ("INFORMAÇÕES GERAIS").</summary>
    public IReadOnlySet<int> IndicesDoCabecalho { get; }

    /// <summary>O parágrafo da data (o primeiro com [Data]); −1 = nenhum.</summary>
    public int IndiceDaData { get; }

    readonly IReadOnlyList<IReadOnlyList<string>> camposPorParagrafo;
    readonly HashSet<(int Indice, string Campo)> camposEmNegrito = [];

    public FormularioDespacho(byte[] modelo)
    {
        modelo = ComFecho(modelo);
        this.modelo = modelo;
        using var pacote = new ZipArchive(new MemoryStream(modelo));
        // DOCX sem o corpo: InvalidDataException (o tipo fica indisponível), não uma NullReferenceException solta.
        using var stream = (pacote.GetEntry(Parte) ?? throw new InvalidDataException("O modelo não tem " + Parte + ".")).Open();
        var xml = XDocument.Load(stream);
        // A prévia e as chaves de edição são indexadas pelos parágrafos diretos do corpo.
        // Um campo de célula ficaria obrigatório sem que o usuário pudesse preenchê-lo.
        foreach (var p in xml.Descendants(W + "p").Where(p => p.Ancestors(W + "tbl").Any()))
            if (Campo.Match(PreenchimentoDocx.Texto(p)) is { Success: true } marca)
                throw new InvalidDataException($"O campo {marca.Value} está em uma tabela. Mova-o para um parágrafo do corpo do modelo.");
        Campos = xml.Descendants(W + "t").SelectMany(t => Campo.Matches(t.Value))
            .Select(NomeCampo).Distinct().ToArray();
        if (Campos.Count == 0) throw new InvalidDataException("O modelo não contém campos editáveis.");
        var ps = xml.Root?.Element(W + "body")?.Elements(W + "p").ToList() ?? [];
        Paragrafos = ps.Select(PreenchimentoDocx.Texto).ToList();
        camposPorParagrafo = ps.Select(p => (IReadOnlyList<string>)p.Descendants(W + "t").SelectMany(t => Campo.Matches(t.Value)).Select(NomeCampo).Distinct().ToList()).ToList();
        // Nos parágrafos mistos (por exemplo “Assunto: [Assunto]”) só o valor recebe o negrito do modelo.
        for (var i = 0; i < ps.Count; i++)
            foreach (var t in ps[i].Elements(W + "r").Where(PreenchimentoDocx.RunNegrito).Elements(W + "t"))
                foreach (Match m in Campo.Matches(t.Value)) camposEmNegrito.Add((i, NomeCampo(m)));
        var cabecalho = new SortedSet<int>(Enumerable.Range(0, ps.Count)
            .Where(i => camposPorParagrafo[i].Any(c => c is "Protocolo" or "Requerente" or "Assunto")));
        if (cabecalho.Count > 0 && cabecalho.Min > 0 && Paragrafos[cabecalho.Min - 1].Trim().Length > 0) cabecalho.Add(cabecalho.Min - 1);
        IndicesDoCabecalho = cabecalho;
        IndiceDaData = Enumerable.Range(0, ps.Count).FirstOrDefault(i => camposPorParagrafo[i].Contains("Data"), -1);
        if (IndiceDaData < 0) throw new InvalidDataException("O fecho do modelo não contém o campo [Data].");
    }

    /// <summary>Os parágrafos do corpo que são grupos (<c>bloco:&lt;n&gt;</c>): os não vazios depois do cabeçalho e antes da data.</summary>
    internal string ChaveLinhaCabecalho(int indice) => camposPorParagrafo[indice].FirstOrDefault() is { } campo
        ? ChaveDoCampo(campo) : ConteudoDespacho.ChaveTexto(indice);

    public IEnumerable<int> Blocos()
    {
        var inicio = IndicesDoCabecalho.Count > 0 ? IndicesDoCabecalho.Max() + 1 : 0;
        var fim = IndiceDaData >= 0 ? IndiceDaData : Paragrafos.Count;
        return Enumerable.Range(inicio, Math.Max(0, fim - inicio)).Where(i => Paragrafos[i].Trim().Length > 0);
    }

    /// <summary>O campo só aparece em parágrafos de <paramref name="ocultos"/> (fora do despacho): não precisa ser preenchido.</summary>
    public bool SoEm(string campo, IReadOnlySet<int> ocultos)
    {
        ArgumentNullException.ThrowIfNull(ocultos);
        if (ocultos.Count == 0) return false;
        var onde = Enumerable.Range(0, camposPorParagrafo.Count).Where(i => camposPorParagrafo[i].Contains(campo)).ToList();
        return onde.Count > 0 && onde.All(ocultos.Contains);
    }

    internal IEnumerable<TextoRico> BlocosFormatados(DespachoFinal d)
    {
        var editaveis = Blocos().ToHashSet();
        for (var i = 0; i < Paragrafos.Count; i++)
        {
            if (d.ParagrafosOcultos?.Contains(i) == true) continue;
            if (editaveis.Contains(i) && d.TextosDoModelo?.GetValueOrDefault(i) is { } substituto)
            {
                yield return substituto;
                continue;
            }
            foreach (Match marca in Campo.Matches(Paragrafos[i]))
                if (d.FormularioRico?.GetValueOrDefault(NomeCampo(marca)) is { } rico) yield return rico;
        }
    }

    /// <summary>O fecho que todo despacho precisa para a assinatura digital, igual ao dos modelos de Correção e Aprovação do kit: a data à
    /// direita, a linha "____" (onde a assinatura visível é posta) e, centralizados, o nome em negrito, a profissão, o registro e a matrícula
    /// (os dois em corpo 9), trocados pelos do profissional dos Ajustes. Só os parágrafos; a seção, o cabeçalho e o rodapé ficam os do modelo.</summary>
    static readonly string[] Fecho =
    [
        """<w:p><w:pPr><w:spacing w:before="200" w:after="320" w:line="360" w:lineRule="auto"/><w:jc w:val="both"/></w:pPr></w:p>""",
        """<w:p><w:pPr><w:spacing w:before="240" w:after="520" w:line="360" w:lineRule="auto"/><w:jc w:val="right"/></w:pPr><w:r><w:rPr><w:sz w:val="24"/></w:rPr><w:t xml:space="preserve">Venda Nova do Imigrante/ES, </w:t></w:r><w:r><w:rPr><w:sz w:val="24"/></w:rPr><w:t>[Data]</w:t></w:r></w:p>""",
        """<w:p><w:pPr><w:spacing w:before="200" w:after="320" w:line="360" w:lineRule="auto"/><w:jc w:val="both"/></w:pPr></w:p>""",
        """<w:p><w:pPr><w:keepNext/><w:spacing w:line="360" w:lineRule="auto"/><w:jc w:val="center"/></w:pPr><w:r><w:t>___________________________________</w:t></w:r></w:p>""",
        """<w:p><w:pPr><w:keepNext/><w:spacing w:line="360" w:lineRule="auto"/><w:jc w:val="center"/><w:rPr><w:b/><w:bCs/></w:rPr></w:pPr><w:bookmarkStart w:id="29001" w:name="AssinaturaNomeProfissional"/><w:r><w:rPr><w:b/><w:bCs/></w:rPr><w:t>NOME DO PROFISSIONAL</w:t></w:r><w:bookmarkEnd w:id="29001"/></w:p>""",
        """<w:p><w:pPr><w:keepNext/><w:spacing w:line="360" w:lineRule="auto"/><w:jc w:val="center"/></w:pPr><w:r><w:t>PROFISSÃO</w:t></w:r></w:p>""",
        """<w:p><w:pPr><w:keepNext/><w:spacing w:line="360" w:lineRule="auto"/><w:jc w:val="center"/><w:rPr><w:sz w:val="18"/><w:szCs w:val="18"/></w:rPr></w:pPr><w:r><w:rPr><w:sz w:val="18"/><w:szCs w:val="18"/></w:rPr><w:t>CAU/ES</w:t></w:r></w:p>""",
        """<w:p><w:pPr><w:spacing w:line="360" w:lineRule="auto"/><w:jc w:val="center"/><w:rPr><w:sz w:val="18"/><w:szCs w:val="18"/></w:rPr></w:pPr><w:r><w:rPr><w:sz w:val="18"/><w:szCs w:val="18"/></w:rPr><w:t>MATRÍCULA</w:t></w:r></w:p>""",
        """<w:p><w:pPr><w:keepNext/><w:spacing w:before="360" w:after="20" w:line="360" w:lineRule="auto"/><w:jc w:val="center"/></w:pPr></w:p>""",
    ];

    /// <summary>Quantos parágrafos do <see cref="Fecho"/> vêm antes da linha "____" (o espaço, a data e o espaço).</summary>
    const int AntesDaLinha = 3;

    /// <summary>O modelo de formulário com o fecho de assinatura padronizado (2026-12-02), o mesmo dos despachos de Correção e Aprovação.
    /// O modelo de Uso geral do kit termina no texto livre, sem data nem linha "____" (a assinatura digital, que vai em cima da linha, não
    /// tinha onde ficar: <see cref="AssinaturaPdf.SemLinha"/>): o <see cref="Fecho"/> inteiro entra depois do último parágrafo. Os modelos
    /// com a linha depois da data (Devolução e Retirada) recebem o bloco do profissional no lugar das marcas de assinatura conhecidas.
    /// O bloco sai preenchido com o profissional dos Ajustes. DOCX ilegível: os mesmos bytes.</summary>
    public static byte[] ComFecho(byte[] modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);
        XDocument doc; string declaracao;
        try { (doc, declaracao) = PreenchimentoDocx.LerDocumentoComDeclaracao(modelo); }
        catch (ModeloForaDoPadraoException) { return modelo; }
        var corpo = doc.Root?.Element(W + "body");
        var paragrafos = corpo?.Elements(W + "p").ToList() ?? [];
        if (paragrafos.Count == 0) return modelo;
        foreach (var p in corpo!.Descendants(W + "p")) UnirCamposFragmentados(p);
        var ns = $"<w:x xmlns:w=\"{W.NamespaceName}\">";
        var datas = paragrafos.Where(p => PreenchimentoDocx.Texto(p).Contains("[Data]", StringComparison.Ordinal)).ToList();
        if (datas.Count > 1) throw new InvalidDataException("Há mais de uma data de assinatura no modelo.");
        var data = datas.FirstOrDefault();
        var linha = data?.ElementsAfterSelf().FirstOrDefault(e => e.Name != W + "p" || PreenchimentoDocx.Texto(e).Trim().Length > 0);
        if (linha is null || linha.Name == W + "sectPr")
        {
            // Sem data, os sublinhados são parte do corpo. Inclua o fecho após o último
            // bloco, inclusive quando o modelo termina em tabela, antes da seção final.
            var inicio = data is null ? 0 : AntesDaLinha - 1;
            var novos = XElement.Parse(ns + string.Concat(Fecho.Skip(inicio)) + "</w:x>").Elements().ToList();
            if (data is not null) data.AddAfterSelf(novos);
            else corpo.Elements().Last(e => e.Name != W + "sectPr").AddAfterSelf(novos);
        }
        else
        {
            var traco = PreenchimentoDocx.Texto(linha).Trim();
            var removidos = linha.ElementsAfterSelf().Where(e => e.Name != W + "sectPr").ToList();
            var gerado = removidos.Count == Fecho.Length - AntesDaLinha - 1 && removidos[0].Elements(W + "bookmarkStart")
                .Any(m => (string?)m.Attribute(W + "name") == "AssinaturaNomeProfissional");
            var secoes = removidos.Elements(W + "pPr").Elements(W + "sectPr").ToList();
            if (linha.Name != W + "p" || traco.Length < 10 || traco.Any(c => c != '_') || secoes.Count > 1 ||
                removidos.Any(p => p.Name != W + "p" || p.Descendants(W + "drawing").Any() || p.Descendants(W + "pict").Any() ||
                    !gerado && PreenchimentoDocx.Texto(p).Trim() is not ("" or "[Responsável]" or "[Cargo]" or "REQUERENTE")))
                throw new InvalidDataException("Não foi possível reconhecer a assinatura após [Data]. Verifique a linha e os parágrafos finais do modelo.");
            // A seção do fecho fica no último parágrafo do bloco padrão.
            foreach (var p in removidos) p.Remove();
            var bloco = XElement.Parse(ns + string.Concat(Fecho.Skip(AntesDaLinha + 1)) + "</w:x>").Elements().ToList();
            if (secoes.Count > 0) bloco[^1].Element(W + "pPr")!.Add(new XElement(secoes[0]));
            linha.AddAfterSelf(bloco);
        }
        // O bloco do profissional dos Ajustes (nome, profissão, registro e matrícula), como nos despachos de Correção e Aprovação.
        return PreenchimentoDocx.ComProfissional(PreenchimentoDocx.GravarDocx(modelo, declaracao + doc.Root!.ToString(SaveOptions.DisableFormatting)),
            Pmvni.Composicao.Profissional.Atual);
    }

    // O Word pode dividir uma única marca entre trechos de formatação. A prévia lê o
    // parágrafo inteiro, mas o preenchimento substitui um w:t por vez. Reunir apenas
    // a marca no seu primeiro trecho, preservando o texto e os estilos ao redor.
    static void UnirCamposFragmentados(XElement paragrafo)
    {
        var nos = paragrafo.Elements(W + "r").Elements(W + "t").ToArray();
        if (nos.Length < 2) return;
        var texto = string.Concat(nos.Select(n => n.Value));
        // Do fim para o início, para que cada posição anterior continue válida.
        foreach (var marca in Campo.Matches(texto).Reverse())
        {
            var inicio = marca.Index;
            var primeiro = 0;
            while (inicio >= nos[primeiro].Value.Length) inicio -= nos[primeiro++].Value.Length;
            var fim = inicio + marca.Length;
            var ultimo = primeiro;
            while (fim > nos[ultimo].Value.Length) fim -= nos[ultimo++].Value.Length;
            if (primeiro == ultimo) continue;

            nos[primeiro].Value = nos[primeiro].Value[..inicio] + marca.Value;
            nos[ultimo].Value = nos[ultimo].Value[fim..];
            nos[ultimo].SetAttributeValue(XNamespace.Xml + "space", "preserve");
            for (var i = primeiro + 1; i <= ultimo; i++)
                if (i < ultimo || nos[i].Value.Length == 0) nos[i].Remove();
        }
    }

    public static bool UsaFormulario(TipoDespacho tipo) => tipo is TipoDespacho.Entrega or TipoDespacho.Devolucao or TipoDespacho.Generico;

    public static ModelosDisponiveis IncluirModelos(ModelosDisponiveis registro, string kit)
    {
        var modelos = registro.Modelos.ToList();
        var falhas = new Dictionary<TipoDespacho, string>(registro.Indisponiveis);
        foreach (var tipo in RegistroModelos.TiposEmitidos.Where(UsaFormulario))
        {
            var nome = RegistroModelos.Rotulo(tipo).Replace("/", " e ").ToUpperInvariant();
            var relativo = Path.Combine("02 - MODELOS DE DOCUMENTOS", "DESPACHO", $"MODELO DESPACHO {nome}.docx");
            var caminho = Path.Combine(kit, relativo);
            try
            {
                var bytes = File.ReadAllBytes(caminho);
                _ = new FormularioDespacho(bytes);
                var sha = RegistroModelos.Sha(bytes);
                modelos.Add(new ModeloDespacho(tipo, RegistroModelos.NomeNoArquivo(tipo), relativo, caminho, sha, 0, ""));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
            {
                falhas[tipo] = $"Não foi possível ler {caminho}: {e.Message}";
            }
        }
        return registro with { Modelos = modelos, Indisponiveis = falhas };
    }

    // Os trechos entre marcas têm chaves estáveis, independentes do valor e do tamanho de cada campo.
    List<TrechoPrevia> Trechos(int i, string texto, bool negrito, RascunhoDespacho r)
    {
        var trechos = new List<TrechoPrevia>();
        var inicio = 0;
        foreach (Match marca in Campo.Matches(texto))
        {
            if (marca.Index > inicio) Literal(texto[inicio..marca.Index]);
            var campo = NomeCampo(marca);
            var valor = r.ValorFormulario(campo);
            var chave = ChaveDoCampo(campo);
            var falta = valor.Length == 0 ? GruposDespacho.NomeDoCampo(chave) : null;
            trechos.Add(new(falta is null ? valor : ConteudoDespacho.Preencher(falta), camposEmNegrito.Contains((i, campo)), chave, falta, valor) { Rico = r.Rico(chave, valor) });
            inicio = marca.Index + marca.Length;
            if (inicio == texto.Length - 1 && texto[inicio] == '.' && (valor.TrimEnd().EndsWith('.')
                || trechos[^1].Rico?.Paragrafos[^1].Tabela is not null)) inicio++;
        }
        if (inicio < texto.Length) Literal(texto[inicio..]);
        return trechos;

        void Literal(string original)
        {
            if (camposPorParagrafo[i].Count == 0 || IndicesDoCabecalho.Contains(i) || i >= IndiceDaData && IndiceDaData >= 0
                || string.IsNullOrWhiteSpace(original))
            {
                trechos.Add(new(original, negrito));
                return;
            }
            var chave = $"corpo:form{i}:{trechos.Count}";
            var valor = r.TextosDoCorpo.GetValueOrDefault(chave, original.Trim());
            var exibido = original[..(original.Length - original.TrimStart().Length)] + valor + original[original.TrimEnd().Length..];
            trechos.Add(new(exibido, negrito, chave, null, valor) { Rico = r.Rico(chave, valor), Original = original.Trim() });
        }
    }

    public static TextoRico UnirTrechos(ParagrafoPrevia p) =>
        RascunhoDespacho.CorpoFormatado(p.TrechosOuTexto, t => t.Faltando is null ? t.Texto : "");

    internal void ComporBlocosEditados(RascunhoDespacho r, Dictionary<int, TextoRico> textos)
    {
        foreach (var i in Blocos())
        {
            if (textos.ContainsKey(i) || !r.GrupoVisivel(GruposDespacho.Bloco(i)) || camposPorParagrafo[i].Count == 0) continue;
            var partes = Trechos(i, Paragrafos[i], false, r);
            if (partes.Any(t => t.Chave is { } c && c.StartsWith("corpo:form", StringComparison.Ordinal) && r.TextosDoCorpo.ContainsKey(c)))
                textos[i] = RascunhoDespacho.CorpoFormatado(partes, t => t.Texto);
        }
    }

    internal IReadOnlyList<ParagrafoPrevia> Previa(InfoModelo info, RascunhoDespacho r, bool comOcultos = false)
    {
        var lista = new List<ParagrafoPrevia>();
        var blocos = Blocos().ToHashSet();
        for (var i = 0; i < info.Paragrafos.Count; i++)
        {
            var p = info.Paragrafos[i];
            // 2026-12-06: o grupo do parágrafo (cabeçalho ou bloco do corpo) e se ele está fora do despacho.
            var grupo = IndicesDoCabecalho.Contains(i) ? GruposDespacho.Cabecalho : blocos.Contains(i) ? GruposDespacho.Bloco(i) : null;
            var fora = grupo == GruposDespacho.Cabecalho ? !r.CampoCabecalhoVisivel(ChaveLinhaCabecalho(i)) : grupo is not null && !r.GrupoVisivel(grupo);
            if (fora && !comOcultos) continue;
            var trechos = Trechos(i, p.Texto, p.Negrito, r);
            // Modelo = o índice do parágrafo no modelo (a formatação dele), mesmo com parágrafos ocultos antes.
            var estilo = i == IndiceDaData ? EstiloPrevia.Data : EstiloPrevia.Corpo;
            var paragrafo = new ParagrafoPrevia(string.Concat(trechos.Select(t => t.Texto)), estilo, null, Trechos: trechos, Modelo: i) { Grupo = grupo, Oculto = fora };
            // O comando de edição integral substitui os campos só neste parágrafo.
            if (grupo is not null && (trechos.All(t => t.Chave is null) || blocos.Contains(i) && r.TextoDoModelo(i) is not null)) paragrafo = ConteudoDespacho.TextoDoModelo(paragrafo, r);
            lista.Add(paragrafo);
        }
        return lista;
    }

    /// <summary>A chave do trecho de um campo do modelo (a mesma da edição na prévia e da formatação no rascunho).</summary>
    public static string ChaveDoCampo(string campo) => campo switch
    {
        "Protocolo" or "Requerente" or "Assunto" or "Data" => "cabecalho:" + campo.ToLowerInvariant(),
        _ => "formulario:" + campo
    };

    public byte[] Preencher(IReadOnlyDictionary<string, string> valores) => Preencher(valores, null);

    public byte[] Preencher(IReadOnlyDictionary<string, string> valores, IReadOnlyDictionary<string, TextoRico>? ricos) => Preencher(valores, ricos, null);

    /// <param name="ricos">Os campos formatados no editor (pelo nome do campo). Os campos livres do kit levam parágrafos,
    /// listas, alinhamento e tabelas na ordem do editor, preservando eventuais rótulos ao redor do conteúdo.</param>
    /// <param name="ocultos">Os parágrafos (índices de <see cref="Paragrafos"/>) que ficaram fora do despacho (2026-12-06): saem do DOCX, e os
    /// campos que só aparecem neles não precisam de valor.</param>
    public byte[] Preencher(IReadOnlyDictionary<string, string> valores, IReadOnlyDictionary<string, TextoRico>? ricos, IReadOnlySet<int>? ocultos) =>
        Preencher(valores, ricos, ocultos, null);

    /// <param name="textos">Os parágrafos editados, inclusive os compostos de campos e texto, pelo índice em
    /// <see cref="Paragrafos"/>: cada um vira os parágrafos do editor, com o formato do parágrafo do modelo.</param>
    public byte[] Preencher(IReadOnlyDictionary<string, string> valores, IReadOnlyDictionary<string, TextoRico>? ricos, IReadOnlySet<int>? ocultos,
        IReadOnlyDictionary<int, TextoRico>? textos)
    {
        ocultos ??= new HashSet<int>();
        var semCampos = ocultos.Concat(Blocos().Where(i => textos?.ContainsKey(i) == true)).ToHashSet();
        foreach (var campo in Campos)
            if ((!valores.TryGetValue(campo, out var v) || string.IsNullOrWhiteSpace(v)) && !SoEm(campo, semCampos))
                throw new ArgumentException("Preencha o campo " + campo + ".");
        using var saida = new MemoryStream();
        saida.Write(modelo);
        using (var pacote = new ZipArchive(saida, ZipArchiveMode.Update, true))
        {
            var parte = pacote.GetEntry(Parte)!;
            XDocument xml;
            using (var entrada = parte.Open()) xml = XDocument.Load(entrada, LoadOptions.PreserveWhitespace);
            // Uma leitura de layout por documento. A margem e a largura das tabelas são as mesmas da prévia.
            var layout = LayoutDespacho.Ler(modelo);
            PreenchimentoDocx.AfastarDoCabecalho(xml, layout);
            var largura = (int)Math.Round(layout.LarguraUtilPt * 20);
            var doModelo = xml.Root!.Element(W + "body")!.Elements(W + "p").ToList();
            var data = IndiceDaData is int k && k >= 0 && k < doModelo.Count ? doModelo[k] : null;
            if (ocultos.Count > 0)
            {
                // Os parágrafos fora do despacho saem antes do preenchimento. Uma seção que esteja num deles passa para o parágrafo seguinte.
                var ps = xml.Root!.Element(W + "body")!.Elements(W + "p").ToList();
                foreach (var i in ocultos.Where(i => i >= 0 && i < ps.Count))
                {
                    if (ps[i].Element(W + "pPr")?.Element(W + "sectPr") is { } secao && ps.Skip(i + 1).FirstOrDefault(x => !ocultos.Contains(ps.IndexOf(x))) is { } seguinte)
                    {
                        var ppr = seguinte.Element(W + "pPr") ?? new XElement(W + "pPr");
                        if (ppr.Parent is null) seguinte.AddFirst(ppr);
                        ppr.Add(new XElement(secao));
                    }
                    ps[i].Remove();
                }
            }
            // Substituir antes de expandir as marcas evita duplicar linhas e tabelas dos campos.
            var substituidos = new HashSet<XElement>();
            if (textos is { Count: > 0 })
            {
                var blocos = Blocos().ToHashSet();
                foreach (var i in textos.Keys)
                    if (i >= 0 && i < doModelo.Count && doModelo[i].Parent is not null
                        && (blocos.Contains(i) || IndicesDoCabecalho.Contains(i) && !Campo.IsMatch(Paragrafos[i])))
                        substituidos.Add(doModelo[i]);
            }
            foreach (var t in xml.Descendants(W + "t").Where(t => Campo.IsMatch(t.Value) && !t.Ancestors().Any(substituidos.Contains)).ToList())
            {
                AjustarPontoSeparado(t, valores, ricos);
                if (ricos is { Count: > 0 } && Campo.Matches(t.Value).Any(m => ricos.ContainsKey(NomeCampo(m))))
                {
                    PreencherRico(t, valores, ricos, largura);
                    continue;
                }
                // 2026-12-02: o campo que é o parágrafo inteiro (ex.: o texto do uso geral) vira um parágrafo por linha, com o formato do
                // parágrafo do modelo. Com quebra de linha (w:br) num parágrafo justificado, o Word e o LibreOffice esticavam a linha anterior.
                var soOCampo = Campo.Match(t.Value.Trim()) is { Success: true } unico && unico.Length == t.Value.Trim().Length
                    && t.Parent?.Parent is { } dono && dono.Name == W + "p" && dono.Descendants(W + "t").Count() == 1;
                var preenchido = Campo.Replace(t.Value, m => valores[NomeCampo(m)].Trim());
                if (t.Value.EndsWith("].", StringComparison.Ordinal) && preenchido.EndsWith("..", StringComparison.Ordinal))
                    preenchido = preenchido[..^1];
                var linhas = preenchido.ReplaceLineEndings("\n").Split('\n');
                t.Value = linhas[0];
                t.SetAttributeValue(XNamespace.Xml + "space", "preserve");
                if (soOCampo && linhas.Length > 1 && t.Parent!.Parent is { } par)
                {
                    var secao = par.Element(W + "pPr")?.Element(W + "sectPr");
                    secao?.Remove();
                    XElement anteriorP = par;
                    foreach (var linha in linhas.Skip(1))
                    {
                        var novo = new XElement(par);
                        novo.Attribute(W14 + "paraId")?.Remove();
                        novo.Attribute(W14 + "textId")?.Remove();
                        novo.Descendants(W + "t").Single().Value = linha;
                        anteriorP.AddAfterSelf(novo);
                        anteriorP = novo;
                    }
                    if (secao is not null) anteriorP.Element(W + "pPr")!.Add(secao);
                    continue;
                }
                XNode anterior = t;
                foreach (var linha in linhas.Skip(1))
                {
                    var seguinte = new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), linha);
                    anterior.AddAfterSelf(new XElement(W + "br"), seguinte);
                    anterior = seguinte;
                }
            }
            foreach (var p in substituidos) PreenchimentoDocx.TrocarParagrafo(p, textos![doModelo.IndexOf(p)], largura);
            // O intervalo antes da data e o bloco da assinatura seguem a mesma regra dos demais modelos.
            if (data?.Parent is not null) PreenchimentoDocx.ManterFechoJunto(data);
            using var destino = parte.Open();
            destino.SetLength(0);
            xml.Save(destino, SaveOptions.DisableFormatting);
        }
        return saida.ToArray();
    }

    // O Word pode guardar o ponto final em outro w:t. A prévia considera a frase inteira.
    // Se o campo ocupa o parágrafo, o ponto restante deve acompanhar o último bloco formatado.
    static void AjustarPontoSeparado(XElement t, IReadOnlyDictionary<string, string> valores, IReadOnlyDictionary<string, TextoRico>? ricos)
    {
        if (!t.Value.EndsWith(']') || t.Parent?.Parent is not { } p || p.Name != W + "p") return;
        var nos = p.Descendants().Where(e => e.Name == W + "t" || e.Name == W + "br" || e.Name == W + "tab").ToList();
        if (nos.Count < 2 || nos[^2] != t || nos[^1].Name != W + "t" || nos[^1].Value != ".") return;
        var marcas = Campo.Matches(t.Value);
        var marca = marcas[^1];
        if (marca.Index + marca.Length != t.Value.Length) return;

        var campo = NomeCampo(marca);
        var rico = ricos?.GetValueOrDefault(campo);
        if (valores[campo].TrimEnd().EndsWith('.') || rico?.Paragrafos[^1].Tabela is not null)
            nos[^1].Remove();
    }

    // Divida o parágrafo no ponto da marca. Guarde os elementos reais à direita
    // para que os outros campos, estilos, tabulações e marcadores continuem no lugar.
    static void PreencherRico(XElement t, IReadOnlyDictionary<string, string> valores, IReadOnlyDictionary<string, TextoRico> ricos, int largura)
    {
        var run = t.Parent!;
        var paragrafo = run.Parent!;
        var rPr = run.Element(W + "rPr");
        var negrito = PreenchimentoDocx.RunNegrito(run);
        var secao = paragrafo.Element(W + "pPr")?.Element(W + "sectPr");
        secao?.Remove();
        var baseP = new XElement(W + "p", paragrafo.Attributes(), paragrafo.Element(W + "pPr"));
        baseP.Attribute(W14 + "paraId")?.Remove();
        baseP.Attribute(W14 + "textId")?.Remove();

        var sufixo = run.ElementsAfterSelf().ToList();
        sufixo.Remove();
        var resto = t.ElementsAfterSelf().ToList();
        resto.Remove();
        if (resto.Count > 0) sufixo.Insert(0, new XElement(W + "r", rPr, resto));
        t.Remove();
        if (!run.Elements().Any(e => e.Name != W + "rPr")) run.Remove();

        var blocos = new List<XElement>();
        XElement? atual = paragrafo;
        XElement Atual() => atual ??= new XElement(baseP);
        void Fechar()
        {
            if (atual is null) return;
            if (atual != paragrafo || atual.Elements().Any(e => e.Name != W + "pPr"))
                blocos.Add(atual);
            atual = null;
        }
        void Literal(string texto)
        {
            if (texto.Length > 0) Atual().Add(TextoRicoDocx.Run(rPr, new TrechoRico(texto), negrito));
        }

        var inicio = 0;
        foreach (Match m in Campo.Matches(t.Value))
        {
            Literal(t.Value[inicio..m.Index]);
            var campo = NomeCampo(m);
            inicio = m.Index + m.Length;
            if (!ricos.TryGetValue(campo, out var rico))
            {
                Literal(valores[campo].Trim());
                continue;
            }
            var partes = TextoRicoDocx.Blocos(rico);
            for (var i = 0; i < partes.Count; i++)
            {
                var parte = partes[i];
                var p = parte.Paragrafo;
                if (p.Tabela is { } tabela)
                {
                    Fechar();
                    blocos.Add(TextoRicoDocx.Tabela(rPr, tabela, largura));
                    continue;
                }
                if (i > 0 || p.Lista != ListaRica.Nenhuma) Fechar();
                TextoRicoDocx.FormatarParagrafo(Atual(), p.Alinhamento, p.Lista, parte.Recuo);
                Atual().Add(TextoRicoDocx.Runs(rPr, p, parte.Marcador, negrito));
            }
            if (t.Value[inicio..] == "." && (partes[^1].EhTabela || partes[^1].Paragrafo.Texto.TrimEnd().EndsWith('.')))
                inicio++;
        }
        Literal(t.Value[inicio..]);
        if (sufixo.Any(e => e.Name != W + "r" || e.Elements().Any(f => f.Name != W + "rPr"))) Atual().Add(sufixo);
        Fechar();
        if (blocos.Count == 0 || blocos[^1].Name == W + "tbl" && (secao is not null || !paragrafo.ElementsAfterSelf(W + "p").Any()))
            blocos.Add(new XElement(W + "p", new XElement(W + "pPr")));
        for (var i = 0; i < blocos.Count; i++)
            if (blocos[i].Name == W + "p") PreenchimentoDocx.AjustarEspacoInterno(blocos[i], i, blocos.Count);
        if (secao is not null) blocos[^1].Element(W + "pPr")!.Add(secao);
        paragrafo.AddAfterSelf(blocos.Where(b => b != paragrafo));
        if (blocos[0] != paragrafo) paragrafo.Remove();
    }

    static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
}
