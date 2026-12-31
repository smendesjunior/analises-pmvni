import * as pdfjs from './pdfjs/build/pdf.min.mjs';
pdfjs.GlobalWorkerOptions.workerSrc = './pdfjs/build/pdf.worker.min.mjs';

const $ = id => document.getElementById(id);
const scroll = $('scroll'), svg = $('marks'), host = window.chrome.webview;
const clamp = (x,lo,hi) => Math.max(lo,Math.min(x,hi));
const dist = (a,b) => Math.hypot(a[0]-b[0],a[1]-b[1]);
const bounds = pts => {
  const x=pts.map(p=>p[0]), y=pts.map(p=>p[1]);
  return [Math.min(...x),Math.min(...y),Math.max(...x),Math.max(...y)];
};
const box = ([x,y,r,b]) => [[x,y],[r,y],[r,b],[x,b]];
const inside = ([x,y],[l,t,r,b]) => x>=l && y>=t && x<=r && y<=b;
const fmt = n => n.toLocaleString('pt-BR',{maximumFractionDigits:3});
const label = i => String.fromCharCode(65+i);
const send = (type,data={}) => host.postMessage({type,key,...data});
const note = text => send('note',{text});
const fail = e => note(e.message||String(e));
const run = f => (...args) => Promise.resolve().then(()=>f(...args)).catch(fail);
const pressed = (id,on) => $(id).setAttribute('aria-pressed',String(on));
const onClick = (id,f) => $(id).onclick=run(()=>active?.doc && f());
const canvas = () => document.createElement('canvas');
const release = c => { c.width=c.height=0; };
function swap(id,c){
  const old=$(id);
  old.replaceWith(c);
  c.id=id;
  release(old);
}

let key='', main, reference, pendingReference, active, pg, vp, renderId=0, pageTask, detailTask, detailTimer;
let items=[], tool='Retângulo', template, multi=false, snap=false, points=[], gesture, space=false, snapped;
let pendingScale, vertices=[], snapId=0, searchId=0, thumbObserver, comparison;
const captures = new Map(), thumbJobs = new Map();
const origin = d => d.id ? {reference:d.id,filename:d.filename} : {};
const here = i => (i.reference||'')===active.id && i.page===active.page;
const map = (p,v=vp) => v.convertToViewportPoint(...p);
const toPdf = (x,y) => {
  const r=svg.getBoundingClientRect();
  return vp.convertToPdfPoint(clamp(x-r.left,0,vp.width),clamp(y-r.top,0,vp.height));
};
const pageScale = () => vp.scale * pg.userUnit;
function source(item){
  if (!item.reference) return main;
  if (item.reference!==reference?.id || !reference.doc)
    throw Error('Reabra como referência a mesma versão de '+(item.filename||'seu segundo PDF')+' para rever esta evidência.');
  return reference;
}
function documentState(id,filename,url){
  const base=location.origin+'/pdfjs/';
  const loading=pdfjs.getDocument({url,standardFontDataUrl:base+'standard_fonts/',cMapUrl:base+'cmaps/',
    cMapPacked:true,wasmUrl:base+'wasm/',isEvalSupported:false});
  return {id,filename,loading,page:1,turn:0,zoom:1,fit:'',scales:[],recent:new Map(),
    query:'',matches:[],hit:-1};
}
async function getPage(d,n){
  const p=await d.doc.getPage(n);
  d.recent.delete(n);
  d.recent.set(n,p);
  // PDF.js retém as listas de operações até a limpeza explícita.
  if (d.recent.size>6){
    const [k,old]=d.recent.entries().next().value;
    d.recent.delete(k);
    if (old!==pg) old.cleanup();
  }
  return p;
}
function stopView(){
  renderId++;
  searchId++;
  snapId++;
  stopDraw();
  stopThumbnails();
  $('thumbs').replaceChildren();
  release($('sheet'));
  $('warning').close();
  $('compare').close();
  for (const job of captures.values()) job.abort();
  pg=vp=pendingScale=null;
  cancelGesture();
}
function dispose(d){
  d?.loading.destroy().catch(()=>{});
}
async function open(m){
  stopView();
  dispose(main);
  dispose(reference);
  dispose(pendingReference);
  active=main=reference=pendingReference=null;
  key=m.key;
  items=[];
  multi=snap=false;
  tool='Retângulo';
  $('documents').hidden=true;
  $('page').hidden=true;
  const d=main=documentState('',m.filename,location.origin+'/doc/'+key);
  try{
    d.doc=await d.loading.promise;
    if (d!==main) return;
    await activate(d);
    if (d===main) { sync(); send('opened'); }
  }catch(e){
    if (d!==main) return;
    stopView();
    dispose(d);
    main=active=null;
    throw friendlyError(e);
  }
}
function friendlyError(e){
  if (e.name==='PasswordException') return Error('O PDF está protegido por senha. Abra uma versão autorizada sem senha.');
  if (e.name==='InvalidPDFException') return Error('Arquivo inválido ou incompleto. Confira a versão do PDF.');
  return e;
}
async function openReference(m){
  const url=new URL(m.url,location.origin);
  const hash=/^\/ref\/([0-9a-f]{64})$/i.exec(url.pathname)?.[1];
  if (!hash || url.origin!==location.origin || url.href!==location.origin+'/ref/'+hash)
    throw Error('Endereço de referência inválido.');
  if (reference?.id===hash && reference.doc) return activate(reference);
  if (pendingReference) throw Error('Aguarde a abertura da referência.');
  // Preserve a referência e as marcações até conseguir mostrar a substituta.
  const previous=reference, d=pendingReference=documentState(hash,m.filename,url.href);
  let anterior;
  try{
    d.doc=await d.loading.promise;
    if (pendingReference!==d) return;
    anterior=active;
    reference=d;
    await activate(d);
    if (pendingReference!==d) return;
    items=items.filter(i=>!i.reference || i.reference===hash);
    sync();
  }catch(e){
    if (pendingReference!==d) return;
    reference=previous;
    dispose(d);
    if (active===d) await activate(anterior);
    throw friendlyError(e);
  }finally{
    if (pendingReference===d) pendingReference=null;
    if (reference!==previous) dispose(previous);
  }
}
const centroHorizontal=()=>Math.max(0,scroll.scrollWidth-scroll.clientWidth)/2;
async function activate(d,n=d.page){
  if (!d.doc) return;
  if (active && vp){
    // A lateral pode mudar de largura enquanto este documento estiver oculto.
    // X nulo pede o centro da nova área. Zero é um deslocamento manual válido.
    const x=scroll.scrollLeft;
    active.position={x:Math.abs(x-centroHorizontal())<=1?null:x,y:scroll.scrollTop};
  }
  searchId++;
  active=d;
  pg=vp=null;
  $('page').hidden=true;
  $('documents').hidden=!reference?.doc;
  pressed('primary',d===main);
  pressed('ref',d===reference);
  $('ref').textContent='Referência · '+(reference?.filename||'');
  $('ref').title=reference?.filename||'';
  $('find').value=d.query;
  showHits();
  send('matchesRestored',{items:d.matches});
  if (reference?.doc) multi=true;
  thumbnails();
  await render(n,d.fit,n===d.page?d.position:null);
}

function stopDraw(){
  pageTask?.cancel();
  pageTask=null;
  stopDetail();
}
function stopDetail(){
  detailTask?.cancel();
  detailTask=null;
  clearTimeout(detailTimer);
  $('detail').hidden=true;
  release($('detail'));
}
function dimensions(v,limit){
  const q=Math.min(devicePixelRatio,Math.sqrt(limit/(v.width*v.height)),12000/Math.max(v.width,v.height));
  const c=canvas();
  c.width=Math.ceil(v.width*q);
  c.height=Math.ceil(v.height*q);
  return {c,q};
}
function sizePage(same){
  $('page').hidden=false;
  $('page').style.width=vp.width+'px';
  $('page').style.height=vp.height+'px';
  $('fit').textContent=fmt(Math.round(active.zoom*1000)/10)+'%';
  // Reajustar a mesma folha não deve apagar o número que ainda está sendo digitado.
  if (!same || document.activeElement!==$('num')) $('num').value=active.page;
  $('num').max=active.doc.numPages;
  $('total').textContent='/ '+active.doc.numPages;
  $('prev').disabled=active.page===1;
  $('next').disabled=active.page===active.doc.numPages;
}
async function render(n,mode='',position){
  const d=active;
  if (!d?.doc) return;
  n=clamp(Math.floor(n)||1,1,d.doc.numPages);
  const id=++renderId;
  const same=pg && pg.pageNumber===n && vp?.rotation===(pg.rotate+d.turn)%360;
  let buffer;
  stopDraw();
  if (!same){
    cancelGesture();
    vertices=[];
    snapId++;
    pg=vp=null;
    d.page=n;
    $('page').hidden=true;
    $('notice').hidden=false;
    $('notice').textContent='Carregando página '+n+'…';
  }
  try{
    const p=pg||await getPage(d,n);
    if (id!==renderId) return;
    pg=p;
    const rotation=(pg.rotate+d.turn)%360, base=p.getViewport({scale:1,rotation});
    d.fit=mode;
    if (mode) {
      // O ajuste deixa a mesma folga para a sombra nos quatro lados da prancha.
      const folga=2*parseFloat(getComputedStyle($('page')).marginTop);
      d.zoom=Math.max(.001,Math.min((scroll.clientWidth-folga)/base.width,
        mode==='page'?(scroll.clientHeight-folga)/base.height:Infinity));
    }
    vp=p.getViewport({scale:d.zoom,rotation});
    sizePage(same);
    paint();
    if (position?.busca) centralizarRegiao(position.busca.item);
    else if (position?.pt){
      const [x,y]=map(position.pt), r=svg.getBoundingClientRect();
      scroll.scrollBy(r.left+x-position.x,r.top+y-position.y);
    }else scroll.scrollTo(position?.x??centroHorizontal(),position?.y??0);
    registrarPosicao(position?.busca);
    if (!same){
      release($('sheet'));
      selectThumb();
      if (snap) run(loadVertices)();
    }
    const {c,q}=dimensions(vp,10000000);
    buffer=c;
    d.needDetail=q<devicePixelRatio*.98;
    pageTask=p.render({canvas:c,viewport:vp,transform:[q,0,0,q,0,0]});
    await pageTask.promise;
    if (id!==renderId) return;
    swap('sheet',c);
    scheduleDetail();
  }catch(e){
    if (id===renderId && e.name!=='RenderingCancelledException') throw e;
  }finally{
    // Aguarde o término ou cancelamento do PDF.js antes de zerar o canvas fora da tela.
    if (buffer && !buffer.isConnected) release(buffer);
    if (id===renderId) { pageTask=null; $('notice').hidden=true; }
  }
}
// Em aproximações grandes, renderize novamente apenas a janela visível em resolução nativa.
function scheduleDetail(){
  clearTimeout(detailTimer);
  if (!document.hidden && vp && active.needDetail) detailTimer=setTimeout(run(detail),130);
}
async function detail(){
  if (document.hidden || !vp || !active.needDetail) return;
  detailTask?.cancel();
  const id=renderId, r=svg.getBoundingClientRect(), s=scroll.getBoundingClientRect();
  const x=Math.max(0,s.left-r.left-64), y=Math.max(0,s.top-r.top-64);
  const width=Math.min(vp.width-x,s.width+128), height=Math.min(vp.height-y,s.height+128);
  if (width<=0 || height<=0) return;
  const {c,q}=dimensions({width,height},6000000);
  Object.assign(c.style,{left:x+'px',top:y+'px',width:width+'px',height:height+'px'});
  let t;
  try{
    t=detailTask=pg.render({canvas:c,viewport:vp,transform:[q,0,0,q,-x*q,-y*q]});
    await t.promise;
    if (id===renderId && detailTask===t) swap('detail',c);
  }catch(e){ if (id===renderId && e.name!=='RenderingCancelledException') throw e; }
  finally{
    if (detailTask===t) detailTask=null;
    if (!c.isConnected) release(c);
  }
}
function magnify(f,x,y){
  if (!vp) return;
  const r=scroll.getBoundingClientRect();
  x??=r.left+r.width/2;
  y??=r.top+scroll.clientHeight/2;
  const pt=toPdf(x,y);
  active.zoom=clamp(active.zoom*f,.001,Math.min(40,1e7*active.zoom/Math.max(vp.width,vp.height)));
  return render(active.page,'',{pt,x,y});
}
function ajustarMiniaturas(alca, painel) {
  let origem;
  const ajustar = (largura) => {
    const css = getComputedStyle(painel);
    painel.style.width = Math.max(parseFloat(css.minWidth), Math.min(parseFloat(css.maxWidth), largura)) + 'px';
  };
  alca.onpointerdown = (e) => {
    if (e.button || origem) return;
    alca.setPointerCapture(e.pointerId);
    origem = { id: e.pointerId, x: e.clientX, largura: painel.offsetWidth, anterior: painel.style.width };
    e.preventDefault();
  };
  alca.onpointermove = (e) => {
    if (origem?.id === e.pointerId) ajustar(origem.largura + e.clientX - origem.x);
  };
  alca.onpointerup = (e) => {
    if (origem?.id === e.pointerId) origem = null;
  };
  alca.onpointercancel = alca.onlostpointercapture = (e) => {
    if (origem?.id !== e.pointerId) return;
    painel.style.width = origem.anterior;
    origem = null;
  };
  alca.ondblclick = () => painel.style.removeProperty('width');
  alca.onkeydown = (e) => {
    if (e.key === 'Home') { e.preventDefault(); alca.ondblclick(); return; }
    const largura = { ArrowLeft: painel.offsetWidth - 16, ArrowRight: painel.offsetWidth + 16, End: Infinity }[e.key];
    if (typeof largura !== 'number') return;
    e.preventDefault();
    ajustar(largura);
  };
  const medir = new ResizeObserver(() => {
    if (!painel.offsetWidth) return;
    painel.style.setProperty('--thumbHeight', painel.offsetWidth + 10 + 'px');
    const css = getComputedStyle(painel);
    alca.setAttribute('aria-valuemin', Math.round(parseFloat(css.minWidth)));
    alca.setAttribute('aria-valuemax', Math.round(parseFloat(css.maxWidth)));
    alca.setAttribute('aria-valuenow', painel.offsetWidth);
  });
  medir.observe(painel);
  medir.observe(painel.parentElement);
}
ajustarMiniaturas($('thumbGrip'), $('thumbPane'));

function selectThumb(){
  const pane=$('thumbs');
  pane.querySelector('[aria-current]')?.removeAttribute('aria-current');
  const current=pane.children[active.page-1];
  current?.setAttribute('aria-current','page');
  current?.scrollIntoView({block:'nearest'});
}
function stopThumbnails(){
  thumbObserver?.disconnect();
  thumbObserver=null;
  for (const job of thumbJobs.values()) job.task?.cancel();
  thumbJobs.clear();
  for (const c of $('thumbs').querySelectorAll('canvas')) { release(c); c.remove(); }
}
function observeThumbnails(){
  const pane=$('thumbs'),d=active;
  if (thumbObserver || pane.hidden || document.hidden || !d?.doc) return;
  const io=thumbObserver=new IntersectionObserver(entries=>{
    if (thumbObserver!==io) return;
    for (const entry of entries){
      const b=entry.target;
      if (!entry.isIntersecting){
        thumbJobs.get(b)?.task?.cancel();
        thumbJobs.delete(b);
        const c=b.querySelector('canvas');
        if (c) { release(c); c.remove(); }
        continue;
      }
      if (thumbJobs.has(b) || b.querySelector('canvas')) continue;
      const job={};
      thumbJobs.set(b,job);
      run(async()=>{
        let c;
        try{
          const p=await getPage(d,+b.dataset.n);
          if (thumbJobs.get(b)!==job) return;
          const rotation=(p.rotate+d.turn)%360, base=p.getViewport({scale:1,rotation});
          const v=p.getViewport({scale:Math.min(176/base.width,204/base.height),rotation});
          c=canvas();
          c.width=Math.ceil(v.width); c.height=Math.ceil(v.height);
          job.task=p.render({canvas:c,viewport:v});
          await job.task.promise;
          if (thumbJobs.get(b)===job) b.prepend(c);
        }catch(e){
          if (thumbJobs.get(b)===job && e.name!=='RenderingCancelledException') b.title='Miniatura indisponível';
        }finally{
          if (thumbJobs.get(b)===job) thumbJobs.delete(b);
          if (c && !c.isConnected) release(c);
        }
      })();
    }
  },{root:pane,rootMargin:'180px 0px'});
  for (const b of pane.children) io.observe(b);
}
function thumbnails(){
  const pane=$('thumbs'),d=active;
  stopThumbnails();
  pane.replaceChildren();
  if (pane.hidden||!d?.doc) return;
  const list=document.createDocumentFragment();
  for (let n=1;n<=d.doc.numPages;n++){
    const b=document.createElement('button');
    b.textContent=n; b.dataset.n=n;
    b.setAttribute('aria-label','Ir para página '+n);
    b.onclick=run(()=>render(n,d.fit));
    list.append(b);
  }
  pane.append(list);
  selectThumb();
  observeThumbnails();
}

// Preserve a folha, as seleções e a rolagem. O detalhe ampliado e as miniaturas podem ser refeitos ao voltar.
document.addEventListener('visibilitychange',()=>{
  if (document.hidden) { stopDetail(); stopThumbnails(); }
  else { scheduleDetail(); observeThumbnails(); }
});

// O PDF.js local usa DrawOPS compactados em constructPath. Ignore máscaras,
// recortes e conteúdo opcional quando não for possível afirmar que o traço é visível.
async function loadVertices(){
  const id=++snapId;
  vertices=[];
  if (!pg || !snap) return;
  const {fnArray,argsArray}=await pg.getOperatorList();
  if (id!==snapId) return;
  const ops=pdfjs.OPS, stack=[];
  let matrix=new DOMMatrix(), skip=false, hidden=0;
  const transform=a=>{matrix=matrix.multiply(new DOMMatrix(a));};
  const save=()=>stack.push([matrix,skip]);
  const restore=()=>{[matrix,skip]=stack.pop()||[new DOMMatrix(),true];};
  const strokes=new Set([ops.stroke,ops.closeStroke,ops.fillStroke,ops.eoFillStroke,ops.closeFillStroke,ops.closeEOFillStroke]);
  const limit=60000;
  for (let i=0;i<fnArray.length && vertices.length<limit;i++){
    const args=argsArray[i];
    switch (fnArray[i]){
      case ops.save: save(); break;
      case ops.restore: restore(); break;
      case ops.transform: transform(args); break;
      case ops.paintFormXObjectBegin: save(); if(args[0]) transform(args[0]); break;
      case ops.paintFormXObjectEnd: restore(); break;
      case ops.beginAnnotation: case ops.beginGroup: case ops.beginMarkedContentProps: case ops.beginMarkedContent: hidden++; break;
      case ops.endAnnotation: case ops.endGroup: case ops.endMarkedContent: hidden=Math.max(0,hidden-1); break;
      case ops.clip: case ops.eoClip: case ops.setStrokeTransparent: skip=true; break;
      case ops.constructPath:{
        if (skip || hidden || !strokes.has(args[0])) break;
        const data=args[1]?.[0];
        if (!ArrayBuffer.isView(data)) break;
        for (let j=0;j<data.length && vertices.length<limit;){
          const op=data[j++];
          if (op===4) continue;
          if (op===2) j+=4;
          else if (op===3) j+=2;
          else if (op!==0 && op!==1) break;
          const x=data[j++], y=data[j++];
          const p=[matrix.a*x+matrix.c*y+matrix.e,matrix.b*x+matrix.d*y+matrix.f];
          if (inside(p,pg.view)) vertices.push(p);
        }
        break;
      }
    }
  }
  if (!vertices.length) note('Nenhum vértice vetorial confirmado nesta página. Posicione manualmente.');
  else note('Encaixe ativo nos vértices vetoriais'+(vertices.length===limit?' disponíveis no limite de leitura':'')+'.');
}
function pointer(e){
  const p=toPdf(e.clientX,e.clientY);
  snapped=null;
  if (snap && !e.altKey && !['Contorno livre','Desenho livre'].includes(tool)){
    let best=8/pageScale();
    for (const v of vertices){
      if (Math.abs(v[0]-p[0])>best || Math.abs(v[1]-p[1])>best) continue;
      const d=dist(p,v);
      if (d<best) {best=d; snapped=v;}
    }
  }
  return snapped||p;
}
function shape(name,attrs){
  const el=document.createElementNS(svg.namespaceURI,name);
  for (const [k,v] of Object.entries(attrs)) el.setAttribute(k,v);
  svg.append(el);
  return el;
}
// A moldura e a alça vivem em pixels da tela. As coordenadas do PDF e do recorte nunca são arredondadas.
function draw(pts,text,color,closed,index,t){
  if (!pts.length) return;
  const coords=pts.map(p=>map(p));
  const move=index==null?{}:{'data-move':index};
  const type=closed?'polygon':'polyline';
  const path={points:coords.join(' '),'pointer-events':'none','stroke-linejoin':'round','stroke-linecap':'round'};
  if (t?.version===2 && ['Faixa livre','Vaga comum','Vaga acessível','Afastamentos','Patamar','Projeção de abertura'].includes(t.label))
    path['stroke-dasharray']='5 4';
  // Um filete claro separa o traço tanto das linhas do projeto quanto de fotografias.
  shape(type,{...path,stroke:'#fff','stroke-width':2.5,'stroke-opacity':.8,fill:'none'});
  shape(type,{...path,stroke:color,'stroke-width':1.25,fill:closed?color:'none','fill-opacity':.08,
    ...(items[index]?.template?move:{})});
  if (t?.version===2) drawTemplate(t,pts,color);
  if (!text) return;
  const [left,top]=bounds(coords);
  const h=20, margem=2;
  const alca=shape('rect',{rx:4,height:h,fill:color,stroke:'#fff','stroke-width':1,...move});
  const el=shape('text',{fill:'#fff','text-anchor':'middle','dominant-baseline':'central',...move});
  el.textContent=text.trim();
  const limite=Math.max(0,vp.width-2*margem);
  if (el.getComputedTextLength()+12>limite) el.textContent=label(index);
  const w=Math.min(limite,Math.max(22,Math.ceil(el.getComputedTextLength())+12));
  const x=clamp(Math.round(left),margem,vp.width-w-margem);
  const y=clamp(Math.round(top)+(top>=h+5?-h-3:3),margem,vp.height-h-margem);
  alca.setAttribute('width',w);
  alca.setAttribute('x',x);
  alca.setAttribute('y',y);
  el.setAttribute('x',x+w/2);
  el.setAttribute('y',y+h/2);
  for (const parte of [alca,el]){
    const title=document.createElementNS(svg.namespaceURI,'title');
    title.textContent=text.trim()+' · Arraste a etiqueta para mover a região';
    parte.append(title);
  }
}
const pageScales = (d=active,page=d.page) => d.scales.filter(s=>s.page===page);
const size = a => (a[2]-a[0])*(a[3]-a[1]);
// A menor região prevalece. Em empate a ordenação estável preserva a ordem de calibração.
const orderedScales = (d,page) => pageScales(d,page).sort((a,b)=>size(a.area)-size(b.area));
function scaleAt(p,scales=orderedScales()){
  return scales.find(s=>inside(p,s.area));
}
// A caixa de uma diagonal ou de um contorno côncavo pode alcançar outra escala sem tocá-la.
function crossesScale(pts,area,edgesOnly=false){
  const cx=(area[0]+area[2])/2, cy=(area[1]+area[3])/2;
  let containsCenter=false;
  for (let i=0;i<pts.length;i++){
    const a=pts[i], b=pts[(i+1)%pts.length];
    // Recorte paramétrico do segmento no interior do retângulo. Tangência isolada não atravessa.
    let lo=0, hi=1;
    for (let axis=0;axis<2;axis++){
      const delta=b[axis]-a[axis], min=area[axis], max=area[axis+2];
      if (!delta){
        if (a[axis]<=min || a[axis]>=max) {hi=0;break;}
      }else{
        const t=(min-a[axis])/delta, u=(max-a[axis])/delta;
        lo=Math.max(lo,Math.min(t,u));
        hi=Math.min(hi,Math.max(t,u));
      }
    }
    if (lo<hi) return true;
    if (pts.length===2) return false;
    // Uma região inteira dentro do polígono também invalida a medição.
    if ((a[1]>cy)!==(b[1]>cy) && cx<a[0]+(cy-a[1])*(b[0]-a[0])/(b[1]-a[1]))
      containsCenter=!containsCenter;
  }
  return !edgesOnly && containsCenter;
}
function scaleFor(pts,scales=orderedScales()){
  const scale=scaleAt(pts[0],scales);
  if (!scale || !pts.every(p=>scaleAt(p,scales)===scale)) return;
  const [x,y,r,b]=bounds(pts);
  // Uma região de maior prioridade pode atravessar o traço sem conter seus vértices.
  if (scales.slice(0,scales.indexOf(scale)).some(s=>s.k!==scale.k &&
      x<s.area[2] && r>s.area[0] && y<s.area[3] && b>s.area[1] && crossesScale(pts,s.area))) return;
  return scale;
}
const unit = () => $('unit').value;
function quantity(m,power=1){
  const factor={m:1,cm:100,mm:1000}[unit()];
  return fmt(m*factor**power)+' '+unit()+(power===2?'²':'');
}
function measureText(a){
  if (a.scaleConflict) return 'Rever escala';
  if (a.template){
    const t=a.template, w=quantity(t.width), h=quantity(t.height);
    let value=w+' × '+h;
    if (t.label==='Giro') value='Ø '+w;
    if (t.version===2){
      if (t.label==='Portas') value='folha '+w+' · 90°';
      if (t.label==='Vaga acessível') value+=' + faixa '+quantity(t.aisleM);
      if (t.label==='Manobra de veículo') value='90° · raio interno '+quantity(t.innerRadiusM)+' + faixa '+quantity(t.sweepM);
      if (t.label==='Projeção de abertura') value='vão '+w+' · avanço '+h;
    }
    return 'Simulação · '+t.label+' · '+value;
  }
  if (a.areaM2!=null) return quantity(a.areaM2,2);
  if (a.lengthM!=null) return quantity(a.lengthM);
  if (a.diameterM!=null) return 'Ø '+quantity(a.diameterM);
  if (a.sidesM) return a.sidesM.map(x=>quantity(x)).join(' × ');
  return a.measure||'';
}
function showScale(p){
  const all=pageScales(), current=p?scaleAt(p):all.length===1?all[0]:null;
  const text=current?'Calibrada · cota de '+quantity(current.knownM):
    all.length?(all.length===1?'1 região calibrada':all.length+' regiões calibradas'):'Sem calibração';
  if ($('scale').textContent!==text) $('scale').textContent=text;
}
function paint(){
  svg.replaceChildren();
  pressed('add',multi); pressed('snap',snap);
  const usingTemplate=tool==='Gabarito';
  $('tool').textContent=usingTemplate?'Simulação · '+template.label:tool;
  $('templateTools').hidden=!usingTemplate;
  if (usingTemplate){
    $('templateRotate').hidden=template.label==='Giro';
    $('templateMirror').hidden=!['Transferência','Portas','Vaga acessível','Manobra de veículo','Patamar'].includes(template.label);
    pressed('templateMirror',template.mirrored);
  }
  $('overlay').hidden=items.length<2;
  if (!vp) return;
  items.forEach((a,i)=>{
    if (!here(a) || gesture?.index===i) return;
    draw(a.pts,label(i)+' '+measureText(a),i%2?'#93460b':'#006853',a.closed??a.pts.length>2,i,a.template);
  });
  if (points.length){
    const i=gesture?.index, movendo=items[i];
    // Um retângulo precisa mostrar os quatro lados já durante o arraste.
    const closed=movendo ? (movendo.closed??points.length>2)
      : tool==='Gabarito'||tool==='Círculo'||(points.length===4 && !poly() && !freehand());
    const indice=movendo?i:(multi||gesture?.add?items.length:0);
    draw(points,'',indice%2?'#93460b':'#006853',closed,null,movendo?movendo.template:usingTemplate?template:null);
  }
  showScale(points[0]);
}
function snapMark(){
  $('vertex')?.remove();
  if (snapped){
    const [cx,cy]=map(snapped);
    shape('circle',{id:'vertex',cx,cy,r:5,fill:'#fff',stroke:'#b22041','stroke-width':2,'pointer-events':'none'});
  }
}
function sync(){
  send('items',{items});
  paint();
}
function cancelGesture(){
  gesture=snapped=null;
  points=[];
  paint();
}
function finish(pts,details={}){
  if (!multi && !gesture?.add) items=[];
  if (items.length>=12) {cancelGesture(); note('Limite de 12 regiões. Remova uma para continuar.'); return;}
  const a={page:active.page,...origin(active),pts,kind:tool,closed:pts.length>2,measure:'',...details};
  a.measure=measureText(a);
  items.push(a);
  gesture=null;
  points=[];
  sync();
}
function calibrate(a,b){
  if (dist(a,b)*pageScale()<4) throw Error('Trace a cota de referência entre dois pontos distintos.');
  const chosen=items.findLast(i=>here(i) && i.closed && !i.scale && !i.template);
  const area=chosen?bounds(chosen.pts):[...pg.view];
  if (![a,b].every(p=>inside(p,area))) throw Error('Trace a cota dentro da última seleção ou limpe as seleções para calibrar a página.');
  pendingScale={d:active,page:active.page,area,baseline:[a,b]};
  send('calibrate',{page:active.page,...origin(active),length:dist(a,b),area});
  cancelGesture();
}
// A geometria da marca não muda ao recalibrar. Corrija apenas os valores derivados.
// Um gabarito tem dimensões fixas e não pode ser redimensionado sem nova confirmação.
function refreshMeasurement(i,d){
  if (!i.scale || i.page!==d.page || (i.reference||'')!==d.id) return;
  const scales=orderedScales(d,i.page);
  // Ao restaurar uma evidência sem calibração local, mantenha a medição do histórico.
  if (!scales.length) return;
  const scale=scaleFor(i.pts,scales);
  if (!scale || (i.template && scale.k!==i.scale.k)){
    i.scaleConflict=true;
  }else{
    delete i.scaleConflict;
    const ratio=scale.k/i.scale.k;
    if (i.areaM2!=null) i.areaM2*=ratio**2;
    if (i.lengthM!=null) i.lengthM*=ratio;
    if (i.diameterM!=null) i.diameterM*=ratio;
    if (i.sidesM) i.sidesM=i.sidesM.map(x=>x*ratio);
    i.scale=scale;
  }
  i.measure=measureText(i);
}
async function calibrated(s){
  const pending=pendingScale;
  pendingScale=null;
  if (!pending || pending.page!==s.page || !Number.isFinite(s.k) || s.k<=0) throw Error('Refaça a calibração com uma medida positiva.');
  const {d,area,baseline}=pending;
  if (![main,reference].includes(d)) return;
  const old=d.scales.find(a=>a.page===s.page && a.area.every((x,i)=>Math.abs(x-area[i])<.001));
  if (old && Math.abs(s.k/old.k-1)>.01){
    $('warningDelta').textContent=fmt(Math.abs(s.k/old.k-1)*100)+'%';
    const dialog=$('warning');
    dialog.returnValue='cancel';
    dialog.showModal();
    await new Promise(resolve=>dialog.addEventListener('close',resolve,{once:true}));
    if (dialog.returnValue!=='replace' || ![main,reference].includes(d)) return;
  }
  d.scales=d.scales.filter(a=>a!==old);
  d.scales.push({page:s.page,area,k:s.k,baseline,knownM:s.k*dist(...baseline)});
  tool='Retângulo';
  for (const i of items) refreshMeasurement(i,d);
  sync();
  note('Escala calibrada pela cota de '+quantity(s.k*dist(...baseline))+'. '+
    (items.some(i=>i.scaleConflict)?'Refaça ou remova as marcações com aviso de escala.':'Confira outra dimensão antes de concluir.'));
}
const poly = () => ['Área poligonal','Perímetro','Ângulo'].includes(tool);
const freehand = () => ['Contorno livre','Desenho livre'].includes(tool);
function polygonArea(a){
  // Origem local para evitar cancelamento numérico em plantas georreferenciadas.
  const [x,y]=a[0];
  return a.reduce((v,[u,w],i)=>{
    const [r,b]=a[(i+1)%a.length];
    return v+(u-x)*(b-y)-(w-y)*(r-x);
  },0)/2;
}
function selfIntersects(pts){
  const side=([x,y],[u,v],[a,b])=>(u-x)*(b-y)-(v-y)*(a-x);
  const n=pts.length;
  for (let i=0;i<n-2;i++){
    const a=pts[i], b=pts[i+1];
    const left=Math.min(a[0],b[0]), right=Math.max(a[0],b[0]);
    const low=Math.min(a[1],b[1]), high=Math.max(a[1],b[1]);
    for (let j=i+2;j<n;j++){
      if (i===0 && j===n-1) continue; // A primeira e a última aresta são vizinhas.
      const c=pts[j], d=pts[(j+1)%n];
      if (Math.max(c[0],d[0])<left || Math.min(c[0],d[0])>right ||
          Math.max(c[1],d[1])<low || Math.min(c[1],d[1])>high) continue;
      if (side(a,b,c)*side(a,b,d)<=0 && side(c,d,a)*side(c,d,b)<=0) return true;
    }
  }
  return false;
}
function calculate(){
  const contour=tool==='Área poligonal' || tool==='Perímetro';
  const a=contour && points.length>3 && dist(points[0],points.at(-1))<1e-8 ? points.slice(0,-1) : points;
  if (poly() && a.length<3) {note('Marque pelo menos três pontos.');return;}
  if (a.length<2 || a.some((p,i)=>i>0 && dist(a[i-1],p)<1e-8))
    throw Error('Use pontos distintos para medir.');
  if (tool==='Ângulo'){
    const [x,y,z]=a;
    const cos=((x[0]-y[0])*(z[0]-y[0])+(x[1]-y[1])*(z[1]-y[1]))/(dist(x,y)*dist(z,y));
    const degrees=Math.acos(clamp(cos,-1,1))*180/Math.PI;
    return finish(a,{degrees,measure:fmt(degrees)+'°',closed:false});
  }
  const scale=scaleFor(a);
  if (!scale) throw Error('Calibre uma dimensão conhecida e mantenha todos os pontos na mesma região calibrada.');
  const k=scale.k;
  if (contour){
    if (selfIntersects(a)) throw Error('O contorno se cruza. Revise a ordem dos pontos.');
    const areaM2=Math.abs(polygonArea(a))*k*k;
    if (!areaM2) throw Error('Área nula. Revise o contorno.');
    if (tool==='Área poligonal') return finish(a,{scale,areaM2});
    const lengthM=a.reduce((s,p,i)=>s+dist(p,a[(i+1)%a.length])*k,0);
    finish(a,{scale,lengthM});
  }else if (tool==='Medir retângulo'){
    finish(a,{scale,sidesM:[dist(a[0],a[1])*k,dist(a[1],a[2])*k]});
  }else finish(a,{scale,lengthM:dist(a[0],a[1])*k,closed:false});
}
function circle([x,y],r){
  return Array.from({length:96},(_,i)=>[x+r*Math.cos(i*Math.PI/48),y+r*Math.sin(i*Math.PI/48)]);
}
// Os parâmetros são informados em metros. O referencial inicial acompanha a vista
// aberta e fica registrado no histórico, independentemente das rotações posteriores.
function newTemplate({label,width,height,aisleM}){
  const t={version:2,label,width,height,turn:vp.rotation/90,mirrored:false};
  if (label==='Giro' || label==='Portas') t.height=width;
  if (label==='Vaga acessível') t.aisleM=aisleM;
  if (label==='Manobra de veículo'){
    t.innerRadiusM=width; t.sweepM=height;
    t.width=t.height=width+height;
  }
  checkTemplate(t);
  return t;
}
const templateWidth=t=>t.label==='Vaga acessível'?t.width+t.aisleM:t.width;
function checkTemplate(t){
  const values=[t.width,t.height,templateWidth(t)];
  switch (t.label){
    case 'Giro': case 'Portas':
      if (t.width!==t.height) throw Error('Confira o raio do gabarito.');
      break;
    case 'Vaga acessível': values.push(t.aisleM); break;
    case 'Manobra de veículo':
      values.push(t.innerRadiusM,t.sweepM);
      if (t.width!==t.height || t.width!==t.innerRadiusM+t.sweepM) throw Error('Confira os raios da manobra.');
      break;
    case 'Transferência': case 'Faixa livre': case 'Vaga comum': case 'Afastamentos':
    case 'Ambiente mínimo': case 'Patamar': case 'Projeção de abertura': break;
    default: throw Error('Escolha um gabarito disponível na faixa.');
  }
  if (!values.every(x=>Number.isFinite(x) && x>0)) throw Error('Informe dimensões positivas em metros.');
  if (![0,1,2,3].includes(t.turn) || typeof t.mirrored!=='boolean') throw Error('Confira a orientação do gabarito.');
}
// O quadrado local [0,1]² vai aos quatro cantos do retângulo em coordenadas PDF.
// Contorno e símbolos usam a mesma transformação, inclusive ao arrastar e reabrir.
function templateProject(t,rect){
  const corners=box(rect), a=corners[t.turn], b=corners[(t.turn+1)%4], c=corners[(t.turn+3)%4];
  return ([x,y])=>{
    if (t.mirrored) x=1-x;
    return [a[0]+(b[0]-a[0])*x+(c[0]-a[0])*y,a[1]+(b[1]-a[1])*x+(c[1]-a[1])*y];
  };
}
const quarterArc=r=>Array.from({length:49},(_,i)=>[r*Math.cos(i*Math.PI/96),r*Math.sin(i*Math.PI/96)]);
function templatePoints(p,t=template,s=scaleAt(p)){
  if (!s) return [];
  let w=templateWidth(t)/(2*s.k), h=t.height/(2*s.k);
  if (!Number.isFinite(w+h) || w<=0 || h<=0) return [];
  if (t.label==='Giro') return circle(p,w);
  if (t.turn%2) [w,h]=[h,w];
  const project=templateProject(t,[p[0]-w,p[1]-h,p[0]+w,p[1]+h]);
  if (t.label==='Portas') return [[0,0],...quarterArc(1)].map(project);
  if (t.label==='Manobra de veículo')
    return [...quarterArc(1),...quarterArc(t.innerRadiusM/t.width).reverse()].map(project);
  return box([0,0,1,1]).map(project);
}
// Só o contorno acima delimita a evidência. Os pictogramas indicam a finalidade
// e o sentido do gabarito e não representam medidas de mobiliário ou de veículos.
function drawTemplate(t,pts,color){
  const project=templateProject(t,bounds(pts));
  const w=templateWidth(t), h=t.height, size=Math.min(w,h);
  const lines=[], guides=[];
  function arrow(a,b,both=false){
    const dx=(b[0]-a[0])*w, dy=(b[1]-a[1])*h;
    const k=Math.min(.28,size*.09/Math.hypot(dx,dy));
    const tip=([x,y],s)=>[[x-s*(dx+dy*.55)/w,y-s*(dy-dx*.55)/h],[x,y],
      [x-s*(dx-dy*.55)/w,y-s*(dy+dx*.55)/h]];
    lines.push([a,b],tip(b,k));
    if (both) lines.push(tip(a,-k));
  }
  function chair(x,y,side){
    const at=([u,v])=>[x+u*side/w,y+v*side/h];
    lines.push(circle([-.1,.38],.09).map(at),
      [[-.12,.23],[-.08,-.1],[.17,-.1],[.31,-.4],[.43,-.35]].map(at),
      [[-.1,.07],[.14,.07]].map(at));
    guides.push(circle([-.15,-.17],.29).map(at));
  }
  switch (t.label){
    case 'Giro':
      arrow([.02,.5],[.98,.5],true);
      guides.push([[.5,.12],[.5,.88]]);
      break;
    case 'Transferência':
      chair(.48,.61,Math.min(.7*w,.58*h));
      arrow([.15,.18],[.96,.18]);
      lines.push([[1,0],[1,1]]);
      break;
    case 'Portas':
      lines.push([[0,0],[0,1]],[[0,.05],[.05,.05],[.05,0]]);
      guides.push([[0,0],[Math.SQRT1_2,Math.SQRT1_2]]);
      break;
    case 'Faixa livre':
      lines.push([[0,0],[0,1]],[[1,0],[1,1]]);
      arrow([.5,.08],[.5,.92],true);
      break;
    case 'Vaga comum': case 'Vaga acessível': {
      const x=t.width/w;
      lines.push([[0,0],[0,1],[x,1],[x,0]]);
      if (t.label==='Vaga acessível'){
        // A faixa adicional tem a largura digitada e percorre toda a vaga.
        lines.push([[1,0],[1,1],[x,1]]);
        const count=clamp(Math.round(2*h/t.aisleM),3,24);
        for (let i=0;i<count;i++) guides.push([[x,i/count],[1,(i+1)/count]]);
        chair(x/2,.5,Math.min(.72*t.width,.75*h));
      }else{
        const car=([u,v])=>[.5+u*Math.min(.64,h*.76/w/2),.5+v*Math.min(.76,w*1.28/h)];
        lines.push(...[[[-.5,-.4],[-.38,-.5],[.38,-.5],[.5,-.4],[.5,.4],[.38,.5],[-.38,.5],[-.5,.4],[-.5,-.4]],
          [[-.48,.31],[-.33,.15],[.33,.15],[.48,.31]], [[-.48,-.33],[-.33,-.22],[.33,-.22],[.48,-.33]]]
          .map(path=>path.map(car)));
      }
      break;
    }
    case 'Manobra de veículo': {
      const path=quarterArc((1+t.innerRadiusM/t.width)/2);
      guides.push(path);
      arrow(path.at(-5),path.at(-1));
      break;
    }
    case 'Afastamentos':
      lines.push([[0,0],[0,1]]);
      for (let i=0;i<8;i++) guides.push([[0,i/8],[Math.min(.18,h/w/12),(i+1)/8]]);
      arrow([0,.5],[1,.5],true);
      break;
    case 'Ambiente mínimo':
      arrow([0,.18],[1,.18],true);
      arrow([.18,0],[.18,1],true);
      break;
    case 'Patamar':
      lines.push([[0,0],[1,0]],[[1,0],[1,1]],[[.4,.08],[.4,.6]]);
      arrow([.4,.6],[.92,.6]);
      break;
    case 'Projeção de abertura':
      lines.push([[0,.08],[0,0],[1,0],[1,.08]]);
      for (const x of [.17,.83]) arrow([x,0],[x,1]);
      break;
  }
  for (const [paths,width] of [[guides,1.25],[lines,2]]){
    if (!paths.length) continue;
    const d=paths.map(path=>'M'+path.map(p=>map(project(p))).join(' ')).join('');
    const attrs={d,fill:'none','pointer-events':'none','stroke-linecap':'round','stroke-linejoin':'round'};
    shape('path',{...attrs,stroke:'#fff','stroke-width':width+1.5,'stroke-opacity':.8});
    shape('path',{...attrs,stroke:color,'stroke-width':width,'data-template':t.label});
  }
}
const currentTemplate=()=>items.find(i=>here(i) && i.template===template);
function templateCenter(pts){
  const [x,y,r,b]=bounds(pts);
  return [(x+r)/2,(y+b)/2];
}
function orientTemplate(mirror){
  if (!vp || tool!=='Gabarito' || gesture) return;
  const next={...template};
  if (mirror) next.mirrored=!next.mirrored;
  else next.turn=(next.turn+3)%4;
  const i=currentTemplate();
  if (i){
    const pts=templatePoints(templateCenter(i.pts),next,i.scale);
    const scale=pts.length && scaleFor(pts);
    if (i.scaleConflict || !scale || scale.k!==i.scale.k)
      throw Error('Para girar ou espelhar, mantenha o gabarito inteiro na mesma escala.');
    Object.assign(i,{pts,template:next,scale});
  }
  template=next;
  points=[];
  if (i) sync(); else paint();
}
function updatePoints(p){
  const a=gesture.start;
  if (gesture.index!=null){
    points=items[gesture.index].pts.map(([x,y])=>[x+p[0]-a[0],y+p[1]-a[1]]);
  }else if (tool==='Gabarito') points=templatePoints(p);
  else if (freehand()){
    if (points.length<1000 && dist(points.at(-1),p)*pageScale()>=1) points.push(p);
  }else if (['Distância','Calibrar escala por desenho'].includes(tool)) points=[a,p];
  else if (tool==='Círculo') points=circle(a,dist(a,p));
  else points=box(bounds([a,p]));
}
function completeGesture(p){
  const {start:a,index}=gesture;
  updatePoints(p);
  if (index!=null){
    const i=items[index], scale=scaleFor(points);
    if (!points.every(v=>inside(v,pg.view)) || (i.scale && scale?.k!==i.scale.k))
      throw Error('Mantenha a região na página e na mesma escala da medição.');
    i.pts=points;
    if (i.scale) {i.scale=scale;delete i.scaleConflict;i.measure=measureText(i);}
    if (i.kind==='Busca') {i.measure=''; i.kind='Retângulo';}
    cancelGesture(); sync(); return;
  }
  if (tool==='Calibrar escala por desenho') return calibrate(a,p);
  if (tool==='Gabarito'){
    const scale=points.length && scaleFor(points);
    if (!scale || scale.k!==scaleAt(p)?.k) throw Error('Posicione o gabarito por inteiro em uma região calibrada compatível com as dimensões.');
    checkRegion({pts:points,closed:true},pg);
    // Cada cópia tem sua orientação própria, mesmo no modo de múltiplas seleções.
    template={...template};
    return finish(points,{template,scale});
  }
  if (tool==='Distância' || tool==='Medir retângulo') return calculate();
  if (freehand()){
    if (points.length<3 || (tool==='Contorno livre' && Math.abs(polygonArea(points))*pageScale()**2<4))
      throw Error('Desenhe um contorno maior.');
    return finish(points,{closed:tool==='Contorno livre'});
  }
  if (tool==='Círculo'){
    if (dist(a,p)*pageScale()<3 || !points.every(v=>inside(v,pg.view))) throw Error('Trace o círculo dentro da página.');
    const scale=scaleFor(points);
    return finish(points,scale?{scale,diameterM:2*dist(a,p)*scale.k}:{});
  }
  if (['Apontar elemento','Marcador'].includes(tool) || dist(a,p)*pageScale()<4){
    const r=82/pageScale(), [x,y,u,v]=pg.view, p=pg, add=gesture.add;
    const base=[Math.max(x,a[0]-r),Math.max(y,a[1]-r),Math.min(u,a[0]+r),Math.min(v,a[1]+r)];
    cancelGesture();
    // Limpar, trocar de ferramenta ou começar outra seleção substitui este vetor.
    const pendingPoints=points;
    // O clique aponta um elemento. A região cresce até conter por inteiro os textos que tocou, para a cota não ficar cortada.
    return run(async()=>{
      let area=base;
      try{ area=wholeTexts(await p.getTextContent(),base,3*r,p.view); }catch{}
      if (pg!==p || gesture || points!==pendingPoints || points.length) return;
      gesture={add};
      finish(box(area));
    })();
  }
  if (a[0]===p[0] || a[1]===p[1]) throw Error('Desenhe um retângulo com largura e altura.');
  finish(points);
}
function wholeTexts(t,area,limit,view){
  let [x,y,r,b]=area;
  for (const a of t.items){
    if (!a.str?.trim()) continue;
    const [cl,co,cu,cv]=bounds(positioned(a,.1,.6));
    if (cl>=area[2] || cu<=area[0] || co>=area[3] || cv<=area[1]) continue;
    const [l,o,u,v]=bounds(positioned(a));
    x=Math.min(x,l-1); y=Math.min(y,o-1); r=Math.max(r,u+1); b=Math.max(b,v+1);
  }
  return [Math.max(view[0],area[0]-limit,x),Math.max(view[1],area[1]-limit,y),
    Math.min(view[2],area[2]+limit,r),Math.min(view[3],area[3]+limit,b)];
}
function guardGesture(f){
  try{f();}catch(e){cancelGesture();fail(e);}
}
svg.onpointerdown=e=>guardGesture(()=>{
  if (!vp || gesture || e.button>1) return;
  svg.setPointerCapture(e.pointerId);
  scroll.focus({preventScroll:true});
  if (space || e.button===1){
    gesture={id:e.pointerId,pan:[e.clientX,e.clientY,scroll.scrollLeft,scroll.scrollTop]};
    e.preventDefault();
    return;
  }
  const index=e.target.dataset.move;
  const p=pointer(e);
  if (index!=null && !e.ctrlKey && !e.shiftKey && tool!=='Calibrar escala por desenho'){
    gesture={id:e.pointerId,index:+index,start:p};
    points=items[index].pts.slice();
    return;
  }
  if (poly()){
    if (e.ctrlKey || e.shiftKey) multi=true;
    if (points.length>=1000) throw Error('Limite de 1.000 vértices. Conclua com Enter.');
    if (points.length>=3 && dist(p,points[0])*pageScale()<5) return calculate();
    if (!points.length || dist(p,points.at(-1))>1e-8) points.push(p);
    if (tool==='Ângulo' && points.length===3) calculate();
    else paint();
    return;
  }
  gesture={id:e.pointerId,start:p,add:e.ctrlKey||e.shiftKey};
  points=[p];
  updatePoints(p);
  paint();
});
svg.onpointermove=e=>{
  if (!vp || (gesture && e.pointerId!==gesture.id)) return;
  const pan=gesture?.pan;
  if (pan){scroll.scrollTo(pan[2]+pan[0]-e.clientX,pan[3]+pan[1]-e.clientY);return;}
  const p=pointer(e);
  if (gesture) {updatePoints(p); paint();}
  else if (tool==='Gabarito') {
    points=(!multi && !e.ctrlKey && !e.shiftKey && currentTemplate())?[]:templatePoints(p);
    paint();
  }
  showScale(p);
  snapMark();
};
svg.onpointerleave=()=>{
  if (gesture || !vp) return;
  if (tool==='Gabarito') {points=[];paint();}
  $('vertex')?.remove();
};
svg.onpointerup=e=>guardGesture(()=>{
  if (!gesture || e.pointerId!==gesture.id) return;
  if (gesture.pan){gesture=null;return;}
  completeGesture(pointer(e));
});
svg.onpointercancel=cancelGesture;
svg.ondblclick=()=>{if (poly() && points.length>=3) guardGesture(calculate);};

// O retângulo de cada trecho acompanha a direção da escrita no espaço do PDF.
function positioned(a,lo=-.25,hi=1,from=0,to=1){
  const [u,v,w,h,x,y]=a.transform;
  const len=Math.hypot(u,v)||1;
  const dx=u/len,dy=v/len;
  const height=Math.abs(a.height)||Math.hypot(w,h)||8;
  const width=Math.abs(a.width)||height;
  const at=(s,t)=>[x+s*dx-t*dy,y+s*dy+t*dx];
  return [at(width*from,height*lo),at(width*to,height*lo),at(width*to,height*hi),at(width*from,height*hi)];
}
const normalize = s => s.normalize('NFD').replace(/\p{M}/gu,'').toLowerCase().replace(/\s+/g,' ').trim();
const synonyms = {
  rampas:['rampa'], 'sanitarios acessiveis':['sanitario acessivel','wc pcd','wc pne','banheiro acessivel','sanitario pcd'],
  'areas permeaveis':['area permeavel','permeabilidade'], niveis:['nivel','cota de nivel'],
  vagas:['vaga','estacionamento'], esgotamento:['esgoto','fossa','sumidouro'],
  'area construida':['area de construcao','area edificada']
};
function showHits(){
  const n=active?.matches.length||0;
  $('hits').textContent=n?(active.hit+1)+' / '+n:'';
  $('back').hidden=$('forward').hidden=!n;
}
function resetSearch(query){
  searchId++;
  const d=active;
  d.query=query;
  if (d.matches.length) send('matchesRestored',{items:[]});
  d.matches=[];
  d.hit=-1;
  showHits();
}
// A busca livre aceita fragmentos. Um código ou uma cota não pode ser parte de
// outro identificador ou número, mesmo quando as unidades vêm no próximo trecho.
// Cada ocorrência pertence ao trecho onde começa. O PDF.js informa a largura
// do trecho, então estime as bordas internas pela posição dos caracteres.
function* occurrences(words,i,terms,exact){
  let line='',value='',firstLength=0;
  const parts=[],positions=[],max=Math.max(...terms.map(q=>q.length));
  for (let j=i;j<Math.min(i+12,words.length);j++){
    const a=words[j],prev=words[j-1];
    if (j>i && (prev.hasEOL || dist(positioned(prev)[1],positioned(a)[0])>Math.max(prev.height,a.height,4)*2)) break;
    const text=normalize(a.str);
    if (line) line+=' ';
    const begin=line.length;
    for (const m of text.matchAll(/\S/g)) positions.push(begin+m.index);
    line+=text;
    value+=text.replaceAll(' ','');
    parts.push({a,begin,end:line.length});
    if (i===j) firstLength=value.length;
    if (value.length>=firstLength+max) break;
  }
  for (let start=0;start<firstLength;start++){
    for (const q of terms){
      if (!value.startsWith(q,start)) continue;
      const from=positions[start],to=positions[start+q.length-1]+1;
      if (exact){
        const before=line.slice(0,from),after=line.slice(to);
        if (/[\p{L}\p{N}_]$/u.test(before) || /^[\p{L}\p{N}_]/u.test(after) ||
            (/\d[.,]$/.test(before) && /^\d/.test(q)) || (/\d$/.test(q) && /^[.,]\d/.test(after))) continue;
      }
      const spans=parts.filter(p=>p.begin<to && p.end>from);
      const area=spans.flatMap(({a,begin,end})=>{
        const l=Math.max(0,(from-begin)/(end-begin)),r=Math.min(1,(to-begin)/(end-begin));
        return a.dir==='rtl'?positioned(a,-.25,1,1-r,1-l):positioned(a,-.25,1,l,r);
      });
      yield {area,measure:spans.map(p=>p.a.str).join(' ').slice(0,80)};
      start+=q.length-1;
      break;
    }
  }
}
async function locate(text,exact=false){
  const query=String(text||'').trim(), d=active;
  if (!d) return;
  resetSearch(query);
  if (!query) return note('Informe o texto ou código a localizar.');
  const id=searchId, term=normalize(query);
  if (!term) return note('Informe um termo de busca válido.');
  const terms=[term,...(!exact && Object.hasOwn(synonyms,term)?synonyms[term]:[])].map(q=>q.replaceAll(' ',''));
  $('find').value=query;
  const matches=[];
  try{
    for (let n=1;n<=d.doc.numPages && matches.length<250;n++){
      $('hits').textContent=n+' / '+d.doc.numPages+'…';
      const p=await getPage(d,n);
      if (id!==searchId) return;
      const t=await p.getTextContent();
      if (id!==searchId) return;
      const words=t.items.filter(a=>a.str?.trim());
      for (let i=0;i<words.length && matches.length<250;i++){
        for (const {area,measure} of occurrences(words,i,terms,exact)){
          const [x,y,r,b]=bounds(area);
          const [l,t,u,v]=p.view;
          const pts=box([Math.max(l,x-3),Math.max(t,y-3),Math.min(u,r+3),Math.min(v,b+3)]);
          if (pts[0][0]<pts[2][0] && pts[0][1]<pts[2][1])
            matches.push({page:n,...origin(d),kind:'Busca',pts,closed:true,measure});
          if (matches.length===250) break;
        }
      }
    }
    d.matches=matches;
    send('matches',{items:matches});
    if (matches.length) await step(1);
    else note('Texto não encontrado. Em digitalizações, selecione o trecho para leitura visual.');
    if (matches.length===250) note('Exibindo as primeiras 250 ocorrências. Refine o termo de busca.');
  }finally{
    if (id===searchId) showHits();
  }
}
async function step(direction){
  const d=active, n=d.matches.length;
  if (!n) return note('Faça uma busca de texto primeiro.');
  d.hit=(d.hit+direction+n)%n;
  showHits();
  await go(d.matches[d.hit],searchId);
}
function validate(i,d){
  if (!Number.isInteger(i.page) || i.page<1 || i.page>d.doc.numPages ||
      !Array.isArray(i.pts) || i.pts.length<2 || i.pts.length>1000 ||
      i.pts.some(p=>!Array.isArray(p)||p.length!==2||!p.every(Number.isFinite)))
    throw Error('A região não é válida para esta versão do PDF.');
  if (i.template?.version===2){
    checkTemplate(i.template);
    if (!i.closed || !Number.isFinite(i.scale?.k) || i.scale.k<=0) throw Error('Confira a escala do gabarito.');
    const expected=templatePoints(templateCenter(i.pts),i.template,i.scale);
    if (i.pts.length!==expected.length || expected.some((p,n)=>dist(p,i.pts[n])>1e-6))
      throw Error('O contorno salvo não corresponde às dimensões do gabarito.');
  }
}
async function go(i,search){
  const d=source(i);
  validate(i,d);
  cancelGesture();
  let changed=false;
  if ([0,90,180,270].includes(i.rotation)){
    const p=await getPage(d,i.page);
    if (d!==main && d!==reference) return;
    const turn=(i.rotation-p.rotate+360)%360;
    changed=turn!==d.turn;
    d.turn=turn;
    if (changed && d===active) thumbnails();
  }
  if (d!==active) await activate(d,i.page);
  else if (changed || i.page!==d.page || !vp) await render(i.page,d.fit);
  if (d!==active || !here(i) || !vp || (search!=null && search!==searchId)) return;
  // O painel nativo envia uma cópia da ocorrência. Sincronize as setas com a linha clicada.
  if (search==null && i.kind==='Busca'){
    const hit=d.matches.findIndex(a=>a.page===i.page && JSON.stringify(a.pts)===JSON.stringify(i.pts));
    if (hit>=0){d.hit=hit;search=searchId;showHits();}
  }
  const index=items.findIndex(a=>here(a) && JSON.stringify(a.pts)===JSON.stringify(i.pts) &&
    JSON.stringify(a.template)===JSON.stringify(i.template));
  if (index<0){
    if (i.kind==='Busca') items=items.filter(a=>a.kind!=='Busca' || a.reference!==i.reference);
    if (items.length>=12) return note('Remova uma das 12 seleções para restaurar a evidência.');
    const restored=selectionOnly(i,d);
    refreshMeasurement(restored,d);
    if (restored.template) restored.measure=measureText(restored);
    items.push(restored);
  }
  centralizarRegiao(i);
  registrarPosicao(search!=null ? {item:index<0?items.at(-1):items[index],id:search} : null);
  sync();
}
function centralizarRegiao(i){
  const [x,y,r,b]=bounds(i.pts.map(p=>map(p)));
  const s=scroll.getBoundingClientRect(), a=svg.getBoundingClientRect();
  scroll.scrollBy(a.left+(x+r)/2-s.left-s.width/2,a.top+(y+b)/2-s.top-scroll.clientHeight/2);
}

function beginJob(){
  const controller=new AbortController();
  const job={abort:()=>{controller.abort();job.task?.cancel();},check:()=>controller.signal.throwIfAborted(),signal:controller.signal};
  return job;
}
// O entorno de uma consulta anterior nunca é reaproveitado em outro alcance.
function selectionOnly(i,d){
  const {text,surroundingText,textTruncated,textUnavailable,textCut,reduced,crop,rotation,filename,reference,...region}=i;
  return {...region,...origin(d)};
}
function snapshot(i){
  const d=source(i);
  validate(i,d);
  if (i.scaleConflict) throw Error('Refaça ou remova as marcações com aviso de escala antes de continuar.');
  const item=structuredClone(selectionOnly(i,d));
  // Rótulo da busca pode conter texto da camada OCR invisível na imagem.
  if (item.kind==='Busca') item.measure='';
  return {d,turn:d.turn,item};
}
// Valide o desenho original antes de adicionar margens. O entorno não pode tornar válida uma
// seleção sem área, fora da folha ou menor que um pixel na maior resolução de captura.
const maxCropScale=8;
function checkRegion(i,p){
  const [l,t,r,b]=p.view, pts=i.pts, closed=i.closed??pts.length>2;
  const [x,y,u,v]=bounds(pts), pixel=1/(maxCropScale*p.userUnit), eps=1e-6;
  const small=closed ? Math.min(u-x,v-y)<pixel || Math.abs(polygonArea(pts))<pixel**2
    : Math.hypot(u-x,v-y)<pixel;
  if (small || x<l-eps || y<t-eps || u>r+eps || v>b+eps)
    throw Error('Seleção fora da página, sem área ou muito pequena. Revise a região.');
}
// A captura usa a transformação original da página. Nunca inclui os controles da tela.
async function clip(snapshot,around,job,max=1900){
  const {d,turn,item:i}=snapshot;
  job.check();
  const p=await getPage(d,i.page);
  job.check();
  checkRegion(i,p);
  const rotation=(p.rotate+turn)%360,v=p.getViewport({scale:1,rotation});
  const pts=i.pts.map(a=>map(a,v)), closed=i.closed??i.pts.length>2;
  let [x,y,r,b]=bounds(pts);
  // Uma linha tem espessura nula. O recorte representa a faixa da medição.
  const pad=around?Math.max(20,Math.max(r-x,b-y)*.22):closed?0:Math.max(2,Math.max(r-x,b-y)*.025);
  x=Math.max(0,x-pad); y=Math.max(0,y-pad);
  r=Math.min(v.width,r+pad); b=Math.min(v.height,b+pad);
  if (r-x<.01 || b-y<.01) throw Error('Seleção fora da página ou muito pequena. Revise a região.');
  const k=Math.min(maxCropScale,max/Math.max(r-x,b-y)), c=canvas();
  c.width=Math.ceil((r-x)*k); c.height=Math.ceil((b-y)*k);
  const ctx=c.getContext('2d');
  try{
    job.task=p.render({canvas:c,viewport:p.getViewport({scale:k,rotation}),transform:[1,0,0,1,-x*k,-y*k]});
    await job.task.promise;
    job.check();
    if (!around){
      ctx.save();
      ctx.resetTransform();
      ctx.globalCompositeOperation='destination-in';
      ctx.beginPath();
      for (const a of pts) ctx.lineTo((a[0]-x)*k,(a[1]-y)*k);
      if (closed){
        ctx.closePath();
        ctx.fill('evenodd');
      }else{
        ctx.lineCap=ctx.lineJoin='round';
        ctx.lineWidth=2*pad*k;
        ctx.stroke();
      }
      ctx.globalCompositeOperation='destination-over';
      ctx.fillStyle='white';
      ctx.fillRect(0,0,c.width,c.height);
      ctx.restore();
    }
    return {c,k,p,view:v,rect:[x,y,r,b],rotation};
  }catch(e){release(c);throw e;}
}
// Texto de uma área fechada em coordenadas originais, independente do zoom e da rotação.
// Em contornos côncavos, testar só a caixa ou os quatro cantos inclui cotas de outra vista.
function regionText(t,i,context,local){
  const chosen=[], nearby=[];
  const pts=i.pts, rect=bounds(pts), outer=context && bounds(context);
  const closed=i.closed??pts.length>2;
  const mask=new Path2D();
  for (const p of pts) mask.lineTo(...p);
  mask.closePath();
  const ctx=canvas().getContext('2d');
  function crosses(q){
    // Uma borda que entra no interior do retângulo orientado do texto separa o trecho.
    const [x,y]=q[0], u=q[1][0]-x, v=q[1][1]-y, w=u*u+v*v;
    if (!w) return true;
    const h=(q[3][1]-y)*u-(q[3][0]-x)*v;
    const local=pts.map(([a,b])=>[(a-x)*u+(b-y)*v,(b-y)*u-(a-x)*v]);
    return crossesScale(local,[0,0,w,h],true);
  }
  try{
    for (const a of t.items){
      if (!a.str?.trim()) continue;
      // A folga acima e abaixo das letras não decide a leitura. Uma seleção justa ao texto continua válida.
      const q=positioned(a,.1,.6);
      const hits=closed?q.filter(p=>inside(p,rect) && ctx.isPointInPath(mask,...p,'evenodd')).length:0;
      if (hits===4 && !crosses(q)) {chosen.push(a);continue;}
      const [l,t,r,b]=bounds(q);
      if (closed && i.kind!=='Página' && l<rect[2] && r>rect[0] && t<rect[3] && b>rect[1] && (hits || crosses(q)))
        i.textCut=true;
      if (outer && q.every(p=>inside(p,outer))) nearby.push(a);
    }
  }finally{release(ctx.canvas);}
  const lines=words=>words.map((a,j)=>{
    const prev=words[j-1];
    if (!prev) return a.str;
    const gap=dist(positioned(prev)[1],positioned(a)[0]);
    return (prev.hasEOL || gap>Math.max(a.height,prev.height,4)*3?'\n':' ')+a.str;
  }).join('').trim();
  const text=lines(chosen);
  // Não calcule com uma leitura truncada, que pode ocultar uma segunda medida conflitante.
  if (local && text.length>32000) throw Error('Há muito texto para identificar os valores. Selecione uma área menor.');
  i.text=local?text:text.slice(0,i.kind==='Página'?6000:2000);
  if (i.text.length<text.length) i.textTruncated=true;
  if (nearby.length) i.surroundingText=lines(nearby).slice(0,1200);
}
async function collect(m){
  const job=beginJob(), d=active, n=d.page, scope=m.scope||'Automático';
  captures.get(m.request)?.abort();
  captures.set(m.request,job);
  try{
    // O contexto explícito não inclui seleções invisíveis de outra vista.
    const selectionOnly=['Somente seleção','Seleção e entorno'].includes(scope);
    const chosen=scope==='Prancha atual' ? items.filter(here)
      : scope==='PDF completo' ? items.filter(i=>source(i)===d)
      : selectionOnly ? items.filter(i=>i.kind!=='Página') : items;
    if (m.local && items.length && !chosen.length)
      throw Error('As seleções estão fora do contexto atual. Revise o alcance ou selecione a vista desejada.');
    const regions=chosen.map(snapshot), data=[], texts=[];
    if (selectionOnly && !regions.length)
      throw Error('Desenhe uma seleção antes de enviar.');
    const full=!m.local && scope.includes('completo');
    // A página inteira já pode estar entre as evidências reabertas da conversa.
    const hasPage=regions.some(s=>s.d===d && s.item.page===n && s.item.kind==='Página');
    if (!regions.length || (!hasPage && ((!m.local && scope==='Prancha atual') || full))){
      const turn=d.turn, p=await getPage(d,n);
      job.check();
      regions.push({d,turn,item:{page:n,...origin(d),pts:box(p.view),closed:true,kind:'Página',measure:'Prancha inteira'}});
    }
    const around=['Automático','Seleção e entorno'].includes(scope);
    let bytes=0;
    for (const snap of regions){
      const i=snap.item;
      if (m.local){
        const p=await getPage(snap.d,i.page);
        job.check();
        checkRegion(i,p);
        if ((i.closed??i.pts.length>2) && !i.template){
          regionText(await p.getTextContent(),i,null,true);
          job.check();
        }
        continue;
      }
      const {c,k,rotation,rect,view,p}=await clip(snap,around,job);
      try{
        i.rotation=rotation;
        // Abaixo de 108 ppp, letras pequenas da prancha podem ficar ilegíveis na imagem.
        if (k<1.5) i.reduced=true;
        i.crop=box(rect).map(a=>view.convertToPdfPoint(...a));
        data.push(c.toDataURL('image/png').split(',')[1]);
        bytes+=data.at(-1).length;
        if (bytes>28000000) throw Error('Recortes muito grandes. Reduza a seleção.');
      }finally{release(c);}
      // O modo estrito só transmite a imagem mascarada. OCR e entorno não são a medida.
      if (scope!=='Somente seleção' && (!full || i.kind!=='Página')){
        try{
          regionText(await p.getTextContent(),i,around && i.kind!=='Página'?i.crop:null,false);
        }catch{ i.textUnavailable=true; } // Uma camada de texto danificada não impede ler a imagem.
        job.check();
      }
    }
    if (full){
      let left=52000;
      for (let j=1;j<=d.doc.numPages && left>0;j++){
        job.check();
        const p=await getPage(d,j);
        job.check();
        const t=await p.getTextContent();
        job.check();
        const text=t.items.map(a=>a.str).join(' ').slice(0,left);
        texts.push({page:j,text,...origin(d)});
        left-=text.length+20;
      }
    }
    job.check();
    send('capture',{request:m.request,refs:regions.map(r=>r.item),data,texts,pages:d.doc.numPages,...origin(d)});
  }catch(e){
    if (!job.signal.aborted) throw e;
  }finally{
    if (captures.get(m.request)===job) captures.delete(m.request);
  }
}

// Sobreposição visual, sem modificar os recortes originais enviados à conversa.
const stage=$('stage');
const initialComparison='Alinhamento inicial pelo centro. Arraste B ou use as setas para ajustar. Confira um terceiro ponto antes de comparar.';
const alignedComparison='Alinhamento por dois pontos. Confira um terceiro ponto e ajuste B. As escalas são visuais, sem validação de medidas.';
const shortComparison='Referências próximas demais. Escolha dois pontos mais afastados em cada desenho.';
const scaleComparison='Escala fora do intervalo permitido. Confira os dois pontos em cada desenho.';
function pointHint(n){
  return 'Marque o ponto '+(n%2+1)+' em '+(n<2?'A':'B')+'. Use os mesmos dois pontos na mesma ordem.';
}
function showComparisonHint(target,text){
  const split=text.indexOf('. ')+1;
  if (!split) { target.textContent=text; return; }
  const summary=document.createElement('strong');
  summary.textContent=text.slice(0,split);
  target.replaceChildren(summary,text.slice(split));
}
// A altura das instruções não pode mover os desenhos entre um clique e outro.
// A grade mede a maior mensagem na largura e fonte disponíveis. Só a atual é anunciada.
for (const text of [initialComparison,alignedComparison,shortComparison,scaleComparison,pointHint(0),pointHint(2)]){
  const measure=document.createElement('span');
  measure.setAttribute('aria-hidden','true');
  showComparisonHint(measure,text);
  $('orientacao').append(measure);
}
function updateComparison(){
  const s=comparison;
  if (!s?.b) return;
  // Durante a digitação, mantenha a última transformação válida de B.
  for (const id of ['factor','angle']){
    const field=$(id), value=field.valueAsNumber;
    if (value>=+field.min && value<=+field.max) s[id]=value;
  }
  const factor=s.scale*s.factor/100, angle=s.angle;
  const placing=s.anchors?.length;
  const modeA=placing<2;
  // Os quatro pontos precisam ser marcados sem alterar a transformação de B.
  for (const id of ['opacity','factor','angle']) $(id).disabled=!!s.anchors;
  s.a.style.transform='translate('+s.left+'px,'+s.top+'px) scale('+s.scale+')';
  s.b.style.transform='translate('+s.x+'px,'+s.y+'px) rotate('+angle+'deg) scale('+factor+') translate(-50%,-50%)';
  s.a.style.opacity=placing>=2?'0':'1';
  s.b.style.opacity=modeA?'0':placing>=2?'1':+$('opacity').value/100;
  stage.style.cursor=s.anchors?'crosshair':'move';
  const text=s.anchors?pointHint(placing):(s.summary||initialComparison);
  if ($('quality').textContent!==text) showComparisonHint($('quality'),text);
}
function fitComparison(){
  const s=comparison;
  if (!s?.b || !stage.clientWidth || !stage.clientHeight) return;
  const cx=stage.clientWidth/2, cy=stage.clientHeight/2;
  const scale=Math.min(stage.clientWidth/Math.max(s.a.width,s.b.width),stage.clientHeight/Math.max(s.a.height,s.b.height))*.92;
  // Conserve o deslocamento de B e os pontos já marcados no referencial de A.
  if (s.scale){
    const ratio=scale/s.scale;
    const project=([x,y])=>[cx+(x-s.cx)*ratio,cy+(y-s.cy)*ratio];
    [s.x,s.y]=project([s.x,s.y]);
    if (s.anchors) s.anchors=s.anchors.map(project);
  }else{
    s.x=cx; s.y=cy;
  }
  s.cx=cx; s.cy=cy; s.scale=scale;
  s.left=cx-s.a.width*scale/2;
  s.top=cy-s.a.height*scale/2;
  s.offset=null;
  updateComparison();
}
new ResizeObserver(fitComparison).observe(stage);
function resetComparison(){
  const s=comparison;
  if (!s?.b) return;
  s.scale=0;
  s.anchors=s.summary=null;
  $('angle').value=0;
  $('factor').value=100;
  $('opacity').value=50;
  fitComparison();
}
function stopComparison(){
  comparison?.job.abort();
  if (comparison?.a) release(comparison.a);
  if (comparison?.b) release(comparison.b);
  comparison=null;
  stage.replaceChildren();
}
async function overlay(){
  if (items.length<2) return note('Faça a seleção A e use + Seleção para marcar B.');
  const [a,b]=items.slice(0,2).map(snapshot);
  stopComparison();
  const s=comparison={job:beginJob()};
  $('compare').showModal();
  $('quality').textContent='Preparando recortes…';
  try{
    s.a=(await clip(a,false,s.job,1700)).c;
    s.b=(await clip(b,false,s.job,1700)).c;
    s.job.check();
    stage.append(s.a,s.b);
    resetComparison();
    stage.focus();
  }catch(e){
    if (!s.job.signal.aborted) {$('compare').close();throw e;}
  }
}
function alignPoint(s,p){
  s.anchors.push(p);
  if (s.anchors.length<4) return;
  const [a,b,c,d]=s.anchors;
  s.anchors=null;
  if (Math.min(dist(a,b),dist(c,d))<12){
    s.summary=shortComparison;
    return;
  }
  const k=dist(a,b)/dist(c,d), angle=Math.atan2(b[1]-a[1],b[0]-a[0])-Math.atan2(d[1]-c[1],d[0]-c[0]);
  if (100*k<+$('factor').min || 100*k>+$('factor').max){
    s.summary=scaleComparison;
    return;
  }
  const dx=s.x-c[0],dy=s.y-c[1];
  s.x=a[0]+k*(dx*Math.cos(angle)-dy*Math.sin(angle));
  s.y=a[1]+k*(dx*Math.sin(angle)+dy*Math.cos(angle));
  $('angle').value=(angle*180/Math.PI).toFixed(4);
  $('factor').value=(100*k).toFixed(4);
  s.summary=alignedComparison;
}
stage.onpointerdown=e=>{
  const s=comparison;
  if (!s?.b) return;
  const r=stage.getBoundingClientRect();
  if (s.anchors){
    alignPoint(s,[e.clientX-r.left,e.clientY-r.top]);
    return updateComparison();
  }
  stage.setPointerCapture(e.pointerId);
  s.offset=[e.clientX-s.x,e.clientY-s.y];
};
stage.onpointermove=e=>{
  const s=comparison;
  if (!s?.offset) return;
  s.x=e.clientX-s.offset[0]; s.y=e.clientY-s.offset[1]; s.summary=null;
  updateComparison();
};
stage.onpointerup=stage.onpointercancel=()=>{if (comparison) comparison.offset=null;};
stage.onkeydown=e=>{
  const shift={ArrowLeft:[-1,0],ArrowRight:[1,0],ArrowUp:[0,-1],ArrowDown:[0,1]}[e.key];
  if (!shift || !comparison?.b || comparison.anchors) return;
  e.preventDefault();
  comparison.x+=shift[0]*(e.shiftKey?10:1);
  comparison.y+=shift[1]*(e.shiftKey?10:1);
  updateComparison();
};
$('compare').onclose=stopComparison;
$('close').onclick=()=>$('compare').close();
$('reset').onclick=resetComparison;
$('align').onclick=()=>{if(comparison?.b){resetComparison();comparison.anchors=[];updateComparison();}};
$('opacity').oninput=$('factor').oninput=$('angle').oninput=updateComparison;
for (const id of ['factor','angle']){
  $(id).onchange=()=>{if (comparison?.b) $(id).value=comparison[id];};
}

async function selectTool(m){
  if (!active) return;
  const d=active;
  switch (m.name){
    case 'Miniaturas':
      $('thumbs').hidden=!$('thumbs').hidden;
      pressed('thumb',!$('thumbs').hidden);
      return thumbnails();
    case 'Ajustar página':return render(d.page,'page');
    case 'Ajustar largura':return render(d.page,'width');
    case 'Zoom':return magnify(1.25);
    case 'Girar':
      d.turn=(d.turn+90)%360;
      thumbnails();
      return render(d.page,d.fit);
    case 'Limpar seleção':
      searchId++; showHits();
      items=[]; multi=false; tool='Retângulo'; cancelGesture(); return sync();
    case 'Adicionar seleção':multi=true;return paint();
    case 'Ocorrência anterior':return step(-1);
    case 'Próxima ocorrência':return step(1);
    case 'Unidades':$('unit').focus();return note('Escolha m, cm ou mm no rodapé. A cota de calibração é informada em metros.');
    case 'Encaixe em vértices':
      snap=!snap;
      paint();
      if (!snap) note('Encaixe desativado.');
      return loadVertices();
    case 'Sobreposição':case 'Sobrepor':case 'Alinhar versões':return overlay();
    case 'Gabarito':
      if (!vp || !pageScales().length) throw Error('Calibre uma dimensão conhecida nesta página antes de posicionar o gabarito.');
      template=newTemplate(m);
      break;
  }
  tool=m.name==='Retângulo' && m.measure?'Medir retângulo':m.name;
  cancelGesture();
  const instructions={
    'Calibrar escala por desenho':'Trace a cota conhecida dentro da última seleção. Sem seleção, a escala vale na página inteira.',
    'Gabarito':'Posicione o centro na região calibrada. Arraste para mover e use o rodapé para ajustar. A simulação usa as dimensões informadas.',
    'Ângulo':'Marque três pontos. O segundo é o vértice do ângulo.',
    'Círculo':'Arraste do centro até a borda. Para obter o diâmetro, calibre a escala.',
    'Distância':'Arraste entre dois pontos na região calibrada.'
  };
  note(instructions[tool]||(poly()?'Marque os vértices. Enter conclui e Esc cancela.':'Arraste para selecionar. Ctrl adiciona uma região. Arraste a etiqueta para mover.'));
}

for (const [id,name] of Object.entries({thumb:'Miniaturas',fit:'Ajustar largura',rotate:'Girar',plus:'Zoom',
  snap:'Encaixe em vértices',back:'Ocorrência anterior',forward:'Próxima ocorrência',clear:'Limpar seleção',overlay:'Sobreposição'}))
  onClick(id,()=>selectTool({name}));
onClick('primary',()=>activate(main));
onClick('ref',()=>activate(reference));
onClick('prev',()=>render(active.page-1,active.fit));
onClick('next',()=>render(active.page+1,active.fit));
onClick('out',()=>magnify(.8));
onClick('templateRotate',()=>orientTemplate(false));
onClick('templateMirror',()=>orientTemplate(true));
onClick('templateDone',()=>selectTool({name:'Retângulo'}));
onClick('add',()=>{multi=!multi;paint();});
onClick('search',()=>locate($('find').value));
$('num').onchange=run(e=>active?.doc && render(+e.target.value,active.fit));
$('num').onkeydown=e=>{if (e.key==='Enter') e.target.blur();};
$('find').oninput=e=>{if (active?.doc) resetSearch(e.target.value);};
$('find').onkeydown=e=>{
  if (e.key==='Enter' && active?.doc){
    if (active.matches.length && active.query===e.target.value.trim()) run(step)(e.shiftKey?-1:1);
    else $('search').click();
  }
};
$('unit').onchange=()=>{
  items.forEach(a=>a.measure=measureText(a));
  sync();
};
let resizeTimer, posicaoAnterior;
function registrarPosicao(busca=null){
  const largura=scroll.clientWidth, altura=scroll.clientHeight;
  if (!vp || !largura || !altura) return;
  posicaoAnterior={largura,altura,limite:scroll.scrollWidth-largura,x:scroll.scrollLeft,y:scroll.scrollTop,busca};
}
scroll.onscroll=()=>{
  // O navegador pode limitar a rolagem antes de avisar o ResizeObserver.
  // Só uma mudança de posição na mesma área representa uma rolagem independente.
  const p=posicaoAnterior;
  if (p && scroll.clientWidth===p.largura && scroll.clientHeight===p.altura &&
      (scroll.scrollLeft!==p.x || scroll.scrollTop!==p.y)) registrarPosicao();
  scheduleDetail();
};
scroll.onwheel=e=>{
  if (!e.ctrlKey) return;
  e.preventDefault();
  run(magnify)(e.deltaY<0?1.2:1/1.2,e.clientX,e.clientY);
};
new ResizeObserver(()=>{
  const p=posicaoAnterior, largura=scroll.clientWidth, altura=scroll.clientHeight;
  if (vp && p && largura>0 && altura>0 && (largura!==p.largura || altura!==p.altura)){
    const limite=scroll.scrollWidth-largura;
    // Com duas canaletas reservadas o Edge pode limitar o avanço antes de
    // scrollWidth - clientWidth. A largura total inclui essas canaletas.
    const preservada=(Math.abs(scroll.scrollLeft-p.x)<=1 ||
      (scroll.scrollLeft<p.x && scroll.scrollLeft>=scroll.scrollWidth-scroll.offsetWidth-1)) &&
      Math.abs(scroll.scrollTop-Math.min(p.y,scroll.scrollHeight-altura))<=1;
    // O painel de resultados abre depois de localizar o texto na largura anterior.
    const busca=preservada && p.busca?.id===searchId && items.includes(p.busca.item) ? p.busca : null;
    if (busca) centralizarRegiao(busca.item);
    else if (!active.fit && preservada && largura!==p.largura && Math.abs(p.x-p.limite/2)<=1)
      scroll.scrollLeft=limite/2;
    registrarPosicao(busca);
  }
  clearTimeout(resizeTimer);
  resizeTimer=setTimeout(run(()=>{
    if (!vp || scroll.clientWidth<32 || scroll.clientHeight<32) return;
    if (active.fit){
      const busca=posicaoAnterior?.busca;
      return render(active.page,active.fit,busca?.id===searchId && items.includes(busca.item)
        ? {busca} : {x:scroll.scrollLeft,y:scroll.scrollTop});
    }
    scheduleDetail();
  }),120);
}).observe(scroll);
document.onkeydown=e=>{
  if(e.ctrlKey && !e.shiftKey && e.key.toLowerCase()==="o"){e.preventDefault();send("choose");return;}
  if (!active?.doc || $('compare').open || $('warning').open) return;
  if (e.ctrlKey && e.key.toLowerCase()==='f') {e.preventDefault();$('find').focus();$('find').select();return;}
  if (e.target.matches('input,select,button')) return;
  if (e.key===' ') {space=true;e.preventDefault();svg.style.cursor='grab';}
  if (e.key==='Escape') {cancelGesture();searchId++;showHits();}
  if (e.key==='Enter' && !gesture && poly() && tool!=='Ângulo') guardGesture(calculate);
  if (e.key==='Backspace' && poly()) {e.preventDefault();if (!gesture) {points.pop();paint();}}
};
document.onkeyup=e=>{if (e.key===' ') {space=false;svg.style.cursor='';}};
window.onblur=()=>{space=false;svg.style.cursor='';if (gesture) cancelGesture();};
window.onpagehide=()=>{stopView();dispose(main);dispose(reference);dispose(pendingReference);};

host.addEventListener('message',async({data:m})=>{
  if (!m || typeof m!=='object') return;
  try{
    if (m.type==='open') return await open(m);
    if (!active?.doc || m.key!==key) return;
    switch (m.type){
      case 'reference':
        try{
          await openReference(m);
          if (m.key===key) send('referenceResult',{request:m.request});
        }catch(e){
          if (m.key===key) send('referenceResult',{request:m.request,error:e.message||String(e)});
        }
        break;
      case 'capture':await collect(m);break;
      case 'cancel':captures.get(m.request)?.abort();break;
      case 'goto':await go(m.item);break;
      case 'remove':
        if (Number.isInteger(m.index) && m.index>=0 && m.index<items.length){
          cancelGesture();
          items.splice(m.index,1);
          sync();
        }
        break;
      case 'calibrated':await calibrated(m.scale);break;
      case 'search':await locate(m.text,m.exact);break;
      case 'tool':await selectTool(m);break;
    }
  }catch(e){
    if (m.key===key) send('error',{request:m.request,text:e.message||String(e)});
  }
});
send('ready');
