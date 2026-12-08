using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Xunit;

namespace Pmvni.Acompanhamento.Testes;

public sealed class PlanilhaComAbaDeApoioTestes : IDisposable
{
    readonly DirectoryInfo pasta = Directory.CreateTempSubdirectory("pmvni-lista-xlsx-");
    string Arquivo => Path.Combine(pasta.FullName, "processos.xlsx");
    const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string PR = "http://schemas.openxmlformats.org/package/2006/relationships";
    public void Dispose() => pasta.Delete(true);

    void Criar(string origemLista)
    {
        using var zip = ZipFile.Open(Arquivo, ZipArchiveMode.Create);
        void Parte(string nome, string xml)
        {
            using var parte = zip.CreateEntry(nome).Open();
            XDocument.Parse(xml).Save(parte);
        }
        Parte("xl/workbook.xml", $"""<workbook xmlns="{S}" xmlns:r="{R}"><sheets><sheet name="Processos" sheetId="1" r:id="aba"/><sheet name="Apoio" sheetId="2" r:id="apoio"/></sheets></workbook>""");
        Parte("_rels/.rels", $"""<Relationships xmlns="{PR}"><Relationship Id="workbook" Type="{R}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Parte("xl/_rels/workbook.xml.rels", $"""
            <Relationships xmlns="{PR}">
              <Relationship Id="aba" Type="{R}/worksheet" Target="worksheets/p.xml"/>
              <Relationship Id="apoio" Type="{R}/worksheet" Target="worksheets/a.xml"/>
              <Relationship Id="strings" Type="{R}/sharedStrings" Target="sharedStrings.xml"/>
              <Relationship Id="calc" Type="{R}/calcChain" Target="calcChain.xml"/>
            </Relationships>
            """);
        Parte("xl/calcChain.xml", $"""<calcChain xmlns="{S}"><c r="D3" i="1"/></calcChain>""");
        Parte("[Content_Types].xml", """
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/p.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/worksheets/a.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>
              <Override PartName="/xl/calcChain.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml"/>
            </Types>
            """);
        Parte("xl/sharedStrings.xml", $"""<sst xmlns="{S}"><si><t>EM ANÁLISE</t></si></sst>""");
        Parte("xl/worksheets/a.xml", $"""
            <worksheet xmlns="{S}"><sheetData><row><c r="A2" t="s"><v>0</v></c></row>
            <row r="3"><c r="A3" t="str"><v>CONCLUÍDO</v></c></row></sheetData></worksheet>
            """);
        Parte("xl/worksheets/p.xml", $"""
            <worksheet xmlns="{S}" xmlns:x14="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main" xmlns:xm="http://schemas.microsoft.com/office/excel/2006/main">
              <sheetData>
                <row r="1"><c r="A1" t="str"><v>Processo</v></c><c r="B1" t="str"><v>Status</v></c><c r="C1" t="str"><v>Conferido</v></c><c r="D1" t="str"><v>Total</v></c></row>
                <row r="2" ht="24" customHeight="1"><c r="A2" t="str"><v>01/2026</v></c><c r="C2" t="b"><v>1</v></c><c r="D2"><f t="shared" si="0"/></c></row>
                <row r="3"><c r="A3" t="str"><v>02/2026</v></c><c r="D3"><f t="shared" si="0" ref="D2:D3">C3+1</f></c></row>
              </sheetData>
              <extLst><ext uri="validacao"><x14:dataValidations><x14:dataValidation type="list"><x14:formula1><xm:f>{origemLista}!$A$2:$A$3</xm:f></x14:formula1><xm:sqref>B2:B20</xm:sqref></x14:dataValidation></x14:dataValidations></ext></extLst>
            </worksheet>
            """);
    }

    [Theory]
    [InlineData("Apoio")]
    [InlineData("'APOIO'")]
    public void Lista_referencia_aba_por_nome_e_aceita_linha_sem_indice(string origem)
    {
        Criar(origem);
        var aba = Assert.Single(LeitorPlanilha.LerTodas(Arquivo));
        Assert.Equal(new[] { "EM ANÁLISE", "CONCLUÍDO" }, aba.Coluna(ChaveColuna.Status)!.Opcoes);
        Assert.Equal("VERDADEIRO", aba.Linhas[0].Celula(2).Texto);
    }

    [Fact]
    public void Lista_com_aba_removida_nao_usa_protocolos_da_aba_atual()
    {
        Criar("Ausente");
        Assert.Empty(LeitorPlanilha.Ler(Arquivo).Coluna(ChaveColuna.Status)!.Opcoes);
    }

    [Fact]
    public void Formula_compartilhada_aparece_com_referencias_da_propria_linha()
    {
        Criar("Apoio");
        var linhas = LeitorPlanilha.Ler(Arquivo).Linhas;
        Assert.Equal("C2+1", linhas[0].Celula(3).Formula);
        Assert.Equal("C3+1", linhas[1].Celula(3).Formula);
    }

    [Fact]
    public void Nova_linha_sem_tabela_herda_formula_e_altura_e_retira_cadeia_antiga()
    {
        Criar("Apoio");
        var linhas = GravadorPlanilha.Gravar(Arquivo, [new Alteracao(null, null,
            new Dictionary<int, ValorNovo> { [0] = new(Texto: "03/2026"), [4] = new(Texto: "peça nova") })],
            pasta.FullName, novaColuna: "Complemento");
        Assert.Equal(4, Assert.Single(linhas));
        var aba = LeitorPlanilha.Ler(Arquivo);
        var nova = Assert.Single(aba.Linhas, l => l.Processo == "03/2026");
        Assert.Equal("C4+1", nova.Celula(3).Formula);
        Assert.Equal("peça nova", nova.Celula(4).Texto);
        Assert.Equal("Complemento", aba.Colunas[^1].Titulo);
        using var zip = ZipFile.OpenRead(Arquivo);
        Assert.Null(zip.GetEntry("xl/calcChain.xml"));
        XDocument Ler(string nome) { using var s = zip.GetEntry(nome)!.Open(); return XDocument.Load(s); }
        Assert.DoesNotContain(Ler("xl/_rels/workbook.xml.rels").Root!.Elements(), e => (string?)e.Attribute("Id") == "calc");
        Assert.DoesNotContain(Ler("[Content_Types].xml").Root!.Elements(), e => (string?)e.Attribute("PartName") == "/xl/calcChain.xml");
        XNamespace ns = S;
        var doc = Ler("xl/worksheets/p.xml");
        Assert.Equal("24", doc.Descendants(ns + "row").Single(e => (int?)e.Attribute("r") == 4).Attribute("ht")?.Value);
        Assert.Equal("24", doc.Descendants(ns + "col").Single().Attribute("width")?.Value);
    }

    [Theory]
    [InlineData("""{"candidate":{"InscImob":"01011180077001"}}""", "01.01.118.0077.001")]
    [InlineData("""{"candidate":{"inscricao":"a confirmar"}}""", null)]
    [InlineData("{", null)]
    public void Inscricao_na_consulta_do_lote_usa_somente_valor_identificado(string json, string? esperado)
    {
        var inscricao = DadosDoProcesso.InscricaoDaConsulta(Encoding.UTF8.GetBytes(json));
        Assert.Equal(esperado, inscricao is null ? null : DadosDoProcesso.InscricaoParaPlanilha(inscricao));
        Assert.True(DadosDoProcesso.DaCapa("{"u8, "relatório").Vazia);
        Assert.Equal("RUA DAS ACÁCIAS", DadosDoProcesso.ParaPlanilha(" Rua das Acácias "));
    }
}
