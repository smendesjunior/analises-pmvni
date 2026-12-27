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
    const linha = ([id, titulo, arquivo = id]) => {
        const botao = {
            ...visivel("Visualizar"), isConnected: true,
            getAttribute: a => ({ "data-id": id, "ng-click": "visualizarDocumento(file)" })[a],
            querySelectorAll: s => s === ".fa-eye" ? [visivel("")] : [],
            click: () => cliques.push(arquivo),
        };
        return {
            ...visivel(titulo),
            querySelector: s => s === ".col-md-8" ? visivel(titulo) : botao,
            querySelectorAll: s => s.startsWith(".opcoesMenu") ? [botao] : [],
        };
    };
    let tentativa = 0, window = {}, menu = { titulos: [], ids: [] };
    function executar(docs, indice = -1, titulo = null, protocolos = ["Protocolo 1/2026"]) {
        const document = {
            location, readyState: "complete",
            defaultView: { getComputedStyle: () => ({ visibility: "visible" }) },
            querySelector: () => null,
            querySelectorAll(s) {
                if (s.startsWith("a,button,li")) return [visivel("Documentos (" + docs.length + ")")];
                if (s.startsWith("span,label")) return protocolos.map(visivel);
                if (s.startsWith(".turnArea")) return docs.map(linha);
                return [];
            },
        };
        const tituloUnico = menu.titulos.filter(t => t === titulo).length === 1;
        const pedido = { numero: 1, ano: 2026, indice, titulo, tituloUnico, idEsperado: menu.ids[indice], tentativa: ++tentativa };
        const resposta = script.runInNewContext({ window, document, location, pedido });
        if (resposta.titulos) menu = resposta;
        return resposta;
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

test("um anexo substituído no mesmo lugar e com o mesmo nome não passa após reabrir", () => {
    const f = ficha();
    f.executar([["anterior", "Planta"]]);
    f.reabrir();
    assert.match(f.executar([["novo", "Planta"]], 0, "Planta").erro, /lista do GED mudou/);
    assert.deepEqual(f.cliques, []);
});

test("homônimos são localizados por ID e exigem nova consulta quando a página é recriada", () => {
    const f = ficha();
    const docs = [["1", "Anexo"], ["2", "Anexo"]];
    const { titulos } = f.executar(docs);
    docs.reverse();
    assert.ok(f.executar(docs, 0, titulos[0]).ok);
    f.reabrir();
    assert.match(f.executar(docs, 0, titulos[0]).erro, /lista do GED mudou/);
    assert.match(f.executar([docs[0]], 0, titulos[0]).erro, /lista do GED mudou/);
    assert.deepEqual(f.cliques, ["1"]);
});

test("protocolos distintos na mesma ficha impedem listar ou abrir documentos", () => {
    const f = ficha();
    const docs = [["a", "Planta"]];
    const conflito = ["Protocolo 91/2026", "Protocolo 001/2026"];
    assert.match(f.executar(docs, -1, null, conflito).erro, /mais de um protocolo/);
    assert.ok(f.executar(docs, -1, null, ["Protocolo 001/2026", "Protocolo 1/2026"]).ok);
    assert.match(f.executar(docs, 0, "Planta", conflito).erro, /mais de um protocolo/);
    assert.deepEqual(f.cliques, []);
});

for (const id of [undefined, "repetido"]) {
    test(`homônimos com ID ${id ?? "ausente"} não são distinguidos pela posição`, () => {
        const f = ficha();
        const docs = [[id, "Anexo", "A"], [id, "Anexo", "B"], ["3", "Planta"]];
        const { titulos } = f.executar(docs);
        const invertidos = [docs[1], docs[0], docs[2]];
        assert.match(f.executar(invertidos, 0, titulos[0]).erro, /Essencial/);
        assert.match(f.executar(invertidos.slice(0, 1), 0, titulos[0]).erro, /Essencial/);
        assert.ok(f.executar(invertidos, 2, titulos[2]).ok);
        assert.deepEqual(f.cliques, ["3"]);
    });
}

test("um título único sem ID continua abrindo até surgir outro igual", () => {
    const f = ficha();
    const docs = [[undefined, "Anexo", "A"]];
    const { titulos } = f.executar(docs);
    assert.ok(f.executar(docs, 0, titulos[0]).ok);
    assert.match(f.executar([[undefined, "Anexo", "B"], ...docs], 0, titulos[0]).erro, /Essencial/);
    assert.deepEqual(f.cliques, ["A"]);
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
