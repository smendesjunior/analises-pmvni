// Os controles são criados e substituídos durante o uso. Um balão por documento atende a todos.
(() => {
  "use strict";
  // Os recursos são servidos nos hosts virtuais locais (a folha do despacho, em folha.pmvni.invalid).
  if (!(location.href === "about:blank" && window === top) &&
      !/^https:\/\/(cad|pdf|visor|seletor|doc|folha)\.pmvni\.invalid$/.test(location.origin)) return;

  const descricoes = {
    thumb: "Mostra ou oculta as miniaturas das páginas do PDF.",
    prev: "Volta uma página no PDF em exibição.",
    next: "Avança uma página no PDF em exibição.",
    out: "Diminui o zoom para mostrar mais da prancha.",
    plus: "Aumenta o zoom para ver detalhes da prancha.",
    fit: "Ajusta o zoom à largura disponível na janela.",
    rotate: "Gira a visualização da prancha em um quarto de volta.",
    search: "Localiza no PDF o texto digitado.",
    back: "Volta ao resultado anterior da busca.",
    forward: "Avança até o próximo resultado da busca.",
    primary: "Mostra o projeto principal na área de leitura.",
    ref: "Mostra o arquivo de referência para comparar com o principal.",
    snap: "Ativa ou desativa a atração dos pontos de medição pelos vértices do desenho.",
    add: "Permite reunir mais de uma região na mesma seleção.",
    clear: "Remove as regiões selecionadas na prancha.",
    overlay: "Coloca as duas pranchas uma sobre a outra para comparar os desenhos.",
    align: "Usa pontos correspondentes para alinhar as duas pranchas.",
    reset: "Restaura o alinhamento inicial das pranchas.",
    close: "Fecha a sobreposição e volta à leitura do PDF.",
    "Usar nova escala": "Substitui a escala usada nas medições desta página.",
    "Manter anterior": "Continua usando a escala anterior nas medições.",
    openEmpty: "Escolhe um desenho DWG ou DXF no computador.",
    run: "Executa a conferência com os dados informados.",
    adjust: "Volta ao formulário para corrigir os dados e refazer a conferência.",
    Inserir: "Adiciona o texto ao desenho com a altura informada.",
    "Aplicar alteração": "Atualiza o texto da entidade selecionada.",
    Mover: "Desloca a seleção pelas distâncias informadas nos dois eixos.",
    "Enviar ao relatório": "Inclui o texto revisado como item do relatório.",
    "Enviar ao despacho": "Inclui o texto revisado como exigência do despacho.",
    Cancelar: "Fecha a janela sem aplicar as alterações.",
    home: "Ajusta a vista 3D para mostrar todo o município.",
    far: "Afasta a câmera para mostrar uma área maior.",
    near: "Aproxima a câmera para examinar detalhes do terreno.",
    lot: "Leva a câmera até o lote selecionado.",
    pano: "Consulta as imagens de rua disponíveis para a seleção.",
    abrirLugares: "Pesquisa e filtra os lugares cadastrados no mapa.",
    fecharLugares: "Fecha a lista de lugares e volta ao mapa.",
    "Fechar identificação": "Oculta a ficha do lugar selecionado.",
    "Mostrar mais": "Exibe o próximo grupo de lugares encontrados.",
    "Ver no 2D": "Localiza este lugar no mapa em duas dimensões.",
    "Ver no 3D": "Localiza este lugar na vista tridimensional.",
    colorirZonas: "Distingue as zonas do município por cor ou restaura o mapa sem essa camada.",
    colorirBairros: "Usa cores para distinguir os bairros ou desativa essa camada.",
    mais: "Aumenta a escala do mapa para mostrar mais detalhes.",
    menos: "Reduz a escala do mapa para mostrar uma área maior.",
    tudo: "Enquadra os limites do município no mapa.",
    aoLote: "Posiciona o lote selecionado no centro do mapa.",
    terreno: "Permite desenhar o contorno do terreno para gerar o relatório.",
    medir: "Marque os pontos no mapa e clique duas vezes para concluir a medição.",
    menuDespacho: "Abre o menu de ações disponíveis para o despacho.",
    ia: "Aplica a instrução da IA ao trecho selecionado.",
    colar: "Insere no cursor o conteúdo da área de transferência.",
    copiar: "Copia a seleção para a área de transferência.",
    recortar: "Remove o trecho selecionado e o guarda para colar em outro lugar.",
    colarTexto: "Insere só o texto, sem a formatação de origem.",
    pincel: "Copia a formatação atual para a próxima seleção.",
    undo: "Reverte a alteração mais recente no texto.",
    redo: "Reaplica a última alteração desfeita.",
    localizar: "Procura palavras ou frases no despacho.",
    substituir: "Localiza um trecho e permite trocá-lo por outro.",
    crescer: "Aumenta o tamanho das letras do trecho selecionado.",
    encolher: "Reduz o tamanho das letras do trecho selecionado.",
    popCaixa: "Escolhe como combinar maiúsculas e minúsculas na seleção.",
    removeFormat: "Retira os estilos aplicados ao texto selecionado.",
    bold: "Aplica ou remove o negrito no texto.",
    italic: "Inclina o texto selecionado ou remove o itálico.",
    underline: "Adiciona ou retira uma linha sob o texto.",
    strikeThrough: "Mostra ou remove uma linha no meio das letras.",
    subscript: "Posiciona os caracteres abaixo da linha do texto, como em H₂O.",
    superscript: "Eleva os caracteres acima da linha do texto, como em m².",
    marcaAplicar: "Destaca o fundo da seleção com a última cor escolhida.",
    corAplicar: "Aplica às letras a última cor escolhida.",
    popMarca: "Escolhe a cor de destaque do fundo do texto.",
    popCor: "Abre a paleta de cores para as letras.",
    insertUnorderedList: "Organiza os parágrafos em uma lista com marcadores.",
    insertOrderedList: "Numera os parágrafos em sequência.",
    marcas: "Mostra ou oculta os sinais de parágrafo e os campos editáveis.",
    justifyLeft: "Alinha o parágrafo à margem esquerda.",
    justifyCenter: "Posiciona o parágrafo no centro entre as margens.",
    justifyRight: "Alinha o parágrafo à margem direita.",
    justifyFull: "Distribui as palavras para alinhar o texto às duas margens.",
    selTudo: "Seleciona todo o texto do campo em edição.",
    pendencia: "Leva o cursor ao próximo campo que falta preencher.",
    table: "Cria uma tabela de duas linhas e duas colunas na posição do cursor.",
    popTabela: "Define o número de linhas e colunas da nova tabela.",
    popSimbolos: "Escolhe um caractere especial para inserir no texto.",
    popData: "Permite escolher o formato da data de hoje e inseri-la no texto.",
    quebra: "Começa outra linha sem criar um novo parágrafo.",
    extenso: "Escreve por extenso o número selecionado ou anterior ao cursor.",
    exigencia: "Acrescenta uma exigência logo abaixo da atual.",
    restaurar: "Repõe o conteúdo original do campo em edição.",
    up: "Coloca a exigência antes da anterior.",
    down: "Coloca a exigência depois da próxima.",
    descartar: "Elimina as edições do rascunho e restaura o conteúdo de origem.",
    ortografia: "Ativa ou desativa o destaque de palavras com possíveis erros.",
    autocorrecao: "Corrige acentos, maiúsculas e abreviações comuns durante a digitação.",
    verificar: "Procura palavras repetidas, espaços extras e campos incompletos.",
    contar: "Mostra a contagem de páginas, palavras, caracteres e parágrafos.",
    atalhos: "Mostra as teclas de acesso aos comandos do editor de despachos.",
    zoomMenos: "Diminui a página na tela sem mudar a impressão.",
    zoomMais: "Amplia a página na tela sem mudar a impressão.",
    zoom100: "Restaura a visualização em 100%.",
    zoomLargura: "Ajusta o zoom à largura da área de leitura.",
    zoomPagina: "Ajusta o zoom para exibir a folha inteira.",
    navegacao: "Mostra ou oculta a lista de trechos do despacho.",
    recolher: "Alterna entre a faixa de comandos aberta e a exibição só das abas.",
    linhaAcima: "Cria uma linha antes da linha atual.",
    linhaAbaixo: "Cria uma linha depois da linha atual.",
    colEsq: "Acrescenta uma coluna antes da coluna atual.",
    colDir: "Acrescenta uma coluna depois da coluna atual.",
    delLinha: "Remove a linha atual e o conteúdo de suas células.",
    delCol: "Remove a coluna atual e o conteúdo de suas células.",
    delTabela: "Remove a tabela inteira e todos os seus dados.",
    ant: "Volta à ocorrência anterior do texto procurado.",
    prox: "Avança até a próxima ocorrência do texto procurado.",
    fechar: "Fecha a barra de pesquisa e substituição.",
    um: "Troca apenas a ocorrência atual pelo texto informado.",
    todos: "Troca todas as ocorrências encontradas nos campos editáveis.",
    corrigirEspacos: "Remove os espaços excedentes apontados na revisão.",
    inserirCampo: "Recoloca a marca do campo obrigatório na posição do cursor.",
    aplicarFrase: "Atualiza a frase e mantém o valor do campo vinculado à folha.",
    "Editar parágrafo inteiro": "Permite reescrever o parágrafo ao redor dos campos de preenchimento.",
    Preencher: "Insere o valor informado no campo pendente.",
    Fechar: "Fecha este painel e volta ao documento.",
    "Excluir exigência": "Remove a exigência atual do despacho.",
    "Mais comandos…": "Abre o menu de ações do despacho."
  };

  const comandosDoMenu = {
    Recortar: "recortar", Copiar: "copiar", Colar: "colar", "Colar somente o texto": "colarTexto",
    "Selecionar tudo": "selTudo", "Inserir linha abaixo": "linhaAbaixo", "Inserir coluna à direita": "colDir",
    "Excluir linha": "delLinha", "Excluir coluna": "delCol", "Excluir tabela": "delTabela",
    "Nova exigência abaixo": "exigencia", "Mover para cima": "up", "Mover para baixo": "down",
    "Restaurar o texto original": "restaurar", "Próximo campo a preencher": "pendencia", "Descartar rascunho…": "descartar"
  };

  // O despacho usa title também para instruções longas. Só o nome e o atalho ficam no cabeçalho.
  const nomesCurtos = {
    pincel: "Pincel de formatação", marcas: "Marcas de parágrafo", pendencia: "Próximo campo a preencher",
    recolher: "Recolher ou fixar a faixa", autocorrecao: "Autocorreção", verificar: "Revisar texto",
    descartar: "Descartar rascunho", extenso: "Número por extenso", contar: "Contar palavras",
    exigencia: "Nova exigência", selTudo: "Selecionar tudo", zoom100: "Tamanho real"
  };

  function dica(b, tituloSalvo) {
    const d = b.dataset;
    const conteudo = b.querySelector("span + kbd") ? b.firstElementChild : b;
    const texto = (conteudo.innerText ?? conteudo.textContent).trim().replace(/\s+/g, " ").replace(/ ▾$/, "");
    const rotulo = b.getAttribute("aria-label");
    const titulo = (b.getAttribute("title") || tituloSalvo || "").trim();
    const nome = rotulo || texto || titulo;
    const obter = chave => Object.hasOwn(descricoes, chave) ? descricoes[chave] : null;
    if (b.matches(".pmvni-marca-excl")) return [texto, "Mostra o item retirado do relatório para que você possa revisá-lo."];
    if (b.matches("[data-n]")) return [nome, titulo || "Abre esta página na área de leitura do PDF."];
    if (b.matches("[role=option]")) return [nome, "Localiza este lote no mapa."];
    if (b.matches("#modo3d")) return [titulo, b.getAttribute("aria-pressed") === "true" ?
      "Retorna à planta do município." : "Mostra o relevo e as edificações em três dimensões."];
    if (b.matches("#aplicarDocumento")) return [texto, texto.startsWith("Cancel") ?
      "Interrompe a revisão do documento pela IA." : "Aplica a instrução da IA ao despacho completo."];
    if (d.tab) return [nome, "Mostra os comandos da aba " + nome + "."];
    if (d.caixa) return [nome, "Altera as maiúsculas e minúsculas do trecho selecionado conforme o exemplo."];
    if (d.cor) return [nome, "Aplica esta cor às letras selecionadas."];
    if (d.marca) return [nome, d.marca === "transparent" ? "Retira o destaque do trecho selecionado." : "Aplica esta cor ao fundo da seleção."];
    if (d.texto) return [nome, "Insere " + nome + " na posição do cursor."];
    if (d.exigencia) return [nome, "Abre o preenchimento desta exigência."];
    if (d.bolinhas != null) return [nome, d.bolinhas === "true" ?
      "Troca a numeração de todas as exigências por marcadores, mantendo a ordem." :
      "Numera as exigências em sequência, da primeira à última."];
    if (b.matches("#navegacao button")) return [nome, "Vai até este trecho no despacho."];
    if (b.matches("#achadosTexto button")) return [b.firstElementChild.innerText, "Localiza no texto o ponto indicado pela revisão."];
    if (b.matches(".sugestao")) return [nome, "Substitui a palavra por esta sugestão do corretor."];
    if (b.matches("[role=menuitem]")) {
      const tecla = b.querySelector("kbd")?.textContent;
      const descricao = obter(comandosDoMenu[texto]) || obter(texto) ||
        (texto.startsWith("Ocultar") ? "Retira este conteúdo da versão final sem apagar o texto." :
          texto.startsWith("Incluir") ? "Volta a mostrar este conteúdo na versão final." : "Abre a edição deste campo.");
      return [tecla ? texto + " (" + tecla + ")" : texto, descricao];
    }

    const comando = d.action || d.cmd || d.pop || d.tabOp || d.b || b.id;
    const conhecido = obter(comando);
    if (conhecido) {
      // As ferramentas sem rótulo visível usam o nome acessível, incluindo o atalho de teclado.
      const atalho = titulo.match(/\((?:Ctrl|Shift|Alt|Enter|F\d|Esc).*\)$/)?.[0];
      const curto = nomesCurtos[comando] || (!rotulo && titulo && texto.length <= 2 ? titulo : nome);
      return [atalho && !curto.endsWith(atalho) ? curto + " " + atalho : curto, conhecido];
    }
    if (texto === "×" && titulo) return [titulo, "Retira a entidade da seleção sem excluí-la do desenho."];
    if (titulo && titulo !== nome) return [nome, titulo];
    if (obter(nome)) return [nome, obter(nome)];
    if (b.matches("#listaLugares button, .acaoLugar")) return [b.querySelector("div")?.firstChild.textContent || nome, "Mostra a ficha e a localização deste lugar."];
    if (b.closest("#edicaoDialogo")) return [nome, nome === "Girar" ?
      "Gira a seleção pelo ângulo informado em torno do ponto marcado." :
      "Cria uma cópia da seleção com o deslocamento informado."];
    return [nome, b.closest("dialog") ? "Confirma os dados informados nesta janela." : "Executa esta ação na seleção atual."];
  }

  let alvo, balao, tituloAnterior, espera;
  const visivel = b => b.isConnected && b.getClientRects().length && getComputedStyle(b).visibility === "visible";
  const tamanho = new ResizeObserver(() => {
    if (alvo && !visivel(alvo)) fechar();
  });

  function criar() {
    const estilo = document.createElement("style");
    estilo.textContent = `
      #dica-pmvni {
        position:fixed; inset:auto; margin:0; padding:9px 13px; box-sizing:border-box;
        width:max-content; max-width:min(286px,100vw - 16px); max-height:calc(100vh - 16px);
        pointer-events:none; user-select:none; text-align:left; overflow:hidden;
        font:12.5px/1.42 "Segoe UI",sans-serif; white-space:normal; overflow-wrap:anywhere;
        color:#48484b; background:white; border:1px solid #00000012; border-radius:10px;
        box-shadow:0 3px 18px #0002,0 1px 4px #0001; z-index:2147483647;
      }
      #dica-pmvni strong { display:block; font:600 14px/1.35 "Segoe UI",sans-serif; color:#202024; margin:0 0 3px; }
      @media(prefers-color-scheme:dark) {
        #dica-pmvni { color:#dedee3; background:#323236; border-color:#ffffff1c; box-shadow:0 4px 18px #0005; }
        #dica-pmvni strong { color:white; }
      }
      @media(forced-colors:active) { #dica-pmvni { border-color:CanvasText; } }
      @media print { #dica-pmvni { display:none !important; } }`;
    document.head.append(estilo);
    balao = document.createElement("div");
    balao.id = "dica-pmvni";
    balao.setAttribute("role", "tooltip");
    balao.setAttribute("popover", "manual");
    balao.append(document.createElement("strong"), document.createTextNode(""));
  }

  function fechar() {
    if (!alvo) return;
    clearTimeout(espera);
    espera = null;
    if (tituloAnterior && !alvo.getAttribute("title")) alvo.setAttribute("title", tituloAnterior);
    tamanho.disconnect();
    balao?.remove();
    alvo = null;
  }

  function mostrar(b, aguardar = false) {
    if (b === alvo && (aguardar || !espera)) return;
    fechar();
    // A folha já exibe explicações e atalhos. Um balão no item em foco cobre
    // o próximo comando e pode repetir a descrição inteira como título.
    if (b.matches('.popup [role="menuitem"], [data-pop][aria-expanded="true"]')) return;
    alvo = b;
    tituloAnterior = b.getAttribute("title");
    // Impeça a dica nativa imediatamente, preservando o nome dos botões sem texto.
    // Ao cruzar uma faixa não leia innerText nem observe o layout de cada comando.
    if (tituloAnterior) {
      if (!b.hasAttribute("aria-label") && !b.textContent.trim()) b.setAttribute("aria-label", tituloAnterior);
      b.setAttribute("title", "");
    }
    if (aguardar) espera = setTimeout(() => abrir(b), 450);
    else abrir(b);
  }

  function abrir(b) {
    if (b !== alvo) return;
    espera = null;
    if (!visivel(b)) return fechar();
    const [nome, descricao] = dica(b, tituloAnterior);
    if (!nome) return fechar();
    if (!balao) criar();
    b.setAttribute("aria-description", descricao);
    balao.firstChild.textContent = nome;
    balao.lastChild.textContent = descricao;
    tamanho.observe(b);
    balao.style.maxWidth = "";
    (b.closest("dialog[open]") || document.body).append(balao);
    balao.showPopover?.();
    const a = b.getBoundingClientRect();
    let t = balao.getBoundingClientRect();
    const limitar = (v, max) => Math.max(8, Math.min(v, max - 8));
    let x = limitar(a.left + (a.width - t.width) / 2, innerWidth - t.width), y;
    if (a.bottom + 16 + t.height <= innerHeight) y = a.bottom + 8;
    else if (a.top >= t.height + 16) y = a.top - 8 - t.height;
    else {
      // Na janela baixa, tente a lateral mais livre. Preserve o botão se a dica não couber.
      const direita = innerWidth - a.right;
      const largura = Math.max(direita, a.left) - 16;
      if (largura < 80) return fechar();
      balao.style.maxWidth = Math.min(largura, t.width) + "px";
      t = balao.getBoundingClientRect();
      x = direita >= a.left ? a.right + 8 : a.left - t.width - 8;
      y = limitar(a.top + (a.height - t.height) / 2, innerHeight - t.height);
    }
    if (t.width + 16 > innerWidth || balao.scrollHeight > balao.clientHeight) return fechar();
    balao.style.left = x + "px";
    balao.style.top = y + "px";
  }

  const botao = e => e.target.closest?.("button, [role=button]");
  document.addEventListener("pointerover", e => {
    const b = botao(e);
    if (b && !b.contains(e.relatedTarget) && !e.buttons && e.pointerType !== "touch") mostrar(b, true);
  }, true);
  document.addEventListener("focusin", e => {
    const b = botao(e);
    if (b?.matches(":focus-visible")) mostrar(b);
  }, true);
  for (const tipo of ["pointerout", "focusout"]) document.addEventListener(tipo, e => {
    if (alvo?.contains(e.target) && !alvo.contains(e.relatedTarget)) fechar();
  }, true);
  for (const tipo of ["pointerdown", "pointercancel", "click", "scroll", "close"]) document.addEventListener(tipo, fechar, true);
  document.addEventListener("keydown", e => { if (e.key === "Escape") fechar(); }, true);
  window.addEventListener("resize", fechar);
  window.addEventListener("blur", fechar);
})();
