using System.Reflection;
using Pmvni.App;
using Xunit;

namespace Pmvni.Revisao.Testes;

/// <summary>Faixa de opções por dados: Página Inicial primeiro e Ajuda por último em cada módulo.</summary>
public class FaixasTestes
{
    [Fact]
    public void PaginasDeAnaliseEProjetosAprovadosNaoOferecemComandosDaFolha()
    {
        Assert.True(Faixas.FormularioAnalise.AcoesDaPagina);
        Assert.False(Faixas.MonitorAnalise.AcoesDaPagina);
        Assert.False(Faixas.ProjetosAprovados.AcoesDaPagina);
        foreach (var faixa in new[] { Faixas.FormularioAnalise, Faixas.MonitorAnalise, Faixas.ProjetosAprovados })
        {
            Assert.Equal(Modulo.Relatorios, faixa.Modulo);
            Assert.Null(faixa.Primario);
            Assert.Null(faixa.Secundario);
            Assert.Empty(faixa.Abas[0].Comandos);
            Assert.Equal(["Página Inicial", "Ajuda"], faixa.Abas.Select(a => a.Nome));
        }
    }

    /// <summary>Os módulos com faixa: os disponíveis no trilho (Relatórios e Ajustes, o último embaixo).</summary>
    private static IEnumerable<Modulo> ComFaixa() => Faixas.Disponiveis.Append(Modulo.Ajustes).Distinct();

    [Fact]
    public void toda_faixa_comeca_na_pagina_inicial_e_termina_em_ajuda()
    {
        Assert.NotEmpty(Faixas.Disponiveis);
        Assert.Contains(Modulo.Relatorios, Faixas.Disponiveis);
        foreach (var m in ComFaixa())
        {
            var f = Faixas.Para(m);
            Assert.Equal(m, f.Modulo);
            Assert.Equal("Página Inicial", f.Abas[0].Nome);
            Assert.Equal("Ajuda", f.Abas[^1].Nome);
            Assert.All(f.Abas.Where(a => m != Modulo.Ajustes || a.Nome != "Página Inicial"), a => Assert.NotEmpty(a.Comandos));
        }
    }

    [Fact]
    public void apenas_os_modulos_web_exibem_somente_comandos_com_ajuda_no_menu()
    {
        foreach (var m in ComFaixa())
        {
            var f = Faixas.Para(m);
            bool web = m is Modulo.Gemini or Modulo.WhatsApp or Modulo.Essencial or Modulo.Gpi or Modulo.Alfresco;
            Assert.Equal(web, f.SomenteComandos);
            if (!web) continue;
            Assert.Equal([ComandosApp.AjudaAtalhos, ComandosApp.AjudaSobre],
                f.Abas.Skip(1).SelectMany(a => a.Comandos).Select(c => c.Id));
        }
    }

    [Fact]
    public void catalogo_usa_um_glifo_distinto_para_cada_nome()
    {
        var glifos = typeof(Glifos).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(c => c.IsLiteral && c.FieldType == typeof(string))
            .GroupBy(c => (string)c.GetRawConstantValue()!, StringComparer.Ordinal);
        var repetidos = glifos.Where(g => g.Count() > 1).Select(g => string.Join(", ", g.Select(c => c.Name)));
        Assert.Empty(repetidos);
    }

    [Fact]
    public void pdf_distingue_os_comandos_de_cada_aba_sem_rotulos()
    {
        var faixa = Faixas.Para(Modulo.Pdf);
        foreach (var aba in faixa.Abas)
        {
            var glifos = aba.Comandos.Select(c => c.Glifo).Append(faixa.Primario!.Glifo).ToArray();
            Assert.DoesNotContain("", glifos);
            Assert.Equal(glifos.Length, glifos.Distinct().Count());
        }
    }

    [Fact]
    public void aba_padrao_e_a_pagina_inicial_em_todos_os_modulos()
    {
        foreach (var m in ComFaixa())
        {
            var f = Faixas.Para(m);
            Assert.Equal(0, f.AbaPadrao);
            Assert.Equal("Página Inicial", f.Abas[Faixas.IndiceDaAba(f, null)].Nome);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void correio_contextual_abre_na_pagina_inicial_mesmo_sem_comandos_nela(bool comandosIniciais)
    {
        var abas = new List<AbaFaixa>
        {
            new("Exibir", [new("correio.ui.exibir", "Exibir", Glifos.Painel)]),
            new("Arquivo", [new("correio.ui.arquivo", "Arquivo", Glifos.Abrir)]),
        };
        if (comandosIniciais) abas.Add(new("Página Inicial", [new("correio.ui.novo", "Novo", Glifos.Adicionar)]));

        var f = Faixas.ParaCorreioContextual(abas);
        Assert.Equal(new[] { "Página Inicial", "Arquivo", "Exibir", "Navegação", "Ajuda" }, f.Abas.Select(a => a.Nome));
        // 2026-12-11: Atualizar (do Editor) vem sempre à frente dos comandos do contexto; Novo e-mail e Pesquisar ficam nas vagas da faixa.
        Assert.Equal(comandosIniciais ? 2 : 1, f.Abas[0].Comandos.Count);
        Assert.Equal(ComandosApp.CorreioAtualizar, f.Abas[0].Comandos[0].Id);
        Assert.Equal(ComandosApp.CorreioNovo, f.Primario?.Id);
        Assert.Equal(ComandosApp.CorreioPesquisar, f.Secundario?.Id);
        Assert.Equal(0, Faixas.IndiceDaAba(f, "Aba removida"));
        Assert.Equal(2, Faixas.IndiceDaAba(f, "Exibir"));
        Assert.Contains(Faixas.Comandos(f), c => c.Id == "correio.ui.arquivo");
        Assert.Contains(Faixas.Comandos(f), c => c.Id == "correio.ui.exibir");
        Assert.Contains(Faixas.Comandos(f), c => c.Id == ComandosApp.CorreioEmail);
    }

    [Theory]
    [InlineData("addressbook", false)]
    [InlineData("calendar", false)]
    [InlineData("tasks", false)]
    [InlineData("chat", false)]
    [InlineData("settings", false)]
    [InlineData("mail-list", true)]
    [InlineData("account", true)]
    [InlineData("message", true)]
    [InlineData("search", true)]
    public void correio_exibe_comandos_de_mensagem_apenas_nas_paginas_aplicaveis(string categoria, bool mensagens)
    {
        var acao = new ComandoFaixa("correio.ui.local", "Ação local", Glifos.Adicionar);
        var f = Faixas.ParaCorreioContextual([new("Página Inicial", [acao])], categoria);
        Assert.Equal(mensagens ? ComandosApp.CorreioNovo : null, f.Primario?.Id);
        Assert.Equal(mensagens ? ComandosApp.CorreioPesquisar : null, f.Secundario?.Id);
        Assert.Equal(mensagens ? 1 : 0, f.Abas[0].Comandos.Count(c => c.Id == ComandosApp.CorreioAtualizar));
        Assert.Contains(acao, f.Abas[0].Comandos);
        Assert.Contains(Faixas.Comandos(f), c => c.Id == ComandosApp.CorreioCalendario && c.Rotulo == "Agenda");
    }

    [Fact]
    public void ids_de_comando_unicos_e_conhecidos()
    {
        var conhecidos = typeof(ComandosApp).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(c => c.IsLiteral && c.FieldType == typeof(string))
            .Select(c => (string)c.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);
        conhecidos.UnionWith(CatalogoPdf.Acoes.Keys);
        conhecidos.UnionWith(CatalogoPdf.Faixa.Abas.SelectMany(a => a.Comandos).Where(c => c.Tipo == TipoComando.Menu).Select(c => c.Id));
        Assert.Contains("arquivo.importar", conhecidos);
        Assert.Contains("ajuda.sobre", conhecidos);
        foreach (var m in ComFaixa())
        {
            // O mesmo comando pode aparecer em duas abas (Exportar PDF em Arquivo e em Página Inicial); dentro de uma aba, não.
            foreach (var aba in Faixas.Para(m).Abas)
            {
                var ids = aba.Comandos.SelectMany(c => c.Itens is null ? [c] : c.Itens.Prepend(c)).Select(c => c.Id).ToList();
                Assert.All(ids, id => Assert.Contains(id, conhecidos));
                Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
            }
            Assert.All(Faixas.Para(m).Abas.SelectMany(a => a.Comandos), c => Assert.False(string.IsNullOrWhiteSpace(c.Rotulo)));
        }
    }

    [Fact]
    public void acompanhamento_preserva_acoes_e_dicas_na_faixa_compacta()
    {
        var f = Faixas.Para(Modulo.Acompanhamento);
        Assert.Equal(ComandosApp.AcompanhamentoNovo, f.Primario!.Id);
        Assert.Equal("Novo processo", f.Primario.Rotulo);
        Assert.Equal("Novo processo na planilha", f.Primario.TextoCompleto);
        var botoes = f.Abas[0].Comandos;
        Assert.Equal(new[] { "Editar", "Detectar local e autor", "Atualizar", "Abrir no Excel", "Planilha", "Excluir" },
            botoes.Select(c => c.Rotulo));
        Assert.Equal(ComandosApp.AcompanhamentoEditar, botoes[0].Id);
        Assert.Equal("Editar processo…", botoes[0].TextoCompleto);
        Assert.Equal("Ler a planilha de novo", botoes[2].TextoCompleto);
        Assert.Equal(ComandosApp.AcompanhamentoExcluir, botoes[^1].Id);
        Assert.Equal("Excluir processo", botoes[^1].TextoCompleto);
        var menu = Assert.Single(botoes, c => c.Tipo == TipoComando.Menu);
        Assert.Equal(ComandosApp.AcompanhamentoPlanilha, menu.Id);
        Assert.Equal(new[] { ComandosApp.AcompanhamentoImportar, ComandosApp.AcompanhamentoConfigurar }, menu.Itens!.Select(c => c.Id));
        Assert.Equal(new[] { "Escolher planilha…", "Local da planilha" }, menu.Itens!.Select(c => c.Rotulo));
        Assert.Equal(9, Faixas.IdsAcompanhamento.Count);
        Assert.All(Faixas.IdsAcompanhamento, id => Assert.False(string.IsNullOrWhiteSpace(DicasComandos.Descricao(id))));
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, true, true)]
    public void acompanhamento_edicao_exige_selecao_e_planilha_pode_ser_escolhida_mesmo_quando_ausente(
        bool configurada, bool lida, bool selecao, bool abaAusente)
    {
        bool Ativo(string id) => Faixas.HabilitarAcompanhamento(id, configurada, lida, selecao, abaAusente);
        Assert.Equal(lida && selecao, Ativo(ComandosApp.AcompanhamentoEditar));
        Assert.Equal(lida && selecao, Ativo(ComandosApp.AcompanhamentoExcluir));
        Assert.Equal(lida, Ativo(ComandosApp.AcompanhamentoNovo));
        Assert.Equal(lida && !abaAusente, Ativo(ComandosApp.AcompanhamentoDetectar));
        Assert.Equal(configurada, Ativo(ComandosApp.AcompanhamentoRecarregar));
        Assert.Equal(configurada, Ativo(ComandosApp.AcompanhamentoAbrirExcel));
        Assert.True(Ativo(ComandosApp.AcompanhamentoPlanilha));
        Assert.True(Ativo(ComandosApp.AcompanhamentoImportar));
        Assert.True(Ativo(ComandosApp.AcompanhamentoConfigurar));
    }

    [Theory]
    [InlineData("Solicitações de alvará de licença de obra — ADHOC", "2026", "ADHOC · 2026")]
    [InlineData("Controle mensal", "Abril", "Controle mensal · Abril")]
    [InlineData("Cadastro — sem sigla", "", "Cadastro — sem sigla")]
    [InlineData("", "", "Controle de tramitação")]
    public void acompanhamento_mostra_sigla_e_aba_com_identificacao_completa_na_dica(string assunto, string aba, string esperado)
    {
        var (texto, dica) = Faixas.ContextoAcompanhamento("Acompanhamento de processos", assunto, aba);
        Assert.Equal(esperado, texto);
        Assert.Contains("Acompanhamento de processos", dica);
        Assert.Contains(assunto, dica);
        Assert.Contains(aba, dica);
    }

    [Fact]
    public void pagina_inicial_e_revisao_tem_os_comandos_da_revisao()
    {
        var f = Faixas.Para(Modulo.Relatorios);
        var inicio = f.Abas.Single(a => a.Nome == "Página Inicial");
        Assert.Equal(new[]
        {
            ComandosApp.InicioSituacao, ComandosApp.InicioNovoItem, ComandosApp.InicioExcluirRestaurar, ComandosApp.InicioEditarTexto, ComandosApp.InicioOriginal,
            ComandosApp.InicioRestaurarOriginal, ComandosApp.InicioItemAnterior, ComandosApp.InicioItemProximo, ComandosApp.InicioProximoPendente,
            ComandosApp.FigurasAbrirEditor, ComandosApp.DespachosNovo,
        }, inicio.Comandos.Select(c => c.Id));
        var situacao = inicio.Comandos[0];
        Assert.Equal(TipoComando.Menu, situacao.Tipo);
        // As 4 situações de item do kit, pelos textos que o relatório imprime.
        Assert.Equal(Pmvni.Composicao.Kit.Situacoes.SitItem.Order(StringComparer.Ordinal), situacao.Itens!.Select(i => ComandosApp.SituacaoDoComando(i.Id)!).Order(StringComparer.Ordinal));
        Assert.All(situacao.Itens!, i => Assert.Equal(Pmvni.Composicao.Kit.Situacoes.Sit[ComandosApp.SituacaoDoComando(i.Id)!].Texto, i.Rotulo));
        Assert.Equal(TipoComando.Alternar, inicio.Comandos.Single(c => c.Id == ComandosApp.InicioOriginal).Tipo);

        var revisao = f.Abas.Single(a => a.Nome == "Revisão");
        Assert.Equal(new[] { ComandosApp.RevisaoMarcas, ComandosApp.RevisaoSomenteAlterados, ComandosApp.RevisaoConferencia, ComandosApp.RevisaoComparar, ComandosApp.RevisaoReauditar }, revisao.Comandos.Select(c => c.Id));
        Assert.Equal(new[] { TipoComando.Alternar, TipoComando.Alternar, TipoComando.Botao, TipoComando.Botao, TipoComando.Botao }, revisao.Comandos.Select(c => c.Tipo));
        Assert.True(ComandosApp.SoDoRelatorio(ComandosApp.RevisaoReauditar));

        var exibir = f.Abas.Single(a => a.Nome == "Exibir");
        Assert.Equal(TipoComando.Alternar, exibir.Comandos.Single(c => c.Id == ComandosApp.ExibirPropriedades).Tipo);
    }

    [Fact]
    public void ajustes_no_trilho_e_comandos_de_pesquisa_tema_recentes_e_comparar()
    {
        // Ajustes é módulo do trilho (embaixo) e tem faixa própria, com Página Inicial e Ajuda.
        Assert.Equal(new[] { Modulo.Gemini, Modulo.Correio, Modulo.WhatsApp, Modulo.Relatorios, Modulo.Despachos, Modulo.Processos, Modulo.Acompanhamento, Modulo.Legislacao, Modulo.Alvaras, Modulo.Imoveis, Modulo.Cad, Modulo.Pdf, Modulo.Essencial, Modulo.Gpi, Modulo.Alfresco, Modulo.Ajustes }, Faixas.Disponiveis);
        Assert.True(Modulos.Embaixo(Modulo.Ajustes));
        Assert.Equal(new[] { ComandosApp.AjudaAtalhos, ComandosApp.AjudaSobre },
            Faixas.Para(Modulo.Ajustes).Abas.Single(a => a.Nome == "Ajuda").Comandos.Select(c => c.Id));

        var arquivo = Faixas.Para(Modulo.Relatorios).Abas.Single(a => a.Nome == "Arquivo");
        var recentes = arquivo.Comandos.Single(c => c.Id == ComandosApp.ArquivoRecentes);
        Assert.Equal(TipoComando.Menu, recentes.Tipo);
        Assert.Empty(recentes.Itens!); // os itens vêm dos ajustes, na hora de abrir o menu

        // Exibir › Tema: Sistema, Claro, Escuro, com os ids que levam ao valor guardado em Ajustes.Tema.
        var tema = Faixas.Para(Modulo.Relatorios).Abas.Single(a => a.Nome == "Exibir").Comandos.Single(c => c.Id == ComandosApp.ExibirTema);
        Assert.Equal(TipoComando.Menu, tema.Tipo);
        Assert.Equal(new[] { "Acompanhar o Windows", "Claro", "Escuro" }, tema.Itens!.Select(i => i.Rotulo));
        Assert.Equal(Ajustes.Temas, tema.Itens!.Select(i => ComandosApp.TemaDoComando(i.Id)!));
        Assert.Null(ComandosApp.TemaDoComando(ComandosApp.ExibirTema));
        Assert.Null(ComandosApp.TemaDoComando(ComandosApp.ExibirPainel));

        // O atalho de pesquisa existe e Propriedades (Tarefa 9) continua uma só.
        Assert.Equal("Ctrl+F", Atalhos.Tecla(ComandosApp.PesquisaFocar));
        Assert.Single(Faixas.Comandos(Faixas.Para(Modulo.Relatorios)), c => c.Id == ComandosApp.ExibirPropriedades);
    }

    [Fact]
    public void id_em_duas_abas_e_o_mesmo_comando()
    {
        foreach (var m in ComFaixa())
        {
            var repetidos = Faixas.Comandos(Faixas.Para(m)).GroupBy(c => c.Id, StringComparer.Ordinal).Where(g => g.Count() > 1).ToList();
            // Mesmo id em duas abas = o mesmo comando: rótulo, ícone, tipo e itens iguais (e um manipulador só, na janela).
            Assert.All(repetidos, g => Assert.All(g, c => Assert.Equal(g.First(), c)));
            if (m == Modulo.Relatorios)
            {
                Assert.Single(Faixas.Comandos(Faixas.Para(m)), c => c.Id == ComandosApp.ArquivoExportarPdf);
                Assert.Single(Faixas.Comandos(Faixas.Para(m)), c => c.Id == ComandosApp.ArquivoImprimir);
            }
        }
    }

    [Fact]
    public void trilho_na_ordem_do_desenho()
    {
        // Gemini, E-mail e WhatsApp abrem o trilho. Ajustes fica embaixo.
        Assert.Equal(new[] { Modulo.Gemini, Modulo.Correio, Modulo.WhatsApp, Modulo.Relatorios, Modulo.Despachos, Modulo.Processos, Modulo.Acompanhamento, Modulo.Legislacao, Modulo.Alvaras, Modulo.Imoveis, Modulo.Cad, Modulo.Pdf, Modulo.Essencial, Modulo.Gpi, Modulo.Alfresco, Modulo.Ajustes }, Faixas.Disponiveis);
        Assert.Equal(new[] { Modulo.Ajustes }, Faixas.Disponiveis.Where(Modulos.Embaixo));
    }

    [Fact]
    public void cada_modulo_tem_a_faixa_do_desenho()
    {
        static string[] Abas(Modulo m) => Faixas.Para(m).Abas.Select(a => a.Nome).ToArray();
        Assert.Equal(new[] { "Página Inicial", "Arquivo", "Revisão", "Figuras", "Exibir", "Ajuda" }, Abas(Modulo.Relatorios));
        Assert.Equal(new[] { "Página Inicial", "Ajuda" }, Abas(Modulo.Despachos));
        Assert.Equal(new[] { "Página Inicial", "Exibir", "Ajuda" }, Abas(Modulo.Processos));
        Assert.Equal(new[] { "Página Inicial", "Ajuda" }, Abas(Modulo.Ajustes));
        Assert.Equal(new[] { "Página Inicial", "Navegação", "Ajuda" }, Abas(Modulo.Correio));
        Assert.Equal(new[] { "Página Inicial", "Arquivo", "Exibir", "Ajuda" }, Abas(Modulo.Legislacao));

        // Processos (desenho §9.1).
        var processos = Faixas.Para(Modulo.Processos);
        var inicioP = processos.Abas.Single(a => a.Nome == "Página Inicial");
        Assert.Equal(new[]
        {
            ComandosApp.ProcessosAbrirRelatorio, ComandosApp.ProcessosImportarAnalise, ComandosApp.DespachosNovo, ComandosApp.ProcessosAbrirArquivo,
            ComandosApp.ArquivoImprimir, ComandosApp.ArquivoEnviarEmail, ComandosApp.ProcessosAnalisarPdf, ComandosApp.ProcessosAbrirPasta, ComandosApp.ProcessosAtualizar, ComandosApp.ProcessosAno,
        }, inicioP.Comandos.Select(c => c.Id));
        Assert.Equal(TipoComando.Menu, inicioP.Comandos.Single(c => c.Id == ComandosApp.ProcessosAno).Tipo);
        // O menu do ano é dinâmico (os anos vêm da pasta): a definição o deixa vazio, como Recentes.
        Assert.Empty(inicioP.Comandos.Single(c => c.Id == ComandosApp.ProcessosAno).Itens!);
        var exibirP = processos.Abas.Single(a => a.Nome == "Exibir");
        Assert.Equal(new[] { ComandosApp.ProcessosOrdenar }, exibirP.Comandos.Select(c => c.Id));
        var ordenarP = exibirP.Comandos[0];
        Assert.Equal(TipoComando.Menu, ordenarP.Tipo);
        Assert.Equal(new[] { "Número", "Data", "Requerente" }, ordenarP.Itens!.Select(i => i.Rotulo));

        // Despachos só cria (2026-11-28, UI-02): a lista dos despachos feitos fica oculta, então a faixa não tem os comandos que dependiam dela.
        var despachos = Faixas.Para(Modulo.Despachos);
        var inicioD = despachos.Abas.Single(a => a.Nome == "Página Inicial");
        // 2026-12-06: "Adicionar exigência" abre a janela flutuante da exigência nova (os campos saíram da barra lateral).
        Assert.Equal(new[] { ComandosApp.DespachosRascunhos, ComandosApp.DespachosAdicionarExigencia, ComandosApp.DespachosAbrir, ComandosApp.ArquivoImprimir, ComandosApp.ArquivoEnviarEmail }, inicioD.Comandos.Select(c => c.Id));
        Assert.Equal("Rascunhos", inicioD.Comandos[0].Rotulo);
        Assert.False(ComandosApp.ValeForaDeDespachos(ComandosApp.DespachosRascunhos));
        Assert.False(ComandosApp.ValeForaDeDespachos(ComandosApp.DespachosAdicionarExigencia));
        foreach (var id in new[]
        {
            ComandosApp.DespachosAbrirPdf, ComandosApp.DespachosGerarPdf, ComandosApp.DespachosMostrar, ComandosApp.DespachosIrAoProcesso,
            ComandosApp.DespachosAtualizar, ComandosApp.DespachosFiltro, ComandosApp.DespachosDoProcesso, ComandosApp.DespachosAgrupar, ComandosApp.DespachosOrdenar,
        })
            Assert.DoesNotContain(Faixas.Disponiveis.SelectMany(m => Faixas.Comandos(Faixas.Para(m))), c => c.Id == id);
    }

    [Fact]
    public void preparar_email_so_aparece_nos_modulos_com_documentos()
    {
        foreach (var modulo in ComFaixa())
        {
            var enviar = Faixas.Comandos(Faixas.Para(modulo)).Where(c => c.Id == ComandosApp.ArquivoEnviarEmail).ToList();
            if (modulo is Modulo.Relatorios or Modulo.Processos or Modulo.Despachos)
                Assert.Equal("Enviar por e-mail", Assert.Single(enviar).Rotulo);
            else Assert.Empty(enviar);
        }
    }

    [Fact]
    public void ferramentas_de_arquivo_do_relatorio_so_aparecem_em_relatorios()
    {
        foreach (var modulo in ComFaixa())
        {
            var comandos = Faixas.Comandos(Faixas.Para(modulo)).Select(c => c.Id).ToList();
            foreach (var id in new[]
            {
                ComandosApp.ArquivoImportar, ComandosApp.ArquivoAbrir, ComandosApp.ArquivoRecentes,
                ComandosApp.ArquivoSalvar, ComandosApp.ArquivoSalvarComo, ComandosApp.ArquivoExportarPdf,
                ComandosApp.ArquivoDescartar, ComandosApp.ArquivoFechar,
            })
            {
                Assert.Equal(modulo == Modulo.Relatorios, comandos.Contains(id));
                Assert.True(ComandosApp.SoNoModuloRelatorios(id), id);
                if (modulo != Modulo.Relatorios) Assert.Null(Atalhos.Tecla(id, modulo));
            }
            if (modulo != Modulo.Relatorios)
                Assert.DoesNotContain(comandos, ComandosApp.SoNoModuloRelatorios);
        }
        Assert.Equal(ComandosApp.ProcessosImportarAnalise, Atalhos.Comando("Ctrl+I", Modulo.Processos));
        Assert.Equal(ComandosApp.ProcessosAbrirArquivo, Atalhos.Comando("Ctrl+O", Modulo.Processos));
        Assert.Equal(ComandosApp.DespachosAbrir, Atalhos.Comando("Ctrl+O", Modulo.Despachos));
    }

    [Fact]
    public void novo_despacho_nos_tres_modulos_com_os_dois_tipos()
    {
        foreach (var m in new[] { Modulo.Despachos, Modulo.Processos, Modulo.Relatorios })
        {
            var inicio = Faixas.Para(m).Abas.Single(a => a.Nome == "Página Inicial").Comandos;
            // Em Despachos o Novo despacho é o botão primário (à esquerda dos comandos, em todas as abas); nos outros, fica na Página Inicial.
            var novo = m == Modulo.Despachos ? Faixas.Para(m).Primario! : Assert.Single(inicio, c => c.Id == ComandosApp.DespachosNovo);
            Assert.Equal(ComandosApp.DespachosNovo, novo.Id);
            Assert.Equal(TipoComando.Menu, novo.Tipo);
            Assert.Equal("Novo despacho", novo.Rotulo);
            Assert.Equal(new[]
            {
                "despachos.novo.correcao", "despachos.novo.correcaoAutomatica", "despachos.novo.aprovacao",
                "despachos.novo.entrega", "despachos.novo.devolucao", "despachos.novo.generico",
            }, novo.Itens!.Select(i => i.Id));
            Assert.Equal(new[]
            {
                "Correção", "Correção automática (itens pendentes do relatório)", "Aprovação",
                "Retirada de processos/projetos", "Devolução de processos/projetos", "Uso geral",
            }, novo.Itens!.Select(i => i.Rotulo));
            var i = inicio.ToList().IndexOf(novo);
            switch (m)
            {
                case Modulo.Despachos: Assert.Equal(-1, i); break;
                case Modulo.Processos: Assert.Equal(ComandosApp.ProcessosImportarAnalise, inicio[i - 1].Id); break;
                default: Assert.Equal(inicio.Count - 1, i); break;
            }
            // Nenhuma outra aba do módulo tem o Novo despacho.
            Assert.Single(Faixas.Comandos(Faixas.Para(m)), c => c.Id == ComandosApp.DespachosNovo);
        }
        Assert.DoesNotContain(Faixas.Comandos(Faixas.Para(Modulo.Ajustes)), c => c.Id.StartsWith("despachos.", StringComparison.Ordinal));
        // Os itens do menu valem fora de Despachos (abrem a página Novo despacho no módulo Despachos); o resto de despachos.* não.
        Assert.True(ComandosApp.ValeForaDeDespachos(ComandosApp.DespachosNovoCorrecao));
        Assert.True(ComandosApp.ValeForaDeDespachos(ComandosApp.DespachosNovoAprovacao));
        Assert.False(ComandosApp.ValeForaDeDespachos(ComandosApp.DespachosGerarPdf));
        Assert.False(ComandosApp.ValeForaDeDespachos(ComandosApp.DespachosAbrir));
        // Novo processo (primário de Imóveis) vale fora de Processos; o resto de processos.* não (2026-11-28, UI-01).
        Assert.True(ComandosApp.ValeForaDeProcessos(ComandosApp.ProcessosNovo));
        Assert.False(ComandosApp.ValeForaDeProcessos(ComandosApp.ProcessosAtualizar));
        Assert.Equal(ComandosApp.ProcessosNovo, Faixas.Para(Modulo.Imoveis).Primario!.Id);
        Assert.Equal(TipoDespacho.Correcao, ComandosApp.TipoDoNovoDespacho(ComandosApp.DespachosNovoCorrecao));
        Assert.Equal(TipoDespacho.Aprovacao, ComandosApp.TipoDoNovoDespacho(ComandosApp.DespachosNovoAprovacao));
        Assert.Null(ComandosApp.TipoDoNovoDespacho(ComandosApp.DespachosNovo));
    }

    [Fact]
    public void comandos_do_relatorio_nao_valem_nos_outros_modulos()
    {
        // Delete, Ctrl+Z, Alt+↓ e os do zoom não podem mexer num relatório que ficou escondido atrás de Processos ou Despachos.
        foreach (var id in new[]
        {
            ComandosApp.InicioExcluirRestaurar, ComandosApp.InicioEditarTexto, ComandosApp.InicioSituacaoAtende, ComandosApp.InicioItemProximo,
            ComandosApp.RevisaoMarcas, ComandosApp.RevisaoComparar, ComandosApp.EditarDesfazer, ComandosApp.EditarRefazer,
            ComandosApp.ExibirMais, ComandosApp.ExibirMenos, ComandosApp.ExibirLargura, ComandosApp.ExibirPagina,
            ComandosApp.ExibirPainel, ComandosApp.ExibirPropriedades, ComandosApp.JanelaRegioes,
        })
            Assert.True(ComandosApp.SoDoRelatorio(id), id);
        // Os comandos de arquivo não dependem das folhas do relatório estarem à vista.
        foreach (var id in new[]
        {
            ComandosApp.ArquivoAbrir, ComandosApp.ArquivoSalvar, ComandosApp.PesquisaFocar, ComandosApp.AjudaSobre, ComandosApp.ExibirTemaEscuro,
            ComandosApp.ProcessosAtualizar, ComandosApp.DespachosAbrir,
        })
            Assert.False(ComandosApp.SoDoRelatorio(id), id);
        // 2026-11-28 (UI-10): o Exportar PDF (Ctrl+E) só vale com Relatórios à vista, mas não é comando das folhas (vale com o Novo relatório à frente).
        Assert.True(ComandosApp.SoNoModuloRelatorios(ComandosApp.ArquivoExportarPdf));
        Assert.False(ComandosApp.SoDoRelatorio(ComandosApp.ArquivoExportarPdf));
        Assert.True(ComandosApp.SoNoModuloRelatorios(ComandosApp.EditarDesfazer));
        Assert.True(ComandosApp.SoNoModuloRelatorios(ComandosApp.ArquivoSalvar));
        Assert.False(ComandosApp.SoNoModuloRelatorios(ComandosApp.ImoveisSalvarPdf));
    }

    [Fact]
    public void novo_relatorio_na_faixa()
    {
        Assert.Equal("relatorios.novo", ComandosApp.RelatoriosNovo);
        var relatorios = Faixas.Para(Modulo.Relatorios);
        // Primário de Relatórios; correção 2026-11-16: não se repete em Arquivo, e Abrir é o segundo botão verde, ao lado dele.
        Assert.Equal(ComandosApp.RelatoriosNovo, relatorios.Primario!.Id);
        Assert.Equal(TipoComando.Botao, relatorios.Primario.Tipo);
        Assert.Equal("Novo relatório", relatorios.Primario.Rotulo);
        Assert.DoesNotContain(relatorios.Abas.Single(a => a.Nome == "Arquivo").Comandos, c => c.Id == ComandosApp.RelatoriosNovo);
        Assert.Equal(ComandosApp.ArquivoAbrir, relatorios.Secundario!.Id);
        Assert.DoesNotContain(relatorios.Abas.SelectMany(a => a.Comandos), c => c.Id == ComandosApp.ArquivoAbrir);
        Assert.Single(Faixas.Comandos(relatorios), c => c.Id == ComandosApp.ArquivoAbrir);
        Assert.DoesNotContain(relatorios.Abas.Single(a => a.Nome == "Página Inicial").Comandos, c => c.Id == ComandosApp.RelatoriosNovo);
        Assert.Equal(ComandosApp.DespachosNovo, relatorios.Abas.Single(a => a.Nome == "Página Inicial").Comandos[^1].Id);

        // Processos mantém Novo relatório ao lado de Novo processo.
        var processos = Faixas.Para(Modulo.Processos);
        Assert.Equal(ComandosApp.ProcessosNovo, processos.Primario!.Id);
        Assert.Equal(ComandosApp.RelatoriosNovo, processos.Secundario!.Id);
        Assert.Single(Faixas.Comandos(processos), c => c.Id == ComandosApp.RelatoriosNovo);
        Assert.DoesNotContain(processos.Abas.SelectMany(a => a.Comandos), c => c.Id == ComandosApp.RelatoriosNovo);

        foreach (var m in new[] { Modulo.Despachos, Modulo.Ajustes })
            Assert.DoesNotContain(Faixas.Comandos(Faixas.Para(m)), c => c.Id == ComandosApp.RelatoriosNovo);
        // Abrir a página Novo relatório não mexe no relatório aberto: vale em qualquer módulo.
        Assert.False(ComandosApp.SoDoRelatorio(ComandosApp.RelatoriosNovo));
    }

    [Fact]
    public void botao_primario_por_modulo()
    {
        Assert.Equal(ComandosApp.RelatoriosNovo, Faixas.Para(Modulo.Relatorios).Primario?.Id);
        Assert.Equal(ComandosApp.DespachosNovo, Faixas.Para(Modulo.Despachos).Primario?.Id);
        Assert.Equal(TipoComando.Menu, Faixas.Para(Modulo.Despachos).Primario!.Tipo);
        Assert.Equal(ComandosApp.ProcessosNovo, Faixas.Para(Modulo.Processos).Primario?.Id);
        Assert.Equal(ComandosApp.LegislacaoAnexar, Faixas.Para(Modulo.Legislacao).Primario?.Id);
        Assert.Null(Faixas.Para(Modulo.Ajustes).Primario);
        // O primário entra em Faixas.Comandos (manipulador obrigatório) e não se repete na barra da mesma faixa (2026-11-16: nem em Relatórios).
        foreach (var m in Faixas.Disponiveis.Where(m => Faixas.Para(m).Primario is not null))
        {
            var f = Faixas.Para(m);
            Assert.Equal(f.Primario, Faixas.Comandos(f).First());
            var naBarra = f.Abas.SelectMany(a => a.Comandos).Count(c => c.Id == f.Primario!.Id);
            Assert.Equal(0, naBarra);
        }
    }

    [Fact]
    public void rotulos_curtos_com_texto_completo_na_descricao()
    {
        // Auditoria A5: nenhum rótulo cortado na faixa ("Restaurar ori…"); o texto completo vai na dica e no nome acessível.
        var esperado = new Dictionary<string, (string Rotulo, string Completo)>
        {
            [ComandosApp.RevisaoComparar] = ("Comparar", "Comparar com o original"),
            [ComandosApp.ProcessosAbrirPasta] = ("Abrir pasta", "Abrir a pasta no Explorador"),
        };
        var todos = Faixas.Disponiveis.SelectMany(m => Faixas.Comandos(Faixas.Para(m))).ToList();
        foreach (var (id, (rotulo, completo)) in esperado)
        {
            var c = todos.First(x => x.Id == id);
            Assert.Equal(rotulo, c.Rotulo);
            Assert.Equal(completo, c.TextoCompleto);
            Assert.True(c.Rotulo.Length <= 16, c.Rotulo);
        }
        // Auditoria M3: nenhuma seta tipográfica nos rótulos (o Narrador lia "triângulo"); a seta é o ícone.
        Assert.All(todos, c => Assert.DoesNotContain(c.Rotulo, ch => ch is (char)0x25C2 or (char)0x25B8));
        Assert.Equal("Item anterior", todos.First(c => c.Id == ComandosApp.InicioItemAnterior).Rotulo);
        // 2026-11-28 (UI-14, UI-24): rótulos que se distinguem dos vizinhos ("Restaurar item", "Importar análise da IA…").
        var restaurar = todos.First(c => c.Id == ComandosApp.InicioRestaurarOriginal);
        Assert.Equal("Restaurar original", restaurar.Rotulo);
        Assert.Equal("Restaurar o original", restaurar.TextoCompleto);
        Assert.Equal(Glifos.Desfazer, restaurar.Glifo);
        Assert.Equal("Importar análise do processo", todos.First(c => c.Id == ComandosApp.ProcessosImportarAnalise).Rotulo);
        Assert.Equal("Próximo item", todos.First(c => c.Id == ComandosApp.InicioItemProximo).Rotulo);
    }

    static bool UsoPrivado(char c) => c >= (char)0xE000 && c <= (char)0xF8FF;

    [Fact]
    public void glifos_sao_caracteres_de_uso_privado_com_nome()
    {
        var campos = typeof(Glifos).GetFields(BindingFlags.Public | BindingFlags.Static).Where(c => c.IsLiteral).ToList();
        Assert.NotEmpty(campos);
        Assert.All(campos, c =>
        {
            var g = (string)c.GetRawConstantValue()!;
            Assert.Single(g);
            Assert.True(UsoPrivado(g[0]), c.Name);
        });
        // Nenhum glifo literal sobrou nas definições (B1): todos vêm de Glifos, escritos como escapes.
        foreach (var arquivo in new[] { "Faixas.cs", "Modulos.cs", "Glifos.cs" })
        {
            var texto = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Ambiente.PastaTestes)!, "src", "Pmvni.App", "Logica", arquivo));
            Assert.DoesNotContain(texto, UsoPrivado);
        }
        Assert.All(Faixas.Disponiveis.SelectMany(m => Faixas.Comandos(Faixas.Para(m))).Where(c => c.Glifo.Length > 0),
            c => Assert.True(UsoPrivado(c.Glifo[0]), c.Id));
    }

    [Fact]
    public void gemini_oferece_navegacao_e_impressao_na_faixa()
    {
        var inicio = Faixas.Para(Modulo.Gemini).Abas[0];
        Assert.Equal([ComandosApp.SiteVoltar, ComandosApp.SiteAvancar, ComandosApp.SiteAtualizar,
            ComandosApp.SiteInicio, ComandosApp.SiteNavegador, ComandosApp.ArquivoImprimir],
            inicio.Comandos.Select(c => c.Id));
    }

    [Fact]
    public void imprimir_na_faixa_de_todo_modulo_com_documento()
    {
        // Pedido de 2026-11-17: botão de imprimir (impressoras e Salvar como PDF) na barra de opções de tudo que mostra documento.
        Assert.Equal(new[] { Modulo.Relatorios, Modulo.Despachos, Modulo.Processos, Modulo.Legislacao, Modulo.Essencial, Modulo.Gpi, Modulo.Alfresco, Modulo.Gemini },
            ComandosImpressao.Modulos);
        foreach (var m in ComFaixa())
        {
            var f = Faixas.Para(m);
            var aba = m == Modulo.Relatorios ? "Arquivo" : "Página Inicial";
            var inicio = f.Abas.SingleOrDefault(a => a.Nome == aba)?.Comandos.ToList() ?? [];
            var imprimir = inicio.FindIndex(c => c.Id == ComandosApp.ArquivoImprimir);
            if (!ComandosImpressao.Modulos.Contains(m))
            {
                Assert.DoesNotContain(Faixas.Comandos(f), c => c.Id == ComandosApp.ArquivoImprimir);
                continue;
            }
            Assert.True(imprimir >= 0, m.ToString());
            var c = inicio[imprimir];
            Assert.Equal("Imprimir", c.Rotulo);
            Assert.Equal(Glifos.Imprimir, c.Glifo);
            Assert.Equal(TipoComando.Botao, c.Tipo);
            Assert.Equal("Imprimir ou salvar como PDF", c.TextoCompleto);
            // Ao lado do comando que gera ou abre o documento.
            var vizinho = m switch
            {
                Modulo.Relatorios => ComandosApp.ArquivoExportarPdf,
                Modulo.Despachos => ComandosApp.DespachosAbrir,
                Modulo.Processos => ComandosApp.ProcessosAbrirArquivo,
                Modulo.Legislacao => ComandosApp.LegislacaoCopiarCitacao,
                _ => ComandosApp.SiteNavegador,
            };
            Assert.Equal(vizinho, inicio[imprimir - 1].Id);
        }
        // Relatórios: também em Arquivo, depois de Exportar PDF.
        var arquivo = Faixas.Para(Modulo.Relatorios).Abas.Single(a => a.Nome == "Arquivo").Comandos.Select(c => c.Id).ToList();
        Assert.Equal(arquivo.IndexOf(ComandosApp.ArquivoExportarPdf) + 1, arquivo.IndexOf(ComandosApp.ArquivoImprimir));
        // Imóveis segue com o seu Imprimir (relatório do imóvel).
        Assert.Contains(Faixas.Comandos(Faixas.Para(Modulo.Imoveis)), c => c.Id == ComandosApp.ImoveisImprimir);
        var comandos = Faixas.Comandos(Faixas.Para(Modulo.Imoveis)).Select(c => c.Id).ToList();
        Assert.Equal(ComandosApp.ImoveisDemarcar, comandos[comandos.IndexOf(ComandosApp.ImoveisConfigurar) + 1]);
        Assert.False(ComandosApp.SoDoRelatorio(ComandosApp.ArquivoImprimir));
        Assert.NotEqual("", DicasComandos.Descricao(ComandosApp.ArquivoImprimir));
    }

    [Fact]
    public void modulo_sem_faixa_definida_e_recusado()
    {
        foreach (var m in Enum.GetValues<Modulo>().Except(ComFaixa()))
            Assert.Throws<ArgumentOutOfRangeException>(() => Faixas.Para(m));
    }

    [Fact]
    public void faixa_da_legislacao()
    {
        var f = Faixas.Para(Modulo.Legislacao);
        Assert.Equal(Modulo.Legislacao, f.Modulo);
        static (string, string, TipoComando)[] Linhas(AbaFaixa a) => a.Comandos.Select(c => (c.Id, c.Rotulo, c.Tipo)).ToArray();

        Assert.Equal(new[]
        {
            ("legislacao.gerenciar", "Gerenciar anexos", TipoComando.Botao),
        }, Linhas(f.Abas.Single(a => a.Nome == "Arquivo")));
        var inicio = f.Abas[0];
        Assert.Equal(new[]
        {
            ("legislacao.copiar", "Copiar", TipoComando.Botao), ("legislacao.copiarCitacao", "Copiar citação", TipoComando.Botao),
            ("arquivo.imprimir", "Imprimir", TipoComando.Botao),
            ("legislacao.paginaAnterior", "Página anterior", TipoComando.Botao), ("legislacao.paginaProxima", "Próxima página", TipoComando.Botao),
            ("legislacao.escopo", "Pesquisar em", TipoComando.Menu),
            ("legislacao.ocorrenciaAnterior", "Ocorrência anterior", TipoComando.Botao), ("legislacao.ocorrenciaProxima", "Próxima ocorrência", TipoComando.Botao),
        }, Linhas(inicio));
        var escopo = inicio.Comandos.Single(c => c.Id == "legislacao.escopo");
        Assert.Equal(new[] { ("legislacao.escopo.lei", "Nesta lei"), ("legislacao.escopo.todas", "Em todas as leis") }, escopo.Itens!.Select(i => (i.Id, i.Rotulo)));
        Assert.Equal(new[]
        {
            ("legislacao.zoomMenos", "Diminuir", TipoComando.Botao), ("legislacao.zoomMais", "Aumentar", TipoComando.Botao),
            ("legislacao.ajustarLargura", "Ajustar largura", TipoComando.Botao), ("legislacao.paginaInteira", "Página inteira", TipoComando.Botao),
            ("legislacao.marcadores", "Marcadores", TipoComando.Alternar), ("legislacao.lista", "Lista de leis", TipoComando.Alternar),
        }, Linhas(f.Abas[2]));
        Assert.Equal(new[] { ComandosApp.AjudaAtalhos, ComandosApp.AjudaSobre }, f.Abas[3].Comandos.Select(c => c.Id));
        // Os comandos do leitor não são do relatório: valem com a Legislação à vista, sem mexer num relatório escondido.
        Assert.All(Faixas.Comandos(f).Where(c => c.Id.StartsWith("legislacao.", StringComparison.Ordinal)), c => Assert.False(ComandosApp.SoDoRelatorio(c.Id)));
    }
}
