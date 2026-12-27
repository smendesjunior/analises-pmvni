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

    const string Tabelas = $"""<tableParts xmlns:r="{R}" count="2"><tablePart r:id="principal"/><tablePart r:id="apoio"/></tableParts>""";

    void Criar(string linhas, string extras = "", string propriedades = "", string colunaB = "Local", string? apoio = null, string outrosTitulos = "")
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
                <row r="1"><c r="A1" t="str"><v>Processo</v></c><c r="B1" t="str"><v>{colunaB}</v></c><c r="C1" t="str"><v>Autor</v></c>{outrosTitulos}</row>
                {linhas}
              </sheetData>
              {extras}
            </worksheet>
            """);
        if (apoio is null) return;
        Parte("xl/worksheets/_rels/p.xml.rels", $"""
            <Relationships xmlns="{PR}">
              <Relationship Id="principal" Type="{R}/table" Target="../tables/processos.xml"/>
              <Relationship Id="apoio" Type="{R}/table" Target="../tables/apoio.xml"/>
            </Relationships>
            """);
        Parte("xl/tables/processos.xml", $"""<table xmlns="{S}" ref="A1:C3"><autoFilter ref="A1:C3"/></table>""");
        Parte("xl/tables/apoio.xml", $"""<table xmlns="{S}" ref="{apoio}"><autoFilter ref="{apoio}"/></table>""");
    }

    [Theory]
    [InlineData("ausente", "0")]
    [InlineData("999999999999", "0")]
    [InlineData("2", "na")]
    public void Atributo_invalido_da_planilha_e_erro_de_arquivo_sem_substituir_o_original(string linha, string base1904)
    {
        Criar($"""<row r="{linha}"><c r="A2" t="str"><v>01/2099</v></c></row>""",
            propriedades: $"""<workbookPr date1904="{base1904}"/>""");
        var original = File.ReadAllBytes(Arquivo);
        Assert.Throws<InvalidDataException>(() => LeitorPlanilha.Ler(Arquivo));
        Assert.Throws<InvalidDataException>(() => LeitorPlanilha.LerTodas(Arquivo));
        Assert.Throws<InvalidDataException>(() => GravadorPlanilha.Gravar(Arquivo,
            [new(2, "01/2099", new Dictionary<int, ValorNovo> { [1] = new("Novo local") })]));
        Assert.Equal(original, File.ReadAllBytes(Arquivo));
        Assert.Single(pasta.GetFiles());
    }

    [Theory]
    [InlineData("1", 1, 1, 0)]
    [InlineData("59.5", 2, 28, 12)]
    [InlineData("61", 3, 1, 0)]
    public void Datas_do_inicio_de_1900_correspondem_aos_seriais_do_Excel(string serial, int mes, int dia, int hora)
    {
        Criar($"""<row r="2"><c r="A2" t="str"><v>01/2099</v></c><c r="B2"><v>{serial}</v></c></row>""", colunaB: "Atualização");
        var data = new DateTime(1900, mes, dia, hora, 0, 0);
        Assert.Equal(data, Assert.Single(LeitorPlanilha.Ler(Arquivo).Linhas).Atualizacao);
        GravadorPlanilha.Gravar(Arquivo, [new(2, "01/2099", new Dictionary<int, ValorNovo> { [1] = new(Data: data) })]);
        using var zip = ZipFile.OpenRead(Arquivo);
        using var folha = zip.GetEntry("xl/worksheets/p.xml")!.Open();
        XNamespace ns = S;
        var b2 = XDocument.Load(folha).Descendants(ns + "c").Single(c => (string?)c.Attribute("r") == "B2");
        Assert.Equal(serial, b2.Element(ns + "v")!.Value);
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
    public void Gravacao_adiada_nao_sobrescreve_outro_status_ao_liberar_o_arquivo()
    {
        Criar("""<row r="2"><c r="A2" t="str"><v>01/2026</v></c><c r="B2" t="str"><v>ABERTO</v></c></row>""", colunaB: "Status");
        var origem = LeitorPlanilha.Ler(Arquivo);
        var titulos = origem.Colunas.ToDictionary(c => c.Indice, c => c.Titulo);
        var edicao = FormularioProcesso.AlteracoesParaGravar(origem.Linhas[0],
            new Dictionary<int, ValorNovo> { [1] = new("DESPACHADO"), [2] = new("Texto ainda não gravado") }, [])
            .Select(a => a.ComConferencia(origem)).ToArray();
        using (new FileStream(Arquivo, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Throws<PlanilhaEmUsoException>(() => GravadorPlanilha.Gravar(Arquivo, edicao, cabecalhosOriginais: titulos));

        GravadorPlanilha.Gravar(Arquivo, [new(2, "01/2026", new Dictionary<int, ValorNovo> { [1] = new("FINALIZADO") })]);
        var antes = File.ReadAllBytes(Arquivo);
        var conflito = Assert.Throws<ConflitoCelulaException>(() => GravadorPlanilha.Gravar(Arquivo, edicao, cabecalhosOriginais: titulos));
        Assert.Contains("FINALIZADO", conflito.Message);
        Assert.Contains("DESPACHADO", conflito.Message);
        Assert.Equal(antes, File.ReadAllBytes(Arquivo));
        var confirmada = conflito.Confirmar(edicao);
        // Outra alteração feita enquanto o analista lia o aviso exige nova decisão.
        GravadorPlanilha.Gravar(Arquivo, [new(2, "01/2026", new Dictionary<int, ValorNovo> { [1] = new("ARQUIVADO") })]);
        var segunda = Assert.Throws<ConflitoCelulaException>(() => GravadorPlanilha.Gravar(Arquivo, confirmada, cabecalhosOriginais: titulos));
        GravadorPlanilha.Gravar(Arquivo, segunda.Confirmar(confirmada), cabecalhosOriginais: titulos);
        var linha = Assert.Single(LeitorPlanilha.Ler(Arquivo).Linhas);
        Assert.Equal("DESPACHADO", linha.Status);
        Assert.Equal("Texto ainda não gravado", linha.Celula(2).Texto);
    }

    [Fact]
    public void Conferencia_aceita_mudancas_em_outras_colunas_mas_protege_a_exclusao_e_a_repeticao()
    {
        Criar("""<row r="2"><c r="A2" t="str"><v>01/2026</v></c></row>""");
        var origem = LeitorPlanilha.Ler(Arquivo);
        var excluir = new Alteracao(2, "01/2026", new Dictionary<int, ValorNovo>(), Excluir: true).ComConferencia(origem);
        var editar = new Alteracao(2, "01/2026", new Dictionary<int, ValorNovo> { [1] = new("A") }).ComConferencia(origem);
        GravadorPlanilha.Gravar(Arquivo, [new(2, "01/2026", new Dictionary<int, ValorNovo> { [2] = new("B") })]);
        Assert.Throws<ConflitoCelulaException>(() => GravadorPlanilha.Gravar(Arquivo, [excluir]));
        GravadorPlanilha.Gravar(Arquivo, [editar]);
        GravadorPlanilha.Gravar(Arquivo, [editar]);
        var l = Assert.Single(LeitorPlanilha.Ler(Arquivo).Linhas);
        Assert.Equal("A", l.Celula(1).Texto);
        Assert.Equal("B", l.Celula(2).Texto);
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
    public void Reutilizar_linha_com_formula_mestra_mantem_as_formulas_compartilhadas()
    {
        Criar("""
            <row r="2"><c r="B2"><f t="shared" si="7" ref="B2:B3">A2</f></c></row>
            <row r="3"><c r="A3" t="str"><v>01/2026</v></c><c r="B3"><f t="shared" si="7"/></c></row>
            """);

        var novas = GravadorPlanilha.Gravar(Arquivo, [new(null, null, new Dictionary<int, ValorNovo> { [0] = new("02/2026") })]);

        Assert.Equal(2, Assert.Single(novas));
        var linhas = LeitorPlanilha.Ler(Arquivo).Linhas;
        Assert.Equal("A2", linhas[0].Celula(1).Formula);
        Assert.Equal("A3", linhas[1].Celula(1).Formula);
        using var zip = ZipFile.OpenRead(Arquivo);
        using var folha = zip.GetEntry("xl/worksheets/p.xml")!.Open();
        XNamespace ns = S;
        var mestra = XDocument.Load(folha).Descendants(ns + "f").First();
        Assert.Equal("shared", (string?)mestra.Attribute("t"));
        Assert.Equal("B2:B3", (string?)mestra.Attribute("ref"));
    }

    [Fact]
    public void Inserir_processo_estende_validacoes_sem_ampliar_a_tabela_vizinha()
    {
        const string xm = "http://schemas.microsoft.com/office/excel/2006/main";
        Criar("""
            <row r="2"><c r="A2" t="str"><v>01/2026</v></c></row>
            <row r="3"><c r="A3" t="str"><v>02/2026</v></c></row>
            """, $"""
            <conditionalFormatting sqref="A2:C3 E2:F3"/>
            <dataValidations><dataValidation type="list" sqref="C2:C3 F2:F3"><formula1>"A,B"</formula1></dataValidation></dataValidations>
            {Tabelas}
            <extLst><ext uri="validacao" xmlns:x14="http://schemas.microsoft.com/office/spreadsheetml/2009/9/main" xmlns:xm="{xm}">
              <x14:dataValidations><x14:dataValidation type="list">
                <x14:formula1><xm:f>$E$2:$E$3</xm:f></x14:formula1><xm:sqref>B2:B3 E2:E3</xm:sqref>
              </x14:dataValidation></x14:dataValidations>
            </ext></extLst>
            """, apoio: "E1:F3");

        var novas = GravadorPlanilha.Gravar(Arquivo, [new(null, null, new Dictionary<int, ValorNovo> { [0] = new("03/2026") })]);

        Assert.Equal(4, Assert.Single(novas));
        using var zip = ZipFile.OpenRead(Arquivo);
        XElement Ler(string nome) { using var s = zip.GetEntry(nome)!.Open(); return XElement.Load(s); }
        XNamespace ns = S;
        XNamespace matriz = xm;
        var folha = Ler("xl/worksheets/p.xml");
        Assert.Equal("A2:C4 E2:F3", (string?)folha.Element(ns + "conditionalFormatting")!.Attribute("sqref"));
        Assert.Equal("C2:C4 F2:F3", (string?)folha.Descendants(ns + "dataValidation").Single().Attribute("sqref"));
        Assert.Equal("B2:B4 E2:E3", folha.Descendants(matriz + "sqref").Single().Value);
        Assert.Equal("$E$2:$E$3", folha.Descendants(matriz + "f").Single().Value);
        var tabela = Ler("xl/tables/processos.xml");
        Assert.Equal("A1:C4", (string?)tabela.Attribute("ref"));
        Assert.Equal("A1:C4", (string?)tabela.Element(ns + "autoFilter")!.Attribute("ref"));
        var apoio = Ler("xl/tables/apoio.xml");
        Assert.Equal("E1:F3", (string?)apoio.Attribute("ref"));
        Assert.Equal("E1:F3", (string?)apoio.Element(ns + "autoFilter")!.Attribute("ref"));
    }

    [Fact]
    public void Criar_coluna_nao_anexa_tabela_encostada_a_direita()
    {
        Criar("""<row r="2"><c r="A2" t="str"><v>01/2026</v></c></row>""", Tabelas, apoio: "D1:E3",
            outrosTitulos: """<c r="D1" t="str"><v>Bairro</v></c><c r="E1" t="str"><v>Rua</v></c>""");
        var antes = File.ReadAllBytes(Arquivo);
        Assert.Throws<ConflitoPlanilhaException>(() => GravadorPlanilha.Gravar(Arquivo, [
            new(2, "01/2026", new Dictionary<int, ValorNovo> { [3] = new("Texto") })
        ], novaColuna: "Complemento"));
        Assert.Equal(antes, File.ReadAllBytes(Arquivo));
    }

    [Fact]
    public void Editar_preserva_a_tabela_inferior_e_inserir_recusa_sobreposicao()
    {
        Criar("""
            <row r="2"><c r="A2" t="str"><v>01/2026</v></c></row>
            <row r="3"><c r="A3" t="str"><v>02/2026</v></c></row>
            <row r="4"><c r="A4" t="str"><v>Bairro</v></c><c r="B4" t="str"><v>Rua</v></c></row>
            """, Tabelas, apoio: "A4:B6");
        GravadorPlanilha.Gravar(Arquivo, [new(2, "01/2026", new Dictionary<int, ValorNovo> { [1] = new("Centro") })]);
        Assert.Equal("Centro", LeitorPlanilha.Ler(Arquivo).Linhas[0].Celula(1).Texto);
        var antes = File.ReadAllBytes(Arquivo);
        Assert.Throws<ConflitoPlanilhaException>(() => GravadorPlanilha.Gravar(Arquivo, [
            new(null, null, new Dictionary<int, ValorNovo> { [0] = new("03/2026") })
        ]));
        Assert.Equal(antes, File.ReadAllBytes(Arquivo));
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
