"use strict";
const { test } = require("node:test");
const assert = require("node:assert/strict");
const Cad = require("../../src/Pmvni.App/Recursos/cad-checks.js");
const line = (id, x, y, x2, y2) => ({
  id,
  tipo: "linha",
  layout: "Model",
  camada: "base",
  pontos: [
    [x, y],
    [x2, y2],
  ],
});
const poly = (id, p) => ({ id, tipo: "polilinha", layout: "Model", camada: "base", fechada: true, pontos: p });
const rect = (id, x, y, w, h) =>
  poly(id, [
    [x, y],
    [x + w, y],
    [x + w, y + h],
    [x, y + h],
  ]);
const text = (id, t) => ({ id, tipo: "texto", texto: t, layout: "Model", camada: "base", pontos: [[0, 0]] });
const dim = (id, x, x2, override = "") => ({
  ...line(id, x, 0, x2, 0),
  tipo: "cota",
  tipoCota: "alinhada",
  pontosCota: [
    [x, 0],
    [x2, 0],
  ],
  medida: Math.abs(x2 - x),
  texto: override,
  fatorCota: 1,
  precisao: 2,
});
const doc = (entidades = [], metrosPorUnidade = 1) => ({ entidades, metrosPorUnidade });
const check = (id, selected = [], params = {}, ctx = {}) =>
  Cad.run(id, { doc: doc(selected), selected, params, ...ctx });
test("13 ferramentas sinalizam dados ausentes", () => {
  assert.equal(Cad.tools.length, 13);
  for (const { id } of Cad.tools) assert.equal(check(id)[0].status, "review", id);
});
test("cota sobrescrita, referência automática, arredondamento, fator e unidade", () => {
  let d = dim("a", 0, 285, "3,00 m");
  let r = check("cotas", [d], {}, { doc: doc([d], 0.01) })[0];
  assert.equal(r.status, "alert");
  assert.ok(Math.abs(r.difference + 0.15) < 1e-10);
  d = { ...d, medida: 285.03, texto: "2,85", fatorCota: 0.01 };
  assert.equal(check("cotas", [d], {}, { doc: doc([d], 0.01) })[0].status, "ok");
  assert.equal(check("cotas", [{ ...d, texto: "L = <>" }])[0].status, "ok");
  assert.equal(check("cotas", [{ ...d, texto: "3 a 4" }])[0].status, "review");
  assert.equal(check("cotas", [{ ...d, layout: "Prancha 1" }])[0].status, "review");
});
test("texto solto medido entre pontos", () => {
  const r = check(
    "cotas",
    [text("t", "285 cm")],
    {},
    {
      picked: [
        [0, 0],
        [2.85, 0],
      ],
    },
  )[0];
  assert.equal(r.status, "ok");
  assert.equal(r.segments.length, 1);
});
test("cadeia ordenada pelos extremos; sobreposição é inconclusiva", () => {
  assert.equal(check("cadeia", [dim("a", 0, 10), dim("b", 6, 10), dim("c", 0, 6)])[0].status, "ok");
  assert.equal(check("cadeia", [dim("a", 0, 10), dim("b", 5, 10), dim("c", 0, 6)])[0].status, "review");
});
test("escala: uma vista e título da mesma prancha", () => {
  const vp = { id: "v", tipo: "viewport", layout: "P", escalaViewport: 100 };
  assert.equal(check("escala", [vp, { ...text("t", "CORTE A 1:50"), layout: "P" }])[0].status, "alert");
  assert.equal(check("escala", [vp, text("t", "1:100")])[0].status, "review");
  assert.equal(check("escala", [{ ...vp, escalaViewport: null }], { declarado: 100 })[0].status, "review");
});
test("unidades: diferença de fator 100 com referência independente", () => {
  const a = line("m", 0, 0, 3, 0),
    r = check("unidades", [a, text("t", "3,00 m")], { metro: 0.01 })[0];
  assert.equal(r.status, "alert");
  assert.match(r.detail, /conversão de unidades/);
});
test("áreas: contorno fechado, soma e unidades de área", () => {
  const a = rect("a", 0, 0, 300, 100),
    b = rect("b", 300, 0, 100, 100);
  assert.equal(check("areas", [a, b, text("t", "Área: 40000 cm²")], { metro: 0.01 })[0].status, "ok");
  assert.equal(
    check(
      "areas",
      [
        poly("x", [
          [0, 0],
          [2, 2],
          [0, 2],
          [2, 0],
        ]),
      ],
      { declarado: 2 },
    )[0].status,
    "review",
  );
});
test("área exigida pelo limite não confirma nem desmente a área do projeto", () => {
  const terreno = {...rect("l", 0, 0, 10, 10), camada:"lote"};
  for (const legenda of ["Área mínima do terreno: 100 m²", "Área do terreno permitida 120 m²"]) {
    const nota = {...text("t",legenda), pontos:[[3,4]]};
    assert.equal(check("areas",[terreno,nota])[0].expected, undefined);
    assert.equal(check("areas",[terreno],{}, {doc:doc([terreno,nota])})[0].expected, undefined);
  }
});
test("índice considera área permeável do lote como parte e não como outro lote", () => {
  const terreno = {...rect("l", 0, 0, 10, 10), camada:"lote"};
  const jardim = {...rect("j", 2, 2, 2, 5), camada:"área permeável do lote"};
  assert.equal(check("indices",[jardim,terreno], {declarado:10})[0].status, "ok");
  const nota = {...text("t","Área permeável do lote 100 m²"), pontos:[[3,4]]};
  assert.equal(check("areas",[terreno],{}, {doc:doc([terreno,nota])})[0].expected, undefined);
});
test("recuo entre segmentos exibe o trecho mínimo e alerta sobre extrapolação", () => {
  const a = rect("l", 0, 0, 10, 10),
    b = rect("b", 2, 3, 4, 4);
  let r = check("recuos", [a, b], { minimo: 2.5 });
  assert.equal(r[0].actual, 40);
  assert.equal(r[1].actual, 2);
  assert.equal(r[1].status, "alert");
  assert.equal(r[1].segments.length, 1);
  r = check("recuos", [a, rect("z", -1, 3, 2, 2)], { minimo: 1 });
  assert.equal(r.length, 3);
  assert.equal(r.at(-1).actual, 0);
});
test("índices: sobreposição é ambígua na projeção; pisos sobrepostos somam no coeficiente", () => {
  const lot = rect("a", 0, 0, 10, 10),
    proj = rect("b", 1, 1, 5, 4),
    floor = rect("c", 1, 1, 5, 4);
  assert.equal(check("indices", [lot, proj], { indice: "ocupacao", declarado: 20 })[0].status, "ok");
  assert.equal(check("indices", [lot, proj], { indice: "permeavel", limite: 30 })[0].status, "alert");
  assert.equal(check("indices", [lot, proj, floor], { indice: "ocupacao", declarado: 40 })[0].status, "review");
  assert.equal(check("indices", [lot, proj, floor], { indice: "coeficiente", declarado: 0.4 })[0].status, "ok");
});
test("rampa e escada calculadas com dados selecionados ou manuais", () => {
  assert.equal(check("rampas", [line("a", 0, 0, 6, 0)], { desnivel: 0.5, inclinacao: 8.33 })[0].status, "ok");
  assert.equal(
    check("rampas", [], { modo: "escada", desnivel: 3, espelhos: 15, altura: 0.19 })[0].status,
    "alert",
  );
});
test("larguras e níveis entre vistas", () => {
  assert.equal(check("larguras", [line("a", 0, 0, 0.78, 0)], { minimo: 0.8 })[0].status, "alert");
  assert.equal(
    check(
      "larguras",
      [],
      { minimo: 1 },
      {
        picked: [
          [0, 0],
          [0, 1],
        ],
      },
    )[0].status,
    "ok",
  );
  assert.equal(check("niveis", [text("a", "+0,15"), text("b", "+3,20"), dim("c", 0, 3.2)])[0].status, "alert");
});
test("Escada recusa quantidades negativas de espelhos, inclusive no texto com sinal antes do número", () => {
  const avaliar = s => check("rampas",[text("n",s),text("a","Altura do espelho 18 cm"),text("d","Desnível 2,88 m")])[0];
  assert.equal(avaliar("Espelhos: 16").status,"ok");
  assert.equal(avaliar("16 espelhos").status,"ok");
  for(const s of ["Espelhos: -16","-16 espelhos","Nº de espelhos: -16","Espelhos: − 16"]){
    assert.equal(avaliar(s).status,"review",s);
  }
});
test("Rótulos explícitos de níveis têm precedência sobre a ordem dos valores", () => {
  const avaliar = (a,b,params={}) => check("niveis",[text("a",a),text("b",b),text("h","Piso a piso 3,00 m")],params)[0];
  const superior = "Nível superior: 3,00 m", inferior = "Nível inferior: 0,00 m";
  assert.equal(avaliar(superior,inferior).status,"ok");
  assert.equal(avaliar("+3,00","+0,00").status,"ok");
  assert.equal(avaliar("Nível inferior: 6,00 m",superior).status,"review");
  assert.equal(avaliar("Nível inferior: 6,00 m","+3,00").status,"review");
  assert.equal(avaliar("Nível superior: 6,00 m",superior).status,"review");
  assert.equal(avaliar("Nível inferior: 6,00 m",superior,{inferior:0}).status,"ok");
});
test("QGIS distingue um lote que atravessa um vazio côncavo de outro inteiramente dentro dele", () => {
  const transformar = pontos => pontos.map(([x,y])=>[288000+x,7800000+y]);
  const borda = transformar([[0,0],[20,0],[20,20],[0,20],[0,0]]);
  const vazio = transformar([[2,2],[18,2],[18,18],[12,18],[12,6],[8,6],[8,18],[2,18],[2,2]]);
  function conferir(pontos){
    const lot = poly("L",transformar(pontos));
    const gis = {points:[...lot.pontos,lot.pontos[0]],zones:[{name:"Z1",rings:[borda,vazio]}]};
    return check("qgis",[lot],{referencial:"utm"},{gis})[2];
  }
  assert.equal(conferir([[4,8],[16,8],[16,16],[4,16]]).detail,"Z1");
  assert.equal(conferir([[3,8],[6,8],[6,12],[3,12]]).status,"review");
  assert.equal(conferir([[2,2],[8,2],[8,18],[2,18]]).status,"review");
});
test("QGIS: área, deslocamento UTM confirmado, translação e zonas incidentes", () => {
  const lot = rect("a", 0, 0, 10, 10),
    geo = rect("q", 250000, 7700000, 10, 10);
  const gis = { points: geo.pontos, parcelId: "L", zones: [{ name: "ZR", rings: [geo.pontos] }] };
  let r = check("qgis", [lot], {}, { gis });
  assert.equal(r[0].status, "ok");
  assert.equal(r[1].status, "review");
  r = check("qgis", [lot], { referencial: "utm" }, { gis });
  assert.equal(r[1].status, "alert");
  r = check("qgis", [lot], { referencial: "local", leste: 250000, norte: 7700000 }, { gis });
  assert.equal(r[1].status, "ok");
  assert.equal(r[2].detail, "ZR");
});
test("revisões: alteração, adição, remoção e renumeração", () => {
  const a = line("a", 0, 0, 1, 0),
    b = text("b", "anterior"),
    d = text("d", "mantido"),
    newA = {
      ...a,
      pontos: [
        [0, 0],
        [2, 0],
      ],
    };
  const r = check(
    "revisoes",
    [],
    {},
    { doc: doc([newA, text("c", "novo"), { ...d, id: "e" }]), revision: doc([a, b, d]) },
  );
  assert.deepEqual(
    r.map((x) => x.title),
    ["Entidade modificada", "Entidade acrescentada", "Entidade removida"],
  );
  assert.deepEqual(r[2].revisionIds, ["b"]);
});
test("qualidade: duplicata invertida, aberto, texto de medida; seleção restrita", () => {
  const a = line("a", 0, 0, 1, 0),
    b = line("b", 1, 0, 0, 0),
    p = { ...rect("p", 0, 0, 3, 3), fechada: false };
  const r = check("qualidade", [a, b, p, text("x", "2,40 m")]);
  assert.equal(r.length, 3);
  assert.match(r[0].title, /coincidentes/);
  assert.equal(check("qualidade", [a], {}, { doc: doc([a, b]) })[0].status, "ok");
});
test("cotas respeitam arredondamento do estilo e detectam total escrito incompatível", () => {
  const d = { ...dim("d", 0, 2.83, "2,75"), arredondamento: 0.25 };
  assert.equal(check("cotas", [d])[0].status, "ok");
  assert.equal(check("cotas", [{ ...d, texto: "   " }])[0].status, "review");
  const chain = check("cadeia", [dim("a", 0, 10, "9"), dim("b", 6, 10), dim("c", 0, 6)]);
  assert.equal(chain[0].status, "ok");
  assert.equal(chain[1].status, "alert");
});
test("cota suprimida preserva a conferência geométrica e impede validar a soma escrita", () => {
  const chain = [dim("total", 0, 8), dim("a", 0, 3, "<>"), dim("b", 3, 8, "5")];
  assert.equal(check("cadeia", chain)[1].status, "ok");
  for (const item of chain) {
    const hidden = chain.map(e => e === item ? { ...e, texto: " " } : e);
    assert.deepEqual(check("cadeia", hidden).map(r => r.status), ["ok", "review"]);
  }
});
test("ângulos independem das unidades lineares e aceitam formato explícito", () => {
  const a = {
    ...dim("a", 0, 1),
    tipoCota: "angular",
    medida: Math.PI / 2,
    formatoCota: "DecimalDegrees",
    texto: "95°",
  };
  assert.equal(check("cotas", [a], {}, { doc: doc([a], null) })[0].status, "alert");
  assert.equal(check("cotas", [{ ...a, texto: "100 gon" }])[0].status, "ok");
});
test("a tolerância angular acompanha a unidade escrita mesmo quando difere do estilo", () => {
  const a = { ...dim("a", 0, 1), tipoCota: "angular", medida: Math.PI / 2 };
  const graus = { ...a, formatoCota: "Radians", precisao: 0, texto: "110°" };
  const radianos = { ...a, formatoCota: "DecimalDegrees", precisao: 2, texto: "1,57 rad" };
  assert.equal(check("cotas", [graus])[0].status, "alert");
  assert.equal(check("cotas", [radianos])[0].status, "ok");
  assert.equal(check("cotas", [{ ...radianos, texto: "1,56 rad" }])[0].status, "alert");
});
test("medição manual no papel e índice com projeção fora do terreno exigem confirmação", () => {
  assert.equal(
    check(
      "larguras",
      [],
      { minimo: 1 },
      {
        picked: [
          [0, 0],
          [2, 0],
        ],
        layout: "Prancha 01",
      },
    )[0].status,
    "review",
  );
  assert.equal(
    check("indices", [rect("a", 0, 0, 2, 2), rect("b", 1, 1, 3, 3)], { indice: "ocupacao", declarado: 225 })[0]
      .status,
    "review",
  );
});
