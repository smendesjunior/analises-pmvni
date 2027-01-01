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

  let settings = {};
  let avisoTimer;
  let sendingNow = false;
  let clickingSend = null;
  let editingNow = false;
  let shortcutSending = false;
  let lastShortcutAction = { key: "", at: 0 };
  let activeComposer = null;
  let selectionVersion = 0;
  // A marca pertence àquela caixa e àquela edição. Nunca sai do documento.
  const automaticSignatures = new WeakMap();

  const sleep = ms => new Promise(r => setTimeout(r, ms));

  function configurar(opcoes) {
    const id = String(opcoes.activeAttendantId || "").trim();
    const pessoa = id && Array.isArray(opcoes.attendants)
      ? opcoes.attendants.find(x => String(x?.id || "") === id && String(x?.name || "").trim())
      : null;
    settings = {
      enabled: opcoes.enabled !== false,
      activeAttendantId: pessoa ? id : "",
      attendantName: String(pessoa?.name || "").trim(),
      companyName: String(opcoes.companyName || ""),
      signatureTemplate: String(opcoes.signatureTemplate || "").trim() || "Atendimento: {atendente} | {empresa}"
    };
    if (!settings.enabled) activeComposer = null;
    return true;
  }

  function visible(el) {
    if (!el) return false;
    const r = el.getBoundingClientRect();
    const s = getComputedStyle(el);
    return r.width > 0 && r.height > 0 && s.visibility !== "hidden" && s.display !== "none";
  }

  function isCaption(el) {
    const hint = ["aria-label", "aria-placeholder", "data-placeholder"]
      .map(attr => el.getAttribute(attr) || "").join(" ");
    return /\b(legenda|caption)\b/i.test(hint);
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
    return inFooter || msgHint || (inMain && roleTextbox && nearBottom) ||
      (isCaption(el) && !!el.closest('[role="dialog"]'));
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

  // Numa nova tentativa o rascunho pode trazer a assinatura antiga logo
  // abaixo do texto. Posicione o cursor antes dela, mesmo com spans de negrito.
  function beforeSignature(composer, sig, replace) {
    let remaining = sig.replace(/\s/g, "").length;
    const walker = document.createTreeWalker(composer, NodeFilter.SHOW_TEXT);
    const nodes = [];
    while (walker.nextNode()) nodes.push(walker.currentNode);
    for (let i = nodes.length - 1; i >= 0; --i) {
      const node = nodes[i];
      for (let j = node.length - 1; j >= 0; --j) {
        if (!/\s/.test(node.data[j]) && --remaining === 0) {
          const sel = window.getSelection();
          sel.collapse(node, j);
          if (replace) sel.extend(nodes.at(-1), nodes.at(-1).length);
          return true;
        }
      }
    }
    return false;
  }

  // Acrescente somente o trecho necessário. Reescrever todo o compositor
  // perde menções, formatação e trechos legítimos parecidos com a assinatura.
  function insertSignatureText(composer, suffix, current, lexical, existing, replace) {
    composer.focus();
    if (existing) {
      if (!beforeSignature(composer, existing, replace)) return false;
    } else {
      // Fora do Lexical, inserir depois do parágrafo adiciona a margem
      // do bloco às duas quebras. Fique no fim do último bloco editável.
      let end = composer;
      while (!lexical && end.lastChild?.matches?.('p, div, li') && end.lastChild.isContentEditable)
        end = end.lastChild;
      placeCaretAtEnd(end);
    }
    // O Lexical desfaz a inserção de parágrafos feita por execCommand. Atualize
    // a seleção do modelo antes da colagem local, sem tocar na área de transferência.
    if (lexical) document.dispatchEvent(new Event("selectionchange"));
    if (!current() || document.activeElement !== composer) return false;
    if (lexical) {
      const data = new DataTransfer();
      data.setData("text/plain", suffix);
      composer.dispatchEvent(new ClipboardEvent("paste", {bubbles:true, cancelable:true, clipboardData:data}));
    } else {
      // insertText cria parágrafos extras no Chromium. Insira as quebras
      // como BR e a assinatura como texto puro no cursor já validado.
      const range = window.getSelection()?.rangeCount && window.getSelection().getRangeAt(0);
      if (!range || !composer.contains(range.startContainer) || !composer.contains(range.endContainer)) return false;
      const fragment = buildShortcutFragment(suffix);
      if (replace) range.deleteContents();
      else if (!range.collapsed) return false;
      range.insertNode(fragment);
      placeCaretAtEnd(composer);
      dispatchComposerInput(composer, suffix);
    }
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
    const dialog = isCaption(composer) && composer.closest('[role="dialog"]');
    const root = dialog || composer.closest("footer") || main;
    const header = headerConversationLabel(main);
    const selection = selectionVersion;
    const chat = main?.querySelector("header")?.dataset.chatId || main?.dataset.chatId || "";
    const conversation = JSON.stringify([chat,header,selection]);
    const attendantId = settings.activeAttendantId;
    const signature = formatSignature();
    // O WhatsApp pode trocar a conversa reutilizando o mesmo editor.
    const current = () => settings.enabled && settings.activeAttendantId === attendantId &&
      composer.isConnected && root?.contains(composer) &&
      looksLikeComposer(composer) && (!main || main.contains(composer)) &&
      selectionVersion === selection && headerConversationLabel(main) === header &&
      (main?.querySelector("header")?.dataset.chatId || main?.dataset.chatId || "") === chat &&
      formatSignature() === signature;
    return {root, current, conversation};
  }

  async function waitForSendButton(root, current, timeout = 1100) {
    const started = Date.now();
    while (Date.now() - started < timeout && current()) {
      const buttons = [...root.querySelectorAll('button,[role="button"]')].filter(btn =>
        !btn.disabled && btn.getAttribute("aria-disabled") !== "true" && isSendButton(btn));
      if (root.matches('[role="dialog"]') && buttons.length > 1) return null;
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

  // Uma seleção serve de ponto de inserção, nunca de autorização para apagar texto.
  async function insertIntoDraft(el, desired, current) {
    const before = getTextPreserveBreaks(el);
    const sel = window.getSelection();
    const range = sel?.rangeCount && sel.getRangeAt(0).cloneRange();
    el.focus();
    if (!current() || document.activeElement !== el || getTextPreserveBreaks(el) !== before) return false;
    if (range && el.contains(range.startContainer) && el.contains(range.endContainer))
      sel.collapse(range.endContainer,range.endOffset);
    else placeCaretAtEnd(el);
    if (el.matches('[data-lexical-editor="true"]') || el.querySelector('[data-lexical-text="true"]')) {
      document.dispatchEvent(new Event("selectionchange"));
      if (!current() || !sel.isCollapsed || !el.contains(sel.anchorNode) || getTextPreserveBreaks(el) !== before) return false;
      const data = new DataTransfer();
      data.setData("text/plain",desired);
      el.dispatchEvent(new ClipboardEvent("paste",{bubbles:true,cancelable:true,clipboardData:data}));
    } else {
      const fragment = buildShortcutFragment(desired);
      const end = fragment.lastChild;
      const insertion = sel.getRangeAt(0);
      if (!insertion.collapsed || !el.contains(insertion.startContainer)) return false;
      insertion.insertNode(fragment);
      insertion.setStartAfter(end);
      insertion.collapse(true);
      dispatchComposerInput(el,desired,"insertFromPaste");
    }
    await sleep(180);
    return current() && getTextPreserveBreaks(el) !== before &&
      (composerDomLayoutText(el).includes(desired.trim()) || getTextPreserveBreaks(el).includes(desired.trim()));
  }

  async function replaceComposerTextForShortcut(el, text) {
    if (!el) return false;
    const desired = normalizeShortcutText(text);
    if (!desired.trim()) return false;

    editingNow = true;
    try {
      const {current} = sendTarget(el);
      if (getTextPreserveBreaks(el).replace(/\n/g,"") || composerDomLayoutText(el) ||
          el.querySelector("img,[contenteditable=false]"))
        return await insertIntoDraft(el,desired,current);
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

  async function handleSendAttempt(composer) {
    if (sendingNow || editingNow || !settings.enabled) return;
    if (!settings.attendantName?.trim()) {
      toast("Escolha um atendente na barra do Editor antes de enviar.", "error");
      return;
    }
    const target = sendTarget(composer);
    const before = getTextPreserveBreaks(composer);
    const rawOriginal = composerDomLayoutText(composer) || before;
    if (!normalizeText(rawOriginal)) return;

    const changed = () => toast("A conversa ou a mensagem mudou. Confira o rascunho antes de enviar.", "error");
    sendingNow = true;
    try {
      const originalCurrent = () => target.current() && getTextPreserveBreaks(composer) === before;
      if (!originalCurrent()) return changed();

      const sig = formatSignature();
      if (!sig) return toast("Confira o modelo de assinatura em Atendimento antes de enviar.", "error");
      const lexical = composer.matches('[data-lexical-editor="true"]') ||
        !!composer.querySelector('[data-lexical-text="true"]');
      // O Lexical duplica no innerText a quebra entre parágrafos. A validação
      // deve contar as linhas do editor, inclusive o parágrafo vazio.
      const original = normalizeText(lexical ? rawOriginal : before);
      const mark = automaticSignatures.get(composer);
      let replace = false;
      if (mark && mark.conversation === target.conversation) {
        if (mark.text === before && original.endsWith("\n" + mark.signature))
          replace = mark.signature !== sig;
        else if (original.startsWith(mark.body + "\n") ||
                 original.endsWith("\n" + mark.signature))
          return toast("A assinatura ou o rascunho mudou. Revise e remova a assinatura automática antes de enviar.", "error");
        else automaticSignatures.delete(composer);
      }
      const previous = replace ? mark.signature : sig;
      const signed = original.endsWith("\n" + previous);
      const body = signed ? original.slice(0, -previous.length).trimEnd() : original;
      const expected = original === sig ? sig : body + "\n\n" + sig;
      if (original !== expected) {
        const suffix = replace ? sig : signed ? "\n" : "\n\n" + sig;
        const inserted = insertSignatureText(composer, suffix, originalCurrent, lexical, signed ? previous : null, replace);
        if (inserted && (!signed || replace) && getTextPreserveBreaks(composer) !== before) {
          const after = getTextPreserveBreaks(composer);
          if (normalizeText(lexical ? composerDomLayoutText(composer) : after) === expected)
            automaticSignatures.set(composer,{conversation:target.conversation,signature:sig,body,
              text:after});
        }
        await sleep(140);
        if (!target.current()) return changed();
        if (!inserted || getTextPreserveBreaks(composer) === before) {
          toast("Não consegui inserir a assinatura. Confira a mensagem antes de enviar.", "error");
          return;
        }
      }
      const prepared = getTextPreserveBreaks(composer);
      const current = () => target.current() && getTextPreserveBreaks(composer) === prepared &&
        normalizeText(lexical ? composerDomLayoutText(composer) : prepared) === expected;
      if (!current()) return changed();
      // O site pode substituir ou reaproveitar o campo na troca de conversa.
      // Revalide o alvo depois que o editor controlado aplicar a alteração.
      await sleep(120);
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
    // Invalide um envio em preparo antes da troca de contato, mesmo se
    // o cabeçalho ainda não tiver sido atualizado pelo WhatsApp.
    ++selectionVersion;
  }, true);

  // Não prenda o histórico da conversa ao trocar de editor. Durante a digitação,
  // só é necessário medir o campo quando o alvo muda. O envio sempre o revalida.
  function rememberComposer(e) {
    if (!settings.enabled) return;
    const campo = e.target?.closest?.('[contenteditable="true"]');
    if (campo && e.type === "input" && automaticSignatures.has(campo) && !getText(campo))
      automaticSignatures.delete(campo);
    if (campo && campo !== activeComposer?.deref() && looksLikeComposer(campo))
      activeComposer = new WeakRef(campo);
  }
  document.addEventListener("focusin", rememberComposer, true);
  document.addEventListener("input", rememberComposer, true);

  document.addEventListener("keydown", async e => {
    if (!settings.enabled || e.defaultPrevented) return;
    if (e.key !== "Enter" || e.shiftKey || e.ctrlKey || e.altKey || e.metaKey || e.isComposing) return;
    const composer = composerFromTarget(e.target);
    if (!composer || (isCaption(composer) && !getText(composer))) return;
    activeComposer = new WeakRef(composer);
    e.preventDefault();
    e.stopImmediatePropagation();
    await handleSendAttempt(composer).catch(erroEnvio);
  }, true);

  document.addEventListener("click", async e => {
    if (!settings.enabled) return;
    const btn = e.target.closest?.('button,[role="button"]');
    if (!btn || btn === clickingSend || !isSendButton(btn)) return;
    const dialog = btn.closest('[role="dialog"]');
    if (!dialog && !btn.closest('#main, [role="main"], footer')) return;
    // Na prévia de mídia não use o editor de texto da conversa por trás.
    const composer = dialog
      ? [...dialog.querySelectorAll('[contenteditable="true"]')].find(el => isCaption(el) && looksLikeComposer(el))
      : findComposer();
    if (!composer || !getText(composer) || !sendTarget(composer).root?.contains(btn)) return;
    e.preventDefault();
    e.stopImmediatePropagation();
    await handleSendAttempt(composer).catch(erroEnvio);
  }, true);

  document[chave] = {configurar, atalho};
  return configurar(dados);
}
