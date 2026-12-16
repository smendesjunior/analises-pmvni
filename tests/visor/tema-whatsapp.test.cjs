const test = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const { Script } = require("node:vm");

// Executa só o adaptador do Editor. Não carrega a extensão nem acessa uma conta.
const ler = nome => readFileSync(join(__dirname, "../../src/Pmvni.App", nome), "utf8");
const fonte = ler("MainWindow.WhatsApp.cs");
const id = fonte.match(/const string IdRxAssistente = "([a-z]+)"/)[1];
const css = ler("Recursos/tema-whatsapp.css");
const tema = new Script(fonte.match(/static string ScriptTemaWhatsApp\(\)[\s\S]*?return \$\$"""([\s\S]*?)""";/)[1]
    .replace("{{IdRxAssistente}}", id)
    .replace("{{JsonSerializer.Serialize(leitor.ReadToEnd())}}", () => JSON.stringify(css)));
const whatsapp = "https://web.whatsapp.com/";

function pagina(endereco, iframe = false) {
    function elemento() {
        const classes = new Set(["web", "light"]);
        return {
            dataset: { theme: "light" }, style: {},
            classList: {
                toggle: (nome, ativo) => ativo ? classes.add(nome) : classes.delete(nome),
                contains: nome => classes.has(nome), remove: nome => classes.delete(nome),
            },
        };
    }
    const window = {};
    window.top = iframe ? {} : window;
    const modo = { matches: false, addEventListener(evento, fn) { this[evento] = fn; } };
    const document = {
        documentElement: elemento(), body: null, adoptedStyleSheets: ["original"],
        addEventListener(evento, fn) { this[evento] = fn; },
    };
    class CSSStyleSheet { replaceSync(texto) { this.css = texto; } }
    class MutationObserver {
        constructor(fn) { this.fn = fn; }
        observe(el, opcoes) { el.alterado = atributo => opcoes.attributeFilter.includes(atributo) && this.fn(); }
    }
    tema.runInNewContext({ window, location: new URL(endereco), document, matchMedia: () => modo, CSSStyleSheet, MutationObserver });
    document.body = elemento();
    document.DOMContentLoaded?.();
    return { doc: document, raiz: document.documentElement, mudar(escuro) { modo.matches = escuro; modo.change?.(); } };
}

test("O WhatsApp acompanha claro, escuro e claro com o mesmo documento e sem perder classes externas", () => {
    const { doc, raiz, mudar } = pagina(whatsapp);
    for (const escuro of [false, true, false]) {
        mudar(escuro);
        for (const el of [raiz, doc.body]) {
            assert.equal(el.classList.contains("dark"), escuro);
            assert.equal(el.classList.contains("web"), true);
            assert.equal(el.classList.contains("pmvni-rx"), false);
            assert.equal(el.dataset.theme, escuro ? "dark" : "light");
        }
        assert.equal(doc.adoptedStyleSheets.length, 2);
        assert.equal(doc.adoptedStyleSheets[0], "original");
    }
});

test("Uma troca tardia de tema pela página não desfaz a escolha do Editor", () => {
    const { raiz, mudar } = pagina(whatsapp);
    mudar(true);
    raiz.classList.remove("dark");
    raiz.alterado("class");
    assert.ok(raiz.classList.contains("dark"));
    raiz.dataset.theme = "light";
    raiz.alterado("data-theme");
    assert.equal(raiz.dataset.theme, "dark");
});

test("A página de opções do RX recebe sua folha própria com os dois temas", () => {
    const { doc, raiz, mudar } = pagina("chrome-extension://" + id + "/options.html");
    assert.equal(doc.adoptedStyleSheets[1].css, css);
    assert.match(css, /@media\s*\(prefers-color-scheme:\s*dark\)/);
    assert.ok(raiz.classList.contains("pmvni-rx"));
    mudar(true);
    assert.equal(raiz.style.colorScheme, "dark");
    mudar(false);
    assert.equal(raiz.style.colorScheme, "light");
});

test("Outras extensões, links externos e quadros secundários mantêm os próprios estilos", () => {
    for (const { doc, raiz, mudar } of [pagina("chrome-extension://outro/"), pagina("https://web.whatsapp.com.exemplo.invalid/"), pagina(whatsapp, true)]) {
        mudar(true);
        assert.deepEqual(doc.adoptedStyleSheets, ["original"]);
        assert.equal(raiz.style.colorScheme, undefined);
    }
});
