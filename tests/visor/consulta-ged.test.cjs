const test = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const { Script } = require("node:vm");

const fonte = readFileSync(join(__dirname, "../../src/Pmvni.App/Sites/ConsultaGed.cs"), "utf8");
const operar = fonte.match(/const string Operar\s*=\s*"""([\s\S]*?)""";/);
assert.ok(operar);
const script = new Script("(" + operar[1] + ")(pedido)");

// O menu do Editor sobrevive ao fechamento do WebView por ociosidade.
function ficha() {
    const cliques = [];
    const location = { origin: "https://vendanova.essencialbpms.com.br", hash: "#!/protocolo" };
    const visivel = innerText => ({ innerText, getClientRects: () => [{}] });
    const linha = ([id, titulo]) => {
        const botao = {
            ...visivel("Visualizar"), isConnected: true,
            getAttribute: a => ({ "data-id": id, "ng-click": "visualizarDocumento(file)" })[a],
            querySelectorAll: s => s === ".fa-eye" ? [visivel("")] : [],
            click: () => cliques.push(id),
        };
        return {
            ...visivel(titulo),
            querySelector: s => s === ".col-md-8" ? visivel(titulo) : botao,
            querySelectorAll: s => s.startsWith(".opcoesMenu") ? [botao] : [],
        };
    };
    let tentativa = 0, window = {};
    function executar(docs, indice = -1, titulo = null) {
        const document = {
            location, readyState: "complete",
            defaultView: { getComputedStyle: () => ({ visibility: "visible" }) },
            querySelector: () => null,
            querySelectorAll(s) {
                if (s.startsWith("a,button,li")) return [visivel("Documentos (" + docs.length + ")")];
                if (s.startsWith("span,label")) return [visivel("Protocolo 1/2026")];
                if (s.startsWith(".turnArea")) return docs.map(linha);
                return [];
            },
        };
        const pedido = { numero: 1, ano: 2026, indice, titulo, tentativa: ++tentativa };
        return script.runInNewContext({ window, document, location, pedido });
    }
    return { executar, cliques, reabrir() { window = {}; } };
}

test("reabrir o GED e acertar um título não confirma a ordem dos demais", () => {
    const f = ficha();
    const docs = [["1", "Alfa"], ["2", "Beta"], ["3", "Gama"]];
    const { titulos } = f.executar(docs);
    f.reabrir();
    const novos = [docs[0], docs[2], docs[1]];
    assert.ok(f.executar(novos, 0, titulos[0]).ok);
    assert.match(f.executar(novos, 1, titulos[1]).erro, /lista do GED mudou/);
    assert.deepEqual(f.cliques, ["1"]);
});

test("homônimos são localizados por ID e exigem nova consulta quando a página é recriada", () => {
    const f = ficha();
    const docs = [["1", "Anexo"], ["2", "Anexo"]];
    const { titulos } = f.executar(docs);
    docs.reverse();
    assert.ok(f.executar(docs, 0, titulos[0]).ok);
    f.reabrir();
    assert.match(f.executar(docs, 0, titulos[0]).erro, /lista do GED mudou/);
    assert.deepEqual(f.cliques, ["1"]);
});

test("repetir o clique não aceita outro documento de mesmo título até consultar novamente", () => {
    const f = ficha();
    const { titulos } = f.executar([["1", "Versão"]]);
    const novos = [["2", "Versão"]];
    for (let i = 0; i < 2; i++)
        assert.match(f.executar(novos, 0, titulos[0]).erro, /lista do GED mudou/);
    assert.deepEqual(f.cliques, []);
    const atual = f.executar(novos);
    assert.ok(f.executar(novos, 0, atual.titulos[0]).ok);
    assert.deepEqual(f.cliques, ["2"]);
});
