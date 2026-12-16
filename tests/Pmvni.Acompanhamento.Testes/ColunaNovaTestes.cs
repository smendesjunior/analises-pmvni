using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

namespace Pmvni.Acompanhamento.Testes;

/// <summary>A coluna criada sob demanda (a da inscrição imobiliária) quando o cabeçalho tem títulos fora da tabela do Excel (2026-12-11:
/// "A célula O8 do cabeçalho já tem outro texto; não dá para criar a coluna"): a gravação reconhece a coluna que já existe, ou cria a
/// nova na primeira coluna realmente livre, e a tabela continua coerente.</summary>
public sealed class ColunaNovaTestes : IDisposable
{
    readonly DirectoryInfo pasta = Directory.CreateTempSubdirectory("pmvni-coluna-nova-");
    string Arquivo => Path.Combine(pasta.FullName, "processos.xlsx");
    const string S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string PR = "http://schemas.openxmlformats.org/package/2006/relationships";
    static readonly XNamespace N = S;
    public void Dispose() => pasta.Delete(true);

    /// <summary>Tabela A2:C4 (Processo, Status, Local), com o cabeçalho na linha 2. <paramref name="extrasCabecalho"/>: células a mais na
    /// linha do cabeçalho, fora da tabela; <paramref name="extrasLinha3"/>: células a mais na primeira linha de dados.</summary>
    void Criar(string extrasCabecalho = "", string extrasLinha3 = "", bool comTabela = true, string cols = "", string extrasAba = "")
    {
        using var zip = ZipFile.Open(Arquivo, ZipArchiveMode.Create);
        void Parte(string nome, string xml)
        {
            using var parte = zip.CreateEntry(nome).Open();
            XDocument.Parse(xml).Save(parte);
        }
        Parte("xl/workbook.xml", $"""<workbook xmlns="{S}" xmlns:r="{R}"><sheets><sheet name="2026" sheetId="1" r:id="aba"/></sheets></workbook>""");
        Parte("_rels/.rels", $"""<Relationships xmlns="{PR}"><Relationship Id="workbook" Type="{R}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Parte("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="{PR}"><Relationship Id="aba" Type="{R}/worksheet" Target="worksheets/p.xml"/></Relationships>""");
        Parte("[Content_Types].xml", """
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/p.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/tables/t.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml"/>
            </Types>
            """);
        Parte("xl/worksheets/p.xml", $"""
            <worksheet xmlns="{S}" xmlns:r="{R}">
              <dimension ref="A1:C4"/>
              {cols}
              <sheetData>
                <row r="1"><c r="A1" t="str"><v>ACOMPANHAMENTO</v></c></row>
                <row r="2" spans="1:3"><c r="A2" s="1" t="str"><v>Processo</v></c><c r="B2" s="1" t="str"><v>Status</v></c><c r="C2" s="1" t="str"><v>Local</v></c>{extrasCabecalho}</row>
                <row r="3" spans="1:3"><c r="A3" t="str"><v>01/2026</v></c><c r="B3" t="str"><v>EM ANÁLISE</v></c>{extrasLinha3}</row>
                <row r="4" spans="1:3"><c r="A4" t="str"><v>02/2026</v></c><c r="B4" t="str"><v>FINALIZADO</v></c></row>
              </sheetData>
              {extrasAba}
              {(comTabela ? """<tableParts count="1"><tablePart r:id="tabela"/></tableParts>""" : "")}
            </worksheet>
            """);
        if (!comTabela) return;
        Parte("xl/worksheets/_rels/p.xml.rels", $"""<Relationships xmlns="{PR}"><Relationship Id="tabela" Type="{R}/table" Target="../tables/t.xml"/></Relationships>""");
        Parte("xl/tables/t.xml", $"""
            <table xmlns="{S}" id="1" name="Processos" displayName="Processos" ref="A2:C4" totalsRowShown="0">
              <autoFilter ref="A2:C4"/>
              <tableColumns count="3"><tableColumn id="1" name="Processo"/><tableColumn id="2" name="Status"/><tableColumn id="7" name="Local"/></tableColumns>
            </table>
            """);
    }

    XDocument Ler(string nome)
    {
        using var zip = ZipFile.OpenRead(Arquivo);
        using var s = zip.GetEntry(nome)!.Open();
        return XDocument.Load(s);
    }

    /// <summary>Grava a inscrição do primeiro processo do jeito do app: o valor vai no índice da coluna "que ainda não existe".</summary>
    PlanilhaLida GravarInscricao(string valor = "01.01.118.0077.001")
    {
        var p = LeitorPlanilha.Ler(Arquivo);
        var nova = FormularioProcesso.ColunaDeInscricaoNova(p)!;
        var l = p.Linhas[0];
        GravadorPlanilha.Gravar(Arquivo, [new Alteracao(l.Linha, l.Processo, new Dictionary<int, ValorNovo> { [nova.Indice] = new(Texto: valor) }, SomenteSeVazias: true)],
            novaColuna: nova.Titulo);
        return LeitorPlanilha.Ler(Arquivo);
    }

    static string[] NomesDaTabela(XDocument t) => t.Root!.Element(N + "tableColumns")!.Elements(N + "tableColumn").Select(x => (string)x.Attribute("name")!).ToArray();

    [Theory]
    [InlineData("<v>12345</v>")]
    [InlineData("<f>SUM(A3:A4)</f><v>0</v>")]
    public void Sem_tabela_nao_sobrescreve_numero_ou_formula_do_cabecalho(string valor)
    {
        Criar($"""<c r="D2">{valor}</c>""", comTabela: false);
        XElement D2() => Ler("xl/worksheets/p.xml").Descendants(N + "c").Single(c => (string?)c.Attribute("r") == "D2");
        var antes = D2();
        var p = GravarInscricao("0123");
        Assert.True(XNode.DeepEquals(antes, D2()));
        Assert.Equal("E", p.Coluna(ChaveColuna.Inscricao)!.Letra);
        Assert.Equal("0123", p.Linhas[0].Celula(4).Texto);
    }

    [Fact]
    public void Recusa_coluna_apos_XFD_sem_modificar_o_arquivo()
    {
        Criar("""<c r="XFD2" t="str"><v>Notas</v></c>""", comTabela: false);
        var antes = File.ReadAllBytes(Arquivo);
        Assert.Throws<ConflitoPlanilhaException>(() => GravarInscricao());
        Assert.Equal(antes, File.ReadAllBytes(Arquivo));
    }

    [Fact]
    public void Permite_criar_a_ultima_coluna_do_Excel()
    {
        Criar("""<c r="XFC2" t="str"><v>Notas</v></c>""", comTabela: false);
        var p = GravarInscricao("0123");
        Assert.Equal("XFD", p.Coluna(ChaveColuna.Inscricao)!.Letra);
        Assert.Equal("0123", p.Linhas[0].Celula(16383).Texto);
    }

    [Fact]
    public void Formulario_so_rejeita_duplicidade_ao_incluir_ou_mudar_o_numero()
    {
        Criar();
        GravadorPlanilha.Gravar(Arquivo, [new Alteracao(null, null, new Dictionary<int, ValorNovo> { [0] = new(Texto: "01/2026") })]);
        var p = LeitorPlanilha.Ler(Arquivo);
        var repetida = p.Linhas.Single(l => l.Linha == 3);
        Assert.False(FormularioProcesso.NumeroEmUso(p, repetida, repetida.ProcessoNormalizado));
        Assert.True(FormularioProcesso.NumeroEmUso(p, null, repetida.ProcessoNormalizado));
        Assert.True(FormularioProcesso.NumeroEmUso(p, repetida, p.Linhas.Single(l => l.Linha == 4).ProcessoNormalizado));
        Assert.False(FormularioProcesso.NumeroEmUso(p, repetida, "03/2026"));
    }

    [Theory]
    [InlineData(true, "USUÁRIO")]
    [InlineData(false, "SUGESTÃO")]
    public void Formulario_respeita_edicao_concorrente_somente_em_campos_automaticos(bool automatico, string esperado)
    {
        Criar();
        var p = LeitorPlanilha.Ler(Arquivo);
        var l = p.Linhas[0];
        var mudancas = new Dictionary<int, ValorNovo> { [1] = new(Texto: "FINALIZADO"), [2] = new(Texto: "SUGESTÃO") };
        var lote = FormularioProcesso.AlteracoesParaGravar(l, mudancas, automatico ? [2] : []);
        GravadorPlanilha.Gravar(Arquivo, [new Alteracao(l.Linha, l.Processo, new Dictionary<int, ValorNovo> { [2] = new(Texto: "USUÁRIO") })]);
        GravadorPlanilha.Gravar(Arquivo, lote, cabecalhosOriginais: p.Colunas.ToDictionary(c => c.Indice, c => c.Titulo));
        var relida = LeitorPlanilha.Ler(Arquivo).Linhas[0];
        Assert.Equal("FINALIZADO", relida.Celula(1).Texto);
        Assert.Equal(esperado, relida.Celula(2).Texto);
        Assert.Single(FormularioProcesso.AlteracoesParaGravar(null, mudancas, [2]));
    }

    [Fact]
    public void Titulo_fora_da_tabela_nao_impede_a_coluna_nova_que_vai_para_a_primeira_livre()
    {
        // D2 tem um título que o usuário digitou ao lado da tabela, sem que ela crescesse: era aqui que a gravação desistia.
        Criar("""<c r="D2" s="1" t="str"><v>Anotações</v></c>""", """<c r="D3" t="str"><v>ligar para o requerente</v></c>""",
            cols: """<cols><col min="1" max="4" width="18" customWidth="1"/><col min="5" max="9" width="6" hidden="1" customWidth="1"/></cols>""",
            extrasAba: """<conditionalFormatting sqref="A3:C4"><cfRule type="expression" dxfId="0" priority="1"><formula>$B3="X"</formula></cfRule></conditionalFormatting>""");
        var r = GravarInscricao();

        Assert.Equal(["Processo", "Status", "Local", "Anotações", "INSCRIÇÃO IMOBILIÁRIA"], r.Colunas.Select(c => c.Titulo));
        var col = r.Coluna(ChaveColuna.Inscricao)!;
        Assert.Equal("E", col.Letra);
        Assert.Equal("01.01.118.0077.001", r.Linhas[0].Celula(col.Indice).Texto);
        Assert.Equal("ligar para o requerente", r.Linhas[0].Celula(3).Texto);
        Assert.Equal(2, r.Linhas.Count);

        // A tabela cresce até a coluna nova, com as colunas do meio, e o filtro acompanha.
        var t = Ler("xl/tables/t.xml");
        Assert.Equal("A2:E4", (string?)t.Root!.Attribute("ref"));
        Assert.Equal("A2:E4", (string?)t.Root!.Element(N + "autoFilter")!.Attribute("ref"));
        Assert.Equal(["Processo", "Status", "Local", "Anotações", "INSCRIÇÃO IMOBILIÁRIA"], NomesDaTabela(t));
        Assert.Equal("5", (string?)t.Root!.Element(N + "tableColumns")!.Attribute("count"));
        var ids = t.Root!.Descendants(N + "tableColumn").Select(x => (int)x.Attribute("id")!).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());

        var aba = Ler("xl/worksheets/p.xml");
        // O título novo leva o estilo do título vizinho; a coluna nova não fica oculta nem estreita; a regra da tabela inteira a alcança.
        Assert.Equal("1", (string?)aba.Descendants(N + "c").Single(c => (string?)c.Attribute("r") == "E2").Attribute("s"));
        var larguras = aba.Descendants(N + "col").ToList();
        var daNova = larguras.Single(c => (int)c.Attribute("min")! <= 5 && (int)c.Attribute("max")! >= 5);
        Assert.Null(daNova.Attribute("hidden"));
        Assert.Equal("18", (string?)daNova.Attribute("width"));
        Assert.Equal("1", (string?)larguras.Single(c => (int)c.Attribute("min")! == 6).Attribute("hidden"));
        Assert.Equal("A3:E4", (string?)aba.Descendants(N + "conditionalFormatting").Single().Attribute("sqref"));
        Assert.Equal("A1:E4", (string?)aba.Root!.Element(N + "dimension")!.Attribute("ref"));
    }

    [Fact]
    public void Duas_inscricoes_pendentes_usam_a_mesma_coluna_mesmo_quando_ela_fica_depois_de_anotacoes()
    {
        Criar("""<c r="D2" t="str"><v>Anotações</v></c>""");
        var p = LeitorPlanilha.Ler(Arquivo);
        var originais = p.Colunas.ToDictionary(c => c.Indice, c => c.Titulo);
        var nova = FormularioProcesso.ColunaDeInscricaoNova(p)!;
        Assert.Equal(3, nova.Indice);
        // As duas pendências vieram da mesma leitura, quando D ainda ficava fora da tabela.
        foreach (var l in p.Linhas)
        {
            var valores = new Dictionary<int, ValorNovo> { [nova.Indice] = new(Texto: $"Inscrição {l.Linha}"), [2] = new(Texto: $"Local {l.Linha}") };
            GravadorPlanilha.Gravar(Arquivo, [new Alteracao(l.Linha, l.Processo, valores, SomenteSeVazias: true)],
                novaColuna: nova.Titulo, cabecalhosOriginais: originais);
        }
        var relida = LeitorPlanilha.Ler(Arquivo);
        Assert.Equal(2, relida.Linhas.Count);
        Assert.Equal(4, relida.Coluna(ChaveColuna.Inscricao)!.Indice);
        Assert.All(relida.Linhas, l =>
        {
            Assert.Equal($"Local {l.Linha}", l.Celula(2).Texto);
            Assert.True(l.Celula(3).EhVazia);
            Assert.Equal($"Inscrição {l.Linha}", l.Celula(4).Texto);
        });
    }

    [Fact]
    public void Coluna_movida_entre_edicao_e_gravacao_recusa_o_lote_inteiro()
    {
        Criar();
        var antes = File.ReadAllBytes(Arquivo);
        var originais = new Dictionary<int, string> { [0] = "Processo", [1] = "Local", [2] = "Status" };
        var erro = Assert.Throws<ConflitoPlanilhaException>(() => GravadorPlanilha.Gravar(Arquivo, [
            new Alteracao(4, "02/2026", new Dictionary<int, ValorNovo> { [0] = new(Texto: "04/2026") }),
            new Alteracao(3, "01/2026", new Dictionary<int, ValorNovo> { [1] = new(Texto: "Rua A") }),
        ], cabecalhosOriginais: originais));
        Assert.Contains("coluna B", erro.Message);
        Assert.Equal(antes, File.ReadAllBytes(Arquivo));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(4, "02/2026")]
    public void Processo_incluido_durante_a_espera_nao_pode_ser_duplicado_pelo_formulario(int? linha, string? processo)
    {
        Criar();
        var originais = LeitorPlanilha.Ler(Arquivo).Colunas.ToDictionary(c => c.Indice, c => c.Titulo);
        GravadorPlanilha.Gravar(Arquivo, [new Alteracao(null, null, new Dictionary<int, ValorNovo> { [0] = new(Texto: "03/2026") })],
            cabecalhosOriginais: originais);
        var antes = File.ReadAllBytes(Arquivo);
        var erro = Assert.Throws<ConflitoPlanilhaException>(() => GravadorPlanilha.Gravar(Arquivo,
            [new Alteracao(linha, processo, new Dictionary<int, ValorNovo> { [0] = new(Texto: "03/ 2026") })], cabecalhosOriginais: originais));
        Assert.Contains("03/2026", erro.Message);
        Assert.Equal(antes, File.ReadAllBytes(Arquivo));
    }

    [Fact]
    public void Numero_ja_repetido_na_origem_nao_impede_editar_outro_campo_da_linha_escolhida()
    {
        Criar();
        GravadorPlanilha.Gravar(Arquivo, [new Alteracao(null, null, new Dictionary<int, ValorNovo> { [0] = new(Texto: "01/2026") })]);
        var originais = LeitorPlanilha.Ler(Arquivo).Colunas.ToDictionary(c => c.Indice, c => c.Titulo);
        GravadorPlanilha.Gravar(Arquivo, [new Alteracao(3, "01/2026", new Dictionary<int, ValorNovo> { [2] = new(Texto: "Rua A") })],
            cabecalhosOriginais: originais);
        var repetidas = LeitorPlanilha.Ler(Arquivo).Linhas.Where(l => l.Processo == "01/2026").ToList();
        Assert.Equal(2, repetidas.Count);
        Assert.Equal("Rua A", repetidas.Single(l => l.Linha == 3).Celula(2).Texto);
        Assert.True(repetidas.Single(l => l.Linha != 3).Celula(2).EhVazia);
    }

    [Fact]
    public void Exclusao_pendente_nao_apaga_coluna_acrescentada_depois_do_pedido()
    {
        Criar();
        var originais = LeitorPlanilha.Ler(Arquivo).Colunas.ToDictionary(c => c.Indice, c => c.Titulo);
        GravarInscricao();
        var antes = File.ReadAllBytes(Arquivo);
        Assert.Throws<ConflitoPlanilhaException>(() => GravadorPlanilha.Gravar(Arquivo,
            [new Alteracao(3, "01/2026", new Dictionary<int, ValorNovo>(), Excluir: true)], cabecalhosOriginais: originais));
        Assert.Equal(antes, File.ReadAllBytes(Arquivo));
    }

    [Theory]
    [InlineData("INSCRIÇÃO IMOBILIÁRIA")]
    [InlineData("Inscrição   imobiliaria")]
    [InlineData("Insc. Imobiliária")]
    [InlineData("Inscrição\nImobiliária")]
    [InlineData("INSCRICAO MUNICIPAL")]
    public void Coluna_da_inscricao_criada_a_mao_ao_lado_da_tabela_e_reconhecida(string titulo)
    {
        Criar($"""<c r="D2" s="1" t="inlineStr"><is><t>{titulo}</t></is></c>""");
        Assert.Null(LeitorPlanilha.Ler(Arquivo).Coluna(ChaveColuna.Inscricao)); // fora da tabela, a leitura não a via
        var r = GravarInscricao();

        var col = Assert.Single(r.Colunas, c => c.Chave == ChaveColuna.Inscricao);
        Assert.Equal("D", col.Letra);
        Assert.Equal(4, r.Colunas.Count);
        Assert.Equal("01.01.118.0077.001", r.Linhas[0].Celula(col.Indice).Texto);
        var t = Ler("xl/tables/t.xml");
        Assert.Equal("A2:D4", (string?)t.Root!.Attribute("ref"));
        Assert.Equal(4, NomesDaTabela(t).Length);
        Assert.DoesNotContain("\n", NomesDaTabela(t)[3]);

        // Outra gravação (a que ficou na fila com o índice antigo) cai na mesma coluna, sem criar outra.
        var p = LeitorPlanilha.Ler(Arquivo);
        var l2 = p.Linhas[1];
        GravadorPlanilha.Gravar(Arquivo, [new Alteracao(l2.Linha, l2.Processo, new Dictionary<int, ValorNovo> { [col.Indice] = new(Texto: "02.03.004.0005.006") })],
            novaColuna: FormularioProcesso.TituloInscricao);
        var r2 = LeitorPlanilha.Ler(Arquivo);
        Assert.Equal(4, r2.Colunas.Count);
        Assert.Equal("02.03.004.0005.006", r2.Linhas[1].Celula(col.Indice).Texto);
    }

    [Fact]
    public void Titulo_repetido_fora_da_tabela_entra_com_nome_unico()
    {
        Criar("""<c r="D2" t="str"><v>status</v></c>""");
        var r = GravarInscricao();
        var t = Ler("xl/tables/t.xml");
        var nomes = NomesDaTabela(t);
        Assert.Equal(5, nomes.Length);
        Assert.Equal(nomes.Length, nomes.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // O título da célula acompanha o nome da coluna da tabela (o Excel exige os dois iguais).
        Assert.Equal(nomes, r.Colunas.Select(c => c.Titulo));
        Assert.Equal("E", r.Coluna(ChaveColuna.Inscricao)!.Letra);
    }

    [Fact]
    public void Valores_sem_titulo_ao_lado_da_tabela_nao_sao_cobertos_e_o_aviso_diz_o_que_fazer()
    {
        Criar(extrasLinha3: """<c r="D3" t="str"><v>anotação solta</v></c>""");
        var antes = File.ReadAllBytes(Arquivo);
        var e = Assert.Throws<ConflitoPlanilhaException>(() => GravarInscricao());
        Assert.Contains("coluna D", e.Message);
        Assert.Contains("título", e.Message);
        Assert.Equal(antes, File.ReadAllBytes(Arquivo));
    }

    [Fact]
    public void Sem_tabela_a_coluna_nova_pula_valores_soltos_e_nao_repete_titulo_equivalente()
    {
        Criar(extrasLinha3: """<c r="D3" t="str"><v>anotação solta</v></c>""", comTabela: false,
            extrasAba: """<autoFilter ref="A2:C4"/>""");
        var r = GravarInscricao();
        Assert.Equal("E", r.Coluna(ChaveColuna.Inscricao)!.Letra);
        Assert.Equal("anotação solta", r.Linhas[0].Celula(3).Texto);
        Assert.Equal("01.01.118.0077.001", r.Linhas[0].Celula(4).Texto);

        // Coluna sem papel conhecido: o título é comparado sem acento, caixa nem espaços a mais.
        var l = r.Linhas[1];
        GravadorPlanilha.Gravar(Arquivo, [new Alteracao(l.Linha, l.Processo, new Dictionary<int, ValorNovo> { [GravadorPlanilha.IndiceDaNovaColuna(r)] = new(Texto: "bloco B") })],
            novaColuna: "Complemento");
        var r2 = LeitorPlanilha.Ler(Arquivo);
        var comp = Assert.Single(r2.Colunas, c => c.Titulo == "Complemento");
        GravadorPlanilha.Gravar(Arquivo, [new Alteracao(r2.Linhas[0].Linha, r2.Linhas[0].Processo, new Dictionary<int, ValorNovo> { [99] = new(Texto: "bloco A") })],
            novaColuna: "  COMPLEMENTO ");
        var r3 = LeitorPlanilha.Ler(Arquivo);
        Assert.Equal(r2.Colunas.Count, r3.Colunas.Count);
        Assert.Equal("bloco A", r3.Linhas[0].Celula(comp.Indice).Texto);
        Assert.Equal("bloco B", r3.Linhas[1].Celula(comp.Indice).Texto);
    }

    [Theory]
    [InlineData("Insc. Imob.", ChaveColuna.Inscricao)]
    [InlineData("INSCRIÇÃO\r\nIMOBILIÁRIA", ChaveColuna.Inscricao)]
    [InlineData("Inscrição imobiliária (BCI)", ChaveColuna.Inscricao)]
    [InlineData("Insc. Municipal", ChaveColuna.Inscricao)]
    [InlineData("Inscrição estadual", ChaveColuna.Outra)]
    public void Variacoes_do_titulo_da_inscricao(string titulo, ChaveColuna chave) => Assert.Equal(chave, Planilha.ChaveDe(titulo));
}
