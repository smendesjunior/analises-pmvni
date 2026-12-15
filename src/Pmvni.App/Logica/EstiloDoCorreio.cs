namespace Pmvni.App;

/// <summary>Complementa os controles do Cartões Fluent apenas na sessão incorporada.
/// A folha é registrada em memória e inclui a janela de composição. Não modifica o corpo das mensagens.</summary>
internal static class EstiloDoCorreio
{
    internal const string Script = """
        try {
          (function () {
            const env = Cc["@mozilla.org/process/environment;1"].getService(Ci.nsIEnvironment);
            if (env.get("PMVNI_EDITOR_NAV") != "1") return;
            // Thunderbird 161 aguarda MozAfterPaint antes de montar gSpacesToolbar e iniciar as extensões.
            // A janela incorporada pode ficar oculta até a própria extensão responder. Se esse primeiro
            // desenho não veio, conclua apenas a etapa pendente, pela mesma função registrada pelo Thunderbird.
            Services.obs.addObserver(doc => {
              if (doc.documentURI !== "chrome://messenger/content/messenger.xhtml") return;
              const janela = doc.defaultView;
              janela.addEventListener("load", () => {
                const { setTimeout } = ChromeUtils.importESModule("resource://gre/modules/Timer.sys.mjs");
                setTimeout(() => {
                  if (janela.closed || janela.document !== doc) return;
                  const inicio = janela.gMailInit;
                  // O caminho normal limpa a função ao iniciar, antes de qualquer trabalho assíncrono.
                  if (inicio && !inicio.delayedStartupFinished && typeof inicio._boundDelayedStartup === "function")
                    inicio._boundDelayedStartup();
                }, 1500);
              }, { once: true });
            }, "document-element-inserted");
            // A janela nativa serve para envio e para gravação. Conservar os ouvintes de
            // progresso, a porcentagem e o cancelamento do Thunderbird nas duas operações.
            Services.obs.addObserver(doc => {
              if (doc.documentURI !== "chrome://messenger/content/messengercompose/sendProgress.xhtml") return;
              const janela = doc.defaultView;
              janela.addEventListener("load", () => {
                const dialogo = doc.getElementById("sendProgress");
                const barra = doc.getElementById("dialog.progress");
                if (!dialogo || !barra || !janela.gBundle || doc.getElementById("pm-operacao")) return;
                const titulo = doc.createElementNS("http://www.w3.org/1999/xhtml", "h1");
                titulo.id = "pm-operacao";
                titulo.textContent = janela.gBundle.GetStringFromName(janela.itsASaveOperation ? "titleSaveMsg" : "titleSendMsg");
                dialogo.prepend(titulo);
                barra.setAttribute("aria-labelledby", titulo.id);
                // O rodapé do diálogo XUL fica dentro de uma raiz de sombra, fora da folha de usuário.
                if (dialogo.shadowRoot) {
                  const estilo = doc.createElementNS("http://www.w3.org/1999/xhtml", "style");
                  estilo.textContent = `
                    [part="content-box"] {
                      padding: 20px 24px 16px !important;
                      background: var(--pm-faixa) !important;
                      border-bottom: 1px solid var(--pm-traco) !important;
                    }
                    .dialog-button-box {
                      padding: 14px 24px !important;
                      margin: 0 !important;
                      background: var(--pm-rodape) !important;
                    }
                    button[dlgtype="cancel"] {
                      appearance: none !important;
                      min-inline-size: 104px !important;
                      min-block-size: 32px !important;
                      margin: 0 !important;
                      padding: 4px 14px !important;
                      font: 400 max(14px, 1rem)/1.35 var(--pm-font) !important;
                      background: var(--pm-papel) !important;
                      color: var(--pm-tinta) !important;
                      border: 1px solid var(--pm-traco) !important;
                      border-radius: 8px !important;
                    }
                    button[dlgtype="cancel"]:hover { background: light-dark(#ededed, #393939) !important; }
                    button[dlgtype="cancel"]:focus-visible { outline: 2px solid var(--pm-verde) !important; outline-offset: 2px !important; }
                  `;
                  dialogo.shadowRoot.append(estilo);
                }
                janela.sizeToContent();
              }, { once: true });
            }, "document-element-inserted");
            const inicial = env.get("PMVNI_EDITOR_THEME");
        """ + EstiloPaginasDoCorreio.BarraDeAbas + EstiloPaginasDoCorreio.ColunasDaPesquisa
            + EstiloPaginasDoCorreio.EnderecosDasContas
            + EstiloPaginasDoCorreio.MenuDeContas + EstiloPaginasDoCorreio.Legendas + """
            const cssDoTema = tema => `
        """ + EstiloPaginasDoCorreio.Css + """
            @-moz-document url("about:3pane"), url("about:message"),
                url("chrome://messenger/content/about3Pane.xhtml"), url("chrome://messenger/content/aboutMessage.xhtml") {
              /* Camada de usuário. As regras importantes prevalecem sobre as folhas avulsas do complemento. */
              @layer pmvni-editor {
                :root {
                  --pm-ui-control: 32px !important;
                  --pm-ui-radius: 4px !important;
                  --pm-ui-icon: 16px !important;
                  --pm-ui-font: "Segoe UI Variable Text", "Segoe UI", sans-serif !important;
                  --pm-gap: 8px;
                  --pm-inset: 12px;
                  --pm-conv-radius: 8px !important;
                  --pm-conv-gutter: clamp(8px, 3vw, 20px) !important;
                }
                :root[uidensity="compact"] { --pm-ui-control: 28px !important; --pm-gap: 4px; --pm-inset: 8px; }
                :root[uidensity="touch"] { --pm-ui-control: 40px !important; --pm-ui-icon: 20px !important; --pm-inset: 16px; }

                #fc-project-filters, .fc-owner-strip {
                  gap: var(--pm-gap) !important;
                  padding: var(--pm-gap) var(--pm-inset) !important;
                  min-block-size: 0 !important;
                }
                .fc-project-tabs, .fc-project-filter-actions, .pm-att-head {
                  flex-wrap: wrap !important;
                  gap: 4px !important;
                  max-inline-size: 100%;
                }
                /* Mantém Filtrar e a ordenação juntos enquanto couberem. Em painéis estreitos
                   quebra entre os botões, sem comprimir o texto contra o glifo seguinte. */
                #fc-project-filters .fc-project-filter-actions {
                  flex: 0 0 max-content !important;
                  max-inline-size: 100% !important;
                  gap: var(--pm-gap) !important;
                }
                #fc-project-filters .fc-project-filter-actions > button {
                  flex: none !important;
                  inline-size: max-content !important;
                  max-inline-size: 100% !important;
                  padding-inline: var(--pm-gap) !important;
                  white-space: normal !important;
                }
                /* O filtro único já ativo não oferece outra escolha. Preserva a faixa
                   quando houver responsáveis ou for possível limpar uma seleção. */
                #threadPane .fc-owner-strip:has(> button[data-owner=""][aria-pressed="true"]:only-child) {
                  display: none !important;
                }
                #threadPane .fc-owner-strip { flex-shrink: 0 !important; }
                /* O complemento compartilha esta grade entre cabeçalho e mensagens.
                   A data completa com hora só é usada no modo largo. */
                #threadPane[data-fc-layout="wide"] :is(.fc-columns, #threadTree[rows="thread-card"] .fc-rich > td > .card-container) {
                  --fc-grid: 22px 12px minmax(0,1.8fr) minmax(calc(158 * var(--fc-unit)),1.15fr)
                    minmax(0,2.45fr) 42px minmax(calc(112 * var(--fc-unit)),.63fr) 30px !important;
                }
                #threadPane .fc-columns > :is(.fc-heading-from, .fc-heading-owner, .fc-heading-topic) {
                  white-space: normal !important;
                }
                #threadPane[data-fc-layout="wide"] .fc-rich .fc-date {
                  white-space: normal !important;
                }
                #folderPane #folderTree li > .container > .name {
                  font-size: max(13px, .875rem) !important;
                  margin-inline: 3px !important;
                  white-space: normal !important;
                  line-height: 1.2 !important;
                  overflow-wrap: anywhere;
                }
                /* O contain:strict original fixa a altura mesmo quando a fonte cresce. */
                #folderTree li[data-server-type] > .container:has(> .name > .pm-linha-endereco) {
                  contain: content !important;
                  padding-block: 3px !important;
                }
                #folderTree .name > .pm-linha-endereco {
                  display: block;
                  white-space: nowrap;
                  overflow: hidden;
                  text-overflow: ellipsis;
                  pointer-events: none;
                }
                .pm-conv-head { gap: var(--pm-gap) !important; flex-wrap: wrap; }
                .pm-conv-head .pm-conv-titles { flex-basis: min(12rem, 100%) !important; }
                .pm-conv-subject { font-size: clamp(1.125rem, 4vw, 1.375rem) !important; font-weight: 600 !important; }
                :is(#fc-project-filters button, .fc-owner-strip button, .pm-conv-send,
                    .pm-att-save-all, .pm-earlier-original, .pm-sig-toggle) {
                  box-sizing: border-box !important;
                  min-block-size: var(--pm-ui-control) !important;
                  border-radius: var(--pm-ui-radius) !important;
                  font-family: var(--pm-ui-font) !important;
                  font-size: max(13px, .875rem) !important;
                  font-weight: 400 !important;
                  line-height: 1.3 !important;
                  gap: 6px !important;
                  padding-block: 3px !important;
                }
                :is(.pm-conv-send, .pm-att-save-all) { padding-inline: var(--pm-inset) !important; }
                :is(#fc-project-owner, #fc-project-sort, #fc-project-filter-more, .pm-conv-reply, .pm-conv-sort,
                    .pm-conv-attach, .pm-att-head strong)::before, .pm-conv-send::after {
                  inline-size: var(--pm-ui-icon) !important;
                  block-size: var(--pm-ui-icon) !important;
                  flex-shrink: 0;
                }

                @media (forced-colors: none) {
                  :root {
                    ${tema}
                    --pm-tonal: light-dark(#d4eedd, #1f4d33);
                    --pm-on-tonal: light-dark(#0f5132, #cfebd9);
                    --pm-hover: light-dark(#97d3b2, #326d51);
                    --pm-line: light-dark(#8fcda6, #3f8a61);
                    --pm-focus: light-dark(#11522e, #8fd3ab);
                    --pm-selected: light-dark(#e5f1e9, #284535) !important;
                    --pm-muted: light-dark(#52665a, #bdcfc3) !important;
                  }
                  #fc-project-filters {
                    --fc-filter-accent: var(--pm-focus) !important;
                    --fc-filter-ink: var(--pm-text) !important;
                    --fc-filter-border: var(--pm-border) !important;
                    --fc-filter-hover: var(--pm-selected) !important;
                    background-color: var(--pm-surface) !important;
                    border-block-end-color: var(--pm-border) !important;
                  }
                  #folderTree li.selected > .container {
                    background-color: var(--pm-selected) !important;
                    color: var(--pm-on-tonal) !important;
                    box-shadow: inset 3px 0 var(--pm-focus) !important;
                  }
                  #fc-project-filters [role="tab"][aria-selected="true"],
                  :is(.pm-conv-send, .pm-att-save-all):not(:disabled) {
                    background: var(--pm-tonal) !important;
                    color: var(--pm-on-tonal) !important;
                    border: 1px solid var(--pm-line) !important;
                  }
                  :is(#fc-project-filters button, .pm-sig-toggle, .pm-earlier-original):enabled:hover {
                    background-color: var(--pm-selected) !important;
                  }
                  :is(.pm-conv-send, .pm-att-save-all):enabled:hover {
                    background-color: var(--pm-hover) !important;
                  }
                  #fc-project-filters [role="tab"][aria-selected="true"] { font-weight: 600 !important; }
                }
                @media (forced-colors: active) { :root { --pm-focus: Highlight; } }
                :is(#fc-project-filters button, .fc-owner-strip button, button.fc-file-chip, .pm-conv-head button,
                    .pm-conv-bar button, #pm-conversation-reply button, .pm-thread-card button,
                    .pm-att-save-all, .pm-sig-toggle, .pm-earlier-head, .pm-earlier-original):focus-visible {
                  outline: 2px solid var(--pm-focus) !important;
                  outline-offset: -2px !important;
                }
                @media (prefers-reduced-motion: no-preference) and (forced-colors: none) {
                  :is(#fc-project-filters button, .fc-owner-strip button, .pm-conv-head button,
                      .pm-att-save-all, .pm-conv-send, .pm-sig-toggle, .pm-earlier-original) {
                    transition: background-color 130ms ease-out, border-color 130ms ease-out !important;
                  }
                }
                @media (prefers-reduced-motion: reduce), (forced-colors: active) {
                  :is(#fc-project-filters, .fc-owner-strip, .pm-conv-head, .pm-thread-card, .pm-conv-bar,
                      #pm-conversation-reply, #attachmentView, #pm-msg-earlier, #pm-msg-signature) button {
                    transition: none !important;
                    animation: none !important;
                  }
                }
              }
              /* O complemento registra a folha da conversa sem camada. Mantenha a mesma
                 prioridade e restrinja os seletores ao cabeçalho da conversa. */
              #pm-conversation-thread .pm-conv-head :is(.pm-conv-back, .pm-conv-reply) {
                display: inline-flex !important;
                align-items: center !important;
                justify-content: center !important;
                box-sizing: border-box !important;
                min-block-size: max(36px, var(--pm-ui-control)) !important;
                margin: 0 !important;
                padding: 6px 14px !important;
                border-radius: 6px !important;
                font: 600 max(14px, .875rem)/1.3 var(--pm-ui-font) !important;
                max-inline-size: 100% !important;
                overflow-wrap: anywhere !important;
                white-space: normal !important;
              }
              @media (forced-colors: none) {
                #fc-mail-commands, #fc-reader-ribbon > [role="tabpanel"] {
                  box-shadow: 0 -2px 5px light-dark(#0000000d, #00000026),
                              0 1px 3px light-dark(#0000001f, #0000004d),
                              0 2px 4px light-dark(#0000000d, #0000001a) !important;
                }
                #pm-conversation-thread .pm-conv-head :is(.pm-conv-back, .pm-conv-reply):enabled {
                  background: light-dark(#1e7a46, #8ed4ab) !important;
                  color: light-dark(white, #0c2b1a) !important;
                  border: 1px solid transparent !important;
                }
                #pm-conversation-thread .pm-conv-head :is(.pm-conv-back, .pm-conv-reply):enabled:hover {
                  background-color: light-dark(#17603a, #a5e2bd) !important;
                }
                #pm-conversation-thread .pm-conv-head :is(.pm-conv-back, .pm-conv-reply):enabled:active {
                  background-color: light-dark(#11522e, #77bf94) !important;
                }
                :root[pm-thread-cards] #pm-conversation-thread .pm-conv-head :is(.pm-conv-back, .pm-conv-reply):focus-visible {
                  outline: 2px solid light-dark(white, #0c2b1a) !important;
                  outline-offset: -4px !important;
                }
              }
            }

            /* A composição usa superfícies opacas. Só o progresso permite translucidez. */
            @-moz-document url("chrome://messenger/content/messengercompose/messengercompose.xhtml"),
                url("chrome://messenger/content/messengercompose/sendProgress.xhtml") {
              :root {
                --pm-flutuante: light-dark(#f7f7f8, #292a2c);
                --pm-faixa: var(--pm-papel);
                --pm-rodape: var(--pm-flutuante);
                --pm-sombra-faixa: 0 -2px 5px light-dark(#0000000d, #00000026),
                                  0 2px 5px light-dark(#0000000d, #00000026),
                                  0 5px 18px light-dark(#0000000d, #00000029);
                --pm-sombra-folha: 0 1px 4px light-dark(#0000000d, #00000026),
                                  0 8px 28px light-dark(#00000014, #00000033);
              }
              @media (forced-colors: active) {
                :root {
                  --pm-flutuante: Canvas;
                  --pm-sombra-faixa: none;
                  --pm-sombra-folha: none;
                }
              }
            }
            @-moz-document url("chrome://messenger/content/messengercompose/sendProgress.xhtml") {
              @media (-moz-windows-mica) and (prefers-reduced-transparency: no-preference) and (forced-colors: none) {
                :root {
                  --pm-flutuante: light-dark(rgb(250 250 251 / 60%), rgb(32 33 36 / 80%));
                  --pm-faixa: light-dark(rgb(255 255 255 / 80%), rgb(53 54 57 / 78%));
                  --pm-rodape: light-dark(rgb(247 247 248 / 48%), rgb(41 42 44 / 52%));
                }
              }
              :root {
                ${tema}
                --pm-font: "Segoe UI Variable Text", "Segoe UI", sans-serif;
                --pm-papel: light-dark(#fff, #292929);
                --pm-tinta: light-dark(#1b1b1b, #f5f5f5);
                --pm-traco: light-dark(#dedede, #494949);
                --pm-verde: light-dark(#1e7a46, #8ed4ab);
                min-inline-size: 28rem !important;
                min-block-size: 0 !important;
              }
              :root, body, #sendProgress {
                margin: 0 !important;
                padding: 0 !important;
                font: 400 max(14px, 1rem)/1.45 var(--pm-font) !important;
                color: var(--pm-tinta) !important;
                background: transparent !important;
              }
              :root { background: var(--pm-flutuante) !important; }
              @media (forced-colors: active) {
                :root { --pm-papel: Canvas; --pm-tinta: CanvasText; --pm-traco: CanvasText; --pm-verde: Highlight; }
              }
              #pm-operacao {
                font: 600 max(20px, 1.25rem)/1.35 var(--pm-font) !important;
                margin: 0 0 8px !important;
              }
              #pm-operacao + hbox > vbox:first-child { display: none !important; }
              #sendProgress label { margin: 0 !important; font: inherit !important; color: inherit !important; }
              /* O primeiro status pode chegar depois de a janela medir o conteúdo. */
              [id="dialog.status"] { min-block-size: 1.45em !important; }
              #sendProgress .thin-separator { margin: 12px 0 0 !important; min-block-size: 1.45em; }
              [id="dialog.progressText"]:not([value=""]) { padding-inline-start: 12px; font-variant-numeric: tabular-nums; }
              [id="dialog.progress"] { accent-color: var(--pm-verde) !important; }
              @media (forced-colors: none) {
                [id="dialog.progress"] {
                  appearance: none !important;
                  block-size: 5px !important;
                  margin: 0 !important;
                  background: var(--pm-traco) !important;
                  border: 0 !important;
                  border-radius: 4px !important;
                  overflow: hidden !important;
                }
                [id="dialog.progress"]::-moz-progress-bar {
                  background: var(--pm-verde) !important;
                  border-radius: inherit !important;
                }
                [id="dialog.progress"]:indeterminate::-moz-progress-bar { width: 35% !important; }
                @media (prefers-reduced-motion: no-preference) {
                  @keyframes pm-enviando { to { transform: translateX(185%); } }
                  [id="dialog.progress"]:indeterminate::-moz-progress-bar {
                    animation: pm-enviando 1.3s ease-in-out infinite alternate !important;
                  }
                }
              }
            }

            @-moz-document url("chrome://messenger/content/messengercompose/messengercompose.xhtml") {
              /* Esta folha já existe quando o Thunderbird cria a janela. Aguardar a faixa sem
                 bloquear o carregamento, o foco ou a edição. Se o complemento falhar, liberar
                 a janela ao fim da espera. Não há transição nem intervalo fixo quando pronta. */
              @keyframes pm-aguardar-faixa { from { opacity: 0; } to { opacity: 1; } }
              :root#msgcomposeWindow:not([data-pm-compose-tab]) > body {
                animation: pm-aguardar-faixa 4s step-end !important;
              }
              :root#msgcomposeWindow {
                ${tema}
                --pm-font: "Segoe UI Variable Text", "Segoe UI", sans-serif;
                --pm-papel: light-dark(#fff, #292929);
                --pm-tinta: light-dark(#1b1b1b, #f5f5f5);
                --pm-apoio: light-dark(#545454, #ccc);
                --pm-traco: light-dark(#dedede, #494949);
                --pm-hover: light-dark(#ededed, #393939);
                --pm-ativo: light-dark(#dcefe4, #234734);
                --pm-verde: light-dark(#12633a, #8ed4ab);
                --pm-sobre-verde: light-dark(white, #0c2b1a);
                --pm-inativo: light-dark(#747474, #acacac);
                --pm-altura: 32px;
                --pm-icone: 16px;
                --pm-fonte: max(12px, 1rem);
                --pm-texto: max(14px, 1rem);
                --pm-margem: clamp(8px, 1.4vw, 16px);
                --pm-folha: var(--pm-papel);
              }
              :root#msgcomposeWindow[uidensity="touch"] { --pm-altura: 40px; --pm-icone: 20px; }
              :root#msgcomposeWindow, #compose-toolbox, #composeContentBox, #FormatToolbox {
                color: var(--pm-tinta) !important;
                font-family: var(--pm-font) !important;
              }
              :root#msgcomposeWindow, :root#msgcomposeWindow[customtitlebar][data-pm-compose-tab] {
                background: var(--pm-flutuante) !important;
              }
              :root#msgcomposeWindow :is(body, #compose-toolbox, #composeContentBox, #FormatToolbox) {
                background: transparent !important;
                box-shadow: none !important;
              }
              :root#msgcomposeWindow[customtitlebar] #pm-controles-composicao {
                position: fixed !important;
                inset-block-start: 0 !important;
                inset-inline-end: 0 !important;
                z-index: 2;
                color: var(--pm-tinta);
                -moz-window-dragging: no-drag !important;
              }
              #pm-controles-composicao .titlebar-button {
                box-sizing: border-box !important;
                inline-size: 46px !important;
                block-size: max(32px, var(--pm-altura)) !important;
                justify-content: center !important;
                align-items: center !important;
                -moz-window-dragging: no-drag !important;
              }
              :root#msgcomposeWindow[data-pm-compose-tab]:not([data-pm-compose-customizing]) {
                /* O tema nativo das ferramentas pode divergir do tema solicitado pelo Editor. */
                #compose-toolbox #mail-menubar > menu,
                #composeContentBox :is(#MsgHeadersToolbar, #FormatToolbox, #FormatToolbar),
                #composeContentBox :is(#MsgHeadersToolbar, #FormatToolbox) * {
                  ${tema}
                }
                #compose-toolbox > #pm-compose-heading {
                  order: -2 !important;
                  font: 600 max(20px, 1.3rem)/1.35 var(--pm-font) !important;
                  padding: 12px calc(var(--pm-margem) + 8px) 4px !important;
                  gap: 10px !important;
                  color: var(--pm-tinta) !important;
                  background: transparent !important;
                  border: 0 !important;
                }
                #compose-toolbox > #pm-compose-heading::before { color: var(--pm-tinta) !important; }
                &[customtitlebar] #compose-toolbox > #pm-compose-heading {
                  padding-inline-end: 148px !important;
                  min-block-size: max(42px, var(--pm-altura)) !important;
                  -moz-window-dragging: drag !important;
                  user-select: none !important;
                }
                #compose-toolbox #pm-compose-tab-row, #pm-compose-tabs {
                  gap: 4px !important;
                  background: transparent !important;
                  color: var(--pm-tinta) !important;
                  padding: 0 !important;
                }
                #pm-compose-tab-row { margin: 0 var(--pm-margem) !important; }
                #pm-compose-tabs button {
                  margin: 0 !important;
                  min-inline-size: 0 !important;
                  min-block-size: max(36px, var(--pm-altura)) !important;
                  padding: 4px 10px !important;
                  font: 400 var(--pm-texto)/1.35 var(--pm-font) !important;
                  color: var(--pm-tinta) !important;
                }
                #pm-compose-tabs button[aria-selected="true"] { font-weight: 600 !important; }
                #pm-compose-tabs button[aria-selected="true"]::after {
                  background: var(--pm-verde) !important;
                  height: 3px !important;
                  inset-inline: 10px !important;
                }

                /* Faixa e barra de formatação. O Thunderbird conserva os menus e os comandos. */
                :is(#compose-toolbox #composeToolbar2, .pm-compose-tools, #compose-toolbar-menubar2, #FormatToolbar) {
                  box-sizing: border-box !important;
                  flex-wrap: wrap !important;
                  align-items: center !important;
                  gap: 4px !important;
                  min-inline-size: 0 !important;
                  block-size: auto !important;
                  min-block-size: calc(var(--pm-altura) + 10px) !important;
                  max-block-size: none !important;
                  margin: 3px var(--pm-margem) 10px !important;
                  padding: 4px 8px !important;
                  border: 1px solid var(--pm-traco) !important;
                  border-radius: 14px !important;
                  color: var(--pm-tinta) !important;
                  background: var(--pm-faixa) !important;
                  box-shadow: var(--pm-sombra-faixa) !important;
                }
                #mail-menubar, .pm-compose-tools .pm-compose-group {
                  flex-wrap: wrap !important;
                  align-items: center !important;
                  gap: 4px !important;
                  min-inline-size: 0 !important;
                }
                #composeToolbar2 > toolbarspring { flex-basis: 0 !important; min-width: 0 !important; }
                :is(
                    #composeToolbar2 > toolbarbutton, .pm-compose-tool, #mail-menubar > menu,
                    #composeToolbar2 .toolbarbutton-menubutton-button, #extraAddressRowsArea button,
                    #FormatToolbar > toolbarbutton, #FormatToolbar > menulist) {
                  appearance: none !important;
                  box-sizing: border-box !important;
                  min-block-size: var(--pm-altura) !important;
                  block-size: auto !important;
                  margin: 0 !important;
                  padding: 4px 7px !important;
                  align-items: center !important;
                  justify-content: center !important;
                  gap: 6px !important;
                  border: 0 !important;
                  border-radius: 4px !important;
                  color: var(--pm-tinta) !important;
                  background: transparent !important;
                  font: 400 var(--pm-fonte)/1.35 var(--pm-font) !important;
                  box-shadow: none !important;
                }
                #composeToolbar2 .toolbarbutton-text, .pm-compose-tool .toolbarbutton-text {
                  margin: 0 !important;
                  padding: 0 !important;
                  font: inherit !important;
                  color: inherit !important;
                }
                #composeToolbar2 > :is(#button-attach,#button-save,#spellingButton) {
                  padding: 0 !important;
                  gap: 0 !important;
                }
                #compose-toolbox #composeToolbar2 toolbarbutton:not(#button-send):not(:hover,[checked="true"],[open="true"]) {
                  background: transparent !important;
                }
                #composeToolbar2 .toolbarbutton-menubutton-dropmarker::after {
                  content: "" !important;
                  display: block;
                  inline-size: 6px; block-size: 6px;
                  border: solid currentColor;
                  border-width: 0 1px 1px 0;
                  transform: rotate(45deg);
                  margin-block-end: 3px;
                }
                #composeToolbar2 .toolbarbutton-menubutton-dropmarker {
                  justify-content: center !important;
                  align-items: center !important;
                  box-sizing: border-box !important;
                  inline-size: 24px !important;
                  min-block-size: var(--pm-altura) !important;
                  padding: 7px !important;
                  border: none !important;
                  background: linear-gradient(var(--pm-traco) 0 0) left center/1px 18px no-repeat !important;
                }

                /* Glifos do Editor. Nos botões duplos o ícone pertence à ação principal. */
                #button-send, [command="cmd_sendButton"] { --pm-glifo: "\\E724"; }
                #button-encryption, [data-menu="encryptionMenu"] { --pm-glifo: "\\E72E"; }
                #spellingButton, [command="cmd_spelling"] { --pm-glifo: "\\E9D5"; }
                #button-save { --pm-glifo: "\\E74E"; }
                #button-contacts { --pm-glifo: "\\E716"; }
                #pmvni-signature-button { --pm-glifo: "\\E70F"; }
                #button-attach, [command="cmd_attachFile"] { --pm-glifo: "\\E723"; }
                [data-menu="menu_Attach"] { --pm-glifo: "\\E7C3"; }
                [command="cmd_link"] { --pm-glifo: "\\E71B"; }
                [command="cmd_image"] { --pm-glifo: "\\EB9F"; }
                [command="cmd_InsertTable"] { --pm-glifo: "\\E80A"; }
                [data-menu="insertMenu"] { --pm-glifo: "\\E710"; }
                [data-menu="priorityMenu"] { --pm-glifo: "\\E7C1"; }
                [data-menu="optionsMenu"] { --pm-glifo: "\\E713"; }
                [command="cmd_print"] { --pm-glifo: "\\E749"; }
                :is(
                    #button-send, #button-encryption, #button-contacts, #pmvni-signature-button,
                    #spellingButton, #button-save, #button-attach, .pm-compose-tool:not(.pm-format-shortcut))
                    > .toolbarbutton-icon,
                #composeToolbar2 :is(#spellingButton,#button-save,#button-attach) .toolbarbutton-menubutton-button > .toolbarbutton-icon {
                  display: none !important;
                }
                #composeToolbar2 > :is(#spellingButton,#button-save,#button-attach)::before { content: none !important; }
                :is(
                    #button-send, #button-encryption, #button-contacts, #pmvni-signature-button,
                    :is(#spellingButton,#button-save,#button-attach) > .toolbarbutton-menubutton-button,
                    .pm-compose-tool:not(.pm-format-shortcut))::before {
                  content: var(--pm-glifo, none) !important;
                  font: var(--pm-icone)/1 "Segoe Fluent Icons", "Segoe MDL2 Assets" !important;
                  display: grid !important;
                  place-items: center !important;
                  align-self: center !important;
                  flex: none !important;
                  inline-size: var(--pm-icone) !important;
                  block-size: var(--pm-icone) !important;
                  margin: 0 !important;
                  padding: 0 !important;
                  color: inherit !important;
                  background: none !important;
                  mask: none !important;
                  opacity: 1 !important;
                }

                #FormatToolbar > toolbarseparator {
                  inline-size: 1px !important;
                  block-size: 18px !important;
                  margin: 0 3px !important;
                  border: 0 !important;
                  background: var(--pm-traco) !important;
                }
                #FormatToolbox #FormatToolbar > toolbarbutton {
                  padding-inline: 4px !important;
                  min-inline-size: var(--pm-altura) !important;
                }
                #FormatToolbox #FormatToolbar > toolbarbutton[type="menu"] {
                  padding-inline-end: 4px !important;
                  gap: 4px !important;
                }
                #FormatToolbox #FormatToolbar > toolbarbutton[type="menu"]::after {
                  content: "" !important;
                  display: block !important;
                  inline-size: 6px; block-size: 6px;
                  border: solid currentColor;
                  border-width: 0 1px 1px 0;
                  transform: rotate(45deg);
                  margin: 0 3px 3px;
                }
                #FormatToolbox #FormatToolbar > menulist {
                  justify-content: flex-start !important;
                  margin-inline-end: 3px !important;
                  border: 1px solid var(--pm-traco) !important;
                }
                #FormatToolbox #FormatToolbar { gap: 1px !important; }
                #ColorButtons :is(#TextColorButton, #BackgroundColorButton) {
                  border: 1px solid var(--pm-inativo) !important;
                }

                /* De, Para e Assunto usam as mesmas colunas da grade nativa. */
                #composeContentBox { min-inline-size: 0 !important; padding: 0 !important; margin: 0 !important; }
                #composeContentBox #FormatToolbox { min-inline-size: 0 !important; }
                #composeContentBox #MsgHeadersToolbar {
                  min-inline-size: 0 !important;
                  padding: 4px calc(var(--pm-margem) + 8px) 10px !important;
                  grid-template-columns: 24px 72px minmax(0,1fr) !important;
                  background: transparent !important;
                  border: none !important;
                }
                #top-gradient-box, #recipientsContainer, #subject-box, #recipientsContainer .address-row,
                #identity-container, #msgSubjectBox {
                  min-inline-size: 0 !important;
                  margin: 0 !important;
                  align-items: center !important;
                }
                #recipientsContainer { padding-block: 6px !important; row-gap: 6px !important; }
                #composeContentBox #MsgHeadersToolbar :is(#identityLabel-box, #subjectLabel-box, .address-label-container) {
                  padding: 0 !important;
                  margin: 0 !important;
                  min-inline-size: 64px !important;
                  min-block-size: var(--pm-altura) !important;
                  align-items: center !important;
                  justify-content: end !important;
                }
                #composeContentBox #MsgHeadersToolbar :is(#identityLabel, #subjectLabel, .address-label-container label) {
                  margin: 0 10px 0 0 !important;
                  text-transform: none !important;
                  font: 600 var(--pm-texto)/1.3 var(--pm-font) !important;
                  color: var(--pm-apoio) !important;
                }
                #composeContentBox #MsgHeadersToolbar :is(#msgSubjectContainer, #msgIdentity, .address-container) {
                  box-sizing: border-box !important;
                  margin: 0 !important;
                  padding: 0 8px !important;
                  min-inline-size: 0 !important;
                  min-block-size: var(--pm-altura) !important;
                  font: 400 var(--pm-texto)/1.3 var(--pm-font) !important;
                  background: var(--pm-papel) !important;
                  color: var(--pm-tinta) !important;
                  border: 1px solid var(--pm-traco) !important;
                  border-bottom-color: var(--pm-inativo) !important;
                  border-radius: 8px !important;
                  outline: none !important;
                  box-shadow: none !important;
                }
                #composeContentBox #MsgHeadersToolbar :is(#msgSubject, .address-container > input) {
                  margin: 0 !important;
                  padding: 0 !important;
                  border: 0 !important;
                  min-block-size: 26px !important;
                  background: transparent !important;
                  box-shadow: none !important;
                  font: 400 var(--pm-texto)/1.3 var(--pm-font) !important;
                  color: var(--pm-tinta) !important;
                }
                #composeContentBox #MsgHeadersToolbar #msgIdentity::before {
                  font: 600 var(--pm-fonte)/1 var(--pm-font) !important;
                  color: var(--pm-verde) !important;
                  background: var(--pm-ativo) !important;
                  inline-size: 22px !important;
                  block-size: 22px !important;
                  flex-basis: 22px !important;
                }
                #MsgHeadersToolbar .address-pill:not([selected], .editing, .invalid-address) {
                  border-radius: 4px !important;
                  background-color: var(--pm-ativo) !important;
                  color: var(--pm-tinta) !important;
                }
                #extraAddressRowsArea { margin: 0 0 0 6px !important; gap: 2px !important; }
                #extraAddressRowsArea::before { content: none !important; }
                #composeContentBox #MsgHeadersToolbar :is(#msgSubjectContainer, .address-container, #msgIdentity):focus-within {
                  border-bottom-color: var(--pm-verde) !important;
                  box-shadow: inset 0 -1px var(--pm-verde) !important;
                }

                /* A superfície é opaca e não altera o documento da mensagem. */
                #messageEditor { background: var(--pm-folha) !important; }
                #messageArea {
                  background: var(--pm-folha) !important;
                  color: var(--pm-tinta) !important;
                  margin: 0 var(--pm-margem) 12px !important;
                  padding: 8px !important;
                  border: 1px solid var(--pm-traco) !important;
                  border-radius: 16px !important;
                  box-shadow: var(--pm-sombra-folha) !important;
                }
                #messageArea:focus-within {
                  outline: 2px solid var(--pm-verde) !important;
                  outline-offset: -2px !important;
                }
                #headersSplitter:not(:hover, :active) { border-color: transparent !important; }
                #status-bar {
                  min-block-size: 26px !important;
                  padding-inline: var(--pm-margem) !important;
                  border-top: 1px solid var(--pm-traco) !important;
                  color: var(--pm-apoio) !important;
                  background: var(--pm-rodape) !important;
                  box-shadow: none !important;
                }

                :is(#composeToolbar2 toolbarbutton, .pm-compose-tool, #FormatToolbar toolbarbutton,
                    #pm-compose-tabs button, #extraAddressRowsArea button, #mail-menubar > menu):not([disabled],[aria-disabled="true"]):hover {
                  background-color: var(--pm-hover) !important;
                }
                :is(#composeToolbar2 toolbarbutton, .pm-compose-tool, #FormatToolbar toolbarbutton,
                    #extraAddressRowsArea button, #mail-menubar > menu):is([checked="true"], [open="true"], [aria-expanded="true"]) {
                  color: var(--pm-verde) !important;
                  background-color: var(--pm-ativo) !important;
                }
                #compose-toolbox :is(#composeToolbar2 #button-send, #pm-compose-send-slot .pm-compose-tool):not([disabled]) {
                  background-color: var(--pm-verde) !important;
                  color: var(--pm-sobre-verde) !important;
                }
                #compose-toolbox :is(#composeToolbar2 #button-send, #pm-compose-send-slot .pm-compose-tool):not([disabled]):hover {
                  background-color: color-mix(in srgb, var(--pm-verde) 90%, var(--pm-sobre-verde)) !important;
                }
                :is(#composeToolbar2 toolbarbutton, .pm-compose-tool, #mail-menubar > menu,
                    #FormatToolbar > toolbarbutton, #FormatToolbar > menulist):is([disabled], [aria-disabled="true"]) {
                  color: var(--pm-inativo) !important;
                  opacity: 1 !important;
                }
                #compose-toolbox :is(#composeToolbar2 #button-send, #pm-compose-send-slot .pm-compose-tool)[disabled] {
                  background-color: var(--pm-traco) !important;
                  color: var(--pm-apoio) !important;
                }
                :is(#compose-toolbox, #FormatToolbox, #extraAddressRowsArea) :is(button, toolbarbutton, menulist, menu):focus-visible {
                  outline: 2px solid var(--pm-verde) !important;
                  outline-offset: -2px !important;
                }
              }
              @media (forced-colors: active) {
                :root#msgcomposeWindow {
                  --pm-tinta: CanvasText; --pm-apoio: CanvasText; --pm-papel: Canvas;
                  --pm-verde: Highlight; --pm-sobre-verde: HighlightText; --pm-inativo: GrayText;
                  --pm-traco: CanvasText; --pm-hover: ButtonFace; --pm-ativo: ButtonFace;
                }
                :root#msgcomposeWindow[data-pm-compose-tab]:not([data-pm-compose-customizing])
                    #composeContentBox #MsgHeadersToolbar :is(#msgSubjectContainer, .address-container, #msgIdentity):focus-within {
                  outline: 2px solid Highlight !important;
                  outline-offset: -2px !important;
                  box-shadow: none !important;
                }
                :root#msgcomposeWindow[data-pm-compose-tab]:not([data-pm-compose-customizing])
                    #compose-toolbox :is(#composeToolbar2 #button-send, #pm-compose-send-slot .pm-compose-tool)[disabled] {
                  background-color: ButtonFace !important;
                  border: 1px solid GrayText !important;
                  color: GrayText !important;
                }
              }
            }
            `;
            const folhas = Cc["@mozilla.org/content/style-sheet-service;1"].getService(Ci.nsIStyleSheetService);
            let anterior, modo;
            function aplicarTema(novo) {
              if (modo === novo) return;
              const css = cssDoTema(novo === "light" || novo === "dark" ? "color-scheme: " + novo + " !important;" : "");
              const uri = Services.io.newURI("data:text/css;charset=UTF-8," + encodeURIComponent(css));
              if (!folhas.sheetRegistered(uri, folhas.USER_SHEET)) folhas.loadAndRegisterSheet(uri, folhas.USER_SHEET);
              if (anterior && !anterior.equals(uri) && folhas.sheetRegistered(anterior, folhas.USER_SHEET))
                folhas.unregisterSheet(anterior, folhas.USER_SHEET);
              anterior = uri;
              modo = novo;
            }
            aplicarTema(inicial);

            // Só lê a indicação de tema quando o Editor substitui o arquivo da ponte.
            // A nova folha entra antes da remoção da anterior para evitar um quadro sem estilo.
            const ponte = env.get("PMVNI_PROCESS_BRIDGE");
            if (ponte) {
              const arquivo = Cc["@mozilla.org/file/local;1"].createInstance(Ci.nsIFile);
              arquivo.initWithPath(ponte);
              arquivo.append("tema-editor.txt");
              let ultima = 0;
              const { setInterval } = ChromeUtils.importESModule("resource://gre/modules/Timer.sys.mjs");
              setInterval(() => {
                try {
                  // O nsIFile do Windows pode reter os metadados da versão anterior.
                  const data = arquivo.clone().lastModifiedTime;
                  if (data === ultima) return;
                  const fluxo = Cc["@mozilla.org/network/file-input-stream;1"].createInstance(Ci.nsIFileInputStream);
                  fluxo.init(arquivo, 1, 0, 0);
                  try {
                    const leitor = Cc["@mozilla.org/scriptableinputstream;1"].createInstance(Ci.nsIScriptableInputStream);
                    leitor.init(fluxo);
                    const valor = leitor.read(Math.min(8, leitor.available()));
                    if (valor === "dark" || valor === "light") aplicarTema(valor);
                    ultima = data;
                  } finally { fluxo.close(); }
                } catch (erro) { if (arquivo.exists()) Cu.reportError(erro); }
              }, 500);
            }

            Services.obs.addObserver(doc => {
              if (doc.documentURI !== "chrome://messenger/content/messengercompose/messengercompose.xhtml") return;
              const janela = doc.defaultView;
              // A composição importa os botões da mesma moldura usada em messenger.xhtml.
              // Só substituir a barra do Windows depois que a extensão montar o cabeçalho.
              janela.addEventListener("load", () => {
                const raiz = doc.documentElement;
                const faixa = doc.getElementById("compose-toolbox");
                if (!faixa || raiz.hasAttribute("customtitlebar") || !janela.matchMedia("(-moz-platform: windows)").matches) return;

                const controles = doc.createXULElement("hbox");
                controles.id = "pm-controles-composicao";
                controles.className = "titlebar-buttonbox-container";
                const grupo = doc.createXULElement("hbox");
                grupo.className = "titlebar-buttonbox titlebar-color";
                controles.append(grupo);
                function botao(tipo, legenda, acao) {
                  const b = doc.createXULElement("toolbarbutton");
                  b.className = "titlebar-button titlebar-" + tipo;
                  b.setAttribute("titlebar-btn", tipo === "restore" ? "max" : tipo);
                  b.setAttribute("data-l10n-id", "messenger-window-" + legenda + "-button");
                  b.addEventListener("command", acao);
                  grupo.append(b);
                }
                botao("min", "minimize", () => janela.minimize());
                botao("max", "maximize", () => janela.maximize());
                botao("restore", "restore-down", () => janela.restore());
                // O comando da composição pergunta se deve salvar as alterações.
                botao("close", "close", () => janela.goDoCommand("cmd_close"));

                function ajustarMoldura() {
                  const usar = raiz.hasAttribute("data-pm-compose-tab") &&
                    !raiz.hasAttribute("data-pm-compose-customizing") && faixa.querySelector("#pm-compose-heading");
                  if (usar && !controles.isConnected) {
                    // A extensão regrava o texto do título ao alternar entre as guias.
                    doc.body.append(controles);
                    raiz.setAttribute("customtitlebar", "true");
                  } else if (!usar && controles.isConnected) {
                    raiz.removeAttribute("customtitlebar");
                    controles.remove();
                  }
                }
                const observador = new janela.MutationObserver(ajustarMoldura);
                observador.observe(raiz, { attributeFilter: ["data-pm-compose-tab", "data-pm-compose-customizing"] });
                observador.observe(faixa, { childList: true });
                janela.addEventListener("unload", () => observador.disconnect(), { once: true });
                ajustarMoldura();
              }, { once: true });
              // O seletor De renderiza o nome da conta dentro de um componente XUL.
              // Ocultar só a repetição do endereço, mantendo as descrições distintas e o menu nativo.
              janela.addEventListener("compose-window-init", () => {
                const de = doc.getElementById("msgIdentity");
                const rotulo = de?.shadowRoot?.querySelector('[part="description"]');
                if (!rotulo) return;
                let oculto = false;
                function ajustarDescricao() {
                  const conta = (de.getAttribute("description") || "").trim().toLowerCase();
                  const nome = (de.getAttribute("label") || "").trim().toLowerCase();
                  const repetida = !!conta && (nome == conta || nome.endsWith("<" + conta + ">"));
                  if (repetida == oculto) return;
                  oculto = repetida;
                  if (repetida) rotulo.style.setProperty("display", "none", "important");
                  else rotulo.style.removeProperty("display");
                }
                ajustarDescricao();
                const observar = new janela.MutationObserver(ajustarDescricao);
                observar.observe(de, { attributes: true, attributeFilter: ["label", "description"] });
                janela.addEventListener("unload", () => observar.disconnect(), { once: true });
              }, { capture: true, once: true });
            }, "document-element-inserted");
          })();
        } catch (e) { if (typeof Cu != "undefined") Cu.reportError(e); }

        """;
}
