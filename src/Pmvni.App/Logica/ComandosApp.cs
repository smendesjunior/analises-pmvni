using Pmvni.Revisao;

namespace Pmvni.App;

/// <summary>Ids dos comandos da faixa de opções (e dos atalhos). Cada tarefa seguinte acrescenta os seus.</summary>
public static partial class ComandosApp
{
    public const string ArquivoImportar = "arquivo.importar";
    public const string ArquivoAbrir = "arquivo.abrir";
    public const string ArquivoSalvar = "arquivo.salvar";
    public const string ArquivoSalvarComo = "arquivo.salvarComo";
    public const string EmitirProcessoAprovado = "relatorios.emitirProcessoAprovado";
    public const string ProjetosAprovados = "relatorios.projetosAprovados";
    public const string ArquivoExportarPdf = "arquivo.exportarPdf";
    public const string ArquivoFechar = "arquivo.fechar";
    /// <summary>Fecha o relatório sem gravar as alterações feitas desde a última gravação (2026-12-11), depois de confirmar.</summary>
    public const string ArquivoDescartar = "arquivo.descartar";
    /// <summary>Imprimir (2026-11-17): a janela de impressão do Edge (impressoras do Windows e "Salvar como PDF") com o documento à
    /// vista no módulo: o PDF do relatório, a lei, o arquivo do processo, o despacho ou a página do site (<see cref="ComandosImpressao"/>).</summary>
    public const string ArquivoImprimir = "arquivo.imprimir";
    public const string ArquivoEnviarEmail = "arquivo.enviarEmail";
    /// <summary>Menu com os relatórios abertos há pouco (Tarefa 11); os itens vêm dos ajustes, na hora de abrir o menu.</summary>
    public const string ArquivoRecentes = "arquivo.recentes";

    // Página Inicial (Tarefa 9): o item selecionado.
    public const string InicioSituacao = "inicio.situacao";
    public const string InicioSituacaoAtende = "inicio.situacao.ATENDE";
    public const string InicioSituacaoNaoAtende = "inicio.situacao.NAO_ATENDE";
    public const string InicioSituacaoNaoComprovado = "inicio.situacao.NAO_COMPROVADO";
    public const string InicioSituacaoDivergencia = "inicio.situacao.DIVERGENCIA_INTERNA";
    public const string InicioSituacaoDecisaoDoAnalista = "inicio.situacao.DECISAO_DO_ANALISTA";
    public const string InicioExcluirRestaurar = "inicio.excluirRestaurar";
    /// <summary>Novo item (correções 2026-11-16): cria um item de análise logo depois do selecionado (ou no fim).</summary>
    public const string InicioNovoItem = "inicio.novoItem";
    public const string InicioEditarTexto = "inicio.editarTexto";
    public const string InicioOriginal = "inicio.original";
    public const string InicioRestaurarOriginal = "inicio.restaurarOriginal";
    public const string InicioItemAnterior = "inicio.itemAnterior";
    public const string InicioItemProximo = "inicio.itemProximo";
    public const string InicioProximoPendente = "inicio.proximoPendente";

    // Revisão (Tarefa 9).
    public const string RevisaoMarcas = "revisao.marcas";
    public const string RevisaoSomenteAlterados = "revisao.somenteAlterados";
    public const string RevisaoConferencia = "revisao.conferencia";
    public const string RevisaoComparar = "revisao.comparar";
    /// <summary>2026-11-29: refaz só a auditoria final do relatório aberto (análise com IA cuja pasta de execução ainda existe).</summary>
    public const string RevisaoReauditar = "revisao.reauditar";

    public const string ExibirMenos = "exibir.menos";
    public const string ExibirMais = "exibir.mais";
    public const string ExibirLargura = "exibir.largura";
    public const string ExibirPagina = "exibir.pagina";
    public const string ExibirPainel = "exibir.painel";
    public const string ExibirPropriedades = "exibir.propriedades";
    public const string ExibirTema = "exibir.tema";
    public const string ExibirTemaSistema = "exibir.tema.sistema";
    public const string ExibirTemaClaro = "exibir.tema.claro";
    public const string ExibirTemaEscuro = "exibir.tema.escuro";

    // Processos (Tarefa 13): ações sobre a pasta do processo escolhido. processos.ano é um menu dinâmico (os anos vêm da pasta).
    public const string ProcessosAbrirRelatorio = "processos.abrirRelatorio";
    public const string ProcessosImportarAnalise = "processos.importarAnalise";
    public const string ProcessosAbrirArquivo = "processos.abrirArquivo";
    public const string ProcessosAbrirPasta = "processos.abrirPasta";
    public const string ProcessosAtualizar = "processos.atualizar";
    /// <summary>Novo processo (2026-11-17): a pasta do processo, na faixa de Processos e de Imóveis.</summary>
    public const string ProcessosNovo = "processos.novo";

    /// <summary>Novo processo é o primário de Imóveis (e o secundário de Processos): vale fora de Processos (2026-11-28, UI-01; antes a janela
    /// o descartava em Imóveis). Os outros comandos <c>processos.*</c> só valem com a lista de processos à vista.</summary>
    public static bool ValeForaDeProcessos(string id) => id is ProcessosNovo;
    public const string ProcessosAno = "processos.ano";
    public const string ProcessosOrdenar = "processos.ordenar";
    public const string ProcessosOrdenarNumero = "processos.ordenar.numero";
    public const string ProcessosOrdenarData = "processos.ordenar.data";
    public const string ProcessosOrdenarRequerente = "processos.ordenar.requerente";

    // Despachos (Tarefa 13): só listar e abrir os que já existem (a criação é das Tarefas 15 e 16).
    public const string DespachosAbrir = "despachos.abrir";
    public const string DespachosRascunhos = "despachos.rascunhos";
    /// <summary>Abre a janela flutuante de uma exigência nova, com o editor completo (2026-12-06; só na correção em edição).</summary>
    public const string DespachosAdicionarExigencia = "despachos.adicionarExigencia";
    public const string DespachosAbrirPdf = "despachos.abrirPdf";
    public const string DespachosMostrar = "despachos.mostrar";
    public const string DespachosIrAoProcesso = "despachos.irAoProcesso";
    public const string DespachosAtualizar = "despachos.atualizar";
    public const string DespachosFiltro = "despachos.filtro";
    public const string DespachosFiltroTodos = "despachos.filtro.todos";
    public const string DespachosFiltroCorrecao = "despachos.filtro.correcao";
    public const string DespachosFiltroAprovacao = "despachos.filtro.aprovacao";
    /// <summary>Alterna entre os despachos de todos os processos e só os do processo escolhido em Processos.</summary>
    public const string DespachosDoProcesso = "despachos.doProcesso";
    public const string DespachosAgrupar = "despachos.agrupar";
    public const string DespachosAgruparProcesso = "despachos.agrupar.processo";
    public const string DespachosAgruparData = "despachos.agrupar.data";
    public const string DespachosOrdenar = "despachos.ordenar";
    public const string DespachosOrdenarRecentes = "despachos.ordenar.recentes";
    public const string DespachosOrdenarAntigos = "despachos.ordenar.antigos";

    // Novo despacho (Tarefa 16): o menu com os tipos do registro do kit (em Despachos, Processos e Relatórios) e Gerar PDF (só Despachos).
    public const string DespachosNovo = "despachos.novo";
    public const string DespachosNovoCorrecao = "despachos.novo.correcao";
    public const string DespachosNovoEntrega = "despachos.novo.entrega";
    public const string DespachosNovoDevolucao = "despachos.novo.devolucao";
    public const string DespachosNovoGenerico = "despachos.novo.generico";
    public const string DespachosNovoAprovacao = "despachos.novo.aprovacao";
    /// <summary>Correção automática (2026-11-16): monta o despacho de correção com todos os itens pendentes do relatório mais recente do
    /// processo e vai direto para a conferência.</summary>
    public const string DespachosNovoCorrecaoAutomatica = "despachos.novo.correcaoAutomatica";
    public const string DespachosGerarPdf = "despachos.gerarPdf";

    /// <summary>Os itens do Novo despacho valem em qualquer módulo que os mostra: abrem a página Novo despacho no módulo Despachos.
    /// Os outros comandos <c>despachos.*</c> só valem com a lista de despachos à vista.</summary>
    public static bool ValeForaDeDespachos(string id) => id is DespachosNovoEntrega or DespachosNovoDevolucao or DespachosNovoGenerico or DespachosNovoCorrecao or DespachosNovoAprovacao or DespachosNovoCorrecaoAutomatica;

    /// <summary>O item "Correção automática" do menu Novo despacho.</summary>
    public static bool EhCorrecaoAutomatica(string id) => id == DespachosNovoCorrecaoAutomatica;

    /// <summary>O tipo do item <c>despachos.novo.*</c>; null para os outros ids.</summary>
    public static TipoDespacho? TipoDoNovoDespacho(string id) => id switch
    {
        DespachosNovoCorrecao or DespachosNovoCorrecaoAutomatica => TipoDespacho.Correcao,
        DespachosNovoEntrega => TipoDespacho.Entrega,
        DespachosNovoDevolucao => TipoDespacho.Devolucao,
        DespachosNovoGenerico => TipoDespacho.Generico,
        DespachosNovoAprovacao => TipoDespacho.Aprovacao,
        _ => null,
    };

    /// <summary>Novo relatório pelos agentes locais (Tarefa 20; desenho §12.2): abre a página Novo relatório no módulo Relatórios, de qualquer módulo que o mostra.</summary>
    public const string RelatoriosNovo = "relatorios.novo";

    /// <summary>2026-12-06: Comparar projetos (só IA): compara dois projetos e monta o relatório comparativo (MainWindow.Comparativo.cs).</summary>
    public const string RelatoriosComparar = "relatorios.comparar";

    // Legislação (Tarefa 18; desenho §11.5): o leitor dos PDFs anexados.
    public const string LegislacaoConsultar = "legislacao.consultar";
    public const string LegislacaoAnexar = "legislacao.anexar";
    public const string LegislacaoGerenciar = "legislacao.gerenciar";
    public const string LegislacaoCopiar = "legislacao.copiar";
    public const string LegislacaoCopiarCitacao = "legislacao.copiarCitacao";
    public const string LegislacaoPaginaAnterior = "legislacao.paginaAnterior";
    public const string LegislacaoPaginaProxima = "legislacao.paginaProxima";
    /// <summary>Menu "Pesquisar em": "Nesta lei" ou "Em todas as leis" (o alvo da caixa de pesquisa da barra de título).</summary>
    public const string LegislacaoEscopo = "legislacao.escopo";
    public const string LegislacaoEscopoLei = "legislacao.escopo.lei";
    public const string LegislacaoEscopoTodas = "legislacao.escopo.todas";
    public const string LegislacaoOcorrenciaAnterior = "legislacao.ocorrenciaAnterior";
    public const string LegislacaoOcorrenciaProxima = "legislacao.ocorrenciaProxima";
    public const string LegislacaoZoomMenos = "legislacao.zoomMenos";
    public const string LegislacaoZoomMais = "legislacao.zoomMais";
    public const string LegislacaoAjustarLargura = "legislacao.ajustarLargura";
    public const string LegislacaoPaginaInteira = "legislacao.paginaInteira";
    public const string LegislacaoMarcadores = "legislacao.marcadores";
    public const string LegislacaoLista = "legislacao.lista";

    // Figuras (Etapa 4): editor de marcações das figuras e recorte de prancha.
    public const string FigurasEditar = "figuras.editar";
    public const string FigurasInserirRegiao = "figuras.inserirRegiao";
    public const string FigurasExcluir = "figuras.excluir";
    /// <summary>Figuras ▾ da Página Inicial (correções 2026-11-16): menu dinâmico com as figuras do relatório; a escolhida abre no editor.</summary>
    public const string FigurasAbrirEditor = "figuras.abrirEditor";

    public const string AjudaAtalhos = "ajuda.atalhos";
    public const string AjudaSobre = "ajuda.sobre";

    // Fora da faixa (Tarefa 9): Desfazer/Refazer da barra de título, F6 e a pesquisa (Ctrl+F foca a caixa da barra de título).
    public const string EditarDesfazer = "editar.desfazer";
    public const string EditarRefazer = "editar.refazer";
    public const string JanelaRegioes = "janela.regioes";
    public const string PesquisaFocar = "pesquisa.focar";

    // Trilho pelo teclado (auditoria da interface, M2): Ctrl+1 … Ctrl+5 levam ao módulo, de qualquer lugar (página e leitor inclusive).
    public const string ModuloRelatorios = "modulo.relatorios";
    public const string ModuloDespachos = "modulo.despachos";
    public const string ModuloProcessos = "modulo.processos";
    public const string ModuloLegislacao = "modulo.legislacao";
    public const string ModuloAjustes = "modulo.ajustes";
    public const string ModuloEssencial = "modulo.essencial";
    public const string ModuloGpi = "modulo.gpi";
    public const string ModuloAlfresco = "modulo.alfresco";
    public const string ModuloGemini = "modulo.gemini";
    public const string ProcessosAnalisarPdf = "processos.analisarPdf";
    public const string ModuloPdf = "modulo.pdf";
    public const string ModuloCad = "modulo.cad";
    public const string CadAbrir = "cad.abrir";
    public const string CadSalvar = "cad.salvarCopia";
    public const string CadCotas = "cad.cotas";
    public const string CadCadeia = "cad.cadeia";
    public const string CadEscala = "cad.escala";
    public const string CadUnidades = "cad.unidades";
    public const string CadAreas = "cad.areas";
    public const string CadRecuos = "cad.recuos";
    public const string CadIndices = "cad.indices";
    public const string CadRampas = "cad.rampas";
    public const string CadLarguras = "cad.larguras";
    public const string CadNiveis = "cad.niveis";
    public const string CadQgis = "cad.qgis";
    public const string CadRevisoes = "cad.revisoes";
    public const string CadQualidade = "cad.qualidade";
    // 2026-12-11: a faixa do app é a única barra do CAD; os comandos que ficavam na barra HTML da página vieram para cá.
    public const string CadNovo = "cad.novo";
    public const string CadFechar = "cad.fechar";
    public const string CadEditarTexto = "cad.editarTexto";
    public const string CadMoverEntidade = "cad.moverEntidade";
    public const string CadLimparSelecao = "cad.limparSelecao";
    public const string CadTerra = "cad.terra";
    public const string CadLinha = "cad.linha";
    public const string CadPolilinha = "cad.polilinha";
    public const string CadPoligono = "cad.poligono";
    public const string CadCotaAlinhada = "cad.cotaAlinhada";
    public const string CadCotaLinear = "cad.cotaLinear";
    public const string CadTexto = "cad.texto";
    public const string CadLayout = "cad.layout";
    public const string CadVerRevisao = "cad.verRevisao";
    public const string CadMoverVista = "cad.moverVista";
    public const string CadAproximar = "cad.aproximar";
    public const string CadAfastar = "cad.afastar";
    public const string CadEnquadrar = "cad.enquadrar";
    // 2026-12-11: CAD › Editar (Recursos\cad-edicao.js, Cad\EdicaoCad.cs): histórico, excluir, copiar, girar, Encaixe e Ortogonal.
    public const string CadEditarDesfazer = "cad.editar.desfazer";
    public const string CadEditarRefazer = "cad.editar.refazer";
    public const string CadEditarExcluir = "cad.editar.excluir";
    public const string CadEditarCopiar = "cad.editar.copiar";
    public const string CadEditarGirar = "cad.editar.girar";
    public const string CadEditarEncaixe = "cad.editar.encaixe";
    public const string CadEditarOrtogonal = "cad.editar.ortogonal";
    // 2026-12-11: CAD › Exibir (Recursos\cad-exibir.js): camadas, medições, propriedades da seleção e exportação da vista. Nenhum altera o desenho.
    public const string CadExibirCamadas = "cad.exibir.camadas";
    public const string CadExibirMedirDistancia = "cad.exibir.medirDistancia";
    public const string CadExibirMedirArea = "cad.exibir.medirArea";
    public const string CadPropriedades = "cad.propriedades";
    public const string CadExibirExportar = "cad.exibir.exportar";
    public const string CadExibirExportarVistaPng = "cad.exibir.exportar.vistaPng";
    public const string CadExibirExportarVistaPdf = "cad.exibir.exportar.vistaPdf";
    public const string CadExibirExportarLayoutPng = "cad.exibir.exportar.layoutPng";
    public const string CadExibirExportarLayoutPdf = "cad.exibir.exportar.layoutPdf";
    public const string CadExibirCopiarVista = "cad.exibir.exportar.copiarVista";
    // 2026-12-11: CAD › IA › conferência automática (Recursos\cad-ia-conferencia.js e MainWindow.CadIaConferencia.cs). Nada vai à IA sem o clique.
    public const string CadIaConferirPrancha = "cad.ia.conferirPrancha";
    public const string CadIaReconhecer = "cad.ia.reconhecer";
    public const string CadIaCarimbo = "cad.ia.carimbo";
    public const string CadIaZona = "cad.ia.zona";
    // 2026-12-11: CAD › IA › assistente (Recursos\cad-ia-assistente.js e MainWindow.CadIaAssistente.cs). Nada vai à IA sem o clique.
    public const string CadIaPerguntar = "cad.ia.perguntar";
    public const string CadIaComando = "cad.ia.comando";
    public const string CadIaResumoRevisoes = "cad.ia.resumoRevisoes";
    public const string CadIaEnviarRelatorio = "cad.ia.enviarRelatorio";
    public const string CadIaEnviarDespacho = "cad.ia.enviarDespacho";
    public const string ModuloImoveis = "modulo.imoveis";
    public const string ImoveisConfigurar = "imoveis.configurar";
    public const string ImoveisRecarregar = "imoveis.recarregar";
    public const string ImoveisVoltar = "imoveis.voltar";
    public const string ImoveisSalvarPdf = "imoveis.salvarpdf";
    public const string ImoveisDemarcar = "imoveis.demarcar";
    public const string ImoveisImprimir = "imoveis.imprimir";
    public const string ModuloAcompanhamento = "modulo.acompanhamento";
    // 2026-12-02: Consulta de alvarás.
    public const string ModuloCorreio = "modulo.correio";
    // 2026-12-11: Novo e-mail, Atualizar e Pesquisar saíram do cabeçalho da página e ficam só na faixa (uma barra só).
    public const string CorreioNovo = "correio.compose";
    public const string CorreioAtualizar = "correio.refresh";
    public const string CorreioPesquisar = "correio.search";
    public const string CorreioResponder = "correio.reply";
    public const string CorreioEncaminhar = "correio.forward";
    public const string CorreioArquivar = "correio.archive";
    public const string CorreioExcluir = "correio.delete";
    public const string CorreioEmail = "correio.email";
    public const string CorreioPessoas = "correio.pessoas";
    public const string CorreioCalendario = "correio.calendario";
    public const string CorreioTarefas = "correio.tarefas";
    public const string CorreioConversa = "correio.conversa";
    public const string CorreioAjustes = "correio.ajustes";
    public const string ModuloAlvaras = "modulo.alvaras";
    public const string AlvarasRecarregar = "alvaras.recarregar";
    public const string AlvarasAbrirExcel = "alvaras.abrir-excel";
    public const string AcompanhamentoNovo = "acompanhamento.novo";
    public const string AcompanhamentoEditar = "acompanhamento.editar";
    public const string AcompanhamentoExcluir = "acompanhamento.excluir";
    public const string AcompanhamentoRecarregar = "acompanhamento.recarregar";
    public const string AcompanhamentoAbrirExcel = "acompanhamento.abrirexcel";
    public const string AcompanhamentoPlanilha = "acompanhamento.planilha";
    public const string AcompanhamentoImportar = "acompanhamento.importar";
    public const string AcompanhamentoDetectar = "acompanhamento.detectar";
    public const string AcompanhamentoConfigurar = "acompanhamento.configurar";
    public const string SiteVoltar = "site.voltar";
    public const string SiteAvancar = "site.avancar";
    public const string SiteAtualizar = "site.atualizar";
    public const string SiteInicio = "site.inicio";
    public const string SiteNavegador = "site.navegador";
    // 2026-12-11: WhatsApp Web (navegador próprio, com extensões do Chrome).
    public const string ModuloWhatsApp = "modulo.whatsapp";
    public const string WhatsAppVoltar = "whatsapp.voltar";
    public const string WhatsAppAvancar = "whatsapp.avancar";
    public const string WhatsAppAtualizar = "whatsapp.atualizar";
    public const string WhatsAppInicio = "whatsapp.inicio";
    public const string WhatsAppNavegador = "whatsapp.navegador";
    public const string WhatsAppExtensaoAdicionar = "whatsapp.extensaoAdicionar";
    public const string WhatsAppExtensaoImportar = "whatsapp.extensaoImportar";
    public const string WhatsAppExtensoes = "whatsapp.extensoes";

    /// <summary>Comandos que mexem no relatório aberto ou na tela dele (Página Inicial, Revisão, desfazer, zoom, painel). Fora do módulo
    /// Relatórios não valem: um Delete ou Ctrl+Z com a lista de processos à vista não pode alterar um relatório que ficou escondido.
    /// Os comandos de arquivo têm escopo próprio em SoNoModuloRelatorios.</summary>
    public static bool SoDoRelatorio(string id) =>
        id.StartsWith("inicio.", StringComparison.Ordinal) || id.StartsWith("revisao.", StringComparison.Ordinal)
        || id.StartsWith("editar.", StringComparison.Ordinal) || id.StartsWith("figuras.", StringComparison.Ordinal)
        || id is ExibirMenos or ExibirMais or ExibirLargura or ExibirPagina or ExibirPainel or ExibirPropriedades or JanelaRegioes;

    /// <summary>Ações das folhas e do arquivo RPMVNI. Imprimir trata o documento do módulo visível.</summary>
    public static bool SoNoModuloRelatorios(string id) => SoDoRelatorio(id) || id is
        ArquivoImportar or ArquivoAbrir or ArquivoRecentes or ArquivoSalvar or ArquivoSalvarComo
        or ArquivoExportarPdf or ArquivoDescartar or ArquivoFechar;

    /// <summary>O formulário e o monitor de análise substituem as folhas, mesmo que haja um arquivo em memória.</summary>
    internal static bool NaTelaDasFolhas(Modulo modulo, bool novoRelatorioAberto) =>
        modulo == Modulo.Relatorios && !novoRelatorioAberto;

    /// <summary>Atuam sobre o relatório já aberto. Abrir e importar outro relatório levam às folhas por conta própria.</summary>
    internal static bool RequerFolhasVisiveis(string id) => SoDoRelatorio(id) || id is
        ArquivoSalvar or ArquivoSalvarComo or ArquivoExportarPdf or ArquivoDescartar or ArquivoFechar;

    const string PrefixoSituacao = InicioSituacao + ".";
    const string PrefixoTema = ExibirTema + ".";

    /// <summary>O tema (<c>sistema</c>, <c>claro</c>, <c>escuro</c>: o valor de <see cref="Ajustes.Tema"/>) do id <c>exibir.tema.*</c>; null para os outros ids.</summary>
    public static string? TemaDoComando(string id) =>
        id.StartsWith(PrefixoTema, StringComparison.Ordinal) && id.Length > PrefixoTema.Length ? id[PrefixoTema.Length..] : null;

    /// <summary>O id do item "Situação ▸ <paramref name="codigo"/>" (código do kit: ATENDE, NAO_ATENDE…).</summary>
    public static string ComandoDaSituacao(string codigo) => PrefixoSituacao + codigo;

    /// <summary>O código da situação de um id <c>inicio.situacao.CODIGO</c>; null para os outros ids.</summary>
    public static string? SituacaoDoComando(string id) =>
        id.StartsWith(PrefixoSituacao, StringComparison.Ordinal) && id.Length > PrefixoSituacao.Length ? id[PrefixoSituacao.Length..] : null;
}
