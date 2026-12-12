// Marcos do visor PMVNI. Metros no sistema local de municipio3d.json (X leste, Z sul).
// As peças são [x,z,altura relativa] e passam pelo mesmo lote, destaque e seleção dos blocos.
// Fontes, limitações por conjunto e instruções de revisão em docs/auditoria/marcos.md.
(function(raiz){
'use strict';
const dist=(a,b)=>Math.hypot(b[0]-a[0],b[1]-a[1]);
const em=(a,b,t)=>[a[0]+t*(b[0]-a[0]),a[1]+t*(b[1]-a[1])];
const abrir=r=>r.filter((p,i)=>dist(p,r[(i+1)%r.length])>.002);
const area=r=>r.reduce((s,[x,z],i)=>s+x*r[(i+1)%r.length][1]-z*r[(i+1)%r.length][0],0)/2;
const anel=r=>{const p=abrir(r);return [...p,p[0]]};
function local(a,b){
 const L=dist(a,b),u=(b[0]-a[0])/L,v=(b[1]-a[1])/L;
 return (x,z)=>[a[0]+u*x-v*z,a[1]+v*x+u*z];
}
// A numeração das feições mudou entre o JSON e a camada QGIS atual. A segunda
// projeção aceita para cada bloco foi confrontada com a ortofoto, em metros.
const revisoes={
 206:[[8677.1,4880.7],[8673.3,4887.5],[8671.8,4887.1],[8660.7,4905.3],[8651.8,4900.1],[8653.3,4897.9],[8652.3,4897.2],[8663.7,4879.2]],
 2169:[[8679,4710.5],[8680.8,4696.6],[8700.6,4699.4],[8698.7,4713.2]],
 2220:[[8656.4,4752.5],[8641.9,4750.4],[8643.6,4738.6],[8658,4740.6]],
 2221:[[8658,4740.4],[8645.5,4738.6],[8646.8,4729.8],[8659.3,4731.5]],
 2223:[[8640.3,4714.5],[8661.4,4717.2],[8660.5,4723.4],[8646.8,4721.3],[8646.1,4726.6],[8638.9,4725.7]],
 2228:[[8664.5,4694.8],[8651.6,4693.2],[8653.4,4679.6],[8666.3,4681.2]],
 2412:[[8398.8,4494.8],[8409.2,4485.1],[8408.4,4484.2],[8420.5,4472.6],[8421.4,4473.5],[8424,4471],[8428.5,4482],[8431.7,4480.7],[8434.5,4487.5],[8436.4,4486.7],[8437,4488.2],[8434.1,4489.3],[8433.8,4488.5],[8429.6,4490.2],[8434.6,4502.5],[8431.4,4502],[8431.6,4500.8],[8415.1,4498.4],[8415.3,4497.2]],
 3097:[[9198.2,5434.2],[9184.9,5441.1],[9175.7,5423.3],[9189,5416.4]],
 1190:[[14401.47,14921.17],[14418.14,14916.19],[14423.81,14935.16],[14407.14,14940.14]],
 2207:[[8993.85,5010.54],[8997.4,5013.98],[8999.33,5012.05],[9003.3,5016.03],[8997.73,5021.58],[8995.48,5019.34],[8986.47,5028.28],[8983.07,5024.67],[8974.56,5033.09],[8963.66,5021.79]],
 3356:[[9338.99,5702.81],[9336.05,5721.75],[9333.09,5721.28],[9331.55,5721.73],[9331.37,5722.72],[9326.43,5721.8],[9325.55,5726.62],[9298.49,5722.32],[9296.5,5695.51]],
 3407:[[8895.84,5155.06],[8917.95,5182.2],[8900.11,5196.72],[8901.57,5198.51],[8892.26,5206.09],[8907.42,5224.69],[8898.11,5232.27],[8859.28,5184.59]],
 3705:[[9306.53,5637.93],[9316.82,5657.37],[9281.47,5676.08],[9271.17,5656.64],[9272.06,5656.17],[9278.61,5668.55],[9283.03,5666.21],[9276.48,5653.83]],
 3811:[[8862.71,4394.6],[8845.75,4398.21],[8842,4380.6],[8847.3,4379.47],[8847.86,4382.09],[8853.18,4380.96],[8852.4,4377.31],[8858.62,4375.99]],
 4346:[[9310.09,6030.15],[9325.85,6032.93],[9324.46,6040.81],[9308.7,6038.03]],
 5441:[[6695.03,5429.3],[6676.6,5437.38],[6668.86,5420.69],[6687.43,5412.36]],
 5891:[[9257.72,5084.58],[9238.19,5071.51],[9243.36,5063.78],[9242.69,5063.34],[9246.03,5058.35],[9252.1,5062.41],[9249.82,5065.82],[9275.45,5083.38],[9269.77,5092.41]],
 6809:[[3013.73,6292.53],[3011.7,6323.46],[2990.75,6322.09],[2992.77,6291.16]],
 7621:[[9334.15,7466.27],[9327.13,7447],[9342.64,7441.39],[9349.88,7461.01],[9334.26,7466.57]]
};
function compativel(a,b,tol){
 if(a.length<3||b.length<3||Math.abs(Math.abs(area(a))-Math.abs(area(b)))>Math.abs(area(b))*.09)return false;
 function cobre(r,q){
  return r.every(([x,z])=>q.some(([u,v],i)=>{
   const [xx,zz]=q[(i+1)%q.length],dx=xx-u,dz=zz-v;
   const t=Math.max(0,Math.min(1,((x-u)*dx+(z-v)*dz)/(dx*dx+dz*dz||1)));
   return (x-u-t*dx)**2+(z-v-t*dz)**2<=tol*tol;
  }));
 }
 return cobre(a,b)&&cobre(b,a);
}
// Recorta uma face em qualquer orientação. A interpolação também conserva a
// altura em cada ponto criado sobre os limites da planta e do relevo.
function recorte(poly,distancia){
 const out=[];
 let a=poly[poly.length-1],da=distancia(a);
 for(const b of poly){
  const db=distancia(b);
  if((da<0)!==(db<0))out.push(a.map((v,i)=>v+(b[i]-v)*da/(da-db)));
  if(db>=0)out.push(b);
  a=b;da=db;
 }
 return out;
}
function alinhar(r,modelo){
 const a=abrir(r);
 if(area(a)*area(modelo)<0)a.reverse();
 let inicio=0;
 for(let i=1;i<a.length;i++)if(dist(a[i],modelo[0])<dist(a[inicio],modelo[0]))inicio=i;
 return a.slice(inicio).concat(a.slice(0,inicio));
}
// Substitui a aproximação pelo limite vigente, incluindo reentrâncias. Esquadrias
// externas são trazidas para a linha da fachada. A alvenaria fica ligeiramente
// recuada sob o vidro, mantendo o contorno do telhado e da base.
function ajustarPecas(THREE,r,partes){
 const sentido=Math.sign(area(r));
 const lados=r.map(([x,z],i)=>{
  const [x1,z1]=r[(i+1)%r.length],dx=x1-x,dz=z1-z,l=Math.hypot(dx,dz);
  return {x,z,x1,z1,dx,dz,l};
 });
 const triangulos=THREE.ShapeUtils.triangulateShape(r.map(([x,z])=>new THREE.Vector2(x,z)),[]).map(ids=>ids.map(i=>r[i]));
 const cache=new Map();
 function projetar(x,z,h,recuo){
  const chave=x+','+z+','+recuo;
  if(cache.has(chave))return [...cache.get(chave),h];
  let d=Infinity,px=x,pz=z,nx=0,nz=0,dentro=false,canto=null;
  for(const a of lados){
   if((a.z>z)!==(a.z1>z)&&x<a.x+(z-a.z)*a.dx/a.dz)dentro=!dentro;
   const t=Math.max(0,Math.min(1,((x-a.x)*a.dx+(z-a.z)*a.dz)/(a.l*a.l)));
   const u=a.x+a.dx*t,v=a.z+a.dz*t,dist2=(x-u)**2+(z-v)**2;
   if(dist2<d){d=dist2;px=u;pz=v;nx=-sentido*a.dz/a.l;nz=sentido*a.dx/a.l}
   if(recuo>0&&(a.x-x)**2+(a.z-z)**2<.15**2)canto=a;
  }
  if(!dentro&&recuo===0&&d>.00005)recuo=Math.max(0,.037-.4*Math.sqrt(d));
  // Na quina o recuo deve ser comum às duas paredes. Usar só a normal
  // da aresta mais próxima faz o vidro entrar na alvenaria no outro plano.
  if(canto){
   const ant=lados[(lados.indexOf(canto)+lados.length-1)%lados.length];
   const s=sentido/Math.max(.4,1+(canto.dx*ant.dx+canto.dz*ant.dz)/(canto.l*ant.l));
   px=canto.x;pz=canto.z;
   nx=-s*(canto.dz/canto.l+ant.dz/ant.l);nz=s*(canto.dx/canto.l+ant.dx/ant.l);
  }
  const q=!canto&&dentro&&d>recuo*recuo?[x,z]:[px+nx*recuo,pz+nz*recuo];
  cache.set(chave,q);return [...q,h];
 }
 const lado=(a,b,p)=>(b[0]-a[0])*(p[1]-a[1])-(b[1]-a[1])*(p[0]-a[0]);
 function emitir(out,poly){
  for(let i=1;i<poly.length-1;i++){
   const a=poly[0],b=poly[i],c=poly[i+1],u=b[0]-a[0],v=b[1]-a[1],w=b[2]-a[2],x=c[0]-a[0],y=c[1]-a[1],z=c[2]-a[2];
   if((u*y-v*x)**2+(v*z-w*y)**2+(w*x-u*z)**2>1e-11)out.push(...a,...b,...c);
  }
 }
 const novas=[];
 for(const p of partes){
  if(p.externa||p.base){novas.push(p);continue}
  const out=[],t=p.tri;
  for(let i=0;i<t.length;i+=9){
   const alto=Math.max(t[i+2],t[i+5],t[i+8])-Math.min(t[i+2],t[i+5],t[i+8]);
   // No edifício Esmig a altura dos panos de vidro supera 2,35 m. O mesmo
   // recuo para a vitrine e para a parede provoca sobreposição na fachada.
   const vitrine=['#5e7978','#5d7176','#f0efe5'].includes(p.color);
   const painel=vitrine||p.nome?.startsWith('detalhe · ')||['folhas da porta','entrada principal','esquadrias','montantes','bandeira','travessa','puxador','pilastras frontais'].includes(p.nome);
   const parede=(alto>2.35||alto>1&&p.color==='#69686b')&&!painel&&Math.abs((t[i+3]-t[i])*(t[i+7]-t[i+1])-(t[i+6]-t[i])*(t[i+4]-t[i+1]))<1e-5;
   const recuo=parede?(['#e4ddcd','#f1e7d7','#69686b','#e3e2d9'].includes(p.color) ? .13 : .065):0;
   const pts=[0,3,6].map(k=>projetar(t[i+k],t[i+k+1],t[i+k+2],recuo));
   // A maior parte das faces cabe inteira em um triângulo da planta.
   let inteira=false;
   for(const [a,b,c] of triangulos)if(pts.every(q=>lado(a,b,q)>=-1e-7&&lado(b,c,q)>=-1e-7&&lado(c,a,q)>=-1e-7)){
    inteira=true;break;
   }
   if(inteira){emitir(out,pts);continue}
   for(const tri of triangulos){
    let poly=pts;
    for(let k=0;k<3&&poly.length>=3;k++){
     const a=tri[k],b=tri[(k+1)%3];
     poly=recorte(poly,q=>{const d=lado(a,b,q);return Math.abs(d)<1e-7?0:d});
    }
    emitir(out,poly);
   }
  }
  if(out.length)novas.push({...p,tri:out});
 }
 return novas;
}
// A cena usa cobertura branca em todos os níveis. Uma mesma peça antiga pode
// conter paredes e telhado. Separar por face conserva a cor das fachadas.
function coberturasBrancas(partes,h){
 const resultado=[];
 for(const p of partes){
  if(p.base||p.externa||p.nome?.startsWith('detalhe · ')){resultado.push(p);continue}
  const t=p.tri,superior=[],resto=[];
  for(let i=0;i<t.length;i+=9){
   const u=t[i+3]-t[i],v=t[i+4]-t[i+1],w=t[i+5]-t[i+2];
   const x=t[i+6]-t[i],z=t[i+7]-t[i+1],y=t[i+8]-t[i+2];
   const normalVertical=Math.abs(u*z-v*x);
   const alto=(t[i+2]+t[i+5]+t[i+8])/3;
   const topo=normalVertical>Math.hypot(v*y-w*z,w*x-u*y)*.68;
   const nivel=alto>=h*.5||alto>=2.8&&(!p.nome||p.nome.includes('marquise'));
   const alvo=topo&&nivel?superior:resto;
   for(let k=0;k<9;k++)alvo.push(t[i+k]);
  }
  if(resto.length)resultado.push(resto.length===t.length?p:{...p,tri:resto});
  if(superior.length)resultado.push({...p,color:'#ffffff',cobertura:true,tri:superior});
 }
 return resultado;
}
// Gerador comum de peças. Não gera detalhes fora das composições declaradas abaixo.
function oficina(THREE,r,altura,terreno,gridAxis){
 let soma=0,perimetro=0;
 r.forEach((a,i)=>{
  const b=r[(i+1)%r.length],d=dist(a,b);
  perimetro+=d;soma+=d*(terreno(...a)+terreno(...b))/2;
 });
 const base=soma/perimetro,solo=p=>terreno(...p)-base,partes=new Map();
 function cor(nome,color){
  const chave=nome+color;
  if(!partes.has(chave))partes.set(chave,{nome,color,tri:[]});
  return partes.get(chave).tri;
 }
 function face(nome,color,...pts){
  const tri=cor(nome,color);
  for(let i=1;i<pts.length-1;i++)tri.push(...pts[0],...pts[i],...pts[i+1]);
 }
 function tampo(nome,r,h,color){
  const v=abrir(r);
  for(const ids of THREE.ShapeUtils.triangulateShape(v.map(([x,z])=>new THREE.Vector2(x,z)),[]))
   face(nome,color,...ids.reverse().map(i=>[...v[i],h]));
 }
 function prisma(nome,r,h0,h,color,teto=color,forro=false){
  const v=abrir(r);if(area(v)<0)v.reverse();
  v.forEach((a,i)=>{
   const b=v[(i+1)%v.length];
   const pe=p=>h0==null?Math.min(h-.03,solo(p)-.3):h0;
   const n=h0==null?Math.ceil(dist(a,b)/3):1;
   for(let j=0;j<n;j++){
    const u=em(a,b,j/n),v=em(a,b,(j+1)/n);
    face(nome,color,[...u,pe(u)],[...u,h],[...v,h],[...v,pe(v)]);
   }
  });
  if(teto)tampo(nome,v,h,teto);
  if(forro)tampo(nome+' · forro',v,h0,color);
 }
 function embasamento(pecas){
  for(const {tri,color,nivel=0} of pecas)for(let k=0;k<tri.length;k+=9){
   const t=[0,3,6].map(i=>tri.slice(k+i,k+i+3)),base=t.filter(p=>p[2]<=nivel+.21);
   if(base.length!==2||!t.some(p=>p[2]>nivel+1.2))continue;
   const [a,b]=base;
   if(Math.abs(a[2]-b[2])>.01)continue;
   const n=Math.ceil(dist(a,b)/3),y=a[2];
   for(let i=0;i<n;i++){
    const u=em(a,b,i/n),v=em(a,b,(i+1)/n),h=solo(u)-.16,z=solo(v)-.16;
    if(Math.min(h,z)>=y)continue;
    face('embasamento no terreno',color,[...u,y],[...v,y],[...v,Math.min(y-.01,z)],[...u,Math.min(y-.01,h)]);
   }
  }
 }
 // Interseção com as três famílias de arestas do DEM da cena. Evita que
 // uma diagonal longa de uma praça atravesse a encosta entre dois vértices.
 function piso(nome,anel,color,dz=.115,base=false){
  const v=abrir(anel),ids=THREE.ShapeUtils.triangulateShape(v.map(([x,z])=>new THREE.Vector2(x,z)),[]);
  let polys=ids.map(t=>t.map(i=>v[i]));
  if(gridAxis)for(let eixo=0;eixo<3;eixo++){
   const proj=p=>gridAxis(p[0],p[1],eixo),fatias=[];
   for(let q of polys){
    const ds=q.map(proj),fim=Math.max(...ds);
    for(let k=Math.floor(Math.min(...ds))+1;k<fim-1e-8;k++){
     const parte=recorte(q,p=>k-proj(p));
     if(parte.length>=3)fatias.push(parte);
     q=recorte(q,p=>proj(p)-k);
    }
    if(q.length>=3)fatias.push(q);
   }
   polys=fatias;
  }
  for(const q of polys){
   const pts=q.filter((p,i)=>dist(p,q[(i+1)%q.length])>1e-8);
   if(pts.length>=3&&Math.abs(area(pts))>1e-6)
    face(nome,color,...pts.reverse().map(p=>[...p,solo(p)+dz]));
  }
  const p=partes.get(nome+color);if(p){p.externa=!base;p.base=base}
 }
 function faixa(nome,a,b,largura=.12,color='#f3efdb'){
  const p=local(a,b),d=dist(a,b),w=largura/2;
  piso(nome,[p(0,-w),p(d,-w),p(d,w),p(0,w)],color,.205);
 }
 // Coberturas em duas ou quatro águas. A e B delimitam o beiral longo.
 function telhado(nome,[a,b,c,d],beiral,cume,cor1,cor2,recuo=.12){
  const u=em(em(a,d,.5),em(b,c,.5),recuo),v=em(em(a,d,.5),em(b,c,.5),1-recuo);
  const A=[...a,beiral],B=[...b,beiral],C=[...c,beiral],D=[...d,beiral],U=[...u,cume],V=[...v,cume];
  face(nome,cor1,A,U,V,B);face(nome,cor2,D,C,V,U);
  face(nome,cor2,A,D,U);face(nome,cor1,C,B,V);
 }
 function abobada(nome,[a,b,c,d],h,flecha,cor,n=16){
  const curva=(p,q,t)=>[...em(p,q,t),h+4*flecha*t*(1-t)];
  for(let i=0;i<n;i++){
   const u=i/n,v=(i+1)/n;
   face(nome,cor,curva(a,d,u),curva(a,d,v),curva(b,c,v),curva(b,c,u));
   for(const [p,q] of [[a,d],[b,c]]){
    const topo=[curva(p,q,u),curva(p,q,v)];
    if(i<n-1)topo.push([...em(p,q,v),h]);if(i)topo.push([...em(p,q,u),h]);
    face(nome+' · empena','#dfddd3',...topo);
   }
  }
 }
 function janelas(a,b,andares,vaos,h=altura,sentido=-1){
  const p=local(a,b),passo=dist(a,b)/vaos,pe=h/andares;
  for(let i=0;i<vaos;i++)for(let j=0;j<andares;j++){
   const centro=passo*(i+.5),meia=passo*.31,baixo=j*pe+.29*pe,alto=j*pe+.73*pe;
   const painel=(nome,color,o,l,r,y,z)=>face(nome,color,[...p(l,o),y],[...p(l,o),z],[...p(r,o),z],[...p(r,o),y]);
   painel('esquadrias','#4d6367',sentido*.055,centro-meia,centro+meia,baixo,alto);
   painel('montantes','#b7baba',sentido*.105,centro-.045,centro+.045,baixo,alto);
   painel('peitoris','#c0bdb4',sentido*.105,centro-meia-.06,centro+meia+.06,baixo-.12,baixo);
  }
 }
 return {r,altura,solo,local,face,prisma,telhado,piso,faixa,janelas,abobada,embasamento,partes};
}

function prefeitura({piso,prisma,face,partes,solo}){
 // A pavimentação frontal e suas vagas pertencem à camada de espaços externos.
 piso('gramado posterior',[[9124,5345.7],[9132,5364.3],[9116.7,5367.1],[9114.8,5349.1],[9118.4,5340.3]],'#789159');
 const lanternim=[[9136.5,5350.6],[9140.6,5349],[9142.1,5352.7],[9138,5354.4]];
 prisma('lanternim · posição e altura estimadas',lanternim,16.72,17.26,'#837664','#d9d6b8');
 // Vista da Evandi fornecida em 12/12/2026. Eixo e cotas das galerias da
 // malha municipal. Profundidades, ferragens e posições no jardim estimadas.
 const p=local([9144.58953689,5336.90521283],[9154.27176687,5358.688667]);
 const ponto=(x,d,h)=>[...p(x,d),h];
 function placa(nome,cor,x,X,d,y,Y){
  face('detalhe · '+nome,cor,ponto(x,d,y),ponto(x,d,Y),ponto(X,d,Y),ponto(X,d,y));
 }
 // Subdivisão dos caixilhos do térreo e bandeiras das quatro galerias.
 for(const [a,b] of [[.23,9.68],[13.83,23.03]]){
  for(let j=1;j<12;j+=2){
   const x=a+(b-a)*j/12;
   placa('divisores do térreo','#d6d8ca',x-.031,x+.031,2.478,.12,3.43);
  }
  placa('bandeira do térreo','#d6d8ca',a,b,2.476,2.94,3.02);
 }
 for(const topo of [6.16,8.844,11.51,14.13]){
  for(let j=0;j<15;j++){
   const x=1.069+j*1.56;
   placa('divisores internos','#b2bfb9',x-.024,x+.024,1.806,topo-1.38,topo-.05);
  }
  placa('travessão verde','#466c5f',.29,23.23,.048,topo-.58,topo-.46);
 }
 // Torre bordô. Bandeiras basculantes e treliça triangular acima da laje.
 for(const h of [1.17,4.23,7.29,10.35]){
  for(const dh of [.52,1.07])placa('caixilho da torre','#c4ccc1',24.55,26.58,-2.975,h+dh,h+dh+.061);
 }
 const trelica=(x,y,X,Y)=>face('detalhe · treliça','#788e83',
  ponto(x,-2.81,y),ponto(x,-2.81,y+.092),ponto(X,-2.81,Y+.092),ponto(X,-2.81,Y));
 trelica(24.05,13.5,26.18,15.16);trelica(26.18,15.16,28.31,13.5);
 trelica(24.98,14.21,27.38,14.21);
 placa('treliça','#788e83',26.14,26.22,-2.8,13.5,15.12);
 // Cobertura curva no acesso lateral entre a torre e os pilotis.
 const arco=(i,d,h)=>ponto(20.22+3.54*i/16,d,2.91+h+.59*Math.sin(i*Math.PI/16));
 for(let i=0;i<16;i++){
  face('detalhe · toldo da entrada','#ddcea2',arco(i,.1,0),arco(i+1,.1,0),arco(i+1,2.51,0),arco(i,2.51,0));
  face('detalhe · borda do toldo','#9c8966',arco(i,.1,0),arco(i,.1,-.085),arco(i+1,.1,-.085),arco(i+1,.1,0));
 }
 // O gradil e os mastros ficam no recuo descoberto, fora da edificação.
 const antes=new Set(partes.keys());
 const metal='#626e70',chao=x=>solo(p(x,-2.32))+.13;
 {
  const a=.14,b=20.22;
  const n=Math.ceil((b-a)/.159);
  for(let i=0;i<=n;i++){
   const x=a+(b-a)*i/n,w=(i%14===0||i===n) ? .039 : .012,h=chao(x);
   placa('gradil da sede',metal,x-w,x+w,-2.32,h,h+1.84);
  }
  for(const y of [.1,.89,1.8])face('travessas do gradil',metal,
   ponto(a,-2.34,chao(a)+y),ponto(a,-2.34,chao(a)+y+.04),ponto(b,-2.34,chao(b)+y+.04),ponto(b,-2.34,chao(b)+y));
 }
 for(const [x,cor] of [[10.31,'#5292af'],[11.68,'#3f9563'],[13.05,'#d79caa']]){
  const h=solo(p(x,-1.25))+.14;
  prisma('mastros da sede',[p(x-.038,-1.29),p(x+.038,-1.29),p(x+.038,-1.21),p(x-.038,-1.21)],h,h+5.83,'#a8b3af');
  for(const [dx,X,c] of [[.04,.24,cor],[.24,.43,'#f5f4eb']])
   face('bandeiras recolhidas',c,ponto(x+dx,-1.28,h+5.51),ponto(x+X,-1.28,h+5.51),
    ponto(x+X+.09,-1.41,h+4.27-X),ponto(x+dx+.09,-1.41,h+4.27-dx));
 }
 for(const [k,peca] of partes)if(!antes.has(k))peca.externa=true;
}
function matriz({prisma,piso,faixa,abobada,telhado,solo,nivelNave}){
 abobada('galeria norte · cobertura arqueada',[[9225,5310.9],[9292.9,5295.7],[9296.4,5310],[9229.2,5326.7]],5.8,2.4,'#bab9b3');
 telhado('nave central',[[9253.5,5350.5],[9285.3,5332.4],[9293.4,5346.1],[9261.5,5364.9]],nivelNave+9.51,nivelNave+10.75,'#adb8c0','#bdc6ce',0);
 piso('adro de blocos',[[9239,5323.4],[9286.8,5312.2],[9290.7,5330],[9252.1,5349.9],[9245.3,5353.5],[9234,5334.2],[9241.2,5332.4]],'#8f8b84');
 // Fileiras desencontradas e travessia no adro, lidas na ortofoto.
 for(let i=0;i<11;i++){
  const x=9241.3+2.54*i,z=5338.2-1.47*i;
  faixa('vagas do adro',[x,z-4.65],[x,z+.25]);
  faixa('vagas do adro',[x,z+.55],[x,z+5.45]);
  faixa('vagas do adro',[x,z],[x+2.45,z]);
 }
 for(let i=0;i<7;i++)faixa('travessia do adro',[9244.8,5331+i*1.45],[9246.5,5330+i*1.45],.45);
 piso('vaga acessível',[[9242.5,5336],[9244.5,5336.5],[9244.5,5340.4],[9242.5,5340.4]],'#537ea4',.24);
 const p=local([9252.94,5350.61],[9261.3,5365]);
 const nivel=solo(p(7.5,1.15));
 for(let j=0;j<4;j++){
  const v=.14+j*.36;
  prisma('degraus do adro',[p(5,v),p(10.8,v),p(10.8,v+.35),p(5,v+.35)],null,nivel+.73-j*.14,'#cebfaa');
 }
}
function forum({r,prisma,telhado,janelas,piso,face}){
 const a=r[0],b=r[1],L=dist(a,b),p=local(a,b),rect=(x,y,u,v)=>[p(x,y),p(u,y),p(u,v),p(x,v)];
 prisma('corpo principal',r,null,9.8,'#d6c7ac','#777677');
 telhado('ala oeste',[p(-1.9,2.5),p(-1.9,17.25),p(L*.31,17.25),p(L*.31,2.5)],9.85,11.6,'#676567','#585859',.18);
 telhado('ala leste',[p(L*.69,2.5),p(L*.69,17.25),p(L+2.2,17.25),p(L+2.2,2.5)],9.85,11.6,'#58595c','#6c6a6c',.18);
 telhado('ala de fundos',rect(-1.6,16,L+1.9,19),9.86,11.3,'#757477','#636266');
 prisma('lanternim longitudinal',rect(L*.32,.85,L*.68,17.2),9.79,12,'#b6aa9a','#e6ddd0');
 const pa=(nome,cor,x1,x2,y1,y2,v)=>face(nome,cor,[...p(x1,v),y1],[...p(x1,v),y2],[...p(x2,v),y2],[...p(x2,v),y1]);
 // Fachada pública na aresta nordeste. Vidro e esquadrias ocupam o recuo
 // da parede, entre as duas pilastras e a platibanda.
 for(const x of [.14,L-.6])prisma('pilastras frontais',rect(x,0,x+.46,.38),null,10.2,'#f0e3ce');
 for(const y of [3.33,6.55,9.77])prisma('frisos horizontais',rect(.59,0,L-.59,.27),y,y+.2,'#e8dfcd');
 for(let j=0;j<3;j++){
  const y=3.22*j+.34,x0=.67,dx=(L-2*x0)/8;
  for(let i=0;i<8;i++){
   const x=x0+i*dx,porta=j===0&&i>=3&&i<=4,base=porta ? .13 : y+.57;
   pa(porta?'folhas da porta':'vidro refletivo',(i+j)%3===0?'#56757a':'#416267',x,x+dx,base,y+2.77,.046);
   pa('bandeira','#8ca6a8',x,x+dx,y+2.14,y+2.74,.034);
   pa('montante','#a9b4ac',x,x+.067,base,y+2.77,.013);
   pa('travessa','#bfc4bf',x,x+dx,y+2.09,y+2.15,.013);
   if(porta)pa('puxador','#ddd2b9',x+dx*.47,x+dx*.54,.85,1.56,.006);
   else pa('peitoril','#e4d7bd',x,x+dx,base-.12,base,.018);
  }
 }
 for(let i=2;i<r.length;i++){
  const c=r[i],d=r[(i+1)%r.length],n=Math.floor(dist(c,d)/2.75);
  if(n>0)janelas(c,d,3,n,9.8,-Math.sign(area(r)));
 }
 piso('acesso do fórum',[[8700,5019.9],[8719.9,5031.4],[8717.2,5035.5],[8698.5,5025.5]],'#b9b6ae');
}
function hospital({r,prisma,piso,telhado,faixa}){
 prisma('corpo longitudinal e alas',r,null,7.8,'#ece6d8','#b3aca0');
 const nave=[[8894.4,4389.8],[8947.8,4452.3],[8935.3,4462.6],[8881.7,4399.7]];
 telhado('corpo principal',nave,7.83,9.5,'#947365','#ac806a',.082);
 telhado('ala sudoeste',[[8885.7,4420.9],[8903.7,4442.6],[8894.9,4450.2],[8876.5,4428.8]],7.82,9.21,'#ac7b61','#957460',.12);
 telhado('passagem para os fundos',[[8898,4429.1],[8914.3,4448],[8917.7,4445.1],[8901.5,4426.1]],7.82,8.22,'#878789','#9c9d9d',0);
 const p=local(r[1],r[0]);
 prisma('entrada principal',[p(2,.044),p(10,.044),p(10,.09),p(2,.09)],null,3.25,'#5d8587');
 prisma('marquise de chegada',[p(1,0),p(11,0),p(11,.12),p(1,.12)],3.25,3.52,'#b8b8aa','#efebe2',true);
 for(const x of [1.4,10.1])prisma('pilares da marquise',[p(x,0),p(x+.38,0),p(x+.38,.38),p(x,.38)],null,3.25,'#bfb6a4');
 piso('acesso e retorno',[[8865.2,4394.9],[8894,4389.9],[8881.7,4399.7],[8872.5,4404.7],[8866.1,4404]],'#c6bda8');
 piso('estacionamento leste',[[8894.8,4389.6],[8911,4387],[8912.5,4393.3],[8928.3,4411],[8932.3,4407.4],[8951.4,4450.2],[8947.8,4452.3]],'#b1aa9e');
 const v=local([8894.8,4389.6],[8947.8,4452.3]);
 for(const a of [6.6,9.1,11.6,14.1,26,28.5,31,33.5,48,50.5,53,55.5,58,60.5])faixa('vagas laterais',v(a,-.3),v(a,-4.8));
}
function anexoSaude({r,altura,prisma,janelas,telhado},fid){
 if(fid===3810){
  prisma('anexo nordeste',r,null,9.1,'#e0d3bf','#c99b82');
  telhado('cobertura cerâmica',[r[1],r[2],r[4],r[0]],9.12,altura,'#b67558','#d39b7c',.14);
  janelas(r[4],r[0],3,5,9.1);
 }else{
  prisma('edificação defronte ao hospital',r,null,altura,'#e1dfdb','#eeefec');
  janelas([8845.75,4398.21],[8862.71,4394.6],3,5,altura,1);
  janelas([8862.71,4394.6],[8858.62,4375.99],3,5,altura,1);
 }
}

function conjuntoPolenta({piso,faixa,prisma,telhado,r,altura,janelas},fid){
 const ceramica='#ba7355',sombra='#935b45';
 switch(fid){
 case 5886:{
  piso('piso coberto',r,'#a5a4a0',.115,true);
  piso('pátio de eventos',[[9171,5031],[9190,5020],[9221,5023],[9339,4982],[9350,4972],[9362,4986],[9336,4998],[9317,5012],[9327,5024],[9268,5080],[9241,5061],[9231,5071]],'#c6bda8');
  piso('área pavimentada no acesso sul',[[9263,5098],[9277,5083.6],[9317,5126],[9309.4,5133.2]],'#979794');
  piso('acesso leste',[[9349,4972],[9359,4963],[9417,5041],[9413.6,5043.1]],'#afada2');
  break;
 }
 case 5887:
  prisma('anexo oriental',r,null,altura-.3,'#c9c0ae','#dfdfdd');
  prisma('platibanda',r,altura-.3,altura,'#cec9bf','#e8e8e3');break;
 case 5888:
  prisma('galpão norte',r,null,3.35,'#d6c8b3','#928577');
  telhado('galpão norte',r,3.36,altura,'#785a4b','#947466',.19);
  janelas(r[2],r[3],1,6,3.35);break;
 case 5889:
  prisma('pavilhão alongado',r,null,4.6,'#dbc6a9','#9a8571');
  telhado('pavilhão alongado',[r[1],r[2],r[3],r[0]],4.61,altura,ceramica,sombra,0);
  janelas(r[1],r[2],1,9,4.6);break;
 case 5890:
  prisma('anexo ocidental',r,null,3.2,'#d6c3a5','#926d5b');
  telhado('anexo ocidental',[r[0],r[1],[9210.3,5005.5],r[5]],3.23,altura,'#8a6f5f','#73594c',.31);break;
 case 5891:
  prisma('edificação junto ao portão',r,null,5.87,'#ddd0bc','#ab795c');
  telhado('ala sul',[[9249.8,5065.8],[9275.45,5083.38],[9269.77,5092.41],[9243.4,5074.9]],5.9,altura,ceramica,sombra,.18);
  telhado('corpo lateral',[[9246,5058.4],[9252.1,5062.4],[9243.4,5074.9],[9238.2,5071.5]],5.9,7.3,sombra,ceramica,.23);
  janelas([9269.77,5092.41],[9238.19,5071.51],2,8,5.87);break;
 case 7618:
  prisma('anexo quadrangular',r,null,6.45,'#d5b593','#985d48');
  telhado('anexo quadrangular',r,6.5,altura,'#bc8659','#ae754d',.35);break;
 case 7619:
  prisma('conjunto do extremo oeste',r,null,4.7,'#dec59e','#9a6d59');
  telhado('ala ocidental',[r[1],r[2],r[3],[9150.6,5008.8]],4.72,6.32,'#775f52','#82665a',.12);
  telhado('ala oriental',[r[4],r[5],r[0],[9150.6,5008.8]],4.73,altura,ceramica,sombra,.2);
  janelas(r[0],r[1],1,15,4.65);
 }
}
// Fotos de rua fornecidas em 12/12/2026. Modulação, cotas e paisagismo
// aproximados. As referências em metros são as arestas cadastradas da escola.
 function letreiro(q,texto,x,y,l,h,cor,avanco=.12){
  // Uma faixa por traço, sem fontes nem texturas externas.
  const fonte={G:[15,16,23,17,15],H:[17,17,31,17,17],S:[15,16,14,1,30],A:[14,17,31,17,17],I:[14,4,4,4,14],O:[14,17,17,17,14],
   L:[16,16,16,16,31],E:[31,16,30,16,31],N:[17,25,21,19,17],F:[31,16,30,16,16],
   R:[30,17,30,20,18],V:[17,17,17,10,4],T:[31,4,4,4,4],C:[15,16,16,16,15],M:[17,27,21,17,17]};
  const u=l/(texto.length*6),v=h/5;
  [...texto].forEach((c,i)=>{
   const linhas=fonte[c]||[];
   linhas.forEach((bits,j)=>{
    for(let k=0;k<5;k++)if(bits&(16>>k)){
     let fim=k+1;while(fim<5&&(bits&(16>>fim)))fim++;
     q('inscrição '+texto,cor,x+(i*6+k)*u,x+(i*6+fim)*u,y+(4-j)*v,y+(5-j)*v,avanco);
     k=fim-1;
    }
   });
  });
 }
// O acesso fotografado fica na ala de 20 m que confronta o estacionamento.
// Porta, rampa, varanda e guarda-corpo cabem sob a projeção da cobertura.
function portariaCaliman({r,prisma,face,solo,piso,faixa}){
 const [a,b,c,d]=r,p=local(c,b),L=dist(c,b);
 const azul='#17457e',tinta='#183561',marfim='#f3eee0';
 const base=Math.max(...[.2,L/2,L-.2].map(x=>solo(p(x,0))))+.22;
 const rect=(x,X,z,Z)=>[p(x,z),p(X,z),p(X,Z),p(x,Z)];
 const painel=(nome,cor,x,X,y,Y,z)=>face('detalhe · '+nome,cor,
  [...p(x,z),base+y],[...p(x,z),base+Y],[...p(X,z),base+Y],[...p(X,z),base+y]);
 const corpo=[a,p(L,-2.25),p(0,-2.25),d];
 prisma('salas da portaria',corpo,null,base+3.87,marfim,null);
 prisma('testeira azul',[a,p(L,-.055),p(0,-.055),d],base+3.82,base+4.63,azul,'#ffffff',true);
 letreiro(painel,'FIORAVANTE CALIMAN',L*.24,3.91,L*.6,.62,'#fffdf0',-.004);
 prisma('varanda',rect(.04,L-.04,-2.31,-1.13),null,base+.51,'#bcae92');
 painel('barrado azul',tinta,.02,L-.02,.49,1.52,-2.21);
 for(const x of [1.2,2.48,L-2.4]){
  painel('porta', '#25333c',x,x+1.03,.52,2.78,-2.17);
  painel('placa de porta',azul,x+.19,x+.81,2.84,2.99,-2.17);
 }
 for(const x of [.45,4.23,8,11.75,15.42,19.44])
  prisma('pilares azuis',rect(x-.14,x+.14,-1.38,-1.06),base+.48,base+3.84,azul);
 for(const x of [5,8.69,12.46,15.95]){
  const w=x>15?1.32:2.23;
  painel('janela', '#465156',x,x+w,1.58,2.83,-2.19);
  for(let j=0;j<=14;j++)painel('grade', '#cacac0',x+w*j/14,x+w*j/14+.024,1.55,2.85,-2.16);
  painel('peitoril',marfim,x-.04,x+w+.04,1.55,1.61,-2.14);
 }
 for(let i=0;i<3;i++)prisma('degrau',rect(.2,4.2,-1.14+i*.35,-.79+i*.35),null,base+.51-i*.17,'#c9bda8');
 const h=x=>base+.51*(17.7-x)/13.4;
 const v=(x,z,y=0)=>[...p(x,z),h(x)+y];
 face('piso da rampa','#c7bca6',v(4.3,-1.15),v(17.7,-1.15),v(17.7,-.07),v(4.3,-.07));
 face('lateral da rampa','#a89779',v(4.3,-.07),v(17.7,-.07),[...p(17.7,-.07),base-1],[...p(4.3,-.07),base-1]);
 for(const y of [.75,1])face('corrimão',marfim,v(4.3,-.1,y),v(17.7,-.1,y),v(17.7,-.1,y+.047),v(4.3,-.1,y+.047));
 for(let j=0;j<=7;j++){
  const x=4.3+j*13.4/7;
  prisma('suporte do corrimão',rect(x-.025,x+.025,-.13,-.07),h(x)-.01,h(x)+1.05,marfim);
 }
 for(let i=0;i<6;i++)faixa('vagas da escola',p(2+i*2.55,5),p(2+i*2.55,9.5),.1,'#ebcc65');
}
function frenteCaliman({r,prisma,face,altura,solo,piso,partes},fid){
 const azul='#234e7c',branco='#f2f1e9';
 prisma('bloco escolar',r,null,altura-.29,'#ebece5',null);
 prisma('coroamento',r,altura-.29,altura,'#c3c9c9','#ffffff');
 // Coordenadas horizontais sempre da esquerda para a direita de quem olha.
 function plano(a,b){
  const p=local(a,b);
  return (nome,cor,x,X,y,Y,z=0)=>face(nome,cor,[...p(x,z),y],[...p(x,z),Y],[...p(X,z),Y],[...p(X,z),y]);
 }
 function sala(a,b,n,pisos){
  const q=plano(a,b),passo=dist(a,b)/n;
  for(let i=0;i<n;i++){
   const x=passo*(i+.16),X=passo*(i+.84);
   for(let j=0;j<pisos;j++){
    const y=1.17+j*3.64,Y=y+1.58;
    q('esquadrias',j?'#879e9f':'#43575c',x,X,y,Y,-.042);
    for(let k=0;k<=4;k++){
     const t=x+(X-x)*k/4;
     q('montantes',branco,t-.036,t+.036,y,Y,-.016);
    }
    if(!j)for(let k=1;k<20;k+=2){
     const t=x+(X-x)*k/20;
     q('grades','#8c999c',t-.014,t+.014,y,Y);
    }
    q('peitoris','#b9c2c0',x-.08,X+.08,y-.11,y);
   }
   if(i)q('pilastras frontais',pisos===2?'#548eaa':azul,i*passo-.13,i*passo+.13,.05,3.46);
  }
  q('friso',pisos===2?branco:azul,.01,n*passo-.01,3.4,pisos===2?3.68:4.36,-.024);
  return q;
 }
 if(fid===3408){
  const q=sala(r[5],r[4],7,1);
  // Galeria interna de dois pavimentos voltada para a quadra.
  for(let i=0;i<7;i++){
   const x=i*dist(r[5],r[4])/7;
   q('janela superior','#788d91',x+.6,x+3.15,5.02,6.52,-.042);
   for(let j=0;j<5;j++)q('montantes',branco,x+.6+j*.63,x+.65+j*.63,5.02,6.52,-.014);
   q('pilar azul','#165589',x+.08,x+.38,.02,3.49,-.01);
  }
  q('viga da galeria',branco,.03,dist(r[5],r[4])-.03,3.4,4.46,-.009);
  sala(r[9],r[8],3,1);
  const porta=plano(r[7],r[6]);
  porta('entrada principal','#263d51',.3,5.6,.05,3.22,-.035);
  for(const x of [.3,1.6,2.95,4.3,5.6])porta('montantes',branco,x-.04,x+.04,.06,3.21);
  return;
 }
 sala(r[0],r[3],10,2);
 const lateral=plano(r[3],r[2]);
 letreiro(lateral,'SALESIANOS',1.6,3.47,9.5,.84,'#71888c');
 for(const x of [3.4,6.65]){
  lateral('esquadrias','#434f50',x,x+2.3,1.9,3.05,-.04);
  for(let i=1;i<14;i++)lateral('grades','#c6cece',x+i*.163,x+i*.163+.035,1.9,3.05);
 }
 // Testada do lote 01.03.010.0096.001 e retorno do portão. O acesso
 // interrompe a mureta e cada módulo segue o nível do solo nos dois pés.
 piso('pátio de entrada',[[8947.7,5191],[8958,5181.6],[8963.5,5171.7],[8972.9,5177.2],[8981,5184],[8985.8,5212.2],[8977.9,5221.2],[8965.5,5205.4],[8956,5195.1]],'#b9b4a8');
 const previas=new Set(partes.keys());
 function grade(a,b,n,portao=false){
  const l=dist(a,b),p=local(a,b);
  const v=(x,h)=>[...p(x,0),solo(p(x,0))+h];
  const barra=(x,X,y,Y,cor)=>face(portao?'portão':'gradil',cor,v(x,y),v(x,Y),v(X,Y),v(X,y));
  for(let i=0;i<n;i++){
   const x=l*i/n,X=l*(i+1)/n,y=portao?.21:.61;
   if(!portao)barra(x,X,-.08,.61,'#888b82');
   for(const h of [y,1.92])barra(x,X,h,h+.055,azul);
   for(let k=1;k<20;k++){
    const t=x+(X-x)*k/20;
    barra(t-.012,t+.012,y+.055,1.92,k===10?azul:'#6a7981');
   }
   barra(x,x+(portao?.06:.16),y,2.02,portao?azul:branco);
  }
 }
 grade([8919.2,5145.7],[8937.7,5156.2],7);
 grade([8937.7,5156.2],[8950.1,5163.6],5);
 grade([8950.1,5163.6],[8963.5,5171.7],5);
 grade([8963.5,5171.7],[8964.4,5176.5],2);
 grade([8964.4,5176.5],[8962,5181],2);
 grade([8962,5181],[8969.8,5184.4],2,true);
 grade([8969.8,5184.4],[8977.5,5187],3);
 const a=[8975.8,5186.3],b=[8970.6,5184.7],placa=plano(a,b),y=solo(a);
 placa('placa escolar',azul,0,5.4,y+2,y+4.2);
 letreiro(placa,'FIORAVANTE CALIMAN',.15,y+2.32,5.1,.4,branco,.035);
 for(const x of [.2,5.1])placa('suportes',branco,x,x+.11,y,y+2);
 for(const [chave,parte] of partes)if(!previas.has(chave))parte.externa=true;
}
function escola(m,fid){
 if(fid===3403)return portariaCaliman(m);
 const {r,prisma,piso,faixa,abobada,janelas,altura}=m;
 if(fid===3404||fid===3408)return frenteCaliman(m,fid);
 if(fid===3407){
  // Eixo longitudinal da quadra conforme ortofoto. Na fotografia interna
  // a galeria lateral fica sob água reta, separada da nave por uma fresta.
  const {face}=m,localG=local([8859.28,5184.59],[8895.84,5155.06]);
  const L=47,W=28,beiral=7.85,parede='#e3d6c2',aco='#59626b';
  const pt=(x,z,h)=>[...localG(x,z),h];
  const ret=(x,z,X,Z)=>[localG(x,z),localG(X,z),localG(X,Z),localG(x,Z)];
  prisma('ginásio',ret(0,0,L,35),null,4.7,parede,null);
  prisma('ala do ginásio',ret(0,35,12.25,61.6),null,5,'#d6d2c4','#ffffff');
  prisma('passagem coberta',ret(12,35,24.15,37.5),null,4.7,parede,'#ffffff');
  face('galeria lateral','#ffffff',pt(0,W,7.28),pt(0,35,6.73),pt(L,35,6.73),pt(L,W,7.28));
  // Faixas de elementos vazados, com aberturas reais entre os montantes.
  function painel(v,nome,cor,a,b,h,H){
   face(nome,cor,v(a,h),v(a,H),v(b,H),v(b,h));
  }
  function vazados(v,a,b,h,H,modulos,cor){
   const passo=(b-a)/modulos;
   for(let i=0;i<=modulos;i++){
    const x=a+i*passo,w=i%6===0?.105:.038;
    painel(v,'cobogós',cor,Math.max(a,x-w),Math.min(b,x+w),h,H);
   }
   for(let i=1;i<5;i++){
    const y=h+i*(H-h)/5;
    painel(v,'fiadas vazadas',cor,a,b,y-.038,y+.038);
   }
  }
  for(const z of [0,35]){
   const v=(x,y)=>pt(x,z,y),alto=z===0?beiral:6.73;
   vazados(v,0,L,4.7,5.91,126,'#ae715a');
   painel(v,'cinta superior',parede,0,L,5.91,alto);
  }
  const arco=t=>beiral+4*(altura-beiral)*t*(1-t);
  for(const x of [0,L]){
   const v=(z,y)=>pt(x,z,y);
   vazados(v,0,35,4.7,5.91,96,'#c6ac8c');
   painel(v,'empena',parede,0,W,5.91,beiral);
   face('empena lateral',parede,v(W,5.91),v(W,7.28),v(35,6.73),v(35,5.91));
   vazados(v,6,22,beiral,beiral+1.1,54,'#ccb599');
   for(let i=0;i<28;i++){
    const h=i>=6&&i<22?beiral+1.1:beiral;
    face('empena curva',parede,v(i,h),v(i,arco(i/W)),v(i+1,arco((i+1)/W)),v(i+1,h));
   }
  }
  // Sete faixas visíveis na ortofoto. Perfis e desníveis estimados.
  function telha(x,X,dy,nome,cor){
   const v=(u,z)=>pt(u,z,arco(z/W)+dy);
   for(let j=0;j<28;j++)face(nome,cor,v(x,j),v(x,j+1),v(X,j+1),v(X,j));
  }
  telha(0,L,0,'cobertura do ginásio','#ffffff');
  for(let i=1;i<8;i++){
   const x=L*i/8;
   telha(x-.30,x+.30,.065,'detalhe · claraboias','#dee8ec');
   for(const d of [-.34,.30])telha(x+d,x+d+.04,.083,'detalhe · nervuras',aco);
   telha(x-.08,x+.08,-.24,'arcos metálicos',aco);
   for(const z of [.16,W])prisma('pilares do arco',ret(x-.09,z-.09,x+.09,z+.09),0,beiral,aco);
  }
  const p=(x,z)=>localG(17+x,40+z);
  piso('quadra descoberta',[p(-2,-2),p(34,-2),p(34,19),p(-2,19)],'#aaa99f');
  const linha=(x,z,X,Z)=>faixa('linhas da quadra',p(x,z),p(X,Z),.085);
  for(const i of [0,16,32])linha(i,0,i,17);
  for(const j of [0,17])linha(0,j,32,j);
  function curva(x,r,a,b){
   const circ=t=>p(x+r*Math.cos(t),8.5+r*Math.sin(t));
   for(let k=0;k<36;k++)faixa('círculos da quadra',circ(a+(b-a)*k/36),circ(a+(b-a)*(k+1)/36),.08);
  }
  curva(16,3.1,0,2*Math.PI);
  for(const s of [-1,1]){
   const x=16+s*16,X=x-s*5.8;
   for(const j of [6.4,10.6])linha(x,j,X,j);
   linha(X,6.4,X,10.6);
   curva(X,2.1,0,2*Math.PI);
   curva(x,7.5,s*Math.PI/2,Math.PI+s*Math.PI/2);
  }
 }else{
  prisma('bloco escolar',r,null,altura-.23,'#ddd9cb','#e6e5df');
  prisma('coroamento',r,altura-.23,altura,'#a2b7b6','#ecece8');
  if(fid===3406)janelas(r[0],r[1],1,5,altura);
 }
}
const postos={
 4346:{nome:'VNI',eixo:[[9305.3,6024.6],[9321.2,6027.6]],medida:[16.2,12.7],
  faixa:'#97aab4',telha:'#a9bbc6',ilhas:[[4,6],[12,6]],patio:[[9296,6021.5],[9329,6027.4],[9326,6042],[9295,6040]]},
 5441:{nome:'Rota 262',eixo:[[6673.4,5416.7],[6692.4,5408]],medida:[20.9,19],
  faixa:'#bfc2bd',telha:'#dfddd7',ilhas:[[5,5.3],[15.6,5.3],[5,14.3],[15.6,14.3]],
  patio:[[6656,5415],[6695,5404],[6714.2,5425],[6664,5446]]},
 7515:{nome:'Imigrante',eixo:[[7213.6,5291.4],[7238.5,5279.8]],medida:[27.5,17.5],faixa:'#6b7276',telha:'#ededeb',ilhas:[[6,4],[6,13],[20,3.45]],
  patio:[[7197,5290.7],[7255,5265],[7261,5288.6],[7220,5306.8],[7210,5305.5]]},
 6809:{nome:'Venturim',eixo:[revisoes[6809][3],revisoes[6809][0]],medida:[21,31],
  faixa:'#8c9496',telha:'#b1ac9d',ilhas:[[5,5.5],[15.5,5.5],[5,15.5],[15.5,15.5],[5,25.5],[15.5,25.5]],
  patio:[[2984,6289],[3038,6293],[3034,6330],[2981,6326]]},
 1190:{nome:'Mieis',eixo:[[14401.6,14921.2],[14418.6,14916.5]],medida:[17.6,19.9],
  faixa:'#d4ae5d',telha:'#a4856e',ilhas:[[4.6,6],[13,6],[4.6,14],[13,14]],
  patio:[[14395,14912],[14430,14910],[14433,14949],[14404,14951]]},
 7621:{nome:'Caliman',eixo:revisoes[7621].slice(1,3),medida:[16.5,20.7],faixa:'#91999a',telha:'#c2c6c6',ilhas:[[4,6],[12,6],[4,15],[12,15]]}
};
function posto({r,altura,prisma,piso,face,solo},fid){
 const dados=postos[fid],a=dados.eixo[0],b=dados.eixo[1];
 const ux=(b[0]-a[0])/dist(a,b),uz=(b[1]-a[1])/dist(a,b);
 const U=r.map(([x,z])=>(x-a[0])*ux+(z-a[1])*uz),V=r.map(([x,z])=>(z-a[1])*ux-(x-a[0])*uz);
 const xmin=Math.min(...U),ymin=Math.min(...V),w=Math.max(...U)-xmin,h=Math.max(...V)-ymin;
 const q=local(a,b),p=(u,v)=>q(xmin+u*w/dados.medida[0],ymin+v*h/dados.medida[1]);
 if(dados.patio)piso('área de circulação',dados.patio,'#aba9a3');
 piso('abastecimento',r,'#c3c0b7',.19,true);
 prisma('testeira',r,altura-.8,altura-.18,dados.faixa,null,true);
 prisma('cobertura metálica',r,altura-.18,altura,'#d7d7d0',dados.telha);
 const ret=(u,v,a,b)=>[p(u-a,v-b),p(u+a,v-b),p(u+a,v+b),p(u-a,v+b)];
 for(const [u,v] of dados.ilhas){
  const y=solo(p(u,v))+.24;
  prisma('ilha estimada',ret(u,v,.74,2.3),null,y+.14,'#aeaaa1','#dfdacf');
  prisma('apoio estimado',ret(u,v,.23,.28),y+.14,altura-.8,'#d3d3ce');
  for(const s of [v-1.23,v+1.23]){
   prisma('bomba estimada',ret(u,s,.38,.43),y+.14,y+1.74,'#d5d7d7','#e9e9e4');
   prisma('painel estimado',ret(u,s,.41,.34),y+1.19,y+1.55,'#48565a');
   prisma('coroamento da bomba',ret(u,s,.41,.45),y+1.6,y+1.74,dados.faixa);
   for(const du of [-.39,.39]){
    prisma('visor da bomba',ret(u+du,s,.036,.21),y+1.29,y+1.47,'#9db6af');
    prisma('dispositivo lateral',ret(u+du,s-.33,.044,.05),y+.59,y+1.21,'#474e4f');
   }
  }
 }
 // Padrão dos módulos solares, cumeeiras e juntas conforme leitura das coberturas.
 const faixa=(x,z,X,Z,color,h=.06)=>face('detalhe da cobertura',color,...[p(x,z),p(x,Z),p(X,Z),p(X,z)].map(a=>[...a,altura+h]));
 if(fid===6809){
  for(const [inicio,colunas,linha] of [[.5,2,16],[3.2,6,0],[10.4,6,0],[17.7,2,0]])
   for(let i=0;i<colunas;i++)for(let j=linha;j<27;j++){
    const x=inicio+i*1.1,z=.93+j*1.09;
    faixa(x,z,x+1.03,z+1.02,'#344664');
   }
 }else if(fid===1190){
  for(let j=0;j<22;j++)faixa(.24,.36+j*.88,17.1,.52+j*.88,'#c3ac91');
  faixa(8,0,8.71,19.7,'#c9beb1',.11);
 }else if(fid===4346)faixa(.06,6.39,16,6.53,'#7e898e');
 else if(fid===5441)for(const i of [3,17.3])faixa(i,.24,i+.15,18.7,'#aeafa9');
 else if(fid===7515)faixa(1,3.45,26.9,3.56,'#c3c4c2');
}

// Coordenadas da fachada voltada à via, subdivisão estimada dos vãos e entrada.
// Cada referência aponta para uma aresta existente, mesmo com vértices revistos.
const avenida='Edifício da Avenida Lorenzo Zandonadi, ';
const frentes={
 // nome, pisos, fundo, acabamento, [x,z,vãos,porta (0 = sem acesso)] por frente
 206:['Padaria Bel Pan',2,'#ece0ca','#935d43',[[8656,4902,3,2],[8659,4886,6,0],[8667,4895,6,0]]],
 2132:[avenida+'128',6,'#dedbd4','#737c82',[[8670,4772,3,2],[8677,4768,4,0]]],
 2166:[avenida+'162',5,'#eee6da','#a07864',[[8675,4739,4,3],[8685,4746,7,0]]],
 2167:[avenida+'174',4,'#e0e0d8','#627476',[[8677,4726,3,1]]],
 2168:[avenida+'200 · ala sul',4,'#ece9e2','#8b715d',[[8678,4715,3,2]]],
 2169:[avenida+'200 · ala norte',3,'#ece9e2','#8b715d',[[8680,4704,5,3],[8690,4698,6,0]]],
 2220:[avenida+'151',4,'#f5ead4','#986850',[[8657,4746,3,2],[8649,4751,5,0]]],
 2221:[avenida+'161 e 165',4,'#dadcdb','#677a8c',[[8658,4736,3,1]]],
 2223:[avenida+'175',2,'#ded5c4','#985641',[[8661,4719,2,2],[8654,4717,5,0]]],
 2226:['Farmácias Pague Fácil · Vila Betânia',3,'#f0efed','#a44847',[[8663,4699,3,2],[8657,4704,3,0]]],
 2228:['Hortifruti e Supermercado Codesso',2,'#f3ead3','#487561',[[8665,4686,4,2],[8662,4680,2,0],[8656,4680,2,0]]],
 2236:['Supermercado Pagotto · Vila Betânia',3,'#f1ede3','#9d4d3d',[[8654,4772,3,2],[8643,4765,7,0]]],
 2413:['Anexo da Igreja Santa Teresinha',2,'#f4eddd','#ad8567',[[8433,4471,5,1]]],
 3097:['Caixa Econômica Federal',5,'#e8e6df','#335f87',[[9194,5425,6,2]]],
 2820:['Multi Show Supermercado',2,'#eddcc6','#8d5847',[[8792,5074,6,4],[8796,5087,4,0]]],
 2886:['Supermercado Nutribem',2,'#ebebd9','#59785b',[[8779,5067,3,2]]],
 1911:['Restaurante Natureba',3,'#f0e0c4','#676e4c',[[9342,5516,4,3]]],
 1809:['Hotel Canal · esquina',4,'#e7dcca','#785144',[[9363,5563,1,0],[9362,5560,1,0],[9369,5562,4,0]]],
 1810:['Hotel Canal · ala sul',4,'#e7dcca','#785144',[[9360,5558,2,0]]],
 1812:['Hotel Canal · acesso',4,'#e7dcca','#785144',[[9359,5555,1,1]]],
 1823:['Hotel Canal · ala norte',3,'#e7dcca','#785144',[[9355,5549,4,0]]]
};
function fachada({r,solo,face},lados,topo,pisos,acabamento,id){
 const igreja=id===2412,hotel=[1809,1810,1812,1823].includes(id);
 const cortina=[2167,2221,3097].includes(id),lojão=[2228,2236,2820,2886].includes(id);
 const guardaCorpo=[2132,2166,2220].includes(id);
 const v=area(r)>0?r:r.slice().reverse(),usados=new Set();
 for(const [x,z,n,entrada] of lados){
  let erro=Infinity,ind=-1;
  for(let i=0;i<v.length;i++){
   const a=v[i],b=v[(i+1)%v.length],d=dist(a,b);
   if(d<1.65)continue;
   const t=Math.max(0,Math.min(1,((x-a[0])*(b[0]-a[0])+(z-a[1])*(b[1]-a[1]))/(d*d)));
   const desvio=dist(em(a,b,t),[x,z]);
   if(desvio<erro){erro=desvio;ind=i}
  }
  if(erro>2.6||usados.has(ind))continue;
  usados.add(ind);
  const a=v[ind],b=v[(ind+1)%v.length],p=local(a,b),L=dist(a,b),larg=(L-.32)/n;
  const y=solo(p(L/2,0))+.1,piso=(topo-y-.32)/pisos;
  if(piso<1.8||larg<1)continue;
  function painel(nome,x,X,h,H,cor,recuo){
   const A=p(x,recuo),B=p(X,recuo);
   face('detalhe · '+nome,cor,[...A,h],[...A,H],[...B,H],[...B,h]);
  }
  const perfil='#d9d5cc',metal='#454d50';
  for(let j=0;j<pisos;j++){
   const inicio=y+j*piso,fim=inicio+piso;
   const friso=igreja?.065:j===0&&lojão?.22:cortina?.11:j===0?.14:.055;
   painel('faixa de fachada',.09,L-.09,fim-piso*friso,fim,acabamento,.027);
   painel('friso de laje',.08,L-.08,fim-.055,fim+.035,perfil,.01);
   for(let i=0;i<n;i++){
    const porta=j===0&&entrada===i+1;
    const margem=larg*(igreja&&!entrada?.27:cortina?.045:hotel&&!porta?.21:j===0?.045:lojão?.09:.16);
    const x=.16+i*larg+margem,X=x+larg-2*margem,meio=(x+X)/2;
    const baixo=porta?solo(p(meio,0))+.1:inicio+piso*(igreja?.18:cortina?.04:j===0||guardaCorpo?.105:lojão?.38:.24);
    const alto=fim-piso*(friso+.09),bandeira=alto-(alto-baixo)*.22;
    if(baixo+.4>=alto)continue;
    painel('moldura',x-.055,X+.055,baixo-.035,alto+.062,metal,.052);
    painel(porta?'portas de entrada':'vidraça',x,X,baixo,alto,igreja&&porta?'#805035':igreja?'#46637b':cortina?'#3e6675':hotel?'#586e72':j?'#64818d':'#395461',.039);
    painel('bandeira de vidro',x,X,bandeira,alto,'#9ab3ba',.031);
    painel('caixilho',meio-.032,meio+.032,baixo,alto,perfil,.016);
    painel('travessa',x,X,bandeira-.05,bandeira,perfil,.022);
    if(igreja&&!porta){
     const vitral=(u,h)=>[...p(u,.027),h];
     const v=(bandeira-baixo)/4;
     for(let k=0;k<4;k++){
      const a=baixo+k*v;
      face('detalhe · vitral estimado',k%2?'#92bab1':'#cf9d64',vitral(x,a+v/2),vitral(meio,a+v),vitral(X,a+v/2),vitral(meio,a));
     }
    }else if(guardaCorpo&&j>0){
     painel('guarda-corpo',x-.12,X+.12,baixo+.74,baixo+.8,metal,.004);
     for(let k=0;k<=8;k++){
      const u=x+(X-x)*k/8;
      painel('balaústres',u-.014,u+.014,baixo,baixo+.74,metal,.008);
     }
    }else if(hotel&&j>0&&X-x>1.1){
     painel('folha lateral',x,x+.18,baixo,alto,acabamento,.026);
     painel('folha lateral',X-.18,X,baixo,alto,acabamento,.026);
    }else if(lojão&&j>0){
     for(const u of [meio-(X-x)/4,meio+(X-x)/4])
      painel('divisórias',u-.029,u+.029,baixo,alto,perfil,.017);
    }
    if(porta){
     for(const dx of [-.105,.105])painel('puxadores',meio+dx-.018,meio+dx+.018,baixo+.78,baixo+1.42,'#c0ae86',.008);
    }else{
     painel('peitoril',x-.072,X+.072,baixo-.09,baixo+.015,perfil,.013);
     face('detalhe · pingadeira',perfil,...[p(x-.072,.013),p(x-.072,.062),p(X+.072,.062),p(X+.072,.013)].map(q=>[...q,baixo+.015]));
    }
   }
  }
  for(let i=0;i<=n;i++){
   const u=.16+i*larg;
   const largura=cortina?.046:.085;
   painel('pilares',u-largura,u+largura,solo(p(u,0))-.08,topo-.07,i===0||i===n||cortina?acabamento:perfil,.005);
  }
 }
}
function comercio(m,id){
 const {r,altura:h,prisma,telhado}=m,[,pisos,parede,acento,lados]=frentes[id];
 // Indicações de cumeeira na ortofoto. Tesouras, flechas e alturas aproximadas.
 const aguas={
  206:[[[8653.4,4897.7],[8665.2,4878.9],[8673.7,4884.1],[8661.7,4903]],.94],
  2226:[[[8653.4,4694.3],[8663.3,4695.5],[8662.2,4704.5],[8652.3,4703.2]],.68],
  2228:[[[8653.4,4679.6],[8666.3,4681.2],[8664.5,4694.8],[8651.6,4693.2]],.92],
  2236:[[[8631.6,4763.1],[8654.7,4766.3],[8653.2,4777.3],[8630.1,4773.9]],.83],
  2820:[[r[0],r[1],r[2],[8775.2,5077.4]],1.65],
  3097:[[r[0],r[1],r[2],r[3]],.9],
  1823:[[r[1],r[2],r[3],r[0]],.62]
 }[id];
 const topo=h-(aguas?.[1]||0);
 prisma('alvenaria · '+id,r,null,topo-.21,parede,null);
 prisma('cinta de cobertura',r,topo-.21,topo,acento,'#ffffff');
 if(aguas)telhado('cumeeira',aguas[0],topo+.015,h,'#ffffff','#ffffff',0);
 if(id===2228){
  for(let i=0;i<5;i++){
   const centro=em([8654.9,4681.2],[8664.1,4682.4],i/4);
   const arco=(raio)=>Array.from({length:12},(_,j)=>[centro[0]+raio*Math.cos(j*Math.PI/6),centro[1]+raio*Math.sin(j*Math.PI/6)]);
   prisma('exaustor',arco(.25),topo+.02,topo+.46,'#ffffff');
   prisma('chapéu do exaustor',arco(.36),topo+.46,topo+.59,'#ffffff');
  }
 }
 fachada(m,lados,topo,pisos,acento,id);
}
function santaTeresinha(m){
 const {r,altura:h,prisma,face}=m;
 const beiral=h-2.15;
 prisma('nave triangular',r,null,beiral,'#ecdec6','#ffffff');
 const vertice=[8419,4487,h];
 // O telhado tem três vertentes e o acesso se projeta na direção da praça.
 const cantos=[[8398.8,4494.8],[8424,4471],[8434.6,4502.5]];
 for(let i=0;i<3;i++)face('cobertura triangular','#ffffff',[...cantos[i],beiral+.012],vertice,[...cantos[(i+1)%3],beiral+.012]);
 const p=local([8424.2,4491.8],[8432.2,4488.5]);
 const painel=(a,b,c,d)=>prisma('cruz em relevo',[p(a,b),p(c,b),p(c,d),p(a,d)],beiral+.03,h+.09,'#ffffff');
 painel(-3.7,-.38,4.6,.38);painel(-1.5,-2.98,-.72,-.38);painel(-1.5,.38,-.72,2.98);
 fachada(m,[[8433,4484,3,2],[8427,4476,5,0],[8432,4496,6,0],[8423,4499,7,0],[8409,4496,5,0],[8415,4478,6,0]],beiral,1,'#a67859',2412);
}
const composicoes=new Map();
// A planta 5564 cobre apenas parte da frente. A malha histórica de 60 m
// inclui alas sem projeção correspondente e não pode ser recortada como um único prédio.
function hotelEsmig({r,prisma,face}){
 const a=r[1],b=r[2],L=dist(a,b),p=local(a,b);
 prisma('ala cadastrada',r,null,14,'#a86650','#ffffff');
 const painel=(nome,x,X,y,Y,c,d=.035,e=d)=>face('detalhe · '+nome,c,
  [...p(x,-d),y],[...p(x,-e),Y],[...p(X,-e),Y],[...p(X,-d),y]);
 painel('friso',.02,L-.02,6.6,7.55,'#737983');
 painel('platibanda',.02,L-.02,13.25,13.97,'#654940');
 const vidros=['#53859b','#40788e','#6a9aa6','#345a70'];
 for(let i=0;i<16;i++){
  const x=.06+i*(L-.12)/16,X=x+(L-.12)/16;
  const eixo=i<4;
  if(eixo)painel('cortina de vidro',x,X,3.45,13.99,'#244450',.028);
  for(let j=0;j<4;j++){
   const y=[.45,4.2,8.05,11.25][j],Y=[3.28,5.92,9.58,12.88][j];
   if(!eixo&&j>0&&[6,10,13].includes(i))continue;
   painel('caixilho',x,X,y,Y,'#314752',.022);
   const aberto=j>=2&&[1,4,8,12,15].includes(i);
   painel('vidro',x+.045,X-.045,y+.05,Y-.05,vidros[(i+j)%4],.004,aberto?.019:.004);
   if(!j)painel('bandeira',x,X,2.46,2.52,'#cbccc4',.002);
  }
  if(eixo)for(const [y,Y] of [[3.5,4.18],[5.95,8],[9.62,11.2],[12.92,13.96]])
   painel('espelho',x+.025,X-.025,y,Y,'#5894ad',.01);
 }
 const escrita=(nome,cor,x,X,y,Y)=>painel(nome,x,X,y,Y,cor,.001);
 letreiro(escrita,'ESMIG',.45,6.77,4.3,.94,'#f1eee3');
 letreiro(escrita,'HOTEL',1.1,9.8,3,.59,'#f1eee3');
 painel('marquise',.03,L-.03,3.31,3.48,'#c5c6be',.002);
}
function pistaEsmig({r,piso,face,prisma,solo}){
 piso('pista sob a cobertura',r,'#bab6ac',.344,true);
 const a=r.find(q=>q[1]===Math.max(...r.map(t=>t[1]))),b=r.find(q=>q[0]===Math.max(...r.map(t=>t[0])));
 const p=local(a,b);
 // Centros dos seis apoios do modelo municipal. A cota da pista varia por ilha.
 for(const [x,z] of [[8940.6,5058.9],[8947,5062.6],[8946.1,5049.5],[8952.4,5053.2],[8951.6,5040.1],[8957.9,5043.8]]){
  const q=local([x,z],[x+1,z-1.72]),h=solo([x,z])+.46;
  const caixa=(i,j,u,v)=>[q(i-u,j-v),q(i+u,j-v),q(i+u,j+v),q(i-u,j+v)];
  prisma('ilha de abastecimento',caixa(0,0,2.1,.66),null,h,'#655f56','#928f88');
  prisma('apoio',caixa(0,0,.23,.24),h,6.2,'#eeeae2');
  for(const i of [-1.18,1.18]){
   prisma('bomba',caixa(i,0,.44,.33),h,h+1.85,'#e5e3d9');
   prisma('painel azul',caixa(i,0,.45,.34),h+.12,h+.94,'#22638d');
   prisma('visor digital',caixa(i,0,.46,.35),h+1.12,h+1.52,'#31444a');
   prisma('faixa amarela',caixa(i,0,.46,.35),h+1.63,h+1.8,'#eda91c');
   for(const j of [-.55,.55])prisma('mangueira',caixa(i+j,0,.035,.05),h+.18,h+1.43,'#323439');
  }
 }
 for(const x of [3,9,15,21,27])for(const z of [3,8,13]){
  const ret=(u,v)=>[...p(x+u,-z+v),6.18];
  face('luminária','#fff5d6',ret(-.45,-.26),ret(.45,-.26),ret(.45,.26),ret(-.45,.26));
 }
 for(const x of [3,15,27]){
  const box=(u,v)=>[p(x-u,-v),p(x+u,-v),p(x+u,-v-.1),p(x-u,-v-.1)];
  prisma('suporte de identificação',box(.87,.04),5.96,7.28,'#eeeae1');
  const pt=(u,h)=>[...p(x+u,-.015),h];
  const concha=(s,c,d)=>{
   const arco=Array.from({length:13},(_,i)=>[...p(x+s*.54*Math.cos(i*Math.PI/12),-d),6.57+s*.5*Math.sin(i*Math.PI/12)]);
   face('detalhe · concha',c,[...p(x-s*.32,-d),6.57-s*.36],[...p(x+s*.32,-d),6.57-s*.36],...arco);
  };
  concha(1,'#be3025',.03);concha(.81,'#ffba24',.02);
  for(let i=-2;i<=2;i++)face('detalhe · raios','#bc362a',pt(0,6.31),pt(i*.17-.023,6.96-.07*Math.abs(i)),pt(i*.17+.023,6.96-.07*Math.abs(i)));
 }
}
function conjunto(ids,nome,desenhar,nota){
 for(const id of ids)composicoes.set(id,{nome,desenhar,nota});
}
for(const [id,[nome]] of Object.entries(frentes)){
 conjunto([Number(id)],nome,comercio,'Perfil da fachada, pavimentos, vãos, entradas, materiais e inclinações estimados. Ocupação atual a confirmar.');
}
conjunto([5564],'Hotel Esmig · ala parcial',hotelEsmig,'Foto fornecida em 12/12/2026. Modulação e altura estimadas. Torre e demais alas sem projeção confirmada.');
conjunto([2412],'Igreja Santa Teresinha · Vila Betânia',santaTeresinha,'Planta triangular e cruz identificadas na ortofoto. Relevo, proporções verticais e esquadrias estimados.');
conjunto([3295],'Prefeitura e Câmara Municipal',prefeitura,'Jardim e lanternim restituídos. Cotas superiores aproximadas.');
conjunto([2043],'Matriz São Pedro Apóstolo',matriz,'Nave, galeria arqueada e adro. Inclinação, esquadrias, degraus e flecha estimados.');
conjunto([2883],'Fórum Desembargador José Vieira Coelho',forum,'A ortofoto aparenta uma cobertura maior. Galeria, alas e acesso contidos na planta vigente. Alturas parciais e esquadrias estimadas.');
conjunto([3809],'Hospital Padre Máximo',hospital,'Corpo principal, ala sudoeste e acesso. Esquadrias, beirais, pilares e subdivisão das vagas estimados. A emergência não foi identificada.');
conjunto([3810,3811],'Complexo de saúde',anexoSaude,'Bloco independente. Ocupação não confirmada. Níveis e vãos estimados.');
conjunto([5886,5887,5888,5889,5890,5891,7618,7619],'Polentão · histórico',conjuntoPolenta,'Conjunto anterior à reconstrução em 2026. Cores, vãos e inclinações estimados. Arquibancadas pendentes.');
conjunto([3403,3404,3406,3407,3408],'EEEFM Fioravante Caliman',escola,'Ginásio, alas, pátio e quadra. Vãos, perfil da abóbada e dimensões da sinalização estimados.');
for(const [id,dados] of Object.entries(postos)){
 const ressalva=id==='6809'?'Deslocamento sistemático da ortofoto. Implantação pelo cadastro revisto. ':id==='7621'?'Ortofoto anterior à construção. Divergência de numeração. Implantação provisória pelo cadastro revisto e ANP. ':'Cobertura confrontada com a ortofoto. ';
 conjunto([Number(id)],'Posto '+dados.nome,posto,ressalva+'Pilares, altura de testeira, ilhas, bombas e materiais estimados.');
}
// Assinaturas da versão 5.4 para impedir a aplicação das peças numa reexportação
// com FIDs reciclados. A comparação de todos os lados vem depois da triagem.
const assinatura={
 206:[8653.6,4879.2,292],2132:[8669.6,4767.8,122],2166:[8674.3,4733,265],2167:[8676,4720.8,266],
 2168:[8677.6,4710.5,229],2169:[8679,4697.1,272],2220:[8641.9,4738.7,168],2221:[8645.5,4729.8,109],
 2223:[8638.9,4714.5,164],2226:[8652.3,4694.3,90],2228:[8651.6,4679.6,171],2236:[8630.1,4763.1,256],
 2412:[8400.4,4471,559],2413:[8425.7,4463.6,87],2820:[8770.3,5067,404],2886:[8754.7,5065.5,232],
 3097:[9176,5416.9,291],1809:[9361.4,5547.3,107],1810:[9359.3,5549.9,53],1812:[9358.3,5550.1,15],
 1823:[9353.3,5533.4,244],1911:[9338.7,5500.6,275],
 3295:[9124.5,5336.9,562],2043:[9225,5293.5,2301],2883:[8691.3,5025.5,198],
 3809:[8876.5,4389.6,1840],3810:[8912.5,4386.3,251],3811:[8842.3,4376.8,290],
 5886:[9282,4997.3,7661],5887:[9335.1,4997.9,298],5888:[9258.6,4990.4,245],
 5889:[9218,4995.7,604],5890:[9194.2,5007.6,382],5891:[9236.1,5056.1,500],
 7618:[9318,5001.4,225],7619:[9120,4978.7,1128],3403:[8959.2,5205.4,161],
 3404:[8921.3,5151,514],3406:[8900.6,5145.9,221],3407:[8859.3,5157.6,1970],
 3408:[8900.7,5195.6,754],4346:[9312.1,6030.8,100],7515:[7213.6,5279.8,331],
 5441:[6668.6,5412.1,364],6809:[2994.6,6291.1,552],1190:[14405.1,14916.1,384],
 7621:[9328.8,7448.2,198]
};
// As janelas térreas dos blocos do IFES tinham um peitoril uniforme em relação
// à cota média do perímetro. O DEM sobe até o vidro em algumas fachadas.
// Conservar o alinhamento por parede e mover juntos quadro, vidro e caixilhos.
function janelasDoCampus({r,solo,altura},pecas){
 const quadro=pecas.find(p=>p.color==='#dee2da');
 if(!quadro)return pecas;
 const cotas=[...new Set(quadro.tri.filter((v,i)=>i%3===2))].sort((a,b)=>a-b);
 const [peitoril,verga,proximo=altura]=cotas;
 if(!(verga>peitoril))return pecas;
 function parede(t,i){
  const x=(t[i]+t[i+3]+t[i+6])/3,z=(t[i+1]+t[i+4]+t[i+7])/3;
  let lado=0,menor=Infinity;
  for(let k=0;k<r.length;k++){
   const a=r[k],b=r[(k+1)%r.length],dx=b[0]-a[0],dz=b[1]-a[1];
   const u=Math.max(0,Math.min(1,((x-a[0])*dx+(z-a[1])*dz)/(dx*dx+dz*dz)));
   const d=(x-a[0]-u*dx)**2+(z-a[1]-u*dz)**2;
   if(d<menor){menor=d;lado=k}
  }
  return lado;
 }
 const niveis=r.map(()=>peitoril),q=quadro.tri;
 for(let i=0;i<q.length;i+=9){
  if(q[i+2]>verga)continue;
  const lado=parede(q,i);
  for(let j=i;j<i+9;j+=3)niveis[lado]=Math.max(niveis[lado],solo([q[j],q[j+1]])+.36);
 }
 if(niveis.every(h=>h===peitoril))return pecas;
 return pecas.map(p=>{
  if(!['#dee2da','#82a6a1','#668183','#b7c8bd'].includes(p.color))return p;
  const tri=p.tri.slice();
  for(let i=0;i<tri.length;i+=9){
   if(tri[i+2]>verga)continue;
   const y=niveis[parede(tri,i)],limite=proximo-.28;
   const base=Math.min(y,limite-.45),topo=Math.min(limite,base+verga-peitoril);
   for(let j=i+2;j<i+9;j+=3)tri[j]=base+(tri[j]-peitoril)*(topo-base)/(verga-peitoril);
  }
  return {...p,tri};
 });
}
// Lista positiva por referência fotográfica individual da base municipal.
// Uma correspondência de contorno, sozinha, nunca libera uma fachada.
const referencias=new Set([3403,3407,3404,3408,5564,2043,3295,3121,3122,3331,3332,3333,3334,3335,3336,3337,3338,
 7627,7628,7629,7630,7631,7632,7633,2116,2207,2208,2209,2210,2211,2212,2213,2214,
 7872,7873,3355,3356,3705,3706,3707,3719]);
function preparar(data,linhas,terreno,THREE=raiz.THREE,gridAxis,somenteEstudo=false){
 const anteriores=data.landmarks||{};
 if(Math.abs(data.ox-268305.43)>.001||Math.abs(data.oy-7755933.6)>.001||!THREE?.ShapeUtils)return {};
 const saida=Object.create(null),grade=new Map(),repetidos=new Set(),vistos=new Set();
 const canto=r=>r.reduce(([x,z],p)=>[Math.min(x,p[0]),Math.min(z,p[1])],[Infinity,Infinity]);
 for(const row of linhas){
  if(row[3]?.length!==1||row[3][0].length<3)continue;
  const [x,z]=canto(row[3][0]),k=Math.floor(x/16)+65536*Math.floor(z/16);
  if(!grade.has(k))grade.set(k,[]);
  grade.get(k).push(row);
  if(vistos.has(row[0]))repetidos.add(row[0]);vistos.add(row[0]);
 }
 for(const [original,h,origem,aneis] of data.buildings){
  if(!somenteEstudo&&(!referencias.has(original)||(!anteriores[original]&&!composicoes.has(original))||origem==='Restituição visual'))continue;
  const modelo=anteriores[original],composicao=composicoes.get(original);
  if(!(modelo||composicao)||aneis.length!==1||!(h>0))continue;
  const inicial=abrir(aneis[0]),[x,z]=canto(inicial),controle=assinatura[original];
  // Restituições são anexadas literalmente pelo adaptador. O Alpes Hotel é
  // multiparte e todas as suas partes pertencem a uma única malha selecionável.
  if(modelo&&origem==='Restituição visual'){
   if(!saida[original]&&linhas.some(row=>row[0]===original&&row[2]===origem&&row[3]===aneis))
    saida[original]={...modelo,fidOriginal:original,altura:h,anel:anel(inicial),parts:coberturasBrancas(modelo.parts,h)};
   continue;
  }
  if(controle&&(Math.abs(x-controle[0])>.12||Math.abs(z-controle[1])>.12||Math.abs(Math.abs(area(inicial))-controle[2])>1))continue;
  const candidatas=new Set();
  for(const prova of [inicial,revisoes[original]].filter(Boolean)){
   const [a,b]=canto(prova),cx=Math.floor(a/16),cz=Math.floor(b/16);
   for(let i=cx-1;i<=cx+1;i++)for(let j=cz-1;j<=cz+1;j++){
    for(const row of grade.get(i+65536*j)||[]){
     if(repetidos.has(row[0]))continue;
     const [u,v]=canto(row[3][0]),tol=prova===inicial?(modelo?1.2:.45):.16;
     if(Math.abs(a-u)<=tol&&Math.abs(b-v)<=tol&&compativel(row[3][0],prova,tol))candidatas.add(row);
    }
   }
  }
  if(candidatas.size!==1)continue;
  const [row]=candidatas,fid=row[0];
  const planta=alinhar(row[3][0],inicial),m=oficina(THREE,planta,h,terreno,gridAxis);
  let existentes=(modelo?.parts||[]).filter(p=>original!==5886||p.color!=='#a5a4a0');
  // A nave está no platô da entrada, acima da galeria posterior. A cota
  // média do conjunto chegava a enterrar a porta principal por inteiro.
  if(original===2043){
   m.nivelNave=Math.max(0,m.solo([9257.4,5357.4]));
   existentes=existentes.map(p=>['#c6c8be','#e4ddcd'].includes(p.color)?p:
    {...p,nivel:m.nivelNave,tri:p.tri.map((v,i)=>i%3===2?v+m.nivelNave:v)});
  }
  if(original>=7627&&original<=7631)existentes=janelasDoCampus(m,existentes);
  if(raiz.DetalhesVNI?.perimCenter?.(m,original))existentes=[];
  if(raiz.DetalhesVNI?.comercialEsmig?.(m,original))existentes=[];
  if(original===5564)existentes=[];
  if(original===2116){
   pistaEsmig(m);
   existentes=existentes.filter(p=>['#eeece0','#d6d9cf','#ebba42','#be4536'].includes(p.color)).map(p=>({...p,color:({'#ebba42':'#ffb419','#be4536':'#ce3021','#d2a536':'#176491'})[p.color]||p.color}));
  }
  m.embasamento(existentes);
  if(!postos[original]&&original!==5886&&original!==2116)m.piso('implantação cadastral',planta,'#a59d90',.07,true);
  composicao?.desenhar(m,original);
  raiz.DetalhesVNI?.compor({...m,inicial},original);
  const estimativa=[...m.partes.values()].some(p=>p.nome.startsWith('detalhe · '))?
   'Caixilhos, vitrais, pilares, portas, tirantes e cores acrescentados são estimativas visuais.':'';
  const parts=coberturasBrancas(ajustarPecas(THREE,planta,[...existentes,...m.partes.values()].filter(p=>p.tri.length)),h);
  if(!parts.length)continue;
  if(!composicao){
   saida[fid]={...modelo,nota:[modelo.nota,estimativa].filter(Boolean).join(' '),fidOriginal:original,altura:h,anel:anel(row[3][0]),parts};continue;
  }
  saida[fid]={fidOriginal:original,nome:composicao.nome,anel:anel(row[3][0]),altura:h,parts,
   nota:[modelo?.nota,composicao.nota,estimativa].filter(Boolean).join(' '),
   fonte:'PMVNI · cadastro e ortofotos municipais',levantamento:'2026-12-12',
   confianca:{posicao:original===7621?'baixa':postos[original]||original===2883?'média':'alta',
    altura:'média',geometria:'média',materiais:'baixa',cobertura:original===7621?'baixa':'média'}};
 }
 return saida;
}
raiz.MarcosVNI=Object.freeze({preparar,temReferencia:id=>referencias.has(id)});
})(globalThis);
