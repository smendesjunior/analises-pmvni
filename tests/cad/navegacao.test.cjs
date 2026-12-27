"use strict";
const {test} = require("node:test");
const assert = require("node:assert/strict");
const path = require("node:path");
const {pathToFileURL} = require("node:url");
let chromium;
try { ({chromium} = require(process.env.PLAYWRIGHT_PATH || "playwright")); }
catch (e) { if (e.code !== "MODULE_NOT_FOUND" || process.env.PLAYWRIGHT_PATH) throw e; }

const linha = (id, y, layout = "Model") => ({
  id, layout, tipo:"linha", camada:"Base", movel:true, giravel:true, excluivel:true,
  pontos:[[0,y],[100,y]]
});
const doc = (...entidades) => ({nome:"Teste.dwg", layouts:["Model","P"], metrosPorUnidade:1, entidades});

test("CAD · navegação, camadas e seleção", {skip:!chromium && "Requer Playwright e Edge"}, async t => {
  const browser = await chromium.launch({channel:"msedge", headless:true});
  t.after(() => browser.close());
  const page = await browser.newPage({viewport:{width:1300,height:830},offline:true});
  const erros = [];
  page.on("pageerror", e => erros.push(e.message));
  page.setDefaultTimeout(5000);
  await page.addInitScript(() => {
    window.saidas = [];
    const bridge = window.chrome.webview = new EventTarget();
    bridge.postMessage = m => saidas.push(m);
    // Observa a interface já usada pelos painéis da página, sem expor um modo de teste no aplicativo.
    document.addEventListener("DOMContentLoaded", () => {
      for (const painel of ["CadExibir","CadIaConferencia"]) {
        const iniciar = window[painel].iniciar;
        window[painel].iniciar = api => { window[painel+"Api"] = api; iniciar(api); };
      }
    });
  });
  await page.goto(pathToFileURL(path.resolve(__dirname,"../../src/Pmvni.App/Recursos/cad.html")).href);
  const receber = m => page.evaluate(data => chrome.webview.dispatchEvent(new MessageEvent("message",{data})), m);
  const comando = (id,valor) => receber({tipo:"comando", id, valor});
  const estado = () => page.evaluate(() => saidas.filter(m => m.tipo === "estado").at(-1));
  const quadro = () => page.evaluate(() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(() => r()))));
  const abrir = async (...es) => { await receber({tipo:"documento", dados:doc(...es)}); await quadro(); };
  const camadas = page.locator("#exibirCamadas");
  const ocultar = async () => {
    if (await camadas.isHidden()) await comando("exibir.camadas");
    await camadas.getByRole("button",{name:"Nenhuma"}).click();
    await quadro();
  };
  const ponto = (x,y) => page.evaluate(p => {
    const [x,y] = CadExibirApi.screen(p), r = CadExibirApi.canvas.getBoundingClientRect();
    return [x+r.x,y+r.y];
  }, [x,y]);
  const arrastar = async (a,b) => {
    await page.mouse.move(...await ponto(...a));
    await page.mouse.down();
    await page.mouse.move(...await ponto(...b), {steps:4});
    await page.mouse.up();
  };
  const localizar = id => page.evaluate(id => CadIaConferenciaApi.locate({ids:[id]}), id);

  // Amostra em torno do traço de 1 px, que pode cair entre duas linhas de pixels.
  const amostra = (x,y) => page.evaluate(p => {
    const {canvas,screen}=CadExibirApi, [x,y]=screen(p).map(v=>Math.round(v*devicePixelRatio));
    const pixels=canvas.getContext("2d").getImageData(x-2,y-2,5,5).data;
    let preto=false,vermelho=false,ciano=false;
    for(let i=0;i<pixels.length;i+=4){
      const r=pixels[i],g=pixels[i+1],b=pixels[i+2];
      if(!r && !g && !b && pixels[i+3]===255)preto=true;
      if(r>95 && g<50 && b<50)vermelho=true;
      if(r<50 && g>95 && b>95)ciano=true;
    }
    return {preto,vermelho,ciano};
  },[x,y]);

  await t.test("A abertura de DWG ou DXF permanece legível e solicita um único arquivo por vez",async()=>{
    const botao=page.getByRole("button",{name:/Abrir DWG ou DXF/});
    for(const colorScheme of ["light","dark"]){
      await page.emulateMedia({colorScheme});
      assert.ok(await botao.evaluate(b=>{
        const s=getComputedStyle(b);
        const luz=cor=>cor.match(/\d+/g).slice(0,3).reduce((n,c,i)=>{
          const v=c/255;
          return n+[.2126,.7152,.0722][i]*(v<=.04045?v/12.92:((v+.055)/1.055)**2.4);
        },0);
        const a=luz(s.color),f=luz(s.backgroundColor);
        return (Math.max(a,f)+.05)/(Math.min(a,f)+.05)>=4.5;
      }));
    }
    await botao.click();
    await comando("abrir");
    assert.ok(await botao.isDisabled());
    assert.equal(await page.evaluate(()=>saidas.filter(m=>m.tipo==="abrir").length),1);
    await receber({tipo:"cancelado"});
    assert.ok(await botao.isEnabled());
    await page.emulateMedia({colorScheme:"light"});
  });
  await t.test("O aviso e o desenho acompanham a área livre, inclusive após recolher e mover a alça",async()=>{
    const canvas=page.locator("#canvas"), painel=page.locator("aside"), alca=page.getByRole("separator");
    const perto=(a,b)=>assert.ok(Math.abs(a-b)<1, a+" ≠ "+b);
    const conferir=async (aberto,desenho,baixo=false)=>{
      await quadro();
      const r=await canvas.boundingBox(), p=await painel.boundingBox(), area=await page.locator("#workspace").boundingBox();
      if(aberto){
        const a=await alca.boundingBox();
        perto(baixo?a.y:a.x,(baixo?p.y:p.x)+1);
        perto(baixo?a.height:a.width,10);
        assert.deepEqual(await alca.evaluate((e,baixo)=>{
          const estilo=getComputedStyle(e,'::before');
          return baixo?[estilo.alignSelf,estilo.marginTop,estilo.height]:[estilo.justifySelf,estilo.marginLeft,estilo.width];
        },baixo),['start','2px','3px']);
        perto(baixo?a.x+a.width/2:a.y+a.height/2,baixo?p.x+p.width/2:p.y+p.height/2);
        perto(baixo?r.y+r.height:r.x+r.width,baixo?p.y:p.x);
        perto(p.x+p.width,area.x+area.width-7); perto(p.y+p.height,area.y+area.height-7);
        perto(baixo?p.x:p.y,baixo?area.x+7:area.y+7);
      }else{
        assert.equal(p,null); perto(r.width,area.width-2);
        assert.ok(await alca.isHidden());
      }
      if(desenho){
        const [x,y]=await ponto(50,0); perto(x,r.x+r.width/2); perto(y,r.y+r.height/2);
        perto((await ponto(100,0))[0],r.x+r.width-28);
      }else{
        const botao=await page.locator("#openEmpty").boundingBox();
        perto(botao.x+botao.width/2,r.x+r.width/2);
      }
    };
    await conferir(true,false);
    const antes=await painel.boundingBox(), a=await alca.boundingBox();
    await page.mouse.move(a.x+a.width/2,a.y+a.height/2);await page.mouse.down();
    await page.mouse.move(a.x+a.width/2-90,a.y+a.height/2,{steps:4});await page.mouse.up();
    perto((await painel.boundingBox()).width,antes.width+90);
    await conferir(true,false);
    await page.locator("#closeAside").click(); await conferir(false,false);
    await abrir(linha("Eixo",0)); await conferir(false,true);
    await page.locator("#openAside").click(); await conferir(true,true);
    await alca.dblclick(); await conferir(true,true);
    perto((await painel.boundingBox()).width,antes.width);
    await page.setViewportSize({width:445,height:690});
    await conferir(true,true,true);
    const altura=(await painel.boundingBox()).height;
    await alca.press("ArrowUp"); await conferir(true,true,true);
    perto((await painel.boundingBox()).height,altura+16);
    await alca.press("Home");
    await page.setViewportSize({width:1300,height:830});
    await conferir(true,true);
    await comando("aproximar");
    const zoom=await page.evaluate(()=>CadExibirApi.view.s);
    await alca.press("ArrowLeft"); await quadro();
    assert.equal(await page.evaluate(()=>CadExibirApi.view.s),zoom);
    await alca.press("Home");
    await receber({tipo:"fechado"});
  });
  await t.test("O painel de conferência mantém um recuo único e a última ação acessível após rolar",async()=>{
    try{
      await abrir(linha("A",0));
      await comando("areas");
      for(const width of [1150,510,420]){
        await page.setViewportSize({width,height:470}); await quadro();
        const medidas=await page.locator("#drawingPanel").evaluate(p=>{
          const area=p.getBoundingClientRect(), caixa=s=>p.querySelector(s).getBoundingClientRect();
          p.scrollTop=0;
          const inicio=caixa(".aside-topo span").top-area.top;
          const recuos=[".aside-topo span","#selection > h2","#selectionHint","#toolPanel > h2","#toolTip","#results > h2"]
            .map(s=>caixa(s).left-area.left);
          const tamanhos=[".aside-topo span","#selection > h2","#selectionHint"].map(s=>parseFloat(getComputedStyle(p.querySelector(s)).fontSize));
          p.scrollTop=p.scrollHeight;
          const fim=caixa("#results");
          return {inicio,recuos,tamanhos,rolou:p.scrollTop>0,fim:area.bottom-fim.bottom,excesso:p.scrollWidth-p.clientWidth};
        });
        assert.ok(medidas.rolou);
        assert.equal(medidas.excesso,0);
        assert.ok(medidas.inicio>=15);
        assert.ok(medidas.recuos.every(x=>Math.abs(x-17)<1));
        assert.ok(Math.abs(medidas.fim-17)<1);
        const [titulo,secao,corpo]=medidas.tamanhos;
        assert.ok(titulo>secao && secao>corpo);
      }
    }finally{
      await receber({tipo:"fechado"});
      await page.setViewportSize({width:1300,height:830});await quadro();
    }
  });
  await t.test("A alça tem contraste e a caixa de texto mantém a folha visível e bloqueada",async()=>{
    for(const colorScheme of ["light","dark"]){
      await page.emulateMedia({colorScheme,forcedColors:"active"});
      const cores=await page.evaluate(()=>[
        getComputedStyle(document.querySelector("#resizeAside"),"::before").backgroundColor,
        getComputedStyle(document.querySelector("#drawingPanel")).backgroundColor
      ]);
      assert.notEqual(cores[0],cores[1]);
    }
    await page.emulateMedia({colorScheme:"light",forcedColors:"none"});
    await abrir(linha("A",0));
    await comando("texto");
    await page.mouse.click(...await ponto(38,4));
    const dialogo=page.locator("#textDialog[open]");
    await dialogo.waitFor();
    assert.equal(await dialogo.evaluate(d=>getComputedStyle(d,"::backdrop").backgroundColor),"rgba(0, 0, 0, 0)");
    const area=await page.locator("#canvas").boundingBox(), caixa=await dialogo.boundingBox();
    assert.ok(Math.abs(area.x+area.width/2-caixa.x-caixa.width/2)<1);
    await comando("fechar");
    assert.ok(await dialogo.isVisible());
    await page.keyboard.press("Escape");
    await quadro();
    assert.ok(await dialogo.isHidden());
    assert.ok(await page.evaluate(()=>!saidas.some(m=>["criar","fechar"].includes(m.tipo))));
  });
  await t.test("Fundo preto e cores do arquivo em ambos os temas, no modelo e na janela da folha",async()=>{
    await abrir({...linha("A",20),cor:"#ff0000"},{...linha("B",80),cor:"#00ffff"},
      {id:"J",tipo:"viewport",camada:"Quadro",layout:"P",pontos:[[0,0],[0,100],[100,100],[100,0]],
        fechada:true,centroModelo:[50,50],fatorViewport:1});
    for(const colorScheme of ["light","dark"]){
      await page.emulateMedia({colorScheme});
      for(const layout of ["Model","P"]){
        await comando("layout",layout);await quadro();
        assert.ok((await amostra(43,55)).preto);
        assert.ok((await amostra(43,20)).vermelho);
        assert.ok((await amostra(43,80)).ciano);
      }
    }
  });
  for(const extras of [0,2000]) await t.test("A seleção preserva as letras do carimbo e da cota · "+(extras?"desenho grande":"desenho pequeno"),async()=>{
    const base=Array.from({length:extras},(_,i)=>linha("L"+i,i%10));
    const comum={layout:"Model",camada:"Carimbo",cor:"#ff00ff",alturaTexto:1.15};
    await abrir(linha("baixo",0),linha("alto",100),...base,
      {...comum,id:"T",tipo:"texto",texto:"PROJETO EXEMPLO 001",pontos:[[20,70]]},
      {...comum,id:"C",tipo:"cota",medidaFormatada:"1234,56 ± 0,03 m",pontos:[[20,30],[80,30]],posicaoTexto:[20,35]});
    const altura=await page.evaluate(()=>CadExibirApi.view.s*CadExibirApi.doc().byId.get("T").alturaTexto);
    assert.ok(altura>8 && altura<9,"Exercitar o tamanho de letra que antes saltava para 10 px");

    // Observe o resultado composto, inclusive quando o traço original foi guardado em outra superfície.
    // O miolo das letras não inclui o contorno nem o sublinhado da seleção.
    const ler=()=>page.evaluate(()=>{
      const {canvas,screen}=CadExibirApi, ctx=canvas.getContext("2d"), d=devicePixelRatio;
      function inscricao(y){
        const [u,v]=screen([20,y]);
        const pixels=ctx.getImageData(Math.round((u+2)*d),Math.round((v-5)*d),Math.round(160*d),Math.round(4*d));
        const linhas=[];
        for(let j=0;j<pixels.height;j++){
          let linha="";
          for(let i=0;i<pixels.width;i++){
            const k=(j*pixels.width+i)*4, c=pixels.data;
            linha+=Math.max(c[k],c[k+1],c[k+2])>110?"#":" ";
          }
          linhas.push(linha);
        }
        return linhas;
      }
      return {T:inscricao(70),C:inscricao(35),tela:canvas.toDataURL()};
    });
    const normal=await ler();
    const conferir=async(id,x,y)=>{
      await page.mouse.click(...await ponto(x,y));await quadro();
      assert.deepEqual(await page.evaluate(()=>[...CadExibirApi.selected]),[id]);
      const atual=await ler();
      assert.ok(atual.tela!==normal.tela,"A seleção deve ser visível");
      for(const chave of ["T","C"]){
        const fim=Math.max(...normal[chave].map(s=>s.lastIndexOf("#")))-2;
        assert.ok(fim>30,"Inscrição ausente no desenho inicial");
        const miolo=linhas=>linhas.map(s=>s.slice(0,fim));
        assert.deepEqual(miolo(atual[chave]),miolo(normal[chave]),"Mudou a silhueta das letras de "+chave);
      }
      return atual.tela;
    };
    // Exercitar as duas direções da troca sem passar por uma seleção vazia.
    const alvos=[["T",21,70],["C",50,30]];
    if(extras)alvos.reverse();
    const antes=await conferir(...alvos[0]);
    const depois=await conferir(...alvos[1]);
    assert.ok(antes!==depois,"Trocar o alvo sem mudar a quantidade deve mover o realce");
    await comando("limparSelecao");await quadro();
    assert.ok((await ler()).tela===normal.tela,"O carimbo não voltou à aparência original");
    await conferir("T",21,70);
    if(await camadas.isHidden())await comando("exibir.camadas");
    await camadas.getByRole("checkbox",{name:"Exibir a camada Carimbo"}).uncheck();
    await quadro();
    const oculta=await ler();
    assert.equal((await estado()).selecao,0);
    assert.ok([...oculta.T,...oculta.C].every(s=>!s.trim()),"A camada oculta deixou letras na tela");
  });
  await t.test("Trocar uma seleção grande e voltar do zoom não deixa marcas antigas",async()=>{
    const es=Array.from({length:1600},(_,i)=>({...linha("S"+i,i/16),cor:"#ff0000"}));
    await abrir(...es);
    const tela=()=>page.locator("#canvas").evaluate(c=>c.toDataURL());
    const marcar=async inicio=>{
      await receber({tipo:"edicao",selecionar:es.slice(inicio,inicio+160).map(e=>e.id)});
      await quadro();
      assert.equal((await estado()).selecao,160);
      return tela();
    };
    const original=await tela(), primeira=await marcar(0), segunda=await marcar(800);
    assert.ok(primeira!==original && segunda!==original && segunda!==primeira);
    await comando("aproximar");await quadro();
    await comando("enquadrar");await quadro();
    assert.ok((await tela())===segunda,"O realce mudou ao voltar do zoom");
    await comando("limparSelecao");await quadro();
    assert.ok((await tela())===original,"A seleção deixou traços na vista geral");
  });
  await t.test("Trocar seleções grandes de mesmo tamanho atualiza e copia as propriedades corretas", async () => {
    const lote = (camada,y,x) => Array.from({length:2001},(_,i)=>({
      ...linha(camada+i,y+i/500), camada, pontos:[[20,y+i/500],[x,y+i/500]]
    }));
    await abrir(linha("A",0),linha("B",70),...lote("BASE_A",18,70),...lote("BASE_B",48,80));
    const painel = page.locator("#exibirPropriedades");
    if (await painel.isHidden()) await comando("propriedades");
    for(const [y,camada,total] of [[15,"BASE_A","100.050,00"],[45,"BASE_B","120.060,00"]]){
      await arrastar([15,y],[85,y+12]);
      await quadro();
      assert.equal((await estado()).selecao,2001);
      assert.ok((await painel.innerText()).includes(camada));
      await painel.getByRole("button",{name:"Copiar propriedades"}).click();
      const copia = await page.evaluate(()=>saidas.findLast(m=>m.tipo==="copiar").texto);
      assert.ok(copia.includes(camada) && copia.includes(total), copia);
    }
    await comando("propriedades");
  });
  await t.test("Desenho grande conserva encaixes e invalida os traços ao ocultar camadas e substituir o arquivo",async()=>{
    const es=Array.from({length:2000},(_,i)=>{
      const x=i%50*2,y=Math.floor(i/50)*2;
      return {...linha("L"+i,y),pontos:[[x,y],[x+1,y]],cor:"#00ffff"};
    });
    await abrir(...es,{...linha("eixo",39),cor:"#ff0000"});
    for(let i=0;i<5;i++)await comando("aproximar");
    await quadro();
    assert.ok((await amostra(50,39)).vermelho);
    const encaixe=()=>page.evaluate(()=>cadEncaixe.achar(...CadExibirApi.screen([50,40]))?.ponto);
    assert.deepEqual(await encaixe(),[50,40]);
    await ocultar();
    assert.equal((await amostra(50,39)).vermelho,false);
    assert.equal(await encaixe(),undefined);
    await abrir(...es,{...linha("eixo",39),cor:"#00ffff"});
    assert.ok((await amostra(50,39)).ciano);
    assert.equal((await amostra(50,39)).vermelho,false);
  });

  await t.test("Abrir outro desenho ignora as camadas desligadas no anterior", async () => {
    await abrir(linha("A",0));
    await ocultar();
    await abrir(linha("B",1000));
    assert.equal(await page.evaluate(() => CadExibirApi.view.y),1000);
    assert.deepEqual(await page.evaluate(() => CadExibir.ocultas()),[]);
  });
  await t.test("Ocultar a camada apaga também o realce de Localizar", async () => {
    await abrir(linha("A",0));
    await localizar("A");
    await ocultar();
    const tela = () => page.locator("#canvas").evaluate(c => c.toDataURL());
    const antes = await tela();
    await comando("limparSelecao");
    await quadro();
    assert.ok(antes === await tela(), "Restou um traço de camada oculta no desenho");
  });
  await t.test("Localizar em outra folha desativa a edição das entidades da seleção anterior", async () => {
    await abrir(linha("A",0),linha("B",10,"P"));
    await page.mouse.click(...await ponto(50,0));
    assert.equal((await estado()).selecao,1);
    await localizar("B");
    const atual = await estado();
    assert.equal(atual.layout,"P");
    assert.equal(atual.selecao,0);
    assert.equal(atual.edicao.excluivel,false);
  });
  await t.test("Desfazer só restaura seleção na folha atual e em camadas visíveis", async () => {
    const es = [linha("A",0), linha("B",10,"P")];
    await abrir(...es);
    const restaurar = async () => {
      await receber({tipo:"documento",atualizacao:true,dados:doc(...es)});
      await receber({tipo:"edicao",selecionar:["A"]});
      await quadro();
      return (await estado()).selecao;
    };
    assert.equal(await restaurar(),1);
    await comando("layout","P");
    assert.equal(await restaurar(),0);
    await comando("layout","Model");
    await ocultar();
    assert.equal(await restaurar(),0);
    await page.locator("#canvas").focus();
    const exclusoes = () => page.evaluate(()=>saidas.filter(m=>m.tipo==="edicao" && m.op==="excluir").length);
    const antes = await exclusoes();
    await page.keyboard.press("Delete");
    assert.equal(await exclusoes(),antes);
  });
  await t.test("Criar em camada oculta não permite apagar a nova entidade invisível com Delete", async () => {
    const es=[linha("A",0),linha("B",10)];
    await abrir(es[0]);
    await ocultar();
    const atualizar=()=>receber({tipo:"documento",atualizacao:true,dados:doc(...es),selecionado:"B"});
    await atualizar();
    assert.equal((await estado()).selecao,0);
    await page.locator("#canvas").focus();
    const exclusoes=()=>page.evaluate(()=>saidas.filter(m=>m.tipo==="edicao" && m.op==="excluir").length);
    const antes=await exclusoes();
    await page.keyboard.press("Delete");
    assert.equal(await exclusoes(),antes);
    await camadas.getByRole("button",{name:"Todas"}).click();
    await atualizar();
    assert.equal((await estado()).selecao,1);
  });
  await t.test("Medir distância respeita Ortogonal nos dois eixos", async () => {
    await abrir(linha("A",0));
    await page.locator("#canvas").focus();
    const medir = async (x,y) => {
      await comando("exibir.medirDistancia");
      assert.ok(await page.locator(".exibir-barra").evaluate(barra=>{
        const b=barra.lastElementChild;
        const raio=e=>parseFloat(getComputedStyle(e).borderBottomRightRadius);
        const fora=barra.getBoundingClientRect(), dentro=b.getBoundingClientRect();
        return Math.abs(fora.right-dentro.right-(raio(barra)-raio(b)))<1 &&
          Math.abs(fora.bottom-dentro.bottom-(raio(barra)-raio(b)))<1;
      }),"A barra de medição e o último botão devem ter cantos concêntricos.");
      await page.mouse.click(...await ponto(40,0));
      await page.mouse.click(...await ponto(x,y));
      const rotulo = await page.locator(".exibir-barra [data-texto]").innerText();
      await page.keyboard.press("Escape");
      return Number(rotulo.match(/[\d,]+/)[0].replace(",","."));
    };
    await page.keyboard.press("F3");
    try {
      assert.ok(Math.abs(await medir(56,12)-20)<0.2);
      await page.keyboard.press("F8");
      assert.ok(Math.abs(await medir(56,12)-16)<0.2);
      assert.ok(Math.abs(await medir(52,16)-16)<0.2);
    } finally {
      if (!await page.evaluate(()=>cadEncaixe.ativo)) await page.keyboard.press("F3");
      if (await page.evaluate(()=>cadEncaixe.ortogonal)) await page.keyboard.press("F8");
    }
  });
  await t.test("A medida exibida e a copiada acompanham a camada da janela", async () => {
    const janela = {id:"J",tipo:"viewport",camada:"Quadro",layout:"P",fechada:true,
      pontos:[[0,0],[0,100],[100,100],[100,0]],centroModelo:[50,50],fatorViewport:0.1};
    await abrir(linha("A",20),janela);
    await comando("layout","P");
    if (await camadas.isHidden()) await comando("exibir.camadas");
    const quadroVisivel = page.getByLabel("Exibir a camada Quadro");
    await comando("exibir.medirDistancia");
    await page.mouse.click(...await ponto(35,50));
    await page.mouse.click(...await ponto(65,50));
    await page.keyboard.press("Enter");
    for (const visivel of [true,false,true]) {
      await quadroVisivel.setChecked(visivel);
      const texto = await page.locator(".exibir-barra [data-texto]").innerText();
      await page.getByRole("button",{name:"Copiar medida"}).click();
      assert.equal(texto,await page.evaluate(()=>saidas.findLast(m=>m.tipo==="copiar").texto));
      assert.match(texto,visivel ? /no modelo/ : /da folha/);
    }
    await page.locator("#canvas").focus();
    await page.keyboard.press("Escape");
    if (await camadas.isVisible()) await comando("exibir.camadas");
  });
  await t.test("Trocar de folha descarta o centro lembrado pelo encaixe", async () => {
    await abrir({...linha("A",0),tipo:"circulo",fechada:true,pontos:[[0,50],[50,100],[100,50],[50,0]]},
      linha("B",0,"P"),linha("C",100,"P"));
    const centro = () => page.evaluate(() => cadEncaixe.achar(...CadExibirApi.screen([50,50]))?.tipo);
    await page.evaluate(() => cadEncaixe.achar(...CadExibirApi.screen([0,50])));
    assert.equal(await centro(),"centro");
    await comando("layout","P");
    assert.equal(await centro(),undefined);
  });
  await t.test("A faixa distingue uma área vazia de uma seleção limpa", async () => {
    await abrir(linha("A",0),linha("B",50));
    await arrastar([20,10],[50,20]);
    assert.equal((await estado()).areaVazia,true);
    await comando("limparSelecao");
    assert.equal((await estado()).areaVazia,false);
  });
  await t.test("O clique em texto multilinha respeita cada linha, inclusive após rotação", async () => {
    for(const [rotacao, texto, segunda, vazio] of [
      [0,"A\nSEGUNDA",[24,21],[35,27]],
      [Math.PI/2,"A\\PSEGUNDA",[24,29],[18,40]]
    ]){
      await abrir(linha("A",0),linha("B",50),{
        id:"texto",layout:"Model",tipo:"texto",camada:"Base",pontos:[[20,25]],editavel:true,
        alturaTexto:5,texto,rotacao
      });
      await page.mouse.click(...await ponto(...segunda));
      assert.equal((await estado()).editavel,true);
      await page.mouse.click(...await ponto(...vazio));
      assert.equal((await estado()).selecao,0);
    }
  });
  await t.test("Escape durante o arrasto cancela a seleção da região", async () => {
    await abrir(linha("A",0),linha("B",50));
    await page.mouse.click(...await ponto(50,0));
    assert.equal((await estado()).selecao,1);
    await page.mouse.move(...await ponto(20,10));
    await page.mouse.down();
    await page.mouse.move(...await ponto(50,20), {steps:4});
    await page.keyboard.press("Escape");
    await page.mouse.up();
    assert.equal((await estado()).selecao,1);
    assert.equal((await estado()).areaVazia,false);
  });
  await t.test("Mover, copiar e girar recebem os cliques mesmo depois de Mover vista", async () => {
    await abrir(linha("A",0));
    await page.mouse.click(...await ponto(50,0));
    for (const id of ["moverEntidade","editar.copiar","editar.girar"]) {
      await comando("moverVista");
      assert.equal((await estado()).pan,true);
      await comando(id);
      assert.equal((await estado()).pan,false);
      assert.ok((await estado()).edicao.ferramenta);
      await page.keyboard.press("Escape");
    }
  });
  await t.test("Remover um alvo da seleção cancela a transformação em curso", async () => {
    await abrir(linha("A",0),linha("B",30));
    if ((await estado()).pan) await comando("moverVista");
    await arrastar([-1,-1],[101,31]);
    assert.equal((await estado()).selecao,2);
    await comando("moverEntidade");
    await page.getByRole("button",{name:"Remover entidade B"}).click();
    assert.equal((await estado()).selecao,1);
    assert.equal((await estado()).edicao.ferramenta,null);
    assert.equal(await page.locator("#edicaoBarra").isHidden(),true);
  });
  await t.test("Substituir uma revisão em exibição compara a nova referência", async () => {
    await abrir(linha("A",0));
    const revisar = y => receber({tipo:"revisao",dados:doc(linha("A",y))});
    await revisar(10);
    await comando("revisoes");
    assert.match(await page.locator("#findings").innerText(),/Entidade modificada/);
    await comando("verRevisao");
    assert.equal((await estado()).principal,false);
    await revisar(0);
    assert.equal((await estado()).principal,true);
    assert.match(await page.locator("#findings").innerText(),/sem diferenças/);
  });
  assert.deepEqual(erros,[]);
});
