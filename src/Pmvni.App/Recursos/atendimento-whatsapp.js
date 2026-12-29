(acao, dados) => {
  "use strict";
  if (window !== window.top || location.origin !== "https://web.whatsapp.com" || !document.body) return false;

  // O host reaplica as preferências após navegar ou mudar de atendente.
  // A instalação é única por documento, inclusive em navegações internas.
  const chave = Symbol.for("pmvni.atendimento");
  const motor = document[chave];
  if (acao === "estado") return !!motor;
  if (acao === "atalho") return motor ? motor.atalho(dados) : false;
  if (acao !== "configurar" || !dados || typeof dados !== "object" || Array.isArray(dados)) return false;
  if (motor) return motor.configurar(dados);

  const chaveLocal = "pmvni.atendimento.estado";
  let settings = {};
  let estados = {};
  let avisoTimer;
  let sendingNow = false;
  let clickingSend = null;
  let editingNow = false;
  let shortcutSending = false;
  let lastShortcutAction = { key: "", at: 0 };
  let activeComposer = null;
  let lastSidebarConversationLabel = "";
  let lastSidebarConversationAt = 0;
  let lastStableConversationIdentity = null;

  const sleep = ms => new Promise(r => setTimeout(r, ms));

  function salvarEstado() {
    try {
      const activeAttendantId = settings.activeAttendantId;
      localStorage.setItem(chaveLocal, JSON.stringify({activeAttendantId, signatureConversationStates: estados}));
    } catch {
      // Sem armazenamento persistente, os contadores seguem válidos nesta sessão.
    }
  }

  function configurar(opcoes) {
    const id = String(opcoes.activeAttendantId || "").trim();
    const pessoa = id && Array.isArray(opcoes.attendants)
      ? opcoes.attendants.find(x => String(x?.id || "") === id && String(x?.name || "").trim())
      : null;
    const anterior = settings.activeAttendantId;
    settings = {
      enabled: opcoes.enabled !== false,
      activeAttendantId: pessoa ? id : "",
      attendantName: String(pessoa?.name || "").trim(),
      companyName: String(opcoes.companyName || ""),
      signatureEnabled: opcoes.signatureEnabled !== false,
      signatureTemplate: opcoes.signatureTemplate ?? "Atendimento: {atendente} | {empresa}",
      signatureCooldownMinutes: opcoes.signatureCooldownMinutes ?? 0,
      signatureEveryMessages: opcoes.signatureEveryMessages ?? 1,
      conversationResetMinutes: opcoes.conversationResetMinutes ?? 30,
      shortcuts: Array.isArray(opcoes.shortcuts) ? opcoes.shortcuts : []
    };
    if (!settings.enabled) activeComposer = null;
    if (anterior === undefined) {
      try {
        const salvo = JSON.parse(localStorage.getItem(chaveLocal));
        const conversa = salvo?.signatureConversationStates;
        if (settings.activeAttendantId && salvo?.activeAttendantId === settings.activeAttendantId &&
            conversa && typeof conversa === "object" && !Array.isArray(conversa)) {
          estados = conversa;
          return true;
        }
      } catch {
        // Ignore dados inválidos ou indisponíveis no perfil do WebView.
      }
    }
    if (anterior !== settings.activeAttendantId) {
      estados = {};
      salvarEstado();
    }
    return true;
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
    const attendantId = settings.activeAttendantId;
    // O WhatsApp pode trocar a conversa reutilizando o mesmo editor.
    const current = () => settings.enabled && settings.activeAttendantId === attendantId &&
      composer.isConnected && root?.contains(composer) &&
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
  // O WhatsApp Web pode achatar \n quando usamos execCommand.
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
      // A confirmação de inserção já autoriza o Enter manual do atendente.
      editingNow = false;
    }
  }

  function toast(message, kind = "info") {
    let aviso = document.getElementById("pmvni-atendimento-aviso");
    if (!aviso) {
      aviso = document.createElement("div");
      aviso.id = "pmvni-atendimento-aviso";
      Object.assign(aviso.style, {
        position: "fixed", top: "16px", left: "50%", transform: "translateX(-50%)",
        maxWidth: "min(460px, 85vw)", zIndex: "2147483647", pointerEvents: "none",
        padding: "10px 16px", borderRadius: "14px", font: "14px/1.4 system-ui",
        color: "#fff", boxShadow: "0 3px 16px #0003", textAlign: "center"
      });
      document.body.appendChild(aviso);
    }
    aviso.dataset.kind = kind;
    aviso.setAttribute("role", kind === "error" ? "alert" : "status");
    aviso.style.background = kind === "error" ? "#83352f" : "#15583e";
    aviso.textContent = message;
    clearTimeout(avisoTimer);
    avisoTimer = setTimeout(() => aviso.remove(), kind === "error" ? 5000 : 3000);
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

  const UI_TITLES = new Set([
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
    if (UI_TITLES.has(low)) return false;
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

  function getConversationIdentity() {
    // Enquanto o cabeçalho ainda exibe a conversa anterior, vale a seleção da lista.
    const recent = lastSidebarConversationLabel && Date.now() - lastSidebarConversationAt < 8000;
    const label = recent ? lastSidebarConversationLabel :
      headerConversationLabel(getChatMain()) || activeSidebarConversationLabel();
    if (label) lastStableConversationIdentity = normalizeConversationLabel(label).toLowerCase();
    return lastStableConversationIdentity;
  }

  async function resolveConversationIdentity() {
    // O cabeçalho pode demorar a aparecer. A chave local dispensa salvar o nome
    // ou telefone do contato junto dos contadores de frequência.
    for (let i = 0; i < 20; i++) {
      const identity = getConversationIdentity();
      if (identity) {
        const hash = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(identity));
        return Array.from(new Uint8Array(hash), b => b.toString(16).padStart(2, "0")).join("");
      }
      await sleep(50);
    }
    return null;
  }

  function getConversationState(identity, now = Date.now()) {
    const state = estados[identity];
    if (!state) return null;

    const resetMinutes = safeInt(settings.conversationResetMinutes, 30);
    const lastMessageAt = Number(state.lastMessageAt || 0);
    if (resetMinutes > 0 && lastMessageAt > 0 && now - lastMessageAt >= resetMinutes * 60000) {
      return null;
    }
    return {
      lastMessageAt,
      lastSignatureAt: Number(state.lastSignatureAt || 0),
      messagesSinceSignature: safeInt(state.messagesSinceSignature, 0)
    };
  }

  function shouldUseSignatureForConversation(identity, now = Date.now()) {
    if (!settings.signatureEnabled) return false;
    const sig = formatSignature();
    if (!sig) return false;

    // Segurança: se o WhatsApp estiver sem nome/telefone da conversa, NÃO tratamos cada envio
    // como "novo contato". Isso era a causa das assinaturas repetidas. Sem identidade segura,
    // a mensagem segue sem uma nova assinatura em vez de corromper/resetar os contadores.
    if (!identity) return false;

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

  function recordConversationSend(key, usedSignature, now = Date.now()) {
    if (!key) return;
    const previous = getConversationState(key, now);
    estados[key] = {
      lastMessageAt: now,
      lastSignatureAt: usedSignature ? now : Number(previous?.lastSignatureAt || 0),
      messagesSinceSignature: usedSignature ? 0 : safeInt(previous?.messagesSinceSignature, 0) + 1
    };

    const entries = Object.entries(estados);
    if (entries.length > 250) {
      entries.sort((a,b) => Number(b[1]?.lastMessageAt || 0) - Number(a[1]?.lastMessageAt || 0));
      for (const [oldKey] of entries.slice(250)) delete estados[oldKey];
    }
    salvarEstado();
  }

  async function handleSendAttempt(composer) {
    if (sendingNow || editingNow || !settings.enabled) return;
    if (!settings.attendantName?.trim()) {
      toast("Escolha um atendente na barra do Editor antes de enviar.", "error");
      return;
    }
    const attendantId = settings.activeAttendantId;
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
      if (attendantId === settings.activeAttendantId) recordConversationSend(conversation, useSignature);
    } finally {
      sendingNow = false;
    }
  }

  // O retorno confirma ao host que a preparação começou. Só o usuário envia.
  function atalho(texto) {
    if (!settings.enabled || editingNow || sendingNow || shortcutSending ||
        typeof texto !== "string" || !texto.trim()) return false;
    const key = normalizeShortcutText(texto);
    const at = Date.now();
    if (lastShortcutAction.key === key && at - lastShortcutAction.at < 900) return false;
    const composer = findComposer();
    if (!composer) {
      toast("Abra uma conversa primeiro.", "error");
      return false;
    }
    shortcutSending = true;
    lastShortcutAction = {key, at};
    replaceComposerTextForShortcut(composer, key)
      .catch(() => false)
      .then(prepared => {
        if (prepared) toast("Atalho inserido. Edite se precisar e envie quando quiser.", "ok");
        else toast("Não consegui inserir o atalho no editor do WhatsApp.", "error");
      })
      .finally(() => { setTimeout(() => { shortcutSending = false; }, 350); });
    return true;
  }

  function erroEnvio() {
    toast("Não foi possível concluir a operação. Confira a conversa antes de tentar de novo.", "error");
  }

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
      lastStableConversationIdentity = normalizeConversationLabel(label).toLowerCase();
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
    await handleSendAttempt(composer).catch(erroEnvio);
  }, true);

  document.addEventListener("click", async e => {
    if (!settings.enabled) return;
    const btn = e.target.closest?.('button,[role="button"]');
    if (!btn || btn === clickingSend || !isSendButton(btn)) return;
    if (!btn.closest?.('#main, [role="main"], footer')) return;
    const composer = findComposer();
    if (!composer || !getText(composer) || !sendTarget(composer).root?.contains(btn)) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    await handleSendAttempt(composer).catch(erroEnvio);
  }, true);

  document[chave] = {configurar, atalho};
  return configurar(dados);
}
