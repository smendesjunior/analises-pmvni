const test = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const { Script } = require("node:vm");

const html = readFileSync(join(__dirname, "../../src/Pmvni.App/Recursos/despacho.html"), "utf8");
const zoom = new Script(html.match(/function definirZoom\([^)]*\) \{[\s\S]*?\n    \}/)[0] + "\ndefinirZoom(fator)");

test("O despacho mantém a direção normal e o padrão de barra fina da faixa", () => {
    const estilo = html.match(/\bmain\s*\{([^}]+)\}/)[1];
    assert.doesNotMatch(estilo, /direction:\s*rtl/);
    assert.match(estilo, /scrollbar-width:\s*thin/);
});

test("Ao mudar o zoom, a página continua centralizada e preserva o ponto de leitura", () => {
    for (const largura of [510, 900, 1300]) {
        const area = { clientWidth: largura, clientHeight: 480, scrollHeight: 2400, scrollTop: 960 };
        const mesa = { style: {} };
        const contexto = {
            area, mesa, $: () => ({}),
            paginar() {
                const escala = Number(mesa.style.transform.match(/^scale\(([.\d]+)\)$/)[1]);
                assert.ok(Number.isFinite(escala) && escala > 0);
                area.scrollHeight = 2400 * escala;
                area.scrollWidth = Math.max(largura, 800 * escala + 20);
            },
        };
        for (const fator of [1, 1.5, 0.6, 2.5, 1]) {
            contexto.fator = fator;
            zoom.runInNewContext(contexto);
            assert.equal(area.scrollLeft + largura / 2, area.scrollWidth / 2);
            assert.equal(area.scrollTop + area.clientHeight / 2, area.scrollHeight / 2);
        }
    }
});
