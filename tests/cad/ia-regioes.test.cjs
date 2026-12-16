"use strict";
const { test } = require("node:test");
const assert = require("node:assert/strict");
const path = require("node:path");
const { pathToFileURL } = require("node:url");

let chromium;
try { ({ chromium } = require(process.env.PLAYWRIGHT_PATH || "playwright")); }
catch (error) { if (error.code !== "MODULE_NOT_FOUND" || process.env.PLAYWRIGHT_PATH) throw error; }

const ret = (id, x, y, w, h, layout = "Model") => ({
  id, camada:"Contorno", layout, tipo:"polilinha", fechada:true, area:w*h,
  pontos:[[x,y],[x+w,y],[x+w,y+h],[x,y+h]],
});
const lote = ret("A",0,0,20,30), casa = ret("B",3,5,10,12);
const folha = ret("C",3,5,10,12,"P");
const doc = (...entidades) => ({ nome:"Ensaio.dwg", layouts:["Model","P"], entidades, metrosPorUnidade:1 });

test("DWG · consultas por região, sem provedor externo", {skip: !chromium && "Requer Playwright e Edge"}, async t => {
  const browser = await chromium.launch({channel:"msedge",headless:true});
  t.after(() => browser.close());
  const page = await browser.newPage({ viewport:{width:1300,height:830} });
  const erros = [];
  page.setDefaultTimeout(4000);
  page.on("pageerror", e => erros.push(e.message));
  await page.addInitScript(() => {
    window.saidas = [];
    const bridge = window.chrome.webview = new EventTarget();
    bridge.postMessage = m => window.saidas.push(m);
  });
  await page.goto(pathToFileURL(path.resolve(__dirname, "../../src/Pmvni.App/Recursos/cad.html")).href);
  const receber = m => page.evaluate(d => chrome.webview.dispatchEvent(new MessageEvent("message", {data:d})), m);
  const comando = (id, valor) => receber({tipo:"comando", id, valor});
  const abrir = async (dados = doc(lote, casa, folha)) => {
    await receber({tipo:"documento", dados});
    await comando("ia.perguntar");
    await page.evaluate(() => { window.saidas = []; });
  };
  const saidas = tipo => page.evaluate(t => window.saidas.filter(m => m.tipo===t),tipo);
  const painel = page.locator("#iaAssist"), pergunta = painel.locator('textarea[aria-label="Pergunta ao desenho"]');
  const perguntar = async () => {
    await pergunta.fill("Qual a área daqui?");
    await pergunta.press("Enter");
    return (await saidas("assistente.perguntar")).at(-1);
  };
  const responder = (pedido, texto) => receber({tipo:"assistente.resposta", pedido, texto, entidades:[], modelo:"ensaio"});
  async function arrastar(x1,y1,x2,y2) {
    const pos = await page.locator("#canvas").boundingBox();
    // No modelo do ensaio, Ajustar enquadra 20 x 30 com 28 px em cada margem.
    const s = Math.min((pos.width-56)/20,(pos.height-56)/30);
    const ponto = (x,y) => [pos.x+pos.width/2+(x-10)*s,pos.y+pos.height/2-(y-15)*s];
    await page.mouse.move(...ponto(x1,y1));
    await page.mouse.down();
    await page.mouse.move(...ponto(x2,y2), {steps:5});
    await page.mouse.up();
  }
  await t.test("Arrastar nos dois sentidos isola só o contorno inteiro da região e do layout", async () => {
    for (const caixa of [[2,4,14,18],[14,18,2,4]]) {
      await abrir();
      await arrastar(...caixa);
      const q = await perguntar();
      assert.deepEqual(q.ids, ["B"]);
      assert.equal(q.layout, "Model");
      await responder(q.pedido, "120 m²");
    }
  });
  await t.test("Área sem entidades inteiras não amplia a consulta para o arquivo por engano", async () => {
    await abrir();
    await arrastar(4,6,8,10);
    assert.equal(await perguntar(), undefined);
    assert.match(await painel.innerText(), /nenhuma entidade/i);
    await painel.getByRole("button", {name:"Usar layout inteiro"}).click();
    const q = await perguntar();
    assert.deepEqual(q.ids, []);
    await responder(q.pedido, "Planta completa");
  });
  await t.test("Cancelar libera o campo imediatamente e uma resposta tardia não toma a vez da próxima", async () => {
    await abrir();
    await arrastar(2,4,14,18);
    const q = await perguntar();
    await page.locator("#iaEstado button").click();
    assert.equal((await saidas("assistente.cancelar")).at(-1).pedido, q.pedido);
    await responder(q.pedido, "Resultado cancelado");
    assert.doesNotMatch(await painel.innerText(), /Resultado cancelado/);
    assert.equal(await pergunta.inputValue(), q.pergunta);
    const seguinte = await perguntar();
    assert.deepEqual(seguinte.historico, []);
    await responder(seguinte.pedido, "Resultado final");
    assert.match(await painel.innerText(), /Resultado final/);
  });
  await t.test("Troca de layout cancela a consulta da região e separa o histórico", async () => {
    await abrir();
    await arrastar(2,4,14,18);
    const q = await perguntar();
    await comando("layout", "P");
    await responder(q.pedido, "Área de outra vista");
    assert.doesNotMatch(await painel.innerText(), /Área de outra vista/);
    const p = await perguntar();
    assert.equal(p.layout, "P");
    assert.deepEqual(p.historico, []);
    await responder(p.pedido, "Papel");
  });
  await t.test("Cancelar a conferência rápida impede exibir o resultado atrasado", async () => {
    await abrir();
    await arrastar(2,4,14,18);
    await comando("terra");
    const q = (await saidas("terra")).at(-1);
    assert.deepEqual(q.ids, ["B"]);
    await page.locator("#cancelAi").click();
    await receber({tipo:"terra", pedido:q.pedido, texto:"Conferência antiga"});
    assert.doesNotMatch(await page.locator("#interpretation").innerText(), /Conferência antiga/);
    assert.equal(await page.locator("#cancelAi").isHidden(), true);
    await comando("terra");
    const novo = (await saidas("terra")).at(-1);
    assert.notEqual(q.pedido, novo.pedido);
    await receber({tipo:"terraFalha", pedido:q.pedido, mensagem:"Cancelada", cancelada:true});
    assert.equal(await page.locator("#cancelAi").isHidden(), false);
    await receber({tipo:"terra", pedido:novo.pedido, texto:"Conferência atual"});
    assert.equal(await page.locator("#interpretation").innerText(), "Conferência atual");
  });
  await t.test("Resumo não perde uma região nem desloca a localização para o item de outra", async () => {
    await abrir(doc(lote,ret("D",1,1,2,2),ret("E",16,25,1,1)));
    await receber({tipo:"revisao",dados:doc(lote)});
    await comando("ia.resumoRevisoes");
    const {pedido, alteracoes} = (await saidas("assistente.resumir")).at(-1);
    const [a,b] = alteracoes.grupos;
    assert.equal(alteracoes.grupos.length,2);
    await receber({tipo:"assistente.resumo", pedido, resumo:"Duas alterações", ia:"Ensaio",
      grupos:[{regiao:a.regiao, texto:"Referência trocada", itens:[b.itens[0].n]}]});
    const texto = await painel.innerText();
    assert.ok(texto.includes(a.regiao) && texto.includes(b.regiao));
    assert.doesNotMatch(texto,/Referência trocada/);
    await painel.getByText("Copiar resumo", {exact:true}).click();
    const copia = (await saidas("copiar")).at(-1).texto;
    assert.ok(copia.includes(a.regiao) && copia.includes(b.regiao));
  });
  await t.test("Falha no envio preserva o texto e confirmação atrasada não fecha uma nova tentativa", async () => {
    await abrir(doc(lote,casa));
    await receber({tipo:"revisao",dados:doc(lote)});
    await comando("ia.resumoRevisoes");
    const {pedido} = (await saidas("assistente.resumir")).at(-1);
    await receber({tipo:"assistente.resumo", pedido, resumo:"Revisão", ia:"Ensaio", grupos:[]});
    await painel.getByRole("button", {name:"Enviar ao relatório"}).click();
    const dialogo = page.locator("#iaEnviar");
    const confirmar = dialogo.getByRole("button", {name:"Enviar ao relatório"});
    const exigencia = dialogo.locator("textarea").last();
    await exigencia.fill("Rever a projeção.");
    await confirmar.click();
    const inicial = (await saidas("assistente.enviar")).at(-1);
    assert.equal(await confirmar.isDisabled(), true);
    assert.equal(await exigencia.isDisabled(), true);
    await page.keyboard.press("Escape");
    assert.equal(await dialogo.isVisible(), true);
    await receber({tipo:"assistente.falha", pedido:inicial.pedido, mensagem:"Falha ao copiar a figura."});
    assert.equal(await confirmar.isEnabled(), true);
    assert.equal(await exigencia.isEnabled(), true);
    assert.match(await dialogo.innerText(), /Falha ao copiar a figura/);
    assert.equal(await exigencia.inputValue(), "Rever a projeção.");
    await confirmar.click();
    const novo = (await saidas("assistente.enviar")).at(-1);
    assert.notEqual(novo.pedido, inicial.pedido);
    await receber({tipo:"assistente.enviado", pedido:inicial.pedido, ok:true});
    assert.equal(await dialogo.isVisible(), true);
    await receber({tipo:"assistente.enviado", pedido:novo.pedido, ok:true});
    assert.equal(await dialogo.isVisible(), false);
  });
  assert.deepEqual(erros, []);
});
