const {test} = require('node:test');
const assert = require('node:assert/strict');
const {readFileSync} = require('node:fs');
const {join} = require('node:path');
const base = join(__dirname, '../../src/Pmvni.Imoveis/Visor');
const THREE = require(join(base, 'three.min.js'));
const cena = readFileSync(join(base, 'cena3d.html'), 'utf8');
function trecho(a,b){
    const i=cena.indexOf(a), j=cena.indexOf(b,i+1);
    assert.ok(i>=0 && j>i,a);
    return cena.slice(i,j);
}
const {adaptarEdificacoes,semLoteConfirmado,rotularVia,distanciaMunicipio,assinaturaContorno,lotesNoPonto,proximoLote,estadioDaCena,terrenoCobre} =
    new Function('THREE', trecho('function caixaAnel(', 'async function iniciar(') +
        'return {adaptarEdificacoes,semLoteConfirmado,rotularVia,distanciaMunicipio,assinaturaContorno,lotesNoPonto,proximoLote,estadioDaCena,terrenoCobre};')(THREE);
const anel = (x,z=20,l=10) => [[x,z],[x+l,z],[x+l,z+l],[x,z+l],[x,z]];
const modelo = (buildings) => ({ox:0,oy:500,buildings});

test('Terreno sobreposto alterna inscrições na ordem cadastral inversa e respeita pátios',()=>{
    const lotes=[{g:[anel(10).flat()]},{g:[anel(10).flat()]},{g:[anel(10).flat(),anel(12,22,4).flat()]}];
    const ids=lotesNoPonto(lotes,13,23);
    assert.deepEqual(ids,[1,0]);
    assert.equal(proximoLote(ids,[]),1);
    assert.equal(proximoLote(ids,[1]),0);
    assert.equal(proximoLote(ids,[0]),1);
    assert.equal(proximoLote([],[]),-1);
});

test('Atlas confere o contorno completo com a assinatura do gerador e identifica estimativas antigas',()=>{
    const dados=modelo([]), chave='100,4700,200,4800', original=anel(10), patio=anel(12,22,3);
    const medir=(aneis,registro,base=dados)=>adaptarEdificacoes(base,[{indice:3,aneis}],{[chave]:registro});
    const altura={altura:8.9,contorno:'a2dd0d6d969b80d0'};
    assert.equal(assinaturaContorno([original,patio],0,500),'dd62e589fa6177b7');
    assert.equal(medir([original],altura).linhas[0][1],8.9);
    assert.equal(medir([original.slice(0,-1).reverse()],altura).linhas[0][1],8.9);
    assert.equal(medir([original,patio],altura).linhas[0][1],null);
    const triangulo=[original.slice(0,3)];
    assert.equal(medir(triangulo,altura).linhas[0][1],null);
    const antiga=medir([original],8.9);
    assert.ok(antiga.estimativasLegadas.has(antiga.linhas[0][0]));
    assert.equal(medir(triangulo,8.9,modelo([[1,null,'Sem altura',[original]]])).linhas[0][1],null);
});

test('A malha especial do estádio exige a origem usada para medir o campo',()=>{
    const dados={ox:268305.43,oy:7755933.6,lotBuildings:[['01010270421001',9230,6274,[4455]]]};
    assert.deepEqual(estadioDaCena(dados)[3],[4455]);
    assert.equal(estadioDaCena({...dados,ox:dados.ox-5}),null);
    assert.equal(estadioDaCena({...dados,oy:dados.oy+10}),null);
});

test('Edificação exige terreno nos vértices, trechos e interior, preservando furos',()=>{
    const face=(x,z)=>x>=5&&z>=5&&x<75&&z<75&&!(x>=25&&x<35&&z>=25&&z<35);
    const cobre=aneis=>terrenoCobre(aneis,10,10,face);
    assert.ok(cobre([anel(10,10,8)]));
    assert.ok(!cobre([anel(0,0,10)]));
    assert.ok(!cobre([anel(10,28,40)]));
    assert.ok(!cobre([anel(10,10,40)]));
    assert.ok(cobre([anel(10,10,40),anel(20,20,20)]));
});

test('FID repetido em bloco desmembrado não transfere o lote nem a seleção para outro registro',()=>{
    const dados=modelo([[11,10,'Cadastro',[anel(20)]],[11,8,'Cadastro',[anel(40)]]]);
    const blocos=[{indice:9,lote:1,aneis:[anel(40)]},{indice:4,lote:5,aneis:[anel(20)]}];
    const original=structuredClone(blocos);
    const mapa=adaptarEdificacoes(dados,blocos,{});
    const [a,b]=mapa.linhas.map(row=>row[0]);
    assert.notEqual(a,b);
    assert.deepEqual(mapa.linhas.map(row=>row[1]),[8,10]);
    assert.deepEqual(mapa.porIndice.get(9),[a]);
    assert.deepEqual(mapa.porIndice.get(4),[b]);
    assert.deepEqual([...mapa.porLote.get(1)],[a]);
    assert.deepEqual([...mapa.porLote.get(5)],[b]);
    assert.equal(mapa.indicePorModelo.get(a),9);
    assert.equal(mapa.indicePorModelo.get(b),4);
    assert.deepEqual(blocos,original);
});

test('Vínculo atual prevalece sobre as duas direções da divergência com o modelo histórico',()=>{
    const dados=modelo([[2,10,'Cadastro',[anel(10)]],[3,8,'Cadastro',[anel(40)]]]);
    const blocos=[{indice:1,lote:0,aneis:[anel(10)]},{indice:5,aneis:[anel(40)]}];
    const mapa=adaptarEdificacoes(dados,blocos,{});
    const antigos=new Set([2]);
    assert.equal(semLoteConfirmado(2,mapa,antigos),false);
    assert.equal(semLoteConfirmado(3,mapa,antigos),true);
    assert.equal(mapa.lotePorModelo.has(3),false);
    assert.equal(semLoteConfirmado(2,adaptarEdificacoes(dados,null,{}),antigos),true);
});

test('Anéis abertos aceitam altura compatível, mas mudança do pátio ou recarga sem modelo não',()=>{
    const dados=modelo([[6,7,'Cadastro',[anel(10),anel(12,22,3)]]]);
    const b={indice:0,aneis:[anel(10).slice(0,-1),anel(12,22,3)]};
    assert.equal(adaptarEdificacoes(dados,[b],{}).linhas[0][1],7);
    assert.equal(adaptarEdificacoes(modelo([]),[b],{}).linhas[0][1],null);
    b.aneis[1]=anel(16,26,3);
    assert.equal(adaptarEdificacoes(dados,[b],{}).linhas[0][1],null);
    b.aneis.pop();
    assert.equal(adaptarEdificacoes(dados,[b],{}).linhas[0][1],null);
});

test('Rótulos de via usam distância real, não a quantidade de vértices ou a ponta do trecho',()=>{
    const coletar=linha=>{
        const a=[];
        rotularVia('Rua A',linha,(...args)=>a.push(args));
        return a;
    };
    assert.deepEqual(coletar([[0,1],[10,1],[10,1],[50,1]]),[['Rua A',25,1,false,5,0]]);
    assert.deepEqual(coletar([[0,0],[0,0]]),[]);
    const longa=coletar([[0,0],[0,190]]);
    assert.deepEqual(longa.map(a=>a[2]),[47.5,142.5]);
    assert.ok(longa.every(a=>a[5]===5));
});

test('Contorno aberto fecha no terreno, mantém a cota da plataforma e não atravessa falhas no relevo',()=>{
    const projetar=new Function('terrainFace','alturaDaSecao','corredoresBR','gridAxis','dx','dy','nx','ny',
        trecho(' function outline(lot,',' for(const lot of lotes)outline(')+'return outline;');
    const faixa=new Map([[0,true]]);
    const outline=projetar((x,z)=>z>9?null:()=>100,()=>120,faixa,()=>0,10,10,4,4);
    const aberto=[],fechado=[];
    outline({g:[[6,6,8,6,8,8,6,8]]},aberto,.5);
    outline({g:[[6,6,8,6,8,8,6,8,6,6]]},fechado,.5);
    assert.equal(aberto.length,4*6);
    assert.ok(aberto.every((v,i)=>i%3!==1||v===120.5));
    assert.deepEqual(aberto.slice(6),fechado.slice(0,-6));
    const fora=[];
    outline({g:[[6,10,8,10,8,11,6,11]]},fora,.5);
    assert.deepEqual(fora,[]);
    const cortado=[];
    outline({g:[[-20,6,8,6,8,8,-20,8]]},cortado,.5);
    assert.equal(cortado.length,3*6);
    assert.equal(Math.min(...cortado.filter((_,i)=>i%3===0)),5);
});

test('Vista geral inclui o extremo sul e respeita a largura útil com ficha lateral',()=>{
    const dados=JSON.parse(readFileSync(join(base,'municipio3d.json'),'utf8'));
    const {nx,ny,dx,dy}=dados;
    const alt=Buffer.from(dados.terrain,'base64');
    const cotas=new Uint16Array(alt.buffer,alt.byteOffset,alt.length/2);
    const direcao=new THREE.Vector3(.45,.72,.68).normalize(), alvo=new THREE.Vector3(nx*dx/2,900,ny*dy/2);
    for(const [w,h,painel] of [[1140,740,0],[610,540,300]]){
        const cam=new THREE.PerspectiveCamera(42,w/h,1,100000);
        cam.setViewOffset(w,h,painel/2,0,w,h);
        const d=distanciaMunicipio(dados,cotas,alvo.y,direcao,cam.fov,(w-painel)/h);
        cam.position.copy(alvo).addScaledVector(direcao,d);
        cam.lookAt(alvo);cam.updateMatrixWorld();
        const p=new THREE.Vector3();
        for(let k=0;k<cotas.length;k++)if(cotas[k]){
            p.set((k%nx+.5)*dx,cotas[k],(Math.floor(k/nx)+.5)*dy).project(cam);
            assert.ok(p.x>=-1 && p.x<=1-2*painel/w && Math.abs(p.y)<=1 && Math.abs(p.z)<=1);
        }
    }
});

test('Índice espacial conserva a identidade de seleção e respeita a camada nas duas escalas',()=>{
    const montar=new Function('THREE','scene','cam','orbit','camadaDaMalha','camadas',
        trecho(' const tiledMeshes=new Map()', ' const opcoesCena=')+
        'return {tiledMeshes,originais,updateTiles};');
    const scene=new THREE.Scene(),cam=new THREE.PerspectiveCamera(),orbit={target:new THREE.Vector3()};
    const geom=new THREE.BufferGeometry(),pontos=new Float32Array(75000*3);
    // A última face compartilha o buffer municipal, mas fica sozinha no segundo setor.
    pontos.set([700,0,0,705,0,0,700,0,5],pontos.length-9);
    geom.setAttribute('position',new THREE.BufferAttribute(pontos,3));
    const obj=new THREE.Mesh(geom,new THREE.MeshBasicMaterial({side:THREE.DoubleSide}));
    scene.add(obj);
    const camadas={edificacoes:true};
    const {tiledMeshes,originais,updateTiles}=montar(THREE,scene,cam,orbit,new Map([[obj,'edificacoes']]),camadas);
    const tiles=tiledMeshes.get(obj);
    assert.equal(tiles.children.length,2);
    const ray=new THREE.Raycaster(new THREE.Vector3(701,10,1),new THREE.Vector3(0,-1,0));
    const hit=ray.intersectObjects(tiles.children)[0];
    assert.equal(originais.get(hit.object),obj);
    assert.equal(hit.face.a,74997);
    for(const d of [150,10000]){
        cam.position.set(0,d,0);
        for(const ativa of [false,true]){
            camadas.edificacoes=ativa;
            updateTiles();
            assert.equal(tiles.visible,ativa&&d<3500);
            assert.equal(obj.visible,ativa&&d>=3500);
        }
    }
});
