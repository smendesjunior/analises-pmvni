// Traçados locais conferidos na ortofoto. Não preencher intervalos entre trechos de pintura.
globalThis.EspacosVNI=(()=>{
 'use strict';
 // Faixas de transição medidas na ortofoto em coordenadas locais. As larguras
 // do SQLink continuam prioritárias. A plataforma inclui os bolsões laterais,
 // sem alargar a pista de rolamento nem mover o eixo do logradouro.
 function ajustarSecoes(nome,secoes){
  const n=nome.normalize('NFD').replace(/[\u0300-\u036f]/g,'').trim().toUpperCase()
    .replace(/\s+/g,' ').replace(/^AVN?\.? /,'AVENIDA ');
  const evandi=n==='AVENIDA EVANDI AMERICO COMARELA';
  const lorenzo=/^(RUA|AVENIDA) LOU?RENZO ZANDONADI$/.test(n);
  const dom=n==='RUA DOM JOAO BATISTA';
  if(!evandi&&!lorenzo&&!dom&&!['AVENIDA ANGELO ALTOE','AVENIDA DOMINGOS PERIM','AVENIDA ELIZABETH MINETE PERIM'].includes(n))return;
  function suave(t){
   t=Math.max(0,Math.min(1,t));
   return t*t*(3-2*t);
  }
  for(const p of secoes){
   if(p.x<7700||p.x>10400||p.z<4150||p.z>7200)continue;
   // Venda_Nova.tif, encontro com a Dom João Batista. Ajustar apenas os
   // perfis de renderização, preservando os vértices originais do cadastro.
   if(dom){
    const dx=p.x-8674.57;
    if(Math.abs(dx)>=30||Math.abs(p.z-4677.9) > 6)continue;
    // Travessias de 6,9 m a oeste e 10,4 m a leste. A boca leste
    // também se desloca para sul em relação ao eixo cadastral.
    const peso=suave((30-Math.abs(dx))/18),leste=suave((dx+7.8)/17.3);
    p.z+=peso*(-.74+1.49*leste);
    p.meio+=peso*(3.5+1.8*leste-p.meio);
    p.plataforma=p.meio+p.passeio;
    continue;
   }
   if(lorenzo&&p.x>=8640&&p.x<=8735&&p.z>=4300&&p.z<=4893){
    // O tracejado no eixo não aparece no trecho com ciclofaixa.
    p.semTracejado=true;
    // Entre os bolsões, a guia oeste fica a cerca de 4,3 m do eixo
    // e a borda leste a 6,2 m, com abertura junto à travessia.
    const peso=suave(Math.min(p.z-4630,4749-p.z)/24);
    const abertura=.15*suave((17-Math.abs(p.z-4682))/10);
    p.x+=peso*(.95+abertura);
    p.meio+=peso*(5.3+abertura-p.meio);
   }
   const largura=evandi?(p.x<8700?6:p.x<9090?9:p.z<5379?14:p.z<5580?11:8):8;
   if(evandi&&p.z>5300&&p.z<5395)p.sede=true;
   p.plataforma=Math.max(p.sede?23:largura,p.meio+p.passeio);
   if(evandi&&p.x>=9090&&p.z<5580&&!p.passeio)p.passeio=1.55;
  }
 }
 function plataformaSede(natural){
  const cota=natural(9160,5346);
  const declive=Math.min(.018,Math.max(-.018,(natural(9170,5369)-natural(9150,5323))/50));
  return (x,z,h)=>{
   const a=x-9154,b=z-5346,u=.406*a+.914*b,v=.914*a-.406*b;
   const t=Math.min(1,Math.max(0,(Math.abs(u)-23)/14,(Math.abs(v)-12)/12));
   if(t===1)return h;
   const plano=cota+declive*u-.009*v;
   return plano+(h-plano)*t*t*(3-2*t);
  };
 }
 function faixa(linha,largura){
  const pontos=[];
  for(let i=0;i<linha.length;i++){
   const p=linha[i],a=linha[i-1]||p,b=linha[i+1]||p,dx=b[0]-a[0],dz=b[1]-a[1],len=Math.hypot(dx,dz);
   if(!len)continue;
   pontos.push([-1,1].map(s=>[p[0]+s*dz*largura/(2*len),p[1]-s*dx*largura/(2*len)]));
  }
  const faces=[];
  for(let i=1;i<pontos.length;i++){
   const [a,b]=pontos[i-1],[c,d]=pontos[i];faces.push(a,b,c,b,d,c);
  }
  return faces;
 }
 function criar({THREE,scene,data,inventario,alturaDaSecao,drapedSurface,materiaisUrbanos}){
  const objetos=[],lotes=new Map();
  if(!inventario?.espacos||inventario.origem[0]!==data.ox||inventario.origem[1]!==data.oy)return objetos;
  const {ciclovia,pracas}=inventario.espacos;
  function piso(tris,cor,h,tipo,edge=1.4){
   const mesh=drapedSurface(tris,cor,h,edge,3,false);
   if(!mesh)return;
   if(tipo)mesh.userData.piso=tipo;
   objetos.push(mesh);
  }
  function triangulos(anel){
   return THREE.ShapeUtils.triangulateShape(anel.map(p=>new THREE.Vector2(...p)),[]).flat().map(i=>anel[i]);
  }
  // Cor e largura interpretadas na ortofoto. Trechos sem pintura ficam livres.
  // A seção viária tem afastamento gráfico de 32 cm do DEM. Marcas seguem essa superfície.
  const vias=Object.values(inventario.espacos.corredores||{});
  const todas=campo=>vias.flatMap(v=>v[campo]||[]);
  const acab=inventario.espacos.pisos;
  const travessias=todas('travessias');
  function poligono(aneis){
   const pts=aneis.map(anel=>anel.map(p=>new THREE.Vector2(...p)));
   const faces=THREE.ShapeUtils.triangulateShape(pts[0],pts.slice(1)),vertices=pts.flat();
   return faces.flat().map(i=>[vertices[i].x,vertices[i].y]);
  }
  // Anéis já recortados contra a base cadastral e as circulações. Desnível
  // de 12 cm e espelho da guia, interrompido nos pontos de travessia.
  piso(acab.estacionamentos.flatMap(poligono),0x979795,.343,'asfalto',1.8);
  piso(acab.jardins.flatMap(poligono),0x95b36a,.397,'vegetacao',1.75);
  piso(acab.ilhas.flatMap(poligono),0xd9d4c6,.453,'intertravado',.95);
  piso(acab.passeios.flatMap(poligono),0xe3dcca,.463,'calcada',1.24);
  piso(acab.vagas.flatMap(l=>faixa(l,.123)),0xfffcf2,.365,null,.62);
  const espelhos=[];
  // Fechar também as bordas rebaixadas e os limites junto a jardins.
  // A linha clara da guia continua interrompida nas travessias.
  for(const aneis of acab.passeios)for(const anel of aneis){
   const guia=[...anel,anel[0]];
   for(let i=1;i<guia.length;i++){
    const [x,z]=guia[i-1],[u,v]=guia[i],n=Math.ceil(Math.hypot(u-x,v-z)/.85);
    const ponto=t=>[x+(u-x)*t/n,z+(v-z)*t/n];
    for(let s=0;s<n;s++){
     const a=ponto(s),b=ponto(s+1),y=alturaDaSecao(...a),w=alturaDaSecao(...b);
     const A=[a[0],y+.463,a[1]],B=[b[0],w+.463,b[1]],C=[b[0],w-.02,b[1]],D=[a[0],y-.02,a[1]];
     espelhos.push(...A,...B,...C,...C,...D,...A);
    }
   }
  }
  if(espelhos.length){
   const g=new THREE.BufferGeometry();
   g.setAttribute('position',new THREE.Float32BufferAttribute(espelhos,3));
   const guia=new THREE.Mesh(g,new THREE.MeshBasicMaterial({color:0x706e65,side:THREE.DoubleSide}));
   scene.add(guia);objetos.push(guia);
  }
  piso(acab.guias.flatMap(l=>faixa(l,.17)),0xf2efe7,.475,null,.87);
  const ciclistas=[...ciclovia,...todas('ciclovia')];
  piso(ciclistas.flatMap(linha=>faixa(linha,2.42)),0xf9f3dc,.414,null,.87);
  piso(ciclistas.flatMap(linha=>faixa(linha,2.18)),0xb84c40,.427,'pisoVermelho',.87);
  const laterais=[];
  for(const trajeto of todas('ciclofaixa')){
   const borda=trajeto.map(([x,z],i)=>{
    const a=trajeto[i-1]||trajeto[i],b=trajeto[i+1]||trajeto[i],dx=b[0]-a[0],dz=b[1]-a[1],l=Math.hypot(dx,dz)||1;
    return [x+dz/l,z-dx/l];
   });
   laterais.push(...faixa(borda,.14));
  }
  piso(laterais,0xfffcef,.433,null,.64);
  const matriz=new THREE.Object3D();
  function adicionar(tipo,cor,x,z,y,l,h,p,angulo=0){
   const chave=tipo+cor;
   if(!lotes.has(chave))lotes.set(chave,{tipo,cor,pecas:[]});
   matriz.position.set(x,alturaDaSecao(x,z)+y,z);matriz.scale.set(l,h,p);
   matriz.rotation.set(0,-angulo,0);matriz.updateMatrix();lotes.get(chave).pecas.push(matriz.matrix.clone());
  }
  const caixa=(...args)=>adicionar('caixa',...args);
  for(const [x,z] of acab.postes){
   adicionar('haste',0x585d5a,x,z,2.01,.094,3.59,.094);
   adicionar('haste',0x414a52,x,z,.62,.21,.6,.21);
   adicionar('haste',0xfff7da,x,z,3.86,.34,.24,.34);
   adicionar('haste',0x4a5659,x,z,4,.43,.08,.43);
  }
  for(const p of [...pracas,{piso:[],canteiros:[],bancos:[],postes:[],jardineiras:[],copas:[],travessias}]){
   piso(triangulos(p.piso),0xcfc6b5,.36,'intertravado',.85);
   piso(p.canteiros.flatMap(triangulos),0x94b16a,.405,'vegetacao',.75);
   const travessias=[];
   for(const [x,z,u,v] of p.travessias){
    const dx=u-x,dz=v-z,len=Math.hypot(dx,dz),tx=dx/len,tz=dz/len;
    for(let k=.45;k<len-.15;k+=.82){
     const a=x+tx*k,b=z+tz*k;
     travessias.push(...faixa([[a-1.6*tz,b+1.6*tx],[a+1.6*tz,b-1.6*tx]],.4));
    }
   }
   piso(travessias,0xfffdf4,pracas.includes(p) ? .385 : .368,null,.55);
   for(const [x,z,ang] of p.bancos){
    const parte=(cor,u,v,h,l,a,w)=>caixa(cor,x+u*Math.cos(ang)-v*Math.sin(ang),z+u*Math.sin(ang)+v*Math.cos(ang),h,l,a,w,ang);
    for(const u of [-.65,.65])parte(0x777974,u,0,.4,.13,.46,.47);
    for(let k=-1;k<=1;k++)parte(0xa6724a,0,k*.17,.66,1.85,.09,.15);
    for(const u of [-.7,.7])parte(0x514f48,u,.22,.82,.06,.54,.06);
    parte(0x9e714c,0,.22,1,1.85,.19,.06);
   }
   for(const [x,z] of p.postes){
    adicionar('haste',0x59626a,x,z,2.68,.12,5.3,.12);
    caixa(0xe8e8dd,x,z,5.37,1.7,.18,.24);caixa(0xfaf3cd,x,z,5.28,.26,.16,1.7);
   }
   for(const [x,z] of p.jardineiras){
    caixa(0xe8e5d8,x,z,.38,3.5,.46,4.6,.41);
    caixa(0x698749,x,z,.64,3.08,.18,4.16,.41);
    adicionar('copa',0x54723e,x,z,1.1,1.32,1.24,1.32);
   }
   for(const [x,z,r] of p.copas){
    if([data.avenueTrees,data.palms,data.trees].some(lista=>lista?.some(([u,v])=>(x-u)**2+(z-v)**2<r*r*.65)))continue;
    adicionar('haste',0x735638,x,z,1.8,.28,3.6,.28);
    adicionar('copa',0x628848,x,z,2.7+r*.55,r,r*.83,r);
    adicionar('copa',0x7b9954,x-r*.24,z+r*.19,2.9+r*.83,r*.78,r*.77,r*.73);
   }
  }
  for(const {tipo,cor,pecas} of lotes.values()){
   const g=tipo==='copa'?new THREE.IcosahedronGeometry(1,1):tipo==='caixa'?new THREE.BoxGeometry():new THREE.CylinderGeometry(.45,.5,1,8);
   const m=new THREE.MeshLambertMaterial({color:cor});
   const mesh=new THREE.InstancedMesh(g,m,pecas.length);pecas.forEach((p,i)=>mesh.setMatrixAt(i,p));
   mesh.frustumCulled=false;mesh.userData.detalhePraca=true;scene.add(mesh);objetos.push(mesh);
  }
  return objetos;
 }
 return {criar,faixa,ajustarSecoes,plataformaSede};
})();
