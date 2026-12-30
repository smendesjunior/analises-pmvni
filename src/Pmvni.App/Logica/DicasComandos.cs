using Pmvni.Composicao.Kit;

namespace Pmvni.App;

/// <summary>O conteúdo de uma dica (o que aparece ao parar o mouse em cima de um botão): o título em negrito (nome e, se houver, o
/// atalho entre parênteses), uma frase curta dizendo o que o botão faz e, quando o botão está desabilitado, o motivo.</summary>
public sealed record TextoDica(string Titulo, string Descricao, string? Motivo = null)
{
    /// <summary>A dica em texto corrido (nome acessível, registros do roteiro): as linhas não vazias, uma por linha.</summary>
    public override string ToString() =>
        string.Join(Environment.NewLine, new[] { Titulo, Descricao, Motivo ?? "" }.Where(s => s.Length > 0));
}

/// <summary>As descrições curtas dos comandos do app (faixa de opções, cabeçalho e trilho), por id de <see cref="ComandosApp"/>, e o
/// formato único das dicas (pedido do usuário, correções 2026-11-15: "breves descrições sobre o que ele faz… além do nome dele").
/// Sem tipos WinUI: compilado também nos testes. Os controles montam a dica com <c>Dicas</c> (Controles\Dicas.cs).</summary>
public static class DicasComandos
{
    static readonly Dictionary<string, string> descricoes = new(StringComparer.Ordinal)
    {
        // Arquivo
        [ComandosApp.ArquivoImportar] = "Cria um relatório novo a partir do dados.json da análise feita pela IA.",
        [ComandosApp.ArquivoAbrir] = "Abre um relatório .rpmvni salvo no computador.",
        [ComandosApp.ArquivoRecentes] = "Mostra os relatórios abertos há pouco, para abrir um deles de novo.",
        [ComandosApp.ArquivoSalvar] = "Grava as alterações do relatório no arquivo .rpmvni.",
        [ComandosApp.ArquivoSalvarComo] = "Grava o relatório num arquivo novo, com outro nome ou em outra pasta.",
        [ComandosApp.EmitirProcessoAprovado] = "Abre os PDFs para posicionar o carimbo e emitir as pranchas com QR.",
        [ComandosApp.ProjetosAprovados] = "Mostra por processo os projetos aprovados e os despachos arquivados no e-mail institucional (IMAP).",
        [ComandosApp.ArquivoExportarPdf] = "Gera o PDF do relatório, com as mesmas folhas mostradas na tela.",
        [ComandosApp.ArquivoFechar] = "Fecha o relatório aberto.",
        [ComandosApp.ArquivoDescartar] = "Fecha o relatório sem gravar as alterações feitas desde a última gravação.",
        [ComandosApp.ArquivoImprimir] = "Abre a impressão com a lista de impressoras e a opção Salvar como PDF.",
        [ComandosApp.RelatoriosNovo] = "Pede a uma IA a análise de um processo e monta o relatório dela.",
        [ComandosApp.RelatoriosComparar] = "Pede a uma IA que compare dois projetos e monta o relatório das diferenças.",

        // Página Inicial (o item selecionado)
        [ComandosApp.InicioSituacao] = "Muda a situação do item selecionado: atende, não atende, não comprovado, divergência ou decisão do analista.",
        [ComandosApp.InicioNovoItem] = "Cria um item novo depois do selecionado (ou no fim), com os mesmos campos para preencher.",
        [ComandosApp.InicioExcluirRestaurar] = "Tira o item selecionado do relatório; num item já excluído, o traz de volta.",
        [ComandosApp.InicioEditarTexto] = "Abre a janela do grupo para editar o texto selecionado na folha.",
        [ComandosApp.InicioOriginal] = "Mostra o texto original recebido da IA, sem as suas edições.",
        [ComandosApp.InicioRestaurarOriginal] = "Desfaz as edições do item selecionado e volta ao texto original.",
        [ComandosApp.InicioItemAnterior] = "Seleciona o item anterior do relatório.",
        [ComandosApp.InicioItemProximo] = "Seleciona o próximo item do relatório.",
        [ComandosApp.InicioProximoPendente] = "Vai ao próximo item incluído com situação diferente de ATENDE.",

        // Revisão
        [ComandosApp.RevisaoMarcas] = "Mostra ou esconde, nas folhas, as marcas do que foi alterado.",
        [ComandosApp.RevisaoSomenteAlterados] = "Mostra só os itens que você alterou e esconde os outros.",
        [ComandosApp.RevisaoConferencia] = "Lista os erros que impedem exportar o PDF e os avisos sobre citações.",
        [ComandosApp.RevisaoComparar] = "Resume o que mudou no relatório em relação ao original da IA.",
        [ComandosApp.RevisaoReauditar] = "Refaz só a auditoria final com a IA, sem refazer a análise dos grupos.",

        // Figuras
        [ComandosApp.FigurasInserirRegiao] = "Recorta uma região de uma prancha do projeto (PDF) e a insere como figura.",
        [ComandosApp.FigurasEditar] = "Abre o editor para pôr setas, regiões e textos na figura selecionada.",
        [ComandosApp.FigurasAbrirEditor] = "Lista as figuras do relatório; a escolhida abre no editor de setas, regiões e textos.",
        [ComandosApp.FigurasExcluir] = "Tira do relatório a figura selecionada.",

        // Exibir (relatório)
        [ComandosApp.ExibirMenos] = "Diminui o zoom das folhas do relatório.",
        [ComandosApp.ExibirMais] = "Aumenta o zoom das folhas do relatório.",
        [ComandosApp.ExibirLargura] = "Ajusta o zoom para a folha ocupar a largura da janela.",
        [ComandosApp.ExibirPagina] = "Ajusta o zoom para mostrar a página inteira na tela.",
        [ComandosApp.ExibirPainel] = "Mostra ou esconde o painel das seções, à esquerda das folhas.",
        [ComandosApp.ExibirPropriedades] = "Abre ou fecha a janela de edição do grupo selecionado.",
        [ComandosApp.ExibirTema] = "Escolhe as cores do app: claras, escuras ou iguais às do Windows.",
        [ComandosApp.ExibirTemaSistema] = "Usa cores claras ou escuras conforme o Windows estiver configurado.",
        [ComandosApp.ExibirTemaClaro] = "Usa sempre as cores claras.",
        [ComandosApp.ExibirTemaEscuro] = "Usa sempre as cores escuras.",

        // Despachos
        [ComandosApp.DespachosNovo] = "Cria um despacho: correção, aprovação, retirada, devolução ou uso geral.",
        [ComandosApp.DespachosNovoCorrecao] = "Cria um despacho pedindo as correções apontadas no relatório.",
        [ComandosApp.DespachosNovoCorrecaoAutomatica] = "Monta a correção com os itens pendentes do relatório e vai direto para a conferência.",
        [ComandosApp.DespachosNovoEntrega] = "Registra a retirada do processo para cópia.",
        [ComandosApp.DespachosNovoDevolucao] = "Registra o recebimento do processo devolvido.",
        [ComandosApp.DespachosNovoGenerico] = "Cria um despacho com título e texto livres.",
        [ComandosApp.DespachosNovoAprovacao] = "Cria um despacho aprovando o projeto analisado.",
        [ComandosApp.DespachosAdicionarExigencia] = "Adiciona uma exigência e leva o cursor ao texto dela na folha.",
        [ComandosApp.DespachosAbrir] = "Escolhe um despacho (Word ou PDF) e o abre no programa padrão do Windows.",
        [ComandosApp.DespachosRascunhos] = "Mostra os despachos salvos neste computador para retomar ou descartar um rascunho.",
        [ComandosApp.DespachosAbrirPdf] = "Abre o PDF do despacho selecionado.",
        [ComandosApp.DespachosGerarPdf] = "Gera o PDF do despacho que ainda só existe em Word.",
        [ComandosApp.DespachosMostrar] = "Abre a pasta do despacho selecionado no Explorador de Arquivos.",
        [ComandosApp.DespachosIrAoProcesso] = "Mostra em Processos o processo do despacho selecionado.",
        [ComandosApp.DespachosAtualizar] = "Lê de novo a pasta de processos e atualiza a lista de despachos.",
        [ComandosApp.DespachosFiltro] = "Mostra todos os despachos ou só os de um tipo.",
        [ComandosApp.DespachosFiltroTodos] = "Mostra os despachos de todos os tipos.",
        [ComandosApp.DespachosFiltroCorrecao] = "Mostra só os despachos de correção.",
        [ComandosApp.DespachosFiltroAprovacao] = "Mostra só os despachos de aprovação.",
        [ComandosApp.DespachosDoProcesso] = "Mostra só os despachos do processo escolhido em Processos.",
        [ComandosApp.DespachosAgrupar] = "Agrupa a lista de despachos por processo ou por data.",
        [ComandosApp.DespachosAgruparProcesso] = "Junta os despachos de cada processo.",
        [ComandosApp.DespachosAgruparData] = "Junta os despachos pela data em que foram feitos.",
        [ComandosApp.DespachosOrdenar] = "Muda a ordem da lista de despachos pela data.",
        [ComandosApp.DespachosOrdenarRecentes] = "Põe os despachos mais novos no topo da lista.",
        [ComandosApp.DespachosOrdenarAntigos] = "Põe os despachos mais antigos no topo da lista.",

        // Processos
        [ComandosApp.ProcessosAbrirRelatorio] = "Abre o relatório ou a análise da IA selecionada na lista da direita.",
        [ComandosApp.ProcessosImportarAnalise] = "Cria o relatório a partir da análise que a IA gravou na pasta do processo.",
        [ComandosApp.ProcessosAnalisarPdf] = "Abre a prancha no módulo PDF para consulta pontual.",
        [ComandosApp.PdfAbrir] = "Abre um PDF para analisar regiões, medir e consultar a IA.",
        [ComandosApp.ProcessosAbrirArquivo] = "Abre o arquivo selecionado no programa padrão do Windows.",
        [ComandosApp.ProcessosAbrirPasta] = "Abre a pasta do processo selecionado no Explorador de Arquivos.",
        [ComandosApp.ProcessosAtualizar] = "Lê de novo a pasta de processos e atualiza a lista.",
        [ComandosApp.ProcessosNovo] = "Cria a pasta de um processo novo (número, ano e requerente), com DOCUMENTOS e PROJETO.",
        [ComandosApp.ProcessosAno] = "Mostra os processos de outro ano.",
        [ComandosApp.ProcessosOrdenar] = "Muda a ordem da lista de processos.",
        [ComandosApp.ProcessosOrdenarNumero] = "Ordena os processos pelo número.",
        [ComandosApp.ProcessosOrdenarData] = "Ordena os processos pela data, os mais novos primeiro.",
        [ComandosApp.ProcessosOrdenarRequerente] = "Ordena os processos pelo nome do requerente, em ordem alfabética.",

        // Legislação
        [ComandosApp.LegislacaoConsultar] = "Pesquisa e lê normas no portal Leis.org.",
        [ComandosApp.LegislacaoAnexar] = "Acrescenta leis em PDF à biblioteca de legislação do app.",
        [ComandosApp.LegislacaoGerenciar] = "Abre Ajustes › Legislação para editar títulos e esferas, substituir PDFs ou remover leis.",
        [ComandosApp.LegislacaoCopiar] = "Copia o trecho selecionado da lei.",
        [ComandosApp.LegislacaoCopiarCitacao] = "Copia o trecho selecionado com o título da lei e a página, pronto para citar.",
        [ComandosApp.LegislacaoPaginaAnterior] = "Volta para a página anterior da lei.",
        [ComandosApp.LegislacaoPaginaProxima] = "Avança para a próxima página da lei.",
        [ComandosApp.LegislacaoEscopo] = "Escolhe se a pesquisa procura só na lei aberta ou em todas.",
        [ComandosApp.LegislacaoEscopoLei] = "Pesquisa só na lei aberta.",
        [ComandosApp.LegislacaoEscopoTodas] = "Pesquisa em todas as leis anexadas.",
        [ComandosApp.LegislacaoOcorrenciaAnterior] = "Vai ao resultado anterior da pesquisa.",
        [ComandosApp.LegislacaoOcorrenciaProxima] = "Vai ao próximo resultado da pesquisa.",
        [ComandosApp.LegislacaoZoomMenos] = "Diminui o zoom da lei.",
        [ComandosApp.LegislacaoZoomMais] = "Aumenta o zoom da lei.",
        [ComandosApp.LegislacaoAjustarLargura] = "Ajusta o zoom para a página da lei ocupar a largura da janela.",
        [ComandosApp.LegislacaoPaginaInteira] = "Ajusta o zoom para mostrar a página inteira da lei.",
        [ComandosApp.LegislacaoMarcadores] = "Mostra ou esconde os marcadores da lei (títulos, capítulos e artigos).",
        [ComandosApp.LegislacaoLista] = "Mostra ou esconde a lista das leis anexadas.",

        // Ajuda
        [ComandosApp.AjudaAtalhos] = "Mostra a lista dos atalhos de teclado do app.",
        [ComandosApp.AjudaSobre] = "Mostra a versão do app e informações sobre ele.",

        // Fora da faixa: cabeçalho e trilho
        [ComandosApp.EditarDesfazer] = "Desfaz a última alteração feita no relatório.",
        [ComandosApp.EditarRefazer] = "Refaz a alteração que você acabou de desfazer.",
        [ComandosApp.PesquisaFocar] = "Procura uma palavra ou trecho no que está aberto.",
        [ComandosApp.ModuloRelatorios] = "Abre, revisa e exporta os relatórios de análise de projetos.",
        [ComandosApp.ModuloDespachos] = "Cria despachos a partir dos modelos do kit.",
        [ComandosApp.ModuloProcessos] = "Mostra os processos da pasta da Secretaria, com projetos e documentos.",
        [ComandosApp.ModuloLegislacao] = "Consulta as leis anexadas, com pesquisa, marcadores e citação.",
        [ComandosApp.ModuloAjustes] = "Configura pastas, IAs, aparência, legislação e outras preferências do app.",
        [ComandosApp.ModuloEssencial] = "Abre o Essencial BPMS (processos e protocolos) dentro do app.",
        [ComandosApp.ModuloGpi] = "Abre o GPI (gestão pública integrada) dentro do app.",
        [ComandosApp.ModuloAlfresco] = "Abre os documentos de Obras no Alfresco dentro do app.",
        [ComandosApp.CadAbrir] = "Abre uma prancha DWG ou DXF para visualizar e conferir.",
        [ComandosApp.CadSalvar] = "Grava o desenho com as alterações num arquivo novo; o original não muda.",
        [ComandosApp.CadNovo] = "Cria um desenho vazio, em metros.",
        [ComandosApp.CadFechar] = "Fecha o desenho aberto; pergunta antes se houver alterações não gravadas.",
        [ComandosApp.CadEditarTexto] = "Altera o texto do texto ou da cota selecionada.",
        [ComandosApp.CadMoverEntidade] = "Move a seleção: clique no ponto base e no destino, ou arraste a entidade selecionada.",
        [ComandosApp.CadEditarDesfazer] = "Desfaz a última alteração do desenho: desenhar, editar texto, mover, copiar, girar ou excluir.",
        [ComandosApp.CadEditarRefazer] = "Refaz a última alteração desfeita no desenho.",
        [ComandosApp.CadEditarExcluir] = "Exclui as entidades selecionadas do desenho; Desfazer as traz de volta.",
        [ComandosApp.CadEditarCopiar] = "Copia a seleção: clique no ponto base e no destino da cópia.",
        [ComandosApp.CadEditarGirar] = "Gira a seleção: clique no centro do giro e informe o ângulo em graus.",
        [ComandosApp.CadEditarEncaixe] = "Prende os cliques a extremidades, pontos médios, interseções e centros (F3).",
        [ComandosApp.CadEditarOrtogonal] = "Mantém o segundo ponto na horizontal ou na vertical do primeiro (F8).",
        [ComandosApp.CadLimparSelecao] = "Tira todas as entidades da seleção.",
        [ComandosApp.CadTerra] = "Envia as entidades selecionadas ao modelo da página CAD e mostra uma interpretação breve.",
        [ComandosApp.CadLinha] = "Desenha uma linha: clique no ponto inicial e no ponto final.",
        [ComandosApp.CadPolilinha] = "Desenha uma polilinha aberta: clique nos vértices e pressione Enter.",
        [ComandosApp.CadPoligono] = "Desenha uma polilinha fechada: clique em três vértices ou mais e pressione Enter.",
        [ComandosApp.CadCotaAlinhada] = "Cria uma cota alinhada: clique nos dois pontos medidos e na posição da cota.",
        [ComandosApp.CadCotaLinear] = "Cria uma cota horizontal ou vertical: clique nos dois pontos e na posição da cota.",
        [ComandosApp.CadTexto] = "Insere um texto: clique no ponto de inserção e informe o texto e a altura.",
        [ComandosApp.CadLayout] = "Escolhe o layout exibido: o Model ou uma das folhas do desenho.",
        [ComandosApp.CadVerRevisao] = "Alterna entre o desenho atual e a revisão de referência carregada.",
        [ComandosApp.CadMoverVista] = "Liga o arraste da vista com o botão esquerdo; a roda do mouse aproxima e afasta.",
        [ComandosApp.CadAproximar] = "Aproxima a vista do desenho.",
        [ComandosApp.CadAfastar] = "Afasta a vista do desenho.",
        [ComandosApp.CadEnquadrar] = "Mostra o layout inteiro na tela.",
        [ComandosApp.CadExibirCamadas] = "Mostra o painel de camadas para ligar e desligar o que aparece no desenho.",
        [ComandosApp.CadExibirMedirDistancia] = "Mede a distância entre os pontos clicados, somando os trechos, sem criar cota.",
        [ComandosApp.CadExibirMedirArea] = "Mede área e perímetro pelos vértices clicados ou por um contorno fechado.",
        [ComandosApp.CadPropriedades] = "Mostra tipo, camada, medidas e coordenadas da seleção; com várias entidades, os totais.",
        [ComandosApp.CadExibirExportar] = "Grava a vista ou o layout em PNG ou PDF, ou copia a imagem.",
        [ComandosApp.CadExibirExportarVistaPng] = "Grava a vista atual em PNG, com fundo branco e traços escuros.",
        [ComandosApp.CadExibirExportarVistaPdf] = "Grava a vista atual em PDF, pronta para imprimir.",
        [ComandosApp.CadExibirExportarLayoutPng] = "Grava o layout inteiro em PNG, com fundo branco e traços escuros.",
        [ComandosApp.CadExibirExportarLayoutPdf] = "Grava o layout inteiro em PDF, pronto para imprimir.",
        [ComandosApp.CadExibirCopiarVista] = "Copia a imagem da vista atual para colar no relatório.",
        [ComandosApp.CadIaConferirPrancha] = "Confere a prancha inteira por cálculo e lista os apontamentos; a IA só associa o ambíguo.",
        [ComandosApp.CadIaReconhecer] = "Classifica lote, construção e áreas por regras, com cores; a IA desempata e você corrige.",
        [ComandosApp.CadIaCarimbo] = "Lê o carimbo e o quadro de áreas e compara o declarado com o medido.",
        [ComandosApp.CadIaZona] = "Compara afastamentos e índices medidos com os parâmetros da zona do imóvel, citando o artigo.",
        [ComandosApp.CadIaPerguntar] = "Responde perguntas sobre o desenho com medidas calculadas pelo app e destaca as entidades citadas.",
        [ComandosApp.CadIaComando] = "Monta um plano pela frase e mostra a prévia; nada muda antes de Aplicar.",
        [ComandosApp.CadIaResumoRevisoes] = "Resume por região o que mudou em relação à revisão de referência, com itens clicáveis.",
        [ComandosApp.CadIaEnviarRelatorio] = "A IA redige o apontamento escolhido; você revê e ele entra como item no relatório.",
        [ComandosApp.CadIaEnviarDespacho] = "A IA redige a exigência do apontamento; você revê e ela entra no despacho em edição.",
        [ComandosApp.CadCotas] = "Selecione as cotas para comparar o texto exibido e a medida geométrica.",
        [ComandosApp.CadCadeia] = "Selecione a cota total e as parciais em qualquer ordem para conferir a cadeia.",
        [ComandosApp.CadEscala] = "Selecione uma janela do layout e o título que indica sua escala.",
        [ComandosApp.CadUnidades] = "Selecione uma medida e informe um comprimento independente para conferir as unidades.",
        [ComandosApp.CadAreas] = "Some os contornos fechados selecionados. Inclua o texto com a área declarada para comparar.",
        [ComandosApp.CadRecuos] = "Selecione divisa ou lote e construções em qualquer ordem. Sem seleção, usa o reconhecimento.",
        [ComandosApp.CadIndices] = "Selecione terreno e áreas do índice ou use o reconhecimento automático.",
        [ComandosApp.CadRampas] = "Selecione percurso e níveis da rampa ou quantidade e altura dos espelhos da escada.",
        [ComandosApp.CadLarguras] = "Selecione linhas ou cotas da passagem. Para comparar, informe o mínimo aplicável.",
        [ComandosApp.CadNiveis] = "Selecione dois níveis em qualquer ordem e uma cota entre pisos para comparar.",
        [ComandosApp.CadQgis] = "Selecione o lote em Imóveis e o contorno correspondente no CAD para comparar.",
        [ComandosApp.CadRevisoes] = "Abra a revisão anterior para localizar alterações no desenho atual.",
        [ComandosApp.CadQualidade] = "Verifique a seleção ou o desenho em busca de duplicatas e contornos abertos.",
        [ComandosApp.ModuloPdf] = "Abre pranchas PDF para medição e consulta à IA.",
        [ComandosApp.ModuloCad] = "Abre desenhos DWG e DXF e as ferramentas de conferência.",
        [ComandosApp.ModuloImoveis] = "Pesquisa imóveis no cadastro e na base QGIS e abre o relatório cadastral e territorial.",
        [ComandosApp.ImoveisConfigurar] = "Abre Ajustes › Pastas e fontes de dados para escolher a pasta dos arquivos QGIS.",
        [ComandosApp.ImoveisRecarregar] = "Lê de novo a pasta QGIS configurada (depois de atualizar a base).",
        [ComandosApp.ImoveisVoltar] = "Volta à pesquisa, com os resultados como estavam.",
        [ComandosApp.ImoveisSalvarPdf] = "Grava o relatório aberto em PDF.",
        [ComandosApp.ImoveisDemarcar] = "Clique nos vértices no Visualizador QGIS e pressione Enter para gerar o relatório do terreno.",
        [ComandosApp.ImoveisImprimir] = "Abre as opções de impressão do relatório.",
        [ComandosApp.ModuloAcompanhamento] = "Acompanha a tramitação dos processos pela planilha padrão, com resumo e gráfico.",
        [ComandosApp.AcompanhamentoNovo] = "Acrescenta um processo novo na planilha.",
        [ComandosApp.AcompanhamentoEditar] = "Edita todas as colunas do processo escolhido.",
        [ComandosApp.AcompanhamentoExcluir] = "Tira o processo escolhido da planilha (pergunta antes).",
        [ComandosApp.AcompanhamentoRecarregar] = "Lê a planilha de novo (depois de mudá-la no Excel).",
        [ComandosApp.AcompanhamentoAbrirExcel] = "Abre a planilha no Excel.",
        [ComandosApp.ArquivoEnviarEmail] = "Abre uma mensagem para escolher anexos, conferir os destinatários e revisar antes de enviar.",
        [ComandosApp.ModuloCorreio] = "Abre a caixa de entrada do correio.",
        [ComandosApp.CorreioNovo] = "Escreve uma mensagem nova.",
        [ComandosApp.CorreioAtualizar] = "Busca as mensagens novas no servidor.",
        [ComandosApp.CorreioPesquisar] = "Pesquisa nas pastas IMAP. Combine de:, assunto:, processo:, tem:anexo e etiqueta:.",
        [ComandosApp.CorreioResponder] = "Responde à mensagem selecionada.",
        [ComandosApp.CorreioEncaminhar] = "Encaminha a mensagem selecionada.",
        [ComandosApp.CorreioArquivar] = "Move a mensagem para a pasta de arquivo.",
        [ComandosApp.CorreioExcluir] = "Exclui a mensagem selecionada.",
        [ComandosApp.CorreioEmail] = "Abre a lista de pastas e mensagens.",
        [ComandosApp.CorreioPessoas] = "Abre os contatos do correio.",
        [ComandosApp.CorreioCalendario] = "Abre a agenda de compromissos.",
        [ComandosApp.CorreioTarefas] = "Abre as tarefas da agenda.",
        [ComandosApp.CorreioConversa] = "Abre as conversas do correio.",
        [ComandosApp.CorreioAjustes] = "Abre as configurações do correio.",
        [ComandosApp.ModuloAlvaras] = "Consulta os alvarás expedidos desde 1978, pela lista do cadastro municipal.",
        [ComandosApp.AlvarasRecarregar] = "Relê a planilha de alvarás e atualiza o índice de PDFs do Alfresco.",
        [ComandosApp.AlvarasAbrirExcel] = "Abre a lista de alvarás no Excel.",
        [ComandosApp.AcompanhamentoPlanilha] = "Permite escolher a planilha de acompanhamento ou consultar o local configurado.",
        [ComandosApp.AcompanhamentoImportar] = "Escolhe uma planilha no modelo padrão e passa a usá-la.",
        [ComandosApp.AcompanhamentoDetectar] = "Preenche local e autor vazios com os relatórios e a consulta QGIS.",
        [ComandosApp.AcompanhamentoConfigurar] = "Abre Ajustes › Pastas e fontes de dados para escolher a planilha.",
        [ComandosApp.SiteVoltar] = "Volta à página anterior do site.",
        [ComandosApp.SiteAvancar] = "Avança para a página seguinte do site.",
        [ComandosApp.SiteAtualizar] = "Carrega a página de novo.",
        [ComandosApp.SiteInicio] = "Volta à página inicial do sistema.",
        [ComandosApp.SiteNavegador] = "Abre a página atual no navegador do Windows.",
        [ComandosApp.ModuloGemini] = "Abre o Gemini para conversar com a IA do Google dentro do Editor.",
        [ComandosApp.ModuloWhatsApp] = "Abre o WhatsApp Web dentro do app, com extensões do Chrome.",
        [ComandosApp.WhatsAppVoltar] = "Volta à página anterior do WhatsApp.",
        [ComandosApp.WhatsAppAvancar] = "Avança para a página seguinte do WhatsApp.",
        [ComandosApp.WhatsAppAtualizar] = "Carrega o WhatsApp de novo, com as extensões ligadas.",
        [ComandosApp.WhatsAppInicio] = "Volta à página inicial do WhatsApp Web.",
        [ComandosApp.WhatsAppNavegador] = "Abre o WhatsApp Web no navegador do Windows.",
        [ComandosApp.WhatsAppExtensaoAdicionar] = "Instala uma extensão descompactada: escolha a pasta que contém o manifest.json.",
        [ComandosApp.WhatsAppExtensaoImportar] = "Copia para o WhatsApp uma extensão já instalada no Chrome ou no Edge.",
        [ComandosApp.WhatsAppExtensoes] = "Lista as extensões do WhatsApp para ligar, desligar ou remover.",
    };

    /// <summary>Todas as descrições, por id de comando.</summary>
    public static IReadOnlyDictionary<string, string> Descricoes => descricoes;

    /// <summary>A descrição do comando: a da tabela; para os itens "Situação ▸ X", uma frase com o texto da situação do kit; senão "".</summary>
    public static string Descricao(string id)
    {
        if (descricoes.TryGetValue(id, out var d)) return d;
        if (id.StartsWith("pdf.", StringComparison.Ordinal))
        {
            if (CatalogoPdf.Acoes.TryGetValue(id, out var acao)) return $"{acao.Grupo} · {acao.Nome}.";
            var menu = CatalogoPdf.Faixa.Abas.SelectMany(a => a.Comandos).FirstOrDefault(c => c.Id == id);
            if (menu != null) return $"Mostra as opções de {menu.Rotulo}.";
        }
        if (ComandosApp.SituacaoDoComando(id) is { } codigo && Situacoes.Sit.TryGetValue(codigo, out var s))
            return $"Marca o item selecionado como \"{s.Texto}\".";
        return "";
    }

    /// <summary>O que faz cada botão do filtro rápido do painel de seções.</summary>
    public static string DescricaoFiltro(FiltroSituacao f) => f switch
    {
        FiltroSituacao.NaoAtende => "Mostra só os itens que não atendem.",
        FiltroSituacao.FaltaComprovar => "Mostra só os itens que ainda faltam comprovar.",
        FiltroSituacao.Divergentes => "Mostra só os itens com divergência entre os documentos.",
        FiltroSituacao.Atende => "Mostra só os itens que atendem.",
        _ => "Mostra todos os itens, de qualquer situação.",
    };

    /// <summary>O título da dica: o nome e, se houver, o atalho entre parênteses ("Abrir (Ctrl+O)").</summary>
    public static string Titulo(string nome, string? atalho) => string.IsNullOrEmpty(atalho) ? nome : $"{nome} ({atalho})";

    /// <summary>O atalho do comando no módulo, como o usuário lê ("Ctrl+O", "Alt+↑"), ou null.</summary>
    public static string? Atalho(string id, Modulo m)
    {
        if (m == Modulo.Correio && id == ComandosApp.CorreioPesquisar) return "Ctrl+K ou Ctrl+F";
        // Em Processos, o mesmo Ctrl+O vale para os dois botões de abrir, conforme o tipo selecionado.
        if (m == Modulo.Processos && id == ComandosApp.ProcessosAbrirRelatorio) id = ComandosApp.ProcessosAbrirArquivo;
        return Atalhos.Tecla(id, m) is { } t ? Atalhos.Legivel(t) : null;
    }

    /// <summary>A dica de um comando: o nome (o texto completo do botão), o atalho do módulo e a descrição da tabela. O motivo (botão
    /// desabilitado) entra como terceira linha só quando é diferente da descrição.</summary>
    public static TextoDica DoComando(string id, string nome, Modulo m, string? motivo = null)
    {
        var descricao = Descricao(id);
        return new TextoDica(Titulo(nome, Atalho(id, m)), descricao, Normalizar(motivo, descricao));
    }

    /// <summary>Uma dica livre (botões das páginas): título, descrição e, se houver, motivo.</summary>
    public static TextoDica Livre(string nome, string descricao, string? atalho = null, string? motivo = null) =>
        new(Titulo(nome, atalho), descricao, Normalizar(motivo, descricao));

    static string? Normalizar(string? motivo, string descricao) =>
        string.IsNullOrWhiteSpace(motivo) || string.Equals(motivo.Trim(), descricao, StringComparison.Ordinal) ? null : motivo.Trim();
}
