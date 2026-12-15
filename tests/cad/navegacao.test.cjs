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
