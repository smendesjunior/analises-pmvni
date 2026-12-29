const { test } = require("node:test");
const assert = require("node:assert/strict");
const path = require("node:path");
const { readFileSync } = require("node:fs");
let chromium;
try { ({ chromium } = require(process.env.PLAYWRIGHT_PATH || "playwright")); }
catch (e) { if (e.code !== "MODULE_NOT_FOUND" || process.env.PLAYWRIGHT_PATH) throw e; }

const pasta = path.resolve(__dirname, "../../src/Pmvni.App/Recursos");
const script = readFileSync(path.join(pasta, "dicas.js"), "utf8");
const arquivos = ["cad.html", "pdf.html", "despacho.html", "../../Pmvni.Imoveis/Visor/visor.html", "../../Pmvni.Imoveis/Visor/cena3d.html"];

test("Balões nas interfaces internas do Editor", { skip: !chromium && "Requer Playwright e Edge" }, async t => {
  const navegador = await chromium.launch({channel: "msedge", headless: true});
  t.after(() => navegador.close());
  const pagina = await navegador.newPage({ viewport: { width: 380, height: 250 } });
  const erros = [];
  pagina.on("pageerror", e => erros.push(e.message));
  await pagina.evaluate(script);

  await t.test("todos os botões estáticos têm nome e descrição próprios", async () => {
    await pagina.keyboard.press("Tab");
    for (const arquivo of arquivos) {
      const html = readFileSync(path.join(pasta, arquivo), "utf8");
      const faltantes = await pagina.evaluate(html => {
        // Só os botões, inclusive os inicialmente ocultos. Não navegar nem executar comandos dos módulos.
        const botoes = new DOMParser().parseFromString(html, "text/html").querySelectorAll("button");
        const erros = [];
        for (const b of botoes) {
          b.hidden = false;
          document.body.replaceChildren(b);
          b.disabled = false;
          b.style.display = "block";
          b.focus();
          const dica = document.querySelector('[role="tooltip"]');
          const nome = dica?.firstChild.textContent;
          const texto = dica?.lastChild.textContent;
          if (!nome || !texto || nome === texto || /Executa esta ação|Confirma os dados informados/.test(texto))
            erros.push(b.outerHTML);
          b.blur();
        }
        return erros;
      }, html);
      assert.deepEqual(faltantes, [], arquivo + " " + JSON.stringify(faltantes));
    }
  });

  await t.test("atalho, foco, Esc, tema e limites da janela", async () => {
    await pagina.emulateMedia({colorScheme:"dark"});
    await pagina.evaluate(() => {
      document.body.innerHTML = '<button data-cmd="bold" title="Negrito (Ctrl+B)" style="position:fixed;bottom:0;right:0"><span>B</span></button>';
      // Os focos do caso anterior podem deixar um evento de rolagem que fecha o próximo balão.
      window.scrollTo(0, 0);
      return new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(() => resolve(true))));
    });
    await pagina.keyboard.press("Tab");
    const balao = pagina.getByRole("tooltip");
    assert.equal(await balao.count(), 1);
    assert.equal(await balao.locator("strong").textContent(), "Negrito (Ctrl+B)");
    const caixa = await balao.boundingBox();
    assert.ok(caixa.x >= 0 && caixa.y >= 0 && caixa.x + caixa.width <= 380 && caixa.y + caixa.height <= 250);
    assert.equal(await balao.evaluate(b => getComputedStyle(b).backgroundColor), "rgb(50, 50, 54)");
    await pagina.keyboard.press("Escape");
    assert.equal(await balao.count(), 0);
    await pagina.locator("button span").hover();
    await balao.waitFor({timeout:2000});
    assert.equal(await balao.count(), 1);
    assert.equal(await pagina.locator("button").getAttribute("title"), "");
    await pagina.mouse.move(100, 100);
    assert.equal(await balao.count(), 0);
    assert.equal(await pagina.locator("button").getAttribute("title"), "Negrito (Ctrl+B)");
  });

  await t.test("botão dinâmico desabilitado, toque e clique em diálogo", async () => {
    await pagina.evaluate(() => {
      document.body.innerHTML = '<dialog><button disabled title="Destaca a seleção no desenho">Localizar</button></dialog>';
      document.querySelector("dialog").showModal();
    });
    const botao = pagina.locator("button");
    await botao.dispatchEvent("pointerover", {pointerType:"touch"});
    assert.equal(await pagina.getByRole("tooltip").count(), 0);
    await botao.hover();
    await pagina.locator("dialog [role=tooltip]").waitFor({timeout:2000});
    assert.equal(await pagina.locator("dialog [role=tooltip]").count(), 1);
    await botao.evaluate(b => b.disabled = false);
    await botao.click();
    assert.equal(await pagina.getByRole("tooltip").count(), 0);
  });
  await t.test("espera 450 ms por botão, preserva os cliques e cancela dicas pendentes", async () => {
    await pagina.mouse.move(350, 220);
    await pagina.evaluate(() => {
      document.body.innerHTML = '<button title="Um">Primeiro</button><button title="Dois">Segundo</button>';
      document.body.addEventListener("click", e => document.body.dataset.clique = e.target.textContent);
    });
    const [um, dois] = await pagina.locator("button").all();
    await um.evaluate(b => Object.defineProperty(b, "innerText", {
      get() { window.leituras = (window.leituras || 0) + 1; return this.textContent; }
    }));
    const dica = pagina.getByRole("tooltip");
    await pagina.clock.install({time: new Date("2026-01-01T00:00:00Z")});
    await pagina.clock.pauseAt(new Date("2026-01-01T00:01:00Z"));
    const avancar = async (ms, quantidade = 0) => {
      await pagina.clock.fastForward(ms);
      assert.equal(await dica.count(), quantidade);
    };
    await um.hover();
    await avancar(449);
    await dois.hover();
    assert.equal(await pagina.evaluate(() => window.leituras || 0), 0);
    assert.equal(await um.getAttribute("aria-description"), null);
    await avancar(449);
    await avancar(1, 1);
    assert.equal(await dica.locator("strong").textContent(), "Segundo");
    assert.equal(await dica.evaluate(b => getComputedStyle(b).pointerEvents), "none");
    await pagina.mouse.down();
    await pagina.mouse.up();
    assert.equal(await pagina.locator("body").getAttribute("data-clique"), "Segundo");
    await avancar(500);
    await um.hover();
    await avancar(450, 1);
    assert.equal(await pagina.evaluate(() => window.leituras), 1);
    const caixa = await dica.boundingBox();
    const x = caixa.x + caixa.width / 2, y = caixa.y + caixa.height / 2;
    await dois.evaluate((b, {x, y}) => {
      b.style.cssText = `position:fixed; left:${x - 30}px; top:${y - 12}px; width:60px; height:24px`;
    }, {x, y});
    assert.ok(await dois.evaluate((b, {x, y}) => document.elementFromPoint(x, y) === b, {x, y}));
    await pagina.evaluate(() => delete document.body.dataset.clique);
    await pagina.mouse.click(x, y);
    assert.equal(await pagina.locator("body").getAttribute("data-clique"), "Segundo");
    await avancar(500);
    await um.hover();
    await pagina.mouse.move(350, 220);
    await avancar(500);
    await um.hover();
    await pagina.keyboard.press("Escape");
    await avancar(500);
    assert.equal(await um.getAttribute("title"), "Um");
    await dois.hover();
    await pagina.evaluate(() => document.dispatchEvent(new Event("scroll")));
    await avancar(500);
    await um.hover();
    await um.click();
    await avancar(500);
    await dois.hover();
    await dois.evaluate(b => b.remove());
    await avancar(500);
  });
  await t.test("janela baixa usa a lateral ou omite a dica sem cobrir o alvo", async () => {
    await pagina.mouse.move(1, 1);
    await pagina.setViewportSize({width:320, height:110});
    await pagina.evaluate(() => {
      document.body.innerHTML = '<button title="Um" style="position:fixed;left:5px;top:42px">Primeiro</button>';
    });
    const botao = pagina.locator("button");
    await botao.hover();
    await pagina.clock.fastForward(450);
    const a = await botao.boundingBox();
    const d = await pagina.getByRole("tooltip").boundingBox();
    assert.ok(d && d.x >= a.x + a.width && d.x + d.width <= 320 && d.y >= 0 && d.y + d.height <= 110);
    await pagina.mouse.move(1, 1);
    await pagina.setViewportSize({width:100, height:110});
    await botao.hover();
    await pagina.clock.fastForward(450);
    assert.equal(await pagina.getByRole("tooltip").count(), 0);
  });
  assert.deepEqual(erros, []);
});

test("Motor Web mantém a área do botão e devolve apenas o glifo ao repouso", { skip: !chromium && "Requer Playwright e Edge" }, async t => {
  const motor = readFileSync(path.join(pasta, "../Interface/MotorInterface.cs"), "utf8");
  const css = motor.match(/if \(Movimento\.Permitido\)\s*css \+= """([\s\S]*?)""";/)[1];
  const navegador = await chromium.launch({channel:"msedge", headless:true});
  t.after(() => navegador.close());
  const p = await navegador.newPage({reducedMotion:"no-preference", forcedColors:"none"});
  await p.setContent(`<style>
    :root{--pmvni-sobre:135ms;--pmvni-pressionar:90ms;--pmvni-soltar:165ms;--pmvni-curva:ease}
    button{width:240px;height:36px;padding:0;border:0} svg{width:16px;height:16px}
    ${css}</style>
    <button id="b"><svg></svg>Comando</button>
    <div id="mesa"><button id="folha"><svg></svg>Documento</button></div>`);
  const botao = p.locator("#b");
  const caixa = await botao.boundingBox();
  const medir = () => botao.evaluate((b, caixa) => {
    const icone = b.firstChild;
    for (const a of icone.getAnimations()) a.finish();
    const borda = document.elementFromPoint(caixa.x + 1, caixa.y + 18);
    return [getComputedStyle(b).scale, getComputedStyle(icone).scale, b.contains(borda)];
  }, caixa);
  await p.mouse.move(caixa.x + 1, caixa.y + 18);
  assert.deepEqual(await medir(), ["none", "1.04", true]);
  await p.mouse.down();
  assert.deepEqual(await medir(), ["none", "0.94", true]);
  assert.deepEqual(await botao.boundingBox(), caixa);
  await p.mouse.up();
  assert.deepEqual(await medir(), ["none", "1.04", true]);
  await p.mouse.move(500, 50);
  assert.deepEqual(await medir(), ["none", "1", true]);
  await p.locator("#folha").hover();
  assert.equal(await p.locator("#folha svg").evaluate(el=>getComputedStyle(el).scale), "none");
  for (const media of [{reducedMotion:"reduce"}, {reducedMotion:"no-preference",forcedColors:"active"}]) {
    await p.emulateMedia(media);
    await botao.hover();
    assert.deepEqual(await medir(), ["none", "none", true]);
    assert.equal(await botao.evaluate(b=>b.getAnimations({subtree:true}).length), 0);
  }
});
