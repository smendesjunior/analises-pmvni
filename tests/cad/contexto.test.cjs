"use strict";
const { test } = require("node:test");
const assert = require("node:assert/strict");
const Cad = require("../../src/Pmvni.App/Recursos/cad-checks.js");
const line = (id, a, b) => ({ id, tipo:"linha", layout:"Model", pontos:[[a,0],[b,0]] });
const dim = (id, a, b) => ({ ...line(id,a,b), tipo:"cota", tipoCota:"alinhada", pontosCota:[[a,0],[b,0]], medida:Math.abs(b-a) });
const txt = (id, texto, x=0, y=0) => ({id, tipo:"texto", layout:"Model", texto, pontos:[[x,y]]});
const rect = (id, x, y, w, h, camada="base") => ({
  id, tipo:"polilinha", layout:"Model", fechada:true, camada,
  pontos:[[x,y],[x+w,y],[x+w,y+h],[x,y+h]]
});
const check = (tool, selected, params={}, ctx={}) =>
    Cad.run(tool, { doc:{entidades:selected,metrosPorUnidade:1}, selected, params, ...ctx });
const lot = rect("terreno",0,0,10,10), building = rect("proj",2,3,5,4);
function* permutations(es) {
  if (!es.length) yield [];
  for (const e of es) for (const rest of permutations(es.filter(a => a !== e))) yield [e,...rest];
}

test("cadeia reconhece extremos, ignorando ordem, sentido e textos de apoio", () => {
  for (const es of permutations([dim("1",0,4),dim("2",10,4),dim("total",10,0)])) {
    const r=check("cadeia",[...es,txt("t","CORTE A")]);
    assert.deepEqual(r.map(a => [a.actual,a.expected,a.status]),[[10,10,"ok"],[10,10,"ok"]]);
  }
  assert.equal(check("cadeia",[dim("a",0,3),dim("b",0,3),dim("c",0,6)])[0].status,"review");
});
test("área lida de texto com unidade, sem confundir número da sala ou dimensões", () => {
  const r=check("areas",[txt("n","Sala 101"),building,dim("d",0,4),txt("a","Área útil 20,00 m²")]);
  assert.equal(r[0].actual,20);
  assert.equal(r[0].expected,20);
  assert.equal(r[0].status,"ok");
  assert.equal(check("areas",[lot,txt("a","Área = 1.200,00 m²")])[0].expected,1200);
  assert.equal(check("areas",[lot,txt("a","100 m²"),txt("b","50 m²")])[0].expected,undefined);
  assert.equal(check("areas",[lot,txt("a","2 × 50 m²")])[0].expected,undefined);
});
test("um só contorno pode aproveitar área explícita no interior, apenas no mesmo layout", () => {
  const doc={metrosPorUnidade:1,entidades:[building,txt("a","20 m²",4,4),txt("fora","99 m²",9,9),
    {...txt("papel","15 m²",4,4),layout:"Prancha"}]};
  const r=check("areas",[building],{},{doc})[0];
  assert.equal(r.actual,20);
  assert.equal(r.expected,20);
  assert.ok(r.ids.includes("a"));
  doc.entidades.push(txt("b","10 m²",5,4));
  assert.equal(check("areas",[building],{},{doc})[0].expected,undefined);
  assert.equal(check("areas",[building],{declarado:21},{doc})[0].expected,21);
});
test("lote reconhecido em qualquer ordem e índice lido pelo tipo e unidade", () => {
  for (const es of permutations([lot,building,txt("t","T.O. = 20%")])) {
    const r=check("indices",es)[0];
    assert.equal(r.actual,20);
    assert.equal(r.expected,20);
    assert.equal(r.status,"ok");
    assert.equal(r.ids[0],"terreno");
  }
  const r=check("indices",[building,lot,txt("t","C.A. = 0,20")])[0];
  assert.equal(r.actual,0.2);
  assert.equal(r.status,"ok");
  assert.equal(check("indices",[building,lot,txt("t","C.A. = 0,20")],{indice:"ocupacao"})[0].expected,undefined);
  assert.equal(check("indices",[building,lot,txt("t","Inclinação: 20%")])[0].expected,undefined);
});
test("índices não somam projeção, pavimento e verde num mesmo numerador", () => {
  const es=[{...building,camada:"A_PROJEÇÃO"},lot,rect("verde",1,1,5,2,"ÁREA PERMEÁVEL"),rect("p1",0,0,10,8,"Pavimento 1")];
  assert.equal(check("indices",es,{indice:"ocupacao"})[0].actual,20);
  assert.equal(check("indices",es,{indice:"permeavel"})[0].actual,10);
  assert.equal(check("indices",es,{indice:"coeficiente"})[0].actual,0.8);
  assert.equal(check("indices",[lot,rect("outro",30,0,20,20)],{indice:"coeficiente"})[0].actual,undefined);
  assert.equal(check("indices",[lot,rect("outro",30,0,20,20)],{indice:"coeficiente"},{lotId:"terreno"})[0].actual,4);
});
test("recuos isolam a divisa, o lote e mais de uma construção", () => {
  assert.deepEqual(check("recuos",[building,lot],{minimo:1}).map(r=>r.actual),[40,2]);
  assert.deepEqual(check("recuos",[building,line("frente",0,10)]).map(r=>r.actual),[10,3]);
  const es=[building,lot,rect("outra",1,8,2,1)];
  assert.deepEqual(check("recuos",es).map(r=>r.actual),[40,2,1]);
});
test("recuo zero não aprova uma construção que atravessa o vão do lote em U", () => {
  const u={...lot,camada:"LOTE",pontos:[[0,0],[10,0],[10,10],[7,10],[7,3],[3,3],[3,10],[0,10]]};
  const r=check("recuos",[u,rect("ponte",1,6,8,2)],{minimo:0});
  assert.ok(r.some(x=>x.status==="alert"&&/ultrapassa/.test(x.title)));
  assert.equal(r.at(-1).actual,0);
  assert.notEqual(r.at(-1).status,"ok");
  assert.equal(check("recuos",[u,rect("base",1,1,8,2)],{minimo:0}).at(-1).status,"ok");
});
test("um índice inferido não mistura parcelas de categoria conhecida e desconhecida", () => {
  const es=[lot,{...building,camada:"PROJEÇÃO"},rect("incerta",0,0,1,2)];
  for(const params of [{declarado:22},{indice:"ocupacao",limite:25}]) {
    const r=check("indices",es,params)[0];
    assert.equal(r.status,"review");
    assert.equal(r.actual,undefined);
    assert.ok(r.ids.includes("incerta"));
  }
  assert.equal(check("indices",es,{indice:"ocupacao"},{classified:true})[0].actual,22);
});
test("revisões comparam a cor efetiva e priorizam conteúdo idêntico, mesmo com identificadores trocados", () => {
  const a={...line("A",0,2),cor:"#ff0000"}, b={...line("B",2,4),cor:"#0000ff"};
  const revision={metrosPorUnidade:1,entidades:[a,b]};
  const comparar=(...entidades)=>check("revisoes",[],{},{doc:{metrosPorUnidade:1,entidades},revision});
  const [mudanca]=comparar({...a,cor:"#00ff00"},b);
  assert.equal(mudanca.status,"alert");
  assert.match(mudanca.detail,/cor.*#ff0000.*#00ff00/);
  assert.equal(comparar({...a,id:"B"},{...b,id:"A"})[0].status,"ok");
  const duplicada=comparar({...a,id:"B"},{...a,id:"A"});
  assert.equal(duplicada.length,1);
  assert.deepEqual(duplicada[0].revisionIds,["B"]);
});
test("revisão parcial identifica as duas fontes e conserva ressalvas no resumo", () => {
  const doc={nome:"atual.dwg",metrosPorUnidade:1,entidades:[lot],avisos:["Camada BASE congelada."]};
  const revision={...doc,nome:"anterior.dxf",avisos:["Referência externa XREF."]};
  const r=check("revisoes",[],{},{doc,revision});
  assert.ok(r.every(x=>x.status==="review"));
  const resumo=require("../../src/Pmvni.App/Recursos/cad-ia-assistente.js").resumoDasRevisoes(r,doc,revision);
  assert.match(resumo.texto,/BASE/);
  assert.match(resumo.texto,/XREF/);
  assert.doesNotMatch(resumo.texto,/nenhuma alteração encontrada/i);
});
test("níveis em unidades diferentes são ordenados sem tratar cota como nível", () => {
  for (const es of permutations([txt("n1","Nível +2,90 m"),txt("n2","−10 cm"),dim("c",0,3)])) {
    const r=check("niveis",es)[0];
    assert.equal(r.actual,3); assert.equal(r.expected,3); assert.equal(r.status,"ok");
  }
  const r=check("niveis",[txt("a","+3,20"),txt("b","+0,20")])[0];
  assert.equal(r.actual,3);
  assert.notEqual(r.status,"ok");
  assert.equal(check("niveis",[txt("a","+1"),txt("b","+2"),txt("c","+3")])[0].actual,undefined);
});
test("rampa reconhece desnível ou níveis e a inclinação sem misturar valores", () => {
  const run=line("percurso",0,6);
  const r=check("rampas",[txt("g","i = 8,33%"),txt("h","Desnível: 50 cm"),run])[0];
  assert.ok(Math.abs(r.actual-8.3333333)<1e-6); assert.equal(r.expected,8.33); assert.equal(r.status,"ok");
  assert.equal(check("rampas",[txt("i","+2,50"),txt("f","+3,00"),txt("r","Projeção horizontal: 10 m")])[0].actual,5);
  assert.equal(check("rampas",[run,dim("d",0,4),txt("h","Desnível: 0,50 m")])[0].actual,undefined);
  assert.equal(check("rampas",[run,txt("h","Desnível: 0,50 m")],{desnivel:0.6,percurso:10})[0].actual,6);
});
test("escada reconhece espelhos e exibe o total mesmo sem referência", () => {
  const es=[txt("n","15 espelhos"),txt("h","Espelho = 18 cm")];
  assert.ok(Math.abs(check("rampas",es)[0].actual-2.7)<1e-12);
  assert.equal(check("rampas",[...es,txt("d","Desnível: 2,70 m")])[0].status,"ok");
});
test("calculados sem referência preservam unidade e não afirmam conformidade", () => {
  for (const [id,es,value] of [
    ["areas",[building],20],
    ["larguras",[line("L",0,1.2)],1.2],
    ["unidades",[dim("d",0,2.5)],2.5],
    ["escala",[{tipo:"viewport",id:"v",layout:"P",escalaViewport:50}],50],
  ]) {
    const r=check(id,es)[0];
    assert.equal(r.actual,value,id);assert.notEqual(r.status,"ok",id);
  }
});
test("limites de tolerância não mudam por representação binária", () => {
  assert.equal(check("larguras",[line("L",0,0.795)],{minimo:0.8,tol:0.005})[0].status,"ok");
  assert.equal(check("larguras",[line("L",0,0.79499)],{minimo:0.8,tol:0.005})[0].status,"alert");
});
test("ambiguidade, ausência de escala e parâmetros ilegíveis não geram certezas falsas", () => {
  assert.equal(check("unidades",[line("l",0,3),txt("t","3")])[0].expected,undefined);
  assert.equal(check("areas",[lot],{declarado:"1/2"})[0].actual,undefined);
  assert.equal(check("areas",[lot],{metro:0})[0].actual,undefined);
  assert.equal(check("niveis",[txt("a","+0"),txt("b","+2"),dim("d",0,2.1),dim("c",0,2)])[0].expected,undefined);
});

test("cota solta com linha ou dois pontos mostra medida e só compara números inequívocos", () => {
  const r=check("cotas",[line("L",0,0.9),txt("t","90 cm")])[0];
  assert.equal(r.actual,0.9); assert.equal(r.status,"ok");
  const picked=[[0,0],[3,4]];
  assert.equal(check("cotas",[],{},{picked})[0].actual,5);
  assert.equal(check("cotas",[txt("r","Sala 5")],{},{picked})[0].expected,undefined);
  assert.equal(check("qualidade",[txt("r","Sala 5")])[0].status,"ok");
});
test("cotas lineares usam o eixo da medida mesmo com linhas auxiliares de comprimentos distintos", () => {
  const d=(id,a,b,y) => ({
    ...dim(id,a,b), tipoCota:"linear",pontosCota:[[a,0],[b,y]],
    pontos:[[a,0],[a,5],[b,5],[b,y]],
  });
  assert.equal(check("cadeia",[d("t",0,8,1),d("a",0,3,2),d("b",3,8,1)])[0].status,"ok");
});
test("três textos de nível só resolvem altura quando existe indicação inequívoca", () => {
  const r=check("niveis",[txt("h","3,00 m"),txt("n2","+3,15"),txt("n1","+0,15")])[0];
  assert.equal(r.actual,3); assert.equal(r.expected,3);
});
test("lote côncavo exige contenção dos segmentos e área não permeável fica fora do índice", () => {
  const u={...lot,camada:"LOTE",pontos:[[0,0],[10,0],[10,10],[6,10],[6,3],[4,3],[4,10],[0,10]]};
  assert.equal(check("indices",[u,rect("ponte",1,6,8,2)],{indice:"ocupacao"})[0].actual,undefined);
  const area = {...building,camada:"NÃO PERMEÁVEL"};
  assert.equal(check("indices",[lot,area],{indice:"permeavel"})[0].actual,undefined);
  assert.equal(check("indices",[lot,area],{indice:"permeavel"},{classified:true})[0].actual,20);
});
test("referências conflitantes e categorias fora do escopo não se tornam declarações válidas", () => {
  const r=check("rampas",[txt("a","Desnível 50 cm"),line("r",0,6),txt("p","T.O.=8,33%")])[0];
  assert.equal(r.expected,undefined);
  const a=check("indices",[lot,building,txt("a","T.O.=20%"),txt("b","T.O.=35%")])[0];
  assert.equal(a.expected,undefined);
  const g={points:lot.pontos,parcelId:"T"};
  assert.equal(check("qgis",[txt("t","LOTE"),lot],{},{gis:g})[0].actual,100);
});
test("um texto de ambiente dentro do lote não vira sua área e contornos aninhados não produzem conformidade", () => {
  const terrain = {...lot,camada:"LOTE"}, house={...building,camada:"PROJEÇÃO"};
  const doc={metrosPorUnidade:1,entidades:[terrain,house,txt("a","20 m²",4,5)]};
  assert.equal(check("areas",[terrain],{},{doc})[0].expected,undefined);
  assert.equal(check("areas",[terrain,house],{declarado:120})[0].status,"review");
  assert.equal(check("areas",[terrain,txt("n","Nível 100")])[0].expected,undefined);
});
test("a razão entre áreas dispensa escala, mas continua restrita ao Model", () => {
  const doc={metrosPorUnidade:null};
  assert.equal(check("indices",[lot,building],{indice:"ocupacao"},{doc})[0].actual,20);
  assert.equal(check("indices",[lot,{...building,layout:"P"}],{indice:"ocupacao"},{doc})[0].actual,undefined);
});
test("medidas inválidas, ambíguas e além da capacidade numérica pedem confirmação", () => {
  assert.equal(check("areas",[lot],{metro:1e200})[0].actual,undefined);
  assert.equal(check("indices",[lot,building,txt("t","Projeção 20")],{indice:"ocupacao"})[0].expected,undefined);
  assert.equal(check("indices",[lot,building],{indice:"ocupacao",limite:-1})[0].actual,undefined);
  const r=check("rampas",[txt("h","Desnível 20 cm"),line("l",0,4),txt("p","RAMPA i=5%")])[0];
  assert.equal(r.expected,5);
});
test("vértice repetido no contorno não invalida a área, o índice nem o recuo", () => {
  const dup={...building,camada:"PROJEÇÃO",pontos:[[2,3],[2,3],[7,3],[7,7],[7,7],[2,7],[2,3]]};
  assert.equal(check("areas",[dup])[0].actual,20);
  assert.equal(check("indices",[{...lot,camada:"LOTE"},dup])[0].actual,20);
  assert.deepEqual(check("recuos",[{...lot,camada:"LOTE"},dup]).map(r=>r.actual),[40,2]);
  assert.equal(check("areas",[{...building,pontos:[[2,3],[7,7],[7,3],[2,7]]}])[0].actual,undefined);
  const old={...building,pontos:building.pontos.slice()};
  assert.equal(check("revisoes",[],{},{doc:{metrosPorUnidade:1,entidades:[{...dup,camada:"base"}]},revision:{metrosPorUnidade:1,entidades:[old]}})[0].status,"alert");
});
test("separador de milhar na escala e na área declarada não cria divergência falsa", () => {
  const vp=n=>({tipo:"viewport",id:"v",layout:"P",escalaViewport:n}), title=s=>({...txt("t",s),layout:"P"});
  for (const [n,s] of [[1000,"IMPLANTAÇÃO ESC. 1:1.000"],[2500,"SITUAÇÃO 1 : 2.500"],[12.5,"DETALHE 1:12,5"],[12.5,"DETALHE 1:12.5"]]) {
    const r=check("escala",[vp(n),title(s)])[0];
    assert.equal(r.expected,n,s); assert.equal(r.status,"ok",s);
  }
  assert.equal(check("escala",[vp(1),title("1:1.000")])[0].status,"alert");
  const big=rect("g",0,0,20,61.7);
  assert.equal(check("areas",[big,txt("a","Área do lote = 1.234 m²")])[0].expected,1234);
  assert.equal(check("areas",[big,txt("a","Área = 1.234,00 m²")])[0].status,"ok");
  assert.equal(check("areas",[big,txt("a","Área = 12.5 m²")])[0].expected,12.5);
  // Em comprimentos, o ponto continua decimal: cotas com três casas são comuns.
  assert.equal(check("cotas",[{...dim("d",0,1.25),texto:"1.250"}])[0].status,"ok");
});
test("milhar separado por espaço é lido na área, sem confundir o número do pavimento", () => {
  const big=rect("g",0,0,20,61.728);
  for (const s of ["Área do terreno: 1 234,56 m²","ÁREA 1 234,56 m²","Área total = 1 234,56 m2","1 234,56 m²"])
    assert.equal(check("areas",[big,txt("a",s)])[0].expected,1234.56,s);
  const sala=rect("s",0,0,10,12);
  assert.notEqual(check("areas",[sala,txt("a","PAVIMENTO 2 120,00 m²")])[0].expected,2120);
});
test("escada não confunde a altura do espelho com a quantidade de espelhos", () => {
  assert.equal(check("rampas",[txt("h","Espelho = 0.18")])[0].actual,undefined);
  assert.equal(check("rampas",[txt("h","Espelho: 18")])[0].actual,undefined);
  const r=check("rampas",[txt("h","Espelho = 0.18"),txt("n","Nº de espelhos: 16"),txt("d","Desnível: 2,88 m")])[0];
  assert.ok(Math.abs(r.actual-2.88)<1e-12); assert.equal(r.status,"ok");
  const um=check("rampas",[txt("n","1 espelho"),txt("h","Espelho = 18 cm"),txt("d","Desnível: 0,18 m")])[0];
  assert.equal(um.status,"ok"); assert.match(um.title,/1 espelho ×/);
  assert.equal(check("rampas",[txt("n","15 espelhos"),txt("m","16 espelhos"),txt("h","Espelho = 18 cm")])[0].actual,undefined);
});
test("rampa com desnível ou projeção nulos e taxa sem % não geram conclusão", () => {
  assert.equal(check("rampas",[txt("h","Desnível: 0 m"),line("p",0,6)])[0].actual,undefined);
  assert.equal(check("rampas",[txt("h","Desnível: 0,5 m"),txt("r","Projeção horizontal: 0 m")])[0].actual,undefined);
  assert.equal(check("rampas",[txt("h","Desnível: 0,5 m"),line("p",3,3)])[0].actual,undefined);
  const r=check("indices",[lot,building,txt("t","T.O.: 0,20")],{indice:"ocupacao"})[0];
  assert.equal(r.actual,20); assert.equal(r.expected,undefined); assert.equal(r.status,"review");
  assert.match(r.detail,/0,2\s?% ou 20\s?%/);
  assert.equal(check("indices",[lot,building,txt("t","T.O.: 20")],{indice:"ocupacao"})[0].status,"ok");
  assert.equal(check("indices",[lot,building,txt("t","T.O.: 0,20")],{indice:"ocupacao",declarado:20})[0].status,"ok");
  const comLimite = check("indices",[lot,building,txt("t","T.O.: 0,20")],{indice:"ocupacao",limite:15});
  assert.deepEqual(comLimite.map(r=>[r.status,r.actual,r.expected]),[["review",20,undefined],["alert",20,15]]);
});
// Usar PLAYWRIGHT_PATH se o Playwright para Node estiver fora do caminho padrão.
let chromium;
try { ({chromium} = require(process.env.PLAYWRIGHT_PATH || "playwright")); }
catch (error) { if (error.code !== "MODULE_NOT_FOUND" || process.env.PLAYWRIGHT_PATH) throw error; }

test("DWG · conferências na barra lateral", { skip: !chromium && "Requer Playwright para Node e Microsoft Edge" }, async t => {
  const browser = await chromium.launch({channel:"msedge", headless:true});
  t.after(() => browser.close());
  const page = await browser.newPage({viewport:{width:1050,height:630}});
  const errors = [];
  page.on("pageerror", e=>errors.push(e.message));
  await page.addInitScript(() => {
    const bridge = new EventTarget();
    window.saidas = [];
    bridge.postMessage = m => window.saidas.push(m);
    window.chrome.webview = bridge;
  });
  await page.goto(require("node:url").pathToFileURL(require("node:path").resolve(__dirname,"../../src/Pmvni.App/Recursos/cad.html")).href);
  const send = data => page.evaluate(m => window.chrome.webview.dispatchEvent(new MessageEvent("message",{data:m})),data);
  const command = (id,valor) => send({tipo:"comando",id,valor});
  const select = (...selecionar) => send({tipo:"edicao",selecionar});
  const open = (...entidades) => send({tipo:"documento", dados:{nome:"X.dwg",layouts:["Model","P"],metrosPorUnidade:1,entidades}});
  const findings = page.locator("#findings");
  const shown = async () => {
    assert.ok(await page.locator("#results").isVisible());
    assert.ok(await findings.evaluate(e => {
      const top = e.getBoundingClientRect().top, panel = e.closest("aside").getBoundingClientRect();
      return top>=panel.top && top < panel.bottom - 50;
    }),"Resultado fora da parte visível da lateral");
    return await findings.innerText();
  };
  const cases = [
    ["cotas",[dim("a",0,2)],/2 m/],
    ["cadeia",[dim("a",0,2),dim("b",2,4),dim("c",0,4)],/4 m/],
    ["escala",[{tipo:"viewport",id:"v",layout:"P",escalaViewport:50}],/1:50/],
    ["unidades",[line("u",0,4)],/4 m/],
    ["areas",[building],/20 m²/],
    ["recuos",[building,lot],/2 m/],
    ["indices",[building,lot,txt("t","T.O. = 20%")],/20 %/],
    ["rampas",[line("r",0,4),txt("a","Desnível 20 cm")],/5%/],
    ["larguras",[line("w",0,0.8)],/0,8 m/],
    ["niveis",[txt("t","+3,70"),txt("s","-0,30")],/4 m/],
    ["qgis",[lot],/100 m²/],
    ["revisoes",[building],/modificada/i],
    ["qualidade",[line("a",0,4),line("b",4,0)],/coincidentes/i],
  ];
  for (const [id, es, expected] of cases) {
    await t.test(id + " · comando antes e depois de selecionar",async()=>{
      await open(...es);
      await command(id);
      await select(...es.map(e=>e.id));
      if (id==="qgis") await send({tipo:"qgis",dados:{points:lot.pontos,parcelId:"T"}});
      if (id==="revisoes") await send({tipo:"revisao",dados:{nome:"R",metrosPorUnidade:1,entidades:[rect("proj",2,3,4,4)]}});
      assert.match(await shown(),expected);
      await command(id);
      assert.match(await shown(),expected);
    });
  }
  await t.test("troca de seleção limpa a referência manual e não leva entidades para outra folha", async()=>{
    await open(lot,building,{tipo:"viewport",id:"v",layout:"P",escalaViewport:50});
    await select("proj");
    await command("areas");
    const input=page.locator('input[name="declarado"]');
    await input.fill("22");
    await input.press("Tab");
    assert.match(await findings.innerText(),/22 m²/);
    await select("terreno");
    assert.match(await shown(),/100 m²/);
    assert.doesNotMatch(await shown(),/22 m²|20 m²/);
    await command("layout","P");
    assert.equal(await page.locator("#entities li").count(),0);
    assert.doesNotMatch(await findings.innerText(),/100 m²/);
  });
  await t.test("mudança de modo recalcula o índice sem exigir clique adicional",async()=>{
    await open(lot,building);
    await select("proj","terreno");
    await command("indices");
    await page.locator('select[name="indice"]').selectOption("coeficiente");
    assert.match(await findings.innerText(),/0,2\b/);
  });
  await t.test("reconhecimento sem seleção já calcula na lateral e manda o resultado à IA",async()=>{
    await open({...lot,camada:"TERRENO"},{...building,camada:"PROJEÇÃO"});
    await command("indices");
    assert.match(await shown(),/20\s*%/);
    await command("recuos");
    assert.match(await shown(),/2 m/);
    await select("proj");
    await command("areas");
    await command("terra");
    const q=await page.evaluate(()=>window.saidas.findLast(m=>m.tipo==="terra"));
    assert.match(q.verificacao,/20 m²/);
    await send({tipo:"terra",texto:"20 m²"});
  });
  await t.test("aceita vírgula decimal digitada e mostra o cálculo atualizado",async()=>{
    await open(line("L",0,1.2));
    await select("L");
    await command("larguras");
    const input=page.locator('input[name="minimo"]');
    await input.pressSequentially("1,20");
    await input.press("Enter");
    assert.match(await shown(),/Referência 1,2 m/);
  });
  await t.test("dois cliques no canvas medem diretamente, sem outro clique em conferir",async()=>{
    await open(line("L",0,5));
    await command("larguras");
    await page.locator("#adjust").click();
    await page.locator("#dependencies button").first().click();
    const canvas=page.locator("#canvas"), box=await canvas.boundingBox();
    await canvas.click({position:{x:28,y:box.height/2}});
    await canvas.click({position:{x:box.width-28,y:box.height/2}});
    assert.match(await shown(),/5 m/);
  });
  await t.test("assistente mostra a interpretação na lateral e dispensa a resposta após editar o documento",async()=>{
    await open(lot,building);
    await select("proj");
    await command("terra");
    await send({tipo:"terra",texto:"Área lida"});
    assert.equal(await page.locator("#interpretation").innerText(),"Área lida");
    await command("terra");
    await send({tipo:"documento",atualizacao:true,selecionado:"proj",dados:{nome:"X.dwg",layouts:["Model"],metrosPorUnidade:1,entidades:[lot,rect("proj",2,3,3,4)]}});
    await send({tipo:"terra",texto:"Obsoleto"});
    assert.equal(await page.locator("#interpretation").isVisible(),false);
  });
  assert.deepEqual(errors,[]);
});
