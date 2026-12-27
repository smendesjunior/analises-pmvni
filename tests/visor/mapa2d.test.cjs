// node --test tests/visor/mapa2d.test.cjs
const {test}=require('node:test');
const assert=require('node:assert/strict');
const fs=require('node:fs'), path=require('node:path'), os=require('node:os');
const {pathToFileURL}=require('node:url');
const {spawnSync}=require('node:child_process');
const pagina=fs.readFileSync(path.resolve(__dirname,'../../src/Pmvni.Imoveis/Visor/visor.html'),'utf8');
const script=pagina.match(/<script>([\s\S]*?)<\/script>/)[1];
function trecho(de,ate){
  const a=script.indexOf(de), b=script.indexOf(ate,a+1);
  assert.ok(a>=0 && b>a,de);
  return script.slice(a,b);
}

test('falhas das camadas avisam o host e uma nova tentativa pode completar a abertura',async()=>{
  const carregar=new Function('fetch','montar','$','enviar','return '+
    trecho('fetch("camadas.json")','new ResizeObserver(redimensionar)'));
  const mensagens=[],aviso={},camadas={origem:[0,0],camadas:[]};
  const abrir=resposta=>carregar(async()=>resposta,dados=>mensagens.push({tipo:'pronto',dados}),()=>aviso,m=>mensagens.push(m));
  await abrir({ok:false,status:500});
  await abrir({ok:true,json:async()=>{throw Error('JSON inválido');}});
  await abrir({ok:true,json:async()=>camadas});
  assert.deepEqual(mensagens,[
    {tipo:'erroCarga',mensagem:'500'},
    {tipo:'erroCarga',mensagem:'JSON inválido'},
    {tipo:'pronto',dados:camadas}
  ]);
});

test('as linhas que atravessam a janela têm rótulo mesmo com o ponto médio fora da vista',()=>{
  const maior=new Function('telaX','telaY','larguraLivre','H',
    trecho('function recortarSegmento(', 'function desenharRotulos(')+'return maiorTrecho;')(x=>x,y=>y,()=>500,400);
  const linha=maior({g:[[-2000,40,185,40],[30,500,100,450],[515,400,580,0]]},5);
  assert.deepEqual(linha.s,[5,40,185,40]);
  assert.equal(linha.comp,180);
  assert.deepEqual(maior({g:[[25,900,25,-500]]},10).s,[25,390,25,10]);
  assert.equal(maior({g:[[5,1,5,1],[1000,60,2000,80]]},0).s,null);
});

test('o índice mantém as posições originais sem criar uma extensão fictícia para formas vazias',()=>{
  const {indexar,noQuadro,parteValida}=new Function(
    trecho('function parteValida(','function montar(')+trecho('function indexar(', '// Cor escolhida')+
    trecho('const intersecta =','function desenhar(')+'return {indexar,noQuadro,parteValida};')();
  assert.equal(parteValida([1,1,1,2,1,3,1,1],'poligono'),false);
  assert.equal(parteValida([1,1,2,2,1,3,1,1],'poligono'),true);
  assert.equal(parteValida([1,1],'linha'),false);
  const vazio={f:[{},{}]}; indexar(vazio);
  assert.deepEqual(noQuadro(vazio,[1,1,2,2]),[]);
  const c={f:Array.from({length:100},(_,i)=>i%2 ? {b:[i,i,100,100],i,w:i*5} : {})};
  indexar(c);
  assert.deepEqual(noQuadro(c,[4,4,5,5]).map(f=>f.i),[1,3,5]);
  assert.equal(noQuadro(c,[-100,-100,120,120]).length,50);
  assert.equal(c.maxW,495);
});

test('satélite reduz resolução em 4K, troca o provedor em zoom alto e avisa uma vez',()=>{
  const imagens=[], avisos=[];
  class Imagem {constructor(){imagens.push(this);}}
  const criar=new Function('Image','enviar','W','H',
    'let vis={cx:0,cy:0,s:1}, dpr=1, satelite=true, origem=[270000,7750000];'+
    'const document={getElementById(){return null;}}; const desenhar=()=>{};'+
    trecho('const A = 6378137','function aplicarTransformacao(')+
    trecho('const urlGoogle =','// ---------- desenho ----------')+'return desenharSatelite;');
  criar(Imagem,m=>avisos.push(m),7680,4320)();
  assert.ok(imagens.length>0 && imagens.length<=120);
  imagens.length=0;
  const desenhar=criar(Imagem,m=>avisos.push(m),800,600);
  desenhar();
  const originais=imagens.splice(0);
  assert.ok(originais.length>0);
  assert.ok(originais.every(i=>i.src.endsWith('z=20')));
  originais.forEach(i=>i.onerror());
  desenhar();
  assert.ok(imagens.length>0 && imagens.every(i=>i.src.includes('MapServer/tile/18/')));
  imagens.forEach(i=>i.onerror());
  assert.deepEqual(avisos,[{tipo:'sateliteErro'}]);
});

// Exercita a página embutida com Canvas e Path2D nativos e mensagens simuladas do
// WebView2. Não inicia o Editor, não abre perfil pessoal e não acessa a base real.
const edge=[process.env['ProgramFiles(x86)'],process.env.ProgramFiles,process.env.LOCALAPPDATA]
  .filter(Boolean).map(p=>path.join(p,'Microsoft/Edge/Application/msedge.exe')).find(p=>fs.existsSync(p));
function executarCenarios(){
  const mensagens=[];
  window.chrome??={};
  window.chrome.webview={
    addEventListener(tipo,fn){if(tipo==='message') window.receber=data=>fn({data});},
    postMessage(m){mensagens.push(m); if(m.tipo==='pronto') setTimeout(conferir,0);}
  };
  const caixa=(x,y,l,h)=>[x,y,x+l,y,x+l,y+h,x,y+h,x,y];
  const camada=(id,tipo,...f)=>({id,tipo,f,nome:id,visivel:true});
  const dados={origem:[270000,7750000],extensao:[0,0,800,600],bairros:[],camadas:[
    camada('limite','poligono',{g:[caixa(0,0,800,600)]}),
    camada('zoneamento','poligono',
      {r:'Z1',l:[135,300],g:[caixa(0,0,270,600),caixa(65,210,40,50),caixa(306,420,40,42)]},
      {r:'Z2',l:[675,320],g:[caixa(600,200,150,320)]}),
    camada('bairros','poligono',{r:'Centro',l:[40,150],g:[caixa(0,0,100,200)]}),
    camada('lotes','poligono',{g:[],r:'1234'},{g:[caixa(50,50,700,500)],r:'12345'},
      {g:[caixa(350,240,110,120)],r:'12346'}),
    camada('edificacoes','poligono',{g:[caixa(310,250,210,100),caixa(385,253,15,94)],i:'001',li:[380,300]}),
    camada('numeros','ponto',{r:'APP',g:[[370,310]],loteConfirmado:null},{r:'Área verde',g:[[370,320]],loteConfirmado:2}),
    camada('hidro','linha',{g:[[0,30,800,30]],w:10,canalizado:true},{g:[[10,540,10,590]]}),
    camada('dnit','poligono',{w:40,g:[caixa(0,0,10,10)]},{w:55,g:[caixa(0,0,15,15)]}),
    camada('pmuVias','linha',{g:[[0,300,800,300]],r:'Rua A',refPmu:0,trechoQgis:2})
  ]};
  window.fetch=async()=>({ok:true,json:async()=>dados});
  const finalizar=resultado=>{document.title='TESTE_2D '+resultado;};
  window.onerror=m=>finalizar(m);
  function conferir(){
    try{
      const {quadro,escolherNoPonto,clicarNoNome,porId,vis,telaX,telaY,atualizarEscala,larguraLivre}=window.apiTeste;
      const verificar=(ok,mensagem)=>{if(!ok)throw Error(mensagem);};
      const $=id=>document.getElementById(id);
      const post=(tipo,params={})=>receber({tipo,...params});
      const ultimo=()=>mensagens.at(-1);
      const clicar=(x,y)=>escolherNoPonto(telaX(x),telaY(y));
      const itens=mensagens.find(m=>m.tipo==='camadas').lista;
      verificar(!itens.find(c=>c.id==='rural'),'não inferir rural sem perímetro urbano');
      verificar(itens.find(c=>c.id==='hidro').nome.includes('canalização'),'legenda de canalização');
      verificar(itens.find(c=>c.id==='app').nome.includes('estimadas'),'qualificar a faixa');
      verificar(!porId.lotes.f[1].verde && porId.lotes.f[2].verde,'área verde só no vínculo confirmado');
      verificar(porId.dnit.f.length===1 && porId.dnit.f[0].w===40,'ignorar faixa antiga de 55 m');
      verificar(visorTerreno.bairros(270000,7750000)[0].join(',')==='Centro,4,-15','coordenadas 3D do bairro');
      verificar(visorTerreno.lotes(270000,7750000)[0].g.length===0,'3D preserva o índice vazio');
      post('mostrar',{indices:[0],pedido:7});
      verificar(ultimo().tipo==='selecaoExibida' && !ultimo().encontrada,'não confirmar geometria ausente');
      post('mostrar',{indices:[1],pedido:8});
      post('paineis',{direita:240,camadas:true,estreita:false,recuo:350});
      verificar($('busca').getBoundingClientRect().left===350,'reservar Camadas, Satélite e Street View');
      post('paineis',{direita:240,camadas:true,estreita:true,recuo:266});
      verificar($('busca').getBoundingClientRect().left===10,'controles nativos na segunda linha em telas estreitas');
      post('paineis',{direita:240,camadas:true,estreita:false});
      verificar($('busca').getBoundingClientRect().left===222,'preservar hospedeiro sem botão de rua');
      verificar(Math.abs(telaX(400)-larguraLivre()/2)<.1,'seleção centralizada fora da ficha');
      const rect=id=>$(id).getBoundingClientRect();
      post('paineis',{direita:310,camadas:true,estreita:false,recuo:349,borda:1});
      verificar(rect('busca').top===9 && rect('busca').height===32 && rect('busca').left===349,
        'alinhar a busca com os três botões XAML, descontando a borda do host');
      verificar(rect('ferramentas').top===9 && rect('mapa').right-rect('ferramentas').right===319,
        'mesmo recuo superior e distância de 10 DIP da ficha');
      verificar(rect('busca').right+8<=rect('ferramentas').left,'folga entre busca e ferramentas');
      verificar(rect('busca').top+16===rect('campoBusca').top+rect('campoBusca').height/2,'centralizar texto');
      post('paineis',{direita:310,camadas:true,estreita:true,recuo:349,borda:1});
      const busca=$('campoBusca');
      busca.focus(); busca.value='123'; busca.dispatchEvent(new Event('input'));
      verificar(rect('sugestoes').top===89,'resultados não podem ficar sob a segunda linha nativa');
      post('lotesDaBusca',{busca:1,lotes:[{indice:0,rotulo:'vazio'},{indice:2,rotulo:'Lote 2'}]});
      verificar(![...$('sugestoes').children].some(b=>['vazio','1234'].includes(b.textContent)),
        'não sugerir lote sem geometria');
      verificar($('sugestoes').children.length===2,'busca local só inclui os dois lotes visíveis');
      {
        const menu=$('sugestoes'), primeiro=menu.firstElementChild;
        const externo=menu.getBoundingClientRect(), interno=primeiro.getBoundingClientRect();
        const raio=e=>parseFloat(getComputedStyle(e).borderTopLeftRadius);
        verificar(interno.left-externo.left===raio(menu)-raio(primeiro) &&
          interno.top-externo.top===raio(menu)-raio(primeiro),'cantos da sugestão alinhados ao menu');
      }
      busca.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}));
      verificar(busca.getAttribute('aria-expanded')==='false','Escape fecha a busca');
      busca.blur();
      const escala=vis.s;
      $('mais').click();
      verificar(vis.s>escala,'aproximar');
      $('menos').click();
      verificar(Math.abs(escala-vis.s)<1e-8,'afastar sem deslocar');
      quadro(); // o quadro atualiza os comandos que dependem da seleção
      $('aoLote').click();
      verificar(Math.abs(telaX(400)-larguraLivre()/2)<.1,'recentralizar o lote na parte livre');
      const moverPonteiro=(x,y)=>$('tela').dispatchEvent(new PointerEvent('pointermove',{isPrimary:true,clientX:x,clientY:y}));
      $('mais').click();
      const manual=[vis.cx,vis.cy,vis.s];
      moverPonteiro(larguraLivre()-2,240);
      post('paineis',{direita:370,camadas:true,estreita:true,recuo:349,borda:1});
      verificar([vis.cx,vis.cy,vis.s].every((x,i)=>x===manual[i]),'a alça da ficha não deve substituir o zoom manual nem mover o mapa');
      post('paineis',{direita:310,camadas:true,estreita:true,recuo:349,borda:1});
      for(const id of ['colorirZonas','colorirBairros','medir']){
        $(id).click();
        verificar($(id).getAttribute('aria-pressed')==='true','ligar '+id);
        $(id).click();
        verificar($(id).getAttribute('aria-pressed')==='false','desligar '+id);
      }
      $('mapa').style.width='560px';
      window.dispatchEvent(new Event('resize'));
      verificar(rect('ferramentas').top===89,'afastar ferramentas dos botões ao diminuir o mapa');
      $('mapa').style.width='';
      window.dispatchEvent(new Event('resize'));
      verificar(rect('ferramentas').top===49,'liberar a terceira linha quando voltar a caber');
      post('paineis',{direita:0,camadas:true,estreita:false});
      $('tudo').click();
      post('fecharFicha');
      moverPonteiro(telaX(690),telaY(420));
      clicar(690,420);
      post('paineis',{direita:310,camadas:true,estreita:true});
      verificar(Math.abs(telaX(400)-larguraLivre()/2)<.1,'a primeira abertura ainda revela o lote clicado sob a ficha');
      post('fecharFicha');
      post('paineis',{direita:0,camadas:true,estreita:false});
      $('tudo').click();
      const ctx=$('tela').getContext('2d');
      const textos=[], original=ctx.fillText.bind(ctx);
      ctx.fillText=(t,...args)=>{textos.push(t);original(t,...args);};
      quadro();
      verificar(!textos.includes('Edif. 001'),'inscrição não pode atravessar o pátio');
      const cor=(x,y)=>[...ctx.getImageData(telaX(x)*devicePixelRatio,telaY(y)*devicePixelRatio,1,1).data].slice(0,3).join(',');
      verificar(cor(130,420)==='239,242,238','lote na zona');
      verificar(cor(590,420)==='250,250,248','não colorir lote fora da zona');
      // A tag da zona: vermelha, presente mesmo com o ponto do rótulo fora da vista, e o clique pede o relatório do PDM.
      const tagZona=()=>window.apiTeste.alvos.find(a=>a.zona);
      const corNaTela=(x,y)=>[...ctx.getImageData(x*devicePixelRatio,y*devicePixelRatio,1,1).data].slice(0,3).join(',');
      const corDaTag=()=>{const c=tagZona().caixa; return corNaTela(c[0]+4,(c[1]+c[3])/2);};
      verificar(tagZona(),'tag da zona no ponto do rótulo');
      verificar(corDaTag()==='226,45,40','tag da zona em vermelho');
      verificar(porId.zoneamento.est.traco==='#E22D28','limite das zonas em vermelho');
      const vista=[vis.cx,vis.cy,vis.s];
      vis.cx=135; vis.cy=520; vis.s=8; quadro();
      verificar(telaY(300)>window.innerHeight,'o ponto do rótulo precisa estar fora da vista neste cenário');
      verificar(tagZona(),'zona visível sem tag quando o ponto do rótulo sai da vista');
      const c=tagZona().caixa, meio=[(c[0]+c[2])/2,(c[1]+c[3])/2];
      verificar(clicarNoNome(...meio) && ultimo().tipo==='zona' && ultimo().nome==='Z1','o clique na tag pede o relatório da zona');
      quadro();
      verificar(corDaTag()==='255,255,255','tag da zona aberta fica invertida');
      verificar(clicarNoNome(...meio) && ultimo().tipo==='zona' && ultimo().nome===null,'outro clique fecha o relatório da zona');
      verificar(clicarNoNome(...meio) && ultimo().nome==='Z1','reabrir o relatório');
      post('fecharFicha');
      verificar(ultimo().tipo==='lote' && ultimo().i===-1,'fechar a ficha');
      quadro();
      verificar(corDaTag()==='226,45,40','fechar a ficha tira o destaque da zona');
      [vis.cx,vis.cy,vis.s]=vista; quadro();
      const abrirZona=nome=>{
        const [x0,y0,x1,y1]=window.apiTeste.alvos.find(a=>a.zona&&a.f.r===nome).caixa;
        verificar(clicarNoNome((x0+x1)/2,(y0+y1)/2),'clicar na tag '+nome);
        quadro();
      };
      const amostras=()=>[cor(130,420),cor(323,442),cor(85,230),cor(690,432)];
      const base=amostras();
      abrirZona('Z1');
      const tingido=amostras();
      const vermelho=(indice)=>{
        const [r,g,b]=amostras()[indice].split(',').map(Number);
        return r>g && g>b && g>210 && g<base[indice].split(',')[1];
      };
      verificar(vermelho(0)&&vermelho(1),'véu vermelho leve nas duas partes da zona');
      verificar(tingido[2]===base[2] && tingido[3]===base[3],'preservar o furo e a outra zona');
      post('camada',{id:'bairros',visivel:false}); quadro();
      verificar(amostras()[0]===tingido[0],'alterar bairros mantém a zona');
      abrirZona('Z2');
      verificar(vermelho(3) && amostras()[0]===base[0],'a cor acompanha a troca de zona');
      $('tela').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true})); quadro();
      verificar(String(amostras())===String(base),'Esc restaura as cores');
      abrirZona('Z1'); clicar(130,420);
      verificar(ultimo().tipo==='lote' && ultimo().i===1,'o destaque não intercepta a escolha do lote');
      post('fecharFicha'); quadro();
      verificar(String(amostras())===String(base),'voltar ao estado anterior após fechar');
      abrirZona('Z1'); post('camada',{id:'zoneamento',visivel:false}); quadro();
      post('camada',{id:'zoneamento',visivel:true}); quadro();
      verificar(String(amostras())===String(base),'reativar a camada não restaura a seleção');
      post('camada',{id:'edificacoes',visivel:false});
      verificar(!visorTerreno.camadas3d().edificacoes,'herdar visibilidade em 3D');
      clicar(200,300);
      verificar(ultimo().tipo==='viaPmu' && ultimo().mapa.startsWith('data:image/png') && ultimo().trechoQgis===2,'relatório do trecho ativo');
      $('terreno').click();
      verificar($('terreno').getAttribute('aria-pressed')==='true','entrar na demarcação');
      const tecla=key=>$('tela').dispatchEvent(new KeyboardEvent('keydown',{key,bubbles:true}));
      tecla('Escape');
      verificar(ultimo().tipo==='regiaoLimpa','cancelar relatório');
      post('seletor',{modo:'lote',versaoModo:0});
      verificar(ultimo().tipo==='modoSeletorRecebido' && ultimo().versaoModo===0,'confirmar o primeiro modo de indicação');
      verificar($('modo3d').hidden,'seletor sem rota 3D');
      clicar(400,300);
      verificar(ultimo().tipo==='lote' && ultimo().i===2,'PMU não intercepta escolha do lote');
      clicar(400,300);
      verificar(ultimo().i===1,'percorrer lotes sobrepostos');
      post('seletor',{modo:'poligono',versaoModo:2});
      verificar(ultimo().tipo==='modoSeletorRecebido' && ultimo().versaoModo===2,'confirmar a mudança antes de receber a região');
      post('regiao',{pontos:[[270001,7750002],[270023,7750002],[270005,7750015]]});
      verificar(ultimo().tipo==='regiao' && ultimo().pontos[2][1]===7750015,'revalidar polígono reaberto em UTM');
      post('revisarRegiao'); tecla('Backspace'); tecla('Enter');
      verificar(ultimo().tipo==='regiaoIncompleta','revisão preserva os vértices');
      const tela=$('tela'),capturar=tela.setPointerCapture;
      tela.setPointerCapture=()=>{}; // Os eventos sintéticos não têm ponteiro físico para capturar.
      const marcar=(x,y)=>{
        const r=tela.getBoundingClientRect();
        for(const tipo of ['pointerdown','pointerup'])
          tela.dispatchEvent(new PointerEvent(tipo,{isPrimary:true,button:0,clientX:r.x+x,clientY:r.y+y}));
      };
      const iniciarPoligono=()=>{
        post('limparRegiao');
        for(let i=0;i<198;i++)marcar(100+i*3,100);
        marcar(700,300);
      };
      iniciarPoligono();
      marcar(697,300); marcar(697,300);
      tela.dispatchEvent(new MouseEvent('dblclick'));
      verificar(ultimo().tipo==='regiao'&&ultimo().pontos.length===200,'duplo clique preserva o vértice 200 perto do anterior');
      iniciarPoligono();
      marcar(650,300); marcar(100,300);
      const antes=mensagens.length;
      tecla('Enter');
      verificar(mensagens.length===antes&&$('medida').textContent.includes('200 vértices'),'não enviar região truncada');
      tecla('Backspace'); tecla('Enter');
      verificar(ultimo().tipo==='regiao'&&ultimo().pontos.length===200,'corrigir excesso de vértices');
      tela.setPointerCapture=capturar;
      vis.s=20; atualizarEscala();
      verificar($('textoEscala').textContent==='50 cm','escala submétrica');
      finalizar('OK');
    }catch(e){finalizar(e.stack);}
  }
}

test('integração 2D com a WebView simulada no Edge', {skip:!edge && 'Edge não instalado'},()=>{
  const pasta=fs.mkdtempSync(path.join(os.tmpdir(),'pmvni-mapa2d-'));
  try{
    const arquivo=path.join(pasta,'mapa.html');
    const html=pagina.replace('<script>', '<script>('+executarCenarios.toString()+')();</script><script>')
      .replace('fetch("camadas.json")','window.apiTeste={quadro,escolherNoPonto,clicarNoNome,get alvos(){return alvosNaTela;},get porId(){return porId;},vis,telaX,telaY,atualizarEscala,larguraLivre};fetch("camadas.json")');
    fs.writeFileSync(arquivo,html);
    // Evita aguardar os descritores de pipe herdados por auxiliares do Edge.
    const saida=path.join(pasta,'resultado.html'), fd=fs.openSync(saida,'w');
    try {
      // O relançamento de compatibilidade do Edge pode encerrar o pai antes de --dump-dom escrever no arquivo.
      const resultado=spawnSync(edge,['--headless','--edge-skip-compat-layer-relaunch','--disable-background-networking','--no-first-run',
        '--disable-component-update','--disable-sync','--host-resolver-rules=MAP * ~NOTFOUND',
        '--no-default-browser-check','--user-data-dir='+path.join(pasta,'perfil'),'--window-size=980,770',
        '--virtual-time-budget=1000','--dump-dom',pathToFileURL(arquivo).href],
        {stdio:['ignore',fd,'ignore'],timeout:60000,windowsHide:true});
      assert.ifError(resultado.error);
      assert.equal(resultado.status,0);
    } finally { fs.closeSync(fd); }
    assert.equal(fs.readFileSync(saida,'utf8').match(/<title>([\s\S]*?)<\/title>/)?.[1],'TESTE_2D OK');
  }finally{
    fs.rmSync(pasta,{force:true,recursive:true,maxRetries:5,retryDelay:250});
  }
});
