using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

/// <summary>Editor de texto do despacho (2026-12-02): a formatação do editor (negrito, itálico, sublinhado, tachado, tamanho, marca-texto,
/// alinhamento e listas) chega ao DOCX nos cinco tipos, e o DOCX continua passando na validação contra o modelo do kit.</summary>
public sealed class TextoRicoTestes
{
    static readonly XNamespace W = PreenchimentoDocxTestes.W;
    static readonly DateOnly Hoje = new(2099, 3, 10);
    static readonly EtapaDespacho Etapa = new("DESPACHO 03 - 2099-03-10", "DESPACHO 03 - 2099-03-10", 3, Hoje, true);

    /// <summary>"Apresentar a **planta** _ampliada_." + lista com marcadores de dois itens, justificado.</summary>
    static TextoRico Exemplo() => new([
        new ParagrafoRico([new("Apresentar a "), new("planta", Negrito: true), new(" "), new("ampliada", Italico: true, Sublinhado: true, TamanhoPt: 15),
            new(" com "), new("cotas", Marca: CorMarcaTexto.Amarelo), new(".")], AlinhamentoRico.Justificado),
        new ParagrafoRico([new("Planta de situação", Tachado: true)], Lista: ListaRica.Marcadores),
        new ParagrafoRico([new("Planta de cobertura")], AlinhamentoRico.Centro, ListaRica.Marcadores),
    ]);

    [Fact]
    public void Cor_fonte_e_sobrescrito_da_folha_sobrevivem_ao_rascunho_e_ao_Docx()
    {
        var trecho = new TrechoRico("2", Cor: "174C9B", Fonte: "Cambria", Posicao: "superscript");
        var rico = new TextoRico([new ParagrafoRico([trecho])]);
        var lido = TextoRicoJson.Ler(TextoRicoJson.Escrever(rico))!.Paragrafos.Single().Trechos.Single();
        Assert.Equal(trecho, lido);
        var formato = TextoRicoDocx.Run(null, lido).Element(W + "rPr")!;
        Assert.Equal("174C9B", (string?)formato.Element(W + "color")?.Attribute(W + "val"));
        Assert.Equal("Cambria", (string?)formato.Element(W + "rFonts")?.Attribute(W + "hAnsi"));
        Assert.Equal("superscript", (string?)formato.Element(W + "vertAlign")?.Attribute(W + "val"));
    }

    static List<XElement> Paragrafos(byte[] docx) => PreenchimentoDocxTestes.Paragrafos(PreenchimentoDocxTestes.Documento(docx));

    static string Texto(XElement p) => PreenchimentoDocxTestes.Texto(p);

    static string? Jc(XElement p) => (string?)p.Element(W + "pPr")?.Element(W + "jc")?.Attribute(W + "val");

    static XElement RunCom(XElement p, string texto) => p.Elements(W + "r").First(r => string.Concat(r.Elements(W + "t").Select(t => t.Value)) == texto);

    [Fact]
    public void run_leva_a_formatacao_na_ordem_do_esquema()
    {
        var modelo = new XElement(W + "rPr", new XElement(W + "rFonts", new XAttribute(W + "ascii", "Verdana")), new XElement(W + "sz", new XAttribute(W + "val", "24")));
        var r = TextoRicoDocx.Run(modelo, new TrechoRico("x", true, true, true, true, 16, CorMarcaTexto.Verde));
        var nomes = r.Element(W + "rPr")!.Elements().Select(e => e.Name.LocalName).ToList();
        Assert.Equal(["rFonts", "b", "i", "strike", "sz", "szCs", "highlight", "u"], nomes);
        Assert.Equal("32", (string?)r.Element(W + "rPr")!.Element(W + "sz")!.Attribute(W + "val"));
        Assert.Equal("green", (string?)r.Element(W + "rPr")!.Element(W + "highlight")!.Attribute(W + "val"));
        Assert.Equal("single", (string?)r.Element(W + "rPr")!.Element(W + "u")!.Attribute(W + "val"));
        // Trecho sem formatação: o rPr do modelo como está.
        Assert.Equal(modelo.ToString(), TextoRicoDocx.Run(modelo, new TrechoRico("y")).Element(W + "rPr")!.ToString());
    }

    [Fact]
    public void modelo_junta_trechos_iguais_tira_vazios_e_numera_listas()
    {
        var t = new TextoRico([
            new ParagrafoRico([new("a"), new(""), new("b"), new("c", Negrito: true)]),
            new ParagrafoRico([new("um")], Lista: ListaRica.Numerada),
            new ParagrafoRico([new("dois")], Lista: ListaRica.Numerada),
            new ParagrafoRico([new("x")]),
            new ParagrafoRico([new("um de novo")], Lista: ListaRica.Numerada),
            new ParagrafoRico([]),
        ]);
        Assert.Equal(5, t.Paragrafos.Count);
        Assert.Equal(2, t.Paragrafos[0].Trechos.Count);
        Assert.Equal(["", "1.", "2.", "", "1."], t.Marcadores());
        Assert.Equal("abc\num\ndois\nx\num de novo", t.TextoPlano);
        Assert.True(t.TemFormatacao);
        Assert.False(TextoRico.DeTexto("só texto").TemFormatacao);
        Assert.Equal("Apresentar", new TextoRico([new ParagrafoRico([new("  Apresentar. ")])]).Aparado(semPontoFinal: true).TextoPlano);
        Assert.Equal(CorMarcaTexto.Amarelo, TextoRico.DeRgb(255, 250, 250, 10));
        Assert.Equal(CorMarcaTexto.Nenhuma, TextoRico.DeRgb(0, 255, 255, 0));
    }

    [Fact]
    public void correcao_exigencia_formatada_vai_ao_docx_e_passa_na_validacao()
    {
        var kit = Ambiente.ExigirKit();
        var t = TipoDespacho.Correcao;
        var info = ConteudoDespachoTestes.Info(t);
        var tx = TextosFixos.Ler(kit, t);
        var r = ConteudoDespacho.Montar(t, RelatorioFicticio.Curto("0001/2099").Projeto, info, Etapa);
        var id = r.Pendencias[0].ItemId;
        var chave = "exigencia:" + id + ":texto";
        Assert.True(ConteudoDespacho.AceitaFormatacao(chave));
        Assert.False(ConteudoDespacho.AceitaFormatacao("exigencia:" + id + ":fundamento"));
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(r, chave, Exemplo()));
        Assert.Equal("Apresentar a planta ampliada com cotas. Planta de situação Planta de cobertura", r.Pendencias[0].Texto);

        // A prévia mostra o trecho com a formatação.
        var trecho = ConteudoDespacho.Previa(info, r, tx).SelectMany(p => p.TrechosOuTexto).Single(x => x.Chave == chave);
        Assert.NotNull(trecho.Rico);

        var modelo = PreenchimentoDocxTestes.Modelo(t);
        var d = r.Congelar(tx);
        Assert.Contains(15.0, d.TamanhosDoEditor);
        var docx = PreenchimentoDocx.Preencher(modelo, d);
        Assert.Empty(ValidacaoDespacho.Conteudo(modelo, docx, d));
        Assert.Empty(ValidacaoDespacho.Comparar(modelo, docx, d.TamanhosDoEditor));
        // Sem os tamanhos do editor, o tamanho 15 é tamanho direto fora do modelo.
        Assert.Contains(ValidacaoDespacho.Comparar(modelo, docx), e => e.Contains("sz", StringComparison.Ordinal));

        var ps = Paragrafos(docx);
        var i = ps.FindIndex(p => Texto(p).StartsWith("01. Apresentar a planta", StringComparison.Ordinal));
        Assert.True(i >= 0);
        Assert.Equal("both", Jc(ps[i]));
        Assert.NotNull(RunCom(ps[i], "01. ").Element(W + "rPr")!.Element(W + "b"));
        Assert.NotNull(RunCom(ps[i], "planta").Element(W + "rPr")!.Element(W + "b"));
        var ampliada = RunCom(ps[i], "ampliada").Element(W + "rPr")!;
        Assert.NotNull(ampliada.Element(W + "i"));
        Assert.NotNull(ampliada.Element(W + "u"));
        Assert.Equal("30", (string?)ampliada.Element(W + "sz")!.Attribute(W + "val"));
        Assert.Equal("yellow", (string?)RunCom(ps[i], "cotas").Element(W + "rPr")!.Element(W + "highlight")!.Attribute(W + "val"));
        // Listas: marcador, tabulação e recuo deslocado; o fundamento fecha o último parágrafo.
        Assert.Equal("•Planta de situação", Texto(ps[i + 1]));
        Assert.NotNull(ps[i + 1].Descendants(W + "tab").FirstOrDefault());
        Assert.Equal(TextoRicoDocx.RecuoLista.ToString(), (string?)ps[i + 1].Element(W + "pPr")!.Element(W + "ind")!.Attribute(W + "hanging"));
        Assert.NotNull(RunCom(ps[i + 1], "Planta de situação").Element(W + "rPr")!.Element(W + "strike"));
        Assert.StartsWith("•Planta de cobertura", Texto(ps[i + 2]), StringComparison.Ordinal);
        Assert.Equal("center", Jc(ps[i + 2]));
        Assert.Equal(d.Grupos[0].Exigencias[0].Fundamento, Texto(ps[i + 2])["•Planta de cobertura".Length..]);
        // A segunda exigência, sem formatação, segue numerada como antes.
        Assert.StartsWith("02. ", Texto(ps[i + 3]), StringComparison.Ordinal);
    }

    [Fact]
    public void formatacao_deixa_de_valer_quando_o_texto_muda_por_outro_caminho()
    {
        var info = ConteudoDespachoTestes.Info(TipoDespacho.Correcao);
        var r = ConteudoDespacho.Montar(TipoDespacho.Correcao, RelatorioFicticio.Curto("0001/2099").Projeto, info, Etapa);
        var id = r.Pendencias[0].ItemId;
        var chave = "exigencia:" + id + ":texto";
        ConteudoDespacho.AplicarEdicaoRica(r, chave, Exemplo());
        Assert.NotNull(r.Rico(chave, r.Pendencias[0].Texto));
        r.DefinirTexto(id, "Outro texto, escrito no cartão do passo 2.");
        Assert.Null(r.Rico(chave, r.Pendencias[0].Texto));
        Assert.Null(r.Congelar(TextosFixos.Ler(Ambiente.ExigirKit(), TipoDespacho.Correcao)).Grupos[0].Exigencias[0].Rico);
        // Texto sem formatação nenhuma não guarda formatação.
        ConteudoDespacho.AplicarEdicaoRica(r, chave, TextoRico.DeTexto("Simples."));
        Assert.Null(r.Rico(chave, r.Pendencias[0].Texto));
        Assert.Equal("Simples.", r.Pendencias[0].Texto);
    }

    [Fact]
    public void aprovacao_trecho_do_corpo_formatado_vai_ao_docx()
    {
        var kit = Ambiente.ExigirKit();
        var t = TipoDespacho.Aprovacao;
        var info = ConteudoDespachoTestes.Info(t);
        var tx = TextosFixos.Ler(kit, t);
        var r = ConteudoDespacho.Montar(t, RelatorioFicticio.Curto("0001/2099").Projeto, info, Etapa);
        ConteudoDespacho.AplicarEdicao(r, ConteudoDespacho.ChaveIntervencao, "obra nova");
        ConteudoDespacho.AplicarEdicao(r, ConteudoDespacho.ChaveArea, "210,52");
        var trecho = ConteudoDespacho.Previa(info, r, tx).SelectMany(p => p.TrechosOuTexto).First(x => x.Chave?.StartsWith("corpo:", StringComparison.Ordinal) == true);
        var rico = new TextoRico([new ParagrafoRico([new(trecho.Valor!, Negrito: true, Marca: CorMarcaTexto.Ciano)], AlinhamentoRico.Direita)]);
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(r, trecho.Chave!, rico));

        var modelo = PreenchimentoDocxTestes.Modelo(t);
        var d = r.Congelar(tx);
        Assert.NotNull(d.CorpoRico);
        var docx = PreenchimentoDocx.Preencher(PreenchimentoDocx.ComProfissional(modelo, null), d);
        Assert.Empty(ValidacaoDespacho.Conteudo(modelo, docx, d));
        Assert.Empty(ValidacaoDespacho.Comparar(modelo, docx, d.TamanhosDoEditor));
        var p = Paragrafos(docx).Single(x => Texto(x).Contains(trecho.Valor!, StringComparison.Ordinal));
        Assert.Equal("right", Jc(p));
        var run = RunCom(p, trecho.Valor!).Element(W + "rPr")!;
        Assert.NotNull(run.Element(W + "b"));
        Assert.Equal("cyan", (string?)run.Element(W + "highlight")!.Attribute(W + "val"));
        // As lacunas resolvidas continuam no DOCX.
        Assert.Contains(Paragrafos(docx), x => Texto(x).Contains("210,52", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(TipoDespacho.Generico, "formulario:Texto")]
    [InlineData(TipoDespacho.Entrega, "formulario:Descrição do material")]
    [InlineData(TipoDespacho.Devolucao, "formulario:Encaminhamento")]
    public void formulario_campo_formatado_vai_ao_docx(TipoDespacho tipo, string chave)
    {
        var kit = Ambiente.ExigirKit();
        var modelos = FormularioDespacho.IncluirModelos(RegistroModelos.Ler(kit), kit);
        var m = modelos.Modelos.Single(x => x.Tipo == tipo);
        var bytes = File.ReadAllBytes(m.Caminho);
        var info = PreenchimentoDocx.LerModelo(bytes, tipo);
        var textos = new TextosFixos(tipo, m.CaminhoRelativo, m.Sha256, []);
        var r = ConteudoDespacho.MontarEmBranco(tipo, info, Hoje, "1000/2099", "Exemplo");
        foreach (var c in ConteudoDespacho.Previa(info, r, textos).SelectMany(p => p.TrechosOuTexto).Where(t => t.Faltando != null && t.Chave != chave))
            ConteudoDespacho.AplicarEdicao(r, c.Chave!, "Valor fictício");
        Assert.True(ConteudoDespacho.RedacaoNaFolha(chave));
        Assert.False(ConteudoDespacho.RedacaoNaFolha("cabecalho:protocolo"));
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(r, chave, Exemplo()));
        Assert.Empty(r.Faltando());

        var d = r.Congelar(textos);
        Assert.NotNull(d.FormularioRico);
        var docx = PreenchimentoDocx.Preencher(bytes, d);
        Assert.Empty(ValidacaoDespacho.Comparar(FormularioDespacho.ComFecho(bytes), docx, d.TamanhosDoEditor));
        Assert.Empty(ValidacaoDespacho.Conteudo(FormularioDespacho.ComFecho(bytes), docx, d));
        var ps = Paragrafos(docx);
        var p = ps.First(x => Texto(x).Contains("Apresentar a planta", StringComparison.Ordinal));
        Assert.NotNull(RunCom(p, "planta").Element(W + "rPr")!.Element(W + "b"));
        Assert.Equal("30", (string?)RunCom(p, "ampliada").Element(W + "rPr")!.Element(W + "sz")!.Attribute(W + "val"));
        Assert.Equal("both", Jc(p));
        if (tipo is TipoDespacho.Generico or TipoDespacho.Devolucao)
        {
            // O campo é o parágrafo inteiro: um parágrafo por parágrafo do editor, com lista e alinhamento.
            var i = ps.IndexOf(p);
            Assert.Equal("•Planta de situação", Texto(ps[i + 1]));
            Assert.Equal("center", Jc(ps[i + 2]));
        }
        else
        {
            // No meio da frase: quebras de linha no mesmo parágrafo, e o texto fixo em volta continua.
            Assert.StartsWith("Material entregue: Apresentar a planta", Texto(p), StringComparison.Ordinal);
            Assert.True(p.Descendants(W + "br").Count() >= 2);
            Assert.Contains("•Planta de situação", Texto(p), StringComparison.Ordinal);
        }
        // O DOCX abre como ZIP válido, com as mesmas partes do modelo.
        using var zip = new ZipArchive(new MemoryStream(docx));
        Assert.NotNull(zip.GetEntry("word/document.xml"));
    }

    /// <summary>Texto, tabela 2×2 (com negrito numa célula) e texto depois.</summary>
    static TextoRico ComTabela() => new([
        new ParagrafoRico([new("Apresentar o quadro de áreas:")]),
        ParagrafoRico.DeTabela([
            [[new TrechoRico("Ambiente", Negrito: true)], [new TrechoRico("Área (m²)", Negrito: true)]],
            [[new TrechoRico("Sala")], [new TrechoRico("12,50")]],
        ]),
        new ParagrafoRico([new("conforme o projeto.")]),
    ]);

    [Fact]
    public void correcao_tabela_na_exigencia_vira_w_tbl_e_passa_na_validacao()
    {
        var kit = Ambiente.ExigirKit();
        var t = TipoDespacho.Correcao;
        var info = ConteudoDespachoTestes.Info(t);
        var tx = TextosFixos.Ler(kit, t);
        var r = ConteudoDespacho.Montar(t, RelatorioFicticio.Curto("0001/2099").Projeto, info, Etapa);
        var chave = "exigencia:" + r.Pendencias[0].ItemId + ":texto";
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(r, chave, ComTabela()));
        Assert.Contains("Ambiente | Área (m²); Sala | 12,50", r.Pendencias[0].Texto, StringComparison.Ordinal);

        var modelo = PreenchimentoDocxTestes.Modelo(t);
        var d = r.Congelar(tx);
        var docx = PreenchimentoDocx.Preencher(modelo, d);
        Assert.Empty(ValidacaoDespacho.Conteudo(modelo, docx, d));
        Assert.Empty(ValidacaoDespacho.Comparar(modelo, docx, d.TamanhosDoEditor));
        var corpo = PreenchimentoDocxTestes.Documento(docx).Root!.Element(W + "body")!;
        var tbl = Assert.Single(corpo.Elements(W + "tbl"));
        Assert.Equal(2, tbl.Elements(W + "tr").Count());
        Assert.Equal(2, tbl.Element(W + "tblGrid")!.Elements(W + "gridCol").Count());
        Assert.NotNull(tbl.Descendants(W + "tblBorders").SingleOrDefault());
        var celula = tbl.Elements(W + "tr").First().Elements(W + "tc").First();
        Assert.Equal("Ambiente", Texto(celula.Element(W + "p")!));
        Assert.NotNull(celula.Descendants(W + "b").FirstOrDefault());
        // A tabela fica entre o parágrafo do número e o do fundamento.
        Assert.StartsWith("01. Apresentar o quadro de áreas:", Texto((XElement)tbl.PreviousNode!), StringComparison.Ordinal);
        Assert.StartsWith("conforme o projeto (", Texto((XElement)tbl.NextNode!), StringComparison.Ordinal);
    }

    [Fact]
    public void uso_geral_tabela_vai_ao_docx()
    {
        var kit = Ambiente.ExigirKit();
        var tipo = TipoDespacho.Generico;
        var m = FormularioDespacho.IncluirModelos(RegistroModelos.Ler(kit), kit).Modelos.Single(x => x.Tipo == tipo);
        var bytes = File.ReadAllBytes(m.Caminho);
        var info = PreenchimentoDocx.LerModelo(bytes, tipo);
        var textos = new TextosFixos(tipo, m.CaminhoRelativo, m.Sha256, []);
        var r = ConteudoDespacho.MontarEmBranco(tipo, info, Hoje, "1000/2099", "Exemplo");
        foreach (var c in ConteudoDespacho.Previa(info, r, textos).SelectMany(p => p.TrechosOuTexto).Where(t => t.Faltando != null && t.Chave != "formulario:Texto"))
            ConteudoDespacho.AplicarEdicao(r, c.Chave!, "Valor fictício");
        Assert.True(ConteudoDespacho.AplicarEdicaoRica(r, "formulario:Texto", ComTabela()));
        var d = r.Congelar(textos);
        var docx = PreenchimentoDocx.Preencher(bytes, d);
        Assert.Empty(ValidacaoDespacho.Comparar(FormularioDespacho.ComFecho(bytes), docx, d.TamanhosDoEditor));
        Assert.Empty(ValidacaoDespacho.Conteudo(FormularioDespacho.ComFecho(bytes), docx, d));
        var corpo = PreenchimentoDocxTestes.Documento(docx).Root!.Element(W + "body")!;
        Assert.Single(corpo.Elements(W + "tbl"));
    }

    [Fact]
    public void markdown_da_ia_ida_e_volta()
    {
        var original = new TextoRico([
            new ParagrafoRico([new("Apresentar "), new("planta", Negrito: true), new(" e "), new("corte", Italico: true), new(" "),
                new("AA", Sublinhado: true), new(" "), new("sem", Tachado: true), new(" "), new("prazo", Marca: CorMarcaTexto.Verde), new(".")], AlinhamentoRico.Justificado),
            new ParagrafoRico([new("um")], Lista: ListaRica.Numerada),
            new ParagrafoRico([new("dois")], Lista: ListaRica.Numerada),
            ParagrafoRico.DeTabela([[[new TrechoRico("a|b")], [new TrechoRico("c", Negrito: true)]], [[new TrechoRico("d")], []]]),
        ]);
        var md = TextoRicoMarkdown.Escrever(original);
        Assert.Contains("**planta**", md, StringComparison.Ordinal);
        Assert.Contains("*corte*", md, StringComparison.Ordinal);
        Assert.Contains("<u>AA</u>", md, StringComparison.Ordinal);
        Assert.Contains("~~sem~~", md, StringComparison.Ordinal);
        Assert.Contains("==prazo==", md, StringComparison.Ordinal);
        Assert.Contains("\n1. um\n2. dois\n", md, StringComparison.Ordinal);
        Assert.Contains("| a\\|b | **c** |", md, StringComparison.Ordinal);

        var lido = TextoRicoMarkdown.Ler(md, original);
        Assert.Equal(4, lido.Paragrafos.Count);
        Assert.Equal(AlinhamentoRico.Justificado, lido.Paragrafos[0].Alinhamento);
        Assert.Contains(lido.Paragrafos[0].Trechos, t => t.Texto == "planta" && t.Negrito);
        Assert.Contains(lido.Paragrafos[0].Trechos, t => t.Texto == "corte" && t.Italico);
        Assert.Contains(lido.Paragrafos[0].Trechos, t => t.Texto == "AA" && t.Sublinhado);
        Assert.Contains(lido.Paragrafos[0].Trechos, t => t.Texto == "sem" && t.Tachado);
        Assert.Contains(lido.Paragrafos[0].Trechos, t => t.Texto == "prazo" && t.Marca != CorMarcaTexto.Nenhuma);
        Assert.Equal(ListaRica.Numerada, lido.Paragrafos[2].Lista);
        var tabela = lido.Paragrafos[3].Tabela!;
        Assert.Equal("a|b", string.Concat(tabela[0][0].Select(x => x.Texto)));
        Assert.True(tabela[0][1][0].Negrito);
        Assert.Equal(2, tabela[1].Count);
        // Marca sem par fica como texto; "nome_do_arquivo" não vira itálico.
        var solto = TextoRicoMarkdown.Ler("3 * 4 = 12 e nome_do_arquivo.dwg");
        Assert.Equal("3 * 4 = 12 e nome_do_arquivo.dwg", solto.TextoPlano);
        Assert.False(solto.TemFormatacao);
    }
}
