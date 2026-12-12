const test = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const { Script } = require("node:vm");

// Executa o mesmo JavaScript montado pelo Editor. O contexto só contém o DOM local simulado.
const fonte = readFileSync(join(__dirname, "../../src/Pmvni.App/Sites/ScriptsSites.cs"), "utf8");
const base = fonte.match(/const string Base\s*=\s*"""([\s\S]*?)""";/);
const login = fonte.match(/const string Login\s*=\s*"([^"]+)"\s*\+\s*Base\s*\+\s*"""([\s\S]*?)""";/);
assert.ok(base && login, "Não foi possível extrair ScriptsSites.Base e ScriptsSites.Login");
const script = new Script("(" + login[1] + base[1] + login[2] + ")(pedido)");
const origem = "https://formulario.invalid";
const pedido = { origem, usuario: "exemplo", senha: "exemplo-local", confirmada: true };
const aguardando = { senha: true, enviado: false, aguardando: true };
const pronta = { senha: true, enviado: false, pronta: true };
const enviado = { senha: true, enviado: true };

function formulario({ verificacao = "ausente", botao = "ativo", aoPreencher } = {}) {
    const efeitos = [];
    // Apenas presença ou ausência. Não há código de confirmação, nem valor serializável.
    const presente = Symbol("presença indicada pelo formulário local");
    const resposta = { isConnected: true, get value() { return verificacao === "pronta" ? presente : ""; } };
    const campo = {
        value: "",
        getClientRects: () => [{}],
        focus() { efeitos.push("foco"); },
        dispatchEvent(e) { efeitos.push(e.type); },
    };
    const usuario = { ...campo, compareDocumentPosition: () => 4 };
    const enviar = {
        ...campo, type: "submit", scrollIntoView() {},
        matches: seletor => (botao === "desabilitado" && seletor.includes(":disabled")) ||
            (botao === "aria" && seletor.includes('[aria-disabled="true"]')),
        click() { efeitos.push("clique"); },
    };
    const form = {
        querySelector(seletor) {
            if (seletor.includes(".cf-turnstile")) return verificacao === "ausente" ? null : { dataset: {} };
            if (seletor.includes("input[name=")) return ["pendente", "pronta"].includes(verificacao) ? resposta : null;
            assert.fail("Seletor de formulário inesperado " + seletor);
        },
        querySelectorAll: () => botao === "ausente" ? [] : [enviar],
        requestSubmit() { efeitos.push("envio direto"); },
    };
    const senha = {
        ...campo, form,
        dispatchEvent(e) {
            efeitos.push(e.type);
            if (e.type === "input") aoPreencher?.(resposta);
        },
    };
    const document = {
        querySelector: () => null,
        querySelectorAll(seletor) {
            if (seletor === "input[type=password]") return [senha];
            if (seletor.startsWith("input:not(")) return [usuario];
            if (seletor === "input[type=checkbox]") return [];
            if (seletor.startsWith("button,")) return form.querySelectorAll();
            assert.fail("Seletor de documento inesperado " + seletor);
        },
    };
    function verificar(argumento, esperado) {
        const resultado = script.runInNewContext({
            pedido: argumento, document, location: { origin: origem }, window: {},
            getComputedStyle: () => ({ display: "block", visibility: "visible" }),
            Node: { DOCUMENT_POSITION_FOLLOWING: 4 }, Event, MouseEvent: Event, KeyboardEvent: Event,
        });
        // Antes de serializar, pois JSON omitiria propriedades cujo valor é um símbolo.
        assert.deepEqual({ ...resultado }, esperado);
        assert.ok(Object.values(resultado).every(valor => typeof valor === "boolean"));
        if (!esperado.enviado) {
            assert.deepEqual(efeitos.filter(tipo => !["foco", "input", "change", "keyup"].includes(tipo)), []);
        }
    }
    function intacto() {
        assert.deepEqual(efeitos, []);
        assert.equal(usuario.value, "");
        assert.equal(senha.value, "");
    }
    return { verificar, intacto, efeitos, usuario, senha };
}

test("Sem verificação, consultar preserva os campos e solicitar envia uma única vez", () => {
    const f = formulario();
    f.verificar({ origem }, { senha: true, enviado: false });
    f.intacto();
    f.verificar({ ...pedido, confirmada: false }, enviado);
    assert.equal(f.usuario.value, pedido.usuario);
    assert.equal(f.senha.value, pedido.senha);
    assert.equal(f.efeitos.filter(e => e === "clique").length, 1);
});

for (const verificacao of ["carregando", "pendente"]) {
    test("Verificação " + verificacao + " impede preencher e enviar mesmo com autorização anterior", () => {
        const f = formulario({ verificacao });
        f.verificar({ origem }, aguardando);
        f.verificar(pedido, aguardando);
        f.intacto();
    });
}

test("Uma confirmação disponível informa apenas o estado e aguarda a solicitação de envio", () => {
    const f = formulario({ verificacao: "pronta" });
    f.verificar({ origem }, pronta);
    f.verificar({ ...pedido, confirmada: false }, pronta);
    f.intacto();
    f.verificar(pedido, enviado);
    assert.equal(f.efeitos.filter(e => e === "clique").length, 1);
});

for (const botao of ["desabilitado", "aria", "ausente"]) {
    test("Botão " + botao + " impede o envio mesmo com confirmação disponível", () => {
        const f = formulario({ verificacao: "pronta", botao });
        f.verificar(pedido, aguardando);
    });
}

test("A confirmação retirada durante o preenchimento impede o envio", () => {
    const f = formulario({ verificacao: "pronta", aoPreencher: campo => { campo.isConnected = false; } });
    f.verificar(pedido, aguardando);
});

test("Sem pedido de login, a consulta não preenche nem envia", () => {
    const f = formulario();
    f.verificar(null, { senha: true, enviado: false });
    f.intacto();
});

test("Uma origem diferente impede preencher e enviar", () => {
    const f = formulario({ verificacao: "pronta" });
    f.verificar({ ...pedido, origem: "https://outra.invalid" }, { senha: false, enviado: false });
    f.intacto();
});
