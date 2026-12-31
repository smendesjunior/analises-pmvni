/* IA › conferência automática do CAD (2026-12-11). Quatro funções de um clique, todas a pedido do analista:
   1. Conferir prancha inteira: resumo do desenho, conferências por cálculo sem seleção manual (cotas, qualidade, escala por janela,
      áreas declaradas × contornos) e, pela IA, só a associação do que ficou ambíguo e o resumo;
   2. Reconhecer lote, divisas e construção: regras primeiro (camada, forma, textos próximos); a IA só desempata. A classificação
      aparece em cores, é corrigida com um clique e vale para Recuos e Índices no lugar da seleção manual;
   3. Ler carimbo e quadro de áreas: o app lê por regras e a IA completa; a tabela "declarado × medido" usa os contornos reconhecidos;
   4. Conferir com a zona do imóvel: parâmetros da zona (confirmados numa caixa antes de comparar) × afastamentos e índices medidos.

   Regra de todas: geometria e números vêm do cálculo (CadChecks, de cad-checks.js); a IA só associa, classifica e redige, e o app
   valida a resposta antes de devolvê-la (Cad\ConferenciaAutomaticaCad.cs). Sem IA, a parte por cálculo funciona e um aviso explica.

   A página (cad.html) empresta o estado e as funções em CadIaConferencia.iniciar(api), repassa os comandos da faixa a
   CadIaConferencia.comando(id) ("ia.conferirPrancha" | "ia.reconhecer" | "ia.carimbo" | "ia.zona", de ComandosApp.CadIa*), chama
   CadIaConferencia.pintar(ctx) no fim de cada pintura e, sem seleção, pede CadIaConferencia.selecao(ferramenta, params) para
   Recuos e Índices (o lote e a construção reconhecidos). As mensagens trocadas com o app são {tipo:"iaConf", acao, pedido, …}
   (MainWindow.CadIaConferencia.cs). */
(() => {
  "use strict";

  const ROTULOS = { ok: "Conforme", alert: "Divergência", review: "Precisa de confirmação" };
  const ORDEM = { alert: 0, review: 1, ok: 2 };
  // As cores da classificação são variáveis de tema da página (claro e escuro), não cores próprias.
  const CLASSES = {
    lote: { nome: "Lote", cor: "--ok" },
    construcao: { nome: "Construção", cor: "--alert" },
    permeavel: { nome: "Área permeável", cor: "--warn" },
    pavimento: { nome: "Pavimento computável", cor: "--gis" },
    naoComputavel: { nome: "Área não computável", cor: "--muted" },
  };
  const PAPEIS = { frente: "Frente", lateral: "Lateral", fundos: "Fundos", indefinida: "A definir" };
  const COMANDOS = { "ia.conferirPrancha": conferirPrancha, "ia.reconhecer": reconhecer, "ia.carimbo": lerCarimbo, "ia.zona": conferirZona };
  const FONTE = '"Segoe UI Variable Text","Segoe UI",sans-serif';

  let api = null;
  const el = {};
  const pendentes = new Map();
  const st = {
    modo: null,
    tarefa: 0,
    pedido: 0,
    itens: new Map(), // id → {id, classe, origem: regra | ia | palpite | manual, motivo}
    omitidos: new Map(), // id → motivo de exclusão técnica do reconhecimento
    reconhecido: false,
    divisas: [], // [{a, b, papel, origem}] do lote reconhecido
    loteDasDivisas: null,
    carimbo: null, // a última leitura do carimbo (dados do app)
    zona: null, // {dados, parametros, abertura}
  };

  // ---------- utilidades ----------

  const finito = (x) => typeof x === "number" && Number.isFinite(x);
  const ponto = (p) => Array.isArray(p) && finito(p[0]) && finito(p[1]);
  const limpo = (s) =>
    String(s ?? "")
      .replace(/\\P/g, " ")
      .replace(/\s+/g, " ")
      .trim();
  const cortar = (s, n) => {
    s = limpo(s);
    return s.length > n ? s.slice(0, n - 1) + "…" : s;
  };
  const semAcento = (s) =>
    limpo(s)
      .normalize("NFD")
      .replace(/[̀-ͯ]/g, "")
      .toUpperCase();
  const fmt = (n, casas = 2) => Number(n).toLocaleString("pt-BR", { minimumFractionDigits: casas, maximumFractionDigits: casas });
  const arred = (n, casas = 3) => (finito(n) ? Number(n.toFixed(casas)) : null);
  const conferencias = () => api?.checks || globalThis.CadChecks;
  const geo = () => conferencias()?.geo;
  const metros = (doc) => (finito(doc?.metrosPorUnidade) && doc.metrosPorUnidade > 0 ? doc.metrosPorUnidade : null);

  /** "1.234,56" → 1234.56; "360,00" → 360; "12.5" → 12.5; null se não for número. */
  function numeroPt(s) {
    s = String(s ?? "").trim();
    s = /^\d{1,3}(\.\d{3})+(,\d+)?$/.test(s) ? s.replace(/\./g, "").replace(",", ".") : s.replace(",", ".");
    if (!/^\d+(\.\d+)?$/.test(s)) return null;
    const n = Number(s);
    return Number.isFinite(n) ? n : null;
  }
  /** A área que o texto declara, em m², quando ele traz um único número com m². */
  function areaDeclaradaNoTexto(texto) {
    const linha = limpo(texto);
    if (/(?:^|[^A-Z0-9])[-−]\d|−\s*\d|[:=]\s*-\s*\d/i.test(linha) || conferencias().areaRestriction(linha)) return null;
    if (/\d\s*(?:m(?:²|2|\^2)|%)?\s*(?:[x×*/÷+–−-]|\ba(?:t[eé])?\b)\s*\d/i.test(linha)) return null;
    if (/\d\s*(?:[cdmk]m(?:²|2|\^2|³|3|\^3)?|ha|hectares?|m(?:³|3|\^3))(?![a-z0-9])/i.test(linha)) return null;
    // O mesmo critério de cad-checks.js para “1 234,56 m²”. “PAVIMENTO 2 120,00 m²” continua sendo o pavimento 2.
    const junto = linha.replace(
      /(?<=(?:^|[:=]|[ÁA]REA|TOTAL|TERRENO|CONSTRU[ÍI]DA|PERME[ÁA]VEL|COMPUT[ÁA]VEL|PROJE[ÇC][ÃA]O|OCUPADA) ?)(?<![\d.,])\d{1,3}(?: \d{3})+(?=(?:,\d+)?\s*(?:m²|m2|m\^2))/gi,
      (n) => n.replaceAll(" ", ""));
    const achados = [...junto.matchAll(/(?<![\d.,])(\d{1,3}(?:\.\d{3})+(?:,\d+)?|\d+(?:[.,]\d+)?)\s*(?:m²|m2|m\^2)(?![a-z0-9])/gi)];
    if (achados.length !== 1) return null;
    const n = numeroPt(achados[0][1]);
    return n !== null && n > 0 ? n : null;
  }
  function caixaDe(pts) {
    let x0 = Infinity,
      y0 = Infinity,
      x1 = -Infinity,
      y1 = -Infinity;
    for (const p of pts)
      if (ponto(p)) {
        x0 = Math.min(x0, p[0]);
        x1 = Math.max(x1, p[0]);
        y0 = Math.min(y0, p[1]);
        y1 = Math.max(y1, p[1]);
      }
    return [x0, y0, x1, y1];
  }
  const centroDaCaixa = (b) => [(b[0] + b[2]) / 2, (b[1] + b[3]) / 2];
  const naCaixa = (p, b, folga = 0) => p[0] >= b[0] - folga && p[0] <= b[2] + folga && p[1] >= b[1] - folga && p[1] <= b[3] + folga;
  const distanciaACaixa = (p, b) => Math.hypot(Math.max(b[0] - p[0], 0, p[0] - b[2]), Math.max(b[1] - p[1], 0, p[1] - b[3]));
  const pontoDoTexto = (e) => (ponto(e.posicaoTexto) ? e.posicaoTexto : (e.pontos || []).find(ponto)) || null;
  function distanciaAoSegmento(p, a, b) {
    const G = geo();
    return G.dist(p, G.project(p, a, b));
  }

  /** Os contornos fechados do Model com área calculável, do maior para o menor: {e, id, anel, area (un²), caixa}. */
  function contornos(doc, limite = 400, omitidos = []) {
    const G = geo(),
      lista = [];
    for (const e of doc.entidades || []) {
      if (!e.fechada || !G.isModel(e) || ["hachura", "viewport", "texto", "cota"].includes(e.tipo)) continue;
      const anel = G.rawRing(e);
      if (anel.length < 3 || anel.length > 1200) {
        omitidos.push({ id: e.id, motivo: anel.length < 3 ? "menos de três vértices" : "mais de 1.200 vértices" });
        continue;
      }
      let area = null;
      try {
        area = G.area(e);
      } catch {
        area = null;
      }
      if (!(area > 0)) {
        omitidos.push({ id: e.id, motivo: "área inválida ou sem cálculo" });
        continue;
      }
      lista.push({ e, id: e.id, anel, area, caixa: caixaDe(anel) });
    }
    lista.sort((a, b) => b.area - a.area);
    for (let i = limite; i < lista.length; i++)
      omitidos.push({ id: lista[i].id, motivo: "limite de " + limite + " contornos por ordem de área" });
    return lista.slice(0, limite);
  }
  const dentro = (p, c) => naCaixa(p, c.caixa) && geo().inside(p, c.anel);
  /** a contém b: b é menor, cabe na caixa de a e os vértices de b (amostra) estão dentro de a ou sobre o contorno. */
  function contem(a, b) {
    if (a === b || !(a.area > b.area)) return false;
    const folga = 1e-6 * Math.max(a.caixa[2] - a.caixa[0], a.caixa[3] - a.caixa[1], 1e-9);
    if (b.caixa[0] < a.caixa[0] - folga || b.caixa[1] < a.caixa[1] - folga || b.caixa[2] > a.caixa[2] + folga || b.caixa[3] > a.caixa[3] + folga)
      return false;
    const G = geo(),
      salto = Math.max(1, Math.ceil(b.anel.length / 12));
    for (let i = 0; i < b.anel.length; i += salto) {
      const p = b.anel[i];
      if (G.inside(p, a.anel)) continue;
      if (!G.edges(a.anel, true).some(([u, v]) => distanciaAoSegmento(p, u, v) <= folga)) return false;
    }
    return true;
  }

  // ---------- painel ----------

  function montar() {
    const estilo = document.createElement("style");
    estilo.textContent = [
      ".iaConfAndamento{display:flex;gap:8px;align-items:center;flex-wrap:wrap;margin:6px 0;color:var(--accent)}",
      ".iaConfAndamento progress{flex:1;min-width:60px;height:6px;accent-color:var(--accent)}",
      ".iaConfChip{display:inline-block;width:10px;height:10px;border-radius:2px;margin-right:6px}",
      // Classe (ou papel) e Localizar na primeira linha; a descrição embaixo, na largura toda (o painel é estreito).
      ".iaConfLinha{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:4px 6px;align-items:center;border-top:1px solid var(--line);padding:5px 0;overflow-wrap:anywhere}",
      ".iaConfLinha>:nth-child(2){grid-column:1/-1;grid-row:2}",
      ".iaConfLinha select{padding:2px 4px}.iaConfLinha button{padding:2px 8px}",
      "#iaConf h3{font-size:13px;margin:12px 0 4px}",
      "#iaConf table{border-collapse:collapse;width:100%;margin:6px 0}",
      "#iaConf th,#iaConf td{border-top:1px solid var(--line);padding:4px 6px 4px 0;text-align:left;vertical-align:top;overflow-wrap:anywhere}",
      "#iaConf th{font-weight:600;color:var(--muted);font-size:12px}",
      "#iaConf td.num,#iaConf th.num{text-align:right;white-space:nowrap}",
      "#iaConf td button{padding:1px 8px}",
      ".iaConfParam{display:grid;grid-template-columns:minmax(0,1fr) 88px minmax(0,auto);gap:6px;align-items:center;margin:8px 0 0}",
      ".iaConfParam input{width:100%}.iaConfParam small{grid-column:1/-1}",
      ".iaConfTag{font-size:11px;font-weight:650;color:var(--accent);margin-left:6px;white-space:nowrap}",
      ".iaConfLegenda{display:flex;gap:4px 12px;flex-wrap:wrap;margin:6px 0}",
    ].join("\n");
    document.head.append(estilo);

    const s = (el.painel = api.make("section"));
    s.id = "iaConf";
    s.hidden = true;
    s.setAttribute("aria-label", "Conferência automática");
    el.titulo = api.make("h2");
    el.dica = api.make("p", null, "hint");
    el.andamento = api.make("div", null, "iaConfAndamento");
    el.andamento.setAttribute("role", "status");
    el.andamento.hidden = true;
    el.andamentoTexto = api.make("span");
    el.barra = document.createElement("progress");
    el.barra.max = 100;
    el.cancelar = api.button("Cancelar", "Interromper a conferência ou a consulta à IA em andamento", cancelar);
    el.andamento.append(el.andamentoTexto, el.barra, el.cancelar);
    el.aviso = api.make("p", null, "review");
    el.aviso.setAttribute("role", "status");
    el.aviso.hidden = true;
    el.resumo = api.make("p");
    el.resumo.hidden = true;
    el.ia = api.make("p", null, "hint");
    el.ia.hidden = true;
    el.corpo = api.make("div");
    const acoes = api.make("div", null, "actions");
    acoes.append(api.button("Fechar painel", "Fechar este painel. O lote e a construção reconhecidos continuam valendo para Recuos e Índices.", fecharPainel));
    s.append(el.titulo, el.dica, el.andamento, el.aviso, el.resumo, el.ia, el.corpo, acoes);
    const lateral = document.querySelector("aside"),
      antes = api.$("toolPanel");
    if (antes && antes.parentNode === lateral) lateral.insertBefore(s, antes);
    else lateral?.append(s);
  }
  function pronto() {
    if (!api) return false;
    if (!geo()) {
      api.message("A conferência automática precisa das ferramentas de conferência do CAD (cad-checks.js), que não carregaram.");
      return false;
    }
    if (document.querySelector("dialog[open]")) return false;
    if (!api.docs.main) {
      api.message("Abra uma prancha antes de usar a conferência automática.");
      return false;
    }
    if (api.busy) {
      api.message("Aguarde a operação em andamento terminar.");
      return false;
    }
    if (api.source !== "main") api.showSource("main");
    return true;
  }
  /** Abre o painel para uma função e devolve o número da tarefa (0 = não pôde começar). Uma tarefa nova encerra a anterior. */
  function abrirPainel(modo, titulo, dica) {
    if (!pronto()) return 0;
    cancelarPendentes();
    st.modo = modo;
    st.tarefa++;
    el.titulo.textContent = titulo;
    el.dica.textContent = dica;
    el.aviso.hidden = el.resumo.hidden = el.ia.hidden = true;
    el.corpo.replaceChildren();
    fimDoAndamento();
    el.painel.hidden = false;
    el.painel.scrollIntoView({ block: "start" });
    api.draw();
    return st.tarefa;
  }
  function fecharPainel() {
    st.tarefa++;
    cancelarPendentes();
    st.modo = null;
    el.painel.hidden = true;
    api.draw();
  }
  function andamento(texto, valor) {
    el.andamento.hidden = false;
    el.andamentoTexto.textContent = texto;
    if (valor == null) el.barra.removeAttribute("value");
    else el.barra.value = Math.max(0, Math.min(100, valor));
  }
  function fimDoAndamento() {
    el.andamento.hidden = true;
  }
  function avisar(texto) {
    el.aviso.hidden = !texto;
    el.aviso.textContent = texto || "";
  }
  function respondidoPor(ia) {
    el.ia.hidden = !ia;
    el.ia.textContent = ia ? "Respondido por " + ia + ". Os números vêm do cálculo do aplicativo." : "";
  }
  class Cancelada extends Error {}
  /** Atualiza o andamento, devolve a vez à página (o Cancelar funciona) e interrompe se a tarefa foi cancelada ou trocada. */
  async function passo(tarefa, texto, valor) {
    andamento(texto, valor);
    await new Promise((r) => setTimeout(r, 0));
    if (tarefa !== st.tarefa) throw new Cancelada();
  }
  function cancelar() {
    // Com a IA em espera, cancela só a consulta: a função termina com o que o cálculo já achou. Senão, interrompe o cálculo.
    if (pendentes.size) cancelarPendentes();
    else {
      st.tarefa++;
      fimDoAndamento();
      avisar("Conferência cancelada. O que já foi calculado continua na lista.");
    }
  }

  // ---------- mensagens com o app ----------

  /** Pede algo ao app e espera a resposta: {ok, ia, dados, aviso} ou {ok:false, mensagem, cancelada, semIa}. */
  function pedir(acao, dados = {}, aoParcial = null) {
    const pedido = ++st.pedido;
    return new Promise((resolve) => {
      pendentes.set(pedido, { acao, resolve, aoParcial });
      api.send("iaConf", { acao, pedido, ...dados });
    });
  }
  function cancelarPendentes(acao) {
    const pedidos = [...pendentes].filter(([, p]) => !acao || p.acao === acao);
    if (!pedidos.length) return;
    api.send("iaConf", { acao: "cancelar" });
    for (const [pedido, p] of pedidos) {
      pendentes.delete(pedido);
      p.resolve({ ok: false, mensagem: "Consulta à IA cancelada.", cancelada: true, semIa: false });
    }
  }
  /** Chamado pela página (command, em cad.html) para todo comando da faixa. Devolve true quando o comando é desta parte. */
  function comando(id) {
    if (!api || typeof id !== "string" || !Object.hasOwn(COMANDOS, id)) return false;
    try {
      // As funções são assíncronas: a falha de uma aparece na barra de status, sem derrubar a página.
      Promise.resolve(COMANDOS[id]()).catch((erro) => {
        fimDoAndamento();
        api.message("Falha na conferência automática · " + (erro?.message || erro));
      });
    } catch (erro) {
      fimDoAndamento();
      api.message("Falha na conferência automática · " + erro.message);
    }
    return true;
  }
  function receber(m) {
    if (!api || !m || typeof m !== "object" || typeof m.tipo !== "string") return;
    if (m.tipo === "documento") {
      if (m.atualizacao) aoAlterarDesenho();
      else reiniciar();
      return;
    }
    if (m.tipo === "fechado") return reiniciar();
    if (!m.tipo.startsWith("iaConf")) return;
    const p = pendentes.get(m.pedido);
    if (!p) return; // resposta de um pedido antigo ou já cancelado
    if (m.tipo === "iaConfParcial") {
      p.aoParcial?.(m.dados);
      return;
    }
    pendentes.delete(m.pedido);
    if (m.tipo === "iaConfResposta") p.resolve({ ok: true, ia: m.ia || "", dados: m.dados, aviso: m.aviso || "" });
    else p.resolve({ ok: false, mensagem: m.mensagem || "A consulta falhou.", cancelada: !!m.cancelada, semIa: !!m.semIa });
  }
  /** Outro desenho (ou nenhum): nada do anterior vale. */
  function reiniciar() {
    st.tarefa++;
    cancelarPendentes();
    st.modo = null;
    st.itens.clear();
    st.omitidos.clear();
    st.reconhecido = false;
    st.divisas = [];
    st.loteDasDivisas = null;
    st.carimbo = st.zona = null;
    el.corpo?.replaceChildren();
    if (el.painel) el.painel.hidden = true;
  }
  /** Medições, classificações e respostas em trânsito pertencem à geometria anterior. */
  function aoAlterarDesenho() {
    const modo = st.modo;
    reiniciar();
    if (modo && api.docs.main) {
      el.painel.hidden = false;
      el.ia.hidden = el.resumo.hidden = true;
      fimDoAndamento();
      avisar("O desenho foi alterado. Execute a conferência novamente para usar a geometria atual.");
    }
  }
  const falhaDaIa = (r) =>
    r.cancelada
      ? "Consulta à IA cancelada. O resultado por cálculo continua valendo."
      : (r.semIa ? "" : "A IA não respondeu: ") + r.mensagem + (r.semIa ? "" : " O resultado por cálculo continua valendo.");

  // ---------- apontamentos ----------

  function rodar(id, selecionados, params = {}, layout = "Model") {
    const lotId = (id === "recuos" || id === "indices") && selecionados[0]?.fechada ? selecionados[0].id : undefined;
    return conferencias().run(id, { doc: api.docs.main.data, selected: selecionados, params, gis: api.gis, picked: [], layout, lotId, classified: true }) || [];
  }
  const ordenar = (lista) =>
    lista
      .map((r, i) => [r, i])
      .sort((a, b) => (ORDEM[a[0].status] ?? 1) - (ORDEM[b[0].status] ?? 1) || (a[0].prioridade ?? 1e9) - (b[0].prioridade ?? 1e9) || a[1] - b[1])
      .map((x) => x[0]);
  /** Junta os apontamentos repetidos (mesma conferência, situação e título) num só, com todas as entidades: a lista fica curta e
      o Localizar realça o conjunto. Divergências só se juntam acima de 25 ocorrências; as demais, acima de 8. */
  function agrupar(achados) {
    const grupos = new Map();
    for (const r of achados) {
      const chave = [r.conferencia, r.status, r.title].join("|");
      if (!grupos.has(chave)) grupos.set(chave, []);
      grupos.get(chave).push(r);
    }
    const saida = [];
    for (const lista of grupos.values()) {
      if (lista.length <= (lista[0].status === "alert" ? 25 : 8)) {
        saida.push(...lista);
        continue;
      }
      const primeiro = lista[0],
        iguais = lista.every((r) => r.detail === primeiro.detail);
      saida.push({
        status: primeiro.status,
        conferencia: primeiro.conferencia,
        title: primeiro.title + " · " + lista.length + " ocorrências",
        detail: (iguais ? "" : "Primeira ocorrência: ") + primeiro.detail + " Localizar realça todas.",
        ids: [...new Set(lista.flatMap((r) => r.ids || []))].slice(0, 500),
        quantidade: lista.length,
      });
    }
    return saida;
  }
  function contagem(achados) {
    const n = { alert: 0, review: 0, ok: 0 };
    for (const r of achados) n[r.status in n ? r.status : "review"] += r.quantidade || 1;
    const partes = [];
    if (n.alert) partes.push(n.alert + (n.alert === 1 ? " divergência" : " divergências"));
    if (n.review) partes.push(n.review + " a confirmar");
    if (n.ok) partes.push(n.ok + (n.ok === 1 ? " conforme" : " conformes"));
    return partes.join(" · ") || "Nenhum apontamento.";
  }
  function cartao(r) {
    const item = api.make("article", null, "item");
    const situacao = finito(r.actual) && !finito(r.expected) && r.status !== "alert" ? "Medido" : ROTULOS[r.status] || "Conferência";
    item.append(api.make("span", situacao, "status " + (ROTULOS[r.status] ? r.status : "")), api.make("strong", r.title));
    if (finito(r.actual) && finito(r.expected)) {
      const un = r.unit ? " " + r.unit : "";
      item.append(
        api.make("p", "Medido " + api.fmt(r.actual) + un + " · Referência " + api.fmt(r.expected) + un + (finito(r.difference) ? " · Diferença " + api.fmt(r.difference) + un : "")),
      );
      const mais = api.make("details");
      mais.append(api.make("summary", "Detalhes"), api.make("p", r.detail));
      item.append(mais);
    } else item.append(api.make("p", r.detail));
    const notas = [r.conferencia, r.nota].filter(Boolean).join(" · ");
    if (notas) item.append(api.make("small", notas));
    const acoes = api.make("div", null, "actions");
    if (r.ids?.length || r.segments?.length)
      acoes.append(api.button("Localizar", "Enquadrar e realçar as entidades deste apontamento", () => api.locate(r)));
    // O assistente de IA (cad-ia-assistente.js), se carregado, acrescenta "Ao relatório" e "Ao despacho".
    try {
      window.CadAssistente?.acoes?.(acoes, r);
    } catch {
      /* sem o assistente, o apontamento fica só com Localizar */
    }
    if (acoes.childElementCount) item.append(acoes);
    return item;
  }
  /** A lista de apontamentos por gravidade: divergências, a confirmar e, recolhidos, os conformes. */
  function listar(caixa, achados, titulo = "Apontamentos") {
    const ordenados = ordenar(achados);
    caixa.append(api.make("h3", titulo), api.make("p", contagem(ordenados), "hint"));
    const graves = ordenados.filter((r) => r.status !== "ok"),
      conformes = ordenados.filter((r) => r.status === "ok");
    const lista = api.make("div");
    let mostrados = 0;
    const mais = api.button("", "Mostrar os próximos 40 apontamentos", () => preencher());
    function preencher() {
      for (const r of graves.slice(mostrados, mostrados + 40)) lista.insertBefore(cartao(r), mais);
      mostrados = Math.min(graves.length, mostrados + 40);
      mais.hidden = mostrados >= graves.length;
      mais.textContent = "Mostrar mais (" + (graves.length - mostrados) + ")";
    }
    lista.append(mais);
    preencher();
    caixa.append(lista);
    if (conformes.length <= 6) {
      for (const r of conformes) caixa.append(cartao(r));
    } else {
      const recolhidos = api.make("details");
      recolhidos.append(api.make("summary", "Conformes (" + conformes.reduce((s, r) => s + (r.quantidade || 1), 0) + ")"));
      // Os cartões só são criados quando o analista abre a lista (podem ser centenas de cotas).
      recolhidos.addEventListener(
        "toggle",
        () => {
          if (recolhidos.open && recolhidos.childElementCount === 1) for (const r of conformes.slice(0, 200)) recolhidos.append(cartao(r));
        },
        { once: false },
      );
      caixa.append(recolhidos);
    }
  }

  // ---------- 1. Conferir prancha inteira ----------

  const tituloComEscala = (e) => [...limpo(e.texto).matchAll(/\b1\s*:\s*(\d+(?:[.,]\d+)?)/g)].length === 1;

  /** As janelas de layout com o título de escala de cada uma: claras (um título inequívoco por perto), duvidosas (vários) e sem título. */
  function escalasDaPrancha(doc) {
    const G = geo(),
      es = doc.entidades || [];
    const janelas = es.filter((e) => e.tipo === "viewport" && !G.isModel(e) && e.escalaViewport > 0 && (e.pontos || []).filter(ponto).length >= 2).slice(0, 60);
    const titulos = es.filter((e) => e.tipo === "texto" && !G.isModel(e) && pontoDoTexto(e) && tituloComEscala(e));
    const claras = [],
      duvidas = [],
      semTitulo = [];
    for (const v of janelas) {
      const doLayout = (x) => (x.layout || "") === (v.layout || "");
      const vizinhas = janelas.filter((o) => o !== v && doLayout(o)),
        ts = titulos.filter(doLayout);
      const caixa = caixaDe(v.pontos),
        diagonal = Math.hypot(caixa[2] - caixa[0], caixa[3] - caixa[1]) || 1;
      const perto = ts
        .map((t) => ({ t, d: distanciaACaixa(pontoDoTexto(t), caixa) }))
        .filter((x) => x.d <= 0.6 * diagonal)
        .sort((a, b) => a.d - b.d);
      if (!perto.length) {
        if (ts.length === 1 && !vizinhas.length) claras.push({ janela: v, titulo: ts[0] });
        else semTitulo.push(v);
        continue;
      }
      const [primeiro, segundo] = perto;
      const disputado = vizinhas.some((o) => distanciaACaixa(pontoDoTexto(primeiro.t), caixaDe(o.pontos)) <= primeiro.d);
      if (!disputado && (!segundo || segundo.d > 2 * primeiro.d + 0.05 * diagonal)) claras.push({ janela: v, titulo: primeiro.t });
      else duvidas.push({ janela: v, titulos: perto.slice(0, 4).map((x) => x.t) });
    }
    return { claras, duvidas, semTitulo };
  }
  /** Os textos do Model que declaram uma área e os contornos a que podem se referir: claros (um contorno só contém o texto) e
      duvidosos (vários contêm, ou nenhum contém e há contornos por perto). Texto longe de qualquer contorno (quadro de áreas) fica de fora. */
  function areasDaPrancha(doc, cs) {
    const G = geo(),
      claras = [],
      duvidas = [];
    let lidos = 0;
    for (const t of doc.entidades || []) {
      if (lidos >= 120) break;
      if (t.tipo !== "texto" || !G.isModel(t)) continue;
      const p = pontoDoTexto(t);
      if (!p) continue;
      const valor = areaDeclaradaNoTexto(t.texto);
      if (valor === null) continue;
      lidos++;
      // Associe pela função do texto e da camada, nunca pela igualdade do número que está sendo conferido.
      const contendo = cs.filter((c) => dentro(p, c)).sort((a, b) => a.area - b.area);
      const papel = (valor) => {
        const normal = semAcento(valor);
        if (excluidoDosIndices(normal)) return "outra";
        const classes = regrasDaCamada(normal).map(([chave]) => chave);
        return classes.length === 1 ? classes[0] : null;
      };
      const rotulo = papel(t.texto);
      const compativeis = rotulo ? contendo.filter(c => papel(c.e.camada) === rotulo) : contendo;
      if (compativeis.length === 1 || (contendo.length === 1 && !papel(contendo[0].e.camada))) {
        claras.push({ texto: t, valor, contorno: compativeis[0] || contendo[0] });
        continue;
      }
      let candidatos = contendo.slice(0, 4).map((c) => ({ c, contem: true, distancia: 0 }));
      if (!candidatos.length) {
        const alcance = 12 * (t.alturaTexto > 0 ? t.alturaTexto : 0.2);
        candidatos = cs
          .map((c) => ({ c, contem: false, distancia: distanciaACaixa(p, c.caixa) }))
          .filter((x) => x.distancia <= alcance)
          .sort((a, b) => a.distancia - b.distancia)
          .slice(0, 3);
      }
      if (candidatos.length) duvidas.push({ texto: t, valor, candidatos });
    }
    return { claras, duvidas };
  }
  function conferirArea(texto, valor, contorno, nota) {
    return rodar("areas", [contorno.e], { declarado: valor }).map((r) => ({
      ...r,
      title: "Área declarada × contorno medido · “" + cortar(texto.texto, 40) + "”",
      ids: [...new Set([texto.id, ...(r.ids || [])])],
      conferencia: "Áreas",
      nota,
    }));
  }
  function conferirEscala(janela, titulo, nota) {
    return rodar("escala", [janela, titulo], {}, janela.layout).map((r) => ({
      ...r,
      title: r.title + " · “" + cortar(titulo.texto, 40) + "”",
      conferencia: "Escala por vista",
      nota,
    }));
  }
  /** O resumo estruturado que vai à IA: nunca o desenho inteiro, só contagens, os apontamentos (agrupados) e as dúvidas de associação. */
  function contextoDaPrancha(doc, numeros, grupos, duvidasDeArea, duvidasDeEscala) {
    const m = metros(doc);
    return {
      desenho: {
        nome: cortar(doc.nome, 80),
        unidade: doc.unidade || "",
        metrosPorUnidade: m,
        layouts: (doc.layouts || []).slice(0, 20).map((l) => cortar(l, 40)),
        ...numeros,
      },
      apontamentos: grupos.slice(0, 40).map((r) => ({
        n: r.n,
        situacao: { alert: "divergencia", review: "confirmar", ok: "conforme" }[r.status] || "confirmar",
        conferencia: r.conferencia,
        titulo: cortar(r.title, 100),
        detalhe: cortar(r.detail, 180),
        quantidade: r.quantidade || 1,
      })),
      ambiguidades: {
        areas: duvidasDeArea.slice(0, 25).map((d) => ({
          texto: { id: d.texto.id, texto: cortar(d.texto.texto, 80), camada: cortar(d.texto.camada, 40), x: arred(pontoDoTexto(d.texto)[0]), y: arred(pontoDoTexto(d.texto)[1]) },
          declaradoM2: d.valor,
          candidatos: d.candidatos.map((x) => ({
            id: x.c.id,
            camada: cortar(x.c.e.camada, 40),
            areaM2: m ? arred(x.c.area * m * m, 2) : null,
            contemOTexto: x.contem,
            distancia: arred(x.distancia),
          })),
        })),
        escalas: duvidasDeEscala.slice(0, 15).map((d) => {
          const centro = centroDaCaixa(caixaDe(d.janela.pontos));
          return {
            viewport: { id: d.janela.id, layout: cortar(d.janela.layout, 40), escala: arred(d.janela.escalaViewport, 2), x: arred(centro[0]), y: arred(centro[1]) },
            titulos: d.titulos.map((t) => ({ id: t.id, texto: cortar(t.texto, 80), x: arred(pontoDoTexto(t)[0]), y: arred(pontoDoTexto(t)[1]) })),
          };
        }),
      },
    };
  }
  function mostrarPrancha(achados, resumo) {
    el.corpo.replaceChildren();
    el.resumo.hidden = !resumo;
    el.resumo.textContent = resumo || "";
    listar(el.corpo, achados);
  }
  async function conferirPrancha() {
    const tarefa = abrirPainel(
      "prancha",
      "Conferir prancha inteira",
      "Conferências por cálculo em toda a prancha, sem seleção. A IA só associa o que ficou ambíguo e escreve o resumo.",
    );
    if (!tarefa) return;
    const doc = api.docs.main.data,
      es = doc.entidades || [];
    let achados = [];
    const junta = (conferencia, lista) => {
      for (const r of lista) achados.push({ ...r, conferencia });
    };
    let escalas = { claras: [], duvidas: [], semTitulo: [] },
      areas = { claras: [], duvidas: [] },
      numeros = {};
    try {
      await passo(tarefa, "Lendo o desenho…", 4);
      const omitidos = [], cs = contornos(doc, 400, omitidos),
        cotas = es.filter((e) => e.tipo === "cota");
      numeros = {
        entidades: es.length,
        cotas: cotas.length,
        contornosFechados: cs.length,
        textos: es.filter((e) => e.tipo === "texto").length,
        janelas: es.filter((e) => e.tipo === "viewport").length,
      };

      await passo(tarefa, "Qualidade do desenho…", 10);
      junta("Qualidade do desenho", rodar("qualidade", []));

      for (let i = 0; i < cotas.length; i += 150) {
        await passo(tarefa, "Cotas… " + Math.min(i + 150, cotas.length) + " de " + cotas.length, 15 + (40 * i) / cotas.length);
        junta("Cotas", rodar("cotas", cotas.slice(i, i + 150)));
      }

      await passo(tarefa, "Escala das janelas…", 60);
      escalas = escalasDaPrancha(doc);
      for (const { janela, titulo } of escalas.claras) achados.push(...conferirEscala(janela, titulo));
      for (const v of escalas.semTitulo)
        achados.push({
          status: "review",
          conferencia: "Escala por vista",
          title: "Janela sem escala declarada por perto",
          detail: "Escala efetiva da janela: 1:" + api.fmt(v.escalaViewport) + ". Não há título com escala 1:N junto dela na folha " + (v.layout || "") + ".",
          ids: [v.id],
        });

      await passo(tarefa, "Áreas declaradas…", 72);
      if (omitidos.length || doc.projecaoParcial) {
        achados.push({ status: "review", conferencia: "Áreas", title: "Cobertura parcial da prancha",
          detail: "A conferência automática de áreas requer todos os contornos. Confira os avisos e use a seleção manual.", ids: [] });
        for (const { id, motivo } of omitidos)
          achados.push({ status: "review", conferencia: "Áreas", title: "Contorno omitido #" + id, detail: motivo, ids: [id] });
      } else areas = areasDaPrancha(doc, cs);
      for (let i = 0; i < areas.claras.length; i++) {
        if (i % 20 === 19) await passo(tarefa, "Áreas declaradas… " + (i + 1) + " de " + areas.claras.length, 72 + (16 * i) / areas.claras.length);
        const a = areas.claras[i];
        achados.push(...conferirArea(a.texto, a.valor, a.contorno));
      }
      await passo(tarefa, "Organizando os apontamentos…", 90);
    } catch (erro) {
      if (!(erro instanceof Cancelada)) throw erro;
      // Cancelada pelo analista: fica o que já foi calculado. Trocada por outra função: o painel já é dela.
      if (st.modo === "prancha" && tarefa === st.tarefa - 1 && !pendentes.size) mostrarPrancha(agrupar(achados), "");
      return;
    }

    achados = agrupar(achados);
    ordenar(achados).forEach((r, i) => (r.n = i + 1));
    mostrarPrancha(achados, "");

    // A parte da IA: associações ambíguas e resumo. Sem apontamento nem dúvida, não há o que perguntar.
    const pendencias = () => [
      ...areas.duvidas.map((d) => ({
        status: "review",
        conferencia: "Áreas",
        title: "Área declarada sem contorno definido · “" + cortar(d.texto.texto, 40) + "”",
        detail: "O texto pode se referir a " + d.candidatos.length + " contorno(s). Selecione o contorno e o texto e use Conferências › Áreas.",
        ids: [d.texto.id, ...d.candidatos.map((x) => x.c.id)],
      })),
      ...escalas.duvidas.map((d) => ({
        status: "review",
        conferencia: "Escala por vista",
        title: "Janela com mais de um título de escala por perto",
        detail: "Selecione a janela e o título dela e use Conferências › Escala. Escala efetiva da janela: 1:" + api.fmt(d.janela.escalaViewport) + ".",
        ids: [d.janela.id, ...d.titulos.map((t) => t.id)],
      })),
    ];
    if (!achados.some((r) => r.status !== "ok") && !areas.duvidas.length && !escalas.duvidas.length) {
      fimDoAndamento();
      api.message("Prancha conferida · " + contagem(achados));
      return;
    }
    andamento("Consultando a IA (associações e resumo)…", null);
    const r = await pedir("prancha", { contexto: contextoDaPrancha(doc, numeros, ordenar(achados), areas.duvidas, escalas.duvidas) });
    if (tarefa !== st.tarefa) return;
    fimDoAndamento();
    let resumo = "";
    if (r.ok) {
      const nota = "Associação feita por " + r.ia,
        porId = api.docs.main.byId,
        dados = r.dados || {};
      const feitasDeArea = new Set(),
        feitasDeEscala = new Set();
      for (const par of dados.associacoes?.areas || []) {
        const d = areas.duvidas.find((x) => x.texto.id === par.texto),
          c = d?.candidatos.find((x) => x.c.id === par.contorno);
        if (!d || !c || feitasDeArea.has(d)) continue;
        feitasDeArea.add(d);
        achados.push(...conferirArea(d.texto, d.valor, c.c, nota));
      }
      for (const par of dados.associacoes?.escalas || []) {
        const d = escalas.duvidas.find((x) => x.janela.id === par.viewport),
          t = d?.titulos.find((x) => x.id === par.titulo);
        if (!d || !t || feitasDeEscala.has(d) || !porId.has(t.id)) continue;
        feitasDeEscala.add(d);
        achados.push(...conferirEscala(d.janela, t, nota));
      }
      areas.duvidas = areas.duvidas.filter((d) => !feitasDeArea.has(d));
      escalas.duvidas = escalas.duvidas.filter((d) => !feitasDeEscala.has(d));
      (dados.prioridades || []).forEach((n, i) => {
        const alvo = achados.find((x) => x.n === n);
        if (alvo) alvo.prioridade = i;
      });
      resumo = String(dados.resumo || "");
      respondidoPor(r.ia);
      avisar("");
    } else avisar(falhaDaIa(r));
    achados.push(...pendencias());
    mostrarPrancha(achados, resumo);
    api.message("Prancha conferida · " + contagem(achados));
  }

  // ---------- 2. Reconhecer lote, divisas e construção ----------

  const REGRAS_DE_CAMADA = [
    ["lote", /LOTE|TERRENO|DIVISA|LIMITE|PERIMETRO/, 3],
    ["construcao", /CONSTR|EDIF|PROJEC|COBERT|TELHAD|RESIDENC|\bCASA\b|AMPLIA/, 3],
    ["permeavel", /PERMEA|JARDIM|GRAMA|VERDE|PAISAG/, 3],
    ["pavimento", /PAVIMENTO|\bPAV\b|TERREO|SUPERIOR/, 2],
    ["pavimento", /COMPUTAVEL/, 3],
  ];
  // [classe, padrão do texto, pontos, vale para todos os contornos que contêm o texto (senão, só para o menor)]
  const REGRAS_DE_TEXTO = [
    ["lote", /\bLOTE\b|TERRENO/, 1, true],
    ["permeavel", /PERMEAVEL|JARDIM|GRAMAD?[OA]/, 2, false],
    ["construcao", /PROJECAO|EDIFICACAO|CONSTRU|RESIDENCIA|\bCASA\b/, 2, false],
    ["pavimento", /PAVIMENTO|TERREO/, 1, false],
  ];
  // Os nomes de camadas costumam usar hífens e sublinhados em vez de espaços.
  const excluidoDosIndices = (s) => /IMPERMEA|NAO[\s_.-]*(?:PERMEA|COMPUTA)/.test(s);
  const naoComputavel = (s) => /NAO[\s_.-]*COMPUTA/.test(s);
  function regrasDaCamada(normal) {
    const regras = REGRAS_DE_CAMADA.filter(([, padrao]) => padrao.test(normal));
    // Em “projeção no lote” e “permeável do terreno” o lote é o contexto, não a classe da área.
    return regras.length > 1 && /\b(?:DO|NO|DE)[\s_.-]+(?:LOTE|TERRENO)\b/.test(normal)
      ? regras.filter(([classe]) => classe !== "lote") : regras;
  }
  /** Classifica os contornos fechados do Model por regras: nome da camada, textos dentro do contorno e forma (quem contém quem).
      Devolve {itens:[{c, pontos, textos, contem, dentroDoLote, classe, duvida, palpite, motivo}], lote}. classe = decisão das regras;
      duvida = empate (a IA desempata; sem ela vale o palpite, marcado "a confirmar"). */
  function reconhecerPorRegras(doc, selecionados = new Set()) {
    const G = geo(),
      m = metros(doc) || 1;
    const omitidos = [];
    const cs = contornos(doc, 250, omitidos).filter((c) => {
      if (c.area * m * m >= 0.05) return true;
      omitidos.push({ id: c.id, motivo: metros(doc) ? "área menor que 0,05 m²" : "área menor que 0,05 un²" });
      return false;
    });
    const itens = cs.map((c) => ({
      c,
      pontos: { lote: 0, construcao: 0, permeavel: 0, pavimento: 0 },
      motivos: [],
      textos: [],
      contem: 0,
      contido: false,
      dentroDoLote: false,
      classe: null,
      duvida: false,
      palpite: null,
    }));
    for (const it of itens) {
      const camada = semAcento(it.c.e.camada);
      if (excluidoDosIndices(camada)) {
        it.excluido = true;
        it.naoComputavel = naoComputavel(camada);
        continue;
      }
      for (const [classe, , pontos] of regrasDaCamada(camada)) {
        it.pontos[classe] += pontos;
        it.motivos.push("camada " + it.c.e.camada);
      }
    }
    const textos = (doc.entidades || []).filter((e) => e.tipo === "texto" && G.isModel(e) && pontoDoTexto(e) && limpo(e.texto)).slice(0, 4000);
    for (const t of textos) {
      const p = pontoDoTexto(t),
        normal = semAcento(t.texto);
      const regras = REGRAS_DE_TEXTO.filter(([, padrao]) => padrao.test(normal));
      const contendo = itens.filter((it) => dentro(p, it.c)); // do maior para o menor
      if (!contendo.length) continue;
      const menor = contendo.at(-1);
      if (menor.textos.length < 4) menor.textos.push(cortar(t.texto, 50));
      if (excluidoDosIndices(normal)) {
        // Uma anotação da área impermeável no lote não invalida o próprio lote.
        if (!menor.pontos.lote) {
          menor.excluido = true;
          if (naoComputavel(normal) && !menor.naoComputavel) menor.confirmarNaoComputavel = true;
        }
        continue;
      }
      for (const [classe, , pontos, todos] of regras)
        for (const it of todos ? contendo : [menor]) {
          it.pontos[classe] += pontos;
          it.motivos.push("texto “" + cortar(t.texto, 24) + "”");
        }
    }
    for (let i = 0; i < itens.length; i++)
      for (let j = i + 1; j < itens.length; j++)
        if (contem(itens[i].c, itens[j].c)) {
          itens[i].contem++;
          itens[j].contido = true;
        }
    // A moldura da folha desenhada no Model contém quase tudo: não é lote, salvo se a camada ou um texto disser.
    for (const it of itens) if (itens.length >= 12 && it.contem >= 0.7 * (itens.length - 1) && it.pontos.lote === 0) it.pontos.lote -= 3;
    for (const it of itens) it.rotuloDeLote = it.pontos.lote > 0;
    const quemContem = itens.filter((it) => !it.excluido && it.contem > 0 && it.pontos.lote >= 0 &&
      (it.pontos.lote > 0 || !(it.pontos.construcao || it.pontos.permeavel || it.pontos.pavimento)));
    for (const it of quemContem) {
      it.pontos.lote += 2;
      it.motivos.push("contém " + it.contem + " contorno(s)");
    }
    const maisCheio = quemContem.sort((a, b) => b.contem - a.contem || b.c.area - a.c.area)[0];
    if (maisCheio) maisCheio.pontos.lote += 1;

    // Um lote só: o de mais pontos; empate com o segundo colocado vira dúvida.
    const candidatos = itens.filter((it) => !it.excluido && it.pontos.lote >= 2).sort((a, b) => b.pontos.lote - a.pontos.lote || b.c.area - a.c.area);
    let doLote = null;
    if (candidatos.length) {
      const indicados = candidatos.filter(it => it.rotuloDeLote && selecionados.has(it.c.id));
      doLote = indicados.length === 1 ? indicados[0] : candidatos[0];
      const disputa = indicados.length !== 1 && (!doLote.rotuloDeLote ||
        (candidatos[1] && candidatos[0].pontos.lote - candidatos[1].pontos.lote < 2));
      if (disputa) for (const it of candidatos.slice(0, 3)) Object.assign(it, { duvida: true, palpite: it === doLote ? "lote" : null });
      else doLote.classe = "lote";
    }
    for (const it of itens) {
      if (it === doLote) continue;
      if (!it.duvida) it.pontos.lote = 0;
      it.dentroDoLote = !!doLote && contem(doLote.c, it.c);
      if (doLote && !it.dentroDoLote) it.pontos.construcao = it.pontos.permeavel = 0; // fora do lote não entra em índice
    }
    if (doLote) {
      // A projeção da edificação costuma ser o maior contorno solto dentro do lote (não contido em outro contorno do lote).
      const soltos = itens.filter((it) => it.dentroDoLote && !itens.some((o) => o !== doLote && o !== it && o.dentroDoLote && contem(o.c, it.c)));
      for (const it of soltos)
        if (!it.excluido && !it.pontos.permeavel && !it.pontos.pavimento && it.c.area >= 0.08 * doLote.c.area && it.c.area <= 0.9 * doLote.c.area) {
          it.pontos.construcao += 2;
          it.motivos.push("contorno grande dentro do lote");
        }
    }
    for (const it of itens) {
      if (it.excluido) continue;
      if (it === doLote || (it.duvida && it.palpite === null && candidatos.includes(it))) {
        if (it !== doLote) it.palpite = melhorClasse(it, true);
        continue;
      }
      const [[k1, v1], [, v2]] = Object.entries(it.pontos).sort((a, b) => b[1] - a[1]);
      if (v1 >= 3 && v1 - v2 >= 2) it.classe = k1;
      else if (v1 >= 2) Object.assign(it, { duvida: true, palpite: k1 });
    }
    return { itens, lote: doLote, omitidos };
  }
  function melhorClasse(it, semLote) {
    const [k, v] = Object.entries(it.pontos)
      .filter(([classe]) => !semLote || classe !== "lote")
      .sort((a, b) => b[1] - a[1])[0];
    return v >= 2 ? k : null;
  }
  const motivoDe = (it) => cortar([...new Set(it.motivos)].slice(0, 3).join("; "), 120);
  /** Guarda a classificação das regras (e da IA, se respondeu) como a classificação em uso. */
  function aplicarReconhecimento(resultado, daIa = null, ia = "") {
    st.itens.clear();
    st.omitidos = new Map(resultado.omitidos.map(o => [o.id, o.motivo]));
    st.reconhecido = true;
    const respostas = new Map((daIa || []).map((x) => [x.id, x]));
    let temLote = false;
    const por = (it, classe, origem, motivo) => {
      if (!classe || classe === "outro") return;
      if (classe === "lote") {
        if (temLote) return;
        temLote = true;
      }
      st.itens.set(it.c.id, { id: it.c.id, classe, origem, motivo });
    };
    for (const it of resultado.itens) {
      if (it.naoComputavel || it.confirmarNaoComputavel)
        por(it, "naoComputavel", it.naoComputavel ? "regra" : "palpite", "Parcela da área construída excluída do coeficiente.");
      else if (it.classe) por(it, it.classe, "regra", motivoDe(it));
    }
    // Dúvidas: vale a resposta da IA; sem ela, o palpite das regras, marcado "a confirmar". Do maior contorno para o menor.
    for (const it of resultado.itens.filter((x) => x.duvida)) {
      const r = respostas.get(it.c.id);
      if (r) por(it, r.classe, "ia", cortar(r.motivo || "", 120) || "classificado por " + ia);
      else if (it.palpite) por(it, it.palpite, "palpite", motivoDe(it));
    }
    definirDivisas();
  }
  const lote = () => {
    for (const x of st.itens.values()) if (x.classe === "lote") return api.docs.main?.byId.get(x.id) || null;
    return null;
  };
  const pendente = (classe) => [...st.itens.values()].some(x => x.classe === classe && x.origem === "palpite");
  const daClasse = (classe) => {
    const porId = api.docs.main?.byId;
    // Não some só uma parte da classe se ainda houver contornos dessa classe a confirmar.
    if (pendente(classe)) return [];
    return [...st.itens.values()]
      .filter((x) => x.classe === classe)
      .map((x) => porId?.get(x.id))
      .filter(Boolean);
  };
  function avisoCobertura() {
    if (api?.docs.main?.data.projecaoParcial)
      return "A projeção do desenho está incompleta. Confira os avisos de leitura antes de medir.";
    if (st.omitidos.size)
      return "Cobertura parcial. " + (st.omitidos.size === 1 ? "1 contorno omitido" : st.omitidos.size + " contornos omitidos") +
        ". Confira os motivos em IA › Reconhecer ou selecione as áreas manualmente.";
    return "";
  }
  const declaracaoNaoComputavel = a => a.chave === "outra" &&
    (naoComputavel(semAcento(a.rotulo)) || naoComputavel(semAcento(a.texto)));
  function pendenciaParcelas() {
    if (pendente("pavimento") || pendente("naoComputavel"))
      return "Confirme as parcelas computáveis e não computáveis em IA › Reconhecer.";
    const nao = daClasse("naoComputavel");
    const declaradas = (st.carimbo?.areas || []).filter(declaracaoNaoComputavel);
    if (declaradas.length && (!nao.length || declaradas.length !== 1 ||
        rodar("areas", nao, { declarado: declaradas[0].valor })[0]?.status !== "ok"))
      return "Confira as parcelas não computáveis do quadro e seus contornos antes de validar o total e o coeficiente.";
    if (nao.length) {
      // Não subtraia um contorno de outro por inferência. Uma coincidência pode representar pavimentos distintos.
      const soma = rodar("areas", [...daClasse("pavimento"), ...nao], {})[0];
      if (!finito(soma?.actual)) return soma?.detail || "Confira os contornos das áreas construídas.";
    }
    return "";
  }
  /** O que as conferências Recuos e Índices usam no lugar da seleção: {lote:[id], construcao:[…], permeavel:[…], pavimento:[…]}. */
  function classes() {
    if (!api?.docs.main || !lote() || st.itens.get(lote().id)?.origem === "palpite" || avisoCobertura()) return null;
    const saida = { lote: [], construcao: [], permeavel: [], pavimento: [], naoComputavel: [] };
    for (const classe of Object.keys(saida))
      if (classe !== "pavimento" || !pendenciaParcelas()) saida[classe] = daClasse(classe).map(e => e.id);
    return saida;
  }
  /** A "seleção" que Conferências › Recuos e Índices usam quando nada está selecionado no desenho: o lote reconhecido primeiro e,
      depois, a construção (Recuos) ou as áreas da classe do índice escolhido (Índices). null = sem classificação que sirva. */
  function selecao(ferramenta, params = {}) {
    if (!["indices", "recuos"].includes(ferramenta) || !api?.docs.main || api.source !== "main" || api.layout !== "Model" || !garantirReconhecimento()) return null;
    const terreno = lote();
    if (ferramenta === "recuos") {
      return [terreno, ...daClasse("construcao")];
    }
    if (ferramenta === "indices") {
      for (const [indice, classe] of [["ocupacao", "construcao"], ["permeavel", "permeavel"], ["coeficiente", "pavimento"]]) {
        if (params.indice && params.indice !== "auto" && params.indice !== indice) continue;
        if (classe === "pavimento" && pendenciaParcelas()) continue;
        const partes = daClasse(classe);
        if (partes.length) {
          params.indice = indice;
          return [terreno, ...partes];
        }
      }
    }
    return null;
  }

  /** As divisas do lote (lados do contorno, juntando trechos alinhados) e o papel de cada uma. A frente é o lado junto de uma linha
      em camada de testada ou alinhamento ou, senão, o mais próximo de um nome de rua escrito fora do lote; os fundos, o lado mais
      afastado da frente; os demais, laterais. O analista corrige na lista. manter = só refaz a geometria, mantendo os papéis. */
  function definirDivisas(manter = false) {
    const G = geo(),
      terreno = lote(),
      anteriores = manter ? st.divisas : [];
    st.divisas = [];
    st.loteDasDivisas = terreno?.id || null;
    if (!terreno) return;
    const anel = G.rawRing(terreno);
    // Junta vértices alinhados (desvio menor que 2°): uma divisa reta desenhada em vários trechos é uma divisa só.
    const cantos = anel.filter((p, i) => {
      const a = anel[(i + anel.length - 1) % anel.length],
        b = anel[(i + 1) % anel.length];
      const u = [p[0] - a[0], p[1] - a[1]],
        v = [b[0] - p[0], b[1] - p[1]];
      const seno = Math.abs(u[0] * v[1] - u[1] * v[0]) / ((Math.hypot(...u) || 1) * (Math.hypot(...v) || 1));
      return seno > 0.035 || u[0] * v[0] + u[1] * v[1] < 0;
    });
    const lados = G.edges(cantos.length >= 3 ? cantos : anel, true).map(([a, b]) => ({ a, b, papel: "indefinida", origem: "regra" }));
    st.divisas = lados;
    if (manter && anteriores.length === lados.length) {
      lados.forEach((l, i) => Object.assign(l, { papel: anteriores[i].papel, origem: anteriores[i].origem }));
      return;
    }
    if (lados.length > 24) return;
    const doc = api.docs.main.data,
      es = doc.entidades || [],
      interior = { anel, caixa: caixaDe(anel) };
    const meio = (l) => [(l.a[0] + l.b[0]) / 2, (l.a[1] + l.b[1]) / 2];
    let frente = null,
      menor = Infinity;
    const diagonal = Math.hypot(interior.caixa[2] - interior.caixa[0], interior.caixa[3] - interior.caixa[1]) || 1;
    // 1) linha de testada ou alinhamento
    for (const e of es) {
      if (!G.isModel(e) || e.fechada || !["linha", "polilinha"].includes(e.tipo) || !/TESTADA|ALINHAMENTO|FRENTE/.test(semAcento(e.camada))) continue;
      const pts = (e.pontos || []).filter(ponto);
      for (const l of lados)
        for (let i = 0; i + 1 < pts.length; i++) {
          const d = distanciaAoSegmento(meio(l), pts[i], pts[i + 1]);
          if (d < menor && d <= 0.2 * G.dist(l.a, l.b)) {
            menor = d;
            frente = l;
          }
        }
    }
    // 2) nome de rua escrito fora do lote
    if (!frente) {
      const rua = /^(RUA|R\.|AV\.?|AVENIDA|ROD\.?|RODOVIA|ESTRADA|TRAVESSA|TV\.|ALAMEDA|PRACA|BECO|LOGRADOURO|VIA)(?![A-Z])/;
      for (const t of es) {
        if (t.tipo !== "texto" || !G.isModel(t) || !rua.test(semAcento(t.texto))) continue;
        const p = pontoDoTexto(t);
        if (!p || dentro(p, interior)) continue;
        for (const l of lados) {
          const d = distanciaAoSegmento(p, l.a, l.b);
          if (d < menor && d <= 1.5 * diagonal) {
            menor = d;
            frente = l;
          }
        }
      }
    }
    if (!frente) return;
    frente.papel = "frente";
    const outros = lados.filter((l) => l !== frente);
    const afastamento = (l) => distanciaAoSegmento(meio(l), frente.a, frente.b);
    const fundos = outros.length >= 2 ? outros.reduce((melhor, l) => (afastamento(l) > afastamento(melhor) ? l : melhor)) : null;
    for (const l of outros) l.papel = l === fundos ? "fundos" : "lateral";
  }
  /** A divisa como uma linha aberta, para a conferência Recuos medir a distância da edificação àquele lado do lote. */
  const linhaDaDivisa = (terreno, l) => ({ id: terreno.id, layout: terreno.layout, camada: terreno.camada, tipo: "linha", fechada: false, pontos: [l.a, l.b] });

  function contextoDoReconhecimento(doc, resultado) {
    const m = metros(doc),
      area = (c) => (m ? arred(c.area * m * m, 2) : arred(c.area, 2));
    return {
      desenho: { nome: cortar(doc.nome, 80), unidade: doc.unidade || "", areasEm: m ? "m²" : "unidades do desenho ao quadrado" },
      definidos: resultado.itens
        .filter((it) => it.classe)
        .slice(0, 40)
        .map((it) => ({ id: it.c.id, classe: it.classe, camada: cortar(it.c.e.camada, 40), area: area(it.c) })),
      duvidas: resultado.itens
        .filter((it) => it.duvida)
        .sort((a, b) => Math.max(...Object.values(b.pontos)) - Math.max(...Object.values(a.pontos)))
        .slice(0, 25)
        .map((it) => ({
          id: it.c.id,
          camada: cortar(it.c.e.camada, 40),
          area: area(it.c),
          vertices: it.c.anel.length,
          contemContornos: it.contem,
          dentroDoLote: it.dentroDoLote,
          textos: it.textos,
          palpiteDasRegras: it.palpite,
          pontosDasRegras: it.pontos,
        })),
    };
  }
  async function reconhecer() {
    const tarefa = abrirPainel(
      "reconhecer",
      "Reconhecer lote, divisas e construção",
      "Classificação por camada, forma e textos próximos; a IA só desempata. Corrija com um clique: Recuos e Índices usam esta classificação quando nada está selecionado.",
    );
    if (!tarefa) return;
    const doc = api.docs.main.data, selecionados = new Set(api.selected);
    let resultado;
    try {
      await passo(tarefa, "Classificando os contornos…", 30);
      resultado = reconhecerPorRegras(doc, selecionados);
    } catch (erro) {
      if (erro instanceof Cancelada) return;
      throw erro;
    }
    aplicarReconhecimento(resultado);
    mostrarReconhecimento();
    if (!resultado.itens.some((it) => it.duvida)) {
      fimDoAndamento();
      api.message(avisoCobertura() || (st.itens.size ? "Reconhecimento por regras concluído. Confira as classes no desenho." : "Nenhum contorno fechado reconhecido no Model."));
      return;
    }
    andamento("Consultando a IA (desempate)…", null);
    const r = await pedir("reconhecer", { contexto: contextoDoReconhecimento(doc, resultado) });
    if (tarefa !== st.tarefa) return;
    fimDoAndamento();
    if (r.ok) {
      aplicarReconhecimento(resultado, r.dados?.classes || [], r.ia);
      respondidoPor(r.ia);
      avisar("");
    } else avisar(falhaDaIa(r) + " Confirme os contornos em dúvida para incluí-los nos cálculos.");
    mostrarReconhecimento();
    api.message(avisoCobertura() || "Reconhecimento concluído. Confira as cores no desenho.");
  }
  const corDe = (variavel) => getComputedStyle(document.documentElement).getPropertyValue(variavel).trim() || "#888888";
  function chip(classe) {
    const c = api.make("span", null, "iaConfChip");
    c.style.background = "var(" + CLASSES[classe].cor + ")";
    return c;
  }
  function editarReconhecimento() {
    // O desempate da IA não pode desfazer uma correção do analista.
    if (pendentes.size) {
      st.tarefa++;
      cancelarPendentes();
      fimDoAndamento();
    }
    if (lote()?.id !== st.loteDasDivisas) definirDivisas();
    mostrarReconhecimento();
  }
  /** Um clique: as entidades selecionadas no desenho passam para a classe (ou saem da classificação). */
  function marcarSelecao(classe) {
    const porId = api.docs.main.byId,
      escolhidas = [...api.selected].map((id) => porId.get(id)).filter((e) => e?.fechada && geo().isModel(e));
    if (!escolhidas.length) {
      api.message("Selecione no desenho um contorno fechado do Model e clique na classe.");
      return;
    }
    if (classe === "lote") {
      if (escolhidas.length > 1) {
        api.message("Selecione um contorno só para ser o lote.");
        return;
      }
      for (const x of [...st.itens.values()]) if (x.classe === "lote") st.itens.delete(x.id);
    }
    for (const e of escolhidas) {
      st.omitidos.delete(e.id);
      if (classe) st.itens.set(e.id, { id: e.id, classe, origem: "manual", motivo: "marcado pelo analista" });
      else st.itens.delete(e.id);
    }
    editarReconhecimento();
  }
  function mostrarReconhecimento() {
    const doc = api.docs.main.data,
      m = metros(doc),
      porId = api.docs.main.byId,
      G = geo();
    el.corpo.replaceChildren();
    if (avisoCobertura()) {
      el.corpo.append(api.make("p", avisoCobertura(), "review"));
      if (st.omitidos.size)
        listar(el.corpo, [...st.omitidos].map(([id, motivo]) => ({ status: "review", title: "Contorno #" + id,
          detail: (porId.get(id)?.camada || "0") + " · " + motivo, ids: [id] })), "Omissões do reconhecimento");
    } else if (lote() && st.itens.get(lote().id)?.origem !== "palpite") {
      const medidas = [...indicesReconhecidos(null), ...recuosReconhecidos(null)];
      listar(el.corpo, medidas, "Recuos e índices medidos");
    }
    const legenda = api.make("div", null, "iaConfLegenda");
    for (const [classe, { nome }] of Object.entries(CLASSES)) {
      const item = api.make("span");
      item.append(chip(classe), nome);
      legenda.append(item);
    }
    el.corpo.append(legenda);

    const marcar = api.make("div", null, "actions");
    marcar.append(api.make("span", "Seleção do desenho é:", "hint"));
    for (const [classe, { nome }] of Object.entries(CLASSES))
      marcar.append(api.button(nome, "Classificar os contornos selecionados no desenho como " + nome.toLowerCase(), () => marcarSelecao(classe)));
    marcar.append(api.button("Nenhuma", "Tirar os contornos selecionados da classificação", () => marcarSelecao(null)));
    el.corpo.append(marcar);

    const itens = [...st.itens.values()].filter((x) => porId.has(x.id));
    el.corpo.append(api.make("h3", "Contornos reconhecidos (" + itens.length + ")"));
    if (!itens.length)
      el.corpo.append(api.make("p", "Nenhum contorno foi reconhecido. Selecione o contorno do lote no desenho e clique em Lote; depois, a construção.", "hint"));
    const ordem = Object.keys(CLASSES);
    for (const x of itens.sort((a, b) => ordem.indexOf(a.classe) - ordem.indexOf(b.classe))) {
      const e = porId.get(x.id),
        linha = api.make("div", null, "iaConfLinha");
      const escolha = document.createElement("select");
      escolha.title = "Corrigir a classe deste contorno";
      escolha.setAttribute("aria-label", "Classe do contorno " + x.id);
      for (const [classe, { nome }] of Object.entries(CLASSES)) escolha.add(new Option(nome, classe));
      escolha.add(new Option("Nenhuma", ""));
      escolha.value = x.classe;
      escolha.onchange = () => {
        if (escolha.value === "lote") for (const o of [...st.itens.values()]) if (o.classe === "lote" && o.id !== x.id) st.itens.delete(o.id);
        if (escolha.value) st.itens.set(x.id, { ...x, classe: escolha.value, origem: "manual", motivo: "corrigido pelo analista" });
        else st.itens.delete(x.id);
        editarReconhecimento();
      };
      let area = null;
      try {
        area = G.area(e);
      } catch {
        area = null;
      }
      const texto = api.make("span", e.camada + (area ? " · " + (m ? fmt(area * m * m) + " m²" : fmt(area) + " un²") : ""));
      texto.title = x.motivo || "";
      const etiqueta = { ia: "IA", palpite: "a confirmar", manual: "manual" }[x.origem];
      if (etiqueta) texto.append(api.make("span", etiqueta, "iaConfTag"));
      const caixa = api.make("span");
      caixa.append(chip(x.classe), escolha);
      if (x.origem === "palpite") caixa.append(api.button("Confirmar", "Usar esta classe nos cálculos", escolha.onchange));
      linha.append(caixa, texto, api.button("Localizar", "Enquadrar e realçar este contorno", () => api.locate({ ids: [x.id] })));
      el.corpo.append(linha);
    }

    if (st.divisas.length) {
      el.corpo.append(api.make("h3", "Divisas do lote (" + st.divisas.length + ")"));
      if (!st.divisas.some((l) => l.papel === "frente"))
        el.corpo.append(api.make("p", "A frente do lote não foi identificada. Indique-a na lista para conferir os afastamentos por divisa.", "review"));
      st.divisas.slice(0, 24).forEach((l, i) => {
        const linha = api.make("div", null, "iaConfLinha"),
          escolha = document.createElement("select");
        escolha.title = "Papel desta divisa";
        escolha.setAttribute("aria-label", "Papel da divisa " + (i + 1));
        for (const [papel, nome] of Object.entries(PAPEIS)) escolha.add(new Option(nome, papel));
        escolha.value = l.papel;
        escolha.onchange = () => {
          Object.assign(l, { papel: escolha.value, origem: "manual" });
          editarReconhecimento();
        };
        const comprimento = G.dist(l.a, l.b);
        linha.append(
          escolha,
          api.make("span", "Divisa " + (i + 1) + " · " + (m ? fmt(comprimento * m) + " m" : fmt(comprimento) + " un.")),
          api.button("Localizar", "Enquadrar e realçar esta divisa", () => api.locate({ ids: [], segments: [[l.a, l.b]] })),
        );
        el.corpo.append(linha);
      });
      if (st.divisas.length > 24) el.corpo.append(api.make("p", "O lote tem mais divisas do que a lista mostra; as demais ficam “a definir”.", "hint"));
    }

    const acoes = api.make("div", null, "actions");
    acoes.append(api.button("Conferir com a zona…", "Comparar os afastamentos e os índices com os parâmetros da zona do imóvel", conferirZona));
    el.corpo.append(acoes);
    api.draw();
  }

  const NOME_DO_AFASTAMENTO = { frente: "Afastamento frontal", lateral: "Afastamento lateral", fundos: "Afastamento de fundos" };
  const CHAVE_DO_AFASTAMENTO = { frente: "afast_frontal", lateral: "afast_lateral", fundos: "afast_fundos" };
  /** Os recuos de cada construção a cada divisa com papel definido, pela conferência Recuos (cad-checks.js). Com parâmetros da zona,
      compara com o mínimo e cita a fonte; sem eles, só informa a distância medida. */
  function recuosReconhecidos(zona) {
    const terreno = lote(),
      construcoes = daClasse("construcao"),
      saida = [];
    if (!terreno) return saida;
    if (!construcoes.length) {
      saida.push({
        status: "review",
        conferencia: "Recuos",
        title: "Construção não reconhecida",
        detail: "Indique o contorno da construção em IA › Reconhecer lote, divisas e construção para medir os recuos.",
        ids: [terreno.id],
      });
      return saida;
    }
    const comPapel = st.divisas.map((l, i) => ({ l, i })).filter((x) => x.l.papel !== "indefinida");
    for (const construcao of construcoes) {
      const gerais = rodar("recuos", [terreno, construcao]);
      const extravasa = gerais.some(r => r.status === "alert");
      // Do conjunto geral ficam o perímetro (uma vez) e o alerta de edificação fora do terreno; a menor distância só se não há papéis.
      for (const r of gerais)
        if (r.status === "alert" || (!comPapel.length && r.title === "Recuo geométrico") || (construcao === construcoes[0] && r.title === "Perímetro do terreno") || r.title === "Confirmação necessária")
          saida.push({ ...r, conferencia: "Recuos" });
      if (!comPapel.length)
        saida.push({
          status: "review",
          conferencia: "Recuos",
          title: "Frente do lote a definir",
          detail: "Indique a frente, as laterais e os fundos na lista de divisas para conferir cada afastamento.",
          ids: [terreno.id],
        });
      for (const { l, i } of comPapel) {
        const parametro = zona?.itens.find((p) => p.chave === CHAVE_DO_AFASTAMENTO[l.papel]),
          minimo = finito(parametro?.valor) ? parametro.valor : null,
          condicional = parametro?.condicao === "abertura" && !zona?.abertura;
        const titulo = NOME_DO_AFASTAMENTO[l.papel] + " · divisa " + (i + 1);
        for (const r of rodar("recuos", [linhaDaDivisa(terreno, l), construcao], minimo === null ? {} : { minimo })) {
          if (r.title === "Extensão da divisa") continue;
          const achado = { ...r, conferencia: "Recuos", title: r.title === "Confirmação necessária" ? r.title : titulo };
          if (extravasa && achado.status === "ok") {
            achado.status = "review";
            achado.detail += " A edificação ultrapassa o terreno. Confira a divisa.";
          }
          if (r.title === "Recuo geométrico") achado.detail = "Distância medida: " + api.fmt(r.actual) + " m." + (zona ? " A zona não fixa mínimo para esta divisa." : "");
          if (minimo !== null && finito(r.actual)) {
            achado.detail += " " + citar(zona, parametro);
            if (condicional && r.status === "alert") {
              achado.status = "review";
              achado.detail += " O mínimo só é exigido no caso de abertura nesta face: confirme se há abertura.";
            }
          }
          saida.push(achado);
        }
      }
    }
    return saida;
  }
  /** Taxa de ocupação, taxa de permeabilidade e coeficiente de aproveitamento com os contornos reconhecidos, pela conferência Índices. */
  function indicesReconhecidos(zona) {
    const terreno = lote(),
      saida = [];
    if (!terreno) return saida;
    for (const [indice, classe, chave, nome] of [
      ["ocupacao", "construcao", "to_max", "Taxa de ocupação"],
      ["permeavel", "permeavel", "tp_min", "Taxa de permeabilidade"],
      ["coeficiente", "pavimento", "ca_max", "Coeficiente de aproveitamento"],
    ]) {
      const pendencia = classe === "pavimento" && pendenciaParcelas();
      if (pendencia) {
        saida.push({ status: "review", conferencia: "Índices urbanísticos", title: nome + " a confirmar",
          detail: pendencia, ids: [...st.itens.values()].filter(x => ["pavimento", "naoComputavel"].includes(x.classe)).map(x => x.id) });
        continue;
      }
      const partes = daClasse(classe),
        parametro = zona?.itens.find((p) => p.chave === chave),
        limite = finito(parametro?.valor) ? parametro.valor : null;
      if (!partes.length) {
        if (zona && limite !== null)
          saida.push({
            status: "review",
            conferencia: "Índices urbanísticos",
            title: nome + " sem medição",
            detail: "Nenhum contorno de " + CLASSES[classe].nome.toLowerCase() + " foi reconhecido. Indique-o em IA › Reconhecer lote, divisas e construção. " + citar(zona, parametro),
            ids: [terreno.id],
          });
        continue;
      }
      for (const r of rodar("indices", [terreno, ...partes], limite === null ? { indice } : { indice, limite })) {
        const achado = { ...r, conferencia: "Índices urbanísticos" };
        if (limite !== null && finito(r.expected)) {
          achado.title = nome + " × " + (indice === "permeavel" ? "mínimo" : "máximo") + " da zona " + zona.zona;
          achado.detail += " " + citar(zona, parametro);
        }
        saida.push(achado);
      }
    }
    return saida;
  }

  /** As cores da classificação por cima do desenho (a página chama no fim de cada pintura), com o painel aberto e no Model. */
  function pintar(ctx) {
    if (!api || !ctx || el.painel?.hidden || !st.itens.size || api.source !== "main" || !api.docs.main) return;
    const G = geo();
    if (!G || !G.isModel({ layout: api.layout })) return;
    const porId = api.docs.main.byId;
    const caminho = (pts) => {
      ctx.beginPath();
      pts.forEach((p, i) => {
        const [x, y] = api.screen(p);
        if (i) ctx.lineTo(x, y);
        else ctx.moveTo(x, y);
      });
    };
    ctx.save();
    ctx.setLineDash([]);
    let exibirDivisas = false;
    for (const x of st.itens.values()) {
      const e = porId.get(x.id);
      if (!e || !CLASSES[x.classe] || window.CadExibir?.visivel?.(e) === false) continue;
      const pts = (e.pontos || []).filter(ponto);
      if (pts.length < 3) continue;
      if (x.classe === "lote" && e.id === st.loteDasDivisas) exibirDivisas = true;
      const cor = corDe(CLASSES[x.classe].cor);
      caminho(pts);
      ctx.closePath();
      ctx.fillStyle = ctx.strokeStyle = cor;
      ctx.globalAlpha = 0.14;
      ctx.fill();
      ctx.globalAlpha = 1;
      ctx.lineWidth = x.classe === "lote" ? 2.5 : 2;
      ctx.stroke();
    }
    if (exibirDivisas) {
      const cor = corDe("--accent");
      ctx.font = "600 11px " + FONTE;
      ctx.textAlign = "center";
      ctx.textBaseline = "middle";
      for (const l of st.divisas) {
        if (l.papel === "indefinida") continue;
        const a = api.screen(l.a),
          b = api.screen(l.b);
        if (l.papel === "frente") {
          ctx.strokeStyle = cor;
          ctx.lineWidth = 4;
          caminho([l.a, l.b]);
          ctx.stroke();
        }
        if (Math.hypot(b[0] - a[0], b[1] - a[1]) < 46) continue;
        const texto = PAPEIS[l.papel].toLowerCase(),
          x = (a[0] + b[0]) / 2,
          y = (a[1] + b[1]) / 2,
          largura = ctx.measureText(texto).width + 8;
        ctx.fillStyle = corDe("--paper");
        ctx.fillRect(x - largura / 2, y - 8, largura, 16);
        ctx.fillStyle = cor;
        ctx.fillText(texto, x, y);
      }
    }
    ctx.restore();
  }

  // ---------- 3. Ler carimbo e quadro de áreas ----------

  /** Sem classificação em uso, tenta a das regras (sem IA e sem abrir o painel dela) para medir o que o quadro declara. */
  function garantirReconhecimento() {
    if (!st.reconhecido) aplicarReconhecimento(reconhecerPorRegras(api.docs.main.data));
    const terreno = lote();
    return !!terreno && st.itens.get(terreno.id)?.origem !== "palpite" && !avisoCobertura();
  }
  /** A linha "declarado × medido" de uma área ou índice do quadro: o medido vem das conferências Áreas e Índices sobre os contornos reconhecidos. */
  function medirDeclarado(a) {
    const terreno = lote();
    if (!terreno) return null;
    if (["construida", "computavel", "ca"].includes(a.chave)) {
      const pendencia = pendenciaParcelas();
      if (pendencia) return { status: "review", detail: pendencia };
    }
    const medir = (contornosDaClasse) => (contornosDaClasse.length ? rodar("areas", contornosDaClasse, { declarado: a.valor })[0] : null);
    const indice = (modo, classe) => {
      const partes = daClasse(classe);
      return partes.length ? rodar("indices", [terreno, ...partes], { indice: modo, declarado: a.valor })[0] : null;
    };
    switch (a.chave) {
      case "terreno":
        return medir([terreno]);
      case "projecao":
        return medir(daClasse("construcao"));
      case "permeavel":
        return medir(daClasse("permeavel"));
      case "construida":
        return medir([...daClasse("pavimento"), ...daClasse("naoComputavel")]);
      case "outra":
        return declaracaoNaoComputavel(a) ? medir(daClasse("naoComputavel")) : null;
      case "computavel":
        return medir(daClasse("pavimento"));
      case "to":
        return indice("ocupacao", "construcao");
      case "tp":
        return indice("permeavel", "permeavel");
      case "ca":
        return indice("coeficiente", "pavimento");
      default:
        return null;
    }
  }
  function textoDoCarimbo(dados, linhas) {
    const partes = ["Carimbo — " + (api.docs.main?.data.nome || "desenho")];
    for (const c of dados.campos || []) partes.push(c.rotulo + ": " + c.valor);
    if (linhas.length) {
      partes.push("", "Quadro de áreas (declarado × medido)", ["Item", "Declarado", "Medido", "Diferença", "Situação"].join("\t"));
      for (const l of linhas) partes.push([l.rotulo, l.declarado, l.medido, l.diferenca, l.situacao].join("\t"));
    }
    return partes.join("\n");
  }
  function mostrarCarimbo(dados, parcial) {
    st.carimbo = dados;
    el.corpo.replaceChildren();
    const campos = dados.campos || [],
      areas = dados.areas || [];
    el.corpo.append(api.make("h3", "Carimbo"));
    if (!campos.length) el.corpo.append(api.make("p", parcial ? "As regras não acharam os dados do carimbo; aguardando a IA…" : "Nenhum dado do carimbo foi encontrado nos textos do desenho.", "hint"));
    else {
      const tabela = api.make("table");
      for (const c of campos) {
        const tr = api.make("tr"),
          valor = api.make("td", c.valor);
        if (c.origem === "ia") valor.append(api.make("span", "IA", "iaConfTag"));
        const acao = api.make("td");
        if (c.ids?.length) acao.append(api.button("Localizar", "Enquadrar e realçar o texto de onde veio este dado", () => api.locate({ ids: c.ids })));
        tr.append(api.make("th", c.rotulo), valor, acao);
        tabela.append(tr);
      }
      el.corpo.append(tabela);
    }

    el.corpo.append(api.make("h3", "Quadro de áreas · declarado × medido"));
    const linhas = [];
    if (!areas.length) el.corpo.append(api.make("p", "Nenhuma área declarada foi encontrada nos textos do desenho.", "hint"));
    else {
      const medivel = garantirReconhecimento();
      const tabela = api.make("table"),
        cabeca = api.make("tr");
      for (const [nome, numerica] of [["Item", false], ["Declarado", true], ["Medido", true], ["Diferença", true], ["Situação", false], ["", false]])
        cabeca.append(api.make("th", nome, numerica ? "num" : ""));
      tabela.append(cabeca);
      for (const a of areas) {
        const un = a.unidade ? " " + a.unidade : "";
        let r = null;
        try {
          r = medivel ? medirDeclarado(a) : null;
        } catch {
          r = null;
        }
        const comparado = r && finito(r.actual) && finito(r.expected);
        const linha = {
          rotulo: a.rotulo,
          declarado: fmt(a.valor) + un,
          medido: comparado ? fmt(r.actual) + un : "—",
          diferenca: comparado ? fmt(r.difference) + un : "—",
          situacao: comparado ? ROTULOS[r.status] : r ? "A confirmar" : "Sem medição",
        };
        linhas.push(linha);
        const tr = api.make("tr"),
          rotulo = api.make("td", a.rotulo);
        if (a.origem === "ia") rotulo.append(api.make("span", "IA", "iaConfTag"));
        rotulo.title = a.texto || "";
        const situacao = api.make("td", linha.situacao, comparado ? r.status : "");
        if (r && !comparado) situacao.title = r.detail || "";
        const acao = api.make("td"),
          ids = [...new Set([...(a.ids || []), ...((comparado && r.ids) || [])])];
        if (ids.length) acao.append(api.button("Localizar", "Enquadrar e realçar o texto do quadro e os contornos medidos", () => api.locate({ ids })));
        tr.append(rotulo, api.make("td", linha.declarado, "num"), api.make("td", linha.medido, "num"), api.make("td", linha.diferenca, "num"), situacao, acao);
        tabela.append(tr);
      }
      el.corpo.append(tabela);
      if (medivel && areas.some(a => ["construida", "computavel", "ca"].includes(a.chave))) {
        const pendencia = pendenciaParcelas();
        if (pendencia) el.corpo.append(api.make("p", pendencia, "review"));
      }
      // Coerência do próprio quadro: a soma dos pavimentos declarados × a área construída declarada.
      const pavimentos = areas.filter((a) => a.chave === "pavimento"),
        total = areas.find((a) => a.chave === "construida");
      if (pavimentos.length >= 2 && total) {
        const soma = pavimentos.reduce((s, a) => s + a.valor, 0);
        const r = geo().compare("Soma dos pavimentos declarados × área construída declarada", soma, total.valor, 0.02, "m²", []);
        el.corpo.append(cartao({ ...r, ids: [...new Set([...pavimentos.flatMap((a) => a.ids || []), ...(total.ids || [])])], conferencia: "Quadro de áreas" }));
      }
      if (avisoCobertura())
        el.corpo.append(api.make("p", avisoCobertura(), "review"));
      else if (!parcial && !medivel)
        el.corpo.append(api.make("p", "Para medir o que o quadro declara, indique o lote e a construção em IA › Reconhecer lote, divisas e construção.", "hint"));
      else if (!parcial)
        el.corpo.append(api.make("p", "Medido com os contornos reconhecidos (IA › Reconhecer lote, divisas e construção). Áreas por pavimento não têm medição automática.", "hint"));
    }
    if (parcial) return;

    const acoes = api.make("div", null, "actions");
    acoes.append(
      api.button("Copiar", "Copiar os dados do carimbo e a tabela declarado × medido", () => {
        api.send("copiar", { texto: textoDoCarimbo(dados, linhas) });
        api.message("Dados do carimbo copiados.");
      }),
    );
    const valor = (chave) => campos.find((c) => c.chave === chave)?.valor || "";
    const processo = dados.processo,
      vazios = processo?.vazios || {};
    const paraPreencher = {};
    for (const [campo, chave] of [["endereco", "endereco"], ["autor", "autor"], ["inscricao", "inscricao"], ["proprietario", "proprietario"]])
      if (vazios[campo] && valor(chave)) paraPreencher[campo] = valor(chave);
    if (processo?.numero && processo.destino && Object.keys(paraPreencher).length) {
      const nomes = { endereco: "local", autor: "profissional", inscricao: "inscrição", proprietario: "requerente" };
      const preencher = api.button(
        "Preencher o processo " + processo.numero,
        "Gravar na planilha do Acompanhamento só os campos vazios deste processo: " + Object.keys(paraPreencher).map((k) => nomes[k]).join(", "),
        async () => {
          preencher.disabled = true;
          const r = await pedir("preencherProcesso", { destino: processo.destino, dados: paraPreencher });
          if (r.ok) {
            const feitos = r.dados?.preenchidos || [];
            api.message(r.aviso || "Processo " + processo.numero + " · preenchido: " + feitos.join(", ") + ".");
            if (r.aviso) avisar(r.aviso);
          } else {
            preencher.disabled = false;
            avisar(r.mensagem);
          }
        },
      );
      acoes.append(preencher);
    }
    acoes.append(api.button("Conferir com a zona…", "Comparar os afastamentos e os índices com os parâmetros da zona do imóvel", conferirZona));
    el.corpo.append(acoes);
  }
  async function lerCarimbo() {
    const tarefa = abrirPainel(
      "carimbo",
      "Ler carimbo e quadro de áreas",
      "O aplicativo lê os textos por regras e a IA completa o que faltar. O que a IA informa só vale se estiver escrito na prancha.",
    );
    if (!tarefa) return;
    const textos = [];
    for (const e of api.docs.main.data.entidades || []) {
      if (e.tipo !== "texto" || !limpo(e.texto)) continue;
      const p = pontoDoTexto(e);
      if (!p) continue;
      textos.push({ id: e.id, layout: e.layout || "Model", texto: String(e.texto).slice(0, 2000), x: p[0], y: p[1], altura: finito(e.alturaTexto) ? e.alturaTexto : 0 });
      if (textos.length >= 8000) break;
    }
    if (!textos.length) {
      avisar("O desenho não tem textos para a leitura do carimbo.");
      return;
    }
    andamento("Lendo o carimbo e o quadro de áreas…", null);
    const r = await pedir("carimbo", { textos, ia: true }, (parcial) => {
      if (tarefa !== st.tarefa) return;
      mostrarCarimbo(parcial, true);
      andamento("Completando com a IA…", null);
    });
    if (tarefa !== st.tarefa) return;
    fimDoAndamento();
    if (r.ok) {
      mostrarCarimbo(r.dados || {}, false);
      respondidoPor(r.ia);
      avisar(r.aviso);
      api.message("Carimbo lido · " + (r.dados?.campos?.length || 0) + " dado(s) e " + (r.dados?.areas?.length || 0) + " área(s) declarada(s).");
    } else {
      // A leitura por regras (parcial) já está na tela e continua valendo; sem ela, só o aviso.
      if (st.carimbo && el.corpo.childElementCount) mostrarCarimbo(st.carimbo, false);
      avisar(falhaDaIa(r));
    }
  }

  // ---------- 4. Conferir com a zona do imóvel ----------

  /** A citação do parâmetro no apontamento: valor, zona e o dispositivo da lei (quando a fonte o traz). */
  function citar(zona, parametro) {
    if (!zona || !parametro) return "";
    const valor = finito(parametro.valor) ? api.fmt(parametro.valor) + (parametro.unidade ? " " + parametro.unidade : "") : "sem valor";
    const fonte = parametro.dispositivo || zona.fonte || "";
    return "Parâmetro da zona " + zona.zona + ": " + parametro.rotulo.toLowerCase() + " " + valor + (fonte ? " (" + fonte + ")" : "") + ".";
  }
  const ORIGENS = {
    confirmado: "Valores confirmados por você",
    "anexo-vi": "Tabela do kit",
    ia: "Extraídos pela IA: confira cada valor com a lei",
    nenhuma: "Sem tabela para esta zona: preencha os valores ou peça a extração pela IA",
  };
  async function conferirZona(zonaEscolhida) {
    const tarefa = abrirPainel(
      "zona",
      "Conferir com a zona do imóvel",
      "Medições do desenho e prévia com parâmetros já conhecidos. Confira os valores antes de confirmar e guardar.",
    );
    if (!tarefa) return;
    andamento("Buscando a zona do imóvel…", null);
    const pedidoDaZona = typeof zonaEscolhida === "string" && zonaEscolhida.trim() ? { zona: zonaEscolhida.trim() } : {};
    const inscricao = st.carimbo?.campos?.find((c) => c.chave === "inscricao")?.valor;
    const r = await pedir("zona", { ...pedidoDaZona, ...(inscricao ? { inscricao } : {}) });
    if (tarefa !== st.tarefa) return;
    fimDoAndamento();
    if (!r.ok) {
      avisar(r.mensagem);
      return;
    }
    const dados = r.dados || {};
    st.zona = { dados, indice: 0, parametros: dados.zonas?.[0]?.parametros || null, abertura: false, achados: null };
    mostrarZona();
  }
  function mostrarZona() {
    const z = st.zona,
      dados = z.dados,
      zonas = dados.zonas || [];
    const extraindo = () => [...pendentes.values()].some(p => p.acao === "zonaExtrair");
    function cancelarExtracao() {
      if (!extraindo()) return;
      st.tarefa++;
      cancelarPendentes("zonaExtrair");
      fimDoAndamento();
    }
    el.corpo.replaceChildren();
    for (const aviso of dados.avisos || []) el.corpo.append(api.make("p", aviso, "review"));
    // A consulta não grava parâmetros. Valores extraídos pela IA ficam fora da comparação até a confirmação.
    const previa = api.make("div");
    if (!z.achados && garantirReconhecimento()) {
      const p = z.parametros;
      if (["confirmado", "anexo-vi"].includes(p?.origem)) {
        listar(previa, compararComZona({ ...p, abertura: z.abertura }), "Prévia com os parâmetros de " + p.zona);
      } else {
        listar(previa, [...indicesReconhecidos(null), ...recuosReconhecidos(null)], "Medições do desenho");
      }
      el.corpo.append(previa);
    } else if (!z.achados && avisoCobertura()) el.corpo.append(api.make("p", avisoCobertura(), "review"));
    el.corpo.append(
      api.make(
        "p",
        dados.lote ? "Lote " + (dados.lote.identificacao || "") + " · " + dados.lote.origem + "." : "Nenhum lote escolhido em Imóveis (Visualizador QGIS) nem inscrição lida no carimbo: escolha a zona.",
        dados.lote ? "" : "hint",
      ),
    );

    // A zona: as do lote (com a parte de cada uma) e, para trocar, as da tabela do kit; sem tabela, um campo livre.
    const campo = api.make("label", null, "field");
    campo.append(api.make("span", "Zona"));
    const conhecidas = dados.zonasConhecidas || [];
    if (zonas.length || conhecidas.length) {
      const escolha = document.createElement("select");
      zonas.forEach((x, i) => escolha.add(new Option(x.zona + (zonas.length > 1 ? " (" + fmt(x.parte * 100, 0) + "% do lote)" : ""), "lote:" + i)));
      for (const sigla of conhecidas) if (!zonas.some((x) => x.zona === sigla)) escolha.add(new Option(sigla, "outra:" + sigla));
      if (!zonas.length) {
        escolha.add(new Option("Escolha a zona…", ""), 0);
        escolha.value = "";
      } else escolha.value = "lote:" + z.indice;
      escolha.onchange = () => {
        const [tipo, valor] = [escolha.value.slice(0, escolha.value.indexOf(":")), escolha.value.slice(escolha.value.indexOf(":") + 1)];
        if (tipo === "lote") {
          cancelarExtracao();
          avisar("");
          respondidoPor("");
          Object.assign(z, { indice: Number(valor), parametros: zonas[Number(valor)].parametros, achados: null });
          mostrarZona();
        } else if (tipo === "outra") conferirZona(valor);
      };
      campo.append(escolha);
      el.corpo.append(campo);
    } else {
      const livre = api.make("input");
      livre.maxLength = 40;
      livre.placeholder = "Sigla da zona (por exemplo, ZRC-1)";
      livre.value = z.parametros?.zona || "";
      campo.append(livre);
      const usar = api.make("div", null, "actions");
      usar.append(api.button("Usar esta zona", "Buscar os parâmetros guardados para a zona informada", () => livre.value.trim() && conferirZona(livre.value)));
      el.corpo.append(campo, usar);
    }
    if (!z.parametros) return;

    // Alterar os valores invalida a prévia. A gravação segue exclusiva do botão de confirmação.
    const p = z.parametros,
      caixa = api.make("form");
    caixa.oninput = () => {
      cancelarExtracao();
      previa.hidden = true;
      if (z.achados) {
        z.achados = null;
        while (caixa.nextSibling) caixa.nextSibling.remove();
      }
    };
    caixa.append(api.make("h3", "Parâmetros da zona " + p.zona + (p.nome ? " · " + p.nome : "")));
    caixa.append(api.make("p", (ORIGENS[p.origem] || "") + (p.confirmadoEm ? " em " + p.confirmadoEm : "") + (p.fonte ? ". Fonte: " + p.fonte : "") + ".", p.origem === "ia" || p.origem === "nenhuma" ? "review" : "hint"));
    const entradas = new Map();
    let abertura = null;
    for (const item of p.itens || []) {
      const linha = api.make("label", null, "iaConfParam");
      const entrada = api.make("input");
      entrada.type = "number";
      entrada.step = "any";
      entrada.min = "0";
      if (finito(item.maximo)) entrada.max = String(item.maximo);
      entrada.value = finito(item.valor) ? String(item.valor) : "";
      entrada.setAttribute("aria-label", item.rotulo);
      entradas.set(item.chave, entrada);
      linha.append(api.make("span", item.rotulo), entrada, api.make("span", item.unidade || "", "hint"));
      const nota = [item.texto ? "Na lei: " + item.texto : "", item.dispositivo, item.observacao].filter(Boolean).join(" · ");
      if (nota) linha.append(api.make("small", nota));
      caixa.append(linha);
      if (item.condicao === "abertura") {
        const marca = api.make("label");
        abertura = api.make("input");
        abertura.type = "checkbox";
        abertura.checked = z.abertura;
        marca.append(abertura, " Há abertura na face lateral (o afastamento lateral só é exigido com abertura)");
        caixa.append(marca);
      }
    }
    const acoes = api.make("div", null, "actions"),
      confirmar = api.make("button", "Confirmar e conferir", "primary");
    confirmar.type = "submit";
    confirmar.title = "Guardar estes valores para a zona e comparar com o desenho";
    acoes.append(confirmar);
    if (p.origem === "nenhuma" || p.origem === "ia")
      acoes.append(
        api.button("Extrair da legislação com a IA", "Enviar à IA os trechos das leis anexadas em Legislação que citam a zona e trazer os valores para esta caixa", async () => {
          if (extraindo()) return;
          const tarefa = ++st.tarefa;
          andamento("Consultando a IA (parâmetros da zona " + p.zona + ")…", null);
          const r = await pedir("zonaExtrair", { zona: p.zona });
          if (tarefa !== st.tarefa) return;
          fimDoAndamento();
          if (r.ok && r.dados?.parametros) {
            Object.assign(z, { parametros: r.dados.parametros, achados: null });
            respondidoPor(r.ia);
            avisar("Confira cada valor com o texto da lei antes de confirmar.");
            mostrarZona();
          } else avisar(r.ok ? "A IA não devolveu valores." : falhaDaIa(r));
        }),
      );
    caixa.append(acoes);
    caixa.onsubmit = (ev) => {
      ev.preventDefault();
      cancelarExtracao();
      const itens = (p.itens || []).map((item) => {
        const n = entradas.get(item.chave).valueAsNumber;
        return { ...item, valor: Number.isFinite(n) && n >= 0 ? n : null };
      });
      z.abertura = !!abertura?.checked;
      // A resposta da última gravação pode ter atualizado a revisão depois de esta caixa ser desenhada.
      z.parametros = { ...z.parametros, itens };
      const enviados = z.parametros;
      // Os valores conferidos ficam guardados para a zona; a comparação não espera a gravação.
      const destino = zonas[z.indice];
      pedir("zonaConfirmar", { zona: p.zona, revisao: z.parametros.revisao || "", nome: p.nome, fonte: p.fonte, itens: itens.map(({ chave, valor, texto, dispositivo, observacao, condicao }) => ({ chave, valor, texto, dispositivo, observacao, condicao })) }).then((r) => {
        if (st.zona !== z) return;
        if (r.ok && r.dados?.parametros?.zona === p.zona && destino) destino.parametros = r.dados.parametros;
        if (z.parametros !== enviados) return;
        if (r.ok && r.dados?.parametros) {
          z.parametros = { ...r.dados.parametros, itens: r.dados.parametros.itens };
          api.message("Parâmetros da zona " + p.zona + " guardados para as próximas conferências.");
        } else if (!r.ok && !r.cancelada) avisar("Os parâmetros não puderam ser guardados: " + r.mensagem + " A comparação abaixo usa os valores da caixa.");
      });
      z.achados = compararComZona({ ...z.parametros, abertura: z.abertura });
      mostrarZona();
      api.message("Zona " + p.zona + " · " + contagem(z.achados));
    };
    el.corpo.append(caixa);

    if (z.achados) {
      listar(el.corpo, z.achados, "Desenho × zona " + p.zona);
      if ((dados.regras || []).length) {
        const regras = api.make("details");
        regras.append(api.make("summary", "Regras gerais da lei (" + dados.regras.length + ")"));
        for (const regra of dados.regras) regras.append(api.make("p", regra.texto + (regra.dispositivo ? " (" + regra.dispositivo + ")" : "")));
        el.corpo.append(regras);
      }
    }
    api.draw();
  }
  /** Compara o desenho com os parâmetros confirmados: índices e afastamentos pelas conferências do CAD; área e testada do lote por
      cálculo direto; gabarito e altura ficam para o analista conferir nos cortes (a planta não os mede). */
  function compararComZona(zona) {
    const G = geo(),
      achados = [],
      parametro = (chave) => zona.itens.find((p) => p.chave === chave),
      m = metros(api.docs.main.data);
    if (!garantirReconhecimento()) {
      achados.push({
        status: "review",
        conferencia: "Zona do imóvel",
        title: avisoCobertura() ? "Cobertura parcial do desenho" : "Lote não reconhecido no desenho",
        detail: avisoCobertura() || "Use IA › Reconhecer lote, divisas e construção (ou marque o contorno do lote) e confirme de novo para comparar com a zona.",
        ids: [],
      });
      return achados;
    }
    const terreno = lote();
    achados.push(...indicesReconhecidos(zona), ...recuosReconhecidos(zona));

    // O mínimo de área e de testada vale para parcelamento: abaixo dele, o apontamento pede confirmação em vez de divergência.
    const doParcelamento = (r, p) => ({
      ...r,
      conferencia: "Zona do imóvel",
      status: r.status === "alert" ? "review" : r.status,
      detail: r.detail + " " + citar(zona, p) + (r.status === "alert" ? " O mínimo é exigido no parcelamento do solo: confirme se ele se aplica a este lote." : ""),
    });
    const areaMinima = parametro("lote_min"),
      testadaMinima = parametro("testada_min");
    let area = null;
    try {
      area = G.area(terreno);
    } catch {
      area = null;
    }
    if (finito(areaMinima?.valor) && m && area)
      achados.push(doParcelamento(G.compare("Área do lote × mínimo da zona " + zona.zona, area * m * m, areaMinima.valor, 0.02, "m²", [terreno], "min"), areaMinima));
    const frentes = st.divisas.filter((l) => l.papel === "frente");
    if (finito(testadaMinima?.valor) && m && frentes.length)
      achados.push(
        doParcelamento(
          G.compare("Testada × mínimo da zona " + zona.zona, frentes.reduce((s, l) => s + G.dist(l.a, l.b), 0) * m, testadaMinima.valor, 0.005, "m", [terreno], "min", {
            segments: frentes.map((l) => [l.a, l.b]),
          }),
          testadaMinima,
        ),
      );
    if (!m && (finito(areaMinima?.valor) || finito(testadaMinima?.valor)))
      achados.push({
        status: "review",
        conferencia: "Zona do imóvel",
        title: "Unidade do desenho a confirmar",
        detail: "O desenho não informa quantos metros vale uma unidade; a área e a testada do lote não foram comparadas.",
        ids: [terreno.id],
      });

    for (const [chave, complemento] of [
      ["gabarito", "Confira o número de pavimentos nos cortes e nas fachadas."],
      ["altura_max", "Confira a altura da edificação nos cortes e nas fachadas."],
    ]) {
      const p = parametro(chave);
      if (!finito(p?.valor)) continue;
      achados.push({
        status: "review",
        conferencia: "Zona do imóvel",
        title: p.rotulo + ": " + api.fmt(p.valor) + (p.unidade ? " " + p.unidade : ""),
        detail: complemento + " A planta não permite medir. " + citar(zona, p) + (p.observacao ? " " + p.observacao : ""),
        ids: [],
      });
    }
    return achados;
  }

  // ---------- ligação com a página ----------

  /** A página chama uma vez, ao carregar, com o que empresta a este módulo (veja o comentário no topo). */
  function iniciar(daPagina) {
    if (api || !daPagina) return publico;
    api = daPagina;
    try {
      montar();
      window.chrome?.webview?.addEventListener("message", (e) => {
        try {
          receber(e.data);
        } catch (erro) {
          fimDoAndamento();
          api.message("Falha na conferência automática · " + erro.message);
        }
      });
      window.addEventListener("unhandledrejection", (e) => {
        if (!(e.reason instanceof Error) || !String(e.reason.stack || "").includes("cad-ia-conferencia")) return;
        fimDoAndamento();
        api.message("Falha na conferência automática · " + e.reason.message);
      });
    } catch (erro) {
      api = null;
      daPagina.message?.("Não foi possível carregar a conferência automática · " + erro.message);
    }
    return publico;
  }

  const publico = {
    iniciar,
    comando,
    pintar,
    classes,
    selecao,
    avisoCobertura,
    // Funções puras, expostas para teste (node): não dependem da página, só de CadChecks.geo.
    contornos,
    reconhecerPorRegras,
    escalasDaPrancha,
    areasDaPrancha,
    agrupar,
    areaDeclaradaNoTexto,
    numeroPt,
  };
  if (typeof window !== "undefined") window.CadIaConferencia = publico;
  if (typeof module !== "undefined" && module.exports) module.exports = publico;
})();
