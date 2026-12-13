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
    for (const arquivo of arquivos) {
      const html = readFileSync(path.join(pasta, arquivo), "utf8");
      const faltantes = await pagina.evaluate(html => {
        // Só os botões, inclusive os inicialmente ocultos. Não navegar nem executar comandos dos módulos.
        const botoes = new DOMParser().parseFromString(html, "text/html").querySelectorAll("button");
        const erros = [];
        for (const b of botoes) {
          b.hidden = false;
          document.body.replaceChildren(b);
          b.dispatchEvent(new PointerEvent("pointerover", { bubbles:true, pointerType:"mouse" }));
          const dica = document.querySelector('[role="tooltip"]');
          const nome = dica?.firstChild.textContent;
          const texto = dica?.lastChild.textContent;
          if (!nome || !texto || nome === texto || /Executa esta ação|Confirma os dados informados/.test(texto))
            erros.push(b.outerHTML);
          b.dispatchEvent(new PointerEvent("pointerout", { bubbles:true }));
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
    assert.equal(await pagina.locator("dialog [role=tooltip]").count(), 1);
    await botao.evaluate(b => b.disabled = false);
    await botao.click();
    assert.equal(await pagina.getByRole("tooltip").count(), 0);
  });
  assert.deepEqual(erros, []);
});
