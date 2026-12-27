using System.Text;
using Pmvni.Agentes;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Novo relatório (Tarefa 20, desenho §12.2, §12.5–§12.8, §12.11): a lógica da página, sem WinUI.</summary>
public class FluxoNovoRelatorioTestes
{
    [Fact]
    public void Nomes_do_monitor_batem_com_as_descricoes_das_quatro_etapas()
    {
        var etapas = FluxoNovoRelatorio.Etapas("auditar_relatorio", "EM_ANDAMENTO",
            ["preparar_fontes", "analisar_grupos", "auditar_relatorio", "salvar_relatorio"]);
        Assert.Equal(["Preparar fontes", "Analisar grupos", "Auditar relatório", "Validar e salvar"], etapas.Select(e => e.Nome));
        Assert.Equal(EstadoEtapa.Agora, etapas[2].Estado);
    }

    [Fact]
    public void Pedido_da_retomada_pertence_ao_processo_e_pode_ser_limpo()
    {
        var caixa = new PedidosDoFormulario();
        caixa.Editar(null, "Confira as escadas.");
        caixa.Selecionar(null, "A");
        caixa.Enviado("A", "Confira as escadas.");
        Assert.Null(caixa.ParaRetomar("A"));
        caixa.Editar("A", "Reveja a drenagem.");
        caixa.Selecionar("A", "B");
        Assert.Equal("Padrão", caixa.Texto("B", "Padrão"));
        Assert.Null(caixa.ParaRetomar("B"));
        caixa.Editar("B", "");
        Assert.Equal("", caixa.ParaRetomar("B"));
        caixa.Selecionar("B", "A");
        Assert.Equal("Reveja a drenagem.", caixa.Texto("A", "Padrão"));
        Assert.Equal("Reveja a drenagem.", caixa.ParaRetomar("A"));
        caixa.Enviado("A", "Pedido diferente");
        Assert.NotNull(caixa.ParaRetomar("A"));
    }

    const string Arvore = @"C:\processos-ficticios";
    static readonly Processo P0001 = new(Arvore + @"\2099\0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)", "0001 - 2099 - FULANO DE EXEMPLO (FICTICIO)", 1, 2099, "FULANO DE EXEMPLO (FICTICIO)");
    static readonly Processo P0012 = new(Arvore + @"\2099\0012-2099 - BELTRANO DE EXEMPLO (FICTICIO)", "0012-2099 - BELTRANO DE EXEMPLO (FICTICIO)", 12, 2099, "BELTRANO DE EXEMPLO (FICTICIO)");
    static readonly Processo P0001Parecido = new(Arvore + @"\2099\0001 - 2099 - FULANO", "0001 - 2099 - FULANO", 1, 2099, "FULANO");
    static readonly IReadOnlyList<Processo> Todos = [P0012, P0001Parecido, P0001];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Preparo_do_Gemini_nao_transfere_anexos_ou_pedido_a_outra_selecao(bool mudar)
    {
        var qgis = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var atual = P0001;
        var entrada = new GeminiWebAnalise.EntradaProcesso(atual, [("planta.pdf", DestinoAnexo.ProjetoInicial)],
            "Conferir recuos.", null, PreservarDiagnostico: true);
        var tarefa = FluxoNovoRelatorio.PrepararGeminiAsync(entrada, () => qgis.Task, () => atual, CancellationToken.None);
        if (mudar) atual = P0012;
        qgis.SetResult("base");
        var pronta = await tarefa;
        if (mudar) Assert.Null(pronta);
        else Assert.Equal(entrada with { PastaQgis = "base" }, pronta);
    }

    [Fact]
    public async Task Cancelar_durante_a_leitura_do_Qgis_impede_a_partida_do_Gemini()
    {
        using var cancelar = new CancellationTokenSource();
        var entrada = new GeminiWebAnalise.EntradaProcesso(P0001, [], null, null);
        var qgis = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var tarefa = FluxoNovoRelatorio.PrepararGeminiAsync(entrada, () => qgis.Task, () => P0001, cancelar.Token);
        cancelar.Cancel();
        qgis.SetResult("base");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tarefa);
    }

    /// <summary>Todas as peças achadas: o Codex, o Claude Code, o Node.js e os dois plugins atuais nas versões mínimas do Editor.</summary>
    static readonly Pecas Completas = new(@"C:\x\codex.exe", @"C:\x\claude.exe")
    {
        AnaliseChatGpt = @"C:\x\analise-chatgpt", VersaoAnaliseChatGpt = OrquestradorAnalise.VersaoMinimaAnaliseChatGpt,
        AnaliseClaude = @"C:\x\analise-claude", VersaoAnaliseClaude = OrquestradorAnalise.VersaoMinimaAnaliseClaude, Node = @"C:\x\node.exe",
    };

    [Fact]
    public void textos_dos_botoes_e_dos_cartoes()
    {
        Assert.Equal("ChatGPT (Codex · plugin analise-chatgpt)", TextosAgentes.Titulo(Provedor.ChatGpt));
        Assert.Equal("Claude (Claude Code · plugin analise-claude)", TextosAgentes.Titulo(Provedor.Claude));
        Assert.Equal("A análise com o Claude de 0001/2099 terminou.", FluxoNovoRelatorio.TextoKitTerminou(Provedor.Claude, P0001));
        Assert.Equal(FluxoNovoRelatorio.TextoKitTerminou(Provedor.Claude, P0001), FluxoNovoRelatorio.TextoClaudeTerminou(P0001));
        // Os provedores da análise: o Gemini direto saiu; o Antigravity (2026-12-11) entrou como terceiro plugin, fora de Ajustes › IA.
        Assert.Equal([Provedor.ChatGpt, Provedor.Claude, Provedor.Antigravity], Enum.GetValues<Provedor>());
        Assert.Equal([Provedor.ChatGpt, Provedor.Claude], Provedores.Ativos);
        Assert.Equal([ModoAcesso.Conta, ModoAcesso.Chave], Enum.GetValues<ModoAcesso>());
    }

    [Fact]
    public void sugestao_do_processo()
    {
        Assert.Same(P0012, FluxoNovoRelatorio.Sugerir(Modulo.Processos, P0012, null, Todos));
        Assert.Null(FluxoNovoRelatorio.Sugerir(Modulo.Processos, null, P0001.Pasta + @"\Relatorio_0001_2099.rpmvni", Todos));

        // Relatórios: o processo cuja pasta contém o pacote aberto (também numa subpasta), nunca o de nome parecido.
        Assert.Same(P0001, FluxoNovoRelatorio.Sugerir(Modulo.Relatorios, P0012, P0001.Pasta + @"\Relatorio_0001_2099.rpmvni", Todos));
        Assert.Same(P0001, FluxoNovoRelatorio.Sugerir(Modulo.Relatorios, null, P0001.Pasta + @"\REVISOES\Relatorio_0001_2099_2.rpmvni", Todos));
        Assert.Same(P0001Parecido, FluxoNovoRelatorio.Sugerir(Modulo.Relatorios, null, P0001Parecido.Pasta + @"\Relatorio_0001_2099.rpmvni", Todos));
        Assert.Null(FluxoNovoRelatorio.Sugerir(Modulo.Relatorios, null, @"C:\outro\Relatorio_0001_2099.rpmvni", Todos));
        Assert.Null(FluxoNovoRelatorio.Sugerir(Modulo.Relatorios, null, null, Todos));

        Assert.Null(FluxoNovoRelatorio.Sugerir(Modulo.Despachos, P0012, P0001.Pasta + @"\Relatorio_0001_2099.rpmvni", Todos));
        Assert.Null(FluxoNovoRelatorio.Sugerir(Modulo.Ajustes, P0012, null, Todos));
    }

    [Fact]
    public void motivos_exatos_por_provedor()
    {
        const string Processo = "Escolha o processo.";
        const string EmAndamento = "Já há uma análise em andamento neste processo.";
        string? M(Provedor p, Processo? pr = null, bool andamento = false, Pecas? pecas = null) =>
            FluxoNovoRelatorio.MotivoDesabilitado(p, pr, andamento, pecas ?? Completas);

        var nada = new Pecas(null, null);
        foreach (var p in Provedores.Ativos)
        {
            Assert.Equal(Processo, M(p, null, true, nada));                       // o processo vem antes de tudo
            Assert.Equal(EmAndamento, M(p, P0001, true, nada));                   // depois, a execução em andamento
            Assert.Null(M(p, P0001));                                             // tudo certo
            Assert.Equal(OrquestradorAnalise.MotivoDoPlugin(p, nada), M(p, P0001, pecas: nada));   // o resto é o critério do plugin
        }

        // Um kit que só tem o antigo plugin "analise" não tem nenhum plugin atual: as duas rotas pedem para atualizar o kit PMVNI.
        var kitAntigo = Completas with { AnaliseChatGpt = null, VersaoAnaliseChatGpt = null, AnaliseClaude = null, VersaoAnaliseClaude = null };
        Assert.StartsWith("O plugin analise-chatgpt (1.1.8 ou posterior) não foi encontrado. Atualize o kit PMVNI", M(Provedor.ChatGpt, P0001, pecas: kitAntigo));
        Assert.StartsWith("O plugin analise-claude (1.0.5 ou posterior) não foi encontrado. Atualize o kit PMVNI", M(Provedor.Claude, P0001, pecas: kitAntigo));
        // As peças de um provedor não contam para o outro.
        Assert.Null(M(Provedor.ChatGpt, P0001, pecas: Completas with { Claude = null, AnaliseClaude = null }));
        Assert.Null(M(Provedor.Claude, P0001, pecas: Completas with { Codex = null, AnaliseChatGpt = null }));
    }

    [Fact]
    public void aviso_uma_vez_por_versao()
    {
        Assert.True(FluxoNovoRelatorio.PrecisaAviso(new AjustesAgente()));
        Assert.True(FluxoNovoRelatorio.PrecisaAviso(new AjustesAgente { AvisoVersao = 1 }));
        Assert.True(FluxoNovoRelatorio.PrecisaAviso(new AjustesAgente { AvisoVersao = 2 }));
        Assert.False(FluxoNovoRelatorio.PrecisaAviso(new AjustesAgente { AvisoVersao = 3 }));
        Assert.Equal(3, Ajustes.VersaoAviso);

        var aviso = FluxoNovoRelatorio.TextoAviso(Provedor.ChatGpt);
        Assert.Contains("analise-chatgpt", aviso);
        Assert.Contains("cota dessa conta", aviso);
        Assert.Contains("OpenAI", aviso);
        Assert.Contains("emitido manualmente", aviso);
        var claude = FluxoNovoRelatorio.TextoAviso(Provedor.Claude);
        Assert.Contains("analise-claude", claude);
        Assert.Contains("conta Claude", claude);
        Assert.Contains("claude-opus-5-5", claude);
        Assert.Contains("Node.js", claude);
        Assert.DoesNotContain("janela minimizada", claude);
        Assert.DoesNotContain("Anthropic API", claude);
    }

    [Fact]
    public void titulo_da_execucao()
    {
        Assert.Equal("Analisando com o ChatGPT · 0001/2099 · 0 s", FluxoNovoRelatorio.TituloExecucao(Provedor.ChatGpt, P0001, TimeSpan.Zero));
        Assert.Equal("Analisando com o ChatGPT · 0001/2099 · 12 min", FluxoNovoRelatorio.TituloExecucao(Provedor.ChatGpt, P0001, TimeSpan.FromSeconds(12 * 60 + 59)));
        Assert.Equal("Analisando com o ChatGPT · 0001/2099 · 2 h 05 min", FluxoNovoRelatorio.TituloExecucao(Provedor.ChatGpt, P0001, TimeSpan.FromMinutes(125)));
        Assert.Equal("Analisando com o Claude · 0012/2099 · 1 h 00 min", FluxoNovoRelatorio.TituloExecucao(Provedor.Claude, P0012, TimeSpan.FromMinutes(60)));
        Assert.Equal("Analisando com o Claude · 0012/2099 · 59 min", FluxoNovoRelatorio.TituloExecucao(Provedor.Claude, P0012, TimeSpan.FromMinutes(59.9)));
        var foraDoPadrao = new Processo(@"C:\p\2099\pasta fora do padrao", "pasta fora do padrao", null, null, null);
        Assert.Equal("Analisando com o Claude · pasta fora do padrao · 3 min", FluxoNovoRelatorio.TituloExecucao(Provedor.Claude, foraDoPadrao, TimeSpan.FromMinutes(3)));
        Assert.Equal("Analisando com o Claude · 0012/2099 · 0 s", FluxoNovoRelatorio.TituloExecucao(Provedor.Claude, P0012, TimeSpan.FromSeconds(-5)));   // relógio que voltou
    }

    [Fact]
    public void Entrega_anunciada_pelo_provedor_depende_da_confirmacao_do_editor()
    {
        string[] ordem = ["preparar_fontes", "analisar_grupos", "auditar_relatorio", "salvar_relatorio"];
        var ainda = FluxoNovoRelatorio.Etapas("salvar_relatorio", "CONCLUIDO", ordem, entregaConfirmada: false);
        Assert.Equal(EstadoEtapa.Agora, ainda[^1].Estado);
        var semEtapa = FluxoNovoRelatorio.Etapas(null, "CONCLUIDO", ordem, entregaConfirmada: false);
        Assert.Equal(EstadoEtapa.Agora, semEtapa[^1].Estado);
        var fim = FluxoNovoRelatorio.Etapas("salvar_relatorio", "EM_ANDAMENTO", ordem, entregaConfirmada: true);
        Assert.All(fim, e => Assert.Equal(EstadoEtapa.Feita, e.Estado));
    }

    [Fact]
    public void etapas_em_portugues_e_estado()
    {
        var nomes = new[] { "Preparo", "Análise", "Auditoria técnica", "Produção do relatório", "Auditoria cruzada", "Revisão final" };
        var e = FluxoNovoRelatorio.Etapas("technical_audit", "EM_ANDAMENTO");
        Assert.Equal(nomes, e.Select(x => x.Nome));
        Assert.Equal(new[] { EstadoEtapa.Feita, EstadoEtapa.Feita, EstadoEtapa.Agora, EstadoEtapa.Pendente, EstadoEtapa.Pendente, EstadoEtapa.Pendente }, e.Select(x => x.Estado));
        Assert.All(FluxoNovoRelatorio.Etapas("final_review", "CONCLUIDO"), x => Assert.Equal(EstadoEtapa.Feita, x.Estado));
        Assert.All(FluxoNovoRelatorio.Etapas(null, "CONCLUIDO"), x => Assert.Equal(EstadoEtapa.Feita, x.Estado));
        Assert.All(FluxoNovoRelatorio.Etapas(null, "INICIADA"), x => Assert.Equal(EstadoEtapa.Pendente, x.Estado));
        Assert.All(FluxoNovoRelatorio.Etapas("etapa_desconhecida", "EM_ANDAMENTO"), x => Assert.Equal(EstadoEtapa.Pendente, x.Estado));
        Assert.Equal(EstadoEtapa.Agora, FluxoNovoRelatorio.Etapas("prepare", "EM_ANDAMENTO")[0].Estado);
        Assert.Equal(6, FluxoNovoRelatorio.Etapas("final_review", "EM_ANDAMENTO").Count(x => x.Estado != EstadoEtapa.Pendente));
    }

    /// <summary>Tarefa 20 (Editor): o Monitor segue a ordem que o kit define (a auditoria cruzada antes da produção) e uma etapa que a rota desliga não
    /// aparece nem conta no total.</summary>
    [Fact]
    public void etapas_seguem_a_ordem_do_kit_e_omitem_a_etapa_desligada()
    {
        string[] kit4 = ["prepare", "analyze", "technical_audit", "audit", "produce", "final_review"];
        var e = FluxoNovoRelatorio.Etapas("audit", "EM_ANDAMENTO", kit4);
        Assert.Equal(new[] { "Preparo", "Análise", "Auditoria técnica", "Auditoria cruzada", "Produção do relatório", "Revisão final" }, e.Select(x => x.Nome));
        Assert.Equal(new[] { EstadoEtapa.Feita, EstadoEtapa.Feita, EstadoEtapa.Feita, EstadoEtapa.Agora, EstadoEtapa.Pendente, EstadoEtapa.Pendente },
            e.Select(x => x.Estado));          // durante a audit a produção ainda está pendente

        string[] semAudit = ["prepare", "analyze", "technical_audit", "produce", "final_review"];
        var s = FluxoNovoRelatorio.Etapas("produce", "EM_ANDAMENTO", semAudit);
        Assert.Equal(new[] { "Preparo", "Análise", "Auditoria técnica", "Produção do relatório", "Revisão final" }, s.Select(x => x.Nome));
        Assert.Equal(new[] { EstadoEtapa.Feita, EstadoEtapa.Feita, EstadoEtapa.Feita, EstadoEtapa.Agora, EstadoEtapa.Pendente }, s.Select(x => x.Estado));
        Assert.All(FluxoNovoRelatorio.Etapas(null, "CONCLUIDO", semAudit), x => Assert.Equal(EstadoEtapa.Feita, x.Estado));
        Assert.Equal(5, FluxoNovoRelatorio.Etapas(null, "CONCLUIDO", semAudit).Count);

        // Uma etapa que um kit mais novo acrescente aparece com o id legível, sem quebrar.
        var nova = FluxoNovoRelatorio.Etapas("verificacao_extra", "EM_ANDAMENTO", ["prepare", "verificacao_extra"]);
        Assert.Equal(new[] { "Preparo", "Verificacao extra" }, nova.Select(x => x.Nome));
        Assert.Equal(EstadoEtapa.Agora, nova[1].Estado);
    }

    [Fact]
    public void textos_da_pagina()
    {
        Assert.Equal("planta.pdf não é um arquivo do disco; salve-o numa pasta e anexe de lá.", FluxoNovoRelatorio.ItemSemCaminho("planta.pdf"));
        Assert.Equal("Relatório da análise com o ChatGPT importado: Relatorio_0001_2099.rpmvni. O PDF do kit continua em C:\\p\\relatorio.pdf.",
            FluxoNovoRelatorio.TextoImportado(Provedor.ChatGpt, @"C:\p\Relatorio_0001_2099.rpmvni", @"C:\p\relatorio.pdf"));
        Assert.Equal("Relatório da análise com o Claude importado: Relatorio_0001_2099_2.rpmvni.",
            FluxoNovoRelatorio.TextoImportado(Provedor.Claude, @"C:\p\Relatorio_0001_2099_2.rpmvni", null));
        Assert.Equal("A análise com o ChatGPT em 0001/2099 será pausada. Ao abrir o editor de novo, você poderá retomá-la de onde parou.", FluxoNovoRelatorio.TextoFechar(Provedor.ChatGpt, P0001));
        Assert.Contains("Claude em 0001/2099 será pausada", FluxoNovoRelatorio.TextoFechar(Provedor.Claude, P0001));
        Assert.Equal("A análise com o Claude de 0012/2099 terminou.", FluxoNovoRelatorio.TextoClaudeTerminou(P0012));
        Assert.Equal("O registro da análise com o Claude de 0012/2099 não tem a hora de início (execucao.json em C:\\r); o editor não a acompanha nem importa "
            + "o resultado sem ela. Quando o kit terminar, importe pelo módulo Processos › Importar análise do processo.", FluxoNovoRelatorio.TextoSemInicio(P0012, @"C:\r"));
        Assert.Equal("O relatório da análise com o Claude de 0001/2099 ainda não foi importado. Use Importar relatório para tentar de novo.",
            FluxoNovoRelatorio.TextoNaoImportado(Provedor.Claude, P0001));
        Assert.Equal("O processo 9998/2099 já existe: C:\\p\\2099\\9998 - 2099 - X.",FluxoNovoRelatorio.TextoProcessoExiste(9998, 2099, @"C:\p\2099\9998 - 2099 - X"));
    }

    [Theory]
    [InlineData("00007", "COMPARATIVO_0007_2026.RPMVNI")]
    [InlineData("001AB", "COMPARATIVO.RPMVNI")]
    [InlineData("123456789012", "COMPARATIVO.RPMVNI")]
    [InlineData("PROC/42:A", "COMPARATIVO.RPMVNI")]
    public void Comparativo_preserva_o_protocolo_sem_usar_identificador_livre_no_caminho(string id, string nome)
    {
        using var raiz = Ambiente.PastaDeTeste("protocolo-comparativo");
        CriacaoProcesso.Criar(raiz, id, 2026, "Fictício");
        var processo = Assert.Single(Processos.Listar(raiz, CancellationToken.None).Itens);
        var (protocolo, arquivo) = FluxoNovoRelatorio.IdentificacaoDoComparativo(processo);
        Assert.Equal(id + "/2026", protocolo);
        Assert.Equal(nome, arquivo);
        Assert.Equal(arquivo, Path.GetFileName(arquivo));
    }

    [Fact]
    public void Comparativo_sem_processo_tem_nome_generico()
    {
        var (protocolo, arquivo) = FluxoNovoRelatorio.IdentificacaoDoComparativo(null);
        Assert.Null(protocolo);
        Assert.Equal("COMPARATIVO.RPMVNI", arquivo);
    }

    [Fact]
    public void dados_do_novo_processo()
    {
        Assert.Equal(new DadosNovoProcesso(9998, 2099, "Fulána de Tál"), FluxoNovoRelatorio.LerNovoProcesso(" 9998 ", "2099", " Fulána de Tál ", 2098));
        Assert.Equal(new DadosNovoProcesso(123456, 2027, "X"), FluxoNovoRelatorio.LerNovoProcesso("123456", "2027", "X", 2026));    // ano atual + 1
        Assert.Equal(new DadosNovoProcesso(1, 1990, "X"), FluxoNovoRelatorio.LerNovoProcesso("1", "1990", "X", 2026));
        Assert.Equal(new DadosNovoProcesso(1234567, 2026, "X"), FluxoNovoRelatorio.LerNovoProcesso("1234567", "2026", "X", 2026));
        Assert.Null(FluxoNovoRelatorio.LerNovoProcesso("1", "2100", "X", 2099));
        foreach (var (n, a, r) in new[]
        {
            ("", "2026", "X"),
            ("1", "2026", "???"), ("1", "2026", " .. "), ("1", "2026", "/"),
            ("1", "1989", "X"), ("1", "2028", "X"), ("1", "26", "X"), ("1", "20266", "X"), ("1", "2026", "  "), ("1", "2026", ""),
        })
            Assert.Null(FluxoNovoRelatorio.LerNovoProcesso(n, a, r, 2026));
    }
}
