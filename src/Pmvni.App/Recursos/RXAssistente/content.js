(() => {
  const DEFAULTS = {
    enabled: true,
    attendantName: "",
    attendants: [],
    activeAttendantId: "",
    companyName: "",
    signatureEnabled: true,
    signatureTemplate: "Atendimento: {atendente} | {empresa}",
    signatureCooldownMinutes: 0,
    signatureEveryMessages: 1,
    conversationResetMinutes: 30,
    signatureConversationStates: {},
    signatureConversationAliases: {},
    signatureStateSchema: "contact-label-v1",
    toolbarPosition: null,
    shortcuts: [
      {label:"📍 Endereço", text:""},
      {label:"📞 Telefone", text:""},
      {label:"🌐 Site", text:""},
      {label:"📄 Catálogo", text:""}
    ]
  };

  const SYNC_KEYS = ["attendants","companyName","signatureEnabled","signatureTemplate","signatureCooldownMinutes","signatureEveryMessages","conversationResetMinutes","shortcuts"];
  const LOCAL_KEYS = ["enabled","activeAttendantId","attendantName","signatureConversationStates","signatureConversationAliases","signatureStateSchema","toolbarPosition"];

  let settings = {...DEFAULTS};
  let sendingNow = false;
  let clickingSend = null;
  let editingNow = false;
  let shortcutSending = false;
  let lastShortcutAction = { key: "", at: 0 };
  let activeComposer = null;
  let lastSidebarConversationLabel = "";
  let lastSidebarConversationAt = 0;
  let currentConversationLabel = "";
  let lastStableConversationIdentity = null;

  const sleep = ms => new Promise(r => setTimeout(r, ms));

  async function ensureSyncInitialized() {
    const sync = await chrome.storage.sync.get([...SYNC_KEYS, "rxSyncInitialized"]);
    if (sync.rxSyncInitialized) return sync;
    const hasSyncData = SYNC_KEYS.some(k => Object.prototype.hasOwnProperty.call(sync, k));
    if (hasSyncData) {
      await chrome.storage.sync.set({rxSyncInitialized:true});
      return {...sync, rxSyncInitialized:true};
    }
    const legacy = await chrome.storage.local.get([...SYNC_KEYS, "attendantName", "attendants"]);
    const seed = {};
    for (const k of SYNC_KEYS) seed[k] = Object.prototype.hasOwnProperty.call(legacy,k) ? legacy[k] : DEFAULTS[k];
    if ((!Array.isArray(seed.attendants) || !seed.attendants.length) && String(legacy.attendantName || "").trim()) {
      seed.attendants = [{id:`att_${Date.now().toString(36)}`, name:String(legacy.attendantName).trim()}];
    }
    seed.rxSyncInitialized = true;
    await chrome.storage.sync.set(seed);
    return seed;
  }

  async function refreshState() {
    const [sync, localRaw] = await Promise.all([
      ensureSyncInitialized(),
      chrome.storage.local.get(LOCAL_KEYS)
    ]);

    // v1.0.200: a identificação da conversa passou a usar uma chave estável baseada
    // somente no nome/telefone mostrado pelo WhatsApp. Estados/aliases das versões
    // anteriores podiam conter JIDs alternando entre @lid/@c.us e ficaram inconsistentes.
    // Faz uma limpeza UMA ÚNICA VEZ após atualizar, para começar o controle correto.
    let local = localRaw;
    if (localRaw.signatureStateSchema !== "contact-label-v1") {
      await chrome.storage.local.set({
        signatureConversationStates: {},
        signatureConversationAliases: {},
        signatureStateSchema: "contact-label-v1"
      });
      local = {
        ...localRaw,
        signatureConversationStates: {},
        signatureConversationAliases: {},
        signatureStateSchema: "contact-label-v1"
      };
    }

    settings = {...DEFAULTS, ...sync, ...local};
    if (!settings.enabled) activeComposer = null;
    const list = Array.isArray(settings.attendants) ? settings.attendants.filter(x => String(x?.name || "").trim()) : [];
    settings.attendants = list.map(x => ({id:String(x.id || ""), name:String(x.name || "").trim()}));
    let active = settings.attendants.find(x => x.id === settings.activeAttendantId);
    if (!active) active = settings.attendants[0] || null;
    settings.activeAttendantId = active?.id || "";
    settings.attendantName = active?.name || "";
    updateToolbarState();
  }

  function visible(el) {
    if (!el) return false;
    const r = el.getBoundingClientRect();
    const s = getComputedStyle(el);
    return r.width > 0 && r.height > 0 && s.visibility !== "hidden" && s.display !== "none";
  }

  function looksLikeComposer(el) {
    if (!el || el.getAttribute?.("contenteditable") !== "true" || !visible(el)) return false;
    const aria = `${el.getAttribute("aria-label") || ""} ${el.getAttribute("aria-placeholder") || ""} ${el.getAttribute("data-placeholder") || ""}`.toLowerCase();
    if (/pesquis|search|buscar|filtrar|filter/.test(aria)) return false;
    const r = el.getBoundingClientRect();
    const inMain = !!el.closest("#main, [role='main']");
    const inFooter = !!el.closest("footer");
    const roleTextbox = el.getAttribute("role") === "textbox";
    const msgHint = /mensagem|message|digite|type a message/.test(aria);
    const nearBottom = r.top > window.innerHeight * 0.45;
    return (inFooter || msgHint || (inMain && roleTextbox && nearBottom));
  }

  function composerFromTarget(target) {
    const editable = target?.closest?.('[contenteditable="true"]');
    return looksLikeComposer(editable) ? editable : null;
  }

  function findComposer() {
    const current = activeComposer?.deref();
    if (current?.isConnected && looksLikeComposer(current)) return current;
    activeComposer = null;
    const candidates = [...document.querySelectorAll('[contenteditable="true"][role="textbox"], [contenteditable="true"][aria-placeholder], footer [contenteditable="true"]')]
      .filter(looksLikeComposer);
    if (!candidates.length) return null;
    candidates.sort((a, b) => b.getBoundingClientRect().top - a.getBoundingClientRect().top);
    activeComposer = new WeakRef(candidates[0]);
    return candidates[0];
  }

  function normalizeText(text) {
    return String(text || "")
      .replace(/\u00a0/g, " ")
      .replace(/\r/g, "")
      .replace(/[ \t]+\n/g, "\n")
      .replace(/\n[ \t]+/g, "\n")
      .replace(/\n{3,}/g, "\n\n")
      .trim();
  }

  // Atalhos precisam preservar exatamente as quebras de linha/linhas em branco
  // cadastradas no textarea. Não usamos normalizeText aqui porque ele foi criado
  // para mensagens comuns e pode compactar a formatação vertical.
  function normalizeShortcutText(text) {
    return String(text ?? "")
      .replace(/\u00a0/g, " ")
      .replace(/\r\n?/g, "\n");
  }

  function getTextPreserveBreaks(el) {
    return normalizeShortcutText(el?.innerText ?? el?.textContent ?? "");
  }

  function canonicalShortcutLayout(text) {
    return normalizeShortcutText(text)
      .split("\n")
      .map(line => line.replace(/[ \t]+$/g, ""))
      .join("\n")
      .replace(/^\n+|\n+$/g, "");
  }

  function getText(el) {
    return normalizeText(el?.innerText || el?.textContent || "");
  }

  function placeCaretAtEnd(el) {
    if (!el) return;
    const sel = window.getSelection();
    const range = document.createRange();
    range.selectNodeContents(el);
    range.collapse(false);
    sel.removeAllRanges();
    sel.addRange(range);
  }

  function dispatchComposerInput(el, data, inputType="insertText") {
    try {
      el.dispatchEvent(new InputEvent("input", {bubbles:true, cancelable:false, inputType, data}));
    } catch (_) {
      el.dispatchEvent(new Event("input", {bubbles:true}));
    }
  }

  // Acrescente somente o sufixo. Reescrever todo o compositor perde menções,
  // formatação e trechos legítimos que coincidam com o modelo da assinatura.
  async function appendSignature(composer, suffix, current, lexical) {
    composer.focus();
    placeCaretAtEnd(composer);
    // O Lexical desfaz a inserção de parágrafos feita por execCommand. Atualize
    // a seleção do modelo antes da colagem local, sem tocar na área de transferência.
    if (lexical) document.dispatchEvent(new Event("selectionchange"));
    if (!current() || document.activeElement !== composer) return false;
    if (lexical) {
      const data = new DataTransfer();
      data.setData("text/plain", suffix);
      composer.dispatchEvent(new ClipboardEvent("paste", {bubbles:true, cancelable:true, clipboardData:data}));
    } else {
      if (!document.execCommand("insertText", false, suffix)) return false;
      dispatchComposerInput(composer, suffix);
    }
    await sleep(140);
    return true;
  }

  function isSendButton(btn) {
    if (!btn || !visible(btn)) return false;
    if (btn.querySelector?.('[data-icon="send"]')) return true;
    if (btn.matches?.('[data-icon="send"]')) return true;
    return ["aria-label", "title"].some(attr =>
      /^(?:enviar(?: mensagem)?|send(?: message)?)(?:\s*\(enter\))?$/i.test(btn.getAttribute(attr)?.trim() || ""));
  }

  function sendTarget(composer) {
    const main = composer.closest("#main") || composer.closest('[role="main"]');
    const root = composer.closest("footer") || main;
    const header = headerConversationLabel(main);
    const selection = lastSidebarConversationAt;
    // O WhatsApp pode trocar a conversa reutilizando o mesmo editor.
    const current = () => settings.enabled && composer.isConnected && root?.contains(composer) &&
      looksLikeComposer(composer) && (!main || main.contains(composer)) &&
      lastSidebarConversationAt === selection && headerConversationLabel(main) === header;
    return {root, current};
  }

  async function waitForSendButton(root, current, timeout = 1100) {
    const started = Date.now();
    while (Date.now() - started < timeout && current()) {
      const buttons = [...root.querySelectorAll('button,[role="button"]')].filter(btn =>
        !btn.disabled && btn.getAttribute("aria-disabled") !== "true" && isSendButton(btn));
      const button = buttons.find(btn => btn.querySelector('[data-icon="send"]')) ||
        (buttons.length === 1 ? buttons[0] : null);
      if (button) return button;
      await sleep(40);
    }
    return null;
  }

  function renderSignatureTemplate() {
    return String(settings.signatureTemplate || "")
      .replaceAll("{atendente}", settings.attendantName || "")
      .replaceAll("{empresa}", settings.companyName || "")
      .replace(/\r/g, "");
  }

  function formatSignature() {
    return normalizeText(renderSignatureTemplate());
  }

  function signatureSeparator() {
    const raw = renderSignatureTemplate();
    const leading = raw.match(/^[ \t\n]*/)?.[0] || "";
    const leadingBreaks = (leading.match(/\n/g) || []).length;
    return leadingBreaks > 0 ? "\n\n" : "\n";
  }

  // Inserção dedicada aos atalhos.
  // v1.0.205: o WhatsApp Web atual pode achatar \n quando usamos execCommand.
  // Aqui montamos UMA VEZ a estrutura visual no próprio contenteditable (texto + BR),
  // notificamos o editor e nunca executamos uma segunda inserção que possa duplicar.
  function shortcutLineCount(text) {
    return normalizeShortcutText(text).split("\n").length;
  }

  function shortcutNonEmptyLines(text) {
    return normalizeShortcutText(text)
      .split("\n")
      .map(line => line.replace(/[ \t]+$/g, ""))
      .filter(line => line.length > 0);
  }

  // Lê o DOM do composer preservando BRs e blocos, sem depender apenas de innerText.
  function composerDomLayoutText(el) {
    if (!el) return "";
    const out = [];
    const BLOCKS = new Set(["DIV","P","LI"]);

    function walk(node) {
      if (node.nodeType === Node.TEXT_NODE) {
        out.push(node.nodeValue || "");
        return;
      }
      if (node.nodeType !== Node.ELEMENT_NODE) return;
      const tag = node.tagName;
      if (tag === "BR") {
        out.push("\n");
        return;
      }
      const before = out.length;
      for (const child of node.childNodes) walk(child);
      if (BLOCKS.has(tag) && out.length > before) {
        if (out[out.length - 1] !== "\n") out.push("\n");
      }
    }

    for (const child of el.childNodes) walk(child);
    return normalizeShortcutText(out.join("")).replace(/\n+$/g, "");
  }

  function shortcutLayoutMatches(actual, desired) {
    const a = canonicalShortcutLayout(actual);
    const d = canonicalShortcutLayout(desired);
    if (a === d) return true;

    const aLines = shortcutNonEmptyLines(a);
    const dLines = shortcutNonEmptyLines(d);
    if (aLines.length !== dLines.length) return false;
    if (aLines.some((line, i) => line !== dLines[i])) return false;

    // Não aceita texto achatado: se o atalho pedido tinha quebras, o editor também precisa ter.
    const aBreaks = Math.max(0, shortcutLineCount(a) - 1);
    const dBreaks = Math.max(0, shortcutLineCount(d) - 1);
    return aBreaks >= dBreaks;
  }

  async function clearComposerForShortcut(el, current) {
    const before = getTextPreserveBreaks(el);
    try {
      if (!current()) return false;
      el.focus();
      if (!current() || getTextPreserveBreaks(el) !== before) return false;
      // Limpa DOM e conteúdo visual de forma atômica. Isso evita que uma tentativa
      // anterior permaneça no editor e seja somada à próxima.
      el.replaceChildren();
      dispatchComposerInput(el, "", "deleteContentBackward");
      await sleep(80);
      return current() && !canonicalShortcutLayout(composerDomLayoutText(el)) && !canonicalShortcutLayout(getTextPreserveBreaks(el));
    } catch (_) {
      return false;
    }
  }

  function buildShortcutFragment(desired) {
    const frag = document.createDocumentFragment();
    const lines = normalizeShortcutText(desired).split("\n");
    lines.forEach((line, index) => {
      if (line) frag.appendChild(document.createTextNode(line));
      if (index < lines.length - 1) frag.appendChild(document.createElement("br"));
    });
    return frag;
  }

  async function replaceComposerTextForShortcut(el, text) {
    if (!el) return false;
    const desired = normalizeShortcutText(text);
    if (!desired.trim()) return false;

    editingNow = true;
    try {
      const {current} = sendTarget(el);
      if (!await clearComposerForShortcut(el, current) || !current()) return false;

      el.focus();
      if (!current() || canonicalShortcutLayout(getTextPreserveBreaks(el)) || canonicalShortcutLayout(composerDomLayoutText(el))) return false;
      el.replaceChildren(buildShortcutFragment(desired));
      placeCaretAtEnd(el);

      // Um único input após o DOM já estar completo. Não há fallback que reinsira o texto.
      dispatchComposerInput(el, desired, "insertFromPaste");
      await sleep(180);
      if (!current()) return false;

      // Primeiro valida pela estrutura real do DOM; innerText fica só como apoio.
      const domText = composerDomLayoutText(el);
      if (shortcutLayoutMatches(domText, desired)) return true;
      if (shortcutLayoutMatches(getTextPreserveBreaks(el), desired)) return true;

      // Só remova o próprio atalho achatado. O atendente pode já ter editado o rascunho.
      const flat = canonicalShortcutLayout(desired).replace(/\n+/g, " ");
      if (desired.includes("\n") && canonicalShortcutLayout(domText) === flat &&
          canonicalShortcutLayout(getTextPreserveBreaks(el)) === flat)
        await clearComposerForShortcut(el, current);
      return false;
    } finally {
      setTimeout(() => { editingNow = false; }, 140);
    }
  }

  function toast(message, kind="info") {
    // O Editor trata o aviso pelo log. O evento não transporta texto da conversa ou da extensão.
    if (kind === "error" && !document.dispatchEvent(new Event("pmvni-rx-erro", {cancelable:true}))) return;
    let t = document.getElementById("rxwa-toast");
    if (!t) {
      t = document.createElement("div");
      t.id = "rxwa-toast";
      document.body.appendChild(t);
    }
    t.textContent = message;
    t.dataset.kind = kind;
    t.classList.add("show");
    clearTimeout(t._timer);
    t._timer = setTimeout(()=>t.classList.remove("show"), 3000);
  }

  function isExactShortcutMessage(text) {
    const current = canonicalShortcutLayout(text);
    if (!current) return false;
    return (settings.shortcuts || []).some(item => {
      const shortcutText = canonicalShortcutLayout(item?.text || "");
      return shortcutText && shortcutText === current;
    });
  }

  function safeInt(value, fallback = 0) {
    const n = Number.parseInt(value, 10);
    return Number.isFinite(n) ? Math.max(0, n) : fallback;
  }

  const RX_UI_TITLES = new Set([
    "pesquisar", "search", "menu", "mais opções", "more options", "dados do contato",
    "contact info", "informações do contato", "videochamada", "video call", "ligação",
    "voice call", "chamada de voz", "voltar", "back", "fixar", "desafixar", "arquivar",
    "clique aqui para dados do contato", "click here for contact info"
  ]);

  function normalizeConversationLabel(value) {
    return String(value || "").replace(/\u200e|\u200f/g, "").replace(/\s+/g, " ").trim();
  }

  function isLikelyConversationLabel(value) {
    const text = normalizeConversationLabel(value);
    if (!text || text.length > 180) return false;
    const low = text.toLowerCase();
    if (RX_UI_TITLES.has(low)) return false;
    if (/^(pesquisar|search|menu|mais opções|more options|chamada|ligação|videochamada|dados do contato|contact info)$/i.test(text)) return false;
    if (/^(online|digitando\.\.\.|typing\.\.\.|visto por último|last seen|clique aqui para dados do contato)$/i.test(text)) return false;
    return true;
  }

  function getChatMain() {
    // Prefere explicitamente o painel da conversa. Usar querySelector("#main, [role=main]")
    // podia capturar outro role=main da interface e fazer várias conversas compartilharem a mesma chave.
    const byId = document.getElementById("main");
    if (byId && visible(byId)) return byId;

    const composer = findComposer();
    const composerMain = composer?.closest?.('[role="main"]');
    if (composerMain && visible(composerMain)) return composerMain;

    const candidates = [...document.querySelectorAll('[role="main"]')].filter(visible);
    return candidates.find(el => el.querySelector('footer [contenteditable="true"], footer')) || candidates[0] || null;
  }

  function extractConversationJids(value) {
    const text = String(value || "");
    const re = /([0-9A-Za-z][0-9A-Za-z._:-]{1,}@(c\.us|g\.us|lid|s\.whatsapp\.net|broadcast|newsletter))/ig;
    const out = [];
    let m;
    while ((m = re.exec(text))) {
      const jid = String(m[1] || "").toLowerCase();
      if (jid && !out.includes(jid)) out.push(jid);
    }
    return out;
  }

  function conversationJidFromMessages(main) {
    if (!main) return "";
    const nodes = [...main.querySelectorAll("[data-id], [data-jid], [data-chat-id]")];
    for (let i = nodes.length - 1; i >= 0; i--) {
      const el = nodes[i];
      const values = [
        el.getAttribute("data-id"),
        el.getAttribute("data-jid"),
        el.getAttribute("data-chat-id")
      ];
      for (const value of values) {
        const jids = extractConversationJids(value);
        if (jids.length) return jids[0];
      }
    }
    return "";
  }

  function conversationJidFromRow(row) {
    if (!row) return "";
    const nodes = [row, ...row.querySelectorAll("[data-id], [data-jid], [data-chat-id], [id], [href]")].slice(0, 80);
    for (const el of nodes) {
      const values = [
        el.getAttribute?.("data-id"),
        el.getAttribute?.("data-jid"),
        el.getAttribute?.("data-chat-id"),
        el.getAttribute?.("id"),
        el.getAttribute?.("href")
      ];
      for (const value of values) {
        const jids = extractConversationJids(value);
        if (jids.length) return jids[0];
      }
    }
    return "";
  }

  function labelFromConversationRow(row) {
    if (!row) return "";

    const preferred = [...row.querySelectorAll('span[dir="auto"][title], [dir="auto"][title]')]
      .filter(visible)
      .map(el => normalizeConversationLabel(el.getAttribute("title")))
      .filter(isLikelyConversationLabel);
    if (preferred.length) return preferred[0];

    const titles = [...row.querySelectorAll("[title]")]
      .filter(visible)
      .map(el => normalizeConversationLabel(el.getAttribute("title")))
      .filter(isLikelyConversationLabel);
    if (titles.length) return titles[0];

    const ariaValues = [
      row.getAttribute?.("aria-label"),
      ...[...row.querySelectorAll("[aria-label]")].map(el => el.getAttribute("aria-label"))
    ].map(normalizeConversationLabel).filter(isLikelyConversationLabel);
    if (ariaValues.length) return ariaValues[0];

    const lines = String(row.innerText || row.textContent || "")
      .split(/\n+/).map(normalizeConversationLabel).filter(isLikelyConversationLabel);
    return lines[0] || "";
  }

  function activeSidebarConversationLabel() {
    const pane = document.querySelector("#pane-side");
    if (!pane) return lastSidebarConversationLabel || "";

    const active = pane.querySelector(
      '[aria-selected="true"], [data-selected="true"], [aria-current="true"], [data-active="true"]'
    );
    const label = labelFromConversationRow(active);
    return label || lastSidebarConversationLabel || "";
  }

  function headerConversationLabel(main) {
    const header = main?.querySelector("header");
    if (!header) return "";

    const selectors = [
      'span[dir="auto"][title]',
      '[dir="auto"][title]',
      'span[title]',
      '[title]'
    ];
    for (const selector of selectors) {
      const values = [...header.querySelectorAll(selector)]
        .filter(visible)
        .filter(el => !el.closest("button"))
        .map(el => normalizeConversationLabel(el.getAttribute("title")))
        .filter(isLikelyConversationLabel);
      if (values.length) return values[0];
    }

    const lines = String(header.innerText || header.textContent || "")
      .split(/\n+/).map(normalizeConversationLabel).filter(isLikelyConversationLabel);
    return lines[0] || "";
  }

  function canonicalConversationLabel(value) {
    return normalizeConversationLabel(value).toLowerCase();
  }

  function legacyLabelStateAliases(label) {
    const normalized = canonicalConversationLabel(label);
    if (!normalized) return [];
    return [
      `rxchat:label:${normalized}`,
      `chat6:label:${normalized}`,
      `chat5:label:${normalized}`,
      `chat4:label:${normalized}`,
      `chat3:label:${normalized}`,
      `chat2:label:${normalized}`
    ];
  }

  function identityFromLabel(label) {
    const cleanLabel = normalizeConversationLabel(label);
    const normalized = canonicalConversationLabel(cleanLabel);
    if (!normalized) return null;
    return {
      key: `rxcontact:${normalized}`,
      aliases: legacyLabelStateAliases(cleanLabel),
      label: cleanLabel,
      source: "label"
    };
  }

  function currentConversationSnapshot() {
    const main = getChatMain();
    const headerLabel = headerConversationLabel(main);
    const selectedLabel = activeSidebarConversationLabel();
    return {main, headerLabel, selectedLabel};
  }

  function rememberStableIdentity(identity) {
    if (identity?.key) {
      lastStableConversationIdentity = identity;
      currentConversationLabel = identity.label || currentConversationLabel;
    }
    return identity;
  }

  function getConversationIdentity() {
    const snap = currentConversationSnapshot();
    const headerLabel = normalizeConversationLabel(snap.headerLabel);
    const selectedLabel = normalizeConversationLabel(snap.selectedLabel);
    const recentSidebarClick = !!lastSidebarConversationLabel && (Date.now() - lastSidebarConversationAt < 8000);

    // Ao clicar em B, o cabeçalho ainda pode exibir A por alguns milissegundos. A linha
    // clicada é a informação mais confiável nesse intervalo e NÃO reinicia estado algum.
    if (recentSidebarClick) {
      const clicked = identityFromLabel(lastSidebarConversationLabel);
      if (clicked) return rememberStableIdentity(clicked);
    }

    // Fora da janela de troca, o cabeçalho é a fonte principal. Isso também cobre chats
    // abertos por pesquisa, links e outras formas que não passam pela lista lateral.
    const headerIdentity = identityFromLabel(headerLabel);
    if (headerIdentity) return rememberStableIdentity(headerIdentity);

    const selectedIdentity = identityFromLabel(selectedLabel);
    if (selectedIdentity) return rememberStableIdentity(selectedIdentity);

    // Se o WhatsApp remover o título por um instante enquanto o usuário continua na MESMA
    // conversa, mantém a última identidade confirmada. Como cliques recentes já são tratados
    // acima, isso não mistura A com B.
    return lastStableConversationIdentity;
  }

  async function resolveConversationIdentity() {
    // Normalmente resolve imediatamente. Repetimos por até ~1s apenas para cobrir abertura
    // inicial de conversa, quando o cabeçalho ainda está sendo montado pelo WhatsApp.
    for (let i = 0; i < 20; i++) {
      const identity = getConversationIdentity();
      if (identity?.key) return identity;
      await sleep(50);
    }
    return null;
  }

  function getConversationStates() {
    const states = settings.signatureConversationStates;
    return states && typeof states === "object" && !Array.isArray(states) ? states : {};
  }

  function getConversationAliases() {
    const aliases = settings.signatureConversationAliases;
    return aliases && typeof aliases === "object" && !Array.isArray(aliases) ? aliases : {};
  }

  function resolveStoredState(identity) {
    const states = getConversationStates();
    const aliasMap = getConversationAliases();
    const key = typeof identity === "string" ? identity : identity?.key;
    const aliases = typeof identity === "string" ? [] : (identity?.aliases || []);
    const candidates = [];
    if (key) candidates.push(key);
    for (const alias of aliases) if (alias && !candidates.includes(alias)) candidates.push(alias);

    // Migração de versões antigas: um alias de nome podia apontar para uma chave JID.
    // Lê esse estado uma vez e, no próximo envio, ele será consolidado na chave rxcontact:*.
    for (const candidate of [...candidates]) {
      const mapped = aliasMap[candidate];
      if (mapped && !candidates.includes(mapped)) candidates.push(mapped);
    }

    for (const candidate of candidates) {
      if (states[candidate]) return {state:states[candidate], storedKey:candidate};
    }
    return {state:null, storedKey:""};
  }

  function getConversationState(identity, now = Date.now()) {
    if (!identity?.key && typeof identity !== "string") return null;
    const found = resolveStoredState(identity);
    const state = found.state;
    if (!state) return null;

    const resetMinutes = safeInt(settings.conversationResetMinutes, 30);
    const lastMessageAt = Number(state.lastMessageAt || 0);
    if (resetMinutes > 0 && lastMessageAt > 0 && now - lastMessageAt >= resetMinutes * 60000) {
      return null;
    }
    return {
      lastMessageAt,
      lastSignatureAt: Number(state.lastSignatureAt || 0),
      messagesSinceSignature: safeInt(state.messagesSinceSignature, 0),
      storedKey: found.storedKey
    };
  }

  function shouldUseSignatureForConversation(identity, now = Date.now()) {
    if (!settings.signatureEnabled) return false;
    const sig = formatSignature();
    if (!sig) return false;

    // Segurança: se o WhatsApp estiver sem nome/telefone da conversa, NÃO tratamos cada envio
    // como "novo contato". Isso era a causa das assinaturas repetidas. Sem identidade segura,
    // a mensagem segue sem uma nova assinatura em vez de corromper/resetar os contadores.
    if (!identity?.key && typeof identity !== "string") return false;

    const state = getConversationState(identity, now);
    // Primeira mensagem REAL desse contato (ou após inatividade configurada) recebe assinatura.
    if (!state) return true;

    const everyMessages = safeInt(settings.signatureEveryMessages, 0);
    const cooldownMinutes = safeInt(settings.signatureCooldownMinutes, 0);
    const countEnabled = everyMessages > 0;
    const cooldownEnabled = cooldownMinutes > 0;
    if (!countEnabled && !cooldownEnabled) return false;

    // "A cada X mensagens" significa: depois de uma assinatura, aguarde X mensagens SEM
    // assinatura; somente a mensagem seguinte pode receber assinatura novamente.
    const countReady = countEnabled && state.messagesSinceSignature >= everyMessages;
    const cooldownReady = cooldownEnabled && state.lastSignatureAt > 0 &&
      (now - state.lastSignatureAt >= cooldownMinutes * 60000);

    // Regras independentes: se ambas estiverem ativas, a primeira que atingir o limite dispara.
    return countReady || cooldownReady;
  }

  async function recordConversationSend(identity, usedSignature, now = Date.now()) {
    if (!identity?.key && typeof identity !== "string") return;

    const states = {...getConversationStates()};
    const aliasMap = {...getConversationAliases()};
    const key = typeof identity === "string" ? identity : identity.key;
    const aliases = typeof identity === "string" ? [] : (identity?.aliases || []);
    const previousFound = resolveStoredState(identity);
    const previous = getConversationState(identity, now);

    states[key] = {
      lastMessageAt: now,
      lastSignatureAt: usedSignature ? now : Number(previous?.lastSignatureAt || 0),
      messagesSinceSignature: usedSignature ? 0 : safeInt(previous?.messagesSinceSignature, 0) + 1
    };

    // Consolida qualquer estado antigo encontrado no novo identificador estável do contato.
    if (previousFound.storedKey && previousFound.storedKey !== key) {
      delete states[previousFound.storedKey];
      for (const [alias, target] of Object.entries(aliasMap)) {
        if (target === previousFound.storedKey) aliasMap[alias] = key;
      }
    }
    for (const alias of aliases) {
      if (!alias) continue;
      aliasMap[alias] = key;
      if (alias !== key) delete states[alias];
    }

    const entries = Object.entries(states);
    if (entries.length > 250) {
      entries.sort((a,b) => Number(b[1]?.lastMessageAt || 0) - Number(a[1]?.lastMessageAt || 0));
      for (const [oldKey] of entries.slice(250)) delete states[oldKey];
    }
    for (const [alias, target] of Object.entries(aliasMap)) {
      if (!states[target]) delete aliasMap[alias];
    }

    settings.signatureConversationStates = states;
    settings.signatureConversationAliases = aliasMap;
    settings.signatureStateSchema = "contact-label-v1";
    await chrome.storage.local.set({
      signatureConversationStates: states,
      signatureConversationAliases: aliasMap,
      signatureStateSchema: "contact-label-v1"
    });
  }

  async function handleSendAttempt(composer) {
    if (sendingNow || editingNow || !settings.enabled) return;
    if (!settings.attendantName?.trim()) {
      toast("Configure o nome do atendente na extensão antes de enviar.", "error");
      return;
    }
    const target = sendTarget(composer);
    const before = getTextPreserveBreaks(composer);
    const rawOriginal = composerDomLayoutText(composer) || before;
    if (!normalizeText(rawOriginal)) return;

    const changed = () => toast("A conversa ou a mensagem mudou. Confira o rascunho antes de enviar.", "error");
    sendingNow = true;
    try {
      const conversation = await resolveConversationIdentity();
      const originalCurrent = () => target.current() && getTextPreserveBreaks(composer) === before;
      if (!originalCurrent()) return changed();

      // Um atalho exato é enviado como está. Em uma nova tentativa após falha,
      // reconheça apenas a assinatura completa em linha própria no fim.
      const useSignature = !isExactShortcutMessage(rawOriginal) && shouldUseSignatureForConversation(conversation);
      const sig = formatSignature();
      const lexical = composer.matches('[data-lexical-editor="true"]') ||
        !!composer.querySelector('[data-lexical-text="true"]');
      // No Lexical, innerText duplica as quebras entre parágrafos. Para
      // reconhecer o sufixo, compare as linhas do editor antes e depois.
      const original = normalizeText(lexical ? rawOriginal : before);
      if (useSignature && original !== sig && !original.endsWith("\n" + sig)) {
        const suffix = signatureSeparator() + sig;
        const inserted = await appendSignature(composer, suffix, originalCurrent, lexical);
        if (!target.current()) return changed();
        if (getTextPreserveBreaks(composer) === before) {
          toast("Não consegui inserir a assinatura. Confira a mensagem antes de enviar.", "error");
          return;
        }
        // Confira também o texto visível original, independentemente do DOM.
        const visibleText = getText(composer);
        const after = lexical ? normalizeText(composerDomLayoutText(composer)) : visibleText;
        if (!inserted || !visibleText.startsWith(normalizeText(before) + "\n") || !after.endsWith("\n" + sig) ||
            normalizeText(after.slice(0, -sig.length)) !== original) return changed();
      }
      const prepared = getTextPreserveBreaks(composer);
      const current = () => target.current() && getTextPreserveBreaks(composer) === prepared;
      if (useSignature) await sleep(120);
      const btn = await waitForSendButton(target.root, current);
      if (!current()) return changed();
      if (!btn || !target.root.contains(btn)) {
        toast("Não encontrei o botão Enviar desta conversa. O envio foi bloqueado.", "error");
        return;
      }
      // Só o clique neste botão pode prosseguir durante a operação.
      clickingSend = btn;
      try { btn.click(); }
      finally { clickingSend = null; }
      await sleep(220);
      await recordConversationSend(conversation, useSignature);
    } finally {
      sendingNow = false;
    }
  }

  function clampToolbarPosition(left, top, bar) {
    const margin = 8;
    const w = bar?.offsetWidth || 220;
    const h = bar?.offsetHeight || 40;
    return {
      left: Math.max(margin, Math.min(left, window.innerWidth - w - margin)),
      top: Math.max(margin, Math.min(top, window.innerHeight - h - margin))
    };
  }

  function applyToolbarPosition() {
    const bar = document.getElementById("rxwa-toolbar");
    if (!bar) return;
    const pos = settings.toolbarPosition;
    if (pos && Number.isFinite(pos.left) && Number.isFinite(pos.top)) {
      const safe = clampToolbarPosition(pos.left, pos.top, bar);
      bar.style.left = `${safe.left}px`;
      bar.style.top = `${safe.top}px`;
      bar.style.right = "auto";
      bar.style.bottom = "auto";
    }
  }

  function positionFloatingPanel(panel, width = 260) {
    const bar = document.getElementById("rxwa-toolbar");
    if (!panel || !bar) return;
    const r = bar.getBoundingClientRect();
    const margin = 8;
    const left = Math.max(margin, Math.min(r.left, window.innerWidth - width - margin));
    let top = r.bottom + 8;
    const estimatedHeight = Math.min(360, panel.scrollHeight || 220);
    if (top + estimatedHeight > window.innerHeight - margin) top = Math.max(margin, r.top - estimatedHeight - 8);
    panel.style.left = `${left}px`;
    panel.style.top = `${top}px`;
  }

  function positionShortcutPanel(panel) { positionFloatingPanel(panel, 260); }
  function positionAttendantPanel(panel) { positionFloatingPanel(panel, 230); }

  function enableToolbarDrag(bar) {
    const handle = bar.querySelector("#rxwa-drag-handle");
    if (!handle) return;
    handle.addEventListener("pointerdown", e => {
      e.preventDefault();
      const rect = bar.getBoundingClientRect();
      const startX = e.clientX;
      const startY = e.clientY;
      const startLeft = rect.left;
      const startTop = rect.top;
      bar.style.left = `${startLeft}px`;
      bar.style.top = `${startTop}px`;
      bar.style.right = "auto";
      bar.style.bottom = "auto";
      bar.dataset.dragging = "true";
      handle.setPointerCapture?.(e.pointerId);

      const move = ev => {
        const safe = clampToolbarPosition(startLeft + ev.clientX - startX, startTop + ev.clientY - startY, bar);
        bar.style.left = `${safe.left}px`;
        bar.style.top = `${safe.top}px`;
        const panel = document.getElementById("rxwa-shortcut-panel");
        if (panel) positionShortcutPanel(panel);
        const attendantPanel = document.getElementById("rxwa-attendant-panel");
        if (attendantPanel) positionAttendantPanel(attendantPanel);
      };
      const up = async ev => {
        handle.releasePointerCapture?.(ev.pointerId);
        handle.removeEventListener("pointermove", move);
        handle.removeEventListener("pointerup", up);
        handle.removeEventListener("pointercancel", up);
        bar.dataset.dragging = "false";
        const finalRect = bar.getBoundingClientRect();
        const pos = {left:Math.round(finalRect.left), top:Math.round(finalRect.top)};
        settings.toolbarPosition = pos;
        await chrome.storage.local.set({toolbarPosition:pos});
      };
      handle.addEventListener("pointermove", move);
      handle.addEventListener("pointerup", up);
      handle.addEventListener("pointercancel", up);
    });

    handle.addEventListener("dblclick", async () => {
      settings.toolbarPosition = null;
      await chrome.storage.local.remove("toolbarPosition");
      bar.style.left = "auto";
      bar.style.top = "84px";
      bar.style.right = "18px";
      bar.style.bottom = "auto";
      const panel = document.getElementById("rxwa-shortcut-panel");
      if (panel) positionShortcutPanel(panel);
      const attendantPanel = document.getElementById("rxwa-attendant-panel");
      if (attendantPanel) positionAttendantPanel(attendantPanel);
      toast("Posição dos atalhos restaurada.", "ok");
    });
  }

  function buildToolbar() {
    if (!document.body) return;
    if (document.getElementById("rxwa-toolbar")) { applyToolbarPosition(); return; }
    observer.observe(document.body, {childList:true});
    const bar = document.createElement("div");
    bar.id = "rxwa-toolbar";
    bar.innerHTML = `
      <span id="rxwa-drag-handle" title="Arraste para mover. Clique duas vezes para restaurar.">⋮⋮</span>
      <button id="rxwa-attendant" title="Selecionar atendente">👤 <span id="rxwa-attendant-name">Atendente</span> ▾</button>
      <button id="rxwa-shortcuts" title="Atalhos rápidos">⚡ Atalhos</button>
      <button id="rxwa-settings" title="Configurações">⚙</button>
      <span id="rxwa-status-dot" title="Status"></span>`;
    document.body.appendChild(bar);
    applyToolbarPosition();
    enableToolbarDrag(bar);

    bar.addEventListener("pointerdown", () => { if (settings.enabled) findComposer(); }, true);
    bar.querySelector("#rxwa-attendant").addEventListener("click", () => {
      if (!settings.enabled) return toast("Extensão desligada.", "error");
      toggleAttendants();
    });
    bar.querySelector("#rxwa-shortcuts").addEventListener("click", () => {
      if (!settings.enabled) return toast("Extensão desligada.", "error");
      toggleShortcuts();
    });
    bar.querySelector("#rxwa-settings").addEventListener("click", async (event) => {
      event.preventDefault();
      event.stopPropagation();
      try {
        const response = await chrome.runtime.sendMessage({ type: "RX_OPEN_OPTIONS" });
        if (!response?.ok) throw new Error(response?.error || "Não foi possível abrir as configurações.");
      } catch (_) {
        try {
          window.open(chrome.runtime.getURL("options.html"), "_blank", "noopener,noreferrer");
        } catch (e) {
          toast("Não foi possível abrir as configurações. Abra pelo ícone da extensão.", "error");
        }
      }
    });
  }

  function updateToolbarState() {
    buildToolbar();
    const bar = document.getElementById("rxwa-toolbar");
    const dot = document.getElementById("rxwa-status-dot");
    const name = document.getElementById("rxwa-attendant-name");
    if (!bar || !dot) return;
    const active = settings.enabled;
    bar.dataset.active = active ? "true" : "false";
    const attendantBtn = document.getElementById("rxwa-attendant");
    const shortcutsBtn = document.getElementById("rxwa-shortcuts");
    if (attendantBtn) attendantBtn.disabled = !active;
    if (shortcutsBtn) shortcutsBtn.disabled = !active;
    if (name) name.textContent = settings.attendantName?.trim() || "Atendente";
    dot.dataset.state = settings.enabled ? "on" : "off";
    dot.title = settings.enabled ? `RX Assistente ativo • ${settings.attendantName || "sem atendente"}` : "RX Assistente desligado";
  }

  async function selectAttendant(id) {
    const person = (settings.attendants || []).find(x => x.id === id);
    if (!person) return;
    const changed = person.id !== settings.activeAttendantId;
    settings.activeAttendantId = person.id;
    settings.attendantName = person.name;

    const data = {activeAttendantId:person.id, attendantName:person.name};
    // Ao trocar de atendente, reinicia TODO o estado de atendimento local.
    // Contadores de mensagens, cooldowns e timers de conversa pertencem ao atendente
    // que estava usando o computador e não devem continuar para outra pessoa.
    if (changed) {
      settings.signatureConversationStates = {};
      settings.signatureConversationAliases = {};
      data.signatureConversationStates = {};
      data.signatureConversationAliases = {};
    }

    await chrome.storage.local.set(data);
    const panel = document.getElementById("rxwa-attendant-panel");
    if (panel) panel.remove();
    updateToolbarState();
    toast(changed ? `Atendente selecionado: ${person.name} • atendimento reiniciado` : `Atendente selecionado: ${person.name}`, "ok");
  }

  function toggleAttendants() {
    let panel = document.getElementById("rxwa-attendant-panel");
    if (panel) { panel.remove(); return; }
    const shortcutPanel = document.getElementById("rxwa-shortcut-panel");
    if (shortcutPanel) shortcutPanel.remove();
    panel = document.createElement("div");
    panel.id = "rxwa-attendant-panel";
    const people = (settings.attendants || []).filter(x => x.name);
    if (!people.length) {
      panel.innerHTML = `<div class="rxwa-empty">Nenhum atendente cadastrado. Clique na engrenagem ⚙ para cadastrar.</div>`;
    } else {
      for (const person of people) {
        const b = document.createElement("button");
        const active = person.id === settings.activeAttendantId;
        b.className = active ? "active" : "";
        b.textContent = `${active ? "✓ " : ""}${person.name}`;
        b.addEventListener("click", () => selectAttendant(person.id));
        panel.appendChild(b);
      }
    }
    document.body.appendChild(panel);
    requestAnimationFrame(() => positionAttendantPanel(panel));
  }

  function toggleShortcuts() {
    const attendantPanel = document.getElementById("rxwa-attendant-panel");
    if (attendantPanel) attendantPanel.remove();
    let panel = document.getElementById("rxwa-shortcut-panel");
    if (panel) { panel.remove(); return; }
    panel = document.createElement("div");
    panel.id = "rxwa-shortcut-panel";
    const items = (settings.shortcuts || []).filter(x => x.label && x.text);
    if (!items.length) {
      panel.innerHTML = `<div class="rxwa-empty">Cadastre Endereço, Telefone, Site e Catálogo nas configurações da extensão.</div>`;
    } else {
      for (const item of items) {
        const b = document.createElement("button");
        b.textContent = item.label;
        b.addEventListener("click", async (event) => {
          event.preventDefault();
          event.stopPropagation();

          // O clique no atalho é uma ação SOMENTE deste computador.
          // O chrome.storage.sync sincroniza apenas a configuração; nunca a ação de envio.
          // Um bloqueio local evita duplo clique / eventos repetidos do editor do WhatsApp.
          const shortcutText = normalizeShortcutText(item.text);
          const shortcutKey = `${String(item.label || "")}\u0000${shortcutText}`;
          const now = Date.now();
          if (shortcutSending) return;
          if (lastShortcutAction.key === shortcutKey && now - lastShortcutAction.at < 900) return;
          if (!shortcutText) return;

          const c = findComposer();
          if (!c) return toast("Abra uma conversa primeiro.");

          shortcutSending = true;
          lastShortcutAction = { key: shortcutKey, at: now };
          b.disabled = true;
          panel.remove();

          try {
            // O atalho apenas escreve o texto EXATO na caixa de mensagem.
            // O atendente pode editar/complementar antes de enviar manualmente.
            // Quando o texto permanecer exatamente igual ao atalho, o envio manual
            // continua sem assinatura. Se for editado, valem as regras normais de assinatura.
            const prepared = await replaceComposerTextForShortcut(c, shortcutText);
            if (!prepared) {
              toast("Não consegui inserir o atalho no editor do WhatsApp.", "error");
            } else {
              toast("Atalho inserido. Edite se precisar e envie quando quiser.", "ok");
            }
          } finally {
            setTimeout(() => { shortcutSending = false; }, 350);
          }
        });
        panel.appendChild(b);
      }
    }
    document.body.appendChild(panel);
    requestAnimationFrame(() => positionShortcutPanel(panel));
  }

  // Guarda o nome/telefone clicado na lista. TROCAR DE CONVERSA NÃO RESETA regras:
  // este valor serve apenas para identificar corretamente qual contato está ativo enquanto
  // o WhatsApp ainda termina de atualizar cabeçalho e mensagens. O estado de cada contato
  // permanece salvo em signatureConversationStates.
  document.addEventListener("pointerdown", e => {
    const pane = e.target?.closest?.("#pane-side");
    if (!pane) return;
    const row = e.target?.closest?.('[role="row"], [role="listitem"], [tabindex="-1"], [tabindex="0"]');
    if (!row || !pane.contains(row)) return;
    const label = labelFromConversationRow(row);
    if (label) {
      // O clique identifica qual contato o usuário escolheu. Apenas atualiza a conversa
      // corrente; NÃO apaga, NÃO reinicia e NÃO altera o estado salvo de nenhum contato.
      lastSidebarConversationLabel = label;
      lastSidebarConversationAt = Date.now();
      currentConversationLabel = label;
      lastStableConversationIdentity = identityFromLabel(label);
    }
  }, true);

  // Não prenda o histórico da conversa ao trocar de editor. Durante a digitação,
  // só é necessário medir o campo quando o alvo muda. O envio sempre o revalida.
  function rememberComposer(e) {
    if (!settings.enabled) return;
    const campo = e.target?.closest?.('[contenteditable="true"]');
    if (campo && campo !== activeComposer?.deref() && looksLikeComposer(campo))
      activeComposer = new WeakRef(campo);
  }
  document.addEventListener("focusin", rememberComposer, true);
  document.addEventListener("input", rememberComposer, true);

  document.addEventListener("keydown", async e => {
    if (!settings.enabled || e.defaultPrevented) return;
    if (e.key !== "Enter" || e.shiftKey || e.ctrlKey || e.altKey || e.metaKey || e.isComposing) return;
    const composer = composerFromTarget(e.target);
    if (!composer) return;
    activeComposer = new WeakRef(composer);
    e.preventDefault();
    e.stopImmediatePropagation();
    await handleSendAttempt(composer);
  }, true);

  document.addEventListener("click", async e => {
    if (!settings.enabled) return;
    if (e.target.closest?.('#rxwa-toolbar, #rxwa-shortcut-panel, #rxwa-attendant-panel, #rxwa-toast')) return;
    const btn = e.target.closest?.('button,[role="button"]');
    if (!btn || btn === clickingSend || !isSendButton(btn)) return;
    if (!btn.closest?.('#main, [role="main"], footer')) return;
    const composer = findComposer();
    if (!composer || !getText(composer) || !sendTarget(composer).root?.contains(btn)) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    await handleSendAttempt(composer);
  }, true);

  // A barra é filha direta de body. Acompanhe só a remoção da barra ou a troca
  // de body, sem percorrer a conversa a cada mensagem, animação ou rolagem.
  const observer = new MutationObserver(() => {
    if (!document.getElementById("rxwa-toolbar")) updateToolbarState();
  });
  observer.observe(document.documentElement, {childList:true});

  window.addEventListener("resize", () => {
    const bar = document.getElementById("rxwa-toolbar");
    if (bar) {
      const r = bar.getBoundingClientRect();
      const safe = clampToolbarPosition(r.left, r.top, bar);
      bar.style.left = `${safe.left}px`;
      bar.style.top = `${safe.top}px`;
      bar.style.right = "auto";
      bar.style.bottom = "auto";
    }
    const panel = document.getElementById("rxwa-shortcut-panel");
    if (panel) positionShortcutPanel(panel);
    const attendantPanel = document.getElementById("rxwa-attendant-panel");
    if (attendantPanel) positionAttendantPanel(attendantPanel);
  });

  chrome.storage.onChanged.addListener((changes, area) => { if (area === "local" || area === "sync") refreshState(); });
  refreshState();
})();
