'use strict';
const { test } = require('node:test');
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');
const vm = require('node:vm');
const pasta = join(__dirname, '../../src/Pmvni.Imoveis/Visor');
const dados = require(join(pasta, 'lugares.json'));
const script = readFileSync(join(pasta, 'lugares.js'), 'utf8');
const html = readFileSync(join(pasta, 'visor.html'), 'utf8');
const api = vm.runInNewContext(script);
const {lista, indice} = api.indexar(dados);
const porId = id => lista.find(p => p.id === id);
const buscar = (termo, categoria = '') => api.pesquisar(lista, termo, categoria);

test('o índice preserva os pontos, as fontes e os vínculos com as malhas municipais', () => {
    assert.ok(lista.length >= 565);
    assert.equal(lista.length, dados.pontos.length);
    assert.equal(new Set(lista.map(p => p.id)).size, lista.length);
    assert.ok(indice.size >= 30);
    assert.ok(lista.filter(p => p.modelos.length).length >= 15);
    for(const p of lista.filter(p=>p.situacao==='fachada pendente'))assert.equal(p.modelos.length,0);
    assert.ok(lista.filter(p => p.utm).length >= 552);
    assert.ok(lista.every((p,i) => !i || p.prioridade >= lista[i-1].prioridade));
    for (const p of lista) {
        assert.ok(api.categorias[p.categoria] && p.fonte && p.licenca && p.levantamento, p.id);
        for (const campo of ['posicao','altura','geometria','materiais','cobertura'])
            assert.ok(p.confianca[campo], p.id + ' ' + campo);
        assert.equal(new Set(p.modelos).size, p.modelos.length);
        for (const fid of p.modelos) {
            assert.ok(Number.isInteger(fid) && indice.get(fid).includes(p), p.id);
            assert.ok(p.utm && p.projecoes?.length, p.id);
        }
    }
    assert.ok(dados.pontos.every(p => !('busca' in p)));
});

test('CRS incompatível, duplicatas e coordenadas inválidas não criam pontos no mapa', () => {
    const a = dados.pontos[0];
    assert.throws(() => api.indexar({crs:4326,pontos:[a]}), /espacial/);
    assert.throws(() => api.indexar({crs:31984,pontos:null}), /espacial/);
    const invalidos = [null, [0], [Infinity,1], [1,NaN], ['1',2], [1,2,3]];
    const pontos = [a, {...a, modelos:[999]}, {...a, id:'sem-classe', categoria:'inexistente'},
        ...invalidos.map((utm,i) => ({...a,id:'erro-'+i,modelos:[],utm}))];
    const out = api.indexar({crs:31984,pontos});
    assert.equal(out.lista.length, 1+invalidos.length);
    assert.ok(out.lista.filter(p => p.id !== a.id).every(p => p.utm === null));
    assert.equal(out.indice.has(999), false);
});

test('pesquisa combina acentos, apelidos, bairro, endereço, ordem dos termos e categoria', () => {
    for (const [termo,categoria,id] of [
        ['385 comarela PREFEITURA','administracao','cnefe-220007053'],
        ['esplanada CÂMARA municipal','administracao','pmvni-camara'],
        ['SAO apostolo matriz','religiao','cnefe-39933264'],
        ['polentao','turismo','cnefe-39933304'],
        ['pereira olimpio','esporte','cnefe-39933154'],
        ['pagotto centro','comercio','osm-3919305334'],
        ['pagotto vila betania','comercio','cnefe-39932586'],
        ['isaldino MONHOL','via','ciclovia-domingos']
    ]) assert.ok(buscar(termo, categoria).some(p => p.id === id), termo);
    assert.equal(buscar('polentão', 'saude').length, 0);
    assert.equal(buscar('  ').length, lista.length);
    assert.ok(buscar('', 'educacao').every(p => p.categoria === 'educacao'));
    assert.ok(buscar('pagotto centro').every(p => p.id !== 'cnefe-39932586'));
});

test('conversões reais do visor entre graus, EPSG 31984 e tela preservam todos os pontos', () => {
    const a = html.indexOf('const A = 6378137'), b = html.indexOf('const telaX =', a);
    assert.ok(a >= 0 && b > a);
    const proj = vm.runInNewContext(html.slice(a,b) +
        '({paraUtm, paraGraus, mundoParaUtm, utmParaMundo})', {origem:dados.origem});
    for (const p of lista) {
        if (!p.utm) {
            assert.equal(p.situacao,'pendente',p.id);
            assert.equal(p.latitude,null,p.id);
            assert.equal(p.longitude,null,p.id);
            assert.equal(p.modelos.length,0,p.id);
            continue;
        }
        const [lat,lon] = proj.paraGraus(...p.utm);
        const [x,y] = proj.paraUtm(p.latitude,p.longitude);
        // A comparação verifica o arredondamento no JSON, sem atribuir
        // precisão centimétrica ao levantamento de campo.
        assert.ok(Math.hypot(x-p.utm[0],y-p.utm[1]) < .02, p.id);
        assert.ok(Math.hypot(lat-p.latitude,lon-p.longitude) < 2e-7, p.id);
        const [u,v] = proj.mundoParaUtm(...proj.utmParaMundo(...p.utm));
        assert.ok(Math.hypot(u-p.utm[0],v-p.utm[1]) < 1e-6,p.id);
    }
});

test('os sete postos ANP da relação mínima preservam identidades e implantações distintas', () => {
    const postos = buscar('', 'combustivel');
    const fids = new Set();
    for (const [codigo, nome] of [[162034,'Mieis'],[1018822,'Venturim'],[1018160,'Esmig'],
        [1010175,'Imigrante'],[1261946,'Caliman'],[1269467,'VNI'],[1271691,'Rota 262']]) {
        const p = postos.find(p => p.id === 'anp-'+codigo);
        assert.ok(p?.utm, nome);
        if(codigo===1018160)assert.deepEqual(p.modelos,[2116]);
        else assert.equal(p.modelos.length,0);
        assert.ok(buscar('posto '+nome,'combustivel').includes(p), nome);
        assert.match(p.fonte, /anp/i);
        fids.add(p.utm.join('/'));
    }
    assert.equal(fids.size, 7);
    assert.ok(lista.filter(p => p.id.startsWith('inep-')).length >= 20);
});

test('ocupantes da sede compartilham implantação e o prédio vizinho da FAVENI permanece separado', () => {
    const sede = porId('cnefe-220007053'), camara = porId('pmvni-camara'), faveni = porId('cnefe-39931936');
    assert.equal(sede.modelos[0],3295);
    assert.ok(indice.get(3295).includes(camara));
    assert.ok(indice.get(3295).length >= 7);
    for (const p of indice.get(3295)) {
        assert.deepEqual(p.utm, sede.utm);
        assert.deepEqual(p.projecoes, sede.projecoes);
    }
    assert.ok(!faveni.modelos.includes(3295));
    assert.ok(indice.get(faveni.modelos[0]).includes(porId('osm-232913821')));
    assert.notDeepEqual(faveni.utm,sede.utm);
    assert.ok(indice.get(7632).includes(porId('ginasio-ifes')));
    assert.ok(indice.get(7632).includes(porId('inep-32115032')));
});

// DOM mínimo para exercitar o controlador real de seleção nas duas vistas.
function painel(pontos) {
    const criar = () => ({
        children:[], hidden:false, value:'', style:{}, classList:{toggle(){}},
        append(...itens){this.children.push(...itens);},
        replaceChildren(){this.children.length=0;}, add(){}, setAttribute(){}, focus(){}, select(){}
    });
    const ui = {};
    const document = {createElement:criar,getElementById:id => ui[id] ??= criar()};
    const eventos = [];
    const api = vm.runInNewContext(script, {document, Option:class {},window:{open:url=>eventos.push(url)}});
    const cena = {irLugar:p=>eventos.push('3D '+p.id), restaurarSelecao:()=>eventos.push('limpar')};
    const mapa = api.criar({crs:31984,pontos}, {
        desenhar(){}, centralizar:p=>eventos.push('2D '+p.id), janela:()=>cena
    });
    return {ui, mapa, eventos};
}

test('Street View só oferece panoramas com coordenadas válidas', () => {
    const base={id:'teste',nome:'Praça',categoria:'praca',situacao:'Exemplo',aliases:[],modelos:[],utm:[270040,7750030]};
    function abrir(dados) {
        const p={...base,...dados};
        const {mapa,ui,eventos}=painel([p]);
        mapa.selecionar(p);
        const botao=ui.lugarAtual.children.find(c=>c.textContent==='Street View');
        if (!botao) return null;
        botao.onclick();
        return new URL(eventos.at(-1)).searchParams;
    }
    for(const p of [{},{latitude:-20},{panorama:[99,0]},{panorama:[10,181]},{panorama:['0',0]},{panorama:[NaN,0]}]){
        assert.equal(abrir(p),null);
    }
    assert.equal(abrir({latitude:-20,longitude:-41}).get('viewpoint'),'-20,-41');
    const alvo=abrir({panorama:[-20,-42,46]});
    assert.equal(alvo.get('viewpoint'),'-20,-42');
    assert.equal(alvo.get('heading'),'46');
});

test('a ficha de referência sem posição é pesquisável e não desloca nenhuma câmera', () => {
    const p = {...dados.pontos[0], nome:'Sede em revisão', situacao:'pendente', utm:null, modelos:[]};
    const {mapa,ui,eventos} = painel([p]);
    ui.buscarLugar.value='revisao';
    ui.buscarLugar.oninput();
    assert.match(ui.totalLugares.textContent,/0 no mapa/);
    ui.buscarLugar.onkeydown({key:'Enter'});
    assert.equal(mapa.atual().nome,p.nome);
    assert.deepEqual(eventos,[]);
    assert.ok(ui.lugarAtual.children.find(c=>c.className==='acaoLugar').hidden);
});

test('seleção 2D e clique no 3D preservam o ocupante, a prioridade e as colisões dos rótulos', () => {
    const {mapa,ui,eventos} = painel([porId('cnefe-220007053'),porId('pmvni-camara')]);
    const camara = mapa.indice.get(3295).find(p=>p.id==='pmvni-camara');
    mapa.selecionar(camara);
    mapa.identificar(3295);
    assert.equal(mapa.atual(), camara);
    assert.deepEqual(eventos,['2D pmvni-camara','3D pmvni-camara']);
    const ctx = new Proxy({measureText:()=>({width:44})}, {get:(o,k)=>o[k]||(()=>{})});
    function rotulos(escala) {
        const alvos = [];
        mapa.rotulos(ctx, ()=>[40,45], ()=>!alvos.length, escala, alvos);
        return alvos;
    }
    assert.equal(rotulos(1).length,1);
    assert.equal(rotulos(.001)[0].lugar,camara);
    mapa.identificar(-1);
    assert.equal(mapa.atual(),null);
    assert.equal(rotulos(.001).length,0);
    ui.mostrarLugares.checked=false;
    ui.mostrarLugares.onchange();
    mapa.identificar(3295);
    assert.equal(mapa.atual(),null);
    assert.equal(rotulos(1).length,0);
    assert.equal(eventos.at(-1),'limpar');
});
