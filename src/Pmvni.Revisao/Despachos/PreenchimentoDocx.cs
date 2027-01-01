using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Pmvni.Revisao;

/// <summary>O papel de cada parágrafo do corpo do modelo de despacho (desenho §10.5).</summary>
public enum PapelParagrafo { Fixo, Protocolo, Requerente, Assunto, Destinatario, Grupo, Vaga, Data, LinhaAssinatura }

/// <summary>Um parágrafo do corpo do modelo: texto, negrito (todos os runs com texto em negrito), alinhamento (<c>w:jc</c>, "left" sem ele) e papel.</summary>
public sealed record ParagrafoModelo(string Texto, bool Negrito, string Alinhamento, PapelParagrafo Papel);

/// <summary>O que o app precisa saber do modelo DOCX: o assunto (texto em negrito do modelo), o título de grupo (só correção; "" na aprovação),
/// quantas vagas há e os parágrafos do corpo na ordem.</summary>
public sealed record InfoModelo(TipoDespacho Tipo, string Assunto, string TituloGrupo, int Vagas, IReadOnlyList<ParagrafoModelo> Paragrafos)
{
    public FormularioDespacho? Formulario { get; init; }
}

/// <summary>O modelo não tem uma âncora (ou a tem repetida): o tipo fica indisponível; nunca se improvisa.</summary>
public sealed class ModeloForaDoPadraoException(string ancora) : Exception("O modelo não está no formato esperado (âncora \"" + ancora + "\").")
{
    public string Ancora { get; } = ancora;
}

/// <summary>Preenchimento do modelo DOCX do kit por âncoras, com <see cref="ZipArchive"/> + XLinq: só <c>word/document.xml</c> muda; as
/// outras entradas são copiadas sem tocar, na mesma ordem e com a mesma data.</summary>
public static class PreenchimentoDocx
{
    internal static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    internal const string Documento = "word/document.xml";
    internal const string RotuloProtocolo = "Protocolo nº:", RotuloRequerente = "Requerente:", RotuloAssunto = "Assunto:";
    internal const string MarcaData = "dia de mês de ano";
    const string AncoraDestinatario = "AO …:", AncoraGrupo = "título de grupo em negrito", AncoraVagas = "parágrafos vazios justificados",
        AncoraAssinatura = "__________";

    /// <summary>Os parágrafos do corpo com o papel de cada um.</summary>
    sealed record Mapa(List<XElement> Paragrafos, PapelParagrafo[] Papeis)
    {
        public XElement Um(PapelParagrafo p) => Paragrafos[Array.IndexOf(Papeis, p)];

        public List<XElement> Todos(PapelParagrafo p) => Paragrafos.Where((_, i) => Papeis[i] == p).ToList();
    }

    public static InfoModelo LerModelo(byte[] docx, TipoDespacho t)
    {
        ArgumentNullException.ThrowIfNull(docx);
        if (FormularioDespacho.UsaFormulario(t)) docx = FormularioDespacho.ComFecho(docx);   // a prévia mostra o fecho que vai ser gerado
        var doc = LerDocumento(docx);
        if (FormularioDespacho.UsaFormulario(t))
        {
            var ps = doc.Root!.Element(W + "body")!.Elements(W + "p")
                .Select(p => new ParagrafoModelo(Texto(p), Negrito(p), Alinhamento(p), PapelParagrafo.Fixo)).ToList();
            return new InfoModelo(t, "", "", 0, ps) { Formulario = new FormularioDespacho(docx) };
        }
        var mapa = Mapear(doc, t);
        var paragrafos = mapa.Paragrafos.Select((p, i) => new ParagrafoModelo(Texto(p), Negrito(p), Alinhamento(p), mapa.Papeis[i])).ToList();
        var assunto = mapa.Um(PapelParagrafo.Assunto);
        var negritos = Runs(assunto).Where(RunNegrito).ToList();
        var textoAssunto = negritos.Count > 0
            ? string.Concat(negritos.Select(TextoRun)).Trim()
            : Texto(assunto).Trim()[RotuloAssunto.Length..].Trim();
        var grupo = t == TipoDespacho.Correcao ? Texto(mapa.Um(PapelParagrafo.Grupo)).Trim() : "";
        return new InfoModelo(t, textoAssunto, grupo, mapa.Todos(PapelParagrafo.Vaga).Count, paragrafos);
    }

    /// <summary>O modelo com o bloco de assinatura do profissional dos Ajustes (2026-11-17): depois da linha "____", o parágrafo com
    /// "MATRÍCULA" vira a matrícula, o com CAU/CREA o registro, o primeiro dos outros o nome e o seguinte a profissão. Só o texto muda (a
    /// formatação do primeiro run fica). Campos vazios ficam em branco. Sem profissional, com perfil vazio ou modelo fora do padrão, mantém os mesmos bytes.</summary>
    public static byte[] ComProfissional(byte[] modelo, Pmvni.Composicao.Profissional? p)
    {
        ArgumentNullException.ThrowIfNull(modelo);
        // 2026-11-17 (correção): com profissional definido, campo vazio sai em branco (nunca o texto do modelo, que traz os dados de outra pessoa).
        // 2026-12-06 ("cadê o resto do carimbo?"): perfil todo em branco = sem profissional; o carimbo do modelo fica inteiro.
        if (p is null || p.Vazio) return modelo;
        XDocument doc; string declaracao;
        try { (doc, declaracao) = LerDocumentoComDeclaracao(modelo); }
        catch (ModeloForaDoPadraoException) { return modelo; }
        var corpo = doc.Root?.Element(W + "body");
        if (corpo is null) return modelo;
        var ps = corpo.Elements(W + "p").ToList();
        // A assinatura fica no último traço. O corpo do formulário pode conter sublinhados.
        var linha = ps.FindLastIndex(x => Texto(x).Trim() is { Length: >= 10 } t && t.All(c => c == '_'));
        if (linha < 0) return modelo;
        var mudou = false;
        void Trocar(XElement par, string? novo)
        {
            novo ??= "";
            if (!Runs(par).Any() || Texto(par).Trim() == novo) return;
            TrocarTexto(par, novo);
            mudou = true;
        }
        var livres = new List<XElement>();
        foreach (var par in ps.Skip(linha + 1).Where(x => Texto(x).Trim().Length > 0))
        {
            var t = Texto(par).Trim().ToUpperInvariant();
            if (t.StartsWith("MATR", StringComparison.Ordinal)) Trocar(par, p.MatriculaLinha);
            else if (System.Text.RegularExpressions.Regex.IsMatch(t, @"\b(CAU|CREA|CFT|CRT)\b")) Trocar(par, p.RegistroLinha);
            else livres.Add(par);
        }
        if (livres.Count > 0) Trocar(livres[0], p.NomeLinha);
        if (livres.Count > 1) Trocar(livres[1], p.ProfissaoLinha);
        return mudou ? GravarDocx(modelo, declaracao + doc.Root!.ToString(SaveOptions.DisableFormatting)) : modelo;
    }

    /// <summary>Na cópia para impressão, retira o nome do fecho quando ele coincide com o titular visível da assinatura.</summary>
    internal static byte[] SemNomeRedundanteNaAssinatura(byte[] docx, string titular)
    {
        var sufixo = titular.LastIndexOf(':');
        if (sufixo >= 0 && titular[(sufixo + 1)..].Trim() is { Length: 11 } cpf && cpf.All(char.IsAsciiDigit))
            titular = titular[..sufixo];

        var (doc, declaracao) = LerDocumentoComDeclaracao(docx);
        var paragrafos = doc.Root?.Element(W + "body")?.Elements(W + "p").ToList() ?? [];
        var linha = paragrafos.FindLastIndex(p => Texto(p).Trim() is { Length: >= 10 } t && t.All(c => c == '_'));
        if (linha < 0) return docx;

        var fecho = paragrafos.Skip(linha + 1);
        var nome = fecho.FirstOrDefault(p => p.Elements(W + "bookmarkStart")
            .Any(m => (string?)m.Attribute(W + "name") == "AssinaturaNomeProfissional"))
            ?? fecho.FirstOrDefault(p => Texto(p).Trim().Length > 0);
        if (nome is null) return docx;

        static string NormalizarEspacos(string valor) => string.Join(" ", valor.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var titularNormalizado = NormalizarEspacos(titular);
        var comparador = CultureInfo.GetCultureInfo("pt-BR").CompareInfo;
        if (titularNormalizado.Length == 0 || comparador.Compare(NormalizarEspacos(Texto(nome)), titularNormalizado,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) != 0)
            return docx;

        if (nome.Element(W + "pPr")?.Element(W + "sectPr") is not null) TrocarTexto(nome, "");
        else nome.Remove();
        return GravarDocx(docx, declaracao + doc.Root!.ToString(SaveOptions.DisableFormatting));
    }

    public static byte[] Preencher(byte[] modelo, DespachoFinal d)
    {
        ArgumentNullException.ThrowIfNull(modelo);
        ArgumentNullException.ThrowIfNull(d);
        return AjustarRodapes(d.ValoresFormulario is { } valores
            ? new FormularioDespacho(modelo).Preencher(valores, d.FormularioRico, d.ParagrafosOcultos, d.TextosDoModelo)
            : PreencherCorpo(modelo, d));
    }

    /// <summary>O rodapé de todas as seções em uma linha por parágrafo (<see cref="RodapeUmaLinha"/>), com as medidas da página do próprio
    /// documento. Vale para todos os modelos de despacho; o kit não muda.</summary>
    internal static byte[] AjustarRodapes(byte[] docx)
    {
        LayoutDespacho l;
        try { l = LayoutDespacho.Ler(docx); }
        catch (ModeloForaDoPadraoException) { return docx; }
        var recuo = RodapeUmaLinha.Recuo(l.MargemEsquerdaPt, l.MargemDireitaPt);
        var mudadas = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read))
            foreach (var parte in zip.Entries.Where(e => e.FullName.StartsWith("word/footer", StringComparison.Ordinal) && e.FullName.EndsWith(".xml", StringComparison.Ordinal)))
            {
                if (LerParte(zip, parte.FullName) is not var (xml, declaracao)) continue;
                var antes = xml.Root!.ToString(SaveOptions.DisableFormatting);
                foreach (var p in xml.Root.Elements(W + "p")) RodapeUmaLinha.Ajustar(p, l.LarguraUtilPt, recuo, r => LayoutDespacho.TamanhoDoRun(r, p, l.TamanhoPt));
                var depois = xml.Root.ToString(SaveOptions.DisableFormatting);
                if (depois != antes) mudadas[parte.FullName] = declaracao + depois;
            }
        return mudadas.Count == 0 ? docx : GravarPartes(docx, mudadas);
    }

    /// <summary>Uma parte XML do pacote e a declaração (e o que vem antes da raiz) como está nela; null se faltar ou não for XML.</summary>
    static (XDocument Xml, string Declaracao)? LerParte(ZipArchive zip, string nome)
    {
        if (zip.GetEntry(nome) is not { } e) return null;
        string xml;
        using (var s = e.Open())
        using (var r = new StreamReader(s, new UTF8Encoding(false), true))
            xml = r.ReadToEnd();
        try
        {
            var doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
            var inicio = xml.IndexOf("?>", StringComparison.Ordinal);
            var declaracao = "";
            if (xml.StartsWith("<?xml", StringComparison.Ordinal) && inicio > 0)
            {
                var fim = inicio + 2;
                while (fim < xml.Length && char.IsWhiteSpace(xml[fim])) fim++;
                declaracao = xml[..fim];
            }
            return (doc, declaracao);
        }
        catch (XmlException) { return null; }
    }

    static byte[] PreencherCorpo(byte[] modelo, DespachoFinal d)
    {
        var (doc, declaracao) = LerDocumentoComDeclaracao(modelo);
        var mapa = Mapear(doc, d.Tipo);

        var protocolo = mapa.Um(PapelParagrafo.Protocolo);
        var rPrRotulo = Runs(protocolo).First().Element(W + "rPr");
        // 2026-12-06: os campos de uma linha podem vir formatados no editor (numa linha só).
        TextoRico? Rico(string chave) => d.CamposRicos?.GetValueOrDefault(chave);
        AcrescentarValor(protocolo, d.Protocolo, Rico("cabecalho:protocolo"));
        AcrescentarValor(mapa.Um(PapelParagrafo.Requerente), d.Requerente, Rico("cabecalho:requerente"));
        var paragrafoDestinatario = mapa.Um(PapelParagrafo.Destinatario);
        if (Rico("cabecalho:destinatario") is { } destinatarioRico) TrocarTextoRico(paragrafoDestinatario, destinatarioRico);
        else if (d.Destinatario is { } destinatario) TrocarTexto(paragrafoDestinatario, destinatario);
        TrocarAssunto(mapa.Um(PapelParagrafo.Assunto), d.Assunto, Rico("cabecalho:assunto"));
        TrocarData(mapa.Um(PapelParagrafo.Data), d.DataPorExtenso);
        var layout = LayoutDespacho.Ler(modelo);
        AfastarDoCabecalho(doc, layout);
        var larguraTabela = (int)Math.Round(layout.LarguraUtilPt * 20);

        var vagas = mapa.Todos(PapelParagrafo.Vaga);
        var vagaLimpa = new XElement(vagas[0]); // as vagas extras saem da vaga como está no modelo (sem o alinhamento de um texto formatado)
        var novos = new List<XElement>();
        var usadas = 0;
        XElement Vaga(IEnumerable<(string Texto, bool Negrito)> textos)
        {
            var p = usadas < vagas.Count ? vagas[usadas] : Clonar(vagaLimpa);
            usadas++;
            foreach (var r in p.Elements(W + "r").ToList()) r.Remove();
            foreach (var (texto, negrito) in textos.Where(x => x.Texto.Length > 0)) p.Add(NovoRun(rPrRotulo, texto, negrito));
            return p;
        }

        // Texto formatado no editor (2026-12-02): um parágrafo do DOCX por parágrafo do editor, nas vagas (clonadas se faltarem), com
        // alinhamento, lista e os runs formatados; antes = o número da exigência, depois = o fundamento.
        IEnumerable<XElement> VagasRicas(TextoRico rico, TrechoRico? antes, TrechoRico? depois)
        {
            var blocos = TextoRicoDocx.Blocos(rico, antes, depois);
            for (int i = 0; i < blocos.Count; i++)
            {
                var b = blocos[i];
                if (b.Paragrafo.Tabela is { } tabela) { yield return TextoRicoDocx.Tabela(rPrRotulo, tabela, larguraTabela); continue; }
                var p = Vaga([]);
                AjustarEspacoInterno(p, i, blocos.Count);
                TextoRicoDocx.FormatarParagrafo(p, b.Paragrafo.Alinhamento, b.Paragrafo.Lista, b.Recuo);
                if (b.Antes is not null && b.Paragrafo.Vazio) ManterComProximo(p);
                if (b.Antes is { } a) p.Add(TextoRicoDocx.Run(rPrRotulo, a));
                p.Add(TextoRicoDocx.Runs(rPrRotulo, b.Paragrafo, b.Marcador));
                if (b.Depois is { } d2) p.Add(TextoRicoDocx.Run(rPrRotulo, d2));
                yield return p;
            }
        }

        XElement ancora;
        if (d.Tipo == TipoDespacho.Correcao)
        {
            var grupo = mapa.Um(PapelParagrafo.Grupo);
            ancora = grupo.ElementsBeforeSelf().Last();
            // O primeiro título também pode ser editado. Os demais devem nascer do formato original.
            var grupoLimpo = Clonar(grupo);
            var primeiro = true;
            var numero = 0;
            foreach (var g in d.Grupos)
            {
                var titulo = primeiro ? grupo : Clonar(grupoLimpo);
                primeiro = false;
                if (Rico("grupo:" + g.Titulo) is { } tituloRico) TrocarTextoRico(titulo, tituloRico);
                else TrocarTexto(titulo, g.Titulo);
                novos.Add(titulo);
                // O marcador em negrito vem antes do texto e do fundamento.
                foreach (var e in g.Exigencias)
                {
                    var marcador = ConteudoDespacho.MarcadorExigencia(++numero, d.ExigenciasComBolinhas);
                    if (e.Rico is { } rico) novos.AddRange(VagasRicas(rico, new TrechoRico(marcador, Negrito: true), new TrechoRico(e.Fundamento)).ToList());
                    else novos.Add(Vaga(new[] { (marcador, true), (e.Texto, false), (e.Fundamento, false) }));
                }
            }
            if (primeiro) grupo.Remove();
        }
        else
            ancora = vagas[0].ElementsBeforeSelf().Last();
        for (var i = 0; i < d.Corpo.Count; i++)
        {
            if (d.CorpoRico?[i] is { } rico) novos.AddRange(VagasRicas(rico, null, null).ToList());
            else novos.Add(Vaga(new[] { (d.Corpo[i], false) }));
        }

        foreach (var p in novos.Concat(vagas).Distinct().Where(p => p.Parent is not null).ToList()) p.Remove();
        ancora.AddAfterSelf(novos);
        if (d.CabecalhoOculto) RemoverCabecalho(protocolo, mapa.Um(PapelParagrafo.Requerente), mapa.Um(PapelParagrafo.Assunto));
        else foreach (var chave in d.CamposCabecalhoOcultos)
        {
            var linha = chave switch
            {
                "cabecalho:protocolo" => protocolo,
                "cabecalho:requerente" => mapa.Um(PapelParagrafo.Requerente),
                "cabecalho:assunto" => mapa.Um(PapelParagrafo.Assunto),
                _ when ConteudoDespacho.IndiceDoTexto(chave) is int i && i == mapa.Paragrafos.IndexOf(protocolo) - 1
                    && i >= 0 => mapa.Paragrafos[i],
                _ => null
            };
            linha?.Remove();
        }
        if (d.DestinatarioOculto) paragrafoDestinatario.Remove();
        // Os parágrafos fixos com o texto trocado na janela do grupo (o título "INFORMAÇÕES GERAIS"): só os de texto fixo do modelo.
        foreach (var (i, rico) in d.TextosDoModelo ?? new Dictionary<int, TextoRico>())
            if (i >= 0 && i < mapa.Paragrafos.Count && mapa.Papeis[i] == PapelParagrafo.Fixo && mapa.Paragrafos[i].Parent is not null)
                TrocarParagrafo(mapa.Paragrafos[i], rico, larguraTabela);

        ManterFechoJunto(mapa.Um(PapelParagrafo.Data));
        return GravarDocx(modelo, declaracao + doc.Root!.ToString(SaveOptions.DisableFormatting));
    }

    /// <summary>O grupo do cabeçalho fora do despacho (2026-12-06): saem o protocolo, o requerente, o assunto e o título logo antes do
    /// protocolo ("INFORMAÇÕES GERAIS").</summary>
    static void RemoverCabecalho(XElement protocolo, XElement requerente, XElement assunto)
    {
        if (protocolo.ElementsBeforeSelf().LastOrDefault() is { } titulo && titulo.Name == W + "p" && Texto(titulo).Trim().Length > 0)
            titulo.Remove();
        foreach (var p in new[] { protocolo, requerente, assunto }) p.Remove();
    }

    // ---------- leitura e mapa ----------

    internal static XDocument LerDocumento(byte[] docx) => LerDocumentoComDeclaracao(docx).Doc;

    internal static (XDocument Doc, string Declaracao) LerDocumentoComDeclaracao(byte[] docx)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
            var e = zip.GetEntry(Documento) ?? throw new ModeloForaDoPadraoException(Documento);
            string xml;
            using (var s = e.Open())
            using (var r = new StreamReader(s, new UTF8Encoding(false), true))
                xml = r.ReadToEnd();
            var doc = XDocument.Parse(xml, LoadOptions.PreserveWhitespace);
            // A declaração e o que vem antes da raiz, como estão no modelo.
            var inicio = xml.IndexOf("?>", StringComparison.Ordinal);
            var declaracao = "";
            if (xml.StartsWith("<?xml", StringComparison.Ordinal) && inicio > 0)
            {
                var fim = inicio + 2;
                while (fim < xml.Length && char.IsWhiteSpace(xml[fim])) fim++;
                declaracao = xml[..fim];
            }
            return (doc, declaracao);
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or IOException)
        {
            throw new ModeloForaDoPadraoException(Documento);
        }
    }

    static Mapa Mapear(XDocument doc, TipoDespacho t)
    {
        var corpo = doc.Root?.Element(W + "body") ?? throw new ModeloForaDoPadraoException("w:body");
        var ps = corpo.Elements(W + "p").ToList();
        var textos = ps.Select(p => Texto(p).Trim()).ToList();
        var papeis = new PapelParagrafo[ps.Count];

        int Unico(Func<string, bool> f, string ancora)
        {
            var achados = Enumerable.Range(0, ps.Count).Where(i => f(textos[i])).ToList();
            if (achados.Count != 1) throw new ModeloForaDoPadraoException(ancora);
            return achados[0];
        }

        // Rótulos, assunto, destinatário e grupo são trocados run a run: todo o texto deles tem de estar em runs diretos do parágrafo.
        int Rotulo(string rotulo)
        {
            var i = Unico(x => x.StartsWith(rotulo, StringComparison.Ordinal), rotulo);
            if (!SoRunsDiretos(ps[i])) throw new ModeloForaDoPadraoException(rotulo);
            return i;
        }
        papeis[Rotulo(RotuloProtocolo)] = PapelParagrafo.Protocolo;
        papeis[Rotulo(RotuloRequerente)] = PapelParagrafo.Requerente;
        papeis[Rotulo(RotuloAssunto)] = PapelParagrafo.Assunto;
        var destinatario = Unico(x => x.StartsWith("AO ", StringComparison.Ordinal) && x.EndsWith(':'), AncoraDestinatario);
        if (!SoRunsDiretos(ps[destinatario])) throw new ModeloForaDoPadraoException(AncoraDestinatario);
        papeis[destinatario] = PapelParagrafo.Destinatario;

        var i = destinatario + 1;
        if (t == TipoDespacho.Correcao)
        {
            if (i >= ps.Count || textos[i].Length == 0 || !Negrito(ps[i]) || !SoRunsDiretos(ps[i])) throw new ModeloForaDoPadraoException(AncoraGrupo);
            papeis[i++] = PapelParagrafo.Grupo;
        }
        while (i < ps.Count && textos[i].Length == 0 && !Justificado(ps[i])) i++;
        var vagas = 0;
        for (; i < ps.Count && textos[i].Length == 0 && Justificado(ps[i]); i++, vagas++) papeis[i] = PapelParagrafo.Vaga;
        if (vagas == 0) throw new ModeloForaDoPadraoException(AncoraVagas);

        var data = Unico(x => x.Contains(MarcaData, StringComparison.Ordinal), MarcaData);
        if (data < i || !ps[data].Descendants(W + "t").Any(x => x.Value.Contains(MarcaData, StringComparison.Ordinal)))
            throw new ModeloForaDoPadraoException(MarcaData);
        papeis[data] = PapelParagrafo.Data;
        var linha = Unico(x => x.Length >= 10 && x.All(c => c == '_'), AncoraAssinatura);
        if (linha < data) throw new ModeloForaDoPadraoException(AncoraAssinatura);
        papeis[linha] = PapelParagrafo.LinhaAssinatura;
        return new Mapa(ps, papeis);
    }

    // ---------- runs e texto ----------

    internal static string Texto(XElement p) => string.Concat(p.Descendants(W + "t").Select(t => t.Value));

    static bool SoRunsDiretos(XElement p) =>
        Runs(p).Any() && string.Concat(Runs(p).Select(TextoRun)) == Texto(p);

    static string TextoRun(XElement r) => string.Concat(r.Elements(W + "t").Select(t => t.Value));

    static IEnumerable<XElement> Runs(XElement p) => p.Elements(W + "r").Where(r => r.Element(W + "t") is not null);

    internal static bool RunNegrito(XElement r)
    {
        var b = r.Element(W + "rPr")?.Element(W + "b");
        if (b is null) return false;
        var v = (string?)b.Attribute(W + "val");
        return v is null || (v != "0" && v != "false" && v != "off");
    }

    static bool Negrito(XElement p)
    {
        var runs = Runs(p).Where(r => TextoRun(r).Length > 0).ToList();
        return runs.Count > 0 && runs.All(RunNegrito);
    }

    static string Alinhamento(XElement p) => (string?)p.Element(W + "pPr")?.Element(W + "jc")?.Attribute(W + "val") ?? "left";

    static bool Justificado(XElement p) => Alinhamento(p) == "both";

    static XElement NovoRun(XElement? rPrModelo, string texto, bool negrito)
    {
        var rPr = rPrModelo is null ? new XElement(W + "rPr") : new XElement(rPrModelo);
        if (negrito && rPr.Element(W + "b") is null)
        {
            var antes = rPr.Elements().LastOrDefault(e => e.Name == W + "rStyle" || e.Name == W + "rFonts");
            if (antes is null) rPr.AddFirst(new XElement(W + "b"));
            else antes.AddAfterSelf(new XElement(W + "b"));
        }
        var r = new XElement(W + "r");
        if (rPr.HasElements) r.Add(rPr);
        r.Add(T(texto));
        return r;
    }

    static XElement T(string texto)
    {
        var t = new XElement(W + "t", texto);
        if (texto.Length > 0 && (char.IsWhiteSpace(texto[0]) || char.IsWhiteSpace(texto[^1])))
            t.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
        return t;
    }

    /// <summary>Rótulo + run em negrito com o valor (<c>" " + valor</c> quando o rótulo não termina em espaço), com o <c>rPr</c> do rótulo.</summary>
    static void AcrescentarValor(XElement p, string valor, TextoRico? rico = null)
    {
        var runs = Runs(p).ToList();
        var rotulo = runs[^1];
        var texto = Texto(p).EndsWith(' ') ? valor : " " + valor;
        var rPr = runs[0].Element(W + "rPr");
        if (rico is null) { rotulo.AddAfterSelf(NovoRun(rPr, texto, true)); return; }
        var novos = new List<XElement>();
        if (!Texto(p).EndsWith(' ')) novos.Add(NovoRun(rPr, " ", true));
        novos.AddRange(RunsEmLinha(rPr, rico, true));
        rotulo.AddAfterSelf(novos);
    }

    /// <summary>Os runs de um campo de uma linha formatado no editor (<see cref="TextoRico.EmUmaLinha"/>), sobre o formato do run do modelo;
    /// <paramref name="negrito"/> = o campo é negrito no modelo (continua negrito).</summary>
    static IEnumerable<XElement> RunsEmLinha(XElement? rPrModelo, TextoRico rico, bool negrito) =>
        rico.EmUmaLinha().Paragrafos[0].Trechos.Select(t => TextoRicoDocx.Run(rPrModelo, t, negrito)).ToList();

    /// <summary>O texto do parágrafo (destinatário, título do grupo) pelos runs formatados, no lugar dos runs com texto.</summary>
    static void TrocarTextoRico(XElement p, TextoRico rico)
    {
        var runs = Runs(p).ToList();
        if (runs.Count == 0) { p.Add(RunsEmLinha(null, rico, false)); return; }
        runs[0].AddBeforeSelf(RunsEmLinha(runs[0].Element(W + "rPr"), rico, RunNegrito(runs[0])));
        foreach (var r in runs) r.Remove();
    }

    /// <summary>Um parágrafo fixo do modelo com o texto trocado na janela do grupo (2026-12-06): um parágrafo do DOCX por parágrafo do
    /// editor, cada um com o formato do parágrafo do modelo (o alinhamento e a lista do editor por cima) e os runs sobre o formato do
    /// primeiro run do modelo; uma tabela entra inteira. A seção (se o parágrafo tiver uma) fica no último parágrafo novo.</summary>
    internal static void TrocarParagrafo(XElement p, TextoRico rico, int larguraTwips)
    {
        var primeiro = p.Elements(W + "r").FirstOrDefault(r => r.Element(W + "t") is not null);
        var rPr = primeiro?.Element(W + "rPr") ?? p.Element(W + "pPr")?.Element(W + "rPr");
        var negrito = primeiro is not null && RunNegrito(primeiro);
        var secao = p.Element(W + "pPr")?.Element(W + "sectPr");
        XElement anterior = p;
        var blocos = TextoRicoDocx.Blocos(rico);
        for (int i = 0; i < blocos.Count; i++)
        {
            var bloco = blocos[i];
            XElement novo;
            if (bloco.Paragrafo.Tabela is { } tabela) novo = TextoRicoDocx.Tabela(rPr, tabela, larguraTwips);
            else
            {
                novo = Clonar(p);
                foreach (var e in novo.Elements().Where(e => e.Name != W + "pPr").ToList()) e.Remove();
                novo.Element(W + "pPr")?.Element(W + "sectPr")?.Remove();
                AjustarEspacoInterno(novo, i, blocos.Count);
                TextoRicoDocx.FormatarParagrafo(novo, bloco.Paragrafo.Alinhamento, bloco.Paragrafo.Lista, bloco.Recuo);
                novo.Add(TextoRicoDocx.Runs(rPr, bloco.Paragrafo, bloco.Marcador, negrito));
            }
            anterior.AddAfterSelf(novo);
            anterior = novo;
        }
        // Uma tabela pode ser o único bloco. Não deixe o texto antigo antes dela nem a seção
        // presa no parágrafo anterior à tabela.
        if (anterior.Name == W + "tbl" && (secao is not null || !anterior.ElementsAfterSelf(W + "p").Any()))
        {
            var fim = new XElement(W + "p", new XElement(W + "pPr"));
            anterior.AddAfterSelf(fim);
            anterior = fim;
        }
        if (secao is not null) anterior.Element(W + "pPr")!.Add(new XElement(secao));
        p.Remove();
    }

    static void TrocarAssunto(XElement p, string assunto, TextoRico? rico = null)
    {
        var negritos = Runs(p).Where(RunNegrito).ToList();
        if (negritos.Count == 0)
        {
            var runs = Runs(p).ToList();
            runs[0].Element(W + "t")!.ReplaceWith(T(RotuloAssunto + " "));
            foreach (var r in runs.Skip(1)) r.Remove();
            AcrescentarValor(p, assunto, rico);
            return;
        }
        if (rico is not null)
        {
            negritos[0].AddBeforeSelf(RunsEmLinha(negritos[0].Element(W + "rPr"), rico, true));
            foreach (var r in negritos) r.Remove();
            return;
        }
        TrocarTextoRun(negritos[0], assunto);
        foreach (var r in negritos.Skip(1)) r.Remove();
    }

    /// <summary>O corpo e a data têm uma única separação de um parágrafo. Só a assinatura forma um bloco indivisível.</summary>
    internal static void ManterFechoJunto(XElement data)
    {
        // Preserve campos, marcadores, imagens e seções ao retirar sobras do modelo.
        static bool SoEspaco(XElement p) => p.Name == W + "p" &&
            p.Element(W + "pPr")?.Elements().Any(e => e.Name.LocalName is "sectPr" or "pageBreakBefore" or "numPr" or "pBdr") != true &&
            p.Elements().All(e => e.Name == W + "pPr" ||
                (e.Name == W + "r" && e.Elements().All(r => r.Name == W + "rPr" ||
                    (r.Name == W + "t" && string.IsNullOrWhiteSpace(r.Value)))));
        while (data.ElementsBeforeSelf().LastOrDefault() is { } anterior && SoEspaco(anterior))
            anterior.Remove();
        var espaco = Espacamento(data);
        DefinirMargem(espaco, "before", EspacoAntesDaDataPt);
        var ppr = data.Element(W + "pPr")!;
        ppr.Element(W + "keepNext")?.Remove();
        ppr.Element(W + "pageBreakBefore")?.Remove();
        data.Descendants(W + "br").Where(b => (string?)b.Attribute(W + "type") == "page").Remove();
        var seguintes = data.ElementsAfterSelf(W + "p").ToList();
        var linha = seguintes.FirstOrDefault(p => Texto(p).Trim() is { Length: >= 10 } t && t.All(c => c == '_'));
        if (linha is not null)
        {
            // A reserva acima do traço acompanha a assinatura mesmo no alto da próxima página,
            // onde o Word pode suprimir a margem anterior. A linha do traço completa a altura do selo.
            DefinirMargem(espaco, "after", 0);
            var vazios = linha.ElementsBeforeSelf().Reverse().TakeWhile(p => p != data && SoEspaco(p)).ToList();
            var intervalo = vazios.FirstOrDefault() ?? new XElement(W + "p");
            if (intervalo.Parent is null) linha.AddBeforeSelf(intervalo);
            foreach (var sobra in vazios.Skip(1)) sobra.Remove();
            var reserva = Espacamento(intervalo);
            DefinirMargem(reserva, "before", 0);
            DefinirMargem(reserva, "after", 0);
            DefinirMargem(Espacamento(linha), "before", 0);
            reserva.SetAttributeValue(W + "lineRule", "exact");
            reserva.SetAttributeValue(W + "line", Twips(ReservaAssinaturaPt));
            seguintes = data.ElementsAfterSelf(W + "p").ToList();
            while (SoEspaco(seguintes[^1]))
            {
                seguintes[^1].Remove();
                seguintes.RemoveAt(seguintes.Count - 1);
            }
        }
        for (var i = 0; i < seguintes.Count - 1; i++) ManterComProximo(seguintes[i]);
    }

    static void ManterComProximo(XElement p)
    {
        var ppr = p.Element(W + "pPr");
        if (ppr is null) { ppr = new XElement(W + "pPr"); p.AddFirst(ppr); }
        ppr.Element(W + "keepNext")?.Remove();
        var k = new XElement(W + "keepNext");
        // ordem do esquema: pStyle vem antes de keepNext
        if (ppr.Element(W + "pStyle") is { } estilo) estilo.AddAfterSelf(k); else ppr.AddFirst(k);
    }

    static string Twips(double pt) => ((int)Math.Round(pt * 20)).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A margem de cima que o DOCX gerado leva, em twips, quando a do modelo deixa o corpo por cima da faixa do cabeçalho
    /// (<see cref="LayoutDespacho.TopoDoCorpoPt"/>); null quando a margem do modelo já basta.</summary>
    internal static string? MargemDeCimaCorrigida(LayoutDespacho l) =>
        Math.Round(l.TopoDoCorpoPt * 20) > Math.Round(l.MargemTopoPt * 20) ? Twips(l.TopoDoCorpoPt) : null;

    /// <summary>A margem de cima do modelo, em twips, como está escrita no <c>w:pgMar</c>.</summary>
    internal static string MargemDeCimaDoModelo(LayoutDespacho l) => Twips(l.MargemTopoPt);

    /// <summary>O corpo começa abaixo da faixa do cabeçalho em todas as folhas (correção de 2026-11-16; o defeito é do modelo do kit, que não
    /// muda: a correção é só na cópia gerada). A margem de cima da seção passa a <see cref="MargemDeCimaCorrigida"/> e o parágrafo vazio que
    /// abre o corpo perde o mesmo tanto de espaço depois (<see cref="LayoutDespacho.CompensacaoInicialPt"/>), para a 1ª folha ficar igual.</summary>
    internal static void AfastarDoCabecalho(XDocument doc, LayoutDespacho l)
    {
        if (MargemDeCimaCorrigida(l) is not { } topo) return;
        var original = MargemDeCimaDoModelo(l);
        foreach (var mar in doc.Descendants(W + "sectPr").Select(s => s.Element(W + "pgMar")).Where(m => (string?)m?.Attribute(W + "top") == original).ToList())
            mar!.SetAttributeValue(W + "top", topo);

        if (l.CompensacaoInicialPt <= 0 || doc.Root!.Element(W + "body")!.Elements(W + "p").FirstOrDefault() is not { } primeiro) return;
        var espaco = Espacamento(primeiro);
        DefinirMargem(espaco, "after", Math.Max(0, l.Formatos[0].DepoisPt - l.CompensacaoInicialPt));
    }

    // Preserve a entrelinha e as margens externas do modelo uma única vez por campo.
    internal static void AjustarEspacoInterno(XElement p, int indice, int total)
    {
        if (total < 2) return;
        var espaco = Espacamento(p);
        if (indice > 0) DefinirMargem(espaco, "before", 0);
        if (indice < total - 1) DefinirMargem(espaco, "after", 0);
    }

    static void DefinirMargem(XElement espaco, string lado, double pontos)
    {
        espaco.SetAttributeValue(W + lado, Twips(pontos));
        espaco.SetAttributeValue(W + (lado + "Lines"), null);
        espaco.SetAttributeValue(W + (lado + "Autospacing"), "0");
    }

    static XElement Espacamento(XElement paragrafo)
    {
        var ppr = paragrafo.Element(W + "pPr");
        if (ppr is null) { ppr = new XElement(W + "pPr"); paragrafo.AddFirst(ppr); }
        var espaco = ppr.Element(W + "spacing");
        if (espaco is null)
        {
            // ordem do esquema: spacing vem depois de pStyle, keepNext, keepLines… e antes de ind, jc e rPr
            espaco = new XElement(W + "spacing");
            var antes = ppr.Elements().LastOrDefault(e => e.Name.LocalName is "pStyle" or "keepNext" or "keepLines" or "pageBreakBefore" or "framePr"
                or "widowControl" or "numPr" or "suppressLineNumbers" or "pBdr" or "shd" or "tabs" or "suppressAutoHyphens" or "kinsoku" or "wordWrap"
                or "overflowPunct" or "topLinePunct" or "autoSpaceDE" or "autoSpaceDN" or "bidi" or "adjustRightInd" or "snapToGrid");
            if (antes is null) ppr.AddFirst(espaco); else antes.AddAfterSelf(espaco);
        }
        return espaco;
    }

    public const double EspacoAntesDaDataPt = 18;
    public const double ReservaAssinaturaPt = 52;

    static void TrocarData(XElement p, string data)
    {
        foreach (var t in p.Descendants(W + "t"))
            if (t.Value.Contains(MarcaData, StringComparison.Ordinal))
            {
                t.ReplaceWith(T(t.Value.Replace(MarcaData, data, StringComparison.Ordinal)));
                return;
            }
        throw new ModeloForaDoPadraoException(MarcaData); // a marca está dividida entre runs
    }

    static void TrocarTextoRun(XElement r, string texto)
    {
        var ts = r.Elements(W + "t").ToList();
        ts[0].ReplaceWith(T(texto));
        foreach (var t in ts.Skip(1)) t.Remove();
    }

    /// <summary>O primeiro run com texto fica com <paramref name="texto"/>; os outros runs com texto saem.</summary>
    static void TrocarTexto(XElement p, string texto)
    {
        var runs = Runs(p).ToList();
        TrocarTextoRun(runs[0], texto);
        foreach (var r in runs.Skip(1)) r.Remove();
    }

    /// <summary>Cópia sem <c>w14:paraId</c>/<c>w14:textId</c> (nunca há id repetido).</summary>
    static XElement Clonar(XElement p)
    {
        var c = new XElement(p);
        foreach (var e in c.DescendantsAndSelf())
        {
            e.Attribute(W14 + "paraId")?.Remove();
            e.Attribute(W14 + "textId")?.Remove();
        }
        return c;
    }

    // ---------- zip ----------

    /// <summary>Um ZIP novo com as entradas do modelo na mesma ordem, mesma data e conteúdo copiado, exceto o <c>document.xml</c>.</summary>
    internal static byte[] GravarDocx(byte[] modelo, string documentoXml) =>
        GravarPartes(modelo, new Dictionary<string, string>(StringComparer.Ordinal) { [Documento] = documentoXml });

    /// <summary>O pacote com as partes de <paramref name="partes"/> trocadas (UTF-8 sem BOM); as demais, a ordem, as datas e a compressão
    /// ficam como no original.</summary>
    internal static byte[] GravarPartes(byte[] modelo, IReadOnlyDictionary<string, string> partes)
    {
        using var origem = new ZipArchive(new MemoryStream(modelo), ZipArchiveMode.Read);
        using var ms = new MemoryStream();
        using (var destino = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var e in origem.Entries)
            {
                var nivel = e.CompressedLength == e.Length && e.Length > 0 ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                var n = destino.CreateEntry(e.FullName, nivel);
                n.LastWriteTime = e.LastWriteTime;
                using var w = n.Open();
                if (partes.TryGetValue(e.FullName, out var xml)) w.Write(new UTF8Encoding(false).GetBytes(xml));
                else
                {
                    using var r = e.Open();
                    r.CopyTo(w);
                }
            }
        return ms.ToArray();
    }
}
