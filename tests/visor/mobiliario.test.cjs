const { test } = require('node:test');
const assert = require('node:assert/strict');
const vm = require('node:vm');
const { readFileSync } = require('node:fs');
const { join } = require('node:path');
const pasta = join(__dirname, '../../src/Pmvni.Imoveis/Visor');
const THREE = require(join(pasta, 'three.min.js'));
const script = readFileSync(join(pasta, 'mobiliario.js'), 'utf8');
const origem = {x:8700, z:4500};
const sinal = (codigo, x = 0) => ({tipo:'placa', codigo, x:origem.x+x, z:origem.z});
const parada = (abrigo) => ({...origem, tipo:'onibus', abrigo});

function montar(pontos, terreno = () => true, ocupado) {
    const textos = [];
    const ctx = new Proxy({fillText:t=>textos.push(t)}, {get:(o,k)=>o[k]||(()=>{})});
    const sandbox = {document:{createElement:()=>({getContext:()=>ctx})}};
    vm.runInNewContext(script,sandbox);
    const scene = new THREE.Scene();
    const vias = [[false,'Teste',[[8650,4496],[8750,4496]]]];
    const atualizar = sandbox.MobiliarioVNI.criar({
        THREE, scene, pontos, vias, alturaDaSecao:(x,z)=>700+(x-origem.x)*.1,
        terrainFace:terreno, ocupado, materiaisUrbanos:{obter:()=>new THREE.MeshBasicMaterial()}
    });
    const alvo = new THREE.Vector3(origem.x,702,origem.z);
    const cam = new THREE.PerspectiveCamera(45,1,.5,5000);
    const grupo = nome=>scene.children.find(o=>o.name==='SQLink · '+nome);
    function quadro(d, visivel=true) {
        cam.position.copy(alvo).add(new THREE.Vector3(0,0,d));
        cam.lookAt(alvo);
        atualizar(cam,alvo,visivel);
    }
    quadro(20);
    return { atualizar, scene, grupo, quadro, textos };
}

test('Conflitos na pista, ciclovia, faixa e bolsão ficam fora da cena sem mover o cadastro', ()=>{
    const sandbox={};
    vm.runInNewContext(script,sandbox);
    const face={pista:true,x0:0,x1:15,z0:0,z1:15,pol:[[0,0,0],[15,0,0],[0,0,15]]};
    const quad=(x,z,w)=>[[x,z],[x+w,z],[x+w,z+w],[x,z+w]];
    const grade=new Map([[0,[face]],[1,[{...face,pista:false}]]]);
    const ocupado=sandbox.MobiliarioVNI.ocupacao(grade,{
      pisos:{ilhas:[[quad(1,1,4),quad(2,2,1)]],passeios:[[quad(6,1,2)]],estacionamentos:[[quad(25,1,2)]]},
      corredores:{a:{ciclofaixa:[[[19,2],[19,12]]],travessias:[[20,5,29,5]]}}
    });
    assert.ok(ocupado(5.5,4)&&!ocupado(13,12));
    assert.ok(!ocupado(1.5,1.5)&&ocupado(2.5,2.5));
    assert.ok(!ocupado(7,2)&&ocupado(7,2,true));
    assert.ok(ocupado(18.5,3)&&ocupado(25,5)&&ocupado(26,2));
    assert.ok(!ocupado(17,3)&&!ocupado(26,7));
    const pontos=[sinal('R-1'),sinal('R-19b',3)], original=structuredClone(pontos);
    const {atualizar}=montar(pontos,undefined,(x,z)=>x===origem.x&&z===origem.z);
    assert.deepEqual(pontos,original);
    assert.equal(atualizar.resumo.conflitos,1);
    assert.equal(atualizar.resumo.placas,1);
});

test('Sinais coincidentes usam uma haste. Descartar horizontais, tipo 6 e coordenadas inválidas', ()=>{
    const {grupo,textos,atualizar} = montar([sinal('R-1'),sinal('R-1'),sinal('R-19b'),sinal('H-23'),
        {...sinal('R-6a'),tipo_sinal:6},{...sinal('A-18'),tipo_sinal:1},sinal('R-34',NaN)]);
    assert.equal(grupo('postes').count,1);
    assert.equal(grupo('placas').count,2);
    assert.deepEqual(textos,['PARE','40','km/h']);
    const m = new THREE.Matrix4();
    grupo('postes').getMatrixAt(0,m);
    assert.equal(m.elements[12],origem.x);
    assert.equal(m.elements[14],origem.z);
    assert.ok(Math.abs(m.elements[13]-m.elements[5]/2-700)<.001);
    grupo('placas').getMatrixAt(0,m);
    const h = m.elements[13];
    grupo('placas').getMatrixAt(1,m);
    assert.ok(m.elements[13]-h>.8);
    const atlas = grupo('placas').material.uniforms.atlas.value;
    let liberado = false;
    atlas.addEventListener('dispose',()=>liberado=true);
    atualizar.liberar();
    assert.equal(liberado,true);
});

test('Abrigo exige cadastro explícito e quatro apoios com terreno, placa depende do S-14', ()=>{
    const { grupo, atualizar } = montar([sinal('S-14'), parada(true)]);
    assert.equal(atualizar.resumo.abrigos,1);
    assert.equal(grupo('abrigos').count,1);
    assert.equal(grupo('placas').count,1);
    assert.equal(grupo('bancos').count,3);
    assert.equal(montar([parada(true)]).grupo('placas'),undefined);
    for (const valor of [undefined,false,'Nao','true']) assert.equal(montar([parada(valor)]).grupo('abrigos'),undefined);
    const semCota=montar([parada(true)],(x)=>x<=origem.x).atualizar.resumo;
    assert.equal(semCota.abrigos,0);
    assert.equal(semCota.semCota,1);
    assert.equal(montar([sinal('R-1',1000)]).atualizar.resumo.semEixo,1);
});

test('O nível de detalhe, a camada e o frustum limitam as instâncias sem reenviar matrizes iguais', ()=>{
    const { grupo, scene, quadro } = montar([sinal('S-14'),parada(true),sinal('R-1',40)]);
    assert.equal(grupo('placas').count,1);
    const matriz = grupo('placas').instanceMatrix;
    const celula = grupo('placas').geometry.getAttribute('celula');
    assert.deepEqual(matriz.updateRanges,[{start:0,count:16}]);
    assert.deepEqual(celula.updateRanges,[{start:0,count:2}]);
    const versao = grupo('placas').instanceMatrix.version;
    quadro(20);
    assert.equal(grupo('placas').instanceMatrix.version,versao);
    quadro(250);
    assert.equal(grupo('bancos').visible,false);
    assert.equal(grupo('placas').count,2);
    assert.deepEqual(matriz.updateRanges,[{start:0,count:32}]);
    assert.deepEqual(celula.updateRanges,[{start:0,count:4}]);
    quadro(505);
    assert.equal(grupo('placas').visible,false);
    assert.equal(grupo('abrigos').visible,true);
    quadro(20,false);
    assert.ok(scene.children.every(o=>!o.visible));
    quadro(20);
    assert.equal(grupo('bancos').visible,true);
    quadro(1500);
    assert.ok(scene.children.every(o=>!o.visible));
    assert.equal(scene.children.length,5);
});
