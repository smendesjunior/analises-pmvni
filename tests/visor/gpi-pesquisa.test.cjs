const test = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const { Script } = require("node:vm");

const fonte = readFileSync(join(__dirname, "../../src/Pmvni.App/Sites/ScriptsSites.cs"), "utf8");
const base = fonte.match(/const string Base\s*=\s*"""([\s\S]*?)""";/)[1];
const gpi = fonte.match(/const string Gpi\s*=\s*"([^"]+)"\s*\+\s*Base\s*\+\s*"""([\s\S]*?)""";/);
const script = new Script("(" + gpi[1] + base + gpi[2] + ")(pedido)");
const insc = "01011111111001";

// Tela local da pesquisa. O mesmo documento é observado durante as recargas do GPI.
function tela() {
    const cliques = [], window = {}, linhas = [], sugestoes = [];
    function elemento(innerText, seletores = {}) {
        const atributos = new Set();
        return {
            innerText, isConnected: true, getClientRects: () => [{}],
            querySelectorAll: s => seletores[s] || [], querySelector: s => seletores[s]?.[0],
            matches() { return !!this.disabled; }, closest() { return null; },
            hasAttribute: a => atributos.has(a), setAttribute: a => atributos.add(a),
            scrollIntoView() {}, focus() {}, dispatchEvent() {},
            click() { if (!this.disabled) cliques.push(innerText); },
        };
    }
    const lupa = elemento("Pesquisar");
    const grupo = elemento("", { ".fa-search": [{ closest: () => lupa }], "input.form-control": [elemento("")] });
    function filtro(...valores) {
        return { ...elemento(""), value: valores[0], options: valores.map(text => ({ text, value: text })) };
    }
    grupo.parentElement = elemento("", { select: [filtro("Inscrição Municipal"), filtro("Igual", "Contém")] });
    const grade = elemento("", { ".dx-header-row td": [elemento("Inscrição Municipal")], "tr.dx-data-row": linhas });
    const document = elemento("", {
        ".input-group": [grupo], ".dx-datagrid": [grade], ".tt-suggestion": sugestoes, "tr.dx-data-row": linhas,
    });
    function linha(valor) {
        const consultar = elemento("Consultar");
        linhas.push({ ...elemento("", { 'a[title="Consultar"]': [consultar] }), children: [{ tagName: "TD", innerText: valor }] });
        return consultar;
    }
    function executar(op) {
        return script.runInNewContext({
            document, window, Event, MouseEvent: Event, getComputedStyle: () => ({}),
            location: { origin: "https://gpi12.cloud.el.com.br" }, pedido: { op, insc },
        });
    }
    return { executar, cliques, sugestoes, elemento, linhas, linha, lupa };
}

test("a sugestão exata de manutenção precede outra de nome parecido", () => {
    const t = tela();
    t.sugestoes.push(t.elemento("Outros Contribuintes Manutenção"), t.elemento("Contribuintes Manutenção"));
    assert.equal(t.executar("abrirTela").passo, "sugestao");
    assert.deepEqual(t.cliques, ["Contribuintes Manutenção"]);
});

test("a pesquisa e a consulta não confirmam um clique em controle desabilitado", () => {
    const t = tela();
    t.lupa.disabled = true;
    assert.equal(t.executar("pesquisar").ok, false);
    t.lupa.disabled = false;
    assert.equal(t.executar("pesquisar").ok, true);
    const consulta = t.linha(insc);
    consulta.disabled = true;
    assert.equal(t.executar("consultar").ok, false);
    consulta.disabled = false;
    assert.equal(t.executar("consultar").ok, true);
    assert.deepEqual(t.cliques, ["Pesquisar", "Consultar"]);
});

test("a grade mista aguarda a saída da linha alheia sem descartar a linha exata nova", () => {
    const t = tela();
    t.linha(insc);
    assert.ok(t.executar("pesquisar").ok);
    assert.equal(t.executar("linhas").pronto, false);
    t.linha(insc);
    t.linha("01011111111002");
    for (let i = 0; i < 2; ++i) assert.ok(t.executar("linhas").alheias);
    t.linhas.pop();
    const resultado = t.executar("linhas");
    assert.equal(resultado.pronto, true);
    assert.equal(resultado.linhas.length, 1);
    assert.equal(resultado.linhas[0].inscricao, insc);
    assert.ok(t.executar("consultar").ok);
    assert.deepEqual(t.cliques, ["Pesquisar", "Consultar"]);
});
