namespace Pmvni.App;

/// <summary>Complementa os controles do Cartões Fluent apenas na sessão incorporada.
/// A folha é registrada em memória, fora do conteúdo e da composição de mensagens.</summary>
internal static class EstiloDoCorreio
{
    internal const string Script = """
        try {
          (function () {
            const env = Cc["@mozilla.org/process/environment;1"].getService(Ci.nsIEnvironment);
            if (env.get("PMVNI_EDITOR_NAV") != "1") return;
            const modo = env.get("PMVNI_EDITOR_THEME");
            const tema = modo == "light" || modo == "dark" ? "color-scheme: " + modo + " !important;" : "";
            const css = `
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
                .pm-conv-head { gap: var(--pm-gap) !important; flex-wrap: wrap; }
                .pm-conv-head .pm-conv-titles { flex-basis: min(12rem, 100%) !important; }
                .pm-conv-subject { font-size: clamp(1.125rem, 4vw, 1.375rem) !important; font-weight: 600 !important; }
                :is(#fc-project-filters button, .fc-owner-strip button, .pm-conv-reply, .pm-conv-send,
                    .pm-conv-back, .pm-att-save-all, .pm-earlier-original, .pm-sig-toggle) {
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
                :is(.pm-conv-reply, .pm-conv-send, .pm-att-save-all) { padding-inline: var(--pm-inset) !important; }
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
                  :is(.pm-conv-reply, .pm-conv-send, .pm-att-save-all):not(:disabled) {
                    background: var(--pm-tonal) !important;
                    color: var(--pm-on-tonal) !important;
                    border: 1px solid var(--pm-line) !important;
                  }
                  #fc-project-filters [role="tab"][aria-selected="true"] { font-weight: 600 !important; }
                  :is(#fc-project-filters button, .pm-conv-back, .pm-sig-toggle, .pm-earlier-original):enabled:hover {
                    background-color: var(--pm-selected) !important;
                  }
                  :is(.pm-conv-reply, .pm-conv-send, .pm-att-save-all):enabled:hover {
                    background-color: var(--pm-hover) !important;
                  }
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
            }
            `;
            const folhas = Cc["@mozilla.org/content/style-sheet-service;1"].getService(Ci.nsIStyleSheetService);
            const uri = Services.io.newURI("data:text/css;charset=UTF-8," + encodeURIComponent(css));
            if (!folhas.sheetRegistered(uri, folhas.USER_SHEET)) folhas.loadAndRegisterSheet(uri, folhas.USER_SHEET);
          })();
        } catch (e) { if (typeof Cu != "undefined") Cu.reportError(e); }

        """;
}
