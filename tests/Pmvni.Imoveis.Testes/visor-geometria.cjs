// node --test tests/Pmvni.Imoveis.Testes/visor-geometria.cjs
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs'),path=require('node:path');
const base=path.join(__dirname,'../../src/Pmvni.Imoveis/Visor');
const ler=nome=>fs.readFileSync(path.join(base,nome),'utf8');
const cena=ler('cena3d.html'),visor=ler('visor.html');
function trecho(s,a,b){
 const i=s.indexOf(a),j=s.indexOf(b,i+1);
 assert.ok(i>=0&&j>i,'Trecho da cena '+a);
 return s.slice(i,j);
}
const fonte=trecho(cena,'function caixaAnel(','async function iniciar(');
const {redeDaCena,adaptarEdificacoes,cotaMedia,perfilPmu,secoesDaVia}=new Function(fonte+
 'return {redeDaCena,adaptarEdificacoes,cotaMedia,perfilPmu,secoesDaVia};')();
const montarHost=new Function('origem','porId','window','escolherLote','document',
 trecho(visor,'function pontosDaCena(','for (const [id, botaoId] of Object.entries(botoesTerritoriais))')+'return window.visorTerreno;');
const quadro=(x,z,l=10)=>[[x,z],[x+l,z],[x+l,z+l],[x,z+l],[x,z]];
test('a ponte conserva trechos separados, sentido norte, ilhas e blocos de um mesmo registro',()=>{
 const anel=(x,z,l)=>quadro(x,z,l).flat();
 const host=montarHost([250,1000],{
  logradouros:{f:[{r:'BR-262',t:1,g:[[0,0,100,10],[200,10,300,20]]}]},
  edificacoes:{f:[{g:[anel(0,0,100),anel(10,10,20),anel(300,300,20)],aneisPorBloco:[2,1],loteConfirmado:0}]}
 },{},undefined,{querySelector:()=>null});
 assert.equal(typeof host.disporControles3d,'function');
 const vias=host.vias(250,1010),blocos=host.edificacoes(250,1010);
 assert.deepEqual(vias.map(v=>v[2]),[[[0,10],[10,9]],[[20,9],[30,8]]]);
 assert.deepEqual(blocos.map(b=>[b.indice,b.aneis.length,b.lote]),[[0,2,0],[0,1,0]]);
 assert.equal(vias.every(v=>v[3]),true);
});
test('o perfil antigo não é aplicado a outro eixo de mesmo comprimento nem a uma base vazia',()=>{
 const data={roads:[[true,'BR 262',[[10,0],[80,0]]]],br262Perfil:{cotas:[100,101]}};
 const rede=redeDaCena(data,[[true,'BR-262',[[10,5],[80,5]]],[true,'BR-262',[[90,5],[200,5]]]],[]);
 assert.equal(rede.eixos.length,2);
 assert.equal(rede.perfil(rede.eixos[0]),null);
 assert.equal(redeDaCena(data,[],[]).eixos.length,0);
 assert.equal(redeDaCena(data,null,[]).perfil(data.roads[0]),data.br262Perfil);
});
test('altura pela geometria e lote confirmado mesmo após reordenar o SHP, atlas só em lacunas',()=>{
 const data={ox:100,oy:500,buildings:[[7,11,'Cadastro',[quadro(0,0)]],[1,8,'Cadastro',[quadro(15,10)]]]};
 const blocos=[{indice:7,aneis:[quadro(15,10)],lote:0},{indice:3,aneis:[quadro(0,0)],lote:8},
  {indice:8,aneis:[quadro(40,20)]},{indice:9,aneis:[quadro(60,50)]}];
 const r=adaptarEdificacoes(data,blocos,{'1000,4900,1100,5000':20,'1400,4700,1500,4800':6.2});
 assert.deepEqual(r.linhas.map(l=>l[1]),[8,11,6.2,null]);
 assert.deepEqual([...r.porLote.get(0)],[1]);
 assert.equal(r.lotePorModelo.get(7),8);assert.equal(r.indicePorModelo.get(1),7);
 assert.equal(r.lotePorModelo.has(-9),false);
 assert.deepEqual(r.porIndice.get(3),[7]);
});
test('não transferir altura de projeções diferentes com a mesma envolvente ou de dois modelos empatados',()=>{
 const data={ox:0,oy:100,buildings:[[1,7,'Cadastro',[quadro(0,0)]],[2,9,'Cadastro',[quadro(0,0)]]]};
 const bloco=()=>({indice:0,aneis:[quadro(0,0)]});
 assert.equal(adaptarEdificacoes(data,[bloco()],{}).linhas[0][1],null);
 data.buildings.pop();
 const b=bloco();b.aneis[0].splice(3,0,[6,10],[6,3],[4,3],[4,10]);
 assert.equal(adaptarEdificacoes(data,[b],{}).linhas[0][1],null);
});
test('adensar um trecho reto de fachada não inclina a base do telhado',()=>{
 const anel=quadro(0,0).slice(0,-1).map(([x,y])=>({x,y})),z=(x,y)=>100+x/2+y;
 const antes=cotaMedia(anel,z);anel.splice(1,0,{x:1,y:0},{x:2,y:0});
 assert.equal(cotaMedia(anel,z),antes);
});
test('largura de calçada só no eixo compatível e fechamento sem quebra da rotatória',()=>{
 const linha=[[20,60],[120,60]];
 const medir=perfilPmu([[linha,true,1.5,false],[linha,false,7,false],[[[60,0],[60,100]],true,2,true]]);
 assert.deepEqual(medir(60,60,1,0),{pista:7,calcada:1.5,semPavimento:false});
 assert.equal(medir(60,60,0,1).calcada,2);
 assert.equal(medir(80,70,1,0).calcada,0);
 const loop=secoesDaVia(quadro(0,0),false,true,medir);
 assert.equal(loop[0].nx,loop.at(-1).nx);assert.equal(loop[0].nz,loop.at(-1).nz);
 assert.equal(loop[0].meio,3.25);assert.equal(loop[0].passeio,0);
});
test('trevos, rotatória e lista de alturas usam somente coordenadas e valores finitos',()=>{
 const t=JSON.parse(ler('trevos.json'));
 assert.equal(t.length,12);assert.equal(t.flatMap(r=>r.vias).length,42);
 for(const ramo of t.flatMap(r=>r.vias))assert.ok(ramo.length>=2&&ramo.every(p=>p.length===2&&p.every(Number.isFinite)));
 const ilha=t.find(r=>r.ilha).ilha;
 assert.deepEqual(ilha[0],ilha.at(-1));
 for(const [k,registro] of Object.entries(JSON.parse(ler('alturas.json')))){
  const h=typeof registro==='number'?registro:registro.altura;
  if(typeof registro!=='number')assert.match(registro.contorno,/^[0-9a-f]{16}$/);
  assert.match(k,/^\d+,\d+,\d+,\d+$/);assert.ok(h>0&&Number.isFinite(h));
 }
});
test('malha projetada no terreno sem frestas, dupla pavimentação ou faces degeneradas no cruzamento',()=>{
 const rec=(a,b)=>trecho(cena,a,b);
 // Executa o gerador verdadeiro antes da etapa de upload para a GPU.
 const gerar=new Function('data','host','trevos','THREE',fonte+
  rec(' const rede=redeDaCena(', ' if(host)document.body')+
  rec(' const {nx,ny,dx,dy}=data;', ' const scene=new THREE.Scene()')+
  rec(' const {vias,eixos,acessos}=rede;', ' function geometry(vertices,idx)')+
  rec(' function elevation(', ' // Subdivide long triangles')+
  'const drawGroundPolygons=()=>{};'+rec(' const roadVertices=[],roadAttributes=[];', ' const roadGeometry=')+
  'return {roadVertices,roadAttributes,acessos,segmentosBR};');
 const terreno=new Uint16Array(32*32).fill(100);
 const data={nx:32,ny:32,dx:10,dy:10,ox:268305.43,oy:7755933.6,terrain:Buffer.from(terreno.buffer).toString('base64')};
 const h=[[40,100],[230,100]],v=[[100,40],[100,215]];
 const host={vias:()=>[[false,'Rua A',h],[false,'Rua B',v],[true,'BR-262',[[20,240],[295,240]]]],
  levantamentos:()=>[[h,true,1.5,false],[h,false,8,false],[v,true,1.2,true]]};
 const malha=gerar(data,host,[{vias:[[[100,215],[100,240]]]}],require(path.join(base,'three.min.js')));
 assert.equal(malha.acessos.length,1);assert.ok(malha.segmentosBR.length>0);
 const vertices=new Float32Array(malha.roadVertices),atributos=malha.roadAttributes;
 assert.equal(vertices.length,atributos.length);assert.ok(vertices.every(Number.isFinite));
 const tipos=new Set(),triangulos=[];
 for(let i=0;i<vertices.length;i+=9){
  const [x,,z,u,,w,r,,s]=vertices.subarray(i,i+9);
  const det=(u-x)*(s-z)-(w-z)*(r-x);
  assert.ok(Math.abs(det)>1e-8);
  const tipo=atributos[i+2];tipos.add(tipo);
  triangulos.push((a,b)=>{
   const i=((a-x)*(s-z)-(b-z)*(r-x))/det,j=((u-x)*(b-z)-(w-z)*(a-x))/det;
   return i>0&&j>0&&i+j<1?tipo:null;
  });
 }
 for(const t of [0,1.25,4,5,6])assert.ok(tipos.has(t));
 for(const [x,z,t] of [[100.73,100.13,0],[100.13,104.32,0],[95.37,104.71,0],[82.98,104.52,5],[100.17,230.3,4],[100.36,240.27,1.25]]){
  const coberturas=triangulos.map(f=>f(x,z)).filter(v=>v!=null);
  assert.deepEqual(coberturas,[t],'ponto '+[x,z]);
 }
});
