// Sinalização vertical e pontos de ônibus do SQLink PMU. Unidades locais em metros.
// Posições vêm do cadastro. Dimensões, sentido da face e desenho do abrigo são estimados.
globalThis.MobiliarioVNI=(()=>{
 'use strict';
 const tamanho=64,colunas=8;
 // Um único atlas de pictogramas próprios. As denominações e os sufixos de
 // velocidade correspondem ao domínio local de Sinalizacao.csv.
 function desenhar(c,codigo){
  const vermelho='#ca2522',azul='#16599b',preto='#151b21',branco='#fff';
  function linha(cor,w,...xy){
   c.strokeStyle=cor;c.lineWidth=w;c.beginPath();c.moveTo(xy[0],xy[1]);
   for(let i=2;i<xy.length;i+=2)c.lineTo(xy[i],xy[i+1]);c.stroke();
  }
  function caixa(x,y,w,h,cor){c.fillStyle=cor;c.fillRect(x,y,w,h)}
  function disco(x,y,r,cor){c.beginPath();c.arc(x,y,r,0,2*Math.PI);c.fillStyle=cor;c.fill()}
  function poligono(n,r,angulo,cor){
   c.beginPath();
   for(let i=0;i<n;i++){
    const t=angulo+2*Math.PI*i/n,x=r*Math.cos(t),y=r*Math.sin(t);
    if(i)c.lineTo(x,y);else c.moveTo(x,y);
   }
   c.closePath();c.fillStyle=cor;c.fill();
  }
  function texto(s,tam,y=0,cor=preto){
   c.fillStyle=cor;c.font='bold '+tam+'px Arial';c.textAlign='center';c.textBaseline='middle';c.fillText(s,0,y,39);
  }
  function seta(lado,cor=preto){
   linha(cor,4,0,14,0,-6,lado*12,-6);linha(cor,4,lado*6,-12,lado*12,-6,lado*6,0);
  }
  function reta(x,y,r){
   c.save();c.translate(x,y);c.rotate(r);
   linha(preto,4,0,14,0,-14);linha(preto,4,-6,-7,0,-14,6,-7);
   c.restore();
  }
  function carro(x,cor){
   caixa(x-6,-3,12,8,cor);caixa(x-4,-7,8,4,cor);caixa(x-3,-6,6,3,branco);
   for(const i of [-5,2])caixa(x+i,5,3,3,cor);
  }
  function bicicleta(){
   for(const x of [-10,10]){disco(x,4,6,preto);disco(x,4,4,branco)}
   linha(preto,2,-10,4,-4,-6,0,4,-10,4);
   linha(preto,2,0,4,6,-6,-4,-6);linha(preto,2,10,4,5,-10,9,-10);
  }
  function pedestre(x,y,s){
   c.save();c.translate(x,y);c.scale(s,s);
   disco(0,-10,3.4,preto);linha(preto,4,0,-5,-2,1,-7,9);linha(preto,3,-1,1,7,9);
   linha(preto,2.5,-7,-1,0,-5,7,0);c.restore();
  }
  c.lineJoin=c.lineCap='round';
  if(codigo==='R-1'){
   poligono(8,30,Math.PI/8,vermelho);poligono(8,27,Math.PI/8,branco);
   poligono(8,25,Math.PI/8,vermelho);texto('PARE',15,1,branco);
  }else if(codigo==='R-2'){
   c.translate(0,-7);poligono(3,32,Math.PI/2,vermelho);poligono(3,21,Math.PI/2,branco);
  }else if(codigo.startsWith('R-')){
   disco(0,0,28,vermelho);disco(0,0,22,branco);
   const km={'R-19a':'30','R-19b':'40','R-19c':'60'}[codigo];
   if(km){texto(km,24,-3);texto('km/h',8,12)}
   else if(/^R-6[abc]$/.test(codigo)){
    texto('E',36,2);
    if(codigo!=='R-6b')linha(vermelho,4,-17,-17,17,17);
    if(codigo==='R-6c')linha(vermelho,4,-17,17,17,-17);
   }else if(codigo==='R-34')bicicleta();
   else if(/^R-(4[ab]|25[ab])$/.test(codigo)){
    seta(codigo.endsWith('a')?-1:1);
    if(codigo.startsWith('R-4'))linha(vermelho,4,-17,-17,17,17);
   }else if(codigo==='R-26'||codigo==='R-3'){
    reta(0,0,0);
    if(codigo==='R-3')linha(vermelho,4,-17,-17,17,17);
   }else if(codigo==='R-5a'){
    linha(preto,4,8,12,8,-5,4,-10,-4,-10,-8,-5,-8,6);
    linha(preto,4,-14,0,-8,6,-2,0);linha(vermelho,4,-17,-17,17,17);
   }else if(codigo==='R-7'){carro(-8,vermelho);carro(8,preto)}
   else if(codigo==='R-9'){
    caixa(-14,-8,17,13,preto);caixa(4,-4,9,9,preto);caixa(7,-3,5,4,branco);
    disco(-9,7,3,preto);disco(8,7,3,preto);linha(vermelho,4,-17,-17,17,17);
   }else if(codigo==='R-17b'){
    texto('5 t',16,-5);linha(preto,3,-10,8,10,8);disco(-10,8,4,preto);disco(10,8,4,preto);
   }else if(codigo==='R-20'){
    caixa(-14,-3,15,6,preto);linha(preto,4,0,0,8,-7,8,7,0,0);
    linha(preto,2,13,-4,15,0,13,4);
    linha(vermelho,4,-17,-17,17,17);
   }else if(codigo==='R-24b')reta(0,0,3*Math.PI/4);
   else if(codigo==='R-25d'){reta(-5,0,0);linha(preto,4,-4,2,13,2);linha(preto,4,7,-4,13,2,7,8)}
   else if(codigo==='R-28'){reta(-8,0,Math.PI);reta(8,0,0)}
   else if(codigo==='R-33'){
    for(let i=0;i<3;i++){
     c.save();c.rotate(i*2*Math.PI/3);
     linha(preto,3,8,-10,0,-13,-9,-9);linha(preto,3,-4,-15,-9,-9,-1,-8);
     c.restore();
    }
   }else if(codigo==='R-36a'){
    c.save();c.translate(-10,0);c.scale(.5,.5);bicicleta();c.restore();
    linha(preto,1.5,0,-13,0,13);pedestre(10,0,.8);
   }else texto(codigo,12);
  }else if(codigo.startsWith('A-')){
   poligono(4,30,0,preto);poligono(4,27,0,'#ffd02a');
   if(codigo==='A-18'){
    c.beginPath();c.moveTo(-16,6);c.bezierCurveTo(-7,6,-9,-4,0,-4);
    c.bezierCurveTo(9,-4,7,6,16,6);c.lineTo(16,8);c.lineTo(-16,8);c.fillStyle=preto;c.fill();
   }else if(codigo.startsWith('A-32')||codigo.startsWith('A-33')){
    if(codigo.startsWith('A-33')){pedestre(-5,-1,.85);pedestre(6,0,.64)}
    else pedestre(0,-1,1);
    if(codigo.endsWith('b'))for(let i=-2;i<=2;i++)caixa(5*i-1.5,10,3,3,preto);
   }else if(codigo==='A-30a')bicicleta();
   else if(codigo==='A-14'){
    caixa(-5,-13,10,26,preto);[vermelho,'#ffd02a','#41ab66'].forEach((t,i)=>disco(0,7*i-7,3,t));
   }else if(codigo==='A-22'){
    for(const s of [-1,1])linha(preto,3,10*s,12,6*s,6,6*s,-6,10*s,-12);
   }else if(codigo==='A-45'){
    linha(preto,5,-11,-9,11,-9);linha(preto,4,0,11,0,-9);
   }else if(/^A-[12][ab]$/.test(codigo))seta(codigo.endsWith('a')?-1:1);
   else texto(codigo,10);
  }else if(codigo==='H-14'){
   // Sem informação sobre fase, mostrar as três lentes apagadas.
   caixa(-11,-29,22,58,preto);for(const y of [-17,0,17])disco(0,y,7,'#484e50');
  }else{
   const fundo=codigo==='S-15'?'#844c28':codigo==='H-2'?'#177454':azul;
   caixa(-29,-28,58,56,branco);caixa(-27,-26,54,52,fundo);
   if(codigo==='S-14'){
    caixa(-14,-15,28,27,branco);caixa(-11,-11,22,11,azul);
    for(const x of [-10,10]){disco(x,7,2,azul);caixa(x-2,11,5,6,branco)}
   }else if(codigo==='S-4'){
    caixa(-13,-15,18,29,branco);caixa(-10,-12,12,8,azul);
    linha(branco,3,5,-3,10,-3,10,10,16,10,16,-10,12,-14);
   }else if(codigo==='S-15')texto('i',38,1,branco);
   else texto(codigo,15,1,branco);
  }
 }
 function atlas(THREE,codigos){
  const canvas=document.createElement('canvas');canvas.width=canvas.height=tamanho*colunas;
  const c=canvas.getContext('2d');
  for(const [codigo,i] of codigos){
   c.save();c.translate((i%colunas+.5)*tamanho,(Math.floor(i/colunas)+.5)*tamanho);
   desenhar(c,codigo);c.restore();
  }
  const t=new THREE.CanvasTexture(canvas);t.name='SQLink · símbolos verticais';
  t.generateMipmaps=true;t.minFilter=THREE.LinearMipmapLinearFilter;
  return t;
 }
 // O eixo mais próximo fornece apenas a orientação. Nunca deslocar o ponto
 // para o eixo ou para a margem presumida da pista.
 function orientar(vias){
  const grade=new Map(),passo=48,raio=24;
  for(const [,,linha] of vias)for(let i=1;i<linha.length;i++){
   const [x,z]=linha[i-1],[a,b]=linha[i],d=Math.hypot(a-x,b-z);
   if(!Number.isFinite(d)||d<.001)continue;
   const seg={x,z,d,ux:(a-x)/d,uz:(b-z)/d};
   for(let j=Math.floor((Math.min(x,a)-raio)/passo);j<=Math.floor((Math.max(x,a)+raio)/passo);j++)
    for(let k=Math.floor((Math.min(z,b)-raio)/passo);k<=Math.floor((Math.max(z,b)+raio)/passo);k++){
     const chave=k*65536+j;
     if(!grade.has(chave))grade.set(chave,[]);
     grade.get(chave).push(seg);
    }
  }
  return (x,z)=>{
   let distancia=raio*raio,angulo=null;
   for(const s of grade.get(Math.floor(z/passo)*65536+Math.floor(x/passo))||[]){
    const a=x-s.x,b=z-s.z,h=Math.max(0,Math.min(s.d,a*s.ux+b*s.uz));
    const d=(a-h*s.ux)**2+(b-h*s.uz)**2;
    if(d>=distancia)continue;
    distancia=d;
    const lado=b*s.ux-a*s.uz>=0?1:-1;
    angulo=Math.atan2(-s.ux*lado,-s.uz*lado);
   }
   return angulo;
  };
 }
 // A grade contém as faces já orientadas em XZ. A pista pode ter largura
 // variável e cruzar a via mais próxima do ponto. Consultar todas as faces.
 function ocupacao(grade,espacos){
  const detalhes=new Map(),chave=(x,z)=>Math.floor(z/16)*65536+Math.floor(x/16);
  function incluir(anel,teste){
   const xx=anel.map(p=>p[0]),zz=anel.map(p=>p[1]);
   for(let j=Math.floor(Math.min(...zz)/16);j<=Math.floor(Math.max(...zz)/16);j++)
    for(let i=Math.floor(Math.min(...xx)/16);i<=Math.floor(Math.max(...xx)/16);i++){
     const k=j*65536+i;
     if(!detalhes.has(k))detalhes.set(k,[]);
     detalhes.get(k).push(teste);
    }
  }
  // Passeios e ilhas recortados prevalecem sobre a largura média do SQLink.
  for(const tipo of ['jardins','ilhas','passeios','estacionamentos']){
   for(const aneis of espacos?.pisos?.[tipo]||[])incluir(aneis[0],(x,z)=>{
    let dentro=false;
    for(const anel of aneis)for(let i=0,j=anel.length-1;i<anel.length;j=i++){
     const [a,b]=anel[j],[u,v]=anel[i];
     if((b>z)!==(v>z)&&x<a+(u-a)*(z-b)/(v-b))dentro=!dentro;
    }
    return dentro?tipo:null;
   });
  }
  function fita(linha,r){
   for(let i=1;i<linha.length;i++){
    const [x,z]=linha[i-1],[u,v]=linha[i],a=u-x,b=v-z,d=a*a+b*b;
    if(!d)continue;
    incluir([[x-r,z-r],[x+r,z+r],[u-r,v-r],[u+r,v+r]],(px,pz)=>{
     const t=((px-x)*a+(pz-z)*b)/d;
     return t>=0&&t<=1&&(px-x-t*a)**2+(pz-z-t*b)**2<=r*r?'circulacao':null;
    });
   }
  }
  for(const local of [espacos,...Object.values(espacos?.corredores||{}),...espacos?.pracas||[]]){
   for(const l of local?.ciclovia||[])fita(l,1.21);
   for(const l of local?.ciclofaixa||[])fita(l,1);
   for(const [x,z,u,v] of local?.travessias||[])fita([[x,z],[u,v]],1.65);
  }
  function consultar(x,z,arvore=false){
   const k=chave(x,z),zona=detalhes.get(k);
   if(zona)for(let i=zona.length-1;i>=0;i--){
    const tipo=zona[i](x,z);
    if(tipo)return tipo==='circulacao'||tipo==='estacionamentos'||(arvore&&tipo==='passeios');
   }
   for(const f of grade.get(k)||[]){
    if(!f.pista||x<f.x0||x>f.x1||z<f.z0||z>f.z1)continue;
    const [a,b,c]=f.pol;
    if(lado(a,b,x,z)>=0&&lado(b,c,x,z)>=0&&lado(c,a,x,z)>=0)return true;
   }
   return false;
  }
  function lado(a,b,x,z){return (b[0]-a[0])*(z-a[2])-(b[2]-a[2])*(x-a[0])}
  return consultar;
 }
 function criar({THREE,scene,pontos,vias,alturaDaSecao,terrainFace,materiaisUrbanos,ocupado=()=>false}){
  const enderecos=new Map();
  for(const p of pontos||[]){
   if(!Number.isFinite(p.x)||!Number.isFinite(p.z)||!['placa','onibus'].includes(p.tipo))continue;
   if(p.tipo==='placa'&&((p.tipo_sinal!=null&&Number(p.tipo_sinal)!==2)||
      !/^[ARSH]-[0-9]{1,2}[a-z]?$/.test(p.codigo)||['H-17','H-18','H-23'].includes(p.codigo)))continue;
   const chave=p.x+','+p.z;
   if(!enderecos.has(chave))enderecos.set(chave,{x:p.x,z:p.z,placas:new Set(),abrigo:false});
   const ponto=enderecos.get(chave);
   if(p.tipo==='onibus')ponto.abrigo||=p.abrigo===true;
   else ponto.placas.add(p.codigo);
  }
  const lotes=[],matriz=new THREE.Object3D(),codigos=new Map(),angulo=orientar(vias||[]);
  const postes=[],placas=[],estrutura=[],coberturas=[],assentos=[];
  const resumo={placas:0,abrigos:0,semEixo:0,semCota:0,conflitos:0};
  function peca(dest,x,y,z,largura,altura,profundidade,rotacao,icone){
   matriz.position.set(x,y,z);matriz.scale.set(largura,altura,profundidade);
   matriz.rotation.y=rotacao;matriz.updateMatrix();
   dest.push({x,y,z,matriz:matriz.matrix.clone(),icone});
  }
  for(const {x,z,placas:sinais,abrigo} of enderecos.values()){
   if(ocupado(x,z)){resumo.conflitos++;continue}
   const rotacao=angulo(x,z);
   if(rotacao===null){resumo.semEixo++;continue}
   if(!terrainFace(x,z)){resumo.semCota++;continue}
   const base=alturaDaSecao(x,z);
   if(!Number.isFinite(base)){resumo.semCota++;continue}
   const face=rotacao-Math.PI/2,sen=Math.sin(face),cos=Math.cos(face);
   const local=(u,v)=>[x+u*cos+v*sen,z-u*sen+v*cos];
   let teto=null;
   if(abrigo){
    const pes=[];
    for(const u of [-1.42,1.42])for(const v of [-1.22,-.12]){
     const [a,b]=local(u,v);
     if(terrainFace(a,b)){
      const y=alturaDaSecao(a,b);
      if(Number.isFinite(y))pes.push([a,y,b]);
     }
    }
    if(pes.length===4){
     teto=Math.max(base,...pes.map(p=>p[1]))+2.65;
     for(const [a,y,b] of pes)peca(estrutura,a,(y+teto)/2,b,.085,teto-y,.085,face);
     const [a,b]=local(0,-.67);
     peca(coberturas,a,teto,b,3.30,.13,1.62,face);
     for(let i=0;i<3;i++){
      const [sx,sz]=local(0,-1.10+i*.14);
      peca(assentos,sx,teto-1.89,sz,2.84,.075,.12,face);
     }
     for(const u of [-1.42,1.42]){
      const [sx,sz]=local(u,-.91);
      peca(estrutura,sx,teto-1.96,sz,.07,.08,.66,face);
     }
     resumo.abrigos++;
    }else resumo.semCota++;
   }
   // O GeoJSON informa S-14 no mesmo ponto de 18 paradas. A parada sem
   // sinalização recebe apenas seu abrigo, sem criar uma placa por suposição.
   let posicao=0;
   for(const sinal of sinais){
    if(!codigos.has(sinal)){
     if(codigos.size>=colunas*colunas)continue;
     codigos.set(sinal,codigos.size);
    }
    const noTeto=sinal==='S-14'&&teto!==null;
    const centro=noTeto?teto+.38:base+2.66+posicao++*.83;
    const largura=sinal==='H-7'?1.05:sinal==='H-2'?1.4:.74;
    const altura=sinal==='H-7'?.30:.74;
    // O painel fica à frente da haste sem recobrir o poste por coplanaridade.
    const r=noTeto?face:rotacao;
    peca(placas,x+.055*Math.sin(r),centro,z+.055*Math.cos(r),largura,altura,1,r,codigos.get(sinal));
    if(noTeto)peca(postes,x,teto+.19,z,1,.38,1,r);
    resumo.placas++;
   }
   if(posicao){
    const h=2.66+(posicao-1)*.83;
    peca(postes,x,base+h/2,z,1,h,1,rotacao);
   }
  }
  function lote(nome,objetos,geometria,material,alcance){
   const mesh=new THREE.InstancedMesh(geometria,material,objetos.length);
   mesh.name='SQLink · '+nome;mesh.visible=false;mesh.count=0;mesh.frustumCulled=false;
   mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
   lotes.push({mesh,objetos,alcance,indices:new Int32Array(objetos.length).fill(-1)});
   scene.add(mesh);
  }
  if(postes.length)lote('postes',postes,new THREE.CylinderGeometry(.036,.041,1,6),materiaisUrbanos.obter('metal',0xb9bdbc),460);
  if(estrutura.length)lote('estruturas de abrigos',estrutura,new THREE.BoxGeometry(),materiaisUrbanos.obter('metal',0x637479),550);
  if(coberturas.length)lote('abrigos',coberturas,new THREE.BoxGeometry(),materiaisUrbanos.obter('telhaMetalica',0x8ca2aa),850);
  if(assentos.length)lote('bancos',assentos,new THREE.BoxGeometry(),materiaisUrbanos.obter('madeira'),200);
  let textura=null;
  if(placas.length){
   textura=atlas(THREE,codigos);
   const g=new THREE.PlaneGeometry();
   g.setAttribute('celula',new THREE.InstancedBufferAttribute(new Float32Array(placas.length*2),2).setUsage(THREE.DynamicDrawUsage));
   const m=new THREE.ShaderMaterial({side:THREE.DoubleSide,uniforms:{atlas:{value:textura}},
    vertexShader:`attribute vec2 celula;varying vec2 st;
     void main(){st=(celula+uv)/8.;gl_Position=projectionMatrix*modelViewMatrix*instanceMatrix*vec4(position,1.);}`,
    fragmentShader:`uniform sampler2D atlas;varying vec2 st;
     void main(){vec4 face=texture2D(atlas,st);if(face.a<.50)discard;
      gl_FragColor=vec4(gl_FrontFacing?face.rgb:vec3(.53,.56,.57),1.);}`});
   lote('placas',placas,g,m,460);
  }
  const frustum=new THREE.Frustum(),projecao=new THREE.Matrix4(),esfera=new THREE.Sphere();
  esfera.radius=3;
  function atualizar(camera,alvo,visivel){
   if(!visivel||camera.position.distanceToSquared(alvo)>1200*1200){
    for(const {mesh} of lotes)mesh.visible=false;
    return;
   }
   camera.updateMatrixWorld();
   frustum.setFromProjectionMatrix(projecao.multiplyMatrices(camera.projectionMatrix,camera.matrixWorldInverse));
   const cam=camera.position;
   for(const {mesh,objetos,alcance,indices} of lotes){
    const celula=mesh.geometry.getAttribute('celula');
    let n=0,alterado=false;
    for(let i=0;i<objetos.length;i++){
     const o=objetos[i];
     if((o.x-cam.x)**2+(o.y-cam.y)**2+(o.z-cam.z)**2>alcance*alcance)continue;
     esfera.center.set(o.x,o.y,o.z);
     if(!frustum.intersectsSphere(esfera))continue;
     if(indices[n]!==i){
      indices[n]=i;alterado=true;mesh.setMatrixAt(n,o.matriz);
      if(celula)celula.setXY(n,o.icone%colunas,colunas-1-Math.floor(o.icone/colunas));
     }
     n++;
    }
    mesh.count=n;mesh.visible=n>0;
    if(alterado){
     for(const atributo of celula?[mesh.instanceMatrix,celula]:[mesh.instanceMatrix]){
      atributo.clearUpdateRanges();
      atributo.addUpdateRange(0,n*atributo.itemSize);
      atributo.needsUpdate=true;
     }
    }
   }
  }
  atualizar.liberar=()=>textura?.dispose();
  atualizar.resumo=resumo;
  return atualizar;
 }
 return {criar,ocupacao};
})();
