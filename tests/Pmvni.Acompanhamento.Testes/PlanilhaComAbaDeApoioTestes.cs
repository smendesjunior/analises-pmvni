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

    void Criar(string origemLista, bool apoioPrimeiro = false, bool incluirHistorico = false)
    {
        using var zip = ZipFile.Open(Arquivo, ZipArchiveMode.Create);
        void Parte(string nome, string xml)
        {
            using var parte = zip.CreateEntry(nome).Open();
            XDocument.Parse(xml).Save(parte);
        }
        const string processos = """<sheet name="Processos" sheetId="1" r:id="aba"/>""";
        const string apoio = """<sheet name="Apoio" sheetId="2" r:id="apoio"/>""";
        var abas = apoioPrimeiro ? apoio + processos : processos + apoio;
        if (incluirHistorico) abas += """<sheet name="Histórico" sheetId="3" r:id="historico"/>""";
        Parte("xl/workbook.xml", $"""<workbook xmlns="{S}" xmlns:r="{R}"><sheets>{abas}</sheets></workbook>""");
        Parte("_rels/.rels", $"""<Relationships xmlns="{PR}"><Relationship Id="workbook" Type="{R}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Parte("xl/_rels/workbook.xml.rels", $"""
            <Relationships xmlns="{PR}">
              <Relationship Id="aba" Type="{R}/worksheet" Target="worksheets/p.xml"/>
              <Relationship Id="apoio" Type="{R}/worksheet" Target="worksheets/a.xml"/>
              {(incluirHistorico ? $"<Relationship Id=\"historico\" Type=\"{R}/worksheet\" Target=\"worksheets/h.xml\"/>" : "")}
              <Relationship Id="strings" Type="{R}/sharedStrings" Target="sharedStrings.xml"/>
              <Relationship Id="calc" Type="{R}/calcChain" Target="calcChain.xml"/>
            </Relationships>
            """);
        if (incluirHistorico)
            Parte("xl/worksheets/h.xml", $"""
                <worksheet xmlns="{S}"><sheetData>
                  <row r="5"><c t="str"><v>Protocolo</v></c><c t="str"><v>Status</v></c><c t="str"><v>Autor</v></c></row>
                  <row r="6"><c t="str"><v>09/2025</v></c></row>
                </sheetData></worksheet>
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

    [Fact]
    public void Reaproveita_somente_a_aba_e_o_conteudo_conferidos_ao_gravar()
    {
        Criar("Apoio", apoioPrimeiro: true, incluirHistorico: true);
        var gravada = GravadorPlanilha.GravarConferindo(Arquivo, [], aba: "Processos");
        var atual = gravada.LerAtual("Processos");
        Assert.Same(gravada.Conferida, atual);
        Assert.Equal(new[] { "Processos", "Histórico" }, atual.Abas);
        Assert.Equal("09/2025", Assert.Single(gravada.LerAtual("Histórico").Linhas).Processo);
        Assert.True(gravada.LerAtual("Removida").AbaPedidaAusente);

        // Uma atualização externa pode preservar tanto o tamanho quanto o carimbo.
        var hora = File.GetLastWriteTimeUtc(Arquivo);
        var bytes = File.ReadAllBytes(Arquivo);
        bytes[10] ^= 2; // horário do primeiro cabeçalho local ZIP, sem mudar o tamanho do pacote
        File.WriteAllBytes(Arquivo, bytes);
        File.SetLastWriteTimeUtc(Arquivo, hora);
        Assert.NotSame(atual, gravada.LerAtual("Processos"));
        File.Delete(Arquivo);
        Assert.Throws<FileNotFoundException>(() => gravada.LerAtual("Processos"));
    }

    [Fact]
    public void Importa_primeira_aba_compativel_e_mostra_so_as_abas_de_processos()
    {
        Criar("Apoio", apoioPrimeiro: true, incluirHistorico: true);
        var primeira = LeitorPlanilha.Ler(Arquivo);
        Assert.False(primeira.AbaPedidaAusente);
        Assert.Equal("Processos", primeira.Aba);
        Assert.Equal(new[] { "Processos", "Histórico" }, primeira.Abas);
        Assert.Equal(new[] { "EM ANÁLISE", "CONCLUÍDO" }, primeira.Coluna(ChaveColuna.Status)!.Opcoes);
        var historico = LeitorPlanilha.Ler(Arquivo, "Histórico");
        Assert.False(historico.AbaPedidaAusente);
        Assert.Equal("09/2025", Assert.Single(historico.Linhas).Processo);
        var todas = LeitorPlanilha.LerTodas(Arquivo);
        Assert.Equal(primeira.Abas, todas.Select(a => a.Aba));
        Assert.All(todas, a => Assert.Equal(primeira.Abas, a.Abas));
    }

    [Theory]
    [InlineData("Apoio")]
    [InlineData("Removida")]
    public void Aba_indisponivel_exibe_primeira_compativel_sem_redirecionar_gravacao(string nome)
    {
        Criar("Apoio", apoioPrimeiro: true);
        var planilha = LeitorPlanilha.Ler(Arquivo, nome);
        Assert.True(planilha.AbaPedidaAusente);
        Assert.Equal("Processos", planilha.Aba);
        Assert.Equal("Processos", Assert.Single(planilha.Abas));
        var alteracao = new Alteracao(2, "01/2026", new Dictionary<int, ValorNovo> { [1] = new("CONCLUÍDO") });
        var antes = File.ReadAllBytes(Arquivo);
        Assert.Throws<ConflitoPlanilhaException>(() => GravadorPlanilha.Gravar(Arquivo, [alteracao], aba: nome));
        Assert.Equal(antes, File.ReadAllBytes(Arquivo));
        GravadorPlanilha.Gravar(Arquivo, [alteracao], aba: planilha.Aba);
        Assert.Equal("CONCLUÍDO", LeitorPlanilha.Ler(Arquivo).Linhas[0].Status);
    }

    [Fact]
    public void Arquivo_com_aba_referenciada_ausente_avisa_erro_de_leitura()
    {
        Criar("Apoio");
        using (var zip = ZipFile.Open(Arquivo, ZipArchiveMode.Update)) zip.GetEntry("xl/worksheets/a.xml")!.Delete();
        Assert.Throws<InvalidDataException>(() => LeitorPlanilha.Ler(Arquivo));
        Assert.Throws<InvalidDataException>(() => LeitorPlanilha.LerTodas(Arquivo));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Tabelas_de_apoio_a_esquerda_e_abaixo_nao_viram_destinos_de_edicao(bool processosEmTabela)
    {
        Criar("Apoio");
        using (var zip = ZipFile.Open(Arquivo, ZipArchiveMode.Update))
        {
            void Parte(string nome, string xml)
            {
                zip.GetEntry(nome)?.Delete();
                using var parte = zip.CreateEntry(nome).Open();
                XDocument.Parse(xml).Save(parte);
            }
            Parte("xl/worksheets/p.xml", $"""
                <worksheet xmlns="{S}" xmlns:r="{R}">
                  <sheetData>
                    <row r="1"><c r="A1" t="str"><v>Código</v></c><c r="B1" t="str"><v>Tipo</v></c>
                      <c r="D1" t="str"><v>Processo</v></c><c r="E1" t="str"><v>Status</v></c><c r="F1" t="str"><v>Autor</v></c></row>
                    <row r="2"><c r="A2" t="str"><v>A</v></c><c r="B2" t="str"><v>Lista</v></c><c r="D2" t="str"><v>01/2026</v></c></row>
                    <row r="4"><c r="D4" t="str"><v>Sigla</v></c><c r="E4" t="str"><v>Descrição</v></c></row>
                    <row r="5"><c r="D5" t="str"><v>AL</v></c><c r="E5" t="str"><v>Alvará</v></c></row>
                  </sheetData>
                  <tableParts count="{(processosEmTabela ? 3 : 2)}">
                    <tablePart r:id="apoio"/><tablePart r:id="siglas"/>{(processosEmTabela ? """<tablePart r:id="processos"/>""" : "")}
                  </tableParts>
                </worksheet>
                """);
            var relProcessos = processosEmTabela ? $"""<Relationship Id="processos" Type="{R}/table" Target="../tables/processos.xml"/>""" : "";
            Parte("xl/worksheets/_rels/p.xml.rels", $"""
                <Relationships xmlns="{PR}">
                  <Relationship Id="apoio" Type="{R}/table" Target="../tables/apoio.xml"/>
                  <Relationship Id="siglas" Type="{R}/table" Target="../tables/siglas.xml"/>
                  {relProcessos}
                </Relationships>
                """);
            Parte("xl/tables/apoio.xml", $"""
                <table xmlns="{S}" id="1" name="Apoio" displayName="Apoio" ref="A1:B2"><autoFilter ref="A1:B2"/>
                  <tableColumns count="2"><tableColumn id="1" name="Código"/><tableColumn id="2" name="Tipo"/></tableColumns></table>
                """);
            Parte("xl/tables/siglas.xml", $"""
                <table xmlns="{S}" id="3" name="Siglas" displayName="Siglas" ref="D4:E5"><autoFilter ref="D4:E5"/>
                  <tableColumns count="2"><tableColumn id="1" name="Sigla"/><tableColumn id="2" name="Descrição"/></tableColumns></table>
                """);
            if (processosEmTabela)
                Parte("xl/tables/processos.xml", $"""
                    <table xmlns="{S}" id="2" name="Processos" displayName="Processos" ref="D1:F2"><autoFilter ref="D1:F2"/>
                      <tableColumns count="3"><tableColumn id="1" name="Processo"/><tableColumn id="2" name="Status"/><tableColumn id="3" name="Autor"/></tableColumns></table>
                    """);
        }
        var inicial = LeitorPlanilha.Ler(Arquivo);
        Assert.Equal(new[] { "D", "E", "F" }, inicial.Colunas.Select(c => c.Letra));
        Assert.Equal("01/2026", Assert.Single(inicial.Linhas).Processo);
        GravadorPlanilha.Gravar(Arquivo, [new Alteracao(null, null, new Dictionary<int, ValorNovo>
        {
            [3] = new("02/2026"), [6] = new("Nova observação")
        })], novaColuna: "Observação");
        var nova = LeitorPlanilha.Ler(Arquivo).Linhas[1];
        Assert.Equal("02/2026", nova.Processo);
        Assert.Equal("Nova observação", nova.Texto(ChaveColuna.Observacao));
        var antes = File.ReadAllBytes(Arquivo);
        Assert.Throws<ConflitoPlanilhaException>(() => GravadorPlanilha.Gravar(Arquivo,
            [new Alteracao(null, null, new Dictionary<int, ValorNovo> { [3] = new("03/2026") })]));
        Assert.Equal(antes, File.ReadAllBytes(Arquivo));
        using var relida = ZipFile.OpenRead(Arquivo);
        string? Intervalo(string nome)
        {
            using var s = relida.GetEntry($"xl/tables/{nome}.xml")!.Open();
            return (string?)XDocument.Load(s).Root!.Attribute("ref");
        }
        Assert.Equal("A1:B2", Intervalo("apoio"));
        Assert.Equal("D4:E5", Intervalo("siglas"));
        if (processosEmTabela) Assert.Equal("D1:G3", Intervalo("processos"));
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
