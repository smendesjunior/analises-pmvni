const {test} = require('node:test');
const assert = require('node:assert/strict');
const {join} = require('node:path');
const {pathToFileURL} = require('node:url');
let chromium;
try { ({chromium} = require(process.env.PLAYWRIGHT_PATH || 'playwright')); } catch {}
const cena = pathToFileURL(join(__dirname, '../../src/Pmvni.Imoveis/Visor/cena3d.html')).href;

test('o pacote local desenha uma quadra com árvores e permite navegar após a seleção',
    {skip: !chromium && 'Requer Playwright e Edge'}, async t => {
    const navegador = await chromium.launch({channel:'msedge',headless:true,args:['--use-angle=swiftshader']});
    t.after(() => navegador.close());
    const pagina = await navegador.newPage({viewport:{width:960,height:640},offline:true});
    const erros = [];
    pagina.on('pageerror', e => erros.push(e.message));
    pagina.on('console', m => { if(m.type()==='error') erros.push(m.text()); });
    await pagina.addInitScript(() => {
        window.dadosOffline = {
            ox:0,oy:500,nx:17,ny:17,dx:24,dy:24,
            terrain:btoa(String.fromCharCode(...new Uint8Array(new Uint16Array(17*17).fill(184).buffer))),
            roads:[[false,'Rua de teste',[[36,204],[372,204]]]],trees:[[212,212,10],[244,213,15]],
            buildings:[[901,16,'Cadastro',[[[212,218],[230,218],[230,241],[212,241],[212,218]]]],
                [902,8,'Cadastro',[[[0,0],[5,0],[5,5],[0,5],[0,0]]]]],
            districts:[],
        };
        window.lotesOffline=['A','B'].map(r=>({r,g:[[20,20,380,20,380,380,20,380,20,20]]}));
        window.fetch = async () => ({ok:false});
    });
    await pagina.goto(cena);
    await pagina.waitForFunction(() => window.irLugar || document.getElementById('info').textContent.includes('Falha ao abrir'));
    assert.equal(await pagina.locator('#info').textContent(),'');
    assert.match(await pagina.locator('#avisoRelevo').textContent(),/1 edificação/);
    await pagina.mouse.click(420,320);
    assert.match(await pagina.locator('#sobreposicao').textContent(),/1 de 2.*B/);
    await pagina.mouse.click(420,320);
    assert.match(await pagina.locator('#sobreposicao').textContent(),/2 de 2.*A/);
    const antes = await pagina.evaluate(() => {
        window.irLugar({utm:[210,293],modelos:[901]},true);
        return window.centroUtm3d();
    });
    const tela = pagina.locator('canvas[tabindex="0"]');
    await tela.press('ArrowRight');
    const depois = await pagina.evaluate(() => window.centroUtm3d());
    assert.notDeepEqual(antes,depois);
    assert.equal(await tela.evaluate(el => el.getContext('webgl2').getError()),0);
    assert.deepEqual(erros,[]);
    await pagina.evaluate(() => window.liberarCena());
});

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
