// Inventário independente da busca cadastral. As duas vistas usam a mesma seleção e a mesma posição UTM.
globalThis.LugaresVNI=(()=>{
 "use strict";
 const categorias={
  administracao:["Governo e serviços públicos","▥","#32538b"],educacao:["Educação","✎","#614398"],
  saude:["Saúde","✚","#b33342"],religiao:["Templos e cemitérios","✝","#745239"],
  combustivel:["Postos de combustível","⛽","#af5518"],praca:["Praças e parques","♣","#247551"],
  hospedagem:["Hospedagem e alimentação","☕","#885439"],comercio:["Comércio","▣","#904469"],
  servicos:["Bancos e serviços","$","#136d73"],acesso:["Acessos e pontes","↗","#385f79"],
  turismo:["Cultura e turismo","★","#a25b0a"],transporte:["Transporte","⇆","#236f93"],
  infraestrutura:["Infraestrutura","⚡","#575570"],esporte:["Esporte e lazer","⚑","#15706b"],
  natureza:["Paisagem natural","▲","#397241"],territorio:["Localidades","◎","#355a43"],via:["Mobilidade","↔","#9d403d"]
 };
 const normal=s=>s.normalize('NFD').replace(/[\u0300-\u036f]/g,'').toLowerCase().replace(/[^a-z0-9]+/g,' ').trim();
 function indexar(dados){
  if(dados.crs!==31984||!Array.isArray(dados.pontos))throw Error('Referência espacial inválida');
  const ids=new Set(),indice=new Map(),lista=[];
  for(const r of dados.pontos){
   if(!r.id||ids.has(r.id)||!r.nome||!categorias[r.categoria]||!Array.isArray(r.modelos))continue;
   ids.add(r.id);
   const p={...r,busca:normal([r.nome,...r.aliases,r.bairro,r.bairroQgis,r.endereco].join(' '))};
   if(!Array.isArray(p.utm)||p.utm.length!==2||!p.utm.every(Number.isFinite))p.utm=null;
   lista.push(p);
   for(const f of p.modelos){
    if(!indice.has(f))indice.set(f,[]);
    indice.get(f).push(p);
   }
  }
  lista.sort((a,b)=>a.prioridade-b.prioridade||a.nome.localeCompare(b.nome,'pt-BR'));
  return {lista,indice};
 }
 function pesquisar(lista,termo,categoria){
  const termos=normal(termo).split(' ');
  return lista.filter(p=>(!categoria||p.categoria===categoria)&&termos.every(t=>p.busca.includes(t)));
 }
 function criar(dados,{mundo,centralizar,desenhar,janela,abrirFicha,limparFicha}){
  const {lista,indice}=indexar(dados),$=id=>document.getElementById(id);
  const painel=$('painelLugares'),botao=$('abrirLugares'),ficha=$('lugarAtual'),filtro=$('categoriaLugar'),campo=$('buscarLugar'),listaUI=$('listaLugares'),ligar=$('mostrarLugares');
  let atual=null,visiveis=lista,ativos=true;
  const mostrar=p=>ativos&&p.utm&&(!filtro.value||p.categoria===filtro.value);
  const elemento=(tag,texto,classe)=>{const e=document.createElement(tag);e.textContent=texto;if(classe)e.className=classe;return e};
  const atualizar=()=>{desenhar();janela()?.atualizarLugares?.()};
  function painelVisivel(abrir){
   painel.hidden=!abrir;botao.setAttribute('aria-expanded',String(abrir));botao.classList.toggle('ligado',abrir);
   ficha.hidden=abrir||!atual;
   if(abrir){listar();campo.focus();campo.select()}
   atualizar();
  }
  function detalhes(p){
   ficha.replaceChildren();
   const fechar=elemento('button','×','fecharLugar');
   fechar.setAttribute('aria-label','Fechar identificação');fechar.onclick=()=>limpar(true);
   const nome=elemento('strong',p.nome);
   const sub=elemento('div',[p.endereco,p.bairro].filter(Boolean).join(' • ')||categorias[p.categoria][0],'subLugar');
   const info=elemento('details','');
   info.append(elemento('summary',p.situacao+' · '+(p.modelos.length?'modelo em revisão':p.utm?'posição de referência':'sem posição confirmada')));
   for(const t of [p.observacao,p.verificacao,p.precisao,p.utm&&'UTM 24S · '+p.utm.join(' E  ')+' N',
    p.utm&&[p.latitude,p.longitude].join(', '),p.modelos.length&&'Modelos · '+p.modelos.join(', '),
    'Confiança · '+Object.entries(p.confianca).map(([k,v])=>({posicao:'posição'}[k]||k)+' '+v).join(', '),
    'Levantamento em '+p.levantamento,p.fonte,...(p.referencias||[]),p.licenca])if(t)info.append(elemento('p',t));
   ficha.append(fechar,nome,sub,info);
   const ir=elemento('button',janela()?'Ver no 2D':'Ver no 3D','acaoLugar');
   ir.hidden=!p.utm||$('modo3d').hidden;ir.onclick=()=>{$('modo3d').click();detalhes(p)};
   ficha.append(ir);
   if(p.utm&&!$('modo3d').hidden){
    const ver=elemento('button','Street View','acaoLugar');
    ver.title='Abrir panorama no Google Maps, se disponível';
    const [lat,lon,rumo]=p.panorama||[p.latitude,p.longitude];
    ver.onclick=()=>window.open('https://www.google.com/maps/@?api=1&map_action=pano&viewpoint='+lat+','+lon+(Number.isFinite(rumo)?'&heading='+rumo:''),'_blank','noopener');
    ficha.append(ver);
   }
   const outros=new Set(p.modelos.flatMap(k=>indice.get(k)||[]));
   outros.delete(p);
   if(outros.size){
    const grupo=elemento('details','');grupo.append(elemento('summary','Também neste edifício ('+outros.size+')'));
    for(const q of outros){const b=elemento('button',q.nome,'acaoLugar');b.onclick=()=>selecionar(q);grupo.append(b)}
    ficha.append(grupo);
   }
  }
  function selecionar(p,doModelo=false){
   if(!p)return;
   if(!doModelo){ativos=ligar.checked=true;$('creditoLugares').hidden=false}
   if(filtro.value&&p.categoria!==filtro.value)filtro.value='';
   if(!doModelo)limparFicha?.();
   atual=p;detalhes(p);painelVisivel(false);
   if(!p.utm)return;
   if(!doModelo){
    centralizar(p);
    if(janela())janela().irLugar?.(p,true);
    else abrirFicha(p);
   }
   atualizar();
  }
  function limpar(restaurar=false){
   atual=null;ficha.hidden=true;ficha.replaceChildren();
   if(restaurar)janela()?.restaurarSelecao?.();
   atualizar();
  }
  function listar(){
   visiveis=pesquisar(lista,campo.value,filtro.value);
   $('totalLugares').textContent=visiveis.length+' resultados · '+visiveis.filter(p=>p.utm).length+' no mapa';
   listaUI.replaceChildren();
   let inicio=0;
   function mais(){
    for(const p of visiveis.slice(inicio,inicio+30)){
     const [rotulo,icone,cor]=categorias[p.categoria],b=elemento('button',''),s=elemento('span',icone);
     s.style.background=cor;s.setAttribute('aria-hidden','true');
     const txt=elemento('div',p.nome);
     txt.append(elemento('small',[p.bairro||rotulo,p.utm?p.situacao:'sem posição confirmada'].join(' · ')));
     b.append(s,txt);b.onclick=()=>selecionar(p);listaUI.append(b);
    }
    inicio+=30;
    if(inicio<visiveis.length){const b=elemento('button','Mostrar mais');b.onclick=()=>{b.remove();mais()};listaUI.append(b)}
   }
   mais();listaUI.scrollTop=0;
  }
  for(const [id,[nome]] of Object.entries(categorias).sort((a,b)=>a[1][0].localeCompare(b[1][0],'pt-BR')))
   if(lista.some(p=>p.categoria===id))filtro.add(new Option(nome,id));
  campo.oninput=listar;campo.onkeydown=e=>{if(e.key==='Enter'&&visiveis.length)selecionar(visiveis[0])};
  painel.onkeydown=e=>{if(e.key==='Escape'){painelVisivel(false);botao.focus()}e.stopPropagation()};
  botao.hidden=false;botao.onclick=()=>painelVisivel(painel.hidden);
  $('fecharLugares').onclick=()=>painelVisivel(false);
  $('creditoLugares').hidden=false;
  filtro.onchange=()=>{if(atual&&!mostrar(atual))limpar(true);listar();atualizar()};
  ligar.onchange=()=>{ativos=ligar.checked;$('creditoLugares').hidden=!ativos;if(!ativos)limpar(true);atualizar()};
  function rotulos(ctx,projetar,livre,escala,alvos,texto=true){
   if(!ativos)return;
   ctx.save();ctx.textBaseline='middle';ctx.lineJoin='round';ctx.setLineDash([]);
   function marcar(p){
    if(!mostrar(p))return;
    const destaque=p===atual;
    if(!destaque&&escala<[0,.003,.018,.055,.13][p.prioridade])return;
    const centro=projetar(p);
    if(!centro)return;
    const [x,y]=centro,[,icone,cor]=categorias[p.categoria],raio=destaque?11:9;
    const titulo=(p.aliases.find(a=>a.length<20&&a.length>3&&a.length<p.nome.length)||p.nome).replace(/ • \d{6,}$/,'');
    const fonte=(destaque?'700 13':'600 12')+'px "Segoe UI"';
    ctx.font=fonte;
    const w=Math.ceil(ctx.measureText(titulo).width)+8;
    const direita=[x-raio-2,y-raio-3,x+raio+w+5,y+raio+3],esquerda=[x-raio-w-5,y-raio-3,x+raio+2,y+raio+3];
    let caixa,sinal=0;
    if(texto&&(destaque||escala>.014)){
     if(livre(...direita)){caixa=direita;sinal=1}
     else if(livre(...esquerda)){caixa=esquerda;sinal=-1}
    }
    if(!caixa){caixa=[x-raio-3,y-raio-3,x+raio+3,y+raio+3];if(!livre(...caixa))return}
    ctx.fillStyle=destaque?'#ce3029':cor;ctx.strokeStyle='white';ctx.lineWidth=2.5;
    ctx.beginPath();ctx.arc(x,y,raio,0,2*Math.PI);ctx.fill();ctx.stroke();
    ctx.fillStyle='white';ctx.font='bold 12px "Segoe UI Symbol"';ctx.textAlign='center';ctx.fillText(icone,x,y+.5);
    if(sinal){
     ctx.textAlign=sinal>0?'left':'right';ctx.font=fonte;ctx.fillStyle=destaque?'#a8201a':'#213446';
     ctx.lineWidth=3.5;ctx.strokeText(titulo,x+sinal*(raio+4),y);ctx.fillText(titulo,x+sinal*(raio+4),y);
    }
    alvos.push({lugar:p,caixa});
   }
   if(atual)marcar(atual);
   for(const p of lista)if(p!==atual)marcar(p);
   ctx.restore();
  }
  function traçar(ctx,s){
   if(!ativos)return;
   ctx.save();ctx.lineJoin='round';ctx.lineCap='round';ctx.setLineDash([]);
   function caminho(linhas,cor,w,poligono=false){
    ctx.beginPath();
    for(const linha of linhas)linha.forEach(([u,v],i)=>{const p=mundo(u,v);if(i)ctx.lineTo(...p);else ctx.moveTo(...p)});
    ctx.strokeStyle=cor;ctx.lineWidth=w;ctx.stroke();
    if(poligono){ctx.fillStyle='#dc352225';ctx.fill('evenodd')}
   }
   if(s>=.018&&(!filtro.value||filtro.value==='via'))caminho(ciclos,'#b34943',Math.max(1.6/s,18));
   if(atual){
    if(atual.linhas)caminho(atual.linhas,'#d52b23',3/s);
    if(atual.projecoes)for(const pol of atual.projecoes)caminho(pol,'#d52b23',2.4/s,true);
    else if(atual.perimetro)caminho([atual.perimetro],'#d52b23',2.4/s,true);
   }
   ctx.restore();
  }
  const ciclos=lista.filter(p=>p.id.startsWith('ciclovia-')).flatMap(p=>p.linhas||[]);
  return {rotulos,tracar:traçar,selecionar,limpar,atual:()=>atual,indice,dados,
   modo(){if(atual)detalhes(atual);painelVisivel(false)},
   identificar(id){const grupo=indice.get(id);if(!grupo?.length||!ativos){limpar();return}
    selecionar(grupo.includes(atual)?atual:grupo[0],true)}};
 }
 return {criar,indexar,pesquisar,categorias};
})();
