const { test } = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");

const base = join(__dirname, "../../src/Pmvni.Imoveis/Visor");
const THREE = require(join(base, "three.min.js"));
const cena = readFileSync(join(base, "cena3d.html"), "utf8");
function trecho(inicio, fim) {
    const a = cena.indexOf(inicio), b = cena.indexOf(fim, a + 1);
    assert.ok(a >= 0 && b > a, inicio);
    return cena.slice(a, b);
}

// Gera em memória as mesmas malhas da página, incluindo o recorte da água, sem WebGL.
const gerar = new Function("THREE", "data", "host", "trevos", "scene",
    trecho("function caixaAnel(", "async function iniciar(") +
    trecho(" const rede=redeDaCena(", " if(host)document.body") +
    trecho(" const {nx,ny,dx,dy}=data;", " const scene=new THREE.Scene()") +
    trecho(" const {vias,eixos,acessos}=rede;", " function geometry(vertices,idx)") +
    trecho(" function elevation(", " const roadGeometry=") +
    trecho(" for(const seg of segmentosBR)for(const tri of seg.leito)reservar(tri);", " // Instancing") +
    "return {elevation, alturaDaSecao, terrainFace, relevo, roadVertices, roadAttributes, scene};");

const eixo = [[36, 204], [372, 204]];
const rua = [false, "Rua de teste", eixo];
const br = [true, "BR-262", eixo];
const medido = { comprimento: 336, passo: 168, cotas: [118, 118, 118] };

function montar(roads, cota, dados = {}, levantamentos = []) {
    const alt = Uint16Array.from({ length: 17 * 17 }, (_, k) => cota(k % 17, Math.floor(k / 17)));
    const data = {
        nx: 17, ny: 17, dx: 24, dy: 24, ox: 268305.43, oy: 7755933.6,
        terrain: Buffer.from(alt.buffer).toString("base64"), roads, ...dados,
    };
    const antes = JSON.stringify(data);
    const malha = gerar(THREE, data, { levantamentos: () => levantamentos }, [], new THREE.Scene());
    assert.equal(JSON.stringify(data), antes, "a cena não deve reescrever os dados municipais");
    return malha;
}

function sobre(vertices, x, z) {
    const cotas = [];
    for (let k = 0; k < vertices.length; k += 9) {
        const [a,h,b, c,y,d, e,w,f] = vertices.slice(k, k+9);
        const det = (c-a)*(f-b)-(d-b)*(e-a);
        if (Math.abs(det) < 1e-8) continue;
        const u = ((x-a)*(f-b)-(z-b)*(e-a))/det;
        const v = ((c-a)*(z-b)-(d-b)*(x-a))/det;
        if (u >= -1e-8 && v >= -1e-8 && u+v <= 1+1e-8) cotas.push(h + u*(y-h) + v*(w-h));
    }
    return cotas;
}

test("Rua suaviza a crista longitudinal e o desnível entre as bordas, preservando o entorno", () => {
    const natural = (i, j) => 100 + 6*j + (i === 8 ? 18 : 0);
    const m = montar([rua], natural);
    assert.ok(m.elevation(204, 204) < natural(8, 8) - 2);
    assert.ok(Math.abs(m.elevation(204, 200) - m.elevation(204, 208)) < .5);
    assert.equal(m.elevation(204, 300), natural(8, 12));
    assert.ok(m.relevo.celulas.size < 17 * 17 / 2, "refinamento só no corredor");
    assert.equal(montar([], natural).relevo.celulas.size, 0);
});

test("Perfil medido da BR prevalece no cruzamento e se une ao terreno por uma faixa de transição", () => {
    const via = [false, "Transversal", [[204, 30], [204, 380]]];
    const m = montar([via, br], () => 100, { br262Perfil: medido });
    const centro = sobre(m.roadVertices, 203.13, 205.29);
    assert.equal(centro.length, 1);
    assert.ok(Math.abs(centro[0]-118.02) < 1e-5);
    for (const lado of [-1, 1]) {
        const h = [0, 6, 12, 18, 24, 30].map(d => m.alturaDaSecao(150, 204+lado*d));
        assert.ok(Math.abs(h[0]-117.9) < .001);
        assert.ok(h[2] > h[3] && h[3] > h[4] && h[4] >= h[5]);
        assert.equal(h[5], 100);
        assert.ok(h.every((y, i) => !i || Math.abs(y-h[i-1]) < 10));
    }
});

test("Água termina nas bordas da ponte e reaparece nas duas margens da BR e da via local", () => {
    const a = [190, 165], b = [220, 165], c = [220, 245], d = [190, 245];
    for (const via of [br, rua]) {
        const m = montar([via], () => 105, { water: [a,b,c, a,c,d], br262Perfil: medido });
        const agua = m.scene.children.find(obj => obj.material.color.getHex() === 0x83bfd4);
        const pontos = agua.geometry.getAttribute("position").array;
        assert.ok(pontos.length && pontos.every(Number.isFinite));
        for (const z of [200.13, 203.9, 207.69]) {
            assert.equal(sobre(pontos, 200.37, z).length, 0);
            assert.equal(sobre(m.roadVertices, 200.37, z).length, 1);
        }
        for (const z of [190.37, 220.13]) assert.ok(sobre(pontos, 200.37, z).length);
    }
});

test("Asfalto e passeios usam os mesmos planos refinados e não saltam sobre falhas do DEM", () => {
    const m = montar([rua], (i, j) => i === 12 && j === 8 ? 0 : 90 + (i+j)%4 * 4,
        {}, [[eixo, false, 8, false], [eixo, true, 1.5, false]]);
    assert.equal(m.terrainFace(296, 205), null);
    assert.equal(sobre(m.roadVertices, 296.12, 205.37).length, 0);
    for (const x of [56.8, 119.2, 172.2, 242.17, 335.62]) {
        for (const z of [199.15, 202.35, 207.2, 208.8]) {
            const piso = sobre(m.roadVertices, x, z);
            // Na diagonal comum, os dois triângulos precisam devolver a mesma cota.
            assert.ok(piso.length >= 1);
            assert.ok(piso.every(y => Math.abs(y - m.elevation(x, z) - .32) < .0001), [x, z].join(","));
        }
    }
});
