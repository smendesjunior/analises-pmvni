const test = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const { Script } = require("node:vm");

// Executa o adaptador do Editor em um documento simulado, sem acesso a uma conta.
const ler = nome => readFileSync(join(__dirname, "../../src/Pmvni.App", nome), "utf8");
const fonte = ler("MainWindow.WhatsApp.cs");
const css = ler("Recursos/tema-whatsapp.css");
const tema = new Script(fonte.match(/static string ScriptTemaWhatsApp\(\)[\s\S]*?return \$\$"""([\s\S]*?)""";/)[1]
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
    const mensagens = [];
    const window = { chrome: { webview: { addEventListener(tipo, fn) { if(tipo === "message") mensagens.push(fn); } } } };
    window.top = iframe ? {} : window;
    const modo = { matches: false, addEventListener(evento, fn) { this[evento] = fn; } };
    const contraste = { matches: false, addEventListener() {} };
    const document = {
        documentElement: elemento(), body: null, adoptedStyleSheets: ["original"],
        getElementById() { return null; },
        addEventListener(evento, fn) { this[evento] = fn; },
    };
    class CSSStyleSheet { replaceSync(texto) { this.css = texto; } }
    class MutationObserver {
        constructor(fn) { this.fn = fn; }
        observe(el, opcoes) {
            if (opcoes.childList) document.observadores++;
            else el.alterado = atributo => opcoes.attributeFilter.includes(atributo) && this.fn();
        }
        disconnect() { document.observadores--; }
    }
    document.observadores = 0;
    tema.runInNewContext({ window, location: new URL(endereco), document,
        matchMedia: nome => nome.includes("forced-colors") ? contraste : modo, CSSStyleSheet, MutationObserver });
    document.body = elemento();
    document.DOMContentLoaded?.();
    return { doc: document, raiz: document.documentElement, mudar(escuro) { modo.matches = escuro; modo.change?.(); },
        configurar(data) { for (const fn of mensagens) fn({ data }); } };
}

test("O visual do Editor pode ser ligado e desligado sem recarregar ou interferir com a configuração de avisos", () => {
    const { doc, raiz, mudar, configurar } = pagina(whatsapp);
    const folha = doc.adoptedStyleSheets[1];
    assert.equal(folha.css, css);
    assert.match(css, /@media\s*\(prefers-color-scheme:\s*dark\)/);
    const ativo = () => raiz.classList.contains("pmvni-wa-fluent");
    assert.equal(ativo(), false);
    configurar({tipo: "pmvni-whatsapp-config", previa: true});
    configurar({tipo: "pmvni-whatsapp-visual", integrado: "false"});
    assert.equal(ativo(), false);
    configurar({tipo: "pmvni-whatsapp-visual", integrado: true});
    configurar({tipo: "pmvni-whatsapp-visual", integrado: true});
    assert.equal(doc.observadores, 1);
    mudar(true);
    raiz.classList.remove("pmvni-wa-fluent");
    raiz.alterado("class");
    assert.equal(ativo(), true);
    configurar({tipo: "pmvni-whatsapp-config", previa: false});
    assert.equal(ativo(), true);
    configurar({tipo: "pmvni-whatsapp-visual", integrado: false});
    assert.equal(doc.observadores, 0);
    assert.equal(ativo(), false);
    assert.ok(raiz.classList.contains("dark"));
    assert.equal(doc.adoptedStyleSheets[1], folha);
    assert.equal(doc.adoptedStyleSheets.length, 2);
});

test("O WhatsApp acompanha claro, escuro e claro com o mesmo documento e sem perder classes externas", () => {
    const { doc, raiz, mudar } = pagina(whatsapp);
    for (const escuro of [false, true, false]) {
        mudar(escuro);
        assert.equal(raiz.style.colorScheme, escuro ? "dark" : "light");
        for (const el of [raiz, doc.body]) {
            assert.equal(el.classList.contains("dark"), escuro);
            assert.equal(el.classList.contains("web"), true);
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

test("Outras origens e quadros secundários mantêm os próprios estilos", () => {
    for (const { doc, raiz, mudar, configurar } of [pagina("http://web.whatsapp.com/"), pagina("https://web.whatsapp.com.exemplo.invalid/"), pagina(whatsapp, true)]) {
        mudar(true);
        configurar({ tipo: "pmvni-whatsapp-visual", integrado: true });
        assert.equal(raiz.classList.contains("pmvni-wa-fluent"), false);
        assert.deepEqual(doc.adoptedStyleSheets, ["original"]);
        assert.equal(raiz.style.colorScheme, undefined);
    }
});
