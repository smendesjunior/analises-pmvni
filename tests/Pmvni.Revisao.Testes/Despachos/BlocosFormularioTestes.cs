using System.Xml.Linq;
using Xunit;

namespace Pmvni.Revisao.Testes.DespachosTestes;

public sealed class BlocosFormularioTestes
{
    static readonly XNamespace W = PreenchimentoDocx.W;

    static XElement Corpo(byte[] bytes) => PreenchimentoDocx.LerDocumento(bytes).Root!.Element(W + "body")!;

    static byte[] Alterar(byte[] bytes, Action<XElement> alterar)
    {
        var corpo = Corpo(bytes);
        alterar(corpo);
        return PreenchimentoDocx.GravarDocx(bytes, corpo.Document!.ToString(SaveOptions.DisableFormatting));
    }

    static ParagrafoRico Tabela(string texto) => ParagrafoRico.DeTabela([[[new TrechoRico(texto)]]]);

    static DespachoFinal Final(TextoRico rico) => new(TipoDespacho.Generico, "", "", "", "Hoje", [], [])
    {
        ValoresFormulario = new Dictionary<string, string> { ["Texto"] = rico.TextoPlano, ["Data"] = "Hoje", ["Fim"] = "Fim" },
        FormularioRico = new Dictionary<string, TextoRico> { ["Texto"] = rico }
    };

    [Theory]
    [InlineData("Itens: [Texto] / [Fim]")]
    [InlineData("Itens: **[Texto] / [Fim]")]
    [InlineData("Itens: [Te**xto] / [Fim]")]
    [InlineData("Itens: [Texto]** / [Fim]")]
    public void ordem_independe_da_distribuicao_das_marcas(string campo)
    {
        var modelo = FormularioDespacho.ComFecho(DocxFicticio.Criar(campo));
        var d = Final(new TextoRico([new([new("A")]), Tabela("B"), new([new("C")]), Tabela("D"), new([new("E")])]));
        var gerado = PreenchimentoDocx.Preencher(modelo, d);
        Assert.Equal(["Itens: A", "B", "C", "D", "E / Fim"], Corpo(gerado).Elements().Take(5).Select(PreenchimentoDocx.Texto));
        Assert.Empty(ValidacaoDespacho.Conteudo(modelo, gerado, d));
        var trocado = Alterar(gerado, corpo =>
        {
            var tabela = corpo.Element(W + "tbl")!;
            var proximo = tabela.ElementsAfterSelf().First();
            tabela.Remove();
            proximo.AddAfterSelf(tabela);
        });
        Assert.Contains(ValidacaoDespacho.Conteudo(modelo, trocado, d), e => e.Contains("ordem"));
    }

    [Fact]
    public void tabela_antes_da_original_preserva_conteudo_e_estrutura()
    {
        var modelo = FormularioDespacho.ComFecho(Alterar(DocxFicticio.Criar("[Texto]"), corpo =>
            corpo.Element(W + "p")!.AddAfterSelf(TextoRicoDocx.Tabela(null, Tabela("Original").Tabela!, 8400))));
        var d = Final(new TextoRico([Tabela("Inserida")]));
        var gerado = PreenchimentoDocx.Preencher(modelo, d);
        Assert.Equal(["Inserida", "Original", "Venda Nova do Imigrante/ES, Hoje"], Corpo(gerado).Elements().Take(3).Select(PreenchimentoDocx.Texto));
        Assert.Empty(ValidacaoDespacho.Comparar(modelo, gerado));
        var adulterado = ValidacaoDespachoTestes.TrocarXml(gerado, ">Original<", ">Mudou<");
        Assert.Contains(ValidacaoDespacho.Comparar(modelo, adulterado), e => e.Contains("tabelas originais"));
    }

    [Fact]
    public void campo_em_celula_indisponivel_com_aviso_explicito()
    {
        var modelo = Alterar(DocxFicticio.Criar("[Texto]"), corpo => corpo.AddFirst(
            TextoRicoDocx.Tabela(null, Tabela("[Obrigatório]").Tabela!, 8400)));
        var erro = Assert.Throws<InvalidDataException>(() => new FormularioDespacho(modelo));
        Assert.Contains("[Obrigatório]", erro.Message);
        Assert.Contains("tabela", erro.Message);
    }

    [Fact]
    public void linha_interna_nao_descarta_aviso_e_fecho_tem_data()
    {
        var modelo = DocxFicticio.Criar("[Texto]", "____________", "[Aviso]");
        var f = new FormularioDespacho(modelo);
        Assert.Equal(["Texto", "Aviso", "Data"], f.Campos);
        Assert.True(f.IndiceDaData > 2);
        var valores = f.Campos.ToDictionary(c => c, c => c);
        var blocos = Corpo(f.Preencher(valores)).Elements(W + "p").Select(PreenchimentoDocx.Texto).ToArray();
        Assert.Equal(["Texto", "____________", "Aviso", "Venda Nova do Imigrante/ES, Data", ""], blocos.Take(5));
        Assert.StartsWith("__________", blocos[5]);
        valores.Remove("Data");
        Assert.Throws<ArgumentException>(() => f.Preencher(valores));
    }

    [Theory]
    [InlineData("REQUERENTE", "")]
    [InlineData("[Responsável]", "[Cargo]")]
    public void fecho_conhecido_pode_ser_reaplicado_sem_duplicar_data(string nome, string cargo)
    {
        var modelo = DocxFicticio.Criar("[Texto]", "___________", "[Aviso]", ">Cidade, [Data]", "", "_________________", nome, cargo);
        var f = new FormularioDespacho(FormularioDespacho.ComFecho(modelo));
        Assert.Equal(["Texto", "Aviso", "Data"], f.Campos);
        Assert.Equal(3, f.IndiceDaData);
        Assert.Single(f.Paragrafos, t => t.Contains("[Data]"));
    }

    [Fact]
    public void recusa_ancora_ambigua_sem_descartar_campos()
    {
        var modelo = DocxFicticio.Criar("[Texto]", ">Cidade, [Data]", "", "____________", "[Aviso]");
        Assert.Throws<InvalidDataException>(() => new FormularioDespacho(modelo));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void quebra_de_secao_acompanha_ultima_linha(bool rico)
    {
        var modelo = Alterar(DocxFicticio.Criar("[Texto]"), corpo => corpo.Element(W + "p")!.Element(W + "pPr")!.Add(
            new XElement(W + "sectPr", new XElement(W + "pgSz", new XAttribute(W + "orient", "landscape")))));
        var d = Final(TextoRico.DeTexto("A\nB\nC"));
        var docx = PreenchimentoDocx.Preencher(modelo, rico ? d : d with { FormularioRico = null });
        var p = Corpo(docx).Elements(W + "p").Take(3).ToArray();
        Assert.Equal(["A", "B", "C"], p.Select(PreenchimentoDocx.Texto));
        var secao = Assert.Single(p.Descendants(W + "sectPr"));
        Assert.Same(p[2], secao.Parent!.Parent);
        Assert.Equal("landscape", (string?)secao.Element(W + "pgSz")!.Attribute(W + "orient"));
    }

    [Fact]
    public void abertura_bloqueada_retem_mutex_e_copia_ate_o_fim_da_sta()
    {
        using var pasta = Ambiente.PastaDeTeste("word-simulado");
        var origem = Path.Combine(pasta.Caminho, "ficticio.docx");
        File.WriteAllBytes(origem, [1, 2]);
        using var liberar = new ManualResetEventSlim();
        var conversor = new ConversorWord(TimeSpan.FromMilliseconds(400));
        string? copia = null;
        var chamadas = 0;
        ResultadoConversao Executar() => conversor.ConverterEmSta(origem, pasta.Caminho, CancellationToken.None, (doc, pdf, token) =>
        {
            if (++chamadas == 1)
            {
                copia = doc;
                liberar.Wait(TimeSpan.FromSeconds(15));
                token.ThrowIfCancellationRequested();
            }
            File.WriteAllBytes(pdf, [.. "%PDF-"u8, .. new byte[1000]]);
            return null;
        }, TimeSpan.Zero);
        try
        {
            Assert.Equal("TEMPO_ESGOTADO", Executar().Motivo);
            Assert.True(File.Exists(copia));
            Assert.Equal("TEMPO_ESGOTADO", Executar().Motivo);
            Assert.Equal(1, chamadas);
        }
        finally { liberar.Set(); }
        Assert.NotNull(Executar().Pdf);
        Assert.Equal(2, chamadas);
        Assert.False(File.Exists(copia));
        Assert.Empty(Directory.GetDirectories(pasta.Caminho));
    }
}
