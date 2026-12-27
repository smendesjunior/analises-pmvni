using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Leitura de processos: o que a Tarefa 19 acrescenta (relatorio_dados*.json do kit em <c>.pmvni-ai</c>).</summary>
public class ProcessosTestes
{
    [Theory]
    [InlineData("19774")]
    [InlineData("19774-2026")]
    public void pasta_sem_requerente_ainda_tem_titulo(string nome)
    {
        var p = Processos.InterpretarNome("pasta", nome, "2026");
        Assert.Equal("19774/2026", p.Protocolo);
        Assert.Equal(nome, new Pmvni.App.LinhaProcesso(p, DateTime.MinValue).Titulo);
    }

    [Theory]
    [InlineData("AXY/ZZQ", "axy jose")]
    [InlineData("AXY/871", "871 silva")]
    [InlineData("15.004", "15004 jose 2026")]
    [InlineData("15.004", "15.004/2026")]
    public void pesquisa_combina_identificador_original_e_requerente(string id, string termo)
    {
        using var pasta = Ambiente.PastaDeTeste("processo-filtro");
        CriacaoProcesso.Criar(pasta, id, 2026, "JOSÉ SILVA");
        var p = Assert.Single(Processos.Listar(pasta, CancellationToken.None).Itens);
        var filtrar = Processos.CriarFiltro(termo);
        Assert.True(filtrar(p));
        Assert.False(Processos.Filtrar(p, termo + " ausente"));
    }

    [Fact]
    public void arquivo_temporario_do_word_nao_transforma_relatorio_em_despacho()
    {
        using var pasta = Ambiente.PastaDeTeste("processo-word");
        var p = CriacaoProcesso.Criar(pasta, 7, 2026, "TESTE").Processo;
        var etapa = Directory.CreateDirectory(Path.Combine(p.Pasta, "DESPACHO 01 - 2026-11-03")).FullName;
        File.WriteAllText(Path.Combine(etapa, "RELATORIO.rpmvni"), "conteúdo");
        File.WriteAllText(Path.Combine(etapa, "~$rascunho.docx"), "temporário");
        Assert.Empty(Processos.Detalhar(p, CancellationToken.None).Despachos);
        var arquivo = Path.Combine(etapa, "DESPACHO.docx");
        File.WriteAllText(arquivo, "conteúdo");
        var despacho = Assert.Single(Processos.Detalhar(p, CancellationToken.None).Despachos);
        Assert.Equal(arquivo, Assert.Single(despacho.Arquivos));
    }

    [Theory]
    [InlineData("POLICIA CIENTIFICA DO ESTADO - 19774-2026", "POLICIA CIENTIFICA DO ESTADO")]
    [InlineData("POLICIA CIENTIFICA DO ESTADO 19774/2026", "POLICIA CIENTIFICA DO ESTADO")]
    [InlineData("19774/2026 POLICIA CIENTIFICA", "POLICIA CIENTIFICA")]
    [InlineData("PROC 19774 2026 - JOAO DA SILVA", "JOAO DA SILVA")]
    [InlineData("Processo nº 19774-2026 - Joao da Silva", "Joao da Silva")]
    [InlineData("2026-19774 - JOAO DA SILVA", "JOAO DA SILVA")]
    [InlineData("JOAO DA SILVA (19774-26)", "JOAO DA SILVA")]
    [InlineData("JOAO DA SILVA - 19774", "JOAO DA SILVA")]
    [InlineData("POLICIA 19774 CIENTIFICA", "POLICIA CIENTIFICA")]
    [InlineData("CONSTRUTORA 3 IRMAOS - 19774", "CONSTRUTORA 3 IRMAOS")]
    public void le_protocolo_em_nome_livre(string nome, string requerente)
    {
        var processo = Processos.InterpretarNome("pasta", nome, "2026");
        Assert.Equal("19774/2026", processo.Protocolo);
        Assert.Equal(requerente, processo.Requerente);
    }

    [Theory]
    [InlineData("2026")]
    [InlineData("CONSTRUTORA 3 IRMAOS")]
    [InlineData("PROCESSO - REQUERENTE")]
    public void nome_sem_protocolo(string nome) =>
        Assert.Null(Processos.InterpretarNome("pasta", nome, "2026").Protocolo);
    [Theory]
    [InlineData("PROC. 00042 - 2026 - PESSOA FICTICIA", 42)]
    [InlineData("procc.   1234567_2026 - PESSOA FICTICIA", 1234567)]
    public void reconhece_prefixo_e_numero_sem_renomear_a_pasta(string nome, int numero)
    {
        using var temp = Ambiente.PastaDeTeste("processo-com-prefixo");
        var caminho = Path.Combine(temp, "2026", nome);
        Directory.CreateDirectory(caminho);

        var processo = Assert.Single(Processos.Listar(temp, CancellationToken.None).Itens);
        Assert.Equal(numero, processo.Numero);
        Assert.Equal(2026, processo.Ano);
        Assert.Equal("PESSOA FICTICIA", processo.Requerente);
        Assert.Equal(caminho, processo.Pasta);
        Assert.False(CriacaoProcesso.Criar(temp, numero, 2026, "PESSOA FICTICIA").Criado);
    }

    static void CopiarArvore(string origem, string destino)
    {
        Directory.CreateDirectory(destino);
        foreach (var d in Directory.GetDirectories(origem, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destino, Path.GetRelativePath(origem, d)));
        foreach (var f in Directory.GetFiles(origem, "*", SearchOption.AllDirectories))
            File.Copy(f, Path.Combine(destino, Path.GetRelativePath(origem, f)));
    }

    [Fact]
    public void relatorio_dados_do_kit_aparece_em_processos()
    {
        using var t = Ambiente.PastaDeTeste("processos-relatorio-dados");
        CopiarArvore(Ambiente.Corpus("processos"), t);
        var p = Processos.Listar(t, CancellationToken.None).Itens.Single(x => x.Numero == 1);
        var antes = Processos.Detalhar(p, CancellationToken.None);
        Assert.Single(antes.Relatorios);      // só o dados_0001.json da árvore da Tarefa 12

        var analise = Path.Combine(p.Pasta, ".pmvni-ai", "analise");
        var pro = Path.Combine(p.Pasta, ".pmvni-ai", "analise-pro");
        Directory.CreateDirectory(analise);
        Directory.CreateDirectory(pro);
        File.WriteAllText(Path.Combine(analise, "relatorio_dados.json"), "{}");
        File.WriteAllText(Path.Combine(pro, "relatorio_dados_0001.json"), "{}");
        File.WriteAllText(Path.Combine(pro, "delivery.json"), "{}");                         // não é relatório
        Directory.CreateDirectory(Path.Combine(analise, "etapas"));
        File.WriteAllText(Path.Combine(analise, "etapas", "relatorio_dados.json"), "{}");    // só as subpastas diretas de .pmvni-ai

        var d = Processos.Detalhar(p, CancellationToken.None);
        Assert.Equal(3, d.Relatorios.Count);
        Assert.All(d.Relatorios, r => Assert.Equal(TipoRelatorio.AnaliseIa, r.Tipo));
        Assert.Contains(d.Relatorios, r => r.Caminho == Path.Combine(analise, "relatorio_dados.json"));
        Assert.Contains(d.Relatorios, r => r.Caminho == Path.Combine(pro, "relatorio_dados_0001.json"));
        Assert.DoesNotContain(d.Relatorios, r => r.Caminho.Contains("etapas"));

        // Contagens do resto da árvore inalteradas.
        Assert.Equal(antes.Despachos.Count, d.Despachos.Count);
        Assert.Equal(antes.Projeto.Count, d.Projeto.Count);
        Assert.Equal(antes.Documentos.Count, d.Documentos.Count);
    }

    [Fact]
    public void planejar_destino_antes_de_validar_analise_nao_cria_etapa_nem_consume_numero()
    {
        using var pasta = Ambiente.PastaDeTeste("destino-sem-etapa");
        var processo = CriacaoProcesso.Criar(pasta, 5, 2099, "EXEMPLO").Processo;
        var dia = new DateOnly(2099, 3, 10);
        var destino = Processos.DestinoImportacao(processo, null, dia);
        Assert.False(Directory.Exists(Path.GetDirectoryName(destino)));
        var aprovado = Processos.DestinoImportacao(processo, null, dia.AddDays(1));
        Assert.Equal(Path.Combine(processo.Pasta, "RELATÓRIO 01 - 2099-03-11", "RELATORIO_0005_2099.RPMVNI"), aprovado);
        Processos.PrepararPastaImportacao(aprovado);
        Assert.True(Directory.Exists(Path.GetDirectoryName(aprovado)));
        Assert.Equal(aprovado, Processos.NomeImportacao(processo, null, dia.AddDays(1)));
    }

    [Fact]
    public void relatorio_importado_vai_para_a_pasta_despacho_e_aparece_em_processos()
    {
        // Correção 2026-11-16 (regra do kit): o relatório novo fica na pasta da etapa, não na raiz do processo.
        // Desde 2026-12-01 (9f37623, "Separa pastas numeradas de relatórios e despachos") a etapa do relatório é RELATÓRIO NN - AAAA-MM-DD,
        // com numeração própria (Etapas.SugerirPastaRelatorio); DESPACHO NN fica só para os despachos. O processo 0001 do corpus já tem
        // DESPACHO 01 e 02 e nenhuma pasta RELATÓRIO: o primeiro relatório abre a RELATÓRIO 01.
        using var t = Ambiente.PastaDeTeste("processos-relatorio-na-etapa");
        CopiarArvore(Ambiente.Corpus("processos"), t);
        var p = Processos.Listar(t, CancellationToken.None).Itens.Single(x => x.Numero == 1);
        var hoje = new DateOnly(2099, 3, 10);
        var esperada = Pmvni.Revisao.Etapas.SugerirPastaRelatorio(p.Pasta, hoje);
        Assert.Equal(Path.Combine(p.Pasta, "RELATÓRIO 01 - 2099-03-10"), esperada);
        var caminho = Processos.NomeImportacao(p, null, hoje);
        Assert.Equal(esperada, Path.GetDirectoryName(caminho));
        Assert.True(Pmvni.Revisao.Etapas.PastaDeRelatorio(esperada));
        Assert.True(Directory.Exists(esperada));
        Assert.Equal("RELATORIO_0001_2099.RPMVNI", Path.GetFileName(caminho));

        File.WriteAllText(caminho, "x");
        Assert.Contains(Processos.Detalhar(p, CancellationToken.None).Relatorios, r => r.Caminho == caminho && r.Tipo == TipoRelatorio.Pacote);
        // O segundo não sobrescreve: mesma etapa (a do dia), nome com _2.
        Assert.Equal(Path.Combine(esperada, "RELATORIO_0001_2099_2.RPMVNI"), Processos.NomeImportacao(p, null, hoje));
    }
}
