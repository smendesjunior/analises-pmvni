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
/// (Imóveis: o trabalho é a pesquisa, e o verde dela fica na página). Em <see cref="SomenteComandos"/>,
/// a primeira aba fornece a barra e as demais ficam no menu de mais comandos.</summary>
public sealed record DefinicaoFaixa(Modulo Modulo, IReadOnlyList<AbaFaixa> Abas, int AbaPadrao = 0, ComandoFaixa? Primario = null, ComandoFaixa? Secundario = null,
    bool DestaquePrimario = true, bool AcoesDaPagina = false, bool SomenteComandos = false);

/// <summary>Faixa de opções por dados: cada módulo tem a sua definição, com Página Inicial primeiro e Ajuda por último.</summary>
public static class Faixas
{
    internal const string NomePaginaInicial = "Página Inicial";
    internal const string NomeAgendaCorreio = "Agenda";

    /// <summary>As situações de item do kit (<see cref="Situacoes.SitItem"/>) na ordem do menu Situação.</summary>
    public static IReadOnlyList<string> OrdemSituacoes { get; } = ["ATENDE", "NAO_ATENDE", "NAO_COMPROVADO", "DIVERGENCIA_INTERNA", "DECISAO_DO_ANALISTA"];

    /// <summary>Módulos que já funcionam, na ordem do trilho (Ajustes, se presente, embaixo).</summary>
    public static IReadOnlyList<Modulo> Disponiveis { get; } = [Modulo.Gemini, Modulo.Correio, Modulo.WhatsApp, Modulo.Relatorios, Modulo.Despachos, Modulo.Processos, Modulo.Acompanhamento, Modulo.Legislacao, Modulo.Alvaras, Modulo.Imoveis, Modulo.Cad, Modulo.Pdf, Modulo.Essencial, Modulo.Gpi, Modulo.Alfresco, Modulo.Ajustes];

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

    /// <summary>Novo relatório (desenho §12.2): primário de Relatórios e de Processos.</summary>
    static readonly ComandoFaixa NovoRelatorio = new(ComandosApp.RelatoriosNovo, "Novo relatório", Glifos.Adicionar);

    /// <summary>Novo processo (2026-11-17, pedido do usuário): secundário de Processos e primário de Imóveis.</summary>
    static readonly ComandoFaixa NovoProcesso = new(ComandosApp.ProcessosNovo, "Novo processo", Glifos.Adicionar);

    /// <summary>Imprimir (2026-11-17): em todo módulo que mostra um documento, ao lado da exportação ou da abertura do arquivo. Abre a
    /// impressão do Edge (impressoras do Windows e "Salvar como PDF"); o que se imprime em cada módulo está em <see cref="ComandosImpressao"/>.</summary>
    static readonly ComandoFaixa Imprimir = new(ComandosApp.ArquivoImprimir, "Imprimir", Glifos.Imprimir, Descricao: "Imprimir ou salvar como PDF");
    static readonly ComandoFaixa EnviarEmail = new(ComandosApp.ArquivoEnviarEmail, "Enviar por e-mail", Glifos.Despacho,
        Descricao: "Preparar uma mensagem e revisar os documentos escolhidos");

    /// <summary>Anexar PDFs… (desenho §11.1): o primário da Legislação.</summary>
    static readonly ComandoFaixa AnexarLeis = new(ComandosApp.LegislacaoAnexar, "Anexar PDFs…", Glifos.Anexar);

    static readonly AbaFaixa Ajuda = new("Ajuda",
    [
        new(ComandosApp.AjudaAtalhos, "Atalhos de teclado", Glifos.Atalhos),
        new(ComandosApp.AjudaSobre, "Sobre", Glifos.Sobre),
    ]);

    /// <summary>Figuras (Etapa 4): o editor de marcações da figura selecionada e o recorte de uma região das pranchas do projeto.</summary>
    static readonly AbaFaixa FigurasDoRelatorio = new("Figuras",
    [
        new(ComandosApp.FigurasInserirRegiao, "Inserir região da prancha", Glifos.Recortar, Descricao: "Inserir no relatório uma região de uma prancha do projeto (PDF)"),
        new(ComandosApp.FigurasEditar, "Editar figura", Glifos.Editar, Descricao: "Editar as marcações da figura selecionada (setas, regiões, textos)"),
        new(ComandosApp.FigurasExcluir, "Excluir figura", Glifos.Excluir, Descricao: "Tirar do relatório a figura selecionada"),
    ]);

    // Os comandos de edição da folha não pertencem ao formulário nem ao monitor.
    // O formulário também usa VagaExtra (Retomar e Descartar). O monitor tem ações próprias.
    internal static readonly DefinicaoFaixa FormularioAnalise = new(Modulo.Relatorios, [new(NomePaginaInicial, []), Ajuda], AcoesDaPagina: true);
    internal static readonly DefinicaoFaixa MonitorAnalise = new(Modulo.Relatorios, [new(NomePaginaInicial, []), Ajuda]);
    internal static readonly DefinicaoFaixa ProjetosAprovados = new(Modulo.Relatorios, [new(NomePaginaInicial, []), Ajuda]);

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
            Imprimir, EnviarEmail,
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
            new(ComandosApp.DespachosRascunhos, "Rascunhos", Glifos.Recentes),
            // 2026-12-06: a exigência nova se escreve na janela flutuante, com o editor completo (saiu da barra lateral).
            new(ComandosApp.DespachosAdicionarExigencia, "Adicionar exigência", Glifos.NovoItem),
            new(ComandosApp.DespachosAbrir, "Abrir", Glifos.Abrir),
            Imprimir, EnviarEmail,
        ]),
        Ajuda,
    ], Primario: NovoDespacho);

    static readonly DefinicaoFaixa Processos = new(Modulo.Processos,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.ProcessosAbrirRelatorio, "Abrir relatório", Glifos.Abrir),
            // A análise vem da pasta do processo selecionado. O seletor de JSON fica em Relatórios › Arquivo.
            new(ComandosApp.ProcessosImportarAnalise, "Importar análise do processo", Glifos.ImportarAnalise),
            NovoDespacho,
            new(ComandosApp.ProcessosAbrirArquivo, "Abrir arquivo", Glifos.Abrir),
            Imprimir, EnviarEmail,
            new(ComandosApp.ProcessosAnalisarPdf, "Analisar PDF", Glifos.Documento),
            new(ComandosApp.ProcessosAbrirPasta, "Abrir pasta", Glifos.Explorador, Descricao: "Abrir a pasta no Explorador"),
            new(ComandosApp.ProcessosAtualizar, "Atualizar", Glifos.Atualizar),
            // Menu dinâmico: os anos vêm da pasta de processos (a janela os informa cada vez que o menu abre), como Recentes.
            new(ComandosApp.ProcessosAno, "Ano", Glifos.Ano, TipoComando.Menu, []),
        ]),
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
    ], Primario: NovoProcesso, Secundario: NovoRelatorio);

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

    /// <summary>Navegação compartilhada pelos sistemas da Prefeitura e pelo Gemini.</summary>
    static readonly AbaFaixa NavegacaoDoSite = new(NomePaginaInicial,
    [
        new(ComandosApp.SiteVoltar, "Voltar", Glifos.Voltar),
        new(ComandosApp.SiteAvancar, "Avançar", Glifos.Avancar),
        new(ComandosApp.SiteAtualizar, "Atualizar", Glifos.Atualizar),
        new(ComandosApp.SiteInicio, "Página inicial", Glifos.Inicio),
        new(ComandosApp.SiteNavegador, "Abrir no navegador", Glifos.AbrirEmOutraJanela),
        Imprimir,
    ]);

    static DefinicaoFaixa Site(Modulo m) => new(m, [NavegacaoDoSite, Ajuda], SomenteComandos: true);
    static readonly DefinicaoFaixa SiteEssencial = Site(Modulo.Essencial);
    static readonly DefinicaoFaixa SiteGpi = Site(Modulo.Gpi);
    static readonly DefinicaoFaixa SiteAlfresco = Site(Modulo.Alfresco);
    static readonly DefinicaoFaixa SiteGemini = Site(Modulo.Gemini);

    /// <summary>WhatsApp Web (2026-12-11): a navegação dos sites e as extensões do Chrome do navegador próprio do módulo.</summary>
    static readonly DefinicaoFaixa WhatsApp = new(Modulo.WhatsApp,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.WhatsAppVoltar, "Voltar", Glifos.Voltar),
            new(ComandosApp.WhatsAppAvancar, "Avançar", Glifos.Avancar),
            new(ComandosApp.WhatsAppAtualizar, "Atualizar", Glifos.Atualizar),
            new(ComandosApp.WhatsAppInicio, "Página inicial", Glifos.Inicio),
            new(ComandosApp.WhatsAppNavegador, "Abrir no navegador", Glifos.AbrirEmOutraJanela),
            new(ComandosApp.WhatsAppExtensaoAdicionar, "Adicionar extensão…", Glifos.Adicionar, Descricao: "Adicionar uma extensão do Chrome descompactada"),
            new(ComandosApp.WhatsAppExtensaoImportar, "Importar do Chrome/Edge…", Glifos.Importar, Descricao: "Importar uma extensão instalada no Chrome ou no Edge"),
            new(ComandosApp.WhatsAppExtensoes, "Extensões", Glifos.Extensoes, Descricao: "Extensões do WhatsApp: ligar, desligar e remover"),
        ]),
        Ajuda,
    ], SomenteComandos: true);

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
        Ajuda,
    ], Primario: NovoProcesso, DestaquePrimario: false);

    /// <summary>O primário acrescenta uma linha na planilha. A dica e o nome acessível
    /// distinguem essa ação do Novo processo de Processos e Imóveis, que cria a pasta.</summary>
    static readonly DefinicaoFaixa Acompanhamento = new(Modulo.Acompanhamento,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.AcompanhamentoEditar, "Editar", Glifos.Editar, Descricao: "Editar processo…"),
            new(ComandosApp.AcompanhamentoDetectar, "Detectar local e autor", Glifos.Conferir),
            new(ComandosApp.AcompanhamentoRecarregar, "Atualizar", Glifos.Atualizar, Descricao: "Ler a planilha de novo"),
            new(ComandosApp.AcompanhamentoAbrirExcel, "Abrir no Excel", Glifos.AbrirEmOutraJanela),
            new(ComandosApp.AcompanhamentoPlanilha, "Planilha", Glifos.Tabela, TipoComando.Menu,
            [
                new(ComandosApp.AcompanhamentoImportar, "Escolher planilha…", Glifos.Importar),
                new(ComandosApp.AcompanhamentoConfigurar, "Local da planilha", Glifos.Pasta),
            ]),
            new(ComandosApp.AcompanhamentoExcluir, "Excluir", Glifos.Excluir, Descricao: "Excluir processo"),
        ]),
        Ajuda,
    ], Primario: new(ComandosApp.AcompanhamentoNovo, "Novo processo", Glifos.Adicionar, Descricao: "Novo processo na planilha"));

    /// <summary>O cabeçalho mostra a sigla final da planilha e a aba. A dica preserva a identificação completa.</summary>
    internal static (string Texto, string Dica) ContextoAcompanhamento(string titulo, string subtitulo, string aba)
    {
        var assunto = string.IsNullOrWhiteSpace(subtitulo) ? "Controle de tramitação" : subtitulo.Trim();
        var sigla = assunto.Split([" — ", " – ", " - "], StringSplitOptions.TrimEntries)[^1];
        var compacto = sigla.Length is > 0 and <= 16 && sigla.All(c => char.IsUpper(c) || char.IsDigit(c)) ? sigla : assunto;
        var texto = string.IsNullOrWhiteSpace(aba) || compacto == aba ? compacto : $"{compacto} · {aba}";
        return (texto, string.Join(Environment.NewLine, new[] { titulo, assunto, aba }.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct()));
    }

    internal static bool HabilitarAcompanhamento(string id, bool configurada, bool lida, bool selecao, bool abaAusente) => id switch
    {
        ComandosApp.AcompanhamentoNovo => lida,
        ComandosApp.AcompanhamentoEditar or ComandosApp.AcompanhamentoExcluir => lida && selecao,
        ComandosApp.AcompanhamentoDetectar => lida && !abaAusente,
        ComandosApp.AcompanhamentoRecarregar or ComandosApp.AcompanhamentoAbrirExcel => configurada,
        ComandosApp.AcompanhamentoPlanilha or ComandosApp.AcompanhamentoImportar or ComandosApp.AcompanhamentoConfigurar => true,
        _ => false,
    };

    // Apenas os comandos da Página Inicial, inclusive o primário e os subitens de Planilha.
    internal static IReadOnlyList<string> IdsAcompanhamento { get; } = Comandos(Acompanhamento)
        .Where(c => c.Id.StartsWith("acompanhamento.", StringComparison.Ordinal)).Select(c => c.Id).ToArray();

    /// <summary>Consulta de alvarás (2026-12-02): a lista do cadastro, só para consulta (nada é gravado na planilha).</summary>
    static readonly DefinicaoFaixa Alvaras = new(Modulo.Alvaras,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.AlvarasRecarregar, "Ler a lista de novo", Glifos.Atualizar),
            new(ComandosApp.AlvarasAbrirExcel, "Abrir no Excel", Glifos.AbrirEmOutraJanela),
        ]),
        Ajuda,
    ]);

    /// <summary>O Assistente IA do CAD: o mesmo comando (a mesma instância) na Página Inicial e na aba IA.</summary>
    static readonly ComandoFaixa TerraDoCad = new(ComandosApp.CadTerra, "Assistente IA", Glifos.Ia,
        Descricao: "Interpretar a seleção com o Assistente IA", Grupo: "IA");

    /// <summary>CAD › IA › Conferir prancha inteira (2026-12-11): a mesma instância na Página Inicial (em destaque) e na aba IA.</summary>
    static readonly ComandoFaixa ConferirPranchaDoCad = new(ComandosApp.CadIaConferirPrancha, "Conferir prancha", Glifos.Validar,
        Descricao: "Conferir prancha inteira", Grupo: "Conferência automática");

    /// <summary>CAD (2026-12-11): a faixa é a única barra do módulo (a página não tem barra própria), com os mesmos controles, ícones
    /// (<see cref="Glifos"/>) e estilos das outras faixas; nada de visual próprio. Abas por tarefa e, dentro delas, grupos
    /// (<see cref="ComandoFaixa.Grupo"/>: um separador entre grupos vizinhos; o nome do grupo vai para o leitor de tela). Sem primário:
    /// Novo e Abrir ficam no grupo Arquivo da Página Inicial. As ferramentas de desenho, Mover vista e Ver revisão são
    /// <see cref="TipoComando.Alternar"/> (ligado = em uso); Layout é um menu dinâmico (os layouts vêm do desenho aberto). Rótulos curtos
    /// para as treze conferências caberem à vista; o nome completo, igual ao do painel da página, vai em <see cref="ComandoFaixa.Descricao"/>.
    /// Habilitado, ligado e o rótulo do layout seguem o estado que a página informa (<c>MainWindow.Cad.cs</c>, <c>HabilitarFaixaCad</c>).
    /// Comando novo: constante em <see cref="ComandosApp"/> ("cad." + o id que a página entende), linha aqui e dica em
    /// <see cref="DicasComandos"/>; o manipulador é registrado sozinho (<c>RegistrarComandosCad</c>).</summary>
    static readonly DefinicaoFaixa FaixaCad = new(Modulo.Cad,
    [
        new(NomePaginaInicial,
        [
            new(ComandosApp.CadNovo, "Novo", Glifos.Adicionar, Descricao: "Novo desenho", Grupo: "Arquivo"),
            new(ComandosApp.CadAbrir, "Abrir…", Glifos.Abrir, Descricao: "Abrir desenho", Grupo: "Arquivo"),
            new(ComandosApp.CadSalvar, "Salvar cópia…", Glifos.SalvarComo, Descricao: "Salvar cópia", Grupo: "Arquivo"),
            new(ComandosApp.CadFechar, "Fechar", Glifos.Fechar, Descricao: "Fechar desenho", Grupo: "Arquivo"),
            // Menu dinâmico: os layouts do desenho aberto (a janela os informa cada vez que o menu abre), como Recentes.
            new(ComandosApp.CadLayout, "Layout", Glifos.Documento, TipoComando.Menu, [], Descricao: "Layout exibido", Grupo: "Layout"),
            new(ComandosApp.CadVerRevisao, "Ver revisão", Glifos.Comparar, TipoComando.Alternar, Descricao: "Ver a revisão de referência", Grupo: "Layout"),
            new(ComandosApp.CadLimparSelecao, "Limpar seleção", Glifos.Limpar, Grupo: "Seleção"),
            new(ComandosApp.CadPropriedades, "Propriedades", Glifos.Propriedades, TipoComando.Alternar, Descricao: "Propriedades da seleção", Grupo: "Seleção"),
            TerraDoCad,
            ConferirPranchaDoCad,
        ]),
        new("Desenhar",
        [
            new(ComandosApp.CadLinha, "Linha", Glifos.Editar, TipoComando.Alternar, Grupo: "Formas"),
            new(ComandosApp.CadPolilinha, "Polilinha", Glifos.Grafico, TipoComando.Alternar, Descricao: "Polilinha aberta", Grupo: "Formas"),
            new(ComandosApp.CadPoligono, "Polígono", Glifos.Regiao, TipoComando.Alternar, Descricao: "Polilinha fechada (polígono)", Grupo: "Formas"),
            new(ComandosApp.CadCotaAlinhada, "Cota alinhada", Glifos.Cotas, TipoComando.Alternar, Grupo: "Cotas"),
            new(ComandosApp.CadCotaLinear, "Cota linear", Glifos.Ajustar, TipoComando.Alternar, Grupo: "Cotas"),
            new(ComandosApp.CadTexto, "Texto", Glifos.Texto, TipoComando.Alternar, Grupo: "Texto"),
        ]),
        new("Editar",
        [
            // 2026-12-11: edição com histórico (MainWindow.CadEdicao.cs, Recursos\cad-edicao.js). Mover, Copiar e Girar alternam
            // (ligado = comando em andamento, esperando cliques); Encaixe e Ortogonal são os modos de precisão dos cliques.
            new(ComandosApp.CadEditarDesfazer, "Desfazer", Glifos.Desfazer, Descricao: "Desfazer a última alteração do desenho", Grupo: "Histórico"),
            new(ComandosApp.CadEditarRefazer, "Refazer", Glifos.Refazer, Descricao: "Refazer a alteração desfeita", Grupo: "Histórico"),
            new(ComandosApp.CadEditarTexto, "Editar texto…", Glifos.Editar, Descricao: "Editar texto", Grupo: "Entidade"),
            new(ComandosApp.CadMoverEntidade, "Mover", Glifos.Mover, TipoComando.Alternar, Descricao: "Mover a seleção", Grupo: "Entidade"),
            new(ComandosApp.CadEditarCopiar, "Copiar", Glifos.Copiar, TipoComando.Alternar, Descricao: "Copiar a seleção", Grupo: "Entidade"),
            new(ComandosApp.CadEditarGirar, "Girar", Glifos.Girar, TipoComando.Alternar, Descricao: "Girar a seleção", Grupo: "Entidade"),
            new(ComandosApp.CadEditarExcluir, "Excluir", Glifos.Excluir, Descricao: "Excluir a seleção", Grupo: "Entidade"),
            new(ComandosApp.CadEditarEncaixe, "Encaixe", Glifos.Encaixe, TipoComando.Alternar, Descricao: "Encaixe em pontos do desenho", Grupo: "Precisão"),
            new(ComandosApp.CadEditarOrtogonal, "Ortogonal", Glifos.Ortogonal, TipoComando.Alternar, Descricao: "Modo ortogonal", Grupo: "Precisão"),
        ]),
        new("Exibir",
        [
            new(ComandosApp.CadMoverVista, "Mover vista", Glifos.Selecionar, TipoComando.Alternar, Grupo: "Vista"),
            new(ComandosApp.CadAproximar, "Aproximar", Glifos.Aumentar, Grupo: "Vista"),
            new(ComandosApp.CadAfastar, "Afastar", Glifos.Diminuir, Grupo: "Vista"),
            new(ComandosApp.CadEnquadrar, "Enquadrar", Glifos.PaginaInteira, Grupo: "Vista"),
            // 2026-12-11: camadas, medições e exportação da vista (Recursos\cad-exibir.js); nenhum altera o desenho. Os três primeiros
            // alternam: ligado = painel aberto ou medição em uso (MainWindow.CadExibir.cs, AplicarEstadoCadExibir).
            new(ComandosApp.CadExibirCamadas, "Camadas", Glifos.CamadasMapa, TipoComando.Alternar, Descricao: "Camadas do desenho", Grupo: "Camadas"),
            new(ComandosApp.CadExibirMedirDistancia, "Medir distância", Glifos.Projetos, TipoComando.Alternar, Grupo: "Medir"),
            new(ComandosApp.CadExibirMedirArea, "Medir área", Glifos.Regiao, TipoComando.Alternar, Grupo: "Medir"),
            new(ComandosApp.CadExibirExportar, "Exportar vista", Glifos.Exportar, TipoComando.Menu,
            [
                new(ComandosApp.CadExibirExportarVistaPng, "Vista atual em PNG…", ""),
                new(ComandosApp.CadExibirExportarVistaPdf, "Vista atual em PDF…", ""),
                new(ComandosApp.CadExibirExportarLayoutPng, "Layout inteiro em PNG…", ""),
                new(ComandosApp.CadExibirExportarLayoutPdf, "Layout inteiro em PDF…", ""),
                new(ComandosApp.CadExibirCopiarVista, "Copiar imagem da vista", ""),
            ], Grupo: "Exportar"),
        ]),
        new("Conferências",
        [
            new(ComandosApp.CadCotas, "Cotas", Glifos.Cotas, Grupo: "Medidas"),
            new(ComandosApp.CadCadeia, "Parciais", Glifos.Calculadora, Descricao: "Cotas parciais", Grupo: "Medidas"),
            new(ComandosApp.CadEscala, "Escala", Glifos.Zoom, Descricao: "Escala por vista", Grupo: "Medidas"),
            new(ComandosApp.CadUnidades, "Unidades", Glifos.Inspecionar, Grupo: "Medidas"),
            new(ComandosApp.CadLarguras, "Larguras", Glifos.Ajustar, Descricao: "Larguras mínimas", Grupo: "Medidas"),
            new(ComandosApp.CadNiveis, "Níveis", Glifos.Ordenar, Descricao: "Níveis entre vistas", Grupo: "Medidas"),
            new(ComandosApp.CadAreas, "Áreas", Glifos.Regiao, Grupo: "Terreno"),
            new(ComandosApp.CadRecuos, "Recuos", Glifos.Recortar, Descricao: "Divisas e recuos", Grupo: "Terreno"),
            new(ComandosApp.CadIndices, "Índices", Glifos.Tabela, Descricao: "Índices urbanísticos", Grupo: "Terreno"),
            new(ComandosApp.CadRampas, "Rampas", Glifos.Grafico, Descricao: "Rampas e escadas", Grupo: "Terreno"),
            new(ComandosApp.CadQgis, "Lote do QGIS", Glifos.Mapa, Descricao: "Confrontar QGIS", Grupo: "Terreno"),
            new(ComandosApp.CadRevisoes, "Revisões", Glifos.Comparar, Descricao: "Comparar revisões", Grupo: "Prancha"),
            new(ComandosApp.CadQualidade, "Qualidade", Glifos.Conferir, Descricao: "Qualidade do desenho", Grupo: "Prancha"),
        ]),
        new("IA",
        [
            TerraDoCad,
            // 2026-12-11: conferência automática (Recursos\cad-ia-conferencia.js, MainWindow.CadIaConferencia.cs). O cálculo é do app; a
            // IA só associa o ambíguo, desempata e redige, e só quando o analista clica.
            ConferirPranchaDoCad,
            new(ComandosApp.CadIaReconhecer, "Reconhecer lote", Glifos.Etiqueta, Descricao: "Reconhecer lote, divisas e construção", Grupo: "Conferência automática"),
            new(ComandosApp.CadIaCarimbo, "Ler carimbo", Glifos.Relatorio, Descricao: "Ler carimbo e quadro de áreas", Grupo: "Conferência automática"),
            new(ComandosApp.CadIaZona, "Conferir zona", Glifos.Livro, Descricao: "Conferir com a zona do imóvel", Grupo: "Conferência automática"),
            // 2026-12-11: assistente (Recursos\cad-ia-assistente.js, MainWindow.CadIaAssistente.cs). Os números são do app; a IA redige,
            // responde e propõe um plano que só muda o desenho depois de Aplicar. O envio só sai depois de o analista rever o texto.
            new(ComandosApp.CadIaPerguntar, "Perguntar", Glifos.Comentario, Descricao: "Perguntar ao desenho", Grupo: "Assistente"),
            new(ComandosApp.CadIaComando, "Comando por frase", Glifos.Executar, Descricao: "Desenhar ou alterar por uma frase", Grupo: "Assistente"),
            new(ComandosApp.CadIaResumoRevisoes, "Resumo das revisões", Glifos.Comparar, Descricao: "Resumo das alterações entre revisões", Grupo: "Assistente"),
            new(ComandosApp.CadIaEnviarRelatorio, "Ao relatório", Glifos.Enviar, Descricao: "Enviar apontamento ao relatório", Grupo: "Enviar"),
            new(ComandosApp.CadIaEnviarDespacho, "Ao despacho", Glifos.Despacho, Descricao: "Enviar apontamento ao despacho", Grupo: "Enviar"),
        ]),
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
        Modulo.Gemini => SiteGemini,
        Modulo.WhatsApp => WhatsApp,
        // 2026-12-11 (usuário: uma barra só no e-mail): Novo e-mail e Pesquisar saíram do cabeçalho da página para as vagas do primário
        // e do secundário (visíveis em todas as abas), e Atualizar abre a Página Inicial, também na faixa contextual.
        Modulo.Correio => new(Modulo.Correio, [
            new(NomePaginaInicial, [
                AtualizarCorreio,
                new(ComandosApp.CorreioResponder, "Responder", Glifos.Responder),
                new(ComandosApp.CorreioEncaminhar, "Encaminhar", Glifos.Avancar),
                new(ComandosApp.CorreioArquivar, "Arquivar", Glifos.Arquivar),
                new(ComandosApp.CorreioExcluir, "Excluir", Glifos.Excluir)
            ]),
            new("Navegação", [
                new(ComandosApp.CorreioEmail, "E-mail", Glifos.Despacho),
                new(ComandosApp.CorreioPessoas, "Pessoas", Glifos.Pessoas),
                new(ComandosApp.CorreioCalendario, NomeAgendaCorreio, Glifos.Ano),
                new(ComandosApp.CorreioTarefas, "Tarefas", Glifos.Conferir),
                new(ComandosApp.CorreioConversa, "Conversa", Glifos.Comentario),
                new(ComandosApp.CorreioAjustes, "Ajustes", Glifos.Engrenagem)
            ]), Ajuda
        ], Primario: new(ComandosApp.CorreioNovo, "Novo e-mail", Glifos.Adicionar),
           Secundario: new(ComandosApp.CorreioPesquisar, "Pesquisar", Glifos.Pesquisar, Descricao: "Pesquisar em todos os e-mails")),
        Modulo.Cad => FaixaCad,
        Modulo.Pdf => CatalogoPdf.Faixa,
        Modulo.Imoveis => Imoveis,
        Modulo.Acompanhamento => Acompanhamento,
        Modulo.Alvaras => Alvaras,
        _ => throw new ArgumentOutOfRangeException(nameof(m), m, "Módulo ainda sem faixa de opções."),
    };

    static readonly ComandoFaixa AtualizarCorreio = new(ComandosApp.CorreioAtualizar, "Atualizar", Glifos.Atualizar, Descricao: "Atualizar mensagens");

    internal static DefinicaoFaixa ParaCorreioContextual(IEnumerable<AbaFaixa> abasContextuais, string categoria = "")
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
        // Nessas páginas não há mensagens para criar, pesquisar ou atualizar. A agenda tem sincronização própria.
        if (categoria is "addressbook" or "calendar" or "tasks" or "chat" or "settings")
            return modelo with { Abas = abas, Primario = null, Secundario = null };
        abas[0] = abas[0] with { Comandos = [AtualizarCorreio, .. abas[0].Comandos.Where(c => c.Id != AtualizarCorreio.Id)] };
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
            new(ComandosApp.ProjetosAprovados, "Processos aprovados", Glifos.Pasta,
                Descricao: "Consultar projetos aprovados e despachos em PDF na pasta de email IMAP"),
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
