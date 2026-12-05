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

    public FormularioDespacho(byte[] modelo)
    {
        modelo = ComFecho(modelo);
        this.modelo = modelo;
        using var pacote = new ZipArchive(new MemoryStream(modelo));
        // DOCX sem o corpo: InvalidDataException (o tipo fica indisponível), não uma NullReferenceException solta.
        using var stream = (pacote.GetEntry(Parte) ?? throw new InvalidDataException("O modelo não tem " + Parte + ".")).Open();
        var xml = XDocument.Load(stream);
        Campos = xml.Descendants(W + "t").SelectMany(t => Campo.Matches(t.Value))
            .Select(NomeCampo).Distinct().ToArray();
        if (Campos.Count == 0) throw new InvalidDataException("O modelo não contém campos editáveis.");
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
        """<w:p><w:pPr><w:keepNext/><w:spacing w:line="360" w:lineRule="auto"/><w:jc w:val="center"/><w:rPr><w:b/><w:bCs/></w:rPr></w:pPr><w:r><w:rPr><w:b/><w:bCs/></w:rPr><w:t>NOME DO PROFISSIONAL</w:t></w:r></w:p>""",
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
    /// com a linha (Devolução, com [Responsável] e [Cargo]; Retirada, com REQUERENTE) ficam com tudo o que vem depois dela trocado pelo bloco
    /// do profissional. O bloco sai preenchido com o profissional dos Ajustes. DOCX ilegível: os mesmos bytes.</summary>
    public static byte[] ComFecho(byte[] modelo)
    {
        ArgumentNullException.ThrowIfNull(modelo);
        XDocument doc; string declaracao;
        try { (doc, declaracao) = PreenchimentoDocx.LerDocumentoComDeclaracao(modelo); }
        catch (ModeloForaDoPadraoException) { return modelo; }
        var corpo = doc.Root?.Element(W + "body");
        var paragrafos = corpo?.Elements(W + "p").ToList() ?? [];
        if (paragrafos.Count == 0) return modelo;
        var ns = $"<w:x xmlns:w=\"{W.NamespaceName}\">";
        var linha = paragrafos.FindIndex(p => PreenchimentoDocx.Texto(p).Trim() is { Length: >= 10 } t && t.All(c => c == '_'));
        if (linha < 0)
            paragrafos[^1].AddAfterSelf(XElement.Parse(ns + string.Concat(Fecho) + "</w:x>").Elements().ToList());
        else
        {
            // A linha fica (é nela que a assinatura visível é posta); o que vem depois dela vira o bloco padrão. A seção que estiver
            // num dos parágrafos removidos passa para o último parágrafo novo.
            var removidos = paragrafos.Skip(linha + 1).ToList();
            var secao = removidos.Select(p => p.Element(W + "pPr")?.Element(W + "sectPr")).LastOrDefault(s => s is not null);
            foreach (var p in removidos) p.Remove();
            var bloco = XElement.Parse(ns + string.Concat(Fecho.Skip(AntesDaLinha + 1)) + "</w:x>").Elements().ToList();
            if (secao is not null) bloco[^1].Element(W + "pPr")!.Add(new XElement(secao));
            paragrafos[linha].AddAfterSelf(bloco);
        }
        // O bloco do profissional dos Ajustes (nome, profissão, registro e matrícula), como nos despachos de Correção e Aprovação.
        return PreenchimentoDocx.ComProfissional(PreenchimentoDocx.GravarDocx(modelo, declaracao + doc.Root!.ToString(SaveOptions.DisableFormatting)),
            Pmvni.Composicao.Profissional.Atual);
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

    internal IReadOnlyList<ParagrafoPrevia> Previa(InfoModelo info, RascunhoDespacho r)
    {
        var lista = new List<ParagrafoPrevia>();
        foreach (var p in info.Paragrafos)
        {
            var trechos = new List<TrechoPrevia>();
            var inicio = 0;
            foreach (Match marca in Campo.Matches(p.Texto))
            {
                if (marca.Index > inicio) trechos.Add(new(p.Texto[inicio..marca.Index], p.Negrito));
                var campo = NomeCampo(marca);
                var valor = r.ValorFormulario(campo);
                var chave = campo switch
                {
                    "Protocolo" or "Requerente" or "Assunto" or "Data" => "cabecalho:" + campo.ToLowerInvariant(),
                    _ => "formulario:" + campo
                };
                trechos.Add(new(valor.Length > 0 ? valor : marca.Value, p.Negrito, chave, valor.Length == 0 ? campo : null, valor) { Rico = r.Rico(chave, valor) });
                inicio = marca.Index + marca.Length;
            }
            if (inicio < p.Texto.Length) trechos.Add(new(p.Texto[inicio..], p.Negrito));
            lista.Add(new(string.Concat(trechos.Select(t => t.Texto)), EstiloPrevia.Corpo, null, Trechos: trechos, Modelo: lista.Count));
        }
        return lista;
    }

    public byte[] Preencher(IReadOnlyDictionary<string, string> valores) => Preencher(valores, null);

    /// <param name="ricos">Os campos formatados no editor (pelo nome do campo): o campo que ocupa o parágrafo inteiro vira um parágrafo do
    /// DOCX por parágrafo do editor (alinhamento e lista inclusos); o campo no meio de uma frase recebe os runs formatados, com quebra de
    /// linha entre os parágrafos e o alinhamento do primeiro no parágrafo do modelo. Sem <paramref name="ricos"/>, como antes.</param>
    public byte[] Preencher(IReadOnlyDictionary<string, string> valores, IReadOnlyDictionary<string, TextoRico>? ricos)
    {
        foreach (var campo in Campos)
            if (!valores.TryGetValue(campo, out var v) || string.IsNullOrWhiteSpace(v))
                throw new ArgumentException("Preencha o campo " + campo + ".");
        using var saida = new MemoryStream();
        saida.Write(modelo);
        using (var pacote = new ZipArchive(saida, ZipArchiveMode.Update, true))
        {
            var parte = pacote.GetEntry(Parte)!;
            XDocument xml;
            using (var entrada = parte.Open()) xml = XDocument.Load(entrada, LoadOptions.PreserveWhitespace);
            foreach (var t in xml.Descendants(W + "t").Where(t => Campo.IsMatch(t.Value)).ToList())
            {
                if (ricos is { Count: > 0 } && Campo.Matches(t.Value).Any(m => ricos.ContainsKey(NomeCampo(m))))
                {
                    PreencherRico(t, valores, ricos);
                    continue;
                }
                // 2026-12-02: o campo que é o parágrafo inteiro (ex.: o texto do uso geral) vira um parágrafo por linha, com o formato do
                // parágrafo do modelo. Com quebra de linha (w:br) num parágrafo justificado, o Word e o LibreOffice esticavam a linha anterior.
                var soOCampo = Campo.Match(t.Value.Trim()) is { Success: true } unico && unico.Length == t.Value.Trim().Length
                    && t.Parent?.Parent is { } dono && dono.Name == W + "p" && dono.Descendants(W + "t").Count() == 1;
                var linhas = Campo.Replace(t.Value, m => valores[NomeCampo(m)].Trim()).ReplaceLineEndings("\n").Split('\n');
                t.Value = linhas[0];
                t.SetAttributeValue(XNamespace.Xml + "space", "preserve");
                if (soOCampo && linhas.Length > 1 && t.Parent!.Parent is { } par)
                {
                    XElement anteriorP = par;
                    foreach (var linha in linhas.Skip(1))
                    {
                        var novo = new XElement(par);
                        novo.Element(W + "pPr")?.Element(W + "sectPr")?.Remove();
                        novo.Descendants(W + "t").Single().Value = linha;
                        anteriorP.AddAfterSelf(novo);
                        anteriorP = novo;
                    }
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
            using var destino = parte.Open();
            destino.SetLength(0);
            xml.Save(destino, SaveOptions.DisableFormatting);
        }
        return saida.ToArray();
    }

    /// <summary>Troca o run do <paramref name="t"/> pelos runs do texto: literais e campos puros com o formato do run do modelo; campos
    /// formatados com os runs do editor.</summary>
    void PreencherRico(XElement t, IReadOnlyDictionary<string, string> valores, IReadOnlyDictionary<string, TextoRico> ricos)
    {
        var run = t.Parent!;
        var paragrafo = run.Parent!;
        var rPr = run.Element(W + "rPr");
        var negrito = rPr?.Element(W + "b") is { } b && (string?)b.Attribute(W + "val") is null or "1" or "true" or "on";
        var rPrBase = rPr is null ? null : new XElement(rPr);
        rPrBase?.Element(W + "b")?.Remove(); // o negrito do modelo volta pelo negritoBase de cada run
        var marcas = Campo.Matches(t.Value).ToList();
        int largura;
        try { largura = (int)Math.Round(LayoutDespacho.Ler(modelo).LarguraUtilPt * 20); }
        catch (ModeloForaDoPadraoException) { largura = 9000; }
        // O campo é o parágrafo inteiro (ex.: o texto do uso geral): um parágrafo por parágrafo do editor.
        if (marcas.Count == 1 && marcas[0].Length == t.Value.Length && ricos.TryGetValue(NomeCampo(marcas[0]), out var inteiro)
            && string.Concat(paragrafo.Descendants(W + "t").Select(x => x.Value)) == t.Value)
        {
            XElement anterior = paragrafo;
            foreach (var bloco in TextoRicoDocx.Blocos(inteiro))
            {
                XElement novo;
                if (bloco.Paragrafo.Tabela is { } tabela) novo = TextoRicoDocx.Tabela(rPrBase, tabela, largura);
                else
                {
                    novo = new XElement(paragrafo);
                    foreach (var r in novo.Elements(W + "r").ToList()) r.Remove();
                    foreach (var a in novo.DescendantsAndSelf()) { a.Attribute(W14 + "paraId")?.Remove(); a.Attribute(W14 + "textId")?.Remove(); }
                    TextoRicoDocx.FormatarParagrafo(novo, bloco.Paragrafo.Alinhamento, bloco.Paragrafo.Lista);
                    novo.Add(TextoRicoDocx.Runs(rPrBase, bloco.Paragrafo, bloco.Marcador, negrito));
                }
                anterior.AddAfterSelf(novo);
                anterior = novo;
            }
            paragrafo.Remove();
            return;
        }
        var novos = new List<XElement>();
        var tabelas = new List<XElement>(); // tabelas de um campo no meio da frase: logo depois do parágrafo
        var inicio = 0;
        void Literal(string texto)
        {
            if (texto.Length == 0) return;
            var linhas = texto.ReplaceLineEndings("\n").Split('\n');
            for (var i = 0; i < linhas.Length; i++)
            {
                if (i > 0) novos.Add(Quebra(rPrBase));
                if (linhas[i].Length > 0) novos.Add(TextoRicoDocx.Run(rPrBase, new TrechoRico(linhas[i]), negrito));
            }
        }
        foreach (var m in marcas)
        {
            Literal(t.Value[inicio..m.Index]);
            var campo = NomeCampo(m);
            if (ricos.TryGetValue(campo, out var rico))
            {
                var marcadores = rico.Marcadores();
                var primeiro = true;
                for (var i = 0; i < rico.Paragrafos.Count; i++)
                {
                    var pr = rico.Paragrafos[i];
                    if (pr.Tabela is { } tabela) { tabelas.Add(TextoRicoDocx.Tabela(rPrBase, tabela, largura)); continue; }
                    if (!primeiro) novos.Add(Quebra(rPrBase));
                    if (primeiro) TextoRicoDocx.FormatarParagrafo(paragrafo, pr.Alinhamento, ListaRica.Nenhuma);
                    primeiro = false;
                    novos.AddRange(TextoRicoDocx.Runs(rPrBase, pr, marcadores[i], negrito));
                }
            }
            else Literal(valores[campo].Trim());
            inicio = m.Index + m.Length;
        }
        Literal(t.Value[inicio..]);
        if (novos.Count == 0) novos.Add(TextoRicoDocx.Run(rPrBase, new TrechoRico(""), negrito));
        // Outros w:t do mesmo run (raro) ficam num run próprio, depois.
        var resto = run.Elements().Where(e => e.Name != W + "rPr" && e != t).ToList();
        run.AddAfterSelf(novos);
        if (resto.Count > 0)
        {
            var r = new XElement(W + "r");
            if (rPr is not null) r.Add(new XElement(rPr));
            foreach (var e in resto) { e.Remove(); r.Add(e); }
            novos[^1].AddAfterSelf(r);
        }
        run.Remove();
        if (tabelas.Count > 0) paragrafo.AddAfterSelf(tabelas);
    }

    static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";

    static XElement Quebra(XElement? rPr)
    {
        var r = new XElement(W + "r");
        if (rPr is not null) r.Add(new XElement(rPr));
        r.Add(new XElement(W + "br"));
        return r;
    }
}
