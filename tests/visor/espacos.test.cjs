const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const visor = path.join(__dirname,'../../src/Pmvni.Imoveis/Visor');
require(path.join(visor,'espacos.js'));
const {espacos,pontos}=require(path.join(visor,'lugares.json'));
const {faixa,plataformaSede,ajustarSecoes}=EspacosVNI;
const {pisos,corredores}=espacos;
const dist=(a,b)=>Math.hypot(a[0]-b[0],a[1]-b[1]);
const comprimento=l=>l.slice(1).reduce((a,p,i)=>a+dist(l[i],p),0);

test('o perfil da Lorenzo acompanha o bolsão sem tracejado e preserva a alça',()=>{
 const perfil=[4630,4642,4654,4700,4725,4737,4749].map(z=>({
  x:8667.87+(4728.7-z)*10.8/79.2,z,meio:5.5,passeio:2
 }));
 perfil.push({x:8860,z:4356,meio:4,passeio:1.5});
 const antes=perfil.map(p=>p.x);
 ajustarSecoes('Rua Lorenzo Zandonadi',perfil);
 const [n,transicao,cheia,bolsao,sul,saida,fim,alca]=perfil;
 assert.ok(perfil.slice(0,-1).every(p=>p.semTracejado));
 assert.equal(alca.semTracejado,undefined);
 assert.equal(alca.x,8860);
 assert.equal(n.x,antes[0]);
 assert.equal(fim.x,antes[6]);
 assert.ok(Math.abs(transicao.x-antes[1]-(cheia.x-antes[2])/2)<1e-6);
 assert.ok(Math.abs(saida.x-antes[5]-(sul.x-antes[4])/2)<1e-6);
 assert.ok(Math.abs(bolsao.x-bolsao.meio-8667.5)<.15);
 assert.ok(Math.abs(bolsao.x+bolsao.meio-8678)<.15);
});

test('a Dom João Batista acompanha as duas bocas de travessia e retoma a largura do cadastro',()=>{
 const secoes=[-32,-7.76,9.47,21,32].map(dx=>({
  x:8674.57+dx,z:4677.9+.136*dx,meio:3,passeio:1.5
 }));
 const originais=secoes.map(p=>({...p}));
 ajustarSecoes('Rua Dom João Batista',secoes);
 const [inicio,oeste,leste,saida,fim]=secoes;
 assert.deepEqual(inicio,originais[0]);
 assert.deepEqual(fim,originais[4]);
 for(const [p,a,b] of [[oeste,4672.65,4679.49],[leste,4674.77,4685.08]]){
  assert.ok(p.z-p.meio<=a && p.z+p.meio>=b);
  assert.equal(p.plataforma,p.meio+p.passeio);
  assert.equal(p.semTracejado,undefined);
 }
 assert.ok(saida.meio>3 && saida.meio<leste.meio);
});

test('a plataforma da Prefeitura amortece a encosta, mantém a cota da pista e preserva o relevo distante',()=>{
 const plat=plataformaSede((x,z)=>729+(z-5346)*.45);
 assert.ok(Math.abs(plat(9160,5346,739)-729)<.05);
 const testada=[[9144.59,5336.9],[9149.43,5347.8],[9154.27,5358.7]];
 const [a,b,c]=testada.map(([x,z],i)=>plat(x,z,745-i*6));
 assert.ok(Math.abs(a+c-2*b)<.001);
 assert.ok(Math.abs(c-a)<.47);
 assert.equal(plat(9210,5390,737),737);
 const secoes=[{x:9155,z:5345,meio:4,passeio:2},{x:8310,z:4810,meio:4,passeio:0}];
 ajustarSecoes('Avenida Evandi Américo Comarela',secoes);
 assert.deepEqual(secoes.map(p=>p.passeio),[2,0]);
 assert.ok(secoes.every(p=>p.plataforma>0));
});

test('extremos do eixo da Domingos e interrupções do percurso ciclável se preservam em 2D e 3D',()=>{
 const d=corredores.domingos;
 assert.deepEqual([d.pista[0],d.pista.at(-1)],d.extremos);
 assert.ok(comprimento(d.pista)>1320 && comprimento(d.pista)<1340);
 const linhas=[...espacos.ciclovia,...d.ciclovia];
 assert.equal(pontos.find(p=>p.id==='ciclovia-domingos').linhas.length,linhas.length);
 for(const l of linhas){
  const t=faixa(l,2.18);
  assert.equal(t.length,(l.length-1)*6);
  assert.ok(t.flat().every(Number.isFinite));
  assert.ok(Math.abs(dist(t[0],t[1])-2.18)<1e-8);
 }
 assert.ok(comprimento(corredores.lorenzo.ciclofaixa[0])>590);
});

function contem([x,y],anel){
 let dentro=false;
 for(let i=0,j=anel.length-1;i<anel.length;j=i++){
  const [a,b]=anel[j],[c,d]=anel[i];
  if((b>y)!==(d>y)&&x<(c-a)*(y-b)/(d-b)+a)dentro=!dentro;
 }
 return dentro;
}
function inclui(p,polys){
 return polys.some(([a,...furos])=>contem(p,a)&&!furos.some(f=>contem(p,f)));
}
test('pintura dos bolsões fica dentro do piso e fora dos passeios e jardins',()=>{
 assert.ok(pisos.vagas.length>500 && pisos.guias.length>120);
 for(const [a,b] of pisos.vagas){
  for(const t of [0,.5,1]){
   const p=a.map((v,i)=>v+(b[i]-v)*t);
   assert.ok(inclui(p,pisos.estacionamentos),String(p));
   assert.ok(!inclui(p,pisos.passeios)&&!inclui(p,pisos.jardins));
  }
 }
 for(const p of pisos.postes)assert.ok(!inclui(p,pisos.passeios));
});

test('antialiasing combina MSAA com resolução extra limitada e preserva a resolução de telas densas',()=>{
 const cena=fs.readFileSync(path.join(visor,'cena3d.html'),'utf8');
 const f=new Function(cena.slice(cena.indexOf('function escalaRender'),cena.indexOf('document.body.prepend(renderer.domElement)'))+';return escalaRender')();
 assert.match(cena,/WebGLRenderer\(\{antialias:true/);
 assert.ok(f(1440,900,1)>1.7);
 assert.equal(f(3840,2160,1),1);
 assert.equal(f(1920,1080,2),2);
});
