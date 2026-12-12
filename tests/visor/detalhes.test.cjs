'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const {join} = require('node:path');
const pasta = join(__dirname,'../../src/Pmvni.Imoveis/Visor');
const THREE = require(join(pasta,'three.min.js'));
require(join(pasta,'detalhes.js'));
require(join(pasta,'marcos.js'));
const dados = require(join(pasta,'municipio3d.json'));
const linhas = dados.buildings.filter(([id])=>[2043,3295,3809,5886,7627,7632].includes(id));
const modelos = MarcosVNI.preparar(dados,linhas,()=>0,THREE,undefined,true);

// Interceptar a primeira face em direção à fachada, nas coordenadas [x,z,h]
// do cadastro. Testar a presença de uma peça por nome não detecta oclusão.
function visivel(m,a,b,u,h) {
    const dx=b[0]-a[0], dz=b[1]-a[1], l=Math.hypot(dx,dz);
    const n=new THREE.Vector3(-dz/l,dx/l,0);
    const raio=new THREE.Ray(new THREE.Vector3(a[0]+u*dx/l,a[1]+u*dz/l,h).addScaledVector(n,-1),n);
    const p=new THREE.Vector3(), q=new THREE.Vector3(), r=new THREE.Vector3(), hit=new THREE.Vector3();
    let dist=Infinity, primeiro;
    for (const {nome,color,tri:t} of m.parts){
        for (let i=0;i<t.length;i+=9){
            if (!raio.intersectTriangle(p.fromArray(t,i),q.fromArray(t,i+3),r.fromArray(t,i+6),false,hit)) continue;
            const d=hit.distanceTo(raio.origin);
            if (d<dist){
                dist=d;
                primeiro=nome||color;
            }
        }
    }
    return primeiro;
}

test('primeiro plano da fachada tem esquadrias, folhas, vidros e arremates',()=>{
    for(const [id,a,b,u,h,tipo] of [
        [3295,0,1,10.13,1.56,'folha de vidro'],
        [3295,0,1,7.39,1.03,'vidro da vitrine'],
        [3295,0,1,7.39,5.31,'vidro das galerias'],
        [3809,1,0,5.13,1.91,'folha de vidro'],
        [3809,17,16,1.24,1.72,'vidro'],
        [2043,26,27,2.82,5.78,'vitral lateral'],
        [2043,12,13,3.09,5.78,'vitral lateral'],
        [5886,0,1,15.14,12.31,'passadeira metálica'],
        [7627,3,4,2.94,1.92,'folha de vidro'],
        [7632,5,6,1.83,.43,'base do ginásio']
    ]){
        const m=modelos[id];
        assert.equal(visivel(m,m.anel[a],m.anel[b],u,h),'detalhe · '+tipo,'fachada '+id+' '+a+'→'+b);
    }
    assert.equal(visivel(modelos[2043],[9256.937,5357.76],[9255.002,5354.374],2,6.7),'detalhe · vitral central');
});

test('as soleiras da sede acompanham o desnível local e a torre sobe com a nave',()=>{
    const terreno=(x,z)=>-.19*x+.08*z;
    const out=MarcosVNI.preparar(dados,linhas,terreno,THREE,undefined,true);
    const porta=out[3295].parts.find(p=>p.nome==='detalhe · soleira');
    const base=out[3295].parts.find(p=>p.base);
    const nivel=terreno(...base.tri)-base.tri[2]+.07;
    for(let i=0;i<porta.tri.length;i+=3){
        const [x,z,h]=porta.tri.slice(i,i+3);
        assert.ok(Math.abs(nivel+h-terreno(x,z))<.26,'soleira acima do piso');
    }
    const h=m=>m.parts.find(p=>p.nome==='detalhe · friso do campanário').tri[2];
    const painel=m=>m.parts.find(p=>p.color==='#889695').tri[2];
    assert.ok(Math.abs(h(out[2043])-h(modelos[2043])-painel(out[2043])+painel(modelos[2043]))<1e-6);
});

test('a união dos vértices finais no cadastro do Hospital preserva os detalhes',()=>{
    const original=modelos[3809].anel.slice(0,-2).reverse();
    original[original.length-1]=[8894.57,4389.4];
    const out=MarcosVNI.preparar(dados,[[123,8,'Cadastro',[original]]],()=>0,THREE,undefined,true);
    assert.equal(out[123].fidOriginal,3809);
    assert.equal(visivel(out[123],original.at(-2),original.at(-1),5.13,1.91),'detalhe · folha de vidro');
    assert.equal(DetalhesVNI.compor({r:[]},3809),false);
    assert.equal(DetalhesVNI.compor({r:original},-1),false);
});
