/* Edição do CAD (aba Editar da faixa do app): desfazer e refazer, excluir, mover (arrastando, por dois cliques ou por
   deslocamento digitado), copiar e girar; encaixe (extremidade, ponto médio, interseção e centro) e modo ortogonal.
   A página (cad.html) carrega este arquivo antes do seu script e chama CadEdicao.iniciar(api) com o acesso ao seu estado. Daí em
   diante ela consulta CadEdicao.comando (comandos "editar.*" e "moverEntidade" da faixa), CadEdicao.pintar (marcador do encaixe e
   prévia do que se move) e CadEdicao.estado (o que a faixa habilita e liga).
   Nada aqui altera o desenho: cada operação vai ao app como {tipo:"edicao", op, ids, …}; ele altera o documento, guarda o passo no
   histórico, reenvia o modelo e responde {tipo:"edicao", mensagem, selecionar}. O que está na tela é sempre o que será gravado.
   O encaixe fica disponível para as outras partes da página em window.cadEncaixe (ponto, achar, ativo, ortogonal, limpar). */
(() => {
  "use strict";

  const NOMES = { extremidade: "Extremidade", meio: "Ponto médio", intersecao: "Interseção", centro: "Centro", ponto: "Ponto" };
  // Entre candidatos à mesma distância, vale o primeiro desta ordem.
  const ORDEM = { extremidade: 0, ponto: 0, intersecao: 1, meio: 2, centro: 3 };
  const ROTULOS = { mover: "Movendo…", copiar: "Copiando…", girar: "Girando…", excluir: "Excluindo…", desfazer: "Desfazendo…", refazer: "Refazendo…" };
  const TITULOS = { mover: "Mover", copiar: "Copiar", girar: "Girar" };
  // Os comandos desta parte que alteram o desenho ou pedem cliques nele.
  const ALTERAM = new Set(["moverEntidade", "editar.desfazer", "editar.refazer", "editar.excluir", "editar.copiar", "editar.girar"]);
  // Comandos da faixa que não encerram o comando de edição em andamento (só mexem na vista).
  const MANTEM = new Set(["moverVista", "enquadrar", "aproximar", "afastar"]);
  const UNIDADES = { Meters: "metros", Millimeters: "milímetros", Centimeters: "centímetros", Decimeters: "decímetros", Kilometers: "quilômetros", Inches: "polegadas", Feet: "pés" };
  const FONTE = '11px "Segoe UI Variable Text","Segoe UI",sans-serif';
  const RAIO_PX = 10;

  let api = null;
  let encaixe = true, ortogonal = false;
  let ferramenta = null; // { tipo: "mover" | "copiar" | "girar", ids, conj, base }
  let arrasto = null;    // mover arrastando: { x, y, alvo, moveu, base, ids, conj, d }
  let toque = null;      // clique de um comando em andamento: { x, y }
  let cursor = null;     // ponto sob o cursor (no desenho), já com encaixe e ortogonal
  let marca = null;      // { p, tipo }: o ponto capturado pelo encaixe
  let lembrados = [];    // centros das curvas por onde o cursor passou (ficam à mão para o encaixe)
  let barra = null, dialogo = null, quadro = 0, pendente = null;

  try {
    encaixe = localStorage.getItem("cad.encaixe") !== "0";
    ortogonal = localStorage.getItem("cad.ortogonal") === "1";
  } catch { /* sem armazenamento: valem os padrões */ }
  function guardar() {
    try { localStorage.setItem("cad.encaixe", encaixe ? "1" : "0"); localStorage.setItem("cad.ortogonal", ortogonal ? "1" : "0"); } catch { /* idem */ }
  }

  // ---------- Geometria ----------
  const pt = (p) => Array.isArray(p) && Number.isFinite(p[0]) && Number.isFinite(p[1]);
  function distanciaAoTrecho(p, a, b) {
    const dx = b[0] - a[0], dy = b[1] - a[1], len = dx * dx + dy * dy;
    const t = len ? Math.max(0, Math.min(1, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / len)) : 0;
    return Math.hypot(p[0] - a[0] - t * dx, p[1] - a[1] - t * dy);
  }
  // Cruzamento de dois trechos; as contas partem de "a" para não perder precisão em coordenadas UTM.
  function cruzar(a, b, c, d) {
    const rx = b[0] - a[0], ry = b[1] - a[1], sx = d[0] - c[0], sy = d[1] - c[1];
    const den = rx * sy - ry * sx;
    if (Math.abs(den) <= 1e-12 * (Math.hypot(rx, ry) * Math.hypot(sx, sy))) return null;
    const qx = c[0] - a[0], qy = c[1] - a[1];
    const t = (qx * sy - qy * sx) / den, u = (qx * ry - qy * rx) / den;
    if (t < -1e-9 || t > 1 + 1e-9 || u < -1e-9 || u > 1 + 1e-9) return null;
    return [a[0] + t * rx, a[1] + t * ry];
  }
  function circuncentro(a, b, c) {
    const bx = b[0] - a[0], by = b[1] - a[1], cx = c[0] - a[0], cy = c[1] - a[1];
    const d = 2 * (bx * cy - by * cx);
    if (!Number.isFinite(d) || Math.abs(d) <= 1e-12 * (Math.hypot(bx, by) * Math.hypot(cx, cy))) return null;
    const b2 = bx * bx + by * by, c2 = cx * cx + cy * cy;
    return [a[0] + (cy * b2 - by * c2) / d, a[1] + (bx * c2 - cx * b2) / d];
  }
  function centroDe(e) {
    const ps = e.pontos || [], n = ps.length;
    if (n < 3) return null;
    if (e.tipo === "circulo") return circuncentro(ps[0], ps[Math.floor(n / 3)], ps[Math.floor(2 * n / 3)]);
    if (e.tipo === "arco") return circuncentro(ps[0], ps[n >> 1], ps[n - 1]);
    // Elipse inteira: dois pontos opostos da amostragem.
    if (e.tipo === "elipse" && e.fechada && pt(ps[0]) && pt(ps[n >> 1])) return [(ps[0][0] + ps[n >> 1][0]) / 2, (ps[0][1] + ps[n >> 1][1]) / 2];
    return null;
  }

  // ---------- Encaixe ----------
  /** O ponto notável mais perto do cursor (x, y em pixels da tela), a até dez pixels: { p, tipo } ou null. */
  function procurar(x, y, opcoes) {
    const d = api?.doc();
    if (!d) return null;
    const s = api.view.s, tol = RAIO_PX / s, p = api.world(x, y);
    const q = [p[0] - tol, p[1] - tol, p[0] + tol, p[1] + tol];
    const ignorar = opcoes?.ignorar;
    let melhor = null, nota = Infinity;
    const trechos = [];
    const tentar = (c, tipo) => {
      if (!pt(c)) return;
      const dist = Math.hypot(c[0] - p[0], c[1] - p[1]);
      if (dist > tol) return;
      const valor = dist + ORDEM[tipo] * tol * 0.12;
      if (valor < nota) { nota = valor; melhor = { p: [c[0], c[1]], tipo }; }
    };
    for (const e of api.contents(q)) {
      if (ignorar?.has(e.id)) continue;
      const b = d.boxes.get(e.id);
      if (!b || b[2] < q[0] || b[0] > q[2] || b[3] < q[1] || b[1] > q[3]) continue;
      const curva = e.tipo === "circulo" || e.tipo === "arco" || e.tipo === "elipse" || e.tipo === "spline";
      const solto = e.tipo === "texto" || e.tipo === "ponto";
      let perto = false;
      for (const anel of e.aneis || [e.pontos || []]) {
        const n = anel.length;
        if (!n) continue;
        const fechado = !!e.aneis || !!e.fechada;
        if (solto) tentar(anel[0], "ponto");
        else if (!curva) for (const v of anel) tentar(v, "extremidade");
        else if (!fechado) { tentar(anel[0], "extremidade"); tentar(anel[n - 1], "extremidade"); }
        if (e.tipo === "arco" && n > 2) tentar(anel[n >> 1], "meio");
        if (solto) continue;
        const ultimo = fechado ? n : n - 1;
        for (let i = 0; i < ultimo; i++) {
          const a = anel[i], c = anel[(i + 1) % n];
          if (!pt(a) || !pt(c)) continue;
          if (Math.max(a[0], c[0]) < q[0] || Math.min(a[0], c[0]) > q[2] || Math.max(a[1], c[1]) < q[1] || Math.min(a[1], c[1]) > q[3]) continue;
          if (distanciaAoTrecho(p, a, c) > tol) continue;
          perto = true;
          if (!curva && Math.hypot(c[0] - a[0], c[1] - a[1]) * s >= 12) tentar([(a[0] + c[0]) / 2, (a[1] + c[1]) / 2], "meio");
          if (trechos.length < 60) trechos.push([a, c, e.id, i]);
        }
      }
      const centro = centroDe(e);
      if (centro) {
        tentar(centro, "centro");
        // O centro de uma curva sob o cursor fica marcado com uma cruz e continua valendo depois que o cursor sai dela.
        if (perto && !lembrados.some((c) => c[0] === centro[0] && c[1] === centro[1])) { lembrados.push(centro); if (lembrados.length > 4) lembrados.shift(); }
      }
    }
    for (const c of lembrados) tentar(c, "centro");
    for (let i = 0; i < trechos.length; i++)
      for (let j = i + 1; j < trechos.length; j++) {
        const a = trechos[i], b = trechos[j];
        if (a[2] === b[2] && Math.abs(a[3] - b[3]) <= 1) continue; // trechos vizinhos se tocam no vértice
        tentar(cruzar(a[0], a[1], b[0], b[1]), "intersecao");
      }
    return melhor;
  }

  /** O ponto do desenho para o cursor em (x, y) da tela: o ponto de encaixe, se o Encaixe está ligado e há um por perto; senão a
      posição do cursor, presa à horizontal ou à vertical de "base" quando o Ortogonal está ligado. Marca o ponto capturado. */
  function ponto(x, y, base, opcoes) {
    if (!api) return null;
    const achado = encaixe ? procurar(x, y, opcoes) : null;
    marca = achado ? { p: achado.p, tipo: achado.tipo } : null;
    if (achado) return achado.p.slice();
    return restringir(api.world(x, y), base);
  }
  function restringir(p, base) {
    if (ortogonal && pt(base)) return Math.abs(p[0] - base[0]) >= Math.abs(p[1] - base[1]) ? [p[0], base[1]] : [base[0], p[1]];
    return p;
  }
  /** Como "ponto", mas devolve { ponto, tipo } só quando há encaixe (e null quando não há). */
  function achar(x, y, opcoes) {
    if (!api || !encaixe) { marca = null; return null; }
    const achado = procurar(x, y, opcoes);
    marca = achado ? { p: achado.p, tipo: achado.tipo } : null;
    return achado ? { ponto: achado.p.slice(), tipo: achado.tipo } : null;
  }
  function limpar() { marca = null; cursor = null; lembrados = []; }

  // ---------- Seleção ----------
  const principal = () => !!api?.doc() && api.source === "main";
  function selecionadas(capacidade) {
    const d = api.doc(), ids = [];
    if (!d) return ids;
    for (const id of api.selected) { const e = d.byId.get(id); if (e && (!capacidade || e[capacidade])) ids.push(id); }
    return ids;
  }
  // Um bloco é alterado inteiro: a seleção de uma peça dele passa a mostrar o bloco todo (peças e atributos).
  function expandirBlocos() {
    const d = api.doc(), sel = api.selected;
    if (!d || !sel.size) return;
    const blocos = new Set();
    for (const id of sel) { const b = d.byId.get(id)?.bloco; if (b) blocos.add(b); }
    if (!blocos.size) return;
    let mudou = false;
    for (const e of d.data.entidades || []) if (e.bloco && blocos.has(e.bloco) && !sel.has(e.id)) { sel.add(e.id); mudou = true; }
    if (mudou) { api.updateSelection(); api.draw(); }
  }
  // O app resolve a peça de um bloco para o bloco: basta mandar o bloco uma vez.
  function alvos(ids) {
    const d = api.doc(), saida = new Set();
    for (const id of ids) saida.add(d?.byId.get(id)?.bloco || id);
    return [...saida];
  }
  function pronto() {
    if (!api?.doc()) { api?.message("Abra um desenho antes."); return false; }
    if (api.source !== "main") { api.message("Volte ao desenho atual para editar (Página Inicial › Ver revisão)."); return false; }
    return !api.busy;
  }
  function enviar(op, ids, extra) {
    api.action("edicao", ROTULOS[op], { op, ids: ids ? alvos(ids) : [], ...extra });
  }

  // ---------- Barra e diálogo ----------
  const novo = (tag, texto, classe) => { const el = document.createElement(tag); if (texto != null) el.textContent = texto; if (classe) el.className = classe; return el; };
  function botao(texto, dica, aoClicar, classe) {
    const b = novo("button", texto, classe); b.type = "button"; b.title = dica; b.onclick = aoClicar; return b;
  }
  function atualizarBarra() {
    if (!barra) {
      // Mesma caixa da barra de desenho da página (#draftBar), com as cores do tema.
      barra = novo("div"); barra.id = "edicaoBarra"; barra.setAttribute("role", "status");
      barra.style.cssText = "position:absolute;top:9px;left:10px;right:10px;display:flex;gap:5px;align-items:center;flex-wrap:wrap;width:fit-content;max-width:calc(100% - 20px);background:var(--paper);border:1px solid var(--line);padding:5px 8px;border-radius:4px";
      api.canvas.parentElement.append(barra);
    }
    barra.replaceChildren();
    barra.hidden = !ferramenta;
    if (!ferramenta) return;
    const n = alvos(ferramenta.ids).length, quantas = n === 1 ? "1 entidade" : n + " entidades";
    const passo = ferramenta.tipo === "girar" ? "clique no centro do giro" : ferramenta.base ? "clique no destino" : "clique no ponto base";
    barra.append(novo("span", TITULOS[ferramenta.tipo] + " · " + quantas + " · " + passo));
    if (ferramenta.tipo !== "girar") barra.append(botao("Informar deslocamento…", "Digitar o deslocamento em X e em Y, em vez de clicar", abrirDeslocamento));
    barra.append(botao("Cancelar", "Cancelar o comando (Esc)", encerrar));
  }
  function encerrar() {
    if (!ferramenta && !toque) return;
    ferramenta = null; toque = null; cursor = null; marca = null; pendente = null;
    atualizarBarra(); api.report(); api.draw();
  }
  function comecar(tipo) {
    if (!pronto()) return;
    if (ferramenta?.tipo === tipo) { encerrar(); return; }
    expandirBlocos();
    const ids = selecionadas(tipo === "girar" ? "giravel" : "movel");
    if (!ids.length) {
      api.message(api.selected.size
        ? "A seleção não pode ser " + (tipo === "girar" ? "girada" : tipo === "copiar" ? "copiada" : "movida") + ": está em camada travada, em plano inclinado ou é de um tipo que este editor não altera."
        : "Selecione antes as entidades (clique nelas ou arraste uma área).");
      return;
    }
    api.cancelDraft(); api.pan = false;
    ferramenta = { tipo, ids, conj: new Set(ids), base: null };
    cursor = null; marca = null;
    atualizarBarra(); api.report(); api.draw(); api.canvas.focus();
  }
  function abrirDialogo(titulo, dica, campos, rotuloAplicar, aoAplicar) {
    if (!dialogo) { dialogo = novo("dialog"); dialogo.id = "edicaoDialogo"; document.body.append(dialogo); }
    dialogo.onclose = null;
    const form = novo("form"), entradas = [];
    form.append(novo("h2", titulo), novo("p", dica, "hint"));
    for (const [rotulo, valor] of campos) {
      const linha = novo("label", rotulo, "field"), entrada = novo("input");
      entrada.type = "number"; entrada.step = "any"; entrada.required = true; entrada.value = valor;
      entrada.oninput = () => entradas[0].setCustomValidity("");
      linha.append(entrada); form.append(linha); entradas.push(entrada);
    }
    const acoes = novo("div", null, "actions"), aplicar = novo("button", rotuloAplicar, "primary");
    acoes.append(aplicar, botao("Cancelar", "Fechar sem alterar o desenho", () => dialogo.close()));
    form.append(acoes);
    form.onsubmit = (ev) => {
      ev.preventDefault();
      const valores = entradas.map((e) => e.valueAsNumber);
      const erro = valores.every(Number.isFinite) ? aoAplicar(valores) : "Informe números.";
      if (erro) { entradas[0].setCustomValidity(erro); entradas[0].reportValidity(); return; }
      dialogo.close();
    };
    dialogo.replaceChildren(form);
    dialogo.showModal(); entradas[0].focus(); entradas[0].select();
  }
  function abrirDeslocamento() {
    const f = ferramenta;
    if (!f || f.tipo === "girar" || api.busy) return;
    const unidade = api.doc()?.data.unidade;
    abrirDialogo(TITULOS[f.tipo], "Informe os deslocamentos nas unidades do desenho (" + (UNIDADES[unidade] || "unidade não informada") + ").",
      [["Deslocamento em X", "0"], ["Deslocamento em Y", "0"]], TITULOS[f.tipo], ([dx, dy]) => {
        if (dx === 0 && dy === 0) return "Informe um deslocamento diferente de zero.";
        encerrar(); enviar(f.tipo, f.ids, { dx, dy });
        return null;
      });
  }
  function abrirAngulo() {
    const f = ferramenta;
    if (!f || f.tipo !== "girar" || !pt(f.base)) return;
    abrirDialogo("Girar", "Ângulo em graus: positivo gira no sentido anti-horário; negativo, no horário.", [["Ângulo", "90"]], "Girar", ([graus]) => {
      if (graus % 360 === 0) return "Informe um ângulo diferente de zero e de voltas inteiras.";
      encerrar(); enviar("girar", f.ids, { cx: f.base[0], cy: f.base[1], graus });
      return null;
    });
    // Fechado sem girar: o comando termina (o centro já não está marcado).
    dialogo.onclose = () => { dialogo.onclose = null; encerrar(); };
  }

  // ---------- Comandos da faixa ----------
  // Um comando que altera o desenho encerra a medição em andamento (cad-exibir.js), como qualquer outro comando da faixa;
  // Encaixe e Ortogonal não: valem durante a medição.
  function avisarExibir(id) {
    try { globalThis.CadExibir?.comando?.(id); } catch { /* a medição segue como estava */ }
  }
  /** Chamado pela página, antes de CadExibir.comando, para todo comando da faixa. Devolve true quando o comando é desta parte. */
  function comando(id) {
    if (!api) return false;
    if (ALTERAM.has(id)) avisarExibir(id);
    switch (id) {
      case "editar.encaixe":
        encaixe = !encaixe; if (!encaixe) { marca = null; lembrados = []; }
        guardar(); api.draw();
        api.message(encaixe ? "Encaixe ligado: o clique se prende a extremidades, pontos médios, interseções e centros (F3)." : "Encaixe desligado (F3).");
        return true;
      case "editar.ortogonal":
        ortogonal = !ortogonal; guardar(); api.draw();
        api.message(ortogonal ? "Ortogonal ligado: o segundo ponto fica na horizontal ou na vertical do primeiro (F8)." : "Ortogonal desligado (F8).");
        return true;
      case "editar.desfazer":
      case "editar.refazer":
        if (pronto()) { encerrar(); api.cancelDraft(); enviar(id.slice(7)); }
        return true;
      case "editar.excluir": {
        if (!pronto()) return true;
        encerrar(); expandirBlocos();
        const ids = selecionadas("excluivel");
        if (ids.length) enviar("excluir", ids);
        else api.message(api.selected.size ? "A seleção não pode ser excluída: está em camada travada ou é uma janela de layout." : "Selecione antes as entidades a excluir.");
        return true;
      }
      case "moverEntidade": comecar("mover"); return true;
      case "editar.copiar": comecar("copiar"); return true;
      case "editar.girar": comecar("girar"); return true;
    }
    if (ferramenta && !MANTEM.has(id)) encerrar();
    return false;
  }

  /** O que a faixa do app usa para habilitar e ligar os comandos de edição (vai dentro do "estado" da página). */
  function estado() {
    let movel = false, giravel = false, excluivel = false;
    const d = api?.doc();
    if (d && api.source === "main")
      for (const id of api.selected) {
        const e = d.byId.get(id);
        if (!e) continue;
        movel ||= !!e.movel; giravel ||= !!e.giravel; excluivel ||= !!e.excluivel;
        if (movel && giravel && excluivel) break;
      }
    return { encaixe, ortogonal, ferramenta: ferramenta?.tipo || null, movel, giravel, excluivel };
  }

  // ---------- Mouse ----------
  function soltarCaptura(ev) {
    try { if (api.canvas.hasPointerCapture(ev.pointerId)) api.canvas.releasePointerCapture(ev.pointerId); } catch { /* sem captura */ }
  }
  function aoApertar(ev) {
    if (!api?.doc() || ev.button !== 0 || globalThis.CadAssistente?.marcando) return;
    if (ferramenta) {
      if (api.pan) return; // com Mover vista ligado, o arrasto continua movendo a vista
      toque = { x: ev.offsetX, y: ev.offsetY };
      api.canvas.focus();
      try { api.canvas.setPointerCapture(ev.pointerId); } catch { /* sem captura */ }
      ev.stopImmediatePropagation(); ev.preventDefault();
      return;
    }
    // Mover arrastando: o arrasto começa sobre uma entidade já selecionada.
    if (api.busy || api.source !== "main" || api.draft || api.picking || api.pan || ev.ctrlKey || ev.shiftKey || !api.selected.size) return;
    let alvo = null;
    try { alvo = api.pickAt(ev.offsetX, ev.offsetY, false); } catch { alvo = null; }
    if (!alvo || Array.isArray(alvo) || !api.selected.has(alvo.id) || !alvo.movel) return;
    arrasto = { x: ev.offsetX, y: ev.offsetY, alvo, moveu: false, base: null, ids: null, conj: null, d: [0, 0] };
    api.canvas.focus();
    try { api.canvas.setPointerCapture(ev.pointerId); } catch { /* sem captura */ }
    ev.stopImmediatePropagation();
  }
  function aoMover(ev) {
    if (!api) return;
    if (arrasto) {
      ev.stopImmediatePropagation();
      if (!arrasto.moveu) {
        if (Math.hypot(ev.offsetX - arrasto.x, ev.offsetY - arrasto.y) <= 4) return;
        expandirBlocos();
        arrasto.ids = selecionadas("movel"); arrasto.conj = new Set(arrasto.ids);
        // O ponto pego é o de encaixe mais perto de onde o arrasto começou: uma extremidade pode ser levada até outra.
        arrasto.base = (encaixe ? procurar(arrasto.x, arrasto.y)?.p : null) || api.world(arrasto.x, arrasto.y);
        arrasto.moveu = true; api.canvas.style.cursor = "move"; api.report();
      }
      const p = ponto(ev.offsetX, ev.offsetY, arrasto.base, { ignorar: arrasto.conj });
      arrasto.d = [p[0] - arrasto.base[0], p[1] - arrasto.base[1]];
      api.draw();
      return;
    }
    if (toque) { ev.stopImmediatePropagation(); return; }
    // O marcador do encaixe acompanha o cursor nos comandos desta parte e ao marcar pontos de uma conferência.
    if (!ferramenta && !(api.picking && !api.draft)) return;
    pendente = [ev.offsetX, ev.offsetY];
    if (quadro) return;
    quadro = requestAnimationFrame(() => {
      quadro = 0;
      if (!pendente || !api.doc()) return;
      const [x, y] = pendente; pendente = null;
      if (ferramenta) cursor = ponto(x, y, ferramenta.base, ferramenta.tipo === "mover" && ferramenta.base ? { ignorar: ferramenta.conj } : undefined);
      else if (api.picking) ponto(x, y);
      else return;
      api.draw();
    });
  }
  function aoSoltar(ev) {
    if (!api) return;
    if (arrasto) {
      ev.stopImmediatePropagation(); soltarCaptura(ev);
      const a = arrasto; arrasto = null;
      api.canvas.style.cursor = "crosshair";
      if (!a.moveu) {
        // Clique simples numa entidade já selecionada: a seleção passa a ser só ela, como na página.
        api.selected.clear(); api.selected.add(a.alvo.id); api.updateSelection(); api.draw();
        return;
      }
      const p = ponto(ev.offsetX, ev.offsetY, a.base, { ignorar: a.conj });
      const dx = p[0] - a.base[0], dy = p[1] - a.base[1];
      marca = null; api.report(); api.draw();
      if ((dx !== 0 || dy !== 0) && a.ids.length && pronto()) enviar("mover", a.ids, { dx, dy });
      return;
    }
    if (!toque) return;
    ev.stopImmediatePropagation(); soltarCaptura(ev);
    const t = toque; toque = null;
    if (!ferramenta || Math.hypot(ev.offsetX - t.x, ev.offsetY - t.y) > 4) return;
    const f = ferramenta, x = ev.offsetX, y = ev.offsetY;
    if (f.tipo === "girar") { f.base = ponto(x, y); marca = null; api.draw(); abrirAngulo(); return; }
    if (!f.base) { f.base = ponto(x, y); cursor = f.base.slice(); atualizarBarra(); api.draw(); return; }
    const p = ponto(x, y, f.base, f.tipo === "mover" ? { ignorar: f.conj } : undefined);
    const dx = p[0] - f.base[0], dy = p[1] - f.base[1];
    if (dx === 0 && dy === 0) { api.message("O destino coincide com o ponto base. Clique em outro ponto."); return; }
    encerrar(); enviar(f.tipo, f.ids, { dx, dy });
  }
  function aoCancelarPonteiro() {
    if (!arrasto && !toque) return;
    arrasto = null; toque = null; marca = null;
    api.canvas.style.cursor = "crosshair"; api.report(); api.draw();
  }

  // ---------- Desenho por cima da página ----------
  function tracar(ctx, pontos, fechar) {
    let aberto = false;
    ctx.beginPath();
    for (const p of pontos) {
      if (!pt(p)) continue;
      const [x, y] = api.screen(p);
      if (aberto) ctx.lineTo(x, y); else { ctx.moveTo(x, y); aberto = true; }
    }
    if (aberto && fechar) ctx.closePath();
    ctx.stroke();
  }
  // A prévia do que está sendo movido ou copiado: os contornos da seleção, tracejados, no destino.
  function previa(ctx, ids, dx, dy) {
    const d = api.doc(), s = api.view.s;
    if (!d) return;
    ctx.save();
    ctx.translate(dx * s, -dy * s);
    ctx.strokeStyle = api.palette.sel; ctx.lineWidth = 1.2; ctx.setLineDash([5, 3]);
    let n = 0;
    for (const id of ids) {
      const e = d.byId.get(id);
      if (!e || e.layout !== api.layout) continue;
      if (++n > 800) break;
      const ps = e.pontos || [];
      if (e.aneis) for (const anel of e.aneis) tracar(ctx, anel, true);
      else if (ps.length > 1) tracar(ctx, ps, !!e.fechada);
      else if (pt(ps[0])) { const [x, y] = api.screen(ps[0]); ctx.strokeRect(x - 3, y - 3, 6, 6); }
    }
    ctx.restore();
  }
  function cruz(ctx, p, r) {
    const [x, y] = api.screen(p);
    ctx.beginPath(); ctx.moveTo(x - r, y); ctx.lineTo(x + r, y); ctx.moveTo(x, y - r); ctx.lineTo(x, y + r); ctx.stroke();
  }
  function pintarMarca(ctx) {
    const [x, y] = api.screen(marca.p), r = 6, cores = api.palette;
    ctx.lineWidth = 2; ctx.strokeStyle = cores.sel; ctx.setLineDash([]);
    ctx.beginPath();
    if (marca.tipo === "meio") { ctx.moveTo(x, y - r); ctx.lineTo(x + r, y + r * 0.8); ctx.lineTo(x - r, y + r * 0.8); ctx.closePath(); }
    else if (marca.tipo === "intersecao") { ctx.moveTo(x - r, y - r); ctx.lineTo(x + r, y + r); ctx.moveTo(x + r, y - r); ctx.lineTo(x - r, y + r); }
    else if (marca.tipo === "centro") ctx.arc(x, y, r, 0, 2 * Math.PI);
    else ctx.rect(x - r, y - r, 2 * r, 2 * r);
    ctx.stroke();
    // O nome do ponto capturado, sobre o fundo do desenho para ficar legível em cima dos traços.
    const texto = NOMES[marca.tipo] || "";
    ctx.font = FONTE;
    const largura = ctx.measureText(texto).width;
    ctx.globalAlpha = 0.88; ctx.fillStyle = cores.canvas; ctx.fillRect(x + 10, y + 8, largura + 8, 16);
    ctx.globalAlpha = 1; ctx.fillStyle = cores.ink; ctx.fillText(texto, x + 14, y + 20);
  }
  /** Chamado pela página no fim de cada repintura. */
  function pintar(ctx) {
    if (!api || !api.doc()) return;
    // Só nos comandos desta parte e nos de desenho e de marcar pontos da página; a medição (cad-exibir.js) desenha a própria marca.
    const emUso = !!ferramenta || !!arrasto?.moveu || !!api.draft || !!api.picking;
    if (!emUso) return;
    ctx.save();
    try {
      ctx.setLineDash([]);
      if (arrasto?.moveu) previa(ctx, arrasto.ids, arrasto.d[0], arrasto.d[1]);
      else if (ferramenta?.base && ferramenta.tipo !== "girar" && pt(cursor)) {
        previa(ctx, ferramenta.ids, cursor[0] - ferramenta.base[0], cursor[1] - ferramenta.base[1]);
        ctx.strokeStyle = api.palette.sel; ctx.lineWidth = 1; ctx.setLineDash([2, 3]);
        tracar(ctx, [ferramenta.base, cursor], false);
      }
      ctx.setLineDash([]); ctx.strokeStyle = api.palette.sel;
      if (ferramenta?.base) { ctx.lineWidth = 2; cruz(ctx, ferramenta.base, 7); }
      if (encaixe && emUso) { ctx.lineWidth = 1; for (const c of lembrados) cruz(ctx, c, 4); }
      if (marca) pintarMarca(ctx);
    } finally { ctx.restore(); }
  }

  // ---------- Mensagens do app e teclado ----------
  function aoReceber(m) {
    if (!m || typeof m !== "object") return;
    // Outro desenho, outro layout ou o desenho alterado: o comando em andamento e os centros lembrados deixam de valer.
    if (m.tipo === "documento" || m.tipo === "fechado" || m.tipo === "revisao") { lembrados = []; marca = null; arrasto = null; if (ferramenta) encerrar(); return; }
    if (m.tipo !== "edicao") return;
    const d = api.doc();
    if (d && api.source === "main" && Array.isArray(m.selecionar)) {
      const quais = new Set(m.selecionar), sel = api.selected;
      sel.clear();
      if (quais.size) for (const e of api.contents()) if (quais.has(e.id) || (e.bloco && quais.has(e.bloco))) sel.add(e.id);
      api.updateSelection(); api.draw();
    }
    if (m.mensagem) api.message(m.mensagem + " Use Salvar cópia… para gravar.");
  }
  function aoTeclar(ev) {
    if (!api || ev.target?.matches?.("input,select,textarea") || document.querySelector("dialog[open]")) return;
    const tecla = ev.key.length === 1 ? ev.key.toLowerCase() : ev.key, ctrl = ev.ctrlKey && !ev.altKey;
    if (tecla === "Escape") { if (ferramenta || arrasto) { arrasto = null; api.canvas.style.cursor = "crosshair"; encerrar(); api.draw(); } return; }
    let id = null;
    if (ctrl && !ev.shiftKey && tecla === "z") id = "editar.desfazer";
    else if (ctrl && (tecla === "y" || (ev.shiftKey && tecla === "z"))) id = "editar.refazer";
    else if (!ctrl && !ev.altKey && tecla === "Delete" && api.selected.size) id = "editar.excluir";
    else if (!ctrl && !ev.altKey && tecla === "F8") id = "editar.ortogonal";
    else if (!ctrl && !ev.altKey && !ev.shiftKey && tecla === "F3") id = "editar.encaixe";
    if (!id || !api.doc()) return;
    ev.preventDefault();
    comando(id); api.report();
  }

  /** A página entrega aqui o acesso ao seu estado (documento, vista, seleção, envio de mensagens). */
  function iniciar(interfaceDaPagina) {
    if (api || !interfaceDaPagina) return;
    api = interfaceDaPagina;
    const tela = api.canvas;
    // Na fase de captura: estes tratadores vêm antes dos da página e ficam com o clique só quando ele é desta parte.
    tela.addEventListener("pointerdown", aoApertar, true);
    tela.addEventListener("pointermove", aoMover, true);
    tela.addEventListener("pointerup", aoSoltar, true);
    tela.addEventListener("pointercancel", aoCancelarPonteiro, true);
    tela.addEventListener("pointerleave", () => { if (marca && !arrasto) { marca = null; api.draw(); } });
    document.addEventListener("keydown", aoTeclar);
    api.bridge?.addEventListener("message", (e) => { try { aoReceber(e.data); } catch (erro) { console.error(erro); } });
    api.report(true);
  }

  globalThis.CadEdicao = { iniciar, comando, estado, pintar, encerrar };
  globalThis.cadEncaixe = {
    ponto, achar, limpar, restringir,
    get ativo() { return encaixe; },
    get ortogonal() { return ortogonal; },
  };
  if (typeof module !== "undefined" && module.exports) module.exports = { CadEdicao: globalThis.CadEdicao, cadEncaixe: globalThis.cadEncaixe };
})();
