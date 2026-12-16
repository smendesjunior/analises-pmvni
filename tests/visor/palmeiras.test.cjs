const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs');
const path=require('node:path');
const pasta=path.join(__dirname,'../../src/Pmvni.Imoveis/Visor');
const html=fs.readFileSync(path.join(pasta,'cena3d.html'),'utf8');
const dados=require(path.join(pasta,'municipio3d.json'));
const THREE=require(path.join(pasta,'three.min.js'));
const executar=new Function('data','THREE','rede','ocupado',
 html.slice(html.indexOf(' function geometry(vertices,idx)'),html.indexOf(' const ground=geometry('))+
 html.slice(html.indexOf('function palmeirasEsplanada('),html.indexOf('function redeDaCena('))+
 'const plantios=data.plantiosVias,alturaDaSecao=()=>725;let troncos;const addVegetation=m=>troncos=m;'+
 html.slice(html.indexOf(' const palms=palmeirasEsplanada('),html.indexOf(' gradePistas.clear();'))+
 'return Array.from({length:troncos.count},(_,i)=>[...troncos.instanceMatrix.array.slice(16*i+12,16*i+15)]);');
test('BR-262 preserva as duas fileiras de palmeiras mesmo com a máscara antiga zerada',()=>{
 const vista=executar(dados,THREE,{naPista:()=>false},()=>false);
 for(const [x,z] of [[9250.8,5479.9],[9285.4,5486.6],[9171.4,5326.4],[9206.1,5343.2],[8937.7,5146.8]])
  assert.ok(vista.some(([u,y,v])=>Math.hypot(u-x,v-z)<.01&&y===725));
 const bloqueada=executar(dados,THREE,{naPista:(x,z)=>z>5460},x=>x>9200);
 assert.ok(bloqueada.every(([x,,z])=>z<=5460&&x<=9200));
 const outra=executar({...dados,ox:0},THREE,{naPista:()=>false},()=>false);
 assert.ok(!outra.some(([x,,z])=>Math.hypot(x-9171.4,z-5326.4)<.01));
});
