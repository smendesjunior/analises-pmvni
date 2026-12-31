const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const ler = nome => fs.readFileSync(path.join(__dirname, '../../src/Pmvni.App/Correio', nome), 'utf8');
const proxima = () => new Promise(resolve => setImmediate(resolve));

async function abrir() {
    const segunda = Promise.withResolvers();
    const eventos = {}, elementos = {}, impressoes = [];
    const elemento = id => elementos[id] ??= { style: {}, setAttribute() {}, getContext() {}, scrollTo() {},
        clientWidth: 600, offsetHeight: 40, hidden: true };
    const pdf = {
        numPages: 3, destroy() {},
        async getPage(n) {
            if (n === 2) return segunda.promise;
            return {
                cleanup() {},
                getViewport: ({scale}) => ({width: 600 * scale, height: 800 * scale}),
                render(opcoes) { impressoes.push({ n, opcoes }); return { promise: Promise.resolve(), cancel() {} }; }
            };
        }
    };
    const contexto = {
        document: { querySelector: elemento, getElementById: elemento,
            documentElement: { style: { setProperty() {} } }, addEventListener() {} },
        pdfjs: { GlobalWorkerOptions: {}, AnnotationMode: { ENABLE: 1 }, getDocument(opcoes) {
            contexto.opcoes = opcoes;
            return { promise: Promise.resolve(pdf) };
        } },
        addEventListener: (nome, fn) => eventos[nome] = fn,
        clearTimeout, setTimeout, URL, location: { href: 'https://exemplo.invalid/' }, devicePixelRatio: 1
    };
    const codigo = ler('LerPdfEmail.js').replace(/^import .*$/m, '');
    await vm.runInNewContext('(async () => {' + codigo + '})()', contexto);
    await proxima();
    return { elementos, eventos, impressoes, segunda, opcoes: contexto.opcoes };
}

test('erro atrasado ao abrir a segunda página não esconde a terceira', async () => {
    const { elementos, segunda, impressoes } = await abrir();
    elementos.prox.onclick();
    elementos.prox.onclick();
    await proxima();
    segunda.reject(new Error('falha antiga'));
    await proxima();
    assert.deepEqual(impressoes.map(x => x.n), [1, 3]);
    assert.equal(elementos.canvas.hidden, false);
    assert.equal(elementos.estado.textContent, '');
});

test('avisa sobre limitações e desenha aparências estáticas sem elevar a cota de imagens', async () => {
    const { elementos, segunda, impressoes, opcoes } = await abrir();
    assert.equal(impressoes[0].opcoes.annotationMode, 1);
    assert.equal(opcoes.maxImageSize, 24_000_000);
    assert.equal(opcoes.enableXfa, false);
    assert.match(ler('LerPdfEmail.html'), /prévia pode omitir imagens grandes, anotações ou assinaturas.*Salvar como/);
    elementos.prox.onclick();
    segunda.reject(new Error('falha atual'));
    await proxima();
    assert.equal(elementos.canvas.hidden, true);
    assert.match(elementos.estado.textContent, /Não foi possível/);
});
