using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace Pmvni.Acompanhamento.Testes;

public sealed class IntegridadePlanilhaTestes(Xunit.Abstractions.ITestOutputHelper saida) : IDisposable
{
    readonly DirectoryInfo pasta = Directory.CreateTempSubdirectory("pmvni-integridade-");
    string Arquivo => Path.Combine(pasta.FullName, "processos.xlsx");
    public void Dispose() => pasta.Delete(true);

    const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string PR = "http://schemas.openxmlformats.org/package/2006/relationships";

    void Criar(string linhas, string extras = "", string propriedades = "", string colunaB = "Local")
    {
        using var zip = ZipFile.Open(Arquivo, ZipArchiveMode.Create);
        void Parte(string nome, string xml)
        {
            using var parte = zip.CreateEntry(nome).Open();
            XDocument.Parse(xml).Save(parte);
        }
        Parte("xl/workbook.xml", $"""<workbook xmlns="{S}" xmlns:r="{R}">{propriedades}<sheets><sheet name="Processos" sheetId="1" r:id="aba"/></sheets></workbook>""");
        Parte("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="{PR}"><Relationship Id="aba" Type="{R}/worksheet" Target="worksheets/p.xml"/></Relationships>""");
        Parte("xl/worksheets/p.xml", $"""
            <worksheet xmlns="{S}">
              <sheetData>
                <row r="1"><c r="A1" t="str"><v>Processo</v></c><c r="B1" t="str"><v>{colunaB}</v></c><c r="C1" t="str"><v>Autor</v></c></row>
                {linhas}
              </sheetData>
              {extras}
            </worksheet>
            """);
    }

    [Theory]
    [InlineData("", "46368.5", "46369.5")]
    [InlineData("""<workbookPr date1904="0"/>""", "46368.5", "46369.5")]
    [InlineData("""<workbookPr date1904="false"/>""", "46368.5", "46369.5")]
    [InlineData("""<workbookPr date1904="1"/>""", "44906.5", "44907.5")]
    [InlineData("""<workbookPr date1904="true"/>""", "44906.5", "44907.5")]
    public void Datas_respeitam_a_base_da_pasta_e_preservam_hora_e_numeros(string propriedades, string serial, string esperado)
    {
        Criar($"""<row r="2"><c r="A2" t="str"><v>01/2026</v></c><c r="B2"><v>{serial}</v></c><c r="C2"><v>25</v></c></row>""",
            propriedades: propriedades, colunaB: "Atualização");
        var data = new DateTime(2026, 12, 12, 12, 0, 0);
        var linha = Assert.Single(LeitorPlanilha.Ler(Arquivo).Linhas);
        Assert.Equal(data, linha.Atualizacao);
        Assert.Equal("12/12/2026", linha.Texto(ChaveColuna.Atualizacao));
        Assert.Equal(25d, linha.Celula(2).Numero);

        GravadorPlanilha.Gravar(Arquivo, [new(2, "01/2026", new Dictionary<int, ValorNovo>
        {
            [1] = new(Data: data.AddDays(1)), [2] = new(Numero: 26)
        })]);
        var relida = Assert.Single(LeitorPlanilha.Ler(Arquivo).Linhas);
        Assert.Equal(data.AddDays(1), relida.Atualizacao);
        Assert.Equal(26d, relida.Celula(2).Numero);
        using var zip = ZipFile.OpenRead(Arquivo);
        using var folha = zip.GetEntry("xl/worksheets/p.xml")!.Open();
        XNamespace ns = S;
        var b2 = XDocument.Load(folha).Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "B2");
        Assert.Equal(esperado, b2.Element(ns + "v")!.Value);
    }

    [Fact]
    public void Preenchimento_automatico_preserva_formula_sem_cache_e_edicao_do_mesmo_lote()
    {
        Criar("""<row r="2"><c r="A2" t="str"><v>01/2026</v></c><c r="C2"><f>A2</f></c></row>""");
        GravadorPlanilha.Gravar(Arquivo, [
            new(2, "01/2026", new Dictionary<int, ValorNovo> { [1] = new("Digitado") }),
            new(2, "01/2026", new Dictionary<int, ValorNovo> { [1] = new("Automático"), [2] = new("Autor") }, SomenteSeVazias: true)
        ]);
        var linha = Assert.Single(LeitorPlanilha.Ler(Arquivo).Linhas);
        Assert.Equal("Digitado", linha.Celula(1).Texto);
        Assert.Equal("A2", linha.Celula(2).Formula);
    }

    [Fact]
    public void Edita_linha_sem_indice_preservando_as_celulas_implicitas()
    {
        Criar("""<row><c r="A5" t="str"><v>01/2026</v></c><c t="str"><v>Local</v></c><c t="str"><v>Autor</v></c></row>""");
        GravadorPlanilha.Gravar(Arquivo, [new(5, "01/2026", new Dictionary<int, ValorNovo> { [1] = new("Novo local") })]);
        var linha = Assert.Single(LeitorPlanilha.Ler(Arquivo).Linhas);
        Assert.Equal("01/2026", linha.Processo);
        Assert.Equal("Novo local", linha.Celula(1).Texto);
        Assert.Equal("Autor", linha.Celula(2).Texto);
        using var zip = ZipFile.OpenRead(Arquivo);
        using var folha = zip.GetEntry("xl/worksheets/p.xml")!.Open();
        XNamespace ns = S;
        Assert.Equal(2, XDocument.Load(folha).Descendants(ns + "row").Count());
    }

    [Fact]
    public void Leitura_de_aba_esparsa_nao_aloca_uma_amostra_por_linha_vazia()
    {
        Criar("""
            <row r="2"><c r="A2" t="str"><v>01/2026</v></c><c r="B2" t="str"><v>Centro</v></c></row>
            <row r="200000"><c r="B200000" t="str"><v>Zona rural</v></c><c r="C200000"><v>21</v></c></row>
            """, """<dataValidations><dataValidation type="list" sqref="B2:B200000"><formula1>$B$2:$B$200000</formula1></dataValidation></dataValidations>""");
        _ = LeitorPlanilha.Ler(Arquivo);
        var antes = GC.GetAllocatedBytesForCurrentThread();
        var p = LeitorPlanilha.Ler(Arquivo);
        var alocado = GC.GetAllocatedBytesForCurrentThread() - antes;
        saida.WriteLine($"Bytes alocados na leitura da aba esparsa: {alocado}");
        Assert.Equal(["Centro", "Zona rural"], p.Colunas[1].Opcoes);
        Assert.Equal(TipoColuna.Numero, p.Colunas[2].Tipo);
        Assert.InRange(alocado, 0, 2 * 1024 * 1024);
    }

    [Theory]
    [InlineData("[]", null)]
    [InlineData("""{"capa":false,"inscricao_imobiliaria":"01.01.118.0077.001"}""", "01011180077001")]
    [InlineData("""{"localizacao":{"dados":[{"rotulo":"Inscrição","valor":"01.01.118.0077.001"}]}}""", "01011180077001")]
    [InlineData("""{"capa":{"quadros":[]},"localizacao":[],"campos":false}""", null)]
    public void Relatorio_incompleto_ainda_permite_consultar_a_inscricao(string json, string? inscricao)
    {
        var dado = DadosDoProcesso.DaCapa(System.Text.Encoding.UTF8.GetBytes(json), "relatório");
        Assert.Equal(inscricao, dado.Inscricao);
        Assert.Equal(inscricao is null ? null : "relatório", dado.FonteInscricao);
    }

    [Theory]
    [InlineData("1e999")]
    [InlineData("NaN")]
    public void Campo_numerico_preserva_como_texto_um_valor_nao_finito(string valor)
    {
        Assert.Equal(new ValorNovo(Texto: valor), FormularioProcesso.ValorDeNumero(valor));
    }
}
