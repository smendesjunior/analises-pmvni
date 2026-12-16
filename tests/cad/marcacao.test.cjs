"use strict";
const { test } = require("node:test");
const assert = require("node:assert/strict");
const path = require("node:path");
const { pathToFileURL } = require("node:url");

let chromium;
try { ({ chromium } = require(process.env.PLAYWRIGHT_PATH || "playwright")); }
catch (error) { if (error.code !== "MODULE_NOT_FOUND" || process.env.PLAYWRIGHT_PATH) throw error; }

test("DWG · marcação de ponto e cancelamento da seleção", {skip: !chromium && "Requer Playwright e Edge"}, async t => {
  const browser = await chromium.launch({channel:"msedge", headless:true});
  t.after(() => browser.close());
  const page = await browser.newPage({viewport:{width:1050,height:630}, offline:true});
  const erros = [];
  page.on("pageerror", e => erros.push(e.message));
  await page.addInitScript(() => {
    window.saidas = [];
    const bridge = window.chrome.webview = new EventTarget();
    bridge.postMessage = m => window.saidas.push(m);
  });
  await page.goto(pathToFileURL(path.resolve(__dirname, "../../src/Pmvni.App/Recursos/cad.html")).href);
  // O primeiro ResizeObserver define a escala do desenho depois do carregamento da página.
  await page.waitForFunction(() => {
    const canvas = document.querySelector("#canvas");
    const r = canvas.getBoundingClientRect();
    return r.width > 0 && r.height > 0 && canvas.width === Math.round(r.width * devicePixelRatio)
      && canvas.height === Math.round(r.height * devicePixelRatio);
  });
  const receber = m => page.evaluate(d => chrome.webview.dispatchEvent(new MessageEvent("message", {data:d})), m);
  const comando = (id, valor) => receber({tipo:"comando", id, valor});
  const marcar = page.getByRole("button", {name:/marcar “aqui”/i});
  const abrir = async () => {
    const layouts = ["Model", "P"];
    const entidades = layouts.map(layout => ({
      id:"linha-" + layout, tipo:"linha", layout, camada:"Base", movel:true, pontos:[[0,0],[5,0]]
    }));
    await receber({tipo:"documento", dados:{nome:"Ensaio.dwg", layouts, entidades, metrosPorUnidade:1}});
    await comando("ia.comando");
    await page.evaluate(() => { window.saidas = []; });
    // A linha enquadrada passa pelo centro da tela em ambas as folhas.
    const pos = await page.locator("#canvas").boundingBox();
    return {x:pos.x + pos.width / 2, y:pos.y + pos.height / 2};
  };
  const planejar = async () => {
    await page.getByLabel("Diga o que fazer").fill("Desenhe um quadrado aqui");
    await page.getByRole("button", {name:"Montar plano"}).click();
    return page.evaluate(() => window.saidas.findLast(m => m.tipo === "assistente.planejar"));
  };

  await t.test("Marcar “aqui” sobre a linha selecionada capta o ponto e preserva a seleção", async () => {
    const {x,y} = await abrir();
    await page.mouse.click(x,y);
    await marcar.click();
    await page.mouse.click(x,y);
    assert.equal(await marcar.getAttribute("aria-pressed"), "false");
    const plano = await planejar();
    assert.deepEqual(plano.ids, ["linha-Model"]);
    assert.ok(Math.abs(plano.ponto[0]-2.5) < 0.01 && Math.abs(plano.ponto[1]) < 0.01);
  });
  await t.test("O ponto marcado no Model não acompanha a troca de folha", async () => {
    const {x,y} = await abrir();
    await marcar.click();
    await page.mouse.click(x,y+20);
    assert.match(await marcar.innerText(), /Remarcar/);
    await comando("layout","P");
    const plano = await planejar();
    assert.equal(plano.layout, "P");
    assert.equal(plano.ponto, null);
  });
  await t.test("Escape durante o arrasto mantém a seleção anterior ao soltar o mouse", async () => {
    const {x,y} = await abrir();
    await page.mouse.click(x,y);
    await page.mouse.move(x,y-80);
    await page.mouse.down();
    await page.mouse.move(x+60,y-40, {steps:4});
    await page.keyboard.press("Escape");
    await page.mouse.up();
    assert.deepEqual((await planejar())?.ids, ["linha-Model"]);
  });
  assert.deepEqual(erros, []);
});
