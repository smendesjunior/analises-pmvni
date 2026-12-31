const test = require("node:test");
const assert = require("node:assert/strict");
const { readFileSync } = require("node:fs");
const { join } = require("node:path");
const base = join(__dirname, "../../src/Pmvni.Imoveis/Visor");
const THREE = require(join(base, "three.min.js"));
const cena = readFileSync(join(base, "cena3d.html"), "utf8");
const trecho = cena.slice(cena.indexOf("function contorno3D("), cena.indexOf("const unassignedBuildingIds="));

function preparar(roofs = []) {
    return new Function("THREE", "roofs", trecho + "\nreturn { contorno3D, mapearCobertura, coberturaUV };")(THREE, roofs);
}

test("Contorno aberto conserva o último vértice e ignora duplicação consecutiva", () => {
    const { contorno3D } = preparar();
    const aberto = [[0,0], [2,0], [2,0], [2,3], [0,3]];
    assert.deepEqual(contorno3D(aberto), contorno3D([...aberto, [0,0]]));
    assert.equal(THREE.ShapeUtils.area(contorno3D(aberto)), 6);
    assert.equal(contorno3D([[0,0],[0,0],[1,1]]).length, 0);
    assert.equal(contorno3D([[1,1],[2,3],[4,NaN]]).length, 0);
});

test("Coordenadas da textura dependem da geometria, não da posição do prédio", () => {
    function uv(dx, dz) {
        const cantos = [[0,0],[8,0],[8,3],[0,3]].map(([x,z])=>[x+dx,z+dz]);
        const malha = preparar([0,1,2,2,3,0].flatMap(i=>[cantos[i][0], 200, cantos[i][1]]));
        malha.mapearCobertura(malha.contorno3D(cantos), 0);
        assert.equal(malha.coberturaUV.length, 12);
        assert.ok(malha.coberturaUV.every(Number.isFinite));
        return malha.coberturaUV;
    }
    assert.deepEqual(uv(0,0), uv(7200,9500));
});

test("Recorte de alturas só contém chaves espaciais e estimativas válidas", () => {
    const alturas = JSON.parse(readFileSync(join(base,"alturas.json"),"utf8"));
    assert.ok(Object.keys(alturas).length);
    for (const [chave, registro] of Object.entries(alturas)) {
        const h = typeof registro === "number" ? registro : registro.altura;
        if (typeof registro !== "number") assert.match(registro.contorno, /^[0-9a-f]{16}$/);
        const [x,y,X,Y] = chave.split(",").map(Number);
        assert.ok(x < X && y < Y && Number.isFinite(h) && h >= 2.5 && h <= 100);
    }
});
