const {test} = require('node:test');
const assert = require('node:assert/strict');
const {join} = require('node:path');
const {pathToFileURL} = require('node:url');
let chromium;
try { ({chromium} = require(process.env.PLAYWRIGHT_PATH || 'playwright')); } catch {}
const cena = pathToFileURL(join(__dirname, '../../src/Pmvni.Imoveis/Visor/cena3d.html')).href;

test('fechar a vista 3D durante a busca opcional de lugares não inicia um novo contexto de vídeo',
    {skip: !chromium && 'Requer Playwright e Edge'}, async t => {
    const navegador = await chromium.launch({channel:'msedge',headless:true});
    t.after(() => navegador.close());
    const pagina = await navegador.newPage();
    const erros = [];
    pagina.on('pageerror', e => erros.push(e.message));
    await pagina.addInitScript(() => {
        window.dadosOffline = { ox:0,oy:0,nx:2,ny:2,dx:1,dy:1,buildings:[],roads:[],terrain:'AAAAAAAAAAA=' };
        window.tentativas = 0;
        const contexto = HTMLCanvasElement.prototype.getContext;
        HTMLCanvasElement.prototype.getContext = function(tipo,...args) {
            if (tipo.includes('webgl')) { window.tentativas++; return null; }
            return contexto.call(this,tipo,...args);
        };
        window.fetch = (url, {signal}) => {
            if (url !== 'lugares.json') throw new Error('Consulta inesperada');
            window.lugaresPendentes = true;
            return new Promise((_,rejeitar) => signal.addEventListener('abort', () => {
                window.cancelado = true;
                rejeitar(signal.reason);
            }, {once:true}));
        };
    });
    await pagina.goto(cena);
    await pagina.waitForFunction(() => window.lugaresPendentes, null, {timeout:5000});
    await pagina.evaluate(() => window.liberarCena());
    const resultado = await pagina.evaluate(() => ({
        cancelado:window.cancelado, tentativas:window.tentativas,
        falha:document.getElementById('info').textContent.includes('Falha ao abrir')
    }));
    assert.deepEqual(resultado, {cancelado:true, tentativas:0, falha:false});
    assert.deepEqual(erros, []);
});

test('falha após criar a tela libera o contexto 3D uma única vez, mesmo ao fechar de novo',
    {skip: !chromium && 'Requer Playwright e Edge'}, async t => {
    const navegador = await chromium.launch({channel:'msedge',headless:true});
    t.after(() => navegador.close());
    const pagina = await navegador.newPage();
    await pagina.addInitScript(() => {
        window.dadosOffline = {ox:0,oy:0,nx:2,ny:2,dx:1,dy:1,buildings:[],roads:[],terrain:'AAAAAAAAAAA='};
        window.contagem = {abriu:0,liberou:0,encerrou:0};
        window.fetch = async url => {
            if (url !== 'lugares.json') throw new Error('Consulta inesperada');
            THREE.WebGLRenderer = class {
                constructor() { this.domElement = document.createElement('canvas'); contagem.abriu++; }
                dispose() { contagem.liberou++; }
                forceContextLoss() { contagem.encerrou++; }
            };
            THREE.OrbitControls = class { constructor() { throw new Error('controle indisponível'); } };
            return {ok:false};
        };
    });
    await pagina.goto(cena);
    await pagina.waitForFunction(() => document.getElementById('info').textContent.includes('controle indisponível'),null,{timeout:5000});
    const contagens = await pagina.evaluate(() => {
        const antes = {...contagem};
        window.liberarCena();
        window.liberarCena();
        return [antes,contagem];
    });
    const esperado = {abriu:1,liberou:1,encerrou:1};
    assert.deepEqual(contagens,[esperado,esperado]);
});
