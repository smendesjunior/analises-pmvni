namespace Pmvni.App;

/// <summary>Estilo das páginas internas da sessão de e-mail incorporada. O tema vem do Editor.</summary>
internal static class EstiloPaginasDoCorreio
{
    // A aba de correio também pode estar mostrando outra pasta. O atalho fica
    // fora da rolagem das abas e volta à Entrada sem fechar a pesquisa ou a mensagem.
    internal const string BarraDeAbas = """
            Services.obs.addObserver(doc => {
              if (doc.documentURI !== "chrome://messenger/content/messenger.xhtml") return;
              const janela = doc.defaultView;
              janela.addEventListener("load", () => {
                const barra = doc.getElementById?.("tabs-toolbar");
                if (!barra || doc.getElementById("pm-entrada")) return;
                const botao = doc.createElementNS("http://www.w3.org/1999/xhtml", "button");
                botao.id = "pm-entrada";
                botao.type = "button";
                botao.textContent = "← Entrada";
                botao.title = "Voltar à caixa de entrada";
                function abrirEntrada(focar) {
                  const abas = doc.getElementById("tabmail");
                  const correio = abas?.tabInfo?.find(aba => aba.mode.name === "mail3PaneTab");
                  if (!correio || abas.globalOverlay) return;
                  const servidor = abas.currentAboutMessage?.gMessage?.folder?.server ??
                    abas.currentAbout3Pane?.gFolder?.server;
                  if (abas.currentTabInfo !== correio) abas.switchToTab(correio);
                  const painel = abas.currentAbout3Pane;
                  if (!painel) return;
                  const caixa = raiz => raiz?.getFolderWithFlags(Ci.nsMsgFolderFlags.Inbox);
                  const entrada = caixa((servidor ?? painel.gFolder?.server)?.rootFolder) ??
                    caixa(ChromeUtils.importESModule("resource:///modules/MailServices.sys.mjs")
                      .MailServices.accounts.defaultAccount?.incomingServer?.rootFolder);
                  if (!entrada) return;
                  if (painel.gFolder?.URI !== entrada.URI) painel.displayFolder(entrada);
                  else {
                    const lista = painel.document.getElementById("threadTree");
                    if (lista) {
                      if (lista.selectedIndices.length) lista.selectedIndices = [];
                      if (focar) lista.focus();
                    }
                  }
                }
                botao.addEventListener("click", () => abrirEntrada(true));
                // O atalho original da extensão só muda de espaço e pode voltar à central da conta.
                // Interceptar F13 antes dela, sem tomar o foco do Editor ao reabrir o módulo.
                janela.addEventListener("keydown", evento => {
                  if (!evento.isTrusted || evento.keyCode !== 124 || evento.altKey || evento.ctrlKey ||
                      evento.metaKey || evento.shiftKey) return;
                  evento.preventDefault();
                  evento.stopImmediatePropagation();
                  if (!evento.repeat) abrirEntrada(false);
                }, true);
                barra.prepend(botao);
              }, { once: true });
            }, "document-element-inserted");
        """;

    // O complemento monta o cabeçalho depois do load e então marca a raiz.
    // Mantemos os próprios resultados e eventos, inclusive o realce da busca.
    internal const string ColunasDaPesquisa = """
            Services.obs.addObserver(doc => {
              if (doc.documentURI !== "chrome://messenger/content/glodaFacetView.xhtml") return;
              const janela = doc.defaultView;
              janela.addEventListener("load", () => {
                function alinhar() {
                  const colunas = doc.querySelector(".pmvni-search-columns");
                  if (colunas?.children.length !== 3) return;
                  const [autor, assunto] = colunas.children;
                  const etiqueta = doc.createElementNS("http://www.w3.org/1999/xhtml", "span");
                  autor.textContent = "Remetente";
                  assunto.textContent = "Assunto / mensagem";
                  etiqueta.textContent = "Responsável / etiqueta";
                  colunas.insertBefore(etiqueta, assunto);
                }
                new janela.MutationObserver(alinhar).observe(doc.documentElement,
                  { attributes: true, attributeFilter: ["data-pmvni-gloda"] });
                alinhar();

                // O menu da Entrada opera sobre gDBView. Na pesquisa essa seleção
                // pode pertencer a outra aba. Usar o cabeçalho real do resultado.
                janela.addEventListener("contextmenu", evento => {
                  const linha = evento.target.closest?.("facet-result-message.message");
                  if (!linha || evento.defaultPrevented) return;
                  const principal = janela.FacetContext?.rootWin;
                  const raiz = principal?.document;
                  const paineis = raiz?.getElementById("mainPopupSet");
                  if (!paineis) return;
                  const mensagem = linha.message;
                  const cab = mensagem?.folderMessage;
                  if (!cab?.folder) return;
                  const pasta = cab.folder;
                  const uri = pasta.URI, chave = cab.messageKey, id = cab.messageId;
                  const xul = tipo => raiz.createXULElement(tipo);
                  const anterior = raiz.getElementById("pm-pesquisa-menu");
                  anterior?.hidePopup();
                  const menu = xul("menupopup");
                  menu.id = "pm-pesquisa-menu";
                  menu.setAttribute("aria-label", "Ações da mensagem");
                  const separar = pai => pai.append(xul("menuseparator"));
                  function opcao(pai, acao, nome, executar) {
                    const item = xul("menuitem");
                    item.setAttribute("data-acao", acao);
                    item.setAttribute("label", nome);
                    item.addEventListener("command", async () => {
                      try {
                        // O filtro, a pasta e até a chave da mensagem podem mudar
                        // enquanto o menu está aberto. Nunca usar outra seleção.
                        const atual = mensagem.folderMessage;
                        if (!linha.isConnected || linha.message !== mensagem ||
                            atual?.folder?.URI !== uri || atual.messageKey !== chave ||
                            atual.messageId !== id) return;
                        await executar(atual);
                      } catch (erro) {
                        Cu.reportError(erro);
                        Services.prompt.alert(principal, "Pesquisa de e-mail",
                          "Não foi possível concluir a ação. Atualize a pesquisa e confira a mensagem na pasta de origem.");
                      }
                    });
                    pai.append(item);
                    return item;
                  }
                  opcao(menu, "abrir", "Abrir em nova aba", h => principal.OpenMessageInNewTab(h, { background: false }));
                  opcao(menu, "conversa", "Abrir conversa", () => janela.FacetContext.showConversationInTab(linha, false));
                  opcao(menu, "pasta", "Mostrar na pasta de origem", h => principal.MsgDisplayMessageInFolderTab(h));
                  separar(menu);
                  function compor(acao, nome, tipo) {
                    opcao(menu, acao, nome, h => principal.ComposeMessage(Ci.nsIMsgCompType[tipo],
                      Ci.nsIMsgCompFormat.Default, h.folder, [h.folder.getUriForMsg(h)]));
                  }
                  compor("responder", "Responder", "ReplyToSender");
                  compor("todos", "Responder a todos", "ReplyAll");
                  compor("encaminhar", "Encaminhar", "ForwardInline");
                  separar(menu);
                  const ler = !cab.isRead;
                  opcao(menu, "leitura", ler ? "Marcar como lida" : "Marcar como não lida", h => {
                    h.folder.markMessagesRead([h], ler);
                    if (ler) linha.removeAttribute("unread");
                    else linha.setAttribute("unread", "true");
                  });
                  const estrela = !cab.isFlagged;
                  opcao(menu, "estrela", estrela ? "Adicionar estrela" : "Remover estrela", h => {
                    h.folder.markMessagesFlagged([h], estrela);
                    if (estrela) linha.star.setAttribute("starred", "true");
                    else linha.star.removeAttribute("starred");
                  });

                  // Gloda não redesenha a linha ao alterar as etiquetas. Atualizar
                  // só os marcadores, preservando os realces e os anexos da busca.
                  const chaves = h => new Set(h.getStringProperty("keywords").split(" "));
                  const servico = janela.MailServices.tags;
                  const aplicadas = chaves(cab);
                  const etiquetas = servico.getAllTags().filter(t =>
                    aplicadas.has(t.key) || !t.ordinal?.includes("~AUTOTAG"));
                  function mostrarEtiquetas(h) {
                    const ativas = chaves(h);
                    linha.tags.replaceChildren();
                    for (const t of servico.getAllTags()) {
                      if (!ativas.has(t.key)) continue;
                      const selo = doc.createElementNS("http://www.w3.org/1999/xhtml", "span");
                      selo.className = "message-tag";
                      selo.textContent = t.tag;
                      if (t.color) selo.style.backgroundColor = t.color;
                      linha.tags.append(selo);
                    }
                  }
                  if (etiquetas.length) {
                    const grupo = xul("menu"), lista = xul("menupopup");
                    grupo.setAttribute("label", "Aplicar etiqueta");
                    grupo.setAttribute("data-acao", "etiquetas");
                    lista.id = "pm-pesquisa-etiquetas";
                    grupo.append(lista);
                    menu.append(grupo);
                    for (const t of etiquetas) {
                      const retirar = aplicadas.has(t.key);
                      const item = opcao(lista, "etiqueta", t.tag, h => {
                        if (retirar) h.folder.removeKeywordsFromMessages([h], t.key);
                        else h.folder.addKeywordsToMessages([h], t.key);
                        mostrarEtiquetas(h);
                      });
                      item.setAttribute("type", "checkbox");
                      item.setAttribute("value", t.key);
                      if (retirar) item.setAttribute("checked", "true");
                      if (t.color) item.style.color = t.color;
                    }
                    const remover = etiquetas.filter(t => aplicadas.has(t.key)).map(t => t.key);
                    if (remover.length) {
                      separar(lista);
                      opcao(lista, "limpar", "Remover todas as etiquetas", h => {
                        h.folder.removeKeywordsFromMessages([h], remover.join(" "));
                        mostrarEtiquetas(h);
                      });
                    }
                  }
                  const fechar = () => menu.hidePopup();
                  menu.addEventListener("popuphidden", e => {
                    if (e.target !== menu) return;
                    janela.removeEventListener("pagehide", fechar);
                    linha.removeAttribute("data-pm-menu");
                    menu.remove();
                  });
                  paineis.append(menu);
                  janela.addEventListener("pagehide", fechar, { once: true });
                  linha.setAttribute("data-pm-menu", "true");
                  evento.preventDefault();
                  evento.stopPropagation();
                  menu.openPopupAtScreen(evento.screenX, evento.screenY, true);
                }, true);
              }, { once: true });
            }, "document-element-inserted");
        """;

    // O Thunderbird lê o nome da conta por nameLabel.textContent. Os dois trechos
    // continuam concatenados, sem espaços ou quebras no valor usado por ele.
    internal const string EnderecosDasContas = """
            Services.obs.addObserver(doc => {
              if (!["about:3pane", "chrome://messenger/content/about3Pane.xhtml"]
                  .includes(doc.documentURI.split(/[?#]/)[0])) return;
              doc.addEventListener("DOMContentLoaded", () => {
                const arvore = doc.getElementById("folderTree");
                if (!arvore) return;
                const janela = doc.defaultView;
                const contas = "li[data-server-type]";
                function separar(conta) {
                  if (!["imap", "pop3", "ews", "graph"].includes(conta?.dataset.serverType)) return;
                  const nome = conta.nameLabel;
                  if (!nome || nome.childElementCount) return;
                  const partes = /^([^\s@<>]+)(@[^\s@<>]+)$/.exec(nome.textContent);
                  if (!partes) return;
                  function linha(texto) {
                    const el = doc.createElementNS("http://www.w3.org/1999/xhtml", "span");
                    el.className = "pm-linha-endereco";
                    el.textContent = texto;
                    return el;
                  }
                  nome.replaceChildren(linha(partes[1]), linha(partes[2]));
                }
                arvore.querySelectorAll(contas).forEach(separar);
                // A árvore troca os ramos ao mudar de modo e regrava o texto ao renomear.
                const observar = new janela.MutationObserver(mudancas => {
                  for (const m of mudancas) {
                    if (m.type === "attributes") separar(m.target);
                    if (m.target.classList?.contains("name")) {
                      separar(m.target.parentElement?.parentElement);
                      continue;
                    }
                    for (const el of m.addedNodes) {
                      if (el.nodeType !== 1) continue;
                      if (el.matches(contas)) separar(el);
                      el.querySelectorAll(contas).forEach(separar);
                    }
                  }
                });
                observar.observe(arvore, { childList: true, subtree: true, attributeFilter: ["data-server-type"] });
                janela.addEventListener("unload", () => observar.disconnect(), { once: true });
              }, { once: true });
            }, "document-element-inserted");
        """;

    // A janela do e-mail pode receber o foco só depois do primeiro clique. Nessa transição
    // o Gecko pode recusar openPopup sem erro e o Cartões Fluent já consumiu o clique.
    internal const string MenuDeContas = """
            Services.obs.addObserver(doc => {
              if (!["about:accountsettings", "chrome://messenger/content/AccountManager.xhtml"]
                  .includes(doc.documentURI.split(/[?#]/)[0])) return;
              const janela = doc.defaultView;
              // Observar antes da captura do complemento no documento, sem impedir a abertura normal.
              janela.addEventListener("click", evento => {
                if (evento.button !== 0 || evento.defaultPrevented) return;
                const botao = evento.target.closest?.("#accountTreeCreateAccount");
                if (!botao || botao.disabled) return;
                const menu = doc.getElementById("accountAddPopup");
                if (menu?.state !== "closed") return;

                const espera = new janela.AbortController();
                const cancelar = () => espera.abort();
                const opcoes = { capture: true, signal: espera.signal };
                for (const tipo of ["pointerdown", "keydown", "pagehide", "visibilitychange"])
                  janela.addEventListener(tipo, cancelar, opcoes);
                menu.addEventListener("popupshown", cancelar, opcoes);

                // No máximo uma nova tentativa, só enquanto o usuário aguarda este menu.
                const limite = Date.now() + 500;
                function conferir() {
                  if (espera.signal.aborted) return;
                  if (menu.state !== "closed" || !botao.isConnected || botao.disabled || doc.hidden ||
                      Date.now() > limite) return cancelar();
                  if (!doc.hasFocus()) return janela.requestAnimationFrame(conferir);
                  cancelar();
                  menu.openPopup(botao, { position: "after_start", triggerEvent: evento });
                }
                janela.requestAnimationFrame(conferir);
              }, true);
            }, "document-element-inserted");
        """;

    // O pacote pode recorrer ao inglês quando faltam mensagens no catálogo pt-BR.
    // Só altera legendas estáticas da página interna, inclusive nos painéis criados sob demanda.
    internal const string Legendas = """
            const legendas = new Map(Object.entries({
              "qr-export-pane-header-mobile": "Exportar para dispositivo móvel",
              "qr-export-description-email-accounts": "Use um código QR para transferir suas contas de e-mail deste computador para o Thunderbird no celular.",
              "qr-export-get-app-google-play": ["", "Baixar o Thunderbird no Google Play", ""],
              "qr-export-select-accounts-title": "Selecione as contas para exportar",
              "qr-export-missing-accounts-support": ["Só é possível selecionar contas compatíveis com o Thunderbird para Android. ", "Ver tipos de conta compatíveis", ""],
              "qr-export-passwords-legend": "Senhas",
              "qr-export-include-passwords-label": "Incluir as senhas das contas no código QR",
              "qr-export-web-sign-in-note": ["", "Atenção.", " Contas com acesso pela web, como Gmail ou Yahoo, exigem nova autenticação no celular."],
              "qr-export-private-transfer-note": ["", "Transferência privada.", " As configurações e senhas passam diretamente deste computador para o celular. A Mozilla não recebe nem armazena esses dados."],
              "qr-export-screen-privacy-tip": ["", "Proteja seus dados.", " Evite que outras pessoas vejam sua tela enquanto o código QR estiver visível."],
              "qr-export-start-export": "Exportar",
              "managed-by-organization-notice": "O Thunderbird é gerenciado pela sua organização.",
              "enable-autoscroll-label": "Ativar rolagem automática",
              "display-language-legend": "Idioma de exibição",
              "choose-display-language-description": "Escolha o idioma dos menus, mensagens e notificações do Thunderbird.",
              "system-settings-legend": "Configurações do sistema",
              "check-email-app-label": "Verificar ao iniciar se o Thunderbird é o aplicativo de e-mail padrão",
              "edit-defaults-apps-button": "Editar padrões…",
              "close-to-tray-label": "Ao fechar o Thunderbird, minimizar para a área de notificação",
              "start-in-tray-label": "Iniciar na área de notificação",
              "forward-messages-label": "Encaminhar mensagens",
              "forward-inline-label": "No corpo da mensagem",
              "as-attachment-label": "Como anexo",
              "add-file-type-label": "Adicionar o tipo de arquivo às mensagens anexadas",
              "autosave-draft-label": "Salvar rascunho automaticamente a cada",
              "auto-save-end": "minutos",
              "warn-on-send-accel-key": "Pedir confirmação ao enviar pelo teclado",
              "add-link-previews": "Adicionar prévias de links",
              "spellcheck-label": "Verificar a ortografia antes de enviar",
              "spellcheck-while-typing-label": "Verificar a ortografia enquanto digito",
              "window-layout-legend": "Organização da janela",
              "accent-color-selection-label": "Cor dos botões principais e dos destaques",
              "hide-titlebar-description": "Oculta a barra com o nome da janela para ganhar espaço na tela.",
              "hide-tabbar-single-tab-label": "Ocultar a barra de abas quando houver apenas uma aba",
              "auto-hide-tabbar-second-tab-description": "A barra reaparece ao abrir uma segunda aba.",
              "email-content": "Conteúdo do e-mail",
              "remote-content-images-label": "Permitir conteúdo remoto (imagens e estilos)",
              "remote-content-privacy-link": "Como o conteúdo remoto afeta a privacidade",
              "global-privacy-control-label": "Pedir aos sites que não vendam nem compartilhem meus dados pessoais",
              "passwords-registered-description": "O Thunderbird pode salvar as senhas das contas cadastradas.",
              "view-saved-passwords-button": "Ver senhas salvas…",
              "primary-password-session-description": "A senha principal protege todas as senhas e é solicitada uma vez por sessão.",
              "use-primary-password-label": "Usar senha principal",
              "spam-accounts-description": "Estas opções valem para todas as contas. Ajuste cada conta em Configurações de contas.",
              "spam-move-folder-label": "Mover para a pasta de spam",
              "default-message-list-legend": "Lista de mensagens padrão",
              "appearance-view-style-select": "Estilo de exibição",
              "appearance-radio-card-view": "Cartões",
              "appearance-radio-table": "Tabela",
              "card-view-options-legend": "Opções dos cartões",
              "table-view-legend": "Exibição em tabela"
            }));
            Services.obs.addObserver(doc => {
              if (!["about:preferences","chrome://messenger/content/preferences/preferences.xhtml"]
                  .includes(doc.documentURI.split(/[?#]/)[0])) return;
              doc.addEventListener("DOMContentLoaded", async () => {
                await doc.l10n?.ready;
                const w = doc.defaultView;
                if (!w || w.closed) return;
                const traduzir = el => {
                  const t = legendas.get(el.getAttribute("data-l10n-id"));
                  if (!t) return;
                  if (Array.isArray(t)) {
                    // Preserva o link ou o destaque original e altera apenas o texto estático ao redor.
                    const filho = el.firstElementChild;
                    if (el.childElementCount !== 1 || !filho.matches("a,strong")) return;
                    if (filho.textContent !== t[1]) filho.textContent = t[1];
                    if (el.textContent !== t.join("")) el.replaceChildren(t[0], filho, t[2]);
                  } else if (el.namespaceURI !== "http://www.w3.org/1999/xhtml" &&
                             ["button","checkbox","menuitem","radio"].includes(el.localName)) {
                    if (el.getAttribute("label") !== t) el.setAttribute("label", t);
                  } else if (el.hasAttribute("value") && el.localName === "label") {
                    if (el.getAttribute("value") !== t) el.setAttribute("value", t);
                  } else if (!el.childElementCount && el.textContent !== t) el.textContent = t;
                };
                const visitar = el => {
                  if (el.nodeType !== 1) return;
                  traduzir(el);
                  el.querySelectorAll("[data-l10n-id]").forEach(traduzir);
                };
                visitar(doc.documentElement);
                const obs = new w.MutationObserver(mudancas => {
                  for (const m of mudancas) {
                    traduzir(m.target);
                    m.addedNodes.forEach(visitar);
                  }
                });
                obs.observe(doc.documentElement, {childList:true,subtree:true,attributes:true,attributeFilter:["label"]});
                w.addEventListener("unload", () => obs.disconnect(), {once:true});
              }, {once:true});
            }, "document-element-inserted");
        """;

    internal const string Css = """
        /* A cor vem da própria etiqueta, inclusive nas contas de outros PCs.
           A barra de atribuição é independente do indicador de não lida. */
        @-moz-document url("about:3pane"), url("about:message"),
            url("chrome://messenger/content/about3Pane.xhtml"), url("chrome://messenger/content/aboutMessage.xhtml"),
            url("chrome://messenger/content/messenger.xhtml"), url("chrome://messenger/content/glodaFacetView.xhtml") {
          @media (forced-colors: none) {
            :root {
              --pm-nome-etiqueta: light-dark(#1d2731, #f9fbff);
              --pm-papel-etiqueta: light-dark(white, #20252b);
              --pm-filtro-etiqueta: light-dark(#ffffffcc, #20252bbd);
            }
            body#paneLayout #threadPane #threadTree[rows="thread-card"] tr.card-layout.fc-rich[style*="--fc-owner-line"] > td > .card-container {
              box-shadow: inset 4px 0 color-mix(in srgb, var(--fc-owner-line) 58%, white) !important;
            }
            #threadPane #threadTree .fc-tag { background-color: var(--tag-color) !important; }
            /* A Pesquisa e o cabeçalho recebem a cor original inline. A camada
               translúcida suaviza apenas o fundo sem reduzir a opacidade do texto. */
            :is(#threadPane #threadTree .fc-tag, #expandedtagsBox .tag, .message-tags .message-tag) {
              background-image: linear-gradient(var(--pm-filtro-etiqueta), var(--pm-filtro-etiqueta)) !important;
              color: var(--pm-nome-etiqueta) !important;
              border-color: color-mix(in srgb, currentColor 15%, transparent) !important;
            }
            #threadPane .fc-owner-strip button[data-owner]:not([data-owner=""]) {
              background: color-mix(in srgb, var(--fc-owner) 20%, var(--pm-papel-etiqueta)) !important;
              border-color: color-mix(in srgb, var(--fc-owner) 55%, var(--pm-papel-etiqueta)) !important;
              color: var(--pm-nome-etiqueta) !important;
            }
            #threadPane .fc-owner-strip button[data-owner]:not([data-owner=""]):is(:hover, [aria-pressed="true"]) {
              background: color-mix(in srgb, var(--fc-owner) 32%, var(--pm-papel-etiqueta)) !important;
            }
            #threadPane .fc-owner-strip button[data-owner]:not([data-owner=""])[aria-pressed="true"] {
              box-shadow: inset 0 -3px currentColor !important;
            }
            /* O item XUL recebe a cor inline. Preserve-a no pai para tingir
               o fundo e use tinta de alto contraste nos filhos, inclusive no ✓. */
            .fc-project-popup menuitem[style*="--fc-tag-ink"] {
              color: var(--fc-tag-ink) !important;
              border-inline-start-color: transparent !important;
            }
            :is(#mailContext-tagpopup, #hdrTagDropdown, #toolbarTagPopup, #tagMenu-tagpopup, #button-tagpopup, #pm-pesquisa-etiquetas)
              > menuitem[type="checkbox"][value][style*="color"],
            .fc-project-popup menuitem[style*="--fc-tag-ink"] {
              background-color: color-mix(in srgb, currentColor 20%, var(--pm-papel-etiqueta)) !important;
              box-shadow: inset 4px 0 color-mix(in srgb, currentColor 58%, white) !important;
              & > :is(.menu-text, .menu-icon, .menu-accel, .menu-highlightable-text) {
                color: var(--pm-nome-etiqueta) !important;
              }
              &[_moz-menuactive] {
                outline: 2px solid var(--pm-nome-etiqueta) !important;
                outline-offset: -2px !important;
              }
            }
          }
        }
        /* Pesquisa global. A mesma ordem, proporções e cores da Entrada, sem
           depender do conteúdo, idioma ou quantidade de etiquetas e anexos. */
        @-moz-document url("chrome://messenger/content/glodaFacetView.xhtml") {
          /* Esta regra compartilha a origem de usuário com pmvni-gloda-results.css. */
          :root[data-pmvni-gloda] {
            ${tema}
            --gs-bg: var(--pm-surface, light-dark(#fff, #252c29)) !important;
            --gs-secondary: var(--pm-muted, light-dark(#65756d, #b8c7be)) !important;
            --gs-text: var(--pm-text, light-dark(#18382d, #edf4ef)) !important;
            --gs-rule: var(--pm-border, light-dark(#dde6e0, #47574c)) !important;
            --gs-accent: var(--pm-primary, light-dark(#1e7a46, #99d6b7)) !important;
            --gs-tint: var(--pm-selected, light-dark(#edf5f0, #32483c)) !important;
            --gs-cols: minmax(0,1.8fr) minmax(158px,1.15fr) minmax(0,2.45fr) minmax(112px,.63fr) 16px !important;
          }
          :root[data-pmvni-gloda] #body {
            & #main-column { padding-inline: 0 !important; }
            & #data-column { container: pesquisa / inline-size; }
            & :is(#header, .results-message-header, .pmvni-search-columns, facet-result-message.message) {
              padding-inline: clamp(8px, 1.4vw, 20px) !important;
            }
            & :is(.pmvni-search-columns, facet-result-message.message) {
              grid-template-columns: var(--gs-cols) !important;
              column-gap: 8px !important;
            }
            & .pmvni-search-columns {
              min-block-size: 38px !important;
              text-transform: uppercase;
              letter-spacing: .02em;
              background: var(--pm-bar, light-dark(#f0f4f1, #29322d)) !important;
            }
            & facet-result-message.message {
              grid-template-areas: "autor etiqueta assunto data estrela" "autor etiqueta trecho pasta estrela"
                                   "anexos anexos anexos anexos anexos" !important;
              row-gap: 0 !important;
              padding-block: 10px !important;
              cursor: pointer;
            }
            & facet-result-message.message[data-pm-menu] {
              background: var(--gs-tint) !important;
              outline: 1px solid var(--gs-accent) !important;
              outline-offset: -1px;
            }
            & .message .message-subject-group { display: contents !important; }
            & .message-author {
              grid-area: autor !important;
              font-size: 16px !important;
              line-height: 1.2 !important;
            }
            & .message-date { grid-area: data !important; font-variant-numeric: tabular-nums; }
            & .pmvni-search-folder { grid-area: pasta !important; }
            & .message-star { grid-area: estrela !important; }
            & .message .message-subject {
              grid-area: assunto !important;
              font-size: 14px !important;
              font-weight: 400 !important;
            }
            & .message[unread="true"] :is(.message-author, .message-subject, .message-date) {
              color: var(--pm-title, var(--gs-accent)) !important;
              font-weight: 700 !important;
            }
            & .pmvni-search-snippet { grid-area: trecho !important; }
            & :is(.message-author, .message-subject, .pmvni-search-snippet) {
              display: -webkit-box !important;
              -webkit-box-orient: vertical;
              -webkit-line-clamp: 2;
              white-space: normal !important;
              overflow-wrap: anywhere;
            }
            & .message-tags:not(:empty) {
              grid-area: etiqueta !important;
              display: flex !important;
              flex-wrap: wrap;
              gap: 3px;
            }
            & .message-tag {
              margin: 0 !important;
              padding: 3px 8px !important;
              border-radius: 5px !important;
              font-size: 12px !important;
              font-weight: 700 !important;
              overflow-wrap: anywhere;
            }
            & .message-attachments:has(.message-attachment) {
              grid-area: anexos !important;
              display: flex !important;
              flex-wrap: wrap;
              align-items: center;
              gap: 4px;
              margin-top: 6px;
            }
            & .message-attachment {
              box-sizing: border-box;
              max-inline-size: min(100%, 239px);
              padding: 5px 8px;
              border: 1px solid var(--gs-rule);
              border-radius: 5px;
              background: var(--gs-bg);
              overflow: hidden;
              text-overflow: ellipsis;
            }
            & .message-attachment::after { content: none !important; }
            @container pesquisa (max-width: 760px) {
              & .pmvni-search-columns { display: none !important; }
              & facet-result-message.message {
                grid-template-columns: minmax(0,1fr) minmax(74px,28%) 16px !important;
                grid-template-areas: "autor data estrela" "assunto assunto assunto" "trecho trecho trecho"
                                     "etiqueta pasta pasta" "anexos anexos anexos" !important;
                row-gap: 3px !important;
              }
            }
          }
        }
        /* A folha entra antes da criação da primeira janela. A extensão precisa medir os comandos
           originais durante a montagem, mesmo quando a janela ainda está oculta. */
        @-moz-document url("chrome://messenger/content/messenger.xhtml") {
          :root#messengerWindow {
            ${tema}
          }
          @media (forced-colors: none) {
            :root#messengerWindow :is(#status-bar,#tabs-toolbar,#tabs-toolbar .tabmail-tab,#navigation-toolbox) {
              background: light-dark(#f5f5f5,#272727) !important;
              color: light-dark(#1b1b1b,#efefef) !important;
              border-color: light-dark(#dedede,#464646) !important;
            }
            :root#messengerWindow #tabs-toolbar .tabmail-tab[selected] {
              background: light-dark(#fff,#333) !important;
              box-shadow: inset 0 -3px light-dark(#126738,#8cd7ac) !important;
            }
          }
          :root#messengerWindow:not([pmvni-editor-nav]) #messengerBody,
          :root#messengerWindow:not([pmvni-editor-nav]) #navigation-toolbox {
            opacity: 0 !important;
          }
          :root#messengerWindow #spacesToolbar,
          :root#messengerWindow #spacesPinnedButton,
          :root#messengerWindow #unifiedToolbar,
          :root#messengerWindow #toolbar-menubar {
            display: none !important;
          }
          /* Pesquisa e lista de resultados têm o mesmo tipo glodaSearch.
             A barra de navegação é permanente, inclusive quando só há uma aba. */
          :root#messengerWindow[pmvni-editor-nav] #tabs-toolbar {
            display: flex !important;
            visibility: visible !important;
            align-items: stretch !important;
          }
          :root#messengerWindow #pm-entrada {
            appearance: none !important;
            -moz-window-dragging: no-drag !important;
            flex: none !important;
            margin: 0 6px !important;
            padding: 4px 12px !important;
            min-block-size: 32px !important;
            border: 1px solid ButtonText !important;
            border-radius: 6px !important;
            font: 600 max(14px, .875rem)/1.3 "Segoe UI Variable Text", "Segoe UI", sans-serif !important;
            white-space: nowrap !important;
            cursor: pointer !important;
          }
          :root#messengerWindow #pm-entrada:focus-visible {
            outline: 2px solid currentColor !important;
            outline-offset: -4px !important;
          }
          @media (forced-colors: none) {
            :root#messengerWindow #pm-entrada {
              background: light-dark(#1e7a46, #8ed4ab) !important;
              color: light-dark(white, #0c2b1a) !important;
              border-color: transparent !important;
            }
            :root#messengerWindow #pm-entrada:hover { background: light-dark(#17603a, #a5e2bd) !important; }
            :root#messengerWindow #pm-entrada:active { background: light-dark(#11522e, #77bf94) !important; }
          }
        }
        @-moz-document url("about:3pane"), url("chrome://messenger/content/about3Pane.xhtml") {
          :root:not([pmvni-editor-context]):not(.pmvni-native-inbox) #paneLayout {
            opacity: 0 !important;
          }
        }

        /* Páginas internas do correio. Calendário, Tarefas e Conversa compartilham a janela principal. */
        @-moz-document url("about:addressbook"), url("chrome://messenger/content/addressbook/aboutAddressBook.xhtml"),
            url-prefix("about:preferences"), url("chrome://messenger/content/preferences/preferences.xhtml"),
            url("chrome://messenger/content/messenger.xhtml") {
          @media all {
            :is(#booksPane, #cardsPane, #detailsPane, #calendarTabPanel, #chatTabPanel, #pref-category-box, #preferencesContainer) {
              --ep-font: "Segoe UI Variable Text", "Segoe UI", sans-serif;
              --ep-size: max(13px, .875rem);
              --ep-control: 32px;
              --ep-space: 8px;
              --ep-paper: light-dark(#fff, #303030);
              --ep-side: light-dark(#f5f5f5, #272727);
              --ep-ink: light-dark(#1b1b1b, #f5f5f5);
              --ep-muted: light-dark(#555, #cecece);
              --ep-line: light-dark(#dcdcdc, #494949);
              --ep-accent: light-dark(#126738, #8cd7ac);
              --ep-soft: light-dark(#e5f1e9, #284535);
              --ep-tonal: light-dark(#d4eedd, #1f4d33);
              --ep-on-tonal: light-dark(#0f5132, #cfebd9);
              --ep-edge: light-dark(#8fcda6, #3f8a61);
              --ep-warning: light-dark(#fff6e5, #3d3529);
              --ep-warning-ink: light-dark(#79531b, #f7d799);
              --button-border-radius: 4px !important;
              font-family: var(--ep-font) !important;
            }
            :root[uidensity="compact"] :is(#booksPane, #cardsPane, #detailsPane, #calendarTabPanel, #chatTabPanel, #pref-category-box, #preferencesContainer) {
              --ep-control: 28px; --ep-space: 6px;
            }
            :root[uidensity="touch"] :is(#booksPane, #cardsPane, #detailsPane, #calendarTabPanel, #chatTabPanel, #pref-category-box, #preferencesContainer) {
              --ep-control: 40px; --ep-space: 10px;
            }

            :is(#booksPaneHeaderBar button, #booksPaneImport, #placeholderCreateContact, #cardsPaneHeader > button,
                #calendarViewHeader button, #pmvni-calendar-alert button, #sidePanelNewTask, #sidePanelNewEvent,
                #event-filter-menulist, #chat-toolbar toolbarbutton, #chatTabPanel .im-placeholder-button-box > button,
                #preferencesContainer button:not(.icon-only, .close-icon), #preferencesContainer #searchInput,
                #unifinder-search-field, #view-task-edit-field, #task-text-filter-field) {
              box-sizing: border-box !important;
              min-block-size: var(--ep-control) !important;
              border-radius: 4px !important;
              font-family: var(--ep-font) !important;
              font-size: var(--ep-size) !important;
              font-weight: 400 !important;
            }
            :is(#booksPaneHeaderBar, #cardsPaneHeader, #calendarViewHeader, #task-addition-box, #chat-toolbar,
                #preferencesContainer .sticky-inner-container) {
              gap: var(--ep-space) !important;
              align-items: center !important;
            }

            /* Catálogos. O campo é um search-bar com botão e dica no Shadow DOM. */
            #booksPaneHeaderBar, #cardsPaneHeader {
              box-sizing: border-box !important;
              margin: 0 !important;
              padding: var(--ep-space) !important;
              min-block-size: calc(var(--ep-control) + 2 * var(--ep-space)) !important;
              flex-shrink: 0 !important;
            }
            #booksPaneHeaderBar { justify-content: space-between !important; flex-wrap: wrap !important; }
            #booksPaneHeaderBar button, #cardsPaneHeader > button, #cardsPane #searchInput { margin: 0 !important; }
            #booksPaneHeaderBar .icon-only, #cardsPaneHeader > .icon-only {
              min-inline-size: var(--ep-control) !important;
              flex-shrink: 0 !important;
            }
            #cardsPane #searchInput {
              min-inline-size: 0 !important;
              block-size: var(--ep-control) !important;
              --button-border-radius: 4px !important;
              font-family: var(--ep-font) !important;
              font-size: var(--ep-size) !important;
            }
            #books :is(.bookRow-container, .listRow-container) {
              block-size: auto !important;
              min-block-size: var(--ep-control) !important;
              padding-block: 4px !important;
              box-sizing: border-box !important;
            }
            #books :is(.bookRow-name, .listRow-name) {
              font-size: var(--ep-size) !important;
              white-space: normal !important;
              line-height: 1.25 !important;
              overflow-wrap: anywhere !important;
              margin-inline: 5px !important;
            }
            #allAddressBooks { margin-block-end: 4px !important; }
            #booksPane #cardCount { font-size: max(12px, .8rem) !important; padding: 8px 12px !important; }
            #cardsPane :is(#placeholderEmptyBook, #placeholderNoSearchResults, #placeholderSearching, #placeholderSearchOnly) {
              font: 600 max(16px, 1rem)/1.35 var(--ep-font) !important;
              text-align: center !important;
            }

            /* A lista, a navegação e a grade preservam suas próprias cores de eventos. */
            #calendarTabPanel #calendarContent { font-family: var(--ep-font) !important; }
            #calendarTabPanel #calendarViewHeader, #calendarTabPanel #task-addition-box, #chatTabPanel #chat-toolbar {
              padding: var(--ep-space) 12px !important;
            }
            #calendarTabPanel :is(#calendarViewHeader, .navigation-inner-box, #task-addition-box, #unifinder-searchBox) {
              flex-wrap: wrap !important;
              gap: var(--ep-space) !important;
            }
            #calendarViewHeader .navigation-inner-box { min-inline-size: 0 !important; max-inline-size: 100% !important; }
            #calendarViewHeader #pmvni-calendar-month {
              font: 600 max(18px, 1.125rem)/1.25 var(--ep-font) !important;
            }
            #calendarViewHeader :is(#intervalDescription, #calendarWeek) {
              font: 400 var(--ep-size)/1.35 var(--ep-font) !important;
              flex: 0 1 auto !important;
              -webkit-line-clamp: unset !important;
            }
            #calendarViewHeader #viewToggle {
              flex-wrap: wrap !important;
              gap: 4px !important;
              border-radius: 4px !important;
              box-shadow: none !important;
              border: 0 !important;
            }
            #calendarViewHeader .calview-toggle-item {
              padding: 4px 10px !important;
              margin: 0 !important;
            }
            #calendarTabPanel #task-addition-box > box { flex: 1 1 245px !important; min-inline-size: 0 !important; }
            #calendarTabPanel #task-addition-box > box:first-child { flex-basis: 340px !important; }
            #calendarTabPanel :is(.input-container, #unifinder-search-field, #view-task-edit-field, #task-text-filter-field) {
              min-inline-size: 0 !important;
            }
            #calendarTabPanel #unifinder-searchBox { padding: 4px 12px 8px !important; }
            #calendarTabPanel #calSidebar { overflow-y: auto !important; }
            #calendarTabPanel #task-tree-filtergroup radio { min-block-size: 26px !important; margin-block: 0 !important; }
            #calendarTabPanel :is(#pmvni-calendar-alert, #calendar-deactivated-notification-location-tasks notification-message) {
              border-radius: 8px !important;
              font-family: var(--ep-font) !important;
              font-size: var(--ep-size) !important;
            }
            #calendarTabPanel #calendar-deactivated-notification-location-tasks notification-message {
              margin: 8px 12px 0 !important;
              --message-bar-border-radius: 8px !important;
            }
            @media (max-width: 800px) {
              #calendarTabPanel #pmvni-calendar-alert:not([hidden]) { grid-template-columns: minmax(0, 1fr) !important; }
              #calendarTabPanel #pmvni-calendar-alert button { grid-column: 1 !important; grid-row: auto !important; justify-self: start; }
            }

            /* Conversa sem conta ou conexão. Mantém as telas e os comandos originais. */
            #chatTabPanel .im-placeholder-box {
              box-sizing: border-box !important;
              max-inline-size: min(560px, 95%) !important;
              background-size: 24px !important;
              padding-inline: 36px 8px !important;
            }
            #chatTabPanel .im-placeholder-innerbox { opacity: 1 !important; min-inline-size: 0 !important; }
            #chatTabPanel .im-placeholder-title {
              font: 600 max(18px, 1.125rem)/1.3 var(--ep-font) !important;
              margin: 0 0 8px !important;
              padding: 0 !important;
              border: 0 !important;
              white-space: normal !important;
            }
            #chatTabPanel .im-placeholder-desc { font: 400 var(--ep-size)/1.45 var(--ep-font) !important; margin: 0 !important; }
            #chatTabPanel .im-placeholder-button-box { justify-content: flex-start !important; margin-block-start: 16px !important; }

            /* Preferências. A pesquisa e o aviso de gerenciamento podem ocupar linhas distintas. */
            #preferencesContainer .sticky-inner-container { flex-wrap: wrap !important; padding-block: 12px !important; }
            #preferencesContainer #policies-container { flex: 1 1 260px !important; margin: 0 !important; }
            #preferencesContainer #searchInput {
              inline-size: min(100%, 270px) !important;
              min-inline-size: 0 !important;
              max-inline-size: 100% !important;
              margin: 0 !important;
            }
            #pref-category-box #categories .category { min-block-size: 36px !important; border-radius: 4px !important; }
            #preferencesContainer #paneDeck :is(fieldset[data-category],groupbox[data-category]) {
              box-sizing: border-box !important;
              border-radius: 8px !important;
              margin-block: 8px 12px !important;
              padding: 12px 16px 16px !important;
            }
            #preferencesContainer #paneDeck legend { font-family: var(--ep-font) !important; font-weight: 600 !important; }

            @media (forced-colors: none) {
              :is(#booksPane, #cardsPane, #detailsPane, #calendarTabPanel, #chatTabPanel, #pref-category-box, #preferencesContainer) {
                ${tema}
                color: var(--ep-ink) !important;
                --focus-outline-color: var(--ep-accent) !important;
              }
              :is(#booksPane, #calSidebar, #chatTabPanel #listPaneBox, #pref-category-box, #preferencesContainer,
                   #preferencesContainer .sticky-container) { background-color: var(--ep-side) !important; }
              :is(#cardsPane, #detailsPane, #calendarViewHeader, #task-addition-box, #calendar-task-box,
                  #chatTabPanel .im-placeholder-screen, #chatTabPanel #chat-toolbar) {
                background-color: var(--ep-paper) !important;
                color: var(--ep-ink) !important;
              }
              #booksPaneHeaderBar, #cardsPaneHeader, #chatTabPanel #chat-toolbar, #calendarViewHeader {
                border-block-end: 1px solid var(--ep-line) !important;
              }
              #books .selected > :is(.bookRow-container, .listRow-container),
              #pref-category-box #categories .category[selected="true"], #calendarViewHeader .calview-toggle-item[aria-selected="true"] {
                background-color: var(--ep-soft) !important;
                color: var(--ep-on-tonal) !important;
                box-shadow: inset 3px 0 var(--ep-accent) !important;
              }
              #calendarViewHeader #viewToggle { background-color: transparent !important; }
              #calendarViewHeader .calview-toggle-item[aria-selected="true"] { box-shadow: inset 0 -3px var(--ep-accent) !important; }
              #calendarViewHeader .calview-toggle-item:not([aria-selected="true"]) { background-color: var(--ep-side) !important; color: var(--ep-ink) !important; }
              #calendarViewHeader #pmvni-calendar-month { color: var(--ep-ink) !important; }
              #calendarTabPanel :is(#pmvni-calendar-alert, #calendar-deactivated-notification-location-tasks notification-message[type="warning"]) {
                --message-bar-background-color: var(--ep-warning) !important;
                --message-bar-text-color: var(--ep-warning-ink) !important;
                --message-bar-icon-color: var(--ep-warning-ink) !important;
                background-color: var(--ep-warning) !important;
                color: var(--ep-warning-ink) !important;
                border: 1px solid light-dark(#ead7ac, #746246) !important;
                box-shadow: none !important;
              }
              #preferencesContainer #paneDeck :is(fieldset[data-category],groupbox[data-category]) {
                background-color: var(--ep-paper) !important;
                border: 1px solid var(--ep-line) !important;
                box-shadow: 0 1px 2px #0001 !important;
              }
              #cardsPane #searchInput {
                --search-field-placeholder: var(--ep-muted) !important;
                --search-bar-background: var(--ep-paper) !important;
                --search-bar-color: var(--ep-ink) !important;
              }
              #cardsPane :is(#placeholderEmptyBook, #placeholderNoSearchResults, #placeholderSearching, #placeholderSearchOnly),
              #chatTabPanel .im-placeholder-desc { color: var(--ep-muted) !important; opacity: 1 !important; }
              :is(#booksPaneCreateContact, #placeholderCreateContact, #pmvni-calendar-new, #sidePanelNewTask, #sidePanelNewEvent,
                  #pmvni-calendar-alert button, #openIMAccountWizardButton, #openIMAccountManagerButton):not(:disabled, [disabled="true"]) {
                background-color: var(--ep-tonal) !important;
                color: var(--ep-on-tonal) !important;
                border: 1px solid var(--ep-edge) !important;
              }
              :is(#booksPaneHeaderBar button, #placeholderCreateContact, #calendarViewHeader button, #pmvni-calendar-alert button,
                  #chatTabPanel .im-placeholder-button-box button):not(:disabled, [disabled="true"]):hover {
                background-color: var(--ep-soft) !important;
                color: var(--ep-on-tonal) !important;
              }
            }
          }
        }
        @-moz-document url("about:addressbook"), url("chrome://messenger/content/addressbook/aboutAddressBook.xhtml") {
          @media all {
            body:not(.layout-table) {
              --ab-cards-pane-min-width: 390px !important;
              --ab-details-pane-min-width: clamp(340px, calc(100vw - 650px), 500px) !important;
            }
            @media (max-width: 980px) {
              body:not(.layout-table) { --ab-pane-min-width: 208px !important; --ab-cards-pane-min-width: 370px !important; }
            }
          }
        }

        @-moz-document url("about:addressbook"), url("chrome://messenger/content/addressbook/aboutAddressBook.xhtml") {
          :root { ${tema} }
          @media (forced-colors: none) {
            body, #detailsPane, #detailsPane > :is(div,article,section) {
              background-color: light-dark(#fff,#303030) !important;
              color: light-dark(#1b1b1b,#efefef) !important;
            }
          }
        }

        /* Ajustes de e-mail. A árvore de contas e cada painel am-* são documentos independentes. */
        @-moz-document url-prefix("about:preferences"), url-prefix("chrome://messenger/content/preferences/preferences.xhtml"),
            url-prefix("about:accountsettings"), url-prefix("chrome://messenger/content/AccountManager.xhtml"),
            url-prefix("chrome://messenger/content/am-"), url-prefix("chrome://messenger-newsblog/content/am-") {
          @media all {
            :root {
              --aj-font: "Segoe UI Variable Text", "Segoe UI", sans-serif;
              --aj-size: max(14px, .875rem);
              --aj-control: 32px;
              --aj-gap: 8px;
              --aj-inset: clamp(12px, 1.35vw, 20px);
              --aj-nav: 228px;
              --aj-paper: light-dark(#fff, #303030);
              --aj-page: light-dark(#f5f5f5, #272727);
              --aj-ink: light-dark(#1b1b1b, #f5f5f5);
              --aj-secondary: light-dark(#555, #cecece);
              --aj-line: light-dark(#dedede, #484848);
              --aj-border: light-dark(#cecece, #5b5b5b);
              --aj-accent: light-dark(#126738, #8cd7ac);
              --aj-selected: light-dark(#e5f1e9, #284535);
              --aj-selected-text: light-dark(#0f5132, #cfebd9);
              --aj-hover: light-dark(#0000000b, #ffffff10);
              --button-border-radius: 4px !important;
            }
            :root[uidensity="compact"] { --aj-control: 28px; --aj-gap: 6px; }
            :root[uidensity="touch"] { --aj-control: 40px; --aj-gap: 10px; }
            :is(#prefBox, #preferencesContainer, #pref-category-box, #accountTreeBox, #containerBox) {
              font: 400 var(--aj-size)/1.4 var(--aj-font) !important;
              --button-height: var(--aj-control) !important;
              box-sizing: border-box !important;
              min-inline-size: 0 !important;
            }

            /* O menu tem a mesma largura dos Ajustes WinUI. O rodapé continua acessível com a janela baixa. */
            #pref-category-box, #accountTreeBox {
              flex: 0 0 var(--aj-nav) !important;
              inline-size: var(--aj-nav) !important;
              max-inline-size: var(--aj-nav) !important;
              padding: 12px 8px !important;
              overflow-y: auto !important;
            }
            body:has(> #accountTreeBox) { grid-template-columns: var(--aj-nav) minmax(0, 1fr) !important; }
            #accountTreeBox + aside, #contentFrame { min-inline-size: 0 !important; }
            #pref-category-box #categories, #accountTreeBox #accounttree {
              inline-size: 100% !important;
              min-inline-size: 0 !important;
              padding: 0 !important;
              margin: 0 !important;
              box-sizing: border-box !important;
            }
            #pref-category-box #categories { flex: 0 0 auto !important; }
            #accountTreeBox #accounttree { min-block-size: 108px !important; }
            :is(#accountTreeBox, #pref-category-box) .sidebar-footer-list {
              padding: 8px 0 0 !important;
              margin: 12px 0 0 !important;
              flex-shrink: 0 !important;
            }
            #accountTreeBox #accountTreeHeaderBar { margin: 0 0 8px !important; padding: 0 !important; }
            #accountTreeBox #accountTreeCreateAccount { inline-size: 100% !important; margin: 0 !important; }
            #pref-category-box #categories > .category, #accounttree li > .container,
            :is(#pref-category-box, #accountTreeBox) .sidebar-footer-link {
              box-sizing: border-box !important;
              margin: 0 0 4px !important;
              padding: 7px 10px !important;
              inline-size: 100% !important;
              block-size: auto !important;
              min-block-size: max(36px, var(--aj-control)) !important;
              align-items: center !important;
              border-radius: 4px !important;
              font: 400 var(--aj-size)/1.35 var(--aj-font) !important;
            }
            #accounttree ul > li > .container { padding-inline-start: 30px !important; }
            :is(#pref-category-box, #accountTreeBox) :is(.category-icon, .sidebar-footer-icon, .icon) {
              inline-size: 16px !important;
              block-size: 16px !important;
              flex-shrink: 0 !important;
              margin: 0 !important;
            }
            :is(#pref-category-box, #accountTreeBox) :is(.category-name, .sidebar-footer-label, .name) {
              min-inline-size: 0 !important;
              white-space: normal !important;
              overflow-wrap: anywhere !important;
              margin: 0 !important;
              padding: 0 0 0 8px !important;
              font: inherit !important;
            }

            /* Remove os limites fixos de 800/600 px. A pesquisa preserva o texto e o botão de limpar. */
            #preferencesContainer, #containerBox {
              padding: 0 var(--aj-inset) 24px !important;
              max-inline-size: none !important;
              inline-size: 100% !important;
            }
            #containerBox { padding-block-start: var(--aj-inset) !important; }
            #preferencesContainer :is(.paneDeckContainer, #paneDeck, .sticky-container, .sticky-inner-container) {
              inline-size: 100% !important;
              min-inline-size: 0 !important;
              max-inline-size: none !important;
              box-sizing: border-box !important;
              margin: 0 !important;
              padding-inline: 0 !important;
            }
            #preferencesContainer .sticky-inner-container {
              display: flex !important;
              flex-wrap: wrap !important;
              align-items: center !important;
              gap: var(--aj-gap) !important;
              padding-block: 12px !important;
            }
            #preferencesContainer #policies-container {
              box-sizing: border-box !important;
              flex: 1 1 264px !important;
              min-inline-size: 0 !important;
              min-block-size: var(--aj-control) !important;
              align-items: center !important;
              padding: 4px 10px !important;
              margin: 0 !important;
              border-radius: 4px !important;
              font: 400 max(13px, .8125rem)/1.35 var(--aj-font) !important;
            }
            #policies-container .info-icon { margin-block: 0 !important; }
            #policies-container a { white-space: normal !important; overflow-wrap: anywhere !important; }
            #preferencesContainer input#searchInput {
              box-sizing: border-box !important;
              flex: 0 1 24em !important;
              inline-size: min(100%, 24em) !important;
              max-inline-size: 100% !important;
              min-inline-size: 0 !important;
              min-block-size: var(--aj-control) !important;
              padding-block: 4px !important;
              margin: 0 !important;
              font: 400 var(--aj-size)/1.35 var(--aj-font) !important;
            }

            /* Seções e cartões. A legenda dentro do cartão mantém a associação nativa com os campos. */
            #preferencesContainer #paneDeck .subcategory, #containerBox .dialogheader {
              margin: 4px 0 8px !important;
              padding: 0 !important;
              border: 0 !important;
              scroll-margin-block-start: calc(var(--aj-control) + 34px) !important;
            }
            #paneDeck .subcategory :is(h1, h2), #containerBox .dialogheader-title {
              font: 600 max(20px, 1.25rem)/1.35 var(--aj-font) !important;
              white-space: normal !important;
              margin: 0 !important;
              padding: 0 !important;
            }
            #preferencesContainer #paneDeck :is(fieldset[data-category],groupbox[data-category]), #containerBox fieldset:not(fieldset fieldset),
            #paneDeck :is(#qrExportContent, #no-results-message) {
              box-sizing: border-box !important;
              min-inline-size: 0 !important;
              inline-size: 100% !important;
              margin: 0 0 12px !important;
              padding: 12px 16px !important;
              border-radius: 8px !important;
              scroll-margin-block-start: calc(var(--aj-control) + 34px) !important;
            }
            #preferencesContainer #paneDeck :is(fieldset[data-category],groupbox[data-category]) > legend, #containerBox fieldset > legend {
              float: inline-start !important;
              inline-size: 100% !important;
              max-inline-size: 100% !important;
              margin: 0 0 8px !important;
              padding: 0 !important;
              white-space: normal !important;
              font: 600 max(16px, 1rem)/1.35 var(--aj-font) !important;
            }
            :is(#paneDeck, #containerBox) legend + * { clear: both !important; }
            :is(#paneDeck, #containerBox) :is(label, description, .checkbox-label, .radio-label) {
              font-family: var(--aj-font) !important;
              line-height: 1.4 !important;
            }
            :is(#paneDeck, #containerBox) :is(checkbox, radio) {
              min-block-size: 28px !important;
              margin-block: 2px !important;
              font-size: var(--aj-size) !important;
            }
            :is(#paneDeck, #containerBox) :is(.checkbox-label, .radio-label, description, .learnMore) {
              white-space: normal !important;
              overflow-wrap: anywhere !important;
            }
            :is(#paneDeck, #containerBox) :is(.tip-caption, .qr-small) { font-size: max(12px, .8125rem) !important; }
            :is(#paneDeck, #containerBox) :is(.input-container, .appearance-options, .dialogheader, fieldset > hbox,
                fieldset > vbox > hbox, #qrExportIntroForm header) {
              flex-wrap: wrap !important;
              gap: var(--aj-gap) !important;
              min-inline-size: 0 !important;
            }
            :is(#paneDeck, #containerBox) :is(.input-container, fieldset > hbox, fieldset > vbox > hbox) + :is(.input-container, hbox) {
              margin-block-start: 4px !important;
            }
            #mailnewsStartPageUrl { flex: 1 1 220px !important; min-inline-size: 0 !important; }
            #containerBox :is(.input-container-column, .input-inline, .identity-table) {
              min-inline-size: 0 !important;
              max-inline-size: 100% !important;
            }
            #containerBox .identity-table { inline-size: 100% !important; border-spacing: 0 6px !important; }
            #containerBox .identity-table th { padding-inline-end: 12px !important; }
            #paneDeck :is(.qr-panel, .qr-subpanel, .appearance-options radio) { border-radius: 6px !important; }

            :is(#preferencesContainer #paneDeck, #containerBox, #accountTreeBox) :is(button:not(.icon-only, .close-icon),
                menulist, select, input:is([type="text"], [type="email"], [type="number"], [type="url"], [type="password"], [type="search"]), textarea) {
              box-sizing: border-box !important;
              min-block-size: var(--aj-control) !important;
              max-inline-size: 100% !important;
              border-radius: 4px !important;
              font: 400 var(--aj-size)/1.35 var(--aj-font) !important;
            }
            :is(#paneDeck, #containerBox) :is(.input-container, fieldset > hbox, fieldset > vbox > hbox, .dialogheader)
                > :is(button, menulist, select, input:not([type="checkbox"], [type="radio"])) { margin: 0 !important; }
            :is(#paneDeck, #containerBox) button:not(.icon-only, .icon-button, .close-icon) {
              padding: 4px 12px !important;
              white-space: normal !important;
            }
            :is(#paneDeck, #containerBox) input:is([type="text"], [type="email"], [type="url"], [type="password"]) {
              padding: 4px 8px !important;
            }

            @media (forced-colors: none) {
              :root {
                ${tema}
                --focus-outline-color: var(--aj-accent) !important;
                --color-accent-primary: var(--aj-accent) !important;
                accent-color: var(--aj-accent) !important;
              }
              :is(#preferencesContainer, #pref-category-box, #accountTreeBox, #containerBox),
              #preferencesContainer .sticky-container, body:has(> #containerBox) {
                background-color: var(--aj-page) !important;
                color: var(--aj-ink) !important;
              }
              #pref-category-box, #accountTreeBox { border-inline-end: 1px solid var(--aj-line) !important; }
              :is(#pref-category-box, #accountTreeBox) .sidebar-footer-list { border-block-start: 1px solid var(--aj-line) !important; }
              #pref-category-box #categories > .category:not([selected="true"]):hover,
              #accounttree li:not(.selected) > .container:hover,
              :is(#pref-category-box, #accountTreeBox) .sidebar-footer-link:hover { background-color: var(--aj-hover) !important; }
              #pref-category-box #categories > .category[selected="true"], #accounttree li.selected > .container {
                background-color: var(--aj-selected) !important;
                color: var(--aj-selected-text) !important;
                box-shadow: inset 3px 0 var(--aj-accent) !important;
                font-weight: 600 !important;
              }
              #preferencesContainer #paneDeck :is(fieldset[data-category],groupbox[data-category]), #containerBox fieldset:not(fieldset fieldset),
              #paneDeck :is(#qrExportContent, #no-results-message) {
                background-color: var(--aj-paper) !important;
                border: 1px solid var(--aj-line) !important;
                box-shadow: 0 1px 2px #0000000d !important;
              }
              #preferencesContainer #policies-container {
                background-color: var(--aj-paper) !important;
                border: 1px solid var(--aj-line) !important;
              }
              :is(#preferencesContainer, #containerBox) :is(a[href], .text-link):not([disabled]) { color: var(--aj-accent) !important; }
              :is(#paneDeck, #containerBox) :is(button:not(.icon-only, .icon-button, .close-icon, #deleteAccount, .primary, .button-primary),
                  menulist, select):not(:disabled, [disabled="true"]) {
                border-color: var(--aj-border) !important;
                background-color: var(--aj-paper) !important;
                color: var(--aj-ink) !important;
              }
              :is(#paneDeck, #containerBox) :is(button:not(.icon-only, .icon-button, .close-icon, #deleteAccount, .primary, .button-primary),
                  menulist, select):not(:disabled, [disabled="true"]):hover { background-color: var(--aj-selected) !important; }
              :is(#preferencesContainer, #containerBox) :is(input:is([type="text"], [type="url"], [type="number"], [type="search"],
                  [type="password"], [type="email"]), textarea):not(:disabled, :invalid, [aria-invalid="true"]) {
                background-color: var(--aj-paper) !important;
                color: var(--aj-ink) !important;
                border: 1px solid var(--aj-border) !important;
                border-block-end-color: var(--aj-secondary) !important;
              }
              :is(#preferencesContainer, #containerBox) :is(input, textarea):focus-visible:not(:invalid, [aria-invalid="true"]) {
                outline: 2px solid var(--aj-accent) !important;
                outline-offset: -2px !important;
              }
            }
            @media (max-width: 900px) {
              :root { --aj-nav: 204px; --aj-inset: 12px; }
              #preferencesContainer input#searchInput { flex: 1 1 22em !important; }
              #preferencesContainer .sticky-container { position: static !important; }
            }
            @media (max-width: 830px) {
              #pref-category-box #categories .category-name, #pref-category-box .sidebar-footer-label,
              #accountTreeBox .sidebar-footer-label { display: block !important; }
              #preferencesContainer #paneDeck :is(fieldset[data-category],groupbox[data-category]), #containerBox fieldset:not(fieldset fieldset) {
                padding: 10px 12px !important;
              }
            }
            @media (max-width: 560px) {
              #containerBox .identity-table :is(tr, th, td) { display: block !important; }
              #containerBox .identity-table td { margin-block-end: 8px !important; }
              #containerBox .identity-table td input { inline-size: 100% !important; }
            }
          }
        }

        """;
}
