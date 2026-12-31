/* Verificações locais. Coordenadas CAD em unidades do desenho; referências QGIS em metros UTM. */
(() => {
  "use strict";
  const number = (key, label, hint, initial) => ({ key, label, hint, type: "number", default: initial });
  const choice = (key, label, entries) => ({
    key,
    label,
    type: "select",
    default: entries[0][0],
    options: entries.map(([value, label]) => ({ value, label })),
  });
  const unit = number(
    "metro",
    "Metros por unidade do desenho",
    "Deixe vazio para usar o DWG. Se desconhecido, confirme: 1 (m), 0,01 (cm) ou 0,001 (mm).",
  );
  const tolerance = number("tol", "Tolerância (m)", "Diferença física admitida.", 0.005);
  const areaTol = number("tolArea", "Tolerância (m²)", "Diferença absoluta de área admitida.", 0.02);
  const declared = (label, key = "declarado") =>
    number(key, label, "Informe o valor ou selecione um único texto com a medida.");
  const tools = [
    [
      "cotas",
      "Cotas",
      "Selecione cotas para comparar o texto com a medida geométrica. Para texto solto, selecione-o e marque os dois pontos da medida.",
      [unit, tolerance],
    ],
    [
      "cadeia",
      "Cotas parciais",
      "Selecione a cota total e as parciais em qualquer ordem. O app confere os extremos e a continuidade.",
      [unit, tolerance],
    ],
    [
      "escala",
      "Escala por vista",
      "Selecione a janela de layout e seu título com a escala, ou informe o denominador. A escala é a da vista impressa.",
      [declared("Denominador declarado (1:N)")],
    ],
    [
      "unidades",
      "Unidades",
      "Selecione uma medida e um texto de referência independente com unidade (por exemplo, 3,00 m), ou informe a referência em metros.",
      [unit, declared("Comprimento de referência (m)"), tolerance],
    ],
    [
      "areas",
      "Áreas",
      "Selecione os contornos fechados cujo total deseja conferir. Selecione também o texto com a área declarada ou informe o total em m².",
      [unit, declared("Área declarada (m²)"), areaTol],
    ],
    [
      "recuos",
      "Divisas e recuos",
      "Selecione a divisa ou o lote e os contornos das edificações. Para conferir a testada, escolha apenas a linha desse lado.",
      [unit, number("minimo", "Recuo mínimo (m)", "Opcional. Informe a regra aplicável."), tolerance],
    ],
    [
      "indices",
      "Índices urbanísticos",
      "Selecione o terreno e as áreas do índice em qualquer ordem. Para somar pavimentos sobrepostos, use o coeficiente.",
      [
        choice("indice", "Índice", [
          ["", "Identificar pela seleção"],
          ["ocupacao", "Taxa de ocupação (%)"],
          ["permeavel", "Taxa de permeabilidade (%)"],
          ["coeficiente", "Coeficiente de aproveitamento"],
        ]),
        unit,
        declared("Índice declarado (% ou coeficiente)"),
        number("limite", "Limite aplicável", "Opcional. Mínimo para permeabilidade e máximo para os demais."),
        number("tolIndice", "Tolerância (ponto percentual ou coeficiente)", "Diferença absoluta admitida.", 0.01),
      ],
    ],
    [
      "rampas",
      "Rampas e escadas",
      "Selecione o percurso horizontal e os textos de desnível ou dos dois níveis. Para escada, selecione a quantidade e a altura dos espelhos. Os campos preenchidos prevalecem.",
      [
        choice("modo", "Elemento", [
          ["", "Identificar pela seleção"],
          ["rampa", "Rampa"],
          ["escada", "Escada"],
        ]),
        unit,
        number("desnivel", "Desnível entre pisos (m)", "Opcional se selecionado."),
        number("percurso", "Projeção horizontal da rampa (m)", "Use a distância em planta, sem a hipotenusa."),
        number("inclinacao", "Inclinação declarada (%)", "Opcional para comparação."),
        number("espelhos", "Número de espelhos", "Para escada."),
        number("altura", "Altura do espelho (m)", "Para escada."),
        number("tolRampa", "Tolerância de inclinação (p.p.)", "Para rampa.", 0.1),
        tolerance,
      ],
    ],
    [
      "larguras",
      "Larguras mínimas",
      "Selecione as cotas ou linhas da passagem livre ou marque dois pontos. O mínimo é opcional para comparar.",
      [unit, number("minimo", "Largura mínima exigida (m)", "Informe o limite aplicável."), tolerance],
    ],
    [
      "niveis",
      "Níveis entre vistas",
      "Selecione os dois níveis em qualquer ordem e a cota de piso a piso para comparar. Níveis sem unidade usam metros.",
      [
        unit,
        number("inferior", "Nível inferior (m)", "Opcional se selecionado."),
        number("superior", "Nível superior (m)", "Opcional se selecionado."),
        number("altDeclarada", "Piso a piso na outra vista (m)", "Opcional se selecionado."),
        tolerance,
      ],
    ],
    [
      "qgis",
      "Confrontar QGIS",
      "Selecione o contorno do terreno e importe o lote do QGIS. Confirme o sistema de coordenadas; um desenho local requer translação conhecida e eixos paralelos.",
      [
        choice("referencial", "Referencial do CAD", [
          ["", "Confirmar referencial…"],
          ["utm", "SIRGAS 2000 / UTM 24S"],
          ["local", "Eixos paralelos a UTM 24S + translação conhecida"],
        ]),
        unit,
        number("leste", "Translação leste (m)", "Para eixos locais."),
        number("norte", "Translação norte (m)", "Para eixos locais."),
        areaTol,
        tolerance,
      ],
    ],
    [
      "revisoes",
      "Comparar revisões",
      "Abra a revisão anterior do mesmo desenho e compare com a atual. Sem seleção, compara todas as entidades disponíveis. Selecione elementos para restringir.",
      [],
    ],
    [
      "qualidade",
      "Qualidade do desenho",
      "Confira duplicatas, contornos abertos e textos de medida sem vínculo. Selecione uma região ou deixe sem seleção para examinar todo o desenho.",
      [],
    ],
  ].map(([id, label, tip, fields]) => ({ id, label, tip, fields }));

  const fmt = (n) => Number(n).toLocaleString("pt-BR", { maximumFractionDigits: 5 });
  const finite = (x) => typeof x === "number" && Number.isFinite(x);
  function numeric(x) {
    if (finite(x)) return x;
    if (typeof x !== "string" || !/^[+-]?(?:\d+(?:[.,]\d+)?|[.,]\d+)$/.test(x.trim())) return null;
    const n = Number(x.trim().replace(",", "."));
    return finite(n) ? n : null;
  }
  // “1 234,56 m²” é milhar quando o número abre o texto, segue “:” ou “=”, ou vem depois de um rótulo de área.
  // “PAVIMENTO 2 120,00 m²” continua sendo o pavimento 2.
  const joinThousands = (s) => s.replace(
    /(?<=(?:^|[:=]|[ÁA]REA|TOTAL|TERRENO|CONSTRU[ÍI]DA|PERME[ÁA]VEL|COMPUT[ÁA]VEL|PROJE[ÇC][ÃA]O|OCUPADA) ?)(?<![\d.,])\d{1,3}(?: \d{3})+(?=(?:,\d+)?\s*(?:m²|m2|m\^2))/gi,
    (n) => n.replaceAll(" ", ""));
  function measureText(s, contextual = false) {
    // Um único número por anotação. “3 x 4”, códigos e intervalos não são medidas.
    const m = joinThousands(String(s ?? "").trim().replace(/\s+/g," ")).replace(/[−–]/g, "-").replace(/±\s*(?=0(?:[.,]0+)?\s*(?:m|$))/i, "")
      .match(/^(?:([^\d+\-:=]+?)(?:\s*[:=]\s*|\s+))?([+-]?(?:\d{1,3}(?:\.\d{3})+,\d+|\d+(?:[.,]\d+)?|[.,]\d+))\s*(mm²?|cm²?|m²?|m2|cm2|mm2|%)?$/i);
    if (!m || (!contextual && m[1] && !/[:=]/.test(m[0]))) return null;
    const unit = (m[3] || "").toLowerCase().replace("2", "²");
    // Em área, “1.234 m²” segue a leitura do quadro de áreas (milhar). Em comprimento, o ponto pode ser o decimal da cota.
    const thousands = m[2].includes(",") || (areaUnit(unit) && /^[+-]?\d{1,3}(\.\d{3})+$/.test(m[2]));
    const value = numeric(thousands ? m[2].replaceAll(".", "") : m[2]);
    return value === null ? null : { value, role: normalize(m[1]), unit };
  }
  const normalize = (s) => String(s || "").normalize("NFD").replace(/\p{M}/gu, "").toLowerCase()
    .replaceAll(".", "").replace(/[_-]/g, " ").replace(/\s+/g, " ").trim();
  const only = (list) => list.length === 1 ? list[0] : null;
  // Uma restrição do quadro é referência de projeto. Ela não declara a área desenhada.
  const areaRestriction = (s) =>
    /[<>≤≥]|\b(?:min(?:im[ao]s?)?|max(?:im[ao]s?)?|limites?|exigid[ao]s?|permitid[ao]s?|obrigatori[ao]s?|admissive(?:l|is))\b/.test(normalize(s));
  function annotations(es) {
    return es.filter(e => e.tipo === "texto").map(e => {
      const value = measureText(e.texto, true);
      return value && { ...value, e };
    }).filter(Boolean);
  }
  const ids = (es) => es.filter(Boolean).map((e) => e.id);
  const finding = (status, title, detail, es = [], extra = {}) => ({
    status,
    title,
    detail,
    ids: ids(es),
    ...extra,
  });
  const review = (title, detail, es = []) => finding("review", title, detail, es);
  const point = (p) => Array.isArray(p) && finite(p[0]) && finite(p[1]);
  const dist = (a, b) => Math.hypot(a[0] - b[0], a[1] - b[1]);
  const points = (e) => (e?.pontos || []).filter(point);
  const isModel = (e) => /^(model|\*model_space)$/i.test(e?.layout || "Model");
  const physical = (c) =>
    c.params.metro !== undefined && String(c.params.metro).trim() !== ""
      ? numeric(c.params.metro)
      : numeric(c.doc.metrosPorUnidade);
  const positive = (n) => finite(n) && n > 0;
  function tol(c, key, defaultValue) {
    const v = c.params[key];
    if (v === undefined || String(v).trim() === "") return defaultValue;
    const n = numeric(v);
    if (n === null || n < 0) throw new Error("Informe uma tolerância numérica igual ou maior que zero.");
    return n;
  }
  const linearKinds = new Set(["linear", "alinhada", "radial", "diametro", "diâmetro"]);
  function length(e) {
    if (!e) return null;
    if (e.tipo === "cota" && linearKinds.has(e.tipoCota) && finite(e.medida)) return e.medida;
    const p = points(e);
    if (e.tipo === "linha" && p.length === 2) return dist(...p);
    return null;
  }
  const linearUnit = (u) => ({ m: 1, cm: 0.01, mm: 0.001 })[u];
  const areaUnit = (u) => ({ "m²": 1, "cm²": 0.0001, "mm²": 0.000001 })[u];
  function readValue(text, kind, implicit = 1) {
    const m = measureText(text);
    if (!m) return null;
    const factor = !m.unit ? implicit : kind === "area" ? areaUnit(m.unit) : linearUnit(m.unit);
    return positive(factor) ? m.value * factor : null;
  }
  function result(title, actual, unit, detail, es, extra = {}) {
    return finding("review", title, detail, es, { actual, unit, ...extra });
  }
  // Folga apenas para o erro de representação de um valor na fronteira da tolerância.
  const margin = (a, b, eps) => eps + 4 * Number.EPSILON * Math.max(Math.abs(a), Math.abs(b));
  function compare(title, actual, expected, tolerance, unit, es, mode = "equal", extra = {}) {
    if (!finite(actual) || !finite(expected)) throw new Error("Medida fora da faixa numérica. Confira as unidades.");
    const diff = actual - expected;
    const max = margin(actual, expected, tolerance);
    const ok =
      mode === "min" ? diff >= -max : mode === "max" ? diff <= max : Math.abs(diff) <= max;
    const suffix = unit ? " " + unit : "";
    const label = mode === "min" ? "Mínimo" : mode === "max" ? "Máximo" : "Referência";
    return finding(
      ok ? "ok" : "alert",
      title,
      `Obtido ${fmt(actual)}${suffix}. ${label} ${fmt(expected)}${suffix}. Diferença ${fmt(diff)}${suffix}. Tolerância ${fmt(tolerance)}${suffix}.`,
      es,
      { actual, expected, difference: diff, tolerance, unit, ...extra },
    );
  }
  function getScale(c) {
    const factor = physical(c);
    if (!positive(factor)) throw new Error("Confirme quantos metros correspondem a uma unidade do desenho.");
    return factor;
  }
  function requireModel(c, es) {
    if ((!es.length && c.layout && !isModel({ layout: c.layout })) || es.some((e) => !isModel(e)))
      throw new Error(
        "Selecione geometria no espaço Model. Medidas em papel exigem o vínculo com a janela correspondente.",
      );
  }
  function cadPlane(c, es = c.selected) {
    requireModel(c, es);
    return getScale(c);
  }
  function rawRing(e, exact = false) {
    let p = points(e);
    // Vértices repetidos em sequência criam lados nulos, que não são cruzamentos do contorno.
    if (!exact) p = p.filter((q, i) => !i || dist(q, p[i - 1]) >= 1e-9);
    if (p.length > 1 && dist(p[0], p.at(-1)) < 1e-9) p = p.slice(0, -1);
    return p;
  }
  function signedArea(p) {
    if (p.length < 3) return 0;
    // Translada à origem local para não perder precisão nas coordenadas UTM.
    const [ox, oy] = p[0];
    let sum = 0;
    for (let i = 0; i < p.length; i++) {
      const a = p[i],
        b = p[(i + 1) % p.length];
      sum += (a[0] - ox) * (b[1] - oy) - (b[0] - ox) * (a[1] - oy);
    }
    return sum / 2;
  }
  const edges = (p, close) => p.slice(0, close ? p.length : -1).map((a, i) => [a, p[(i + 1) % p.length]]);
  const cross = (a, b, p) => (b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0]);
  function project(p, a, b) {
    const dx = b[0] - a[0],
      dy = b[1] - a[1],
      d = dx * dx + dy * dy;
    const t = d ? Math.max(0, Math.min(1, ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy) / d)) : 0;
    return [a[0] + t * dx, a[1] + t * dy];
  }
  function intersection(a, b, c, d) {
    const v = cross(c, d, a),
      w = cross(c, d, b),
      s = cross(a, b, c),
      t = cross(a, b, d);
    if ((v > 0 && w > 0) || (v < 0 && w < 0) || (s > 0 && t > 0) || (s < 0 && t < 0) || v === w) return null;
    const k = v / (v - w);
    return [a[0] + k * (b[0] - a[0]), a[1] + k * (b[1] - a[1])];
  }
  function closest(a, b, c, d) {
    const meet = intersection(a, b, c, d);
    if (meet) return [meet, meet];
    const pairs = [
      [a, project(a, c, d)],
      [b, project(b, c, d)],
      [project(c, a, b), c],
      [project(d, a, b), d],
    ];
    return pairs.reduce((best, p) => (dist(...p) < dist(...best) ? p : best));
  }
  function inside(p, ring) {
    let contained = false;
    for (const [a, b] of edges(ring, true))
      if (a[1] > p[1] !== b[1] > p[1] && p[0] < ((b[0] - a[0]) * (p[1] - a[1])) / (b[1] - a[1]) + a[0])
        contained = !contained;
    return contained;
  }
  function selfIntersects(p) {
    const lines = edges(p, true);
    checkBudget((lines.length * lines.length) / 2);
    for (let i = 0; i < lines.length; i++)
      for (let j = i + 2; j < lines.length; j++)
        if (!(i === 0 && j === lines.length - 1) && dist(...closest(...lines[i], ...lines[j])) < 1e-10)
          return true;
    return false;
  }
  function area(e) {
    if (!e?.fechada) return null;
    const p = rawRing(e);
    if (p.length < 3 || selfIntersects(p)) return null;
    const value = finite(e.area) ? e.area : Math.abs(signedArea(p));
    return positive(value) ? value : null;
  }
  const methods = {};
  function roundedMeasurement(e, scale) {
    const factor = e.fatorCota ?? 1,
      precision = e.precisao;
    if (!positive(factor) || !finite(e.medida)) return null;
    let n = e.medida * factor;
    if (positive(e.arredondamento)) n = Math.round(n / e.arredondamento) * e.arredondamento;
    if (Number.isInteger(precision) && precision >= 0 && precision <= 12)
      n = Math.round((n + Number.EPSILON) * 10 ** precision) / 10 ** precision;
    return (n * scale) / factor;
  }
  // No DWG, o texto vazio usa a medida automática e o texto só de espaços a oculta.
  const suppressedDimension = e => /^\s+$/.test(e.texto ?? "");
  function printedMeasure(e, scale) {
    const txt = (e.texto ?? "").trim(),
      factor = e.fatorCota ?? 1;
    if (!positive(factor) || e.unidadeCotaLocal || suppressedDimension(e)) return null;
    if (!txt || txt.includes("<>")) return roundedMeasurement(e, scale);
    return readValue(txt, "length", scale / factor);
  }
  function angularDimension(e) {
    const text = (e.texto || "").trim();
    const actual = (e.medida * 180) / Math.PI;
    if (!text || text.includes("<>"))
      return finding("ok", "Cota angular automática", "Ângulo geométrico: " + fmt(actual) + "°.", [e], {
        actual,
        unit: "°",
      });
    const match = text.match(/^([+\-]?[\d.,]+)\s*(°|graus|rad|gon)?$/i);
    if (!match || numeric(match[1]) === null)
      return review("Texto angular personalizado", "Confirme o ângulo e o formato graus/minutos/segundos.", [e]);
    const fromName = { DecimalDegrees: 1, Gradians: 0.9, Radians: 180 / Math.PI };
    const k = match[2]
      ? { "°": 1, graus: 1, rad: 180 / Math.PI, gon: 0.9 }[match[2].toLowerCase()]
      : fromName[e.formatoCota];
    if (!k) return review("Unidade angular desconhecida", "Confirme o formato declarado da cota angular.", [e]);
    const tol =
      Number.isInteger(e.precisao) && e.precisao >= 0
        ? 0.5 * 10 ** -e.precisao * k
        : 0;
    return compare("Cota angular escrita", actual, numeric(match[1]) * k, tol, "°", [e]);
  }
  methods.cotas = (c) => {
    const selected = c.selected,
      dims = selected.filter((e) => e.tipo === "cota"),
      items = [];
    const eps = tol(c, "tol", 0.005);
    const line = !dims.length && only(selected.filter(e => e.tipo === "linha" && length(e) !== null));
    const endpoints = c.picked?.length === 2 && c.picked.every(point) ? c.picked : line?.pontos;
    if (endpoints) {
      const scale = cadPlane(c);
      const ref = only(selected.filter(e => e.tipo === "texto" && readValue(e.texto, "length", scale) !== null));
      const actual = dist(...endpoints) * scale;
      const title = endpoints === c.picked ? "Medida entre pontos marcados" : "Comprimento da linha";
      const used = [endpoints === c.picked ? null : line, ref].filter(Boolean);
      const extra = { segments: [endpoints] };
      items.push(ref ? compare(title, actual, readValue(ref.texto, "length", scale), eps, "m", used, "equal", extra)
        : result(title, actual, "m", fmt(actual) + " m. Selecione um único texto numérico para comparar.", used, extra));
    }
    for (const e of dims) {
      if (suppressedDimension(e)) {
        items.push(review("Cota com texto suprimido", "O valor numérico não aparece na prancha.", [e]));
        continue;
      }
      if (e.tipoCota === "angular" && isModel(e) && finite(e.medida) && !e.unidadeCotaLocal) {
        items.push(angularDimension(e));
        continue;
      }
      const measured = length(e);
      if (!isModel(e) || measured === null) {
        items.push(
          review("Confirmar geometria da cota", "Esta cota exige interpretação do tipo ou da janela de layout.", [
            e,
          ]),
        );
        continue;
      }
      if (e.unidadeCotaLocal) {
        items.push(
          review(
            "Cota em bloco transformado",
            "Confirme a escala da instância antes de comparar a cota do bloco com o modelo.",
            [e],
          ),
        );
        continue;
      }
      const factor = e.fatorCota ?? 1,
        scale = getScale(c);
      if (!positive(factor)) {
        items.push(review("Fator da cota", "Confirme a conversão de unidades desta cota.", [e]));
        continue;
      }
      const txt = (e.texto ?? "").trim();
      if (!txt || txt.includes("<>")) {
        items.push(
          finding(
            "ok",
            "Cota com medida automática",
            `Medida geométrica ${fmt(measured * scale)} m. O valor é gerado pela própria cota. Para conferir o vínculo com a construção, verifique seus pontos de definição.`,
            [e],
          ),
        );
        continue;
      }
      const expected = readValue(txt, "length", scale / factor);
      if (expected === null) {
        items.push(
          review(
            "Texto de cota personalizado",
            `Confira a anotação “${txt}” e a geometria de ${fmt(measured * scale)} m.`,
            [e],
          ),
        );
        continue;
      }
      if (e.formatoCota && !["Decimal", "Scientific"].includes(e.formatoCota)) {
        items.push(
          review(
            "Formato de cota especial",
            "Confirme o formato de unidades do estilo antes de interpretar o valor escrito.",
            [e],
          ),
        );
        continue;
      }
      const rounded = roundedMeasurement(e, scale);
      const r = compare("Cota com valor escrito", measured * scale, expected, eps, "m", [e]);
      if (rounded !== null) {
        r.status = Math.abs(rounded - expected) <= margin(rounded, expected, eps) ? "ok" : "alert";
        r.detail += " Medida com o arredondamento do estilo: " + fmt(rounded) + " m.";
      }
      items.push(r);
    }
    return items.length
      ? items
      : [review("Selecione uma cota", "Para uma medida explodida, selecione o texto e marque os dois pontos.")];
  };
  methods.cadeia = (c) => {
    const es = c.selected.filter(e => e.tipo === "cota").sort((a, b) => length(b) - length(a));
    if (
      es.length < 3 ||
      es.some(
        (e) =>
          !["linear", "alinhada"].includes(e.tipoCota) ||
          e.tipo !== "cota" ||
          length(e) === null ||
          e.pontosCota?.length !== 2 || !e.pontosCota.every(point) || e.unidadeCotaLocal || !positive(length(e)),
      )
    )
      return [
        review(
          "Cota total e parciais",
          "Selecione a total e pelo menos duas parciais lineares com pontos de definição.",
          es,
        ),
      ];
    // Cotas lineares têm linhas auxiliares, com extremos que podem não ser colineares.
    // GeometriaCad fornece nos dois pontos internos o eixo projetado da medida.
    const axis = e => e.tipoCota === "linear" && e.pontos?.length === 4 ? e.pontos.slice(1,3) : e.pontosCota;
    const scale = cadPlane(c, es),
      eps = tol(c, "tol", 0.005),
      [a, b] = axis(es[0]),
      d = dist(a, b);
    if (!d) return [review("Extremos coincidentes", "A cota total não define uma direção.", es)];
    const ux = (b[0] - a[0]) / d,
      uy = (b[1] - a[1]) / d;
    const abscissa = (p) => (p[0] - a[0]) * ux + (p[1] - a[1]) * uy;
    const intervals = es
      .slice(1)
      .map((e) => e.pontosCota.map(abscissa).sort((a, b) => a - b))
      .sort((a, b) => a[0] - b[0]);
    if (
      es.some(e => {
        const [p,q] = axis(e);
        if (Math.abs(cross(a,b,q)-cross(a,b,p))/d * scale > eps) return true;
        if (e.tipoCota === "linear" && es[0].tipoCota === "linear")
          return Math.abs(Math.abs(abscissa(e.pontosCota[1])-abscissa(e.pontosCota[0])) - length(e)) * scale > eps;
        return Math.abs(cross(a,b,p))/d * scale > eps;
      }) ||
      Math.abs(intervals[0][0]) * scale > eps ||
      Math.abs(intervals.at(-1)[1] - d) * scale > eps ||
      intervals.some((r, i) => i && Math.abs(r[0] - intervals[i - 1][1]) * scale > eps)
    )
      return [
        review(
          "Cadeia descontínua ou desalinhada",
          "Há lacuna, sobreposição ou extremos fora da mesma linha de medida. Confirme os pontos antes de somar.",
          es,
        ),
      ];
    const result = [
      compare(
        "Cadeia geométrica",
        es.slice(1).reduce((s, e) => s + length(e), 0) * scale,
        length(es[0]) * scale,
        eps,
        "m",
        es,
      ),
    ];
    const shown = es.map((e) => printedMeasure(e, scale));
    result.push(
      shown.some((n) => n === null)
        ? review("Texto da cadeia ambíguo", "Confirme o texto das cotas para comparar a soma publicada.", es)
        : compare(
            "Soma dos valores escritos",
            shown.slice(1).reduce((s, n) => s + n, 0),
            shown[0],
            eps,
            "m",
            es,
          ),
    );
    return result;
  };
  methods.escala = (c) => {
    const vs = c.selected.filter((e) => e.tipo === "viewport"),
      ts = c.selected.filter((e) => e.tipo === "texto");
    const scales = ts.flatMap((e) =>
      [...String(e.texto).matchAll(/\b1\s*:\s*(\d{1,3}(?:\.\d{3})+(?![\d,])|\d+(?:[.,]\d+)?)/g)]
        .map((m) => numeric(/^\d{1,3}(\.\d{3})+$/.test(m[1]) ? m[1].replaceAll(".", "") : m[1])),
    );
    const n = numeric(c.params.declarado) ?? (scales.length === 1 ? scales[0] : null);
    if (vs.length !== 1)
      return [
        review(
          "Identifique a vista e a escala declarada",
          "Selecione uma janela e um título com uma única escala 1:N ou informe o denominador.",
          c.selected,
        ),
      ];
    if (ts.some((e) => e.layout !== vs[0].layout))
      return [review("Título em outro layout", "Confirme o título na mesma folha da janela.", c.selected)];
    if (!positive(vs[0].escalaViewport))
      return [
        review(
          "Escala efetiva indeterminada",
          "Confira as unidades do modelo e papel, a transformação da janela e a escala de plotagem.",
          vs,
        ),
      ];
    if (!positive(n))
      return [result("Escala efetiva", vs[0].escalaViewport, "",
        "A janela é impressa em 1:" + fmt(vs[0].escalaViewport) + ". Selecione um único título com escala para comparar.", vs)];
    return [
      compare(
        "Denominador da escala impressa",
        vs[0].escalaViewport,
        n,
        Math.max(n * 0.0001, 0.00001),
        "",
        c.selected,
      ),
    ];
  };
  methods.unidades = (c) => {
    const es = c.selected.filter((e) => length(e) !== null);
    const ref = only(annotations(c.selected).filter(t => linearUnit(t.unit)));
    const v = numeric(c.params.declarado) ?? (ref && ref.value * linearUnit(ref.unit));
    if (es.length !== 1)
      return [
        review(
          "Referência independente necessária",
          "Selecione uma linha ou cota e informe a medida conhecida em metros.",
          c.selected,
        ),
      ];
    const m = length(es[0]) * cadPlane(c);
    if (!positive(v))
      return [result("Comprimento na unidade do desenho", m, "m",
        fmt(length(es[0])) + " unidades = " + fmt(m) + " m. Selecione uma única referência independente com unidade ou informe a medida em metros.", es)];
    const r = compare("Unidade do desenho × referência", m, v, tol(c, "tol", 0.005), "m", c.selected);
    if (r.status === "alert" && m > 0) {
      const ratio = m / v,
        k = [0.001, 0.01, 0.1, 10, 100, 1000].find((f) => Math.abs(ratio / f - 1) <= 0.01);
      if (k)
        r.detail += ` A razão de ${fmt(ratio)} é compatível com conversão de unidades; confirme antes de redimensionar.`;
    }
    return [r];
  };
  methods.areas = (c) => {
    const es = c.selected.filter(e => e.fechada && e.tipo !== "viewport"),
      m = cadPlane(c, es),
      areas = es.map(area);
    if (!es.length || areas.includes(null))
      return [
        review(
          "Escolha os contornos da área",
          "Selecione apenas contornos fechados, simples e sem cruzamentos, além do texto opcional.",
          c.selected,
        ),
      ];
    const total = areas.reduce((s, a) => s + a, 0) * m * m;
    const clash = overlappingPair(es);
    if (clash)
      return [review("Contornos sobrepostos", "A soma bruta de " + fmt(total) +
        " m² inclui áreas sobrepostas. Confira se representam pavimentos diferentes e meça cada um separadamente.", clash)];
    let n = numeric(c.params.declarado), source = null, automatic = false;
    if (n === null) {
      const texts = c.selected.filter(e => e.tipo === "texto" && isModel(e));
      const candidates = annotations(texts).filter(t => !areaRestriction(t.role) && (areaUnit(t.unit) ||
        (!t.unit && (/^(a|area)( |$)/.test(t.role) || (!t.role && texts.length === 1)))));
      source = only(candidates);
      // Nunca escolher a referência por coincidência numérica com a medida.
      if (!texts.length && es.length === 1) {
        const ring = rawRing(es[0]);
        const model = (c.visible || c.doc.entidades || []).filter(isModel);
        const refs = annotations(model).filter(t => areaUnit(t.unit) && !areaRestriction(t.role) && point(t.e.pontos?.[0]));
        checkBudget(refs.length * ring.length);
        source = only(refs.filter(t => inside(t.e.pontos[0], ring)));
        if (source) {
          const p = source.e.pontos[0];
          const category = s => indexKind(s) || (/\b(lote|terreno)\b/.test(s) ? "lote" : null);
          const owner = category(normalize(es[0].camada)), tag = category(source.role);
          if ((owner && tag && owner !== tag) ||
              model.some(e => e.fechada && e.id !== es[0].id && inside(p, rawRing(e)) &&
                (!tag || tag !== owner || category(normalize(e.camada)) === tag)))
            source = null;
        }
        automatic = !!source;
      }
      if (source) n = source.value * (areaUnit(source.unit) || 1);
    }
    const sum = es.length + (es.length === 1 ? " contorno" : " contornos") + " · " + fmt(total) + " m².";
    if (n === null || n < 0)
      return [result("Área calculada", total, "m²", sum + " Selecione um único texto com a área total ou informe o valor para comparar.", es)];
    const r = compare("Soma das áreas selecionadas", total, n, tol(c, "tolArea", 0.02), "m²", source ? [...es, source.e] : es);
    if (automatic) r.note = "Referência do texto #" + source.e.id + " dentro do contorno.";
    return [r];
  };
  function contained(boundary, path, tolerance = 1e-8) {
    const lines = edges(boundary, true);
    checkBudget(lines.length * path.length);
    // Além dos vértices, testar os trechos entre interseções evita saltar o vão de um lote em U.
    const within = p => inside(p, boundary) || lines.some(([u,v]) => dist(p, project(p,u,v)) <= tolerance);
    for (const [a,b] of edges(path,true)) {
      if (!within(a)) return false;
      const cuts = [a,b];
      for (const [u,v] of lines) {
        const hit = intersection(a,b,u,v);
        if (hit) cuts.push(hit);
      }
      cuts.sort((u,v) => dist(a,u) - dist(a,v));
      for (let i=1; i<cuts.length; i++) {
        const p = cuts[i-1], q = cuts[i];
        if (!within([(p[0]+q[0])/2,(p[1]+q[1])/2])) return false;
      }
    }
    return true;
  }
  function lotFrom(c, closed) {
    if (c.lotId != null) return closed.find(e => e.id === c.lotId);
    const named = closed.filter(e => {
      const s = normalize(e.camada);
      return !indexKind(s) && /\b(lote|terreno|divisas?|limite do lote)\b/.test(s);
    });
    if (named.length) return only(named);
    const candidates = closed.map(e => ({ e, a: area(e) })).sort((a,b) => b.a - a.a);
    const first = candidates[0];
    if (!first?.a || candidates[1]?.a === first.a) return null;
    const ring = rawRing(first.e);
    return candidates.slice(1).every(x => x.a && contained(ring, rawRing(x.e))) ? first.e : null;
  }
  const ambiguousLot = es => review("Identifique o lote",
    "Não há um único lote envolvendo os contornos. Identifique o terreno em IA › Reconhecer ou restrinja a seleção.", es);
  methods.recuos = (c) => {
    const closed = c.selected.filter(e => e.fechada && e.tipo !== "viewport");
    const lines = c.selected.filter(e => !e.fechada && ["linha","polilinha"].includes(e.tipo));
    if (lines.length > 1 && closed.length < 2) return [ambiguousLot(lines)];
    const lot = (!c.lotId && closed.length <= 1 && only(lines)) || lotFrom(c,closed);
    if (!lot && closed.length === 2 && closed.every(e => positive(area(e))) && interiorsOverlap(...closed.map(rawRing))) {
      const r = clearance(closed[0], closed[1], edges(rawRing(closed[0]),true), cadPlane(c,closed), {}).at(-1);
      return [ambiguousLot(closed), review("Contornos sobrepostos",
        "A distância entre os contornos não permite concluir qual deles representa a edificação.", closed), r];
    }
    if (!lot && closed.length > 1) return [ambiguousLot(closed)];
    if (!lot || points(lot).length < 2 || (lot.fechada && !positive(area(lot))))
      return [
        review(
          "Identifique a divisa",
          "Selecione uma linha de testada ou um contorno válido do lote. Para recuo, inclua a edificação.",
          c.selected,
        ),
      ];
    const m = cadPlane(c, [lot,...closed]);
    const a = edges(rawRing(lot), !!lot.fechada),
      per = a.reduce((s, p) => s + dist(...p), 0) * m;
    const measured = finding(
      "ok",
      lot.fechada ? "Perímetro do terreno" : "Extensão da divisa",
      `${fmt(per)} m ao longo do contorno selecionado.`,
      [lot],
      { actual: per, unit: "m" },
    );
    return [measured, ...closed.filter(e => e !== lot).flatMap(e => clearance(lot, e, a, m, c.params))];
  };
  function clearance(lot, ed, a, m, params) {
    if (!ed.fechada || area(ed) === null)
      return [
        review("Contorno da edificação", "Selecione a edificação como um contorno fechado válido.", [ed]),
      ];
    const b = edges(rawRing(ed), true);
    checkBudget(a.length * b.length);
    let best = null,
      min = Infinity;
    for (const l of a)
      for (const r of b) {
        const near = closest(...l, ...r),
          d = dist(...near);
        if (d < min) {
          min = d;
          best = near;
        }
      }
    const distance = min * m,
      limit = numeric(params.minimo),
      eps = tol({params}, "tol", 0.005);
    const list = [];
    const outside = lot.fechada && !contained(rawRing(lot), rawRing(ed), eps / m);
    if (outside) {
      list.push(
        finding(
          "alert",
          "Edificação ultrapassa o terreno",
          "Parte do contorno da edificação fica fora do terreno, além da tolerância informada.",
          [lot, ed],
        ),
      );
    }
    if (limit !== null && limit < 0)
      return [...list, review("Recuo mínimo inválido", "Informe um mínimo a partir de zero.", [lot, ed])];
    list.push(
      limit === null
        ? finding(
            "review",
            "Recuo geométrico",
            `Menor distância entre os contornos: ${fmt(distance)} m. Informe o mínimo aplicável para avaliar o atendimento.`,
            [lot, ed],
            { actual: distance, unit: "m", segments: [best] },
          )
        : compare("Recuo à divisa selecionada", distance, limit, eps, "m", [lot, ed], "min", { segments: [best] }),
    );
    if (outside && list.at(-1).status === "ok") {
      list.at(-1).status = "review";
      list.at(-1).detail += " A distância não comprova o recuo porque a edificação ultrapassa o terreno.";
    }
    return list;
  }
  function interiorsOverlap(a, b) {
    const ea = edges(a, true),
      eb = edges(b, true);
    checkBudget(ea.length * eb.length);
    for (const [p, q] of ea)
      for (const [r, s] of eb)
        if (cross(p, q, r) * cross(p, q, s) < 0 && cross(r, s, p) * cross(r, s, q) < 0) return true;
    const strictlyIn = (p, ring, bound) =>
      inside(p, ring) && bound.every(([u, v]) => dist(p, project(p, u, v)) > 1e-9);
    for (const [p, q] of ea)
      if (strictlyIn(p, b, eb) || strictlyIn([(p[0] + q[0]) / 2, (p[1] + q[1]) / 2], b, eb)) return true;
    return (
      eb.some(([p, q]) => strictlyIn(p, a, ea) || strictlyIn([(p[0] + q[0]) / 2, (p[1] + q[1]) / 2], a, ea)) ||
      (Math.abs(Math.abs(signedArea(a)) - Math.abs(signedArea(b))) <= 1e-9 &&
        a.every((p) => eb.some(([u, v]) => dist(p, project(p, u, v)) < 1e-9)))
    );
  }
  function overlappingPair(es) {
    if (es.length < 2) return null;
    const rings = es.map(rawRing);
    // Limite acumulado, inclusive para grandes seleções de contornos simples.
    let work = 0;
    for (let i = 0; i < es.length; i++)
      for (let j = i + 1; j < es.length; j++) {
        work += rings[i].length * rings[j].length;
        checkBudget(work);
        if (interiorsOverlap(rings[i], rings[j])) return [es[i], es[j]];
      }
    return null;
  }
  function indexKind(label) {
    if (/\b(nao (computavel|permeavel)|impermeavel)\b/.test(label)) return "excluir";
    if (/\b(to|taxa de ocupacao|ocupacao|projecao|edificacao|construcao)\b/.test(label)) return "ocupacao";
    if (/\b(tp|permeabilidade|permeavel|jardim|grama)\b/.test(label)) return "permeavel";
    if (/\b(ca|aproveitamento|computavel|pavimento|pav|terreo)\b/.test(label)) return "coeficiente";
    return null;
  }
  methods.indices = (c) => {
    const closed = c.selected.filter(e => e.fechada && e.tipo !== "viewport"),
      lot = lotFrom(c,closed);
    if (!lot && closed.length > 1) return [ambiguousLot(closed)];
    const candidates = closed.filter(e => e !== lot),
      refs = annotations(c.selected).filter(t => (!t.unit || t.unit === "%") &&
        /^(to|tp|ca|ocupacao|aproveitamento|permeabilidade|taxa de (ocupacao|permeabilidade)|coeficiente de aproveitamento|)$/.test(t.role)),
      kind = e => c.classified ? c.params.indice : indexKind(normalize(e.camada)),
      unique = kinds => only([...new Set(kinds.filter(k => k && k !== "excluir"))]),
      requested = c.params.indice || unique(refs.map(t => indexKind(t.role)));
    const modes = candidates.map(kind), mode = requested || unique(modes);
    if (!mode && modes.some(Boolean))
      return [review("Escolha o índice", "Há áreas de categorias diferentes. Escolha o índice ou restrinja a seleção.", candidates)];
    const unknown = candidates.filter(e => !kind(e));
    if (unknown.length && modes.some(Boolean))
      return [review("Contornos sem categoria",
        "Confirme a classe dos contornos destacados em IA › Reconhecer ou restrinja a seleção às áreas de um único índice.", unknown)];
    // Sem nenhuma categoria, preserva a seleção manual das parcelas feita pelo analista.
    const parts = unknown.length ? unknown : candidates.filter(e => kind(e) === mode);
    // A unidade se cancela no quociente de áreas do mesmo modelo.
    requireModel(c,closed);
    const a = area(lot),
      areas = parts.map(area);
    if (!positive(a) || !areas.length || areas.some((n) => !positive(n)))
      return [
        review(
          "Selecione terreno e áreas classificadas",
          "Selecione o lote e pelo menos um contorno simples e fechado da categoria a calcular.",
          c.selected,
        ),
      ];
    if (mode !== "coeficiente") {
      const boundary = rawRing(lot);
      for (const e of parts)
        if (!contained(boundary,rawRing(e)))
          return [
            review(
              "Área fora do terreno",
              "Parte da área selecionada está fora do lote. Confirme os limites antes de calcular o índice.",
              [lot, e],
            ),
          ];
      const clash = overlappingPair(parts);
      if (clash)
        return [review("Áreas sobrepostas", "Selecione áreas disjuntas para evitar dupla contagem da projeção horizontal.",clash)];
    }
    const v = (areas.reduce((s, n) => s + n, 0) / a) * (mode === "coeficiente" ? 1 : 100);
    if (!mode)
      return [result("Relação entre as áreas", v, "%",
        fmt(v) + "% do terreno #" + lot.id + ". Escolha o índice para comparar os valores.", [lot,...parts])];
    const label = {
      ocupacao: "Taxa de ocupação",
      permeavel: "Taxa de permeabilidade",
      coeficiente: "Coeficiente de aproveitamento",
    }[mode];
    const unit = mode === "coeficiente" ? "" : "%",
      eps = tol(c, "tolIndice", 0.01),
      ref = only(refs.filter(t => (indexKind(t.role) === mode || (!t.role && t.unit === "%")) &&
        !(mode === "coeficiente" && t.unit))),
      n = numeric(c.params.declarado) ?? ref?.value ?? null,
      limit = numeric(c.params.limite),
      list = [];
    const used = [lot,...parts];
    if ((n !== null && n < 0) || (limit !== null && limit < 0))
      return [review("Índice negativo", "Confira o índice declarado e o limite informado.", used)];
    if (unit && numeric(c.params.declarado) === null && ref && !ref.unit && ref.value > 0 && ref.value <= 1)
      list.push(result(label, v, unit, `Índice calculado: ${fmt(v)} %. O texto “${String(ref.e.texto).trim()}” não traz “%” e pode indicar ${fmt(ref.value)} % ou ${fmt(ref.value * 100)} %. Informe o índice declarado em % para comparar.`, [...used,ref.e]));
    else if (n !== null) list.push(compare(label + " × quadro declarado", v, n, eps, unit, ref ? [...used,ref.e] : used));
    if (limit !== null)
      list.push(
        compare(
          label + " × limite informado",
          v,
          limit,
          eps,
          unit,
          used,
          mode === "permeavel" ? "min" : "max",
        ),
      );
    if (!list.length)
      list.push(
        finding(
          "review",
          label,
          `Índice calculado: ${fmt(v)} ${unit}. Informe o valor declarado ou limite para comparar.`,
          used,
          { actual: v, unit },
        ),
      );
    for (const r of list) r.note = "Terreno #" + lot.id + " · " + parts.length + " área(s) considerada(s)" +
      (parts.length < candidates.length ? " · " + (candidates.length - parts.length) + " de outra categoria excluída(s)." : ".");
    return list;
  };
  const linear = t => t && (t.unit ? linearUnit(t.unit) : 1) ? t.value * (linearUnit(t.unit) || 1) : null;
  const byLabel = (ts, pattern) => linear(only(ts.filter(t => pattern.test(t.role))));
  function levels(ts, params = {}) {
    const marked = ts.filter(t => /^(nv|nivel|cota de nivel|piso acabado|nivel (inferior|superior|inicial|final))$/.test(t.role)
      || (!t.role && /^\s*[+\-−±]/.test(t.e.texto)));
    const other = ts.filter(t => !t.role && !marked.includes(t) && finite(linear(t)));
    const values = (marked.length >= 2 ? marked : [...marked,...other]).filter(t => finite(linear(t)));
    let a = numeric(params.inferior), b = numeric(params.superior);
    // Níveis com rótulo não podem trocar de papel para que o desnível fique positivo.
    const inferior = "nivel inferior", superior = "nivel superior";
    if (values.length === 2) {
      const [lo,hi] = values.sort((x,y) => linear(x)-linear(y));
      const invertidos = lo.role === superior || hi.role === inferior;
      const abaixo = invertidos ? hi : lo, acima = invertidos ? lo : hi;
      if (abaixo.role !== superior && acima.role !== inferior) {
        a ??= linear(abaixo); b ??= linear(acima);
      }
    }
    if (values.length === 1 && (a !== null || b !== null)) {
      if (values[0].role !== superior) a ??= linear(values[0]);
      if (values[0].role !== inferior) b ??= linear(values[0]);
    }
    return { rise: a !== null && b !== null && b > a ? b-a : null, height: marked.length === 2 ? linear(only(other)) : null };
  }
  function singleDistance(c) {
    const e = only(c.selected.filter(e => e.tipo === "linha" || ["linear","alinhada"].includes(e.tipoCota)));
    return e && length(e) !== null ? length(e) * cadPlane(c,[e]) : null;
  }
  methods.rampas = (c) => {
    const p = c.params, ts = annotations(c.selected),
      rise = numeric(p.desnivel) ?? byLabel(ts,/^(desnivel|dh|Δh|diferenca de nivel)$/i) ?? levels(ts).rise;
    // Um número decimal é altura, nunca quantidade. O texto da quantidade não serve também de altura.
    const counts = c.selected.filter(e => e.tipo === "texto" && !/\d[.,]\d|[-−–]\s*\d/.test(e.texto))
        .map(e => ({ e, m: normalize(e.texto).match(/^(?:n(?:umero|[º°o])? de )?espelhos?\s*[:=]?\s*(\d+)$|^(\d+)\s*espelhos?$/) }))
        .filter(x => x.m);
    const steps = numeric(p.espelhos) ?? (counts.length === 1 ? Number(counts[0].m[1] || counts[0].m[2]) : null);
    const h = numeric(p.altura) ?? byLabel(ts.filter(t => !counts.some(x => x.e === t.e)),/^(altura do espelho|espelho|e)$/);
    if (p.modo === "escada" || (!p.modo && (steps !== null || h !== null))) {
      if (!Number.isInteger(steps) || steps < 1 || !positive(h))
        return [
          review(
            "Dados da escada",
            "Informe número inteiro de espelhos e altura de cada espelho em metros.",
            c.selected,
          ),
        ];
      if (rise === null)
        return [result("Altura da escada", steps*h, "m",
          steps + (steps === 1 ? " espelho × " : " espelhos × ") + fmt(h) + " m = " + fmt(steps*h) + " m. Informe o desnível para comparar.", c.selected)];
      if (!positive(rise)) return [review("Desnível inválido", "Informe uma altura positiva entre os pisos.",c.selected)];
      return [
        compare(
          `Escada · ${steps} ${steps === 1 ? "espelho" : "espelhos"} × ${fmt(h)} m`,
          steps * h,
          rise,
          tol(c, "tol", 0.005),
          "m",
          c.selected,
        ),
      ];
    }
    if (!positive(rise))
      return [review("Desnível entre pisos", "Selecione os dois níveis, um texto de desnível ou informe o valor absoluto em metros.", c.selected)];
    const run = numeric(p.percurso) ?? byLabel(ts,/^(projecao horizontal|percurso horizontal|comprimento horizontal)$/) ?? singleDistance(c);
    const grade = numeric(p.inclinacao) ?? only(ts.filter(t => t.unit === "%" &&
      /^(|rampa|(?:rampa )?(?:i|inclinacao|declividade))$/.test(t.role)))?.value ?? null;
    if (!positive(run))
      return [
        review(
          "Comprimento horizontal",
          "Informe a projeção horizontal da rampa em metros ou selecione a linha que a representa na planta.",
          c.selected,
        ),
      ];
    const actual = (rise / run) * 100;
    if (grade === null)
      return [
        finding(
          "review",
          "Inclinação calculada",
          `${fmt(rise)} m ÷ ${fmt(run)} m = ${fmt(actual)}%. Informe a inclinação declarada para comparar.`,
          c.selected,
          { actual, unit: "%" },
        ),
      ];
    return [compare("Inclinação da rampa", actual, grade, tol(c, "tolRampa", 0.1), "%", c.selected)];
  };
  methods.larguras = (c) => {
    const m = cadPlane(c),
      min = numeric(c.params.minimo),
      eps = tol(c, "tol", 0.005);
    if (min !== null && !positive(min))
      return [review("Largura mínima inválida", "Informe um limite maior que zero.", c.selected)];
    function width(title, n, es, extra) {
      return min !== null ? compare(title,n,min,eps,"m",es,"min",extra)
        : result(title,n,"m",fmt(n) + " m. Informe a largura mínima para comparar.",es,extra);
    }
    if (c.picked?.length === 2 && c.picked.every(point))
      return [
        width("Largura livre entre os pontos", dist(...c.picked) * m, c.selected, {
          segments: [c.picked],
        }),
      ];
    const distances = c.selected.filter(e => length(e) !== null);
    return distances.length
      ? distances.map(e => width("Largura livre selecionada",length(e)*m,[e]))
      : [
          review(
            "Selecione a largura livre",
            "Escolha uma ou mais linhas ou cotas de abertura ou marque os pontos da passagem.",
          ),
        ];
  };
  methods.niveis = (c) => {
    const ts = annotations(c.selected);
    const {rise,height: indicated} = levels(ts,c.params);
    const height = numeric(c.params.altDeclarada) ?? byLabel(ts,/^(piso a piso|altura entre pisos|altura piso a piso)$/) ?? singleDistance(c) ?? indicated;
    if (rise === null)
      return [
        review(
          "Identifique os dois níveis",
          "Selecione dois níveis distintos ou informe o inferior e o superior. Para comparar, selecione também uma cota de piso a piso.",
          c.selected,
        ),
      ];
    if (!positive(height))
      return [result("Desnível entre pisos",rise,"m",fmt(rise) + " m. Selecione uma única cota de piso a piso ou informe a altura para comparar.",c.selected)];
    return [compare("Níveis × altura entre pisos", rise, height, tol(c, "tol", 0.005), "m", c.selected)];
  };
  function checkBudget(pairs) {
    if (pairs > 6000000)
      throw new Error(
        "Geometria extensa para comparação interativa. Restrinja a seleção ou divida o contorno para conferir.",
      );
  }
  methods.qgis = (c) => {
    const g = c.gis,
      lot = only(c.selected.filter(e => e.fechada && e.tipo !== "viewport"));
    if (!g?.points?.length || !g.points.every(point))
      return [
        review(
          "Importe um lote do QGIS",
          "Escolha o lote cadastral que corresponde ao terreno analisado.",
          c.selected,
        ),
      ];
    if (!positive(area(lot)))
      return [
        review(
          "Contorno CAD do lote",
          "Selecione um único polígono simples e fechado no espaço Model.",
          c.selected,
        ),
      ];
    const m = cadPlane(c),
      a = area(lot) * m * m,
      ref = g.rings?.length ? g.rings : [g.points];
    if (ref.some((r) => r.length < 3 || !r.every(point)))
      return [review("Geometria cadastral incompleta", "O lote importado contém um anel inválido.", [lot])];
    const refArea = Math.abs(signedArea(ref[0])) - ref.slice(1).reduce((n, r) => n + Math.abs(signedArea(r)), 0);
    if (!positive(refArea))
      return [review("Área cadastral inválida", "Confirme as partes e os vazios do lote no QGIS.", [lot])];
    const out = [
      compare(`Área CAD × lote ${g.parcelId || "do QGIS"}`, a, refArea, tol(c, "tolArea", 0.02), "m²", [lot]),
    ];
    const mode = c.params.referencial,
      dx = mode === "local" ? numeric(c.params.leste) : 0,
      dy = mode === "local" ? numeric(c.params.norte) : 0;
    if (!["utm", "local"].includes(mode) || dx === null || dy === null)
      return [
        ...out,
        review(
          "Confirme o referencial",
          "Para comparar posições, confirme UTM 24S ou informe a translação conhecida com eixos paralelos.",
          [lot],
        ),
      ];
    const ring = rawRing(lot).map(([x, y]) => [x * m + dx, y * m + dy]);
    const outer = ref[0];
    const cadEdges = edges(ring, true),
      refEdges = edges(outer, true);
    checkBudget(ring.length * outer.length * 4);
    function maxBoundarySample(r, lines) {
      let max = 0;
      for (const [a, b] of edges(r, true))
        for (const p of [a, [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2]])
          max = Math.max(max, Math.min(...lines.map(([u, v]) => dist(p, project(p, u, v)))));
      return max;
    }
    const separation = Math.max(maxBoundarySample(ring, refEdges), maxBoundarySample(outer, cadEdges));
    out.push(compare("Afastamento amostrado entre divisas", separation, 0, tol(c, "tol", 0.005), "m", [lot]));
    out.at(-1).detail += " Amostragem bidirecional nos vértices e meios dos segmentos externos.";
    if (ref.length > 1)
      out.push(
        review(
          "Vazios no cadastro",
          "A área desconta os vazios do lote. A comparação de posição usa somente o limite exterior.",
          [lot],
        ),
      );
    const names = new Set();
    for (const z of g.zones || []) {
      const rr = z.rings?.length ? z.rings : [z.points];
      if (!rr[0]?.length) continue;
      if (interiorsOverlap(ring, rr[0]) && !rr.slice(1).some(h => contained(h, ring)))
        names.add(z.name);
    }
    if (g.zones?.length)
      out.push(
        finding(
          names.size ? "ok" : "review",
          "Zonas do lote cadastral que também interceptam o contorno CAD",
          names.size
            ? [...names].filter(Boolean).join(", ")
            : "Nenhuma sobreposição identificada nos polígonos de zoneamento importados.",
          [lot],
        ),
      );
    else if (g.zone)
      out.push(
        finding(
          "review",
          "Zona do lote cadastral",
          `${g.zone}. O nome acompanha o cadastro; a incidência no CAD requer o polígono da zona.`,
          [lot],
        ),
      );
    return out;
  };
  function geometryKey(e) {
    const coords = rawRing(e, true).map((p) => p.map((x) => (Object.is(x, -0) ? 0 : x)).join(","));
    function canonical(list) {
      if (!list.length) return "";
      if (e.fechada) {
        let first = 0;
        for (let i = 1; i < list.length; i++) if (list[i] < list[first]) first = i;
        list = list.slice(first).concat(list.slice(0, first));
      }
      return list.join(";");
    }
    const forward = canonical(coords),
      back = canonical(coords.slice().reverse());
    return JSON.stringify([e.layout, e.tipo, e.fechada || false, forward < back ? forward : back]);
  }
  function signature(e) {
    return JSON.stringify([
      geometryKey(e),
      e.camada,
      e.cor,
      e.texto,
      e.tipoCota,
      e.medida,
      e.pontosCota,
      e.fatorCota,
      e.precisao,
      e.escalaViewport,
      e.area,
      e.anguloCota,
      e.arredondamento,
      e.rotacao,
      e.alturaTexto,
      e.formatoCota,
      e.posicaoTexto,
      e.textoOriginal,
      e.centroModelo,
      e.fatorViewport,
      e.aneis,
      e.camadasCongeladas?.slice().sort(),
    ]);
  }
  methods.revisoes = (c) => {
    if (!c.revision)
      return [
        review(
          "Abra a revisão anterior",
          "Use o arquivo anterior do mesmo projeto para localizar mudanças.",
          c.selected,
        ),
      ];
    const old = c.revision.entidades || [],
      cur = c.doc.entidades || [],
      out = [];
    for (const [source, doc] of [["Desenho atual", c.doc], ["Revisão anterior", c.revision]]) {
      const warnings = doc.limitacoes ?? doc.avisos ?? [];
      if (warnings.length || doc.projecaoParcial)
        out.push(review("Comparação parcial · " + source, (doc.nome || source) + " · " +
          (warnings.join(" ") || "Parte da geometria não foi carregada.")));
    }
    if (!old.length && !cur.length && !out.length)
      return [
        review("Revisões sem entidades para comparar", "Confira os avisos de leitura de ambos os desenhos."),
      ];
    if (physical(c) !== numeric(c.revision.metrosPorUnidade))
      out.push(
        review(
          "Unidades diferentes entre revisões",
          "As coordenadas são comparadas nas unidades originais. Confirme a convenção antes de interpretar diferenças.",
        ),
      );
    const limited = c.selected.length > 0,
      scope = limited ? c.selected : cur;
    const previous = new Map(old.map((e) => [e.id, e])),
      available = new Set(old),
      pending = [];
    // Reserve primeiro os pares idênticos, depois o conteúdo renumerado. Uma exportação pode reutilizar handles.
    for (const e of scope) {
      const before = previous.get(e.id);
      if (before && signature(e) === signature(before)) available.delete(before);
      else pending.push(e);
    }
    const signatures = new Map();
    for (const e of available) {
      const key = signature(e);
      if (!signatures.has(key)) signatures.set(key, []);
      signatures.get(key).push(e);
    }
    const changed = pending.filter(e => {
      const matches = signatures.get(signature(e));
      if (!matches?.length) return true;
      available.delete(matches.pop());
      return false;
    });
    for (const e of changed) {
      const before = previous.get(e.id);
      if (available.has(before) && before.tipo === e.tipo) {
        available.delete(before);
        const changes = [];
        if (geometryKey(e) !== geometryKey(before)) changes.push("geometria ou layout");
        if (before.texto !== e.texto) changes.push(`texto de “${before.texto ?? ""}” para “${e.texto ?? ""}”`);
        if (before.camada !== e.camada) changes.push(`camada de ${before.camada} para ${e.camada}`);
        if (before.cor !== e.cor) changes.push(`cor efetiva de ${before.cor ?? "desconhecida"} para ${e.cor ?? "desconhecida"}`);
        if (before.escalaViewport !== e.escalaViewport) changes.push("escala da janela");
        out.push(
          finding(
            "alert",
            "Entidade modificada",
            changes.length ? changes.join(" · ") : "Alteração nas propriedades de medida ou apresentação.",
            [e],
            { revisionIds: [before.id], note: "Correspondência provável pelo tipo e identificador. Confirme a origem das revisões." },
          ),
        );
      } else out.push(finding("alert", "Entidade acrescentada", `${e.tipo} · ${e.camada} · ${e.layout}`, [e]));
    }
    if (!limited)
      for (const e of available)
        out.push(
          finding("alert", "Entidade removida", `${e.tipo} · ${e.camada} · ${e.layout} na revisão anterior.`, [], {
            revisionIds: [e.id],
          }),
        );
    if (!out.length)
      out.push(
        finding(
          "ok",
          "Entidades comparadas sem diferenças",
          `${scope.length} entidades na comparação de geometria e propriedades disponíveis. ` +
            (pending.length ? `${pending.length} correspondência(s) por conteúdo idêntico com identificadores diferentes.` : ""),
          limited ? scope : [],
        ),
      );
    return out;
  };
  methods.qualidade = (c) => {
    const es = c.selected.length ? c.selected : c.doc.entidades || [],
      out = [],
      seen = new Map();
    for (const e of es) {
      if (points(e).length) {
        const key = signature({ ...e, pontosCota: undefined, cor: undefined });
        const duplicate = seen.get(key);
        if (duplicate)
          out.push(
            finding(
              "alert",
              "Entidades coincidentes na mesma camada",
              `${e.tipo} · ${e.camada} · mesma geometria e propriedades disponíveis.`,
              [duplicate, e],
            ),
          );
        else seen.set(key, e);
      }
      if (e.tipo === "polilinha") {
        if (!e.fechada && points(e).length >= 2)
          out.push(
            review(
              "Polilinha aberta",
              `Se representar área, confira o fechamento. Distância entre extremos: ${fmt(dist(points(e)[0], points(e).at(-1)))} unidades do desenho.`,
              [e],
            ),
          );
        else if (area(e) === null)
          out.push(
            finding(
              "alert",
              "Contorno inválido para cálculo de área",
              "A geometria está degenerada ou cruza o próprio contorno.",
              [e],
            ),
          );
      }
      if (e.tipo === "linha" && length(e) === 0)
        out.push(finding("alert", "Linha de comprimento zero", "Os dois extremos coincidem.", [e]));
      if (e.tipo === "texto" && measureText(e.texto))
        out.push(
          review(
            "Medida em texto solto",
            "Pode ser uma anotação legítima ou uma cota explodida. Para conferir, marque os extremos e use Cotas.",
            [e],
          ),
        );
    }
    if (!es.length)
      return [review("Desenho sem entidades para inspecionar", "Abra um DWG com geometria suportada.")];
    if (!out.length)
      out.push(
        finding(
          "ok",
          "Qualidade da seleção",
          `Nenhuma ocorrência nas verificações geométricas aplicáveis a ${es.length} entidades.`,
          [],
        ),
      );
    return out;
  };
  function run(id, ctx) {
    const c = { ...ctx, params: ctx?.params || {}, selected: ctx?.selected || [] };
    if (!c.doc) return [review("Abra um desenho", "A conferência precisa de uma prancha carregada.")];
    try {
      if (!Object.hasOwn(methods, id)) throw new Error("Ferramenta de conferência desconhecida.");
      for (const field of tools.find(t => t.id === id).fields) {
        const value = c.params[field.key];
        if (field.type === "number" && value != null && String(value).trim() && numeric(value) === null)
          throw new Error("Informe um número válido em " + field.label + ".");
      }
      const findings = methods[id](c);
      if (findings.some(r => r.actual != null && !finite(r.actual)))
        throw new Error("Medida fora da faixa numérica. Confira as unidades.");
      return findings;
    } catch (e) {
      return [review("Confirmação necessária", e.message, c.selected)];
    }
  }
  // geo: as mesmas funções de geometria das conferências, só leitura, para a conferência automática (cad-ia-conferencia.js) medir
  // igual a elas em vez de repetir o cálculo.
  globalThis.CadChecks = { tools, run, areaRestriction, geo: { isModel, rawRing, area, inside, edges, dist, project, compare } };
  if (typeof module !== "undefined" && module.exports) module.exports = globalThis.CadChecks;
})();
