/* Exibir do CAD: camadas, medição de distância e de área, propriedades da seleção e exportação da vista.
   A página (cad.html) carrega este arquivo antes do seu script e chama CadExibir.iniciar(api) com o acesso ao seu estado.
   Daí em diante ela consulta CadExibir.filtrar e CadExibir.ocultas (camadas desligadas), CadExibir.pintar (medição sobre o
   desenho) e CadExibir.comando (comandos "exibir.*" e "propriedades" da faixa do app). Nada aqui altera o desenho: camadas
   desligadas, medidas e imagens exportadas não entram em "Salvar cópia". */
(() => {
  "use strict";

  const SIGLAS = { Meters: "m", Millimeters: "mm", Centimeters: "cm", Decimeters: "dm", Kilometers: "km", Inches: "pol", Feet: "pés" };
  // Nome no painel, no singular e no plural (nos totais de várias entidades).
  const TIPOS = {
    linha: ["Linha", "linha", "linhas"],
    polilinha: ["Polilinha", "polilinha", "polilinhas"],
    circulo: ["Círculo", "círculo", "círculos"],
    arco: ["Arco", "arco", "arcos"],
    elipse: ["Elipse", "elipse", "elipses"],
    spline: ["Spline", "spline", "splines"],
    texto: ["Texto", "texto", "textos"],
    cota: ["Cota", "cota", "cotas"],
    hachura: ["Hachura", "hachura", "hachuras"],
    viewport: ["Janela de layout", "janela de layout", "janelas de layout"],
    ponto: ["Ponto", "ponto", "pontos"],
    guia: ["Linha de chamada", "linha de chamada", "linhas de chamada"],
    face: ["Face 3D", "face 3D", "faces 3D"],
    solido: ["Sólido 2D", "sólido 2D", "sólidos 2D"],
  };
  const COTAS = {
    linear: "linear", alinhada: "alinhada", radial: "radial", diametro: "de diâmetro", angular: "angular",
    ordenada: "ordenada", comprimentoArco: "de comprimento de arco",
  };
  // Comandos da faixa que não encerram uma medição em andamento (só mexem na vista ou na seleção).
  const MANTEM_MEDIDA = new Set(["moverVista", "enquadrar", "aproximar", "afastar", "layout", "limparSelecao"]);
  const FONTE = '"Segoe UI Variable Text","Segoe UI",sans-serif';
  // A exportação para impressão conserva papel branco e traços escuros, independentemente das cores das camadas na tela.
  const CORES_IMPRESSAO = { traco: "#111111", linha: "#226840", fundo: "#ffffff", texto: "#111111" };
  const A4 = [297, 210], MARGEM_MM = 8;

  let api = null;
  const hidden = new Set();
  let versao = 0, cache = { src: null, len: 0, versao: -1, out: null };
  let infoCamadas = new Map();
  let medida = null, cursor = null, toque = null, quadroCursor = 0, posCursor = null;
  const paineis = { camadas: false, propriedades: false };
  let secCamadas = null, secProps = null, barra = null, estiloPagina = null;
  let filtroCamadas = "", ultimoEstado = "", chaveDoc = "", chaveSel = "", agendado = 0;
  const sujo = { camadas: false, props: false, barra: false };
  let janelasCache = { src: null, len: 0, lista: [] };

  // ---------- Geometria ----------
  const pt = (p) => Array.isArray(p) && Number.isFinite(p[0]) && Number.isFinite(p[1]);
  const chave = (nome) => String(nome ?? "0").toUpperCase();
  const dist = (a, b) => Math.hypot(b[0] - a[0], b[1] - a[1]);
  function comprimento(ps, fechada) {
    let total = 0;
    for (let i = 1; i < ps.length; i++) total += dist(ps[i - 1], ps[i]);
    if (fechada && ps.length > 2) total += dist(ps.at(-1), ps[0]);
    return total;
  }
  // Triângulos relativos ao primeiro vértice: sem cancelamento em coordenadas UTM.
  function areaPoligono(ps) {
    if (ps.length < 3) return 0;
    let a = 0;
    const o = ps[0];
    for (let i = 1; i + 1 < ps.length; i++)
      a += ((ps[i][0] - o[0]) * (ps[i + 1][1] - o[1]) - (ps[i][1] - o[1]) * (ps[i + 1][0] - o[0])) / 2;
    return Math.abs(a);
  }
  function dentro(p, anel) {
    let d = false;
    for (let i = 0, j = anel.length - 1; i < anel.length; j = i++) {
      const a = anel[i], b = anel[j];
      if (a[1] > p[1] !== b[1] > p[1] && p[0] < ((b[0] - a[0]) * (p[1] - a[1])) / (b[1] - a[1]) + a[0]) d = !d;
    }
    return d;
  }
  // Hachura com ilhas: um anel dentro de um número ímpar de outros é furo.
  function areaAneis(aneis) {
    const rs = aneis.map((r) => r.filter(pt)).filter((r) => r.length >= 3);
    let total = 0;
    rs.forEach((r, i) => {
      let nivel = 0;
      rs.forEach((o, j) => { if (i !== j && dentro(r[0], o)) nivel++; });
      total += (nivel % 2 ? -1 : 1) * areaPoligono(r);
    });
    return Math.max(0, total);
  }
  function caixa(ps) {
    let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
    for (const p of ps) if (pt(p)) { x0 = Math.min(x0, p[0]); x1 = Math.max(x1, p[0]); y0 = Math.min(y0, p[1]); y1 = Math.max(y1, p[1]); }
    return Number.isFinite(x0) ? [x0, y0, x1, y1] : null;
  }
  const cruza = (a, b) => a && b && a[2] >= b[0] && a[0] <= b[2] && a[3] >= b[1] && a[1] <= b[3];
  const contornoFechado = (e) => !!e && ((e.tipo === "hachura" && e.aneis?.length > 0)
    || (e.fechada && e.tipo !== "viewport" && (e.pontos || []).filter(pt).length >= 3));

  /** Comprimento de uma entidade aberta; área e perímetro de uma fechada; null para texto, cota, ponto e janela de layout. */
  function medirEntidade(e) {
    const ps = (e.pontos || []).filter(pt);
    if (e.tipo === "hachura" && e.aneis?.length) {
      const rs = e.aneis.map((r) => r.filter(pt));
      return { fechada: true, area: areaAneis(rs), perimetro: rs.reduce((t, r) => t + comprimento(r, true), 0) };
    }
    if (["texto", "cota", "ponto", "viewport"].includes(e.tipo) || ps.length < 2) return null;
    if (e.fechada && ps.length >= 3) {
      const area = Number.isFinite(e.area) ? e.area : areaPoligono(ps);
      let perimetro = comprimento(ps, true);
      if (e.tipo === "circulo" && area > 0) {
        // O círculo chega como polígono: o perímetro exato sai do raio (da área calculada pelo app).
        const b = caixa(ps), w = b[2] - b[0], h = b[3] - b[1];
        if (Math.abs(w - h) <= 1e-3 * Math.max(w, h)) perimetro = 2 * Math.sqrt(Math.PI * area);
      }
      return { fechada: true, area, perimetro };
    }
    return { fechada: false, comprimento: comprimento(ps, false) };
  }

  // ---------- Unidades ----------
  const num = (v, min, max) => Number(v).toLocaleString("pt-BR", { minimumFractionDigits: min, maximumFractionDigits: Math.max(min, max) });
  function janelas() {
    const es = api.doc()?.byLayout.get(api.layout) || [];
    if (janelasCache.src !== es || janelasCache.len !== es.length)
      janelasCache = { src: es, len: es.length, lista: es.filter((e) => e.tipo === "viewport" && e.fatorViewport > 0) };
    return janelasCache.lista;
  }
  // A menor janela de layout que contém todos os pontos: por ela a medida na folha vira medida no modelo.
  function janelaDe(pontos) {
    const d = api.doc();
    let melhor = null, menor = Infinity;
    for (const e of janelas()) {
      if (hidden.has(chave(e.camada))) continue;
      const b = d.boxes.get(e.id);
      if (!b || !pontos.every((p) => p[0] >= b[0] && p[0] <= b[2] && p[1] >= b[1] && p[1] <= b[3])) continue;
      const a = (b[2] - b[0]) * (b[3] - b[1]);
      if (a < menor) { menor = a; melhor = e; }
    }
    return melhor;
  }
  /** Como exibir uma medida tirada nesses pontos: no Model, as unidades do desenho (e metros, se o desenho informa); numa folha,
      a medida do modelo quando os pontos estão dentro de uma janela de layout, senão as unidades da folha. */
  function unidades(pontos) {
    const dados = api.doc()?.data || {};
    const metros = dados.metrosPorUnidade > 0 ? dados.metrosPorUnidade : null, sigla = SIGLAS[dados.unidade] || null;
    if (api.layout === "Model") return { k: 1, metros, sigla, nota: "", papel: false };
    const j = pontos?.length ? janelaDe(pontos) : null;
    if (j) return { k: 1 / j.fatorViewport, metros, sigla, papel: false,
      nota: " no modelo (" + (j.escalaViewport > 0 ? "janela em 1:" + num(j.escalaViewport, 0, 2) : "pela janela de layout") + ")" };
    return { k: 1, metros: null, sigla: null, nota: "", papel: true };
  }
  function textoComprimento(v, u, semNota) {
    v *= u.k;
    const nota = semNota ? "" : u.nota;
    if (u.metros) return num(v * u.metros, 2, 3) + " m" + (u.sigla && u.sigla !== "m" ? " (" + num(v, 0, 3) + " " + u.sigla + ")" : "") + nota;
    return num(v, 0, 4) + (u.papel ? " un. da folha" : " un. do desenho") + nota;
  }
  function textoArea(v, u, semNota) {
    v *= u.k * u.k;
    const nota = semNota ? "" : u.nota;
    if (u.metros) return num(v * u.metros * u.metros, 2, 2) + " m²" + (u.sigla && u.sigla !== "m" ? " (" + num(v, 0, 2) + " " + u.sigla + "²)" : "") + nota;
    return num(v, 0, 4) + (u.papel ? " un.² da folha" : " un.² do desenho") + nota;
  }
  const coord = (p) => num(p[0], 0, 4) + "; " + num(p[1], 0, 4);

  // ---------- Camadas ----------
  const visivel = e => !hidden.has(chave(e.camada));
  // O enquadramento inicial já precisa usar as camadas do novo arquivo.
  function limparCamadas() {
    hidden.clear();
    versao++;
    cache = { src: null, len: 0, versao: -1, out: null };
    infoCamadas = new Map();
    filtroCamadas = "";
    if (secCamadas) secCamadas.querySelector("[data-filtro] input").value = "";
    enviarEstado();
  }
  /** As entidades sem as das camadas desligadas. A página desenha, seleciona e enquadra só o que sai daqui. */
  function filtrar(es) {
    if (!hidden.size || !Array.isArray(es)) return es;
    if (cache.src !== es || cache.len !== es.length || cache.versao !== versao)
      cache = { src: es, len: es.length, versao, out: es.filter(visivel) };
    return cache.out;
  }
  /** Os nomes (em maiúsculas) das camadas desligadas: a página os soma às camadas congeladas de cada janela de layout. */
  const ocultas = () => [...hidden];

  function el(tag, texto, classe) {
    const e = document.createElement(tag);
    if (texto != null) e.textContent = texto;
    if (classe) e.className = classe;
    return e;
  }
  function botao(texto, dica, acao) {
    const b = el("button", texto);
    b.type = "button"; b.title = dica; b.onclick = acao;
    return b;
  }

  function listarCamadas() {
    const d = api.doc(), mapa = new Map();
    if (d) for (const [nomeLayout, es] of d.byLayout) {
      const aqui = nomeLayout === api.layout;
      for (const e of es) {
        const k = chave(e.camada);
        let c = mapa.get(k);
        if (!c) mapa.set(k, (c = { chave: k, nome: String(e.camada ?? "0"), aqui: 0, total: 0 }));
        c.total++;
        if (aqui) c.aqui++;
      }
    }
    // As camadas que o arquivo traz desligadas ou congeladas não chegam ao visor: aparecem só para o usuário saber que existem.
    if (d && api.source === "main") for (const [k, info] of infoCamadas)
      if (!mapa.has(k) && (info.desligada || info.congelada))
        mapa.set(k, { chave: k, nome: info.nome, aqui: 0, total: 0, arquivo: info.desligada ? "Desligada no arquivo" : "Congelada no arquivo" });
    return [...mapa.values()].sort((a, b) => a.nome.localeCompare(b.nome, "pt-BR", { numeric: true, sensitivity: "base" }));
  }

  function resumoCamadas() {
    if (!secCamadas) return;
    const linhas = [...secCamadas.querySelectorAll("li[data-chave]")].filter((li) => !li.dataset.arquivo);
    const fora = linhas.filter((li) => hidden.has(li.dataset.chave)).length;
    const resumo = secCamadas.querySelector("[data-resumo]");
    resumo.textContent = !api.doc() ? "Abra um desenho para ver as camadas."
      : !linhas.length ? "Este desenho não tem entidades em camadas."
      : linhas.length + (linhas.length === 1 ? " camada" : " camadas") + " · "
        + (fora === 0 ? "todas ligadas" : fora === 1 ? "1 desligada" : fora + " desligadas")
        + ". As desligadas não são desenhadas nem selecionáveis; o arquivo não muda.";
    for (const li of linhas) {
      const caixaMarca = li.querySelector("input"), ligada = !hidden.has(li.dataset.chave);
      if (caixaMarca.checked !== ligada) caixaMarca.checked = ligada;
      li.classList.toggle("desligada", !ligada);
    }
  }

  function aplicarFiltroCamadas() {
    const termo = filtroCamadas.trim().toUpperCase();
    for (const li of secCamadas.querySelectorAll("li[data-chave]")) li.hidden = !!termo && !li.dataset.chave.includes(termo);
  }

  function montarCamadas() {
    if (!secCamadas || !paineis.camadas) return;
    const lista = secCamadas.querySelector("ul"), campo = secCamadas.querySelector("[data-filtro]"), camadas = listarCamadas();
    lista.replaceChildren();
    campo.hidden = camadas.length <= 10;
    if (campo.hidden) { filtroCamadas = ""; campo.querySelector("input").value = ""; }
    secCamadas.querySelector("[data-acoes]").hidden = !camadas.some((c) => !c.arquivo);
    lista.hidden = !camadas.length;
    for (const c of camadas) {
      const li = el("li"), rotulo = el("label"), marca = el("input"), cor = el("span", null, "exibir-cor");
      li.dataset.chave = c.chave;
      marca.type = "checkbox";
      const info = infoCamadas.get(c.chave);
      if (info?.cor) cor.style.background = info.cor; else cor.classList.add("sem-cor");
      cor.title = info?.cor ? "Cor da camada no arquivo" : "Cor da camada não informada";
      if (c.arquivo) {
        li.dataset.arquivo = "1"; li.classList.add("desligada");
        marca.disabled = true;
        rotulo.title = c.arquivo + ": as entidades desta camada não foram carregadas.";
        rotulo.append(marca, cor, el("span", c.nome, "exibir-nome"), el("small", c.arquivo.toLowerCase()));
      } else {
        marca.checked = !hidden.has(c.chave);
        marca.setAttribute("aria-label", "Exibir a camada " + c.nome);
        marca.onchange = () => { if (marca.checked) hidden.delete(c.chave); else hidden.add(c.chave); aplicarCamadas(); };
        rotulo.title = c.nome + " · " + c.aqui + " entidade(s) neste layout" + (c.total !== c.aqui ? ", " + c.total + " no desenho" : "");
        // Numa folha, as janelas mostram o Model: a contagem que interessa ali é a do desenho inteiro.
        rotulo.append(marca, cor, el("span", c.nome, "exibir-nome"), el("small", num(api.layout === "Model" ? c.aqui : c.total, 0, 0)));
      }
      li.append(rotulo);
      lista.append(li);
    }
    aplicarFiltroCamadas();
    resumoCamadas();
  }

  // Ligar ou desligar vale para as camadas listadas (com o filtro, só as que ele mostra).
  function marcarCamadas(modo) {
    for (const li of secCamadas.querySelectorAll("li[data-chave]")) {
      if (li.hidden || li.dataset.arquivo) continue;
      const k = li.dataset.chave, ligar = modo === "todas" || (modo === "inverter" && hidden.has(k));
      if (ligar) hidden.delete(k); else hidden.add(k);
    }
    aplicarCamadas();
  }

  function aplicarCamadas() {
    versao++;
    globalThis.cadEncaixe?.limpar();
    const d = api.doc(), selecao = api.selected;
    let mudou = false;
    if (d && hidden.size && selecao) for (const id of [...selecao]) {
      const e = d.byId.get(id);
      if (e && hidden.has(chave(e.camada))) { selecao.delete(id); mudou = true; }
    }
    if (medida?.contorno && hidden.has(chave(medida.contorno.camada))) medida.contorno = null;
    // Uma camada pode conter a janela que define a escala da medida na folha.
    if (medida) atualizarBarra();
    if (mudou) api.updateSelection();
    resumoCamadas();
    api.draw();
    enviarEstado();
  }

  // ---------- Propriedades ----------
  function linhaProp(dl, nome, valor) {
    if (valor == null || valor === "") return;
    dl.append(el("dt", nome), el("dd", String(valor)));
  }
  const nomeTipo = (e) => {
    const base = TIPOS[e.tipo]?.[0] || e.tipo || "Entidade";
    if (e.tipo === "cota") return base + (COTAS[e.tipoCota] ? " " + COTAS[e.tipoCota] : "");
    if (e.tipo === "polilinha") return base + (e.fechada ? " fechada" : " aberta");
    return base;
  };
  const graus = (rad) => num((rad * 180) / Math.PI, 0, 2) + "°";

  function propriedadesDeUma(e, dl, u) {
    const ps = (e.pontos || []).filter(pt), g = medirEntidade(e), b = api.doc().boxes.get(e.id);
    linhaProp(dl, "Tipo", nomeTipo(e));
    linhaProp(dl, "Camada", e.camada);
    linhaProp(dl, "Layout", e.layout);
    linhaProp(dl, "Identificador", "#" + e.id);
    if (e.tipo === "texto") {
      linhaProp(dl, "Texto", (e.texto || "").slice(0, 400));
      if (e.alturaTexto > 0) linhaProp(dl, "Altura", textoComprimento(e.alturaTexto, u));
      if (e.rotacao) linhaProp(dl, "Rotação", graus(e.rotacao));
      if (ps[0]) linhaProp(dl, "Inserção (X; Y)", coord(ps[0]));
    } else if (e.tipo === "cota") {
      linhaProp(dl, "Texto exibido", String(api.label?.(e) ?? e.texto ?? "").slice(0, 400));
      if (Number.isFinite(e.medida) && !e.unidadeCotaLocal && e.tipoCota !== "angular")
        linhaProp(dl, "Valor medido", num(e.medida * (e.fatorCota ?? 1), 0, Math.min(10, Math.max(0, e.precisao ?? 2))));
      if (e.texto) linhaProp(dl, "Texto digitado", e.texto.slice(0, 400));
      const def = (e.pontosCota || []).filter(pt);
      if (def.length >= 2 && ["linear", "alinhada"].includes(e.tipoCota)) {
        linhaProp(dl, "1º ponto (X; Y)", coord(def[0]));
        linhaProp(dl, "2º ponto (X; Y)", coord(def[1]));
        linhaProp(dl, "Distância entre os pontos", textoComprimento(dist(def[0], def[1]), u));
      }
    } else if (e.tipo === "viewport") {
      if (e.escalaViewport > 0) linhaProp(dl, "Escala", "1:" + num(e.escalaViewport, 0, 2));
      if (b) linhaProp(dl, "Largura × altura", num(b[2] - b[0], 0, 3) + " × " + num(b[3] - b[1], 0, 3) + " un. da folha");
      if (pt(e.centroModelo)) linhaProp(dl, "Centro no modelo (X; Y)", coord(e.centroModelo));
    } else if (e.tipo === "ponto") {
      if (ps[0]) linhaProp(dl, "Posição (X; Y)", coord(ps[0]));
    }
    if (g?.fechada) {
      linhaProp(dl, "Área", textoArea(g.area, u));
      linhaProp(dl, "Perímetro", textoComprimento(g.perimetro, u));
    } else if (g) linhaProp(dl, "Comprimento", textoComprimento(g.comprimento, u));
    if (e.tipo === "linha" && ps.length === 2) {
      linhaProp(dl, "Início (X; Y)", coord(ps[0]));
      linhaProp(dl, "Fim (X; Y)", coord(ps[1]));
      linhaProp(dl, "ΔX; ΔY", coord([ps[1][0] - ps[0][0], ps[1][1] - ps[0][1]]));
      linhaProp(dl, "Ângulo", graus(Math.atan2(ps[1][1] - ps[0][1], ps[1][0] - ps[0][0])));
    } else if (e.tipo === "circulo" && b) {
      linhaProp(dl, "Centro (X; Y)", coord([(b[0] + b[2]) / 2, (b[1] + b[3]) / 2]));
      if (g?.area > 0) linhaProp(dl, "Raio", textoComprimento(Math.sqrt(g.area / Math.PI), u));
    } else if (g && b) {
      if (!g.fechada && ps.length >= 2) {
        linhaProp(dl, "Início (X; Y)", coord(ps[0]));
        linhaProp(dl, "Fim (X; Y)", coord(ps.at(-1)));
      }
      linhaProp(dl, "Extensão em X", num(b[0], 0, 4) + " a " + num(b[2], 0, 4));
      linhaProp(dl, "Extensão em Y", num(b[1], 0, 4) + " a " + num(b[3], 0, 4));
    }
  }

  function propriedadesDeVarias(es, dl, u) {
    const tipos = new Map(), camadas = new Map();
    let abertas = 0, fechadas = 0, comp = 0, perimetro = 0, area = 0, limites = null;
    const d = api.doc();
    for (const e of es) {
      tipos.set(e.tipo, (tipos.get(e.tipo) || 0) + 1);
      camadas.set(e.camada, (camadas.get(e.camada) || 0) + 1);
      const g = medirEntidade(e), b = d.boxes.get(e.id);
      if (g?.fechada) { fechadas++; perimetro += g.perimetro; area += g.area; }
      else if (g) { abertas++; comp += g.comprimento; }
      if (b) limites = limites ? [Math.min(limites[0], b[0]), Math.min(limites[1], b[1]), Math.max(limites[2], b[2]), Math.max(limites[3], b[3])] : b.slice();
    }
    linhaProp(dl, "Entidades", num(es.length, 0, 0));
    linhaProp(dl, "Tipos", [...tipos].sort((a, b) => b[1] - a[1])
      .map(([t, n]) => num(n, 0, 0) + " " + (TIPOS[t]?.[n === 1 ? 1 : 2] || t || "outras")).join(", "));
    const nomes = [...camadas.keys()].sort((a, b) => a.localeCompare(b, "pt-BR", { numeric: true, sensitivity: "base" }));
    linhaProp(dl, nomes.length === 1 ? "Camada" : "Camadas", nomes.slice(0, 6).join(", ") + (nomes.length > 6 ? " e mais " + (nomes.length - 6) : ""));
    if (abertas) linhaProp(dl, "Comprimento total", textoComprimento(comp, u) + " · " + num(abertas, 0, 0) + (abertas === 1 ? " entidade aberta" : " entidades abertas"));
    if (fechadas) {
      linhaProp(dl, "Área total", textoArea(area, u) + " · " + num(fechadas, 0, 0) + (fechadas === 1 ? " contorno fechado" : " contornos fechados"));
      linhaProp(dl, "Perímetro total", textoComprimento(perimetro, u));
    }
    if (limites) {
      linhaProp(dl, "Extensão em X", num(limites[0], 0, 4) + " a " + num(limites[2], 0, 4));
      linhaProp(dl, "Extensão em Y", num(limites[1], 0, 4) + " a " + num(limites[3], 0, 4));
    }
  }

  function montarPropriedades() {
    if (!secProps || !paineis.propriedades) return;
    const d = api.doc(), dl = secProps.querySelector("dl"), dica = secProps.querySelector("[data-resumo]");
    const copiar = secProps.querySelector("[data-copiar]");
    const es = d ? [...api.selected].map((id) => d.byId.get(id)).filter(Boolean) : [];
    dl.replaceChildren();
    dl.hidden = copiar.hidden = !es.length;
    if (!es.length) {
      dica.textContent = d ? "Selecione uma ou mais entidades para ver tipo, camada, medidas e coordenadas." : "Abra um desenho e selecione entidades.";
      return;
    }
    // Entidades da folha são medidas na folha; as do Model, nas unidades do desenho.
    const u = api.layout === "Model" ? unidades(null) : { k: 1, metros: null, sigla: null, nota: "", papel: true };
    dica.textContent = es.length > 1 ? "Totais das " + num(es.length, 0, 0) + " entidades selecionadas."
      : api.layout === "Model" ? "Coordenadas nas unidades do desenho." : "Coordenadas e medidas nas unidades da folha.";
    if (es.length === 1) propriedadesDeUma(es[0], dl, u); else propriedadesDeVarias(es, dl, u);
  }

  function textoDasPropriedades() {
    const itens = [...secProps.querySelectorAll("dl > *")], linhas = [];
    for (let i = 0; i + 1 < itens.length; i += 2) linhas.push(itens[i].textContent + ": " + itens[i + 1].textContent);
    return linhas.join("\n");
  }

  // ---------- Medição ----------
  function pontosDoContorno(e) {
    const b = api.doc()?.boxes.get(e.id);
    return b ? [[b[0], b[1]], [b[2], b[3]]] : [];
  }
  function resultado() {
    const m = medida;
    if (!m) return null;
    if (m.contorno) {
      const g = medirEntidade(m.contorno);
      return g?.fechada ? { area: g.area, perimetro: g.perimetro, u: unidades(pontosDoContorno(m.contorno)) } : null;
    }
    const ps = m.pontos;
    if (m.tipo === "distancia") return ps.length >= 2 ? { distancia: comprimento(ps, false), trechos: ps.length - 1, u: unidades(ps) } : null;
    return ps.length >= 3 ? { area: areaPoligono(ps), perimetro: comprimento(ps, true), u: unidades(ps) } : null;
  }
  function textoDaMedida() {
    const r = resultado();
    if (!r) return "";
    if (r.distancia != null)
      return "Distância: " + textoComprimento(r.distancia, r.u) + (r.trechos > 1 ? " · soma de " + r.trechos + " trechos" : "");
    return "Área: " + textoArea(r.area, r.u, true) + " · Perímetro: " + textoComprimento(r.perimetro, r.u);
  }

  function atualizarBarra() {
    if (!barra) return;
    barra.hidden = !medida;
    if (!medida) return;
    const m = medida, n = m.pontos.length, texto = textoDaMedida(), area = m.tipo === "area";
    barra.querySelector("[data-texto]").textContent = texto
      || (area
        ? (n === 0 ? "Medir área · clique nos vértices ou na borda de um contorno fechado" : "Medir área · marque pelo menos três vértices")
        : (n === 0 ? "Medir distância · clique no primeiro ponto" : "Medir distância · clique no segundo ponto"));
    const aberta = !m.concluida && !m.contorno;
    barra.querySelector("[data-desfazer]").hidden = !aberta || !n;
    barra.querySelector("[data-concluir]").hidden = !aberta || n < (area ? 3 : 2);
    barra.querySelector("[data-nova]").hidden = !n && !m.contorno;
    barra.querySelector("[data-copiar]").hidden = !texto;
  }

  function alternarMedida(tipo) {
    if (medida?.tipo === tipo) { pararMedida(true); return; }
    if (!api.doc()) { api.message("Abra um desenho para medir."); return; }
    // Uma ferramenta de clique por vez: o desenho, a marcação de pontos e o arraste da vista saem de cena.
    api.cancelDraft?.();
    api.setPicking?.(false);
    if (api.pan) api.pan = false;
    medida = { tipo, pontos: [], concluida: false, contorno: null, layout: api.layout, source: api.source };
    cursor = null; toque = null;
    atualizarBarra();
    api.draw();
    api.message(tipo === "area"
      ? "Medição de área: clique nos vértices (Enter conclui) ou na borda de um contorno fechado. Esc encerra."
      : "Medição de distância: clique nos pontos; cada clique soma um trecho. Esc encerra.");
  }
  // avisar: só quando é o usuário quem encerra (Esc, Encerrar ou o botão da faixa); outro comando que toma o lugar dá o próprio aviso.
  function pararMedida(avisar) {
    if (!medida) return;
    medida = null; cursor = null; toque = null;
    atualizarBarra();
    api.draw();
    enviarEstado();
    if (avisar === true) api.message("Medição encerrada.");
  }
  function novaMedida() {
    if (!medida) return;
    medida.pontos = []; medida.concluida = false; medida.contorno = null;
    atualizarBarra();
    api.draw();
  }
  function concluirMedida() {
    const m = medida;
    if (!m || m.concluida || m.contorno || m.pontos.length < (m.tipo === "area" ? 3 : 2)) return;
    m.concluida = true;
    atualizarBarra();
    api.draw();
  }
  function desfazerPonto() {
    const m = medida;
    if (!m || m.concluida || m.contorno || !m.pontos.length) return;
    m.pontos.pop();
    atualizarBarra();
    api.draw();
  }
  // O clique se aproxima de um vértice do desenho a até oito pixels, como nos comandos de desenho da página.
  function encaixe(x, y) {
    let p = null;
    try { p = api.pickAt(x, y, true); } catch { p = null; }
    if (pt(p)) return { p: [p[0], p[1]], encaixe: true };
    const base = medida && !medida.concluida && !medida.contorno ? medida.pontos.at(-1) : null;
    const livre = api.world(x, y);
    return { p: globalThis.cadEncaixe?.restringir(livre, base) ?? livre, encaixe: false };
  }
  function clique(x, y, ctrl) {
    const m = medida;
    if (!m) return;
    if (m.concluida || m.contorno) { m.pontos = []; m.concluida = false; m.contorno = null; }
    if (m.tipo === "area" && !m.pontos.length && !ctrl) {
      let e = null;
      try { e = api.pickAt(x, y, false); } catch { e = null; }
      if (e && !Array.isArray(e) && contornoFechado(e)) { m.contorno = e; atualizarBarra(); api.draw(); return; }
    }
    const p = encaixe(x, y).p, ultimo = m.pontos.at(-1);
    if (ultimo && ultimo[0] === p[0] && ultimo[1] === p[1]) return;
    m.pontos.push(p);
    atualizarBarra();
    api.draw();
  }

  // ---------- Desenho (tela, PNG e PDF pelo mesmo traçado) ----------
  function tracoCanvas(c) {
    const caminho = (ps, fechar) => {
      c.moveTo(ps[0][0], ps[0][1]);
      for (let i = 1; i < ps.length; i++) c.lineTo(ps[i][0], ps[i][1]);
      if (fechar) c.closePath();
    };
    return {
      cor(v) { c.strokeStyle = c.fillStyle = v; },
      espessura(v) { c.lineWidth = v; },
      tracejado(v) { c.setLineDash(v); },
      linha(ps, fechar) { if (ps.length < 2) return; c.beginPath(); caminho(ps, fechar); c.stroke(); },
      aneis(rs, alfa) {
        c.beginPath();
        for (const r of rs) if (r.length > 1) caminho(r, true);
        c.save(); c.globalAlpha = alfa; c.fill("evenodd"); c.restore();
        c.stroke();
      },
      poligono(ps) { if (ps.length < 3) return; c.beginPath(); caminho(ps, true); c.fill(); },
      ponto(p, r) { c.beginPath(); c.arc(p[0], p[1], r, 0, 2 * Math.PI); c.fill(); },
      marca(p, r) { c.strokeRect(p[0] - r, p[1] - r, 2 * r, 2 * r); },
      texto(linhas, x, y, giro, tamanho) {
        c.save(); c.translate(x, y); c.rotate(giro);
        c.font = tamanho + 'px "Segoe UI",sans-serif';
        linhas.forEach((l, i) => c.fillText(l, 0, i * tamanho * 1.15));
        c.restore();
      },
      rotulo(linhas, x, y, cores, k) {
        const t = 12 * k;
        c.save(); c.setLineDash([]);
        c.font = t + "px " + FONTE;
        const w = Math.max(...linhas.map((l) => c.measureText(l).width)) + 12 * k, h = linhas.length * t * 1.35 + 6 * k;
        c.fillStyle = cores.fundo; c.strokeStyle = cores.linha; c.lineWidth = k;
        c.beginPath();
        if (c.roundRect) c.roundRect(x - w / 2, y - h / 2, w, h, 4 * k); else c.rect(x - w / 2, y - h / 2, w, h);
        c.fill(); c.stroke();
        c.fillStyle = cores.texto; c.textAlign = "center"; c.textBaseline = "middle";
        linhas.forEach((l, i) => c.fillText(l, x, y - h / 2 + 3 * k + t * 1.35 * (i + 0.5)));
        c.restore();
      },
      recorte(x, y, w, h, cx, cy, giro, desenhar) {
        c.save();
        try { c.beginPath(); c.rect(x, y, w, h); c.clip(); c.translate(cx, cy); c.rotate(giro); desenhar(); }
        finally { c.restore(); }
      },
    };
  }

  const xml = (s) => String(s).replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F]/g, "")
    .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
  function tracoSvg() {
    const partes = [];
    let cor = "#111111", espessura = 1, tracejado = "", recortes = 0;
    const f = (v) => String(Math.round(v * 100) / 100);
    const d = (ps, fechar) => "M" + ps.map((p) => f(p[0]) + " " + f(p[1])).join("L") + (fechar ? "Z" : "");
    const estilo = () => ' stroke="' + cor + '" stroke-width="' + f(espessura) + '"' + (tracejado ? ' stroke-dasharray="' + tracejado + '"' : "");
    return {
      cor(v) { cor = v; },
      espessura(v) { espessura = v; },
      tracejado(v) { tracejado = v.map(f).join(" "); },
      linha(ps, fechar) { if (ps.length >= 2) partes.push('<path d="' + d(ps, fechar) + '"' + estilo() + "/>"); },
      aneis(rs, alfa) {
        const caminho = rs.filter((r) => r.length > 1).map((r) => d(r, true)).join("");
        if (caminho) partes.push('<path d="' + caminho + '" fill="' + cor + '" fill-opacity="' + alfa + '" fill-rule="evenodd"' + estilo() + "/>");
      },
      poligono(ps) { if (ps.length >= 3) partes.push('<path d="' + d(ps, true) + '" fill="' + cor + '"/>'); },
      ponto(p, r) { partes.push('<circle cx="' + f(p[0]) + '" cy="' + f(p[1]) + '" r="' + f(r) + '" fill="' + cor + '"/>'); },
      marca(p, r) { partes.push('<rect x="' + f(p[0] - r) + '" y="' + f(p[1] - r) + '" width="' + f(2 * r) + '" height="' + f(2 * r) + '"' + estilo() + "/>"); },
      texto(linhas, x, y, giro, tamanho) {
        partes.push('<text transform="translate(' + f(x) + " " + f(y) + ") rotate(" + f((giro * 180) / Math.PI) + ')" font-size="' + f(tamanho)
          + '" fill="' + cor + '">' + linhas.map((l, i) => '<tspan x="0" y="' + f(i * tamanho * 1.15) + '">' + xml(l) + "</tspan>").join("") + "</text>");
      },
      rotulo(linhas, x, y, cores, k) {
        const t = 12 * k, w = Math.max(...linhas.map((l) => l.length)) * t * 0.56 + 12 * k, h = linhas.length * t * 1.35 + 6 * k;
        partes.push('<rect x="' + f(x - w / 2) + '" y="' + f(y - h / 2) + '" width="' + f(w) + '" height="' + f(h) + '" rx="' + f(4 * k)
          + '" fill="' + cores.fundo + '" stroke="' + cores.linha + '" stroke-width="' + f(k) + '"/>'
          + '<text font-size="' + f(t) + '" fill="' + cores.texto + '" text-anchor="middle" dominant-baseline="central">'
          + linhas.map((l, i) => '<tspan x="' + f(x) + '" y="' + f(y - h / 2 + 3 * k + t * 1.35 * (i + 0.5)) + '">' + xml(l) + "</tspan>").join("") + "</text>");
      },
      recorte(x, y, w, h, cx, cy, giro, desenhar) {
        const id = "exibirRecorte" + ++recortes;
        partes.push('<clipPath id="' + id + '"><rect x="' + f(x) + '" y="' + f(y) + '" width="' + f(w) + '" height="' + f(h) + '"/></clipPath>'
          + '<g clip-path="url(#' + id + ')"><g transform="translate(' + f(cx) + " " + f(cy) + ") rotate(" + f((giro * 180) / Math.PI) + ')">');
        try { desenhar(); } finally { partes.push("</g></g>"); }
      },
      svg(w, h) {
        return '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 ' + f(w) + " " + f(h) + '" preserveAspectRatio="xMidYMid meet">'
          + '<rect width="' + f(w) + '" height="' + f(h) + '" fill="#ffffff"/>'
          + '<g fill="none" stroke="none" stroke-linejoin="round" stroke-linecap="round" font-family="Segoe UI, sans-serif">' + partes.join("") + "</g></svg>";
      },
    };
  }

  // O mesmo traçado da página (paintEntity), sem cor de seleção: devolve quantos pontos desenhou.
  function tracarEntidade(tr, e, mapa, s, k) {
    const pts = (e.pontos || []).filter(pt);
    if (e.tipo === "hachura" && e.aneis?.length) {
      const rs = e.aneis.map((r) => r.filter(pt).map(mapa));
      tr.aneis(rs, 0.12);
      return rs.reduce((t, r) => t + r.length, 0);
    }
    if (pts.length > 1) tr.linha(pts.map(mapa), !!e.fechada);
    else if (pts.length === 1 && e.tipo !== "texto") tr.ponto(mapa(pts[0]), 1.5 * k);
    if (e.tipo === "cota" && ["linear", "alinhada"].includes(e.tipoCota) && pts.length === 4) {
      const a = mapa(pts[1]), b = mapa(pts[2]), dx = b[0] - a[0], dy = b[1] - a[1], len = Math.hypot(dx, dy);
      const seta = Math.min(len * 0.24, Math.max(2 * k, (e.alturaTexto || 0) * s * 0.7));
      if (seta >= 1) for (const [p, sinal] of [[a, 1], [b, -1]]) {
        const x = (sinal * seta * dx) / len, y = (sinal * seta * dy) / len;
        tr.poligono([p, [p[0] + x - y * 0.25, p[1] + y + x * 0.25], [p[0] + x + y * 0.25, p[1] + y - x * 0.25]]);
      }
    }
    if (e.tipo !== "texto" && e.tipo !== "cota") return pts.length;
    const ancora = e.posicaoTexto || (e.tipo === "texto" ? pts[0] : pts[Math.floor(pts.length / 2)]);
    const texto = pt(ancora) ? String(api.label?.(e) ?? e.texto ?? "") : "";
    const tamanho = e.alturaTexto > 0 ? e.alturaTexto * s : 11 * k;
    if (!texto || tamanho < 2.5) return pts.length;
    const [x, y] = mapa(ancora);
    tr.texto(texto.split(/\\P|\r?\n/), x, y, -(e.rotacao || 0), Math.min(256 * k, tamanho));
    return pts.length + 8;
  }

  function tracarJanela(tr, e, limites, base, s, k) {
    if (!(e.fatorViewport > 0) || !pt(e.centroModelo) || (e.pontos || []).length !== 4) return 0;
    const [x, y] = base([limites[0], limites[3]]), w = (limites[2] - limites[0]) * s, h = (limites[3] - limites[1]) * s;
    if (w < 4 || h < 4) return 0;
    const d = api.doc(), s2 = s * e.fatorViewport, [cx, cy] = e.centroModelo, raio = Math.hypot(w, h) / s2 / 2;
    const visivel = [cx - raio, cy - raio, cx + raio, cy + raio], congeladas = new Set((e.camadasCongeladas || []).map(chave));
    const mapa = (p) => [(p[0] - cx) * s2, -(p[1] - cy) * s2];
    let n = 0;
    tr.recorte(x, y, w, h, x + w / 2, y + h / 2, e.rotacao || 0, () => {
      for (const f of d.byLayout.get("Model") || []) {
        const c = chave(f.camada);
        if (!congeladas.has(c) && !hidden.has(c) && cruza(visivel, d.boxes.get(f.id))) n += tracarEntidade(tr, f, mapa, s2, k);
      }
    });
    return n;
  }

  /** Desenha o trecho <paramref quadro> do layout em exibição num quadro de larg × alt, com os traços escuros de impressão. */
  function tracarDesenho(tr, quadro, larg, alt, k) {
    const d = api.doc(), s = Math.min(larg / (quadro[2] - quadro[0]), alt / (quadro[3] - quadro[1]));
    const ox = (larg - (quadro[2] - quadro[0]) * s) / 2, oy = (alt - (quadro[3] - quadro[1]) * s) / 2;
    const base = (p) => [(p[0] - quadro[0]) * s + ox, (quadro[3] - p[1]) * s + oy];
    let n = 0;
    tr.cor(CORES_IMPRESSAO.traco); tr.espessura(k); tr.tracejado([]);
    for (const e of filtrar(d.byLayout.get(api.layout) || [])) {
      const b = d.boxes.get(e.id);
      if (!cruza(quadro, b)) continue;
      if (e.tipo === "viewport") n += tracarJanela(tr, e, b, base, s, k);
      n += tracarEntidade(tr, e, base, s, k);
    }
    if (medida && medida.layout === api.layout && medida.source === api.source) tracarMedida(tr, base, CORES_IMPRESSAO, k * 1.4, false); // um pouco maior que o traço: a leitura continua legível na folha
    return n;
  }

  function tracarMedida(tr, mapa, cores, k, aoVivo) {
    const m = medida;
    if (!m) return;
    const solta = aoVivo && !m.concluida && !m.contorno && cursor ? cursor.p : null;
    tr.cor(cores.linha); tr.espessura(1.8 * k); tr.tracejado([]);
    if (m.contorno) {
      const e = m.contorno, rs = (e.aneis?.length ? e.aneis : [e.pontos || []]).map((r) => r.filter(pt).map(mapa));
      tr.espessura(2.4 * k);
      tr.aneis(rs, 0.16);
      const b = api.doc()?.boxes.get(e.id), r = resultado();
      if (b && r) {
        const [x, y] = mapa([(b[0] + b[2]) / 2, (b[1] + b[3]) / 2]);
        tr.rotulo(["Área: " + textoArea(r.area, r.u, true), "Perímetro: " + textoComprimento(r.perimetro, r.u, true)], x, y, cores, k);
      }
      return;
    }
    const fixos = m.pontos, todos = solta ? [...fixos, solta] : fixos, tela = todos.map(mapa), u = unidades(todos);
    if (m.tipo === "distancia") {
      if (fixos.length > 1) tr.linha(tela.slice(0, fixos.length), false);
      if (solta && fixos.length) { tr.tracejado([5 * k, 3 * k]); tr.linha(tela.slice(-2), false); tr.tracejado([]); }
      for (let i = 0; i < fixos.length; i++) tr.ponto(tela[i], 3 * k);
      for (let i = 1; i < todos.length; i++) {
        if (dist(tela[i - 1], tela[i]) < 46 * k) continue;
        tr.rotulo([textoComprimento(dist(todos[i - 1], todos[i]), u, true)], (tela[i - 1][0] + tela[i][0]) / 2, (tela[i - 1][1] + tela[i][1]) / 2, cores, k);
      }
      if (fixos.length > 2) {
        const fim = tela[fixos.length - 1];
        tr.rotulo(["Total: " + textoComprimento(comprimento(fixos, false), unidades(fixos), true)], fim[0], fim[1] - 20 * k, cores, k);
      }
    } else {
      if (tela.length > 2) {
        if (solta) tr.tracejado([5 * k, 3 * k]);
        tr.aneis([tela], 0.14);
        tr.tracejado([]);
      } else if (tela.length === 2) tr.linha(tela, false);
      for (let i = 0; i < fixos.length; i++) tr.ponto(tela[i], 3 * k);
      if (fixos.length >= 3) {
        const b = caixa(fixos), [x, y] = mapa([(b[0] + b[2]) / 2, (b[1] + b[3]) / 2]), uf = unidades(fixos);
        tr.rotulo(["Área: " + textoArea(areaPoligono(fixos), uf, true), "Perímetro: " + textoComprimento(comprimento(fixos, true), uf, true)], x, y, cores, k);
      }
    }
    if (aoVivo && cursor?.encaixe && !m.concluida) { tr.espessura(1.4 * k); tr.marca(mapa(cursor.p), 5 * k); }
  }

  /** Chamado pela página no fim de cada repintura: a medição por cima do desenho. Também é aqui que os painéis percebem que
      o layout, o desenho exibido ou a seleção mudaram. */
  function pintar(ctx) {
    if (!api) return;
    try {
      acompanharPagina();
      if (!medida || !ctx) return;
      const p = api.palette || {};
      ctx.save();
      try { tracarMedida(tracoCanvas(ctx), api.screen, { linha: p.sel, fundo: p.canvas, texto: p.ink }, 1, true); }
      finally { ctx.restore(); }
    } catch (erro) { console.error(erro); }
  }

  function acompanharPagina() {
    const d = api.doc();
    const doc = [api.source, api.layout, d ? d.byId.size : -1].join("|");
    if (doc !== chaveDoc) {
      chaveDoc = doc;
      sujo.camadas = sujo.props = true;
      if (medida && (medida.layout !== api.layout || medida.source !== api.source)) {
        // Os pontos marcados são do layout anterior: a ferramenta continua, a medida recomeça.
        medida.pontos = []; medida.concluida = false; medida.contorno = null; medida.layout = api.layout; medida.source = api.source;
        cursor = null;
        sujo.barra = true;
      }
    }
    // Sem desenho, ou com um comando de desenho ou de marcação de pontos da página em uso, a medição sai de cena.
    if (medida && (!d || api.draft || api.picking)) { medida = null; cursor = null; toque = null; sujo.barra = true; }
    // O contexto já contém os IDs e só é montado ao alterar a seleção. Duas janelas
    // com a mesma quantidade de entidades podem ter medidas e camadas diferentes.
    const sel = api.selectionContext;
    if (sel !== chaveSel) { chaveSel = sel; sujo.props = true; }
    if ((sujo.camadas || sujo.props || sujo.barra) && !agendado) agendado = setTimeout(atualizarPaineis, 0);
  }
  function atualizarPaineis() {
    agendado = 0;
    try {
      if (sujo.camadas) montarCamadas();
      if (sujo.props) montarPropriedades();
      if (sujo.barra) { atualizarBarra(); enviarEstado(); }
    } finally { sujo.camadas = sujo.props = sujo.barra = false; }
  }

  // ---------- Exportação ----------
  function limparImpressao() {
    document.getElementById("exibirImpressao")?.remove();
    if (estiloPagina) estiloPagina.textContent = "";
  }

  function quadroDaVista() {
    const a = api.world(0, api.H), b = api.world(api.W, 0);
    return a[0] < b[0] && a[1] < b[1] ? [a[0], a[1], b[0], b[1]] : null;
  }
  function quadroDoLayout() {
    const d = api.doc();
    let q = null;
    for (const e of filtrar(d.byLayout.get(api.layout) || [])) {
      const b = d.boxes.get(e.id);
      if (b) q = q ? [Math.min(q[0], b[0]), Math.min(q[1], b[1]), Math.max(q[2], b[2]), Math.max(q[3], b[3])] : b.slice();
    }
    if (!q) return null;
    // Folga de 3% e proporção de no máximo 6:1, para uma única linha não virar uma imagem de um pixel de altura.
    const lw = Math.max(q[2] - q[0], 1e-9), lh = Math.max(q[3] - q[1], 1e-9);
    const cx = (q[0] + q[2]) / 2, cy = (q[1] + q[3]) / 2;
    const w = Math.max(lw, lh / 6) * 1.06, h = Math.max(lh, lw / 6) * 1.06;
    return [cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2];
  }

  function exportar(formato, escopo) {
    if (api.busy) return;
    if (!api.doc()) { api.message("Abra um desenho antes de exportar a vista."); return; }
    const quadro = escopo === "layout" ? quadroDoLayout() : quadroDaVista();
    if (!quadro) { api.message(escopo === "layout" ? "Este layout não tem entidades visíveis para exportar." : "A vista ainda não tem tamanho para exportar."); return; }
    const proporcao = (quadro[2] - quadro[0]) / (quadro[3] - quadro[1]);
    // Lado maior: 300 dpi numa folha A4 para a vista; mais pontos para o layout inteiro; menos para colar no relatório.
    const lado = formato === "copiar" ? 2400 : escopo === "layout" ? 5000 : 3508;
    const larg = Math.max(16, Math.round(proporcao >= 1 ? lado : lado * proporcao)), alt = Math.max(16, Math.round(proporcao >= 1 ? lado / proporcao : lado));
    const k = Math.max(larg, alt) / 1400;
    const rotulo = escopo === "layout" ? "Exportando o layout…" : "Exportando a vista…";
    try {
      if (formato === "pdf") {
        const pagina = proporcao >= 1 ? A4 : [A4[1], A4[0]];
        // Traçado vetorial; um desenho pesado demais para isso vai como imagem.
        const tr = tracoSvg(), pontos = tracarDesenho(tr, quadro, larg, alt, k);
        limparImpressao();
        const folha = el("div");
        folha.id = "exibirImpressao";
        folha.setAttribute("aria-hidden", "true");
        if (pontos <= 600000) folha.innerHTML = tr.svg(larg, alt);
        else { const img = el("img"); img.alt = ""; img.src = imagem(quadro, larg, alt, k); folha.append(img); }
        estiloPagina.textContent = "@page{size:" + pagina[0] + "mm " + pagina[1] + "mm;margin:0}"
          + "@media print{#exibirImpressao{width:" + pagina[0] + "mm;height:" + (pagina[1] - 1) + "mm;padding:" + MARGEM_MM + "mm;box-sizing:border-box;overflow:hidden}}";
        document.body.append(folha);
        api.action("exibirExportar", rotulo, { formato, escopo, larguraMm: pagina[0], alturaMm: pagina[1] });
      } else api.action("exibirExportar", formato === "copiar" ? "Copiando a imagem…" : rotulo, { formato, escopo, dados: imagem(quadro, larg, alt, k) });
    } catch (erro) {
      limparImpressao();
      api.message("Não foi possível exportar a vista · " + erro.message);
    }
  }

  function imagem(quadro, larg, alt, k) {
    const tela = document.createElement("canvas");
    tela.width = larg; tela.height = alt;
    const c = tela.getContext("2d");
    if (!c) throw new Error("Imagem grande demais para este computador.");
    c.fillStyle = "#ffffff"; c.fillRect(0, 0, larg, alt);
    c.lineJoin = c.lineCap = "round";
    tracarDesenho(tracoCanvas(c), quadro, larg, alt, k);
    const dados = tela.toDataURL("image/png");
    if (!dados.startsWith("data:image/png;base64,")) throw new Error("Imagem grande demais para este computador.");
    return dados;
  }

  // ---------- Painéis, comandos e estado ----------
  function alternarPainel(nome) {
    const secao = nome === "camadas" ? secCamadas : secProps;
    if (!secao) return;
    paineis[nome] = !paineis[nome];
    secao.hidden = !paineis[nome];
    if (!paineis[nome]) return;
    if (nome === "camadas") montarCamadas(); else montarPropriedades();
    secao.scrollIntoView({ block: "nearest" });
  }

  function enviarEstado(forcar) {
    if (!api) return;
    const estado = { camadas: paineis.camadas, propriedades: paineis.propriedades, medir: medida?.tipo || null, ocultas: hidden.size };
    const texto = JSON.stringify(estado);
    if (!forcar && texto === ultimoEstado) return;
    ultimoEstado = texto;
    api.send("exibirEstado", estado);
  }

  /** Os comandos da faixa passam por aqui antes dos da página. Devolve true quando o comando é desta frente. */
  function comando(id) {
    if (!api || typeof id !== "string") return false;
    if (id !== "propriedades" && !id.startsWith("exibir.")) {
      if (medida && !MANTEM_MEDIDA.has(id)) pararMedida();
      return false;
    }
    try {
      if (id === "propriedades") alternarPainel("propriedades");
      else if (id === "exibir.camadas") alternarPainel("camadas");
      else if (id === "exibir.medirDistancia") alternarMedida("distancia");
      else if (id === "exibir.medirArea") alternarMedida("area");
      else if (id === "exibir.exportar.vistaPng") exportar("png", "vista");
      else if (id === "exibir.exportar.vistaPdf") exportar("pdf", "vista");
      else if (id === "exibir.exportar.layoutPng") exportar("png", "layout");
      else if (id === "exibir.exportar.layoutPdf") exportar("pdf", "layout");
      else if (id === "exibir.exportar.copiarVista") exportar("copiar", "vista");
    } catch (erro) { api.message("Falha no CAD · " + erro.message); }
    // O botão da faixa já alternou sozinho: o estado vai de novo, mesmo igual, para ele mostrar o que vale de fato.
    enviarEstado(true);
    return true;
  }

  function aoReceber(m) {
    if (!m || typeof m !== "object") return;
    if (m.tipo === "documento") {
      if (!m.atualizacao && medida) novaMedida();
      api.send("exibirCamadas");
      sujo.camadas = sujo.props = true;
    } else if (m.tipo === "exibirCamadas") {
      infoCamadas = new Map((Array.isArray(m.camadas) ? m.camadas : []).filter((c) => c && typeof c.nome === "string").map((c) => [chave(c.nome), c]));
      sujo.camadas = true;
    } else if (m.tipo === "fechado") {
      limparCamadas();
      medida = null; cursor = null; toque = null;
      sujo.camadas = sujo.props = sujo.barra = true;
    } else if (m.tipo === "revisao") sujo.camadas = true;
    // Qualquer resposta do app encerra a exportação em andamento: a folha de impressão sai da página.
    if (["aviso", "erro", "cancelado", "salvo", "fechado", "documento"].includes(m.tipo)) limparImpressao();
    if ((sujo.camadas || sujo.props || sujo.barra) && !agendado) agendado = setTimeout(atualizarPaineis, 0);
  }

  function montarInterface() {
    const estilo = el("style");
    estilo.textContent = [
      // A leitura da medição ocupa o lugar e repete o desenho da barra dos comandos de desenho (#draftBar).
      ".exibir-barra{position:absolute;top:9px;left:10px;right:10px;display:flex;gap:5px;align-items:center;flex-wrap:wrap;width:fit-content;max-width:calc(100% - 20px);background:var(--paper);border:1px solid var(--line);padding:5px 8px;border-radius:4px}",
      ".exibir-barra span{color:var(--text)}",
      ".exibir-lista{list-style:none;margin:8px 0 0;padding:0;max-height:min(46vh,420px);overflow:auto;border:1px solid var(--line);border-radius:4px}",
      ".exibir-lista li+li{border-top:1px solid var(--line)}",
      ".exibir-lista label{display:grid;grid-template-columns:auto 14px minmax(0,1fr) auto;gap:7px;align-items:center;padding:4px 8px;cursor:pointer}",
      ".exibir-lista label:hover{background:var(--soft)}",
      ".exibir-lista input{margin:0;padding:0;accent-color:var(--accent)}",
      ".exibir-lista small{font-variant-numeric:tabular-nums}",
      ".exibir-cor{width:14px;height:14px;border:1px solid var(--line);border-radius:4px}",
      ".exibir-cor.sem-cor{background:repeating-linear-gradient(45deg,var(--line) 0 3px,transparent 3px 6px)}",
      ".exibir-nome{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}",
      ".exibir-lista .desligada .exibir-nome{color:var(--muted)}",
      ".exibir-props{display:grid;grid-template-columns:minmax(84px,max-content) minmax(0,1fr);gap:3px 10px;margin:6px 0}",
      ".exibir-props dt{color:var(--muted)}.exibir-props dd{margin:0;overflow-wrap:anywhere;white-space:pre-wrap}",
      "#exibirImpressao{display:none}",
      "@media print{html,body{height:auto!important;display:block!important;background:#fff!important;margin:0!important}body>*{display:none!important}body>#exibirImpressao{display:block!important}#exibirImpressao svg,#exibirImpressao img{display:block;width:100%;height:100%;object-fit:contain}}",
    ].join("\n");
    estiloPagina = el("style");
    document.head.append(estilo, estiloPagina);

    secProps = el("section");
    secProps.id = "exibirPropriedades"; secProps.hidden = true;
    const dl = el("dl", null, "exibir-props"), acoesProps = el("div", null, "actions");
    const copiarProps = botao("Copiar propriedades", "Copiar as propriedades listadas para a área de transferência", () => {
      api.send("copiar", { texto: textoDasPropriedades() });
      api.message("Propriedades copiadas.");
    });
    copiarProps.dataset.copiar = "1";
    acoesProps.append(copiarProps);
    const dicaProps = el("p", null, "hint");
    dicaProps.dataset.resumo = "1";
    secProps.append(el("h2", "Propriedades"), dicaProps, dl, acoesProps);

    secCamadas = el("section");
    secCamadas.id = "exibirCamadas"; secCamadas.hidden = true;
    const resumo = el("p", null, "hint"), acoes = el("div", null, "actions"), campo = el("label", null, "field"), busca = el("input"), lista = el("ul", null, "exibir-lista");
    resumo.dataset.resumo = "1"; resumo.setAttribute("role", "status");
    acoes.dataset.acoes = "1";
    acoes.append(
      botao("Todas", "Ligar todas as camadas listadas", () => marcarCamadas("todas")),
      botao("Nenhuma", "Desligar todas as camadas listadas", () => marcarCamadas("nenhuma")),
      botao("Inverter", "Ligar as camadas desligadas e desligar as ligadas", () => marcarCamadas("inverter")));
    campo.dataset.filtro = "1";
    busca.type = "search"; busca.placeholder = "Parte do nome da camada"; busca.maxLength = 120;
    busca.oninput = () => { filtroCamadas = busca.value; aplicarFiltroCamadas(); };
    campo.append(el("span", "Filtrar camadas"), busca);
    lista.setAttribute("aria-label", "Camadas do desenho");
    secCamadas.append(el("h2", "Camadas"), resumo, acoes, campo, lista);

    const selecao = document.getElementById("selection");
    if (selecao) selecao.after(secProps, secCamadas); else document.querySelector("aside")?.prepend(secProps, secCamadas);

    barra = el("div", null, "exibir-barra");
    barra.id = "exibirMedida"; barra.hidden = true;
    const texto = el("span");
    texto.dataset.texto = "1"; texto.setAttribute("role", "status");
    const marcar = (b, nome) => { b.dataset[nome] = "1"; return b; };
    barra.append(texto,
      marcar(botao("Desfazer ponto", "Retirar o último ponto marcado (Backspace)", desfazerPonto), "desfazer"),
      marcar(botao("Concluir", "Fechar esta medição; o próximo clique começa outra (Enter)", concluirMedida), "concluir"),
      marcar(botao("Nova medição", "Descartar os pontos e medir de novo", novaMedida), "nova"),
      marcar(botao("Copiar medida", "Copiar o texto da medida para a área de transferência", () => {
        api.send("copiar", { texto: textoDaMedida() });
        api.message("Medida copiada.");
      }), "copiar"),
      botao("Encerrar", "Encerrar a medição (Esc)", () => pararMedida(true)));
    (api.canvas?.parentElement || document.body).append(barra);
  }

  function ligarEventos() {
    const tela = api.canvas, area = tela?.parentElement;
    if (area) {
      // Na fase de captura, no elemento de fora: com a medição ativa, o clique esquerdo não chega aos comandos de seleção da página.
      area.addEventListener("pointerdown", (ev) => {
        if (!medida || ev.target !== tela) return;
        if (api.draft || api.picking) { pararMedida(); return; }
        if (ev.button !== 0 || api.pan || !api.doc()) return;
        ev.stopImmediatePropagation();
        tela.focus();
        try { tela.setPointerCapture(ev.pointerId); } catch { /* ponteiro já solto */ }
        toque = { x: ev.offsetX, y: ev.offsetY, movido: false };
      }, true);
      area.addEventListener("pointermove", (ev) => {
        if (!medida || ev.target !== tela) return;
        if (toque) {
          if (Math.hypot(ev.offsetX - toque.x, ev.offsetY - toque.y) > 4) toque.movido = true;
          ev.stopImmediatePropagation();
          return;
        }
        if (ev.buttons || medida.concluida || medida.contorno) return;
        posCursor = [ev.offsetX, ev.offsetY];
        if (!quadroCursor) quadroCursor = requestAnimationFrame(() => {
          quadroCursor = 0;
          if (!medida || !posCursor || !api.doc()) return;
          cursor = encaixe(posCursor[0], posCursor[1]);
          api.draw();
        });
      }, true);
      area.addEventListener("pointerup", (ev) => {
        if (!toque) return;
        const t = toque;
        toque = null;
        try { if (tela.hasPointerCapture(ev.pointerId)) tela.releasePointerCapture(ev.pointerId); } catch { /* sem captura */ }
        if (ev.target !== tela) return;
        ev.stopImmediatePropagation();
        if (medida && !t.movido) clique(ev.offsetX, ev.offsetY, ev.ctrlKey);
      }, true);
      area.addEventListener("pointercancel", () => { toque = null; }, true);
      tela.addEventListener("pointerleave", () => { if (medida && cursor) { cursor = null; posCursor = null; api.draw(); } });
    }
    document.addEventListener("keydown", (e) => {
      if (!medida || e.target?.matches?.("input,select,textarea") || document.querySelector("dialog[open]")) return;
      if (e.key === "Escape") pararMedida(true);
      else if (e.key === "Enter") { e.preventDefault(); concluirMedida(); }
      else if (e.key === "Backspace") { e.preventDefault(); desfazerPonto(); }
    });
    api.bridge?.addEventListener("message", (e) => {
      try { aoReceber(e.data); } catch (erro) { console.error(erro); }
    });
  }

  /** A página entrega aqui o acesso ao seu estado (documento, vista, seleção, envio de mensagens). */
  function iniciar(interfaceDaPagina) {
    if (api || !interfaceDaPagina) return;
    api = interfaceDaPagina;
    montarInterface();
    ligarEventos();
    enviarEstado(true);
  }

  globalThis.CadExibir = { iniciar, filtrar, visivel, ocultas, limparCamadas, pintar, comando, geometria: { comprimento, areaPoligono, areaAneis, medirEntidade } };
  if (typeof module !== "undefined" && module.exports) module.exports = globalThis.CadExibir;
})();
