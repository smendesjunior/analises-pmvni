using Pmvni.Composicao.Kit;

namespace Pmvni.App;

/// <summary>Botão comum, botão que alterna (ligado/desligado) ou menu (com <see cref="ComandoFaixa.Itens"/>).</summary>
public enum TipoComando { Botao, Alternar, Menu }

/// <summary>Um comando da faixa: id (de <see cref="ComandosApp"/>), rótulo, ícone Segoe Fluent (<see cref="Glifos"/>), tipo, itens de um
/// menu e, quando o rótulo é encurtado para caber na faixa, o texto completo (<see cref="Descricao"/>: dica e nome acessível). O atalho de
/// teclado não fica aqui: vem de <see cref="Atalhos.Mapa"/> (um mapa só para a faixa, a janela e a página).</summary>
public sealed record ComandoFaixa(string Id, string Rotulo, string Glifo, TipoComando Tipo = TipoComando.Botao,
    IReadOnlyList<ComandoFaixa>? Itens = null, string? Descricao = null, string? Grupo = null)
{
    /// <summary>O texto completo do comando: a descrição, se houver, senão o rótulo.</summary>
    public string TextoCompleto => Descricao ?? Rotulo;
}

/// <summary>Uma aba da faixa (Arquivo, Exibir, Ajuda…) com os seus comandos, na ordem em que aparecem.</summary>
public sealed record AbaFaixa(string Nome, IReadOnlyList<ComandoFaixa> Comandos);

/// <summary>A faixa inteira de um módulo: abas, a que abre por padrão (índice em <see cref="Abas"/>) e o botão primário, à
/// esquerda dos comandos e visível em todas as abas do módulo (como "Novo email"); null = sem primário (Ajustes). O primário é verde
/// (<see cref="DestaquePrimario"/>) quando é a ação que cria o trabalho do módulo; senão fica no lugar dele com o visual comum
/// (Imóveis: o trabalho é a pesquisa, e o verde dela fica na página).</summary>
public sealed record DefinicaoFaixa(Modulo Modulo, IReadOnlyList<AbaFaixa> Abas, int AbaPadrao = 0, ComandoFaixa? Primario = null, ComandoFaixa? Secundario = null,
    bool DestaquePrimario = true);

/// <summary>Faixa de opções por dados: cada módulo tem a sua definição, com Página Inicial primeiro e Ajuda por último.</summary>
public static class Faixas
{
    internal const string NomePaginaInicial = "Página Inicial";

    /// <summary>As situações de item do kit (<see cref="Situacoes.SitItem"/>) na ordem do menu Situação.</summary>
    public static IReadOnlyList<string> OrdemSituacoes { get; } = ["ATENDE", "NAO_ATENDE", "NAO_COMPROVADO", "DIVERGENCIA_INTERNA", "DECISAO_DO_ANALISTA"];

    /// <summary>Módulos que já funcionam, na ordem do trilho (Ajustes, se presente, embaixo).</summary>
    public static IReadOnlyList<Modulo> Disponiveis { get; } = [Modulo.Correio, Modulo.Relatorios, Modulo.Despachos, Modulo.Processos, Modulo.Acompanhamento, Modulo.Legislacao, Modulo.Alvaras, Modulo.Imoveis, Modulo.Cad, Modulo.Essencial, Modulo.Gpi, Modulo.Alfresco, Modulo.Ajustes];

    /// <summary>Menu de recentes: <see cref="ComandoFaixa.Itens"/> vazio de propósito; a faixa pede os itens a quem a monta
    /// (<see cref="FaixaDeOpcoes.ItensDinamicos"/>) cada vez que o menu abre, porque eles vêm dos ajustes e dos arquivos que ainda existem.</summary>
    static readonly ComandoFaixa RecentesMenu = new(ComandosApp.ArquivoRecentes, "Recentes", Glifos.Recentes, TipoComando.Menu, []);

    /// <summary>Novo despacho ▾ (desenho §10.2): os papéis de despacho do registro do kit, na ordem Correção, Aprovação. É o primário de
    /// Despachos e fica na Página Inicial de Processos e de Relatórios; um tipo cujo modelo falta fica desabilitado com o motivo na dica.</summary>
    static readonly ComandoFaixa NovoDespacho = new(ComandosApp.DespachosNovo, "Novo despacho", Glifos.Editar, TipoComando.Menu,
    [
        new(ComandosApp.DespachosNovoCorrecao, "Correção", ""),
        new(ComandosApp.DespachosNovoCorrecaoAutomatica, "Correção automática (itens pendentes do relatório)", ""),
        new(ComandosApp.DespachosNovoAprovacao, "Aprovação", ""),
        new(ComandosApp.DespachosNovoEntrega, "Retirada de processos/projetos", ""),
        new(ComandosApp.DespachosNovoDevolucao, "Devolução de processos/projetos", ""),
        new(ComandosApp.DespachosNovoGenerico, "Uso geral", ""),
    ]);

    /// <summary>Novo relatório (desenho §12.2): primário de Relatórios e de Processos; em Relatórios também o primeiro de Arquivo.</summary>
    static readonly ComandoFaixa NovoRelatorio = new(ComandosApp.RelatoriosNovo, "Novo relatório", Glifos.Adicionar);

    /// <summary>Novo processo (2026-11-17, pedido do usuário): secundário de Processos e primário de Imóveis.</summary>
    static readonly ComandoFaixa NovoProcesso = new(ComandosApp.ProcessosNovo, "Novo processo", Glifos.Adicionar);

    /// <summary>Imprimir (2026-11-17): em todo módulo que mostra um documento, ao lado da exportação ou da abertura do arquivo. Abre a
    /// impressão do Edge (impressoras do Windows e "Salvar como PDF"); o que se imprime em cada módulo está em <see cref="ComandosImpressao"/>.</summary>
    static readonly ComandoFaixa Imprimir = new(ComandosApp.ArquivoImprimir, "Imprimir", Glifos.Imprimir, Descricao: "Imprimir ou salvar como PDF");

    /// <summary>Anexar PDFs… (desenho §11.1): o primário da Legislação.</summary>
    static readonly ComandoFaixa AnexarLeis = new(ComandosApp.LegislacaoAnexar, "Anexar PDFs…", Glifos.Anexar);

    static readonly AbaFaixa Ajuda = new("Ajuda",
    [
        new(ComandosApp.AjudaAtalhos, "Atalhos de teclado", Glifos.Atalhos),
        new(ComandosApp.AjudaSobre, "Sobre", Glifos.Sobre),
    ]);

    /// <summary>A aba Arquivo compartilhada: importar, abrir e recentes levam ao módulo Relatórios.</summary>
    static readonly AbaFaixa ArquivoDeModulo = new("Arquivo",
    [
        new(ComandosApp.ArquivoImportar, "Importar análise da IA…", Glifos.Importar),
        new(ComandosApp.ArquivoAbrir, "Abrir", Glifos.Abrir),
        RecentesMenu,
    ]);

    /// <summary>Figuras (Etapa 4): o editor de marcações da figura selecionada e o recorte de uma região das pranchas do projeto.</summary>
    static readonly AbaFaixa FigurasDoRelatorio = new("Figuras",
    [
        new(ComandosApp.FigurasInserirRegiao, "Inserir região da prancha", Glifos.Recortar, Descricao: "Inserir no relatório uma região de uma prancha do projeto (PDF)"),
        new(ComandosApp.FigurasEditar, "Editar figura", Glifos.Editar, Descricao: "Editar as marcações da figura selecionada (setas, regiões, textos)"),
        new(ComandosApp.FigurasExcluir, "Excluir figura", Glifos.Excluir, Descricao: "Tirar do relatório a figura selecionada"),
    ]);

    static readonly DefinicaoFaixa Relatorios = new(Modulo.Relatorios,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.InicioSituacao, "Situação", Glifos.Situacao, TipoComando.Menu, OrdemSituacoes
                .Select(c => new ComandoFaixa(ComandosApp.ComandoDaSituacao(c), Situacoes.Sit[c].Texto, Glifos.SituacaoItem)).ToList()),
            new(ComandosApp.InicioNovoItem, "Adicionar item", Glifos.NovoItem),
            new(ComandosApp.InicioExcluirRestaurar, "Excluir item", Glifos.Excluir),
            new(ComandosApp.InicioEditarTexto, "Editar texto", Glifos.Editar),
            new(ComandosApp.InicioOriginal, "Original", Glifos.Original, TipoComando.Alternar),
            // 2026-11-28 (UI-14): "Restaurar original", com o ícone de desfazer, não se confunde com o "Restaurar item" do Excluir item.
            new(ComandosApp.InicioRestaurarOriginal, "Restaurar original", Glifos.Desfazer, Descricao: "Restaurar o original"),
            new(ComandosApp.InicioItemAnterior, "Item anterior", Glifos.Anterior),
            new(ComandosApp.InicioItemProximo, "Próximo item", Glifos.Proximo),
            new(ComandosApp.InicioProximoPendente, "Próximo pendente", Glifos.Pendente),
            // Menu dinâmico: as figuras do relatório (a janela as informa cada vez que o menu abre), como Recentes.
            new(ComandosApp.FigurasAbrirEditor, "Figuras", Glifos.Figuras, TipoComando.Menu, [], Descricao: "Abrir uma figura no editor de figuras"),
            NovoDespacho,
        ]),
        new("Arquivo",
        [
            new(ComandosApp.ArquivoImportar, "Importar análise da IA…", Glifos.Importar),
            RecentesMenu,
            new(ComandosApp.ArquivoSalvar, "Salvar", Glifos.Salvar),
            new(ComandosApp.ArquivoSalvarComo, "Salvar como", Glifos.SalvarComo),
            new(ComandosApp.ArquivoExportarPdf, "Exportar PDF", Glifos.Exportar),
            Imprimir,
            new(ComandosApp.ArquivoDescartar, "Descartar rascunho", Glifos.Desfazer, Descricao: "Descartar o rascunho (fechar sem gravar)"),
            new(ComandosApp.ArquivoFechar, "Fechar", Glifos.Fechar),
        ]),
        new("Revisão",
        [
            new(ComandosApp.RevisaoMarcas, "Marcas de revisão", Glifos.MarcasRevisao, TipoComando.Alternar),
            new(ComandosApp.RevisaoSomenteAlterados, "Somente alterados", Glifos.Alterados, TipoComando.Alternar),
            new(ComandosApp.RevisaoConferencia, "Conferência", Glifos.Conferir),
            new(ComandosApp.RevisaoComparar, "Comparar", Glifos.Original, Descricao: "Comparar com o original"),
            new(ComandosApp.RevisaoReauditar, "Reauditar", Glifos.Reauditar, Descricao: "Refazer a auditoria final com a IA"),
        ]),
        FigurasDoRelatorio,
        new("Exibir",
        [
            new(ComandosApp.ExibirMenos, "Diminuir", Glifos.Diminuir),
            new(ComandosApp.ExibirMais, "Aumentar", Glifos.Aumentar),
            new(ComandosApp.ExibirLargura, "Ajustar largura", Glifos.Ajustar),
            new(ComandosApp.ExibirPagina, "Página inteira", Glifos.PaginaInteira),
            new(ComandosApp.ExibirPainel, "Painel lateral", Glifos.Painel, TipoComando.Alternar),
            new(ComandosApp.ExibirPropriedades, "Janela do grupo", Glifos.Propriedades, TipoComando.Alternar),
            new(ComandosApp.ExibirTema, "Tema", Glifos.Tema, TipoComando.Menu,
            [
                new(ComandosApp.ExibirTemaSistema, TextosTema.Sistema, ""),
                new(ComandosApp.ExibirTemaClaro, TextosTema.Claro, ""),
                new(ComandosApp.ExibirTemaEscuro, TextosTema.Escuro, ""),
            ]),
        ]),
        Ajuda,
    ], Primario: NovoRelatorio, Secundario: new(ComandosApp.ArquivoAbrir, "Abrir", Glifos.Abrir));

    /// <summary>Despachos só cria (a lista dos despachos feitos fica oculta; eles se consultam em Processos). Auditoria 2026-11-28 (UI-02):
    /// saíram da faixa os comandos que dependiam dessa lista (Abrir PDF, Gerar PDF, Mostrar no Explorador, Ir ao processo, Atualizar lista,
    /// Tipo, Só do processo e a aba Exibir com Agrupar e Ordenar), que ficavam inalcançáveis ou não mudavam nada à vista.</summary>
    static readonly DefinicaoFaixa Despachos = new(Modulo.Despachos,
    [
        new(NomePaginaInicial,
        [
            // 2026-12-06: a exigência nova se escreve na janela flutuante, com o editor completo (saiu da barra lateral).
            new(ComandosApp.DespachosAdicionarExigencia, "Adicionar exigência", Glifos.NovoItem),
            new(ComandosApp.DespachosAbrir, "Abrir", Glifos.Abrir),
            Imprimir,
        ]),
        ArquivoDeModulo,
        Ajuda,
    ], Primario: NovoDespacho);

    static readonly DefinicaoFaixa Processos = new(Modulo.Processos,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.ProcessosAbrirRelatorio, "Abrir relatório", Glifos.Abrir),
            // 2026-11-28 (UI-24): "do processo" separa este (a análise gravada na pasta do processo) do "Importar análise da IA…" de Arquivo.
            new(ComandosApp.ProcessosImportarAnalise, "Importar análise do processo", Glifos.ImportarAnalise),
            NovoDespacho,
            new(ComandosApp.ProcessosAbrirArquivo, "Abrir arquivo", Glifos.Abrir),
            Imprimir,
            new(ComandosApp.ProcessosAbrirPasta, "Abrir pasta", Glifos.Explorador, Descricao: "Abrir a pasta no Explorador"),
            new(ComandosApp.ProcessosAtualizar, "Atualizar", Glifos.Atualizar),
            // Menu dinâmico: os anos vêm da pasta de processos (a janela os informa cada vez que o menu abre), como Recentes.
            new(ComandosApp.ProcessosAno, "Ano", Glifos.Ano, TipoComando.Menu, []),
        ]),
        ArquivoDeModulo,
        new("Exibir",
        [
            new(ComandosApp.ProcessosOrdenar, "Ordenar", Glifos.Ordenar, TipoComando.Menu,
            [
                new(ComandosApp.ProcessosOrdenarNumero, "Número", ""),
                new(ComandosApp.ProcessosOrdenarData, "Data", ""),
                new(ComandosApp.ProcessosOrdenarRequerente, "Requerente", ""),
            ]),
        ]),
        Ajuda,
    ], Primario: NovoRelatorio, Secundario: NovoProcesso);

    /// <summary>Legislação (desenho §11.5): o leitor dos PDFs anexados. Comandos que dependem de uma lei aberta, de seleção ou de
    /// marcadores ficam desabilitados sem eles (<see cref="ComandosLegislacao.Habilitados"/>).</summary>
    static readonly DefinicaoFaixa Legislacao = new(Modulo.Legislacao,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.LegislacaoCopiar, "Copiar", Glifos.Copiar),
            new(ComandosApp.LegislacaoCopiarCitacao, "Copiar citação", Glifos.Citacao),
            Imprimir,
            new(ComandosApp.LegislacaoPaginaAnterior, "Página anterior", Glifos.Anterior),
            new(ComandosApp.LegislacaoPaginaProxima, "Próxima página", Glifos.Proximo),
            new(ComandosApp.LegislacaoEscopo, "Pesquisar em", Glifos.Pesquisar, TipoComando.Menu,
            [
                new(ComandosApp.LegislacaoEscopoLei, "Nesta lei", ""),
                new(ComandosApp.LegislacaoEscopoTodas, "Em todas as leis", ""),
            ]),
            new(ComandosApp.LegislacaoOcorrenciaAnterior, "Ocorrência anterior", Glifos.Ocorrencia),
            new(ComandosApp.LegislacaoOcorrenciaProxima, "Próxima ocorrência", Glifos.OcorrenciaProxima),
        ]),
        new("Arquivo",
        [
            new(ComandosApp.LegislacaoGerenciar, "Gerenciar anexos", Glifos.Gerenciar),
            new(ComandosApp.ArquivoImportar, "Importar análise da IA…", Glifos.Importar),
            new(ComandosApp.ArquivoAbrir, "Abrir", Glifos.Abrir),
            RecentesMenu,
        ]),
        new("Exibir",
        [
            new(ComandosApp.LegislacaoZoomMenos, "Diminuir", Glifos.Diminuir),
            new(ComandosApp.LegislacaoZoomMais, "Aumentar", Glifos.Aumentar),
            new(ComandosApp.LegislacaoAjustarLargura, "Ajustar largura", Glifos.Ajustar),
            new(ComandosApp.LegislacaoPaginaInteira, "Página inteira", Glifos.PaginaInteira),
            new(ComandosApp.LegislacaoMarcadores, "Marcadores", Glifos.Marcadores, TipoComando.Alternar),
            new(ComandosApp.LegislacaoLista, "Lista de leis", Glifos.Lista, TipoComando.Alternar),
        ]),
        Ajuda,
    ], Primario: AnexarLeis, Secundario: new(ComandosApp.LegislacaoConsultar, "Consultar outras leis", Glifos.Pesquisar));

    /// <summary>Os sistemas da Prefeitura (2026-11-16): a navegação básica do navegador embutido.</summary>
    static readonly AbaFaixa NavegacaoDoSite = new(NomePaginaInicial,
    [
        new(ComandosApp.SiteVoltar, "Voltar", Glifos.Voltar),
        new(ComandosApp.SiteAvancar, "Avançar", Glifos.Avancar),
        new(ComandosApp.SiteAtualizar, "Atualizar", Glifos.Atualizar),
        new(ComandosApp.SiteInicio, "Página inicial", Glifos.Inicio),
        new(ComandosApp.SiteNavegador, "Abrir no navegador", Glifos.AbrirEmOutraJanela),
        Imprimir,
    ]);

    static DefinicaoFaixa Site(Modulo m) => new(m, [NavegacaoDoSite, ArquivoDeModulo, Ajuda]);
    static readonly DefinicaoFaixa SiteEssencial = Site(Modulo.Essencial);
    static readonly DefinicaoFaixa SiteGpi = Site(Modulo.Gpi);
    static readonly DefinicaoFaixa SiteAlfresco = Site(Modulo.Alfresco);

    /// <summary>Imóveis (2026-11-16): com um relatório aberto, voltar, PDF e imprimir; sempre, a releitura e a pasta QGIS.</summary>
    static readonly DefinicaoFaixa Imoveis = new(Modulo.Imoveis,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.ImoveisVoltar, "Voltar à pesquisa", Glifos.Voltar),
            new(ComandosApp.ImoveisSalvarPdf, "Salvar PDF…", Glifos.Exportar),
            new(ComandosApp.ImoveisImprimir, "Imprimir", Glifos.Imprimir),
            new(ComandosApp.ImoveisRecarregar, "Ler a base de novo", Glifos.Atualizar),
            new(ComandosApp.ImoveisConfigurar, "Pasta QGIS", Glifos.Pasta),
            new(ComandosApp.ImoveisDemarcar, "Demarcar terreno e gerar relatório", Glifos.Mapa),
        ]),
        ArquivoDeModulo,
        Ajuda,
    ], Primario: NovoProcesso, DestaquePrimario: false);

    /// <summary>Acompanhamento de processos (2026-11-17): a planilha de tramitação. O primário acrescenta uma linha na planilha; "na planilha"
    /// (2026-11-28, UI-13) o separa do Novo processo de Processos e Imóveis, que cria a pasta.</summary>
    static readonly DefinicaoFaixa Acompanhamento = new(Modulo.Acompanhamento,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.AcompanhamentoEditar, "Editar processo…", Glifos.Editar),
            new(ComandosApp.AcompanhamentoExcluir, "Excluir processo", Glifos.Excluir),
            new(ComandosApp.AcompanhamentoDetectar, "Detectar local e autor", Glifos.Conferir),
            new(ComandosApp.AcompanhamentoRecarregar, "Ler a planilha de novo", Glifos.Atualizar),
            new(ComandosApp.AcompanhamentoAbrirExcel, "Abrir no Excel", Glifos.AbrirEmOutraJanela),
            new(ComandosApp.AcompanhamentoImportar, "Escolher planilha…", Glifos.Importar),
            new(ComandosApp.AcompanhamentoConfigurar, "Local da planilha", Glifos.Pasta),
        ]),
        ArquivoDeModulo,
        Ajuda,
    ], Primario: new(ComandosApp.AcompanhamentoNovo, "Novo processo na planilha", Glifos.Adicionar));

    /// <summary>Consulta de alvarás (2026-12-02): a lista do cadastro, só para consulta (nada é gravado na planilha).</summary>
    static readonly DefinicaoFaixa Alvaras = new(Modulo.Alvaras,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.AlvarasRecarregar, "Ler a lista de novo", Glifos.Atualizar),
            new(ComandosApp.AlvarasAbrirExcel, "Abrir no Excel", Glifos.AbrirEmOutraJanela),
        ]),
        ArquivoDeModulo,
        Ajuda,
    ]);

    /// <summary>Os controles de Página Inicial dos Ajustes estão no corpo da página.</summary>
    static readonly DefinicaoFaixa Ajustes = new(Modulo.Ajustes,
    [
        new(NomePaginaInicial, []),
        Ajuda,
    ]);

    /// <summary>A faixa do módulo. Módulo cuja tarefa ainda não chegou: <see cref="ArgumentOutOfRangeException"/>.</summary>
    public static DefinicaoFaixa Para(Modulo m) => m switch
    {
        Modulo.Relatorios => Relatorios,
        Modulo.Despachos => Despachos,
        Modulo.Processos => Processos,
        Modulo.Legislacao => Legislacao,
        Modulo.Ajustes => Ajustes,
        Modulo.Essencial => SiteEssencial,
        Modulo.Gpi => SiteGpi,
        Modulo.Alfresco => SiteAlfresco,
        Modulo.Correio => new(Modulo.Correio, [
            new(NomePaginaInicial, [
                new(ComandosApp.CorreioResponder, "Responder", Glifos.Responder),
                new(ComandosApp.CorreioEncaminhar, "Encaminhar", Glifos.Avancar),
                new(ComandosApp.CorreioArquivar, "Arquivar", Glifos.Arquivar),
                new(ComandosApp.CorreioExcluir, "Excluir", Glifos.Excluir)
            ]),
            new("Navegação", [
                new(ComandosApp.CorreioEmail, "E-mail", Glifos.Despacho),
                new(ComandosApp.CorreioPessoas, "Pessoas", Glifos.Pessoas),
                new(ComandosApp.CorreioCalendario, "Calendário", Glifos.Ano),
                new(ComandosApp.CorreioTarefas, "Tarefas", Glifos.Conferir),
                new(ComandosApp.CorreioConversa, "Conversa", Glifos.Comentario),
                new(ComandosApp.CorreioAjustes, "Ajustes", Glifos.Engrenagem)
            ]), Ajuda
        ]),
        Modulo.Cad => new(Modulo.Cad, [
            new(NomePaginaInicial, [
                new(ComandosApp.CadAbrir, "Abrir DWG", Glifos.Abrir),
                new(ComandosApp.CadSalvar, "Salvar cópia", Glifos.SalvarComo),
                new(ComandosApp.CadCotas, "Cotas", Glifos.Cotas),
                new(ComandosApp.CadCadeia, "Cotas parciais", Glifos.Calculadora),
                new(ComandosApp.CadEscala, "Escala da vista", Glifos.PaginaInteira),
                new(ComandosApp.CadUnidades, "Unidades", Glifos.Inspecionar)
            ]),
            new("Terreno e construção", [
                new(ComandosApp.CadAreas, "Áreas", Glifos.Regiao),
                new(ComandosApp.CadRecuos, "Divisas e recuos", Glifos.Cotas),
                new(ComandosApp.CadIndices, "Índices", Glifos.Calculadora),
                new(ComandosApp.CadRampas, "Rampas e escadas", Glifos.Grafico),
                new(ComandosApp.CadLarguras, "Larguras", Glifos.Cotas)
            ]),
            new("Revisão da prancha", [
                new(ComandosApp.CadNiveis, "Níveis e vistas", Glifos.CamadasMapa),
                new(ComandosApp.CadQgis, "Lote do QGIS", Glifos.Mapa),
                new(ComandosApp.CadRevisoes, "Revisões", Glifos.Comparar),
                new(ComandosApp.CadQualidade, "Qualidade", Glifos.Conferir)
            ]),
            Ajuda
        ]),
        Modulo.Imoveis => Imoveis,
        Modulo.Acompanhamento => Acompanhamento,
        Modulo.Alvaras => Alvaras,
        _ => throw new ArgumentOutOfRangeException(nameof(m), m, "Módulo ainda sem faixa de opções."),
    };

    internal static DefinicaoFaixa ParaCorreioContextual(IEnumerable<AbaFaixa> abasContextuais)
    {
        var modelo = Para(Modulo.Correio);
        var abas = abasContextuais.OrderBy(a => a.Nome switch
        {
            NomePaginaInicial => 0,
            "Arquivo" => 1,
            "Exibir" => 2,
            _ => 3,
        }).ToList();
        if (abas.FirstOrDefault()?.Nome != NomePaginaInicial) abas.Insert(0, new(NomePaginaInicial, []));
        abas.AddRange(modelo.Abas.Skip(1));
        return modelo with { Abas = abas };
    }

    /// <summary>2026-12-06: os cartões da tela inicial do módulo (Relatórios › Começar) cujo comando não está na faixa. Entram na busca de
    /// funções (Ctrl+K) como os da faixa; escolhidos, vão ao módulo e rodam o mesmo comando do cartão.</summary>
    public static IReadOnlyList<ComandoFaixa> CartoesDaTelaInicial(Modulo m) => m == Modulo.Relatorios
        ?
        [
            new(ComandosApp.RelatoriosComparar, "Comparar projetos", Glifos.Comparar),
            new(ComandosApp.EmitirProcessoAprovado, "Emitir projeto aprovado", Glifos.EmitirProcessoAprovado,
                Descricao: "Emitir processo aprovado: carimbar e assinar as pranchas aprovadas"),
        ]
        : [];

    /// <summary>Todos os comandos de uma faixa (o primário e os itens dos menus inclusive), o primário primeiro e depois na ordem das abas.</summary>
    public static IEnumerable<ComandoFaixa> Comandos(DefinicaoFaixa f) =>
        new[] { f.Primario, f.Secundario }.OfType<ComandoFaixa>().Concat(f.Abas.SelectMany(a => a.Comandos))
            .SelectMany(c => c.Itens is null ? [c] : c.Itens.Prepend(c));

    /// <summary>O índice da aba pelo nome, ou a padrão se ela não existe.</summary>
    public static int IndiceDaAba(DefinicaoFaixa f, string? nome)
    {
        for (var i = 0; i < f.Abas.Count; i++)
            if (string.Equals(f.Abas[i].Nome, nome, StringComparison.Ordinal)) return i;
        return f.AbaPadrao;
    }
}

/// <summary>Os nomes dos temas, iguais em Exibir › Tema e em Ajustes › Geral › Aparência (o termo do WinStatusBar, auditoria B4).</summary>
public static class TextosTema
{
    public const string Sistema = "Acompanhar o Windows";
    public const string Claro = "Claro";
    public const string Escuro = "Escuro";

    /// <summary>O texto do tema guardado em <see cref="Ajustes.Tema"/> (<c>sistema</c>, <c>claro</c>, <c>escuro</c>).</summary>
    public static string De(string tema) => tema switch { "claro" => Claro, "escuro" => Escuro, _ => Sistema };
}
