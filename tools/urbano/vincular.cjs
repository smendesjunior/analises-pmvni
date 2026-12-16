/** Confere a base nova com o mesmo adaptador e as mesmas tolerâncias da cena WebGL. */
const path=require('node:path'),fs=require('node:fs');
const pasta=path.join(__dirname,'../../src/Pmvni.Imoveis/Visor');
const ler=nome=>fs.readFileSync(path.join(pasta,nome),'utf8');
const data=JSON.parse(ler('municipio3d.json')),html=ler('cena3d.html');
const THREE=require(path.join(pasta,'three.min.js'));
require(path.join(pasta,'marcos.js'));
const adaptar=new Function('THREE',html.slice(html.indexOf('function caixaAnel('),html.indexOf('async function iniciar('))+'return adaptarEdificacoes;')(THREE);
const blocos=JSON.parse(fs.readFileSync(0,'utf8'));
const cadastro=adaptar(data,blocos,{});
const marcos=MarcosVNI.preparar(data,cadastro.linhas,()=>800,THREE,(x,z,a)=>[x,z,x+z][a]/6,true);
const resultado={};
for(const [fid,h,fonte,aneis] of cadastro.linhas){
 const id=marcos[fid]?.fidOriginal??fid;
 if(!marcos[fid]&&id!==4455)continue;
 (resultado[id]??=[]).push(aneis);
}
process.stdout.write(JSON.stringify({plantas:resultado,ativos:Object.keys(resultado).map(Number).filter(id=>id===4455||MarcosVNI.temReferencia(id))}));
