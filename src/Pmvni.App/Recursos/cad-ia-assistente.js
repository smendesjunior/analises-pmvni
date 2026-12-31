/* Assistente de IA do CAD (2026-12-11). Quatro funções, todas a pedido do analista:
   5. enviar um apontamento ao relatório ou ao despacho (a IA redige; o analista revê numa caixa antes de confirmar);
   6. perguntar ao desenho (resposta curta, com as entidades usadas clicáveis);
   7. resumo das alterações entre revisões (depois da comparação de revisões);
   8. comando por frase (a IA devolve um plano; o desenho só muda depois de "Aplicar").

   A página (cad.html) empresta o estado e as funções em CadAssistente.ligar(api) e chama CadAssistente.pintar() no fim de cada
   pintura e CadAssistente.acoes(caixa, apontamento) em cada apontamento. O resto é daqui: painel, diálogo e as mensagens
   "assistente.*" trocadas com o app (MainWindow.CadIaAssistente.cs). Os comandos da faixa chegam como {tipo:"comando", id:"ia.…"}.

   Edição (função 8): criar, mover e editar texto usam as operações que o app já tem. Excluir, copiar e girar são do módulo de
   edição (cad-edicao.js / Cad\EdicaoCad.cs): o app as chama num ponto só (PlanoCad.Aplicar em Cad\PlanoCad.cs, a pedido de MainWindow.CadIaAssistente.cs). */
(() => {
  "use strict";
  const finito = (x) => typeof x === "number" && Number.isFinite(x);
  const ponto2 = (p) => Array.isArray(p) && finito(p[0]) && finito(p[1]);
  const fmt = (n, casas = 2) => Number(n).toLocaleString("pt-BR", { maximumFractionDigits: casas });
  const cortar = (s, n) => {
    s = String(s ?? "")
      .replace(/\s+/g, " ")
      .trim();
    return s.length > n ? s.slice(0, n - 1) + "…" : s;
  };
  const minuscula = (s) => (s ? s.charAt(0).toLowerCase() + s.slice(1) : "");
  const semPonto = (s) => String(s ?? "").replace(/[.\s]+$/, "");

  // ---------- 5. texto-modelo do apontamento (sem IA: é o texto que fica quando ela não está disponível) ----------

  /** Os dados do apontamento que vão à IA e ao texto-modelo: só o que a conferência calculou. */
  function dadosDoApontamento(r, conferencia) {
    const detalhe = String(r?.detail ?? "");
    const o = {
      conferencia: r?.conferencia || conferencia || "Conferência do desenho",
      titulo: cortar(r?.title || "Apontamento", 160),
      situacao: ["ok", "alert", "review"].includes(r?.status) ? r.status : "review",
      detalhe: cortar(detalhe, 1200),
      modo: /Mínimo /.test(detalhe) ? "min" : /Máximo /.test(detalhe) ? "max" : "igual",
    };
    for (const [de, para] of [
      ["actual", "medido"],
      ["expected", "referencia"],
      ["difference", "diferenca"],
      ["tolerance", "tolerancia"],
    ])
      if (finito(r?.[de])) o[para] = r[de];
    if (r?.unit) o.unidade = String(r.unit);
    return o;
  }

  /** Título, verificação técnica e exigência em texto formal curto, só com os valores do apontamento. */
  function textoModelo(ap, desenho, layout) {
    const un = ap.unidade ? " " + ap.unidade : "";
    const v = (n) => fmt(n, 4) + un;
    const onde = "no desenho " + (desenho || "aberto") + (layout ? ", layout " + layout : "");
    const assunto = semPonto(minuscula(ap.titulo));
    const rotulo = ap.modo === "min" ? "mínimo exigido" : ap.modo === "max" ? "máximo admitido" : "valor de referência";
    let verificacao, exigencia;
    if (finito(ap.medido) && finito(ap.referencia)) {
      verificacao =
        `Conferência «${ap.conferencia}» ${onde}: ${assunto}. Valor medido: ${v(ap.medido)}; ${rotulo}: ${v(ap.referencia)}` +
        (finito(ap.diferenca) ? `; diferença: ${v(ap.diferenca)}` : "") +
        (finito(ap.tolerancia) ? `; tolerância: ${v(ap.tolerancia)}` : "") +
        ".";
      if (ap.situacao === "ok") exigencia = `Sem exigência: o valor medido atende ao ${rotulo}.`;
      else if (ap.situacao === "review") {
        verificacao += " Aplicabilidade da referência a confirmar.";
        exigencia = `Esclarecer ou comprovar a aplicabilidade do valor de referência de ${v(ap.referencia)} a ${assunto}. A medida no desenho é de ${v(ap.medido)}.`;
      }
      else if (ap.modo === "min" || ap.modo === "max")
        exigencia = `Adequar o projeto ao ${rotulo} de ${v(ap.referencia)}, referente a ${assunto}: o valor medido no desenho é de ${v(ap.medido)}.`;
      else
        exigencia = `Compatibilizar o valor declarado (${v(ap.referencia)}) com o medido no desenho (${v(ap.medido)}), referente a ${assunto}, corrigindo a representação gráfica ou a informação declarada.`;
    } else {
      verificacao = `Conferência «${ap.conferencia}» ${onde}: ${assunto}.` + (ap.detalhe ? " " + ap.detalhe : "");
      exigencia =
        ap.situacao === "alert"
          ? `Corrigir no desenho a ocorrência apontada (${assunto}) e reapresentar a prancha.`
          : ap.situacao === "ok"
            ? "Sem exigência: a conferência não apontou divergência."
            : `Esclarecer ou comprovar no desenho a informação apontada (${assunto}).`;
    }
    return { titulo: cortar(ap.titulo, 120), verificacao, exigencia };
  }

  // ---------- 7. resumo das alterações entre revisões (a parte determinística: classifica, agrupa por região e numera) ----------

  const NOMES = {
    linha: ["linha", "linhas", "f"],
    polilinha: ["polilinha", "polilinhas", "f"],
    texto: ["texto", "textos", "m"],
    cota: ["cota", "cotas", "f"],
    arco: ["arco", "arcos", "m"],
    circulo: ["círculo", "círculos", "m"],
    elipse: ["elipse", "elipses", "f"],
    spline: ["spline", "splines", "f"],
    hachura: ["hachura", "hachuras", "f"],
    viewport: ["janela de layout", "janelas de layout", "f"],
    ponto: ["ponto", "pontos", "m"],
    guia: ["linha de chamada", "linhas de chamada", "f"],
    face: ["face", "faces", "f"],
    solido: ["sólido", "sólidos", "m"],
  };
  const nomeTipo = (tipo, q) => (NOMES[tipo] || ["entidade", "entidades", "f"])[q === 1 ? 0 : 1];
  const flexao = (radical, tipo, q) => radical + ((NOMES[tipo]?.[2] ?? "f") === "f" ? "a" : "o") + (q === 1 ? "" : "s");
  const ZONAS = [
    ["canto inferior esquerdo", "parte inferior", "canto inferior direito"],
    ["lado esquerdo", "centro", "lado direito"],
    ["canto superior esquerdo", "parte superior", "canto superior direito"],
  ];
  const pontosDe = (e) => (e?.pontos || []).filter(ponto2);
  function caixaDe(e) {
    let b = null;
    for (const p of pontosDe(e))
      b = b ? [Math.min(b[0], p[0]), Math.min(b[1], p[1]), Math.max(b[2], p[0]), Math.max(b[3], p[1])] : [p[0], p[1], p[0], p[1]];
    return b;
  }
  function caixasPorLayout(entidades) {
    const m = new Map();
    for (const e of entidades || []) {
      const b = caixaDe(e);
      if (!b) continue;
      const l = e.layout || "Model",
        a = m.get(l);
      m.set(l, a ? [Math.min(a[0], b[0]), Math.min(a[1], b[1]), Math.max(a[2], b[2]), Math.max(a[3], b[3])] : b);
    }
    return m;
  }
  function regiaoDe(e, caixas, janelas) {
    const l = e.layout || "Model",
      nome = /^model$/i.test(l) ? "Modelo" : "Layout " + l,
      b = caixaDe(e),
      area = caixas.get(l);
    if (!b || !area) return nome;
    const c = [(b[0] + b[2]) / 2, (b[1] + b[3]) / 2];
    // Em folha de layout, a vista é a janela que contém a entidade (a própria janela conta).
    const vistas = janelas.get(l) || [];
    for (let i = 0; i < vistas.length; i++) {
      const j = vistas[i].caixa;
      if (c[0] >= j[0] && c[0] <= j[2] && c[1] >= j[1] && c[1] <= j[3])
        return `${nome} · vista ${i + 1}` + (vistas[i].escala > 0 ? ` (1:${fmt(vistas[i].escala, 0)})` : "");
    }
    const w = area[2] - area[0],
      h = area[3] - area[1];
    if (!(w > 0) || !(h > 0)) return nome;
    const col = Math.max(0, Math.min(2, Math.floor((3 * (c[0] - area[0])) / w))),
      lin = Math.max(0, Math.min(2, Math.floor((3 * (c[1] - area[1])) / h)));
    return nome + " · " + ZONAS[lin][col];
  }
  /** O que mudou numa entidade modificada: [tipo da alteração, descrição com os valores de antes e de depois]. */
  function classificar(antes, depois, medida) {
    const nome = nomeTipo(depois.tipo, 1);
    if (depois.tipo === "cota" && finito(antes.medida) && finito(depois.medida) && Math.abs(antes.medida - depois.medida) > 1e-9)
      return ["cota", `cota alterada de ${medida(antes.medida)} para ${medida(depois.medida)}`];
    if ((antes.texto ?? "") !== (depois.texto ?? ""))
      return [
        "texto",
        (depois.tipo === "texto" ? "texto alterado" : nome + " com texto alterado") +
          ` de «${cortar(antes.texto, 60)}» para «${cortar(depois.texto, 60)}»`,
      ];
    const a = pontosDe(antes),
      d = pontosDe(depois);
    if (a.length && a.length === d.length) {
      const dx = d[0][0] - a[0][0],
        dy = d[0][1] - a[0][1],
        dist = Math.hypot(dx, dy),
        folga = 1e-7 * Math.max(1, dist);
      if (dist > 0 && a.every((p, i) => Math.abs(d[i][0] - p[0] - dx) <= folga && Math.abs(d[i][1] - p[1] - dy) <= folga)) {
        const sentido =
          Math.abs(dy) <= 1e-6 * dist
            ? dx > 0
              ? "para a direita"
              : "para a esquerda"
            : Math.abs(dx) <= 1e-6 * dist
              ? dy > 0
                ? "para cima"
                : "para baixo"
              : `(${medida(Math.abs(dx))} na horizontal e ${medida(Math.abs(dy))} na vertical)`;
        return ["deslocada", `${nome} ${flexao("deslocad", depois.tipo, 1)} ${medida(dist)} ${sentido}`];
      }
    }
    if (antes.camada !== depois.camada)
      return ["camada", `${nome} ${flexao("movid", depois.tipo, 1)} da camada ${antes.camada} para a camada ${depois.camada}`];
    if (antes.cor !== depois.cor)
      return ["cor", `${nome} com cor efetiva alterada de ${antes.cor ?? "desconhecida"} para ${depois.cor ?? "desconhecida"}`];
    return ["modificada", null];
  }
  function descreverAgregado(it) {
    const q = it.quantidade,
      nome = nomeTipo(it.tipo, q);
    if (it.kind === "texto") return `${q} ${nome} com texto alterado`;
    if (it.kind === "cota") return `${q} ${nome} com medida alterada`;
    if (it.kind === "camada") return `${q} ${nome} com camada alterada`;
    if (it.kind === "cor") return `${q} ${nome} com cor efetiva alterada`;
    const radical = { acrescentada: "acrescentad", removida: "removid", deslocada: "deslocad" }[it.kind] || "modificad";
    return `${q} ${nome} ${flexao(radical, it.tipo, q)}`;
  }
  /** Dos resultados da comparação de revisões (CadChecks "revisoes") a um resumo por região/vista, com itens numerados e clicáveis. */
  function resumoDasRevisoes(achados, atual, referencia) {
    const novos = new Map((atual?.entidades || []).map((e) => [e.id, e])),
      antigos = new Map((referencia?.entidades || []).map((e) => [e.id, e]));
    const caixasAtuais = caixasPorLayout(atual?.entidades),
      caixasAntigas = caixasPorLayout(referencia?.entidades);
    const janelas = new Map(),
      semJanelas = new Map();
    for (const e of atual?.entidades || []) {
      const b = e.tipo === "viewport" ? caixaDe(e) : null;
      if (!b) continue;
      if (!janelas.has(e.layout)) janelas.set(e.layout, []);
      janelas.get(e.layout).push({ caixa: b, escala: e.escalaViewport });
    }
    const metros = Number(atual?.metrosPorUnidade) > 0 ? Number(atual.metrosPorUnidade) : null;
    const medida = (n) => fmt(metros ? n * metros : n, 3) + (metros ? " m" : " un.");
    const grupos = new Map();
    let total = 0;
    for (const a of achados || []) {
      if (a?.status !== "alert") continue;
      const titulo = String(a.title || "");
      let kind = /acrescentada/i.test(titulo) ? "acrescentada" : /removida/i.test(titulo) ? "removida" : /modificada/i.test(titulo) ? "modificada" : null;
      const novo = novos.get(a.ids?.[0]),
        velho = antigos.get(a.revisionIds?.[0]),
        ref = novo || velho;
      if (!kind || !ref) continue;
      let detalhe = null;
      if (kind === "modificada" && novo && velho) [kind, detalhe] = classificar(velho, novo, medida);
      total++;
      const nome = regiaoDe(ref, novo ? caixasAtuais : caixasAntigas, novo ? janelas : semJanelas);
      if (!grupos.has(nome)) grupos.set(nome, { regiao: nome, quantidade: 0, especificos: [], agregados: new Map() });
      const g = grupos.get(nome);
      g.quantidade++;
      if (detalhe && g.especificos.length < 6)
        g.especificos.push({ descricao: detalhe, quantidade: 1, ids: a.ids || [], revisionIds: a.revisionIds || [] });
      else {
        const chave = kind + "|" + ref.tipo;
        let it = g.agregados.get(chave);
        if (!it) g.agregados.set(chave, (it = { kind, tipo: ref.tipo, quantidade: 0, ids: [], revisionIds: [] }));
        it.quantidade++;
        if (it.ids.length + it.revisionIds.length < 300) {
          it.ids.push(...(a.ids || []));
          it.revisionIds.push(...(a.revisionIds || []));
        }
      }
    }
    const ordenados = [...grupos.values()].sort((a, b) => b.quantidade - a.quantidade),
      lista = ordenados.slice(0, 30),
      fora = ordenados.slice(30).reduce((s, g) => s + g.quantidade, 0);
    let n = 0;
    const mapa = new Map();
    for (const g of lista) {
      g.itens = [
        ...g.especificos,
        ...[...g.agregados.values()].map((it) => ({ descricao: descreverAgregado(it), quantidade: it.quantidade, ids: it.ids, revisionIds: it.revisionIds })),
      ];
      delete g.especificos;
      delete g.agregados;
      for (const it of g.itens) {
        it.n = ++n;
        mapa.set(n, it);
      }
    }
    const nomeAtual = atual?.nome || "desenho atual",
      nomeRef = referencia?.nome || "revisão de referência";
    const ressalvas = [...new Set((achados || []).map(a => a.status === "review" ? a.title + ". " + a.detail : a.note).filter(Boolean))].join(" ");
    const texto =
      (total
        ? `Comparação de ${nomeAtual} com a revisão de referência ${nomeRef}: ${total} ${total === 1 ? "alteração" : "alterações"}.`
        : ressalvas ? "Comparação inconclusiva." : `Comparação de ${nomeAtual} com a revisão de referência ${nomeRef}: nenhuma alteração encontrada.`) +
      (ressalvas ? "\n" + ressalvas : "") +
      lista.map((g) => `\n${g.regiao}: ${g.itens.map((i) => i.descricao).join("; ")}.`).join("") +
      (fora ? `\nOutras regiões: mais ${fora} ${fora === 1 ? "alteração" : "alterações"}.` : "");
    return { total, atual: nomeAtual, referencia: nomeRef, grupos: lista, mapa, texto, fora, ressalvas };
  }

  // ---------- 8. pré-visualização do plano (formas tracejadas; nada muda no desenho) ----------

  function linhaDeCota(a, b, pos, alinhada) {
    const dx = b[0] - a[0],
      dy = b[1] - a[1],
      d = Math.hypot(dx, dy);
    if (!d) return [a, b];
    if (alinhada) {
      const nx = -dy / d,
        ny = dx / d,
        h = (pos[0] - a[0]) * nx + (pos[1] - a[1]) * ny;
      return [a, [a[0] + h * nx, a[1] + h * ny], [b[0] + h * nx, b[1] + h * ny], b];
    }
    const xs = [Math.min(a[0], b[0]), Math.max(a[0], b[0])],
      ys = [Math.min(a[1], b[1]), Math.max(a[1], b[1])];
    const ox = Math.max(xs[0] - pos[0], pos[0] - xs[1]),
      oy = Math.max(ys[0] - pos[1], pos[1] - ys[1]);
    const horizontal = dy === 0 || (dx !== 0 && oy >= ox);
    return horizontal ? [a, [a[0], pos[1]], [b[0], pos[1]], b] : [a, [pos[0], a[1]], [pos[0], b[1]], b];
  }
  /** As formas a desenhar para cada operação do plano: {estilo:"novo"|"apagar", pontos, fechar, rotulo, altura, rotacao}. */
  function formasDoPlano(operacoes, porId) {
    const formas = [];
    const deslocar = (ps, dx, dy) => ps.map((p) => [p[0] + dx, p[1] + dy]);
    const rodar = (ps, c, graus) => {
      const a = (graus * Math.PI) / 180,
        co = Math.cos(a),
        si = Math.sin(a);
      return ps.map((p) => [c[0] + (p[0] - c[0]) * co - (p[1] - c[1]) * si, c[1] + (p[0] - c[0]) * si + (p[1] - c[1]) * co]);
    };
    const partes = (e) =>
      e.aneis?.length ? e.aneis.map((a) => ({ pontos: a.filter(ponto2), fechar: true })) : [{ pontos: pontosDe(e), fechar: !!e.fechada }];
    const rotulo = (e) => (e.tipo === "texto" ? e.texto || "" : undefined);
    for (const op of operacoes || []) {
      const es = (op.ids || (op.id ? [op.id] : [])).map((id) => porId.get(id)).filter(Boolean);
      if (op.op === "linha" || op.op === "polilinha") formas.push({ estilo: "novo", pontos: op.pontos, fechar: !!op.fechada });
      else if (op.op === "cota")
        formas.push({ estilo: "novo", pontos: linhaDeCota(op.pontos[0], op.pontos[1], op.pontos[2], op.tipo !== "linear"), fechar: false });
      else if (op.op === "texto") formas.push({ estilo: "novo", pontos: [op.ponto], rotulo: op.texto, altura: op.altura });
      else if (op.op === "mover" || op.op === "copiar")
        for (const e of es)
          for (const g of partes(e))
            formas.push({ estilo: "novo", pontos: deslocar(g.pontos, op.dx, op.dy), fechar: g.fechar, rotulo: rotulo(e), altura: e.alturaTexto, rotacao: e.rotacao });
      else if (op.op === "girar")
        for (const e of es)
          for (const g of partes(e))
            formas.push({
              estilo: "novo",
              pontos: rodar(g.pontos, op.centro, op.angulo),
              fechar: g.fechar,
              rotulo: rotulo(e),
              altura: e.alturaTexto,
              rotacao: (e.rotacao || 0) + (op.angulo * Math.PI) / 180,
            });
      else if (op.op === "excluir")
        for (const e of es)
          for (const g of partes(e))
            formas.push({ estilo: "apagar", pontos: g.pontos, fechar: g.fechar, rotulo: rotulo(e), altura: e.alturaTexto, rotacao: e.rotacao });
      else if (op.op === "editarTexto")
        for (const e of es) {
          const p = ponto2(e.posicaoTexto) ? e.posicaoTexto : pontosDe(e)[0];
          if (p) formas.push({ estilo: "novo", pontos: [p], rotulo: op.texto, altura: e.alturaTexto, rotacao: e.rotacao });
        }
    }
    return formas.filter((f) => f.pontos.length && f.pontos.every(ponto2));
  }

  /** Inverte a luminosidade preservando o matiz: o fundo escuro do visor vira papel claro, com os traços escuros e o realce na mesma cor. */
  function clarear(dados) {
    for (let i = 0; i < dados.length; i += 4) {
      const r = dados[i],
        g = dados[i + 1],
        b = dados[i + 2];
      const delta = 255 - Math.max(r, g, b) - Math.min(r, g, b);
      dados[i] = r + delta;
      dados[i + 1] = g + delta;
      dados[i + 2] = b + delta;
    }
    return dados;
  }

  // ---------- a parte da página ----------

  let api = null,
    painel = null,
    dialogo = null,
    el = {},
    aba = "perguntar";
  let seq = 0,
    consulta = null, // {pedido, tipo}: uma consulta à IA por vez
    conversa = [], // [{pergunta, resposta}] para o histórico curto da função 6
    escopoDaConversa = null,
    atual = null, // o último apontamento com que o analista mexeu (os comandos da faixa agem nele)
    envio = null, // o diálogo de envio aberto: {destino, imagem, editado, sugestao, pedido}
    plano = null, // {operacoes, formas, layout, aplicando}
    aqui = null, // o ponto "aqui" do comando por frase
    layoutDoPonto = null,
    marcando = false,
    resumo = null; // {dados, texto, ia}

  const st = () => api.estado();
  const principal = () => {
    const s = st();
    if (!api.docs.main) return (api.message("Abra um desenho antes."), false);
    if (s.source !== "main") return (api.message("Volte ao desenho atual (Exibir › Ver revisão) para usar o assistente de IA."), false);
    return true;
  };
  function novoElemento(tag, attrs = {}, ...filhos) {
    const e = document.createElement(tag);
    for (const [k, v] of Object.entries(attrs)) {
      if (k === "text") e.textContent = v;
      else if (k === "class") e.className = v;
      else if (k in e && typeof v !== "string") e[k] = v;
      else e.setAttribute(k, v);
    }
    e.append(...filhos.filter((f) => f != null));
    return e;
  }
  const campo = (rotulo, controle) => novoElemento("label", { class: "field" }, novoElemento("span", { text: rotulo }), controle);

  function montar() {
    document.head.append(
      novoElemento("style", {
        text:
          "#iaAssist textarea,#iaEnviar textarea,#iaEnviar input[type=text]{width:100%}#iaAssist textarea,#iaEnviar textarea{resize:vertical}" +
          ".ia-abas{display:flex;gap:4px;flex-wrap:wrap;margin:6px 0 8px}.ia-chips{display:flex;gap:4px;flex-wrap:wrap;margin-top:6px}" +
          ".ia-chips button{padding:1px 7px;font-size:12px}.ia-texto{white-space:pre-wrap}.ia-quem{font-size:11px;color:var(--muted)}" +
          "#iaEstado,#iaEnvioEstado{color:var(--accent);display:flex;gap:8px;align-items:center;flex-wrap:wrap;min-height:22px}" +
          "#iaEstado button,#iaEnvioEstado button{padding:1px 8px}#iaEnviar{width:min(600px,94%)}" +
          ".ia-figura{display:block;max-width:100%;max-height:230px;margin-top:6px;border:1px solid var(--line);border-radius:5px}" +
          ".ia-marca{display:flex;gap:6px;align-items:center;margin:8px 0}.ia-marca input{width:auto}",
      }),
    );
    const abas = [
      ["perguntar", "Perguntar", "Perguntar ao desenho: áreas, quantidades, recuos e outras medidas"],
      ["comando", "Comando", "Dizer em uma frase o que desenhar ou alterar; o plano é mostrado antes de aplicar"],
      ["alteracoes", "Alterações", "Resumo do que mudou em relação à revisão de referência"],
    ];
    el.abas = novoElemento("div", { class: "ia-abas", role: "group", "aria-label": "Funções do assistente" });
    for (const [id, nome, dica] of abas) {
      const b = api.button(nome, dica, () => abrir(id));
      b.dataset.aba = id;
      el.abas.append(b);
    }

    // 6. Perguntar ao desenho
    el.pergunta = novoElemento("textarea", { rows: 2, maxLength: 600, placeholder: "Ex.: qual a área do térreo? Quantas vagas há?", "aria-label": "Pergunta ao desenho" });
    el.escopo = novoElemento("p", { class: "hint" });
    el.usarLayout = api.button("Usar layout inteiro", "Limpar a região vazia para consultar o layout inteiro", api.clearSelection);
    el.conversa = novoElemento("div");
    el.perguntar = novoElemento("button", { class: "primary", type: "submit", text: "Perguntar", title: "Enviar a pergunta e um resumo do desenho à IA" });
    el.limpar = api.button("Limpar conversa", "Apagar as perguntas e respostas deste painel", () => {
      if (consulta?.tipo === "perguntar") invalidarConsulta();
      conversa = [];
      el.conversa.replaceChildren();
    });
    const formPergunta = novoElemento("form", {}, el.pergunta, novoElemento("div", { class: "actions" }, el.perguntar, el.limpar));
    formPergunta.onsubmit = (e) => {
      e.preventDefault();
      perguntar();
    };
    el.pergunta.onkeydown = (e) => {
      if (e.key === "Enter" && !e.shiftKey) {
        e.preventDefault();
        perguntar();
      }
    };
    el.paginaPerguntar = novoElemento(
      "div",
      {},
      novoElemento("p", { class: "hint", text: "A IA responde só com as medidas calculadas pelo app e cita as entidades usadas." }),
      formPergunta,
      el.conversa,
    );

    // 8. Comando por frase
    el.frase = novoElemento("textarea", { rows: 2, maxLength: 600, placeholder: "Ex.: mova 2 m para a direita; desenhe um retângulo de 3 por 4 aqui", "aria-label": "Diga o que fazer" });
    el.planejar = novoElemento("button", { class: "primary", type: "submit", text: "Montar plano", title: "A IA monta o plano; nada muda no desenho antes de Aplicar" });
    el.marcar = api.button("Marcar “aqui”", "Clicar no desenho para indicar o ponto a que a frase se refere", alternarMarcacao);
    el.plano = novoElemento("div");
    const formFrase = novoElemento("form", {}, el.frase, novoElemento("div", { class: "actions" }, el.planejar, el.marcar));
    formFrase.onsubmit = (e) => {
      e.preventDefault();
      planejar();
    };
    el.frase.onkeydown = (e) => {
      if (e.key === "Enter" && !e.shiftKey) {
        e.preventDefault();
        planejar();
      }
    };
    el.paginaComando = novoElemento(
      "div",
      { hidden: true },
      novoElemento("p", { class: "hint", text: "Diga o que fazer. O plano aparece tracejado no desenho e só é aplicado depois de você confirmar." }),
      formFrase,
      el.plano,
    );

    // 7. Resumo das alterações entre revisões
    el.gerar = api.button("Resumir alterações", "Gerar o resumo do que mudou em relação à revisão de referência", () => resumir());
    el.gerar.className = "primary";
    el.resumo = novoElemento("div");
    el.paginaAlteracoes = novoElemento(
      "div",
      { hidden: true },
      novoElemento("p", { class: "hint", text: "Depois de comparar as revisões, a IA redige um resumo curto por região do desenho, com itens clicáveis." }),
      novoElemento("div", { class: "actions" }, el.gerar),
      el.resumo,
    );

    el.estadoTexto = novoElemento("span");
    el.cancelar = api.button("Cancelar", "Interromper a consulta à IA", cancelarConsulta);
    el.estado = novoElemento("p", { id: "iaEstado", role: "status", hidden: true }, el.estadoTexto, el.cancelar);
    painel = novoElemento(
      "section",
      { id: "iaAssist", hidden: true, "aria-label": "Assistente de IA" },
      novoElemento("h2", { text: "Assistente de IA" }),
      el.abas,
      el.escopo,
      el.usarLayout,
      el.paginaPerguntar,
      el.paginaComando,
      el.paginaAlteracoes,
      el.estado,
    );
    const antes = api.$("toolPanel");
    if (antes?.parentNode) antes.parentNode.insertBefore(painel, antes);
    else document.querySelector("aside")?.append(painel);

    // 5. Diálogo de revisão do texto antes de enviar
    el.envioTitulo = novoElemento("h2");
    el.envioDestino = novoElemento("p", { class: "hint" });
    el.titulo = novoElemento("input", { type: "text", maxLength: 160 });
    el.verificacao = novoElemento("textarea", { rows: 4, maxLength: 2000 });
    el.exigencia = novoElemento("textarea", { rows: 4, maxLength: 2000 });
    el.campoTitulo = campo("Título do item", el.titulo);
    el.campoVerificacao = campo("Verificação técnica", el.verificacao);
    el.campoExigencia = campo("Exigência", el.exigencia);
    el.comFigura = novoElemento("input", { type: "checkbox" });
    el.rotuloFigura = novoElemento("span");
    el.figura = novoElemento("img", { class: "ia-figura", alt: "Trecho do desenho com as entidades do apontamento" });
    el.blocoFigura = novoElemento("div", {}, novoElemento("label", { class: "ia-marca" }, el.comFigura, el.rotuloFigura), el.figura);
    el.envioEstadoTexto = novoElemento("span");
    el.envioCancelarIa = api.button("Cancelar", "Interromper a redação pela IA e ficar com o texto-modelo", cancelarConsulta);
    el.envioEstado = novoElemento("p", { id: "iaEnvioEstado", role: "status" }, el.envioEstadoTexto, el.envioCancelarIa);
    el.usarIa = api.button("Usar o texto da IA", "Trocar o texto das caixas pelo que a IA redigiu", () => {
      if (envio?.sugestao) preencherEnvio(envio.sugestao);
      el.usarIa.hidden = true;
    });
    el.confirmar = novoElemento("button", { class: "primary", type: "submit" });
    el.fecharEnvio = api.button("Cancelar", "Fechar sem enviar", () => dialogo.close());
    const formEnvio = novoElemento(
      "form",
      {},
      el.envioTitulo,
      el.envioDestino,
      el.campoTitulo,
      el.campoVerificacao,
      el.campoExigencia,
      el.blocoFigura,
      el.envioEstado,
      novoElemento("div", { class: "actions" }, el.confirmar, el.usarIa, el.fecharEnvio),
    );
    formEnvio.onsubmit = (e) => {
      e.preventDefault();
      confirmarEnvio();
    };
    for (const c of [el.titulo, el.verificacao, el.exigencia])
      c.oninput = () => {
        if (envio) envio.editado = true;
      };
    dialogo = novoElemento("dialog", { id: "iaEnviar" }, formEnvio);
    dialogo.oncancel = e => {
      if (envio?.pedido) e.preventDefault();
    };
    dialogo.onclose = () => {
      if (consulta?.tipo === "redigir") cancelarConsulta();
      envio = null;
    };
    document.body.append(dialogo);

    // "Marcar aqui": o clique vale só para o ponto e não chega à seleção da página.
    api.canvas.addEventListener(
      "pointerdown",
      (e) => {
        if (!marcando || e.button !== 0) return;
        e.stopImmediatePropagation();
        e.preventDefault();
        aqui = api.world(e.offsetX, e.offsetY);
        marcando = false;
        atualizarMarcacao();
        api.message("Ponto “aqui” marcado. Escreva a frase e monte o plano.");
        api.draw();
      },
      true,
    );
    document.addEventListener("keydown", (e) => {
      if (e.key === "Escape" && marcando) {
        marcando = false;
        atualizarMarcacao();
      }
    });
  }

  function abrir(qual, focar = true) {
    aba = qual;
    painel.hidden = false;
    el.paginaPerguntar.hidden = aba !== "perguntar";
    el.paginaComando.hidden = aba !== "comando";
    el.paginaAlteracoes.hidden = aba !== "alteracoes";
    for (const b of el.abas.children) b.setAttribute("aria-pressed", String(b.dataset.aba === aba));
    atualizarEscopo();
    painel.scrollIntoView({ block: "start" });
    if (focar) (aba === "perguntar" ? el.pergunta : aba === "comando" ? el.frase : el.gerar).focus();
  }
  function escopoAtual() {
    const { source, layout, areaVazia } = st();
    const selecionadas = api.idsHere();
    const ids = selecionadas.filter(e => (e.layout || "Model") === layout).map(e => e.id);
    return { ids, layout, areaVazia, misto: ids.length !== selecionadas.length, chave: JSON.stringify([source, layout, areaVazia, selecionadas.map(e => e.id).sort()]) };
  }
  function atualizarEscopo() {
    if (!api || !painel) return;
    const vista = st();
    if ((marcando || aqui) && (vista.source !== "main" || vista.layout !== layoutDoPonto)) {
      aqui = null;
      marcando = false;
      atualizarMarcacao();
      api.draw();
    } else if (marcando && aba !== "comando") {
      marcando = false;
      atualizarMarcacao();
    }
    if (painel.hidden) return;
    const { ids, layout, misto, areaVazia, chave } = escopoAtual();
    el.escopo.hidden = aba === "alteracoes" || (aba === "comando" && !areaVazia && !misto);
    el.usarLayout.hidden = !areaVazia || aba === "alteracoes";
    if (escopoDaConversa !== chave) {
      conversa = [];
      el.conversa.replaceChildren();
      escopoDaConversa = chave;
      if (consulta?.escopo && consulta.escopo !== chave) {
        if (consulta.pergunta && !el.pergunta.value) el.pergunta.value = consulta.pergunta;
        invalidarConsulta();
        api.message("A seleção ou o layout mudou. Faça a consulta com a seleção atual.");
      }
      if (plano && !plano.aplicando && plano.escopo !== chave) descartarPlano("A seleção ou o layout mudou. Monte o plano de novo.");
    }
    el.escopo.textContent = !api.docs.main
      ? "Abra um desenho para perguntar."
      : areaVazia ? "Nenhuma entidade inteira na região. Amplie a seleção ou use o layout inteiro."
      : misto ? "A seleção contém entidades de outro layout. Selecione apenas as da folha atual."
      : ids.length
        ? `Escopo: ${ids.length} entidade(s) selecionada(s) em ${layout}. Limpe a seleção para perguntar sobre o layout inteiro.`
        : `Escopo: o layout ${layout || "Model"} inteiro. Selecione entidades para restringir.`;
    return { ids, layout, misto, areaVazia, chave };
  }
  function definirEstado(texto) {
    const ocupado = !!consulta;
    el.estado.hidden = !texto;
    el.estadoTexto.textContent = texto || "";
    el.cancelar.hidden = !ocupado;
    el.perguntar.disabled = el.planejar.disabled = el.gerar.disabled = ocupado;
  }
  function iniciarConsulta(tipo, texto) {
    consulta = { pedido: ++seq, tipo };
    if (tipo === "redigir") {
      el.envioEstadoTexto.textContent = texto;
      el.envioCancelarIa.hidden = false;
      el.perguntar.disabled = el.planejar.disabled = el.gerar.disabled = true;
    } else definirEstado(texto);
    return consulta.pedido;
  }
  function ocupadoComIa() {
    if (!consulta) return false;
    api.message("Aguarde a resposta da IA ou cancele a consulta em andamento.");
    return true;
  }
  function cancelarConsulta() {
    if (!consulta) return;
    const anterior = consulta;
    invalidarConsulta();
    falhou(anterior, { cancelada: true });
  }
  // A resposta pode cruzar com o cancelamento na ponte do WebView. Retire o pedido local imediatamente.
  function invalidarConsulta() {
    if (!consulta) return;
    const { pedido } = consulta;
    consulta = null;
    definirEstado("");
    api.send("assistente.cancelar", { pedido });
  }
  const entidade = (id) => api.docs.main?.byId.get(id);
  function mostrarEntidades(ids, segmentos) {
    const vivos = (ids || []).filter((id) => entidade(id));
    if (!vivos.length && !segmentos?.length) return api.message("As entidades citadas não estão mais no desenho.");
    api.locate({ ids: vivos, segments: segmentos || [] });
    api.message(vivos.length + " entidade(s) destacada(s) no desenho.");
  }
  function chips(ids) {
    const caixa = novoElemento("div", { class: "ia-chips" });
    const vivos = [...new Set(ids || [])].filter((id) => entidade(id));
    for (const id of vivos.slice(0, 24)) {
      const e = entidade(id),
        nome = (e.tipo === "texto" || e.tipo === "cota") && e.texto ? `${e.tipo} «${cortar(e.texto, 22)}»` : e.tipo;
      caixa.append(api.button(`${nome} · ${cortar(e.camada, 18)}`, "Destacar esta entidade no desenho (#" + id + ")", () => mostrarEntidades([id])));
    }
    if (vivos.length > 24) caixa.append(novoElemento("small", { text: "e mais " + (vivos.length - 24) }));
    if (vivos.length > 1) {
      caixa.append(
        api.button("Destacar todas", "Enquadrar e destacar todas as entidades usadas na resposta", () => mostrarEntidades(vivos)),
        api.button("Selecionar", "Trocar a seleção pelas entidades usadas na resposta", () => {
          api.selecionar(vivos);
          api.message(vivos.length + " entidade(s) selecionada(s).");
        }),
      );
    }
    return vivos.length ? caixa : null;
  }
  const copiar = (texto, aviso) => {
    api.send("copiar", { texto });
    api.message(aviso || "Texto copiado.");
  };

  // ---------- 6. Perguntar ao desenho ----------

  function perguntar() {
    const pergunta = el.pergunta.value.trim();
    if (!principal() || ocupadoComIa()) return;
    if (pergunta.length < 3) return (api.message("Escreva a pergunta."), el.pergunta.focus());
    const { ids, layout, misto, areaVazia, chave } = atualizarEscopo();
    if (misto || areaVazia) return api.message(el.escopo.textContent);
    if (ids.length > 200) return api.message("Selecione até 200 entidades, ou limpe a seleção para perguntar sobre o layout inteiro.");
    const pedido = iniciarConsulta("perguntar", "Consultando a IA…");
    const item = novoElemento("article", { class: "item" }, novoElemento("span", { class: "status", text: "Pergunta" }), novoElemento("p", { text: pergunta }));
    el.conversa.prepend(item);
    consulta.item = item;
    consulta.pergunta = pergunta;
    consulta.escopo = chave;
    api.send("assistente.perguntar", { pedido, pergunta, ids, layout, historico: conversa.slice(-3) });
    el.pergunta.value = "";
  }
  function aoResponder(c, m) {
    const texto = String(m.texto || "").trim();
    conversa.push({ modelo: m.modelo, pergunta: c.pergunta, resposta: cortar(texto, 600) });
    if (conversa.length > 12) conversa.shift();
    const item = c.item?.isConnected ? c.item : el.conversa.appendChild(novoElemento("article", { class: "item" }));
    item.append(novoElemento("span", { class: "status ok", text: "Resposta" }), novoElemento("p", { class: "ia-texto", text: texto }));
    if (m.aviso) item.append(novoElemento("p", { class: "review", text: String(m.aviso) }));
    const citadas = chips(m.entidades);
    if (citadas) item.append(citadas);
    const medidas = Array.isArray(m.medidas) && m.medidas.length ? " · medidas pedidas ao app: " + m.medidas.join("; ") : "";
    item.append(
      novoElemento("p", { class: "ia-quem", text: "Respondido por " + (m.ia || "IA") + medidas }),
      novoElemento("div", { class: "actions" }, api.button("Copiar resposta", "Copiar a resposta para a área de transferência", () => copiar(texto, "Resposta copiada."))),
    );
    if (Array.isArray(m.entidades) && m.entidades.some((id) => entidade(id))) mostrarEntidades(m.entidades);
    api.message("Resposta da IA recebida.");
  }

  // ---------- 5. Enviar apontamento ao relatório ou ao despacho ----------

  const quadros = (n) =>
    new Promise((resolver) => {
      const fim = setTimeout(resolver, 700); // página fora da tela não pinta: segue sem esperar
      const passo = () => (n-- <= 0 ? (clearTimeout(fim), resolver()) : requestAnimationFrame(passo));
      requestAnimationFrame(passo);
    });
  /** O que está na tela do desenho, em PNG de fundo claro (largura máxima de 1600 px). */
  function capturar() {
    try {
      const origem = api.canvas;
      if (!origem.width || !origem.height) return null;
      const k = Math.min(1, 1600 / origem.width),
        copia = document.createElement("canvas");
      copia.width = Math.max(1, Math.round(origem.width * k));
      copia.height = Math.max(1, Math.round(origem.height * k));
      const g = copia.getContext("2d");
      g.drawImage(origem, 0, 0, copia.width, copia.height);
      const imagem = g.getImageData(0, 0, copia.width, copia.height);
      clarear(imagem.data);
      g.putImageData(imagem, 0, 0);
      return copia.toDataURL("image/png");
    } catch {
      return null;
    }
  }
  function preencherEnvio(t) {
    el.titulo.value = t.titulo || "";
    el.verificacao.value = t.verificacao || "";
    el.exigencia.value = t.exigencia || "";
    if (envio) envio.editado = false;
  }
  /** Abre a caixa de revisão. <c>fonte</c>: {apontamento, r} (a IA redige) ou {texto} (resumo das revisões: o texto já está pronto). */
  async function enviar(destino, fonte) {
    if (!principal() || ocupadoComIa() || dialogo.open) return;
    const documento = api.docs.main,
      desenho = api.docs.main.data.nome || "";
    const r = fonte.r;
    let imagem = null;
    if (r && (r.ids?.length || r.segments?.length)) {
      atual = r;
      api.locate(r);
      await quadros(2);
      imagem = capturar();
    } else if (!r) {
      await quadros(1);
      imagem = capturar();
    }
    if (documento !== api.docs.main || dialogo.open || ocupadoComIa()) return;
    const relatorio = destino === "relatorio";
    envio = { destino, imagem, editado: false, sugestao: null, pedido: null, situacao: fonte.apontamento?.situacao || "review", layout: st().layout, desenho };
    el.envioTitulo.textContent = relatorio ? "Enviar ao relatório" : "Enviar ao despacho";
    el.envioDestino.textContent = relatorio
      ? "O texto entra como item novo no relatório aberto. Sem relatório aberto, o texto e a figura são copiados."
      : "O texto entra como exigência nova no despacho de correção em edição. Sem despacho em edição, o texto e a figura são copiados.";
    el.campoTitulo.hidden = el.campoVerificacao.hidden = !relatorio;
    el.confirmar.textContent = relatorio ? "Enviar ao relatório" : "Enviar ao despacho";
    bloquearEnvio(false);
    el.usarIa.hidden = true;
    el.blocoFigura.hidden = !imagem;
    el.comFigura.checked = !!imagem;
    el.rotuloFigura.textContent = relatorio ? "Incluir a figura do trecho do desenho" : "Copiar também a figura do trecho (o despacho não leva figura)";
    if (imagem) el.figura.src = imagem;
    else el.figura.removeAttribute("src");
    if (fonte.apontamento) {
      preencherEnvio(textoModelo(fonte.apontamento, desenho, envio.layout));
      const pedido = iniciarConsulta("redigir", "Redigindo com a IA… O texto-modelo abaixo já pode ser usado.");
      api.send("assistente.redigir", { pedido, destino, apontamento: fonte.apontamento, ids: (r?.ids || []).slice(0, 30), layout: envio.layout });
    } else {
      preencherEnvio(fonte.texto);
      el.envioEstadoTexto.textContent = fonte.ia ? "Texto redigido por " + fonte.ia + ". Reveja antes de enviar." : "Texto montado pelo app, sem IA. Reveja antes de enviar.";
      el.envioCancelarIa.hidden = true;
    }
    dialogo.showModal();
    (relatorio ? el.verificacao : el.exigencia).focus();
  }
  function enviarApontamento(destino, r) {
    if (!r) return api.message("Execute uma conferência e escolha um apontamento para enviar.");
    enviar(destino, { r, apontamento: dadosDoApontamento(r, st().tool?.label) });
  }
  function apontamentoAtual() {
    const lista = st().results || [];
    if (atual && lista.includes(atual)) return atual;
    return lista.find((r) => r.status === "alert") || lista[0] || null;
  }
  function aoRedigir(m) {
    if (!envio) return;
    el.envioCancelarIa.hidden = true;
    const sugestao = { titulo: String(m.titulo || el.titulo.value), verificacao: String(m.verificacao || el.verificacao.value), exigencia: String(m.exigencia || "") };
    envio.sugestao = sugestao;
    envio.ia = m.ia || "IA";
    if (envio.editado) {
      el.usarIa.hidden = false;
      el.envioEstadoTexto.textContent = "A IA (" + envio.ia + ") terminou de redigir. Você já alterou o texto: use o botão para trocá-lo pelo da IA.";
    } else {
      preencherEnvio(sugestao);
      el.envioEstadoTexto.textContent = "Texto redigido por " + envio.ia + ". Reveja antes de enviar." + (m.aviso ? " " + m.aviso : "");
    }
  }
  function bloquearEnvio(bloqueado) {
    for (const campo of [el.titulo, el.verificacao, el.exigencia, el.comFigura, el.usarIa, el.confirmar, el.fecharEnvio])
      campo.disabled = bloqueado;
  }
  function confirmarEnvio() {
    if (!envio || envio.pedido) return;
    const relatorio = envio.destino === "relatorio";
    const dados = { titulo: el.titulo.value.trim(), verificacao: el.verificacao.value.trim(), exigencia: el.exigencia.value.trim() };
    if (!dados.exigencia) return el.exigencia.focus();
    if (relatorio && (!dados.titulo || !dados.verificacao)) return (dados.titulo ? el.verificacao : el.titulo).focus();
    if (consulta?.tipo === "redigir") cancelarConsulta();
    envio.pedido = ++seq;
    bloquearEnvio(true);
    el.envioEstadoTexto.textContent = "Enviando…";
    el.envioCancelarIa.hidden = true;
    api.send("assistente.enviar", {
      pedido: envio.pedido,
      destino: envio.destino,
      ...dados,
      situacao: envio.situacao,
      imagem: el.comFigura.checked ? envio.imagem : null,
      layout: envio.layout,
    });
  }
  function aoEnviado(m) {
    if (!envio?.pedido || m.pedido !== envio.pedido) return;
    envio.pedido = null;
    if (m.ok) {
      dialogo.close();
      api.message(m.mensagem || "Enviado.");
    } else {
      bloquearEnvio(false);
      el.envioEstadoTexto.textContent = m.mensagem || "Não foi possível enviar.";
    }
  }
  /** Os botões de cada apontamento (a página chama a cada resultado; outro painel de apontamentos pode chamar também). */
  function acoes(caixa, r) {
    if (!api || !caixa || !r) return;
    const dica = "A IA redige a exigência com os dados deste apontamento; você revê o texto antes de confirmar.";
    caixa.append(
      api.button("Ao relatório", "Enviar ao relatório como item novo. " + dica, () => enviarApontamento("relatorio", r)),
      api.button("Ao despacho", "Enviar ao despacho como exigência nova. " + dica, () => enviarApontamento("despacho", r)),
    );
  }

  // ---------- 7. Resumo das alterações entre revisões ----------

  function resumir() {
    if (!principal() || ocupadoComIa()) return;
    if (!api.docs.revision)
      return api.message("Carregue antes a revisão de referência em Conferências › Prancha › Comparar revisões.");
    const s = st();
    // A comparação à vista vale se foi do desenho inteiro; senão o resumo compara tudo de novo.
    const daTela = s.tool?.id === "revisoes" && s.results?.length && !api.idsHere().length ? s.results : null;
    const achados = daTela || window.CadChecks?.run("revisoes", { doc: api.docs.main.data, selected: [], params: {}, revision: api.docs.revision.data, layout: s.layout }) || [];
    const dados = resumoDasRevisoes(achados, api.docs.main.data, api.docs.revision.data);
    resumo = { dados, texto: dados.texto, ia: null, grupos: null };
    abrir("alteracoes", false);
    mostrarResumo();
    if (!dados.total) return api.message(dados.ressalvas ? "Comparação inconclusiva. Consulte os avisos do resumo." : "A comparação não encontrou alterações.");
    const pedido = iniciarConsulta("resumir", "Redigindo o resumo com a IA… O resumo do app abaixo já pode ser usado.");
    api.send("assistente.resumir", {
      pedido,
      alteracoes: {
        atual: dados.atual,
        referencia: dados.referencia,
        total: dados.total,
        outrasRegioes: dados.fora || undefined,
        grupos: dados.grupos.map((g) => ({ regiao: g.regiao, itens: g.itens.map((i) => ({ n: i.n, descricao: i.descricao })) })),
      },
    });
  }
  function localizarItens(numeros) {
    const ids = [],
      antigos = [];
    for (const n of numeros) {
      const it = resumo?.dados.mapa.get(n);
      if (!it) continue;
      ids.push(...it.ids);
      antigos.push(...it.revisionIds);
    }
    if (!ids.length && !antigos.length) return;
    api.locate({ ids: ids.slice(0, 300), revisionIds: antigos.slice(0, 300) });
  }
  function mostrarResumo() {
    el.resumo.replaceChildren();
    if (!resumo) return;
    const d = resumo.dados;
    const topo = novoElemento("article", { class: "item" });
    topo.append(
      novoElemento("span", { class: "status", text: resumo.ia ? "Resumo · " + resumo.ia : "Resumo do app (sem IA)" }),
      novoElemento("p", { class: "ia-texto", text: resumo.ia ? resumo.texto : d.texto.split("\n")[0] }),
    );
    if (d.ressalvas) topo.append(novoElemento("p", { class: "review", text: d.ressalvas }));
    if (resumo.aviso) topo.append(novoElemento("p", { class: "review", text: resumo.aviso }));
    el.resumo.append(topo);
    // A comparação local é a referência de cada região e de todos os seus itens clicáveis.
    const grupos = resumo.grupos || d.grupos.map((g) => ({ regiao: g.regiao, texto: "", itens: g.itens.map((i) => i.n) }));
    for (const g of grupos) {
      const bloco = novoElemento("article", { class: "item" }, novoElemento("strong", { text: g.regiao }));
      if (g.texto) bloco.append(novoElemento("p", { text: g.texto }));
      const lista = novoElemento("div", { class: "ia-chips" });
      for (const n of g.itens) {
        const it = d.mapa.get(n);
        if (it) lista.append(api.button(cortar(it.descricao, 70), "Localizar no desenho: " + it.descricao, () => localizarItens([n])));
      }
      if (g.itens.length > 1) lista.append(api.button("Localizar tudo", "Enquadrar todas as alterações desta região", () => localizarItens(g.itens)));
      bloco.append(lista);
      el.resumo.append(bloco);
    }
    if (d.total)
      el.resumo.append(
        novoElemento(
          "div",
          { class: "actions" },
          api.button("Copiar resumo", "Copiar o resumo para a área de transferência", () => copiar(textoDoResumo(), "Resumo copiado.")),
          api.button("Enviar ao relatório", "Abrir a caixa de revisão para enviar o resumo ao relatório como item novo", () =>
            enviar("relatorio", {
              ia: resumo.ia,
              texto: {
                titulo: "Alterações entre revisões do desenho",
                verificacao: textoDoResumo(),
                exigencia: "Confirmar se as alterações identificadas entre as revisões correspondem às correções solicitadas.",
              },
            }),
          ),
        ),
      );
  }
  function textoDoResumo() {
    if (!resumo) return "";
    if (!resumo.ia || !resumo.grupos) return resumo.dados.texto;
    return [resumo.texto, resumo.dados.ressalvas, ...resumo.grupos.filter((g) => g.texto).map((g) => `${g.regiao}: ${g.texto}`)].filter(Boolean).join("\n");
  }
  function aoResumir(m) {
    if (!resumo) return;
    // A IA pode omitir uma região ou trocar referências. Mantenha a associação calculada pelo app.
    const recebidos = Array.isArray(m.grupos) ? m.grupos : [];
    let parciais = 0;
    resumo.grupos = resumo.dados.grupos.map(g => {
      const itens = g.itens.map(i => i.n);
      const candidatos = recebidos.filter(r => r?.regiao === g.regiao);
      const r = candidatos.length === 1 ? candidatos[0] : null;
      const coerente = typeof r?.texto === "string" && r.texto.trim() && Array.isArray(r.itens) && r.itens.length && r.itens.every(n => itens.includes(n));
      const faltantes = coerente ? g.itens.filter(i => !r.itens.includes(i.n)) : g.itens;
      if (faltantes.length) parciais++;
      const texto = [coerente ? r.texto.trim() : "", ...faltantes.map(i => i.descricao)].filter(Boolean).join("; ");
      return { regiao: g.regiao, texto, itens };
    });
    resumo.texto = String(m.resumo || "").trim() || resumo.dados.texto.split("\n")[0];
    if (resumo.dados.fora) resumo.texto += " " + resumo.dados.texto.split("\n").at(-1);
    resumo.ia = m.ia || "IA";
    resumo.aviso = [m.aviso, parciais ? "Algumas referências da IA faltaram ou divergiram. Mantivemos os dados da comparação local." : ""].filter(Boolean).join(" ");
    mostrarResumo();
    api.message("Resumo das alterações redigido pela IA.");
  }

  // ---------- 8. Comando por frase ----------

  function alternarMarcacao() {
    if (!principal()) return;
    marcando = !marcando;
    if (marcando) layoutDoPonto = st().layout;
    atualizarMarcacao();
    if (marcando) api.message("Clique no desenho para marcar o ponto “aqui” · Esc cancela");
  }
  function atualizarMarcacao() {
    el.marcar.setAttribute("aria-pressed", String(marcando));
    el.marcar.textContent = aqui && !marcando ? "Remarcar “aqui”" : "Marcar “aqui”";
    api.canvas.style.cursor = "crosshair";
  }
  function planejar() {
    const frase = el.frase.value.trim();
    if (!principal() || ocupadoComIa()) return;
    if (plano?.aplicando) return api.message("Aguarde a aplicação do plano terminar.");
    if (frase.length < 3) return (api.message("Diga o que fazer."), el.frase.focus());
    const { ids, misto, areaVazia, chave } = atualizarEscopo();
    if (misto || areaVazia) return api.message(el.escopo.textContent);
    if (ids.length > 60) return api.message("Selecione até 60 entidades para o comando por frase.");
    const s = st(),
      a = api.world(0, s.H),
      b = api.world(s.W, 0);
    descartarPlano();
    const pedido = iniciarConsulta("planejar", "Montando o plano com a IA…");
    consulta.escopo = chave;
    api.send("assistente.planejar", {
      pedido,
      frase,
      ids,
      layout: s.layout,
      vista: { centro: [s.view.x, s.view.y], caixa: [a[0], a[1], b[0], b[1]] },
      ponto: aqui,
    });
  }
  function descartarPlano(aviso) {
    if (!plano) return;
    plano = null;
    el.plano.replaceChildren();
    api.draw();
    if (aviso) api.message(aviso);
  }
  function aoPlanejar(m) {
    const operacoes = Array.isArray(m.operacoes) ? m.operacoes : [];
    const avisos = Array.isArray(m.avisos) ? m.avisos.map(String) : [];
    el.plano.replaceChildren();
    const bloco = novoElemento("article", { class: "item" }, novoElemento("span", { class: "status", text: "Plano · " + (m.ia || "IA") }));
    if (m.explicacao) bloco.append(novoElemento("p", { text: String(m.explicacao) }));
    for (const a of avisos) bloco.append(novoElemento("p", { class: "review", text: a }));
    if (!operacoes.length) {
      bloco.append(novoElemento("p", { class: "review", text: "A IA não devolveu nenhuma operação válida. Reescreva a frase com mais detalhes." }));
      el.plano.append(bloco);
      return api.message("Nenhuma operação a aplicar.");
    }
    const lista = novoElemento("ol");
    for (const op of operacoes) lista.append(novoElemento("li", { text: String(op.descricao || op.op) }));
    plano = { operacoes, formas: formasDoPlano(operacoes, api.docs.main.byId), layout: st().layout, escopo: escopoAtual().chave, aplicando: false };
    const aplicar = api.button("Aplicar", "Aplicar o plano ao desenho (pode ser desfeito)", aplicarPlano);
    aplicar.className = "primary";
    plano.botao = aplicar;
    bloco.append(
      lista,
      novoElemento("p", { class: "hint", text: "Pré-visualização tracejada no desenho. Nada foi alterado ainda." }),
      novoElemento("div", { class: "actions" }, aplicar, api.button("Cancelar", "Descartar o plano sem alterar o desenho", () => descartarPlano("Plano descartado. O desenho não foi alterado."))),
    );
    el.plano.append(bloco);
    enquadrarPlano();
    api.message("Plano pronto: confira a pré-visualização e use Aplicar ou Cancelar.");
  }
  function enquadrarPlano() {
    // Só muda a vista se a pré-visualização ficou fora da tela.
    const s = st();
    let caixa = null;
    for (const f of plano.formas) caixa = api.mergeBox(caixa, api.spanBox(f.pontos));
    if (!caixa) return api.draw();
    const a = api.world(0, s.H),
      b = api.world(s.W, 0);
    const dentro = caixa[0] >= a[0] && caixa[1] >= a[1] && caixa[2] <= b[0] && caixa[3] <= b[1];
    if (dentro) return api.draw();
    const tudo = api.mergeBox(caixa, [a[0], a[1], b[0], b[1]]);
    api.fit(tudo);
  }
  function aplicarPlano() {
    if (!plano || plano.aplicando) return;
    if (st().busy) return api.message("Aguarde a operação em andamento terminar.");
    if (escopoAtual().chave !== plano.escopo) return descartarPlano("A seleção ou o layout mudou. Monte o plano de novo.");
    plano.aplicando = true;
    plano.botao.disabled = true;
    api.send("assistente.aplicarPlano", { pedido: ++seq, operacoes: plano.operacoes, layout: plano.layout });
    api.message("Aplicando o plano…");
  }
  function aoAplicarPlano(m) {
    if (m.ok) {
      plano = null;
      const feito = novoElemento("article", { class: "item" }, novoElemento("p", { class: "ok", text: m.mensagem || "Plano aplicado." }));
      if (m.passos > 0) {
        const desfazer = api.button("Desfazer plano", "Desfazer de uma vez todas as operações deste plano", () => {
          desfazer.disabled = true;
          api.send("assistente.desfazerPlano", { pedido: ++seq });
          api.message("Desfazendo o plano…");
        });
        feito.append(novoElemento("div", { class: "actions" }, desfazer));
      }
      el.plano.replaceChildren(feito);
      api.draw();
      api.message(m.mensagem || "Plano aplicado.");
    } else {
      if (plano) {
        plano.aplicando = false;
        plano.botao.disabled = false;
      }
      api.message(m.mensagem || "Não foi possível aplicar o plano.");
    }
  }
  /** Chamado pela página no fim de cada pintura: a pré-visualização do plano e o ponto "aqui". */
  function pintar() {
    if (!api) return;
    const s = st(),
      { ctx, screen, palette } = api;
    if (plano && s.source === "main" && s.layout === plano.layout) {
      ctx.save();
      ctx.lineWidth = 2;
      for (const f of plano.formas) {
        const cor = f.estilo === "apagar" ? palette.mark : palette.sel;
        ctx.strokeStyle = ctx.fillStyle = cor;
        ctx.setLineDash([7, 4]);
        const tela = f.pontos.map(screen);
        if (tela.length > 1) {
          ctx.beginPath();
          tela.forEach(([x, y], i) => (i ? ctx.lineTo(x, y) : ctx.moveTo(x, y)));
          if (f.fechar) ctx.closePath();
          ctx.stroke();
        } else if (f.rotulo == null) {
          ctx.beginPath();
          ctx.arc(tela[0][0], tela[0][1], 3, 0, 2 * Math.PI);
          ctx.fill();
        }
        if (f.rotulo) {
          const tamanho = Math.max(11, Math.min(96, (f.altura || 0) * s.view.s));
          ctx.save();
          ctx.translate(tela[0][0], tela[0][1]);
          ctx.rotate(-(f.rotacao || 0));
          ctx.font = tamanho + 'px "Segoe UI",sans-serif';
          ctx.fillText(cortar(f.rotulo, 80), 0, 0);
          ctx.restore();
        }
        if (f.estilo === "apagar") {
          // Um X no meio do que será excluído.
          const cx = tela.reduce((t, p) => t + p[0], 0) / tela.length,
            cy = tela.reduce((t, p) => t + p[1], 0) / tela.length;
          ctx.setLineDash([]);
          ctx.beginPath();
          ctx.moveTo(cx - 6, cy - 6);
          ctx.lineTo(cx + 6, cy + 6);
          ctx.moveTo(cx + 6, cy - 6);
          ctx.lineTo(cx - 6, cy + 6);
          ctx.stroke();
        }
      }
      ctx.restore();
    }
    if (aqui && s.source === "main" && api.docs.main) {
      const [x, y] = screen(aqui);
      ctx.save();
      ctx.strokeStyle = ctx.fillStyle = palette.gis;
      ctx.lineWidth = 1.5;
      ctx.setLineDash([]);
      ctx.beginPath();
      ctx.moveTo(x - 9, y);
      ctx.lineTo(x + 9, y);
      ctx.moveTo(x, y - 9);
      ctx.lineTo(x, y + 9);
      ctx.stroke();
      ctx.font = '11px "Segoe UI",sans-serif';
      ctx.fillText("aqui", x + 6, y - 6);
      ctx.restore();
    }
  }

  // ---------- comandos da faixa e mensagens do app ----------

  function comando(id) {
    if (document.querySelector("dialog[open]")) return;
    if (id === "perguntar") {
      if (principal()) abrir("perguntar");
    } else if (id === "comando") {
      if (principal()) abrir("comando");
    } else if (id === "resumoRevisoes") resumir();
    else if (id === "enviarRelatorio") enviarApontamento("relatorio", apontamentoAtual());
    else if (id === "enviarDespacho") enviarApontamento("despacho", apontamentoAtual());
  }
  function falhou(c, m) {
    const texto = m.mensagem || (m.cancelada ? "Consulta à IA cancelada." : "A consulta à IA falhou.");
    if (c.tipo === "redigir") {
      el.envioCancelarIa.hidden = true;
      if (envio) el.envioEstadoTexto.textContent = (m.cancelada ? "Redação pela IA cancelada." : texto) + " O texto-modelo foi mantido: reveja e envie.";
      return;
    }
    if (c.tipo === "perguntar" && c.item?.isConnected) {
      if (m.cancelada) c.item.remove();
      else c.item.append(novoElemento("p", { class: "review", text: texto }));
      if (c.pergunta && !el.pergunta.value) el.pergunta.value = c.pergunta;
    }
    if (c.tipo === "resumir" && resumo) {
      resumo.aviso = m.cancelada ? "" : texto + " Ficou o resumo montado pelo app.";
      mostrarResumo();
    }
    if (c.tipo === "planejar" && !m.cancelada) el.plano.replaceChildren(novoElemento("p", { class: "review", text: texto }));
    api.message(texto);
  }
  function aoTrocarDesenho(m) {
    const editado = m.tipo === "documento" && m.atualizacao;
    if (editado && consulta?.pergunta && !el.pergunta.value) el.pergunta.value = consulta.pergunta;
    invalidarConsulta();
    conversa = [];
    escopoDaConversa = null;
    atual = null;
    aqui = null;
    marcando = false;
    resumo = null;
    if (!editado || !plano?.aplicando) plano = null;
    if (!painel) return;
    if (!editado) el.pergunta.value = el.frase.value = "";
    el.conversa.replaceChildren();
    el.plano.replaceChildren();
    el.resumo.replaceChildren();
    atualizarMarcacao();
    if (dialogo.open) dialogo.close();
    if (m.tipo === "fechado") painel.hidden = true;
    atualizarEscopo();
  }
  function receber(m) {
    if (!api || !m || typeof m !== "object" || typeof m.tipo !== "string") return;
    if (m.tipo === "comando") {
      if (typeof m.id === "string" && m.id.startsWith("ia.")) comando(m.id.slice(3));
      atualizarEscopo();
      return;
    }
    if (m.tipo === "documento" || m.tipo === "fechado") return aoTrocarDesenho(m);
    if (m.tipo === "revisao") {
      if (consulta?.tipo === "resumir") invalidarConsulta();
      resumo = null;
      el.resumo.replaceChildren();
      return;
    }
    if (!m.tipo.startsWith("assistente.")) return;
    if (consulta?.escopo) atualizarEscopo();
    const c = consulta;
    if (m.tipo === "assistente.enviado" || (m.tipo === "assistente.falha" && envio?.pedido === m.pedido)) return aoEnviado(m);
    if (m.tipo === "assistente.planoAplicado") return aoAplicarPlano(m);
    if (m.tipo === "assistente.planoDesfeito") {
      el.plano.replaceChildren(novoElemento("p", { class: m.ok ? "ok" : "review", text: m.mensagem || "" }));
      return api.message(m.mensagem || "");
    }
    if (m.tipo === "assistente.progresso") {
      if (c && m.pedido === c.pedido && c.tipo !== "redigir") definirEstado(String(m.texto || ""));
      return;
    }
    if (!c || m.pedido !== c.pedido) return; // resposta de um pedido antigo ou já cancelado
    consulta = null;
    definirEstado("");
    if (m.tipo === "assistente.falha") falhou(c, m);
    else if (m.tipo === "assistente.redacao") aoRedigir(m);
    else if (m.tipo === "assistente.resposta") aoResponder(c, m);
    else if (m.tipo === "assistente.resumo") aoResumir(m);
    else if (m.tipo === "assistente.plano") aoPlanejar(m);
  }
  /** A página chama uma vez, ao carregar, com o que empresta ao assistente (veja o comentário em cad.html). */
  function ligar(daPagina) {
    if (api || !daPagina) return publico;
    api = daPagina;
    try {
      montar();
      window.chrome?.webview?.addEventListener("message", (e) => {
        try {
          receber(e.data);
        } catch (erro) {
          consulta = null;
          if (painel) definirEstado("");
          api.message("Falha no assistente de IA · " + erro.message);
        }
      });
    } catch (erro) {
      api = null;
      daPagina.message?.("Não foi possível carregar o assistente de IA · " + erro.message);
    }
    return publico;
  }

  const publico = { ligar, pintar, acoes, atualizarEscopo, get marcando() { return marcando; }, textoModelo, dadosDoApontamento, resumoDasRevisoes, formasDoPlano, clarear };
  if (typeof window !== "undefined") window.CadAssistente = publico;
  if (typeof module !== "undefined" && module.exports) module.exports = publico;
})();
