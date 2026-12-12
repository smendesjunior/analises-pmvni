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
      "Selecione a cota total primeiro e depois as parciais da mesma cadeia. Os extremos e a continuidade também são conferidos.",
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
      "Selecione a divisa ou o contorno do lote primeiro e a edificação depois. Para conferir a testada, escolha apenas a linha desse lado.",
      [unit, number("minimo", "Recuo mínimo (m)", "Opcional. Informe a regra aplicável."), tolerance],
    ],
    [
      "indices",
      "Índices urbanísticos",
      "Selecione o terreno primeiro e depois as áreas de projeção, permeáveis ou computáveis, conforme o índice. Selecione áreas computáveis de cada pavimento separadamente.",
      [
        choice("indice", "Índice", [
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
      "Selecione o percurso horizontal em planta ou informe sua extensão. Em escadas, informe espelhos e altura. Compare com o desnível entre pisos.",
      [
        choice("modo", "Elemento", [
          ["rampa", "Rampa"],
          ["escada", "Escada"],
        ]),
        unit,
        number("desnivel", "Desnível entre pisos (m)", "Obrigatório."),
        number("percurso", "Projeção horizontal da rampa (m)", "Use a distância em planta, sem a hipotenusa."),
        number("inclinacao", "Inclinação declarada (%)", "Obrigatória para comparar a rampa."),
        number("espelhos", "Número de espelhos", "Para escada."),
        number("altura", "Altura do espelho (m)", "Para escada."),
        number("tolRampa", "Tolerância de inclinação (p.p.)", "Para rampa.", 0.1),
        tolerance,
      ],
    ],
    [
      "larguras",
      "Larguras mínimas",
      "Selecione as cotas ou linhas que medem a passagem livre. Para medir manualmente, marque dois pontos. Informe o mínimo aplicável.",
      [unit, number("minimo", "Largura mínima exigida (m)", "Obrigatória."), tolerance],
    ],
    [
      "niveis",
      "Níveis entre vistas",
      "Selecione na ordem: nível inferior, nível superior e cota de piso a piso da outra vista. Textos de nível sem unidade usam metros. Também pode informar os três valores.",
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
  function measureText(s) {
    // Aceita uma única medida, inclusive "Área: 15,20 m²". Rejeita cotas ambíguas como 3 x 4.
    const m = String(s ?? "")
      .trim()
      .match(/^(?:[^\d+.,\-]*?[:=]\s*)?([+-]?(?:\d+(?:[.,]\d+)?|[.,]\d+))\s*(mm²?|cm²?|m²?|m2|cm2|mm2|%)?$/i);
    return m ? { value: numeric(m[1]), unit: (m[2] || "").toLowerCase().replace("2", "²") } : null;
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
  function declaredValue(c, key, kind) {
    const manual = numeric(c.params[key]);
    if (manual !== null) return manual;
    const ts = c.selected.filter((e) => e.tipo === "texto");
    return ts.length === 1 ? readValue(ts[0].texto, kind) : null;
  }
  function compare(title, actual, expected, tolerance, unit, es, mode = "equal", extra = {}) {
    const diff = actual - expected;
    const ok =
      mode === "min" ? diff >= -tolerance : mode === "max" ? diff <= tolerance : Math.abs(diff) <= tolerance;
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
  function cadPlane(c, es = c.selected) {
    if ((!es.length && c.layout && !isModel({ layout: c.layout })) || es.some((e) => !isModel(e)))
      throw new Error(
        "Selecione geometria no espaço Model. Medidas em papel exigem o vínculo com a janela correspondente.",
      );
    return getScale(c);
  }
  function rawRing(e) {
    let p = points(e);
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
  function printedMeasure(e, scale) {
    const txt = (e.texto ?? "").trim(),
      factor = e.fatorCota ?? 1;
    if (!positive(factor) || e.unidadeCotaLocal) return null;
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
        ? 0.5 * 10 ** -e.precisao * (fromName[e.formatoCota] || k)
        : 0;
    return compare("Cota angular escrita", actual, numeric(match[1]) * k, tol, "°", [e]);
  }
  methods.cotas = (c) => {
    const selected = c.selected,
      dims = selected.filter((e) => e.tipo === "cota"),
      items = [];
    const eps = tol(c, "tol", 0.005);
    if (c.picked?.length === 2 && c.picked.every(point)) {
      const scale = cadPlane(c);
      const ts = selected.filter((e) => e.tipo === "texto");
      const n = ts.length === 1 ? readValue(ts[0].texto, "length", scale) : null;
      if (n === null)
        items.push(
          review("Texto da medida", "Selecione um texto numérico com unidade ou na unidade do desenho.", ts),
        );
      else
        items.push(
          compare("Medida entre pontos marcados", dist(...c.picked) * scale, n, eps, "m", ts, "equal", {
            segments: [c.picked],
          }),
        );
    }
    for (const e of dims) {
      if (e.texto && /^\s+$/.test(e.texto)) {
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
        r.status = Math.abs(rounded - expected) <= eps ? "ok" : "alert";
        r.detail += " Medida com o arredondamento do estilo: " + fmt(rounded) + " m.";
      }
      items.push(r);
    }
    return items.length
      ? items
      : [review("Selecione uma cota", "Para uma medida explodida, selecione o texto e marque os dois pontos.")];
  };
  methods.cadeia = (c) => {
    const es = c.selected;
    if (
      es.length < 3 ||
      es.some(
        (e) =>
          !["linear", "alinhada"].includes(e.tipoCota) ||
          e.tipo !== "cota" ||
          length(e) === null ||
          e.pontosCota?.length !== 2,
      )
    )
      return [
        review(
          "Cota total e parciais",
          "Selecione pelo menos três cotas lineares com pontos de definição, começando pela total.",
          es,
        ),
      ];
    const scale = cadPlane(c),
      eps = tol(c, "tol", 0.005),
      [a, b] = es[0].pontosCota,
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
      es.some((e) => e.pontosCota.some((p) => (Math.abs(cross(a, b, p)) / d) * scale > eps)) ||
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
      [...String(e.texto).matchAll(/\b1\s*:\s*(\d+(?:[.,]\d+)?)/g)].map((m) => numeric(m[1])),
    );
    const n = numeric(c.params.declarado) ?? (scales.length === 1 ? scales[0] : null);
    if (vs.length !== 1 || !positive(n))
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
    const v = declaredValue(c, "declarado", "length");
    if (es.length !== 1 || !positive(v))
      return [
        review(
          "Referência independente necessária",
          "Selecione uma linha ou cota e informe a medida conhecida em metros.",
          c.selected,
        ),
      ];
    const m = length(es[0]) * cadPlane(c);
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
    const es = c.selected.filter((e) => e.tipo !== "texto"),
      m = cadPlane(c, es),
      n = declaredValue(c, "declarado", "area");
    if (!es.length || es.some((e) => area(e) === null))
      return [
        review(
          "Escolha os contornos da área",
          "Selecione apenas contornos fechados, simples e sem cruzamentos, além do texto opcional.",
          c.selected,
        ),
      ];
    if (n === null || n < 0)
      return [
        review(
          "Área calculada; falta a referência",
          `Soma geométrica: ${fmt(es.reduce((s, e) => s + area(e), 0) * m * m)} m². Selecione um texto ou informe a área declarada.`,
          es,
        ),
      ];
    return [
      compare(
        "Soma das áreas selecionadas",
        es.reduce((s, e) => s + area(e), 0) * m * m,
        n,
        tol(c, "tolArea", 0.02),
        "m²",
        c.selected,
      ),
    ];
  };
  methods.recuos = (c) => {
    const [lot, ed] = c.selected,
      m = cadPlane(c);
    if (c.selected.length < 1 || c.selected.length > 2 || points(lot).length < 2)
      return [
        review(
          "Identifique a divisa",
          "Selecione primeiro uma linha de testada ou o polígono do lote. Para recuo, selecione a edificação em seguida.",
          c.selected,
        ),
      ];
    const a = edges(rawRing(lot), !!lot.fechada),
      per = a.reduce((s, p) => s + dist(...p), 0) * m;
    const measured = finding(
      "ok",
      lot.fechada ? "Perímetro do terreno" : "Extensão da divisa",
      `${fmt(per)} m ao longo do contorno selecionado.`,
      [lot],
      { actual: per, unit: "m" },
    );
    if (!ed) return [measured];
    if (!ed.fechada || area(ed) === null)
      return [
        measured,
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
      limit = numeric(c.params.minimo),
      eps = tol(c, "tol", 0.005);
    const list = [measured];
    if (
      lot.fechada &&
      rawRing(ed).some((p) => !inside(p, rawRing(lot)) && a.every(([x, y]) => dist(p, project(p, x, y)) * m > eps))
    ) {
      list.push(
        finding(
          "alert",
          "Edificação ultrapassa o terreno",
          "Ao menos um vértice da edificação está fora do contorno cadastrado no desenho.",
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
    return list;
  };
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
  methods.indices = (c) => {
    const [lot, ...parts] = c.selected,
      mode = c.params.indice || "ocupacao";
    cadPlane(c);
    const a = area(lot),
      areas = parts.map(area);
    if (!positive(a) || !areas.length || areas.some((n) => !positive(n)))
      return [
        review(
          "Selecione terreno e áreas classificadas",
          "O primeiro contorno é o terreno. Os seguintes são as áreas que você confirmou para este índice.",
          c.selected,
        ),
      ];
    if (mode !== "coeficiente") {
      const boundary = rawRing(lot),
        perimeter = edges(boundary, true);
      for (const e of parts)
        if (
          rawRing(e).some(
            (p) => !inside(p, boundary) && !perimeter.some(([u, v]) => dist(p, project(p, u, v)) <= 1e-8),
          )
        )
          return [
            review(
              "Área fora do terreno",
              "Parte da área selecionada está fora do lote. Confirme os limites antes de calcular o índice.",
              [lot, e],
            ),
          ];
      for (let i = 0; i < parts.length; i++)
        for (let j = i + 1; j < parts.length; j++)
          if (interiorsOverlap(rawRing(parts[i]), rawRing(parts[j])))
            return [
              review(
                "Áreas sobrepostas",
                "Selecione áreas disjuntas para evitar dupla contagem da projeção horizontal.",
                [parts[i], parts[j]],
              ),
            ];
    }
    const v = (areas.reduce((s, n) => s + n, 0) / a) * (mode === "coeficiente" ? 1 : 100);
    const label = {
      ocupacao: "Taxa de ocupação",
      permeavel: "Taxa de permeabilidade",
      coeficiente: "Coeficiente de aproveitamento",
    }[mode];
    const unit = mode === "coeficiente" ? "" : "%",
      eps = tol(c, "tolIndice", 0.01),
      n = numeric(c.params.declarado),
      limit = numeric(c.params.limite),
      list = [];
    if (n !== null) list.push(compare(label + " × quadro declarado", v, n, eps, unit, c.selected));
    if (limit !== null)
      list.push(
        compare(
          label + " × limite informado",
          v,
          limit,
          eps,
          unit,
          c.selected,
          mode === "permeavel" ? "min" : "max",
        ),
      );
    if (!list.length)
      list.push(
        finding(
          "review",
          label,
          `Índice calculado: ${fmt(v)} ${unit}. Informe o valor declarado ou limite para comparar.`,
          c.selected,
          { actual: v, unit },
        ),
      );
    return list;
  };
  methods.rampas = (c) => {
    const p = c.params,
      rise = numeric(p.desnivel);
    if (!positive(rise))
      return [review("Desnível entre pisos", "Informe o valor absoluto do desnível em metros.", c.selected)];
    if (p.modo === "escada") {
      const steps = numeric(p.espelhos),
        h = numeric(p.altura);
      if (!Number.isInteger(steps) || steps < 1 || !positive(h))
        return [
          review(
            "Dados da escada",
            "Informe número inteiro de espelhos e altura de cada espelho em metros.",
            c.selected,
          ),
        ];
      return [
        compare(
          `Escada · ${steps} espelhos × ${fmt(h)} m`,
          steps * h,
          rise,
          tol(c, "tol", 0.005),
          "m",
          c.selected,
        ),
      ];
    }
    let run = numeric(p.percurso);
    const grade = numeric(p.inclinacao);
    if (run === null && c.selected.length === 1) {
      const e = c.selected[0],
        l = length(e);
      if (l !== null) run = l * cadPlane(c);
    }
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
    if (!positive(min))
      return [review("Informe a largura mínima", "Use o limite aplicável à passagem medida.", c.selected)];
    if (c.picked?.length === 2 && c.picked.every(point))
      return [
        compare("Largura livre entre os pontos", dist(...c.picked) * m, min, eps, "m", c.selected, "min", {
          segments: [c.picked],
        }),
      ];
    return c.selected.length
      ? c.selected.map((e) => {
          const n = length(e);
          return n === null
            ? review("Seleção sem medida linear", "Selecione uma linha, cota ou marque os extremos da passagem.", [
                e,
              ])
            : compare("Largura livre selecionada", n * m, min, eps, "m", [e], "min");
        })
      : [
          review(
            "Selecione a largura livre",
            "Escolha uma ou mais linhas ou cotas de abertura ou marque os pontos da passagem.",
          ),
        ];
  };
  methods.niveis = (c) => {
    function value(key, i) {
      const v = numeric(c.params[key]);
      if (v !== null) return v;
      const e = c.selected[i];
      if (e?.tipo === "texto") return readValue(e.texto, "length");
      const l = length(e);
      return l !== null ? l * cadPlane(c, [e]) : null;
    }
    const lower = value("inferior", 0),
      upper = value("superior", 1),
      height = value("altDeclarada", 2);
    if (lower === null || upper === null || !positive(height) || upper <= lower)
      return [
        review(
          "Identifique as três referências",
          "Confirme os níveis inferior e superior em ordem crescente e a distância de piso a piso na outra vista.",
          c.selected,
        ),
      ];
    return [compare("Níveis × altura entre pisos", upper - lower, height, tol(c, "tol", 0.005), "m", c.selected)];
  };
  function checkBudget(pairs) {
    if (pairs > 6000000)
      throw new Error(
        "Geometria extensa para comparação interativa. Restrinja a seleção ou divida o contorno para conferir.",
      );
  }
  methods.qgis = (c) => {
    const g = c.gis,
      lot = c.selected[0];
    if (!g?.points?.length || !g.points.every(point))
      return [
        review(
          "Importe um lote do QGIS",
          "Escolha o lote cadastral que corresponde ao terreno analisado.",
          c.selected,
        ),
      ];
    if (c.selected.length !== 1 || !positive(area(lot)))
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
      if (interiorsOverlap(ring, rr[0]) && !rr.slice(1).some((h) => ring.every((p) => inside(p, h))))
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
    const coords = rawRing(e).map((p) => p.map((x) => (Object.is(x, -0) ? 0 : x)).join(","));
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
    if (!old.length && !cur.length)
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
    // Identidade estável na mesma linhagem DWG. Entidades que trocaram de handle são pareadas pelo conteúdo exato.
    const sameIdentity = (a, b) => a.tipo === b.tipo;
    for (const e of scope) {
      const before = previous.get(e.id);
      if (!before || !sameIdentity(e, before)) {
        pending.push(e);
        continue;
      }
      available.delete(before);
      if (signature(e) !== signature(before)) {
        const changes = [];
        if (geometryKey(e) !== geometryKey(before)) changes.push("geometria ou layout");
        if (before.texto !== e.texto) changes.push(`texto de “${before.texto ?? ""}” para “${e.texto ?? ""}”`);
        if (before.camada !== e.camada) changes.push(`camada de ${before.camada} para ${e.camada}`);
        if (before.escalaViewport !== e.escalaViewport) changes.push("escala da janela");
        out.push(
          finding(
            "alert",
            "Entidade modificada",
            changes.length ? changes.join(" · ") : "Alteração nas propriedades de medida ou apresentação.",
            [e],
            { revisionIds: [before.id] },
          ),
        );
      }
    }
    const signatures = new Map();
    for (const e of available) {
      const key = signature(e);
      if (!signatures.has(key)) signatures.set(key, []);
      signatures.get(key).push(e);
    }
    for (const e of pending) {
      const matches = signatures.get(signature(e));
      if (matches?.length) {
        available.delete(matches.pop());
        continue;
      }
      out.push(finding("alert", "Entidade acrescentada", `${e.tipo} · ${e.camada} · ${e.layout}`, [e]));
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
          `${scope.length} entidades na comparação de geometria e propriedades disponíveis.`,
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
        const key = signature({ ...e, pontosCota: undefined });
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
      return methods[id](c);
    } catch (e) {
      return [review("Confirmação necessária", e.message, c.selected)];
    }
  }
  // geo: as mesmas funções de geometria das conferências, só leitura, para a conferência automática (cad-ia-conferencia.js) medir
  // igual a elas em vez de repetir o cálculo.
  globalThis.CadChecks = { tools, run, geo: { isModel, rawRing, area, inside, edges, dist, project, compare } };
  if (typeof module !== "undefined" && module.exports) module.exports = globalThis.CadChecks;
})();
