'use strict';
const test=require('node:test');
const assert=require('node:assert/strict');
const path=require('node:path');
const base=path.join(__dirname,'../../src/Pmvni.Imoveis/Visor');
const THREE=require(path.join(base,'three.min.js'));
require(path.join(base,'detalhes.js'));
require(path.join(base,'marcos.js'));
const data=require(path.join(base,'municipio3d.json'));
const terreno=(x,z)=>730+.03*x-.02*z;
const grade=(x,z,k)=>[x,z,x+z][k]/6;
const modelos=MarcosVNI.preparar(data,data.buildings,terreno,THREE,grade,true);
test('o visor omite todos os estudos sem foto de fachada ou sem projeção cadastrada',()=>{
 const reais=MarcosVNI.preparar(data,data.buildings,terreno,THREE,grade);
 assert.equal(Object.keys(reais).length,41);
 for(const id of [3295,2043,3331,7627,2116,3403,3404,3407,3408,5564])assert.ok(reais[id]);
 for(const id of [2226,2228,2236,206,2166,2169,2412,3097,3809,5886,7621,1003572])assert.equal(reais[id],undefined);
 for(const id in reais)assert.ok(reais[id].nota);
});
const area=r=>Math.abs(r.reduce((a,p,i)=>a+p[0]*r[(i+1)%r.length][1]-p[1]*r[(i+1)%r.length][0],0))/2;
const atuais={
 206:[[8677.1,4880.7],[8673.3,4887.5],[8671.8,4887.1],[8660.7,4905.3],[8651.8,4900.1],[8653.3,4897.9],[8652.3,4897.2],[8663.7,4879.2]],
 2228:[[8664.5,4694.8],[8651.6,4693.2],[8653.4,4679.6],[8666.3,4681.2]],
 3097:[[9198.2,5434.2],[9184.9,5441.1],[9175.7,5423.3],[9189,5416.4]],
 2883:data.buildings.find(r=>r[0]===2883)[3][0],
 4346:[[9310.1,6030.2],[9325.8,6032.9],[9324.5,6040.8],[9308.7,6038]],
 5441:[[6695,5429.3],[6676.6,5437.4],[6668.9,5420.7],[6687.4,5412.4]],
 6809:[[3013.7,6292.5],[3011.7,6323.5],[2990.7,6322.1],[2992.8,6291.2]],
 1190:[[14401.5,14921.2],[14418.1,14916.2],[14423.8,14935.2],[14407.1,14940.1]],
 7621:[[9334.2,7466.3],[9327.1,7447],[9342.6,7441.4],[9349.9,7461],[9334.3,7466.6]]
};
function dentro(x,z,r){
 let interior=false;
 for(let i=0;i<r.length-1;i++){
  const [u,v]=r[i],[a,b]=r[i+1],dx=a-u,dz=b-v;
  if((v>z)!==(b>z)&&x<u+(z-v)*dx/dz)interior=!interior;
  const t=Math.max(0,Math.min(1,((x-u)*dx+(z-v)*dz)/(dx*dx+dz*dz||1)));
  if((u+t*dx-x)**2+(v+t*dz-z)**2<1e-9)return true;
 }
 return interior;
}
function validarModelo(modelo){
 const {fidOriginal,anel,parts}=modelo;
 assert.deepEqual(anel[0],anel.at(-1));
 assert.ok(Number.isFinite(modelo.altura)&&modelo.altura>0);
 let planta=0;
 for(const {tri:t,nome,color,externa,base} of parts){
  assert.match(color,/^#[0-9a-f]{6}$/i);
  assert.ok(t.length>0&&t.length%9===0&&t.every(Number.isFinite),nome);
  for(let i=0;i<t.length;i+=9){
   const [x,z,h,u,v,w,a,b,c]=t.slice(i,i+9);
   const ab=[u-x,v-z,w-h],ac=[a-x,b-z,c-h];
   const [i1,j,k]=ab,[l,m,n]=ac;
   assert.ok((i1*m-j*l)**2+(j*n-k*m)**2+(k*l-i1*n)**2>1e-16,'triângulo degenerado '+fidOriginal+' '+nome);
   if(externa)continue;
   if(base)planta+=Math.abs(i1*m-j*l)/2;
   for(const [X,Z] of [[x,z],[u,v],[a,b],[(x+u+a)/3,(z+v+b)/3]]){
    assert.ok(dentro(X,Z,anel),fidOriginal+' · '+nome+' fora do QGIS em '+[X,Z]);
   }
  }
 }
 assert.ok(Math.abs(planta-area(anel))<.005,'área da base divergente em '+fidOriginal);
}

test('todos os marcos cadastrais cabem na projeção, incluindo as reentrâncias',()=>{
 assert.equal(Object.keys(modelos).length,87);
 for(const id of Object.keys(data.landmarks))assert.equal(modelos[id]?.fidOriginal,+id);
 for(const m of Object.values(modelos))if(m.fidOriginal<1e6)validarModelo(m);
 const tamanho=m=>m.parts.reduce((s,p)=>s+p.tri.length,0);
 assert.equal(tamanho(modelos[1003574]),tamanho(data.landmarks[1003574]),'Alpes multiparte preservado');
 for(const marco of Object.values(modelos)){
  const telhas=marco.parts.filter(p=>p.cobertura);
  assert.ok(telhas.length>0&&telhas.every(p=>p.color==='#ffffff'),'cobertura branca '+marco.fidOriginal);
  assert.ok(marco.parts.some(p=>!p.cobertura&&p.color!=='#ffffff'),'fachada independente '+marco.fidOriginal);
 }
});
test('a camada corrente governa a forma, mesmo com índice, orientação, altura e contorno revisados',()=>{
 const linhas=Object.entries(atuais).map(([id,r])=>[-Number(id)-1,null,'Sem altura',[[...r].reverse()]]);
 const antes=structuredClone(linhas);
 const out=MarcosVNI.preparar(data,linhas,terreno,THREE,grade,true);
 assert.deepEqual(linhas,antes);
 assert.equal(Object.keys(out).length,linhas.length);
 for(const [fid,,,aneis] of linhas){
  const m=out[fid];
  assert.equal(m.fidOriginal,-1-fid);
  assert.deepEqual(m.anel.slice(0,-1),aneis[0].slice(0,m.anel.length-1));
  validarModelo(m);
 }
});
test('sem planta, com pátio novo, FID reciclado ou com duas feições candidatas não há substituição',()=>{
 const a=atuais[4346],b=atuais[5441];
 for(const linhas of [[],[[4346,7,'Cadastro',[a,b]]],[[4346,7,'Cadastro',[a.map(([x,z])=>[x+12,z])]]],[[8,7,'Cadastro',[a]],[9,7,'Cadastro',[a]]]]){
  assert.equal(Object.keys(MarcosVNI.preparar(data,linhas,terreno,THREE,undefined,true)).length,0);
 }
});
test('o adro e o gramado seguem os triângulos do DEM inclusive nas quebras de declividade',()=>{
 const ax=(x,z,k)=>[x,z,x+z][k]/6;
 const topo=(x,z)=>700+2*Math.abs(ax(x,z,2)-2433)+Math.abs(ax(x,z,0)-1523);
 const linhas=data.buildings.filter(([fid])=>fid===2043||fid===3295);
 const out=MarcosVNI.preparar(data,linhas,topo,THREE,ax);
 for(const id of [2043,3295]){
  const p=out[id].parts.find(x=>x.nome===(id===2043?'adro de blocos':'gramado posterior'));
  const t=p.tri;
  const base=topo(t[0],t[1])-t[2];
  for(let i=0;i<t.length;i+=9){
   const x=(t[i]+t[i+3]+t[i+6])/3,z=(t[i+1]+t[i+4]+t[i+7])/3;
   const h=(t[i+2]+t[i+5]+t[i+8])/3;
   assert.ok(Math.abs(h+base-topo(x,z))<1e-6);
  }
 }
});
test('programas independentes por conjunto, sem confundir inferência com levantamento',()=>{
 assert.ok(!modelos[3295].parts.some(p=>['estacionamento frontal','vagas frontais'].includes(p.nome)));
 assert.match(modelos[5886].nota,/reconstrução em 2026/);
 assert.match(modelos[7621].nota,/anterior à construção/);
 assert.equal(modelos[7621].confianca.posicao,'baixa');
 assert.ok(modelos[2883].parts.some(p=>p.nome==='folhas da porta'));
 assert.ok(modelos[3407].parts.some(p=>p.nome==='círculos da quadra'));
 assert.ok(modelos[6809].parts.some(p=>p.nome==='detalhe da cobertura'&&p.tri.length>5000));
 for(const fid of [2043,3295,3809,5886,7627,7632]){
  assert.ok(modelos[fid].parts.some(p=>p.nome?.startsWith('detalhe · ')),String(fid));
  assert.match(modelos[fid].nota,/estimativas/);
 }
});
test('estudos inativos de Vila Betânia e das marginais da BR respeitam as suas projeções',()=>{
 for(const [id,nome] of [[206,'Bel Pan'],[2228,'Codesso'],[2236,'Pagotto'],[3097,'Caixa'],[1812,'Hotel Canal'],[2412,'Teresinha']]){
  const m=modelos[id];
  assert.ok(m.nome.includes(nome));
  assert.match(m.nota,/estimad/);
  assert.ok(m.parts.some(p=>p.nome==='detalhe · portas de entrada'),nome);
 }
 assert.ok(modelos[2412].parts.some(p=>p.nome==='cruz em relevo'&&p.cobertura));
 assert.ok(modelos[2228].parts.some(p=>p.nome==='exaustor'));
 assert.ok(modelos[2166].parts.some(p=>p.nome==='detalhe · guarda-corpo'));
});
test('as vitrines do Esmig ficam à frente da alvenaria',()=>{
 const m=modelos[2209];
 function afastamento(color){
  const t=m.parts.find(p=>p.color===color).tri;
  let minimo=Infinity;
  for(let i=0;i<t.length;i+=3){
   const ponto=new THREE.Vector2(t[i],t[i+1]);
   for(let j=1;j<m.anel.length;j++){
    const a=new THREE.Vector2(...m.anel[j-1]),v=new THREE.Vector2(...m.anel[j]).sub(a);
    const u=Math.max(0,Math.min(1,ponto.clone().sub(a).dot(v)/v.lengthSq()));
    minimo=Math.min(minimo,ponto.distanceTo(a.addScaledVector(v,u)));
   }
  }
  return minimo;
 }
 const parede=afastamento('#e3e2d9');
 for(const cor of ['#5e7978','#5d7176'])assert.ok(afastamento(cor)<parede-.045);
});
test('o peitoril do IFES acompanha a subida do terreno sem mover os pavimentos superiores',()=>{
 const linhas=data.buildings.filter(([fid])=>fid===7627);
 const plano=()=>720,encosta=(x,z)=>720-(z-4940)*.085;
 const modelo=f=>MarcosVNI.preparar(data,linhas,f,THREE,grade)[7627];
 const m=modelo(encosta),v=modelo(plano),quadro='#dee2da';
 const alturas=o=>o.parts.find(p=>p.color===quadro).tri;
 const t=alturas(m),original=alturas(v);
 const solo=m.parts.find(p=>p.base).tri,base=encosta(...solo.slice(0,2))+.07-solo[2];
 assert.notDeepEqual(t,original);
 assert.equal(t.length,original.length);
 for(let i=0;i<t.length;i+=3){
  assert.ok(t[i+2]+base>encosta(t[i],t[i+1])+.24);
  if(original[i+2]>=4.69)assert.equal(t[i+2],original[i+2]);
 }
});

test('a entrada da Fioravante ocupa a ala voltada ao estacionamento',()=>{
 const acesso=modelos[3403].parts;
 for(const nome of ['pilares azuis','detalhe · inscrição FIORAVANTE CALIMAN','piso da rampa','corrimão','vagas da escola'])
  assert.ok(acesso.some(p=>p.nome===nome),nome);
 assert.ok(!modelos[3408].parts.some(p=>p.nome.includes('inscrição FIORAVANTE')));
});
