(acao, x) => {
  "use strict";
  const ausente = { presente: false, ativo: false, nome: "", painel: "" };
  if (window !== window.top || location.origin !== "https://web.whatsapp.com" || !document.body) return ausente;

  // ExecuteScriptAsync avalia a expressão a cada comando. Uma só ponte acompanha a barra neste documento.
  const chave = Symbol.for("pmvni.barraRX");
  if (acao === "soltar") {
    document[chave]?.soltar();
    delete document[chave];
    return ausente;
  }

  // O RX monta seus elementos diretamente no body. O adaptador não procura o editor de mensagens.
  function elemento(id) {
    const el = document.getElementById("rxwa-" + id);
    return el instanceof HTMLDivElement && el.parentElement === document.body ? el : null;
  }
  const atendentes = () => elemento("attendant-panel");
  const atalhos = () => elemento("shortcut-panel");
  function fechar() {
    atendentes()?.remove();
    atalhos()?.remove();
  }

  function instalar() {
    let barra, integrado = false, anterior;
    const eventos = new AbortController();
    const opcoes = { capture: true, signal: eventos.signal };
    const observar = new MutationObserver(mudou);
    observar.observe(document.body, { childList: true });
    // O RX pode substituir a barra ou completar seus controles depois da navegação.
    const controles = new MutationObserver(mudou);
    function mudou() {
      const rx = atualizar();
      const agora = { nome: rx?.nome, ativo: rx?.ativo, aberto: !!(atendentes() || atalhos()) };
      const avisar = anterior && (anterior.nome !== agora.nome || anterior.ativo !== agora.ativo ||
        (anterior.aberto && !agora.aberto));
      anterior = agora;
      // O host relê o estado. Nenhum dado do documento viaja na notificação.
      if (avisar) window.chrome?.webview?.postMessage?.("pmvni-rx-alterado");
    }
    function atualizar() {
      const nova = elemento("toolbar");
      if (nova !== barra) {
        controles.disconnect();
        if (barra) {
          barra.removeAttribute("data-pmvni-rx");
          if (integrado) fechar();
        }
        barra = nova;
        integrado = false;
        if (barra) controles.observe(barra, {
          childList: true, subtree: true, attributes: true,
          attributeFilter: ["id", "data-active", "data-state", "disabled"]
        });
      }
      if (!barra) return null;
      const atendente = barra.querySelector(":scope > button#rxwa-attendant");
      const nome = atendente?.querySelector(":scope > span#rxwa-attendant-name");
      const atalhos = barra.querySelector(":scope > button#rxwa-shortcuts");
      const estado = barra.querySelector(":scope > #rxwa-status-dot")?.dataset.state;
      const ativo = barra.dataset.active === "true";
      const pronta = atendente && nome && atalhos && barra.querySelector(":scope > button#rxwa-settings") &&
        barra.dataset.active === String(ativo) && estado === (ativo ? "on" : "off") &&
        atendente.disabled === !ativo && atalhos.disabled === !ativo;
      if (!pronta) {
        if (integrado) fechar();
        integrado = false;
        barra.removeAttribute("data-pmvni-rx");
        return null;
      }
      integrado = true;
      barra.toggleAttribute("data-pmvni-rx", true);
      if (!ativo) fechar();
      return { atendente, atalhos, ativo, nome: nome.textContent.trim() };
    }
    function fora(e) {
      if (!integrado) return;
      const alvo = e.target;
      if (!barra.contains(alvo) && !atendentes()?.contains(alvo) && !atalhos()?.contains(alvo)) fechar();
    }
    document.addEventListener("pointerdown", fora, opcoes);
    document.addEventListener("click", fora, opcoes);
    window.addEventListener("keydown", e => {
      if (!integrado || e.key !== "Escape" || e.isComposing || !(atendentes() || atalhos())) return;
      fechar();
      e.preventDefault();
      e.stopPropagation();
    }, opcoes);
    function soltar() {
      observar.disconnect();
      controles.disconnect();
      eventos.abort();
      barra?.removeAttribute("data-pmvni-rx");
      if (integrado) fechar();
    }
    mudou();
    return { atualizar, soltar };
  }

  if (acao === "fechar") fechar();
  if (!document[chave]) {
    if (acao === "fechar") return ausente;
    document[chave] = instalar();
  }
  const rx = document[chave].atualizar();
  if (!rx) return ausente;
  if (rx.ativo && (acao === "atendente" || acao === "atalhos")) {
    const botao = rx[acao];
    // O próprio RX guarda o compositor no pointerdown. O clique sintético mantém foco e seleção.
    botao.dispatchEvent(new PointerEvent("pointerdown", { bubbles: true, pointerType: "mouse", buttons: 1 }));
    botao.click();
    const painel = acao === "atendente" ? atendentes() : atalhos();
    const centro = Number.isFinite(x) ? Math.min(1, Math.max(0, x)) : 0.5;
    painel?.style.setProperty("--pmvni-rx-centro", (centro * 100) + "vw");
  }
  return { presente: true, ativo: rx.ativo, nome: rx.nome, painel: atendentes() ? "atendente" : atalhos() ? "atalhos" : "" };
}
