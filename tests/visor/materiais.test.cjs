const { test } = require('node:test');
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');
const pasta = join(__dirname, '../../src/Pmvni.Imoveis/Visor');
const THREE = require(join(pasta, 'three.min.js'));
const cena = readFileSync(join(pasta, 'cena3d.html'), 'utf8');
function recorte(inicio, fim) {
    const a = cena.indexOf(inicio), b = cena.indexOf(fim, a + 1);
    assert.ok(a >= 0 && b > a, inicio);
    return cena.slice(a, b);
}
function biblioteca(three = THREE) {
    return new Function('THREE', recorte('function criarMateriaisUrbanos(', 'async function iniciar(') +
        'return {criarMateriaisUrbanos, carregarTexturaSolo};')(three);
}
const { criarMateriaisUrbanos } = biblioteca();

test('Catálogo local produz mapas PBR determinísticos, com repetição métrica e mipmaps', () => {
    const aberto = criarMateriaisUrbanos(16), reaberto = criarMateriaisUrbanos(16);
    const tipos = ['asfalto', 'concreto', 'intertravado', 'paralelepipedo', 'pisoVermelho',
        'calcada', 'ceramica', 'telhaMetalica', 'fibrocimento', 'vidro', 'alvenaria', 'pintura',
        'madeira', 'pedra', 'metal', 'vegetacao', 'solo', 'cobertura'];
    for (const tipo of tipos) {
        const mat = aberto.obter(tipo);
        assert.ok(mat.isMeshStandardMaterial);
        assert.equal(mat.transparent, tipo === 'vidro');
        assert.equal(mat.depthWrite, tipo !== 'vidro');
        for (const canal of ['map', 'normalMap', 'roughnessMap']) {
            const t = mat[canal];
            assert.ok(t.isDataTexture && t.generateMipmaps && !t.flipY);
            assert.equal(t.wrapS, THREE.RepeatWrapping);
            assert.equal(t.wrapT, THREE.RepeatWrapping);
            assert.equal(t.anisotropy, 4);
            assert.equal(t.minFilter, THREE.LinearMipmapLinearFilter);
            assert.ok(t.repeat.x > 0 && t.repeat.y > 0);
            assert.deepEqual(t.image.data, reaberto.obter(tipo)[canal].image.data);
        }
        const normais = mat.normalMap.image.data, rugosidade = mat.roughnessMap.image.data;
        for (let i = 0; i < normais.length; i += 4) {
            const modulo = Math.hypot(normais[i] - 127.5, normais[i+1] - 127.5, normais[i+2] - 127.5);
            assert.ok(Math.abs(modulo - 127.5) < 1 && normais[i+2] > 127);
            assert.ok(rugosidade[i+1] > 0);
        }
    }
    assert.throws(() => aberto.obter('inexistente'), RangeError);
    aberto.liberar();
    reaberto.liberar();
});

test('Variantes de cor compartilham mapas. O descarte libera cada recurso uma vez', () => {
    const b = criarMateriaisUrbanos(2);
    const a = b.obter('ceramica'), c = b.obter('ceramica', 0x773311);
    assert.equal(b.obter('ceramica'), a);
    assert.notEqual(a, c);
    assert.equal(a.map, c.map);
    assert.equal(a.map.anisotropy, 2);
    assert.equal(a.roughnessMap, c.roughnessMap);
    assert.equal(a.normalMap, c.normalMap);
    let liberados = 0;
    for (const obj of [a, c, a.map, a.normalMap, a.roughnessMap])
        obj.addEventListener('dispose', () => liberados++);
    b.liberar(new Set([a, c]));
    b.liberar();
    assert.equal(liberados, 5);
    assert.notEqual(a.map, b.obter('ceramica').map);
    b.liberar();
});

test('Projeção UV conserva comprimentos e costura em face inclinada e parede vertical', () => {
    const b = criarMateriaisUrbanos(), g = new THREE.BufferGeometry();
    const A = [2500, 700, 2800], B = [2503, 700, 2800], C = [2500, 704, 2803], D = [2503, 704, 2803];
    g.setAttribute('position', new THREE.Float32BufferAttribute(
        [A,B,C, C,D,B, A,B,[2503,705,2800]].flat(), 3));
    b.mapear(g);
    const uv = i => new THREE.Vector2().fromBufferAttribute(g.getAttribute('uv'), i);
    assert.equal(uv(0).distanceTo(uv(1)), 3);
    assert.equal(uv(0).distanceTo(uv(2)), 5);
    assert.deepEqual(uv(2), uv(3));
    assert.deepEqual(uv(1), uv(5));
    assert.equal(uv(7).distanceTo(uv(8)), 5);
    assert.ok(g.getAttribute('normal').array.every(Number.isFinite));
    assert.throws(() => b.mapear(new THREE.BoxGeometry()), /toNonIndexed/);
});

test('Cobertura inclinada usa a direção de queda, mede a água sobre o plano e corrige a face invertida', () => {
    const pts = [0,0,0, 4,0,0, 0,3,4, 4,0,0, 0,3,4, 4,3,4];
    const { mapearCobertura, contorno3D, coberturaUV } = new Function('THREE', 'roofs',
        recorte('function contorno3D(', 'const unassignedBuildingIds=') +
        'return {mapearCobertura, contorno3D, coberturaUV};')(THREE, pts);
    mapearCobertura(contorno3D([[0,0],[4,0],[4,4],[0,4]]), 0, { axis:[0,1], slope:.75 });
    const xyz = i => new THREE.Vector3().fromArray(pts, i*3);
    const uv = i => new THREE.Vector2().fromArray(coberturaUV, i*2);
    for (const i of [0, 3]) {
        const tri = new THREE.Triangle(xyz(i),xyz(i+1),xyz(i+2));
        assert.ok(tri.getNormal(new THREE.Vector3()).y > 0);
        for (const j of [i+1,i+2]) assert.equal(uv(i).distanceTo(uv(j)),xyz(i).distanceTo(xyz(j)));
    }
    assert.equal(Math.max(...coberturaUV.map(Math.abs)), 5);
});

test('Fachada conserva a altura dos pavimentos sobre terreno irregular e junto à empena', () => {
    const preparar = new Function('THREE', `
     const walls=[],facadeCoords=[],facadeStyle=[],contact=[],opacity=[],wideLow=false,
       variant=0,use='',top=110,height=10,levels=3,alturaDaSecao=(x,z)=>99+x/4,
       elevation=alturaDaSecao,roofY=p=>110+p.x/3;
     ` + recorte('function wall(a,b,entry,', 'for(const ring of points){') + `
     wall(new THREE.Vector2(0,0),new THREE.Vector2(9,0),true,1);
     return {walls,facadeCoords};`);
    const { walls, facadeCoords } = preparar(THREE);
    for (let i=0;i<6;i++)
        assert.ok(Math.abs(facadeCoords[4*i+1] - (walls[3*i+1]-100)*.3) < 1e-8);
    assert.equal(facadeCoords[4*4+1], 3.9);
});

test('WebP não potência de dois em WebGL 1, ausência da imagem e cancelamento não vazam texturas', async () => {
    let textura, liberadas = 0;
    class TextureLoader {
        async loadAsync() {
            textura = new THREE.Texture({ width:4096, height:4443 });
            textura.addEventListener('dispose', () => liberadas++);
            return textura;
        }
    }
    const { carregarTexturaSolo } = biblioteca({ ...THREE, TextureLoader });
    const controlador = new AbortController();
    const cap = { getMaxAnisotropy:()=>16, isWebGL2:false };
    assert.equal(await carregarTexturaSolo(null, cap, controlador.signal), null);
    const a = await carregarTexturaSolo('teste', cap, controlador.signal);
    assert.equal(a.generateMipmaps, false);
    assert.equal(a.minFilter, THREE.LinearFilter);
    assert.equal(a.anisotropy, 8);
    a.dispose();
    cap.isWebGL2 = true;
    const b = await carregarTexturaSolo('teste', cap, controlador.signal);
    assert.equal(b.generateMipmaps, true);
    b.dispose();
    controlador.abort();
    await assert.rejects(carregarTexturaSolo('teste', cap, controlador.signal), { name:'AbortError' });
    assert.equal(liberadas, 3);
});

const { perfilPmu, secoesDaVia, montar } = new Function(
    recorte('function distanciaSegmento2(', 'function erroAnel(') +
    recorte('function perfilPmu(', 'function relevoViario(') + `
    function montar(linha, secoes) {
        const secoesVias=new Map([[linha,{secoes}]]),pontas=new Map(),faixas=[],passeios=[];
        ` + recorte('function montarFaixas(', 'const stoneAvenues=') + `
        montarFaixas(linha,false,true,false);
        return {faixas,passeios};
    }
    return {perfilPmu,secoesDaVia,montar};
    `)();

test('SQLink distingue os três pisos de pista e os cinco de calçada sem misturar seus códigos', () => {
    const eixo = [[0,10],[60,10]];
    for (const [pista, tipoVia] of [[1,0],[2,10],[5,11],[99,2]]) {
        for (const [calcada, tipoPasseio] of [[1,5],[2,7],[3,8],[4,9],[5,6]]) {
            const medir = perfilPmu([[eixo,false,8,false,pista],[eixo,true,1.5,false,calcada]]);
            const secoes = secoesDaVia(eixo,false,false,medir);
            const {faixas,passeios} = montar(eixo,secoes);
            assert.ok(faixas.length && passeios.length);
            for (const v of faixas.flat()) {
                assert.equal(v[5], tipoVia);
                assert.equal(Math.abs(v[3]), 4);
            }
            for (const v of passeios.flat()) {
                assert.equal(v[5], tipoPasseio);
                assert.ok([0,1.5].includes(v[3]));
            }
        }
    }
});

test('Trecho curto tem transições nos extremos do levantamento e ignora a via transversal', () => {
    const eixo = [[0,10],[60,10]], trecho = (a,b,t)=>[[[a,10],[b,10]],false,8,false,t];
    const medir = perfilPmu([trecho(0,13,1), trecho(13,16,2), trecho(16,60,5),
        [[[14,0],[14,30]],false,8,false,1]]);
    const secoes = secoesDaVia(eixo,false,false,medir);
    const {faixas} = montar(eixo,secoes);
    assert.equal(faixas.filter(tri => tri[0][5]===10).length,2);
    for (const tri of faixas) {
        const x=tri.map(p=>p[0]), meio=(Math.min(...x)+Math.max(...x))/2;
        const tipo=meio<13?0:meio<16?10:11;
        assert.ok(tri.every(v=>v[5]===tipo));
        if(tipo===10)assert.deepEqual([Math.min(...x), Math.max(...x)], [13,16]);
    }
    assert.ok(secoesDaVia(eixo,false,true,medir).every(p=>!p.pisoPista));
});
