const test = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const { execFileSync } = require("node:child_process");

function navegador() {
    if (process.env.PLAYWRIGHT_PATH) return require(process.env.PLAYWRIGHT_PATH);
    try { return require("playwright"); }
    catch (e) {
        if (e.code !== "MODULE_NOT_FOUND") throw e;
        return require(execFileSync("python", ["-X", "utf8", "-c",
            "import pathlib,playwright; print(pathlib.Path(playwright.__file__).parent/'driver'/'package')"],
            { encoding: "utf8" }).trim());
    }
}

test("Fotos dos avisos do WhatsApp no Edge, sem rede", async t => {
    const script = readFileSync(join(__dirname,"../../src/Pmvni.App/Recursos/avisos-whatsapp.js"),"utf8");
    const browser = await navegador().chromium.launch({channel:"msedge",headless:true});
    t.after(() => browser.close());
    const contexto = await browser.newContext({offline:true,serviceWorkers:"block"});
    const erros = [], pedidos = [];
    const linha = (id,nome) => '<div role="row" id="'+id+'">' +
        '<span dir="auto" title="'+nome+'">'+nome+'</span><span data-testid="last-msg">Oi<img></span>' +
        '<span data-testid="avatar"><img></span><span data-testid="unread-count">0</span></div>';
    const html = '<!doctype html><link rel="icon" href="data:,"><div id="pane-side">'+
        linha("a","Ana")+linha("b","Bia")+'</div><div id="main"><header></header></div>';
    await contexto.route("**/*", rota => {
        if (!rota.request().isNavigationRequest()) {
            pedidos.push(rota.request().url());
            return rota.abort();
        }
        return rota.fulfill({contentType:"text/html",body:html});
    });
    await contexto.addInitScript(() => {
        window.eventos = [];
        window.chrome.webview = {
            postMessage: e => eventos.push(e),
            addEventListener: (_, fn) => { window.mensagem = data => fn({data}); }
        };
        window.configurar = (previa=true,foco=false) => mensagem({tipo:"pmvni-whatsapp-config",previa,foco});
        window.pedir = (id,nome) => mensagem({tipo:"pmvni-whatsapp-procurar-foto",id,nome});
        window.receber = id => document.querySelector("#"+id+" [data-testid=unread-count]").textContent = "1";
        window.carregar = async (id,cor,seletor="[data-testid=avatar] img") => {
            const c = document.createElement("canvas");
            c.width = 160; c.height = 80;
            const ctx = c.getContext("2d");
            ctx.fillStyle = "black"; ctx.fillRect(0,0,160,80);
            ctx.fillStyle = cor; ctx.fillRect(40,0,80,80);
            const img = document.querySelector("#"+id+" "+seletor);
            img.src = c.toDataURL();
            await img.decode();
        };
    });
    const pagina = async () => {
        const p = await contexto.newPage();
        p.setDefaultTimeout(3000);
        p.on("pageerror", e => erros.push(e.message));
        await p.addInitScript({content:script});
        await p.goto("https://web.whatsapp.com/");
        await p.evaluate(() => configurar());
        return p;
    };
    const conferir = async (p,cor) => {
        const dados = await p.evaluate(async () => {
            const url = eventos.at(-1).foto;
            const img = new Image();
            img.src = url;
            await img.decode();
            const ctx = document.createElement("canvas").getContext("2d");
            ctx.drawImage(img,0,0);
            return [img.width,img.height,ctx.getImageData(0,0,1,1).data[3],
                ...ctx.getImageData(10,32,1,1).data, url.length <= 32768];
        });
        assert.deepEqual(dados,[64,64,0,...cor,255,true]);
    };
    const aguardar = p => p.evaluate(() => new Promise(ok => requestAnimationFrame(() => requestAnimationFrame(() => ok(true)))));

    await t.test("a foto já disponível é redonda, centralizada e distinta da imagem da mensagem", async () => {
        const p = await pagina();
        await p.evaluate(async () => {
            await carregar("a","blue","[data-testid=last-msg] img");
            await carregar("a","red");
            receber("a");
        });
        await p.waitForFunction(() => eventos.length === 2);
        await conferir(p,[255,0,0]);
        await p.close();
    });
    await t.test("a carga de uma foto antiga não substitui a do aviso mais recente", async () => {
        const p = await pagina();
        await p.evaluate(() => receber("a"));
        await p.waitForFunction(() => eventos.length === 2);
        await p.evaluate(() => receber("b"));
        await p.waitForFunction(() => eventos.length === 3);
        await p.evaluate(() => carregar("a","red"));
        await aguardar(p);
        assert.deepEqual(await p.evaluate(() => eventos.slice(1).map(e => [e.nome,e.foto])),[["Ana",""],["Bia",""]]);
        await p.evaluate(() => carregar("b","blue"));
        await p.waitForFunction(() => eventos.length === 4);
        assert.deepEqual(await p.evaluate(() => [eventos[3].tipo,eventos[2].id === eventos[3].id,Object.keys(eventos[3]).sort()]),
            ["pmvni-whatsapp-foto",true,["foto","id","tipo"]]);
        await conferir(p,[0,0,255]);
        await p.close();
    });
    await t.test("a consulta do aviso nativo só aceita uma correspondência exata e única", async () => {
        const p = await pagina();
        await p.evaluate(async () => { await carregar("a","red"); pedir("a1","Ana"); });
        await p.waitForFunction(() => eventos.length === 2);
        assert.equal(await p.evaluate(() => eventos.at(-1).id),"a1");
        await conferir(p,[255,0,0]);
        await p.evaluate(() => pedir("a2","An"));
        await aguardar(p);
        await p.evaluate(() => {
            document.querySelector("#b [title]").title = "Ana";
            pedir("a3","Ana");
        });
        await aguardar(p);
        assert.equal(await p.evaluate(() => eventos.length),2);
        await p.close();
    });
    await t.test("ocultar prévias ou recuperar o foco cancela a espera da foto", async () => {
        for (const opcoes of [[false,false],[true,true]]) {
            const p = await pagina();
            await p.evaluate(() => receber("a"));
            await p.waitForFunction(() => eventos.length === 2);
            await p.evaluate(async opcoes => {
                configurar(...opcoes);
                await carregar("a","red");
                pedir("a1","Ana");
            },opcoes);
            await aguardar(p);
            assert.equal(await p.evaluate(() => eventos.length),2);
            await p.close();
        }
    });
    assert.deepEqual(erros,[]);
    assert.deepEqual(pedidos,[]);
});
